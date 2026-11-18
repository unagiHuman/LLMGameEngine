using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    // Original handles remain valid ownership tokens. Only this explicit operation authorizes
    // another value hash; arbitrary same-ID bindings are never silently normalized.
    private readonly Dictionary<string,RenderDirectionalShadow> _directionalShadowValues=new(StringComparer.Ordinal);
    private readonly Dictionary<string,long> _directionalShadowValueRevisions=new(StringComparer.Ordinal);
    private readonly HashSet<string> _directionalSunValues=new(StringComparer.Ordinal);
    private RenderCompositionDeclaration? _directionalShadowComposition;

    private IEnumerable<RenderDirectionalShadow> ConfiguredDirectionalShadows()
        =>(_materialProgramLibrary?.DeclaredShadows.Values??Enumerable.Empty<RenderDirectionalShadow>())
            .Concat(_pipelinePaths?.ColorPipeline?.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null).Select(s=>s.ShadowProducer!)??[])
            .Concat(_directionalShadows.Values.Select(t=>t.Declaration))
            .Concat(_pipelinePaths?.ColorPipeline?.Deferred?.Binding.Shadows.Values??Enumerable.Empty<RenderDirectionalShadow>())
            .Concat(_pipelinePaths?.ColorPipeline?.Deferred?.Outputs.Values.SelectMany(o=>o.Binding.Shadows.Values)??Enumerable.Empty<RenderDirectionalShadow>())
            .Concat(_pipelinePaths?.ColorPipeline?.Deferred?.Layers.Values.SelectMany(layer=>layer.Binding.Shadows.Values)??Enumerable.Empty<RenderDirectionalShadow>());
    private bool IsConfiguredLightingTarget(GBufferLightingTarget target)=>ReferenceEquals(target.Handle,_deferredLighting)||ReferenceEquals(target.SharedShadowOwner?.Handle,_deferredLighting)&&target.SharedShadowOwner is not null
        ||_deferredLayers.Values.Any(layer=>ReferenceEquals(layer.Lighting,target.Handle));
    private RenderDirectionalShadow DeclaredDirectionalShadow(string id,string code="RENDER_SHADOW_PRODUCER_REQUIRED")
    {
        var definitions=ConfiguredDirectionalShadows().Where(s=>s.Id==id).ToArray();
        if(definitions.Length==0||definitions.Select(s=>s.ContentSha256).Distinct(StringComparer.Ordinal).Count()!=1)throw new RenderContractException(code);
        return definitions[0];
    }
    private RenderDirectionalShadow CurrentDirectionalShadow(RenderDirectionalShadow source,RenderDirectionalShadow? pending=null,string code="RENDER_SHADOW_PRODUCER_REQUIRED")
    {
        var declared=DeclaredDirectionalShadow(source.Id,code);var current=_directionalShadowValues.GetValueOrDefault(source.Id)??declared;
        bool candidate=pending is not null&&pending.Id==source.Id;
        // A different direction is accepted only after the explicit, shape-checked Sun
        // transaction has installed that exact current hash. Arbitrary same-ID values
        // remain rejected; the ordinary setter still requires HasSameLayout below.
        bool sunCurrent=_directionalSunValues.Contains(source.Id)&&declared.HasSameSunResourceShape(current);
        bool acceptedCurrent=declared.HasSameLayout(current)||sunCurrent;
        bool acceptedSource=declared.HasSameLayout(source)||(sunCurrent&&source.ContentSha256==current.ContentSha256&&declared.HasSameSunResourceShape(source));
        if(!acceptedCurrent||!acceptedSource||(source.ContentSha256!=declared.ContentSha256&&source.ContentSha256!=current.ContentSha256
            &&(!candidate||source.ContentSha256!=pending!.ContentSha256)))throw new RenderContractException(code);
        return candidate?pending!:current;
    }
    internal bool SameAcceptedShadowSample(ColorSampleBinding accepted,ColorSampleBinding candidate)
    {
        Own();var before=accepted.ShadowProducer;var next=candidate.ShadowProducer;if(before is null||next is null||before.Id!=next.Id)return false;
        var originalHandles=ConfiguredDirectionalShadows();
        if(!originalHandles.Any(s=>ReferenceEquals(s,next))&&!ReferenceEquals(_directionalShadowValues.GetValueOrDefault(next.Id),next))return false;
        try{return CurrentDirectionalShadow(before).ContentSha256==CurrentDirectionalShadow(next).ContentSha256;}
        catch(RenderContractException){return false;}
    }
    private MaterialProgramBinding CurrentMaterialShadowBinding(MaterialProgramBinding binding,RenderDirectionalShadow? pending=null)
    {
        if(binding.Shadows.Count==0)
        {
            if(binding.Lighting is{} unshadowed&&unshadowed.Lights.Any(l=>_directionalSunValues.Any(id=>_directionalShadowValues[id].LightId==l.Id)))
                throw new RenderContractException("RENDER_SUN_UNBOUND_LIGHT");
            return binding;
        }
        var values=new Dictionary<string,RenderDirectionalShadow>(StringComparer.Ordinal);bool changed=false;
        RenderLighting? lighting=binding.Lighting;
        foreach(var pair in binding.Shadows)
        {
            if(_materialProgramLibrary?.DeclaredShadows.ContainsKey(pair.Value.Id)!=true)throw new RenderContractException("RENDER_SHADOW_PRODUCER_REQUIRED");
            var current=CurrentDirectionalShadow(pair.Value,pending);values.Add(pair.Key,current);changed|=current.ContentSha256!=pair.Value.ContentSha256;
            if(current.DirectionToLight!=pair.Value.DirectionToLight&&lighting is not null)
            {
                // Validate the caller's original pair before normalizing an authorized
                // producer. This does not repair a mismatched light-only input.
                var package=_materialProgramLibrary.Package(binding.ProgramId);MaterialShaderAuthoring.ValidateBinding(package.Fragment,package.Vertex,binding);
                var light=lighting.Lights.SingleOrDefault(l=>l.Id==current.LightId)??throw new RenderContractException("MATERIAL_SHADOW_LIGHT");
                var replacement=RenderLight.Restore(light.Id,light.Type,light.Position,current.DirectionToLight,light.LinearColor,light.Intensity,light.Range,light.InnerRadians,light.OuterRadians,light.CastShadow);
                lighting=lighting.WithLight(replacement);
            }
        }
        return changed?binding.WithLighting(lighting).WithShadows(values):binding;
    }
    private RenderGBufferLightingBinding CurrentLightingShadowBinding(GBufferLightingTarget target,RenderGBufferLightingBinding binding,RenderDirectionalShadow? pending=null)
    {
        // Standalone producers own independent maps. Their original target-local static-resource
        // check remains authoritative even when another producer uses the same Shadow ID.
        if(!IsConfiguredLightingTarget(target))return binding;
        if(binding.Shadows.Count!=target.DeclaredShadows.Count)throw new RenderContractException("GBUFFER_LIGHTING_RESOURCE_CANDIDATE_REQUIRED");
        var values=new Dictionary<string,RenderDirectionalShadow>(StringComparer.Ordinal);bool changed=false;
        foreach(var pair in binding.Shadows)
        {
            if(!target.DeclaredShadows.TryGetValue(pair.Key,out var original)||original.Id!=pair.Value.Id)throw new RenderContractException("GBUFFER_LIGHTING_RESOURCE_CANDIDATE_REQUIRED");
            var current=CurrentDirectionalShadow(pair.Value,pending,"GBUFFER_LIGHTING_RESOURCE_CANDIDATE_REQUIRED");values.Add(pair.Key,current);changed|=current.ContentSha256!=pair.Value.ContentSha256;
        }
        return changed?binding.WithShadows(values):binding;
    }
    private static void ValidateDirectionalShadowScene(RenderDirectionalShadow values,ForwardScene scene,string geometryCode="RENDER_SHADOW_INSTANCE_NONFINITE")
    {
        if(values.IsCascaded&&!values.MatchesSelectionView(scene.DirectionalShadowSelectionCamera??scene.Camera))throw new RenderContractException("RENDER_SHADOW_CASCADE_VIEW_MISMATCH");
        for(int index=0;index<ShadowMapCount(values);index++)foreach(var instance in scene.Instances.Where(i=>i.CastShadow))
        {
            var clip=instance.World*ShadowMapProjection(values,index);
            if(!RenderMath.Finite(clip)||scene.Meshes[instance.MeshIndex].Vertices.Any(v=>!RenderMath.Finite(System.Numerics.Vector4.Transform(new System.Numerics.Vector4(v.Position,1),clip))))throw new RenderContractException(geometryCode);
        }
    }
    /// <summary>Atomically accept projection/sampling/selection values of an existing producer. No Cook, native resource creation, draw or History reset. Original ownership handles and the exact current value hash are accepted; other hashes are rejected.</summary>
    public void SetDirectionalShadowValues(RenderDirectionalShadow values,ForwardFrameInput? frame=null)
    {
        Own();ArgumentNullException.ThrowIfNull(values);var declared=DeclaredDirectionalShadow(values.Id,"RENDER_SHADOW_ID");
        if(!declared.HasSameLayout(values))throw new RenderContractException("RENDER_SHADOW_VALUES_LAYOUT");
        if(_directionalSunValues.Contains(values.Id)&&_directionalShadowValues[values.Id].DirectionToLight!=values.DirectionToLight)
            throw new RenderContractException("RENDER_SHADOW_VALUES_LAYOUT");
        if(_gBufferLighting.Values.Any(t=>!IsConfiguredLightingTarget(t)&&t.DeclaredShadows.Values.Any(s=>s.Id==values.Id)))throw new RenderContractException("RENDER_SHADOW_VALUES_AMBIGUOUS");
        if(frame is not null)
        {
            var copied=CopyInput(frame);ForwardFrameValidation.Validate(copied);ValidateMaterialPrograms(copied.Scene,values);_=ValidateColorView(copied.Scene.Camera);ValidateMotionInput(copied);
            ValidateSceneCapacity(copied.Scene);
            ValidateDirectionalShadowScene(values,copied.Scene);
            if(_pipelineRetainedInput is{} retained)ValidateSameAssets(retained.Scene,copied.Scene,values);
            if(_developmentInput is not null){if(copied.Binding.RenderEpoch!=_developmentEpoch||copied.Binding.AssetHash!=_developmentManifest)throw new RenderContractException("RELOAD_BINDING_EPOCH");ValidateSameAssets(_developmentInput.Scene,copied.Scene,values);}
        }
        var accepted=_directionalShadowValues.GetValueOrDefault(values.Id)??declared;
        if(accepted.ContentSha256==values.ContentSha256)return;
        long revision=checked((_directionalShadowValueRevisions.GetValueOrDefault(values.Id,1))+1);
        // Prepare every managed closure and byte range before the first wait/upload/commit.
        var nextLibrary=ExportMaterialProgramsCore(values);
        var nextPlan=_pipelinePaths?.ColorPipeline is null?null:ExportColorPipelineCore(values);
        var materialWrites=_materials.Values.Where(t=>t.Binding?.Shadows.Values.Any(s=>s.Id==values.Id)==true).Select(t=>
        {
            var binding=CurrentMaterialShadowBinding(t.Binding!,values);var program=t.Program??throw new RenderContractException("MATERIAL_PROGRAM_BINDING");MaterialShaderAuthoring.ValidateBinding(program.Package.Fragment,program.Package.Vertex,binding);
            byte[] bytes=MaterialShaderAuthoring.ShadowData(program.Package.Fragment,program.Package.Vertex,binding);
            return(Target:t,Binding:binding,Bytes:bytes);
        }).ToArray();
        var lightingWrites=_gBufferLighting.Values.Where(t=>IsConfiguredLightingTarget(t)&&t.Binding.Shadows.Values.Any(s=>s.Id==values.Id)).Select(t=>
        {
            var binding=CurrentLightingShadowBinding(t,t.Binding,values);ValidateGBufferLightingBinding(t.Source,t.Package,binding);
            return(Target:t,Binding:binding,Bytes:GBufferLightingShaderAuthoring.ShadowData(t.Package.Program,binding));
        }).ToArray();
        var colorWrites=(_pipelinePaths?.ColorPipeline?.Passes??[]).Where(p=>p.Samples.Values.Any(s=>s.ShadowProducer?.Id==values.Id)).Select(p=>
        {
            var source=p.Samples.Values.Single(s=>s.ShadowProducer is not null).ShadowProducer!;var current=CurrentDirectionalShadow(source,values,"COLOR_SHADOW_PRODUCER_REQUIRED");
            ulong offset=checked((ulong)(p.UniformValues.Length+p.Samples.Count*16+RenderViewInputs.RequiredUniformFloatCount(p.Shader!.Program))*4);
            return(Buffer:_pipelineBuffers[ColorUniformId(p.Id)],Offset:offset,Bytes:MaterialShaderAuthoring.ShadowMetadata(current));
        }).ToArray();
        foreach(var write in materialWrites)ValidateShadowWrite(write.Target.ProgramShadow,write.Bytes,0);
        foreach(var write in lightingWrites)ValidateShadowWrite(write.Target.ShadowParameters,write.Bytes,0);
        foreach(var write in colorWrites)ValidateShadowWrite(write.Buffer,write.Bytes,write.Offset);
        ForwardFrameInput? nextDevelopment=_developmentInput is null?null:_developmentInput with{Scene=_developmentInput.Scene with{Materials=_developmentInput.Scene.Materials.Select(m=>m.ProgramBinding is null?m:m with{ProgramBinding=CurrentMaterialShadowBinding(m.ProgramBinding,values)}).ToArray()}};
        _=nextLibrary; // Constructor validation proves the current owned Library is closed before commit.
        Wait();
        foreach(var write in materialWrites)Write(write.Target.ProgramShadow!,write.Bytes);
        foreach(var write in lightingWrites)Write(write.Target.ShadowParameters!,write.Bytes);
        foreach(var write in colorWrites)Write(write.Buffer,write.Bytes,write.Offset);
        _directionalShadowValues[values.Id]=values;_directionalShadowValueRevisions[values.Id]=revision;_directionalShadowComposition=nextPlan?.Composition;
        foreach(var target in _directionalShadows.Values.Where(t=>t.Definition.Id==values.Id))target.Definition=values;
        foreach(var write in materialWrites){write.Target.Binding=write.Binding;write.Target.ValueHash=write.Binding.ContentSha256;write.Target.UniformWrites++;}
        foreach(var write in lightingWrites){write.Target.Binding=write.Binding;write.Target.UniformWrites++;write.Target.ValuesPending=true;}
        _developmentInput=nextDevelopment;_developmentFrame=null;_preparedPreview=null;_pipelineDevelopmentCapture=null;_pipelineRetainedInput=null;_pipelineFrameAvailable=false;
    }
    private static void ValidateShadowWrite(NativeBuffer? buffer,byte[] bytes,ulong offset)
    {if(buffer is null||offset>buffer.Bytes||(ulong)bytes.Length>buffer.Bytes-offset)throw new RenderContractException("GPU_BUFFER_BOUNDS");}
}
