using Engine.Gameplay;
using Engine.Rendering;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
namespace Samples.GravityGate;
public sealed record GameInspectorPacket(ForwardBinding Binding,uint SelectedObjectId,ForwardObjectProvenance? Object,string BodyFieldProvenance,string SourcePath,int SourceLine,string SourceSha256,string SourceSnippet,bool CodeJump,string Scope);
public sealed record GameCapturePacket(ForwardBinding Binding,int Width,int Height,string ColorSha256,string DepthSha256,string ObjectIdSha256,ForwardObjectProvenance[] Objects,ForwardPassTiming[] Passes,ForwardNativeResources Resources,string Origin,string Scope);
public static class GameInspector
{
    private static string Source([CallerFilePath]string path=""){string deployed=Path.Combine(AppContext.BaseDirectory,"Content","GravityGateModule.cs");return File.Exists(deployed)?deployed:Path.Combine(Path.GetDirectoryName(path)!,"GravityGateModule.cs");}
    public static GameInspectorPacket Select(ForwardFrameCapture frame,uint id,bool codeJump)
    {
        string path=Source();string[] lines=File.Exists(path)?File.ReadAllLines(path):[];int line=Array.FindIndex(lines,x=>x.Contains("IsGoal(in SphereBody",StringComparison.Ordinal))+1;string snippet=lines.Length==0?"public source unavailable in this distribution; see SDK manifest":string.Join("\n",lines.Skip(Math.Max(0,line-2)).Take(4));
        return new(frame.Binding,id,frame.Objects.SingleOrDefault(x=>x.ObjectId==id),"GameState.Body.Position/Velocity/RadiusRaw (Q32.32, readonly render extraction)",path,line,File.Exists(path)?GameFormat.Hash(File.ReadAllBytes(path)):"",snippet,codeJump,"actual ObjectId selection binding; source snippet from public game module, no engine patch or simulation mutation");
    }
    public static void Capture(string directory,string name,ForwardFrameCapture frame)
    {
        byte[] depth=System.Runtime.InteropServices.MemoryMarshal.AsBytes(frame.Depth.AsSpan()).ToArray(),ids=System.Runtime.InteropServices.MemoryMarshal.AsBytes(frame.ObjectIds.AsSpan()).ToArray();File.WriteAllBytes(Path.Combine(directory,name+"-color.rgba"),frame.ColorRgba);File.WriteAllBytes(Path.Combine(directory,name+"-depth.f32"),depth);File.WriteAllBytes(Path.Combine(directory,name+"-objectids.u32"),ids);
        GameEvidence.Write(Path.Combine(directory,name+"-capture.json"),new GameCapturePacket(frame.Binding,frame.Width,frame.Height,GameFormat.Hash(frame.ColorRgba),GameFormat.Hash(depth),GameFormat.Hash(ids),frame.Objects,frame.PassTimings,frame.Resources,frame.Origin,frame.Scope),SampleJson.Default.GameCapturePacket);
    }
    public static string Describe(GameInspectorPacket packet,ForwardFrameCapture frame)=>"Object "+packet.SelectedObjectId+" / Tick "+packet.Binding.Tick+" / "+packet.BodyFieldProvenance+"\r\n"+packet.SourcePath+":"+packet.SourceLine+"\r\n"+packet.SourceSnippet+"\r\n"+string.Join("; ",frame.PassTimings.Select(p=>p.PassId+" CPU "+p.CpuRecordMilliseconds.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+"ms GPU "+(p.GpuMilliseconds?.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)??p.GpuUnavailableReason)));
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(GameInspectorPacket))]
[JsonSerializable(typeof(GameCapturePacket))]
public partial class SampleJson:JsonSerializerContext;
