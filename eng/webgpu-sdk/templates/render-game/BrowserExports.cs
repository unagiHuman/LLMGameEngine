using System.Runtime.InteropServices;
using System.Text;
using Engine.Gameplay;
using Engine.Gameplay.Browser;

namespace BrowserRenderGameTemplate;

/// <summary>
/// Generic render-game C ABI. Proposal memory is independent of state/error text and is kept until
/// the next successful prepare or disposal. JavaScript must copy it before any asynchronous draw.
/// </summary>
public static unsafe class BrowserExports
{
    private static BrowserRenderGame? game;
    private static nint proposal, text, diagnosticsText;
    private static string error = "";
    private static int ownerThread;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private static void Owner()
    {
        if (ownerThread != 0 && Environment.CurrentManagedThreadId != ownerThread)
            throw new GameException("BROWSER_RENDER_OWNER_THREAD");
    }
    private static BrowserRenderGame Required()
    {
        Owner();
        return game ?? throw new GameException("BROWSER_RENDER_NOT_INITIALIZED");
    }
    private static nint AllocateText(string value,int maximumBytes=BrowserRenderGame.MaximumUtf8Bytes)
        =>AllocateBytes(StrictUtf8.GetBytes(value),maximumBytes);
    private static nint AllocateBytes(ReadOnlySpan<byte> bytes,int maximumBytes)
    {
        if (bytes.Length > maximumBytes) throw new GameException("BROWSER_RENDER_TEXT_BOUNDS");
        nint pointer;using(BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.NativePublicationAllocation))
        {pointer=(nint)NativeMemory.Alloc((nuint)(bytes.Length+1));if(pointer!=0)BrowserRenderPreparationDiagnostics.RecordNativeAllocation(bytes.Length+1);}
        if (pointer == 0) throw new OutOfMemoryException();
        try { using var copy=BrowserRenderPreparationDiagnostics.Measure(BrowserRenderPreparationPhase.NativePublicationCopy);bytes.CopyTo(new Span<byte>((void*)pointer, bytes.Length)); *((byte*)pointer + bytes.Length) = 0; }
        catch { NativeMemory.Free((void*)pointer); throw; }
        return pointer;
    }
    private static nint Text(string value)
    {
        nint candidate = AllocateText(value);
        NativeMemory.Free((void*)text);
        text = candidate;
        return text;
    }
    private static int Failed(Exception exception)
    {
        error = exception is GameException gameError ? gameError.Code : "BROWSER_RENDER_MODULE_FAILURE";
        return 0;
    }

    [UnmanagedCallersOnly(EntryPoint = "engine_alloc")]
    public static nint Allocate(int bytes)
    {
        try { return bytes is > 0 and <= BrowserRenderGame.MaximumUtf8Bytes + 1 ? (nint)NativeMemory.Alloc((nuint)bytes) : 0; }
        catch { return 0; }
    }
    [UnmanagedCallersOnly(EntryPoint = "engine_free")]
    public static void Free(nint pointer) => NativeMemory.Free((void*)pointer);

    [UnmanagedCallersOnly(EntryPoint = "engine_render_init")]
    public static int Initialize()
    {
        try
        {
            Owner();
            if (game?.PendingSequence is not null) throw new GameException("BROWSER_RENDER_PENDING");
            var candidate = new BrowserRenderGame(new Game());
            game?.Dispose();
            game = candidate;
            ownerThread = Environment.CurrentManagedThreadId;
            NativeMemory.Free((void*)proposal); proposal = 0;
            NativeMemory.Free((void*)text); text = 0;
            NativeMemory.Free((void*)diagnosticsText); diagnosticsText = 0;
            error = "";
            return 1;
        }
        catch (Exception exception) { return Failed(exception); }
    }

    [UnmanagedCallersOnly(EntryPoint = "engine_render_prepare")]
    public static int Prepare(byte* input, int bytes)
    {
        BrowserRenderGame? host = null;
        int? candidateSequence = null;
        nint candidate=0;
        try
        {
            host = Required();
            if(input==null||bytes is <0 or >BrowserRenderGame.MaximumUtf8Bytes)throw new GameException("BROWSER_RENDER_INPUT_BOUNDS");
            host.PrepareUtf8(new ReadOnlySpan<byte>(input,bytes),utf8=>candidate=AllocateBytes(utf8,BrowserRenderGame.MaximumProposalUtf8Bytes));
            candidateSequence = host.PendingSequence;
            NativeMemory.Free((void*)proposal);
            proposal = candidate;
            candidate=0;
            error = "";
            return 1;
        }
        catch (Exception exception)
        {
            NativeMemory.Free((void*)candidate);
            if (candidateSequence is { } sequence) host!.Discard(sequence);
            return Failed(exception);
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "engine_render_proposal")]
    public static nint Proposal()
    {
        try { return Required().PendingSequence is not null ? proposal : 0; }
        catch (Exception exception) { Failed(exception); return 0; }
    }

    [UnmanagedCallersOnly(EntryPoint = "engine_render_sequence")]
    public static int Sequence()
    {
        try { return Required().PendingSequence ?? 0; }
        catch (Exception exception) { Failed(exception); return 0; }
    }

    [UnmanagedCallersOnly(EntryPoint = "engine_render_commit")]
    public static int Commit(int sequence)
    {
        try { Required().Commit(sequence); error = ""; return 1; }
        catch (Exception exception) { return Failed(exception); }
    }
    [UnmanagedCallersOnly(EntryPoint = "engine_render_discard")]
    public static int Discard(int sequence)
    {
        try { Required().Discard(sequence); error = ""; return 1; }
        catch (Exception exception) { return Failed(exception); }
    }
    [UnmanagedCallersOnly(EntryPoint = "engine_render_state")]
    public static nint State()
    {
        try { return Text(Required().AcceptedState); }
        catch (Exception exception) { Failed(exception); return 0; }
    }
    [UnmanagedCallersOnly(EntryPoint = "engine_render_error")]
    public static nint Error()
    {
        try { Owner(); return Text(error); }
        catch { return 0; }
    }
    // Tool exports have independent text and failure handling. They never overwrite the game's error/proposal.
    [UnmanagedCallersOnly(EntryPoint = "engine_render_diagnostics_enable")]
    public static int DiagnosticsEnable(int enabled)
    {
        try{if(enabled is not (0 or 1))return 0;Required().SetPreparationDiagnostics(enabled==1);return 1;}catch{return 0;}
    }
    [UnmanagedCallersOnly(EntryPoint = "engine_render_diagnostics")]
    public static nint Diagnostics()
    {
        try
        {
            var json=Required().PreparationDiagnosticsJson;if(json is null)return 0;
            nint candidate=AllocateText(json,BrowserRenderPreparationDiagnostics.MaximumJsonUtf8Bytes);
            NativeMemory.Free((void*)diagnosticsText);diagnosticsText=candidate;return candidate;
        }
        catch{return 0;}
    }
    [UnmanagedCallersOnly(EntryPoint = "engine_render_dispose")]
    public static int Dispose()
    {
        try
        {
            Owner();
            game?.Dispose();
            game = null;
            NativeMemory.Free((void*)proposal); proposal = 0;
            NativeMemory.Free((void*)text); text = 0;
            NativeMemory.Free((void*)diagnosticsText); diagnosticsText = 0;
            error = "";
            return 1;
        }
        catch (Exception exception) { return Failed(exception); }
    }
}
