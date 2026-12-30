using Engine.Gameplay;
using Engine.Gameplay.Development;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Samples.GravityGate;

public sealed record DevelopmentSuiteReport(string Status, int ProcessId, GameBuildIdentity BuildIdentity, DevSourceIdentity SourceIdentity,
    GameCheck[] Checks, string[] OperationDirectories, string Scope);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(DevelopmentSuiteReport))]
public partial class DevelopmentSampleJson : JsonSerializerContext;

public static class DevelopmentProgram
{
    private static string? Option(string[] args, string name) { int index = Array.IndexOf(args, name); return index >= 0 && index + 1 < args.Length ? args[index + 1] : null; }
    private static string Required(string[] args, string name) => Option(args, name) ?? throw new GameException("DEV_CLI_ARGUMENT_" + name);
    private static IDevCodeProvider Code(GravityGateModule module, string evidence, DevSnapshot? restored, string restoreMode)
    {
        string path = Path.Combine(module.ContentRoot, "GravityGateGoalRule.cs");
#if !NATIVE_AOT_GAME_DEVELOPMENT
        return new DevelopmentCoreClrCodeProvider(path, evidence, restoreMode == "exact" ? restored?.State.Goal : null);
#else
        return new DevelopmentNativeCodeProvider(path);
#endif
    }
    public static int Run(string[] args)
    {
        try
        {
            var module = (GravityGateModule)GameRegistry.GravityGate.Factory();
            string output = Required(args, "--output"), input = Required(args, "--input"), shaders = Required(args, "--shaders"), developmentShaders = Required(args, "--development-shaders");
            var source = new DevSourceIdentity(Required(args, "--source-revision"), Required(args, "--source-scope-sha"), DevelopmentCompiledIdentity.GoalSourceSha256, [Path.Combine(module.ContentRoot, "GravityGateGoalRule.cs")]);
            if (!GameFormat.IsHash(source.SourceScopeSha256)) throw new GameException("DEV_SOURCE_SCOPE_HASH");
            if(args.Contains("--development-automatic-gi-contracts"))
            {
                var value = new DevAutomaticAssetObservation("Ready", null, 7, 3, new string('a',64), new string('b',64), 10, true);
                string wire = JsonSerializer.Serialize(value, DevelopmentJson.Default.DevAutomaticAssetObservation);
                if (JsonSerializer.Deserialize(wire, DevelopmentJson.Default.DevAutomaticAssetObservation) != value) throw new GameException("DEV_AUTOMATIC_GI_JSON_ROUNDTRIP");
                var config = new DevelopmentAutomaticGiConfiguration("capture.dpv", [2,3], new() { ["floor"]="room",["gate"]="door" },ReuseCaptureDevice:false);
                var copy = JsonSerializer.Deserialize(JsonSerializer.Serialize(config, DevelopmentAutomaticGiJson.Default.DevelopmentAutomaticGiConfiguration),
                    DevelopmentAutomaticGiJson.Default.DevelopmentAutomaticGiConfiguration)!;
                if (!copy.ObjectIds.SequenceEqual(config.ObjectIds) || copy.MaterialRoles["gate"] != "door" || copy.MaximumSourceAgeMilliseconds != 0 || copy.ReuseCaptureDevice)
                    throw new GameException("DEV_AUTOMATIC_GI_CONFIG_ROUNDTRIP");
                var replacement=new DevRequest(1,2,Guid.NewGuid().ToString("D"),1,"gpuReplaceCommit",GpuToken:Guid.NewGuid().ToString("D"),GpuRetiredConnectionId:Guid.NewGuid().ToString("D"));
                if(JsonSerializer.Deserialize(JsonSerializer.Serialize(replacement,DevelopmentJson.Default.DevRequest),DevelopmentJson.Default.DevRequest)!=replacement)
                    throw new GameException("DEV_GPU_REPLACEMENT_JSON_ROUNDTRIP");
                Console.WriteLine("automatic-gi sourcegen contracts passed"); return 0;
            }
            if(args.Contains("--development-texture-suite")){DevelopmentTextureSuite.Run(module,input,shaders,developmentShaders,source,output);return 0;}
            if(args.Contains("--development-game-session-suite")){DevelopmentGameSessionSuite.Run(module,input,source,output);return 0;}
            if(args.Contains("--development-buffer-suite")){DevelopmentBufferSuite.Run(module,input,shaders,developmentShaders,source,output);return 0;}
            if(args.Contains("--development-preview-state-suite")){DevelopmentPreviewStateSuite.Run(module,input,shaders,developmentShaders,source,output);return 0;}
            if(args.Contains("--development-compact-suite")){DevelopmentCompactSuite.Run(module,input,shaders,developmentShaders,source,output);return 0;}
            if (args.Contains("--development-preview-suite")) { PreviewSuite(module, shaders, developmentShaders, source, output); return 0; }
            if (args.Contains("--development-advance-suite")) { AdvanceSuite(module, shaders, developmentShaders, source, output); return 0; }
            if (args.Contains("--development-suite")) { Suite(module, input, shaders, developmentShaders, source, output); return 0; }
            var tape = InputRouter.Read(input); string mode = Option(args, "--restore-mode") ?? "exact";
            if (mode is not ("exact" or "code-change")) throw new GameException("DEV_RESTORE_MODE");
            DevSnapshot? snapshot = Option(args, "--snapshot") is { } path ? DevelopmentFormat.ReadSnapshot(path) : null;
            using var code = Code(module, Path.Combine(output, "code-evidence"), snapshot, mode);
            using var presentation = new DevelopmentPresentation(module, shaders, developmentShaders, Path.Combine(output, "renderer-evidence"), DevelopmentCompiledIdentity.ModuleSourceSha256,args.Contains("--gpu-display"));
            if (Option(args, "--automatic-gi") is { } gi) presentation.EnableAutomaticGi(gi);
            if (Option(args, "--atmosphere") is { } atmosphere) presentation.EnableAtmosphere(atmosphere);
            if (Option(args, "--water") is { } water) presentation.EnableWater(water);
            GameScene editedScene = Option(args, "--scene") is { } scenePath ? ReadScene(scenePath) : module.CreateScene();
            var session = new DevelopmentSession(module, editedScene, snapshot?.State.Game.InputTape ?? tape, code.Identity, presentation.InitialVisual, snapshot?.State.Game.LiveInput ?? false);
            if (snapshot is not null) session.Restore(snapshot, mode == "exact" ? DevRestoreMode.Exact : DevRestoreMode.CodeChange, code.Identity);
            string runId = Required(args, "--run-id"); int generation = int.Parse(Required(args, "--generation"), System.Globalization.CultureInfo.InvariantCulture);
            // Server's output directory is a fresh sibling, while code/renderer observations keep their own new directories.
            using var server = new DevelopmentServer(session, code, args.Contains("--cpu") ? null : presentation, GameEvidence.Identity(), source, runId, generation, Path.Combine(output, "operations"),args.Contains("--gpu-display"));
            server.Serve(Console.OpenStandardInput(), Console.OpenStandardOutput()); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error is GameException game ? game.Code : error.ToString()); return 1; }
    }
    private static GameScene ReadScene(string path)
    {
        byte[] bytes = File.ReadAllBytes(path); using var document = GameFormat.ParseStrict(bytes);
        var scene = JsonSerializer.Deserialize(bytes, GameJson.Default.GameScene) ?? throw new GameException("DEV_SCENE_JSON"); return ScenePrefab.ValidateAndClone(scene);
    }
    private static void AdvanceSuite(GravityGateModule module, string shaders, string developmentShaders, DevSourceIdentity source, string output)
    {
        GameFormat.NewDirectory(output); var checks = new List<GameCheck>(); var directories = new List<string>();
        const string runId = "65000000-0000-4000-8000-000000000099";
        void Check(string name, bool passed, string detail = "") { checks.Add(new(name, passed, detail)); if (!passed) throw new GameException("DEV_ADVANCE_SUITE_" + name); }
        (DevelopmentSession Strict, DevelopmentSession Batched, DevelopmentServer Server, IDevCodeProvider Code, DevelopmentPresentation Presentation, string Directory) Scenario(string name, InputTape tape, bool legacy = false)
        {
            string directory = Path.Combine(output, name); Directory.CreateDirectory(directory); directories.Add(directory);
            var provider = Code(module, Path.Combine(directory, "code-evidence"), null, "exact");
            var presentation = new DevelopmentPresentation(module, shaders, developmentShaders, Path.Combine(directory, "renderer-evidence"), DevelopmentCompiledIdentity.ModuleSourceSha256);
            var scene = module.CreateScene(); var strict = new DevelopmentSession(module, scene, tape, provider.Identity, presentation.InitialVisual);
            var batched = new DevelopmentSession(module, scene, tape, provider.Identity, presentation.InitialVisual);
            if (legacy) { Restore64Hz(module, strict); Restore64Hz(module, batched); }
            var server = new DevelopmentServer(batched, provider, null, GameEvidence.Identity(), source, runId, 1, Path.Combine(directory, "operations"));
            _ = server.Ready(); return (strict, batched, server, provider, presentation, directory);
        }
        void StrictTicks(DevelopmentSession session, int count)
        {
            for (int i = 0; i < count; i++)
            {
                var state = session.Snapshot().State.Game;
                if (state.State.Phase != "playing" || state.Pending.Length == 0 && state.State.Tick >= state.InputTape.Frames.Length) break;
                session.CommitPrepared(session.PrepareCommand("tick"));
            }
        }
        var closed = Scenario("closed-equivalence", GravityGateModule.Tape("closed")); using (closed.Code) using (closed.Presentation) using (closed.Server)
        {
            int sequence = 0;
            DevReply Send(string action, int? count = null, DevDataTransaction? transaction = null) => closed.Server.Execute(new(1, ++sequence, runId, 1, action, Transaction: transaction, TickCount: count));
            closed.Strict.CommitPrepared(closed.Strict.PrepareCommand("play")); Check("closed-play", Send("play").Status == "ok");
            foreach (int count in new[] { 1, 7, 16, 16, 16, 8 })
            {
                StrictTicks(closed.Strict, count); var reply = Send("advance", count);
                Check("closed-full-state-" + reply.Snapshot.State.Game.State.Tick, reply.Status == "ok" && reply.Timings.Single().ActualAdvancedTicks == count && closed.Strict.CanonicalState == closed.Batched.CanonicalState,
                    "Complete input/pending, raw physics, data and per-tick journal equivalence.");
            }
            var tx = new DevDataTransaction("65000000-0000-4000-8000-000000000001", 0, "gate-disabled-before-next-batch", [new(GravityGateModule.GateId, 4, "bool", false)]);
            closed.Strict.CommitPrepared(closed.Strict.PrepareCommand("queueData", tx)); Check("queue-before-batch", Send("queueData", transaction: tx).Status == "ok");
            StrictTicks(closed.Strict, 7); var data = Send("advance", 7);
            Check("queued-data-first-tick65", data.Transactions is [{ AppliedTick: 65, BeforeRevision: 0, AfterRevision: 1 }] && closed.Strict.CanonicalState == closed.Batched.CanonicalState);
            string before = closed.Batched.CanonicalState;
            foreach (int count in new[] { 0, 17 })
            {
                var rejected = Send("advance", count);
                Check("reject-count-" + count, rejected.Status == "rejected" && rejected.Code == "DEV_ADVANCE_BOUNDS" && rejected.Timings.Single().ActualAdvancedTicks == 0 && before == closed.Batched.CanonicalState);
            }
            var forbidden = Send("pause", 1); Check("forbid-count-other-action", forbidden.Status == "rejected" && forbidden.Code == "DEV_IPC_PAYLOAD" && before == closed.Batched.CanonicalState);
            var index = DevelopmentFormat.Parse(File.ReadAllBytes(Path.Combine(closed.Directory, "operations", "operation-observations.json")), DevelopmentJson.Default.DevOperationIndexArray);
            var advances = index.Where(x => x.Action == "advance").ToArray();
            Check("compact-index", advances.Length == 9 && advances.All(x => x.File.StartsWith("advance-", StringComparison.Ordinal)));
            var first = advances[0]; byte[] bytes = File.ReadAllBytes(Path.Combine(closed.Directory, "operations", first.File));
            var observation = DevelopmentFormat.Parse(bytes, DevelopmentJson.Default.DevAdvanceObservation);
            Check("compact-bounded-binding", bytes.Length < 65536 && GameFormat.Hash(bytes) == first.Sha256 && observation.ActualAdvancedTicks == 1 && observation.BeforeTick == 0 && observation.AfterTick == 1 && observation.AfterStateSha256 == first.AfterStateSha256 && observation.FrameKey is null);
            Check("compact-no-whole-copy", !DevelopmentFormat.Utf8.GetString(bytes).Contains("beforeSnapshot", StringComparison.Ordinal) && !DevelopmentFormat.Utf8.GetString(bytes).Contains("canonicalState", StringComparison.Ordinal));
        }
        foreach (bool legacy in new[] { false, true })
        {
            int goalTick = legacy ? 112 : 103;
            var goal = Scenario(legacy ? "goal-partial-batch-64hz" : "goal-partial-batch", GravityGateModule.Tape("open"), legacy);
            using var code = goal.Code; using var presentation = goal.Presentation; using var server = goal.Server;
            int sequence = 0; DevReply Send(string action, int? count = null) => goal.Server.Execute(new(1, ++sequence, runId, 1, action, TickCount: count));
            goal.Strict.CommitPrepared(goal.Strict.PrepareCommand("play")); Check("goal-play", Send("play").Status == "ok");
            for (int i = 0; i < goalTick / 15; i++)
            {
                StrictTicks(goal.Strict, 15); var prefix = Send("advance", 15);
                Check($"goal{goalTick}-prefix-{i}", prefix.Status == "ok" && prefix.Timings.Single().ActualAdvancedTicks == 15 &&
                    prefix.Snapshot.State.Game.Pending is [var pending] && pending.Tick == (i + 1) * 15 + 1);
            }
            StrictTicks(goal.Strict, 15); var final = Send("advance", 15);
            Check($"goal-stops{goalTick}-after{goalTick % 15}", final.Status == "ok" && final.Timings.Single().ActualAdvancedTicks == goalTick % 15 &&
                final.Snapshot.State.Game.State.Tick == goalTick && final.Snapshot.State.Game is { State.Phase: "goal", Pending: [] } &&
                goal.Strict.CanonicalState == goal.Batched.CanonicalState);
        }
        var end = Scenario("input-end", GravityGateModule.Tape("closed", 10)); using (end.Code) using (end.Presentation) using (end.Server)
        {
            int sequence = 0; DevReply Send(string action, int? count = null) => end.Server.Execute(new(1, ++sequence, runId, 1, action, TickCount: count));
            end.Strict.CommitPrepared(end.Strict.PrepareCommand("play")); Check("end-play", Send("play").Status == "ok"); StrictTicks(end.Strict, 16);
            var partial = Send("advance", 16); Check("input-end-after10", partial.Status == "ok" && partial.Timings.Single().ActualAdvancedTicks == 10 && end.Strict.CanonicalState == end.Batched.CanonicalState);
            string before = end.Batched.CanonicalState; var empty = Send("advance", 16);
            Check("input-end-no-invented-tick", empty.Status == "ok" && empty.Timings.Single().ActualAdvancedTicks == 0 && before == end.Batched.CanonicalState);
            Check("pause-after-batch", Send("pause").Status == "ok"); before = end.Batched.CanonicalState;
            var paused = Send("advance", 1); Check("paused-rejection-held", paused.Status == "rejected" && paused.Code == "DEV_RUN_MODE" && before == end.Batched.CanonicalState);
        }
        Check("old-request-json-preserved", !JsonSerializer.Serialize(new DevRequest(1, 1, runId, 1, "snapshot"), DevelopmentJson.Default.DevRequest).Contains("tickCount", StringComparison.Ordinal));
        GameEvidence.Write(Path.Combine(output, "report.json"), new DevelopmentSuiteReport("passed", Environment.ProcessId, GameEvidence.Identity(), source, checks.ToArray(), directories.ToArray(),
            "Bounded CPU advance path; exact full-state/per-tick journal equivalence and compact observation. GPU/GUI timing is verified separately."), DevelopmentSampleJson.Default.DevelopmentSuiteReport);
    }
    private static void PreviewSuite(GravityGateModule module, string shaders, string developmentShaders, DevSourceIdentity source, string output)
    {
        GameFormat.NewDirectory(output); var checks = new List<GameCheck>(); var directories = new List<string>();
        const string runId = "65000000-0000-4000-8000-000000000099";
        void Check(string name, bool passed, string detail = "") { checks.Add(new(name, passed, detail)); if (!passed) throw new GameException("DEV_PREVIEW_SUITE_" + name); }
        (DevelopmentSession Strict, DevelopmentSession Preview, DevelopmentServer Server, IDevCodeProvider Code, DevelopmentPresentation Presentation) Scenario(string name, InputTape tape, bool legacy = false)
        {
            string directory = Path.Combine(output, name); Directory.CreateDirectory(directory); directories.Add(directory);
            var provider = Code(module, Path.Combine(directory, "code-evidence"), null, "exact");
            var presentation = new DevelopmentPresentation(module, shaders, developmentShaders, Path.Combine(directory, "renderer-evidence"), DevelopmentCompiledIdentity.ModuleSourceSha256);
            var scene = module.CreateScene(); var strict = new DevelopmentSession(module, scene, tape, provider.Identity, presentation.InitialVisual);
            var preview = new DevelopmentSession(module, scene, tape, provider.Identity, presentation.InitialVisual);
            if (legacy) { Restore64Hz(module, strict); Restore64Hz(module, preview); }
            var server = new DevelopmentServer(preview, provider, null, GameEvidence.Identity(), source, runId, 1, Path.Combine(directory, "operations"));
            Check(name + "-capability", server.Ready().Capabilities.LightweightPreview == true);
            return (strict, preview, server, provider, presentation);
        }
        bool Equal(DevelopmentSession strict, DevelopmentSession preview) => DevelopmentFormat.SnapshotJson(strict.Snapshot()) == DevelopmentFormat.SnapshotJson(preview.Snapshot());
        var closed = Scenario("closed", GravityGateModule.Tape("closed")); using (closed.Code) using (closed.Presentation) using (closed.Server)
        {
            int sequence = 0; DevReply Full(string action, DevDataTransaction? tx = null) => closed.Server.Execute(new(1, ++sequence, runId, 1, action, Transaction: tx));
            DevPreviewReply Preview(int count) => closed.Server.ExecutePreview(new(1, ++sequence, runId, 1, "previewAdvance", TickCount: count));
            closed.Strict.CommitPrepared(closed.Strict.PrepareCommand("play")); Check("closed-play", Full("play").Status == "ok");
            foreach (int count in new[] { 1, 7, 16, 16, 16, 8 })
            {
                string before = closed.Preview.PreviewState().GameStateSha256;
                closed.Strict.CommitPrepared(closed.Strict.PrepareTicks(count)); var reply = Preview(count);
                Check("closed-equal-" + reply.View.Game.Tick, reply.Status == "ok" && reply.BeforeGameStateSha256 == before && reply.Timings.Single().ActualAdvancedTicks == count && Equal(closed.Strict, closed.Preview));
                byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(reply, DevelopmentJson.Default.DevPreviewReply);
                var parsed = DevelopmentFormat.Parse(bytes, DevelopmentJson.Default.DevPreviewReply);
                Check("closed-compact-" + reply.View.Game.Tick, bytes.Length < 65536 && parsed.View == reply.View && parsed.Frame is null && !DevelopmentFormat.Utf8.GetString(bytes).Contains("\"snapshot\":", StringComparison.Ordinal));
            }
            var tx = new DevDataTransaction("65000000-0000-4000-8000-000000000001", 0, "preview-gate-disabled", [new(GravityGateModule.GateId, 4, "bool", false)]);
            closed.Strict.CommitPrepared(closed.Strict.PrepareCommand("queueData", tx)); Check("queued-data", Full("queueData", tx).Status == "ok");
            closed.Strict.CommitPrepared(closed.Strict.PrepareTicks(7)); var data = Preview(7);
            Check("data-fallback-identical65", data.Status == "ok" && data.View.DataRevision == 1 && Equal(closed.Strict, closed.Preview) && closed.Preview.Snapshot().State.DataJournal is [{ AppliedTick: 65 }]);
            string held = closed.Preview.CanonicalState;
            foreach (int count in new[] { 0, 17 })
            { var rejected = Preview(count); Check("count-reject-" + count, rejected.Status == "rejected" && rejected.Code == "DEV_ADVANCE_BOUNDS" && held == closed.Preview.CanonicalState); }
            var misplaced = closed.Server.Execute(new(1, ++sequence, runId, 1, "pause", TickCount: 1));
            Check("other-action-count-reject", misplaced.Status == "rejected" && held == closed.Preview.CanonicalState);
            var checkpoint = Full("snapshot"); Check("strict-checkpoint-latest", checkpoint.Status == "ok" && DevelopmentFormat.SnapshotJson(checkpoint.Snapshot) == DevelopmentFormat.SnapshotJson(closed.Strict.Snapshot()));
            var stale = closed.Preview.PreparePreviewTicks(1); Check("prepare-no-publication", held == closed.Preview.CanonicalState);
            _ = Full("pause"); string paused = closed.Preview.CanonicalState;
            try { closed.Preview.CommitPreview(stale); Check("stale-candidate-reject", false); }
            catch (GameException error) { Check("stale-candidate-reject", error.Code == "DEV_CANDIDATE_STALE" && paused == closed.Preview.CanonicalState); }
        }
        foreach (bool legacy in new[] { false, true })
        {
            int goalTick = legacy ? 112 : 103;
            var goal = Scenario(legacy ? "goal-64hz" : "goal", GravityGateModule.Tape("open"), legacy);
            using var code = goal.Code; using var presentation = goal.Presentation; using var server = goal.Server;
            int sequence = 0; goal.Strict.CommitPrepared(goal.Strict.PrepareCommand("play"));
            Check("goal-play", goal.Server.Execute(new(1, ++sequence, runId, 1, "play")).Status == "ok");
            DevPreviewReply? final = null;
            for (int i = 0; i <= goalTick / 15; i++)
            {
                goal.Strict.CommitPrepared(goal.Strict.PrepareTicks(15));
                final = goal.Server.ExecutePreview(new(1, ++sequence, runId, 1, "previewAdvance", TickCount: 15));
                Check($"goal{goalTick}-equal-{i}", final.Status == "ok" && final.Timings.Single().ActualAdvancedTicks == Math.Min(15, goalTick - i * 15) && Equal(goal.Strict, goal.Preview));
            }
            Check($"goal-partial{goalTick % 15}-stops{goalTick}", final!.View.Game.Tick == goalTick && final.View.Game.Phase == "goal" &&
                goal.Preview.Snapshot().State.Game.Pending.Length == 0);
        }
        var end = Scenario("input-end", GravityGateModule.Tape("closed", 10)); using (end.Code) using (end.Presentation) using (end.Server)
        {
            int sequence = 0; end.Strict.CommitPrepared(end.Strict.PrepareCommand("play")); _ = end.Server.Execute(new(1, ++sequence, runId, 1, "play"));
            end.Strict.CommitPrepared(end.Strict.PrepareTicks(16)); var partial = end.Server.ExecutePreview(new(1, ++sequence, runId, 1, "previewAdvance", TickCount: 16));
            Check("end-partial10-identical", partial.Status == "ok" && partial.Timings.Single().ActualAdvancedTicks == 10 && Equal(end.Strict, end.Preview));
            string held = end.Preview.CanonicalState; var empty = end.Server.ExecutePreview(new(1, ++sequence, runId, 1, "previewAdvance", TickCount: 16));
            Check("end-no-invented-tick", empty.Status == "ok" && empty.Timings.Single().ActualAdvancedTicks == 0 && held == end.Preview.CanonicalState);
        }
        GameEvidence.Write(Path.Combine(output, "report.json"), new DevelopmentSuiteReport("passed", Environment.ProcessId, GameEvidence.Identity(), source, checks.ToArray(), directories.ToArray(),
            "CPU typed lightweight preview; exact complete snapshot/journal equivalence with strict advance, bounded preview JSON and checkpoint safety. GPU/color timing verified separately."), DevelopmentSampleJson.Default.DevelopmentSuiteReport);
    }
    // Exercise the saved 64 Hz contract through the normal restore path. Fresh sessions stay at the default.
    internal static void Restore64Hz(GravityGateModule module, DevelopmentSession session)
    {
        var initial = session.Snapshot().State;
        var game = new GameSession(module, initial.RuntimeScene, initial.Game.InputTape, liveInput: false, fixedTicksPerSecond: 64);
        session.Restore(DevelopmentFormat.Seal(initial with { Game = game.Snapshot() }), DevRestoreMode.Exact, initial.Goal);
    }

    private static void Suite(GravityGateModule module, string input, string shaders, string developmentShaders, DevSourceIdentity source, string output)
    {
        GameFormat.NewDirectory(output); var checks = new List<GameCheck>(); var directories = new List<string>(); var tape = InputRouter.Read(input);
        void Check(string name, bool passed, string detail = "") { checks.Add(new(name, passed, detail)); if (!passed) throw new GameException("DEV_SUITE_" + name); }
        (DevelopmentSession Session, DevelopmentServer Server, IDevCodeProvider Code, DevelopmentPresentation Presentation) Scenario(string name, InputTape? selectedTape = null, bool legacy = false)
        {
            string directory = Path.Combine(output, name); Directory.CreateDirectory(directory); directories.Add(directory);
            var provider = Code(module, Path.Combine(directory, "code-evidence"), null, "exact");
            var presentation = new DevelopmentPresentation(module, shaders, developmentShaders, Path.Combine(directory, "renderer-evidence"), DevelopmentCompiledIdentity.ModuleSourceSha256);
            var session = new DevelopmentSession(module, module.CreateScene(), selectedTape ?? tape, provider.Identity, presentation.InitialVisual);
            if (legacy) Restore64Hz(module, session);
            var server = new DevelopmentServer(session, provider, null, GameEvidence.Identity(), source, "65000000-0000-4000-8000-000000000099", 1, Path.Combine(directory, "operations"));
            _ = server.Ready(); return (session, server, provider, presentation);
        }
        var data = Scenario("data", GravityGateModule.Tape("closed")); using (data.Code) using (data.Presentation) using (data.Server)
        {
            int sequence = 0; DevReply Send(string action, DevDataTransaction? tx = null, string? undo = null) => data.Server.Execute(new(1, ++sequence, "65000000-0000-4000-8000-000000000099", 1, action, tx, undo));
            Check("play", Send("play").Status == "ok"); for (int i = 0; i < 32; i++) Check("tick-" + i, Send("tick").Status == "ok"); _ = Send("pause");
            var transaction = new DevDataTransaction("65000000-0000-4000-8000-000000000001", 0, "gate-disabled", [new(GravityGateModule.GateId, 4, "bool", false)]);
            Check("queue-data", Send("queueData", transaction).Status == "ok"); var step = Send("step"); Check("data-boundary33", step.Transactions is [{ AppliedTick: 33, BeforeRevision: 0, AfterRevision: 1 }] && step.Snapshot.State.Game.State.Tick == 33);
            for (int i = 33; i < 40; i++) Check("step-" + i, Send("step").Status == "ok"); Check("queue-undo", Send("undo", undo: transaction.TxId).Status == "ok");
            var undone = Send("step"); Check("undo-boundary41", undone.Transactions is [{ AppliedTick: 41, AfterRevision: 2 }] && undone.Snapshot.State.RuntimeScene.Boxes.Single(x => x.Id == GravityGateModule.GateId).Enabled);
            string before = data.Session.CanonicalState; var bad = Send("queueData", transaction with { TxId = "65000000-0000-4000-8000-000000000003", ExpectedRevision = 2, Changes = [new(GravityGateModule.GateId, 4, "bool", null, "2")] }); Check("raw-bool-reject-hold", bad.Status == "rejected" && before == data.Session.CanonicalState);
            var forbidden = data.Server.Execute(new(1, ++sequence, "65000000-0000-4000-8000-000000000099", 1, "pause", transaction)); Check("forbidden-payload-hold", forbidden.Status == "rejected" && before == data.Session.CanonicalState); Check("sequence-after-rejection", Send("snapshot").Status == "ok");
            var reset = Send("reset"); Check("reset-preserves-history", reset.Snapshot.State.DataRevision == 3 && reset.Snapshot.State.Game.State.Tick == 0 && reset.Snapshot.State.RuntimeScene.SceneSha256 == reset.Snapshot.State.EditedScene.SceneSha256 && reset.Snapshot.State.DataJournal.Length == 2);
        }
        CheckContact(false);
        CheckContact(true);
        CheckMethod(false);
        CheckMethod(true);

        void CheckContact(bool legacy)
        {
            var contact = Scenario(legacy ? "contact64-64hz" : "contact64", GravityGateModule.Tape("closed"), legacy); using (contact.Code) using (contact.Presentation) using (contact.Server)
            {
                int sequence = 0; DevReply Send(string action, DevDataTransaction? tx = null, string? undo = null) => contact.Server.Execute(new(1, ++sequence, "65000000-0000-4000-8000-000000000099", 1, action, tx, undo));
                _ = Send("play"); _ = Send("pause"); for (int i = 0; i < 64; i++) Check("contact-prefix-" + i, Send("step").Status == "ok");
                Check("real-last-contact-gate", contact.Session.Snapshot().State.Game.State.Body.LastContactId == GravityGateModule.GateId);
                var tx = new DevDataTransaction("66000000-0000-4000-8000-000000000001", 0, "gate-disabled-after-contact", [new(GravityGateModule.GateId, 4, "bool", false)]);
                Check("disable-existing-contact", Send("queueData", tx).Status == "ok");
                var advanced = Send("step");
                var body65 = advanced.Snapshot.State.Game.State.Body;
                Check("disabled65-effect", advanced.Status == "ok" && body65.Position.XRaw == (legacy ? -2139095040 : -2133739753) &&
                    body65.Velocity.XRaw == (legacy ? 536870912 : 687194768));
                string held = contact.Session.CanonicalState; var rejected = Send("undo", undo: tx.TxId); Check("reenable-overlap-hold", rejected.Status == "rejected" && held == contact.Session.CanonicalState);
                var body = advanced.Snapshot.State.Game.State.Body with { LastContactId = "66000000-0000-4000-8000-000000000099" };
                try { SpherePhysics.ValidateRest(body, advanced.Snapshot.State.RuntimeScene.Boxes); Check("missing-contact-reject", false); } catch (GameException error) { Check("missing-contact-reject", error.Code == "PHYSICS_CONTACT_ID"); }
                int end = legacy ? 136 : 120;
                for (int tick = 66; tick <= end; tick++) Check("disabled-step-" + tick, Send("step").Status == "ok");
                var final = contact.Session.Snapshot().State.Game;
                Check("disabled-goal" + end, final.State.Tick == end && final.State.Phase == "goal" && final.Pending.Length == 0 &&
                    final.State.Body.Position.XRaw == (legacy ? 13019119616 : 12970801232));
            }
        }

        void CheckMethod(bool legacy)
        {
            var method = Scenario(legacy ? "method-64hz" : "method", legacy: legacy); using (method.Code) using (method.Presentation) using (method.Server)
            {
                int sequence = 0; DevReply Send(string action, DevMethodCandidate? candidate = null) => method.Server.Execute(new(1, ++sequence, "65000000-0000-4000-8000-000000000099", 1, action, MethodCandidate: candidate));
                _ = Send("play"); _ = Send("pause"); for (int i = 0; i < 64; i++) Check("method-prefix-" + i, Send("step").Status == "ok");
                var before = method.Session.Snapshot(); Check("pending65", before.State.Game.Pending is [{ Tick: 65 }]);
                byte[] bytes = DevelopmentFormat.Utf8.GetBytes(DevelopmentGoalSource.Create(DevelopmentGoalSource.ChangedThreshold));
                var candidate = new DevMethodCandidate(Convert.ToBase64String(bytes), GameFormat.Hash(bytes), 1, "goal-threshold-4"); var changed = Send("method", candidate);
                if (method.Code.MethodUpdateSupported)
                {
                    Check("actual-method-applied", changed.Status == "ok" && changed.CodeUpdate is { Applied: true, Classification: "method-body-applied" } && changed.Snapshot.State.CodeEpoch == 2 && changed.Snapshot.State.SimEpoch == 2 && JsonSerializer.Serialize(before.State.Game, GameJson.Default.GameSave) == JsonSerializer.Serialize(changed.Snapshot.State.Game, GameJson.Default.GameSave));
                    int end = legacy ? 128 : 116;
                    for (int tick = 65; tick <= end; tick++)
                    {
                        var advanced = Send("step");
                        var game = advanced.Snapshot.State.Game;
                        Check("method-suffix-" + tick, advanced.Status == "ok" && game.State.Tick == tick);
                        if (tick == 65) Check("threshold4-first", game.State.Body.Position.XRaw == (legacy ? 402653184 : 202722457));
                        if (tick == (legacy ? 112 : 103)) Check("threshold4-past-goal3", game.State.Phase == "playing" &&
                            game.State.Body.Position.XRaw == (legacy ? 13019119616 : 12970801235));
                        if (tick == 112) Check("threshold4-still-playing112", game.State.Phase == "playing" && game.Pending is [{ Tick: 113, Events.Length: 1 }] &&
                            game.State.Body.Position.XRaw == (legacy ? 13019119616 : 16063177687));
                        if (tick == 113) Check("threshold4-release113", game.State is { InputSequence: 3, HeldDriveRaw: 0 } && game.Pending is [{ Tick: 114 }]);
                        if (tick == end - 1) Check("threshold4-before-goal", game.State.Phase == "playing" &&
                            game.State.Body.Position.XRaw == (legacy ? 17045651456 : 17093969839));
                    }
                    var final = method.Session.Snapshot().State.Game;
                    Check("threshold4-goal" + end, final.State.Tick == end && final.State.InputCursor == end &&
                        final.State is { Phase: "goal", InputSequence: 3, HeldDriveRaw: 0 } && final.Pending.Length == 0 &&
                        final.State.Body.Position.XRaw == (legacy ? 17314086912 : 17437567223));
                    string held = method.Session.CanonicalState; byte[] invalid = DevelopmentFormat.Utf8.GetBytes("public static class ReloadGameplay { public static long Step(long stateRaw,long deltaRaw) => ; }"); var failed = Send("method", candidate with { SourceUtf8Base64 = Convert.ToBase64String(invalid), SourceSha256 = GameFormat.Hash(invalid), ExpectedCodeEpoch = 2 }); Check("actual-compile-failure-hold", failed.Status == "rejected" && failed.CodeUpdate?.Classification == "compile-failed" && held == method.Session.CanonicalState);
                }
                else Check("native-method-explicit-unsupported", changed.Status == "rejected" && changed.Code == "DEV_METHOD_UNSUPPORTED_RUNTIME" && DevelopmentFormat.SnapshotJson(before) == DevelopmentFormat.SnapshotJson(method.Session.Snapshot()));
                DevelopmentFormat.WriteSnapshot(Path.Combine(output, legacy ? "method-64hz-final-snapshot.json" : "method-final-snapshot.json"), method.Session.Snapshot());
            }
        }
        GameEvidence.Write(Path.Combine(output, "report.json"), new DevelopmentSuiteReport("passed", Environment.ProcessId, GameEvidence.Identity(), source, checks.ToArray(), directories.ToArray(), "CPU data/actual CoreCLR method subset; actual GPU/rebuild process tests are external"), DevelopmentSampleJson.Default.DevelopmentSuiteReport);
    }
}
