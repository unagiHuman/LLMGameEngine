using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _profileDepthPrepassViews =
        GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_DEPTH_PREPASS_VIEWS") == "1";
    private bool _reportedDepthPrepassFallback;

    private bool UseColorDepthPrepass(ForwardFrameInput input, bool outputViewport)
    {
        if (!input.DepthPrepass || IsDeferred || UsesForwardSurfaceData || outputViewport || _recordingCubeFace ||
            _recordingRenderView is not null && !_profileDepthPrepassViews ||
            _gpuProfileActive && _profileColorExperiment is not null)
            return false;

        // An opaque draw with custom depth ordering or a missing coverage program can
        // affect other draws, so fall back for the entire opaque queue.
        foreach (var material in input.Scene.Materials)
        {
            if (material.Blend != ForwardMaterialBlend.Opaque || material.PbrMaps?.UsesTransmission == true) continue;
            var raster = material.RasterState;
            if (raster.DepthTest == false || raster.DepthWrite == false || raster.DepthCompare != ForwardDepthCompare.Less)
                return ReportDepthPrepassFallback(material.Id, "custom depth state");
            if (raster.StencilWrite || raster.ColorWrite == false)
                return ReportDepthPrepassFallback(material.Id, "stencil writes or disabled color writes");
            if (material.AlphaCutoff is not null)
                return ReportDepthPrepassFallback(material.Id, "standard alpha cutoff");
            var program = _materials[material.Id].Program;
            var package = program?.Package ?? _defaultMaterialPackage;
            if (package?.Fragment.SurfaceOutputs?.FragmentDepth is not null)
                return ReportDepthPrepassFallback(material.Id, "authored fragment depth");
            if (package is not null && MaterialShaderAuthoring.IsMasked(package.Fragment) &&
                (program is null || package.ColorDepthAsset is null || raster.UsesFacingNormals))
                return ReportDepthPrepassFallback(material.Id, "cutout without compatible depth coverage");
        }
        return true;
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
