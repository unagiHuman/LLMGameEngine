using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _profileDepthPrepassViews =
        GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_DEPTH_PREPASS_VIEWS") == "1";
    private bool _reportedDepthPrepassFallback;
    private readonly HashSet<(string Material, string Reason)> _reportedThreeDepthPrepassSkips = [];

    private bool CanColorDepthPrepass(ForwardFrameInput input, bool outputViewport) =>
        input.DepthPrepass && !IsDeferred && !UsesForwardSurfaceData && !outputViewport && !_recordingCubeFace &&
        (_recordingRenderView is null || _profileDepthPrepassViews ||
            input.ThreeDepthPrepass && input.Scene.Camera.ThreeRenderOrder && !RecordingDepthOnlyView) &&
        (!_gpuProfileActive || _profileColorExperiment is null);

    private bool UseColorDepthPrepass(ForwardFrameInput input, bool outputViewport)
    {
        if (!CanColorDepthPrepass(input, outputViewport)) return false;
        // An opaque draw with custom depth ordering or a missing coverage program can
        // affect other draws, so fall back for the entire opaque queue.
        foreach (var material in input.Scene.Materials)
        {
            if (material.Blend != ForwardMaterialBlend.Opaque || material.PbrMaps?.UsesTransmission == true) continue;
            if (ColorDepthPrepassRejection(material, ForwardDepthCompare.Less) is { } reason)
                return ReportDepthPrepassFallback(material.Id, reason);
        }
        return true;
    }

    private string? ColorDepthPrepassRejection(ForwardMaterial material, ForwardDepthCompare compare, bool threeView = false)
    {
        var raster = material.RasterState;
        // A binary depth shader would occlude uncovered samples before the color draw.
        if (raster.ThreeAlphaToCoverage && (RecordingViewResolve.Enabled || !RecordingSeparateView && Msaa != RenderMsaaSamples.Disabled))
            return "per-sample alpha coverage in the color draw";
        if (raster.DepthTest == false || raster.DepthWrite == false || raster.DepthCompare != compare)
            return "custom depth state";
        if (raster.StencilWrite || raster.ColorWrite == false) return "stencil writes or disabled color writes";
        if (material.AlphaCutoff is not null) return "standard alpha cutoff";
        var program = _materials[material.Id].Program;
        var package = program?.Package ?? _defaultMaterialPackage;
        if (package?.Fragment.SurfaceOutputs?.FragmentDepth is not null) return "authored fragment depth";
        // The unlit Three program uses the same fragment on both sides. A
        // facing-specific lighting program cannot use front-face coverage.
        if (package is not null && MaterialShaderAuthoring.IsMasked(package.Fragment) &&
            (program is null || package.ColorDepthAsset is null ||
             raster.UsesFacingNormals && (!threeView || MaterialShaderAuthoring.IsGlslLit(package.Fragment))))
            return "cutout without compatible depth coverage";
        if (threeView)
        {
            if (program?.Package.ColorDepthAsset is null) return "offscreen prepass requires cooked cutout coverage";
            // Re-reading host-only attribute rows for the second draw can cost
            // more than the fragment work it saves.
            if (_attributeStorage is not null && !_attributeStorageDeviceLocal) return "offscreen attributes are not device-local";
        }
        return null;
    }

    private void ReportThreeDepthPrepassSkip(string material, string reason)
    {
        if (_reportedThreeDepthPrepassSkips.Add((material, reason)))
            Console.WriteLine($"THREE_DEPTH_PREPASS_SKIPPED: '{material}' uses the original opaque draw ({reason}).");
    }

    private readonly List<(int Index, int Count, bool Prepass)> _threeOpaqueDraws = [];
    private readonly Dictionary<int, bool> _threeDepthEligible = [];

    private void RecordThreeDepthOpaque(ForwardFrameInput input, DescriptorSet frame, List<ForwardInstance> instances,
        ref int draws, ref int instanceDraws, List<OpaqueDrawRange>? ordered = null)
    {
        // Ineligible draws split the sorted queue. Prepass each intervening run
        // independently so an unusual depth/color/stencil write keeps its position.
        _threeOpaqueDraws.Clear();
        _threeDepthEligible.Clear();
        var scene = input.Scene;
        void Add(int index, int count)
        {
            int materialIndex = instances[index].MaterialIndex;
            var material = scene.Materials[materialIndex];
            if (material.Blend != ForwardMaterialBlend.Opaque) return;
            if (material.PbrMaps?.UsesTransmission == true)
            {
                if (ordered is not null) _threeOpaqueDraws.Add((index, count, false));
                return;
            }
            if (!_threeDepthEligible.TryGetValue(materialIndex, out bool eligible))
            {
                var reason = material.RasterState.ColorBlend is null
                    ? ColorDepthPrepassRejection(material, ForwardDepthCompare.LessOrEqual,
                        threeView: _recordingRenderView is not null && !RecordingDepthOnlyView)
                    : "explicit color blending";
                if (reason is null && material.RasterState.AlphaToCoverage &&
                    _materials[material.Id].Program?.Package.ColorDepthAsset is null)
                    reason = "alpha-to-coverage without a depth coverage shader";
                eligible = reason is null;
                _threeDepthEligible.Add(materialIndex, eligible);
                if (reason is not null) ReportThreeDepthPrepassSkip(material.Id, reason);
            }
            _threeOpaqueDraws.Add((index, count, eligible));
        }

        if (ordered is not null)
            foreach (var range in ordered)
                Add(range.Offset, range.Count);
        else if (PrepareOpaqueDrawRanges(input, instances, threeDepth: true) is { } ranges)
            foreach (var range in ranges)
                Add(range.Offset, range.Count);
        else if (HasForwardRenderOrder(scene, ForwardMaterialBlend.Opaque))
            foreach (var range in ThreeOrderedOpaqueRanges(input, instances))
                Add(range.Offset, range.Count);
        else
            for (int i = 0; i < ForwardGeometryVisibleCount;)
            {
                int count = ForwardMaterialInstances(input, instances, i);
                Add(i, count);
                i += count;
            }

        for (int start = 0; start < _threeOpaqueDraws.Count;)
        {
            int end = start + 1;
            bool prepass = _threeOpaqueDraws[start].Prepass;
            if (prepass)
            {
                while (end < _threeOpaqueDraws.Count && _threeOpaqueDraws[end].Prepass) end++;
                RecordRun(start, end, ColorDepthPhase.Prepass, ref draws, ref instanceDraws);
            }
            RecordRun(start, end, prepass ? ColorDepthPhase.Equal : ColorDepthPhase.Disabled, ref draws, ref instanceDraws);
            start = end;
        }

        void RecordRun(int start, int end, ColorDepthPhase phase, ref int runDraws, ref int runInstances)
        {
            Pipeline pipeline = default;
            for (int i = start; i < end; i++)
            {
                var (index, count, _) = _threeOpaqueDraws[i];
                DrawForwardMaterial(scene, frame, instances[index], index, count, ref pipeline, ref runDraws, depthPhase: phase);
                if (count > 1) runInstances += HasTwoFaceDraws(scene.Materials[instances[index].MaterialIndex]) ? 2 : 1;
            }
        }
    }

    private bool ReportDepthPrepassFallback(string material, string reason)
    {
        if (!_reportedDepthPrepassFallback)
        {
            _reportedDepthPrepassFallback = true;
            Console.Error.WriteLine($"[render warning] FORWARD_DEPTH_PREPASS_FALLBACK: '{material}' requires the normal opaque pass ({reason}).");
        }
        return false;
    }
}
