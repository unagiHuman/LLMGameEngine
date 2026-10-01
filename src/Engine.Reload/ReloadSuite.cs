using System.Diagnostics;
using System.Text.Json;

namespace Engine.Reload;

public sealed class HostSuiteReport
{
    public int SchemaVersion { get; set; } = 1;
    public string SuiteVersion { get; set; } = "w21-w28-windows-reload-alpha-v1";
    public string Event { get; set; } = "engine.reload.host-suite";
    public string Status { get; set; } = "failed";
    public string FixtureSha256 { get; set; } = "";
    public string Mode { get; set; } = "";
    public int ProcessId { get; set; }
    public ReloadCheck[] Checks { get; set; } = [];
    public ReloadTiming[] Timings { get; set; } = [];
    public string[] Limitations { get; set; } = ["This functional suite tests Host DTO, Data, schema and Snapshot. Actual code replacement and separate-process restart evidence are separate suites.", "Limited primitive Host has no allocator/RNG/jobs; this is not general ECS World Snapshot.", "Host owns no plugin Type, instance, delegate or native handle; temporary gameplay delegate is invocation-only."];
}

public static class ReloadHostSuite
{
    public static HostSuiteReport Run(string fixturePath, string output, string mode)
    {
        ReloadFormat.NewOutput(output); byte[] fixture = File.ReadAllBytes(fixturePath);
        using var parsed = ReloadFormat.Parse(fixture);
        if (parsed.RootElement.GetProperty("suiteVersion").GetString() != "w21-w28-windows-reload-alpha-v1" || parsed.RootElement.GetProperty("cycles").GetInt32() != 100)
            throw new ReloadException("RELOAD_FIXTURE");
        File.WriteAllBytes(Path.Combine(output, "fixture.json"), fixture);
        var report = new HostSuiteReport { FixtureSha256 = ReloadFormat.Hash(fixture), Mode = mode, ProcessId = Environment.ProcessId };
        var checks = new List<ReloadCheck>(); var timings = new List<double>(); var observations = new List<HostObservation>();
        void Check(string name, bool value, string detail) => checks.Add(new(name, value, detail));
        static string TxId(int id) => "33333333-3333-4333-8333-" + id.ToString("D12", System.Globalization.CultureInfo.InvariantCulture);
        static bool Reject(Action action, string code) { try { action(); return false; } catch (ReloadException error) { return error.Code == code; } }
        string inputHash = ReloadFormat.Hash("fixed-input-one"), codeHash = ReloadFormat.Hash("fixed-core-host-suite-code");
        var host = new ReloadHost(inputHash, codeHash);
        string initial = host.CanonicalState;
        host.Queue(new(TxId(1), 0, "set step", [new(2, ReloadFormat.Raw(ReloadFormat.Scale))]));
        observations.Add(new("queue-held", initial, host.CanonicalState, null, null, null));
        Check("queue-does-not-publish", initial == host.CanonicalState && host.PendingCount == 1, "Queue changes no authoritative State before Tick boundary.");
        var first = host.Tick(ReloadFormat.Scale, static (state, delta) => checked(state + delta));
        observations.Add(new("first-boundary", initial, host.CanonicalState, first, null, null));
        Check("boundary-apply-and-processing", first.Applied && host.Value(1) == ReloadFormat.Scale && host.Capture().Revision == 1 && host.Capture().Tick == 1, "Data candidate swaps before gameplay; input and step multiply as Q32.32.");
        Check("data-old-new-reason-tick", first.Transactions is [{ AppliedTick: 1, BeforeRevision: 0, AfterRevision: 1 }] && first.Transactions[0].Changes is [{ FieldId: 2, OldRaw: "0", NewRaw: "4294967296" }] && first.Transactions[0].Reason == "set step", "Recorded transaction contains reason and complete old/new values.");
        var threadSnapshot = host.Snapshot();
        var threadDescriptor = host.Capture().Descriptor with { SchemaVersion = 2, Fields = [new(1, "distance", "int64-q32.32", "0"), new(2, "step", "int64-q32.32", "0"), new(4, "added", "int64-q32.32", "9")] };
        var threadOperations = new (string Name, Action Action)[]
        {
            ("queue", () => host.Queue(new(TxId(8880), 1, "cross-thread mutation", [new(2, "8589934592")]))),
            ("tick", () => host.Tick(ReloadFormat.Scale, static (state, delta) => checked(state + delta))),
            ("undo", () => host.Undo(TxId(1), 1, TxId(8881), "cross-thread undo")),
            ("code", () => host.CommitCode(ReloadFormat.Hash("cross-thread-code"), "cross-thread code")),
            ("migration", () => host.Migrate(threadDescriptor)),
            ("migration-code", () => host.MigrateAndCommitCode(threadDescriptor, ReloadFormat.Hash("cross-thread-code"), "cross-thread migration-code")),
            ("restore", () => host.Restore(threadSnapshot)),
            ("capture", () => host.Capture()), ("snapshot", () => host.Snapshot()), ("journal", () => { _ = host.Journal; }),
            ("pending", () => { _ = host.PendingCount; }), ("value", () => host.Value(1)), ("canonical", () => { _ = host.CanonicalState; }), ("hash", () => { _ = host.StateSha256; })
        };
        var threadObservations = new List<HostThreadObservation>();
        foreach (var operation in threadOperations)
        {
            string beforeSnapshot = ReloadFormat.SnapshotJson(host.Snapshot());
            int workerId = -1; string? errorCode = null; bool completed = false;
            var thread = new Thread(() =>
            {
                workerId = Environment.CurrentManagedThreadId;
                try { operation.Action(); completed = true; }
                catch (ReloadException error) { errorCode = error.Code; }
                catch (Exception error) { errorCode = error.GetType().Name + ":" + error.Message; }
            });
            thread.Start(); if (!thread.Join(10000)) throw new ReloadException("HOST_THREAD_CONTROL_TIMEOUT");
            string afterSnapshot = ReloadFormat.SnapshotJson(host.Snapshot());
            var observed = new HostThreadObservation(operation.Name, host.OwnerManagedThreadId, workerId, errorCode, completed, beforeSnapshot, afterSnapshot,
                host.StateSha256, "Dedicated non-owner thread was joined. Authoritative State, pending queue and journal are inspected only by the owner before/after.");
            threadObservations.Add(observed);
            Check("single-owner-thread-" + operation.Name, workerId != host.OwnerManagedThreadId && errorCode == "RELOAD_WRONG_EXECUTION_THREAD" && !completed && beforeSnapshot == afterSnapshot,
                "Cross-thread action/read is rejected before observing or publishing mutable Host buffers; complete Snapshot bytes unchanged.");
        }
        File.WriteAllText(Path.Combine(output, "thread-affinity-observations.json"), JsonSerializer.Serialize(threadObservations.ToArray(), HostSuiteJsonContext.Default.HostThreadObservationArray) + "\n", ReloadFormat.Utf8);
        host.Undo(TxId(1), 1, TxId(2), "undo step"); string beforeUndo = host.CanonicalState;
        var undo = host.Tick(ReloadFormat.Scale, static (state, delta) => checked(state + delta));
        observations.Add(new("undo-boundary", beforeUndo, host.CanonicalState, undo, null, null));
        Check("undo-new-boundary-transaction", undo.Applied && host.Value(2) == 0 && host.Value(1) == ReloadFormat.Scale && undo.Transactions[0].UndoOf == TxId(1), "Undo is a new transaction and keeps accumulated position.");
        Check("undo-records-inverse", beforeUndo != host.CanonicalState && undo.Transactions[0].Changes is [{ OldRaw: "4294967296", NewRaw: "0" }], "Inverse old/new values are recorded.");
        Check("stale-undo-rejected", Reject(() => host.Undo(TxId(1), 1, TxId(3), "stale undo"), "UNDO_STALE"), "Old revision Undo cannot overwrite later changes.");
        void Invalid(string name, DataChange[] changes, string code, long? revision = null)
        {
            string before = host.CanonicalState; long epoch = host.Capture().CodeEpoch;
            host.Queue(new(TxId(10 + checks.Count), revision ?? host.Capture().Revision, name, changes));
            var result = host.Tick(ReloadFormat.Scale, static (state, delta) => checked(state + delta));
            observations.Add(new(name, before, host.CanonicalState, result, null, code));
            Check(name, !result.Applied && result.Code == code && host.CanonicalState == before && host.Capture().CodeEpoch == epoch && host.PendingCount == 0, "Failed whole candidate preserves all values/Tick/epoch and produces rejected transaction audit.");
        }
        Invalid("half-invalid-raw-retains-first-field", [new(2, "8589934592"), new(1, "01")], "RELOAD_RAW");
        Invalid("unknown-field-rejected", [new(2, "8589934592"), new(99, "9")], "DATA_UNKNOWN_FIELD");
        Invalid("duplicate-field-rejected", [new(2, "1"), new(2, "2")], "DATA_DUPLICATE_FIELD");
        Invalid("stale-revision-rejected", [new(2, "8589934592")], "DATA_STALE", 0);
        string beforeOverflow = host.CanonicalState;
        host.Queue(new(TxId(100), host.Capture().Revision, "overflow candidate", [new(1, long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture)), new(2, "1")]));
        var overflow = host.Tick(ReloadFormat.Scale, static (state, delta) => checked(state + delta));
        observations.Add(new("gameplay-overflow", beforeOverflow, host.CanonicalState, overflow, null, "GAMEPLAY_OVERFLOW"));
        Check("gameplay-overflow-rolls-data-back", !overflow.Applied && overflow.Code == "GAMEPLAY_OVERFLOW" && host.CanonicalState == beforeOverflow, "Gameplay exception cannot publish preceding valid Data changes.");
        var guarded = host.Tick(0, (state, delta) => { host.CommitCode(codeHash, "reentrant"); return state; });
        observations.Add(new("quiescence-guard", beforeOverflow, host.CanonicalState, guarded, null, "RELOAD_NOT_QUIESCENT"));
        Check("quiescence-guard", !guarded.Applied && guarded.Code == "RELOAD_NOT_QUIESCENT" && host.CanonicalState == beforeOverflow,
            "Reentrant mutation is returned as RELOAD_NOT_QUIESCENT and cannot alter State.");
        var snapshot = host.Snapshot();
        File.WriteAllText(Path.Combine(output, "snapshot.json"), ReloadFormat.SnapshotJson(snapshot) + "\n", ReloadFormat.Utf8);
        var restored = new ReloadHost(inputHash, codeHash); restored.Restore(snapshot);
        Check("full-snapshot-exact-state", restored.CanonicalState == host.CanonicalState && restored.Journal.Length == host.Journal.Length && restored.PendingCount == host.PendingCount, "All limited State, branch metadata, Data journal and queue are copied.");
        Check("snapshot-hash-corruption-rejected", Reject(() => restored.Restore(snapshot with { ContentSha256 = new string('0', 64) }), "SNAPSHOT_HASH"), "Corrupted Snapshot is rejected before publication.");
        var wrongInput = snapshot with { State = snapshot.State with { InputSha256 = new string('1', 64) } };
        wrongInput = wrongInput with { StateSha256 = ReloadFormat.Hash(ReloadFormat.Canonical(wrongInput.State)), ContentSha256 = ReloadFormat.SnapshotHash(wrongInput) };
        Check("snapshot-input-binding-rejected", Reject(() => restored.Restore(wrongInput), "SNAPSHOT_BINDING"), "Hash-valid wrong input binding is rejected.");
        var wrongNumeric = snapshot with { State = snapshot.State with { Descriptor = snapshot.State.Descriptor with { NumericContract = "float" } } };
        wrongNumeric = wrongNumeric with { StateSha256 = ReloadFormat.Hash(ReloadFormat.Canonical(wrongNumeric.State)), ContentSha256 = ReloadFormat.SnapshotHash(wrongNumeric) };
        Check("snapshot-numeric-rejected", Reject(() => restored.Restore(wrongNumeric), "DESCRIPTOR_SCHEMA"), "Hash-valid incompatible numeric contract is rejected.");
        Check("exact-restore-code-mismatch", Reject(() => new ReloadHost(inputHash, ReloadFormat.Hash("different-code")).Restore(snapshot), "SNAPSHOT_CODE"), "Exact restore requires matching code hash; restart-branch mode is explicit.");
        var restartHost = new ReloadHost(inputHash, ReloadFormat.Hash("different-code")); restartHost.Restore(snapshot, true, ReloadFormat.Hash("different-code"));
        Check("explicit-code-branch-on-restart", restartHost.Value(1) == host.Value(1) && restartHost.Capture().CodeEpoch == host.Capture().CodeEpoch + 1 && restartHost.Capture().Branches[^1].ParentId == host.Capture().BranchId,
            "Explicit changed-code restore preserves values and creates new Code/SimEpoch branch.");
        var schema = host.Capture().Descriptor with { SchemaVersion = 2, Fields = [new(1, "distance", "int64-q32.32", "0"), new(2, "step", "int64-q32.32", "0"), new(4, "added", "int64-q32.32", "9")] };
        var queuedHost = new ReloadHost(inputHash, codeHash); queuedHost.Queue(new(TxId(900), 0, "pending removed field", [new(3, "8")]));
        var queuedSnapshot = queuedHost.Snapshot(); var blockedMigration = queuedHost.Migrate(schema);
        Check("pending-layout-migration-rejected", !blockedMigration.Applied && blockedMigration.Code == "MIGRATION_PENDING_TRANSACTION" && queuedHost.Snapshot().ContentSha256 == queuedSnapshot.ContentSha256,
            "Pending commands must first apply or be explicitly canceled; migration does not silently rebase expected revision or remove queued fields.");
        ReloadHost.ValidateSnapshot(queuedHost.Snapshot(), inputHash);
        observations.Add(new("pending-layout-rejection", ReloadFormat.Canonical(queuedSnapshot.State), queuedHost.CanonicalState, null, blockedMigration, "MIGRATION_PENDING_TRANSACTION"));
        string beforeMigration = host.CanonicalState; var migration = host.Migrate(schema);
        observations.Add(new("fieldid-add-remove-rename", beforeMigration, host.CanonicalState, null, migration, null));
        Check("fieldid-rename-preserves-value", migration.Applied && host.Value(1) == ReloadFormat.Scale && host.Capture().Descriptor.Fields[0].Name == "distance", "Rename retains FieldId value independent of name/layout.");
        Check("explicit-add-default-remove-audit", host.Value(4) == 9 && migration.RemovedFields is [{ FieldId: 3, Raw: "7" }] && host.Capture().Descriptor.SchemaVersion == 2, "Add default and removed field/value audit are explicit.");
        string beforeBadMigration = host.CanonicalState;
        var bad = host.Migrate(schema with { SchemaVersion = 3, Fields = [new(1, "distance", "int64-q32.32", "0"), new(2, "step", "int64-q32.32", "0"), new(5, "broken", "int64-q32.32", "bad")] });
        observations.Add(new("migration-rejection", beforeBadMigration, host.CanonicalState, null, bad, "RELOAD_RAW"));
        Check("migration-midway-failure-preserves-version", !bad.Applied && host.CanonicalState == beforeBadMigration, "Descriptor, values, code and epochs survive a later invalid field.");
        var reset = host.Migrate(schema with { SchemaVersion = 3 }, reset: true);
        observations.Add(new("explicit-reset", beforeBadMigration, host.CanonicalState, null, reset, null));
        Check("explicit-reset-reports-lost-state", reset.Applied && reset.Reset && host.Value(1) == 0 && reset.RemovedFields.Any(v => v.FieldId == 1 && v.Raw == "4294967296"), "Reset is caller-selected and records discarded values.");
        var external = host.Capture(); external.Values[0] = new(1, "999"); external.Descriptor.Fields[0] = new(1, "hacked", "int64-q32.32", "0");
        Check("readonly-ownership-by-copy", host.Value(1) == 0 && host.Capture().Descriptor.Fields[0].Name == "distance", "Mutating external DTO arrays cannot mutate authoritative Host buffers.");
        Check("q32-nearest-even-positive-negative", ReloadFormat.Multiply(1, ReloadFormat.Scale / 2) == 0 && ReloadFormat.Multiply(3, ReloadFormat.Scale / 2) == 2 && ReloadFormat.Multiply(-3, ReloadFormat.Scale / 2) == -2, "Independent primitive tie boundaries retain nearest-even checked contract.");
        var sequential = new ReloadHost(inputHash, codeHash); var cycles = new List<ReloadCycleState>();
        for (int cycle = 1; cycle <= 100; cycle++)
        {
            var clock = Stopwatch.StartNew(); sequential.Queue(new(TxId(1000 + cycle), sequential.Capture().Revision, "CPU data cycle " + cycle, [new(2, ReloadFormat.Raw((cycle % 2 == 1 ? 1 : 2) * ReloadFormat.Scale))]));
            var tick = sequential.Tick(ReloadFormat.Scale, static (state, delta) => checked(state + delta)); clock.Stop(); timings.Add(clock.Elapsed.TotalMilliseconds);
            if (!tick.Applied) throw new ReloadException("CPU_SEQUENCE"); cycles.Add(new(cycle, sequential.CanonicalState, sequential.StateSha256));
        }
        Check("hundred-data-cycles-fixed-code", sequential.Value(1) == 150 * ReloadFormat.Scale && sequential.Capture().Tick == 100 && sequential.Capture().Revision == 100 && sequential.Capture().CodeEpoch == 0,
            "100 Data cycles use fixed compiled code; this is not claimed as 100 code replacements.");
        File.WriteAllText(Path.Combine(output, "cycle-states.json"), JsonSerializer.Serialize(cycles.ToArray(), ReloadJsonContext.Default.ReloadCycleStateArray) + "\n", ReloadFormat.Utf8);
        File.WriteAllText(Path.Combine(output, "final-snapshot.json"), ReloadFormat.SnapshotJson(sequential.Snapshot()) + "\n", ReloadFormat.Utf8);
        File.WriteAllText(Path.Combine(output, "host-observations.json"), JsonSerializer.Serialize(observations.ToArray(), HostSuiteJsonContext.Default.HostObservationArray) + "\n", ReloadFormat.Utf8);
        report.Checks = checks.ToArray(); report.Timings = [ReloadFormat.Timing("data", timings, 200, "Queue through successful boundary apply and fixed gameplay Tick, same process, no scheduling delay.")];
        report.Status = checks.All(c => c.Passed) ? "passed" : "failed"; return report;
    }
}
public sealed record HostObservation(string Name, string BeforeCanonicalState, string AfterCanonicalState, TickResult? TickResult, MigrationResult? MigrationResult, string? ExpectedFailureCode);
public sealed record HostThreadObservation(string Operation, int OwnerManagedThreadId, int WorkerManagedThreadId, string? ErrorCode, bool ActionCompleted, string BeforeCanonicalSnapshot, string AfterCanonicalSnapshot, string StateSha256, string Scope);

[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase)]
[System.Text.Json.Serialization.JsonSerializable(typeof(HostSuiteReport))]
[System.Text.Json.Serialization.JsonSerializable(typeof(HostObservation[]))]
[System.Text.Json.Serialization.JsonSerializable(typeof(HostThreadObservation[]))]
public partial class HostSuiteJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
