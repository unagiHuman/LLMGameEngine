using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
namespace Engine.Rendering.Vulkan;

public sealed partial class DevelopmentPipelinePackage
{
    public const int MaximumExpandedBytes=8*1024*1024;
    private static byte[] CreatePrograms(MaterialShaderPackage material,PostShaderPackage? post,RenderPipelineSettings settings,ForwardShaderPaths basePaths,string effectsPath,ColorPipelinePlan? plan,MaterialProgramLibrary library,Func<string,byte[]>? fixedResolver=null)
    {
        if(post is not null&&plan is not null)throw new RenderContractException("DEV_PIPELINE_COLOR_POST_CONFLICT");
        PreflightArchiveExports(material,post,plan,library);
        var files=new SortedDictionary<string,byte[]>(StringComparer.Ordinal);
        void AddMaterial(string folder,MaterialShaderPackage package){foreach(var f in package.ExportFiles())files.Add(folder+f.Key,f.Value);}
        AddMaterial("material/",material);files.Add("effects.comp.spv",fixedResolver?.Invoke("effects.comp.spv")??ReadFixed(effectsPath));files.Add("ui.vert.spv",fixedResolver?.Invoke("ui.vert.spv")??ReadFixed(basePaths.UiVertex));files.Add("ui.frag.spv",fixedResolver?.Invoke("ui.frag.spv")??ReadFixed(basePaths.UiFragment));
        AddMsaaShaderProducts(files,settings,plan,basePaths);
        var programs=library.Programs.Values.DistinctBy(p=>p.Manifest.CacheKey).OrderBy(p=>p.Manifest.CacheKey,StringComparer.Ordinal).ToArray();var references=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<programs.Length;i++){string folder="programs/slot"+i.ToString("D2")+"/";AddMaterial(folder,programs[i]);references.Add(programs[i].Manifest.CacheKey,folder+"package.json");}
        var textures=library.Defaults.Values.SelectMany(b=>b.Textures.Values).DistinctBy(t=>t.ContentSha256).OrderBy(t=>t.ContentSha256,StringComparer.Ordinal).ToArray();var textureReferences=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<textures.Length;i++){string name="programs/texture"+i.ToString("D3")+".ftx2";files.Add(name,ForwardTexturePayload.Encode(textures[i]));textureReferences.Add(textures[i].ContentSha256,name);}
        var cubes=library.Defaults.Values.SelectMany(b=>b.Cubes.Values).DistinctBy(c=>c.ContentSha256).OrderBy(c=>c.ContentSha256,StringComparer.Ordinal).ToArray();var cubeReferences=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<cubes.Length;i++){string name="programs/cube"+i.ToString("D3")+".cube";files.Add(name,CubePayload.Encode(cubes[i]));cubeReferences.Add(cubes[i].ContentSha256,name);}
        files.Add("programs/library.json",Encoding.UTF8.GetBytes(MaterialProgramLibraryJson.Write(library,p=>references[p.Manifest.CacheKey],t=>textureReferences[t.ContentSha256],c=>cubeReferences[c.ContentSha256])));
        if(post is not null)foreach(var f in post.ExportFiles())files.Add("post/"+f.Key,f.Value);
        if(plan is not null)
        {
            var shaders=plan.Passes.Where(p=>p.Shader is not null).Select(p=>p.Shader!).DistinctBy(p=>p.Manifest.CacheKey).OrderBy(p=>p.Manifest.CacheKey,StringComparer.Ordinal).ToArray();var shaderRefs=new Dictionary<string,string>(StringComparer.Ordinal);
            for(int i=0;i<shaders.Length;i++){string folder=ShaderFolder(i);foreach(var f in shaders[i].ExportFiles())files.Add(folder+f.Key,f.Value);shaderRefs.Add(shaders[i].Manifest.CacheKey,folder+"package.json");}
            var colorTextures=plan.Passes.SelectMany(p=>p.Samples.Values).Where(p=>p.Asset is not null).Select(p=>p.Asset!).DistinctBy(t=>t.ContentSha256).OrderBy(t=>t.ContentSha256,StringComparer.Ordinal).ToArray();var colorRefs=new Dictionary<string,string>(StringComparer.Ordinal);
            for(int i=0;i<colorTextures.Length;i++){string name=TextureName(i);files.Add(name,ForwardTexturePayload.Encode(colorTextures[i]));colorRefs.Add(colorTextures[i].ContentSha256,name);}
            var colorCubeRefs=AddColorCubes(files,plan);
            AddImagePacking(files,effectsPath,plan,fixedResolver);
        files.Add(ColorPlanName,Encoding.UTF8.GetBytes(ColorPipelineJson.Write(plan,p=>shaderRefs[p.Manifest.CacheKey],s=>s.CubeAsset is{} cube?colorCubeRefs[cube.ContentSha256]:colorRefs[s.Asset!.ContentSha256],dataTextureReferences:DataTextureWriter(files,plan))));
        }
        byte[] settingsBytes=JsonSerializer.SerializeToUtf8Bytes(settings,DevelopmentPipelineJson.Default.RenderPipelineSettings);
        if(ArchiveFor(plan) is {} archiveBudget)return SaveBudgetClosure(settingsBytes,files,3,archiveBudget);
        long rawLength=8+settingsBytes.Length+files.Sum(p=>2L+Encoding.UTF8.GetByteCount(p.Key)+4+p.Value.Length);
        if(rawLength>MaximumExpandedBytes||files.Count>768)throw new RenderContractException("DEV_PIPELINE_EXPANDED_SIZE");
        using var raw=new MemoryStream();using(var writer=new BinaryWriter(raw,Encoding.UTF8,true)){writer.Write(settingsBytes.Length);writer.Write(settingsBytes);writer.Write(files.Count);foreach(var f in files){var name=Encoding.UTF8.GetBytes(f.Key);writer.Write((ushort)name.Length);writer.Write(name);writer.Write(f.Value.Length);writer.Write(f.Value);}}
        var data=raw.ToArray();var compressed=new byte[BrotliEncoder.GetMaxCompressedLength(data.Length)];if(!BrotliEncoder.TryCompress(data,compressed,out int count,quality:5,window:22))throw new RenderContractException("DEV_PIPELINE_COMPRESSION");
        // Saving is an explicit boundary, never a frame operation. Preserve existing quality-5
        // bytes when they fit; spend more compression work before refusing an intact closure.
        if(count+12>MaximumBytes&&!BrotliEncoder.TryCompress(data,compressed,out count,quality:9,window:22))throw new RenderContractException("DEV_PIPELINE_COMPRESSION");
        bool packed=false;
        if(count+12>MaximumBytes)
        {
            // Byte-plane storage is lossless: shader words, manifests, source and GPU execution
            // remain exactly the same. DPV4 identifies this storage encoding explicitly.
            packed=true;using var packedRaw=new MemoryStream();using(var writer=new BinaryWriter(packedRaw,Encoding.UTF8,true))
            {writer.Write(settingsBytes.Length);writer.Write(settingsBytes);writer.Write(files.Count);foreach(var f in files){var name=Encoding.UTF8.GetBytes(f.Key);writer.Write((ushort)name.Length);writer.Write(name);var value=f.Key.EndsWith(".spv",StringComparison.Ordinal)?PipelineSpirvPacking.Pack(f.Value):f.Value;writer.Write(value.Length);writer.Write(value);}}
            data=packedRaw.ToArray();if(!BrotliEncoder.TryCompress(data,compressed,out count,quality:5,window:22))throw new RenderContractException("DEV_PIPELINE_COMPRESSION");
            if(count+12>MaximumBytes&&!BrotliEncoder.TryCompress(data,compressed,out count,quality:9,window:22))throw new RenderContractException("DEV_PIPELINE_COMPRESSION");
        }
        if(count+12>MaximumBytes)throw new RenderContractException("DEV_PIPELINE_SIZE");var result=new byte[count+12];(packed?"DPV4"u8:"DPV3"u8).CopyTo(result);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4),data.Length);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8),count);compressed.AsSpan(0,count).CopyTo(result.AsSpan(12));_=Load(result);return result;
    }
    private static DevelopmentPipelinePackage LoadPrograms(byte[] owned,PipelineArchiveBudget? budget=null,string? physicalHash=null)
    {
        try
        {
            byte[] data;
            if(budget is not null)data=owned;
            else
            {
            if(owned.Length<13)throw new RenderContractException("DEV_PIPELINE_COMPRESSION");int length=BinaryPrimitives.ReadInt32LittleEndian(owned.AsSpan(4)),compressed=BinaryPrimitives.ReadInt32LittleEndian(owned.AsSpan(8));if(length is <=0 or >MaximumExpandedBytes||compressed!=owned.Length-12)throw new RenderContractException("DEV_PIPELINE_EXPANDED_SIZE");
            data=new byte[length];using(var decoder=new BrotliDecoder()){var status=decoder.Decompress(owned.AsSpan(12),data,out int consumed,out int written);if(status!=OperationStatus.Done||consumed!=compressed||written!=length)throw new RenderContractException("DEV_PIPELINE_COMPRESSION");}

            }
            using var stream=new MemoryStream(data,false);using var reader=new BinaryReader(stream,Encoding.UTF8,true);int settingsLength=reader.ReadInt32();if(settingsLength is <=0 or >4096||settingsLength>stream.Length-stream.Position)throw new RenderContractException("DEV_PIPELINE_SETTINGS_SIZE");
            byte[] configuration=reader.ReadBytes(settingsLength);using(var settingsDocument=JsonDocument.Parse(configuration)){var settingsRoot=settingsDocument.RootElement;if(settingsRoot.ValueKind!=JsonValueKind.Object||settingsRoot.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=settingsRoot.EnumerateObject().Count())throw new RenderContractException("DEV_PIPELINE_SETTINGS_SCHEMA");}
            var settings=JsonSerializer.Deserialize(configuration,DevelopmentPipelineJson.Default.RenderPipelineSettings)??throw new RenderContractException("DEV_PIPELINE_SETTINGS");ValidateSettings(settings);
            int count=reader.ReadInt32();if(count<18||count>(budget is null?768:(stream.Length-stream.Position)/7))throw new RenderContractException("DEV_PIPELINE_FILES");var files=new Dictionary<string,byte[]>(StringComparer.Ordinal);string previous="";
            for(int i=0;i<count;i++){int names=reader.ReadUInt16();if(names is <=0 or >96||names>stream.Length-stream.Position)throw new RenderContractException("DEV_PIPELINE_FILENAME");string name=new UTF8Encoding(false,true).GetString(reader.ReadBytes(names));if(string.CompareOrdinal(previous,name)>=0||name.Contains("..",StringComparison.Ordinal)||name.Contains('\\')||name.StartsWith('/'))throw new RenderContractException("DEV_PIPELINE_FILENAME");previous=name;int bytes=reader.ReadInt32();if(bytes<=0||bytes>(budget?.FileBytes??1048576)||bytes>stream.Length-stream.Position)throw new RenderContractException("DEV_PIPELINE_FILE_SIZE");if(budget is not null&&!BudgetPath(name))throw new RenderContractException("DEV_PIPELINE_FILENAME");var value=reader.ReadBytes(bytes);if(budget is not null&&name.EndsWith(".spv",StringComparison.Ordinal))value=PipelineSpirvPacking.Unpack(value,budget);if(budget is null&&owned.AsSpan(0,4).SequenceEqual("DPV4"u8)&&name.EndsWith(".spv",StringComparison.Ordinal))value=PipelineSpirvPacking.Unpack(value);files.Add(name,value);}if(stream.Position!=stream.Length)throw new RenderContractException("DEV_PIPELINE_FILES");
            var used=new HashSet<string>(StringComparer.Ordinal);byte[] Read(string name){if(!files.TryGetValue(name,out var v))throw new RenderContractException("DEV_PIPELINE_FILES");used.Add(name);return v;}
            MaterialShaderPackage Material(string folder)=>ReadMaterialClosure(folder,Read);
            var defaultMaterial=Material("material/");var cache=new Dictionary<string,MaterialShaderPackage>(StringComparer.Ordinal);
            MaterialShaderPackage Program(string reference){if(cache.TryGetValue(reference,out var p))return p;if(!(budget is null?Enumerable.Range(0,8).Any(i=>reference=="programs/slot"+i.ToString("D2",System.Globalization.CultureInfo.InvariantCulture)+"/package.json"):SlotReference(reference,"programs/slot","/package.json",2)&&files.ContainsKey(reference)))throw new RenderContractException("MATERIAL_LIBRARY_REFERENCE");p=Material(reference[..^"package.json".Length]);cache.Add(reference,p);return p;}
            var textureCache=new Dictionary<string,Texture2DAsset>(StringComparer.Ordinal);Texture2DAsset Texture(string reference){if(textureCache.TryGetValue(reference,out var t))return t;if(!Enumerable.Range(0,512).Any(i=>reference=="programs/texture"+i.ToString("D3")+".ftx2"))throw new RenderContractException("MATERIAL_LIBRARY_REFERENCE");t=ForwardTexturePayload.Decode(Read(reference));textureCache.Add(reference,t);return t;}
            var cubeCache=new Dictionary<string,TextureCubeAsset>(StringComparer.Ordinal);TextureCubeAsset CubeTexture(string reference){if(cubeCache.TryGetValue(reference,out var cube))return cube;if(!Enumerable.Range(0,512).Any(i=>reference=="programs/cube"+i.ToString("D3")+".cube"))throw new RenderContractException("MATERIAL_LIBRARY_REFERENCE");cube=CubePayload.Decode(Read(reference));cubeCache.Add(reference,cube);return cube;}
            var library=MaterialProgramLibraryJson.Read(Read("programs/library.json"),"",Program,Texture,CubeTexture,budget is null?null:new RenderBudgetPolicy(long.MaxValue,budget.ExpandedBytes));
            PostShaderPackage? post=files.ContainsKey("post/package.json")?PostShaderPackage.LoadFiles(PostNames.ToDictionary(n=>n,n=>Read("post/"+n),StringComparer.Ordinal)):null;
            ColorPipelinePlan? plan=null;
            if(files.ContainsKey(ColorPlanName))
            {
                PostShaderPackage Shader(string reference){if(!(budget is null?Enumerable.Range(0,24).Any(i=>reference==ShaderFolder(i)+"package.json"):SlotReference(reference,"color/shader","/package.json",2)&&files.ContainsKey(reference)))throw new RenderContractException("DEV_PIPELINE_COLOR_REFERENCE");return PostShaderPackage.LoadFiles(PostNames.ToDictionary(n=>n,n=>Read(reference[..^"package.json".Length]+n),StringComparer.Ordinal));}
                ColorSampleBinding ColorTexture(string reference){if(!(budget is null?Enumerable.Range(0,14).Any(i=>reference==TextureName(i)):SlotReference(reference,"color/texture",".ftx2",2)&&files.ContainsKey(reference)))throw new RenderContractException("DEV_PIPELINE_COLOR_REFERENCE");return ColorSampleBinding.Texture(ForwardTexturePayload.Decode(Read(reference)));}
                plan=ColorPipelineJson.Read(Read(ColorPlanName),"",Shader,ColorTexture,cubeResolver:ColorCubeResolver(Read,budget),dataTextureResolver:Read);
            }
            if(post is not null&&(plan is not null||post.Manifest.BindingAbi!=PostShaderPackage.Abi))throw new RenderContractException("DEV_PIPELINE_COLOR_POST_CONFLICT");
            var effects=SpirvAsset.Decode(Read("effects.comp.spv"),5,"portable-effects");var vertex=SpirvAsset.Decode(Read("ui.vert.spv"),0,"portable-ui-vertex");var fragment=SpirvAsset.Decode(Read("ui.frag.spv"),4,"portable-ui-fragment");var packing=ReadImagePacking(plan,Read);var validator=ReadTransientValidation(plan,files,Read);var geometryValidator=ReadGeometryValidation(plan,Read);
            var msaa=ReadMsaaShaderProducts(settings,plan,Read);if(used.Count!=files.Count)throw new RenderContractException("DEV_PIPELINE_PROGRAM_UNUSED_FILE");
            return new(settings,defaultMaterial,post,effects,vertex,fragment,physicalHash??PostShaderPackage.Hash(owned),plan,library,packing,validator,geometryValidator,msaa);
        }catch(Exception e)when(e is EndOfStreamException or JsonException or DecoderFallbackException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException or OverflowException){throw new RenderContractException("DEV_PIPELINE_PROGRAM_SCHEMA");}
    }
}
