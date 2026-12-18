using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private readonly bool _resizeCandidate;
    private readonly ForwardShaderPaths? _windowShaderPaths;
    private readonly string? _windowPipelineCacheDirectory;
    private (double Width, double Height)? _windowRenderScale;

    internal ForwardRenderer CreateWindowResizeCandidate(int width, int height)
    {
        Own();
        if (_frameRecorder is not null)
            throw new RenderContractException("FRAME_RECORDER_RESIZE_UNSUPPORTED", $"{_frameRecorder.DeviceRequest.Name}: the canvas follows the window; the engine output keeps its first size.");
        if (_windowShaderPaths is null || IsDeferred)
            throw new RenderContractException("GPU_PRESENT_RESIZE_PROFILE", "Live output replacement requires Windows Forward.");
        var settings = _pipelineSettings;
        var scale = _windowRenderScale;
        if (settings is not null)
        {
            scale ??= ((double)settings.RenderWidth / settings.OutputWidth, (double)settings.RenderHeight / settings.OutputHeight);
            settings = settings with
            {
                RenderWidth = (int)Math.Round(width * scale.Value.Width),
                RenderHeight = (int)Math.Round(height * scale.Value.Height),
                OutputWidth = width,
                OutputHeight = height
            };
        }
        var candidate = new ForwardRenderer(_windowShaderPaths, settings, _pipelinePaths, null, true, _profileInitialization,
            _windowPipelineCacheDirectory, _gpuFrameTimingDirectory, (width, height), this, resizeCandidate: true)
        { _windowRenderScale = scale, ProductGpuStatistics = ProductGpuStatistics };
        try
        {
            foreach (var (pass, uniforms) in _colorUniformValues) candidate.SetColorUniforms(pass, uniforms);
#if SHADER_DEVELOPMENT_WORKER
            candidate.DevelopmentMaterialNonfinite = DevelopmentMaterialNonfinite;
#endif
            return candidate;
        }
        catch { candidate.Dispose(); throw; }
    }

    private NativeImage? BorrowResizeImage(NativeImage? image)
        => _resizeCandidate && image is not null && _developmentBorrowedImages.Add(image) ? image : null;

    private NativeBuffer? BorrowResizeBuffer(string resource, ulong bytes)
        => _resizeCandidate && _developmentDonor?._resizedTargets?.ContainsKey(resource) != true &&
           _developmentDonor?._pipelineBuffers.GetValueOrDefault(resource) is { } buffer &&
           buffer.Bytes == bytes && buffer.Handle.Handle != 0 && _developmentBorrowedBuffers.Add(buffer) ? buffer : null;

    internal string[] ResolutionHistories()
        => _usesMotion ? [.. _colorHistories.Keys, "motion"] : [.. _colorHistories.Keys];

    internal void RestoreFixedInputsAfterResizeRejection()
    {
        // Fixed frame targets are produced again on the next draw. Force cached
        // writers to do the same and re-upload accepted CPU data texture values.
        if (_computeReuse.Count != 0) ResetComputeReuse("window-resize-rejected");
        foreach (var texture in _dataTextures) texture.SubmittedGeneration = 0;
        foreach (var target in _localShadowTargets.Values) target.States = null;
    }
}
