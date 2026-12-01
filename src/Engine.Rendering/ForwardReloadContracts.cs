using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Rendering;

/// <summary>Opaque, copied payloads only. Native resources and delegates are never persisted.</summary>
public sealed record ForwardReloadCandidate(string Kind,string StableId,int EncodingVersion,string SourceSha256,string CookedSha256,byte[] Payload,long ExpectedRenderEpoch);
public sealed record ForwardCompilerFile(string Path,string Sha256);
public sealed record ForwardCompilerReceipt(string Version,string ArchiveSha256,string CompilerSha256,string CompilerClosureSha256,ForwardCompilerFile[] CompilerFiles,string Target,string Profile,string EntryPoint,string Stage,string Variant,int ExitCode,string[] Arguments,string StandardOutput,string StandardError,double Milliseconds);
public sealed record ForwardFragmentPayload(int SchemaVersion,string SourceUtf8Base64,string SourceSha256,string SpirvBase64,string SpirvSha256,string ReflectionJson,string ReflectionSha256,ForwardCompilerReceipt Compiler);
public sealed record ForwardResourceHandle(string Kind,ulong Handle,ulong AllocationBytes);
public sealed record ForwardAssetResource(string StableId,string Kind,string ContentSha256,ForwardResourceHandle[] Handles,long LastUseSerial);
public sealed record ForwardAssetRetirement(string StableId,string Kind,string ContentSha256,ForwardResourceHandle[] Handles,long LastUseSerial,long CompletedSerial,ulong FenceHandle,int FenceResult,bool Destroyed);
public sealed record ForwardReloadObservation(bool Accepted,string? Code,long BeforeRenderEpoch,long AfterRenderEpoch,string BeforeManifestSha256,string AfterManifestSha256,int ProcessId,string DeviceGeneration,ForwardAssetResource[] ActiveAssets,ForwardAssetRetirement[] Retired,ForwardSubmission[] Submissions,ForwardNativeResources Resources,double Milliseconds,string Scope)
{
    public long? StartTicks{get;init;}public long? EndTicks{get;init;}public long StopwatchFrequency{get;init;}=System.Diagnostics.Stopwatch.Frequency;
    public int? DeviceWaitIdleResult{get;init;}public bool DeviceDestroyed{get;init;}public bool TeardownCompletedFenceClaim{get;init;}
    public string? DepthFormat{get;init;}public string? ShadowDepthFloat32LittleEndianBase64{get;init;}public string? ShadowDepthSha256{get;init;}
    public string? VertexSpirvSha256{get;init;}public string? FragmentSpirvSha256{get;init;}public string? ShadowSpirvSha256{get;init;}public string? UiVertexSpirvSha256{get;init;}public string? UiFragmentSpirvSha256{get;init;}public string? ReflectionSha256{get;init;}
    public uint SubPixelPrecisionBits{get;init;}public string? DeviceName{get;init;}public uint VendorId{get;init;}public uint DeviceId{get;init;}public uint DriverVersionRaw{get;init;}public string? ApiVersion{get;init;}
}
public sealed record ForwardReloadResult(ForwardReloadObservation Observation,ForwardFrameCapture? Capture);

public static class ForwardReloadPayload
{
    public const int MaximumPayloadBytes=1024*1024;
    public const string OriginalSourceSha256="b8fc50dbac99b94e7d364c1fbeb5640873f904d94c8b7e0b7fa63437911df6d6";
    public const string SwapSourceSha256="7be0ae7dc2b9483cab876f6ce9f1fab994f63669a9814de255bdcd720e4311fa";
    public const string CompilerArchiveSha256="fc922f214b5d115f663932e59e80e0f6b6cc6fae140979cf307da6459b6f8f33";
    public const string OriginalSpirvSha256="9dafd32a373c721bad4524b6aebc775bc22cf7626a9151f1f86127fb7c5ecab4";
    public const string SwapSpirvSha256="c42020355c96320d3471305f267f02e8be168652149757d143097bd6c635c343";
    public const string ReflectionSha256="ec950dca2ec36f97fa44b08e84ac88e03735e13da39444d22e4930c29b82e847";
    public const string CompilerSha256="ed6092430562bfe4d82696abcef23134efdc15caff1f7cfc730b8bb26d930ddb";
    public const string CompilerClosureSha256="82e1d8f80346d88312078cee71c08d4a1ecf5c2f200f79dc8cd226f0b8f6416e";
    public static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static byte[] EncodeMesh(ForwardMesh mesh)
    {
        mesh.Validate();
        if (!mesh.TangentData.IsEmpty) throw new RenderContractException("RELOAD_MESH_TANGENTS", "FMV1 has no tangent attribute. Use a RenderSceneDocument candidate to replace geometry with tangents.");
        if (mesh.HasVertexStreams) throw new RenderContractException("RELOAD_MESH_VERTEX_STREAMS", $"FMV1 cannot replace mesh '{mesh.Id}' with color or named attributes. Use a RenderSceneDocument candidate.");
        if(mesh.Vertices.Length>16384||mesh.Indices.Length>49152)throw new RenderContractException("RELOAD_MESH_BOUNDS");byte[] bytes=new byte[checked(12+mesh.Vertices.Length*32+mesh.Indices.Length*4)];"FMV1"u8.CopyTo(bytes);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4),mesh.Vertices.Length);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8),mesh.Indices.Length);
        int offset=12;foreach(var v in mesh.Vertices){foreach(float f in new[]{v.Position.X,v.Position.Y,v.Position.Z,v.Normal.X,v.Normal.Y,v.Normal.Z,v.Uv.X,v.Uv.Y}){BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(offset),f);offset+=4;}}foreach(uint index in mesh.Indices){BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset),index);offset+=4;}if(bytes.Length>MaximumPayloadBytes)throw new RenderContractException("RELOAD_SIZE");return bytes;
    }
    public static ForwardMesh DecodeMesh(string id,ReadOnlySpan<byte> bytes,string sourceSha256)
    {
        if(bytes.Length<12||bytes.Length>MaximumPayloadBytes||!bytes[..4].SequenceEqual("FMV1"u8))throw new RenderContractException("RELOAD_MESH_ENCODING");if(Hash(bytes)!=sourceSha256)throw new RenderContractException("RELOAD_RAW_SOURCE_HASH");int vertices=BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]),indices=BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]);if(vertices is <3 or >16384||indices is <3 or >49152||indices%3!=0||12L+vertices*32L+indices*4L!=bytes.Length)throw new RenderContractException("RELOAD_MESH_BOUNDS");
        var v=new ForwardVertex[vertices];var ix=new uint[indices];int offset=12;for(int i=0;i<v.Length;i++){v[i]=new(new(Read(bytes,ref offset),Read(bytes,ref offset),Read(bytes,ref offset)),new(Read(bytes,ref offset),Read(bytes,ref offset),Read(bytes,ref offset)),new(Read(bytes,ref offset),Read(bytes,ref offset)));}for(int i=0;i<ix.Length;i++){ix[i]=BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);offset+=4;}var mesh=new ForwardMesh(id,v,ix,Hash(bytes[12..]),"ForwardReloadPayload.DecodeMesh@"+sourceSha256);mesh.Validate();return mesh;
    }
    private static float Read(ReadOnlySpan<byte> bytes,ref int offset){float value=BinaryPrimitives.ReadSingleLittleEndian(bytes[offset..]);offset+=4;return value;}
    public static ForwardMesh FixtureQuad(string id,float half)
    {
        if(half is not(1f or .75f))throw new RenderContractException("RELOAD_FIXTURE_SHAPE");Vector3[] corners=[new(-half,-half,0),new(half,-half,0),new(half,half,0),new(-half,half,0)];Vector2[] uv=[new(0,0),new(1,0),new(1,1),new(0,1)];int[] order=[0,1,2,0,2,3];var vertices=order.Select(i=>new ForwardVertex(corners[i],Vector3.UnitZ,uv[i])).ToArray();var mesh=new ForwardMesh(id,vertices,[0,1,2,3,4,5],new string('0',64),"ForwardReloadPayload.FixtureQuad");byte[] payload=EncodeMesh(mesh);return DecodeMesh(id,payload,Hash(payload));
    }
    public static void Validate(ForwardReloadCandidate candidate)
    {
        if(candidate is null||candidate.Kind is not("mesh" or "texture" or "forward-fragment")||string.IsNullOrWhiteSpace(candidate.StableId)||candidate.StableId.Length>128||candidate.StableId.Any(char.IsControl)||(candidate.EncodingVersion!=1&&(candidate.Kind!="texture"||candidate.EncodingVersion is not(2 or 3)))||!RenderMath.Hash(candidate.SourceSha256)||!RenderMath.Hash(candidate.CookedSha256)||candidate.Payload is not {Length:>0 and <=MaximumPayloadBytes}||Hash(candidate.Payload)!=candidate.CookedSha256||candidate.ExpectedRenderEpoch is <1 or >=uint.MaxValue)throw new RenderContractException("RELOAD_CANDIDATE");
        if(candidate.Kind is "mesh" or "texture"&&candidate.SourceSha256!=candidate.CookedSha256)throw new RenderContractException("RELOAD_RAW_SOURCE_HASH");if(candidate.Kind=="mesh")_ =DecodeMesh(candidate.StableId,candidate.Payload,candidate.SourceSha256);else if(candidate.Kind=="texture"){if(candidate.EncodingVersion is 2 or 3){if(candidate.Payload.Length<4||!(candidate.EncodingVersion==2?candidate.Payload.AsSpan(0,4).SequenceEqual("FTX2"u8):candidate.Payload.AsSpan(0,4).SequenceEqual("FTX3"u8)))throw new RenderContractException("TEXTURE_PAYLOAD");var texture=ForwardTexturePayload.Decode(candidate.Payload);if(texture.ColorSpace!=TextureColorSpace.Srgb||!texture.Opaque)throw new RenderContractException("MATERIAL_TEXTURE_COLOR", $"Texture reload for '{candidate.StableId}' requires an opaque sRGB base image. Received {texture.ColorSpace} (opaque: {texture.Opaque}). " + MaterialProgramBinding.NamedDataTextureHint);}else if(candidate.Payload.Length!=4||candidate.Payload[3]!=255)throw new RenderContractException("RELOAD_TEXTURE_UNSUPPORTED");}else _=DecodeFragment(candidate.Payload,candidate.SourceSha256);
    }
    public static ForwardFragmentPayload DecodeFragment(ReadOnlySpan<byte> bytes,string sourceSha256)
    {
        try
        {
            if(bytes.Length is <=0 or >MaximumPayloadBytes)throw new RenderContractException("RELOAD_SIZE");using(var doc=JsonDocument.Parse(bytes.ToArray()))RejectDuplicates(doc.RootElement);
            var value=JsonSerializer.Deserialize(bytes,ForwardReloadJson.Default.ForwardFragmentPayload)??throw new RenderContractException("RELOAD_SHADER_SCHEMA");var receipt=value.Compiler;byte[] source=Convert.FromBase64String(value.SourceUtf8Base64),spv=Convert.FromBase64String(value.SpirvBase64);
            if(value.SchemaVersion!=1||Hash(source)!=sourceSha256||value.SourceSha256!=sourceSha256||sourceSha256!=(receipt.Variant=="original"?OriginalSourceSha256:receipt.Variant=="swap-rb"?SwapSourceSha256:"")||Hash(spv)!=value.SpirvSha256||Hash(Encoding.UTF8.GetBytes(value.ReflectionJson))!=value.ReflectionSha256)throw new RenderContractException("RELOAD_SHADER_HASH");
            if(value.SpirvSha256!=(receipt.Variant=="original"?OriginalSpirvSha256:SwapSpirvSha256)||value.ReflectionSha256!=ReflectionSha256)throw new RenderContractException("RELOAD_SHADER_KNOWN_PRODUCTS");
            if(receipt.Version!="2026.19"||receipt.ArchiveSha256!=CompilerArchiveSha256||receipt.CompilerSha256!=CompilerSha256||receipt.CompilerClosureSha256!=CompilerClosureSha256||receipt.Target!="spirv"||receipt.Profile!="spirv_1_3"||receipt.EntryPoint!="fragmentMain"||receipt.Stage!="fragment"||receipt.ExitCode!=0||!double.IsFinite(receipt.Milliseconds)||receipt.Milliseconds<0||receipt.CompilerFiles is not {Length:>=1 and <=64}||receipt.CompilerFiles.Any(f=>f is null||!RenderMath.Hash(f.Sha256)||string.IsNullOrWhiteSpace(f.Path))||receipt.CompilerFiles.Select(f=>f.Path).Distinct(StringComparer.Ordinal).Count()!=receipt.CompilerFiles.Length||!receipt.CompilerFiles.Any(f=>f.Path=="bin/slangc.exe"&&f.Sha256==receipt.CompilerSha256)||receipt.Arguments is not {Length:>=13 and <=32}||receipt.StandardOutput is null||receipt.StandardError is null)throw new RenderContractException("RELOAD_COMPILER_RECEIPT");
            string closure=string.Join("\n",receipt.CompilerFiles.OrderBy(f=>f.Path,StringComparer.Ordinal).Select(f=>f.Path+"="+f.Sha256));if(Hash(Encoding.UTF8.GetBytes(closure))!=CompilerClosureSha256)throw new RenderContractException("RELOAD_COMPILER_CLOSURE");
            string[] args=receipt.Arguments;foreach(var pair in new[]{("-target","spirv"),("-profile","spirv_1_3"),("-entry","fragmentMain"),("-stage","fragment")}){int at=Array.IndexOf(args,pair.Item1);if(at<0||at+1>=args.Length||args[at+1]!=pair.Item2)throw new RenderContractException("RELOAD_COMPILER_ARGUMENTS");}
            ForwardLayout.ValidateReflection(value.ReflectionJson);ValidateFragmentOutputs(value.ReflectionJson);return value;
        }
        catch(Exception error)when(error is JsonException or FormatException or NullReferenceException or KeyNotFoundException or InvalidOperationException){throw new RenderContractException("RELOAD_SHADER_SCHEMA");}
    }
    private static void ValidateFragmentOutputs(string json)
    {
        using var document=JsonDocument.Parse(json);var entries=document.RootElement.GetProperty("entryPoints");if(entries.GetArrayLength()!=1)throw new RenderContractException("RELOAD_SHADER_OUTPUT");var entry=entries[0];if(entry.GetProperty("name").GetString()!="fragmentMain"||entry.GetProperty("stage").GetString()!="fragment")throw new RenderContractException("RELOAD_SHADER_OUTPUT");var result=entry.GetProperty("result");var fields=result.GetProperty("type").GetProperty("fields");if(fields.GetArrayLength()!=2)throw new RenderContractException("RELOAD_SHADER_OUTPUT");
        var color=fields[0];var id=fields[1];if(color.GetProperty("name").GetString()!="color"||id.GetProperty("name").GetString()!="objectId"||color.GetProperty("binding").GetProperty("kind").GetString()!="varyingOutput"||color.GetProperty("binding").GetProperty("index").GetInt32()!=0||id.GetProperty("binding").GetProperty("kind").GetString()!="varyingOutput"||id.GetProperty("binding").GetProperty("index").GetInt32()!=1||color.GetProperty("type").GetProperty("kind").GetString()!="vector"||color.GetProperty("type").GetProperty("elementCount").GetInt32()!=4||color.GetProperty("type").GetProperty("elementType").GetProperty("scalarType").GetString()!="float32"||id.GetProperty("type").GetProperty("scalarType").GetString()!="uint32")throw new RenderContractException("RELOAD_SHADER_OUTPUT");
    }
    private static void RejectDuplicates(JsonElement value){if(value.ValueKind==JsonValueKind.Object){var names=new HashSet<string>(StringComparer.Ordinal);foreach(var field in value.EnumerateObject()){if(!names.Add(field.Name))throw new RenderContractException("RELOAD_JSON_DUPLICATE");RejectDuplicates(field.Value);}}else if(value.ValueKind==JsonValueKind.Array)foreach(var item in value.EnumerateArray())RejectDuplicates(item);}
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ForwardFragmentPayload))]
[JsonSerializable(typeof(ForwardReloadObservation))]
public partial class ForwardReloadJson:JsonSerializerContext;
