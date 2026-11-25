using System.Globalization;
using System.Text;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
    private const string ColorPlanName="color/plan.json";
    private const int MaximumColorFiles=176;
    private static string ShaderFolder(int index)=>"color/shader"+index.ToString("D2",CultureInfo.InvariantCulture)+"/";
    private static string TextureName(int index)=>"color/texture"+index.ToString("D2",CultureInfo.InvariantCulture)+".ftx2";

    private static byte[] CreateColor(MaterialShaderPackage material,RenderPipelineSettings settings,ForwardShaderPaths basePaths,string effectsPath,ColorPipelinePlan plan,Func<string,byte[]>? fixedResolver=null)
    {
        PreflightArchiveExports(material,null,plan,null);
        var files=new SortedDictionary<string,byte[]>(StringComparer.Ordinal);
        foreach(var item in material.ExportFiles())files.Add("material/"+item.Key,item.Value);
        files.Add("effects.comp.spv",fixedResolver?.Invoke("effects.comp.spv")??ReadFixed(effectsPath));files.Add("ui.vert.spv",fixedResolver?.Invoke("ui.vert.spv")??ReadFixed(basePaths.UiVertex));files.Add("ui.frag.spv",fixedResolver?.Invoke("ui.frag.spv")??ReadFixed(basePaths.UiFragment));
        AddMsaaShaderProducts(files,settings,plan,basePaths);
        var shaders=plan.Passes.Where(p=>p.Shader is not null).Select(p=>p.Shader!).DistinctBy(p=>p.Manifest.CacheKey)
            .OrderBy(p=>p.Manifest.CacheKey,StringComparer.Ordinal).ToArray();
        var shaderReferences=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<shaders.Length;i++)
        {
            string folder=ShaderFolder(i);shaderReferences.Add(shaders[i].Manifest.CacheKey,folder+"package.json");
            foreach(var item in shaders[i].ExportFiles())files.Add(folder+item.Key,item.Value);
        }
        var textures=plan.Passes.SelectMany(p=>p.Samples.Values).Where(s=>s.Asset is not null).Select(s=>s.Asset!)
            .DistinctBy(t=>t.ContentSha256).OrderBy(t=>t.ContentSha256,StringComparer.Ordinal).ToArray();
        var textureReferences=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<textures.Length;i++)
        {
            string reference=TextureName(i);textureReferences.Add(textures[i].ContentSha256,reference);files.Add(reference,ForwardTexturePayload.Encode(textures[i]));
        }
        var cubeReferences=AddColorCubes(files,plan);
        string json=ColorPipelineJson.Write(plan,shader=>shaderReferences[shader.Manifest.CacheKey],sample=>sample.CubeAsset is{} cube?cubeReferences[cube.ContentSha256]:textureReferences[sample.Asset!.ContentSha256],
            dataTextureReferences:DataTextureWriter(files,plan));
        AddImagePacking(files,effectsPath,plan,fixedResolver);
        files.Add(ColorPlanName,Encoding.UTF8.GetBytes(json));
        byte[] configuration=JsonSerializer.SerializeToUtf8Bytes(settings,DevelopmentPipelineJson.Default.RenderPipelineSettings);
        if(ArchiveFor(plan) is {} archiveBudget)return SaveBudgetClosure(configuration,files,2,archiveBudget);
        long length=12L+configuration.Length+files.Sum(p=>2L+Encoding.UTF8.GetByteCount(p.Key)+4+p.Value.Length);
        // Complex ordinary Color programs also need the existing bounded lossless envelope. Resource lifetime
        // must describe execution, not act as a workaround for whether a Shader closure can be compressed.
        bool packed = plan.UsesNewResources || length > MaximumBytes;
        if(length>MaximumExpandedBytes||files.Count>MaximumColorFiles)throw new RenderContractException("DEV_PIPELINE_SIZE");
        using var stream=new MemoryStream((int)length);using var writer=new BinaryWriter(stream,Encoding.UTF8,true);
        writer.Write("DPV2"u8);writer.Write(configuration.Length);writer.Write(configuration);writer.Write(files.Count);
        foreach(var item in files)
        {
            byte[] name=Encoding.UTF8.GetBytes(item.Key);writer.Write((ushort)name.Length);writer.Write(name);writer.Write(item.Value.Length);writer.Write(item.Value);
        }
        byte[] result=stream.ToArray();if(packed)result=PackColorClosure(result);_=Load(result);return result;
    }

    private static DevelopmentPipelinePackage LoadColor(byte[] owned,string? physicalSha256=null,PipelineArchiveBudget? budget=null)
    {
        using var stream=new MemoryStream(owned,false);using var reader=new BinaryReader(stream,Encoding.UTF8,true);
        if(!reader.ReadBytes(4).AsSpan().SequenceEqual("DPV2"u8))throw new RenderContractException("DEV_PIPELINE_VERSION");
        int settingsLength=reader.ReadInt32();if(settingsLength is <=0 or >4096||settingsLength>stream.Length-stream.Position)throw new RenderContractException("DEV_PIPELINE_SETTINGS_SIZE");
        byte[] configuration=reader.ReadBytes(settingsLength);
        using(var doc=JsonDocument.Parse(configuration))
        {
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object||root.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=root.EnumerateObject().Count())throw new RenderContractException("DEV_PIPELINE_SETTINGS");
        }
        var settings=JsonSerializer.Deserialize(configuration,DevelopmentPipelineJson.Default.RenderPipelineSettings)??throw new RenderContractException("DEV_PIPELINE_SETTINGS");ValidateSettings(settings);
        int count=reader.ReadInt32();if(count<MaterialNames.Length+FixedNames.Length+1||count>(budget is null?MaximumColorFiles:(stream.Length-stream.Position)/7))throw new RenderContractException("DEV_PIPELINE_FILES");
        var files=new Dictionary<string,byte[]>(StringComparer.Ordinal);string previous="";
        for(int i=0;i<count;i++)
        {
            int nameLength=reader.ReadUInt16();if(nameLength is <=0 or >96||nameLength>stream.Length-stream.Position)throw new RenderContractException("DEV_PIPELINE_FILENAME");
            string name=new UTF8Encoding(false,true).GetString(reader.ReadBytes(nameLength));
            if(string.CompareOrdinal(previous,name)>=0||!(budget is null?ColorAllowed(name):BudgetPath(name)))throw new RenderContractException("DEV_PIPELINE_FILENAME");previous=name;
            int length=reader.ReadInt32();if(length<=0||length>(budget?.FileBytes??(physicalSha256 is null?MaximumBytes:1048576))||length>stream.Length-stream.Position)throw new RenderContractException("DEV_PIPELINE_FILE_SIZE");var value=reader.ReadBytes(length);if(budget is not null&&name.EndsWith(".spv",StringComparison.Ordinal))value=PipelineSpirvPacking.Unpack(value,budget);files.Add(name,value);
        }
        if(stream.Position!=stream.Length)throw new RenderContractException("DEV_PIPELINE_FILES");
        var used=new HashSet<string>(StringComparer.Ordinal);
        byte[] ReadOwned(string name)
        {
            if(!files.TryGetValue(name,out var value))throw new RenderContractException("DEV_PIPELINE_FILES");used.Add(name);return value;
        }
        var material=ReadMaterialClosure("material/",ReadOwned);
        var shaders=new Dictionary<string,PostShaderPackage>(StringComparer.Ordinal);
        PostShaderPackage ResolveShader(string reference)
        {
            if(shaders.TryGetValue(reference,out var cached))return cached;
            if(!(budget is null?Enumerable.Range(0,24).Any(i=>reference==ShaderFolder(i)+"package.json"):SlotReference(reference,"color/shader","/package.json",2)&&files.ContainsKey(reference)))throw new RenderContractException("DEV_PIPELINE_COLOR_REFERENCE");
            string folder=reference[..^"package.json".Length];
            var shader=PostShaderPackage.LoadFiles(PostNames.ToDictionary(n=>n,n=>ReadOwned(folder+n),StringComparer.Ordinal));
            if(shaders.Values.Any(s=>s.Manifest.CacheKey==shader.Manifest.CacheKey))throw new RenderContractException("DEV_PIPELINE_COLOR_DUPLICATE");
            shaders.Add(reference,shader);return shader;
        }
        var textures=new Dictionary<string,ColorSampleBinding>(StringComparer.Ordinal);
        ColorSampleBinding ResolveTexture(string reference)
        {
            if(textures.TryGetValue(reference,out var cached))return cached;
            if(!(budget is null?Enumerable.Range(0,14).Any(i=>reference==TextureName(i)):SlotReference(reference,"color/texture",".ftx2",2)&&files.ContainsKey(reference)))throw new RenderContractException("DEV_PIPELINE_COLOR_REFERENCE");
            var binding=ColorSampleBinding.Texture(ForwardTexturePayload.Decode(ReadOwned(reference)));
            if(textures.Values.Any(t=>t.Asset!.ContentSha256==binding.Asset!.ContentSha256))throw new RenderContractException("DEV_PIPELINE_COLOR_DUPLICATE");
            textures.Add(reference,binding);return binding;
        }
        var plan=ColorPipelineJson.Read(ReadOwned(ColorPlanName),"",ResolveShader,ResolveTexture,cubeResolver:ColorCubeResolver(ReadOwned,budget),dataTextureResolver:ReadOwned);
        var effects=SpirvAsset.Decode(ReadOwned("effects.comp.spv"),5,"portable-effects");
        var vertex=SpirvAsset.Decode(ReadOwned("ui.vert.spv"),0,"portable-ui-vertex");
        var fragment=SpirvAsset.Decode(ReadOwned("ui.frag.spv"),4,"portable-ui-fragment");
        var packing=ReadImagePacking(plan,ReadOwned);var validator=ReadTransientValidation(plan,files,ReadOwned);var geometryValidator=ReadGeometryValidation(plan,ReadOwned);
        var msaa=ReadMsaaShaderProducts(settings,plan,ReadOwned);if(used.Count!=files.Count)throw new RenderContractException("DEV_PIPELINE_COLOR_UNUSED_FILE");
        return new(settings,material,null,effects,vertex,fragment,physicalSha256??PostShaderPackage.Hash(owned),plan,imagePacking:packing,transientValidation:validator,geometryValidation:geometryValidator,msaaShaders:msaa);
    }
    private static bool ColorAllowed(string name)=>name==ColorPlanName||(name==GeometryValidationName||name==TransientValidationName||name==ImagePackingName||FixedNames.Contains(name,StringComparer.Ordinal)||ForwardMsaaShaderProducts.Names.Contains(name,StringComparer.Ordinal))||MaterialNames.Concat(SurfaceMaterialNames).Concat(MaskedShadowMaterialNames).Any(n=>name=="material/"+n)
        ||Enumerable.Range(0,24).Any(i=>PostNames.Any(n=>name==ShaderFolder(i)+n))||Enumerable.Range(0,14).Any(i=>name==TextureName(i))||ColorCubeAllowed(name)||DataTexturePartAllowed(name);
}
