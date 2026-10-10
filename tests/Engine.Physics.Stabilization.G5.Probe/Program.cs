// Verification-only OUTER draft. Never compiled or executed during preparation.
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Physics.G5.Probe;

internal sealed record Check(string Name, bool Passed);
internal sealed record Failure(string Case, string Detail);
internal sealed record LaneReport(string Lane, uint Seed, int PlannedTicks, long CompletedTicks, bool Completed,
    QualityLog Quality, string ClosedEnergyStatus, string ExternalWorkEnergyStatus, string JointAxisLimitScope, string WitnessScope);
internal sealed record ContinuationReceipt(int Pid, string Runtime, string Architecture, string Mode, string Lane, uint Seed,
    long StartTick, long EndTick, int Ticks, string ManifestSha256, string InputSha256, string FinalSha256,
    string Contract, string ExecutionContract, int? ProducerPid, string? ProducerRuntime, bool PendingInputOrTarget,
    double ElapsedMilliseconds, string ClockScope);
internal sealed record ProbeReport(int SchemaVersion, string Status, string Mode, string? SelectedCase, int ProcessId,
    string Runtime, string Architecture, string Framework, string Os, string? Cpu, string StartedUtc,
    double ElapsedMilliseconds, long ProcessAllocatedBytes, int ProcessGeneration2Collections,
    string Profile, string ManifestSha256, string Contract, string ExecutionContract, string? ResumeInputSha256,
    Check[] Checks, Failure[] Failures, LaneReport[] Lanes, PerformanceSummary[] Performance,
    bool NumericCoverageComplete, bool LocalDeterminismPassed, bool ResidualAndGeometricStabilityPassed,
    bool NumericPerformancePassed, bool G5Certificate, string MatrixDeterminismStatus, string KernelPerformanceStatus,
    string[] ScopeGaps, string Scope);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false)]
[JsonSerializable(typeof(ProbeReport))]
[JsonSerializable(typeof(ContinuationReceipt))]
[JsonSerializable(typeof(StepSample))]
internal partial class ProbeJson : JsonSerializerContext;

internal static class Program
{
    internal const string Profile = "physics-g5-stabilization-v19-numeric-win-x64-single-v2-draft";
    internal const string ManifestSha256 = "210cb63925bcb1c76052df0670ca2588879134b11869b33059acd94c08ae8442";
    internal const string Contract = "physics-g5-stabilization-v19-r-d16-y17-j18-fixed4seed-fullraw-checkpoint128-v2";
    internal static readonly uint[] Seeds = [1, 0x13579BDF, 0x2468ACE1, 0xC0FFEE01];
    internal static readonly string[] Lanes = ["R", "D16", "Y17", "J18"];
    private static readonly string[] ScopeGaps = [
        "Original 12-scenario/four-hour/200-GiB proposal remains unexecuted.",
        "Long Session/ECS/Game/SDK/GPU and general Alpha are not measured by this numeric harness.",
        "D16/J18 prescribed-kinematic external work and stabilization energy are unmeasured.",
        "Pure solver kernel timing is unmeasured; public Step timing cannot isolate it.",
        "Initial Joint fixture is Ball-only. Hinge axis/limit/Motor quality is not reached here.",
        "Repeated Actor input and trigger cycles do not certify repeated solid contact, all-Joint-island sleep, or general phase coverage.",
        "Cross-runtime/repeat/full-source/product/environment acceptance is pending the independent serial helper.",
        "Other CPU/ARM64/parallel/CI/fresh-clone/formal save point remains uncertified."
    ];
    private static readonly List<Check> checks = [];
    private static readonly List<Failure> failures = [];
    private static readonly List<LaneReport> laneReports = [];
    private static string output = "", matrixRoot = "";
    private static readonly Stopwatch processWatch = new();
    internal static string Runtime => RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    internal static string I(long v) => v.ToString(CultureInfo.InvariantCulture);
    internal static string V(Engine.Physics.PhysicsVector3 v) => I(v.XRaw) + "," + I(v.YRaw) + "," + I(v.ZRaw);
    internal static string Q(Engine.Physics.PhysicsQuaternion q) => I(q.XRaw) + "," + I(q.YRaw) + "," + I(q.ZRaw) + "," + I(q.WRaw);
    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static string ExecutionContract => Engine.Physics.RigidDynamicsWorld.ContractId + "|" + Engine.Physics.RigidDynamicsWorld.ShapeContractId
        + "|" + Engine.Physics.RigidDynamicsWorld.ShapeVelocityPhaseContractId + "|" + Engine.Physics.RigidDynamicsWorld.ActivityContractId
        + "|" + Engine.Physics.RigidDynamicsWorld.KinematicContractId + "|" + Engine.Physics.RigidDynamicsWorld.CollisionContractId
        + "|" + Engine.Physics.RigidContactSolver.ContractId + "|" + Engine.Physics.RigidFrictionSolver.ContractId + "|" + Engine.Physics.RigidShapeSweep.ContractId
        + "|" + Engine.Physics.DynamicCapsuleControllerWorld.ContractId + "|" + Engine.Physics.YawBoxCarryWorld.ContractId
        + "|" + Engine.Physics.JointCapsuleControllerWorld.ContractId + "|" + Engine.Physics.JointCapsuleControllerWorld.ExecutionContractId
        + "|" + Engine.Physics.PhysicsQuaternion.ContractId + "|" + Engine.Physics.PhysicsMath.ContractId
        + "|" + Engine.Core.Numerics.Prototypes.Fix64.ContractId
        + "|" + Engine.Physics.RigidDynamicsWorld.StabilizationV19ContractId;
    private static void Require(string name, bool value)
    { checks.Add(new(name, value)); if (!value) throw new InvalidDataException(name); }
    private static void Equal(string name, byte[] a, byte[] b) => Require(name, a.AsSpan().SequenceEqual(b));
    private static string? Argument(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        if (i < 0) return null; if (i == args.Length - 1) throw new ArgumentException(name + " needs a value."); return args[i + 1];
    }
    private static void ValidateArguments(string[] args)
    {
        string[] allowed = ["--output", "--matrix-root", "--manifest", "--resume", "--lane", "--seed", "--ticks"];
        var used = new HashSet<string>(StringComparer.Ordinal);
        if (args.Length % 2 != 0) throw new ArgumentException("Every option needs one value.");
        for (int i = 0; i < args.Length; i += 2)
            if (!allowed.Contains(args[i], StringComparer.Ordinal) || !used.Add(args[i]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException("Unknown, duplicate, or valueless option: " + args[i]);
    }
    private static void GuardBudget(bool reserve = true)
    {
        if (processWatch.Elapsed.TotalSeconds > 7200) throw new InvalidDataException("Environment wall limit 7200 seconds exceeded; incomplete evidence retained.");
        long bytes = Directory.EnumerateFiles(matrixRoot, "*", SearchOption.AllDirectories).Sum(p => new FileInfo(p).Length);
        // The fixed small fixtures reject a >1-MiB frame. Reserve 1 GiB before each
        // block/checkpoint pair, so buffered 64-Tick plus two 128 suffix writes fit.
        long cap = reserve ? 19L * 1024 * 1024 * 1024 : 20L * 1024 * 1024 * 1024;
        if (bytes > cap) throw new InvalidDataException("Environment 20-GiB matrix storage/headroom limit; incomplete evidence retained.");
    }
    internal static void GuardFrame(byte[] value)
    { if (value.Length > 1048576) throw new InvalidDataException("Frozen raw frame byte cap 1 MiB exceeded."); }
    private static void Inspect(NumericLane lane, NumericFrame frame, QualityLog quality)
    {
        if (lane.Free is { } free) Oracle.Free(free, lane.Seed, quality);
        foreach (var capture in frame.Dynamics) Oracle.Dynamics(capture, lane, quality);
        if (frame.YawResult is { } yaw) Oracle.Yaw(lane, yaw, quality);
    }
    private static bool Pending(NumericLane lane) => lane.Dynamic?.PendingInput is not null
        || lane.Joint?.PendingInput is not null || lane.Yaw?.PendingTarget is not null;
    private static Dictionary<long, byte[]> Checkpoint(NumericLane main, string directory)
    {
        GuardBudget(); main.PrepareNext(); byte[] saved = main.Save();
        Directory.CreateDirectory(directory); File.WriteAllBytes(Path.Combine(directory, "checkpoint.bin"), saved);
        var clone = NumericLane.Load(saved); Equal(main.Id + "-checkpoint-canonical-" + I(main.Tick), saved, clone.Save());
        Require(main.Id + "-checkpoint-input-phase-" + I(main.Tick), main.Id == "R" || Pending(main));
        var replay = NumericLane.Load(saved); var frames = new Dictionary<long, byte[]>();
        string expected = Path.Combine(directory, "expected"), local = Path.Combine(directory, "local");
        var watch = Stopwatch.StartNew();
        using (var a = new RawWriter(expected))
        using (var b = new RawWriter(local))
            for (int i = 0; i < 128; i++)
            {
                var fa = clone.Advance(null); var fb = replay.Advance(null);
                // Independent numerical expectations remain active in checkpoint suffixes.
                Inspect(clone, fa, new()); Inspect(replay, fb, new());
                byte[] av = a.Record(fa), bv = b.Record(fb); GuardFrame(av); GuardFrame(bv);
                if (!av.AsSpan().SequenceEqual(bv)) throw new InvalidDataException("Checkpoint local first divergence Tick=" + fa.Tick);
                frames.Add(fa.Tick, av);
            }
        byte[] final = clone.Save(); File.WriteAllBytes(Path.Combine(expected, "final.bin"), final);
        File.WriteAllBytes(Path.Combine(local, "final.bin"), replay.Save());
        foreach (string file in new[] { "states.tsv", "events.bin", "snapshots.bin", "final.bin" })
            Equal(main.Id + "-checkpoint-local-allbytes-" + I(main.Tick) + "-" + file, File.ReadAllBytes(Path.Combine(expected, file)), File.ReadAllBytes(Path.Combine(local, file)));
        watch.Stop();
        var receipt = new ContinuationReceipt(Environment.ProcessId, Runtime, RuntimeInformation.ProcessArchitecture.ToString(), "producer",
            main.Id, main.Seed, main.Tick, clone.Tick, 128, ManifestSha256, Hash(saved), Hash(final), Contract, ExecutionContract,
            null, null, Pending(main), watch.Elapsed.TotalMilliseconds, "private public-Load suffix + independent validation + raw IO, not public Step-only");
        File.WriteAllBytes(Path.Combine(directory, "producer.json"), JsonSerializer.SerializeToUtf8Bytes(receipt, ProbeJson.Default.ContinuationReceipt));
        GuardBudget(); return frames;
    }
    private static void ProduceLane(string id, uint seed, int? diagnosticTicks, PerformanceLog performance)
    {
        NumericLane? lane = null; QualityLog quality = new(); bool completed = false;
        int requested = diagnosticTicks ?? (id is "R" or "Y17" ? 8192 : 4096);
        string directory = Path.Combine(output, id + "-" + seed.ToString("x8", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(directory); var expectedFuture = new Dictionary<long, byte[]>();
        try
        {
            GuardBudget(); lane = NumericLane.Create(id, seed);
            if (requested < 1 || requested > lane.PlannedTicks) throw new ArgumentOutOfRangeException(nameof(diagnosticTicks));
            byte[] initial = lane.Save(); File.WriteAllBytes(Path.Combine(directory, "initial.bin"), initial);
            Equal(id + "-initial-full-canonical-" + I(seed), initial, NumericLane.Load(initial).Save());
            lane.InvalidInputMustHold(); Require(id + "-invalid-input-full-authority-held-" + I(seed), true);
            using var raw = new RawWriter(directory);
            for (int i = 0; i < requested; i++)
            {
                if (i % 64 == 0) GuardBudget();
                lane.PrepareNext(); byte[] before = lane.Save(); NumericFrame frame;
                try { frame = lane.Advance(performance); }
                catch
                {
                    File.WriteAllBytes(Path.Combine(directory, "failed-before.bin"), before);
                    byte[] held = lane.Save(); File.WriteAllBytes(Path.Combine(directory, "failed-after.bin"), held);
                    if (lane.RefusedAuthorityBefore is { } authorityBefore && lane.RefusedAuthorityAfter is { } authorityAfter)
                    {
                        File.WriteAllBytes(Path.Combine(directory, "failed-authority-before.bin"), authorityBefore);
                        File.WriteAllBytes(Path.Combine(directory, "failed-authority-after.bin"), authorityAfter);
                        Equal(id + "-refused-public-step-full-authority-held-" + lane.RefusedAuthorityRole + "-" + I(lane.Tick), authorityBefore, authorityAfter);
                    }
                    // R comprises two independent public worlds. If free Step succeeded
                    // before support Step refused, no composite transaction is promised.
                    // Each failed public authority must be held; the partial outer envelope
                    // is failed diagnostic evidence and cannot be used as a checkpoint.
                    if (id != "R") Equal(id + "-refused-owned-step-full-envelope-held-" + I(lane.Tick), before, held);
                    throw;
                }
                // Raw is flushed before validation, so a quality failure keeps the actual
                // offending complete state/events rather than just the preceding success.
                byte[] actual = raw.Record(frame); GuardFrame(actual); Inspect(lane, frame, quality);
                if (expectedFuture.Remove(lane.Tick, out var expected))
                    Equal(id + "-main-checkpoint-full-frame-" + I(seed) + "-" + I(lane.Tick), expected, actual);
                if (lane.Tick is 1024 or 3072 || id is "R" or "Y17" && lane.Tick is 6144 or 7168)
                {
                    if (lane.Tick + 128 > requested) throw new InvalidDataException("Checkpoint suffix would exceed diagnostic continuation; use --ticks below 1024 for smoke.");
                    var values = Checkpoint(lane, Path.Combine(directory, "checkpoints", "tick-" + I(lane.Tick)));
                    foreach (var entry in values) expectedFuture.Add(entry.Key, entry.Value);
                }
            }
            Require(id + "-all-checkpoint-main-suffixes-compared-" + I(seed), expectedFuture.Count == 0);
            if (diagnosticTicks is null)
            {
                if (id is "D16" or "J18")
                {
                    Require(id + "-actual-first-contact-warm-quiet-sleep-trigger-" + I(seed), quality.FirstActorContactTick >= 1
                        && quality.ActorContactEvents >= 1 && quality.ContactWarmTicks >= 1 && quality.QuietBoxQuietTicks >= 1
                        && quality.QuietBoxSleepingTicks >= 1 && quality.ActorSensorEnter >= 1 && quality.ActorSensorExit >= 1);
                    if (id == "J18") Require(id + "-actual-nonzero-Joint-warm-" + I(seed), quality.JointWarmTicks >= 1);
                }
                if (id == "Y17") Require(id + "-all-yaw-ticks-and-reached-constant-signed-terminal-" + I(seed),
                    quality.YawExactTicks == requested && quality.YawConstantRawTicks >= 1 && quality.YawSignedShortestTicks >= 1 && quality.YawTerminalTicks >= 1);
                if (id == "R") Require(id + "-support-reached-real-warm-quiet-sleep-" + I(seed), quality.ContactWarmTicks >= 1
                    && quality.QuietBoxQuietTicks >= 1 && quality.QuietBoxSleepingTicks >= 1);
            }
            byte[] final = lane.Save(); File.WriteAllBytes(Path.Combine(directory, "final.bin"), final);
            Equal(id + "-final-full-canonical-" + I(seed), final, NumericLane.Load(final).Save());
            completed = true;
        }
        catch (Exception error)
        {
            failures.Add(new(id + "-" + I(seed), error.ToString()));
            if (lane is not null) File.WriteAllBytes(Path.Combine(directory, "partial-final.bin"), lane.Save());
        }
        finally
        {
            laneReports.Add(new(id, seed, requested, lane?.Tick ?? 0, completed, quality,
                id == "R" ? "measured-closed-free-zero-spin; gravity support energy unmeasured" : id == "Y17" ? "not-applicable-geometric-carry" : "unmeasured",
                id is "D16" or "J18" ? "unmeasured-kinematic-work-and-stabilization" : id == "Y17" ? "not-applicable-geometric-carry" : "not-applicable-free; support stabilization unmeasured",
                id is "R" or "J18" ? "Ball anchor independent; axis exactly zero; Hinge/limit/Motor not reached" : "not-applicable",
                id == "Y17" ? "exact geometric carry/constant/signed-shortest/terminal; no dynamic warm/sleep/trigger witness"
                    : "quiet/sleep witness refers specifically to unrelated Box; counts do not certify all pushed bodies/Joint endpoints sleep or repeated solid contact"));
        }
    }
    private static void Consume(string checkpoint, PerformanceLog performance)
    {
        string parent = Path.GetDirectoryName(Path.GetFullPath(checkpoint))!;
        var receipt = JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(parent, "producer.json")), ProbeJson.Default.ContinuationReceipt)
            ?? throw new InvalidDataException("Producer receipt absent.");
        byte[] bytes = File.ReadAllBytes(checkpoint); var lane = NumericLane.Load(bytes); var quality = new QualityLog();
        Require("consumer-real-parent-identity-and-fixed-phase", receipt.Pid != Environment.ProcessId && receipt.Pid > 0
            && receipt.Mode == "producer" && receipt.Runtime is "CoreCLR" or "NativeAOT" && receipt.Architecture == "X64"
            && receipt.ProducerPid is null && receipt.ProducerRuntime is null && receipt.Lane == lane.Id && receipt.Seed == lane.Seed
            && receipt.ManifestSha256 == ManifestSha256 && receipt.Contract == Contract && receipt.ExecutionContract == ExecutionContract
            && receipt.InputSha256 == Hash(bytes) && receipt.StartTick == lane.Tick && receipt.EndTick == lane.Tick + 128 && receipt.Ticks == 128
            && receipt.PendingInputOrTarget == Pending(lane) && (lane.Id == "R" || Pending(lane))
            && (lane.Tick is 1024 or 3072 || lane.Id is "R" or "Y17" && lane.Tick is 6144 or 7168));
        var watch = Stopwatch.StartNew();
        using (var writer = new RawWriter(output))
            for (int i = 0; i < 128; i++)
            {
                if (i % 64 == 0) GuardBudget();
                var frame = lane.Advance(performance); byte[] actual = writer.Record(frame); GuardFrame(actual); Inspect(lane, frame, quality);
            }
        byte[] final = lane.Save(); File.WriteAllBytes(Path.Combine(output, "final.bin"), final);
        Require("consumer-full128-clock-and-final", lane.Tick == receipt.EndTick && Hash(final) == receipt.FinalSha256);
        foreach (string file in new[] { "states.tsv", "events.bin", "snapshots.bin", "final.bin" })
            Equal("consumer-allbytes-" + file, File.ReadAllBytes(Path.Combine(parent, "expected", file)), File.ReadAllBytes(Path.Combine(output, file)));
        watch.Stop();
        var result = new ContinuationReceipt(Environment.ProcessId, Runtime, RuntimeInformation.ProcessArchitecture.ToString(), "consumer",
            lane.Id, lane.Seed, receipt.StartTick, lane.Tick, 128, ManifestSha256, Hash(bytes), Hash(final), Contract, ExecutionContract,
            receipt.Pid, receipt.Runtime, receipt.PendingInputOrTarget, watch.Elapsed.TotalMilliseconds,
            "public Load suffix + independent validation + raw IO, not public Step-only");
        File.WriteAllBytes(Path.Combine(output, "consumer.json"), JsonSerializer.SerializeToUtf8Bytes(result, ProbeJson.Default.ContinuationReceipt));
        laneReports.Add(new(lane.Id, lane.Seed, 128, 128, true, quality, lane.Id == "R" ? "measured-closed-free; support unmeasured" : "unmeasured-or-not-applicable",
            "unmeasured-or-not-applicable", "Ball only; Hinge/limit/Motor not reached", "128-Tick suffix does not establish producer phase witness coverage"));
    }
    private static int Main(string[] args)
    {
        ValidateArguments(args);
        string? selected = Argument(args, "--lane"), resume = Argument(args, "--resume");
        string started = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        output = Path.GetFullPath(Argument(args, "--output") ?? throw new ArgumentException("--output fresh directory required."));
        matrixRoot = Path.GetFullPath(Argument(args, "--matrix-root") ?? throw new ArgumentException("--matrix-root required for shared 20-GiB storage guard."));
        if (!output.StartsWith(matrixRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("--output must be a strict child of --matrix-root.");
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new ArgumentException("Output must be fresh; failed evidence is immutable.");
        Directory.CreateDirectory(output); string mode = resume is null ? "producer" : "consumer";
        long allocationStart = GC.GetTotalAllocatedBytes(); int gen2Start = GC.CollectionCount(2); processWatch.Start();
        PerformanceSummary[] summaries; string? resumeInputSha256 = null;
        using (var performance = new PerformanceLog(output))
        {
            try
            {
                string manifest = Path.GetFullPath(Argument(args, "--manifest") ?? throw new ArgumentException("--manifest frozen file required."));
                Require("frozen-manifest-bytes", Hash(File.ReadAllBytes(manifest)) == ManifestSha256);
                Require("Windows-x64-single-process", OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64);
                if (resume is not null)
                {
                    Require("consumer-has-no-fixture-overrides", selected is null && Argument(args, "--seed") is null && Argument(args, "--ticks") is null);
                    resumeInputSha256 = Hash(File.ReadAllBytes(resume));
                    Consume(resume, performance);
                }
                else
                {
                    if (selected is not null && !Lanes.Contains(selected, StringComparer.Ordinal)) throw new ArgumentException("Unknown --lane.");
                    uint? selectedSeed = Argument(args, "--seed") is { } seedText ? uint.Parse(seedText, CultureInfo.InvariantCulture) : null;
                    if (selectedSeed is not null && !Seeds.Contains(selectedSeed.Value)) throw new ArgumentException("Seed must be one of the frozen four decimal seeds.");
                    int? ticks = Argument(args, "--ticks") is { } ticksText ? int.Parse(ticksText, CultureInfo.InvariantCulture) : null;
                    foreach (string id in selected is null ? Lanes : [selected])
                        foreach (uint seed in selectedSeed is null ? Seeds : [selectedSeed.Value])
                            ProduceLane(id, seed, ticks, performance);
                }
                GuardBudget(false);
            }
            catch (Exception error) { failures.Add(new(mode, error.ToString())); }
            summaries = performance.Summaries();
        }
        bool all = failures.Count == 0 && checks.All(c => c.Passed) && laneReports.All(l => l.Completed);
        bool full = mode == "producer" && selected is null && Argument(args, "--seed") is null && Argument(args, "--ticks") is null
            && laneReports.Count == 16 && laneReports.All(l => l.Completed && l.CompletedTicks == (l.Lane is "R" or "Y17" ? 8192 : 4096));
        bool perf = full && summaries.Length == 20 && summaries.All(s => s.Passed) && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"));
        // Failed performance or unmeasured scope is represented as false, never hidden
        // behind the passed raw numeric status. The independent helper owns matrix D.
        var report = new ProbeReport(1, all ? "passed" : "failed", mode, selected, Environment.ProcessId, Runtime,
            RuntimeInformation.ProcessArchitecture.ToString(), RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription,
            Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"), started, processWatch.Elapsed.TotalMilliseconds,
            GC.GetTotalAllocatedBytes() - allocationStart, GC.CollectionCount(2) - gen2Start, Profile, ManifestSha256, Contract, ExecutionContract,
            resumeInputSha256, checks.ToArray(), failures.ToArray(), laneReports.ToArray(), summaries,
            full && all, all && (full || mode == "consumer"), full && all, perf, false, "unmeasured-until-independent-3producer-and-distinctPID-helper",
            "unmeasured", ScopeGaps,
            "Frozen 4-seed Windows-x64 single-thread numeric draft; R free 4096/support8192, D16/J18 4096, Y17 8192. All full raw retained; performance is public Step only. status=passed means scoped numeric execution/local raw checks, not G5/energy/performance certification.");
        File.WriteAllBytes(Path.Combine(output, "report.json"), JsonSerializer.SerializeToUtf8Bytes(report, ProbeJson.Default.ProbeReport));
        return all ? 0 : 1;
    }
}
