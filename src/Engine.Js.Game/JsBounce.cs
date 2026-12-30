using System.Threading.Tasks;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>The C# half of js/engine/bounce.js: globalThis.__engineBounce on every page. create() gives a solver with the arrays of
/// bounce-solve.js, which belong to C#; begin() looks at a batch of points behind the page, on several threads, finish() waits for it
/// and puts it down. The page changes no array between the two. Docs: spec/js-bounce-v1.md.</summary>
internal sealed class JsBounce : IJsPageExtension
{
    private static readonly int Threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
    private readonly List<Task> running = [];

    public void Setup(JsPageExtensionContext context)
    {
        var o = JSValue.CreateObject();
        o["create"] = JSValue.CreateFunction("create", _ => Create()); o["deterministic"] = context.Deterministic; // pictures at fixed steps have the first light at once
        var global = context.Global; global["__engineBounce"] = o;
    }
    public bool Finish(JsPageExtensionContext context, Dictionary<string, object> summary) { foreach (var task in running) task.Wait(); return true; }

    private static int Count(JSValue value, int most) { var n = value.GetValueInt32(); return n >= 0 && n <= most ? n : throw new ArgumentException("JS_BOUNCE_ARGUMENTS"); }

    /// <summary>As DataUtils.toHalfFloat of three.js: cut off, not rounded.</summary>
    private static ushort Half(double value)
    {
        var bits = BitConverter.SingleToInt32Bits((float)Math.Clamp(value, -65504, 65504)); var sign = bits >> 16 & 0x8000; var e = (bits >> 23 & 0xff) - 127; var rest = bits & 0x7fffff;
        return (ushort)(sign | (e < -24 ? 0 : e < -14 ? (0x400 >> -e - 14) + (rest >> -e - 1) : (e + 15 << 10) + (rest >> 13)));
    }

    /// <summary>The points of a batch as js/engine/bounce.js lays them out in its texture: 16 x 16 of 12 x 20 texels in a layer; distances over irradiance and place.</summary>
    private static void Texels(JsBounceSolve solve, ushort[] to, int count) => Parallel.For(0, (count + 63) / 64, new ParallelOptions { MaxDegreeOfParallelism = Threads }, part =>
    {
        for (var k = part * 64; k < Math.Min(count, part * 64 + 64); k++)
        {
            var i = solve.batch[k]; var at = ((i >> 8) * 320 + (i >> 4 & 15) * 20) * 768 + (i & 15) * 48; var q = i * JsBounceSolve.SPOTS * 2;
            for (var y = 0; y < 12; y++) for (int x = 0, o = at + y * 768; x < 12; x++, o += 4, q += 2) { to[o] = Half(solve.V[q]); to[o + 1] = Half(solve.V[q + 1]); }
            q = i * JsBounceSolve.FACES * 3; for (var y = 0; y < 8; y++) for (int x = 0, o = at + (12 + y) * 768; x < 8; x++, o += 4, q += 3) { to[o] = Half(solve.R[q]); to[o + 1] = Half(solve.R[q + 1]); to[o + 2] = Half(solve.R[q + 2]); }
        }
    });

    private JSValue Create()
    {
        var solve = new JsBounceSolve(); Task task = null; var count = 0; ushort[] texels = []; var o = JSValue.CreateObject();
        void Finish() { if (task is null) return; var t = task; task = null; running.Remove(t); t.GetAwaiter().GetResult(); solve.put(count); Texels(solve, texels, count); }
        void Method(string name, Func<JSCallbackArgs, JSValue> call) => o[name] = JSValue.CreateFunction(name, a => { Finish(); return call(a); });
        static JSValue Of(params (string Name, double[] Values)[] arrays) { var r = JSValue.CreateObject(); foreach (var (name, values) in arrays) r[name] = new JSTypedArray<double>(values); return r; }
        o["C"] = new JSTypedArray<double>(solve.C); o["S"] = new JSTypedArray<double>(solve.S); o["D"] = new JSTypedArray<double>(solve.D); o["Y"] = new JSTypedArray<double>(solve.Y); o["W"] = new JSTypedArray<double>(solve.W); o["G"] = new JSTypedArray<double>(solve.G); o["K"] = new JSTypedArray<int>(solve.K);
        Method("shapes", a => { solve.shapes(Count(a[0], 1 << 24)); return Of(("T", solve.T)); });
        Method("shape", a => solve.shape(a[0].GetValueInt32(), a[1].GetValueInt32()));
        Method("scenery", a => { solve.scenery(Count(a[0], 1 << 20), Count(a[1], 1024)); return Of(("M", solve.M), ("L", solve.L)); });
        Method("lamps", a => { solve.lamps(Count(a[0], 1024)); return Of(("L", solve.L)); });
        Method("pictures", a => { solve.pictures(Count(a[0], 4096)); return Of(("P", solve.P)); });
        Method("grid", a => { solve.grid(Count(a[0], 1 << 15)); var r = Of(("O", solve.O), ("R", solve.R), ("V", solve.V), ("F", solve.F)); r["batch"] = new JSTypedArray<int>(solve.batch); texels = new ushort[((solve.batch.Length + 255) / 256 + 2) * 192 * 320 * 4]; r["texels"] = new JSTypedArray<ushort>(texels); return r; });
        Method("over_", _ => { solve.over_(); return default; });
        Method("finish", _ => default);
        o["ready"] = JSValue.CreateFunction("ready", _ => task is null || task.IsCompleted); // waits for nothing
        Method("begin", a =>
        {
            count = Count(a[0], solve.batch.Length); var most = count; var next = -1;
            void Look() { var mine = solve.another(); for (int k; (k = Interlocked.Increment(ref next)) < most;) mine.look(k); }
            task = Task.WhenAll(Enumerable.Range(0, Math.Min(Threads, Math.Max(1, most / 4))).Select(_ => Task.Run(Look))); running.Add(task); return default;
        });
        return o;
    }
}
