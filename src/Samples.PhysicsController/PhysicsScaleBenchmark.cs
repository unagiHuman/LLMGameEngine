using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Samples.PhysicsController;

internal static class PhysicsScaleBenchmark
{
    private const long S = Fix64.Scale;
    private const int WarmTicks = 2, MeasuredTicks = 8;
    private readonly record struct TickSample(long Tick, double Milliseconds, long AllocatedBytes, string SaveSha256,
        int Events, int WarmContacts, int ContinuousImpacts, long PreparationRequests, long PreparationReuses, long PreparationBuilds);
    private sealed class CaseResult(string name)
    {
        internal readonly string Name = name;
        internal readonly List<TickSample> Samples = new(MeasuredTicks);
        internal bool Passed;
        internal string Stage = "create", FailureCode = "", FailureDetail = "", SnapshotMagic = "";
        internal string WarmSha256 = "", FinalSha256 = "";
        internal int WarmBytes, FinalBytes, DynamicBodies, FinalSleepingBodies;
    }

    public static int Run(string[] args)
    {
        string? Argument(string key) => args.SkipWhile(a => a != key).Skip(1).FirstOrDefault();
        string output = Argument("--output") ?? throw new ArgumentException("--output <new directory> required");
        if (Path.Exists(output)) throw new ArgumentException("new output required");
        Directory.CreateDirectory(output);
        int count = 64;
        var results = new List<CaseResult>();
        string? requestFailure = null;
        try
        {
            if (Argument("--count") is { } text && (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out count) || count is < 2 or > 256))
                throw new ArgumentException("--count must be 2..256; values above64 use explicit Test256");
            foreach (string name in new[] { "sparse-spheres", "same-x-static-boxes", "independent-box-plane", "independent-hull-plane", "sleeping-spheres" })
                results.Add(Measure(name, count, output));
        }
        catch (Exception e) { requestFailure = e.Message; }
        bool passed = requestFailure is null && results.Count == 5 && results.All(r => r.Passed);
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("status", passed ? "passed" : "failed");
            writer.WriteString("benchmark", "physics-scale-step-v1");
            writer.WriteNumber("processId", Environment.ProcessId);
            writer.WriteString("framework", RuntimeInformation.FrameworkDescription);
            writer.WriteString("tieredCompilation", Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") ?? "runtime-default");
            writer.WriteString("processArchitecture", RuntimeInformation.ProcessArchitecture.ToString());
            writer.WriteNumber("bodyCount", count);
            writer.WriteNumber("warmTicks", WarmTicks); writer.WriteNumber("measuredTicks", MeasuredTicks);
            writer.WriteNumber("stopwatchFrequency", Stopwatch.Frequency);
            writer.WriteString("measurement", "single-thread synchronous World.Step only; Save/hash/disk IO and inspection excluded");
            writer.WriteString("percentile", "nearest rank; eight samples are a short observation, not a tail-latency guarantee");
            writer.WriteString("allocation", "GC.GetAllocatedBytesForCurrentThread delta surrounding Step; cumulative allocation, not live memory");
            writer.WriteString("preparationCounters", "Step only; sampled before the following Save");
            writer.WriteString("dynamicsContract", RigidDynamicsWorld.ContractId);
            writer.WriteString("shapeContract", RigidShapeCollision.ContractId);
            writer.WriteString("hullContract", RigidDynamicsWorld.ConvexHullSweepContractId);
            writer.WriteString("activityContract", RigidDynamicsWorld.ActivityContractId);
            if (requestFailure is not null) writer.WriteString("requestFailure", requestFailure);
            writer.WriteStartArray("cases");
            foreach (var result in results) WriteCase(writer, result);
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return passed ? 0 : 1;
    }

    private static CaseResult Measure(string name, int count, string output)
    {
        var result = new CaseResult(name);
        try
        {
            var world = Create(name, count);
            result.DynamicBodies = world.Bodies.Count(b => !b.IsStatic);
            result.Stage = "warm";
            for (int i = 0; i < WarmTicks; i++) world.Step();
            var warm = world.Save();
            result.WarmSha256 = Hash(warm); result.WarmBytes = warm.Length;
            result.SnapshotMagic = System.Text.Encoding.ASCII.GetString(warm.AsSpan(0, 8));
            File.WriteAllBytes(Path.Combine(output, name + ".warm.physics"), warm);
            if (name == "sleeping-spheres" && world.SleepStates.Count(s => s.IsSleeping) != count)
                throw new InvalidOperationException("sleep fixture did not reach all-sleeping after warmup");
            result.Stage = "measure-step";
            for (int i = 0; i < MeasuredTicks; i++)
            {
                var beforePreparation = world.ContactPreparationStatistics;
                long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                var step = world.Step();
                long end = Stopwatch.GetTimestamp();
                long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
                var afterPreparation = world.ContactPreparationStatistics;
                result.Stage = "measure-save";
                var saved = world.Save();
                string hash = Hash(saved);
                result.Samples.Add(new(world.Tick, (end - start) * 1000d / Stopwatch.Frequency, allocated, hash,
                    step.Events.Length, step.WarmContactCount, step.ContinuousImpactCount,
                    afterPreparation.Requests-beforePreparation.Requests,
                    afterPreparation.Reuses-beforePreparation.Reuses,
                    afterPreparation.Builds-beforePreparation.Builds));
                result.Stage = "measure-step";
            }
            result.Stage = "final-save";
            var final = world.Save();
            result.FinalSha256 = Hash(final); result.FinalBytes = final.Length;
            result.FinalSleepingBodies = world.SleepStates.Count(s => s.IsSleeping);
            File.WriteAllBytes(Path.Combine(output, name + ".final.physics"), final);
            result.Stage = "complete"; result.Passed = true;
        }
        catch (Exception e)
        {
            result.FailureCode = e is RigidBodyException rigid ? rigid.Code : e.GetType().Name;
            result.FailureDetail = e.Message;
        }
        return result;
    }

    private static RigidDynamicsWorld Create(string name, int count)
    {
        var bodies = new ContactBody[count];
        RigidGeometry sphere = RigidGeometry.Sphere(S / 4), box = RigidGeometry.Box(new(S / 4, S / 4, S / 4));
        RigidGeometry? hull = name == "independent-hull-plane" ? RigidGeometry.ConvexHull(RigidConvexHull.Cook(
            Enumerable.Range(0, 8).Select(i => new PhysicsVector3((i & 1) == 0 ? -S / 4 : S / 4,
                (i & 2) == 0 ? -S / 4 : S / 4, (i & 4) == 0 ? -S / 4 : S / 4)))) : null;
        int width = checked((int)Math.Ceiling(Math.Sqrt(count)));
        for (int i = 0; i < count; i++)
        {
            var grid = new PhysicsVector3((i % width) * 2 * S, S / 4, (i / width) * 2 * S);
            var geometry = name == "independent-hull-plane" ? hull! : name is "same-x-static-boxes" or "independent-box-plane" ? box : sphere;
            var position = name == "same-x-static-boxes" ? new PhysicsVector3(0, S, 2L * i * S)
                : name == "sparse-spheres" ? grid + new PhysicsVector3(0, S, 0) : grid;
            var velocity = name == "sparse-spheres" ? new PhysicsVector3((i & 1) == 0 ? S / 8 : -S / 8, 0, (i & 2) == 0 ? S / 16 : -S / 16)
                : name == "same-x-static-boxes" && i == 0 ? new PhysicsVector3(S / 8, 0, 0) : default;
            bodies[i] = RigidShapeMassProperties.CreateBody((uint)i + 1, S, geometry, position, velocity,
                isStatic: name == "same-x-static-boxes" && i != 0);
        }
        bool floor = name is "independent-box-plane" or "independent-hull-plane" or "sleeping-spheres";
        return new(bodies, floor ? [new((uint)count + 1, PhysicsVector3.UnitY, 0)] : [],
            settings: new(floor ? new(0, -8 * S, 0) : default, WarmStart: true),
            sleep: name == "sleeping-spheres" ? new(QuietTicks: 1) : null,
            scaleProfile: count>64 ? RigidWorldScaleProfile.Test256 : null);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void WriteCase(Utf8JsonWriter writer, CaseResult result)
    {
        writer.WriteStartObject(); writer.WriteString("name", result.Name); writer.WriteBoolean("passed", result.Passed);
        writer.WriteString("stage", result.Stage); writer.WriteNumber("dynamicBodies", result.DynamicBodies);
        writer.WriteString("snapshotMagic", result.SnapshotMagic);
        writer.WriteString("warmSha256", result.WarmSha256); writer.WriteNumber("warmBytes", result.WarmBytes);
        writer.WriteString("finalSha256", result.FinalSha256); writer.WriteNumber("finalBytes", result.FinalBytes);
        writer.WriteNumber("finalSleepingBodies", result.FinalSleepingBodies);
        if (!result.Passed) { writer.WriteString("failureCode", result.FailureCode); writer.WriteString("failureDetail", result.FailureDetail); }
        if (result.Samples.Count != 0)
        {
            var values = result.Samples.Select(s => s.Milliseconds).Order().ToArray();
            double median = values.Length % 2 == 0 ? (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2 : values[values.Length / 2];
            writer.WriteNumber("meanStepMs", values.Average()); writer.WriteNumber("medianStepMs", median);
            writer.WriteNumber("p95StepMs", values[(int)Math.Ceiling(.95 * values.Length) - 1]); writer.WriteNumber("maxStepMs", values[^1]);
            writer.WriteNumber("totalStepAllocatedBytes", result.Samples.Sum(s => s.AllocatedBytes));
            writer.WriteNumber("meanStepAllocatedBytes", result.Samples.Average(s => (double)s.AllocatedBytes));
        }
        writer.WriteStartArray("ticks");
        foreach (var sample in result.Samples)
        {
            writer.WriteStartObject(); writer.WriteNumber("tick", sample.Tick); writer.WriteNumber("stepMs", sample.Milliseconds);
            writer.WriteNumber("allocatedBytes", sample.AllocatedBytes); writer.WriteString("saveSha256", sample.SaveSha256);
            writer.WriteNumber("events", sample.Events); writer.WriteNumber("warmContacts", sample.WarmContacts);
            writer.WriteNumber("continuousImpacts", sample.ContinuousImpacts);
            writer.WriteNumber("preparationRequests", sample.PreparationRequests);
            writer.WriteNumber("preparationReuses", sample.PreparationReuses);
            writer.WriteNumber("preparationBuilds", sample.PreparationBuilds); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject();
    }
}
