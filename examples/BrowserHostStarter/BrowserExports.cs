using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Browser;

namespace Samples.BrowserHost;

public sealed record LabState(long Tick,long PositionRaw,int Shots,int PointerDowns,int Updates,int Presents,
    int EmptyFrames,int MultipleFrames,int ConsumedBatches,bool Paused,bool Faulted,int Pending,
    float[] Eye,float Yaw,float Pitch,long AudioFrames);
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
        [c.Eye.X,c.Eye.Y,c.Eye.Z],c.Yaw,c.Pitch,c.Mixer.Observation().MixedFrames);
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
    [UnmanagedCallersOnly(EntryPoint="host_restore_at")] public static int RestoreAt(byte* ptr,int bytes,double timestamp)=>Attempt(()=>{if(!double.IsFinite(timestamp)||timestamp<0||timestamp>BrowserGameHost.MaximumTimestamp||timestamp!=Math.Truncate(timestamp))throw new GameException("BROWSER_HOST_CLOCK");var h=Require();client!.Restore(Convert.FromBase64String(Read(ptr,bytes)),h,(long)timestamp);});
    [UnmanagedCallersOnly(EntryPoint="host_audio")] public static nint Audio(int frames){nint p=0;Attempt(()=>{Require();if(frames is <1 or >2048)throw new GameException("HOST_AUDIO_BOUNDS");client!.Mixer.Mix(new Span<short>((void*)pcm,frames*2));p=pcm;});return p;}
    [UnmanagedCallersOnly(EntryPoint="host_error")] public static nint Error(){try{return Text(error);}catch{return 0;}}
    [UnmanagedCallersOnly(EntryPoint="host_dispose")] public static int Dispose()=>Attempt(()=>{host?.Dispose();host=null;client=null;NativeMemory.Free((void*)text);text=0;NativeMemory.Free((void*)pcm);pcm=0;});
    private static BrowserGameHost Require()=>host??throw new GameException("HOST_NOT_INITIALIZED");
}
