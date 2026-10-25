using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Browser;

namespace Samples.BrowserSurface;

public sealed record LabState(long Tick,long PositionRaw,int Shots,int PointerDowns,int Updates,int Presents,
    int EmptyFrames,int MultipleFrames,int ConsumedBatches,bool Paused,bool Faulted,int Pending,
    float[] Eye,float Yaw,float Pitch,long AudioFrames,bool Walking,int FootYmm,int Xmm,int Zmm,string TerrainSha256);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LabState))]
internal partial class LabJson : JsonSerializerContext;

public static unsafe class BrowserExports
{
    private static HostLab? client;
    private static BrowserGameHost? host;
    private static nint text,pcm;
    private static string error="";
    public static LabState State(HostLab c,BrowserGameHost h)=>new(c.Tick,c.PositionRaw,c.Shots,c.PointerDowns,c.Updates,c.Presents,
        c.EmptyFrames,c.MultipleFrames,c.ConsumedBatches,h.Host.Frame?.Paused??false,h.Host.Faulted,h.Host.PendingInputFrames,
        [c.Eye.X,c.Eye.Y,c.Eye.Z],c.Yaw,c.Pitch,c.Mixer.Observation().MixedFrames,c.Walking,c.Walker.FootYmm,c.Walker.Xmm,c.Walker.Zmm,c.Scene.Terrain.Sha256);
    private static int Attempt(Action operation){try{operation();error="";return 1;}catch(Exception e){error=e is GameException g?g.Code:e.Message;return 0;}}
    private static string Read(byte* ptr,int bytes){if(ptr==null||bytes is <0 or >1_048_576)throw new GameException("HOST_ABI_BOUNDS");return new UTF8Encoding(false,true).GetString(new ReadOnlySpan<byte>(ptr,bytes));}
    private static nint Text(string value){byte[] data=Encoding.UTF8.GetBytes(value);if(data.Length>1_048_576)throw new GameException("HOST_ABI_BOUNDS");nint next=(nint)NativeMemory.Alloc((nuint)data.Length+1);if(next==0)throw new OutOfMemoryException();data.CopyTo(new Span<byte>((void*)next,data.Length));((byte*)next)[data.Length]=0;NativeMemory.Free((void*)text);return text=next;}
    [UnmanagedCallersOnly(EntryPoint="host_alloc")] public static nint Alloc(int bytes){try{return bytes is >0 and <=1_048_577?(nint)NativeMemory.Alloc((nuint)bytes):0;}catch{return 0;}}
    [UnmanagedCallersOnly(EntryPoint="host_free")] public static void Free(nint ptr)=>NativeMemory.Free((void*)ptr);
    [UnmanagedCallersOnly(EntryPoint="host_init")] public static int Init()=>Attempt(()=>{if(host!=null)throw new GameException("HOST_ALREADY_INITIALIZED");var c=new HostLab();try{var h=new BrowserGameHost(c,HostLab.Bindings);pcm=(nint)NativeMemory.Alloc(8192);if(pcm==0){h.Dispose();throw new OutOfMemoryException();}client=c;host=h;}catch{c.Dispose();throw;}});
    [UnmanagedCallersOnly(EntryPoint="host_advance")] public static int Advance(byte* ptr,int bytes)=>Attempt(()=>Require().Advance(BrowserGameHost.ReadPacket(Read(ptr,bytes))));
    [UnmanagedCallersOnly(EntryPoint="host_state")] public static nint State(){nint p=0;Attempt(()=>p=Text(JsonSerializer.Serialize(State(client!,Require()),LabJson.Default.LabState)));return p;}
    [UnmanagedCallersOnly(EntryPoint="host_save")] public static nint Save(){nint p=0;Attempt(()=>{Require();p=Text(Convert.ToBase64String(client!.Save()));});return p;}
    [UnmanagedCallersOnly(EntryPoint="host_view")] public static int View(int mode)=>Attempt(()=>{Require();client!.View(mode);});
    [UnmanagedCallersOnly(EntryPoint="host_restore_view")] public static int RestoreView(double x,double y,double z,double yaw,double pitch)=>Attempt(()=>{Require();client!.RestoreView((float)x,(float)y,(float)z,(float)yaw,(float)pitch);});
    [UnmanagedCallersOnly(EntryPoint="host_restore_at")] public static int RestoreAt(byte* ptr,int bytes,double timestamp)=>Attempt(()=>{if(!double.IsFinite(timestamp)||timestamp<0||timestamp>BrowserGameHost.MaximumTimestamp||timestamp!=Math.Truncate(timestamp))throw new GameException("BROWSER_HOST_CLOCK");var h=Require();client!.Restore(Convert.FromBase64String(Read(ptr,bytes)),h,(long)timestamp);});
    [UnmanagedCallersOnly(EntryPoint="host_audio")] public static nint Audio(int frames){nint p=0;Attempt(()=>{Require();if(frames is <1 or >2048)throw new GameException("HOST_AUDIO_BOUNDS");client!.Mixer.Mix(new Span<short>((void*)pcm,frames*2));p=pcm;});return p;}
    [UnmanagedCallersOnly(EntryPoint="host_error")] public static nint Error(){try{return Text(error);}catch{return 0;}}
    [UnmanagedCallersOnly(EntryPoint="host_dispose")] public static int Dispose()=>Attempt(()=>{host?.Dispose();host=null;client=null;NativeMemory.Free((void*)text);text=0;NativeMemory.Free((void*)pcm);pcm=0;});
    [UnmanagedCallersOnly(EntryPoint="host_scene")] public static nint Scene(){nint p=0;Attempt(()=>{Require();var packet=client!.Scene.Web.PacketJson;byte[] bytes=Encoding.UTF8.GetBytes(packet);if(bytes.Length>4*1_048_576)throw new GameException("NATURE_SCENE_BOUNDS");p=Text("{\"contract\":\"nature-scene-chunks-v1\",\"characters\":"+packet.Length+",\"bytes\":"+bytes.Length+",\"chunks\":"+((packet.Length+262143)/262144)+",\"sha256\":\""+Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))+"\"}");});return p;}
    [UnmanagedCallersOnly(EntryPoint="host_scene_chunk")] public static nint SceneChunk(int index){nint p=0;Attempt(()=>{Require();var packet=client!.Scene.Web.PacketJson;int count=(packet.Length+262143)/262144;if(count>16||index<0||index>=count)throw new GameException("NATURE_SCENE_CHUNK");int offset=index*262144;p=Text(packet.Substring(offset,Math.Min(262144,packet.Length-offset)));});return p;}
    [UnmanagedCallersOnly(EntryPoint="host_scene_plan")] public static nint ScenePlan(){nint p=0;Attempt(()=>{Require();p=Text(client!.Scene.Plan.CanonicalJson);});return p;}
    [UnmanagedCallersOnly(EntryPoint="host_scene_frame")] public static nint Frame(int width,int height){nint p=0;Attempt(()=>{Require();if(width<1||height<1||width>16384||height>16384)throw new GameException("SCENE_SURFACE");p=Text(client!.Scene.Capture(client.Eye,client.Yaw,client.Pitch,width/(float)height,client.Tick));});return p;}
    [UnmanagedCallersOnly(EntryPoint="host_scene_verify")] public static nint VerifyScene(){nint p=0;Attempt(()=>p=Text(SceneVerification.Run()));return p;}
    [UnmanagedCallersOnly(EntryPoint="host_surface_mode")] public static int SurfaceMode(int shadows,int polished)=>Attempt(()=>{Require();if(shadows is <0 or >1||polished is <0 or >1)throw new GameException("SURFACE_MODE");client!.Scene.CastShadows=shadows==1;client.Scene.Polished=polished==1;});
    private static BrowserGameHost Require()=>host??throw new GameException("HOST_NOT_INITIALIZED");
    [UnmanagedCallersOnly(EntryPoint="host_lod_save")] public static nint LodSave(){nint p=0;Attempt(()=>{Require();p=Text(Convert.ToBase64String(client!.Scene.LodState.Save()));});return p;}
    [UnmanagedCallersOnly(EntryPoint="host_crossfade_mode")] public static int CrossfadeMode(int mode)=>Attempt(()=>{Require();if(mode is <0 or >1)throw new GameException("LOD_CROSSFADE_MODE");client!.Scene.CrossfadeLod=mode==1;client.Scene.CrossfadeState.Clear();});
    [UnmanagedCallersOnly(EntryPoint="host_crossfade_time")] public static int CrossfadeTime(double time)=>Attempt(()=>{Require();if(!double.IsFinite(time)||time<0||time>9_000_000_000_000_000||time!=Math.Truncate(time))throw new GameException("LOD_CROSSFADE_CLOCK");client!.Scene.LodTimestampMicroseconds=(long)time;});
    [UnmanagedCallersOnly(EntryPoint="host_crossfade_save")] public static nint CrossfadeSave(){nint p=0;Attempt(()=>{Require();p=Text(Convert.ToBase64String(client!.Scene.CrossfadeState.Save()));});return p;}
    [UnmanagedCallersOnly(EntryPoint="host_crossfade_restore")] public static int CrossfadeRestore(byte* ptr,int bytes)=>Attempt(()=>{Require();var c=client!;c.Scene.CrossfadeState.Restore(Convert.FromBase64String(Read(ptr,bytes)),c.Scene.Frame(c.Eye,c.Yaw,c.Pitch,16f/9,c.Tick).ToForwardFrameInput().Scene,c.Scene.LodGroups,c.Scene.LodTimestampMicroseconds);});
    [UnmanagedCallersOnly(EntryPoint="host_lod_restore")] public static int LodRestore(byte* ptr,int bytes)=>Attempt(()=>{Require();var c=client!;c.Scene.LodState.Restore(Convert.FromBase64String(Read(ptr,bytes)),c.Scene.Frame(c.Eye,c.Yaw,c.Pitch,16f/9,c.Tick).ToForwardFrameInput().Scene,c.Scene.LodGroups);});
    [UnmanagedCallersOnly(EntryPoint="host_scene_lights")] public static nint Lights(){nint p=0;Attempt(()=>{Require();p=Text(client!.Scene.LightValues(client.Tick).ToJson());});return p;}
    [UnmanagedCallersOnly(EntryPoint="host_scene_light_basis")] public static int LightBasis(byte* ptr,int bytes)=>Attempt(()=>{Require();var basis=Engine.Rendering.RenderLighting.ParseJson(Read(ptr,bytes));client!.Scene.SetLightBasis(basis);});
    [UnmanagedCallersOnly(EntryPoint="host_light_lod_mode")] public static int LightLodMode(int lights,int detail)=>Attempt(()=>{Require();if(lights is <0 or >1||detail is <0 or >1)throw new GameException("LIGHT_LOD_MODE");client!.Scene.LocalLights=lights==1;client.Scene.ForceDetail=detail==1;});
}
