using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;

internal sealed record RiceCandidate50Case(string Name, string Trace);
internal sealed record RiceCandidate50Report(bool Passed, int TreeCases, int EarlyCases, int NormalRowBytes,
    RiceCandidate50Case[] Cases, string[] Failures);
[JsonSerializable(typeof(RiceCandidate50Report))]
internal partial class RiceCandidate50Json : JsonSerializerContext { }

internal static partial class Program
{
    private static int RunCandidates50Fixtures(string output)
    {
        const BindingFlags access = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var type = typeof(RiceGrainWorld);
        var boxType = type.GetNestedType("GrainSweepBox", BindingFlags.NonPublic)!;
        var nodeType = type.GetNestedType("AdaptiveCoverageNode", BindingFlags.NonPublic)!;
        var pairType = type.GetNestedType("AdaptivePairSlot", BindingFlags.NonPublic)!;
        var contactType = typeof(GrainPersistentContact);
        var cases = new List<RiceCandidate50Case>(); var failures = new List<string>();
        int treeCases = 0, earlyCases = 0;
        FieldInfo Field(string name) => type.GetField(name, access)!;
        object Get(RiceGrainWorld w, string name) => Field(name).GetValue(w)!;
        void Set(RiceGrainWorld w, string name, object value) => Field(name).SetValue(w, value);
        object? Call(RiceGrainWorld w, string name, params object[] args) => type.GetMethod(name, access)!.Invoke(w, args);
        static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        void Check(bool value, string label) { if (!value && failures.Count < 40) failures.Add(label); }
        void Member([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type recordType, object value, string name, object data) => recordType.GetField(name, access)!.SetValue(value, data);
        object Read([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)] Type recordType, object value, string name) => recordType.GetField(name, access)!.GetValue(value)!;
        void Box(Array boxes, int i, GrainVector low, GrainVector high)
        {
            object box = boxes.GetValue(i)!; Member(boxType, box, "Minimum", low); Member(boxType, box, "Maximum", high); boxes.SetValue(box, i);
        }
        foreach (int count in new[] { 1, 2, 3, 17, 64, 1000 })
        foreach (int pattern in new[] { 0, 1, 2 })
        foreach (bool refit in new[] { false, true })
        {
            var world = new RiceGrainWorld(count, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50);
            var boxes = (Array)Get(world, "adaptiveCoverageDomains");
            var order = (int[])Get(world, "sphereSweepOrder");
            for (int i = 0; i < count; i++)
            {
                order[i] = i;
                long x = pattern == 0 ? i * 50000L : pattern == 1 ? 0 : i % 11 * 10000L;
                long y = pattern == 2 ? i % 7 * 7000L : 0;
                Box(boxes, i, new(x, y, 0), new(x + 12000, y + 12000, 12000));
            }
            Call(world, "BuildAdaptiveCoverageTree");
            Check((int)Get(world, "adaptiveCoverageTreeCount") == 2 * count - 1, "tree-count");
            var tree = (Array)Get(world, "adaptiveCoverageTree");
            int[] leafBodies = tree.Cast<object>().Select(n => (int)Read(nodeType, n, "Body")).Where(b => b >= 0).Order().ToArray();
            Check(leafBodies.SequenceEqual(Enumerable.Range(0, count)), "tree-distinct-leaf-roster");
            if (refit)
            {
                Box(boxes, 0, new(-100000, -100000, -100000), new(60000000, 100000, 100000));
                Call(world, "RefitAdaptiveCoverageLeaf", 0);
            }
            foreach (int capacity in new[] { 0, 1, 7, 32768 })
            {
                Set(world, "pairs", new (int, int)[capacity]); Set(world, "pairCount", 0);
                Array.Clear((Array)Get(world, "sphereSweepMembers"));
                foreach (string field in new[] { "adaptiveCoverageNodeVisits", "adaptiveCoverageLeafVisits", "adaptiveCoveragePairTests" }) Set(world, field, 0L);
                var trace = new StringBuilder(); bool refused = false;
                foreach (int body in new[] { 0, count / 2, count - 1 }.Distinct())
                {
                    object[] args = [body, false]; bool ok = (bool)Call(world, "QueryAdaptiveCoverageDomain", args)!;
                    trace.Append($"{body}:{ok}:{args[1]}|");
                    if (!ok) { refused = true; break; }
                }
                int pairs = (int)Get(world, "pairCount"); var roster = ((int, int)[])Get(world, "pairs");
                if (pattern == 1 && count >= 17 && capacity == 7) Check(pairs == 7 && refused, "tree-capacity-prefix-seven");
                foreach (var (a, b) in roster.Take(pairs)) trace.Append($"{a},{b};");
                foreach (string field in new[] { "adaptiveCoverageNodeVisits", "adaptiveCoverageLeafVisits", "adaptiveCoveragePairTests" }) trace.Append($"|{Get(world, field)}");
                cases.Add(new($"tree-{count}-{pattern}-{refit}-{capacity}", Hash(trace.ToString()))); treeCases++;
            }
        }

        foreach (int scenario in Enumerable.Range(0, 22))
        {
            var world = new RiceGrainWorld(2, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50);
            Call(world, "BeginPersistentContacts"); Call(world, "BeginAdaptivePairFrontier", true);
            var positions = (GrainVector[])Get(world, "candidatePosition"); var axes = (GrainVector[])Get(world, "candidateAxis");
            var velocities = (GrainVector[])Get(world, "candidateVelocity");
            positions[0] = default; positions[1] = scenario == 8 ? new(40000, 0, 0) : scenario == 9 ? new(19000, 0, 0) : new(22000, 14000, 0);
            axes[0] = axes[1] = GrainVector.UnitZ;
            long d = scenario switch { 1 => 0, 2 => 20, 3 => 1311, 4 => 65536, 17 => -1, 18 => long.MaxValue, _ => 1310 };
            if (scenario == 10) velocities[0] = new(-(1L << 25), 0, 0);
            if (scenario == 11) velocities[1] = new((1L << 25) - 1, 0, 0);
            if (scenario == 12) velocities[1] = new(1L << 25, 0, 0);
            if (scenario == 13) velocities[0] = new(-(1L << 25) - 1, 0, 0);
            if (scenario == 14) velocities[0] = new(long.MinValue, 0, 0);
            if (scenario == 15) velocities[1] = new(long.MaxValue, 0, 0);
            if (scenario == 16 || scenario == 18) velocities[1] = new(1000, -2000, 3000);
            if (scenario == 20) velocities[0] = new(0, -(1L << 25), 0);
            if (scenario == 21) velocities[1] = new(0, 0, 1L << 25);
            var rows = (Array)Get(world, "workingPersistentContacts"); object contact = rows.GetValue(0)!;
            Member(contactType, contact, "A", 0); Member(contactType, contact, "B", 1); Member(contactType, contact, "Normal", GrainVector.UnitX);
            Member(contactType, contact, "AxisA", GrainVector.UnitZ); Member(contactType, contact, "AxisB", GrainVector.UnitZ);
            Member(contactType, contact, "PositionA", default(GrainVector));
            Member(contactType, contact, "PositionB", scenario == 5 ? positions[1] + new GrainVector(3000, 0, 0) : scenario == 19 ? new(long.MinValue, 0, 0) : positions[1]);
            int slot = (int)Call(world, "StorePersistent", contact)!;
            var pairRows = (Array)Get(world, "adaptivePairSlots"); object pair = pairRows.GetValue(0)!;
            Member(pairType, pair, "A", 0); Member(pairType, pair, "B", 1); Member(pairType, pair, "ActiveIndex", -1);
            Member(pairType, pair, "ContactSlot", scenario == 6 ? -2 : scenario == 7 ? -1 : slot);
            pairRows.SetValue(pair, 0); Set(world, "adaptivePairCount", 1); Set(world, "adaptiveDiscoveryStep", new GrainScalar(d));
            var guard = type.GetMethod("AdaptiveWarmPredictionArithmeticSafe", access);
            if (guard is not null)
            {
                const long limit = 1L << 25;
                bool expected = d >= 0 && d <= 65536 && velocities.All(v => v.XRaw >= -limit && v.XRaw < limit && v.YRaw >= -limit && v.YRaw < limit && v.ZRaw >= -limit && v.ZRaw < limit);
                Check((bool)guard.Invoke(world, [0, 1])! == expected, "early-range-" + scenario);
            }
            object[] arguments = [0, 0]; string error = "none";
            try { Call(world, "RecheckAdaptivePair", arguments); }
            catch (TargetInvocationException e) { error = e.InnerException!.GetType().Name; }
            pair = pairRows.GetValue(0)!;
            string data = error + ":" + arguments[1];
            foreach (string field in new[] { "State", "ContactSlot", "ActiveIndex", "Margin", "ExpiryA", "ExpiryB" }) data += ":" + Read(pairType, pair, field);
            foreach (string field in new[] { "adaptiveActiveCount", "activePersistentCount", "workingPersistentContactCount", "adaptivePairRechecks", "reusedManifolds", "manifoldRefreshes", "adaptiveNegativeProofReuses" }) data += ":" + Get(world, field);
            cases.Add(new("early-" + scenario, Hash(data))); earlyCases++;
            if (scenario <= 4) Check(error == "none" && (int)Get(world, "reusedManifolds") == 1, "early-warm-hit-" + scenario);
            if (scenario is 14 or 15 or 18 or 19) Check(error == nameof(OverflowException), "early-overflow-" + scenario);
        }
        var sized = new RiceGrainWorld(1, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50);
        sized.Step(); int size = sized.LastAdaptiveGeometryWork.NormalRowBytes;
        Check(size is 64 or 88, "normal-row-size");
        var result = new RiceCandidate50Report(failures.Count == 0, treeCases, earlyCases, size, cases.ToArray(), failures.ToArray());
        File.WriteAllText(Path.Combine(output, "candidates50-fixtures.json"), JsonSerializer.Serialize(result, RiceCandidate50Json.Default.RiceCandidate50Report));
        Console.WriteLine($"candidates50 fixtures {result.Passed} tree={treeCases} early={earlyCases} row={size}");
        return result.Passed ? 0 : 1;
    }
}
