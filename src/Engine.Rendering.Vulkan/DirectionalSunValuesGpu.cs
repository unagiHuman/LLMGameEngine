using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Receipt for an explicit Sun transaction. Diagnostics include caller-owned dependency warnings.</summary>
public sealed record RenderDirectionalSunUpdateResult(long Revision, RenderingAuthoringDiagnostic[] Diagnostics);

public sealed unsafe partial class ForwardRenderer
{
    private sealed record SunBufferWrite(NativeBuffer Buffer, ulong Offset, byte[] Before, byte[] After);
    private sealed record SunMaterialWrite(MaterialTarget Target, MaterialProgramBinding Binding, byte[] Shadow, byte[]? Lights);
    private sealed record SunUniformWrite(string Id, float[] Values, Dictionary<string,float[]> Owned);

    // Internal fault injection is used only by the pipeline probe, after an actual write.
    internal Action<int>? DirectionalSunWriteFaultForTests;

    private void ValidateSunBinding(MaterialProgramBinding binding, RenderDirectionalSunValues values)
    {
        var sun=binding.Lighting?.Lights.SingleOrDefault(l=>l.Id==values.Sun.Id);
        if(sun is null)return;
        if(!binding.Shadows.Values.Any(s=>s.Id==values.Shadow.Id))throw new RenderContractException("RENDER_SUN_UNBOUND_LIGHT");
        if(sun.Type!=RenderLightType.Directional||!sun.CastShadow||sun.LinearColor!=values.Sun.LinearColor||sun.Intensity!=values.Sun.Intensity)
            throw new RenderContractException("RENDER_SUN_LIGHT_VALUES_UNSUPPORTED");
    }

    /// <summary>Atomically update one Forward material-owned Sun, its named shadow and optional complete Color/Compute pass uniforms.
    /// Deferred, standalone lighting owners and other independently owned matching lights are rejected. Untracked author graph
    /// dependencies are reported as a warning; the caller must update or account for them explicitly.</summary>
    public RenderingAuthoringDiagnostic[] SetDirectionalSunValues(RenderDirectionalSunValues values,ForwardFrameInput frame,
        IReadOnlyDictionary<string,IReadOnlyDictionary<string,float[]>>? passUniforms=null)
    {
        Own();ArgumentNullException.ThrowIfNull(values);ArgumentNullException.ThrowIfNull(frame);
        if(_recordingGpuFrame is not null)throw new RenderContractException("RENDER_SUN_FRAME_RECORDING");
        if(IsDeferred)throw new RenderContractException("RENDER_SUN_DEFERRED_UNSUPPORTED");
        var next=values.Shadow;
        if(_gBufferLighting.Values.Any(t=>!IsConfiguredLightingTarget(t)&&t.DeclaredShadows.Values.Any(s=>s.Id==next.Id)))
            throw new RenderContractException("RENDER_SUN_STANDALONE_UNSUPPORTED");
        var declared=DeclaredDirectionalShadow(next.Id,"RENDER_SHADOW_ID");
        var accepted=_directionalShadowValues.GetValueOrDefault(next.Id)??declared;
        if(!ReferenceEquals(values.Owner,declared)&&!ReferenceEquals(values.Owner,accepted))throw new RenderContractException("RENDER_SUN_OWNER");
        if(!declared.HasSameSunResourceShape(next))throw new RenderContractException("RENDER_SHADOW_VALUES_LAYOUT");
        if(_materialProgramLibrary is null||!_materialProgramLibrary.DeclaredShadows.ContainsKey(next.Id)||!_directionalShadows.ContainsKey(next.Id))
            throw new RenderContractException("RENDER_SUN_OWNER_UNSUPPORTED");
        var copied=CopyInput(frame);ForwardFrameValidation.Validate(copied);
        if(copied.Scene.Camera.DirectionToLight!=values.Sun.DirectionToLight)throw new RenderContractException("RENDER_SUN_CAMERA_DIRECTION");
        foreach(var binding in _materialProgramLibrary.Defaults.Values)ValidateSunBinding(binding,values);
        foreach(var binding in _materials.Values.Select(t=>t.Binding).Where(b=>b is not null))ValidateSunBinding(binding!,values);
        foreach(var binding in copied.Scene.Materials.Select(m=>m.ProgramBinding).Where(b=>b is not null))ValidateSunBinding(binding!,values);
        if(!_materials.Values.Any(t=>t.Binding?.Lighting?.Lights.Any(l=>l.Id==values.Sun.Id)==true))
            throw new RenderContractException("RENDER_SUN_LIGHT_NOT_ACTIVE");
        ValidateMaterialPrograms(copied.Scene,next);_=ValidateColorView(copied.Scene.Camera);ValidateMotionInput(copied);
        ValidateSceneCapacity(copied.Scene);ValidateDirectionalShadowScene(next,copied.Scene);
        if(_pipelineRetainedInput is{} retained)ValidateSameAssets(retained.Scene,copied.Scene,next);
        if(_developmentInput is not null){if(copied.Binding.RenderEpoch!=_developmentEpoch||copied.Binding.AssetHash!=_developmentManifest)throw new RenderContractException("RELOAD_BINDING_EPOCH");ValidateSameAssets(_developmentInput.Scene,copied.Scene,next);}
        long revision=checked(_directionalShadowValueRevisions.GetValueOrDefault(next.Id,1)+1);
        var uniforms=new Dictionary<string,SunUniformWrite>(StringComparer.Ordinal);
        foreach(var pair in passUniforms??new Dictionary<string,IReadOnlyDictionary<string,float[]>>())
        {
            var pass=FindUniformPass(pair.Key,allowUserPrefix:true);var (packed,owned)=ColorPipelineBuilder.ValidateUniforms(pass.Shader!.Program,pair.Value);
            if(!uniforms.TryAdd(pass.Id,new(pass.Id,packed,owned)))throw new RenderContractException("RENDER_SUN_UNIFORM_DUPLICATE");
        }
        var pendingUniforms=uniforms.ToDictionary(p=>p.Key,p=>p.Value.Owned,StringComparer.Ordinal);
        var nextLibrary=ExportMaterialProgramsCore(next);var nextPlan=ExportColorPipelineCore(next,pendingUniforms);
        RenderingAuthoringDiagnostic[] diagnostics=[new RenderingAuthoringDiagnostic("RENDER_SUN_DEPENDENCIES_UNVERIFIED","warning","Independent author graph values may also depend on the Sun.",next.Id,null,null,null,null,"Supply dependent pass uniforms and update or review all other author-owned values.",[],null,null)];
        var materials=_materials.Values.Where(t=>t.Binding?.Shadows.Values.Any(s=>s.Id==next.Id)==true).Select(t=>
        {
            var old=t.Binding!;var binding=CurrentMaterialShadowBinding(old,next);var program=t.Program??throw new RenderContractException("MATERIAL_PROGRAM_BINDING");
            MaterialShaderAuthoring.ValidateBinding(program.Package.Fragment,binding);
            return new SunMaterialWrite(t,binding,MaterialShaderAuthoring.ShadowData(program.Package.Fragment,binding),binding.Lighting?.ExportBuffer());
        }).ToArray();
        var writes=new List<SunBufferWrite>();
        void Add(NativeBuffer? buffer,ulong offset,byte[] before,byte[] after)
        {ValidateShadowWrite(buffer,before,offset);ValidateShadowWrite(buffer,after,offset);if(before.Length!=after.Length)throw new RenderContractException("GPU_BUFFER_BOUNDS");writes.Add(new(buffer!,offset,before,after));}
        foreach(var item in materials)
        {
            var old=item.Target.Binding!;var program=item.Target.Program!.Package.Fragment;
            Add(item.Target.ProgramShadow,0,MaterialShaderAuthoring.ShadowData(program,old),item.Shadow);
            if(item.Target.ProgramLights is not null)Add(item.Target.ProgramLights,0,old.Lighting!.ExportBuffer(),item.Lights!);
        }
        foreach(var pass in (_pipelinePaths?.ColorPipeline?.Passes??[]).Where(p=>p.Samples.Values.Any(s=>s.ShadowProducer?.Id==next.Id)))
        {
            var source=pass.Samples.Values.Single(s=>s.ShadowProducer is not null).ShadowProducer!;
            ulong offset=checked((ulong)(pass.UniformValues.Length+pass.Samples.Count*16+RenderViewInputs.RequiredUniformFloatCount(pass.Shader!.Program))*4);
            Add(_pipelineBuffers[ColorUniformId(pass.Id)],offset,MaterialShaderAuthoring.ShadowMetadata(CurrentDirectionalShadow(source)),MaterialShaderAuthoring.ShadowMetadata(next));
        }
        foreach(var uniform in uniforms.Values)
        {
            var old=_uniformPreparation[uniform.Id].PackedValues;
            Add(_pipelineBuffers[ColorUniformId(uniform.Id)],0,MemoryMarshal.AsBytes(old.AsSpan()).ToArray(),MemoryMarshal.AsBytes(uniform.Values.AsSpan()).ToArray());
        }
        ForwardFrameInput? development=_developmentInput is null?null:_developmentInput with{Scene=_developmentInput.Scene with{Materials=_developmentInput.Scene.Materials.Select(m=>m.ProgramBinding is null?m:m with{ProgramBinding=CurrentMaterialShadowBinding(m.ProgramBinding,next)}).ToArray()}};
        var shadowTargets=_directionalShadows.Values.Where(t=>t.Definition.Id==next.Id).ToArray();
        _=nextLibrary;_directionalShadowValues.EnsureCapacity(_directionalShadowValues.Count+1);_directionalShadowValueRevisions.EnsureCapacity(_directionalShadowValueRevisions.Count+1);_directionalSunValues.EnsureCapacity(_directionalSunValues.Count+1);
        Wait();int attempted=0;
        try{foreach(var write in writes){attempted++;Write(write.Buffer,write.After,write.Offset);DirectionalSunWriteFaultForTests?.Invoke(attempted);}}
        catch(Exception failure)
        {
            try{for(int i=attempted-1;i>=0;i--)Write(writes[i].Buffer,writes[i].Before,writes[i].Offset);}
            catch(Exception rollback){Poison("Directional Sun rollback failed: "+rollback.Message);throw new AggregateException(failure,rollback);}
            throw;
        }
        _directionalShadowValues[next.Id]=next;_directionalShadowValueRevisions[next.Id]=revision;_directionalSunValues.Add(next.Id);_directionalShadowComposition=nextPlan.Composition;
        foreach(var target in shadowTargets)target.Definition=next;
        foreach(var item in materials){item.Target.Binding=item.Binding;item.Target.ValueHash=item.Binding.ContentSha256;item.Target.UniformWrites++;}
        foreach(var uniform in uniforms.Values){_uniformPreparation[uniform.Id].CommitPublic(uniform.Values,uniform.Owned);_colorUniformValues[uniform.Id]=uniform.Owned;ComputeReuseUniformsChanged(uniform.Id,uniform.Values);_uniformPublicUpdates++;}
        _developmentInput=development;_developmentFrame=null;_preparedPreview=null;_pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;_pipelineFrameAvailable=false;
        return diagnostics;
    }
}

public sealed partial class PipelineDevelopmentSession
{
    /// <summary>Apply one validated Forward Sun transaction at the expected revision.</summary>
    public RenderDirectionalSunUpdateResult SetDirectionalSunValues(long expectedRevision,RenderDirectionalSunValues values,RenderSceneFrame frame,
        IReadOnlyDictionary<string,IReadOnlyDictionary<string,float[]>>? passUniforms=null)
    {
        Own();if(expectedRevision!=Revision)throw new RenderContractException("PIPELINE_REVISION_CONFLICT");
        ArgumentNullException.ThrowIfNull(values);ArgumentNullException.ThrowIfNull(frame);long nextRevision=checked(Revision+1);
        ForwardRenderer.ValidateCompositionFrame(current.ExportColorPipeline(),frame,values.Shadow.SceneId);
        var diagnostics=current.SetDirectionalSunValues(values,frame.ToForwardFrameInput(),passUniforms);Revision=nextRevision;return new(Revision,diagnostics);
    }
    internal void SetDirectionalSunWriteFaultForTests(Action<int>? fault){Own();current.DirectionalSunWriteFaultForTests=fault;}
}

public sealed partial class RenderAuthoringJob
{
    /// <summary>Apply one explicit Sun/light/shadow transaction without Cook or native replacement.</summary>
    public RenderDirectionalSunUpdateResult SetDirectionalSunValues(PipelineDevelopmentSession session,long expectedRevision,RenderDirectionalSunValues values,RenderSceneFrame frame,
        IReadOnlyDictionary<string,IReadOnlyDictionary<string,float[]>>? passUniforms=null)
    {Own();return session.SetDirectionalSunValues(expectedRevision,values,frame,passUniforms);}
}
