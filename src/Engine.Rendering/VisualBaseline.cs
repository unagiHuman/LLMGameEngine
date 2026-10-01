using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Rendering;

public sealed record VisualIdentity(string CameraJson,string Profile,string StateSha256,string AssetHash,string BuildHash,int Seed,float Exposure,string DepthFormat="D32Sfloat");
public sealed record VisualComparison(bool Passed,int ColorMismatches,int DepthMismatches,int ObjectIdMismatches,string Scope);
public sealed record VisualBundleFile(string Name,int Bytes,string Sha256);
public sealed record VisualBundleManifest(string Schema,string Status,int Width,int Height,VisualIdentity Identity,VisualBundleFile[] Files,string SelfSha256);
public static class VisualBaseline
{
    private static readonly string[] Files=["color.png","color.rgba","depth.f32le","frame.json","object-id.u32le","scene.json","shadow-depth.f32le"];
    private static readonly UTF8Encoding Utf8=new(false,true);
    private static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Self(VisualBundleManifest manifest)=>Hash(Utf8.GetBytes(JsonSerializer.Serialize(manifest with{SelfSha256=""},VisualBundleJson.Default.VisualBundleManifest)));
    private static void ValidateIdentity(VisualIdentity value)
    {
        if(value is null||value.Profile is not("Desktop" or "MobilePreview")||value.DepthFormat is not("D32Sfloat" or "D16Unorm")||!RenderMath.Hash(value.StateSha256)||!RenderMath.Hash(value.AssetHash)||!RenderMath.Hash(value.BuildHash)||value.Seed!=0||!float.IsFinite(value.Exposure)||value.Exposure<=0||value.CameraJson is null||value.CameraJson.Length>8192)throw new RenderContractException("VISUAL_IDENTITY");
        try{using var document=JsonDocument.Parse(value.CameraJson);UniqueKeys(document.RootElement);var camera=JsonSerializer.Deserialize(value.CameraJson,VisualBundleJson.Default.ForwardCamera)??throw new RenderContractException("VISUAL_CAMERA");camera.Validate();if(camera.Exposure!=value.Exposure)throw new RenderContractException("VISUAL_CAMERA");}catch(JsonException){throw new RenderContractException("VISUAL_CAMERA");}
    }
    public static VisualComparison Compare(VisualIdentity expected,VisualIdentity actual,byte[] colorA,byte[] colorB,float[] depthA,float[] depthB,uint[] idsA,uint[] idsB,int channelTolerance=8,float? depthTolerance=null)
    {
        ValidateIdentity(expected);ValidateIdentity(actual);if(expected!=actual)throw new RenderContractException("VISUAL_BINDING");float frozenDepth=expected.DepthFormat=="D32Sfloat"?.000001f:.000001f+1/65535f;
        if(channelTolerance!=8||depthTolerance is not null&&depthTolerance!=frozenDepth||colorA.Length!=262144||colorB.Length!=262144||depthA.Length!=65536||depthB.Length!=65536||idsA.Length!=65536||idsB.Length!=65536)throw new RenderContractException("VISUAL_SHAPE");
        int colors=0,depths=0,ids=0;for(int i=0;i<colorA.Length;i++)if(Math.Abs(colorA[i]-colorB[i])>8)colors++;
        for(int i=0;i<65536;i++){if(!float.IsFinite(depthA[i])||!float.IsFinite(depthB[i])||depthA[i] is <0 or >1||depthB[i] is <0 or >1)throw new RenderContractException("VISUAL_DEPTH");if(Math.Abs(depthA[i]-depthB[i])>frozenDepth)depths++;if(idsA[i]!=idsB[i])ids++;}
        return new(colors==0&&depths==0&&ids==0,colors,depths,ids,"Read-only fixed-256 comparison; color tolerance8, format-specific frozen depth tolerance, exact ObjectId. Comparison does not approve/adopt a candidate.");
    }
    public static VisualBundleManifest WriteCandidate(string directory,VisualIdentity identity)
    {
        ValidateIdentity(identity);if(File.Exists(Path.Combine(directory,"baseline-manifest.json")))throw new RenderContractException("BASELINE_OVERWRITE_FORBIDDEN");
        string[] names=File.Exists(Path.Combine(directory,"skin-input.json"))?[..Files,"skin-input.json"]:Files;var files=names.Select(name=>{byte[] bytes=File.ReadAllBytes(Path.Combine(directory,name));return new VisualBundleFile(name,bytes.Length,Hash(bytes));}).ToArray();var manifest=new VisualBundleManifest("p6-visual-bundle-v1","candidate",256,256,identity,files,"");manifest=manifest with{SelfSha256=Self(manifest)};
        ValidateFiles(directory,manifest);File.WriteAllText(Path.Combine(directory,"baseline-manifest.json"),JsonSerializer.Serialize(manifest,VisualBundleJson.Default.VisualBundleManifest),Utf8);return manifest;
    }
    public static VisualBundleManifest ValidateBundle(string directory)
    {
        try{byte[] raw=File.ReadAllBytes(Path.Combine(directory,"baseline-manifest.json"));if(raw.Length>32768)throw new RenderContractException("BASELINE_MANIFEST");using var document=JsonDocument.Parse(raw);UniqueKeys(document.RootElement);var manifest=JsonSerializer.Deserialize(raw,VisualBundleJson.Default.VisualBundleManifest)??throw new RenderContractException("BASELINE_MANIFEST");if(manifest.SelfSha256!=Self(manifest))throw new RenderContractException("BASELINE_SELF_HASH");ValidateFiles(directory,manifest);return manifest;}
        catch(Exception error)when(error is JsonException or FileNotFoundException or DirectoryNotFoundException or KeyNotFoundException or InvalidOperationException){throw new RenderContractException("BASELINE_CANDIDATE_INVALID");}
    }
    private static byte[] Plane(string directory,string name,int length)
    {byte[] bytes=File.ReadAllBytes(Path.Combine(directory,name));if(bytes.Length!=length)throw new RenderContractException("VISUAL_SHAPE");return bytes;}
    private static void ValidateFiles(string directory,VisualBundleManifest manifest)
    {
        if(manifest.Schema!="p6-visual-bundle-v1"||manifest.Status is not("candidate" or "approved")||manifest.Width!=256||manifest.Height!=256||manifest.Files is null||manifest.Files.Any(f=>f is null)||!manifest.Files.Select(f=>f.Name).SequenceEqual(Files)&&!manifest.Files.Select(f=>f.Name).SequenceEqual(Files.Concat(["skin-input.json"])))throw new RenderContractException("BASELINE_MANIFEST");ValidateIdentity(manifest.Identity);
        foreach(var file in manifest.Files){var info=new FileInfo(Path.Combine(directory,file.Name));if(!info.Exists||info.Length!=file.Bytes||file.Bytes is <=0 or >4194304||!RenderMath.Hash(file.Sha256)||Hash(File.ReadAllBytes(info.FullName))!=file.Sha256)throw new RenderContractException("BASELINE_PLANE_HASH");}
        byte[] color=Plane(directory,"color.rgba",262144);var depth=MemoryMarshal.Cast<byte,float>(Plane(directory,"depth.f32le",262144)).ToArray();var ids=MemoryMarshal.Cast<byte,uint>(Plane(directory,"object-id.u32le",262144)).ToArray();Compare(manifest.Identity,manifest.Identity,color,color,depth,depth,ids,ids);
        var shadow=MemoryMarshal.Cast<byte,float>(Plane(directory,"shadow-depth.f32le",(manifest.Identity.Profile=="Desktop"?512*512:128*128)*4));foreach(float d in shadow)if(!float.IsFinite(d)||d is <0 or >1)throw new RenderContractException("VISUAL_DEPTH");ValidatePng(File.ReadAllBytes(Path.Combine(directory,"color.png")),color);
        byte[] sceneBytes=File.ReadAllBytes(Path.Combine(directory,"scene.json"));using var scene=JsonDocument.Parse(sceneBytes);UniqueKeys(scene.RootElement);var typedScene=JsonSerializer.Deserialize(sceneBytes,VisualBundleJson.Default.ForwardScene)??throw new RenderContractException("BASELINE_PROVENANCE");typedScene.Validate();string cameraJson=CameraJson(typedScene.Camera);if(cameraJson!=manifest.Identity.CameraJson)throw new RenderContractException("VISUAL_BINDING");
        using var frame=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory,"frame.json")));var root=frame.RootElement;UniqueKeys(root);KnownKeys(root,["name","binding","profile","depthFormat","colorSha256","depthSha256","objectIdSha256","shadowSha256","sceneSha256","sceneJson","graph","passTimings","objects","visibleCount","culledCount","drawCalls","instanceDrawCalls","resources","origin","baselineStatus","shaders","executedBarriers","submissions","nativeBindings","skinInputSha256","gpuTimestamps"]);var binding=root.GetProperty("binding");KnownKeys(binding,["runId","buildHash","canonicalState","stateSha256","assetHash","tick","simEpoch","renderEpoch"]);string state=binding.GetProperty("canonicalState").GetString()!;
        var skinFile=manifest.Files.SingleOrDefault(f=>f.Name=="skin-input.json");if(skinFile is not null){if(root.GetProperty("skinInputSha256").GetString()!=skinFile.Sha256)throw new RenderContractException("BASELINE_PLANE_HASH");using var skin=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory,"skin-input.json")));UniqueKeys(skin.RootElement);}else if(root.TryGetProperty("skinInputSha256",out var skinSha)&&skinSha.ValueKind!=JsonValueKind.Null)throw new RenderContractException("BASELINE_PLANE_HASH");
        if(Hash(Utf8.GetBytes(state))!=manifest.Identity.StateSha256||binding.GetProperty("stateSha256").GetString()!=manifest.Identity.StateSha256||binding.GetProperty("assetHash").GetString()!=manifest.Identity.AssetHash||binding.GetProperty("buildHash").GetString()!=manifest.Identity.BuildHash||root.GetProperty("profile").GetString()!=manifest.Identity.Profile||root.GetProperty("depthFormat").GetString()!=manifest.Identity.DepthFormat||root.GetProperty("origin").GetString()!="vulkan-gpu-attachment-readback")throw new RenderContractException("VISUAL_BINDING");
        (string Property,string File)[] checks=[("colorSha256","color.rgba"),("depthSha256","depth.f32le"),("objectIdSha256","object-id.u32le"),("shadowSha256","shadow-depth.f32le"),("sceneSha256","scene.json")];foreach(var check in checks)if(root.GetProperty(check.Property).GetString()!=manifest.Files.Single(f=>f.Name==check.File).Sha256)throw new RenderContractException("BASELINE_PLANE_HASH");
        var objects=root.GetProperty("objects");string[] shaderNames=["forward.vert.spv","forward.frag.spv","shadow.vert.spv","ui.vert.spv","ui.frag.spv","forward.frag.spv.reflection.json"];if(objects.GetArrayLength()!=typedScene.Instances.Length||root.GetProperty("shaders").GetArrayLength()!=6)throw new RenderContractException("BASELINE_PROVENANCE");var shaderSet=new HashSet<string>(StringComparer.Ordinal);foreach(var shader in root.GetProperty("shaders").EnumerateArray()){KnownKeys(shader,["name","sha256"]);if(!RenderMath.Hash(shader.GetProperty("sha256").GetString()!)||!shaderSet.Add(shader.GetProperty("name").GetString()!))throw new RenderContractException("BASELINE_PROVENANCE");}if(!shaderSet.SetEquals(shaderNames))throw new RenderContractException("BASELINE_PROVENANCE");
        var known=new HashSet<uint>();foreach(var entry in objects.EnumerateArray()){KnownKeys(entry,["objectId","sourceEntityId","meshId","materialId","meshAssetSha256","materialAssetSha256","sourceSymbol"]);uint id=entry.GetProperty("objectId").GetUInt32();if(id==0||!known.Add(id))throw new RenderContractException("BASELINE_PROVENANCE");var instance=typedScene.Instances.SingleOrDefault(i=>i.ObjectId==id)??throw new RenderContractException("BASELINE_PROVENANCE");var mesh=typedScene.Meshes[instance.MeshIndex];var material=typedScene.Materials[instance.MaterialIndex];if(entry.GetProperty("sourceEntityId").GetString()!=instance.SourceEntityId||entry.GetProperty("meshId").GetString()!=mesh.Id||entry.GetProperty("materialId").GetString()!=material.Id||entry.GetProperty("meshAssetSha256").GetString()!=mesh.AssetSha256||entry.GetProperty("materialAssetSha256").GetString()!=material.AssetSha256||entry.GetProperty("sourceSymbol").GetString()!=material.SourceSymbol)throw new RenderContractException("BASELINE_PROVENANCE");}foreach(uint id in ids)if(id!=0&&!known.Contains(id))throw new RenderContractException("BASELINE_PROVENANCE");
    }
    private static void ValidatePng(byte[] png,byte[] rgba)
    {
        if(png.Length<57||!png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new RenderContractException("BASELINE_PNG");int position=8;bool header=false,end=false;using var compressed=new MemoryStream();
        while(position<png.Length){if(position+12>png.Length)throw new RenderContractException("BASELINE_PNG");uint len=BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(position));if(len>4194304||position+12L+len>png.Length)throw new RenderContractException("BASELINE_PNG");var type=png.AsSpan(position+4,4);var bytes=png.AsSpan(position+8,(int)len);uint crc=0xffffffff;foreach(byte b in type)crc=Crc(crc,b);foreach(byte b in bytes)crc=Crc(crc,b);if((crc^0xffffffff)!=BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(position+8+(int)len)))throw new RenderContractException("BASELINE_PNG");string name=Encoding.ASCII.GetString(type);
            if(name=="IHDR"){if(header||position!=8||len!=13||BinaryPrimitives.ReadUInt32BigEndian(bytes)!=256||BinaryPrimitives.ReadUInt32BigEndian(bytes[4..])!=256||bytes[8]!=8||bytes[9]!=6||bytes[10]!=0||bytes[11]!=0||bytes[12]!=0)throw new RenderContractException("BASELINE_PNG");header=true;}
            else if(name=="IDAT"){if(!header||end)throw new RenderContractException("BASELINE_PNG");compressed.Write(bytes);}else if(name=="IEND"){if(len!=0||end)throw new RenderContractException("BASELINE_PNG");end=true;}else throw new RenderContractException("BASELINE_PNG");position+=12+(int)len;
        }
        if(!header||!end)throw new RenderContractException("BASELINE_PNG");compressed.Position=0;using var zlib=new ZLibStream(compressed,CompressionMode.Decompress);var row=new byte[1025];for(int y=0;y<256;y++){zlib.ReadExactly(row);if(row[0]!=0||!row.AsSpan(1).SequenceEqual(rgba.AsSpan(y*1024,1024)))throw new RenderContractException("BASELINE_PNG");}if(zlib.ReadByte()!=-1)throw new RenderContractException("BASELINE_PNG");
    }
    private static uint Crc(uint crc,byte value){crc^=value;for(int i=0;i<8;i++)crc=(crc>>1)^((crc&1)!=0?0xedb88320u:0);return crc;}
    private static void UniqueKeys(JsonElement value)
    {if(value.ValueKind==JsonValueKind.Object){var keys=new HashSet<string>(StringComparer.Ordinal);foreach(var property in value.EnumerateObject()){if(!keys.Add(property.Name))throw new RenderContractException("BASELINE_DUPLICATE_KEY");UniqueKeys(property.Value);}}else if(value.ValueKind==JsonValueKind.Array)foreach(var child in value.EnumerateArray())UniqueKeys(child);}
    private static void KnownKeys(JsonElement value,string[] known){foreach(var property in value.EnumerateObject())if(!known.Contains(property.Name,StringComparer.Ordinal))throw new RenderContractException("BASELINE_UNKNOWN_FIELD");}
    public static VisualComparison CompareBundles(string expectedDirectory,string actualDirectory)
    {
        var a=ValidateBundle(expectedDirectory);var b=ValidateBundle(actualDirectory);return Compare(a.Identity,b.Identity,File.ReadAllBytes(Path.Combine(expectedDirectory,"color.rgba")),File.ReadAllBytes(Path.Combine(actualDirectory,"color.rgba")),MemoryMarshal.Cast<byte,float>(File.ReadAllBytes(Path.Combine(expectedDirectory,"depth.f32le"))).ToArray(),MemoryMarshal.Cast<byte,float>(File.ReadAllBytes(Path.Combine(actualDirectory,"depth.f32le"))).ToArray(),MemoryMarshal.Cast<byte,uint>(File.ReadAllBytes(Path.Combine(expectedDirectory,"object-id.u32le"))).ToArray(),MemoryMarshal.Cast<byte,uint>(File.ReadAllBytes(Path.Combine(actualDirectory,"object-id.u32le"))).ToArray());
    }
    public static void Adopt(string candidateDirectory,string newApprovedDirectory,string? explicitApproval)
    {
        // Caller must supply separately obtained human approval. This literal is a guard, not evidence of user authorization.
        if(explicitApproval!="user-approved-new-visual-baseline")throw new RenderContractException("BASELINE_APPROVAL_REQUIRED");if(File.Exists(newApprovedDirectory)||Directory.Exists(newApprovedDirectory))throw new RenderContractException("BASELINE_OVERWRITE_FORBIDDEN");var manifest=ValidateBundle(candidateDirectory);if(manifest.Status!="candidate")throw new RenderContractException("BASELINE_CANDIDATE_INVALID");
        string destination=Path.GetFullPath(newApprovedDirectory),parent=Path.GetDirectoryName(destination)!;Directory.CreateDirectory(parent);string temporary=Path.Combine(parent,".p6-baseline-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temporary);
        foreach(var file in manifest.Files)File.Copy(Path.Combine(candidateDirectory,file.Name),Path.Combine(temporary,file.Name),false);var approved=manifest with{Status="approved",SelfSha256=""};approved=approved with{SelfSha256=Self(approved)};File.WriteAllText(Path.Combine(temporary,"baseline-manifest.json"),JsonSerializer.Serialize(approved,VisualBundleJson.Default.VisualBundleManifest),Utf8);ValidateBundle(temporary);Directory.Move(temporary,destination);
    }
    public static string CameraJson(ForwardCamera camera)=>JsonSerializer.Serialize(camera,VisualBundleJson.Default.ForwardCamera);
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,IncludeFields=true,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(VisualBundleManifest))]
[JsonSerializable(typeof(ForwardCamera))]
[JsonSerializable(typeof(ForwardScene))]
internal partial class VisualBundleJson:JsonSerializerContext;
