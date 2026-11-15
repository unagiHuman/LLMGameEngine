using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Reload;

namespace Engine.Reload.CoreClr;

internal static class Program
{
    private static Delegate? deliberateExternalRoot;
    private static int Main(string[] args)
    {
        if (args.Length != 4 || args[0] != "--suite" || args[2] != "--output") return 2;
        try
        {
            var report = Run(args[1], args[3]); string json = JsonSerializer.Serialize(report, CoreClrJsonContext.Default.CoreClrReport);
            File.WriteAllText(Path.Combine(args[3], "report.json"), json + "\n", ReloadFormat.Utf8); Console.WriteLine(json); return report.Status == "passed" ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error.GetType().Name + ":" + error.Message); return 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static CoreClrReport Run(string fixturePath, string output)
    {
        ReloadFormat.NewOutput(output); byte[] fixture = File.ReadAllBytes(fixturePath); File.WriteAllBytes(Path.Combine(output, "fixture.json"), fixture);
        using var parsed = ReloadFormat.Parse(fixture); var spec = parsed.RootElement;
        if (spec.GetProperty("suiteVersion").GetString() != "w21-w28-windows-reload-alpha-v1" || spec.GetProperty("cycles").GetInt32() != 100 || !MetadataUpdater.IsSupported ||
            typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "CompilerSdkVersion").Value != "10.0.403") throw new ReloadException("CORECLR_SUITE_CONFIG");
        string inputHash = ReloadFormat.Hash("w28-recorded-input-constant:" + spec.GetProperty("inputRaw").GetString());
        var report = new CoreClrReport { FixtureSha256 = ReloadFormat.Hash(fixture), ProcessId = Environment.ProcessId, Runtime = RuntimeInformation.FrameworkDescription,
            CompilerFiles = GameplayModule.CompilerFiles, ReferenceFiles = GameplayModule.ReferenceFiles, ModifiableAssemblies = Environment.GetEnvironmentVariable("DOTNET_MODIFIABLE_ASSEMBLIES") };
        var checks = new List<ReloadCheck>(); var cycles = new List<MethodCycle>(); var states = new List<ReloadCycleState>();
        var compileTimes = new List<double>(); var applyTimes = new List<double>(); var codeTimes = new List<double>(); var dataTimes = new List<double>(); var failures = new List<FailureObservation>();
        void Check(string name, bool passed, string detail) => checks.Add(new(name, passed, detail));
        string baselineSource = GameplayModule.Source(0); var module = new GameplayModule(baselineSource, Path.Combine(output, "baseline"));
        var host = new ReloadHost(inputHash, module.SourceSha256); string initialMvid = module.ModuleVersionId;
        var threadObservations = CheckThreadAffinity(module, host, output);
        foreach (var observed in threadObservations)
            Check("single-owner-module-" + observed.Operation, observed.OwnerManagedThreadId != observed.WorkerManagedThreadId && observed.ErrorCode == "CODE_WRONG_EXECUTION_THREAD" && !observed.ActionCompleted &&
                observed.BeforeCanonicalSnapshot == observed.AfterCanonicalSnapshot && observed.BeforeModuleSourceSha256 == observed.AfterModuleSourceSha256 && observed.BeforeModuleVersionId == observed.AfterModuleVersionId &&
                observed.BeforeGeneration == observed.AfterGeneration && observed.BeforeRegistrations.SequenceEqual(observed.AfterRegistrations) && observed.SameOwnerMethodBefore == observed.SameOwnerMethodAfter && !observed.AttemptedOutputExists,
                "Actual different thread cannot execute/update/unload/retain/read the module; rejection precedes activeCalls, leases or output creation. Same-owner invocation continues.");
        File.WriteAllText(Path.Combine(output, "thread-affinity-observations.json"), JsonSerializer.Serialize(threadObservations, CoreClrJsonContext.Default.ModuleThreadObservationArray) + "\n", ReloadFormat.Utf8);
        long expected = 0;
        for (int cycle = 1; cycle <= 100; cycle++)
        {
            string previousState = host.CanonicalState; string previousHash = module.SourceSha256;
            if (spec.GetProperty("failureCycles").EnumerateArray().Any(value => value.GetInt32() == cycle))
            {
                string broken = GameplayModule.Source(1, cycle).Replace("checked(stateRaw +", "checked(missingSymbol +", StringComparison.Ordinal);
                var rejection = module.UpdateBody(broken, Path.Combine(output, "compile-failure-" + cycle.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)));
                string afterCompileState = host.CanonicalState, afterCompileSource = module.SourceSha256; long afterCompileMethodResult = module.Step(0, 7);
                Check("compile-failure-state-code-" + cycle, !rejection.Applied && rejection.Classification == "compile-failed" && host.CanonicalState == previousState && module.SourceSha256 == previousHash,
                    "Compile rejection keeps accepted module and complete Host State before retry.");
                var descriptor = host.Capture().Descriptor;
                var migrationFailure = host.Migrate(descriptor with { SchemaVersion = descriptor.SchemaVersion + 1, Fields = [.. descriptor.Fields, new(4, "invalid-added", "int64-q32.32", "bad")] });
                failures.Add(new(cycle, "compile-and-schema-rejection", previousState, afterCompileState, host.CanonicalState, ReloadFormat.Hash(previousState), host.StateSha256,
                    previousHash, afterCompileSource, module.SourceSha256, afterCompileMethodResult, module.Step(0, 7), rejection, migrationFailure));
                Check("migration-failure-state-code-" + cycle, !migrationFailure.Applied && host.CanonicalState == previousState && module.SourceSha256 == previousHash, "Later invalid migration field publishes neither State nor code.");
                var jointFailure = RejectCandidateMigration(host, module, cycle, output);
                Check("compiled-candidate-migration-failure-retains-running-module-" + cycle, jointFailure.Rejected && jointFailure.CandidateUnloaded && host.CanonicalState == previousState && module.SourceSha256 == previousHash,
                    "A real independently compiled+loaded candidate module and later invalid schema are rejected together; candidate collected and old module invocation result/complete State retained.");
            }
            int factor = spec.GetProperty(cycle % 2 == 1 ? "oddCodeFactor" : "evenCodeFactor").GetInt32();
            long step = ReloadFormat.Raw(spec.GetProperty(cycle % 2 == 1 ? "oddStepRaw" : "evenStepRaw").GetString());
            string source = GameplayModule.Source(factor, cycle); var codeClock = Stopwatch.StartNew();
            var result = module.UpdateBody(source, Path.Combine(output, "method-" + cycle.ToString("D3", System.Globalization.CultureInfo.InvariantCulture))); codeClock.Stop();
            if (!result.Applied) throw new ReloadException("CORECLR_METHOD_CYCLE_FAILED");
            Check("method-state-before-tick-" + cycle, host.CanonicalState == previousState && module.ModuleVersionId == initialMvid && Environment.ProcessId == report.ProcessId,
                "Actual ApplyUpdate retains PID/MVID and Host State before next Tick.");
            string afterApplyState = host.CanonicalState;
            host.CommitCode(result.SourceSha256, "method-body-update-cycle-" + cycle);
            string beforeData = host.CanonicalState; var dataClock = Stopwatch.StartNew();
            string txId = "44444444-4444-4444-8444-" + cycle.ToString("D12", System.Globalization.CultureInfo.InvariantCulture);
            host.Queue(new(txId, host.Capture().Revision, "Data step update cycle " + cycle, [new(2, ReloadFormat.Raw(step))]));
            string afterQueueState = host.CanonicalState; bool queueHeld = afterQueueState == beforeData; var tick = host.Tick(ReloadFormat.Raw(spec.GetProperty("inputRaw").GetString()), module.Step); dataClock.Stop();
            if (!tick.Applied) throw new ReloadException("CORECLR_TICK_CYCLE_FAILED");
            expected = checked(expected + checked(step * factor)); var state = host.Capture();
            Check("cycle-values-epochs-branch-" + cycle, queueHeld && host.Value(1) == expected && state.CodeEpoch == cycle && state.SimEpoch == cycle && state.Tick == cycle && state.Revision == cycle &&
                state.Branches[^1].ChangeTick == cycle - 1 && state.Branches[^1].ParentId == "branch-" + (cycle - 1).ToString("D6", System.Globalization.CultureInfo.InvariantCulture),
                "Next Tick uses new method and queued Data; stable raw State and explicit changed-logic Replay branch.");
            compileTimes.Add(result.CompileMilliseconds); applyTimes.Add(result.ApplyMilliseconds); codeTimes.Add(codeClock.Elapsed.TotalMilliseconds); dataTimes.Add(dataClock.Elapsed.TotalMilliseconds);
            states.Add(new(cycle, host.CanonicalState, host.StateSha256)); cycles.Add(new(cycle, factor, ReloadFormat.Raw(step), expected.ToString(System.Globalization.CultureInfo.InvariantCulture), result,
                tick.Transactions, state.CodeEpoch, state.SimEpoch, state.BranchId, state.Branches[^1].ParentId, state.Branches[^1].ChangeTick, host.StateSha256, Environment.ProcessId, module.ModuleVersionId,
                previousState, afterApplyState, beforeData, afterQueueState, spec.GetProperty("inputRaw").GetString()!));
        }
        Check("hundred-real-method-updates-final", module.Generation == 100 && host.Value(1) == ReloadFormat.Raw(spec.GetProperty("expectedFinalPositionRaw").GetString()) && expected == host.Value(1),
            "100 actual EmitDifference/MetadataUpdater.ApplyUpdate calls; baseline factor0 ensures first update changes code.");
        File.WriteAllText(Path.Combine(output, "cycle-states.json"), JsonSerializer.Serialize(states.ToArray(), ReloadJsonContext.Default.ReloadCycleStateArray) + "\n", ReloadFormat.Utf8);
        File.WriteAllText(Path.Combine(output, "method-cycles.json"), JsonSerializer.Serialize(cycles.ToArray(), CoreClrJsonContext.Default.MethodCycleArray) + "\n", ReloadFormat.Utf8);
        File.WriteAllText(Path.Combine(output, "failure-observations.json"), JsonSerializer.Serialize(failures.ToArray(), CoreClrJsonContext.Default.FailureObservationArray) + "\n", ReloadFormat.Utf8);
        File.WriteAllText(Path.Combine(output, "hundred-cycle-snapshot.json"), ReloadFormat.SnapshotJson(host.Snapshot()) + "\n", ReloadFormat.Utf8);
        string shapeSource = GameplayModule.Source(3, 101, "renamedDelta"); string preShape = host.CanonicalState;
        var shape = module.UpdateBody(shapeSource, Path.Combine(output, "shape-classification"));
        Check("shape-routes-actual-assembly-swap", !shape.Applied && shape.Classification == "assembly-swap-required" && host.CanonicalState == preShape, "Valid same-ABI parameter rename is conservatively classified before delta then loaded as a new assembly.");
        var candidate = new GameplayModule(shapeSource, Path.Combine(output, "assembly-candidate"));
        string[] leases = module.Registrations; WeakReference oldWeak = module.BeginUnload();
        var normalUnload = GameplayModule.WaitForUnload("normal-accepted-module", oldWeak, spec.GetProperty("unloadTimeoutMilliseconds").GetInt32(), leases, []);
        if (!normalUnload.Unloaded) throw new ReloadException("NORMAL_UNLOAD_FAILED");
        module = candidate; host.CommitCode(module.SourceSha256, "actual-collectible-assembly-swap");
        Check("normal-unload-and-callback-unregister", normalUnload.Unloaded && normalUnload.RegistrationsBefore.Length == 2 && normalUnload.RegistrationsAfter.Length == 0 && module.Step(0, 7) == 21,
            "Old collectible ALC is actually collected, leases removed, candidate method invoked after safe swap.");
        var validDescriptor = host.Capture().Descriptor with { SchemaVersion = 2, Fields = [new(1, "distance", "int64-q32.32", "0"), new(2, "step", "int64-q32.32", "0"), new(4, "added", "int64-q32.32", "9")] };
        string beforeLayoutPosition = ReloadFormat.Raw(host.Value(1)); var layout = host.Migrate(validDescriptor);
        Check("assembly-host-schema-separation", layout.Applied && ReloadFormat.Raw(host.Value(1)) == beforeLayoutPosition && layout.RemovedFields is [{ FieldId: 3, Raw: "7" }] && host.Value(4) == 9,
            "Host descriptor add/remove/rename succeeds without keeping a plugin component Type or overlaying old memory.");
        var fallback = host.Snapshot(); File.WriteAllText(Path.Combine(output, "restart-required-snapshot.json"), ReloadFormat.SnapshotJson(fallback) + "\n", ReloadFormat.Utf8);
        string[] negativeLeases = module.Registrations;
        Retain(module); WeakReference retainedWeak = module.BeginUnload();
        var negativeUnload = GameplayModule.WaitForUnload("external-delegate-retained-negative", retainedWeak, spec.GetProperty("unloadTimeoutMilliseconds").GetInt32(), negativeLeases, ["Program.deliberateExternalRoot:plugin-delegate"]);
        bool stopped = false; try { _ = module.Step(0, 1); } catch (ReloadException error) { stopped = error.Code == "CODE_RESTART_REQUIRED"; }
        Check("retained-delegate-unload-timeout-stops-runner", !negativeUnload.Unloaded && negativeUnload.RestartRequired && stopped && host.CanonicalState == ReloadFormat.Canonical(fallback.State),
            "External strong delegate makes ALC unload fail within bounded observation. Further accepted module calls are blocked; root harness performs actual Snapshot restart.");
        Release(); var released = GameplayModule.WaitForUnload("released-negative-control", retainedWeak, spec.GetProperty("unloadTimeoutMilliseconds").GetInt32(), [], []);
        Check("negative-control-release-reclaims", released.Unloaded, "Dropping the exact external delegate root permits actual ALC collection.");
        var observations = new[] { normalUnload, negativeUnload, released };
        File.WriteAllText(Path.Combine(output, "unload-observations.json"), JsonSerializer.Serialize(observations, CoreClrJsonContext.Default.UnloadObservationArray) + "\n", ReloadFormat.Utf8);
        var fallbackReport = new RestartRequired(1, "restart-required", false, report.ProcessId, host.StateSha256, "restart-required-snapshot.json", negativeUnload,
            "Snapshot is preserved; this CoreCLR process has stopped plugin calls. Separate harness must start a real replacement Runner and validate restore before accepting it.");
        File.WriteAllText(Path.Combine(output, "restart-required.json"), JsonSerializer.Serialize(fallbackReport, CoreClrJsonContext.Default.RestartRequired) + "\n", ReloadFormat.Utf8);
        report.Checks = checks.ToArray(); report.Cycles = cycles.ToArray(); report.Unloads = observations; report.FinalPositionRaw = ReloadFormat.Raw(host.Value(1)); report.FinalStateSha256 = host.StateSha256;
        report.ApplyUpdateCallCount = cycles.Count; report.ManagedHeapBytesAfterCollection = GC.GetTotalMemory(forceFullCollection: true); report.WorkingSetBytes = Environment.WorkingSet;
        report.Timings = [ReloadFormat.Timing("code", codeTimes, 5000, "Parse+compile full candidate+emit PE/PDB/delta+save artifacts+actual ApplyUpdate; same quiescent process, excludes next Tick."),
            ReloadFormat.Timing("compile", compileTimes, 5000, "Roslyn parse/full compile/delta emission; artifact write overlap described in code scope."),
            ReloadFormat.Timing("apply", applyTimes, 5000, "MetadataUpdater.ApplyUpdate call only."), ReloadFormat.Timing("data", dataTimes, 200, "Queue through actual boundary application+updated gameplay Tick; scheduling delay excluded.")];
        report.Status = checks.All(c => c.Passed) ? "passed" : "failed"; return report;
    }
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Retain(GameplayModule module) => deliberateExternalRoot = module.RetainExternalDelegateForNegativeControl();
    [MethodImpl(MethodImplOptions.NoInlining)] private static void Release() => deliberateExternalRoot = null;
    private static ModuleThreadObservation[] CheckThreadAffinity(GameplayModule module, ReloadHost host, string output)
    {
        string attemptedOutput = Path.Combine(output, "wrong-thread-update-must-not-exist");
        var operations = new (string Name, Action Action)[]
        {
            ("step", () => module.Step(10, 7)), ("update", () => module.UpdateBody(GameplayModule.Source(1), attemptedOutput)),
            ("unload", () => module.BeginUnload()), ("retain-delegate", () => module.RetainExternalDelegateForNegativeControl()),
            ("source-hash", () => { _ = module.SourceSha256; }), ("module-version", () => { _ = module.ModuleVersionId; }),
            ("generation", () => { _ = module.Generation; }), ("registrations", () => { _ = module.Registrations; })
        };
        var observations = new List<ModuleThreadObservation>();
        foreach (var operation in operations)
        {
            string beforeSnapshot = ReloadFormat.SnapshotJson(host.Snapshot()), beforeSource = module.SourceSha256, beforeMvid = module.ModuleVersionId;
            int beforeGeneration = module.Generation; string[] beforeLeases = module.Registrations; long beforeResult = module.Step(10, 7);
            int workerId = -1; string? errorCode = null; bool completed = false;
            var thread = new Thread(() =>
            {
                workerId = Environment.CurrentManagedThreadId;
                try { operation.Action(); completed = true; }
                catch (ReloadException error) { errorCode = error.Code; }
                catch (Exception error) { errorCode = error.GetType().Name + ":" + error.Message; }
            });
            thread.Start(); if (!thread.Join(10000)) throw new ReloadException("MODULE_THREAD_CONTROL_TIMEOUT");
            observations.Add(new(operation.Name, module.OwnerManagedThreadId, workerId, errorCode, completed, beforeSnapshot, ReloadFormat.SnapshotJson(host.Snapshot()),
                beforeSource, module.SourceSha256, beforeMvid, module.ModuleVersionId, beforeGeneration, module.Generation, beforeLeases, module.Registrations, beforeResult, module.Step(10, 7),
                Directory.Exists(attemptedOutput), "Fixed Gameplay execution has exactly one owner thread and no jobs. A non-owner is rejected before touching active call count, module fields, registrations or output paths."));
        }
        return observations.ToArray();
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static CandidateMigrationFailure RejectCandidateMigration(ReloadHost host, GameplayModule accepted, int cycle, string output)
    {
        string before = host.CanonicalState, codeBefore = accepted.SourceSha256; long oldResult = accepted.Step(0, 7);
        string directory = Path.Combine(output, "joint-migration-failure-" + cycle.ToString("D3", System.Globalization.CultureInfo.InvariantCulture));
        var candidate = new GameplayModule(GameplayModule.Source(11, 1000 + cycle), directory);
        long candidateResult = candidate.Step(0, 7); string[] leases = candidate.Registrations;
        var descriptor = host.Capture().Descriptor with { SchemaVersion = 2,
            Fields = [new(1, "distance", "int64-q32.32", "0"), new(2, "step", "int64-q32.32", "0"), new(4, "added", "int64-q32.32", "bad")] };
        var result = host.MigrateAndCommitCode(descriptor, candidate.SourceSha256, "candidate-code-plus-schema");
        WeakReference weak = candidate.BeginUnload(); var unload = GameplayModule.WaitForUnload("rejected-candidate-" + cycle, weak, 2000, leases, []);
        var observation = new CandidateMigrationFailure(1, cycle, !result.Applied, result.Code, host.CanonicalState == before && accepted.SourceSha256 == codeBefore,
            oldResult, accepted.Step(0, 7), candidateResult, unload.Unloaded, unload, before, host.CanonicalState, candidate.SourceSha256, codeBefore);
        File.WriteAllText(Path.Combine(directory, "migration-rejection.json"), JsonSerializer.Serialize(observation, CoreClrJsonContext.Default.CandidateMigrationFailure) + "\n", ReloadFormat.Utf8);
        return observation;
    }
}
public sealed record MethodCycle(int Cycle, int Factor, string StepRaw, string PositionRaw, CodeUpdateResult CodeUpdate, TransactionResult[] Transactions, long CodeEpoch, long SimEpoch,
    string BranchId, string? ParentBranchId, long ChangeTick, string StateSha256, int ProcessId, string ModuleVersionId, string BeforeCanonicalState, string AfterApplyCanonicalState,
    string BeforeQueueCanonicalState, string AfterQueueCanonicalState, string InputRaw);
public sealed record FailureObservation(int Cycle, string Phase, string BeforeCanonicalState, string AfterCompileCanonicalState, string AfterMigrationCanonicalState, string BeforeStateSha256, string AfterStateSha256,
    string BeforeModuleSourceSha256, string AfterCompileModuleSourceSha256, string AfterMigrationModuleSourceSha256, long AfterCompileMethodResult, long AfterMigrationMethodResult, CodeUpdateResult CompileRejection, MigrationResult MigrationRejection);
public sealed record RestartRequired(int SchemaVersion, string Status, bool ReplacementRunnerStarted, int OldProcessId, string StateSha256, string SnapshotPath, UnloadObservation Failure, string Scope);
public sealed record CandidateMigrationFailure(int SchemaVersion, int Cycle, bool Rejected, string? Code, bool StateAndAcceptedCodeHeld, long OldMethodBefore, long OldMethodAfter,
    long CandidateMethodResult, bool CandidateUnloaded, UnloadObservation Unload, string BeforeCanonicalState, string AfterCanonicalState, string CandidateSourceSha256, string AcceptedSourceSha256);
public sealed record ModuleThreadObservation(string Operation, int OwnerManagedThreadId, int WorkerManagedThreadId, string? ErrorCode, bool ActionCompleted,
    string BeforeCanonicalSnapshot, string AfterCanonicalSnapshot, string BeforeModuleSourceSha256, string AfterModuleSourceSha256, string BeforeModuleVersionId, string AfterModuleVersionId,
    int BeforeGeneration, int AfterGeneration, string[] BeforeRegistrations, string[] AfterRegistrations, long SameOwnerMethodBefore, long SameOwnerMethodAfter, bool AttemptedOutputExists, string Scope);
public sealed class CoreClrReport
{
    public int SchemaVersion { get; set; } = 1;
    public string Event { get; set; } = "engine.reload.coreclr-suite";
    public string SuiteVersion { get; set; } = "w21-w28-windows-reload-alpha-v1";
    public string Status { get; set; } = "failed";
    public string FixtureSha256 { get; set; } = "";
    public int ProcessId { get; set; }
    public string Runtime { get; set; } = "";
    public string? ModifiableAssemblies { get; set; }
    public int ApplyUpdateCallCount { get; set; }
    public string FinalPositionRaw { get; set; } = "";
    public string FinalStateSha256 { get; set; } = "";
    public long ManagedHeapBytesAfterCollection { get; set; }
    public long WorkingSetBytes { get; set; }
    public CompilerProvenance[] CompilerFiles { get; set; } = [];
    public CompilerProvenance[] ReferenceFiles { get; set; } = [];
    public ReloadCheck[] Checks { get; set; } = [];
    public MethodCycle[] Cycles { get; set; } = [];
    public UnloadObservation[] Unloads { get; set; } = [];
    public ReloadTiming[] Timings { get; set; } = [];
    public string[] Limitations { get; set; } = ["Fixed static long(long,long) method-body policy, no arbitrary C# Hot Reload, active stack/thread/async/native callback preservation.",
        "Gameplay Module owns transient assembly/delegates only; Host DTO owns all persistent raw values. Managed native-callback lease tests ownership, not OS native callback execution.",
        "Actual restarted Runner evidence belongs to the root harness. Managed heap/RSS are observations, not whole-runtime memory leak certification.", "Windows x64 only; ARM64/Mobile remain unverified."];
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CodeUpdateResult))]
[JsonSerializable(typeof(CoreClrReport))]
[JsonSerializable(typeof(MethodCycle[]))]
[JsonSerializable(typeof(UnloadObservation[]))]
[JsonSerializable(typeof(RestartRequired))]
[JsonSerializable(typeof(CandidateMigrationFailure))]
[JsonSerializable(typeof(FailureObservation[]))]
[JsonSerializable(typeof(ModuleThreadObservation[]))]
public partial class CoreClrJsonContext : JsonSerializerContext;
