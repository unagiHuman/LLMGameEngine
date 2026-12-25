using System.Runtime.InteropServices;

namespace Engine.Platform.Windows;

/// <summary>Text for the field that has the focus. Kind: "text" (typed), "start", "update" (the text being composed, the caret in
/// it and the part being converted), "commit" (the composed text is final) or "end".</summary>
public readonly record struct WindowTextEvent(string Kind, string Text = "", int Caret = 0, int TargetStart = 0, int TargetEnd = 0);

// Typed text, the input method (imm32) and the clipboard for text fields that the game draws itself. The input method is off
// until RequestTextInput asks for it, as in a browser without a focused field, so that keys reach the game with it switched on.
// The text being composed is drawn by the game; the candidate list is the input method's own window at the given place.
public sealed unsafe partial class GameWindow
{
    private sealed record TextPlace(string Kind, int X, int Y, int Height);
    private TextPlace? textRequest, textPlace; // the latest request (any thread), and what the owner applied
    private int cancelComposition;
    private char highSurrogate;
    private string? clipboardPending, clipboardOwn;
    /// <summary>Owner thread: typed and composed text.</summary>
    public event Action<WindowTextEvent>? TextInput;
    /// <summary>The clipboard is this window's own string, not the system's (captures and input replays).</summary>
    public bool OwnClipboard { get; set; }

    /// <summary>Any thread; applied at the next event pump. kind: "text" (a field with the focus: the input method is on, its candidate
    /// list at the caret x, y with this height in client pixels), "plain" (a password: off), "off", or "cancel" (ends the open composition).</summary>
    public void RequestTextInput(string kind, int x = 0, int y = 0, int height = 0)
    {
        if (kind == "cancel") Volatile.Write(ref cancelComposition, 1); else Volatile.Write(ref textRequest, new(kind, x, y, height));
    }

    private void TakeTextRequest()
    {
        if (Interlocked.Exchange(ref clipboardPending, null) is { } copied) StoreClipboard(copied);
        bool cancel = Interlocked.Exchange(ref cancelComposition, 0) != 0;
        var next = Interlocked.Exchange(ref textRequest, null);
        if (window == 0 || replayInput || !OperatingSystem.IsWindows()) return;
        if (cancel) WithContext(static (context, self) => { _ = ImeNative.Notify(context, 0x15, 4, 0); }); // NI_COMPOSITIONSTR, CPS_CANCEL
        if (next is null) return;
        bool on = next.Kind == "text", was = textPlace is null || textPlace.Kind == "text"; textPlace = next;
        if (on != was) _ = ImeNative.Associate(window, 0, on ? 0x10u : 0); // IACE_DEFAULT: the window's own context again
        if (on) PlaceIme();
    }

    private void WithContext(Action<nint, GameWindow> use)
    {
        nint context = ImeNative.Context(window); if (context == 0) return;
        try { use(context, this); } finally { _ = ImeNative.Release(window, context); }
    }

    private void PlaceIme() => WithContext(static (context, self) =>
    {
        if (self.textPlace is not { } p) return;
        var line = new WindowNative.Rect { Left = p.X, Top = p.Y, Right = p.X + 1, Bottom = p.Y + p.Height };
        var composition = new ImeNative.CompositionForm { Style = 2, Point = new() { X = p.X, Y = p.Y }, Area = line }; // CFS_POINT
        var candidates = new ImeNative.CandidateForm { Style = 0x80, Point = new() { X = p.X, Y = p.Y + p.Height }, Area = line }; // CFS_EXCLUDE
        _ = ImeNative.PlaceComposition(context, &composition); _ = ImeNative.PlaceCandidates(context, &candidates);
    });

    /// <summary>The messages whose answer is not 0.</summary>
    private bool TextAnswer(uint message, nuint key, nint parameter, out nint result)
    {
        result = 0;
        if (textPlace is not { Kind: "text" } place || replayInput) return false;
        if (message == 0x281) // WM_IME_SETCONTEXT: without the system's composition window (ISC_SHOWUICOMPOSITIONWINDOW)
        { result = WindowNative.Default(window, message, key, unchecked((nint)((long)parameter & ~0x80000000L))); return true; }
        if (message == 0x288 && key == 6 && parameter != 0) // WM_IME_REQUEST, IMR_QUERYCHARPOSITION
        {
            var at = (ImeNative.CharPosition*)parameter; var point = new WindowNative.Point { X = place.X, Y = place.Y };
            LockNative.ClientToScreen(window, ref point); WindowNative.ClientRect(window, out var area);
            var corner = new WindowNative.Point(); LockNative.ClientToScreen(window, ref corner);
            at->Point = point; at->LineHeight = (uint)place.Height;
            at->Document = new() { Left = corner.X, Top = corner.Y, Right = corner.X + area.Right, Bottom = corner.Y + area.Bottom };
            result = 1; return true;
        }
        return false;
    }

    private bool TextMessage(uint message, nuint key, nint parameter)
    {
        if (TextInput is not { } listener) return false;
        switch (message)
        {
            case 0x102: // WM_CHAR: UTF-16 units, one per message
                char c = (char)key;
                if (char.IsHighSurrogate(c)) { highSurrogate = c; return true; }
                string text = char.IsLowSurrogate(c) && highSurrogate != 0 ? new string([highSurrogate, c]) : c.ToString();
                highSurrogate = '\0';
                if (focused && !char.IsControl(c) && !char.IsSurrogate(text[^1]) | text.Length == 2) listener(new("text", text));
                return true;
            case 0x10d: PlaceIme(); listener(new("start")); return true;
            case 0x10e: listener(new("end")); return true;
            case 0x10f: Composition(listener, (uint)(nuint)parameter); return true;
            case 0x282 when key is 3 or 5: PlaceIme(); return false; // the candidate list opens or changes
            default: return false;
        }
    }

    private void Composition(Action<WindowTextEvent> listener, uint what)
    {
        nint context = ImeNative.Context(window); if (context == 0) return;
        try
        {
            if ((what & 0x800) != 0 && ImeText(context, 0x800) is { Length: > 0 } result) listener(new("commit", result));
            if ((what & 8) != 0 || what == 0)
            {
                string text = what == 0 ? "" : ImeText(context, 8);
                int caret = (what & 0x80) != 0 ? Math.Clamp(ImeNative.CompositionString(context, 0x80, null, 0) & 0xffff, 0, text.Length) : text.Length;
                // The part being converted: ATTR_TARGET_CONVERTED 1 and ATTR_TARGET_NOTCONVERTED 3.
                int from = 0, to = 0, size = ImeNative.CompositionString(context, 0x10, null, 0);
                if (size > 0)
                {
                    var attributes = new byte[size]; fixed (byte* p = attributes) size = ImeNative.CompositionString(context, 0x10, p, (uint)size);
                    int n = Math.Clamp(size, 0, text.Length); while (from < n && attributes[from] is not (1 or 3)) from++;
                    to = from; while (to < n && attributes[to] is 1 or 3) to++; if (from == to) from = to = 0;
                }
                listener(new("update", text, caret, from, to));
            }
        }
        finally { _ = ImeNative.Release(window, context); }
    }

    private static string ImeText(nint context, uint index)
    {
        int bytes = ImeNative.CompositionString(context, index, null, 0); if (bytes <= 0) return "";
        var text = new char[bytes / 2]; fixed (char* p = text) bytes = ImeNative.CompositionString(context, index, (byte*)p, (uint)bytes);
        return bytes <= 0 ? "" : new string(text, 0, Math.Min(text.Length, bytes / 2));
    }

    /// <summary>Owner thread, Windows: the system's message box over this window, which waits for the answer (window.alert, window.confirm). True: OK.</summary>
    public bool ShowMessage(string text, string title, bool question)
    {
        Own(); if (window == 0 || replayInput || !OperatingSystem.IsWindows()) return false;
        return ImeNative.MessageBox(window, text, title, question ? 0x21u : 0x30u) == 1; // MB_OKCANCEL | MB_ICONQUESTION, MB_ICONWARNING; IDOK
    }

    // ---- the clipboard: text only ----
    /// <summary>Any thread. A write takes effect at the next event pump (the window owns what it copied); a read sees it at once.</summary>
    public void WriteClipboard(string text) { if (OwnClipboard || replayInput) clipboardOwn = text; else Volatile.Write(ref clipboardPending, text); }
    public string ReadClipboard()
    {
        if (OwnClipboard || replayInput) return clipboardOwn ?? "";
        if (Volatile.Read(ref clipboardPending) is { } pending) return pending;
        if (!OperatingSystem.IsWindows() || !OpenClipboard(0)) return "";
        try
        {
            nint data = ClipboardNative.Get(13); if (data == 0) return ""; // CF_UNICODETEXT
            char* p = (char*)ClipboardNative.Lock(data); if (p == null) return "";
            try { int n = 0, most = (int)Math.Min(ClipboardNative.Size(data) / 2, 1 << 24); while (n < most && p[n] != 0) n++; return new string(p, 0, n); }
            finally { _ = ClipboardNative.Unlock(data); }
        }
        finally { _ = ClipboardNative.Close(); }
    }
    private void StoreClipboard(string text)
    {
        if (window == 0 || !OperatingSystem.IsWindows() || !OpenClipboard(window)) return;
        try
        {
            _ = ClipboardNative.Empty();
            nint data = ClipboardNative.Allocate(2, (nuint)(text.Length + 1) * 2); if (data == 0) return; // GMEM_MOVEABLE
            char* p = (char*)ClipboardNative.Lock(data); if (p == null) { _ = ClipboardNative.Free(data); return; }
            text.CopyTo(new Span<char>(p, text.Length)); p[text.Length] = '\0'; _ = ClipboardNative.Unlock(data);
            if (ClipboardNative.Set(13, data) == 0) _ = ClipboardNative.Free(data); // else it is the system's now
        }
        finally { _ = ClipboardNative.Close(); }
    }
    // Another program may hold it for a moment.
    private static bool OpenClipboard(nint owner)
    { for (int i = 0; i < 5; i++) { if (ClipboardNative.Open(owner) != 0) return true; Thread.Sleep(5); } return false; }

    /// <summary>Input replay: typed or composed text, as <see cref="TextInput"/> reports it.</summary>
    public void ReplayText(WindowTextEvent e) { Own(); if (replayInput && focused) TextInput?.Invoke(e); }
}

internal static unsafe partial class ImeNative
{
    [StructLayout(LayoutKind.Sequential)] internal struct CompositionForm { internal uint Style; internal WindowNative.Point Point; internal WindowNative.Rect Area; }
    [StructLayout(LayoutKind.Sequential)] internal struct CandidateForm { internal uint Index, Style; internal WindowNative.Point Point; internal WindowNative.Rect Area; }
    [StructLayout(LayoutKind.Sequential)] internal struct CharPosition { internal uint Size, Character; internal WindowNative.Point Point; internal uint LineHeight; internal WindowNative.Rect Document; }
    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)] internal static partial int MessageBox(nint owner, string text, string title, uint kind);
    [LibraryImport("imm32.dll", EntryPoint = "ImmGetContext")] internal static partial nint Context(nint window);
    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")] internal static partial uint VirtualKey(uint scan, uint how);
    [LibraryImport("imm32.dll", EntryPoint = "ImmReleaseContext")] internal static partial int Release(nint window, nint context);
    [LibraryImport("imm32.dll", EntryPoint = "ImmAssociateContextEx")] internal static partial int Associate(nint window, nint context, uint flags);
    [LibraryImport("imm32.dll", EntryPoint = "ImmGetCompositionStringW")] internal static partial int CompositionString(nint context, uint index, byte* buffer, uint bytes);
    [LibraryImport("imm32.dll", EntryPoint = "ImmNotifyIME")] internal static partial int Notify(nint context, uint action, uint index, uint value);
    [LibraryImport("imm32.dll", EntryPoint = "ImmSetCompositionWindow")] internal static partial int PlaceComposition(nint context, CompositionForm* form);
    [LibraryImport("imm32.dll", EntryPoint = "ImmSetCandidateWindow")] internal static partial int PlaceCandidates(nint context, CandidateForm* form);
}

internal static partial class ClipboardNative
{
    [LibraryImport("user32.dll", EntryPoint = "OpenClipboard")] internal static partial int Open(nint owner);
    [LibraryImport("user32.dll", EntryPoint = "CloseClipboard")] internal static partial int Close();
    [LibraryImport("user32.dll", EntryPoint = "EmptyClipboard")] internal static partial int Empty();
    [LibraryImport("user32.dll", EntryPoint = "GetClipboardData")] internal static partial nint Get(uint format);
    [LibraryImport("user32.dll", EntryPoint = "SetClipboardData")] internal static partial nint Set(uint format, nint data);
    [LibraryImport("kernel32.dll", EntryPoint = "GlobalAlloc")] internal static partial nint Allocate(uint flags, nuint bytes);
    [LibraryImport("kernel32.dll", EntryPoint = "GlobalFree")] internal static partial nint Free(nint data);
    [LibraryImport("kernel32.dll", EntryPoint = "GlobalLock")] internal static partial nint Lock(nint data);
    [LibraryImport("kernel32.dll", EntryPoint = "GlobalUnlock")] internal static partial int Unlock(nint data);
    [LibraryImport("kernel32.dll", EntryPoint = "GlobalSize")] internal static partial nuint Size(nint data);
}
