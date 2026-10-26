using System.Runtime.InteropServices;
using System.Text;
using Samples.GravityGate;

namespace Engine.Gameplay.Browser;

/// <summary>Bounded owner-thread C ABI. Returned pointers belong to the host until the next call.</summary>
public static unsafe class BrowserExports
{
    private static BrowserGame? game;
    private static nint frame, text;
    private static string error = "";
    private static string Read(byte* ptr, int bytes)
    {
        if (ptr == null || bytes is < 0 or > 1_048_576) throw new GameException("BROWSER_STRING_BOUNDS");
        return new UTF8Encoding(false, true).GetString(new ReadOnlySpan<byte>(ptr, bytes));
    }
    private static int Attempt(Action operation)
    {
        try { operation(); error = ""; return 1; }
        catch (Exception e) { error = e is GameException g ? g.Code : e.ToString(); return 0; }
    }
    private static nint Text(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        if(bytes.Length>1_048_576)throw new GameException("BROWSER_STRING_BOUNDS");
        nint candidate=(nint)NativeMemory.Alloc((nuint)checked(bytes.Length+1));
        if(candidate==0)throw new OutOfMemoryException();
        try { bytes.CopyTo(new Span<byte>((void*)candidate,bytes.Length)); *((byte*)candidate+bytes.Length)=0; }
        catch { NativeMemory.Free((void*)candidate); throw; }
        NativeMemory.Free((void*)text); text=candidate; return text;
    }
    [UnmanagedCallersOnly(EntryPoint="engine_alloc")] public static nint Allocate(int bytes) { try { return bytes is > 0 and <= 1_048_577 ? (nint)NativeMemory.Alloc((nuint)bytes) : 0; } catch { return 0; } }
    [UnmanagedCallersOnly(EntryPoint="engine_free")] public static void Free(nint ptr) => NativeMemory.Free((void*)ptr);
    [UnmanagedCallersOnly(EntryPoint="engine_init")]
    public static int Initialize(byte* prefab, int bytes, byte* hash, int hashBytes)
        => Attempt(() => {
            var candidate = new BrowserGame(Read(prefab,bytes),Read(hash,hashBytes),new GravityGateModule(),GravityGateModule.SceneId);
            nint candidateFrame = frame;
            try { if(candidateFrame==0) candidateFrame=(nint)NativeMemory.Alloc((nuint)((4+BrowserGame.MaximumInstances*BrowserGame.InstanceFloats)*sizeof(float))); if(candidateFrame==0)throw new OutOfMemoryException(); game?.Dispose(); }
            catch { candidate.Dispose(); if(candidateFrame!=frame)NativeMemory.Free((void*)candidateFrame); throw; }
            game=candidate; frame=candidateFrame;
        });
    [UnmanagedCallersOnly(EntryPoint="engine_tick")] public static int Tick(int drive, int gate) => Attempt(() => (game ?? throw new GameException("BROWSER_NOT_INITIALIZED")).Tick(drive, gate!=0));
    [UnmanagedCallersOnly(EntryPoint="engine_update")]
    public static int Update(double timestampMilliseconds, int drive, int gate, int suspended)
        => Attempt(() => (game ?? throw new GameException("BROWSER_NOT_INITIALIZED")).AdvanceFrame(timestampMilliseconds, drive, gate!=0, suspended!=0));
    [UnmanagedCallersOnly(EntryPoint="engine_action")] public static int Action(byte* action,int bytes,int value) => Attempt(() => { var result=(game ?? throw new GameException("BROWSER_NOT_INITIALIZED")).Action(Read(action,bytes),value); if(!result.Applied) throw new GameException(result.Code??"BROWSER_ACTION"); });
    [UnmanagedCallersOnly(EntryPoint="engine_frame")]
    public static nint Frame()
    {
        if(game is null) return 0;
        game.Frame.CopyTo(new Span<float>((void*)frame,game.Frame.Length)); return frame;
    }
    [UnmanagedCallersOnly(EntryPoint="engine_save")] public static nint Save() { nint result=0; Attempt(()=>result=Text((game??throw new GameException("BROWSER_NOT_INITIALIZED")).Save())); return result; }
    [UnmanagedCallersOnly(EntryPoint="engine_state")] public static nint State() { nint result=0; Attempt(()=>result=Text((game??throw new GameException("BROWSER_NOT_INITIALIZED")).CanonicalState())); return result; }
    [UnmanagedCallersOnly(EntryPoint="engine_restore")] public static int Restore(byte* value,int bytes) => Attempt(()=> { var result=(game??throw new GameException("BROWSER_NOT_INITIALIZED")).Restore(Read(value,bytes)); if(!result.Applied) throw new GameException(result.Code??"SAVE_INVALID"); });
    [UnmanagedCallersOnly(EntryPoint="engine_error")] public static nint Error() { try { return Text(error); } catch { return 0; } }
    [UnmanagedCallersOnly(EntryPoint="engine_dispose")] public static int Dispose() => Attempt(()=> { game?.Dispose(); game=null; NativeMemory.Free((void*)frame); frame=0; NativeMemory.Free((void*)text); text=0; });
}
