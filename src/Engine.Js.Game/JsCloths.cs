using System.Threading.Tasks;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>The C# half of js/engine/cloth.js: globalThis.__engineCloths on every page. create() gives a solver with the arrays of
/// cloth-solve.js, which belong to C#; queue() notes its steps, go() does them all, on several threads. Docs: spec/js-cloth-v1.md.</summary>
internal sealed class JsCloths : IJsPageExtension
{
    /// <summary>Less work than this (points times steps) is done on the page's thread: waking others costs more than it saves.</summary>
    private const int Little = 3000;
    private static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) };
    private readonly List<(JsClothSolve Solve, int Steps, double Seconds)> queued = [];

    public void Setup(JsPageExtensionContext context)
    {
        var o = JSValue.CreateObject();
        o["create"] = JSValue.CreateFunction("create", a => Create(a[0].GetValueInt32(), a[1].GetValueInt32(), a[2].GetValueInt32()));
        o["go"] = JSValue.CreateFunction("go", _ => { Go(); return default; });
        var global = context.Global; global["__engineCloths"] = o;
    }
    public bool Finish(JsPageExtensionContext context, Dictionary<string, object> summary) => true;

    private void Go()
    {
        if (queued.Count == 0) return;
        try
        {
            var work = 0L; foreach (var q in queued) work += (long)q.Solve.points * q.Steps;
            if (queued.Count == 1 || work < Little) foreach (var q in queued) q.Solve.run(q.Steps, q.Seconds);
            else Parallel.For(0, queued.Count, Threads, i => queued[i].Solve.run(queued[i].Steps, queued[i].Seconds));
        }
        finally { queued.Clear(); }
    }

    private JSValue Create(int points, int links, int faces)
    {
        if (points is < 1 or > 1 << 16 || links is < 0 or > 1 << 20 || faces is < 0 or > 1 << 20) throw new ArgumentException("JS_CLOTH_ARGUMENTS");
        var solve = new JsClothSolve(points, links, faces); var o = JSValue.CreateObject();
        o["X"] = new JSTypedArray<double>(solve.X); o["N"] = new JSTypedArray<double>(solve.N); o["E"] = new JSTypedArray<int>(solve.E); o["L"] = new JSTypedArray<double>(solve.L); o["F"] = new JSTypedArray<int>(solve.F); o["S"] = new JSTypedArray<double>(solve.S);
        o["room"] = JSValue.CreateFunction("room", a =>
        {
            var count = a[0].GetValueInt32(); if (count is < 0 or > 4096) throw new ArgumentException("JS_CLOTH_ARGUMENTS"); solve.room(count);
            var r = JSValue.CreateObject(); r["C"] = new JSTypedArray<double>(solve.C); r["Y"] = new JSTypedArray<double>(solve.Y); return r;
        });
        o["triangles"] = JSValue.CreateFunction("triangles", a => new JSTypedArray<double>(solve.triangles(a[0].GetValueInt32())));
        o["begin"] = JSValue.CreateFunction("begin", _ => { solve.begin(); return default; });
        o["reach"] = JSValue.CreateFunction("reach", a => { solve.reach(a[0].GetValueDouble()); return default; });
        o["queue"] = JSValue.CreateFunction("queue", a => { queued.Add((solve, a[0].GetValueInt32(), a[1].GetValueDouble())); return default; });
        return o;
    }
}
