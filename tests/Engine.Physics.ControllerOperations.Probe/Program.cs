using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;
using Samples.PhysicsMutableController;

namespace Engine.Physics.ControllerOperations.Probe;

internal sealed record OperationSample(string Case, string Operation, int TickIndex,
    long TickBefore, long TickAfter, double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2);
internal sealed record OperationSummary(string Operation, int Samples, double P50Milliseconds,
    double P95Milliseconds, double MeanMilliseconds, double MaximumMilliseconds, long TotalAllocatedBytes);
internal sealed record CaseResult(string Case, long StartTick, long EndTick, double SetupMilliseconds,
    string InitialSaveSha256, string FinalSaveSha256, string CommandsSha256, string StatesSha256,
    string EventsSha256, int Ticks, OperationSummary[] Operations);
internal sealed record ProbeReport(string Status, string? Failure, int ProcessId, string Runtime,
    int InputBytes, string InputSha256, string ClockScope, string AllocationScope,
    string PercentileMethod, string SamplingLimit, CaseResult[] Cases, OperationSample[] Samples);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ProbeReport))]
internal partial class ProbeJson : JsonSerializerContext;

internal static class Program
{
    private const int TickCount = 64;
    private const string FixedInputHash = "50d9f8b1c82817b4ad9e85134ab76281ce3c2d436d749138743782106d25c9d3";
    private static readonly List<OperationSample> Samples = [];
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static long Logic(long before, long delta) => checked(before + delta);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Raw(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static T Measure<T>(string name, string operation, int index, long beforeTick,
        long afterTick, Func<T> action)
    {
        long allocatedBefore = GC.GetTotalAllocatedBytes(true);
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long started = Stopwatch.GetTimestamp();
        T result = action();
        long ended = Stopwatch.GetTimestamp();
        long allocated = GC.GetTotalAllocatedBytes(true) - allocatedBefore;
        Samples.Add(new(name, operation, index, beforeTick, afterTick,
            Stopwatch.GetElapsedTime(started, ended).TotalMilliseconds, allocated,
            GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2));
        return result;
    }

    public static int Main(string[] args)
    {
        string? savePath = null, output = null, failure = null;
        string selectedCase = "both";
        byte[] input = [];
        List<CaseResult> cases = [];
        try
        {
            for (int i = 0; i < args.Length; i++)
                switch (args[i])
                {
                    case "--save": savePath = Path.GetFullPath(args[++i]); break;
                    case "--output": output = Path.GetFullPath(args[++i]); break;
                    case "--case": selectedCase = args[++i]; break;
                    default: throw new ArgumentException(args[i]);
                }
            if (savePath is null || output is null || Path.Exists(output) || selectedCase is not ("both" or "ground" or "stage"))
                throw new ArgumentException("Use --save <fixed109820.devhost> --output <new> [--case both|ground|stage].");
            Directory.CreateDirectory(output);
            input = File.ReadAllBytes(savePath);
            if (input.Length != 109820 || Hash(input) != FixedInputHash)
                throw new InvalidDataException("OPERATIONS_FIXED_INPUT");
            var control = DevelopmentOwner.ControlOf(input);
            if (control.Profile != PhysicsMutableControllerGame.ProfileId || control.Branches.Length != 1 ||
                control.Branches[0].Commands.Length != 457 ||
                !control.Branches[0].Source.Contains("checked(stateRaw + deltaRaw);", StringComparison.Ordinal))
                throw new InvalidDataException("OPERATIONS_FIXED_LOGIC");
            string source = control.Branches[0].Source;

            if (selectedCase is "both" or "ground")
                cases.Add(RunCase("ground", output, source, input));
            if (selectedCase is "both" or "stage")
                cases.Add(RunCase("stage", output, source, input));
        }
        catch (Exception error)
        {
            failure = error.ToString();
            Console.Error.WriteLine(failure);
        }
        if (output is not null && Directory.Exists(output))
        {
            WriteTimingRows(Path.Combine(output, "operation-samples.tsv"));
            var report = new ProbeReport(failure is null ? "passed" : "failed", failure,
                Environment.ProcessId, RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
                input.Length, Hash(input),
                "CPU only: DevelopmentOwner.Prepare(input/step) includes production owned Game Copy/Fork, Execute and canonical Save. Public owned Game getter plus Game.Observe and DevelopmentOwner.Save have separate intervals. Setup strict Load, command construction, hash/event serialization and disk writes are outside operation intervals. No GPU, wire or UI.",
                "Whole-process cumulative managed allocation differences; not peak memory, retained memory, GPU memory or an isolated allocator. Counter snapshots and delegate construction lie outside elapsed intervals.",
                "Nearest rank: sorted samples[ceil(p * count) - 1], p50=0.50 and p95=0.95.",
                "One serial pass of 64 ticks per case; no discarded samples or unreported operation warmup. Initial JIT and GC can appear in samples. Default order is ground then stage, so stage shares prior process warmup. Use identical case/order/input/commands and runtime for before/after; this is not general tail latency or Console response time.",
                cases.ToArray(), Samples.ToArray());
            File.WriteAllBytes(Path.Combine(output, "report.json"), JsonSerializer.SerializeToUtf8Bytes(report, ProbeJson.Default.ProbeReport));
        }
        return failure is null ? 0 : 1;
    }

    private static CaseResult RunCase(string name, string output, string source, byte[] input)
    {
        string directory = Path.Combine(output, name);
        Directory.CreateDirectory(directory);
        long setupStart = Stopwatch.GetTimestamp();
        // The long stage history is loaded exactly once for setup, outside every operation interval.
        var owner = name == "stage"
            ? DevelopmentOwner.Load(input, new PhysicsMutableControllerGame(), Logic)
            : new DevelopmentOwner(new PhysicsMutableControllerGame(), source);
        byte[] initial = owner.Save();
        var initialGame = (PhysicsMutableControllerGame)owner.Game;
        var initialObservation = initialGame.Observe();
        long startTick = initialObservation.Tick;
        if (name == "stage" && (startTick != 228 || initialObservation.State.StepProgress is null ||
                initialObservation.StepTarget is null || !initial.AsSpan().SequenceEqual(input)))
            throw new InvalidDataException("OPERATIONS_STAGE_SETUP");
        if (name == "ground" && (startTick != 0 || !initialObservation.State.Grounded || initialObservation.State.StepProgress is not null))
            throw new InvalidDataException("OPERATIONS_GROUND_SETUP");
        double setupMilliseconds = Stopwatch.GetElapsedTime(setupStart).TotalMilliseconds;
        File.WriteAllBytes(Path.Combine(directory, "initial.devhost"), initial);

        var inputCommand = new DevelopmentCommand("input", [Raw(MutableControllerScene.S / 256), "0", "0", "false"]);
        var stepCommand = new DevelopmentCommand("step", []);
        List<string> commandRows = ["index\taction\targuments"];
        List<string> stateRows = ["tick\tsaveSha256\tfullSaveBase64"];
        using var events = new MemoryStream();
        using var eventWriter = new BinaryWriter(events, Utf8, true);
        eventWriter.Write("CTLOPSE1"u8);
        eventWriter.Write(1u);
        eventWriter.Write(TickCount);
        byte[] final = initial;
        for (int i = 0; i < TickCount; i++)
        {
            long tick = checked(startTick + i);
            owner = Measure(name, "prepare-input", i, tick, tick, () => owner.Prepare(inputCommand, Logic));
            owner = Measure(name, "prepare-step", i, tick, tick + 1, () => owner.Prepare(stepCommand, Logic));
            var observed = Measure(name, "owned-game-observe", i, tick + 1, tick + 1, () =>
            {
                var game = (PhysicsMutableControllerGame)owner.Game;
                return (Game: game, Observation: game.Observe());
            });
            final = Measure(name, "owner-save", i, tick + 1, tick + 1, owner.Save);
            var step = observed.Game.LastStep ?? throw new InvalidDataException("OPERATIONS_STEP_RESULT");
            if (observed.Observation.Tick != tick + 1 || step.Ecs.Tick != tick + 1)
                throw new InvalidDataException("OPERATIONS_SINGLE_TICK");
            string saveHash = Hash(final);
            stateRows.Add(Raw(tick + 1) + "\t" + saveHash + "\t" + Convert.ToBase64String(final));
            commandRows.Add(Raw(i * 2) + "\t" + inputCommand.Action + "\t" + string.Join('\t', inputCommand.Arguments));
            commandRows.Add(Raw(i * 2 + 1) + "\t" + stepCommand.Action + "\t");
            WriteEvents(eventWriter, step);
        }
        eventWriter.Flush();
        byte[] commandBytes = Utf8.GetBytes(string.Join('\n', commandRows) + "\n");
        byte[] stateBytes = Utf8.GetBytes(string.Join('\n', stateRows) + "\n");
        byte[] eventBytes = events.ToArray();
        File.WriteAllBytes(Path.Combine(directory, "commands.tsv"), commandBytes);
        File.WriteAllBytes(Path.Combine(directory, "states.tsv"), stateBytes);
        File.WriteAllBytes(Path.Combine(directory, "events.bin"), eventBytes);
        File.WriteAllBytes(Path.Combine(directory, "final.devhost"), final);
        Console.WriteLine(name + ": " + Raw(startTick) + " -> " + Raw(startTick + TickCount));
        var summaries = Samples.Where(sample => sample.Case == name).GroupBy(sample => sample.Operation)
            .Select(group =>
            {
                var sorted = group.Select(sample => sample.Milliseconds).Order().ToArray();
                double Percentile(double p) => sorted[(int)Math.Ceiling(p * sorted.Length) - 1];
                return new OperationSummary(group.Key, sorted.Length, Percentile(0.50), Percentile(0.95),
                    sorted.Average(), sorted[^1], group.Sum(sample => sample.AllocatedBytes));
            }).ToArray();
        return new(name, startTick, checked(startTick + TickCount), setupMilliseconds,
            Hash(initial), Hash(final), Hash(commandBytes), Hash(stateBytes), Hash(eventBytes), TickCount, summaries);
    }

    private static void WriteEvents(BinaryWriter writer, MutableControllerStepResult step)
    {
        void Vector(PhysicsVector3 value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
        void Trigger(TriggerEvent value) { writer.Write(value.Tick); writer.Write(value.Pair.ColliderA); writer.Write(value.Pair.ColliderB); writer.Write((uint)value.Kind); }
        void Owner(EntityId entity, EcsEntityHandle handle) { writer.Write(Encoding.ASCII.GetBytes(entity.ToString())); writer.Write(handle.Index); writer.Write(handle.Generation); }
        var dynamics = step.Controller.Dynamics;
        writer.Write(step.Ecs.Tick); writer.Write(step.TopologyChanged);
        writer.Write(dynamics.WarmContactCount); writer.Write(dynamics.ContinuousImpactCount);
        writer.Write(dynamics.DiscardedJointWarmStartCount); writer.Write(dynamics.DiscardedContactWarmStartCount);
        writer.Write(dynamics.Events.Length);
        foreach (var contact in dynamics.Events)
        {
            writer.Write(contact.Substep); var c = contact.Contact;
            writer.Write(c.BodyA); writer.Write(c.BodyB); writer.Write(c.FeatureId);
            Vector(c.Point); Vector(c.Normal); writer.Write(c.PenetrationRaw);
            writer.Write(c.ChildA); writer.Write(c.ChildB); writer.Write(contact.NormalImpulseRaw);
            Vector(contact.TangentImpulse); writer.Write(contact.Continuous); writer.Write(contact.ProximityBand);
        }
        writer.Write(dynamics.TriggerEvents.Length);
        foreach (var trigger in dynamics.TriggerEvents) Trigger(trigger);
        writer.Write(step.TopologyEvents.Length);
        foreach (var trigger in step.TopologyEvents) { Trigger(trigger.Physics); Owner(trigger.EntityA, trigger.HandleA); Owner(trigger.EntityB, trigger.HandleB); }
        writer.Write(step.Controller.Hits.Length);
        foreach (var hit in step.Controller.Hits)
        {
            writer.Write(hit.TargetId); writer.Write(hit.ChildId); writer.Write(hit.TriangleId);
            writer.Write(hit.SourceChildId); writer.Write(hit.FeatureId); writer.Write(hit.FractionRaw);
            writer.Write(hit.DistanceRaw); Vector(hit.Point); Vector(hit.Normal);
            writer.Write(hit.StartedInside); writer.Write(hit.ProximityBand);
        }
    }

    private static void WriteTimingRows(string path)
    {
        var rows = Samples.Select(sample => string.Join('\t', sample.Case, sample.Operation,
            Raw(sample.TickIndex), Raw(sample.TickBefore), Raw(sample.TickAfter),
            sample.Milliseconds.ToString("R", CultureInfo.InvariantCulture), Raw(sample.AllocatedBytes),
            Raw(sample.Gen0), Raw(sample.Gen1), Raw(sample.Gen2)));
        File.WriteAllText(path, "case\toperation\ttickIndex\ttickBefore\ttickAfter\tmilliseconds\tallocatedBytes\tgen0\tgen1\tgen2\n" + string.Join('\n', rows) + "\n", Utf8);
    }
}
