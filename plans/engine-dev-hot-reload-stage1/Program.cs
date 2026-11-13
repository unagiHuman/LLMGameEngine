using Engine.Reload.CoreClr;
using System.Reflection;
using System.Runtime.CompilerServices;

static void Require(bool value, string message) { if (!value) throw new Exception(message); }
static Dictionary<string, string> Source(string body) => new() { ["GameRules.cs"] = body };
string original = "public class Rule { public int Value = 10; public int Step(int x) => Value + x; }";
string changed = "public class Rule { public int Value = 10; public int Step(int x) => Value + x * 2; }";
string shaped = "public class Rule { public int Value = 10; public int Extra; public int Step(int x) => Value + x * 2; }";
string broken = "public class Rule { public int Step(int x) => ; }";
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
using var module = new DevelopmentDelta("DevDeltaProbe", Source(original), references);
object instance = Activator.CreateInstance(module.Assembly.GetType("Rule")!)!;
MethodInfo step = instance.GetType().GetMethod("Step")!;
Require((int)step.Invoke(instance, [2])! == 12, "baseline");
var bad = module.Prepare(Source(broken));
Require(bad.Classification == "compile-failed" && bad.Diagnostics.Any(d => d.File == "GameRules.cs" && d.Line == 1), "compile rejection");
Require((int)step.Invoke(instance, [2])! == 12, "old code after compile rejection");
var warning = module.Prepare(Source("public class Rule { private int unused = 1; public int Value = 10; public int Step(int x) => Value + x; }"));
Require(warning.Classification == "compile-failed" && warning.Diagnostics.Any(d => d.Code == "CS0414"), "warnings remain errors");
var shape = module.Prepare(Source(shaped));
Require(shape.Classification == "assembly-swap-required" && shape.Image.Length > 0, "shape classification");
var closure = module.Prepare(Source("public class Rule { public int Value = 10; public int Step(int x) { System.Func<int,int> f = y => y * 2; return Value + f(x); } }"));
Require(closure.Classification == "assembly-swap-required", "closure fallback");
var delta = module.Prepare(Source(changed));
Require(delta.Classification == "method-body", "method classification");
using (var other = new DevelopmentDelta("AnotherDevDeltaProbe", Source(original), references))
{
    try { other.CommitMethod(delta); throw new Exception("foreign delta accepted"); }
    catch (InvalidOperationException e) when (e.Message == "GAME_DEV_DELTA_STALE") { }
}
module.CommitMethod(delta);
Require((int)step.Invoke(instance, [2])! == 14, "method delta and retained instance state");
try { module.CommitMethod(delta); throw new Exception("stale delta accepted"); }
catch (InvalidOperationException e) when (e.Message == "GAME_DEV_DELTA_STALE") { }
for (int factor = 3; factor <= 7; factor++)
{
    string edited = $"public class Rule {{ public int Value = 10; public int Step(int x) => Value + x * {factor}; }}";
    var next = module.Prepare(Source(edited));
    Require(next.Classification == "method-body", "sequential classification");
    module.CommitMethod(next);
    Require((int)step.Invoke(instance, [2])! == 10 + 2 * factor, "sequential delta");
}
var retired = Enumerable.Range(0, 20).Select(i => Retirement.Create(i, original, references)).ToArray();
for (int i = 0; i < 20 && retired.Any(w => w.IsAlive); i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
Require(retired.All(w => !w.IsAlive), "collectible contexts retained");
Console.WriteLine("DELTA_PROBE_PASS");

static class Retirement
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static WeakReference Create(int index, string source, string[] references)
    {
        using var owner = new DevelopmentDelta("RetirementProbe" + index, new Dictionary<string, string> { ["GameRules.cs"] = source }, references);
        object value = Activator.CreateInstance(owner.Assembly.GetType("Rule")!)!;
        _ = value.GetType().GetMethod("Step")!.Invoke(value, [1]);
        return owner.ContextWeakReference;
    }
}
