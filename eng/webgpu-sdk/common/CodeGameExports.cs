using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering.Browser;

public static unsafe partial class BrowserExports
{
    private static partial CodeGameSession Create(string gameId,string sourceHash);
    private static Engine.Rendering.CodeGameSession? game;
    private static nint text;
    private static string error = "";
    private static int Attempt(Action operation) { try { operation();error="";return 1; }catch(Exception e){error=e.ToString();return 0;} }
    private static nint Query(Func<string> query) { try { return Text(query()); } catch(Exception e) { error=e.ToString();return 0; } }
    private static string Read(byte* p,int n) => p!=null&&n is >=0 and <=1048576?new UTF8Encoding(false,true).GetString(new ReadOnlySpan<byte>(p,n)):throw new ArgumentException("TRAIL_TEXT_BOUNDS");
    private static nint Text(string value)
    {
        byte[] data=Encoding.UTF8.GetBytes(value);if(data.Length>1048576)throw new ArgumentException("TRAIL_TEXT_BOUNDS");
        nint next=(nint)NativeMemory.Alloc((nuint)data.Length+1);if(next==0)throw new OutOfMemoryException();
        data.CopyTo(new Span<byte>((void*)next,data.Length));((byte*)next)[data.Length]=0;NativeMemory.Free((void*)text);return text=next;
    }
    [UnmanagedCallersOnly(EntryPoint="trail_alloc")]public static nint Allocate(int n)=>n is >0 and <=1048577?(nint)NativeMemory.Alloc((nuint)n):0;
    [UnmanagedCallersOnly(EntryPoint="trail_free")]public static void Free(nint p)=>NativeMemory.Free((void*)p);
    [UnmanagedCallersOnly(EntryPoint="trail_init")]public static int Initialize(byte* p,int n)=>Attempt(()=>
    {
        string value=Read(p,n);
        using var identity=value.StartsWith('{')?JsonDocument.Parse(value):null;
        game=Create(identity?.RootElement.GetProperty("gameId").GetString()??"lantern-trail",identity?.RootElement.GetProperty("sourceHash").GetString()??value);
    });
    [UnmanagedCallersOnly(EntryPoint="trail_tick")]public static int Tick(int x,int z,int dash)=>Attempt(()=>(game??throw new InvalidOperationException("TRAIL_NOT_READY")).Tick(x,z,dash!=0));
    [UnmanagedCallersOnly(EntryPoint="trail_controls")]public static int Controls(int right,int up,int dash)=>Attempt(()=>(game??throw new InvalidOperationException("TRAIL_NOT_READY")).Controls(right,up,dash!=0));
    [UnmanagedCallersOnly(EntryPoint="trail_aim")]public static nint Aim(int x,int y)=>Query(()=>
    {
        var target=(game??throw new InvalidOperationException("TRAIL_NOT_READY")).Aim(new(x,y));
        return PointJson(target);
    });
    [UnmanagedCallersOnly(EntryPoint="trail_pointer_tick")]public static int PointerTick(byte* p,int n)=>Attempt(()=>
    {
        using var doc=JsonDocument.Parse(Read(p,n));var root=doc.RootElement;
        static QuantizedAim Point(JsonElement v)
        {
            var result=new QuantizedAim(v.GetProperty("x").GetInt32(),v.GetProperty("y").GetInt32(),v.GetProperty("z").GetInt32());
            if(v.TryGetProperty("origin",out var o)&&o.ValueKind!=JsonValueKind.Null)result=result with{Origin=new(o.GetProperty("x").GetInt32(),o.GetProperty("y").GetInt32(),o.GetProperty("z").GetInt32())};
            return result;
        }
        var aim=Point(root.GetProperty("aim"));PrimaryAction? action=null;
        if(root.TryGetProperty("primary",out var primary)&&primary.ValueKind!=JsonValueKind.Null)action=new(primary.GetProperty("sequence").GetInt64(),Point(primary.GetProperty("aim")));
        (game??throw new InvalidOperationException("TRAIL_NOT_READY")).PointerTick(aim,action);
    });
    private static string PointJson(QuantizedAim point)
    {
        string origin=point.Origin is {} o?$",\"origin\":{{\"x\":{o.X},\"y\":{o.Y},\"z\":{o.Z}}}":"";
        return $"{{\"x\":{point.X},\"y\":{point.Y},\"z\":{point.Z}{origin}}}";
    }
    [UnmanagedCallersOnly(EntryPoint="trail_command")]public static int Command(byte* p,int n)=>Attempt(()=>
    {
        using var doc=JsonDocument.Parse(Read(p,n));var r=doc.RootElement;
        (game??throw new InvalidOperationException("TRAIL_NOT_READY")).Command(r.GetProperty("action").GetString()??"",r.TryGetProperty("payload",out var value)?value.GetRawText():"{}");
    });
    [UnmanagedCallersOnly(EntryPoint="trail_look")]public static int Look(int night)=>Attempt(()=>(game??throw new InvalidOperationException("TRAIL_NOT_READY")).SetLook(night));
    [UnmanagedCallersOnly(EntryPoint="trail_camera")]public static int Camera(int close)=>Attempt(()=>(game??throw new InvalidOperationException("TRAIL_NOT_READY")).CloseCamera=close!=0);
    [UnmanagedCallersOnly(EntryPoint="trail_state")]public static nint State()=>Query(()=>(game??throw new InvalidOperationException("TRAIL_NOT_READY")).State());
    [UnmanagedCallersOnly(EntryPoint="trail_frame")]public static nint Frame()=>Query(()=>(game??throw new InvalidOperationException("TRAIL_NOT_READY")).Frame());
    [UnmanagedCallersOnly(EntryPoint="trail_save")]public static nint Save()=>Query(()=>(game??throw new InvalidOperationException("TRAIL_NOT_READY")).Save());
    [UnmanagedCallersOnly(EntryPoint="trail_restore")]public static int Restore(byte* p,int n)=>Attempt(()=>(game??throw new InvalidOperationException("TRAIL_NOT_READY")).Restore(Read(p,n)));
    [UnmanagedCallersOnly(EntryPoint="trail_error")]public static nint Error()=>Text(error);
    [UnmanagedCallersOnly(EntryPoint="trail_dispose")]public static int Dispose()=>Attempt(()=>{game=null;NativeMemory.Free((void*)text);text=0;});
}
