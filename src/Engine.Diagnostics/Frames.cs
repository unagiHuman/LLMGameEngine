using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Engine.Course;

namespace Engine.Diagnostics;

public sealed record BuildFile(string Name,string Sha256);
public static class DiagnosticBuild
{
    public static BuildFile[] Files(string directory,bool coreClr)
    {
        string[] names=coreClr?["Engine.Diagnostics.Runner.dll","Engine.Diagnostics.dll","Engine.Course.dll","Engine.Core.dll","Engine.Contracts.dll","Engine.Rendering.dll","Engine.Rendering.Vulkan.dll","Silk.NET.Vulkan.dll","Silk.NET.Core.dll"]:["Engine.Diagnostics.Runner.exe"];
        return names.OrderBy(name=>name,StringComparer.Ordinal).Select(name=>new BuildFile(name,DiagnosticFiles.Hash(DiagnosticFiles.Read(Path.Combine(directory,name),64*1024*1024)))).ToArray();
    }
    public static string Hash(BuildFile[] files)=>DiagnosticFiles.Hash(string.Join("\n",files.OrderBy(file=>file.Name,StringComparer.Ordinal).Select(file=>file.Name+"="+file.Sha256))+"\n");
}
public sealed record DiagnosticFrame(int SchemaVersion,string RunId,int Sequence,int FrameNumber,int Tick,string BuildHash,string SourceSha256,string InputSha256,
    string CanonicalState,string StateSha256,string AssetHash,string VertexShaderSha256,string FragmentShaderSha256,string CameraJson,string BoxesJson,string DeviceJson,
    string RgbaBase64,string RgbaSha256,string PngBase64,string PngSha256,string Origin,string Scope)
{
    public string SourceRevision {get;init;}="";
    public string SourceRevisionKind {get;init;}="authoring-scene-revision";
    public string? SourceCommit {get;init;}
    public string SourceCommitReason {get;init;}="Git commit was not supplied to this runtime; exact compiled artifact hashes and outer source verification bind the build.";
    public string SimEpoch {get;init;}="1";
    public string RenderEpoch {get;init;}="1";
    public string EpochReason {get;init;}="Fixed code and shader assets; no hot replacement in this diagnostic session.";
    public double InterpolationAlpha {get;init;}
    public string InterpolationReason {get;init;}="No interpolation; complete current Tick State is supplied synchronously.";
    public double? GpuMilliseconds {get;init;}
    public string GpuMillisecondsReason {get;init;}="GPU timestamps are not implemented.";
    public double? XrPredictedTime {get;init;}
    public string XrPredictedTimeReason {get;init;}="Desktop diagnostic runner does not use OpenXR.";
    public string ReferenceTraceKind {get;init;}="precomputed-complete-reference-replay";
    public string LiveTraceKind {get;init;}="observed-lossless-prefix";
    public bool LiveTraceComplete {get;init;}
    public string DepthFormat {get;init;}="synthetic-codec-control";
    public string DepthMode {get;init;}="LESS/write/clear1";
}

public static class FrameBinding
{
    public static string AssetHash(DiagnosticFrame frame)=>DiagnosticFiles.Hash("course-box-assets-v1\n"+frame.SourceSha256+"\n"+frame.VertexShaderSha256+"\n"+frame.FragmentShaderSha256+"\n"+frame.BoxesJson+"\n"+frame.CameraJson+"\n");
    public static byte[] Validate(DiagnosticFrame frame,ReplayTrace trace,string expectedBuild,string expectedRun,int afterSequence,string expectedOrigin="vulkan-gpu-readback",int afterFrameNumber=0,string? expectedVertexSha256=null,string? expectedFragmentSha256=null)
    {
        ReplayDiagnostics.Validate(trace);
        if(frame is null||frame.SchemaVersion!=1||frame.RunId!=expectedRun||frame.Sequence<=afterSequence||frame.FrameNumber<=afterFrameNumber||frame.Tick<0||frame.Tick>=trace.States.Length)throw new DiagnosticException("FRAME_SEQUENCE");
        if(frame.BuildHash!=expectedBuild||trace.BuildHash!=expectedBuild)throw new DiagnosticException("FRAME_BUILD");
        if(frame.DepthMode!="LESS/write/clear1"||(expectedOrigin=="vulkan-gpu-readback"?frame.DepthFormat is not("D32Sfloat" or "D16Unorm"):frame.DepthFormat!="synthetic-codec-control"))throw new DiagnosticException("FRAME_DEPTH");
        if(frame.SourceSha256!=trace.SourceSha256||frame.InputSha256!=trace.InputSha256||frame.Origin!=expectedOrigin)throw new DiagnosticException("FRAME_BINDING");
        if(!DiagnosticFiles.ValidHash(expectedVertexSha256)||!DiagnosticFiles.ValidHash(expectedFragmentSha256)||frame.VertexShaderSha256!=expectedVertexSha256||frame.FragmentShaderSha256!=expectedFragmentSha256)throw new DiagnosticException("FRAME_SHADER");
        TraceState state=trace.States[frame.Tick];if(frame.CanonicalState!=state.CanonicalJson||frame.StateSha256!=state.Sha256)throw new DiagnosticException("FRAME_STATE");
        using(var canonical=DiagnosticFiles.Parse(DiagnosticFiles.Utf8.GetBytes(state.CanonicalJson),8192))
            if(frame.SourceRevision!=canonical.RootElement.GetProperty("sceneRevision").GetString()||frame.SourceRevisionKind!="authoring-scene-revision"||frame.SourceCommit is not null||string.IsNullOrEmpty(frame.SourceCommitReason)||
                frame.LiveTraceComplete!=(canonical.RootElement.GetProperty("status").GetString()!="RUNNING")||frame.SimEpoch!="1"||frame.RenderEpoch!="1"||frame.InterpolationAlpha!=0||string.IsNullOrEmpty(frame.EpochReason)||string.IsNullOrEmpty(frame.InterpolationReason)||
                frame.GpuMilliseconds is not null||string.IsNullOrEmpty(frame.GpuMillisecondsReason)||frame.XrPredictedTime is not null||string.IsNullOrEmpty(frame.XrPredictedTimeReason)||frame.ReferenceTraceKind!="precomputed-complete-reference-replay"||frame.LiveTraceKind is not("observed-lossless-prefix" or "verified-reconstructed-prefix-plus-observed-suffix"))throw new DiagnosticException("FRAME_HEADER");
        if(!DiagnosticFiles.ValidHash(frame.VertexShaderSha256)||!DiagnosticFiles.ValidHash(frame.FragmentShaderSha256)||frame.AssetHash!=AssetHash(frame))throw new DiagnosticException("FRAME_ASSET");
        if(frame.CameraJson is null||frame.BoxesJson is null||frame.DeviceJson is null||frame.CameraJson.Length>4096||frame.BoxesJson.Length>16384||frame.DeviceJson.Length>8192)throw new DiagnosticException("FRAME_METADATA");
        if(frame.CameraJson!=DiagnosticPresentation.CameraJson||frame.BoxesJson!=DiagnosticPresentation.BoxesJson(trace,frame.Tick))throw new DiagnosticException("FRAME_PRESENTATION");
        using var camera=DiagnosticFiles.Parse(DiagnosticFiles.Utf8.GetBytes(frame.CameraJson),4096);using var boxes=DiagnosticFiles.Parse(DiagnosticFiles.Utf8.GetBytes(frame.BoxesJson),16384);using var device=DiagnosticFiles.Parse(DiagnosticFiles.Utf8.GetBytes(frame.DeviceJson),8192);
        if(expectedOrigin=="vulkan-gpu-readback")ValidateDevice(device.RootElement);
        byte[] rgba=Base64(frame.RgbaBase64,262144),png=Base64(frame.PngBase64,400000);
        if(rgba.Length!=262144||DiagnosticFiles.Hash(rgba)!=frame.RgbaSha256||DiagnosticFiles.Hash(png)!=frame.PngSha256)throw new DiagnosticException("FRAME_HASH");
        if(!FramePng.Decode(png).AsSpan().SequenceEqual(rgba))throw new DiagnosticException("FRAME_PNG_MISMATCH");return rgba;
    }
    private static byte[] Base64(string text,int maximum)
    {
        if(text is null||text.Length>((maximum+2)/3)*4)throw new DiagnosticException("FRAME_SIZE");
        try {byte[] result=Convert.FromBase64String(text);if(result.Length>maximum||Convert.ToBase64String(result)!=text)throw new DiagnosticException("FRAME_ENCODING");return result;}catch(FormatException){throw new DiagnosticException("FRAME_ENCODING");}
    }
    private static void ValidateDevice(JsonElement device)
    {
        string[] fields=["name","deviceType","vendorId","deviceId","driverVersionRaw","apiVersion","loaderVersion","queueFamily","requiredApiVersion","enabledExtensions","validationStatus","loaderLibraryPath","loaderLibrarySha256"];
        if(device.ValueKind!=JsonValueKind.Object||device.EnumerateObject().Count()!=fields.Length||fields.Any(field=>!device.TryGetProperty(field,out _)))throw new DiagnosticException("FRAME_DEVICE");
        DiagnosticFiles.Object(device,fields);
        if(device.GetProperty("name").ValueKind!=JsonValueKind.String||device.GetProperty("name").GetString() is not {Length:>=1 and <=256}||
            device.GetProperty("deviceType").GetString() is not("DiscreteGpu" or "IntegratedGpu" or "VirtualGpu" or "Other")||
            !device.GetProperty("vendorId").TryGetUInt32(out uint vendor)||vendor==0||!device.GetProperty("deviceId").TryGetUInt32(out _)||!device.GetProperty("driverVersionRaw").TryGetUInt32(out _)||!device.GetProperty("queueFamily").TryGetUInt32(out _)||
            !Version.TryParse(device.GetProperty("apiVersion").GetString(),out var api)||api<new Version(1,1,0)||!Version.TryParse(device.GetProperty("loaderVersion").GetString(),out var loader)||loader<new Version(1,1,0)||
            device.GetProperty("requiredApiVersion").GetString()!="1.1.0"||device.GetProperty("enabledExtensions").ValueKind!=JsonValueKind.Array||device.GetProperty("enabledExtensions").GetArrayLength()!=0||device.GetProperty("validationStatus").GetString()!="not-enabled-unverified")throw new DiagnosticException("FRAME_DEVICE");
        string? path=device.GetProperty("loaderLibraryPath").GetString(),hash=device.GetProperty("loaderLibrarySha256").GetString();
        string expected=Path.Combine(Environment.SystemDirectory,"vulkan-1.dll");
        if(!OperatingSystem.IsWindows()||!string.Equals(path,expected,StringComparison.OrdinalIgnoreCase)||!DiagnosticFiles.ValidHash(hash)||DiagnosticFiles.Hash(DiagnosticFiles.Read(expected,64*1024*1024))!=hash)throw new DiagnosticException("FRAME_DEVICE");
    }
}
public sealed record BoxSnapshot(string Id,string Kind,string XRaw,string YRaw,string ZRaw,string HalfXRaw,string HalfYRaw,string HalfZRaw,float[] Color);
public sealed record CameraSnapshot(float[] Eye,float[] Target,float[] Up,float VerticalFovRadians,float Near,float Far,string Convention);
public static class DiagnosticPresentation
{
    public static string CameraJson=>JsonSerializer.Serialize(new CameraSnapshot([13,12,17],[1,0,0],[0,1,0],MathF.PI/4,.1f,100,"RH Y-up; projection.M22 flipped; positive viewport; row0 top; depth LESS/write/clear1."),DiagnosticJsonContext.Default.CameraSnapshot);
    public static BoxSnapshot[] Boxes(ReplayTrace trace,int tick)
    {
        var scene=CourseCompiler.RequireScene(DiagnosticFiles.Utf8.GetString(Convert.FromBase64String(trace.SourceBase64)));GameplayPoint state=ReplayDiagnostics.Gameplay(trace.States[tick]);
        var result=scene.Boxes.Select(box=>Box(box.Id.ToString(),box.Kind,box.Center.X,checked(box.Center.Y+(box.Kind=="door"&&box.Open?3*4294967296L:0)),box.Center.Z,box.HalfExtents.X,box.HalfExtents.Y,box.HalfExtents.Z)).ToList();
        result.Add(Box(scene.Player.Id.ToString(),"player",long.Parse(state.XRaw,System.Globalization.CultureInfo.InvariantCulture),long.Parse(state.YRaw,System.Globalization.CultureInfo.InvariantCulture),long.Parse(state.ZRaw,System.Globalization.CultureInfo.InvariantCulture),scene.Player.Half.X,scene.Player.Half.Y,scene.Player.Half.Z));return result.ToArray();
    }
    public static string BoxesJson(ReplayTrace trace,int tick)=>JsonSerializer.Serialize(Boxes(trace,tick),DiagnosticJsonContext.Default.BoxSnapshotArray);
    private static BoxSnapshot Box(string id,string kind,long x,long y,long z,long hx,long hy,long hz)
    {
        float[] color=kind switch{"player"=>[.95f,.35f,.15f,1],"support"=>[.2f,.6f,.3f,1],"bridge"=>[.75f,.55f,.2f,1],"door"=>[.7f,.25f,.2f,1],"obstacle"=>[.6f,.25f,.75f,1],"goal"=>[.15f,.55f,.95f,1],_=>throw new DiagnosticException("FRAME_KIND")};
        string Number(long value)=>value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new(id,kind,Number(x),Number(y),Number(z),Number(hx),Number(hy),Number(hz),color);
    }
}
/// <summary>PNG wrapper/validator, never a renderer. RGBA is unchanged and bounded to the 256x256 diagnostic readback.</summary>
public static class FramePng
{
    public static byte[] Encode(byte[] rgba)
    {
        if(rgba.Length!=262144)throw new DiagnosticException("PNG_LENGTH");using var output=new MemoryStream();output.Write([137,80,78,71,13,10,26,10]);
        byte[] header=new byte[13];BinaryPrimitives.WriteUInt32BigEndian(header,256);BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4),256);header[8]=8;header[9]=6;Chunk(output,"IHDR",header);
        using var compressed=new MemoryStream();using(var zlib=new ZLibStream(compressed,CompressionLevel.Optimal,true))for(int row=0;row<256;row++){zlib.WriteByte(0);zlib.Write(rgba,row*1024,1024);}
        Chunk(output,"IDAT",compressed.ToArray());Chunk(output,"IEND",[]);return output.ToArray();
    }
    public static byte[] Decode(byte[] png)
    {
        if(png.Length>400000||png.Length<57||!png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new DiagnosticException("PNG_SIGNATURE");
        int offset=8,stage=0;using var compressed=new MemoryStream();bool ended=false;
        while(offset<png.Length)
        {
            if(offset>png.Length-12)throw new DiagnosticException("PNG_LENGTH");uint count=BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset));if(count>400000||count>(uint)(png.Length-offset-12))throw new DiagnosticException("PNG_LENGTH");
            int length=(int)count;ReadOnlySpan<byte> type=png.AsSpan(offset+4,4),data=png.AsSpan(offset+8,length);uint crc=BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset+8+length));
            if(crc!=Crc(png.AsSpan(offset+4,length+4)))throw new DiagnosticException("PNG_CRC");string name=Encoding.ASCII.GetString(type);
            if(name=="IHDR"&&stage==0)
            {if(length!=13||BinaryPrimitives.ReadUInt32BigEndian(data)!=256||BinaryPrimitives.ReadUInt32BigEndian(data[4..])!=256||data[8]!=8||data[9]!=6||data[10]!=0||data[11]!=0||data[12]!=0)throw new DiagnosticException("PNG_FORMAT");stage=1;}
            else if(name=="IDAT"&&stage==1){compressed.Write(data);}
            else if(name=="IEND"&&stage==1&&compressed.Length>0&&length==0){ended=true;offset+=12;break;}
            else throw new DiagnosticException("PNG_FORMAT");offset+=12+length;
        }
        if(!ended||offset!=png.Length)throw new DiagnosticException("PNG_LENGTH");compressed.Position=0;byte[] decoded=new byte[256*1025];
        try {using var zlib=new ZLibStream(compressed,CompressionMode.Decompress);zlib.ReadExactly(decoded);if(zlib.ReadByte()!=-1)throw new DiagnosticException("PNG_LENGTH");}
        catch(InvalidDataException){throw new DiagnosticException("PNG_ZLIB");}catch(EndOfStreamException){throw new DiagnosticException("PNG_LENGTH");}
        byte[] rgba=new byte[262144];for(int row=0;row<256;row++){if(decoded[row*1025]!=0)throw new DiagnosticException("PNG_FILTER");decoded.AsSpan(row*1025+1,1024).CopyTo(rgba.AsSpan(row*1024));}return rgba;
    }
    private static void Chunk(Stream output,string name,byte[] data)
    {
        Span<byte> size=stackalloc byte[4];BinaryPrimitives.WriteUInt32BigEndian(size,(uint)data.Length);output.Write(size);byte[] type=Encoding.ASCII.GetBytes(name);output.Write(type);output.Write(data);
        byte[] checksum=new byte[4+data.Length];type.CopyTo(checksum,0);data.CopyTo(checksum,4);BinaryPrimitives.WriteUInt32BigEndian(size,Crc(checksum));output.Write(size);
    }
    private static uint Crc(ReadOnlySpan<byte> bytes)
    {uint crc=0xffffffff;foreach(byte b in bytes){crc^=b;for(int i=0;i<8;i++)crc=(crc>>1)^((crc&1)!=0?0xedb88320u:0);}return crc^0xffffffff;}
}
