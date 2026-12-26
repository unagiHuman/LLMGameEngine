using System.Threading.Tasks;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>The C# half of js/engine/ragdoll.js: globalThis.__engineRagdolls on every page. create() gives a solver with the arrays of
/// ragdoll-solve.js, which belong to C#; queue() notes a body's steps, go() does them all, on several threads. Docs: spec/js-ragdoll-v1.md.</summary>
internal sealed class JsRagdolls : IJsPageExtension
{
    /// <summary>Fewer bodies than this are done on the page's thread: waking others costs more than it saves.</summary>
    private const int Alone = 3;
    private static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8) };
    private readonly List<(JsRagdollSolve Solve, int Steps, bool Keep)> queued = [];

    public void Setup(JsPageExtensionContext context)
    {
        var o = JSValue.CreateObject();
        o["create"] = JSValue.CreateFunction("create", a => Create(a[0].GetValueInt32(), a[1].GetValueInt32(), a[2].GetValueInt32()));
        o["go"] = JSValue.CreateFunction("go", _ => { Go(); return default; });
        var global = context.Global; global["__engineRagdolls"] = o;
    }
    public bool Finish(JsPageExtensionContext context, Dictionary<string, object> summary) => true;

    private void Go()
    {
        try
        {
            if (queued.Count <= Alone) foreach (var q in queued) Run(q);
            else Parallel.For(0, queued.Count, Threads, i => Run(queued[i]));
        }
        finally { queued.Clear(); }
    }
    private static void Run((JsRagdollSolve Solve, int Steps, bool Keep) q) { if (q.Keep) q.Solve.keep(); q.Solve.run(q.Steps); }

    private JSValue Create(int parts, int joints, int pairs)
    {
        if (parts is < 1 or > 4096 || joints is < 0 or > 4096 || pairs is < 0 or > 1 << 20) throw new ArgumentException("JS_RAGDOLL_ARGUMENTS");
        var solve = new JsRagdollSolve(parts, joints, pairs); var o = JSValue.CreateObject();
        o["pairs"] = pairs; o["B"] = new JSTypedArray<double>(solve.B); o["J"] = new JSTypedArray<double>(solve.J); o["P"] = new JSTypedArray<double>(solve.P); o["S"] = new JSTypedArray<double>(solve.S);
        o["triangles"] = JSValue.CreateFunction("triangles", a => new JSTypedArray<double>(solve.triangles(a[0].GetValueInt32())));
        o["others"] = JSValue.CreateFunction("others", a => { var old = solve.O; var now = solve.others(a[0].GetValueInt32()); return ReferenceEquals(old, now) ? JSValue.Undefined : new JSTypedArray<double>(now); });
        o["reach"] = JSValue.CreateFunction("reach", a => { solve.reach(a[0].GetValueInt32(), a[1].GetValueDouble()); return default; });
        o["queue"] = JSValue.CreateFunction("queue", a => { queued.Add((solve, a[0].GetValueInt32(), a[1].GetValueBool())); return default; });
        o["back"] = JSValue.CreateFunction("back", _ => { solve.back(); return default; });
        o["beyond"] = JSValue.CreateFunction("beyond", a => solve.beyond(a[0].GetValueInt32()));
        return o;
    }
}
