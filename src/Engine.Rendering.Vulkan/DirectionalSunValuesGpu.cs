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
    /// Standalone lighting owners and other independently owned matching lights are rejected. Untracked author graph
    /// dependencies are reported as a warning; the caller must update or account for them explicitly.</summary>
    public RenderingAuthoringDiagnostic[] SetDirectionalSunValues(RenderDirectionalSunValues values,ForwardFrameInput frame,
        IReadOnlyDictionary<string,IReadOnlyDictionary<string,float[]>>? passUniforms=null)
        =>SetDirectionalSunValues(values,frame,null,passUniforms);

    /// <summary>Apply a complete Deferred lighting closure together with the Sun and named shadow.</summary>
    public RenderingAuthoringDiagnostic[] SetDirectionalSunValues(RenderDirectionalSunValues values,ForwardFrameInput frame,
        RenderDirectionalSunDeferredValues? deferred,IReadOnlyDictionary<string,IReadOnlyDictionary<string,float[]>>? passUniforms)
    {
        Own();ArgumentNullException.ThrowIfNull(values);ArgumentNullException.ThrowIfNull(frame);
        if(_recordingGpuFrame is not null)throw new RenderContractException("RENDER_SUN_FRAME_RECORDING");
        var next=values.Shadow;
        if(_gBufferLighting.Values.Any(t=>!IsConfiguredLightingTarget(t)&&t.DeclaredShadows.Values.Any(s=>s.Id==next.Id)))
            throw new RenderContractException("RENDER_SUN_STANDALONE_UNSUPPORTED");
        var declared=DeclaredDirectionalShadow(next.Id,"RENDER_SHADOW_ID");
        var accepted=_directionalShadowValues.GetValueOrDefault(next.Id)??declared;
        if(!ReferenceEquals(values.Owner,declared)&&!ReferenceEquals(values.Owner,accepted))throw new RenderContractException("RENDER_SUN_OWNER");
        if(!declared.HasSameSunResourceShape(next))throw new RenderContractException("RENDER_SHADOW_VALUES_LAYOUT");
        bool materialOwner=_materialProgramLibrary?.DeclaredShadows.ContainsKey(next.Id)==true&&_directionalShadows.ContainsKey(next.Id);
        bool deferredOwner=IsDeferred&&_gBufferLighting.Values.Any(t=>IsConfiguredLightingTarget(t)&&t.Binding.Shadows.Values.Any(s=>s.Id==next.Id));
        if(!materialOwner&&!deferredOwner)
            throw new RenderContractException("RENDER_SUN_OWNER_UNSUPPORTED");
        if(deferredOwner&&deferred is null)throw new RenderContractException("RENDER_SUN_DEFERRED_BINDING_REQUIRED");
        var copied=CopyInput(frame);ForwardFrameValidation.Validate(copied);
        if(copied.Scene.Camera.DirectionToLight!=values.Sun.DirectionToLight)throw new RenderContractException("RENDER_SUN_CAMERA_DIRECTION");
        if(_materialProgramLibrary is not null)foreach(var binding in _materialProgramLibrary.Defaults.Values)ValidateSunBinding(binding,values);
        foreach(var binding in _materials.Values.Select(t=>t.Binding).Where(b=>b is not null))ValidateSunBinding(binding!,values);
        foreach(var binding in copied.Scene.Materials.Select(m=>m.ProgramBinding).Where(b=>b is not null))ValidateSunBinding(binding!,values);
        if(!_materials.Values.Any(t=>t.Binding?.Lighting?.Lights.Any(l=>l.Id==values.Sun.Id)==true)
            &&!_gBufferLighting.Values.Any(t=>IsConfiguredLightingTarget(t)&&t.Binding.Lighting?.Lights.Any(l=>l.Id==values.Sun.Id)==true))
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
        var deferredWrites=new List<LightingValueWrite>();
        var pendingLighting=new Dictionary<string,RenderGBufferLightingBinding>(StringComparer.Ordinal);
        void PrepareLighting(GBufferLightingTarget target,RenderGBufferLightingDefinition definition)
        {
            ArgumentNullException.ThrowIfNull(definition);
            if(definition.Program.IrSha256!=target.Package.Program.IrSha256||definition.Layout.ContentSha256!=target.Package.Layout.ContentSha256)
                throw new RenderContractException("DEFERRED_PARAMETER_PROGRAM: "+target.Handle.Id);
            var old=target.Binding;var binding=definition.Binding;
            if(binding.WithShadows(old.Shadows).StaticContentSha256!=old.StaticContentSha256)
                throw new RenderContractException("GBUFFER_LIGHTING_RESOURCE_CANDIDATE_REQUIRED: "+target.Handle.Id);
            if(old.Shadows.Count!=binding.Shadows.Count||old.Shadows.Any(p=>!binding.Shadows.TryGetValue(p.Key,out var s)
                ||(p.Value.Id==next.Id?s.ContentSha256!=next.ContentSha256:s.ContentSha256!=p.Value.ContentSha256)))
                throw new RenderContractException("RENDER_SUN_DEFERRED_BINDING_REQUIRED");
            var before=old.Lighting?.Lights??[];var after=binding.Lighting?.Lights??[];
            if(before.Length!=after.Length)throw new RenderContractException("RENDER_LIGHT_BINDING_SHAPE");
            if(before.Any(l=>l.Id==values.Sun.Id)&&!old.Shadows.Values.Any(s=>s.Id==next.Id))
                throw new RenderContractException("RENDER_SUN_UNBOUND_LIGHT");
            for(int i=0;i<before.Length;i++)
            {
                var a=before[i];var b=after[i];
                if(a.Id!=b.Id||a.Type!=b.Type||a.CastShadow!=b.CastShadow)throw new RenderContractException("RENDER_LIGHT_BINDING_SHAPE");
                if(a.Position!=b.Position||a.LinearColor!=b.LinearColor||a.Intensity!=b.Intensity||a.Range!=b.Range||a.InnerRadians!=b.InnerRadians||a.OuterRadians!=b.OuterRadians
                    ||(a.Id==values.Sun.Id?b.Direction!=values.Sun.Direction:a.Direction!=b.Direction))
                    throw new RenderContractException("RENDER_SUN_LIGHT_VALUES_UNSUPPORTED");
                if(a.Id==values.Sun.Id&&(a.LinearColor!=values.Sun.LinearColor||(a.Intensity!=0&&a.Intensity!=values.Sun.Intensity)))
                    throw new RenderContractException("RENDER_SUN_LIGHT_VALUES_UNSUPPORTED");
            }
            // CloudGroundShadowAuthoring emits a named Geometry map and a separate Sun/radiance
            // uniform. Do not accept a hand-built definition that moves the bound Light/Shadow
            // but leaves this known cloud dependency behind. Other author graphs remain warned.
            if(target.Package.Program.NativeFunctions.Any(f=>f.Name=="cloudGroundDensityQuery"))
            {
                var cloudMaps=binding.Shadows.Where(p=>p.Value.Id==next.Id&&p.Key.EndsWith("Geometry",StringComparison.Ordinal)).ToArray();
                if(cloudMaps.Length==0)throw new RenderContractException("RENDER_SUN_CLOUD_BINDING_REQUIRED");
                var fields=binding.Uniforms;var radiance=values.Sun.LinearColor*values.Sun.Intensity;
                static bool Same(float a,float b)=>BitConverter.SingleToInt32Bits(a)==BitConverter.SingleToInt32Bits(b);
                foreach(var map in cloudMaps)
                {
                    var prefix=map.Key[..^"Geometry".Length];
                    if(!fields.TryGetValue(prefix+"Sun",out var sun)||sun.Length!=3||!Same(sun[0],values.Sun.Direction.X)||!Same(sun[1],values.Sun.Direction.Y)||!Same(sun[2],values.Sun.Direction.Z))
                        throw new RenderContractException("CLOUD_GROUND_SUN_DIRECTION");
                    if(!fields.TryGetValue(prefix+"Radiance",out var color)||color.Length!=3||!Same(color[0],radiance.X)||!Same(color[1],radiance.Y)||!Same(color[2],radiance.Z))
                        throw new RenderContractException("CLOUD_GROUND_SOLAR_RADIANCE");
                    float[] Field(string suffix,int width)
                    {if(!fields.TryGetValue(prefix+suffix,out var data)||data.Length!=width)throw new RenderContractException("RENDER_SUN_CLOUD_BINDING_REQUIRED");return data;}
                    System.Numerics.Vector3 Vector(string suffix){var data=Field(suffix,3);return new(data[0],data[1],data[2]);}
                    var cloud=new VolumetricCloudParameters{LayerMinimum=Vector("Minimum"),LayerMaximum=Vector("Maximum"),ExtinctionPerWorldUnit=Vector("Extinction"),
                        SunDirection=new(sun[0],sun[1],sun[2]),Coverage=Field("Coverage",1)[0],DetailFrequency=Field("Frequency",1)[0],DensityOffset=Vector("Offset")};
                    if(binding.Lighting is null)throw new RenderContractException("RENDER_SUN_CLOUD_BINDING_REQUIRED");
                    _=CloudGroundShadowAuthoring.ValidateSource(binding.Lighting.WithLight(values.Sun),values.Sun.Id,cloud,map.Value);
                }
            }
            ValidateGBufferLightingBinding(target.Source,target.Package,binding);
            byte[] Parameters(RenderGBufferLightingBinding b)=>GBufferLightingShaderAuthoring.UniformData(target.Package.Program,b);
            byte[] Lights(RenderGBufferLightingBinding b)=>target.Lights is null?[]:b.Lighting!.ExportBuffer();
            byte[] Shadow(RenderGBufferLightingBinding b)=>target.ShadowParameters is null?[]:GBufferLightingShaderAuthoring.ShadowData(target.Package.Program,b);
            deferredWrites.Add(new(target,binding,Parameters(binding),Lights(binding),Shadow(binding),Parameters(old),Lights(old),Shadow(old)));
            pendingLighting.Add(target.Handle.Id,binding);
        }
        if(deferred is not null)
        {
            if(deferred.Main is not null)PrepareLighting(GBufferLighting(_deferredLighting??throw new RenderContractException("DEFERRED_NOT_CONFIGURED")),deferred.Main);
            foreach(var pair in deferred.Outputs.OrderBy(p=>p.Key,StringComparer.Ordinal))PrepareLighting(GBufferLighting(DeferredOutput(pair.Key)),pair.Value);
            foreach(var pair in deferred.Layers.OrderBy(p=>p.Key,StringComparer.Ordinal))PrepareLighting(GBufferLighting(DeferredLayer(pair.Key).Lighting),pair.Value);
        }
        foreach(var target in _gBufferLighting.Values.Where(IsConfiguredLightingTarget))
            if((target.Binding.Shadows.Values.Any(s=>s.Id==next.Id)||target.Binding.Lighting?.Lights.Any(l=>l.Id==values.Sun.Id)==true)
                &&!pendingLighting.ContainsKey(target.Handle.Id))throw new RenderContractException("RENDER_SUN_DEFERRED_BINDING_REQUIRED");
        var nextLibrary=ExportMaterialProgramsCore(next);var nextPlan=ExportColorPipelineCore(next,pendingUniforms,pendingLighting);
        RenderingAuthoringDiagnostic[] diagnostics=[new RenderingAuthoringDiagnostic("RENDER_SUN_DEPENDENCIES_UNVERIFIED","warning","Independent author graph values may also depend on the Sun.",next.Id,null,null,null,null,"Supply dependent pass uniforms and update or review all other author-owned values.",[],null,null)];
        var materials=_materials.Values.Where(t=>t.Binding?.Shadows.Values.Any(s=>s.Id==next.Id)==true).Select(t=>
        {
            var old=t.Binding!;var binding=CurrentMaterialShadowBinding(old,next);var program=t.Program??throw new RenderContractException("MATERIAL_PROGRAM_BINDING");
            MaterialShaderAuthoring.ValidateBinding(program.Package.Fragment,program.Package.Vertex,binding);
            return new SunMaterialWrite(t,binding,MaterialShaderAuthoring.ShadowData(program.Package.Fragment,program.Package.Vertex,binding),binding.Lighting?.ExportBuffer());
        }).ToArray();
        var writes=new List<SunBufferWrite>();
        void Add(NativeBuffer? buffer,ulong offset,byte[] before,byte[] after)
        {ValidateShadowWrite(buffer,before,offset);ValidateShadowWrite(buffer,after,offset);if(before.Length!=after.Length)throw new RenderContractException("GPU_BUFFER_BOUNDS");writes.Add(new(buffer!,offset,before,after));}
        foreach(var item in materials)
        {
            var old=item.Target.Binding!;var package=item.Target.Program!.Package;
            Add(item.Target.ProgramShadow,0,MaterialShaderAuthoring.ShadowData(package.Fragment,package.Vertex,old),item.Shadow);
            if(item.Target.ProgramLights is not null)Add(item.Target.ProgramLights,0,old.Lighting!.ExportBuffer(),item.Lights!);
        }
        foreach(var item in deferredWrites)
        {
            Add(item.Target.Parameters,0,item.OldParameters,item.Parameters);
            if(item.Target.Lights is not null)Add(item.Target.Lights,0,item.OldLights,item.Lights);
            if(item.Target.ShadowParameters is not null)Add(item.Target.ShadowParameters,0,item.OldShadow,item.Shadow);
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
        foreach(var item in deferredWrites){item.Target.Binding=item.Binding;item.Target.UniformWrites++;item.Target.ValuesPending=true;}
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
        =>SetDirectionalSunValues(expectedRevision,values,frame,null,passUniforms);

    /// <summary>Apply one validated Deferred Sun transaction at the expected revision.</summary>
    public RenderDirectionalSunUpdateResult SetDirectionalSunValues(long expectedRevision,RenderDirectionalSunValues values,RenderSceneFrame frame,
        RenderDirectionalSunDeferredValues? deferred,IReadOnlyDictionary<string,IReadOnlyDictionary<string,float[]>>? passUniforms)
    {
        Own();if(expectedRevision!=Revision)throw new RenderContractException("PIPELINE_REVISION_CONFLICT");
        ArgumentNullException.ThrowIfNull(values);ArgumentNullException.ThrowIfNull(frame);long nextRevision=checked(Revision+1);
        ForwardRenderer.ValidateCompositionFrame(current.ExportColorPipeline(),frame,values.Shadow.SceneId);
        var diagnostics=current.SetDirectionalSunValues(values,frame.ToForwardFrameInput(),deferred,passUniforms);Revision=nextRevision;return new(Revision,diagnostics);
    }
    internal void SetDirectionalSunWriteFaultForTests(Action<int>? fault){Own();current.DirectionalSunWriteFaultForTests=fault;}
}

public sealed partial class RenderAuthoringJob
{
    /// <summary>Apply one explicit Sun/light/shadow transaction without Cook or native replacement.</summary>
    public RenderDirectionalSunUpdateResult SetDirectionalSunValues(PipelineDevelopmentSession session,long expectedRevision,RenderDirectionalSunValues values,RenderSceneFrame frame,
        IReadOnlyDictionary<string,IReadOnlyDictionary<string,float[]>>? passUniforms=null)
    {Own();return session.SetDirectionalSunValues(expectedRevision,values,frame,passUniforms);}

    /// <summary>Apply complete Deferred Sun-dependent lighting values without Cook or native replacement.</summary>
    public RenderDirectionalSunUpdateResult SetDirectionalSunValues(PipelineDevelopmentSession session,long expectedRevision,RenderDirectionalSunValues values,RenderSceneFrame frame,
        RenderDirectionalSunDeferredValues? deferred,IReadOnlyDictionary<string,IReadOnlyDictionary<string,float[]>>? passUniforms)
    {Own();return session.SetDirectionalSunValues(expectedRevision,values,frame,deferred,passUniforms);}
}
