using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;
using Engine.Gameplay;
using Engine.Gameplay.Browser;

namespace Samples.BrowserSurface;

public static class Verification
{
    // This executes the actual compiled C# host on all three runtimes, including WASM.
    public static string Run()
    {
        var checks=new List<string>();var states=new JsonArray();
        void Check(bool value,string label){if(!value)throw new Exception("VERIFY: "+label);checks.Add(label);}
        BrowserHostControl Key(string code,int v)=>new(InputSource.Keyboard,code,v);
        BrowserHostPacket Packet(long t,BrowserHostControl[]? c=null,BrowserHostPointer[]? p=null,bool active=true,bool paused=false,int w=1280,int h=720)
            =>new(t,w,h,active,paused,c??[],p??[]);
        using var client=new HostLab();using var host=new BrowserGameHost(client,HostLab.Bindings);
        void Advance(BrowserHostPacket p){host.Advance(p);states.Add(JsonNode.Parse(JsonSerializer.Serialize(BrowserExports.State(client,host),LabJson.Default.LabState)));}
        void Reject(Action action,string label){var saved=client.Save();long frame=host.Host.Frame?.Frame??0;bool rejected=false;try{action();}catch{rejected=true;}Check(rejected&&saved.SequenceEqual(client.Save())&&frame==(host.Host.Frame?.Frame??0),label);}
        Advance(Packet(0));Advance(Packet(1000,[Key("Space",1)]));Advance(Packet(2000,[Key("Space",0)]));
        Check(client.Shots==0&&host.Host.PendingInputFrames==3,"zero-step retains ordered input");
        Advance(Packet(50000,[Key("KeyD",1)],[new(1,InputSource.Mouse,0,PointerEventKind.Down,50,20,PointerButton.Primary)]));
        Check(client.Tick==3&&client.Shots==1&&client.PointerDowns==1,"catchup consumes press and pointer once");
        Check(client.ConsumedBatches==4,"all pending snapshots consumed once");
        Check(client.PositionRaw==3*(4_294_967_296L/64),"held action reaches every catchup step");
        Reject(()=>Advance(Packet(50001,[Key("Space",1),Key("KeyD",2)])),"invalid tail rejects entire batch");
        Reject(()=>Advance(Packet(49999)),"backward clock holds state");
        Reject(()=>Advance(Packet(50001,p:[new(1,InputSource.Mouse,0,PointerEventKind.Move,0,0,PointerButton.Primary)])),"repeated pointer sequence holds state");
        Reject(()=>Advance(Packet(50001,w:0)),"partial zero surface holds state");
        Reject(()=>Advance(Packet(BrowserGameHost.MaximumTimestamp+1)),"unsafe JS integer rejected");
        Reject(()=>BrowserGameHost.ReadPacket("{\"timestamp\":0,\"unknown\":1}"),"strict required JSON fields");
        Advance(Packet(100000));Check(client.Shots==1,"rejected press did not leak");
        long tick=client.Tick;Advance(Packet(200000,active:false));Advance(Packet(900000,active:false));
        Check(client.Tick==tick&&host.Host.Frame!.Paused,"focus loss stops fixed update");
        Advance(Packet(1000000));Advance(Packet(1015625));Check(client.Tick==tick+1,"focus resume rebases time");
        Check(client.PositionRaw==6*(4_294_967_296L/64),"focus cancellation clears held key");
        tick=client.Tick;Advance(Packet(1100000,paused:true));Advance(Packet(2100000,paused:true));
        Check(client.Tick==tick,"pause discards wall debt");
        Advance(Packet(2200000));Advance(Packet(2215625));Check(client.Tick==tick+1,"pause resume performs one next tick");
        tick=client.Tick;int presents=client.Presents;Advance(Packet(2300000,w:0,h:0));
        Check(client.Tick==tick&&client.Presents==presents,"zero surface skips present and update");
        Advance(Packet(3300000));Advance(Packet(4300000));Check(client.Tick==tick+8,"bounded catchup after surface return");
        Check(host.Host.Frame!.DiscardedElapsedSeconds>0,"bounded debt reported");
        byte[] save=client.Save();Advance(Packet(4400000,[Key("Space",1)]));Check(client.Shots==2,"second shot before restore");
        byte[] bad=save.ToArray();bad[16]^=1;Reject(()=>client.Restore(bad,host,4400000),"bad save holds state");
        client.Restore(save,host,4500000);Check(save.SequenceEqual(client.Save())&&host.Host.Tick==client.Tick,"checkpoint restores client and host tick");
        Advance(Packet(4515625));Check(client.Shots==1,"restored host clears edges");
        client.FailNextUpdate=true;bool failed=false;try{host.Advance(Packet(4531250));}catch{failed=true;}
        Check(failed&&host.Host.Faulted,"callback failure faults host");
        Reject(()=>host.Advance(Packet(4546875)),"faulted host rejects continuation");
        client.Restore(save,host,4600000);Advance(Packet(4615625));Check(!host.Host.Faulted,"explicit restore resets fault");
        // Test PCM of a fresh accepted input, excluding the wall/device clock.
        Advance(Packet(4631250,[Key("Space",1)]));short[] pcm=new short[4096];client.Mixer.Mix(pcm);
        Check(pcm.Any(x=>x!=0),"shared mixer produces nonzero stereo PCM");
        byte[] pcmBytes=new byte[pcm.Length*2];for(int i=0;i<pcm.Length;i++)System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(pcmBytes.AsSpan(i*2),pcm[i]);
        var final=Convert.ToBase64String(client.Save());
        using(var c=new HostLab())using(var h=new BrowserGameHost(c,HostLab.Bindings)){
            h.Advance(Packet(0));for(int i=1;i<64;i++)h.Advance(Packet(i));
            bool overflow=false;try{h.Advance(Packet(64));}catch(GameException e){overflow=e.Code=="BROWSER_HOST_PENDING";}
            Check(overflow&&h.Host.PendingInputFrames==64,"pending input overflow preserves accepted queue");
            h.Advance(Packet(100000,active:false));Check(h.Host.PendingInputFrames==0,"inactive frame clears full queue");
        }
        host.Dispose();Check(client.Disposed&&client.Mixer.Observation().Voices==0,"dispose owns client and stops voices");
        bool disposed=false;try{host.Advance(Packet(5000000));}catch(ObjectDisposedException){disposed=true;}Check(disposed,"disposed host rejects updates");
        return new JsonObject{["status"]="passed",["checks"]=new JsonArray(checks.Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray()),
            ["trace"]=states,["checkpoint"]=Convert.ToBase64String(save),["final"]=final,["pcm"]=Convert.ToBase64String(pcmBytes)}.ToJsonString();
    }
    [UnmanagedCallersOnly(EntryPoint="host_verify")]
    public static unsafe nint Export()
    {
        // Dedicated self-test return buffer, released by host_free; no live game global is touched.
        try{byte[] bytes=System.Text.Encoding.UTF8.GetBytes(Run());byte* p=(byte*)NativeMemory.Alloc((nuint)bytes.Length+1);if(p==null)return 0;bytes.CopyTo(new Span<byte>(p,bytes.Length));p[bytes.Length]=0;return(nint)p;}catch{return 0;}
    }
}
