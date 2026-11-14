using Engine.Reload.CoreClr;
using System.Reflection;
using System.Runtime.CompilerServices;

static void Require(bool value, string message) { if (!value) throw new Exception(message); }
static Dictionary<string, string> Source(string body) => new() { ["GameRules.cs"] = body };
string original = "public class Rule { public int Value = 10; public int Step(int x) => Value + x; }";
string changed = "public class Rule { public int Value = 10; public int Step(int x) => Value + x * 2; }";
string shaped = "public class Rule { public int Value = 10; public int Extra; public int Step(int x) => Value + x * 2; }";
string broken = "public class Rule { public int Step(int x) => ; }";
const string safeRules = """
using Engine.Gameplay.Scene;
public sealed class GameRules
{
    public sealed class StateData { }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public void Step(in Input input) { }
    public void Describe(SceneDraw draw) { if (Physics is null) draw.Plane("floor", 12, 12); }
    public void Hud(HudLines hud) => hud.Add("Edit GameRules.cs to create your game.");
    public void Inspect(JsonFields fields) { }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
}
""";
Require(SkeletonDevelopmentSafety.IsSafe(safeRules, safeRules), "standard rules safety");
Require(SkeletonDevelopmentSafety.IsSafe(safeRules.Replace("create your game.", "new HUD"), safeRules), "literal edit safety");
Require(SkeletonDevelopmentSafety.IsSafe(safeRules.Replace("class StateData { }", "class StateData { public int Count { get; set; } public bool Pending; }"), safeRules), "primitive state safety");
string safeStep = safeRules.Replace("class StateData { }", "class StateData { public int Count { get; set; } }")
    .Replace("public void Step(in Input input) { }", "public void Step(in Input input) { if (input.PrimaryPressed) State.Count++; }");
Require(SkeletonDevelopmentSafety.IsSafe(safeStep, safeRules), "guarded primitive state step safety");
Require(!SkeletonDevelopmentSafety.IsSafe(safeStep.Replace("State.Count++", "System.IO.File.Delete(\"x\")"), safeRules), "step side effect rejected");
Require(!SkeletonDevelopmentSafety.IsSafe(safeStep.Replace("State.Count++", "State.Count += System.Environment.TickCount"), safeRules), "step external read rejected");
Require(!SkeletonDevelopmentSafety.IsSafe(safeRules.Replace("hud.Add(\"Edit GameRules.cs to create your game.\")", "hud.Add(System.IO.File.ReadAllText(\"x\"))"), safeRules), "side effect rejected");
Require(!SkeletonDevelopmentSafety.IsSafe(safeRules.Replace("public void Step(in Input input) { }", "public void Step(in Input input) { throw new System.Exception(); }"), safeRules), "throwing step rejected");
Require(!SkeletonDevelopmentSafety.IsSafe(safeRules.Replace("class StateData { }", "class StateData { public int Count { get { throw new System.Exception(); } set { } } }"), safeRules), "state getter rejected");
Require(!SkeletonDevelopmentSafety.IsSafe(safeRules + "\npublic class StateData {}", safeRules), "duplicate type rejected");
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
using (var methodGroup = new DevelopmentDelta("MethodGroupProbe", Source("public class Rule { public int F(int x) => x; public int Step(int x) => F(x); }"), references))
{
    var update = methodGroup.Prepare(Source("public class Rule { public int F(int x) => x; public int Step(int x) { System.Func<int,int> f = F; return f(x); } }"));
    Require(update.Classification == "assembly-swap-required" && update.Image.Length > 0, "method group fallback");
}
string closureSource = "public class Rule { public int Value = 10; public int Step(int x) { System.Func<int,int> f = y => y * 2; return Value + f(x); } }";
var closure = module.Prepare(Source(closureSource));
Require(closure.Classification == "assembly-swap-required" && closure.Image.Length > 0, "closure fallback");
using (var closureOwner = new DevelopmentDelta("ClosureFullCandidateProbe", Source(closureSource), references))
{
    object value = Activator.CreateInstance(closureOwner.Assembly.GetType("Rule")!)!;
    Require((int)value.GetType().GetMethod("Step")!.Invoke(value, [2])! == 14, "closure candidate execution");
}
using (var getter = new DevelopmentDelta("ExpressionGetterDeltaProbe", Source("public class Rule { public int Value => 1; public int this[int i] => i + 1; }"), references))
{
    var type = getter.Assembly.GetType("Rule")!; object value = Activator.CreateInstance(type)!;
    var prepared = getter.Prepare(Source("public class Rule { public int Value => 2; public int this[int i] => i + 2; }"));
    Require(prepared.Classification == "method-body", "expression getter classification");
    getter.CommitMethod(prepared);
    Require((int)type.GetProperty("Value")!.GetValue(value)! == 2 && (int)type.GetProperty("Item")!.GetValue(value, [3])! == 5, "expression getter execution");
}
using (var bodies = new DevelopmentDelta("OtherBodiesDeltaProbe", Source("public class Rule { int value; public Rule() { value = 1; } public int Value { get { return value; } } }"), references))
{
    var type = bodies.Assembly.GetType("Rule")!;
    object before = Activator.CreateInstance(type)!;
    var prepared = bodies.Prepare(Source("public class Rule { int value; public Rule() { value = 2; } public int Value { get { return value + 3; } } }"));
    Require(prepared.Classification == "method-body", "constructor and accessor classification");
    bodies.CommitMethod(prepared);
    object after = Activator.CreateInstance(type)!;
    Require((int)type.GetProperty("Value")!.GetValue(before)! == 4 && (int)type.GetProperty("Value")!.GetValue(after)! == 5, "constructor and accessor execution");
}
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
using (var multi = new DevelopmentDelta("MultiFileDeltaProbe", new Dictionary<string, string>
{
    ["A.cs"] = "public class A { public int Run() => B.Value(); }",
    ["B.cs"] = "public static class B { public static int Value() => 1; }"
}, references))
{
    object value = Activator.CreateInstance(multi.Assembly.GetType("A")!)!;
    var run = value.GetType().GetMethod("Run")!;
    var bChanged = new Dictionary<string, string> { ["A.cs"] = "public class A { public int Run() => B.Value(); }", ["B.cs"] = "public static class B { public static int Value() => 2; }" };
    var first = multi.Prepare(bChanged);
    Require(first.Classification == "method-body", "multi-file second tree classification");
    multi.CommitMethod(first);
    Require((int)run.Invoke(value, null)! == 2, "multi-file second tree applied");
    var aChanged = new Dictionary<string, string>(bChanged) { ["A.cs"] = "public class A { public int Run() => B.Value() + 3; }" };
    var second = multi.Prepare(aChanged);
    Require(second.Classification == "method-body", "multi-file first tree classification");
    multi.CommitMethod(second);
    Require((int)run.Invoke(value, null)! == 5, "multi-file first tree applied");
    var invalid = new Dictionary<string, string>(aChanged) { ["B.cs"] = "public static class B { public static int Value() => ; }" };
    Require(multi.Prepare(invalid).Classification == "compile-failed" && (int)run.Invoke(value, null)! == 5, "multi-file rejected candidate retains generation");
}
var retired = Enumerable.Range(0, 20).Select(i => Retirement.Create(i, original, references)).ToArray();
var failedGeneration = Retirement.QuarantineAfterException(original, references);
var isolatedFailure = Retirement.RestoreSeparateOwner(references);
var swapRetirements = Retirement.CandidateSwap(references);
for (int i = 0; i < 20 && retired.Any(w => w.IsAlive); i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
Require(retired.All(w => !w.IsAlive), "collectible contexts retained");
for (int i = 0; i < 20 && failedGeneration.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
Require(!failedGeneration.IsAlive, "quarantined context retained");
for (int i = 0; i < 20 && isolatedFailure.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
Require(!isolatedFailure.IsAlive, "failed isolated generation retained");
for (int i = 0; i < 20 && swapRetirements.Any(w => w.IsAlive); i++) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
Require(swapRetirements.All(w => !w.IsAlive), "candidate contexts retained");
Console.WriteLine("DELTA_PROBE_PASS");

static class Retirement
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static WeakReference[] CandidateSwap(string[] references)
    {
        const string original = "public class Rule : IDevProbeRule { public int State { get; set; } public int Step() => ++State; }";
        const string replacement = "public class Rule : IDevProbeRule { public int Extra; public int State { get; set; } public int Step() => State += 2; }";
        const string incompatible = "public class Rule { public int State { get; set; } }";
        var refs = references.Append(typeof(IDevProbeRule).Assembly.Location).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var source = new Dictionary<string, string> { ["GameRules.cs"] = original };
        using var compiler = new DevelopmentDelta("SwapFixture", source, refs);
        var accepted = (IDevProbeRule)Activator.CreateInstance(compiler.Assembly.GetType("Rule")!)!;
        accepted.State = 11;
        var rejected = compiler.Prepare(new Dictionary<string, string> { ["GameRules.cs"] = incompatible });
        using var rejectedOwner = new DevelopmentAssemblyCandidate(rejected.Image, rejected.Symbols, [typeof(IDevProbeRule).Assembly]);
        if (Activator.CreateInstance(rejectedOwner.Assembly.GetType("Rule")!) is IDevProbeRule) throw new Exception("invalid contract accepted");
        if (accepted.Step() != 12) throw new Exception("rejection mutated accepted owner");
        var prepared = compiler.Prepare(new Dictionary<string, string> { ["GameRules.cs"] = replacement });
        if (prepared.Classification != "assembly-swap-required") throw new Exception("swap classification");
        try { using var wrongContext = new DevelopmentAssemblyCandidate(prepared.Image, prepared.Symbols, [compiler.Assembly]); throw new Exception("candidate context shared"); }
        catch (ArgumentException e) when (e.Message == "GAME_DEV_SHARED_CONTEXT") { }
        using var unshared = new DevelopmentAssemblyCandidate(prepared.Image, prepared.Symbols, []);
        try { _ = unshared.Assembly.GetType("Rule", throwOnError: true); throw new Exception("unshared dependency accepted"); }
        catch (FileNotFoundException) { }
        catch (FileLoadException) { }
        if (accepted.Step() != 13) throw new Exception("dependency failure mutated accepted owner");
        using var candidate = new DevelopmentAssemblyCandidate(prepared.Image, prepared.Symbols, [typeof(IDevProbeRule).Assembly]);
        var next = (IDevProbeRule)Activator.CreateInstance(candidate.Assembly.GetType("Rule")!)!;
        next.State = accepted.State;
        if (next.Step() != 15 || accepted.State != 13) throw new Exception("candidate state isolation");
        return [rejectedOwner.ContextWeakReference, unshared.ContextWeakReference, candidate.ContextWeakReference];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static WeakReference RestoreSeparateOwner(string[] references)
    {
        const string source = "public class Rule { public int Tick; public int State; public bool Pending; public int Step() { Tick++; State += Pending ? 2 : 1; Pending = false; return State; } }";
        const string throws = "public class Rule { public int Tick; public int State; public bool Pending; public int Step() { Tick++; State += 100; throw new System.InvalidOperationException(); } }";
        using var accepted = new DevelopmentDelta("AcceptedBackup", new Dictionary<string, string> { ["GameRules.cs"] = source }, references);
        using var candidate = new DevelopmentDelta("CandidateForDelta", new Dictionary<string, string> { ["GameRules.cs"] = source }, references);
        var acceptedType = accepted.Assembly.GetType("Rule")!;
        var candidateType = candidate.Assembly.GetType("Rule")!;
        object old = Activator.CreateInstance(acceptedType)!;
        object next = Activator.CreateInstance(candidateType)!;
        foreach (var item in new[] { ("Tick", (object)7), ("State", (object)13), ("Pending", (object)true) })
        {
            acceptedType.GetField(item.Item1)!.SetValue(old, item.Item2);
            candidateType.GetField(item.Item1)!.SetValue(next, item.Item2);
        }
        var prepared = candidate.Prepare(new Dictionary<string, string> { ["GameRules.cs"] = throws });
        if (prepared.Classification != "method-body") throw new Exception("isolated throwing delta classification");
        candidate.CommitMethod(prepared);
        try { candidateType.GetMethod("Step")!.Invoke(next, null); throw new Exception("isolated exception missing"); }
        catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException) { candidate.Quarantine(); }
        if ((int)candidateType.GetField("State")!.GetValue(next)! != 113) throw new Exception("updated candidate did not mutate");
        if ((int)acceptedType.GetField("Tick")!.GetValue(old)! != 7 || (int)acceptedType.GetField("State")!.GetValue(old)! != 13 || !(bool)acceptedType.GetField("Pending")!.GetValue(old)!)
            throw new Exception("accepted checkpoint mutated");
        if ((int)acceptedType.GetMethod("Step")!.Invoke(old, null)! != 15 || (int)acceptedType.GetField("Tick")!.GetValue(old)! != 8 || (bool)acceptedType.GetField("Pending")!.GetValue(old)!)
            throw new Exception("accepted owner failed to continue");
        return candidate.ContextWeakReference;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static WeakReference QuarantineAfterException(string source, string[] references)
    {
        using var owner = new DevelopmentDelta("FailedDevDeltaProbe", new Dictionary<string, string> { ["GameRules.cs"] = source }, references);
        object value = Activator.CreateInstance(owner.Assembly.GetType("Rule")!)!;
        var step = value.GetType().GetMethod("Step")!;
        var candidate = owner.Prepare(new Dictionary<string, string> { ["GameRules.cs"] = "public class Rule { public int Value = 10; public int Step(int x) => throw new System.InvalidOperationException(); }" });
        if (candidate.Classification != "method-body") throw new Exception("throwing delta classification");
        owner.CommitMethod(candidate);
        try { _ = step.Invoke(value, [1]); throw new Exception("expected updated code to throw"); }
        catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException) { owner.Quarantine(); }
        try { _ = owner.Assembly; throw new Exception("quarantined assembly exposed"); }
        catch (InvalidOperationException e) when (e.Message == "GAME_DEV_DELTA_QUARANTINED") { }
        try { _ = owner.Prepare(new Dictionary<string, string> { ["GameRules.cs"] = source }); throw new Exception("quarantined prepare accepted"); }
        catch (InvalidOperationException e) when (e.Message == "GAME_DEV_DELTA_QUARANTINED") { }
        try { owner.CommitMethod(candidate); throw new Exception("quarantined commit accepted"); }
        catch (InvalidOperationException e) when (e.Message == "GAME_DEV_DELTA_QUARANTINED") { }
        return owner.ContextWeakReference;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static WeakReference Create(int index, string source, string[] references)
    {
        using var owner = new DevelopmentDelta("RetirementProbe" + index, new Dictionary<string, string> { ["GameRules.cs"] = source }, references);
        object value = Activator.CreateInstance(owner.Assembly.GetType("Rule")!)!;
        _ = value.GetType().GetMethod("Step")!.Invoke(value, [1]);
        return owner.ContextWeakReference;
    }
}

public interface IDevProbeRule
{
    int State { get; set; }
    int Step();
}
