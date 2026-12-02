using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _profileDepthPrepassViews =
        GpuProfileOutput.DirectoryPath is not null &&
        Environment.GetEnvironmentVariable("ENGINE_GPU_PROFILE_DEPTH_PREPASS_VIEWS") == "1";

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
            if (raster.DepthTest == false || raster.DepthWrite == false || raster.DepthCompare != ForwardDepthCompare.Less ||
                raster.StencilWrite || material.AlphaCutoff is not null || raster.ColorWrite == false)
                return false;
            var program = _materials[material.Id].Program;
            var package = program?.Package ?? _defaultMaterialPackage;
            if (package?.Fragment.SurfaceOutputs?.FragmentDepth is not null) return false;
            if (package is not null && MaterialShaderAuthoring.IsMasked(package.Fragment) &&
                (program is null || package.ColorDepthAsset is null || raster.UsesFacingNormals))
                return false;
        }
        return true;
    }
}
