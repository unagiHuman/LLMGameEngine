using System.Diagnostics;
using System.Globalization;
using System.Text;
using Engine.Gameplay;
using Engine.Rendering.WebGL2;
using Microsoft.JavaScript.NodeApi;
using Microsoft.JavaScript.NodeApi.Runtime;

namespace Engine.Js;

/// <summary>Hands one command frame to the engine. wait: return only after the engine has completed it (readPixels).</summary>
public delegate void WebGl2FrameSubmitter(WebGl2CommandFrame frame, bool wait);

/// <summary>Game-thread JS host for a WebGL2 page script (for example three.js) on the engine WebGL2 backend.
/// The script's gl writes words into a shared ring split into one part per GPU frame slot. Each JS frame becomes one
/// <see cref="WebGl2CommandFrame"/>; the engine render thread records it while the script writes the next part.
/// Data over 256 KiB is copied here, at the gl call, into that part's upload arena. Create, call and dispose on one thread.</summary>
public sealed class JsWebGl2Host : IDisposable
{
    private readonly WebGl2Backend backend;
    private readonly WebGl2FrameSubmitter submit;
    private readonly int parts, partWords;
    // Behind the parts: what the page writes between two frames. The last frame's part may be full, and its words may still be read.
    private const int SpareWords = 256 * 1024 / 4 + 32 * 1024;
    private readonly JsUploadMemory<int> ring;
    private readonly JsUploadArena[] arenas;
    private readonly JsPageRuntime runtime;
    private readonly JsPageScopes scopes;
    /// <summary>Extra node / V8 command-line options for the process's one libnode platform (diagnostics, e.g. "--trace-opt",
    /// "--trace-deopt"). Read when the first host is created; later changes are ignored.</summary>
    public static string[] NodeArgs { get; set; } = [];
    /// <summary>The page's script file made by Engine.Js bundle.mjs. When set, pages run on the system's JavaScriptCore (macOS,
    /// iOS) from this file instead of on libnode from the module files. Null (the default): libnode.</summary>
    public static string Bundle { get; set; }
    /// <summary>The folder of the app's files (js/engine and the page) for a page on JavaScriptCore. Default: the executable's folder.</summary>
    public static string AppRoot { get; set; } = AppContext.BaseDirectory;
    private readonly int owner = Environment.CurrentManagedThreadId;
    // J25: words copied out of a full ring part (overflow) go to pooled buffers. A frame's buffers return to the pool when
    // its ring part is used again (NextPart): the frame that last used a part is recorded by then, as the ring part itself.
    private List<ReadOnlyMemory<int>> overflow = [];
    private List<JsUploadMemory<int>> overflowBuffers = [];
    private readonly List<JsUploadMemory<int>>[] partBuffers;
    private readonly List<ReadOnlyMemory<int>>[] partSegments;
    // Each with the turn it came back in: one that no frame has needed for FreeTurns is dropped (a load needs far more than play).
    private readonly List<(JsUploadMemory<int> Buffer, long Turn)> freeBuffers = [];
    private const int FreeTurns = 120;
    private long turn;
    private readonly Stack<List<ReadOnlyMemory<int>>> freeSegmentLists = new();
    private readonly Stack<List<JsUploadMemory<int>>> freeBufferLists = new();
    private int part = -1;
    // Large data written between frames, for the next frame's arena (offsets from its start).
    private JsUploadArena pending = new();
    // Large data that does not fit an arena of ArenaMax bytes gets memory of its own (offset -1 - index): a load may upload
    // hundreds of MiB in one frame. What the next frame of the same part does not need is freed.
    private const int ArenaMax = 16 << 20;
    private readonly List<JsUploadMemory<byte>>[] apart;
    private readonly List<JsUploadMemory<byte>>[] apartFree;
    private List<JsUploadMemory<byte>> pendingApart = [];
    private long sequence;
    private PointerButtons buttons;
    private static int packSerial; // of the process: a reloaded page's must not meet the previous page's
    private bool inFrame, firstFrameKeepsPart, resetPending;
    // The frame as the script ended it. JavaScriptCore runs the promise jobs that wait before CallMethod returns: what they
    // write comes after this frame, like everything else between two frames.
    private WebGl2CommandFrame ended;

    /// <summary>Game-thread C# time spent inside gl callbacks (big-data copies, ring overflow, GLSL link), Stopwatch ticks.</summary>
    public long CallbackTicks { get; private set; }
    /// <summary>Bytes copied by C# into upload arenas at gl calls.</summary>
    public long CopiedBytes { get; private set; }
    /// <summary>The pixels of the last readPixels (GL row order: bottom row first).</summary>
    public byte[] LastReadback { get; private set; } = [];
    public int RingParts => parts;

    public JsWebGl2Host(WebGl2Backend backend, WebGl2FrameSubmitter submit, string libnodePath, int ringParts = 2, int partBytes = 8 << 20, bool replacesPage = false)
    {
        // A page that replaces an earlier one (a reload): it links into its own program map
        // (WebGl2Backend.BeginContext) and its first frame resets the backend's GL context.
        resetPending = replacesPage;
        ArgumentNullException.ThrowIfNull(backend); ArgumentNullException.ThrowIfNull(submit);
        if (ringParts < 1) throw new ArgumentOutOfRangeException(nameof(ringParts));
        this.backend = backend; this.submit = submit;
        parts = ringParts; partWords = partBytes / 4;
        ring = new(parts * partWords + SpareWords, zeroed: true); // the parts of it that no frame reaches cost nothing
        arenas = new JsUploadArena[parts];
        partBuffers = new List<JsUploadMemory<int>>[parts]; partSegments = new List<ReadOnlyMemory<int>>[parts];
        apart = new List<JsUploadMemory<byte>>[parts]; apartFree = new List<JsUploadMemory<byte>>[parts];
        for (int i = 0; i < parts; i++) { arenas[i] = new(); apart[i] = []; apartFree[i] = []; }
        runtime = Bundle is { } bundle ? new Jsc.JscPageRuntime(bundle) : new NodePageRuntime(libnodePath, NodeArgs);
        scopes = new JsPageScopes(runtime);
        runtime.CalledFromOutside(() => scopes.Enter());
    }

    /// <summary>The libnode file name of this platform (it sits beside the executable).</summary>
#if ENGINE_ANDROID
    public static string LibNodeFileName => "libnode.so";
#else
    public static string LibNodeFileName => OperatingSystem.IsMacOS() ? "libnode.dylib" : "libnode.dll";
#endif

    /// <summary>Longest wait for the entry module (and a page's load-time work) to settle.</summary>
    public TimeSpan LoadTimeout { get; set; } = TimeSpan.FromSeconds(60);
    /// <summary>Import the page's entry ES module (a file path) with Node's module loader: its imports, including bare
    /// specifiers such as 'three', resolve as Node resolves them (node_modules, package "exports"). No bundler, no hooks.
    /// <paramref name="globals"/> may set more globals before the module is evaluated.</summary>
    public void Run(string entryModule, Action<JSValue> globals = null)
    {
        Own();
        NextPart(); // init words (gl state set while the module loads) go into part 0 and reach the first frame
        string url = new Uri(Path.GetFullPath(entryModule)).AbsoluteUri;
        bool settled = false; string failure = null;
        // Writes while the module loads (a page that draws at load time) belong to the first frame, large uploads too.
        inFrame = true;
        try { Load(url, globals, ref settled, ref failure); } finally { inFrame = false; }
        firstFrameKeepsPart = true;
        if (failure != null) throw new InvalidOperationException("JS_MODULE_LOAD_FAILED: " + url + "\n" + failure);
    }
    private void Load(string url, Action<JSValue> globals, ref bool settled, ref string failure)
    {
        using (var scope = scopes.Enter())
        {
            runtime.Prepare();
            var host = JSValue.CreateObject();
            host["info"] = JSValue.CreateFunction("info", a => JSValue.CreateStringUtf16(backend.Info));
            host["link"] = JSValue.CreateFunction("link", a =>
            {
                long t = Stopwatch.GetTimestamp();
                try { return JSValue.CreateStringUtf16(backend.Link(a[0].GetValueInt32(), (string)a[1], (string)a[2])); }
                finally { CallbackTicks += Stopwatch.GetTimestamp() - t; }
            });
            host["linkCompute"] = JSValue.CreateFunction("linkCompute", a =>
            {
                long t = Stopwatch.GetTimestamp();
                try { return JSValue.CreateStringUtf16(backend.LinkCompute(a[0].GetValueInt32(), (string)a[1])); }
                finally { CallbackTicks += Stopwatch.GetTimestamp() - t; }
            });
            host["beginLink"] = JSValue.CreateFunction("beginLink", a => backend.BeginLink(a[0].GetValueInt32(), (string)a[1], a[2].IsString() ? (string)a[2] : null));
            host["linkReady"] = JSValue.CreateFunction("linkReady", a => backend.LinkReady(a[0].GetValueInt32()));
            host["endLink"] = JSValue.CreateFunction("endLink", a =>
            {
                long t = Stopwatch.GetTimestamp();
                try { return JSValue.CreateStringUtf16(backend.EndLink(a[0].GetValueInt32())); }
                finally { CallbackTicks += Stopwatch.GetTimestamp() - t; }
            });
            host["linkUpscale"] = JSValue.CreateFunction("linkUpscale", a => { backend.LinkUpscale(); return JSValue.Undefined; });
            host["linkMotion"] = JSValue.CreateFunction("linkMotion", a => JSValue.CreateStringUtf16(backend.LinkMotion(a[0].GetValueInt32(), (string)a[1], (string)a[2])));
            host["big"] = JSValue.CreateFunction("big", a =>
            {
                long t = Stopwatch.GetTimestamp();
                // Large data belongs to the frame being written (its upload arena). Between frames (a loader's callback that
                // draws, as browsers allow) it waits for the next frame's arena: the words that refer to it go with that frame.
                var data = a[0].GetTypedArrayData<byte>();
                if (!inFrame && !firstFrameKeepsPart)
                {
                    CopiedBytes += data.Length;
                    int at = pending.End(data.Length) > ArenaMax ? Apart(pendingApart, null, data) : pending.Add(data);
                    CallbackTicks += Stopwatch.GetTimestamp() - t;
                    return JSValue.CreateNumber(at);
                }
                int off = arenas[part].End(data.Length) > ArenaMax ? Apart(apart[part], apartFree[part], data) : arenas[part].Add(data);
                CopiedBytes += data.Length;
                CallbackTicks += Stopwatch.GetTimestamp() - t;
                return JSValue.CreateNumber(off);
            });
            host["overflow"] = JSValue.CreateFunction("overflow", a =>
            {
                long t = Stopwatch.GetTimestamp();
                Overflow(a[0].GetValueInt32(), a[1].GetValueInt32());
                CallbackTicks += Stopwatch.GetTimestamp() - t;
                return JSValue.Undefined;
            });
            // An <img> of the page (js/engine/page.js): the encoded file's bytes -> {width, height, data} RGBA8, not premultiplied,
            // top row first (as a browser hands an image to WebGL), or {error}. Windows WIC: PNG, JPEG, BMP, GIF (one frame).
            host["decodeImage"] = JSValue.CreateFunction("decodeImage", a =>
            {
                var o = JSValue.CreateObject();
                try
                {
                    // The pixels go into memory of the JS engine: the page can free it at once (ArrayBuffer.transfer), while an external
                    // buffer is only freed by the Node event loop, which does not turn for a page without timers.
                    JSTypedArray<byte> rgba = default;
                    var (w, h) = Engine.Rendering.WindowsRgbaImageDecode.Decode(a[0].GetTypedArrayData<byte>().ToArray(), (x, y) =>
                        x == 0 || y == 0 || x > 16384 || y > 16384 ? throw new Engine.Rendering.RenderContractException("IMAGE_EXTENT", $"{x}x{y}: an image is 1..16384 pixels on a side") : (long)x * y * 4,
                        n => (rgba = new(n)).Span);
                    o["width"] = w; o["height"] = h; o["data"] = rgba;
                }
                catch (Exception e) when (e is Engine.Rendering.RenderContractException or InvalidOperationException) { o["error"] = JSValue.CreateStringUtf16(e.Message); }
                return o;
            });
            // Canvas 2D text (js/engine/canvas2d.js, J9b): an OS font by family name through DirectWrite, its metrics and the
            // glyph outlines of a string (JsFontOutlines).
#if ENGINE_ANDROID
            host["font"] = JSValue.CreateFunction("font", a => JSValue.CreateStringUtf16(AndroidFontOutlines.Read((string)a[0], a[1].GetValueInt32(), a[2].GetValueInt32(), null)));
            host["glyphs"] = JSValue.CreateFunction("glyphs", a => JSValue.CreateStringUtf16(AndroidFontOutlines.Read((string)a[0], a[1].GetValueInt32(), a[2].GetValueInt32(), (string)a[3])));
#else
            host["font"] = JSValue.CreateFunction("font", a => JSValue.CreateStringUtf16(JsFontOutlines.Font((string)a[0], a[1].GetValueInt32(), a[2].GetValueInt32())));
            host["glyphs"] = JSValue.CreateFunction("glyphs", a =>
                JSValue.CreateStringUtf16(JsFontOutlines.Glyphs((string)a[0], a[1].GetValueInt32(), a[2].GetValueInt32(), (string)a[3])));
#endif
            host["endFrame"] = JSValue.CreateFunction("endFrame", a =>
            {
                if (!inFrame || firstFrameKeepsPart) return JSValue.Undefined; // a page that draws while its module loads
                ended = Take(a[0].GetValueInt32()); inFrame = false;
                return JSValue.Undefined;
            });
            // The page's own fonts (js/engine/fonts.js): a file's bytes give its number or why not; a list of looks gives the list's number.
            host["fontAdd"] = JSValue.CreateFunction("fontAdd", a => JSValue.CreateStringUtf16(Engine.Rendering.WebFonts.Add(a[0].GetTypedArrayData<byte>().ToArray())));
            host["fontList"] = JSValue.CreateFunction("fontList", a => Engine.Rendering.WebFonts.List((string)a[0]));
            host["packSerial"] = JSValue.CreateFunction("packSerial", a => JSValue.CreateNumber(Interlocked.Increment(ref packSerial)));
            host["takePacked"] = JSValue.CreateFunction("takePacked", a =>
                JSValue.GetBoolean(backend.TakePacked(a[0].GetValueInt32(), a[1].GetValueInt32(), a[2].GetTypedArrayData<byte>())));
            host["readPixels"] = JSValue.CreateFunction("readPixels", a =>
            {
                // Synchronous like WebGL: the frame so far goes to the engine, which completes it; then a new ring part.
                if (ended is { } before) { submit(before, true); ended = null; } // a promise job right after the frame: the frame comes first
                var frame = TakeSoFar(a[0].GetValueInt32(), a[1].GetValueInt32());
                submit(frame, true);
                var dst = a[2].GetTypedArrayData<byte>();
                frame.CopyReadback(dst);
                LastReadback = dst.ToArray();
                return JSValue.CreateNumber(NextPart());
            });
            var global = JSValue.Global;
            global["__host"] = host;
            global["__ring"] = JSValue.CreateExternalArrayBuffer<int>(ring.Memory);
            global["__partWords"] = partWords; global["__spareWords"] = SpareWords;
            globals?.Invoke(global);
            runtime.Import(url);
        }
        var deadline = Stopwatch.StartNew();
        while (!settled)
        {
            if (deadline.Elapsed > LoadTimeout) throw new InvalidOperationException("JS_MODULE_LOAD_TIMEOUT: " + url);
            // The module body calls C# host functions (info, link) from loop callbacks: they need this parent scope.
            using var scope = scopes.Enter();
            runtime.LoopOnce();
            var state = JSValue.Global["__engineLoad"];
            if (state.IsUndefined()) continue;
            settled = true;
            string text = (string)state.CoerceToString();
            if (text != "ok") failure = text;
        }
    }

    /// <summary>Call a script function that draws: it receives <paramref name="args"/> then the ring part base, and returns
    /// the end of its words. Returns the command frame to submit (one engine frame per command frame).</summary>
    public WebGl2CommandFrame CallFrame(string function, params object[] args)
    {
        Own();
        // The first frame after the load stays in the load's ring part: its words and large data (arena) go with it.
        int b = firstFrameKeepsPart ? part * partWords : NextPart();
        firstFrameKeepsPart = false;
        TakePending();
        using var scope = scopes.Enter();
        var argv = new JSValue[args.Length + 1];
        for (int i = 0; i < args.Length; i++) argv[i] = Value(args[i]);
        argv[^1] = b;
        inFrame = true; ended = null;
        try
        {
            int end = JSValue.Global.CallMethod(function, argv).GetValueInt32();
            if (inFrame) return Take(end); // a function that does not call endFrame
            return ended ?? Take(part * partWords); // submitted already by a readPixels: nothing is left of the frame
        }
        finally { inFrame = false; ended = null; }
    }

    /// <summary>Call a script function with string/number arguments (no drawing). Returns its result as a string.</summary>
    public string Call(string function, params object[] args)
    {
        Own();
        using var scope = scopes.Enter();
        var argv = args.Select(Value).ToArray();
        var r = JSValue.Global.CallMethod(function, argv);
        return r.IsUndefined() || r.IsNull() ? null : (string)r.CoerceToString();
    }

    /// <summary>Runs <paramref name="body"/> on the JS thread inside a Node-API scope (JSValue calls outside a frame, e.g. a page
    /// extension's end-of-run report).</summary>
    public T InScope<T>(Func<T> body)
    {
        Own();
        using var scope = scopes.Enter();
        return body();
    }

    private static JSValue Value(object x) => x switch
    {
        string s => (JSValue)s, int i => (JSValue)i, double d => (JSValue)d, float f => (JSValue)(double)f, bool v => (JSValue)v,
        null => JSValue.Null, _ => throw new ArgumentException(x.GetType().Name),
    };

    /// <summary>Let libnode run due timers and promise jobs (once per frame). A timer may call C# host functions (an img element
    /// decoding): they need this parent scope, as while the module loads.</summary>
    public void RunEventLoop() { Own(); using var scope = scopes.Enter(); RunTicks(); runtime.LoopNoWait(); }

    /// <summary>J23: run the promise jobs and nextTick callbacks that are due (a browser's microtask checkpoint): after the
    /// page's input events and after each frame (<see cref="RunEventLoop"/>). Node runs them by itself only after its own
    /// loop callbacks (timers, I/O), so a <c>.then</c> or <c>queueMicrotask</c> from an animation frame or an input event
    /// otherwise waited for the next such callback.</summary>
    public void RunMicrotasks() { Own(); using var scope = scopes.Enter(); RunTicks(); }
    private JSReference tickCallback;
    private void RunTicks()
    {
        if (tickCallback == null)
        {
            var f = JSValue.Global["process"]["_tickCallback"];
            if (!f.IsFunction()) return;
            tickCallback = new JSReference(f);
        }
        tickCallback.GetValue().Call(JSValue.Undefined);
    }

    // ---- input: DOM-shaped events from GameWindow values (no OS input synthesis) ----
    /// <summary>A GameWindow pointer sample as pointerdown/pointermove/pointerup on the canvas (client pixels).</summary>
    public bool Pointer(PointerSample sample)
    {
        var (type, button) = sample.Kind switch
        {
            PointerEventKind.Down => ("pointerdown", sample.Button),
            PointerEventKind.Up => ("pointerup", sample.Button),
            PointerEventKind.Move => ("pointermove", sample.Button),
            _ => ("pointercancel", sample.Button),
        };
        var bit = button switch { PointerButton.Secondary => PointerButtons.Secondary, PointerButton.Middle => PointerButtons.Middle, _ => PointerButtons.Primary };
        if (sample.Kind == PointerEventKind.Down) buttons |= bit;
        else if (sample.Kind is PointerEventKind.Up) buttons &= ~bit;
        else if (sample.Kind is PointerEventKind.Cancel or PointerEventKind.CancelAll) buttons = 0;
        int domButton = sample.Kind == PointerEventKind.Move ? -1 : button switch { PointerButton.Secondary => 2, PointerButton.Middle => 1, _ => 0 };
        return Dispatch(type, "canvas", $"{{\"clientX\":{F(sample.Position.X)},\"clientY\":{F(sample.Position.Y)},\"button\":{domButton},\"buttons\":{(int)buttons},\"pointerId\":1,\"pointerType\":\"mouse\"}}");
    }
    private readonly List<int> fingers = [];
    /// <summary>One finger as pointer events with pointerType 'touch' and a pointerId of its own (client pixels). The first finger
    /// down is the primary one. CancelAll (the game loses the screen) cancels every finger that is still down.</summary>
    public void Touch(PointerSample sample)
    {
        if (sample.Kind == PointerEventKind.CancelAll) { foreach (int f in fingers.ToArray()) Finger("pointercancel", f, default); return; }
        int finger = sample.Pointer.Id;
        if (sample.Kind == PointerEventKind.Down) { if (!fingers.Contains(finger)) fingers.Add(finger); }
        else if (!fingers.Contains(finger)) return;
        Finger(sample.Kind switch { PointerEventKind.Down => "pointerdown", PointerEventKind.Up => "pointerup", PointerEventKind.Move => "pointermove", _ => "pointercancel" }, finger, sample.Position);
    }
    private int primaryFinger = -1;
    private void Finger(string type, int finger, System.Numerics.Vector2 at)
    {
        if (type == "pointerdown" && fingers.Count == 1) primaryFinger = finger;
        bool ends = type is "pointerup" or "pointercancel"; if (ends) fingers.Remove(finger);
        Dispatch(type, "canvas", $"{{\"clientX\":{F(at.X)},\"clientY\":{F(at.Y)},\"button\":{(type == "pointermove" ? -1 : 0)},\"buttons\":{(ends ? 0 : 1)},\"pointerId\":{finger + 2},\"pointerType\":\"touch\",\"isPrimary\":{(finger == primaryFinger ? "true" : "false")}}}");
        if (ends && finger == primaryFinger) primaryFinger = -1;
    }
    /// <summary>A GameWindow wheel delta (Windows units, 120 per notch, positive away from the user) as a DOM wheel event
    /// (deltaMode 0, 100 pixels per notch, positive toward the user as browsers report it).</summary>
    public bool Wheel(int windowsDelta, float clientX, float clientY)
        => Dispatch("wheel", "canvas", $"{{\"deltaY\":{F(-windowsDelta * 100.0 / 120.0)},\"deltaMode\":0,\"clientX\":{F(clientX)},\"clientY\":{F(clientY)},\"buttons\":{(int)buttons}}}");
    /// <summary>keydown / keyup on the document (key and code as the DOM names them).</summary>
    public bool Key(bool down, string key, string code, bool repeat = false)
        => Dispatch(down ? "keydown" : "keyup", "document", $"{{\"key\":{Q(key)},\"code\":{Q(code)},\"repeat\":{(repeat ? "true" : "false")}}}");
    /// <summary>What a key typed, for the text field that has the focus (after its keydown).</summary>
    public void Text(string text)
    {
        Own();
        using var scope = scopes.Enter();
        JSValue.Global["__dom"].CallMethod("text", JSValue.CreateStringUtf16(text));
    }
    /// <summary>The input method's text (js/edit.js): kind start, update, commit or end; the caret in it and the part being converted.</summary>
    public void Composition(string kind, string text, int caret, int targetStart, int targetEnd)
    {
        Own();
        using var scope = scopes.Enter();
        JSValue.Global["__dom"].CallMethod("composition", $"{{\"kind\":{Q(kind)},\"text\":{Q(text)},\"caret\":{caret}{(targetEnd > targetStart ? $",\"target\":[{targetStart},{targetEnd}]" : "")}}}");
    }
    /// <summary>The window gained or lost the OS focus: window focus/blur (and blur/focus of the focused element) and
    /// document.hasFocus(), as a browser does when its window is activated or deactivated. Only changes fire events.</summary>
    public void Focus(bool focused)
    {
        Own();
        using var scope = scopes.Enter();
        JSValue.Global["__dom"].CallMethod("focus", focused);
    }
    /// <summary>J23: the window's pointer lock state (the answer to the page's __pointerLockHost request, or a loss: Escape,
    /// focus): pointerlockchange / pointerlockerror and the request's promise. <paramref name="error"/>: the refusal's code.</summary>
    public void PointerLock(bool locked, string error)
    {
        Own();
        using var scope = scopes.Enter();
        JSValue.Global["__dom"].CallMethod("pointerLock", locked, error is null ? JSValue.Null : (JSValue)error);
    }
    /// <summary>The window's fullscreen state (the answer to the page's __fullscreenHost request, or Escape): fullscreenchange /
    /// fullscreenerror and the promises. Sent after the window's new size. <paramref name="error"/>: the refusal's code.</summary>
    public void Fullscreen(bool on, string error)
    {
        Own();
        using var scope = scopes.Enter();
        JSValue.Global["__dom"].CallMethod("fullscreen", on, error is null ? JSValue.Null : (JSValue)error);
    }
    /// <summary>J23: relative mouse movement while the pointer is locked (CSS pixels): pointermove and mousemove with
    /// movementX/Y on the locked element.</summary>
    public void Movement(double dx, double dy)
    {
        Own();
        using var scope = scopes.Enter();
        JSValue.Global["__dom"].CallMethod("movement", dx, dy, (int)buttons);
    }
    /// <summary>The window client size changed: innerWidth/innerHeight and a window 'resize' event.</summary>
    public void Resize(int width, int height)
    {
        Own();
        using var scope = scopes.Enter();
        JSValue.Global["__dom"].CallMethod("resize", width, height);
    }
    /// <summary>The window client size changed (CSS pixels) together with window.devicePixelRatio, then a 'resize' event.</summary>
    public void Resize(int width, int height, double devicePixelRatio)
    {
        Own();
        using var scope = scopes.Enter();
        JSValue.Global["__dom"].CallMethod("resize", width, height, devicePixelRatio);
    }
    private bool Dispatch(string type, string target, string json)
    {
        Own();
        using var scope = scopes.Enter();
        return (bool)JSValue.Global["__dom"].CallMethod("dispatch", type, target, json);
    }
    private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    private static string Q(string s)
    {
        var b = new StringBuilder("\"");
        foreach (char c in s ?? "") { if (c is '"' or '\\') b.Append('\\'); b.Append(c); }
        return b.Append('"').ToString();
    }

    private int NextPart()
    {
        part = (part + 1) % parts;
        arenas[part].Reset();
        foreach (IDisposable unused in apartFree[part]) unused.Dispose();
        apartFree[part].Clear();
        (apart[part], apartFree[part]) = (apartFree[part], apart[part]);
        ReleaseOverflow(part);
        turn++;
        for (int i = freeBuffers.Count - 1; i >= 0; i--)
            if (turn - freeBuffers[i].Turn > FreeTurns) { ((IDisposable)freeBuffers[i].Buffer).Dispose(); freeBuffers[i] = freeBuffers[^1]; freeBuffers.RemoveAt(freeBuffers.Count - 1); }
        return part * partWords;
    }
    private static int Apart(List<JsUploadMemory<byte>> to, List<JsUploadMemory<byte>> free, ReadOnlySpan<byte> data)
    {
        int best = -1;
        for (int i = 0; free is not null && i < free.Count; i++)
            if (free[i].Length >= data.Length && (best < 0 || free[i].Length < free[best].Length)) best = i;
        JsUploadMemory<byte> memory;
        if (best < 0) memory = new(data.Length);
        else { memory = free[best]; free[best] = free[^1]; free.RemoveAt(free.Count - 1); }
        data.CopyTo(memory.GetSpan()); memory.Used = data.Length; to.Add(memory);
        return -to.Count;
    }
    // The smallest free buffer that holds n words, else a new one (a power of two of at least 64 Ki words).
    private JsUploadMemory<int> RentOverflow(int n)
    {
        int best = -1;
        for (int i = 0; i < freeBuffers.Count; i++)
            if (freeBuffers[i].Buffer.Length >= n && (best < 0 || freeBuffers[i].Buffer.Length < freeBuffers[best].Buffer.Length)) best = i;
        if (best < 0) return new((int)Math.Min(Array.MaxLength, System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(n, 1 << 16))));
        var buffer = freeBuffers[best].Buffer;
        freeBuffers[best] = freeBuffers[^1]; freeBuffers.RemoveAt(freeBuffers.Count - 1);
        return buffer;
    }
    private void ReleaseOverflow(int k)
    {
        if (partBuffers[k] is { } buffers) { foreach (var b in buffers) freeBuffers.Add((b, turn)); buffers.Clear(); freeBufferLists.Push(buffers); partBuffers[k] = null; }
        if (partSegments[k] is { } segments) { segments.Clear(); freeSegmentLists.Push(segments); partSegments[k] = null; }
    }
    // The large data written between frames goes with the words that refer to it.
    private void TakePending()
    {
        JsUploadArena.TakePending(ref arenas[part], ref pending);
        // The separate payloads use negative indices in the same command stream.
        // Their list is empty after NextPart; reuse it for the next handoff.
        if (pendingApart.Count > 0)
            (apart[part], pendingApart) = (pendingApart, apart[part]);
    }
    private void Overflow(int from, int to)
    {
        var buffer = RentOverflow(to - from);
        ring.GetSpan()[from..to].CopyTo(buffer.GetSpan());
        overflow.Add(buffer.Memory[..(to - from)]); overflowBuffers.Add(buffer);
    }
    // The commands up to a synchronous read. Inside a frame they are the part so far. Between frames (a timer, a promise) the part
    // still begins with the last frame's words, which ran already, and large data waits in pending: only the words since then go,
    // in a new part with that data.
    private WebGl2CommandFrame TakeSoFar(int from, int to)
    {
        if (inFrame || firstFrameKeepsPart) return Take(to);
        Overflow(from, to);
        int b = NextPart();
        TakePending();
        return Take(b);
    }
    private WebGl2CommandFrame Take(int end)
    {
        int b = part * partWords;
        if (end < b || end > b + partWords) throw new InvalidOperationException($"JS_RING_END end={end} part={part}");
        // Words written after this point (between frames) start a new list, carried into the next frame. The frame's buffers
        // belong to this part until it is used again.
        IReadOnlyList<ReadOnlyMemory<int>> segments = [];
        if (overflow.Count > 0)
        {
            segments = overflow;
            if (partSegments[part] is not null) { segments = overflow.ToArray(); overflow.Clear(); } // a second frame in this part (rare)
            else { partSegments[part] = overflow; overflow = freeSegmentLists.TryPop(out var list) ? list : []; }
            if (partBuffers[part] is { } held) { held.AddRange(overflowBuffers); overflowBuffers.Clear(); }
            else { partBuffers[part] = overflowBuffers; overflowBuffers = freeBufferLists.TryPop(out var list) ? list : []; }
        }
        bool reset = resetPending; resetPending = false;
        return new WebGl2CommandFrame
        {
            Words = ring.Memory.Slice(b, end - b), Overflow = segments, Arena = arenas[part].Share(),
            ArenaApart = apart[part].Count == 0 ? [] : apart[part].ConvertAll(a => (ReadOnlyMemory<byte>)a.Memory[..a.Used]),
            Sequence = ++sequence, ResetContext = reset,
        };
    }
    private void Own()
    {
        if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("JS_HOST_THREAD");
    }
    /// <summary>J23: the page's Worker counts as JSON (started, live, terminated, scriptErrors, uncaught); null without page.js.</summary>
    public string WorkerStats()
    {
        Own();
        using var scope = scopes.Enter();
        var f = JSValue.Global["__workerStats"];
        return f.IsFunction() ? (string)f.Call() : null;
    }
    /// <summary>Disposes this page's runtime. The process-wide Node platform stays for later hosts.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        // J23: the page's workers stop before its runtime goes (Node would join them at its exit as well).
        try
        {
            using var scope = scopes.Enter();
            var shutdown = JSValue.Global["__engineShutdown"];
            if (shutdown.IsFunction()) shutdown.Call();
            // WebSockets say good-bye: until the servers have answered, at most 300 ms.
            var closing = JSValue.Global["__engineClosing"];
            for (long end = Environment.TickCount64 + 300; closing.IsFunction() && (bool)closing.Call() && Environment.TickCount64 < end; Thread.Sleep(2)) { RunTicks(); runtime.LoopNoWait(); }
        }
        catch (Exception e) { Console.Error.WriteLine("JS_WORKER_SHUTDOWN_FAILED: " + e.Message); }
        if (tickCallback != null) { using (scopes.Enter()) tickCallback.Dispose(); tickCallback = null; }
        scopes.Dispose();
        runtime.Dispose();
        if (runtime.FinishedWhenDisposed) scopes.Unpin();
    }
    private bool disposed;
    [Flags] private enum PointerButtons { Primary = 1, Secondary = 2, Middle = 4 }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class JsStringContext : System.Text.Json.Serialization.JsonSerializerContext { }
