using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private void RefreshSceneBufferDescriptors()
    {
#if SHADER_DEVELOPMENT_WORKER
        if (_productPacingOutputPack is { } pack) WriteEffectDescriptors(pack, _productPacingOutputPackSet);
#endif
        foreach(var step in _effectSteps)
        {
            if(_effectSets.TryGetValue(step.Id,out var set))WriteEffectDescriptors(step,set);
            foreach(var slot in _gpuFrames)if(slot.EffectSets.TryGetValue(step.Id,out var frameSet))WriteEffectDescriptors(step,frameSet);
        }
    }
    private long RetainedSceneNativeBytes() =>
        checked(_meshes.Values.Sum(m => (long)m.VertexBytes.Length + m.IndexBytes.Length + m.TangentBytes.Length) +
            _materials.Values.Sum(m => (long)m.LogicalBytes));

    private long PipelineSceneCapacity(ForwardScene scene) => scene.DeviceBudget is null
        // Neither cache removes or renames an installed key during the owner's lifetime.
        ? ((long)_meshes.Count << 32) | (uint)_materials.Count
        : RetainedSceneNativeBytes();

    private void ValidateSceneCapacity(ForwardScene scene, long? checkedInputBytes = null, long? checkedNativeBytes = null)
    {
        if(scene.DeviceBudget is null)
        {
            if(_meshes.Keys.Concat(scene.Meshes.Select(m=>m.Id)).Distinct(StringComparer.Ordinal).Count()>128||_materials.Keys.Concat(scene.Materials.Select(m=>m.Id)).Distinct(StringComparer.Ordinal).Count()>128)throw new RenderContractException("GPU_CACHE_CAPACITY");
            return;
        }
        var policy=ActiveDeviceBudget??throw RenderBudgetPipelineDiagnostics.PipelineRequired("SCENE_DEVICE_BUDGET_PIPELINE_REQUIRED",RenderBudgetPipelineDiagnostics.DescribeScene(scene));
        long inputBytes = checkedInputBytes ?? RenderSceneBudget.InputBytes(scene);
        policy.ValidateInput(inputBytes);
        // 失敗候補がcacheやHistoryを変更する前に、保持中のpayloadと候補を保守的に検査する。
        long retained=checkedNativeBytes??RetainedSceneNativeBytes();
        long needed=checked(retained+inputBytes);
        if(needed>policy.NativeBytes)throw new RenderContractException("DEVICE_BUDGET_LOGICAL",$"Scene/cache必要量={needed} byte、予算={policy.NativeBytes} byte");
        foreach(var material in scene.Materials)
        {
            if(material.BaseTexture is{} texture)ValidateSceneTexture(texture.Width,texture.Height,false);
            if(material.ProgramBinding is{} binding){foreach(var t in binding.Textures.Values)ValidateSceneTexture(t.Width,t.Height,false);foreach(var c in binding.Cubes.Values)ValidateSceneTexture(c.Size,c.Size,true);}
        }
        ulong motion=checked((ulong)(RenderMotionTable.HeaderFloatCount+(long)scene.Instances.Length*RenderMotionTable.ObjectFloatCount+RenderMotionTable.PreviousViewRayTailFloatCount)*4);
        if(_usesMotion&&motion>_deviceLimits.MaxStorageBufferRange)throw new RenderContractException("DEVICE_STORAGE_BUFFER_RANGE",$"Motion必要量={motion} byte、device上限={_deviceLimits.MaxStorageBufferRange} byte");
    }
    private void ValidateSceneTexture(int width,int height,bool cube)
    {
        uint limit=cube?_deviceLimits.MaxImageDimensionCube:_deviceLimits.MaxImageDimension2D;
        if(width>limit||height>limit)throw new RenderContractException("DEVICE_IMAGE_DIMENSION",$"必要寸法={width}x{height}、device上限={limit}、cube={cube}");
    }
    private void EnsureSceneBufferCapacity(ForwardScene scene,int count)
    {
        int bytes=checked(count*160);
        if(bytes<=_instanceBytes.Length)return;
        if (scene.DeviceBudget is null || ActiveDeviceBudget is null)
            throw new RenderContractException("SCENE_BOUNDS",
                $"Scene instance upload: instances={count}, buffer capacity={_instanceBytes.Length / 160}. Reduce the instance count or supply both a scene RenderBudgetPolicy and a compatible DeviceBudget pipeline. {RenderBudgetPipelineDiagnostics.SkeletonDeclaration}");
#if SHADER_DEVELOPMENT_WORKER
        bool borrowed = _developmentDonor is not null && _developmentBorrowedBuffers.Contains(_instances);
        if (borrowed && _instances.Bytes >= (ulong)bytes)
        {
            var staging = new byte[bytes];
            BudgetManagedFrameScratchDelta(bytes - _instanceBytes.Length);
            _instanceBytes = staging;
            return;
        }
#endif
        var role = _gpuProfileLocalInstanceRows && _gpuPresentation && !IsDeferred && _recordingGpuFrame is null
            ? BufferMemoryRole.LargeInstanceRows : BufferMemoryRole.CpuMapped;
        var candidate=Buffer((ulong)bytes,BufferUsageFlags.VertexBufferBit,role);
        try
        {
            var staging = new byte[bytes];
            BudgetManagedFrameScratchDelta(bytes - _instanceBytes.Length);
            var old = _instances;
            _instances = candidate;
            _instanceBytes = staging;
            Free(old);
#if SHADER_DEVELOPMENT_WORKER
            if (borrowed)
            {
                _uploadedInstancePayload = null;
                _developmentReusedInstanceBuffers--;
            }
#endif
        }
        catch{Free(candidate);throw;}
    }
    private void EnsureUiBufferCapacity(int count)
    {
        int bytes=checked(count*6*24);if(bytes<=_uiBytes.Length)return;
        if (ActiveDeviceBudget is null)
            throw new RenderContractException("FRAME_PROFILE",
                $"Forward color UI quads={count}, buffer capacity={_uiBytes.Length / (6 * 24)}. Reduce the quad count or use a compatible DeviceBudget pipeline. {RenderBudgetPipelineDiagnostics.SkeletonDeclaration}");
        var candidate=Buffer((ulong)bytes,BufferUsageFlags.VertexBufferBit);
        try{var staging=new byte[bytes];BudgetManagedFrameScratchDelta(bytes-_uiBytes.Length);var old=_ui;_ui=candidate;_uiBytes=staging;Free(old);}
        catch{Free(candidate);throw;}
    }
}
