#if ENGINE_ANDROID_DIAGNOSTICS
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Assets;
using Engine.Assets.WebAudio;
using Engine.Rendering;
using Engine.Rendering.AudioGraph;
using Engine.Rendering.WebGL2;
using Engine.Js.Game;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Android;

internal static unsafe partial class GameHost
{
    private static bool diagnostics;

    private static void RunChecks(string folder, string storage, bool sound)
    {
        Log("ANDROID_CHECK begin");
        AppContext.SetSwitch("Engine.Android.DiagnosticJit", true);
        if (android_handlers(0) != 0) throw new InvalidOperationException("ANDROID_SIGNAL_SNAPSHOT");
        CheckNode(folder);
        string result = JsTool.Run(JsWebGl2Host.LibNodeFileName, Path.Combine(folder, "diagnostics", "intl.mjs"), "");
        Log("INTL " + result);
        int changed = android_handlers(1);
        if (changed != 0) throw new InvalidOperationException("ANDROID_SIGNAL_CHANGED " + changed);
        Log("ANDROID_SIGNALS unchanged");
        CheckData(folder, storage, sound);
        Log("ANDROID_CHECK pass");
    }

    private static void CheckNode(string folder)
    {
        string path = Path.Combine(folder, "diagnostics", "required-node-symbols.txt");
        string[] names = File.ReadAllLines(path).Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
        if (names.Length != 174 || names.Distinct(StringComparer.Ordinal).Count() != names.Length)
            throw new InvalidOperationException("ANDROID_NODE_SYMBOL_LIST");
        // The Java host and Node-API hold their own references. The diagnostic dlopen is temporary.
        nint library = NativeLibrary.Load(JsWebGl2Host.LibNodeFileName);
        try
        {
            foreach (string name in names) _ = NativeLibrary.GetExport(library, name);
            Log($"ANDROID_NODE dynamic exports={names.Length}");
            using var runtime = new NodePageRuntime(JsWebGl2Host.LibNodeFileName, null);
            using var scopes = new JsPageScopes(runtime);
            using (scopes.Enter())
            {
                var getVersion = (delegate* unmanaged[Cdecl]<nint, uint*, int>)NativeLibrary.GetExport(library, "napi_get_version");
                var env = JSValueScope.Current.EnvironmentHandle;
                uint version;
                if (getVersion(env.Handle, &version) != 0 || version < 8 ||
                    runtime.Api.GetVersion(env, out uint bound) != 0 || bound != version)
                    throw new InvalidOperationException("ANDROID_NODE_VERSION");
                Log($"ANDROID_NODE Node-API={version} dynamic and binding agree");
            }
            CheckCallback(runtime, scopes);
        }
        finally { NativeLibrary.Free(library); }
    }

    private static void CheckCallback(NodePageRuntime runtime, JsPageScopes scopes)
    {
        int owner = Environment.CurrentManagedThreadId;
        int[] ring = [20, 0, 0, 0];
        using (scopes.Enter())
        {
            var global = JSValue.Global;
            global["__ring"] = JSValue.CreateExternalArrayBuffer<int>(ring.AsMemory());
            global["__twice"] = JSValue.CreateFunction("twice", a =>
                Environment.CurrentManagedThreadId == owner ? 2 * a[0].GetValueInt32() : -1);
            JSValue.RunScript("globalThis.buf = new Int32Array(__ring); buf[1] = __twice(buf[0])");
        }
        if (ring[1] != 40) throw new InvalidOperationException("ANDROID_EXTERNAL_BUFFER");
        ring[0] = 21;
        int before = GC.CollectionCount(GC.MaxGeneration);
        var worker = new Thread(() =>
        {
            for (int i = 0; i < 8; i++)
            {
                byte[] data = new byte[512 * 1024];
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.KeepAlive(data);
            }
        }) { IsBackground = true, Name = "Engine.Android.GCCheck" };
        worker.Start();
        using (scopes.Enter())
            JSValue.RunScript("""
                function hot(x) { return (x * 3 + 1) | 0; }
                let acc = 0;
                for (let i = 0; i < 200000; ++i) acc = hot(acc);
                buf[2] = __twice(buf[0]);
                setTimeout(() => Promise.resolve(buf[0]).then(x => { buf[3] = __twice(x); }), 1);
                """);
        if (!worker.Join(TimeSpan.FromSeconds(15))) throw new TimeoutException("ANDROID_GC_WORKER");
        int collections = GC.CollectionCount(GC.MaxGeneration) - before;
        long until = Environment.TickCount64 + 10000;
        while (ring[3] == 0 && Environment.TickCount64 < until)
        {
            using (scopes.Enter()) runtime.LoopNoWait();
            if (ring[3] == 0) Thread.Sleep(1);
        }
        using (scopes.Enter()) JSValue.RunScript("buf[1] = __twice(buf[0])");
        if (ring[1] != 42 || ring[2] != 42 || ring[3] != 42 || collections < 1 || owner != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException($"ANDROID_NODE_CALLBACK {ring[1]} {ring[2]} {ring[3]} collections={collections}");
        Log($"ANDROID_GC worker collections={collections} owner unchanged ring=42 external buffer callback Promise timer OK");
    }

    private static void CheckData(string folder, string storage, bool sound)
    {
        // This is a private fixture subdirectory of the diagnostic application, never a release save.
        string scratch = Directory.CreateDirectory(Path.Combine(storage, "checks")).FullName;
        CheckHashes(folder, scratch);
        CheckStorage(scratch);
        CheckGraphics();
        if (sound) CheckAudio(scratch);
        else Log("ANDROID_PCM skipped (no audio focus)");
    }

    private static void CheckHashes(string folder, string scratch)
    {
        const string abc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("a"u8); hash.AppendData("bc"u8);
        if (Convert.ToHexStringLower(SHA256.HashData("abc"u8)) != abc ||
            Convert.ToHexStringLower(hash.GetHashAndReset()) != abc)
            throw new InvalidOperationException("ANDROID_CHECK_SHA256");
        string file = Path.Combine(folder, "shaders.pkg");
        var package = new SpirvPackage(file, unfused: true);
        byte[] bytes = File.ReadAllBytes(file);
        for (int at = 0; at < bytes.Length; at += 3001)
            hash.AppendData(bytes.AsSpan(at, Math.Min(bytes.Length - at, 3001)));
        using var source = File.OpenRead(file);
        byte[] digest = SHA256.HashData(source);
        if (!digest.AsSpan().SequenceEqual(hash.GetHashAndReset()))
            throw new InvalidOperationException("ANDROID_CHECK_PACKAGE_SHA256");
        string broken = Path.Combine(scratch, "damaged.pkg");
        try
        {
            bytes[^1] ^= 1;
            File.WriteAllBytes(broken, bytes);
            _ = new SpirvPackage(broken, unfused: true);
            throw new InvalidOperationException("ANDROID_CHECK_CORRUPTION_NOT_DETECTED");
        }
        catch (InvalidOperationException e) when (e.Message.Contains("damaged (checksum)", StringComparison.Ordinal))
        {
            Log($"ANDROID_SHA256 abc split stream OK shaders={package.Count} bytes={bytes.Length} hash={Convert.ToHexStringLower(digest)} damaged=refused");
        }
        finally { File.Delete(broken); }
    }

    private static void CheckStorage(string scratch)
    {
        string file = Path.Combine(scratch, "local-storage.bin");
        using (var store = new JsStorage(scratch))
        {
            store.Set("test", "保存1");
            store.Flush();
            store.Set("test", "保存2");
            store.Flush();
        }
        using (var store = new JsStorage(scratch))
            if (store.Get("test") != "保存2") throw new InvalidOperationException("ANDROID_CHECK_STORAGE_READ");
        byte[] damaged = File.ReadAllBytes(file);
        damaged[^1] ^= 1;
        File.WriteAllBytes(file, damaged);
        using (var restored = new JsStorage(scratch))
            if (restored.Get("test") != "保存1") throw new InvalidOperationException("ANDROID_CHECK_STORAGE_BACKUP");
        Log("ANDROID_STORAGE save reload damaged backup OK");
    }

    private static void CheckGraphics()
    {
        // 2 x 2 PNG with a half-transparent green pixel at top right.
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAF0lEQVR4nGP4z8Dwn+E/QwMDA8N/MAAARNIJeJ4XAPkAAAAASUVORK5CYII=");
        var image = WindowsRgbaImageDecode.Decode(png, (w, h) => w == 2 && h == 2 ? 16 : throw new InvalidOperationException("ANDROID_CHECK_EXTENT"));
        if (!image.Rgba.AsSpan().SequenceEqual(Convert.FromHexString("FF0000FF00FF00800000FFFFFFFFFFFF")))
            throw new InvalidOperationException("ANDROID_CHECK_RGBA " + Convert.ToHexString(image.Rgba));
        const string text = "A東京";
        var font = HtmlTextRasterizer.Shared;
        var glyphs = font.Cook(text, 24, 500);
        var advances = font.Advances(text, 24, 500);
        var path = AndroidFontOutlines.Read("sans-serif", 400, 0, "A");
        byte[] pixels = glyphs.Rgba;
        bool alpha = false;
        for (int i = 3; i < pixels.Length; i += 4) alpha |= pixels[i] != 0;
        if (!alpha || advances.Length != text.Length || advances[^1] <= 0 || !path.Contains('M'))
            throw new InvalidOperationException("ANDROID_CHECK_TEXT");
        Log($"ANDROID_GRAPHICS rgba=2x2 alpha OK text={glyphs.Width}x{glyphs.Height} advance={advances[^1]} outline={path.Length}");
    }

    private static void CheckAudio(string scratch)
    {
        // A short deterministic stereo test signal. The WAV is tapped before AAudio, and
        // FramesWritten counts samples accepted by the device independently of the tap.
        const int frames = 4800;
        float[] left = new float[frames], right = new float[frames];
        for (int i = 0; i < frames; i++)
        {
            left[i] = (Math.Abs(i % 128 - 64) - 32) / 1024f;
            right[i] = -left[i] * .5f;
        }
        var graph = new WebAudioGraph(48000);
        graph.Post(new() { Op = AudioOp.Create, A = 1, B = (int)AudioNodeKind.BufferSource });
        graph.Post(new() { Op = AudioOp.Attr, A = 1, Obj = new AudioBufferData([left, right], graph.SampleRate) });
        graph.Post(new() { Op = AudioOp.Connect, A = 1, B = 0, C = -1 });
        graph.Post(new() { Op = AudioOp.Start, A = 1, Z = -1 });
        string tap = Path.Combine(scratch, "pcm.wav");
        long written;
        using (var output = WasapiOutput.Start(graph, tap))
        {
            bool Ready(long target) => SpinWait.SpinUntil(() => Interlocked.Read(ref output.FramesWritten) >= target || output.Error != null, 3000)
                && output.Error == null;
            if (!Ready(frames)) throw new InvalidOperationException("ANDROID_PCM_WRITE " + output.Error);
            if (output.Hold(true) != 0) throw new InvalidOperationException("ANDROID_PCM_HOLD");
            Thread.Sleep(30);
            long held = Interlocked.Read(ref output.FramesWritten);
            Thread.Sleep(80);
            if (held != Interlocked.Read(ref output.FramesWritten) || output.Hold(false) != 0 || !Ready(held + 256))
                throw new InvalidOperationException("ANDROID_PCM_RESUME");
            written = Interlocked.Read(ref output.FramesWritten);
        }
        byte[] wav = File.ReadAllBytes(tap);
        var samples = MemoryMarshal.Cast<byte, float>(wav.AsSpan(44, frames * 8));
        for (int i = 0; i < frames; i++)
            if (samples[2 * i] != left[i] || samples[2 * i + 1] != right[i])
                throw new InvalidOperationException($"ANDROID_PCM_MISMATCH at {i}");
        Log($"ANDROID_PCM 48000Hz stereo frames={frames} exact AAudio={written} hold resume OK");
    }

    private static void Watch(JsScreenGame game)
    {
        game.InPage(() => JSValue.RunScript("""
            (() => {
                const runs = Number(localStorage.getItem('__diagRuns') || 0) + 1;
                localStorage.setItem('__diagRuns', String(runs));
                const prior = sessionStorage.getItem('__diagRuns');
                sessionStorage.setItem('__diagRuns', String(runs));
                console.log('ANDROID_JS local=' + runs + ' previousSession=' + prior);
                const canvas = document.querySelector('canvas');
                for (const k of ['pointerdown','pointerup','pointercancel'])
                    canvas?.addEventListener(k, e => console.log('ANDROID_JS ' + k + ' id=' + e.pointerId +
                        ' x=' + e.clientX + ' y=' + e.clientY + ' primary=' + e.isPrimary));
                for (const k of ['focus','blur','resize'])
                    window.addEventListener(k, () => console.log('ANDROID_JS ' + k));
            })();
            """));
    }

    [DllImport("__Internal")] private static extern int android_handlers(int compare);
}
#endif
