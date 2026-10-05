using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Same-frame device depth from the single declared Geometry producer.</summary>
public sealed class RenderDepth
{
    internal ColorPipelineBuilder Owner {get;}
    public string ResourceId=>"depth";
    internal RenderDepth(ColorPipelineBuilder owner)=>Owner=owner;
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
    public RenderNormal Normal=>Color.Owner.SceneNormal;
    public RenderRoughness Roughness=>Color.Owner.SceneRoughness;
    public RenderMotion Motion=>Color.Owner.SceneMotion;
}
/// <summary>Authored Deferred HDR and explicit same-frame guides. Depth/ObjectId use the G-buffer; Normal/Roughness use the owned canonical packing recipe.</summary>
public sealed record RenderDeferredOutputs(RenderColor Color) : IRenderScreenOutputs
{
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
    public RenderTargetProfile(string id,int version,string target,IEnumerable<string> implementations,
        string backend="vulkan-forward-v1",IEnumerable<string>? requiredFeatures=null)
    {
        RenderCompositionDeclaration.Id(id);if(version is <1 or >65535)throw new RenderContractException("TARGET_PROFILE_VERSION");
        _=RenderTargetCatalog.Get(target);RenderCompositionDeclaration.Id(backend);
        this.implementations=implementations?.ToArray()??throw new RenderContractException("TARGET_PROFILE_IMPLEMENTATIONS");
        if(this.implementations.Length is <1 or >16||this.implementations.Distinct(StringComparer.Ordinal).Count()!=this.implementations.Length)throw new RenderContractException("TARGET_PROFILE_IMPLEMENTATIONS");
        foreach(var value in this.implementations)RenderCompositionDeclaration.Id(value);
        this.requiredFeatures=requiredFeatures?.ToArray()??[];
        if(this.requiredFeatures.Length>16||this.requiredFeatures.Distinct(StringComparer.Ordinal).Count()!=this.requiredFeatures.Length)throw new RenderContractException("TARGET_PROFILE_FEATURES");
        foreach(var value in this.requiredFeatures)RenderCompositionDeclaration.Id(value);
        Id=id;Version=version;Target=target;Backend=backend;
    }
    public static RenderTargetProfile WindowsStandard=>new("windows-standard",1,"windows",["forward-v1","bloom-v1","fxaa-v1"]);
    public static RenderTargetProfile WindowsLight=>new("windows-light",1,"windows",["forward-v1"]);
    public static RenderTargetProfile WindowsDeferred=>new("windows-deferred",1,"windows",["deferred-surface-v1","bloom-v1","fxaa-v1"]);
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
    public string HistoryPolicy=>"failed-candidate-keeps-old; successful-profile-swap-cold-reset; restore-cold-initial";
    public RenderRequirement[] Requirements=>requirements.ToArray();
    public RenderSelection[] InspectSelections()=>selections.Select(s=>s with{Allowed=s.Allowed.ToArray()}).ToArray();
    public RenderPassDeclaration[] InspectPasses()=>passes.Select(p=>p with{Inputs=p.Inputs.ToArray(),Outputs=p.Outputs.ToArray(),RequiredImplementations=p.RequiredImplementations.ToArray(),LoweredPasses=p.LoweredPasses.ToArray()}).ToArray();
    public RenderResourceDeclaration[] InspectResources()=>resources.Select(r=>r with{Usage=r.Usage.ToArray()}).ToArray();
    private static string Implementation(ColorPassDefinition pass)=>pass.Kind switch{"compute"=>"numeric-compute-v1","copy"=>"buffer-copy-v1","image"=>"sampled-image-v1",_=>pass.Shader is null?pass.Kind+"-v1":"color-shader-v1"};
    internal static void Id(string value){if(value is not{Length:>0 and <=48}||!value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))throw new RenderContractException("TARGET_DECLARATION_ID");}
    internal RenderCompositionDeclaration(string forward,string scene,string view,RenderTargetProfile profile,RenderDeviceCapabilities capabilities,RenderRequirement[] requirements,ColorPipelinePlan plan)
    {
        Id(forward);Id(scene);Id(view);ForwardId=forward;SceneId=scene;ViewId=view;Profile=profile;CompiledAgainst=capabilities;
        GeometryKind=plan.Deferred is null?"forward":"deferred";
        if(plan.Deferred is {} deferred&&(deferred.Id!=forward||deferred.SceneId!=scene||deferred.ViewId!=view))throw new RenderContractException("DEFERRED_DECLARATION_MISMATCH");
        this.requirements=requirements.ToArray();selections=Select(profile,capabilities,requirements,GeometryKind);
        ValidatePlan(plan);
        bool readsDeferredGuides=plan.Deferred is not null&&plan.Passes.Any(p=>p.ReadsDepth||p.ReadsSurface||p.ReadsMotion);
        string geometryDepth=readsDeferredGuides?"depth":"gbuffer-"+forward+"-depth";
        string geometryIdentity=readsDeferredGuides?"objectId":"gbuffer-"+forward+"-objectId";
        var declarations=plan.Deferred is {} df?new List<RenderPassDeclaration>{
            new(forward,"surface-raster",["scene:"+scene,"view:"+view,"scene-material-bindings"],df.Layout.Attachments.Select(a=>"gbuffer-"+forward+"-"+a.Id).Concat([geometryDepth,geometryIdentity]).ToArray(),["deferred-surface-v1"],["gbuffer-"+forward+"-raster"],df.DefaultGeometry.Manifest.CacheKey),
            new(forward+"-lighting","authored-gbuffer-lighting",df.Layout.Attachments.Select(a=>"gbuffer-"+forward+"-"+a.Id).Concat([geometryDepth,geometryIdentity,"view:"+view,"deferred-lighting-bindings"]).ToArray(),["extracted"],["deferred-surface-v1"],["gbuffer-lighting-"+forward+"-compute"],df.Lighting.Manifest.CacheKey)
        }:new List<RenderPassDeclaration>{new(forward,"forward-geometry",["scene:"+scene,"view:"+view,"scene-material-bindings"],["color","depth","objectId"],["forward-v1"],["shadow-pass","forward-pass"],null),
            new(forward+"-extract","hdr-extract",["color"],["extracted"],["tone-v1"],["extract-pass"],null)};
        if(plan.Deferred is {} deferredShadow&&deferredShadow.Binding.Shadows.Count>0)
        {
            string root="gbuffer-lighting-"+forward;
            var shadow=deferredShadow.Binding.Shadows.Values.Single();
            var maps=shadow.IsCascaded?shadow.Cascades.Select(c=>(Suffix:"-cascade-"+c.Id,Id:c.Id)).ToArray():[(Suffix:"",Id:"")];
            declarations[1]=declarations[1] with{Inputs=declarations[1].Inputs.Concat(maps.Select(m=>root+"-shadow"+m.Suffix)).Append(root+"-shadow-parameters").ToArray()};
            foreach(var map in maps.Reverse())declarations.Insert(1,new(forward+"-lighting-shadow"+map.Suffix,"directional-shadow-depth",["scene:"+scene,"scene-material-bindings","deferred-lighting-bindings"],[root+"-shadow"+map.Suffix],["deferred-surface-v1"],[root+"-shadow-producer"+map.Suffix],null));
        }
        if(plan.Deferred is {} guidesSource && plan.Passes.Any(p=>p.ReadsSurface))
        {
            declarations.Add(new(forward+"-guides","gbuffer-surface-guides",guidesSource.Layout.Attachments.Select(a=>"gbuffer-"+forward+"-"+a.Id).Concat([geometryDepth,geometryIdentity,"view:"+view]).ToArray(),["deferred-guide-buffer"],["deferred-surface-v1","surface-data-v1"],["gbuffer-lighting-"+guidesSource.GuidesProducerId+"-compute"],guidesSource.Guides!.Manifest.CacheKey));
            if(plan.Passes.Any(p=>p.Shader is not null&&RenderSurfaceSampling.RequiresImage(p.Shader.Program)))declarations.Add(new("deferred-guide-copy","surface-guide-copy",["deferred-guide-buffer"],[RenderSurfaceSampling.ResourceId],["surface-data-v1"],["deferred-guide-copy"],null));
        }
        var genericShadows=plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null).GroupBy(s=>s.ShadowProducer!.Id,StringComparer.Ordinal).Select(g=>g.First()).ToArray();
        if(plan.Deferred is null)foreach(var sample in genericShadows)
        {
            var shadow=sample.ShadowProducer!;var ids=ForwardRenderer.GenericShadowResources(sample,plan);
            for(int i=0;i<ids.Length;i++){string suffix=shadow.IsCascaded?"-cascade-"+shadow.Cascades[i].Id:"";declarations.Insert(i,new(shadow.Id+"-depth"+suffix,"directional-shadow-depth",["scene:"+scene,"scene-material-bindings"],[ids[i]],["forward-v1"],["directional-shadow-pass-"+shadow.Id+suffix],null));}
        }
        declarations.AddRange(plan.Passes.Select(p=>new RenderPassDeclaration(p.Id,p.Kind,(p.Kind=="compute"?Array.Empty<string>():new[]{p.Input}).Concat(p.AuxiliaryInput is null?[]:new[]{p.AuxiliaryInput}).Concat(p.ReadsDepth?new[]{"depth"}:[]).Concat(p.ReadsMotion?new[]{RenderMotionSampling.TableResourceId}:[]).Concat(p.Samples.Values.SelectMany(s=>s.ShadowProducer is not null?ForwardRenderer.GenericShadowResources(s,plan):[s.Resource])).Concat(p.Samples.Values.Any(s=>s.ShadowProducer is not null)?["user-uniform-"+p.Id]:[]).Distinct(StringComparer.Ordinal).ToArray(),[p.Output],new[]{Implementation(p)}.Concat(p.ReadsDepth||p.Samples.Values.Any(s=>s.ShadowProducer is not null)?new[]{"depth-sampling-v1"}:[]).Concat(p.ReadsSurface?new[]{"surface-data-v1"}:[]).Concat(p.ReadsMotion?new[]{"rigid-motion-v1"}:[]).ToArray(),p.Kind=="image"?["image-packing-pass-"+plan.Images.Single(i=>i.Resource==p.Output).Id,p.Id]:[p.Id],p.Shader?.Manifest.CacheKey)));
        if(plan.Deferred is null && plan.Passes.Any(p=>p.ReadsSurface)){int geometry=declarations.FindIndex(p=>p.Kind=="forward-geometry");declarations[geometry]=declarations[geometry] with{Outputs=declarations[geometry].Outputs.Concat([RenderSurfaceSampling.ResourceId]).ToArray(),RequiredImplementations=declarations[geometry].RequiredImplementations.Concat(["surface-data-v1"]).ToArray()};}
        declarations.AddRange(plan.Histories.Select(h=>new RenderPassDeclaration("history-store-"+h.Id,"history-store",[h.Source],[h.NextResource],["history-v1"],["history-store-"+h.Id],null)));
        declarations.Add(new("present-output","output-compose",[plan.OutputResource,"ui"],["output"],["tone-v1"],["scale-pass","ui-pack-pass","output-copy-pass"],null));
        if(declarations.Select(p=>p.Id).Distinct(StringComparer.Ordinal).Count()!=declarations.Count)throw new RenderContractException("TARGET_PASS_ID_COLLISION");
        passes=declarations.ToArray();
        var rr=plan.Deferred is {} deferredResources?deferredResources.Layout.Attachments.Select(a=>new RenderResourceDeclaration("gbuffer-"+forward+"-"+a.Id,"image2D",a.Format,string.Join(";",a.Channels.Select((c,i)=>"rgba"[i]+"="+RenderGBufferLayout.Meaning(c))),"render",["color-write","compute-sampled-read","transfer-read"],"plan-owned",forward,"gbuffer-"+forward+"-"+a.Id)).Concat([
            new(geometryDepth,"image2D",capabilities.DepthFormat,readsDeferredGuides?"device-depth-zero-to-one;same-frame-G-buffer-alias":"device-depth-zero-to-one","render",["depth-write","compute-sampled-read","transfer-read"],"plan-owned",forward,geometryDepth),
            new(geometryIdentity,"image2D","R32_UINT",readsDeferredGuides?"exact-object-id-background-zero;same-frame-G-buffer-alias":"exact-object-id-background-zero","render",["color-write","compute-sampled-read","transfer-read"],"plan-owned",forward,geometryIdentity),
            new("extracted","buffer","float32x4","LinearColor;authored-radiance-plus-explicit-emission;no-exposure","render",["compute-write","compute-read","transfer-read"],"plan-owned",forward+"-lighting","extracted")]).ToList():new List<RenderResourceDeclaration>{new("color","image2D","RGBA32_SFLOAT","linear-hdr","render",["color-write","compute-sampled-read"],"plan-owned",forward,"color"),
            new("depth","image2D",capabilities.DepthFormat,"device-depth-zero-to-one","render",["depth-write","compute-sampled-read"],"plan-owned",forward,"depth"),
            new("objectId","image2D","R32_UINT","object-id","render",plan.Passes.Any(p=>p.ReadsMotion)?["color-write","compute-sampled-read","transfer-read"]:["color-write","transfer-read"],"plan-owned",forward,"objectId"),
            new("extracted","buffer","float32x4","LinearColor","render",["compute-write","compute-read"],"plan-owned",forward+"-extract","extracted")};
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
        foreach(var pass in plan.Passes.Where(p=>p.Samples.Values.Any(s=>s.ShadowProducer is not null)))
        {var shadow=pass.Samples.Values.Single(s=>s.ShadowProducer is not null).ShadowProducer!;rr.Add(new("user-uniform-"+pass.Id,"buffer","float32","user-values;resource-sampling;View;directional-shadow-metadata;declaration="+shadow.ContentSha256,shadow.IsCascaded?"appended-96-floats":"appended-20-floats",["host-write","compute-read"],"renderer-derived","shader-binding:"+pass.Id,"user-uniform-"+pass.Id));}
        rr.AddRange(plan.Passes.Where(p=>p.Kind is not("compute" or "copy" or "image")).Select(p=>new RenderResourceDeclaration(p.Output,"buffer","float32x4",p.OutputSpace.ToString(),"render",["compute-write","compute-read","transfer-read"],"plan-owned",p.Id,p.Output)));
        if(plan.Passes.Any(p=>p.ReadsMotion))rr.Add(new(RenderMotionSampling.TableResourceId,"buffer","float32;uint-id-bitcast","current inverseVP;previous completed VP and camera;exact object-id;inverse-current-world * previous-world","bounded-4096-objects",["host-write","compute-read"],"renderer-derived","frame-import",RenderMotionSampling.TableResourceId));
        if(plan.Passes.Any(p=>p.ReadsSurface))
        {
            if(plan.Deferred is not null)rr.Add(new("deferred-guide-buffer","buffer","float32x4","None;decoded-world-normal.xyz;authored-roughness.w;arbitrary-G-buffer-packing","render",["compute-write","compute-read","transfer-read"],"plan-owned",forward+"-guides","deferred-guide-buffer"));
            if(plan.Passes.Any(p=>p.Shader is not null&&RenderSurfaceSampling.RequiresImage(p.Shader.Program)))rr.Add(new(RenderSurfaceSampling.ResourceId,"image2D","RGBA32_SFLOAT","xyz=unit-world-normal;w=authored-roughness-[0,1];background=0;validity=depth<1","render",[plan.Deferred is null?"color-write":"transfer-write","compute-sampled-read","transfer-read"],"plan-owned",plan.Deferred is null?forward:"deferred-guide-copy",RenderSurfaceSampling.ResourceId));
        }
        rr.AddRange(plan.Histories.Select(h=>new RenderResourceDeclaration(h.Resource,"buffer","float32x4",h.Space.ToString(),"render",["compute-read","transfer-write"],"renderer-history", "previous-completed-frame",h.Resource)));
        rr.AddRange(plan.Buffers.Select(b=>new RenderResourceDeclaration(b.Resource,"buffer","float32x"+(int)b.Format,"None",b.Extent.Width==0?b.Extent.RelativeLevel==0?"render":"ceil(render/"+(1<<b.Extent.RelativeLevel)+")":b.Extent.Width+"x"+b.Extent.Height,
            new[]{(RenderBufferUsage.StorageRead,"compute-read"),(RenderBufferUsage.StorageWrite,"compute-write"),(RenderBufferUsage.TransferRead,"transfer-read"),(RenderBufferUsage.TransferWrite,"transfer-write")}.Where(v=>(b.Usage&v.Item1)!=0).Select(v=>v.Item2).ToArray(),(b.Lifetime==RenderResourceLifetime.FrameTransient?"frame-transient":"plan-owned"),plan.Passes.Single(p=>p.Output==b.Resource).Id,b.Resource)));
        rr.AddRange(plan.Images.Select(i=>new RenderResourceDeclaration(i.Resource,"image2D",ForwardRenderer.ImageFormatName(i.Format),i.Semantic.ToString(),i.Extent.Width==0?"render-level:"+i.Extent.RelativeLevel:i.Extent.Width+"x"+i.Extent.Height,["transfer-write","compute-sampled-read","transfer-read"],"plan-owned","user-"+i.Id,i.Resource)));
        rr.AddRange(plan.Histories.Select(h=>new RenderResourceDeclaration(h.NextResource,"buffer","float32x4",h.Space.ToString(),"render",["transfer-write","compute-read"],"renderer-history","history-store-"+h.Id,h.NextResource)));
        rr.AddRange(plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.Asset is not null).DistinctBy(s=>s.Resource).Select(s=>new RenderResourceDeclaration(s.Resource,"image2D",s.Asset!.ColorSpace==TextureColorSpace.Srgb?"RGBA8_SRGB":"RGBA8_UNORM",s.Semantic.ToString(),s.Asset.Width+"x"+s.Asset.Height,["compute-sampled-read"],"owned-import","texture:"+s.Asset.ContentSha256,s.Resource)));
        rr.Add(new("ui","buffer","float32","UI-quads","output",["host-write","compute-read"],"frame-import","frame-ui","ui"));
        rr.Add(new("output","image2D","RGBA8_UNORM","SrgbColor","output",["transfer-write","transfer-read"],"plan-owned","present-output","output"));
        resources=rr.ToArray();
        // Uniform data is deliberately absent: changing values does not recook static topology.
        var identity=new StringBuilder(RenderTargetCompositionJson.WriteDeclaration(this));
        identity.Append('|').Append(capabilities.Backend).Append('|').Append(capabilities.DepthFormat);
        foreach(var p in plan.Passes){identity.Append('|').Append(p.Id).Append(':').Append(p.Kind).Append(':').Append(p.Input).Append(':').Append(p.AuxiliaryInput).Append(':').Append(p.Shader?.Manifest.CacheKey);foreach(var s in p.Samples.OrderBy(s=>s.Key,StringComparer.Ordinal))identity.Append(':').Append(s.Key).Append('=').Append(s.Value.Resource).Append('/').Append(s.Value.Filter).Append('/').Append(s.Value.Address);}
        foreach(var sample in plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null))identity.Append("|shadow=").Append(sample.ShadowProducer!.ContentSha256);identity.Append('|').Append(plan.OutputResource);foreach(var h in plan.Histories){identity.Append('|').Append(h.Id).Append('=').Append(h.Source).Append(':').Append(h.Space);foreach(float f in new[]{h.Initial.X,h.Initial.Y,h.Initial.Z,h.Initial.W})identity.Append(':').Append(BitConverter.SingleToUInt32Bits(f).ToString("x8",System.Globalization.CultureInfo.InvariantCulture));}
        foreach(var b in plan.Buffers){identity.Append('|').Append(b.Id).Append(':').Append(b.Extent.Width).Append('x').Append(b.Extent.Height).Append(':').Append((int)b.Usage);if(b.Extent.RelativeLevel!=0)identity.Append(":render-level=").Append(b.Extent.RelativeLevel);if(b.Format!=RenderBufferFormat.Rgba32Float)identity.Append(":format=").Append(b.Format);}
        if(plan.UsesNewResources){identity.Append("|resource-profile=").Append(plan.ResourceProfile);foreach(var b in plan.Buffers)identity.Append("|lifetime=").Append(b.Id).Append(":").Append(b.Lifetime);foreach(var i in plan.Images)identity.Append("|image=").Append(i.Id).Append(":").Append(i.Format).Append(":").Append(i.Semantic);}
        if(plan.StorageBufferBudget!=ColorPipelineBuilder.DefaultStorageBufferBudget)identity.Append("|storage-budget=").Append(plan.StorageBufferBudget);
        if(plan.Deferred is {} deferredIdentity){identity.Append("|deferred=").Append(deferredIdentity.Layout.ContentSha256).Append(':').Append(deferredIdentity.DefaultGeometry.Manifest.CacheKey).Append(':').Append(deferredIdentity.Lighting.Manifest.CacheKey).Append(':').Append(deferredIdentity.Binding.StaticContentSha256).Append(':').Append(deferredIdentity.MemoryBudget);if(deferredIdentity.Guides is {} guidesIdentity)identity.Append("|guides=").Append(guidesIdentity.Manifest.CacheKey);foreach(var p in deferredIdentity.GeometryPrograms.OrderBy(p=>p.Key,StringComparer.Ordinal))identity.Append('|').Append(p.Key).Append('=').Append(p.Value.Manifest.CacheKey);}
        if(plan.Buffers.Count>0)foreach(var p in plan.Passes)identity.Append('|').Append(p.Id).Append("->").Append(p.Output).Append(':').Append(p.OutputSpace);
        Identity=PostShaderPackage.Hash(Encoding.UTF8.GetBytes(identity.ToString()));
    }
    internal static RenderSelection[] Select(RenderTargetProfile profile,RenderDeviceCapabilities caps,RenderRequirement[] requests,string geometryKind="forward")
    {
        RenderTargetCatalog.ValidateCompilation(profile,caps);
        if(requests.Length is <1 or >16||requests.Select(r=>r.Id).Distinct(StringComparer.Ordinal).Count()!=requests.Length)throw new RenderContractException("TARGET_REQUIREMENT");
        if(geometryKind is not("forward" or "deferred"))throw new RenderContractException("TARGET_GEOMETRY_KIND");
        if(geometryKind=="deferred"&&profile.Target!="windows")throw new RenderContractException("DEFERRED_TARGET_UNSUPPORTED: "+profile.Target);
        string geometry=geometryKind=="deferred"?"deferred-surface-v1":"forward-v1";
        if(!requests.Any(r=>r.Id=="geometry"&&r.Required))throw new RenderContractException(geometryKind=="forward"?"TARGET_FORWARD_REQUIRED":"TARGET_DEFERRED_REQUIRED");
        var supported=caps.Implementations;var enabled=profile.Implementations;
        foreach(var implementation in enabled)if(implementation is not("forward-v1" or "deferred-surface-v1" or "bloom-v1" or "fxaa-v1"))throw new RenderContractException("TARGET_IMPLEMENTATION_UNSUPPORTED: profile="+profile.Id+" implementation="+implementation);
        var result=new List<RenderSelection>();
        foreach(var r in requests)
        {
            string[] available=r.Id switch{"geometry"=>[geometry],"bloom"=>["bloom-v1"],"anti-aliasing"=>["fxaa-v1"],_=>[]};
            string? picked=r.AllowedImplementations.FirstOrDefault(i=>i!="omit"&&available.Contains(i,StringComparer.Ordinal)&&enabled.Contains(i,StringComparer.Ordinal)&&supported.Contains(i,StringComparer.Ordinal));
            if(picked is null)
            {
                if(r.Required||!r.AllowedImplementations.Contains("omit",StringComparer.Ordinal))throw new RenderContractException("TARGET_REQUIREMENT_UNSATISFIED: profile="+profile.Id+" requirement="+r.Id+" allowed="+string.Join(',',r.AllowedImplementations));
                result.Add(new(r.Id,false,r.AllowedImplementations,"omit","Explicit optional omission: profile/device has no enabled allowed implementation."));
            }
            else result.Add(new(r.Id,r.Required,r.AllowedImplementations,picked,"Selected first author-allowed implementation enabled by profile and supported by device/backend."));
        }
        if(!result.Any(s=>s.Requirement=="geometry"&&s.Selected==geometry))throw new RenderContractException(geometryKind=="forward"?"TARGET_FORWARD_REQUIRED":"TARGET_DEFERRED_REQUIRED");
        return result.ToArray();
    }
    private void ValidatePlan(ColorPipelinePlan plan)
    {
        var generic=plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null).Select(s=>s.ShadowProducer!).GroupBy(s=>s.Id,StringComparer.Ordinal).ToArray();
        if(generic.Length>RenderDirectionalShadow.MaximumMaps)throw new RenderContractException("RENDER_SHADOW_CAPACITY");
        if(generic.Any(g=>g.Select(s=>s.ContentSha256).Distinct(StringComparer.Ordinal).Count()!=1))throw new RenderContractException("COLOR_SHADOW_PRODUCER_REQUIRED");
        if(generic.Length>0&&!CompiledAgainst.DepthAttachmentSampled)throw new RenderContractException("RENDER_SHADOW_DEPTH_UNSUPPORTED");
        foreach(var binding in plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null))
        {var shadow=binding.ShadowProducer!;if(shadow.SceneId!=SceneId)throw new RenderContractException("RENDER_SHADOW_SCENE");if(plan.Deferred is {} source&&!source.Binding.Shadows.Values.Any(s=>s.Id==shadow.Id&&s.ContentSha256==shadow.ContentSha256))throw new RenderContractException("COLOR_SHADOW_PRODUCER_REQUIRED");}
        if(plan.Deferred is null&&plan.UsesBufferGuides)throw new RenderContractException("SURFACE_BUFFER_REQUIRES_DEFERRED");
        plan.Deferred?.ValidatePlan(plan);
        if(plan.Deferred is {} deferred&&CompiledAgainst.MaxColorAttachments<(uint)(deferred.Layout.ColorAttachmentCount+1))throw new RenderContractException("GBUFFER_DEVICE_ATTACHMENTS");
        void Need(string capability,string pass){if(!CompiledAgainst.Implementations.Contains(capability,StringComparer.Ordinal))throw new RenderContractException("TARGET_PASS_UNSUPPORTED: pass="+pass+" required="+capability+" profile="+Profile.Id);}
        Need("tone-v1","user-target-tone");
        foreach(var p in plan.Passes){Need(Implementation(p),p.Id);if(p.ReadsDepth)Need("depth-sampling-v1",p.Id);if(p.ReadsSurface)Need("surface-data-v1",p.Id);if(p.ReadsMotion)Need("rigid-motion-v1",p.Id);}
        if(plan.Histories.Count>0)Need("history-v1","history-store");
        foreach(var s in selections.Where(s=>s.Requirement is "bloom" or "anti-aliasing"))
        {
            string id=s.Requirement=="bloom"?"user-target-bloom":"user-target-fxaa";var p=plan.Passes.SingleOrDefault(p=>p.Id==id);
            if((s.Selected=="omit")!=(p is null)||p is not null&&p.Kind!=(s.Requirement=="bloom"?"bloom":"fxaa"))throw new RenderContractException("TARGET_PLAN_SELECTION_MISMATCH");
        }
        var tone=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-tone"&&p.Kind=="tone")??throw new RenderContractException("TARGET_PLAN_SELECTION_MISMATCH");
        var bloom=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-bloom");var fxaa=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-fxaa");
        if((bloom is not null)!=selections.Any(s=>s.Requirement=="bloom"&&s.Selected=="bloom-v1")||(fxaa is not null)!=selections.Any(s=>s.Requirement=="anti-aliasing"&&s.Selected=="fxaa-v1"))throw new RenderContractException("TARGET_PLAN_SELECTION_MISMATCH");
        if(plan.OutputResource!=(fxaa?.Output??tone.Output)||fxaa is not null&&fxaa.Input!=tone.Output||bloom is not null&&tone.Input!=bloom.Output||tone.Shader is not null||bloom?.Shader is not null||fxaa?.Shader is not null)throw new RenderContractException("TARGET_PLAN_SELECTION_MISMATCH");
        var generated=new[]{bloom,tone,fxaa}.Where(p=>p is not null).Select(p=>p!).ToArray();
        if(!plan.Passes.TakeLast(generated.Length).Select(p=>p.Id).SequenceEqual(generated.Select(p=>p.Id)))throw new RenderContractException("TARGET_PLAN_SELECTION_MISMATCH");
        var outputs=generated.Select(p=>p.Output).ToHashSet(StringComparer.Ordinal);
        if(plan.Passes.Take(plan.Passes.Count-generated.Length).Any(p=>outputs.Contains(p.Input)||p.AuxiliaryInput is not null&&outputs.Contains(p.AuxiliaryInput)||p.Samples.Values.Any(s=>outputs.Contains(s.Resource)))||plan.Histories.Any(h=>outputs.Contains(h.Source)))throw new RenderContractException("TARGET_PROFILE_DEPENDENCY");
        if(plan.Passes.Any(p=>p.Id.StartsWith("user-target-",StringComparison.Ordinal)&&p.Id is not("user-target-tone" or "user-target-bloom" or "user-target-fxaa")))throw new RenderContractException("TARGET_RESERVED_PASS_ID");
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
    private string? forward,scene,view;
    private RenderDeferredPipelineDefinition? deferred;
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
        forward=id;scene=sceneId;view=viewId;deferred=definition;return new(Colors.SceneColor);
    }
    public ColorPipelinePlan Compile(RenderColor linearOutput,RenderTargetProfile profile,RenderDeviceCapabilities capabilities,IEnumerable<RenderRequirement>? requirements=null)
    {
        if(forward is null)throw new RenderContractException("TARGET_FORWARD_REQUIRED");ArgumentNullException.ThrowIfNull(profile);ArgumentNullException.ThrowIfNull(capabilities);
        var requested=requirements?.ToArray()??[new("geometry",true,[deferred is null?"forward-v1":"deferred-surface-v1"]),new("bloom",false,["bloom-v1","omit"]),new("anti-aliasing",false,["fxaa-v1","omit"])];
        var original=Colors.BuildLinear(linearOutput);
        if(deferred is not null)original=new(original.Passes,original.OutputResource,original.Histories,original.Buffers,original.StorageBufferBudget,original.Images,original.ResourceProfile){Deferred=deferred};
        return CompileOriginal(forward,scene!,view!,original,profile,capabilities,requested);
    }
    /// <summary>Recompile only explicitly profile-owned effects. Authored shaders, bindings and history stores are retained.</summary>
    public static ColorPipelinePlan Recompile(ColorPipelinePlan plan,RenderTargetProfile profile,RenderDeviceCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(plan);var declaration=plan.Composition??throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
        var tone=plan.Passes.Single(p=>p.Id=="user-target-tone");var bloom=plan.Passes.SingleOrDefault(p=>p.Id=="user-target-bloom");
        var original=new ColorPipelinePlan(plan.Passes.Where(p=>p.Id is not("user-target-bloom" or "user-target-tone" or "user-target-fxaa")),bloom?.Input??tone.Input,plan.Histories,plan.Buffers,plan.StorageBufferBudget,plan.Images,plan.ResourceProfile){Deferred=plan.Deferred};
        return CompileOriginal(declaration.ForwardId,declaration.SceneId,declaration.ViewId,original,profile,capabilities,declaration.Requirements);
    }
    private static ColorPipelinePlan CompileOriginal(string forward,string scene,string view,ColorPipelinePlan original,RenderTargetProfile profile,RenderDeviceCapabilities capabilities,RenderRequirement[] requested)
    {
        var selected=RenderCompositionDeclaration.Select(profile,capabilities,requested,original.Deferred is null?"forward":"deferred");var passes=original.Passes.ToList();
        string output=original.OutputResource;
        void Add(string id,string kind,ShaderSemantic space){string full="user-target-"+id;if(passes.Any(p=>p.Id==full))throw new RenderContractException("TARGET_RESERVED_PASS_ID: "+full);string resource="user-color-target-"+id;passes.Add(new(full,kind,output,null,resource,space,null,[],new(StringComparer.Ordinal)));output=resource;}
        if(selected.Any(s=>s.Selected=="bloom-v1"))Add("bloom","bloom",ShaderSemantic.LinearColor);
        Add("tone","tone",ShaderSemantic.SrgbColor);if(selected.Any(s=>s.Selected=="fxaa-v1"))Add("fxaa","fxaa",ShaderSemantic.SrgbColor);
        int shaders=passes.Count(p=>p.Shader is not null),textures=passes.SelectMany(p=>p.Samples.Values).Where(s=>s.Asset is not null).Select(s=>s.Resource).Distinct(StringComparer.Ordinal).Count();
        int shadowMaps=passes.SelectMany(p=>p.Samples.Values).Where(s=>s.ShadowProducer is not null).DistinctBy(s=>s.ShadowProducer!.Id).Sum(s=>s.ShadowProducer!.CascadeCount);
        if(passes.Count>(original.ResourceProfile==RenderResourceProfile.Extended?24:16)||passes.Count+original.Images.Count+original.Histories.Count+(original.Deferred is null?shadowMaps:0)>(original.ResourceProfile==RenderResourceProfile.Extended?32:17)||18+passes.Count+shaders+2*original.Histories.Count+textures+2*original.Images.Count+(passes.Any(p=>p.ReadsSurface)?1:0)+(passes.Any(p=>p.ReadsMotion)?1:0)+shadowMaps>(original.ResourceProfile==RenderResourceProfile.Extended?96:64))throw new RenderContractException("COLOR_HISTORY_GRAPH_BUDGET");
        var plan=new ColorPipelinePlan(passes,output,original.Histories,original.Buffers,original.StorageBufferBudget,original.Images,original.ResourceProfile){Deferred=original.Deferred};return new(passes,output,original.Histories,original.Buffers,original.StorageBufferBudget,original.Images,original.ResourceProfile){Deferred=original.Deferred,Composition=new(forward,scene,view,profile,capabilities,requested,plan)};
    }
}
