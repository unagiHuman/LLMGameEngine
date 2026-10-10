using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

// One actual Sample CPU product, including its existing strict legacy Game codecs.
// No renderer/device, reload compilation, private state authorship or old long suite.
internal static class LargeMutableGameChecks
{
    private const long S = LargeMutableScene.S;
    private const string Source = "public static long Step(long stateRaw,long deltaRaw)=>checked(stateRaw+deltaRaw);";
    private static long Logic(long value, long delta) => checked(value + delta);
    private static DevelopmentCommand Command(string action, params string[] arguments) => new(action, arguments);
    private static void Execute(IDevelopmentGame game, DevelopmentCommand command) => game.Execute(command, Logic);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string Json(Action<Utf8JsonWriter> action)
    { using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream)) { action(writer); writer.Flush(); } return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length)); }
    private static string Failure(Action action)
    { try { action(); return ""; } catch (Exception error) { return error is Engine.Physics.RigidBodyException rigid ? rigid.Code : error is EcsException ecs ? ecs.Code : error is DevelopmentException ? error.Message : error.GetType().Name + ":" + error.Message; } }
    private static void Vector(BinaryWriter writer, PhysicsVector3 value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
    private static void Handle(BinaryWriter writer, EcsEntityHandle value) { writer.Write(value.Index); writer.Write(value.Generation); }
    private static void Component(BinaryWriter writer, EcsComponent value)
    {
        writer.Write(value.ComponentId.ToString()); var fields = value.Fields; writer.Write(fields.Length);
        foreach (var field in fields)
        { writer.Write(field.FieldId.ToString()); writer.Write((uint)field.Value.Kind); writer.Write(field.Value.Raw); writer.Write(field.Value.Text is not null); if (field.Value.Text is { } text) writer.Write(text); writer.Write(field.Value.Reference is not null); if (field.Value.Reference is { } reference) writer.Write(reference.ToString()); }
    }
    private static void Dynamics(BinaryWriter writer, DynamicsStepResult value, MutableRigidTopologyEvent[] topology)
    {
        writer.Write(value.WarmContactCount); writer.Write(value.ContinuousImpactCount); writer.Write(value.DiscardedJointWarmStartCount); writer.Write(value.DiscardedContactWarmStartCount);
        writer.Write(value.Events.Length); foreach (var row in value.Events)
        { writer.Write(row.Substep); var contact = row.Contact; writer.Write(contact.BodyA); writer.Write(contact.BodyB); writer.Write(contact.ChildA); writer.Write(contact.ChildB); writer.Write(contact.FeatureId); Vector(writer, contact.Point); Vector(writer, contact.Normal); writer.Write(contact.PenetrationRaw); writer.Write(row.NormalImpulseRaw); Vector(writer, row.TangentImpulse); writer.Write(row.Continuous); writer.Write(row.ProximityBand); }
        void Trigger(TriggerEvent row) { writer.Write(row.Tick); writer.Write(row.Pair.ColliderA); writer.Write(row.Pair.ColliderB); writer.Write((uint)row.Kind); }
        writer.Write(value.TriggerEvents.Length); foreach (var row in value.TriggerEvents) Trigger(row);
        writer.Write(topology.Length); foreach (var row in topology) { Trigger(row.Physics); writer.Write(row.EntityA.ToString()); Handle(writer, row.HandleA); writer.Write(row.EntityB.ToString()); Handle(writer, row.HandleB); }
    }
    private static string Events(MutableRigidStepResult value)
    { using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true); Dynamics(writer, value.Dynamics, value.TopologyEvents); writer.Flush(); return Hash(stream.ToArray()); }
    private static string Result(MutableRigidStepChangesResult value)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true); Dynamics(writer, value.Dynamics, value.TopologyEvents); writer.Write(value.Ecs.Tick);
        writer.Write(value.Ecs.CreatedEntities.Length); foreach (var entity in value.Ecs.CreatedEntities)
        { writer.Write(entity.Id.ToString()); writer.Write(entity.Name); Handle(writer, entity.Handle); writer.Write(entity.Components.Length); foreach (var component in entity.Components) Component(writer, component); }
        writer.Write(value.Ecs.DestroyedEntities.Length); foreach (var entity in value.Ecs.DestroyedEntities) { writer.Write(entity.EntityId.ToString()); Handle(writer, entity.Handle); }
        writer.Write(value.Ecs.ComponentChanges.Length); foreach (var change in value.Ecs.ComponentChanges)
        { writer.Write(change.EntityId.ToString()); Handle(writer, change.Handle); writer.Write(change.ComponentId.ToString()); writer.Write(change.Component is not null); if (change.Component is { } component) Component(writer, component); }
        writer.Flush(); return Hash(stream.ToArray());
    }
    private static byte[] Metadata(IDevelopmentGame game, byte[] state, DevelopmentControl? control = null)
    {
        string hash = Hash(state); string canonical = Json(writer => { writer.WriteStartObject(); writer.WriteString("profile", game.Profile); writer.WriteNumber("tick", game.Tick); writer.WriteString("stateSha256", hash); writer.WriteEndObject(); });
        var reply = new DevelopmentReply(1, "success", null, Environment.ProcessId, "CoreCLR", Hash([]), game.Profile, game.Tick, control?.RunMode ?? "paused", control?.Revision ?? 0, control?.SimEpoch ?? 1,
            hash, canonical, hash, Hash([]), game.Inspect(), false, "cpu-fixture", 0);
        return JsonSerializer.SerializeToUtf8Bytes(reply, DevelopmentJson.Default.DevelopmentReply);
    }
    private static double Milliseconds(long started) => (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;

    private static string Checks()
    {
        var checks = new List<string>(); var hashes = new SortedDictionary<string, string>(); var errors = new SortedDictionary<string, string>();
        var large = new List<(int Bodies, int SaveBytes, int SessionBytes, int MetadataBytes, double Construct, double Step, double Save, double Load, string Initial, string Final)>();
        void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
        void Equal(byte[] a, byte[] b, string name) { Check(a.AsSpan().SequenceEqual(b), name); hashes.Add(name, Hash(a)); }
        void Reject(PhysicsLargeMutableGame subject, DevelopmentCommand command, string expected, string name)
        { byte[] before = subject.Save(); string actual = Failure(() => Execute(subject, command)); Check(actual == expected && before.AsSpan().SequenceEqual(subject.Save()), name + ";expected=" + expected + ";actual=" + (actual.Length == 0 ? "<no exception>" : actual)); errors.Add(name, actual); }
        void Canonical(PhysicsLargeMutableGame subject, string name)
        { byte[] saved = subject.Save(); Equal(saved, PhysicsLargeMutableGame.FromSave(saved).Save(), name + "-full-load-canonical"); Equal(saved, subject.Fork().Save(), name + "-trusted-fork"); var session = subject.Session; Check(subject.MeasureSnapshotLength() == saved.Length && session.MeasureSnapshotLength() == session.Save().Length, name + "-accepted-game-session-counting-length-exact"); }
        void SameStep(PhysicsLargeMutableGame subject, PhysicsLargeMutableGame reference, string name)
        { Execute(subject, Command("step")); Execute(reference, Command("step")); Equal(subject.Save(), reference.Save(), name + "-complete-save"); Check(Result(subject.LastStepChanges!) == Result(reference.LastStepChanges!), name + "-full-events-compact-final-differences"); hashes.Add(name + "-result", Result(subject.LastStepChanges!)); }

        foreach (var profile in new[] { PhysicsMutableProfile.LegacyBodies, PhysicsMutableProfile.Joints, PhysicsMutableProfile.Authoring })
        {
            var old = new PhysicsMutableGame(profile); byte[] initial = old.Save(); string name = "legacy" + (int)profile;
            Check(Encoding.ASCII.GetString(initial, 0, 8) == "MUTGAME" + (int)profile, name + "-original-codec"); Equal(initial, PhysicsMutableGame.FromSave(initial).Save(), name + "-initial-full-load"); Equal(initial, old.Fork().Save(), name + "-initial-fork");
            var args = new[] { MutableScene.Entity(900).ToString(), "legacy/note" }; Execute(old, new("entity-spawn", args)); byte[] pending = old.Save(); args[1] = "caller/mutation";
            Equal(pending, old.Save(), name + "-caller-pending-owned"); var loaded = PhysicsMutableGame.FromSave(pending); var fork = (PhysicsMutableGame)old.Fork(); Equal(pending, loaded.Save(), name + "-pending-load"); Equal(pending, fork.Save(), name + "-pending-fork");
            foreach (var legacyGame in new[] { old, loaded, fork }) Execute(legacyGame, Command("step"));
            Equal(old.Save(), loaded.Save(), name + "-one-step-load-suffix"); Equal(old.Save(), fork.Save(), name + "-one-step-fork-suffix"); Check(Events(old.LastStep!) == Events(loaded.LastStep!) && Events(old.LastStep!) == Events(fork.LastStep!), name + "-one-step-full-events");
        }

        var game = new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large1000, initialCount: 4); Canonical(game, "small-initial");
        Check(game.BodyCount == 4 && game.Session.ScaleProfile == RigidWorldScaleProfile.Test1024 && game.Session.World.ScaleProfile == EcsScaleProfile.Test2048
            && game.BodyCapacity == 1024 && game.SnapshotByteCapacity == 12 * 1024 * 1024 && game.Session.Physics.Planes.Length == 1 && game.UsesBoundedHistory
            && game.Save().AsSpan(0, 8).SequenceEqual("LMUTGM01"u8) && BinaryPrimitives.ReadUInt32LittleEndian(game.Save().AsSpan(8)) == 1, "small-explicit-world-ecs-game-capacities-plane-not-body-current-codec1");
        var batchArguments = new[] { "128" }; Execute(game, new("spawn-batch", batchArguments)); byte[] batchPending = game.Save(); batchArguments[0] = "1000";
        Check(game.BodyCount == 4 && game.ReservedBodyCount == 128 && game.PendingCount == 128 && game.BacklogCount == 0 && batchPending.AsSpan().SequenceEqual(game.Save()), "small-sync128-owned-acceptance-not-silent-split");
        var batchReference = PhysicsLargeMutableGame.FromSave(batchPending); using (var jobs = new JobScheduler(4)) { game.UseJobs(jobs); SameStep(game, batchReference, "small-sync128-jobs4-load-serial"); game.UseJobs(null); }
        Check(game.BodyCount == 132 && game.PendingCount == 0 && game.ReservedBodyCount == 0 && game.LastStepChanges!.Ecs.CreatedEntities.Length == 128, "small-sync128-complete-one-tick-publication");
        Execute(game, Command("spawn-split", "512")); Check(game.BodyCount == 132 && game.BacklogCount == 512 && game.ReservedBodyCount == 512 && game.PendingCount == 0, "small-explicit512-split-whole-reservation");
        Canonical(game, "small-split-pending"); var splitReference = PhysicsLargeMutableGame.FromSave(game.Save()); SameStep(game, splitReference, "small-split-first256");
        Check(game.BodyCount == 388 && game.BacklogCount == 256 && game.ReservedBodyCount == 256 && game.LastStepChanges!.Ecs.CreatedEntities.Length == 256, "small-split-first-tick256-backlog256");
        SameStep(game, splitReference, "small-split-second256"); Check(game.BodyCount == 644 && game.BacklogCount == 0 && game.ReservedBodyCount == 0, "small-split-second-tick-complete");

        var victim = game.CurrentBodies.First(body => body.Slot == 1); Execute(game, PhysicsLargeMutableGame.LifetimeCommand("select", victim)); Check(game.SelectedBody == victim && game.Inspect().Length == 2, "small-fulltuple-selection-aggregate-plus-one-body");
        var foreign = PhysicsLargeMutableGame.LifetimeCommand("select", victim); foreign.Arguments[3] = "1"; Reject(game, foreign, "LARGE_MUTABLE_GAME_LIFETIME", "small-foreign-fulltuple-collider-refused-held");
        Reject(game, PhysicsLargeMutableGame.LifetimeCommand("destroy", game.CurrentBodies[0]), "LARGE_MUTABLE_GAME_PROTECTED", "small-protected-sentinel-refused-held");
        var impulse = PhysicsLargeMutableGame.ImpulseCommand(victim, new(S / 64, 0, 0)); Execute(game, impulse); byte[] inputPending = game.Save(); impulse.Arguments[4] = "0";
        Check(game.PendingImpulseCount == 1 && inputPending.AsSpan().SequenceEqual(game.Save()), "small-owned-fulltuple-nonzero-impulse-pending");
        Reject(game, PhysicsLargeMutableGame.LifetimeCommand("destroy", victim), "LARGE_MUTABLE_GAME_PENDING_CONFLICT", "small-impulse-before-destroy-conflict-held");
        SameStep(game, PhysicsLargeMutableGame.FromSave(inputPending), "small-pending-impulse-restart");
        Execute(game, PhysicsLargeMutableGame.LifetimeCommand("destroy", victim)); Reject(game, PhysicsLargeMutableGame.ImpulseCommand(victim, new(S / 64, 0, 0)), "LARGE_MUTABLE_GAME_PENDING_CONFLICT", "small-destroy-before-impulse-conflict-held");
        byte[] deletePending = game.Save(); Canonical(game, "small-delete-pending"); SameStep(game, PhysicsLargeMutableGame.FromSave(deletePending), "small-delete-restart");
        Check(!game.CurrentBodies.Any(body => body.Slot == victim.Slot) && game.LastStepChanges!.Ecs.DestroyedEntities.Any(body => body.EntityId == victim.Entity && body.Handle == victim.Handle), "small-fullhandle-deleted-compact-old-lifetime");
        Execute(game, Command("spawn-batch", "128")); var reuseReference = PhysicsLargeMutableGame.FromSave(game.Save()); SameStep(game, reuseReference, "small-slot-reuse"); var reused = game.CurrentBodies.Single(body => body.Slot == victim.Slot);
        Check(reused.ColliderId == victim.ColliderId && reused.Entity != victim.Entity && reused.Handle != victim.Handle && reused.Handle.Generation > victim.Handle.Generation && reused.BirthOrdinal > victim.BirthOrdinal, "small-reused-slot-collider-new-uuid-generation-and-birth");
        Reject(game, PhysicsLargeMutableGame.ImpulseCommand(victim, new(S / 64, 0, 0)), "LARGE_MUTABLE_GAME_LIFETIME", "small-old-fulltuple-after-slot-reuse-refused-held");
        byte[] ownedHeld = game.Save(); var selectedBefore = game.SelectedBody; var exposed = game.CurrentBodies; exposed[0] = default; var ownedSession = game.Session; ownedSession.NextRandomUInt32();
        Check(ownedHeld.AsSpan().SequenceEqual(game.Save()) && game.SelectedBody == selectedBefore, "small-current-body-array-and-trusted-session-getter-independent");
        Execute(game, Command("destroy-batch", "128", game.SceneEpoch.ToString(CultureInfo.InvariantCulture))); Check(game.PendingDestroyBodies.Length == 128 && game.PendingDestroyBodies.Select(body => body.Handle).Distinct().Count() == 128, "small-delete-batch128-fullhandles-deterministic-reservation");
        byte[] atomic = game.Save(); string failure = Failure(() => game.Execute(Command("step"), (_, _) => throw new InvalidOperationException("large-game-late-logic")));
        Check(failure == "InvalidOperationException:large-game-late-logic" && atomic.AsSpan().SequenceEqual(game.Save()), "small-after-physics-logic-failure-whole-game-state-pending-held"); errors.Add("small-late-logic", failure);
        SameStep(game, PhysicsLargeMutableGame.FromSave(atomic), "small-atomic-failure-retry");
        Execute(game, Command("rng")); long tick = game.Tick, operations = game.OperationCount, checkpoint = game.HistoryCheckpointSequence; ulong epoch = game.SceneEpoch, ordinal = game.NextBirthOrdinal;
        Execute(game, Command("reset", "4")); Check(game.Tick == tick && game.PhysicsTick == 0 && game.OperationCount == operations + 1 && game.SceneEpoch == epoch + 1 && game.NextBirthOrdinal == ordinal + 5 && game.HistoryCheckpointSequence == checkpoint + 1
            && game.BodyCount == 4 && game.ReservedBodyCount == 0 && game.BacklogCount == 0 && game.PendingImpulseCount == 0 && game.CurrentBodies.All(body => body.Entity != victim.Entity && body.BirthOrdinal >= ordinal), "small-reset-monotonic-game-clock-operations-epoch-ordinal-and-checkpoint"); Canonical(game, "small-reset");

        // Only this tiny ordinary scene crosses the retained64 boundary. Sleep
        // is reached through public Steps, without patching a snapshot/state.
        var history = new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large1000, PhysicsLargeMutableRecipe.NaturalSleep, initialCount: 3); var owner = new DevelopmentOwner(history, Source);
        for (int i = 0; i < 63; i++) owner = owner.Prepare(Command("step"), Logic);
        var control63 = owner.Control; Check(control63.Version == 2 && control63.Branches.Length == 1 && control63.Branches[0].Commands.Length == 63 && ((PhysicsLargeMutableGame)owner.Game).HistoryCheckpointSequence == 0, "history-small63-ticks-one-bounded-branch");
        owner = owner.Prepare(Command("step"), Logic); var control64 = owner.Control; var history64 = (PhysicsLargeMutableGame)owner.Game;
        Check(history64.Tick == 64 && history64.HistoryCheckpointSequence == 1 && history64.SleepingBodyCount == 2 && control64.Branches.Length == 1 && control64.Branches[0].Commands.Length == 0, "history-small64-normal-sleep-and-host-rebase-window");
        owner = owner.Prepare(PhysicsLargeMutableGame.ImpulseCommand(history64.CurrentBodies.Single(body => body.Slot == 1), new(S / 128, 0, 0)), Logic); owner = owner.Prepare(Command("rng"), Logic);
        byte[] ownerPending = owner.Save(); var ownerLoad = DevelopmentOwner.Load(ownerPending, new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large1000, PhysicsLargeMutableRecipe.NaturalSleep, initialCount: 3), Logic);
        Equal(ownerPending, ownerLoad.Save(), "history-owner-complete-pending-checkpoint-load-canonical");
        owner = owner.Prepare(Command("step"), Logic); ownerLoad = ownerLoad.Prepare(Command("step"), Logic); Equal(owner.Save(), ownerLoad.Save(), "history-owner-pending-restart-suffix-complete-checkpoint");
        var historyGame = (PhysicsLargeMutableGame)owner.Game; byte[] ownerSaved = owner.Save(), metadata = Metadata(historyGame, ownerSaved, owner.Control);
        Check(ownerSaved.Length <= DevelopmentFormat.MaximumCheckpointBytes && historyGame.Save().Length <= DevelopmentFormat.MaximumGameBytes && metadata.Length <= DevelopmentWire.MaximumMetadataBytes && historyGame.Inspect().Length == 2,
            "history-owner-game16m-checkpoint64m-reply512k-budgets");
        using (var wire = new MemoryStream())
        { DevelopmentWire.Write(wire, new(1, metadata, ownerSaved, [])); Check(wire.Length <= DevelopmentWire.MaximumWireBytes, "history-owner-cpu-wire66m-budget"); wire.Position = 0; var read = DevelopmentWire.Read(wire)!; Check(read.Metadata.AsSpan().SequenceEqual(metadata) && read.State.AsSpan().SequenceEqual(ownerSaved) && read.Image.Length == 0, "history-owner-cpu-wire-complete-owned-roundtrip"); }

        foreach (var profile in new[] { PhysicsLargeMutableProfile.Large1000, PhysicsLargeMutableProfile.Large4000 })
        {
            int count = profile == PhysicsLargeMutableProfile.Large1000 ? 1000 : 4000; long start = Stopwatch.GetTimestamp(); var actual = new PhysicsLargeMutableGame(profile); double construct = Milliseconds(start);
            start = Stopwatch.GetTimestamp(); byte[] initial = actual.Save(); double save = Milliseconds(start);
            var session = actual.Session; byte[] sessionSave = session.Save(); Check(actual.MeasureSnapshotLength() == initial.Length && session.MeasureSnapshotLength() == sessionSave.Length && session.Physics.Bodies.Length == count && session.Entities.Length == count + 1
                && actual.CurrentBodies.Length == count && actual.BodyCount == count && actual.BodyCapacity == (count == 1000 ? 1024 : 4000), "large" + count + "-explicit-capacity-full-lifetimes-and-exact-session-length");
            Equal(initial, actual.Fork().Save(), "large" + count + "-initial-trusted-fork-canonical"); start = Stopwatch.GetTimestamp(); Execute(actual, Command("step")); double step = Milliseconds(start);
            Check(actual.Tick == 1 && actual.PhysicsTick == 1 && actual.LastStepChanges!.Ecs.CreatedEntities.Length == 0 && actual.LastStepChanges!.Ecs.DestroyedEntities.Length == 0, "large" + count + "-one-normal-numeric-game-tick");
            Execute(actual, PhysicsLargeMutableGame.ImpulseCommand(actual.CurrentBodies.Single(body => body.Slot == 1), new(S / 128, 0, 0))); Execute(actual, Command("rng")); byte[] pending = actual.Save();
            start = Stopwatch.GetTimestamp(); var loaded = PhysicsLargeMutableGame.FromSave(pending); double load = Milliseconds(start); Equal(pending, loaded.Save(), "large" + count + "-pending-current-only-full-load-canonical");
            SameStep(actual, loaded, "large" + count + "-pending-input-rng-resume-suffix"); byte[] final = actual.Save(), reply = Metadata(actual, final);
            Check(final.Length <= PhysicsLargeMutableGame.MaximumSaveBytes && actual.PendingImpulseCount == 0 && actual.Inspect().Length == 2 && reply.Length <= DevelopmentWire.MaximumMetadataBytes, "large" + count + "-current12m-compact-selected-metadata512k");
            hashes.Add("large" + count + "-initial", Hash(initial)); large.Add((count, final.Length, sessionSave.Length, reply.Length, construct, step, save, load, Hash(initial), Hash(final)));
        }
        return Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteStartArray("checks"); foreach (string name in checks) writer.WriteStringValue(name); writer.WriteEndArray(); writer.WriteStartObject("semanticHashes"); foreach (var row in hashes) writer.WriteString(row.Key, row.Value); writer.WriteEndObject(); writer.WriteStartObject("rejections"); foreach (var row in errors) writer.WriteString(row.Key, row.Value); writer.WriteEndObject();
            writer.WriteStartArray("largeScenes"); foreach (var row in large) { writer.WriteStartObject(); writer.WriteNumber("bodies", row.Bodies); writer.WriteNumber("entities", row.Bodies + 1); writer.WriteNumber("currentGameBytes", row.SaveBytes); writer.WriteNumber("initialSessionBytes", row.SessionBytes); writer.WriteNumber("cpuReplyMetadataBytes", row.MetadataBytes); writer.WriteString("initialSha256", row.Initial); writer.WriteString("finalSha256", row.Final); writer.WriteNumber("constructorMilliseconds", row.Construct); writer.WriteNumber("stepMilliseconds", row.Step); writer.WriteNumber("explicitSaveMilliseconds", row.Save); writer.WriteNumber("pendingFullLoadMilliseconds", row.Load); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteNumber("historyOwnerCheckpointBytes", ownerSaved.Length); writer.WriteNumber("historyCpuReplyMetadataBytes", metadata.Length);
            writer.WriteString("referenceTimingScope", "One current-only sample per operation on a fresh Game, after the small checks; no warm window or old comparison. Constructor and Execute(Step) include their internal Game acceptance and size checks; explicit Save is full outer Game+Session bytes/SHA, Load is full outer/child validation and canonical reencode. No allocation/tail latency/64Hz certification.");
            writer.WriteString("scope", "Actual eleven-project Samples.PhysicsMutable CoreCLR CPU product. Old three Game codecs only initial/pending/oneStep Load/Fork exact. New small sync128, explicit split512 drained256 perTick, fulltuple input/delete/slot reuse, atomic postPhysics logic failure, monotonic reset, accepted exact Session counting length, normal tiny Sleep64 and bounded DevelopmentOwner journal/restart/wire.1000/4000 initial+oneTick then one pending-input/RNG restart suffix. Metadata uses a CPU DevelopmentReply fixture with compact identity and aggregate/selected Inspect; renderer/frame/reply Console integration remains Stage7.2. No renderer/GPU/IL build/SDK/Native or old full128Tick suites."); writer.WriteEndObject();
        });
    }
    internal static int Run(string[] args)
    {
        string? output = null;
        try
        {
            if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported || Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0") throw new ArgumentException("Large mutable verification requires fixed-JIT CoreCLR.");
            bool verify = false; for (int i = 0; i < args.Length; i++) switch (args[i])
            { case "--large-mutable-verify": verify = true; break; case "--output": if (++i >= args.Length) throw new ArgumentException("Missing output."); output = args[i]; break; default: throw new ArgumentException("Unknown large mutable verification option " + args[i]); }
            if (!verify || output is null || !Path.IsPathFullyQualified(output) || Path.Exists(output)) throw new ArgumentException("Use --large-mutable-verify --output <absolute-new-directory>.");
            string checks = Checks(); Directory.CreateDirectory(output); File.WriteAllText(Path.Combine(output, "report.json"), Json(writer => { writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("mode", "large-mutable-verify"); writer.WriteString("checkpoint", "3bb100d"); writer.WriteString("runtime", "CoreCLR"); writer.WriteNumber("processId", Environment.ProcessId); writer.WritePropertyName("checks"); using var json = JsonDocument.Parse(checks); json.RootElement.WriteTo(writer); writer.WriteEndObject(); }), new UTF8Encoding(false)); Console.WriteLine("passed large mutable Game CPU verification"); return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error); if (output is not null && Path.IsPathFullyQualified(output) && !Path.Exists(output)) { Directory.CreateDirectory(output); File.WriteAllText(Path.Combine(output, "failure.json"), Json(writer => { writer.WriteStartObject(); writer.WriteString("status", "failed"); writer.WriteString("mode", "large-mutable-verify"); writer.WriteString("error", error.ToString()); writer.WriteEndObject(); }), new UTF8Encoding(false)); } return 1;
        }
    }
}
