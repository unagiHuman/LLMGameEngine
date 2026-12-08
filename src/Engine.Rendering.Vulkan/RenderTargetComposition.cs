using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Same-frame device depth from the single declared Geometry producer.</summary>
public sealed class RenderDepth
{
    internal ColorPipelineBuilder Owner {get;}
    public string ResourceId {get;}
    internal RenderDepth(ColorPipelineBuilder owner,string resourceId="depth"){Owner=owner;ResourceId=resourceId;}
}
public sealed class RenderNormal
{
    internal ColorPipelineBuilder Owner {get;}
    public string ResourceId=>RenderSurfaceSampling.ResourceId;
    internal RenderNormal(ColorPipelineBuilder owner)=>Owner=owner;
}
public sealed class RenderRoughness
{
    internal ColorPipelineBuilder Owner {get;}
    public string ResourceId=>RenderSurfaceSampling.ResourceId;
    internal RenderRoughness(ColorPipelineBuilder owner)=>Owner=owner;
}
/// <summary>Same-builder screen inputs from the declared Geometry producer. Implementation selection stays in the composition declaration.</summary>
public interface IRenderScreenOutputs
{
    RenderColor Color { get; }
    RenderDepth Depth { get; }
    RenderNormal Normal { get; }
    RenderRoughness Roughness { get; }
    RenderMotion Motion { get; }
}
public sealed record RenderForwardOutputs(RenderColor Color,RenderDepth Depth) : IRenderScreenOutputs
{
    public RenderImage TransparentMotion=>Color.Owner.ForwardTemporalImage("transparent-motion");
    public RenderImage TransparentGuide=>Color.Owner.ForwardTemporalImage("transparent-guide");
    public RenderImage TransparentCoverage=>Color.Owner.ForwardTemporalImage("transparent-coverage");
    /// <summary>Premultiplied transparent layer RGB and accumulated coverage, excluding opaque/background radiance.</summary>
    public RenderImage TransparentColor=>Color.Owner.ForwardTemporalImage("transparent-color");
    public RenderNormal Normal=>Color.Owner.SceneNormal;
    public RenderRoughness Roughness=>Color.Owner.SceneRoughness;
    public RenderMotion Motion=>Color.Owner.SceneMotion;
}
/// <summary>Authored Deferred HDR and explicit same-frame guides. Depth/ObjectId use the G-buffer; Normal/Roughness use the owned canonical packing recipe.</summary>
public sealed record RenderDeferredOutputs(RenderColor Color) : IRenderScreenOutputs
{
    internal RenderDeferredPipelineDefinition? Definition {get;init;}
    public RenderGBufferLayout Layout=>Definition?.Layout??throw new RenderContractException("DEFERRED_DECLARATION_REQUIRED");
    /// <summary>Raw same-frame attachment, sampled at nearest LOD zero in Compute/Color. Storage/field meanings remain available through Layout.
    /// Sampling uses native texture component expansion: an RG attachment returns (R,G,0,1), unlike padded G-buffer capture/Lighting values.</summary>
    public RenderImage Attachment(string id)=>Color.Owner.DeferredAttachmentImage(Definition??throw new RenderContractException("DEFERRED_DECLARATION_REQUIRED"),id);
    public IReadOnlyDictionary<string,RenderDeferredLayerOutputs> Layers {get;internal init;} = new System.Collections.ObjectModel.ReadOnlyDictionary<string,RenderDeferredLayerOutputs>(new Dictionary<string,RenderDeferredLayerOutputs>());
    /// <summary>Author-selected same-frame linear outputs owned by this composition.</summary>
    public IReadOnlyDictionary<string,RenderColor> Lighting { get; internal init; } = new System.Collections.ObjectModel.ReadOnlyDictionary<string,RenderColor>(new Dictionary<string,RenderColor>());
    public RenderDepth Depth => Color.Owner.SceneDepth;
    public RenderNormal Normal => Color.Owner.SceneNormal;
    public RenderRoughness Roughness => Color.Owner.SceneRoughness;
    public RenderMotion Motion => Color.Owner.SceneMotion;
}
/// <summary>Rigid reprojection of same-frame Geometry Depth/ObjectId into the previous completed draw.</summary>
public sealed class RenderMotion
{
    internal ColorPipelineBuilder Owner {get;}
    public string ResourceId=>RenderMotionSampling.ResourceId;
    internal RenderMotion(ColorPipelineBuilder owner)=>Owner=owner;
}

/// <summary>A serializable public template, not a claim of device or target certification.</summary>
public sealed class RenderTargetProfile
{
    private readonly string[] implementations;
    private readonly string[] requiredFeatures;
    public string Id {get;}
    public int Version {get;}
    public string Target {get;}
    public string Backend {get;}
    public string[] Implementations=>implementations.ToArray();
    public string[] RequiredFeatures=>requiredFeatures.ToArray();
    /// <summary>Explicit multisampling selected by this profile. The executing device checks every attachment.</summary>
    public RenderMsaaSamples Msaa { get; }
    internal RenderHdrColorFormat HdrColor { get; private init; }
    internal string? MsaaImplementation => Msaa == RenderMsaaSamples.Disabled ? null : MsaaName(Msaa);
    internal bool HasForwardTaa => Id == "windows-forward-taa" &&
        implementations.Contains(ForwardTemporalAntialiasing.Implementation, StringComparer.Ordinal);
    public RenderTargetProfile(string id,int version,string target,IEnumerable<string> implementations,
        string backend="vulkan-forward-v1",IEnumerable<string>? requiredFeatures=null)
    {
        RenderCompositionDeclaration.Id(id);if(version is <1 or >65535)throw new RenderContractException("TARGET_PROFILE_VERSION");
        _=RenderTargetCatalog.Get(target);RenderCompositionDeclaration.Id(backend);
        this.implementations=implementations?.ToArray()??throw new RenderContractException("TARGET_PROFILE_IMPLEMENTATIONS");
        if(this.implementations.Length is <1 or >16||this.implementations.Distinct(StringComparer.Ordinal).Count()!=this.implementations.Length)throw new RenderContractException("TARGET_PROFILE_IMPLEMENTATIONS");
        foreach(var value in this.implementations)RenderCompositionDeclaration.Id(value);
        var multisampling=this.implementations.Select(MsaaFromName).Where(samples=>samples!=RenderMsaaSamples.Disabled).ToArray();
        if(multisampling.Length>1)throw new RenderContractException("FORWARD_MSAA_CONFIGURATION","A profile may select one sample count.");
        Msaa=multisampling.SingleOrDefault();
        if(Msaa!=RenderMsaaSamples.Disabled)
        {
            if(target!="windows"||backend!="vulkan-forward-v1")throw new RenderContractException("TARGET_FORWARD_MSAA","MSAA requires Windows Vulkan Forward.");
            if(this.implementations.Contains("fxaa-v1",StringComparer.Ordinal))throw new RenderContractException("FORWARD_MSAA_FXAA_CONFLICT","Omit FXAA when selecting MSAA.");
        }
        this.requiredFeatures=requiredFeatures?.ToArray()??[];
        if(this.requiredFeatures.Length>16||this.requiredFeatures.Distinct(StringComparer.Ordinal).Count()!=this.requiredFeatures.Length)throw new RenderContractException("TARGET_PROFILE_FEATURES");
        foreach(var value in this.requiredFeatures)RenderCompositionDeclaration.Id(value);
        Id=id;Version=version;Target=target;Backend=backend;
    }
    public static RenderTargetProfile WindowsStandard=>new("windows-standard",1,"windows",["forward-v1","bloom-v1","fxaa-v1"]);
    public static RenderTargetProfile WindowsLight=>new("windows-light",1,"windows",["forward-v1"]);
    public static RenderTargetProfile WindowsForwardFxaa=>new("windows-forward-fxaa",1,"windows",["forward-v1","fxaa-v1"]);
    /// <summary>Windows Forward with a declared TemporalAntialiasing resolve in place of FXAA.</summary>
    public static RenderTargetProfile WindowsForwardTaa => new("windows-forward-taa", 1, "windows", ["forward-v1", ForwardTemporalAntialiasing.Implementation]);
    public static RenderTargetProfile WindowsDeferred=>new("windows-deferred",1,"windows",["deferred-surface-v1","bloom-v1","fxaa-v1"]);

    /// <summary>Select multisampling in place of any FXAA implementation on this profile.</summary>
    public RenderTargetProfile WithMsaa(RenderMsaaSamples samples)
    {
        if(!Enum.IsDefined(samples))throw new RenderContractException("FORWARD_MSAA_SAMPLE_COUNT","Select 2, 4, or 8 samples.");
        var list=implementations.Where(value=>MsaaFromName(value)==RenderMsaaSamples.Disabled);
        if(samples!=RenderMsaaSamples.Disabled)list=list.Where(value=>value!="fxaa-v1").Append(MsaaName(samples));
        return new(Id,Version,Target,list,Backend,requiredFeatures) { HdrColor = HdrColor };
    }
    internal RenderTargetProfile WithHdrColor(RenderHdrColorFormat format)
    {
        if (!Enum.IsDefined(format))
            throw new RenderContractException("RENDER_HDR_COLOR_FORMAT", "Select Rgba32Float, Rgba16Float or Rgba8Unorm.");
        return format == HdrColor ? this : new(Id, Version, Target, implementations, Backend, requiredFeatures) { HdrColor = format };
    }

    private static string MsaaName(RenderMsaaSamples samples)=>samples switch
    {
        RenderMsaaSamples.Two=>"msaa-2-v1", RenderMsaaSamples.Four=>"msaa-4-v1", RenderMsaaSamples.Eight=>"msaa-8-v1",
        _=>throw new RenderContractException("FORWARD_MSAA_SAMPLE_COUNT")
    };
    private static RenderMsaaSamples MsaaFromName(string name)=>name switch
    {
        "msaa-2-v1"=>RenderMsaaSamples.Two, "msaa-4-v1"=>RenderMsaaSamples.Four, "msaa-8-v1"=>RenderMsaaSamples.Eight,
        _=>RenderMsaaSamples.Disabled
    };
}
public sealed class RenderRequirement
{
    private readonly string[] allowed;
    public string Id {get;}
    public bool Required {get;}
    public string[] AllowedImplementations=>allowed.ToArray();
    public RenderRequirement(string id,bool required,IEnumerable<string> allowedImplementations)
    {
        RenderCompositionDeclaration.Id(id);allowed=allowedImplementations?.ToArray()??throw new RenderContractException("TARGET_REQUIREMENT");
        if(allowed.Length is <1 or >16||allowed.Distinct(StringComparer.Ordinal).Count()!=allowed.Length||required&&allowed.Contains("omit",StringComparer.Ordinal))throw new RenderContractException("TARGET_REQUIREMENT");
        foreach(var value in allowed)RenderCompositionDeclaration.Id(value);Id=id;Required=required;
    }
}
public sealed record RenderSelection(string Requirement,bool Required,string[] Allowed,string Selected,string Reason);
public sealed record RenderResourceDeclaration(string Id,string Kind,string Format,string Meaning,string Extent,string[] Usage,string Ownership,string Producer,string LoweredResource);
public sealed record RenderPassDeclaration(string Id,string Kind,string[] Inputs,string[] Outputs,string[] RequiredImplementations,string[] LoweredPasses,string? ShaderCacheKey);

/// <summary>Owned public producer/profile/selection declaration. Inspect returns copies.</summary>
public sealed class RenderCompositionDeclaration
{
    private readonly RenderRequirement[] requirements;
    private readonly RenderSelection[] selections;
    private readonly RenderPassDeclaration[] passes;
    private readonly RenderResourceDeclaration[] resources;
    public string ForwardId {get;}
    public string GeometryId=>ForwardId;
    public string GeometryKind {get;}
    public string SceneId {get;}
    public string ViewId {get;}
    public RenderTargetProfile Profile {get;}
    public RenderDeviceCapabilities CompiledAgainst {get;}
    public string Identity {get;}
    /// <summary>Profile final tone operator. A null explicit exposure means the legacy settings-owned Reinhard pass.</summary>
    public ToneMapOperator ToneMapOperator {get;}
    public bool DisplaySrgbOutput {get;}
    /// <summary>Saved explicit exposure, or null when RenderPipelineSettings owns exposure.</summary>
    public float? ToneMapExposure {get;}
    internal long InspectBudgetBytes {get;}
    internal string InspectBudgetSource {get;}
    private readonly bool hasViewHistory;
    public string HistoryPolicy=>hasViewHistory?"failed-candidate-keeps-old; view-cut-preserves-shared-state; identity-discontinuity-all-cold; restore-cold-initial":"failed-candidate-keeps-old; successful-profile-swap-cold-reset; restore-cold-initial";
    public RenderRequirement[] Requirements=>requirements.ToArray();
    public RenderSelection[] InspectSelections()=>selections.Select(s=>s with{Allowed=s.Allowed.ToArray()}).ToArray();
    public RenderPassDeclaration[] InspectPasses()=>passes.Select(p=>p with{Inputs=p.Inputs.ToArray(),Outputs=p.Outputs.ToArray(),RequiredImplementations=p.RequiredImplementations.ToArray(),LoweredPasses=p.LoweredPasses.ToArray()}).ToArray();
    public RenderResourceDeclaration[] InspectResources()=>resources.Select(r=>r with{Usage=r.Usage.ToArray()}).ToArray();
    private static string Implementation(ColorPassDefinition pass)=>pass.Kind switch{"sorted-alpha-layer"=>"sorted-alpha-layer-v1","premultiplied-layer"=>RenderPremultipliedLayerDefinition.Capability,"compute"=>"numeric-compute-v1","copy"=>"buffer-copy-v1","image"=>"sampled-image-v1",_=>pass.Shader is null?pass.Kind+"-v1":"color-shader-v1"};
    internal static void Id(string value){if(value is not{Length:>0 and <=48}||!value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))throw new RenderContractException("TARGET_DECLARATION_ID");}
    internal RenderCompositionDeclaration(string forward,string scene,string view,RenderTargetProfile profile,RenderDeviceCapabilities capabilities,RenderRequirement[] requirements,ColorPipelinePlan plan)
    {
        Id(forward);Id(scene);Id(view);ForwardId=forward;SceneId=scene;ViewId=view;Profile=profile;CompiledAgainst=capabilities;
        InspectBudgetBytes=plan.ResourceProfile==RenderResourceProfile.DeviceBudget?plan.BudgetPolicy.CompositionInspectBytes:65536;
        InspectBudgetSource=plan.ResourceProfile==RenderResourceProfile.DeviceBudget?"DeviceBudget.CompositionInspectBytes":"legacy-profile";
        GeometryKind=plan.Deferred is null?"forward":"deferred";hasViewHistory=plan.UsesViewHistory;
        if(plan.Deferred is {} deferred&&(deferred.Id!=forward||deferred.SceneId!=scene||deferred.ViewId!=view))throw new RenderContractException("DEFERRED_DECLARATION_MISMATCH");
        DisplaySrgbOutput=plan.HasDisplaySrgbOutput;
        var targetTone=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-tone");
        if(DisplaySrgbOutput&&targetTone is null)ToneMapOperator=ToneMapOperator.Reinhard;
        else if(targetTone is null)throw new RenderContractException("TARGET_PLAN_SELECTION_MISMATCH");
        else if(targetTone.Kind=="tone"&&targetTone.Shader is null)ToneMapOperator=ToneMapOperator.Reinhard;
        else if(targetTone.Kind=="shader"&&targetTone.Shader is {} toneShader)
        {
            ToneMapOperator = toneShader.Program.EntryPoint switch
            {
                "targetReinhardV1" => ToneMapOperator.Reinhard,
                "targetAcesFilmicV1" => ToneMapOperator.AcesFilmic,
                "targetNoneV1" => ToneMapOperator.None,
                "targetAgxV1" => ToneMapOperator.AgX,
                "targetNeutralV1" => ToneMapOperator.Neutral,
                "targetLinearV1" => ToneMapOperator.Linear,
                "targetCineonV1" => ToneMapOperator.Cineon,
                "targetAcesDisplayFitV1" => ToneMapOperator.AcesDisplayFit,
                _ => throw new RenderContractException("TONEMAP_OPERATOR_UNSUPPORTED")
            };
            var nodes=toneShader.Program.Nodes;
            if(nodes.Length<3||nodes[2].Operation!="Constant"||nodes[2].Values.Length!=1||targetTone.Uniforms.Count!=0||targetTone.Samples.Count!=0||targetTone.AuxiliaryInput is not null)
                throw new RenderContractException("TONEMAP_PROFILE_DECLARATION");
            float exposure=nodes[2].Values[0];
            if(RenderToneMapping.WithExposure(ToneMapOperator,exposure).IrSha256!=toneShader.Program.IrSha256)throw new RenderContractException("TONEMAP_PROFILE_DECLARATION");
            ToneMapExposure=exposure;
        }
        else throw new RenderContractException("TONEMAP_PROFILE_DECLARATION");
        this.requirements=requirements.ToArray();selections=Select(profile,capabilities,requirements,GeometryKind);
        ValidatePlan(plan);
        bool readsDeferredGuides=plan.Deferred is not null&&plan.Passes.Any(p=>p.ReadsDepth||p.ReadsSurface||p.ReadsMotion);
        string geometryDepth=readsDeferredGuides?"depth":"gbuffer-"+forward+"-depth";
        string geometryIdentity=readsDeferredGuides?"objectId":"gbuffer-"+forward+"-objectId";
        bool directGuide = plan.Deferred?.GuideStorage == RenderDeferredGuideStorage.GBufferImage && plan.Passes.Any(p=>p.Shader is not null&&RenderSurfaceSampling.RequiresImage(p.Shader.Program));
        string? directAttachment = directGuide ? plan.Deferred!.Layout.Attachments[RenderDeferredGuideContract.Attachment(plan.Deferred.Layout)].Id : null;
        string GeometryPlane(string id) => id == directAttachment ? RenderSurfaceSampling.ResourceId : "gbuffer-"+forward+"-"+id;
        var declarations=plan.Deferred is {} df?new List<RenderPassDeclaration>{
            new(forward,"surface-raster",["scene:"+scene,"view:"+view,"scene-material-bindings"],df.Layout.Attachments.Select(a=>GeometryPlane(a.Id)).Concat([geometryDepth,geometryIdentity]).ToArray(),["deferred-surface-v1"],["gbuffer-"+forward+"-raster"],df.DefaultGeometry.Manifest.CacheKey),
            new(forward+"-lighting","authored-gbuffer-lighting",df.Layout.Attachments.Select(a=>GeometryPlane(a.Id)).Concat([geometryDepth,geometryIdentity,"view:"+view,"deferred-lighting-bindings"]).ToArray(),["extracted"],["deferred-surface-v1"],["gbuffer-lighting-"+forward+"-compute"],df.Lighting.Manifest.CacheKey)
        }:new List<RenderPassDeclaration>{new(forward,"forward-geometry",["scene:"+scene,"view:"+view,"scene-material-bindings"],["color","depth","objectId"],["forward-v1"],["shadow-pass","forward-pass"],null),
            new(forward+"-extract","hdr-extract",["color"],["extracted"],["tone-v1"],["extract-pass"],null)};
        if (plan.HasRasterOutputs)
            declarations[0] = declarations[0] with
            {
                Outputs = [..declarations[0].Outputs, ..plan.Images.Where(image => image.RasterClear.HasValue).Select(image => image.Resource)]
            };
        if(plan.Deferred is {} deferredShadow&&deferredShadow.Binding.Shadows.Count>0)
        {
            string root="gbuffer-lighting-"+forward;
            var shadow=deferredShadow.Binding.Shadows.Values.Single();
            var maps=shadow.IsCascaded?shadow.Cascades.Select(c=>(Suffix:"-cascade-"+c.Id,Id:c.Id)).ToArray():[(Suffix:"",Id:"")];
            declarations[1]=declarations[1] with{Inputs=declarations[1].Inputs.Concat(maps.Select(m=>root+"-shadow"+m.Suffix)).Append(root+"-shadow-parameters").ToArray()};
            foreach(var map in maps.Reverse())declarations.Insert(1,new(forward+"-lighting-shadow"+map.Suffix,"directional-shadow-depth",["scene:"+scene,"scene-material-bindings","deferred-lighting-bindings"],[root+"-shadow"+map.Suffix],["deferred-surface-v1"],[root+"-shadow-producer"+map.Suffix],null));
        }
        if(plan.Deferred is { GuideStorage: RenderDeferredGuideStorage.Decoded } guidesSource && plan.Passes.Any(p=>p.ReadsSurface))
        {
            declarations.Add(new(forward+"-guides","gbuffer-surface-guides",guidesSource.Layout.Attachments.Select(a=>GeometryPlane(a.Id)).Concat([geometryDepth,geometryIdentity,"view:"+view]).ToArray(),["deferred-guide-buffer"],["deferred-surface-v1","surface-data-v1"],["gbuffer-lighting-"+guidesSource.GuidesProducerId+"-compute"],guidesSource.Guides!.Manifest.CacheKey));
            if(plan.Passes.Any(p=>p.Shader is not null&&RenderSurfaceSampling.RequiresImage(p.Shader.Program)))declarations.Add(new("deferred-guide-copy","surface-guide-copy",["deferred-guide-buffer"],[RenderSurfaceSampling.ResourceId],["surface-data-v1"],["deferred-guide-copy"],null));
        }
        if(plan.Deferred is {} outputSource)foreach(var o in outputSource.Outputs.Values)
        {
            var inputs = outputSource.Layout.Attachments.Select(a=>GeometryPlane(a.Id)).Concat([geometryDepth,geometryIdentity,"view:"+view]);
            if(o.Binding.Shadows.Count>0)
            {
                var shadow=o.Binding.Shadows.Values.Single();string sharedRoot="gbuffer-lighting-"+forward;
                inputs=inputs.Concat(shadow.IsCascaded?shadow.Cascades.Select(c=>sharedRoot+"-shadow-cascade-"+c.Id):[sharedRoot+"-shadow"]).Append("gbuffer-lighting-"+o.ProducerId+"-shadow-parameters");
            }
            declarations.Add(new(o.ResourceId,"authored-gbuffer-output",inputs.ToArray(),[o.ResourceId],["deferred-surface-v1"],["gbuffer-lighting-"+o.ProducerId+"-compute"],o.Package.Manifest.CacheKey));
        }
        if(plan.Deferred is {} layerSource)foreach(var layer in layerSource.Layers.Values)
        {
            string root="gbuffer-"+layer.ProducerId,lightRoot="gbuffer-lighting-"+layer.ProducerId;
            var layerGeometry=layer.DefaultGeometry??layerSource.DefaultGeometry;
            var planes=layerGeometry.Layout.Attachments.Select(a=>root+"-"+a.Id).Concat([layer.DepthResourceId,root+"-objectId"]).ToArray();
            declarations.Add(new(layer.ProducerId,"surface-raster",["scene:"+scene,"view:"+view,"scene-material-bindings","selection:"+layer.Id+":"+layer.Selection.Mode+":"+string.Join(',',layer.Selection.ObjectIds)],planes,
                ["deferred-surface-v1",RenderDeferredLayerDefinition.Capability],[root+"-raster"],layerGeometry.Manifest.CacheKey));
            var inputs=planes.Concat(["view:"+view,"layer-lighting-bindings:"+layer.Id]).ToList();
            foreach(var shadow in layer.Binding.Shadows.Values)
            {
                var maps=shadow.IsCascaded?shadow.Cascades.Select(c=>(Suffix:"-cascade-"+c.Id,Id:c.Id)).ToArray():[(Suffix:"",Id:"")];
                foreach(var map in maps){inputs.Add(lightRoot+"-shadow"+map.Suffix);declarations.Add(new(layer.ProducerId+"-shadow"+map.Suffix,"directional-shadow-depth",["scene:"+scene,"scene-material-bindings"],[lightRoot+"-shadow"+map.Suffix],
                    ["deferred-surface-v1",RenderDeferredLayerDefinition.Capability],[lightRoot+"-shadow-producer"+map.Suffix],null));}
                inputs.Add(lightRoot+"-shadow-parameters");
            }
            declarations.Add(new(layer.ColorResourceId,"authored-gbuffer-layer",inputs.ToArray(),[layer.ColorResourceId],["deferred-surface-v1",RenderDeferredLayerDefinition.Capability],[lightRoot+"-compute"],layer.Package.Manifest.CacheKey));
        }
        var genericShadows=plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null).GroupBy(s=>s.ShadowProducer!.Id,StringComparer.Ordinal).Select(g=>g.First()).ToArray();
        if(plan.Deferred is null)foreach(var sample in genericShadows)
        {
            var shadow=sample.ShadowProducer!;var ids=ForwardRenderer.GenericShadowResources(sample,plan);
            for(int i=0;i<ids.Length;i++){string suffix=shadow.IsCascaded?"-cascade-"+shadow.Cascades[i].Id:"";declarations.Insert(i,new(shadow.Id+"-depth"+suffix,"directional-shadow-depth",["scene:"+scene,"scene-material-bindings"],[ids[i]],["forward-v1"],["directional-shadow-pass-"+shadow.Id+suffix],null));}
        }
        if (plan.UsesForwardShadows)
            declarations.Add(new("forward-scene-shadow-depth", "directional-shadow-depth", ["scene:" + scene, "view:" + view],
                [ForwardRenderer.LocalShadowResource], ["depth-sampling-v1"], ["shadow-pass"], null));
        declarations.AddRange(plan.Passes.Select(p=>new RenderPassDeclaration(p.Id,p.Kind,(p.Kind=="compute"?Array.Empty<string>():new[]{p.Input}).Concat(p.AuxiliaryInput is null?[]:new[]{p.AuxiliaryInput}).Concat(p.ReadsDepth?new[]{"depth"}:[]).Concat((p.PremultipliedLayer is not null||p.SortedAlphaLayer is not null)?new[]{"objectId"}:[]).Concat(p.ReadsMotion?new[]{RenderMotionSampling.TableResourceId}:[]).Concat(p.Samples.Values.SelectMany(s=>s.ShadowProducer is not null?ForwardRenderer.GenericShadowResources(s,plan):s.IdentityProducer is {} pair?[pair.DepthResourceId,pair.ObjectIdResourceId]:[s.Resource])).Concat(p.Samples.Values.Any(s=>s.ShadowProducer is not null)?["user-uniform-"+p.Id]:[]).Distinct(StringComparer.Ordinal).ToArray(),p.OutputResources.Concat((p.PremultipliedLayer is not null||p.SortedAlphaLayer is not null)?["premultiplied-layer-scratch"]:Array.Empty<string>()).ToArray(),new[]{Implementation(p)}.Concat(p.ComputePair is not null?new[]{ComputeShaderAuthoring.PairCapability}:[]).Concat(p.ReadsDepth||p.Samples.Values.Any(s=>s.ShadowProducer is not null)?new[]{"depth-sampling-v1"}:[]).Concat(p.ReadsSurface?new[]{"surface-data-v1"}:[]).Concat(p.ReadsMotion?new[]{"rigid-motion-v1"}:[]).Concat(p.ReadsIdentity?new[]{"depth-sampling-v1",RenderDeferredLayerDefinition.Capability,RenderIdentitySampling.Capability}:[]).Concat(p.Samples.Values.Any(s=>s.CubeAsset is not null)?new[]{"hdr-cube-sampling-v1"}:[]).ToArray(),p.Kind=="image"?["image-packing-pass-"+plan.Images.Single(i=>i.Resource==p.Output).Id,p.Id]:[p.Id],p.Shader?.Manifest.CacheKey)));
        if(plan.UsesNumericHistoryInputs)
            for(int i=0;i<declarations.Count;i++)
                if(plan.Passes.Any(p=>p.Id==declarations[i].Id&&p.NumericHistoryInputUniforms.Length>0))
                    declarations[i]=declarations[i] with{RequiredImplementations=declarations[i].RequiredImplementations.Append(ColorPipelinePlan.NumericHistoryInputCapability).ToArray()};
        if(plan.UsesComputeGeometry||plan.UsesMaterialFields||plan.UsesGlslPasses)
        {
            bool Prepass(string id)=>plan.GeometryPrepassIds.Contains(id)||plan.MaterialPrepassIds.Contains(id)||plan.GlslPrepassIds.Contains(id);
            var prefix=declarations.Where(p=>Prepass(p.Id)).ToList();
            if(plan.UsesGeometryHistory)for(int i=0;i<prefix.Count;i++)
                if(plan.GeometryPrepassIds.Contains(prefix[i].Id))prefix[i]=prefix[i] with{RequiredImplementations=prefix[i].RequiredImplementations.Append("compute-geometry-history-v1").ToArray()};
            declarations.RemoveAll(p=>Prepass(p.Id));
            for(int i=0;i<plan.GeometryInputs.Count;i++)prefix.Add(new("geometry-guard-"+i,"geometry-validation",[plan.GeometryInputs[i].ResourceId],["geometry-safe-vertices-"+i], ["compute-geometry-v1"],["geometry-guard-"+i],null));
            if(plan.UsesComputeGeometry)for(int i=0;i<declarations.Count;i++)if(declarations[i].Kind is "forward-geometry" or "surface-raster" or "directional-shadow-depth")
                declarations[i]=declarations[i] with{Inputs=declarations[i].Inputs.Concat(Enumerable.Range(0,plan.GeometryInputs.Count).Select(g=>"geometry-safe-vertices-"+g)).ToArray(),RequiredImplementations=declarations[i].RequiredImplementations.Append("compute-geometry-v1").ToArray()};
            if(plan.UsesGeometryPreviousWorld)for(int i=0;i<declarations.Count;i++)if(declarations[i].Kind is "surface-raster" or "directional-shadow-depth")
                declarations[i]=declarations[i] with{Inputs=declarations[i].Inputs.Concat(plan.GeometryInputs.Where(g=>g.PreviousWorld is not null).Select(g=>g.PreviousWorld!.ResourceId)).Append("geometry-previous-world-invalid").Distinct(StringComparer.Ordinal).ToArray(),RequiredImplementations=declarations[i].RequiredImplementations.Append(ColorPipelinePlan.GeometryPreviousWorldCapability).ToArray()};
            if(plan.UsesMaterialFields)for(int i=0;i<declarations.Count;i++)if(declarations[i].Kind is "forward-geometry" or "surface-raster")
                declarations[i]=declarations[i] with{Inputs=declarations[i].Inputs.Concat(plan.MaterialInputs.Select(f=>f.ResourceId)).Distinct(StringComparer.Ordinal).ToArray(),RequiredImplementations=declarations[i].RequiredImplementations.Append(plan.Deferred is null?ColorPipelinePlan.ForwardMaterialFieldCapability:MaterialShaderAuthoring.FieldCapability).ToArray()};
            declarations.InsertRange(0,prefix);
        }
        if(plan.Deferred is null && plan.Passes.Any(p=>p.ReadsSurface)){int geometry=declarations.FindIndex(p=>p.Kind=="forward-geometry");declarations[geometry]=declarations[geometry] with{Outputs=declarations[geometry].Outputs.Concat([RenderSurfaceSampling.ResourceId]).ToArray(),RequiredImplementations=declarations[geometry].RequiredImplementations.Concat(["surface-data-v1"]).ToArray()};}
        declarations.AddRange(plan.Histories.Select(h=>new RenderPassDeclaration("history-store-"+h.Id,"history-store",[h.Source],[h.NextResource],["history-v1"],["history-store-"+h.Id],null)));
        declarations.Add(new("present-output","output-compose",[plan.OutputResource,"ui"],["output"],["tone-v1"],["scale-pass","ui-pack-pass","output-copy-pass"],null));
        if(declarations.Select(p=>p.Id).Distinct(StringComparer.Ordinal).Count()!=declarations.Count)throw new RenderContractException("TARGET_PASS_ID_COLLISION");
        passes=declarations.ToArray();
        var rr=plan.Deferred is {} deferredResources?deferredResources.Layout.Attachments.Select(a=>new RenderResourceDeclaration(GeometryPlane(a.Id),"image2D",a.Format,string.Join(";",a.Channels.Select((c,i)=>"rgba"[i]+"="+RenderGBufferLayout.Meaning(c))),"render",["color-write","compute-sampled-read","transfer-read"],"plan-owned",forward,GeometryPlane(a.Id))).Concat([
            new(geometryDepth,"image2D",capabilities.DepthFormat,readsDeferredGuides?"device-depth-zero-to-one;same-frame-G-buffer-alias":"device-depth-zero-to-one","render",["depth-write","compute-sampled-read","transfer-read"],"plan-owned",forward,geometryDepth),
            new(geometryIdentity,"image2D","R32_UINT",readsDeferredGuides?"exact-object-id-background-zero;same-frame-G-buffer-alias":"exact-object-id-background-zero","render",["color-write","compute-sampled-read","transfer-read"],"plan-owned",forward,geometryIdentity),
            new("extracted","buffer","float32x4","LinearColor;authored-radiance-plus-explicit-emission;no-exposure","render",["compute-write","compute-read","transfer-read"],"plan-owned",forward+"-lighting","extracted")]).ToList():new List<RenderResourceDeclaration>{new("color","image2D",Profile.HdrColor switch { RenderHdrColorFormat.Rgba16Float => "RGBA16_SFLOAT", RenderHdrColorFormat.Rgba8Unorm => "RGBA8_UNORM", _ => "RGBA32_SFLOAT" },"linear-hdr","render",["color-write","compute-sampled-read"],"plan-owned",forward,"color"),
            new("depth","image2D",capabilities.DepthFormat,"device-depth-zero-to-one","render",["depth-write","compute-sampled-read"],"plan-owned",forward,"depth"),
            new("objectId","image2D","R32_UINT","object-id","render",plan.Passes.Any(p=>p.ReadsMotion)?["color-write","compute-sampled-read","transfer-read"]:["color-write","transfer-read"],"plan-owned",forward,"objectId"),
            new("extracted","buffer","float32x4","LinearColor","render",["compute-write","compute-read"],"plan-owned",forward+"-extract","extracted")};
        if(plan.Deferred is {} outputResources)foreach(var o in outputResources.Outputs.Values)
        {
            rr.Add(new(o.ResourceId,"buffer","float32x4","LinearColor;author-selected-same-frame-G-buffer-expression","render",["compute-write","compute-read","transfer-read"],"plan-owned",o.ResourceId,o.ResourceId));
            if(o.Binding.Shadows.Count>0)
            {
                var shadow=o.Binding.Shadows.Values.Single();string resource="gbuffer-lighting-"+o.ProducerId+"-shadow-parameters";
                rr.Add(new(resource,"buffer","float32","independent-metadata;shared-main-shadow-maps",shadow.IsCascaded?"96-floats":"20-floats",["host-write","compute-read"],"owned-import","lighting-output-binding:"+o.Id,resource));
            }
        }
        if(plan.Deferred is {} layerResources)foreach(var layer in layerResources.Layers.Values)
        {
            string root="gbuffer-"+layer.ProducerId,lightRoot="gbuffer-lighting-"+layer.ProducerId;
            foreach(var a in (layer.DefaultGeometry??layerResources.DefaultGeometry).Layout.Attachments)rr.Add(new(root+"-"+a.Id,"image2D",a.Format,string.Join(";",a.Channels.Select((c,i)=>"rgba"[i]+"="+RenderGBufferLayout.Meaning(c))),"render",["color-write","compute-sampled-read","transfer-read"],"plan-owned",layer.ProducerId,root+"-"+a.Id));
            rr.Add(new(layer.DepthResourceId,"image2D",capabilities.DepthFormat,"device-depth-zero-to-one;same-view-selected-objects","render",["depth-write","compute-sampled-read","transfer-read"],"plan-owned",layer.ProducerId,layer.DepthResourceId));
            rr.Add(new(root+"-objectId","image2D","R32_UINT","exact-object-id;background-zero;explicit-selection","render",["color-write","compute-sampled-read","transfer-read"],"plan-owned",layer.ProducerId,root+"-objectId"));
            rr.Add(new(layer.ColorResourceId,"buffer","float32x4","LinearColor;selected-same-view-G-buffer-radiance","render",["compute-write","compute-read","transfer-read"],"plan-owned",layer.ColorResourceId,layer.ColorResourceId));
            foreach(var shadow in layer.Binding.Shadows.Values)
            {
                var maps=shadow.IsCascaded?shadow.Cascades.Select(c=>(Suffix:"-cascade-"+c.Id,Size:c.Size)).ToArray():[(Suffix:"",Size:shadow.Size)];
                foreach(var map in maps)rr.Add(new(lightRoot+"-shadow"+map.Suffix,"image2D",capabilities.DepthFormat,"directional-device-depth;full-Scene-casters",map.Size+"x"+map.Size,["depth-write","compute-sampled-read","transfer-read"],"plan-owned",layer.ProducerId+"-shadow"+map.Suffix,lightRoot+"-shadow"+map.Suffix));
                rr.Add(new(lightRoot+"-shadow-parameters","buffer","float32","layer-owned-shadow-metadata",shadow.IsCascaded?"96-floats":"20-floats",["host-write","compute-read"],"owned-import","layer-lighting-binding:"+layer.Id,lightRoot+"-shadow-parameters"));
            }
        }
        if(plan.Deferred is {} shadowResources&&shadowResources.Binding.Shadows.Count>0)
        {
            var binding=shadowResources.Binding.Shadows.Single();string root="gbuffer-lighting-"+forward;
            var mapSpecs=binding.Value.IsCascaded?binding.Value.Cascades.Select(c=>(Suffix:"-cascade-"+c.Id,Size:c.Size)).ToArray():[(Suffix:"",Size:binding.Value.Size)];
            foreach(var map in mapSpecs)rr.Add(new(root+"-shadow"+map.Suffix,"image2D",capabilities.DepthFormat,"directional-device-depth;binding="+binding.Key+";producer="+binding.Value.Id+";light="+binding.Value.LightId,map.Size+"x"+map.Size,["depth-write","compute-sampled-read","transfer-read"],"plan-owned",forward+"-lighting-shadow"+map.Suffix,root+"-shadow"+map.Suffix));
            rr.Add(new(root+"-shadow-parameters","buffer","float32","row-viewProjection;optional-light-ordinal;bias;pcf;map-size;explicit-cascade-view-splits-blend",binding.Value.IsCascaded?"96-floats":"20-floats",["host-write","compute-read"],"owned-import","lighting-binding:"+binding.Key,root+"-shadow-parameters"));
        }
        if(plan.Deferred is null)foreach(var sample in genericShadows)
        {
            var shadow=sample.ShadowProducer!;var ids=ForwardRenderer.GenericShadowResources(sample,plan);
            for(int i=0;i<ids.Length;i++){string suffix=shadow.IsCascaded?"-cascade-"+shadow.Cascades[i].Id:"";int size=shadow.IsCascaded?shadow.Cascades[i].Size:shadow.Size;rr.Add(new(ids[i],"image2D",capabilities.DepthFormat,"directional-device-depth;producer="+shadow.Id+";declaration="+shadow.ContentSha256,size+"x"+size,["depth-write","compute-sampled-read","transfer-read"],"plan-owned",shadow.Id+"-depth"+suffix,ids[i]));}
        }
        if (plan.UsesForwardShadows)
            rr.Add(new(ForwardRenderer.LocalShadowResource, "image2D-array", capabilities.DepthFormat,
                "named Forward directional depth layers", "frame-shadow-extent", ["depth-write", "sampled-read", "compute-sampled-read"],
                "renderer-derived", "forward-scene-shadow-depth", ForwardRenderer.LocalShadowResource));
        foreach(var pass in plan.Passes.Where(p=>p.Samples.Values.Any(s=>s.ShadowProducer is not null)))
        {var shadow=pass.Samples.Values.Single(s=>s.ShadowProducer is not null).ShadowProducer!;rr.Add(new("user-uniform-"+pass.Id,"buffer","float32","user-values;resource-sampling;View;directional-shadow-metadata;declaration="+shadow.ContentSha256,shadow.IsCascaded?"appended-96-floats":"appended-20-floats",["host-write","compute-read"],"renderer-derived","shader-binding:"+pass.Id,"user-uniform-"+pass.Id));}
        if(plan.UsesPremultipliedLayer||plan.UsesSortedAlphaLayer)rr.Add(new("premultiplied-layer-scratch","image2D","RGBA32_SFLOAT",
            "linear-HDR;GPU-load-blend-copy;borrow-primary-depth-identity","render",["transfer-write","color-write","transfer-read"],"plan-owned",plan.Passes.Single(p=>p.PremultipliedLayer is not null||p.SortedAlphaLayer is not null).Id,"premultiplied-layer-scratch"));
        rr.AddRange(plan.Passes.Where(p=>p.Kind is not("compute" or "copy" or "image")).Select(p=>new RenderResourceDeclaration(p.Output,"buffer","float32x4",p.OutputSpace.ToString(),"render",p.PremultipliedLayer is not null?["transfer-write","compute-read","transfer-read"]:["compute-write","compute-read","transfer-read"],"plan-owned",p.Id,p.Output)));
        if(plan.Passes.Any(p=>p.ReadsMotion))rr.Add(new(RenderMotionSampling.TableResourceId,"buffer","float32;uint-id-bitcast","current inverseVP;previous completed VP and camera;exact object-id;inverse-current-world * previous-world","bounded-4096-objects",["host-write","compute-read"],"renderer-derived","frame-import",RenderMotionSampling.TableResourceId));
        if(plan.Passes.Any(p=>p.ReadsSurface))
        {
            if(plan.Deferred is { GuideStorage: RenderDeferredGuideStorage.Decoded })rr.Add(new("deferred-guide-buffer","buffer","float32x4","None;decoded-world-normal.xyz;authored-roughness.w;arbitrary-G-buffer-packing","render",["compute-write","compute-read","transfer-read"],"plan-owned",forward+"-guides","deferred-guide-buffer"));
            if(!directGuide&&plan.Passes.Any(p=>p.Shader is not null&&RenderSurfaceSampling.RequiresImage(p.Shader.Program)))rr.Add(new(RenderSurfaceSampling.ResourceId,"image2D","RGBA32_SFLOAT","xyz=unit-world-normal;w=authored-roughness-[0,1];background=0;validity=depth<1","render",[plan.Deferred is null?"color-write":"transfer-write","compute-sampled-read","transfer-read"],"plan-owned",plan.Deferred is null?forward:"deferred-guide-copy",RenderSurfaceSampling.ResourceId));
        }
        rr.AddRange(plan.Histories.Select(h=>new RenderResourceDeclaration(h.Resource,"buffer",h.Format==RenderBufferFormat.Rgba16Float?"float16x4":"float32x4",h.Space.ToString(),h.Extent.Width==0?h.Extent.RelativeLevel==0?"render":"ceil(render/"+(1<<h.Extent.RelativeLevel)+")":h.Extent.Width+"x"+h.Extent.Height,["compute-read","transfer-write"],"renderer-history", "previous-completed-frame",h.Resource)));
        rr.AddRange(plan.Buffers.Select(b=>new RenderResourceDeclaration(b.Resource,"buffer",b.Format==RenderBufferFormat.Rgba16Float?"float16x4":"float32x"+(int)b.Format,b.MipFilter==TextureMipFilter.None?"None":"None;mip="+b.MipFilter,b.Extent.Width==0?b.Extent.RelativeLevel==0?"render":(b.Extent.RoundRenderLevelDown?"floor(render/":"ceil(render/")+(1<<b.Extent.RelativeLevel)+")":b.Extent.Width+"x"+b.Extent.Height,
            new[]{(RenderBufferUsage.StorageRead,"compute-read"),(RenderBufferUsage.StorageWrite,"compute-write"),(RenderBufferUsage.TransferRead,"transfer-read"),(RenderBufferUsage.TransferWrite,"transfer-write"),(RenderBufferUsage.VertexRead,"vertex-input-read")}.Where(v=>(b.Usage&v.Item1)!=0).Select(v=>v.Item2).Concat(plan.MaterialInputs.Any(f=>f.ResourceId==b.Resource)?["fragment-read"]:Array.Empty<string>()).ToArray(),(b.Lifetime==RenderResourceLifetime.FrameTransient?"frame-transient":"plan-owned"),b.DataTexture is not null?"cpu-upload":plan.Passes.Single(p=>p.Writes(b.Resource)).Id,b.Resource)));
        for(int i=0;i<plan.GeometryInputs.Count;i++)
        {
            var input=plan.GeometryInputs[i];var buffer=plan.Buffers.Single(b=>b.Resource==input.ResourceId);
            rr.Add(new("geometry-safe-vertices-"+i,"buffer",ColorPipelinePlan.GeometryVertexAbi,"local Position/Normal/UV;mesh="+input.MeshId,buffer.Extent.Width+"x"+buffer.Extent.Height,["compute-write","vertex-input-read"],"renderer-derived","geometry-guard-"+i,"geometry-safe-vertices-"+i));
        }
        if(plan.UsesGeometryPreviousWorld)rr.Add(new("geometry-previous-world-invalid","buffer",ColorPipelinePlan.GeometryPreviousWorldAbi,"finite xyz=-1;canonical invalid w=-1;completed-owner fallback","max declared previous-World extent",["transfer-write","vertex-input-read"],"renderer-derived","frame-initialization","geometry-previous-world-invalid"));
        if(plan.UsesTransparentTemporalInputs){foreach(var image in plan.Passes.SelectMany(p=>p.Samples.Values).Select(s=>s.ImageProducer).OfType<RenderImage>().Where(i=>i.ForwardTemporalAttachment is not null).DistinctBy(i=>i.ResourceId))rr.Add(new(image.ResourceId,"image2D",image.StorageFormat,image.ResourceId=="transparent-motion"?"previousUv/deviceDepth/valid":image.ResourceId=="transparent-guide"?"currentDeviceDepth/exactIdentity/coverage/reactive":image.ResourceId=="transparent-color"?"premultiplied-transparent-layer/coverage":"sum-source-coverage","render",["color-write","compute-sampled-read","transfer-read"],"renderer-owned","transparent-pass",image.ResourceId));declarations.Add(new("transparent-pass","premultiplied-temporal-raster",["scene:"+scene,"view:"+view,"scene-material-bindings"],["transparent-motion","transparent-guide","transparent-coverage","transparent-color"],[MaterialShaderAuthoring.TransparentTemporalCapability],["opaque-depth-snapshot","transparent-pass"],null));}
        rr.AddRange(plan.Images.Select(i=>new RenderResourceDeclaration(i.Resource,"image2D",ForwardRenderer.ImageFormatName(i.Format),i.Semantic.ToString(),i.Extent.Width==0?"render-level:"+i.Extent.RelativeLevel:i.Extent.Width+"x"+i.Extent.Height,
            i.RasterClear.HasValue?["color-write","compute-sampled-read","transfer-read"]:["transfer-write","compute-sampled-read","transfer-read"],"plan-owned",i.RasterClear.HasValue?forward:"user-"+i.Id,i.Resource)));
        rr.AddRange(plan.Histories.Select(h=>new RenderResourceDeclaration(h.NextResource,"buffer",h.Format==RenderBufferFormat.Rgba16Float?"float16x4":"float32x4",h.Space.ToString(),h.Extent.Width==0?h.Extent.RelativeLevel==0?"render":"ceil(render/"+(1<<h.Extent.RelativeLevel)+")":h.Extent.Width+"x"+h.Extent.Height,["transfer-write","compute-read"],"renderer-history","history-store-"+h.Id,h.NextResource)));
        rr.AddRange(plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.Asset is not null).DistinctBy(s=>s.Resource).Select(s=>new RenderResourceDeclaration(s.Resource,"image2D",s.Asset!.ColorSpace==TextureColorSpace.Srgb?"RGBA8_SRGB":"RGBA8_UNORM",s.Semantic.ToString(),s.Asset.Width+"x"+s.Asset.Height,["compute-sampled-read"],"owned-import","texture:"+s.Asset.ContentSha256,s.Resource)));
        rr.AddRange(plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.CubeAsset is not null).DistinctBy(s=>s.Resource).Select(s=>new RenderResourceDeclaration(s.Resource,"imageCube","RGBA32_SFLOAT","LinearColor;6-faces;+X,-X,+Y,-Y,+Z,-Z;mips="+s.CubeAsset!.MipCount,s.CubeAsset.Size+"x"+s.CubeAsset.Size+"x6",["compute-sampled-read"],"owned-import","cube:"+s.CubeAsset.ContentSha256,s.Resource)));
        rr.Add(new("ui","buffer","float32","UI-quads","output",["host-write","compute-read"],"frame-import","frame-ui","ui"));
        rr.Add(new("output","image2D","RGBA8_UNORM","SrgbColor","output",["transfer-write","transfer-read"],"plan-owned","present-output","output"));
        if(plan.UsesTransparentLayerHistoryAppearance)
            for(int i=0;i<declarations.Count;i++)
                if(declarations[i].Id=="transparent-pass"||declarations[i].Id.StartsWith("history-store-",StringComparison.Ordinal)||plan.InspectTransparentLayerAppearancePasses().Contains(declarations[i].Id,StringComparer.Ordinal))
                    declarations[i]=declarations[i] with{RequiredImplementations=declarations[i].RequiredImplementations.Append(ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability).ToArray()};
        resources=rr.ToArray();passes=declarations.ToArray();
        // Uniform data is deliberately absent: changing values does not recook static topology.
        var identity=new StringBuilder(RenderTargetCompositionJson.WriteDeclaration(this));
        identity.Append('|').Append(capabilities.Backend).Append('|').Append(capabilities.DepthFormat);
        foreach(var p in plan.Passes){identity.Append('|').Append(p.Id).Append(':').Append(p.Kind).Append(':').Append(p.Input).Append(':').Append(p.AuxiliaryInput).Append(':').Append(p.Shader?.Manifest.CacheKey);if(p.UpdateMode!=RenderComputeUpdateMode.EveryFrame)identity.Append(":updateMode=").Append(p.UpdateMode);if(p.ComputePair is {} pair){identity.Append(":pair=").Append(pair.FirstName).Append(":").Append(pair.SecondName).Append("->").Append(pair.SecondResource);foreach(var extra in pair.Extras)identity.Append(":mrt=").Append(extra.Name).Append("->").Append(extra.Resource);}foreach(var s in p.Samples.OrderBy(s=>s.Key,StringComparer.Ordinal))identity.Append(':').Append(s.Key).Append('=').Append(s.Value.Resource).Append('/').Append(s.Value.Filter).Append('/').Append(s.Value.Address);}
        foreach(var p in plan.Passes.Where(p=>p.HistoryClockUniforms.Length>0))
            identity.Append("|history-clocks=").Append(p.Id).Append(':').Append(string.Join(',',p.HistoryClockUniforms));
        foreach(var p in plan.Passes.Where(p=>p.NumericHistoryInputUniforms.Length>0))
            identity.Append("|numeric-history-inputs=").Append(p.Id).Append(':').Append(string.Join(',',p.NumericHistoryInputUniforms));
        foreach(var p in plan.Passes.Where(p=>p.PremultipliedLayer is not null))
            identity.Append("|premultiplied-layer=").Append(p.Id).Append(':').Append(p.Input).Append(':').Append(p.PremultipliedLayer!.DepthResourceId).Append(':').Append(string.Join(',',p.PremultipliedLayer.Selection.ObjectIds));
        foreach(var alpha in plan.Passes.Where(p=>p.SortedAlphaLayer is not null))identity.Append("|sorted-alpha=").Append(alpha.Id).Append(":"+alpha.SortedAlphaLayer!.ProgramId+":"+string.Join(",",alpha.SortedAlphaLayer.Selection.ObjectIds));
        foreach(var sample in plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null))identity.Append("|shadow=").Append(sample.ShadowProducer!.ContentSha256);identity.Append('|').Append(plan.OutputResource);foreach(var h in plan.Histories){identity.Append('|').Append(h.Id).Append('=').Append(h.Source).Append(':').Append(h.Space);if(h.Extent!=RenderBufferExtent.Render)identity.Append(":extent=").Append(h.Extent.Width).Append('x').Append(h.Extent.Height).Append(':').Append(h.Extent.RelativeLevel);if(h.Extent.LayerRows!=0)identity.Append(":layered-rows=").Append(h.Extent.LayerRows).Append(":slice-height=").Append(h.Extent.SliceHeight);if(h.ResetScope!=RenderHistoryResetScope.Shared)identity.Append(":reset-scope=").Append(h.ResetScope);if(h.AppearanceScope!=RenderHistoryAppearanceScope.AllAppearance)identity.Append(":appearance-scope=").Append(h.AppearanceScope);foreach(float f in new[]{h.Initial.X,h.Initial.Y,h.Initial.Z,h.Initial.W})identity.Append(':').Append(BitConverter.SingleToUInt32Bits(f).ToString("x8",System.Globalization.CultureInfo.InvariantCulture));}
        foreach(var b in plan.Buffers){identity.Append('|').Append(b.Id).Append(':').Append(b.Extent.Width).Append('x').Append(b.Extent.Height).Append(':').Append((int)b.Usage);if(b.Extent.RelativeLevel!=0)identity.Append(":render-level=").Append(b.Extent.RelativeLevel);if(b.PostRasterGlsl)identity.Append(":post-raster-glsl");if(b.Extent.LayerRows!=0)identity.Append(":layered-rows=").Append(b.Extent.LayerRows).Append(":slice-height=").Append(b.Extent.SliceHeight);if(b.Format!=RenderBufferFormat.Rgba32Float)identity.Append(":format=").Append(b.Format);if(b.MipFilter!=TextureMipFilter.None)identity.Append(":mip=").Append(b.MipFilter);}
        foreach(var b in plan.Buffers)
            if(b.DataTexture is {} texture)identity.Append("|data-texture=").Append(b.Id).Append(':').Append(texture.ContentSha256).Append(':').Append(texture.Filter).Append(':').Append(texture.Address);
        if(plan.UsesNewResources){identity.Append("|resource-profile=").Append(plan.ResourceProfile);foreach(var b in plan.Buffers)identity.Append("|lifetime=").Append(b.Id).Append(":").Append(b.Lifetime);foreach(var i in plan.Images)identity.Append("|image=").Append(i.Id).Append(":").Append(i.Format).Append(":").Append(i.Semantic);}
        foreach (var image in plan.Images)
            if (image.RasterClear is { } clear)
                foreach (float value in new[] { clear.X, clear.Y, clear.Z, clear.W })
                    identity.Append(':').Append(BitConverter.SingleToUInt32Bits(value).ToString("x8", System.Globalization.CultureInfo.InvariantCulture));
        foreach(var field in plan.MaterialInputs){identity.Append("|material-field=").Append(field.ProgramId).Append('/').Append(field.SampleName).Append(':').Append(field.ResourceId).Append(':').Append(field.Width).Append('x').Append(field.Height).Append(':').Append(field.Filter).Append(':').Append(field.Address);if(field.LayerRows!=0)identity.Append(":layered-rows=").Append(field.LayerRows).Append(":slice-height=").Append(field.SliceHeight);}
        if(plan.StorageBufferBudget!=ColorPipelineBuilder.DefaultStorageBufferBudget)identity.Append("|storage-budget=").Append(plan.StorageBufferBudget);
        foreach(var input in plan.GeometryInputs)
        {
            identity.Append("|geometry=").Append(input.MeshId).Append(':').Append(input.ResourceId).Append(':').Append(ColorPipelinePlan.GeometryVertexAbi);
            foreach(float value in new[]{input.Bounds.Minimum.X,input.Bounds.Minimum.Y,input.Bounds.Minimum.Z,input.Bounds.Maximum.X,input.Bounds.Maximum.Y,input.Bounds.Maximum.Z})identity.Append(':').Append(BitConverter.SingleToUInt32Bits(value).ToString("x8",System.Globalization.CultureInfo.InvariantCulture));
            if(input.WorldGrid is {} grid)identity.Append(":world-grid=").Append(grid.Width).Append('x').Append(grid.Height).Append(':').Append(grid.ObjectId);
            if(input.PreviousWorld is {} previous)identity.Append(":previous-world=").Append(previous.ResourceId).Append(':').Append(previous.ObjectId).Append(':').Append(ColorPipelinePlan.GeometryPreviousWorldAbi);
        }
        if(plan.UsesGeometryHistory)identity.Append("|compute-geometry-history-v1");
        if(plan.Deferred is {} deferredIdentity){identity.Append("|deferred=").Append(deferredIdentity.Layout.ContentSha256).Append(':').Append(deferredIdentity.DefaultGeometry.Manifest.CacheKey).Append(':').Append(deferredIdentity.Lighting.Manifest.CacheKey).Append(':').Append(deferredIdentity.Binding.StaticContentSha256).Append(':').Append(deferredIdentity.MemoryBudget);foreach(var o in deferredIdentity.Outputs.OrderBy(p=>p.Key,StringComparer.Ordinal))identity.Append("|output=").Append(o.Key).Append(':').Append(o.Value.Package.Manifest.CacheKey).Append(':').Append(o.Value.Binding.StaticContentSha256);if(deferredIdentity.GuideStorage!=RenderDeferredGuideStorage.Decoded)identity.Append("|guide-storage=").Append(deferredIdentity.GuideStorage);if(deferredIdentity.Guides is {} guidesIdentity)identity.Append("|guides=").Append(guidesIdentity.Manifest.CacheKey);foreach(var p in deferredIdentity.GeometryPrograms.OrderBy(p=>p.Key,StringComparer.Ordinal))identity.Append('|').Append(p.Key).Append('=').Append(p.Value.Manifest.CacheKey);}
        if(plan.Deferred is {} layerIdentity)foreach(var layer in layerIdentity.Layers.OrderBy(p=>p.Key,StringComparer.Ordinal))
        {
            identity.Append("|layer=").Append(layer.Key).Append(':').Append(layer.Value.Selection.Mode).Append(':').Append(string.Join(',',layer.Value.Selection.ObjectIds)).Append(':').Append(layer.Value.Package.Manifest.CacheKey).Append(':').Append(layer.Value.Binding.StaticContentSha256);
            if(layer.Value.DefaultGeometry is {} layerGeometry)
            {
                identity.Append("|layer-geometry=").Append(layer.Key).Append(':').Append(layerGeometry.Manifest.CacheKey);
                foreach(var program in layer.Value.GeometryPrograms!.OrderBy(p=>p.Key,StringComparer.Ordinal))
                    identity.Append("|layer-program=").Append(layer.Key).Append('/').Append(program.Key).Append(':').Append(program.Value.Manifest.CacheKey);
            }
        }
        foreach(var pass in plan.Passes)
            foreach(var sample in pass.Samples.OrderBy(p=>p.Key,StringComparer.Ordinal).Where(p=>p.Value.IdentityProducer is not null))
                identity.Append("|identity-depth=").Append(pass.Id).Append('/').Append(sample.Key).Append(':').Append(sample.Value.IdentityProducer!.DepthResourceId).Append(':').Append(sample.Value.IdentityProducer.ObjectIdResourceId);
        if(plan.Buffers.Count>0)foreach(var p in plan.Passes)identity.Append('|').Append(p.Id).Append("->").Append(p.Output).Append(':').Append(p.OutputSpace);
        Identity=PostShaderPackage.Hash(Encoding.UTF8.GetBytes(identity.ToString()));
    }
    internal static RenderSelection[] Select(RenderTargetProfile profile,RenderDeviceCapabilities caps,RenderRequirement[] requests,string geometryKind="forward")
    {
        if (profile.HdrColor != RenderHdrColorFormat.Rgba32Float &&
            (geometryKind != "forward" || profile.Target != "windows" || profile.Backend != "vulkan-forward-v1"))
            throw new RenderContractException("RENDER_HDR_COLOR_FORMAT_UNSUPPORTED", $"{profile.HdrColor} main HDR requires Windows Vulkan Forward.");
        RenderTargetCatalog.ValidateCompilation(profile,caps);
        if(requests.Length is <1 or >16||requests.Select(r=>r.Id).Distinct(StringComparer.Ordinal).Count()!=requests.Length)throw new RenderContractException("TARGET_REQUIREMENT");
        if(geometryKind is not("forward" or "deferred"))throw new RenderContractException("TARGET_GEOMETRY_KIND");
        if(geometryKind=="deferred"&&profile.Target!="windows")throw new RenderContractException("DEFERRED_TARGET_UNSUPPORTED: "+profile.Target);
        if(geometryKind=="deferred"&&profile.Msaa!=RenderMsaaSamples.Disabled)throw new RenderContractException("TARGET_FORWARD_MSAA","MSAA requires Forward geometry.");
        string geometry=geometryKind=="deferred"?"deferred-surface-v1":"forward-v1";
        if(!requests.Any(r=>r.Id=="geometry"&&r.Required))throw new RenderContractException(geometryKind=="forward"?"TARGET_FORWARD_REQUIRED":"TARGET_DEFERRED_REQUIRED");
        var supported=caps.Implementations;var enabled=profile.Implementations;
        var msaa=profile.MsaaImplementation;
        var taa = profile.HasForwardTaa ? ForwardTemporalAntialiasing.Implementation : null;
        if (taa is not null && profile.Target != "windows") throw new RenderContractException("TARGET_WEBGPU_TAA_UNSUPPORTED");
        if (taa is not null && (geometryKind != "forward" || msaa is not null || enabled.Contains("fxaa-v1", StringComparer.Ordinal)))
            throw new RenderContractException("FORWARD_TAA_PROFILE_CONFLICT",
                "WindowsForwardTaa requires Forward geometry and single sampling. Select TAA alone or choose a profile with FXAA or MSAA.");
        foreach(var implementation in enabled)if(implementation!=msaa && implementation!=taa && implementation is not("forward-v1" or "deferred-surface-v1" or "bloom-v1" or "fxaa-v1"))throw new RenderContractException("TARGET_IMPLEMENTATION_UNSUPPORTED: profile="+profile.Id+" implementation="+implementation);
        var result=new List<RenderSelection>();
        foreach(var r in requests)
        {
            string[] available=r.Id switch{"geometry"=>[geometry],"bloom"=>["bloom-v1"],"anti-aliasing"=>[taa??msaa??"fxaa-v1"],_=>[]};
            string? picked=r.AllowedImplementations.FirstOrDefault(i=>i!="omit"&&available.Contains(i,StringComparer.Ordinal)&&enabled.Contains(i,StringComparer.Ordinal)&&(i==msaa||i==taa||supported.Contains(i,StringComparer.Ordinal)));
            if(picked is null)
            {
                if(r.Required||!r.AllowedImplementations.Contains("omit",StringComparer.Ordinal))throw new RenderContractException("TARGET_REQUIREMENT_UNSATISFIED: profile="+profile.Id+" requirement="+r.Id+" allowed="+string.Join(',',r.AllowedImplementations));
                result.Add(new(r.Id,false,r.AllowedImplementations,"omit","Explicit optional omission: profile/device has no enabled allowed implementation."));
            }
            else result.Add(new(r.Id,r.Required,r.AllowedImplementations,picked,picked==msaa
                ? "Explicit Forward multisampling; attachment and sample capabilities are checked on the executing device."
                : "Selected first author-allowed implementation enabled by profile and supported by device/backend."));
        }
        if(!result.Any(s=>s.Requirement=="geometry"&&s.Selected==geometry))throw new RenderContractException(geometryKind=="forward"?"TARGET_FORWARD_REQUIRED":"TARGET_DEFERRED_REQUIRED");
        return result.ToArray();
    }
    private void ValidatePlan(ColorPipelinePlan plan)
    {
        plan.ValidateGlslScreenTarget(Profile.Target, Profile.Msaa, plan.Deferred is not null);
        int taaPasses = plan.Passes.Count(p => p.Shader?.Program.EntryPoint == ForwardTemporalAntialiasing.ResolveEntry);
        bool taa = selections.Any(s => s.Requirement == "anti-aliasing" && s.Selected == ForwardTemporalAntialiasing.Implementation);
        if (taaPasses > 0 && Profile.Target != "windows") throw new RenderContractException("TARGET_WEBGPU_TAA_UNSUPPORTED");
        if (Profile.HasForwardTaa != taa || taaPasses != (taa ? 1 : 0))
            throw new RenderContractException("FORWARD_TAA_RESOLVE_REQUIRED", "Pair one TemporalAntialiasing resolve with WindowsForwardTaa.");
        if (plan.PreservesTaaOnValueChange && (!taa ||
            ForwardTemporalAntialiasing.PrivateHistories(plan) is not [{ PreserveTaaOnValueChange: true }, { PreserveTaaOnValueChange: true }] ||
            plan.Histories.Count(h => h.PreserveTaaOnValueChange) != 2))
            throw new RenderContractException("FORWARD_TAA_APPEARANCE_HISTORY");
        if (Profile.Target == "webgpu" && plan.Passes.Any(pass => pass.Shader?.Program.EntryPoint is
            "targetAgxV1" or "targetNeutralV1" or "forwardSsaoVisibility" or "forwardSsaoComposite" or
            "forwardBokeh" or ForwardSelectionOutline.EntryPoint or "forwardColorLut" or "forwardMotionBlur"))
            throw new RenderContractException("TARGET_WEBGPU_POST_EFFECT_UNSUPPORTED");
        if(DisplaySrgbOutput&&Profile.Target!="windows")throw new RenderContractException("COLOR_OUTPUT_DISPLAY_TARGET_UNSUPPORTED");
        if(Profile.Target=="webgpu" && (plan.ResourceProfile==RenderResourceProfile.DeviceBudget
            || plan.Passes.Any(p=>p.Shader?.Program.Capacity==ShaderCapacity.DeviceBudget)))
            throw new RenderContractException("WEBGPU_DEVICE_BUDGET_UNSUPPORTED", "DeviceBudgetはVulkan専用です。WebGPUのdevice limitsと予算は未接続です。");
        if (plan.UsesForwardShadows && (Profile.Target != "windows" || plan.Deferred is not null || !CompiledAgainst.DepthAttachmentSampled))
            throw new RenderContractException("COLOR_FORWARD_DIRECTIONAL_SHADOW_TARGET", "Sample a named sun shadow in Windows HDR Forward.");
        if (plan.Passes.Any(pass => pass.Kind != "shader" && pass.Shader?.Program.IsGlslPass != true
            && pass.Samples.Values.Any(sample => sample.ForwardShadowLightId is not null)))
            throw new RenderContractException("COLOR_FORWARD_DIRECTIONAL_SHADOW_STAGE", "Read the frame's sun from an authored color post pass or GlslScreenTarget.");
        var generic=plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null).Select(s=>s.ShadowProducer!).GroupBy(s=>s.Id,StringComparer.Ordinal).ToArray();
        if(generic.Length>RenderDirectionalShadow.MaximumMaps)throw new RenderContractException("RENDER_SHADOW_CAPACITY");
        if(generic.Any(g=>g.Select(s=>s.ContentSha256).Distinct(StringComparer.Ordinal).Count()!=1))throw new RenderContractException("COLOR_SHADOW_PRODUCER_REQUIRED");
        if(generic.Length>0&&!CompiledAgainst.DepthAttachmentSampled)throw new RenderContractException("RENDER_SHADOW_DEPTH_UNSUPPORTED");
        foreach(var binding in plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null))
        {var shadow=binding.ShadowProducer!;if(shadow.SceneId!=SceneId)throw new RenderContractException("RENDER_SHADOW_SCENE");if(plan.Deferred is {} source&&!source.Binding.Shadows.Values.Any(s=>s.Id==shadow.Id&&s.ContentSha256==shadow.ContentSha256))throw new RenderContractException("COLOR_SHADOW_PRODUCER_REQUIRED");}
        if(plan.Deferred is null&&plan.UsesBufferGuides)throw new RenderContractException("SURFACE_BUFFER_REQUIRES_DEFERRED");
        plan.Deferred?.ValidatePlan(plan);
        plan.ValidatePremultipliedLayerPlan();plan.ValidateSortedAlphaLayerPlan();
        if(plan.UsesPremultipliedLayer&&(GeometryKind!="deferred"||Profile.Target!="windows"
            ||!CompiledAgainst.Supports(RenderPremultipliedLayerDefinition.Capability)
            ||!Profile.RequiredFeatures.Contains(RenderPremultipliedLayerDefinition.Capability,StringComparer.Ordinal)))
            throw new RenderContractException("TARGET_PASS_UNSUPPORTED: premultiplied-layer/explicit-profile-feature-required");
        string materialFieldCapability=plan.Deferred is null?ColorPipelinePlan.ForwardMaterialFieldCapability:MaterialShaderAuthoring.FieldCapability;
        if(plan.UsesMaterialFields&&!CompiledAgainst.Supports(materialFieldCapability))throw new RenderContractException("TARGET_PASS_UNSUPPORTED: material-field/"+materialFieldCapability);
        if(plan.UsesMaterialFields&&plan.Deferred is null&&!Profile.RequiredFeatures.Contains(ColorPipelinePlan.ForwardMaterialFieldCapability,StringComparer.Ordinal))
            throw new RenderContractException("TARGET_PASS_UNSUPPORTED: material-field/"+ColorPipelinePlan.ForwardMaterialFieldCapability+"/profile-feature-required");
        if(plan.UsesComputeGeometry&&!CompiledAgainst.Supports("compute-geometry-v1"))throw new RenderContractException("TARGET_PASS_UNSUPPORTED: geometry-buffer/compute-geometry-v1");
        if(plan.UsesGeometryHistory&&!CompiledAgainst.Supports("compute-geometry-history-v1"))throw new RenderContractException("TARGET_PASS_UNSUPPORTED: geometry-buffer/compute-geometry-history-v1");
        if(plan.UsesGeometryPreviousWorld&&(Profile.Target!="windows"||plan.Deferred?.Layout.UsesDeformationMotion!=true||!CompiledAgainst.Supports(ColorPipelinePlan.GeometryPreviousWorldCapability)))
            throw new RenderContractException("TARGET_PASS_UNSUPPORTED: geometry-previous-world/windows-deferred-deformation-required");
        if(plan.UsesNumericHistoryInputs&&!CompiledAgainst.Supports(ColorPipelinePlan.NumericHistoryInputCapability))
            throw new RenderContractException("TARGET_PASS_UNSUPPORTED: numeric-history-input/"+ColorPipelinePlan.NumericHistoryInputCapability);
        if(plan.UsesTransparentLayerHistoryAppearance&&(GeometryKind!="forward"||!CompiledAgainst.Supports(ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability)||!Profile.RequiredFeatures.Contains(ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability,StringComparer.Ordinal)))throw new RenderContractException("TARGET_PASS_UNSUPPORTED: transparent-layer-history-appearance");
        if(plan.UsesViewHistory&&!CompiledAgainst.Supports(ColorPipelinePlan.ScopedHistoryCapability))throw new RenderContractException("TARGET_PASS_UNSUPPORTED: scoped-history");
        if(plan.UsesTransparentTemporalInputs&&(GeometryKind!="forward"||!CompiledAgainst.Supports(MaterialShaderAuthoring.TransparentTemporalCapability)||!Profile.RequiredFeatures.Contains(MaterialShaderAuthoring.TransparentTemporalCapability,StringComparer.Ordinal)))throw new RenderContractException("TARGET_PASS_UNSUPPORTED: transparent-temporal");
        if(plan.Deferred is {} deferred&&CompiledAgainst.MaxColorAttachments<(uint)(deferred.Layout.ColorAttachmentCount+1))throw new RenderContractException("GBUFFER_DEVICE_ATTACHMENTS");
        if(plan.Deferred is {} layerAttachmentSource&&layerAttachmentSource.Layers.Values.Any(layer=>
            CompiledAgainst.MaxColorAttachments<(uint)((layer.DefaultGeometry??layerAttachmentSource.DefaultGeometry).Layout.ColorAttachmentCount+1)))
            throw new RenderContractException("GBUFFER_DEVICE_ATTACHMENTS");
        if(plan.Deferred?.Layers.Count>0&&(Profile.Target!="windows"||!CompiledAgainst.Supports(RenderDeferredLayerDefinition.Capability)))throw new RenderContractException("TARGET_PASS_UNSUPPORTED: deferred-layer/"+RenderDeferredLayerDefinition.Capability);
        void Need(string capability,string pass){if(!CompiledAgainst.Implementations.Contains(capability,StringComparer.Ordinal))throw new RenderContractException("TARGET_PASS_UNSUPPORTED: pass="+pass+" required="+capability+" profile="+Profile.Id);}
        Need("tone-v1",DisplaySrgbOutput?"present-output":"user-target-tone");
        if(plan.UsesCubes&&!CompiledAgainst.CubeSamplingSupported)throw new RenderContractException("TARGET_CUBE_SAMPLING_UNAVAILABLE: profile="+Profile.Id);
        foreach(var p in plan.Passes){Need(Implementation(p),p.Id);if(p.ComputePair is not null)Need(ComputeShaderAuthoring.PairCapability,p.Id);if(p.ReadsDepth)Need("depth-sampling-v1",p.Id);if(p.ReadsSurface)Need("surface-data-v1",p.Id);if(p.ReadsMotion)Need("rigid-motion-v1",p.Id);if(p.ReadsIdentity){Need("depth-sampling-v1",p.Id);Need(RenderIdentitySampling.Capability,p.Id);if(Profile.Target!="windows")throw new RenderContractException("TARGET_PASS_UNSUPPORTED: identity-depth/windows-deferred-required");if(plan.Deferred is null)throw new RenderContractException("DEFERRED_LAYER_IDENTITY_REQUIRED");}}
        foreach(var p in plan.Passes.Where(p=>p.Samples.Values.Any(s=>s.CubeAsset is not null)))Need("hdr-cube-sampling-v1",p.Id);
        if(plan.Histories.Count>0)Need("history-v1","history-store");
        foreach(var s in selections.Where(s=>s.Requirement is "bloom" or "anti-aliasing"))
        {
            string kind=s.Requirement=="bloom"?"bloom":"fxaa";
            var pass=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-"+kind);
            bool hasPostPass=s.Selected==kind+"-v1";
            if(hasPostPass!=(pass is not null)||pass is not null&&pass.Kind!=kind)throw new RenderContractException("TARGET_PLAN_SELECTION_MISMATCH");
        }
        var tone=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-tone");
        var bloom=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-bloom");var fxaa=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-fxaa");
        if(plan.Passes.Any(p=>p.Id.StartsWith("user-target-",StringComparison.Ordinal)&&p.Id is not("user-target-tone" or "user-target-bloom" or "user-target-fxaa")))throw new RenderContractException("TARGET_RESERVED_PASS_ID");
        if((bloom is not null)!=selections.Any(s=>s.Requirement=="bloom"&&s.Selected=="bloom-v1")||(fxaa is not null)!=selections.Any(s=>s.Requirement=="anti-aliasing"&&s.Selected=="fxaa-v1"))throw new RenderContractException("TARGET_PLAN_SELECTION_MISMATCH");
        if(DisplaySrgbOutput)
        {
            if(tone is not null||bloom is not null)throw ColorOutputContract.DisplayMustBeFinal();
            return;
        }
        if(tone is null)throw new RenderContractException("TARGET_PLAN_SELECTION_MISMATCH");
        if(plan.OutputResource!=(fxaa?.Output??tone.Output)||fxaa is not null&&fxaa.Input!=tone.Output||bloom is not null&&tone.Input!=bloom.Output||bloom?.Shader is not null||fxaa?.Shader is not null)throw new RenderContractException("TARGET_PLAN_SELECTION_MISMATCH");
        var generated=new[]{bloom,tone,fxaa}.Where(p=>p is not null).Select(p=>p!).ToArray();
        if(!plan.Passes.TakeLast(generated.Length).Select(p=>p.Id).SequenceEqual(generated.Select(p=>p.Id)))throw new RenderContractException("TARGET_PLAN_SELECTION_MISMATCH");
        var outputs=generated.Select(p=>p.Output).ToHashSet(StringComparer.Ordinal);
        if(plan.Passes.Take(plan.Passes.Count-generated.Length).Any(p=>outputs.Contains(p.Input)||p.AuxiliaryInput is not null&&outputs.Contains(p.AuxiliaryInput)||p.Samples.Values.Any(s=>outputs.Contains(s.Resource)))||plan.Histories.Any(h=>outputs.Contains(h.Source)))throw new RenderContractException("TARGET_PROFILE_DEPENDENCY");
    }
    /// <summary>Recheck saved selections against the real device. Never silently reselect or remove a pass.</summary>
    internal void ValidateDevice(RenderDeviceCapabilities actual,ColorPipelinePlan plan)
    {
        RenderTargetCatalog.ValidateExecution(Profile,actual);
        if(actual.DepthFormat!=CompiledAgainst.DepthFormat)throw new RenderContractException("TARGET_DEPTH_FORMAT_CHANGED: saved="+CompiledAgainst.DepthFormat+" actual="+actual.DepthFormat);
        var next=Select(Profile,actual,requirements,GeometryKind);if(!next.Select(s=>s.Selected).SequenceEqual(selections.Select(s=>s.Selected)))throw new RenderContractException("TARGET_DEVICE_SELECTION_CHANGED");
        _=new RenderCompositionDeclaration(ForwardId,SceneId,ViewId,Profile,actual,requirements,plan);
    }
}

/// <summary>Initial public Geometry producer and color/resource composition lowering to the existing GPU executor.</summary>
public sealed class RenderTargetCompositionBuilder
{
    public ColorPipelineBuilder Colors {get;}=new();
    private PostShaderPackage? explicitTone;
    internal PostShaderPackage? ExplicitTone=>explicitTone;
    /// <summary>Select the profile final tone and saved exposure. Explicit tone replaces legacy exposure/contrast/saturation.
    /// Changing exposure requires rebuilding the candidate; the accepted plan remains intact on failure.</summary>
    public void SetToneMap(ToneMapOperator toneOperator,float exposure,ShaderDevelopmentCooker cooker)
    {
        ArgumentNullException.ThrowIfNull(cooker);
        if(explicitTone is not null)throw new RenderContractException("TONEMAP_ALREADY_SELECTED");
        var program=RenderToneMapping.WithExposure(toneOperator,exposure);
        explicitTone=cooker.Cook(program,RenderShaderKind.Color).Package;
    }

    /// <summary>Produce encoded sRGB for an authored display pass before profile FXAA.
    /// Finish with a DisplaySrgb shader and pass that output to Compile.</summary>
    public RenderColor ToneMapForDisplay(string id, RenderColor input, ShaderDevelopmentCooker cooker,
        ToneMapOperator? toneOperator = null, float exposure = 1f)
    {
        ArgumentNullException.ThrowIfNull(cooker);
        if (explicitTone is not null) throw new RenderContractException("TONEMAP_ALREADY_SELECTED");
        return toneOperator is { } selected
            ? Colors.Shader(id, input, cooker.Cook(RenderToneMapping.WithExposure(selected, exposure), RenderShaderKind.Color).Package)
            : Colors.ToneMap(id, input);
    }
    private string? forward,scene,view;
    private RenderDeferredPipelineDefinition? deferred;
    internal bool IsDeferred => deferred is not null;
    public RenderForwardOutputs Forward(string id,string sceneId,string viewId)
    {
        if(forward is not null)throw new RenderContractException("TARGET_MULTIPLE_GEOMETRY_UNSUPPORTED");RenderCompositionDeclaration.Id(id);RenderCompositionDeclaration.Id(sceneId);RenderCompositionDeclaration.Id(viewId);
        forward=id;scene=sceneId;view=viewId;return new(Colors.SceneColor,new(Colors));
    }
    public RenderDeferredOutputs Deferred(string id,string sceneId,string viewId,RenderDeferredPipelineDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if(forward is not null)throw new RenderContractException("TARGET_MULTIPLE_GEOMETRY_UNSUPPORTED");
        if(definition.Id!=id||definition.SceneId!=sceneId||definition.ViewId!=viewId)throw new RenderContractException("DEFERRED_DECLARATION_MISMATCH");
        RenderCompositionDeclaration.Id(id);RenderCompositionDeclaration.Id(sceneId);RenderCompositionDeclaration.Id(viewId);
        forward=id;scene=sceneId;view=viewId;deferred=definition;return new(Colors.SceneColor){Definition=definition,Lighting=new System.Collections.ObjectModel.ReadOnlyDictionary<string,RenderColor>(definition.Outputs.ToDictionary(p=>p.Key,p=>new RenderColor(Colors,p.Value.ResourceId,ShaderSemantic.LinearColor),StringComparer.Ordinal)),
            Layers=new System.Collections.ObjectModel.ReadOnlyDictionary<string,RenderDeferredLayerOutputs>(definition.Layers.ToDictionary(p=>p.Key,p=>new RenderDeferredLayerOutputs(new(Colors,p.Value.ColorResourceId,ShaderSemantic.LinearColor),new(Colors,p.Value.DepthResourceId),p.Value.Selection){Identity=new(Colors,p.Value.DepthResourceId,p.Value.IdentityResourceId)},StringComparer.Ordinal))};
    }
    public ColorPipelinePlan Compile(RenderColor linearOutput,RenderTargetProfile profile,RenderDeviceCapabilities capabilities,IEnumerable<RenderRequirement>? requirements=null)
    {
        if(forward is null)throw new RenderContractException("TARGET_FORWARD_REQUIRED");ArgumentNullException.ThrowIfNull(profile);ArgumentNullException.ThrowIfNull(capabilities);
        var aa = profile.HasForwardTaa ? new RenderRequirement("anti-aliasing", true, [ForwardTemporalAntialiasing.Implementation])
            : new RenderRequirement("anti-aliasing", false, [profile.MsaaImplementation ?? "fxaa-v1", "omit"]);
        var requested=requirements?.ToArray()??[new("geometry",true,[deferred is null?"forward-v1":"deferred-surface-v1"]),new("bloom",false,["bloom-v1","omit"]),aa];
        var original=Colors.BuildLinear(linearOutput);
        if(deferred is not null)original=new(original.Passes,original.OutputResource,original.Histories,original.Buffers,original.StorageBufferBudget,original.Images,original.ResourceProfile,original.GeometryInputs,original.MaterialInputs,original.BudgetPolicy){Deferred=deferred};
        return CompileOriginal(forward,scene!,view!,original,profile,capabilities,requested,explicitTone);
    }
    /// <summary>Recompile only explicitly profile-owned effects. Authored shaders, bindings and history stores are retained.</summary>
    public static ColorPipelinePlan Recompile(ColorPipelinePlan plan,RenderTargetProfile profile,RenderDeviceCapabilities capabilities)
        => Recompile(plan,profile,capabilities,null);

    /// <summary>Recompile the profile with an explicit replacement for the owned requirements.</summary>
    public static ColorPipelinePlan Recompile(ColorPipelinePlan plan,RenderTargetProfile profile,RenderDeviceCapabilities capabilities,
        IEnumerable<RenderRequirement>? requirements)
    {
        ArgumentNullException.ThrowIfNull(plan);var declaration=plan.Composition??throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
        var tone=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-tone");var bloom=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-bloom");
        var fxaa=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-fxaa");
        var original=new ColorPipelinePlan(plan.Passes.Where(p=>p.Id is not("user-target-bloom" or "user-target-tone" or "user-target-fxaa")),bloom?.Input??tone?.Input??fxaa?.Input??plan.OutputResource,plan.Histories,plan.Buffers,plan.StorageBufferBudget,plan.Images,plan.ResourceProfile,plan.GeometryInputs,plan.MaterialInputs,plan.BudgetPolicy){Deferred=plan.Deferred};
        return CompileOriginal(declaration.ForwardId,declaration.SceneId,declaration.ViewId,original,profile,capabilities,requirements?.ToArray()??declaration.Requirements,tone?.Shader);
    }
    private static ColorPipelinePlan CompileOriginal(string forward,string scene,string view,ColorPipelinePlan original,RenderTargetProfile profile,RenderDeviceCapabilities capabilities,RenderRequirement[] requested,PostShaderPackage? explicitTone)
    {
        original.ValidateGlslScreenTarget(profile.Target, profile.Msaa, original.Deferred is not null);
        if (original.HasRasterOutputs) original.ValidateRasterTarget(profile.Target, profile.Msaa);
        if(profile.Msaa!=RenderMsaaSamples.Disabled&&original.Passes.Any(pass=>pass.Kind=="fxaa"))
            throw new RenderContractException("FORWARD_MSAA_FXAA_CONFLICT","Omit the explicit FXAA pass when selecting MSAA.");
        if(original.UsesGlslPasses&&profile.Target!="windows")throw new RenderContractException("GLSL_PASS_TARGET_UNSUPPORTED","GLSL fullscreen passes require Windows Vulkan.");
        if(original.UsesDataTextures&&profile.Target!="windows")throw new RenderContractException("DATA_TEXTURE_TARGET_UNSUPPORTED","CPU data texture uploads require Windows Vulkan.");
        var selected=RenderCompositionDeclaration.Select(profile,capabilities,requested,original.Deferred is null?"forward":"deferred");var passes=original.Passes.ToList();
        string output=original.OutputResource;
        void Add(string id,string kind,ShaderSemantic space,PostShaderPackage? shader=null){string full="user-target-"+id;if(passes.Any(p=>p.Id==full))throw new RenderContractException("TARGET_RESERVED_PASS_ID: "+full);string resource="user-color-target-"+id;passes.Add(new(full,kind,output,null,resource,space,shader,[],new(StringComparer.Ordinal)));output=resource;}
        bool bloom=selected.Any(s=>s.Selected=="bloom-v1");
        if(original.HasDisplaySrgbOutput&&(explicitTone is not null||bloom))throw ColorOutputContract.DisplayMustBeFinal();
        if(!original.HasDisplaySrgbOutput)
        {
            if(bloom)Add("bloom","bloom",ShaderSemantic.LinearColor);
            Add("tone",explicitTone is null?"tone":"shader",ShaderSemantic.SrgbColor,explicitTone);
        }
        if(selected.Any(s=>s.Selected=="fxaa-v1"))Add("fxaa","fxaa",ShaderSemantic.SrgbColor);
        int shaders=passes.Count(p=>p.Shader is not null),textures=passes.SelectMany(p=>p.Samples.Values).Where(s=>s.Asset is not null||s.CubeAsset is not null).Select(s=>s.Resource).Distinct(StringComparer.Ordinal).Count();
        int shadowMaps=passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null).DistinctBy(s=>s.ShadowProducer!.Id).Sum(s=>s.ShadowProducer!.CascadeCount);
        int combined=passes.Count+original.Images.Count+original.Histories.Count+original.GeometryInputs.Count*3+(original.Deferred is null?shadowMaps:0);
        int pairs=passes.Count(p=>p.ComputePair is not null),previousWorld=original.UsesGeometryPreviousWorld?1:0;
        int extraOutputs=passes.Sum(pass=>pass.ComputePair?.Extras.Length??0);
        int surface=passes.Any(p=>p.ReadsSurface)?1:0,motion=passes.Any(p=>p.ReadsMotion)?1:0;
        int fixedResources=RenderResourceLimits.FixedResourceReservation(original.ResourceProfile);
        int estimatedResources=fixedResources+passes.Count+pairs+extraOutputs+shaders+original.Buffers.Count(b=>b.DataTexture is not null)+2*original.Histories.Count+textures+2*original.Images.Count+original.GeometryInputs.Count*3+previousWorld+surface+motion+shadowMaps;
        if(passes.Count>RenderResourceLimits.Passes(original.ResourceProfile)||combined>RenderResourceLimits.Combined(original.ResourceProfile)||estimatedResources>RenderResourceLimits.GraphResources(original.ResourceProfile))
        {
            var error=new RenderContractException("COLOR_HISTORY_GRAPH_BUDGET");
            error.Data["phase"]="target-compile";error.Data["profile"]=original.ResourceProfile.ToString();
            error.Data["combined"]=combined;error.Data["combinedLimit"]=RenderResourceLimits.Combined(original.ResourceProfile);
            error.Data["estimatedResources"]=estimatedResources;error.Data["resourceLimit"]=RenderResourceLimits.GraphResources(original.ResourceProfile);
            error.Data["fixedResources"]=fixedResources;error.Data["passes"]=passes.Count;error.Data["passLimit"]=RenderResourceLimits.Passes(original.ResourceProfile);
            error.Data["computePairs"]=pairs;error.Data["shaders"]=shaders;error.Data["textures"]=textures;
            error.Data["images"]=original.Images.Count;error.Data["histories"]=original.Histories.Count;error.Data["geometryInputs"]=original.GeometryInputs.Count;
            error.Data["previousWorldFallback"]=previousWorld;error.Data["surface"]=surface;error.Data["motion"]=motion;error.Data["shadowMaps"]=shadowMaps;
            throw error;
        }
        var plan=new ColorPipelinePlan(passes,output,original.Histories,original.Buffers,original.StorageBufferBudget,original.Images,original.ResourceProfile,original.GeometryInputs,original.MaterialInputs,original.BudgetPolicy){Deferred=original.Deferred};return new(passes,output,original.Histories,original.Buffers,original.StorageBufferBudget,original.Images,original.ResourceProfile,original.GeometryInputs,original.MaterialInputs,original.BudgetPolicy){Deferred=original.Deferred,Composition=new(forward,scene,view,profile,capabilities,requested,plan)};
    }
}
