using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics;
using Engine.Physics.Grains;
using Engine.Core.Numerics.Prototypes;

internal sealed record RiceCostWindow(string Phase, int Ticks, double MeanMilliseconds, double P50Milliseconds,
    double P95Milliseconds, double MaximumMilliseconds, int OverBudgetTicks, double AllocatedBytesPerTick);
internal sealed record RiceProbeResult(string Contract, int Grains, long Tick, string? Failure, RiceCostWindow[] Windows,
    double MaximumPairPenetrationMillimetres, double MaximumBowlPenetrationMillimetres, int MaximumContacts,
    int MaximumPairs, int MaximumSubsteps, int MaximumPositionIterations, int RetryTicks,
    int MaximumAirborneGrains, int MaximumEscapedGrains, bool? ReplayExact, bool? LoadExact,
    double OracleMaximumPairMillimetres, double OracleMaximumBowlMillimetres, string SaveSha256, int SaveBytes,
    int ReplayTicks = 0, int LoadSuffixTicks = 0, bool? NegativeAndCopyChecks = null);
[JsonSerializable(typeof(RiceProbeResult))]
internal partial class RiceJson : JsonSerializerContext { }

internal static class Program
{
    private static double Float(long raw) => (double)raw / Fix64.Scale;
    private static Vector3 Vector(PhysicsVector3 v) => new((float)Float(v.XRaw), (float)Float(v.YRaw), (float)Float(v.ZRaw));
    private static int Main(string[] args)
    {
        int Read(string key, int fallback) { int i = Array.IndexOf(args, key); return i < 0 ? fallback : int.Parse(args[i + 1]); }
        int count = Read("--grains", 256), ticks = Read("--ticks", 384);
        int outputIndex = Array.IndexOf(args, "--output");
        string output = outputIndex < 0 ? "artifacts/physics-rice/probe-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") : args[outputIndex + 1];
        if (Directory.Exists(output) || ticks is < 1 or > 4096) throw new ArgumentException("New output and 1..4096 ticks required.");
        Directory.CreateDirectory(output);
        bool identity = args.Contains("--identity"), moving = !args.Contains("--static");
        var world = new RiceGrainWorld(count); var replay = identity ? new RiceGrainWorld(count) : null;
        RiceGrainWorld? loaded = null; bool replayExact = true, loadExact = true; int replayTicks = 0, loadTicks = 0;
        var timings = new List<double>(); var allocations = new List<long>();
        long maxPair = 0, maxBowl = 0; int maxContacts = 0, maxPairs = 0, maxSteps = 0, maxIterations = 0, retries = 0, maxAirborne = 0, maxEscaped = 0;
        double oraclePair = 0, oracleBowl = 0; string? failure = null;
        for (int i = 0; i < ticks; i++)
        {
            bool toss = moving && i is 128 or 256;
            long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            try { world.Step(toss); }
            catch (Exception e) { failure = e.Message; break; }
            timings.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            allocations.Add(GC.GetAllocatedBytesForCurrentThread() - allocated);
            var s = world.LastStatistics; maxPair = Math.Max(maxPair, s.MaximumPairPenetrationRaw); maxBowl = Math.Max(maxBowl, s.MaximumBowlPenetrationRaw);
            maxContacts = Math.Max(maxContacts, s.Contacts); maxPairs = Math.Max(maxPairs, s.CandidatePairs); maxSteps = Math.Max(maxSteps, s.Substeps);
            maxIterations = Math.Max(maxIterations, s.PositionIterations); if (s.RetryCount != 0) retries++;
            maxAirborne = Math.Max(maxAirborne, s.AirborneGrains); maxEscaped = Math.Max(maxEscaped, s.EscapedGrains);
            if (i == 127) File.WriteAllBytes(Path.Combine(output, "before-toss.rice.bin"), world.Save());
            if (identity)
            {
                if (i < 16) { replay!.Step(toss); replayExact &= world.Save().AsSpan().SequenceEqual(replay.Save()); replayTicks++; }
                if (i == 127) loaded = RiceGrainWorld.Load(world.Save());
                else if (loaded is not null && loadTicks < 32) { loaded.Step(toss); loadExact &= world.Save().AsSpan().SequenceEqual(loaded.Save()); loadTicks++; }
            }
            // Independent exhaustive geometric read, outside timed Step. No production grid or closest helper.
            if (i % 32 == 31 || i == ticks - 1)
            {
                var oracle = Oracle(world); oraclePair = Math.Max(oraclePair, oracle.Pair); oracleBowl = Math.Max(oracleBowl, oracle.Bowl);
                if (oracle.Pair > .2501 || oracle.Bowl > .2501) { failure = "RICE_ORACLE_RESIDUAL"; break; }
            }
        }
        RiceCostWindow Window(string phase, int first, int end)
        {
            int length = Math.Max(0, Math.Min(end, timings.Count) - first);
            var values = timings.Skip(first).Take(length).Order().ToArray();
            return new(phase, length, values.Length == 0 ? 0 : values.Average(), values.Length == 0 ? 0 : values[(values.Length - 1) / 2],
                values.Length == 0 ? 0 : values[(int)((values.Length - 1) * .95)], values.Length == 0 ? 0 : values[^1],
                values.Count(t => t > 15.625), length == 0 ? 0 : allocations.Skip(first).Take(length).Average());
        }
        byte[] save = world.Save();
        File.WriteAllBytes(Path.Combine(output, "final.rice.bin"), save);
        var result = new RiceProbeResult(RiceGrainWorld.ContractId, count, world.Tick, failure,
            [Window("cold-drop", 0, 32), Window("pile", 32, 128), Window("toss-landing", 128, ticks)],
            Float(maxPair) * 10, Float(maxBowl) * 10, maxContacts, maxPairs, maxSteps, maxIterations, retries, maxAirborne, maxEscaped,
            identity ? replayExact : null, identity && loadTicks > 0 ? loadExact : null, oraclePair, oracleBowl,
            Convert.ToHexStringLower(SHA256.HashData(save)), save.Length, replayTicks, loadTicks, identity ? Sanity() : null);
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(result, RiceJson.Default.RiceProbeResult));
        Console.WriteLine(JsonSerializer.Serialize(result, RiceJson.Default.RiceProbeResult));
        return failure is null && (!identity || replayExact && loadExact && result.NegativeAndCopyChecks == true) ? 0 : 1;
    }

    private static bool Sanity()
    {
        var w = new RiceGrainWorld(2); byte[] before = w.Save(); var copy = w.Grains; copy[0] = default;
        bool success = w.Save().AsSpan().SequenceEqual(before) && RiceGrainWorld.Load(before).Save().AsSpan().SequenceEqual(before);
        byte[] invalidAxis = (byte[])before.Clone(); Array.Clear(invalidAxis, 28 + 24, 24);
        try { RiceGrainWorld.Load(invalidAxis); success = false; } catch (RigidBodyException) { }
        try { RiceGrainWorld.Load([..before, 0]); success = false; } catch (RigidBodyException) { }
        // Valid decoded speed, refused sweep budget: publication must retain complete authority.
        byte[] speed = (byte[])before.Clone(); BitConverter.GetBytes(399L * 65536).CopyTo(speed, 28 + 48);
        var refused = RiceGrainWorld.Load(speed); var state = refused.Save(); var stats = refused.LastStatistics;
        try { refused.Step(true); success = false; } catch (RigidBodyException e) { success &= e.Message == "RICE_SWEEP_SPEED"; }
        success &= refused.Save().AsSpan().SequenceEqual(state) && refused.LastStatistics == stats;
        // Late candidate capacity refusal after integration, without publishing the proposed toss.
        byte[] overlap = new RiceGrainWorld(1000).Save();
        for (int i = 0; i < 1000; i++) Array.Clear(overlap, 28 + i * 96, 24);
        refused = RiceGrainWorld.Load(overlap); state = refused.Save();
        try { refused.Step(true); success = false; } catch (RigidBodyException e) { success &= e.Message == "RICE_PAIR_COUNT"; }
        return success && refused.Save().AsSpan().SequenceEqual(state) && refused.Tick == 0;
    }

    // Scalar double closest-segment oracle. millimetre outputs, rendering values never return to simulation.
    private static (double Pair, double Bowl) Oracle(RiceGrainWorld world)
    {
        var grains = world.Grains; double maximum = 0, wall = 0;
        float half = (float)Float(world.HalfSegmentRaw), radius = (float)Float(world.RadiusRaw);
        for (int i = 0; i < grains.Length; i++)
        {
            var p = Vector(grains[i].Position); var a = Vector(grains[i].Axis) * half;
            for (int j = i + 1; j < grains.Length; j++)
            {
                var q = Vector(grains[j].Position);
                if ((q - p).LengthSquared() > .26f) continue;
                var b = Vector(grains[j].Axis) * half;
                maximum = Math.Max(maximum, (2 * radius - SegmentDistance(p - a, p + a, q - b, q + b)) * 10);
            }
            var bowl = world.Bowl; var orientation = bowl.Orientation;
            var qinverse = Quaternion.Conjugate(new((float)Float(orientation.XRaw), (float)Float(orientation.YRaw), (float)Float(orientation.ZRaw), (float)Float(orientation.WRaw)));
            foreach (var end in new[] { p - a, p + a })
            {
                var local = Vector3.Transform(end - Vector(bowl.Position), qinverse);
                if (local.Y > Float(world.BowlDepthRaw)) continue;
                double distance = (local - new Vector3(0, (float)Float(world.BowlRadiusRaw), 0)).Length();
                if (distance > Float(world.BowlRadiusRaw) + 3 * radius) continue;
                wall = Math.Max(wall, (distance - Float(world.BowlRadiusRaw) + radius) * 10);
            }
            wall = Math.Max(wall, (-4 - (p.Y - Math.Abs(a.Y) - radius)) * 10);
        }
        return (maximum, wall);
    }
    private static double SegmentDistance(Vector3 p, Vector3 pe, Vector3 q, Vector3 qe)
    {
        var d = pe - p; var e = qe - q; var r = p - q;
        double dd = Dot(d, d), ee = Dot(e, e), de = Dot(d, e), dr = Dot(d, r), er = Dot(e, r), det = dd * ee - de * de;
        double s = det > 1e-14 ? Math.Clamp((de * er - dr * ee) / det, 0, 1) : 0;
        double t = (de * s + er) / ee;
        if (t < 0) { t = 0; s = Math.Clamp(-dr / dd, 0, 1); }
        else if (t > 1) { t = 1; s = Math.Clamp((de - dr) / dd, 0, 1); }
        double x = r.X + d.X * s - e.X * t, y = r.Y + d.Y * s - e.Y * t, z = r.Z + d.Z * s - e.Z * t;
        return Math.Sqrt(x * x + y * y + z * z);
    }
    private static double Dot(Vector3 a, Vector3 b) => (double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z;
}
