using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Owned, bounded Console pipeline closure. No source-folder or native-handle dependency survives loading.</summary>
public sealed partial class DevelopmentPipelinePackage
{
    public const int MaximumBytes=524288;
    private static readonly string[] MaterialNames=["package.json","fragment.ir.json","vertex.ir.json","material.slang","fixed-forward.slang","fixed-hdr.slang","vertex.spv","vertex.reflection.json","fragment.spv","fragment.reflection.json","shadow.spv","shadow.reflection.json","hdr.spv","hdr.reflection.json"];
    private static readonly string[] SurfaceMaterialNames=["surface.slang","surface.spv","surface.reflection.json"];
    private static readonly string[] MaskedShadowMaterialNames=["shadow-fragment.spv","shadow-fragment.reflection.json"];
    private static MaterialShaderPackage ReadMaterialClosure(string folder,Func<string,byte[]> read)
    {
        var manifest=JsonSerializer.Deserialize(read(folder+"package.json"),MaterialPackageJson.Default.MaterialShaderManifest)??throw new RenderContractException("MATERIAL_PACKAGE_SCHEMA");
        if(manifest.BaseSchema is not(1 or 2 or 3 or 4))throw new RenderContractException("MATERIAL_PACKAGE_CONTRACT");
        var names=manifest.BaseSchema is 2 or 4?MaterialNames.Concat(SurfaceMaterialNames):MaterialNames;
        if(manifest.MaskedShadowVersion==1)names=names.Concat(MaskedShadowMaterialNames);
        return MaterialShaderPackage.LoadFiles(names.ToDictionary(n=>n,n=>read(folder+n),StringComparer.Ordinal));
    }
    private static readonly string[] PostNames=["package.json","program.ir.json","post.slang","post.comp.spv","post.comp.spv.reflection.json"];
    private static readonly string[] FixedNames=["effects.comp.spv","ui.vert.spv","ui.frag.spv"];
    private readonly MaterialShaderPackage material;
    private readonly PostShaderPackage? post;
    private readonly SpirvAsset effects,uiVertex,uiFragment;
    private readonly SpirvAsset? imagePacking,transientValidation,geometryValidation;
    private readonly ForwardMsaaShaderProducts? msaaShaders;
    public ColorPipelinePlan? ColorPipeline {get;}
    public RenderDeferredPipelineDefinition? Deferred=>ColorPipeline?.Deferred;
    public MaterialProgramLibrary? MaterialPrograms{get;}
    public int PayloadVersion=>Deferred is not null?4:MaterialPrograms is not null?3:ColorPipeline is null?1:2;
    public RenderPipelineSettings Settings {get;}
    public string MaterialCacheKey=>material.Manifest.CacheKey;
    public string MaterialBindingAbi=>material.Manifest.BindingAbi;
    public bool MaterialHasScreenData=>material.HasScreenData;
    public int MaterialIrSchemaVersion=>material.Fragment.IrSchemaVersion;
    public ShaderSurfaceOutputs? MaterialSurfaceOutputs=>material.Fragment.SurfaceOutputs;
    public string? PostCacheKey=>post?.Manifest.CacheKey;
    public string PayloadSha256 {get;}
    /// <summary>Compile another declared Target from owned products only. This does not create a GPU device or certify target execution.</summary>
    public byte[] RecompileTarget(RenderTargetProfile profile,RenderDeviceCapabilities declaredCapabilities)
    {
        if(Deferred is not null)throw new RenderContractException("DEV_PIPELINE_DEFERRED_TARGET_RECOMPILE_UNSUPPORTED");
        var plan=RenderTargetCompositionBuilder.Recompile(ColorPipeline??throw new RenderContractException("TARGET_DECLARATION_REQUIRED"),profile,declaredCapabilities);
        byte[] Fixed(string name)=>(name switch{GeometryValidationName=>geometryValidation,TransientValidationName=>transientValidation,ImagePackingName=>imagePacking??throw new RenderContractException("DEV_PIPELINE_IMAGE_PACKING_REQUIRED"),"effects.comp.spv"=>effects,"ui.vert.spv"=>uiVertex,"ui.frag.spv"=>uiFragment,_=>throw new RenderContractException("DEV_PIPELINE_FILES")})?.Encode()??[];
        var empty=new ForwardShaderPaths("","","","","",""){OwnedMsaaShaders=msaaShaders};
        return MaterialPrograms is null?CreateColor(material,Settings,empty,"",plan,Fixed):CreatePrograms(material,null,Settings,empty,"",plan,MaterialPrograms,Fixed);
    }
    private DevelopmentPipelinePackage(RenderPipelineSettings settings,MaterialShaderPackage m,PostShaderPackage? p,SpirvAsset e,SpirvAsset v,SpirvAsset f,string hash,ColorPipelinePlan? colorPipeline=null,MaterialProgramLibrary? materialPrograms=null,SpirvAsset? imagePacking=null,SpirvAsset? transientValidation=null,SpirvAsset? geometryValidation=null,ForwardMsaaShaderProducts? msaaShaders=null)
    {this.msaaShaders=msaaShaders;this.geometryValidation=geometryValidation;this.transientValidation=transientValidation;this.imagePacking=imagePacking;if(MaterialShaderAuthoring.IsBound(m.Fragment))throw new RenderContractException("MATERIAL_PROGRAM_DEFAULT_BOUND");if(materialPrograms?.DeclaredShadows.Values.Any(s=>(colorPipeline?.Deferred?.SceneId??colorPipeline?.Composition?.SceneId)!=s.SceneId)==true)throw new RenderContractException("RENDER_SHADOW_SCENE");MaterialPrograms=materialPrograms;Settings=settings;material=m;post=p;effects=e;uiVertex=v;uiFragment=f;PayloadSha256=hash;ColorPipeline=colorPipeline;}

    public ForwardRenderer CreateRenderer()=>CreateRenderer(false,null);
    /// <summary>Optional initialization timings and a device/driver/package-specific pipeline cache directory.</summary>
    public ForwardRenderer CreateRenderer(bool profileInitialization,string? pipelineCacheDirectory)
    {
        if(Deferred is not null)return CreateDeferredRenderer(Settings,false,profileInitialization,pipelineCacheDirectory);
        var paths=new ForwardShaderPaths("","","","","",""){MaterialPackage=material,MaterialPrograms=MaterialPrograms,OwnedUiVertex=uiVertex,OwnedUiFragment=uiFragment,OwnedMsaaShaders=msaaShaders,PipelineCacheIdentity=PayloadSha256};
        return new(paths,Settings,new RenderPipelineShaderPaths(""){AuthoredPost=post,ColorPipeline=ColorPipeline,OwnedEffects=effects,OwnedImagePacking=imagePacking,OwnedTransientValidation=transientValidation,OwnedGeometryValidation=geometryValidation},null,false,profileInitialization,pipelineCacheDirectory);
    }
    public ForwardRenderer CreateGpuPresentationRenderer()=>CreateGpuPresentationRenderer(false,null);
    /// <summary>Create a GPU presentation renderer with explicit image-overlay shaders.</summary>
    public ForwardRenderer CreateGpuPresentationRenderer(UiOverlayShaderPaths overlayShaders)
    {ArgumentNullException.ThrowIfNull(overlayShaders);return CreateGpuPresentationRenderer(false,null,overlayShaders);}
    /// <summary>Create a GPU presentation renderer that renders at the given size, such as a phone screen wider than 16:9.
    /// The window presenter scales it when the window differs. The other overloads stay at 1920x1080. Deferred packages keep that fixed size and are refused here.</summary>
    public ForwardRenderer CreateGpuPresentationRenderer(int width,int height,UiOverlayShaderPaths? overlayShaders=null,string? pipelineCacheDirectory=null)
    {
        if(Deferred is not null)throw new RenderContractException("GPU_PRESENT_RENDER_EXTENT","A deferred package presents at 1920x1080; use CreateGpuPresentationRenderer without a size.");
        if(!ForwardRenderer.IsWindowPresentationExtent(width,height))throw new RenderContractException("GPU_PRESENT_RENDER_EXTENT",$"requested {width}x{height}; minimum 960x540.");
        return CreateForwardPresentation(width,height,false,pipelineCacheDirectory,overlayShaders);
    }
    /// <summary>Optional initialization timings and a device/driver/package-specific pipeline cache directory.</summary>
    public ForwardRenderer CreateGpuPresentationRenderer(bool profileInitialization,string? pipelineCacheDirectory)
        =>CreateGpuPresentationRenderer(profileInitialization,pipelineCacheDirectory,null);
    private ForwardRenderer CreateGpuPresentationRenderer(bool profileInitialization,string? pipelineCacheDirectory,UiOverlayShaderPaths? overlayShaders)
    {
        if(Deferred is not null)return CreateDeferredRenderer(Settings with{RenderWidth=1920,RenderHeight=1080,OutputWidth=1920,OutputHeight=1080},true,profileInitialization,pipelineCacheDirectory,overlayShaders);
        return CreateForwardPresentation(null,null,profileInitialization,pipelineCacheDirectory,overlayShaders);
    }
    private ForwardRenderer CreateForwardPresentation(int? width,int? height,bool profileInitialization,string? pipelineCacheDirectory,UiOverlayShaderPaths? overlayShaders)
    {
        var paths=new ForwardShaderPaths("","","","","",""){MaterialPackage=material,MaterialPrograms=MaterialPrograms,OwnedUiVertex=uiVertex,OwnedUiFragment=uiFragment,PipelineCacheIdentity=PayloadSha256,OverlayShaders=overlayShaders};
        paths=paths with {OwnedMsaaShaders=msaaShaders};
        int w=width??1920,h=height??1080;var display=Settings with{RenderWidth=w,RenderHeight=h,OutputWidth=w,OutputHeight=h};
        return new(paths,display,new RenderPipelineShaderPaths(""){AuthoredPost=post,ColorPipeline=ColorPipeline,OwnedEffects=effects,OwnedImagePacking=imagePacking,OwnedTransientValidation=transientValidation,OwnedGeometryValidation=geometryValidation},null,true,profileInitialization,pipelineCacheDirectory,null,width is null?null:(w,h));
    }
    private ForwardRenderer CreateDeferredRenderer(RenderPipelineSettings settings,bool gpuPresentation,bool profileInitialization,string? pipelineCacheDirectory,UiOverlayShaderPaths? overlayShaders=null)
    {
        var paths=new ForwardShaderPaths("","","","","",""){MaterialPackage=material,MaterialPrograms=MaterialPrograms,OwnedUiVertex=uiVertex,OwnedUiFragment=uiFragment,PipelineCacheIdentity=PayloadSha256,OverlayShaders=overlayShaders};
        return new(paths,settings,new RenderPipelineShaderPaths(""){ColorPipeline=ColorPipeline,OwnedEffects=effects,OwnedImagePacking=imagePacking,OwnedTransientValidation=transientValidation,OwnedGeometryValidation=geometryValidation},null,gpuPresentation,profileInitialization,pipelineCacheDirectory);
    }
    public static byte[] Create(MaterialShaderPackage material,PostShaderPackage? post,RenderPipelineSettings settings,ForwardShaderPaths basePaths,string effectsPath,ColorPipelinePlan? colorPipeline=null,MaterialProgramLibrary? materialPrograms=null)
    {
        ValidateSettings(settings);ArgumentNullException.ThrowIfNull(material);ArgumentNullException.ThrowIfNull(basePaths);
        if(MaterialShaderAuthoring.IsBound(material.Fragment))throw new RenderContractException("MATERIAL_PROGRAM_DEFAULT_BOUND");
        if(colorPipeline?.Deferred is not null){if(post is not null)throw new RenderContractException("DEV_PIPELINE_COLOR_POST_CONFLICT");return CreateDeferred(material,settings,basePaths,effectsPath,colorPipeline,materialPrograms);}
        if(materialPrograms is not null)return CreatePrograms(material,post,settings,basePaths,effectsPath,colorPipeline,materialPrograms);
        if(colorPipeline is not null)
        {
            if(post is not null)throw new RenderContractException("DEV_PIPELINE_COLOR_POST_CONFLICT");
            return CreateColor(material,settings,basePaths,effectsPath,colorPipeline);
        }
        if(post is not null&&post.Manifest.BindingAbi!=PostShaderPackage.Abi)throw new RenderContractException("DEV_PIPELINE_POST_ABI");
        var files=new SortedDictionary<string,byte[]>(StringComparer.Ordinal);
        foreach(var item in material.ExportFiles())files.Add("material/"+item.Key,item.Value);
        if(post is not null)foreach(var item in post.ExportFiles())files.Add("post/"+item.Key,item.Value);
        files.Add("effects.comp.spv",ReadFixed(effectsPath));files.Add("ui.vert.spv",ReadFixed(basePaths.UiVertex));files.Add("ui.frag.spv",ReadFixed(basePaths.UiFragment));
        AddMsaaShaderProducts(files,settings,null,basePaths);
        byte[] configuration=JsonSerializer.SerializeToUtf8Bytes(settings,DevelopmentPipelineJson.Default.RenderPipelineSettings);
        long length=12L+configuration.Length+files.Sum(p=>2L+Encoding.UTF8.GetByteCount(p.Key)+4+p.Value.Length);
        if(length>MaximumBytes)throw new RenderContractException("DEV_PIPELINE_SIZE");
        using var stream=new MemoryStream((int)length);using var writer=new BinaryWriter(stream,Encoding.UTF8,true);
        writer.Write("DPV1"u8);writer.Write(configuration.Length);writer.Write(configuration);writer.Write(files.Count);
        foreach(var item in files){byte[] name=Encoding.UTF8.GetBytes(item.Key);writer.Write((ushort)name.Length);writer.Write(name);writer.Write(item.Value.Length);writer.Write(item.Value);}
        byte[] result=stream.ToArray();_ =Load(result);return result;
    }
    internal static byte[] CreateAccepted(MaterialShaderPackage material,RenderPipelineSettings settings,ForwardShaderPaths paths,
        RenderPipelineShaderPaths effects,ColorPipelinePlan plan,MaterialProgramLibrary? programs)
    {
        ValidateSettings(settings);
        if(MaterialShaderAuthoring.IsBound(material.Fragment))throw new RenderContractException("MATERIAL_PROGRAM_DEFAULT_BOUND");
        byte[] Fixed(string name)=>(name switch{
            GeometryValidationName=>effects.OwnedGeometryValidation,TransientValidationName=>effects.OwnedTransientValidation,ImagePackingName=>effects.OwnedImagePacking,"effects.comp.spv"=>effects.OwnedEffects,"ui.vert.spv"=>paths.OwnedUiVertex,"ui.frag.spv"=>paths.OwnedUiFragment,
            _=>throw new RenderContractException("DEV_PIPELINE_FILENAME")})?.Encode()??(name==TransientValidationName?[]:throw new RenderContractException("AUTHORING_SAVE_OWNERSHIP"));
        if(plan.Deferred is not null)return CreateDeferred(material,settings,paths,effects.EffectsCompute,plan,programs,Fixed);
        return programs is null?CreateColor(material,settings,paths,effects.EffectsCompute,plan,Fixed):
            CreatePrograms(material,null,settings,paths,effects.EffectsCompute,plan,programs,Fixed);
    }
    private static byte[] ReadFixed(string path)
    {var info=new FileInfo(path);if(!info.Exists||info.Length is <=0 or >MaximumBytes)throw new RenderContractException("DEV_PIPELINE_FIXED_SIZE");byte[] bytes=File.ReadAllBytes(path);if(bytes.Length is <=0 or >MaximumBytes)throw new RenderContractException("DEV_PIPELINE_FIXED_SIZE");return bytes;}
    public static DevelopmentPipelinePackage Load(byte[] payload)
    {
        if(payload is {Length:>=4}&&payload.AsSpan(0,4).SequenceEqual("DPV7"u8))throw new RenderContractException("DEV_PIPELINE_BUDGET_REQUIRED: DPV7には明示読込予算が必要です。");
        if(payload is null||payload.Length is <12 or >MaximumBytes)throw new RenderContractException("DEV_PIPELINE_SIZE");
        byte[] owned=payload.ToArray();
        if(owned.AsSpan(0,4).SequenceEqual("DPV5"u8))return LoadDeferred(owned);
        if(owned.AsSpan(0,4).SequenceEqual("DPV3"u8)||owned.AsSpan(0,4).SequenceEqual("DPV4"u8))return LoadPrograms(owned);
        try
        {
            if(owned.AsSpan(0,4).SequenceEqual("DPV6"u8))return LoadCompressedColor(owned);
            if(owned.AsSpan(0,4).SequenceEqual("DPV2"u8))return LoadColor(owned);
            using var stream=new MemoryStream(owned,false);using var reader=new BinaryReader(stream,Encoding.UTF8,true);
            if(!reader.ReadBytes(4).AsSpan().SequenceEqual("DPV1"u8))throw new RenderContractException("DEV_PIPELINE_VERSION");
            int settingsLength=reader.ReadInt32();if(settingsLength is <=0 or >4096||settingsLength>stream.Length-stream.Position)throw new RenderContractException("DEV_PIPELINE_SETTINGS_SIZE");
            var settings=JsonSerializer.Deserialize(reader.ReadBytes(settingsLength),DevelopmentPipelineJson.Default.RenderPipelineSettings)??throw new RenderContractException("DEV_PIPELINE_SETTINGS");ValidateSettings(settings);
            int count=reader.ReadInt32();int msaaFiles=SettingsUseMsaa(settings,null)?ForwardMsaaShaderProducts.Names.Length:0;
            if(count-msaaFiles is not(17 or 20 or 22 or 25))throw new RenderContractException("DEV_PIPELINE_FILES");
            var files=new Dictionary<string,byte[]>(StringComparer.Ordinal);string previous="";
            for(int i=0;i<count;i++)
            {
                int nameLength=reader.ReadUInt16();if(nameLength is <=0 or >96||nameLength>stream.Length-stream.Position)throw new RenderContractException("DEV_PIPELINE_FILENAME");
                string name=new UTF8Encoding(false,true).GetString(reader.ReadBytes(nameLength));
                if(string.CompareOrdinal(previous,name)>=0||!Allowed(name))throw new RenderContractException("DEV_PIPELINE_FILENAME");previous=name;
                int length=reader.ReadInt32();if(length is <=0 or >MaximumBytes||length>stream.Length-stream.Position)throw new RenderContractException("DEV_PIPELINE_FILE_SIZE");files.Add(name,reader.ReadBytes(length));
            }
            bool hasPost=files.ContainsKey("post/package.json");
            if(stream.Position!=stream.Length||!MaterialNames.All(n=>files.ContainsKey("material/"+n))||!FixedNames.All(files.ContainsKey)||hasPost&&!PostNames.All(n=>files.ContainsKey("post/"+n)))throw new RenderContractException("DEV_PIPELINE_FILES");
            var used=new HashSet<string>(StringComparer.Ordinal);byte[] Read(string n){if(!files.TryGetValue(n,out var b))throw new RenderContractException("DEV_PIPELINE_FILES");used.Add(n);return b;}
            var m=ReadMaterialClosure("material/",Read);
            var p=hasPost?PostShaderPackage.LoadFiles(PostNames.ToDictionary(n=>n,n=>files["post/"+n],StringComparer.Ordinal)):null;
            if(p is not null&&p.Manifest.BindingAbi!=PostShaderPackage.Abi)throw new RenderContractException("DEV_PIPELINE_POST_ABI");
            foreach(string n in FixedNames)used.Add(n);if(hasPost)foreach(string n in PostNames)used.Add("post/"+n);
            var msaa=ReadMsaaShaderProducts(settings,null,Read);
            if(used.Count!=files.Count)throw new RenderContractException("DEV_PIPELINE_FILES");
            return new(settings,m,p,SpirvAsset.Decode(files["effects.comp.spv"],5,"portable-effects"),SpirvAsset.Decode(files["ui.vert.spv"],0,"portable-ui-vertex"),SpirvAsset.Decode(files["ui.frag.spv"],4,"portable-ui-fragment"),PostShaderPackage.Hash(owned),msaaShaders:msaa);
        }
        catch(Exception e)when(e is EndOfStreamException or JsonException or DecoderFallbackException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        {throw new RenderContractException("DEV_PIPELINE_SCHEMA");}
    }
    private static bool Allowed(string name)=>FixedNames.Contains(name,StringComparer.Ordinal)||ForwardMsaaShaderProducts.Names.Contains(name,StringComparer.Ordinal)||MaterialNames.Concat(SurfaceMaterialNames).Concat(MaskedShadowMaterialNames).Any(n=>name=="material/"+n)||PostNames.Any(n=>name=="post/"+n);
    private static bool SettingsUseMsaa(RenderPipelineSettings settings,ColorPipelinePlan? plan)
        =>settings.Msaa!=RenderMsaaSamples.Disabled||plan?.Composition?.Profile.Msaa is RenderMsaaSamples.Two or RenderMsaaSamples.Four or RenderMsaaSamples.Eight;
    private static void AddMsaaShaderProducts(IDictionary<string,byte[]> files,RenderPipelineSettings settings,ColorPipelinePlan? plan,ForwardShaderPaths paths)
    {
        if(!SettingsUseMsaa(settings,plan))return;
        var folder=string.IsNullOrEmpty(paths.Fragment)?null:Path.GetDirectoryName(Path.GetFullPath(paths.Fragment));
        foreach(string name in ForwardMsaaShaderProducts.Names)
            files.Add(name,paths.OwnedMsaaShaders?.Get(name).Encode() ??
                (folder is not null?ReadFixed(Path.Combine(folder,name)):throw new RenderContractException("DEV_PIPELINE_MSAA_PRODUCTS_REQUIRED","Cook or save MSAA with the SDK fixed products.")));
    }
    private static ForwardMsaaShaderProducts? ReadMsaaShaderProducts(RenderPipelineSettings settings,ColorPipelinePlan? plan,Func<string,byte[]> read)
        =>SettingsUseMsaa(settings,plan)?ForwardMsaaShaderProducts.Load(read):null;
    private static void ValidateSettings(RenderPipelineSettings settings)
    {
        if(settings is null)throw new RenderContractException("DEV_PIPELINE_SETTINGS");settings.Validate();
        if(settings.RenderWidth>256||settings.RenderHeight>256||settings.RenderWidth!=settings.OutputWidth||settings.RenderHeight!=settings.OutputHeight)throw new RenderContractException("DEV_PIPELINE_EXTENT");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(RenderPipelineSettings))]
internal sealed partial class DevelopmentPipelineJson:JsonSerializerContext;
