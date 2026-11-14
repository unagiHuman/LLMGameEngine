#if SHADER_DEVELOPMENT_WORKER
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>An owned, single-use development candidate; Ready does not mean installed or presented.</summary>
public sealed class BackgroundColorShaderCandidate
{
    internal readonly string DeviceGeneration, PassId, ShaderKey, Validator;
    internal readonly ColorPipelinePlan Plan;
    internal readonly Task<BackgroundColorPipelineResult> Work;
    internal BackgroundColorShaderCandidate(string generation, string pass, string key, string validator,
        ColorPipelinePlan plan, Task<BackgroundColorPipelineResult> work)
    { DeviceGeneration=generation; PassId=pass; ShaderKey=key; Validator=validator; Plan=plan; Work=work; }
    public Task Ready => Work;
}
internal sealed record BackgroundColorPipelineResult(Result Status, string Operation, Pipeline Pipeline);

public sealed unsafe partial class ForwardRenderer
{
    private BackgroundColorShaderCandidate? _backgroundColor;

    internal int ShaderDevelopmentSubmissionCount() { Own(); return _submissions.Count; }

    public BackgroundColorShaderCandidate BeginBackgroundColorShader(ColorPipelinePlan candidate, string validator,
        string expectedPass, string expectedKey)
    {
        Own(); ArgumentNullException.ThrowIfNull(candidate); ArgumentException.ThrowIfNullOrWhiteSpace(validator);
        if (_backgroundColor is not null || _backgroundMaterial is not null || _backgroundBoundMaterial is not null) throw new RenderContractException("SHADER_DEV_PIPELINE_BUSY");
        if (_gpuFrames.Count != 0 || _recordingGpuFrame is not null) throw new RenderContractException("COLOR_SHADER_REPLACEMENT_GPU1_REQUIRED");
        var current = _pipelinePaths?.ColorPipeline ?? throw new RenderContractException("COLOR_SHADER_REPLACEMENT_PLAN_REQUIRED");
        var comparison = ColorShaderReplacement.Compare(current, candidate);
        string? actualPass=comparison.PassId,actualKey=comparison.CandidateShaderCacheKey;
        if (!comparison.Compatible)
        {
            if(comparison.Code!="COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED")throw new RenderContractException(comparison.Code);
            var shape=DevelopmentColorShapeAnalysis.Inspect(current,candidate,(int)_renderWidth,(int)_renderHeight);
            actualPass=shape.PassId;actualKey=candidate.Passes.Single(p=>p.Id==actualPass).Shader!.Manifest.CacheKey;
        }
        if (actualPass != expectedPass || actualKey != expectedKey)
            throw new RenderContractException("COLOR_SHADER_REPLACEMENT_EXPECTED_CANDIDATE_MISMATCH");
        var pass = candidate.Passes.Single(p => p.Id == expectedPass);
        var asset = pass.Shader!.Asset(); ValidateModuleWorkgroup(asset);
        PipelineLayout layout = _colorLayouts.GetValueOrDefault(expectedPass, _effectLayout);
        var work = Task.Run(() => CreateBackgroundColorPipeline(asset, layout));
        return _backgroundColor = new(_deviceGeneration, expectedPass, expectedKey, Path.GetFullPath(validator), candidate, work);
    }

    private BackgroundColorPipelineResult CreateBackgroundColorPipeline(SpirvAsset asset, PipelineLayout layout)
    {
        ShaderModule module = default; Pipeline pipeline = default;
        try
        {
            fixed (uint* words = asset.Words)
            {
                var shader = new ShaderModuleCreateInfo { SType=StructureType.ShaderModuleCreateInfo,
                    CodeSize=(nuint)(asset.Words.Length*4), PCode=words };
                Result result = _vk.CreateShaderModule(_device, in shader, null, out module);
                if (module.Handle != 0) Created();
                if (result != Result.Success) return new(result, "CreateModule", default);
            }
            byte* entry = stackalloc byte[] { 109, 97, 105, 110, 0 };
            var create = new ComputePipelineCreateInfo { SType=StructureType.ComputePipelineCreateInfo,
                Layout=layout, BasePipelineIndex=-1, Stage=new() { SType=StructureType.PipelineShaderStageCreateInfo,
                    Stage=ShaderStageFlags.ComputeBit, Module=module, PName=entry } };
            // Do not share the renderer's externally synchronized driver cache with the owner.
            Result status = _vk.CreateComputePipelines(_device, default, 1, in create, null, out pipeline);
            if (pipeline.Handle != 0) Created();
            return new(status, "CreateReplacementColorPipeline", pipeline);
        }
        catch { if (pipeline.Handle != 0) { _vk.DestroyPipeline(_device, pipeline, null); Destroyed(); } throw; }
        finally { if (module.Handle != 0) { _vk.DestroyShaderModule(_device, module, null); Destroyed(); } }
    }

    public ColorShaderReplacementResult FinishBackgroundColorShader(BackgroundColorShaderCandidate candidate)
    {
        Own(); ArgumentNullException.ThrowIfNull(candidate);
        if (!ReferenceEquals(candidate, _backgroundColor) || candidate.DeviceGeneration != _deviceGeneration)
            throw new RenderContractException("SHADER_DEV_PIPELINE_OWNER");
        if (!candidate.Work.IsCompleted) throw new RenderContractException("SHADER_DEV_PIPELINE_PENDING");
        _backgroundColor = null; Pipeline staged = default;
        try
        {
            var result = candidate.Work.GetAwaiter().GetResult(); staged = result.Pipeline;
            CandidateCheck(result.Status, result.Operation);
            return TryReplaceColorShaderCore(candidate.Plan, candidate.Validator, candidate.PassId, candidate.ShaderKey, ref staged);
        }
        finally
        {
            if (staged.Handle != 0) { if (_poisoned) _reloadPipelineQuarantine.Add(staged); else FreePipeline(staged); }
        }
    }

    public void DiscardBackgroundColorShader(BackgroundColorShaderCandidate candidate)
    {
        Own();
        if (!ReferenceEquals(candidate, _backgroundColor)) throw new RenderContractException("SHADER_DEV_PIPELINE_OWNER");
        if (!candidate.Work.IsCompleted) throw new RenderContractException("SHADER_DEV_PIPELINE_PENDING");
        DisposeBackgroundColorPipeline();
    }

    private void DisposeBackgroundColorPipeline()
    {
        if (_backgroundColor is not { } candidate) return;
        if (_ownerThread != Environment.CurrentManagedThreadId) throw new RenderContractException("RENDER_THREAD");
        _backgroundColor = null;
        try { var result = candidate.Work.GetAwaiter().GetResult(); if (result.Pipeline.Handle != 0) FreePipeline(result.Pipeline); }
        catch { /* Native work has finished; ordinary device teardown remains responsible for the device. */ }
    }
}
#endif
