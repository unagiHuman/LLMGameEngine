using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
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

namespace Samples.PhysicsMutable;

/// <summary>Public game/Session/DevelopmentOwner acceptance. No GPU, IL update or runtime build occurs here.</summary>
internal static class DevelopmentChecks
{
    private const long S = MutableScene.S;
    private static readonly List<string> Payload = [], States = [];
    private static int checks;
    private static string source = "", doubledSource = "";
    private static EntityId Id(uint value) => EntityId.Parse("78000000-0000-4000-8000-" + value.ToString("x12", CultureInfo.InvariantCulture));
    private static string Raw(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static long Double(long state, long delta) => checked(state + delta * 2);

    internal static int Run(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        string? output = null, resume = null; bool verify = false; string domain = "normal";
        try
        {
            for (int i = 0; i < args.Length; i++) switch (args[i])
            {
                case "--development-verify": verify = true; break;
                case "--development-resume": resume = Value(args, ref i); break;
                case "--output": output = Value(args, ref i); break;
                case "--domain": domain = Value(args, ref i); break;
                default: throw new ArgumentException("Unknown development verification option " + args[i]);
            }
            if (output is null || verify == (resume is not null) || domain is not ("normal" or "legacy"))
                throw new ArgumentException("Use --development-verify --output <new>, or --development-resume <checkpoint> --domain normal|legacy --output <new>.");
            output = Path.GetFullPath(output);
            if (Directory.Exists(output) || File.Exists(output)) throw new ArgumentException("Output must be new.");
            Directory.CreateDirectory(output);
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        checks = 0; Payload.Clear(); States.Clear(); string? failure = null;
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Content", "PhysicsMutableLogic.cs");
            var file = new FileInfo(path); if (!file.Exists || file.Length > 65536) throw new InvalidDataException("MUTABLE_VERIFY_SOURCE");
            byte[] bytes = File.ReadAllBytes(path); source = DevelopmentFormat.Utf8.GetString(bytes);
            doubledSource = source.Replace("stateRaw + deltaRaw", "stateRaw + deltaRaw * 2", StringComparison.Ordinal);
            Check("compiled-source-binding", DevelopmentFormat.Hash(bytes) == DevelopmentCompiledIdentity.LogicSha256
                && DevelopmentFormat.Hash(source) == DevelopmentCompiledIdentity.LogicSha256 && doubledSource != source);
            if (verify)
            {
                Phase(output, "fixture-start"); StructuralChecks(); SaveChecks(); JointChecks(); LegacyChecks(); Phase(output, "fixture-complete");
                var owner = ResumeFixture(); byte[] pending = owner.Save();
                File.WriteAllBytes(Path.Combine(output, "pending.devhost"), pending);
                Strict("pending", owner); Replay("pending", owner); Phase(output, "pending-ready", Game(owner).Tick);
                Continuation(owner, output);
            }
            else
            {
                var fileInfo = new FileInfo(resume!);
                if (!fileInfo.Exists || fileInfo.Length > DevelopmentFormat.MaximumCheckpointBytes) throw new InvalidDataException("MUTABLE_VERIFY_RESUME_SIZE");
                Phase(output, "separate-pid-load-start");
                var owner = DevelopmentOwner.Load(File.ReadAllBytes(resume!), new PhysicsMutableGame(), Double);
                Check("resume-source-current-exact-fixture", owner.ActiveSource == doubledSource);
                Check("resume-tick16-full-pending", Game(owner).Tick == 16 && Game(owner).PendingCount == (domain == "legacy" ? 6 : 7)
                    && Game(owner).JointEditingEnabled == (domain != "legacy"));
                Replay("resume-pending", owner); Phase(output, "separate-pid-load-complete", 16);
                Continuation(owner, output);
            }
            Phase(output, "complete");
        }
        catch (Exception e) { failure = e.ToString(); Console.Error.WriteLine(failure); }
        byte[] payload = Rows(Payload), states = Rows(States);
        File.WriteAllBytes(Path.Combine(output!, "payload.tsv"), payload); File.WriteAllBytes(Path.Combine(output!, "states.tsv"), states);
        var report = new MutableDevelopmentReport(failure is null ? "passed" : "failed", RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            Environment.ProcessId, checks, States.Count, DevelopmentFormat.Hash(payload), DevelopmentFormat.Hash(states), DevelopmentFormat.Hash(source), failure,
            "CPU public mutable Body/Joint game/Session and DevelopmentOwner. Controlled normal/double Score delegates represent exactly two known source expressions; no arbitrary C# purity proof, IL apply, publish, GPU or Console acceptance. Full MUTGAME2 recorded logic ledger, v2 Sphere/Box/Capsule author CCD, mutable FIFO/body generations/Joint ulong lifetimes, bounded32arg wire, raw definition/state/diagnostic events, strict external replay, active branch actual delegate replay, MUTGAME1 legacy profile/load/save/fork/reset and explicit Joint refusal. One FIFO slot reserved: game63/Session64. Pending Tick16 plus 128 complete OwnerSave/raw-event continuations to Tick144.");
        File.WriteAllBytes(Path.Combine(output!, "report.json"), JsonSerializer.SerializeToUtf8Bytes(report, MutableChecksJson.Default.MutableDevelopmentReport));
        Console.WriteLine(report.Status + " mutable development checks=" + Raw(checks));
        return failure is null ? 0 : 1;
    }

    private static string Value(string[] args, ref int i) => ++i < args.Length ? args[i] : throw new ArgumentException("Missing option value.");
    private static byte[] Rows(IEnumerable<string> rows) => DevelopmentFormat.Utf8.GetBytes(string.Join('\n', rows) + "\n");
    private static void Phase(string output, string name, long? tick = null)
        => File.AppendAllText(Path.Combine(output, "phase.txt"), DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) + "\t" + name + (tick is { } value ? "\t" + Raw(value) : "") + "\n", DevelopmentFormat.Utf8);
    private static void Check(string name, bool passed)
    { if (!passed) throw new InvalidOperationException("MUTABLE_VERIFY_ASSERT: " + name); checks++; Payload.Add("check\t" + name + "\tok"); }
    private static void Equal(string name, byte[] a, byte[] b) => Check(name, a.AsSpan().SequenceEqual(b));
    private static PhysicsMutableGame Game(DevelopmentOwner owner) => (PhysicsMutableGame)owner.Game;
    private static Func<long, long, long> Logic(DevelopmentOwner owner) => owner.ActiveSource == source ? ReloadGameplay.Step
        : owner.ActiveSource == doubledSource ? Double : throw new InvalidOperationException("MUTABLE_VERIFY_SOURCE_NOT_CONTROLLED");
    private static DevelopmentOwner Command(DevelopmentOwner owner, string action, params string[] args) => owner.Prepare(new(action, args), Logic(owner));
    private static void Execute(PhysicsMutableGame game, string action, params string[] args) => game.Execute(new(action, args), ReloadGameplay.Step);
    private static void Set(PhysicsMutableGame game, EntityId id, ComponentId component, FieldId field, string value)
        => Execute(game, "set-field", id.ToString(), component.ToString(), field.ToString(), value);
    private static DevelopmentOwner Set(DevelopmentOwner owner, EntityId id, ComponentId component, FieldId field, string value)
        => Command(owner, "set-field", id.ToString(), component.ToString(), field.ToString(), value);
    private static DevelopmentOwner Spawn(DevelopmentOwner owner, EntityId entity, uint collider, string shape, long x, long y, long z = 0)
        => Command(owner, "body-spawn", entity.ToString(), Raw(collider), shape, Raw(x), Raw(y), Raw(z));
    private static void Spawn(PhysicsMutableGame game, EntityId entity, uint collider, string shape, long x, long y, long z = 0)
        => Execute(game, "body-spawn", entity.ToString(), Raw(collider), shape, Raw(x), Raw(y), Raw(z));
    private static DevelopmentCommand Destroy(PhysicsMutableGame game, EntityId id)
    {
        var handle = game.Session.Get(id).Handle;
        return new("body-destroy", [id.ToString(), Raw(handle.Index), Raw(handle.Generation)]);
    }
    private static DevelopmentOwner Destroy(DevelopmentOwner owner, EntityId id) => owner.Prepare(Destroy(Game(owner), id), Logic(owner));
    private static void RejectedHeld(string name, PhysicsMutableGame game, DevelopmentCommand command, string expected)
    {
        byte[] before = game.Save(); string failure = "none";
        try { game.Execute(command, ReloadGameplay.Step); } catch (Exception e) { failure = e.Message; }
        Check(name + "-rejected", failure == expected); Equal(name + "-full-save-held", game.Save(), before);
    }
    private static void RejectSave(string name, byte[] bytes, string? expected = null)
    {
        string failure = "none"; try { _ = PhysicsMutableGame.FromSave(bytes); } catch (Exception e) { failure = e.Message; }
        Check(name, failure != "none" && (expected is null || expected == failure));
    }
    private static void Strict(string name, DevelopmentOwner owner)
    { byte[] bytes = owner.Save(); Equal(name + "-strict-owner-load", DevelopmentOwner.Load(bytes, new PhysicsMutableGame(), Logic(owner)).Save(), bytes); }
    private static void Replay(string name, DevelopmentOwner owner)
        => Equal(name + "-active-branch-replay", owner.Prepare(new("replay", []), Logic(owner)).Save(), owner.Save());

    private static void StructuralChecks()
    {
        var game = new PhysicsMutableGame(); Check("initial-tick-and-full-pending", game.Tick == 0 && game.PendingCount == 2 && game.Score == 0);
        Set(game, MutableScene.FloorEntity, PhysicsMutableGame.ScoreId, PhysicsMutableGame.ValueId, "41"); Execute(game, "rng");
        BigInteger random = ((BigInteger)MutableScene.Seed * BigInteger.Parse("6364136223846793005", CultureInfo.InvariantCulture)
            + BigInteger.Parse("1442695040888963407", CultureInfo.InvariantCulture)) & ((BigInteger.One << 64) - 1);
        Check("set-then-rng-pending-overlay", game.Score == 41 && game.Session.World.RngCursor == 1);
        Execute(game, "step"); var score = game.Session.GetComponent(MutableScene.FloorEntity, PhysicsMutableGame.ScoreId);
        Check("logic-before-with-pending-field-and-rng", game.Score == 42 && score.Get(PhysicsMutableGame.RandomId).Raw == (uint)(random >> 32));
        Set(game, MutableScene.ActorEntity, PhysicsMutableGame.LabelId, PhysicsMutableGame.NameId, "Sphere🙂");
        Set(game, MutableScene.ActorEntity, PhysicsMutableGame.LabelId, PhysicsMutableGame.EnabledId, "false"); Execute(game, "step");
        var label = game.Session.GetComponent(MutableScene.ActorEntity, PhysicsMutableGame.LabelId);
        Check("multiple-pending-label-fields-retained", label.Get(PhysicsMutableGame.NameId).Text == "Sphere🙂" && label.Get(PhysicsMutableGame.EnabledId).Raw == 0);
        Execute(game, "remove-label", MutableScene.ActorEntity.ToString()); Execute(game, "add-label", MutableScene.ActorEntity.ToString());
        Set(game, MutableScene.ActorEntity, PhysicsMutableGame.LabelId, PhysicsMutableGame.NameId, "readded"); Execute(game, "step");
        label = game.Session.GetComponent(MutableScene.ActorEntity, PhysicsMutableGame.LabelId);
        Check("remove-add-set-fifo", label.Get(PhysicsMutableGame.NameId).Text == "readded" && label.Get(PhysicsMutableGame.EnabledId).Raw == 1);
        RejectedHeld("floor-pinned", game, Destroy(game, MutableScene.FloorEntity), "MUTABLE_GAME_PINNED_ENTITY");
        RejectedHeld("trigger-pinned", game, Destroy(game, MutableScene.TriggerEntity), "MUTABLE_GAME_PINNED_ENTITY");
        RejectedHeld("pose-protected", game, new("set-field", [MutableScene.ActorEntity.ToString(), EcsPhysicsSession.PoseComponentId.ToString(), EcsPhysicsSession.PositionXField.ToString(), "0"]), "MUTABLE_GAME_PROTECTED_COMPONENT");
        RejectedHeld("binding-protected", game, new("set-field", [MutableScene.ActorEntity.ToString(), EcsPhysicsSession.BindingComponentId.ToString(), EcsPhysicsSession.ColliderIdField.ToString(), "99"]), "MUTABLE_GAME_PROTECTED_COMPONENT");
        RejectedHeld("raw-canonical", game, new("body-spawn", [Id(900).ToString(), "090", "Sphere", "0", Raw(S), "0"]), "MUTABLE_GAME_RAW");
        RejectedHeld("shape-case", game, new("body-spawn", [Id(900).ToString(), "90", "sphere", "0", Raw(S), "0"]), "MUTABLE_GAME_SHAPE");
        RejectedHeld("position-bound", game, new("body-spawn", [Id(900).ToString(), "90", "Sphere", Raw(8 * S + 1), Raw(S), "0"]), "MUTABLE_GAME_POSITION");
        for (uint i = 10; i < 13; i++) Spawn(game, Id(i), i, i == 10 ? "Sphere" : i == 11 ? "Box" : "Capsule", (i - 11L) * S / 2, 2 * S);
        Execute(game, "step");
        var physics = game.Session.Physics;
        Check("three-canonical-primitive-shapes", physics.Bodies.Single(b => b.State.Definition.Id == 10).Geometry!.ShapeKind == RigidGeometryKind.Sphere
            && physics.Bodies.Single(b => b.State.Definition.Id == 11).Geometry!.ShapeKind == RigidGeometryKind.Box
            && physics.Bodies.Single(b => b.State.Definition.Id == 12).Geometry!.ShapeKind == RigidGeometryKind.Capsule
            && physics.ContinuousBodies.Contains(10u) && physics.ContinuousBodies.Contains(11u) && physics.ContinuousBodies.Contains(12u));
        for (uint i = 10; i < 13; i++) game.Execute(Destroy(game, Id(i)), ReloadGameplay.Step);
        Execute(game, "step"); Check("three-body-removals", game.Session.Physics.Bodies.Length == 3);
        byte[] accepted = game.Save(); var exported = game.Session;
        exported.QueueDestroy(exported.Get(MutableScene.ActorEntity).Handle); exported.Step(); Equal("session-getter-owned", game.Save(), accepted);
        var fork = (PhysicsMutableGame)game.Fork(); Equal("fork-full-bytes", fork.Save(), accepted);
        Execute(fork, "rng"); Execute(fork, "step"); Equal("fork-changes-original-held", game.Save(), accepted);

        var triggerGame = new PhysicsMutableGame(); Execute(triggerGame, "step");
        Spawn(triggerGame, Id(40), 40, "Sphere", S, S / 2); Execute(triggerGame, "step");
        var enter = triggerGame.LastStep!;
        Check("structural-trigger-enter-current-boundary", enter.TopologyEvents.Any(e => e.Physics.Kind == TriggerEventKind.Enter && e.Physics.Tick == 1
            && (e.EntityA == Id(40) || e.EntityB == Id(40))));
        var oldHandle = triggerGame.Session.Get(Id(40)).Handle;
        triggerGame.Execute(Destroy(triggerGame, Id(40)), ReloadGameplay.Step);
        var deletion = new BodyDeletionObservation(Id(40), oldHandle, 40, RigidGeometryKind.Sphere);
        Check("derived-pending-body-deletion", triggerGame.PendingBodyDeletions.SequenceEqual([deletion])
            && triggerGame.CommittedBodyDeletions.Length == 0);
        var pendingProjection = triggerGame.PendingBodyDeletions; pendingProjection[0] = default;
        Check("derived-pending-observation-array-owned", triggerGame.PendingBodyDeletions.SequenceEqual([deletion]));
        var pendingFork = (PhysicsMutableGame)triggerGame.Fork();
        Check("derived-pending-fork-and-strict-load", pendingFork.PendingBodyDeletions.SequenceEqual([deletion])
            && PhysicsMutableGame.FromSave(triggerGame.Save()).PendingBodyDeletions.SequenceEqual([deletion]));
        Spawn(triggerGame, Id(41), 40, "Capsule", S, S / 2); Execute(triggerGame, "step");
        var reused = triggerGame.Session.Get(Id(41)).Handle; var events = triggerGame.LastStep!;
        Check("derived-step-commits-deletion", triggerGame.PendingBodyDeletions.Length == 0
            && triggerGame.CommittedBodyDeletions.SequenceEqual([deletion]));
        var committedProjection = triggerGame.CommittedBodyDeletions; committedProjection[0] = default;
        var committedFork = (PhysicsMutableGame)triggerGame.Fork();
        Check("derived-committed-fork-and-array-owned", triggerGame.CommittedBodyDeletions.SequenceEqual([deletion])
            && committedFork.CommittedBodyDeletions.SequenceEqual([deletion]));
        Check("derived-committed-strict-load", PhysicsMutableGame.FromSave(triggerGame.Save()).CommittedBodyDeletions.SequenceEqual([deletion]));
        Check("collider-reuse-distinct-uuid-and-generation", reused.Index == oldHandle.Index && reused.Generation == oldHandle.Generation + 1
            && !triggerGame.Session.TryGetHandle(Id(40), out _) && triggerGame.Session.GetColliderId(Id(41)) == 40);
        Check("structural-exit-keeps-old-owner", events.TopologyEvents.Any(e => e.Physics.Kind == TriggerEventKind.Exit && e.Physics.Tick == 2
            && (e.EntityA == Id(40) && e.HandleA == oldHandle || e.EntityB == Id(40) && e.HandleB == oldHandle)));
        Check("structural-enter-keeps-new-owner", events.TopologyEvents.Any(e => e.Physics.Kind == TriggerEventKind.Enter && e.Physics.Tick == 2
            && (e.EntityA == Id(41) && e.HandleA == reused || e.EntityB == Id(41) && e.HandleB == reused)));
        RejectedHeld("reused-stale-handle", triggerGame, new("body-destroy", [Id(41).ToString(), Raw(oldHandle.Index), Raw(oldHandle.Generation)]), "MUTABLE_GAME_STALE_HANDLE");
        byte[] eventBytes = RawEvents(triggerGame.Tick, events); events.TopologyEvents[0] = default;
        events.Ecs.Entities[0] = events.Ecs.Entities[0] with { Components = [] };
        Equal("returned-event-arrays-owned", RawEvents(triggerGame.Tick, triggerGame.LastStep!), eventBytes);
        var observedFork = (PhysicsMutableGame)triggerGame.Fork(); var forkEvent = observedFork.LastStep!; forkEvent.TopologyEvents[0] = default;
        Equal("fork-event-arrays-owned", RawEvents(triggerGame.Tick, triggerGame.LastStep!), eventBytes);
        byte[] presented = triggerGame.Save(); var frame = new PhysicsMutablePresentation("cpu-verification").Frame(triggerGame);
        string provenance = "physics-mutable/entity/" + Id(41) + "/handle/" + Raw(reused.Index) + "/" + Raw(reused.Generation) + "/body/40";
        Check("visible-source-uuid-and-full-lifetime", frame.Scene.Instances.Any(i => i.SourceEntityId == provenance));
        Check("visible-source-full-save-binding", frame.Binding.CanonicalState == Convert.ToBase64String(presented)
            && frame.Binding.Tick == triggerGame.Tick);
        frame.Scene.Instances[0] = frame.Scene.Instances[0] with { World = System.Numerics.Matrix4x4.CreateTranslation(999, 999, 999) };
        Equal("float-presentation-does-not-change-authority", triggerGame.Save(), presented);

        var reserve = new PhysicsMutableGame(); Execute(reserve, "step");
        for (int i = 0; i < PhysicsMutableGame.MaxUserPending; i++) Set(reserve, MutableScene.FloorEntity, PhysicsMutableGame.ScoreId, PhysicsMutableGame.ValueId, Raw(i));
        Check("63-user-pending-reserved-score-slot", reserve.PendingCount == 63 && reserve.Score == 62);
        RejectedHeld("64th-user-command", reserve, new("rng", []), "MUTABLE_GAME_PENDING_RESERVED");
        Execute(reserve, "step"); Check("reserved-slot-step-flushes", reserve.PendingCount == 0 && reserve.Score == 63 && reserve.Tick == 2);

        var duplicate = new PhysicsMutableGame(); Spawn(duplicate, Id(90), 90, "Sphere", -S, S); Spawn(duplicate, Id(91), 90, "Box", S, S);
        RejectedHeld("late-duplicate-collider-all-state-held", duplicate, new("step", []), "TOPOLOGY_ID_CONFLICT");
        byte[] reentrant = reserve.Save(); string reentrantCode = "none";
        try { reserve.Execute(new("step", []), (state, delta) => { Execute(reserve, "rng"); return state + delta; }); } catch (Exception e) { reentrantCode = e.Message; }
        Check("game-reentrant-writer-rejected", reentrantCode == "MUTABLE_GAME_REENTRANT"); Equal("game-reentrant-all-state-held", reserve.Save(), reentrant);
        Execute(triggerGame, "reset"); Check("reset-session-and-pending", triggerGame.Tick == 0 && triggerGame.PendingCount == 2 && triggerGame.Score == 0
            && triggerGame.Session.Physics.Bodies.Length == 3 && triggerGame.TapeCount > 0);
        Check("derived-reset-clears-deletion-observations", triggerGame.PendingBodyDeletions.Length == 0
            && triggerGame.CommittedBodyDeletions.Length == 0
            && PhysicsMutableGame.FromSave(triggerGame.Save()).CommittedBodyDeletions.Length == 0);
        Equal("reset-ledger-tickbefore-replay", PhysicsMutableGame.FromSave(triggerGame.Save()).Save(), triggerGame.Save());
        Execute(triggerGame, "step"); Equal("post-reset-ledger-replay", PhysicsMutableGame.FromSave(triggerGame.Save()).Save(), triggerGame.Save());
        Payload.Add("fixture\t" + Convert.ToBase64String(triggerGame.Save()));
    }

    private static void SaveChecks()
    {
        var game = new PhysicsMutableGame(); Execute(game, "step"); byte[] original = game.Save();
        Equal("strict-game-load", PhysicsMutableGame.FromSave(original).Save(), original);
        var bad = original.ToArray(); bad[^1] ^= 1; RejectSave("game-sha-reject", bad, "MUTABLE_GAME_SAVE_HASH");
        bad = original.ToArray(); BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(8), 3); Rehash(bad); RejectSave("game-version-rehashed-reject", bad, "MUTABLE_GAME_SAVE_VERSION");
        int start = 24 + BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(16)) + BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(20));
        bad = original.ToArray(); BinaryPrimitives.WriteInt64LittleEndian(bad.AsSpan(start + 16), 99); Rehash(bad); RejectSave("ledger-input-rehashed-reject", bad, "MUTABLE_GAME_SAVE_LOGIC_INPUT");
        bad = original.ToArray(); BinaryPrimitives.WriteInt64LittleEndian(bad.AsSpan(start + 24), 2); Rehash(bad); RejectSave("ledger-result-current-inconsistent-reject", bad, "MUTABLE_GAME_SAVE_REPLAY");
        bad = original.ToArray(); BinaryPrimitives.WriteInt64LittleEndian(bad.AsSpan(start + 8), 2); Rehash(bad); RejectSave("ledger-tickbefore-rehashed-reject", bad, "MUTABLE_GAME_SAVE_TAPE");
        Equal("external-bad-saves-original-held", game.Save(), original);
        var owner = new DevelopmentOwner(new PhysicsMutableGame(), source); owner = Command(owner, "step"); byte[] saved = owner.Save();
        string failure = "none"; try { _ = DevelopmentOwner.Load(saved, new PhysicsMutableGame(), Double); } catch (Exception e) { failure = e.Message; }
        Check("active-branch-wrong-logic-replay-reject", failure == "DEVELOPMENT_REPLAY"); Equal("wrong-logic-original-owner-held", owner.Save(), saved);
        Strict("active-normal", owner);
    }
    private static void Rehash(byte[] bytes) => SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32), bytes.AsSpan(bytes.Length - 32));

    private static void JointRegistrySaveChecks(PhysicsMutableGame game, ulong previousGeneration)
    {
        byte[] original = game.Save();
        int currentStart = checked(24 + BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(16)));
        int currentLength = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(20));
        var current = original.AsSpan(currentStart, currentLength);
        // RIGSES13 keeps the v12 header/roots/nested states, followed by next + sorted ID/lifetime rows.
        int registry = checked(92 + BinaryPrimitives.ReadInt32LittleEndian(current[76..]) * 40
            + BinaryPrimitives.ReadInt32LittleEndian(current[80..]) + BinaryPrimitives.ReadInt32LittleEndian(current[84..]));
        ulong next = BinaryPrimitives.ReadUInt64LittleEndian(current[registry..]);
        Check("joint-registry-rehash-fixture", current[..8].SequenceEqual("RIGSES13"u8)
            && BinaryPrimitives.ReadInt32LittleEndian(current[(registry + 8)..]) == 1
            && previousGeneration > 0 && previousGeneration < BinaryPrimitives.ReadUInt64LittleEndian(current[(registry + 16)..])
            && next < ulong.MaxValue);

        var bad = original.ToArray(); var forged = bad.AsSpan(currentStart, currentLength);
        BinaryPrimitives.WriteUInt64LittleEndian(forged[(registry + 16)..], previousGeneration);
        SHA256.HashData(forged[..^32], forged[^32..]); Rehash(bad);
        Equal("joint-previous-lifetime-forge-session-internally-valid", MutableRigidSession.Load(forged).Save(), forged.ToArray());
        RejectSave("joint-previous-lifetime-rehashed-game-replay-reject", bad, "MUTABLE_GAME_SAVE_REPLAY");

        bad = original.ToArray(); forged = bad.AsSpan(currentStart, currentLength);
        BinaryPrimitives.WriteUInt64LittleEndian(forged[registry..], next + 1);
        SHA256.HashData(forged[..^32], forged[^32..]); Rehash(bad);
        Equal("joint-next-lifetime-forge-session-internally-valid", MutableRigidSession.Load(forged).Save(), forged.ToArray());
        RejectSave("joint-next-lifetime-rehashed-game-replay-reject", bad, "MUTABLE_GAME_SAVE_REPLAY");
        Equal("joint-rehashed-current-original-game-held", game.Save(), original);
    }

    private static DevelopmentCommand DestroyJoint(MutableJointHandle handle)
        => new("joint-destroy", [Raw(handle.Id), handle.Generation.ToString(CultureInfo.InvariantCulture)]);

    private static void JointChecks()
    {
        var game = new PhysicsMutableGame();
        Check("joint-profile-fresh-optin-v2", game.JointEditingEnabled && game.Session.JointTopologyEnabled
            && game.Profile == PhysicsMutableGame.ProfileId && game.Save().AsSpan(0, 8).SequenceEqual("MUTGAME2"u8));
        var preset = game.JointPresetCommand(1, JointKind.BallSocket, MutableScene.FloorEntity, MutableScene.ActorEntity);
        Check("full-joint-command-exact32args", preset.Action == "joint-spawn" && preset.Arguments.Length == 32);
        var request = new DevelopmentRequest(1, preset.Action, preset.Arguments);
        byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(request, DevelopmentJson.Default.DevelopmentRequest);
        using (var wire = new MemoryStream())
        {
            DevelopmentWire.Write(wire, new(1, metadata, [], [])); wire.Position = 0;
            var packet = DevelopmentWire.Read(wire) ?? throw new InvalidOperationException("MUTABLE_VERIFY_JOINT_WIRE");
            Equal("32arg-command-real-wire-bytes", packet.Metadata, metadata);
            var decoded = JsonSerializer.Deserialize(packet.Metadata, DevelopmentJson.Default.DevelopmentRequest)!;
            Check("32arg-command-real-wire-roundtrip", decoded.Action == preset.Action && decoded.Arguments.SequenceEqual(preset.Arguments));
        }
        game.Execute(preset, ReloadGameplay.Step);
        Check("joint-create-pending-not-applied", game.PendingCount == 3 && game.JointBindings.Length == 0);
        Equal("joint-create-pending-strict-game-save", PhysicsMutableGame.FromSave(game.Save()).Save(), game.Save());
        Execute(game, "step"); var original = game.JointBindings.Single();
        Check("joint-ball-fullbinding-first-lifetime", original.Handle.Id == 1 && original.Handle.Generation == 1
            && original.Definition.Kind == JointKind.BallSocket && original.EntityA == MutableScene.FloorEntity && original.EntityB == MutableScene.ActorEntity
            && original.HandleA == game.Session.Get(MutableScene.FloorEntity).Handle && original.HandleB == game.Session.Get(MutableScene.ActorEntity).Handle);
        var array = game.JointBindings; array[0] = default; Check("joint-bindings-array-owned", game.JointBindings.Single() == original);
        var copied = (PhysicsMutableGame)game.Fork(); Equal("joint-game-fork-full-save", copied.Save(), game.Save());
        var field = game.Inspect().Single(e => e.Id == MutableScene.FloorEntity.ToString()).Fields.Single(f => f.Name == "PhysicsJoints.bindings");
        using (var inspect = JsonDocument.Parse(field.Value))
        {
            var joint = inspect.RootElement.EnumerateArray().Single();
            Check("joint-inspect-full-lifetime-raw-json", !field.Writable && field.Kind == "Json" && joint.GetProperty("generation").GetUInt64() == original.Handle.Generation
                && joint.GetProperty("entityA").GetString() == original.EntityA.ToString() && joint.GetProperty("generationB").GetUInt32() == original.HandleB.Generation
                && joint.GetProperty("kind").GetString() == "BallSocket" && joint.GetProperty("anchorErrorRaw").ValueKind == JsonValueKind.Number);
        }
        RejectedHeld("joint-inspect-protected-field", game, new("set-field", [MutableScene.FloorEntity.ToString(), PhysicsMutableGame.JointInspectComponentId.ToString(), PhysicsMutableGame.JointBindingsFieldId.ToString(), "[]"]), "MUTABLE_GAME_PROTECTED_COMPONENT");
        var endpointBad = game.JointPresetCommand(2, JointKind.BallSocket, MutableScene.FloorEntity, MutableScene.ActorEntity);
        endpointBad.Arguments[7] = Raw(original.HandleB.Generation + 1L);
        RejectedHeld("joint-endpoint-stale-token", game, endpointBad, "MUTABLE_GAME_STALE_HANDLE");
        var dependent = (PhysicsMutableGame)game.Fork(); dependent.Execute(Destroy(dependent, MutableScene.ActorEntity), ReloadGameplay.Step);
        RejectedHeld("joint-dependent-body-delete-held", dependent, new("step", []), "TOPOLOGY_JOINT_DEPENDENCY");
        var duplicate = (PhysicsMutableGame)game.Fork(); duplicate.Execute(game.CreateJointCommand(original.Definition, original.EntityA, original.EntityB), ReloadGameplay.Step);
        RejectedHeld("duplicate-joint-step-all-state-held", duplicate, new("step", []), "JOINT_TOPOLOGY_ID_CONFLICT");
        game.Execute(DestroyJoint(original.Handle), ReloadGameplay.Step);
        Check("joint-pending-delete-derived-fullbinding", game.PendingJointDeletions.SequenceEqual([new JointDeletionObservation(original)]));
        var pending = game.PendingJointDeletions; pending[0] = default;
        Check("joint-pending-delete-array-owned", game.PendingJointDeletions.Single().Binding == original);
        Check("joint-pending-delete-fork-external-load", ((PhysicsMutableGame)game.Fork()).PendingJointDeletions.SequenceEqual(game.PendingJointDeletions)
            && PhysicsMutableGame.FromSave(game.Save()).PendingJointDeletions.SequenceEqual(game.PendingJointDeletions));
        game.Execute(game.CreateJointCommand(original.Definition, original.EntityA, original.EntityB), ReloadGameplay.Step); Execute(game, "step");
        var reused = game.JointBindings.Single();
        Check("joint-identical-definition-id-reuse-new-lifetime", reused.Definition == original.Definition && reused.Handle.Id == original.Handle.Id
            && reused.Handle.Generation > original.Handle.Generation);
        JointRegistrySaveChecks(game, original.Handle.Generation);
        Check("joint-step-commits-derived-deletion", game.PendingJointDeletions.Length == 0 && game.CommittedJointDeletions.Single().Binding == original);
        RejectedHeld("joint-old-lifetime-stale-held", game, DestroyJoint(original.Handle), "MUTABLE_JOINT_STALE_HANDLE");
        RejectedHeld("joint-ulong-generation-canonical", game, new("joint-destroy", ["1", "0" + reused.Handle.Generation]), "MUTABLE_GAME_ULONG");
        Check("joint-committed-fork-external-load", ((PhysicsMutableGame)game.Fork()).CommittedJointDeletions.SequenceEqual(game.CommittedJointDeletions)
            && PhysicsMutableGame.FromSave(game.Save()).CommittedJointDeletions.SequenceEqual(game.CommittedJointDeletions));
        var committed = game.CommittedJointDeletions; committed[0] = default;
        Check("joint-committed-array-owned", game.CommittedJointDeletions.Single().Binding == original);
        game.Execute(DestroyJoint(reused.Handle), ReloadGameplay.Step); game.Execute(Destroy(game, MutableScene.ActorEntity), ReloadGameplay.Step); Execute(game, "step");
        Check("joint-delete-before-body-delete-fifo", game.JointBindings.Length == 0 && !game.Session.TryGetHandle(MutableScene.ActorEntity, out _)
            && game.CommittedJointDeletions.Length == 2 && game.CommittedBodyDeletions.Length == 1);
        Execute(game, "reset"); Check("joint-reset-mode-and-derived-history", game.JointEditingEnabled && game.JointBindings.Length == 0
            && game.PendingJointDeletions.Length == 0 && game.CommittedJointDeletions.Length == 0);
        Execute(game, "joint-preset", "2", "Hinge", MutableScene.FloorEntity.ToString(), MutableScene.ActorEntity.ToString());
        Execute(game, "step"); var hinge = game.JointBindings.Single();
        Check("hinge-com-preset-definition", hinge.Handle.Id == 2 && hinge.Definition.Kind == JointKind.Hinge
            && hinge.Definition.LocalAxisA == new PhysicsVector3(0, 0, S) && hinge.Definition.LocalReferenceA == new PhysicsVector3(S, 0, 0)
            && !hinge.Definition.LimitEnabled && !hinge.Definition.MotorEnabled);
        Equal("hinge-preset-strict-replay", PhysicsMutableGame.FromSave(game.Save()).Save(), game.Save());
        var owner = new DevelopmentOwner(game, source); owner = owner.Prepare(DestroyJoint(hinge.Handle), ReloadGameplay.Step);
        byte[] oldGame = Game(owner).Save(); owner = owner.PrepareCode(doubledSource);
        Equal("code-update-preserves-pending-joint-delete", Game(owner).Save(), oldGame);
        owner = Command(owner, "step"); Strict("joint-code-after-pending-delete", owner); Replay("joint-code-after-pending-delete", owner);
        Payload.Add("joint-fixture\t" + Convert.ToBase64String(owner.Save()));
        JointBoxFallChecks();
    }

    private static void JointBoxFallChecks()
    {
        var game = new PhysicsMutableGame();
        Execute(game, "joint-preset", "1", "BallSocket", MutableScene.FloorEntity.ToString(), MutableScene.ActorEntity.ToString());
        Spawn(game, Id(920), 920, "Box", 2 * S, 2 * S);
        long lowest = 2 * S; int continuousImpacts = 0;
        for (int tick = 0; tick < 128; tick++)
        {
            Execute(game, "step");
            var body = game.Session.Physics.Bodies.Single(b => b.State.Definition.Id == 920);
            lowest = Math.Min(lowest, body.State.Position.YRaw);
            continuousImpacts += game.LastStep!.Dynamics.ContinuousImpactCount;
        }
        var physics = game.Session.Physics;
        var box = physics.Bodies.Single(b => b.State.Definition.Id == 920);
        Check("v2-box-author-ccd-with-unrelated-active-joint", physics.ContinuousBodies.Contains(920u)
            && game.Tick == 128 && game.JointBindings.Single().Definition.BodyB == MutableScene.ActorId);
        Check("v2-box-fall-floor-continuous-impact", continuousImpacts > 0);
        Check("v2-box-fall-floor-height-no-path-rejection", lowest >= S / 8 - RigidContactWorld.SlopRaw
            && Math.Abs(box.State.Position.YRaw - S / 8) <= 2 * RigidContactWorld.SlopRaw);
        Equal("v2-box-active-joint-128tick-strict-replay", PhysicsMutableGame.FromSave(game.Save()).Save(), game.Save());
    }

    private static void LegacyChecks()
    {
        var legacy = new PhysicsMutableGame(false); Execute(legacy, "step"); Execute(legacy, "rng"); byte[] bytes = legacy.Save();
        Check("legacy-game-mode-and-magic-preserved", !legacy.JointEditingEnabled && !legacy.Session.JointTopologyEnabled
            && legacy.Profile == PhysicsMutableGame.LegacyProfileId && legacy.Contract == PhysicsMutableGame.LegacyContractId
            && bytes.AsSpan(0, 8).SequenceEqual("MUTGAME1"u8));
        var loaded = PhysicsMutableGame.FromSave(bytes); Equal("legacy-game-external-load-allbytes", loaded.Save(), bytes);
        Equal("new-factory-loads-legacy-game-allbytes", new PhysicsMutableGame().Load(bytes).Save(), bytes);
        Check("legacy-inspect-does-not-inject-joint-field", loaded.Inspect().SelectMany(e => e.Fields).All(f => f.Name != "PhysicsJoints.bindings"));
        RejectedHeld("legacy-game-joint-command-refusal", loaded, new("joint-preset", ["1", "BallSocket", MutableScene.FloorEntity.ToString(), MutableScene.ActorEntity.ToString()]), "MUTABLE_GAME_JOINT_PROFILE");
        string failure = "none"; try { _ = loaded.Session.GetJointHandle(1); } catch (Exception e) { failure = e.Message; }
        Check("legacy-session-joint-profile-refusal", failure == "MUTABLE_JOINT_PROFILE");
        Equal("legacy-fork-allbytes", loaded.Fork().Save(), bytes);
        Execute(loaded, "reset"); Check("legacy-reset-preserves-profile", !loaded.JointEditingEnabled && loaded.Save().AsSpan(0, 8).SequenceEqual("MUTGAME1"u8));
        Equal("legacy-reset-tape-canonical", PhysicsMutableGame.FromSave(loaded.Save()).Save(), loaded.Save());
        var owner = new DevelopmentOwner(legacy, source); owner = owner.Prepare(new("step", []), ReloadGameplay.Step);
        Equal("new-factory-loads-legacy-devhost", DevelopmentOwner.Load(owner.Save(), new PhysicsMutableGame(), ReloadGameplay.Step).Save(), owner.Save());
        Payload.Add("legacy-fixture\t" + Convert.ToBase64String(owner.Save()));
        var legacyBox = new PhysicsMutableGame(false); Spawn(legacyBox, Id(921), 921, "Box", 2 * S, 2 * S); Execute(legacyBox, "step");
        Check("legacy-box-author-discrete-preserved", !legacyBox.Session.Physics.ContinuousBodies.Contains(921u));
        Equal("legacy-box-full-save-replay", PhysicsMutableGame.FromSave(legacyBox.Save()).Save(), legacyBox.Save());
    }

    private static DevelopmentOwner ResumeFixture()
    {
        var owner = new DevelopmentOwner(new PhysicsMutableGame(), source);
        for (int i = 0; i < 8; i++)
        {
            if (i == 4) owner = Command(owner, "joint-preset", "1", "BallSocket", MutableScene.FloorEntity.ToString(), MutableScene.ActorEntity.ToString());
            owner = Command(owner, "step");
        }
        Replay("pre-code-normal", owner); byte[] accepted = Game(owner).Save(); owner = owner.PrepareCode(doubledSource);
        Equal("code-epoch-preserves-full-game", Game(owner).Save(), accepted);
        for (int i = 0; i < 8; i++) owner = Command(owner, "step");
        Check("double-current-business-logic", Game(owner).Tick == 16 && Game(owner).Score == 24);
        owner = owner.Prepare(DestroyJoint(Game(owner).JointBindings.Single().Handle), Logic(owner));
        owner = Destroy(owner, MutableScene.ActorEntity); owner = Spawn(owner, Id(30), 30, "Sphere", S, S / 2);
        owner = Command(owner, "add-label", MutableScene.FloorEntity.ToString());
        owner = Set(owner, MutableScene.FloorEntity, PhysicsMutableGame.LabelId, PhysicsMutableGame.NameId, "保留床🙂");
        owner = Set(owner, MutableScene.FloorEntity, PhysicsMutableGame.LabelId, PhysicsMutableGame.EnabledId, "false"); owner = Command(owner, "rng");
        Check("pending-joint-body-destroy-create-label-fields-rng", Game(owner).PendingCount == 7 && Game(owner).Session.World.RngCursor == 1
            && Game(owner).PendingJointDeletions.Length == 1 && Game(owner).JointBindings.Length == 1);
        accepted = Game(owner).Save(); owner = owner.PrepareCode(doubledSource);
        Equal("code-epoch-preserves-full-pending-game", Game(owner).Save(), accepted);
        return owner;
    }

    private static DevelopmentOwner BeforeTick(DevelopmentOwner owner)
    {
        long tick = Game(owner).Tick;
        if (Game(owner).JointEditingEnabled)
        {
            if (tick is 31 or 47 or 63 or 95) owner = owner.Prepare(DestroyJoint(Game(owner).JointBindings.Single().Handle), Logic(owner));
            if (tick is 17 or 33 or 49 or 65 or 97)
            {
                var id = tick == 17 ? Id(30) : tick == 33 ? Id(31) : tick == 49 ? Id(32) : tick == 65 ? Id(34) : Id(33);
                string kind = tick is 33 or 65 ? "Hinge" : "BallSocket";
                owner = Command(owner, "joint-preset", "1", kind, MutableScene.FloorEntity.ToString(), id.ToString());
            }
        }
        if (tick is 32 or 48 or 64 or 96)
        {
            EntityId old = tick == 32 ? Id(30) : tick == 48 ? Id(31) : tick == 64 ? Id(32) : Id(34);
            uint next = tick == 32 ? 31u : tick == 48 ? 32u : tick == 64 ? 30u : 33u;
            EntityId nextEntity = tick == 64 ? Id(34) : Id(next);
            string shape = tick == 32 ? "Box" : tick == 48 ? "Capsule" : "Sphere";
            owner = Destroy(owner, old); owner = Spawn(owner, nextEntity, next, shape, tick == 32 ? -S : tick == 96 ? 0 : S, S / 2);
        }
        if (tick % 24 == 3) owner = Command(owner, "rng");
        if (tick == 80)
        {
            owner = Command(owner, "remove-label", MutableScene.FloorEntity.ToString()); owner = Command(owner, "add-label", MutableScene.FloorEntity.ToString());
            owner = Set(owner, MutableScene.FloorEntity, PhysicsMutableGame.LabelId, PhysicsMutableGame.NameId, "再編集🙂");
            owner = Set(owner, MutableScene.FloorEntity, PhysicsMutableGame.LabelId, PhysicsMutableGame.EnabledId, "false");
        }
        if (tick == 112) owner = Command(owner, "entity-spawn", Id(900).ToString(), "nonphysics");
        if (tick == 113) owner = Set(owner, Id(900), PhysicsMutableGame.LabelId, PhysicsMutableGame.NameId, "owned entity");
        if (tick == 120)
        {
            var handle = Game(owner).Session.Get(Id(900)).Handle;
            owner = Command(owner, "entity-destroy", Id(900).ToString(), Raw(handle.Index), Raw(handle.Generation));
        }
        if (tick == 128) owner = Set(owner, MutableScene.FloorEntity, PhysicsMutableGame.ScoreId, PhysicsMutableGame.ValueId, "4242");
        return owner;
    }

    private static void Continuation(DevelopmentOwner owner, string output)
    {
        var continuation = new List<string>(); var eventRows = new List<string>(); Phase(output, "128-continuation-start", Game(owner).Tick);
        for (int i = 0; i < 128; i++)
        {
            owner = BeforeTick(owner); owner = Command(owner, "step"); var game = Game(owner);
            var result = game.LastStep ?? throw new InvalidOperationException("MUTABLE_VERIFY_MISSING_STEP_OBSERVATION");
            byte[] save = owner.Save(), rawEvents = RawEvents(game.Tick, result, game.JointEditingEnabled ? game.Session : null);
            string row = "normal\t" + Raw(game.Tick) + "\t" + Convert.ToBase64String(save);
            string events = "normal\t" + Raw(game.Tick) + "\t" + Convert.ToBase64String(rawEvents);
            States.Add(row); continuation.Add(row); eventRows.Add(events); Payload.Add("state\t" + row); Payload.Add("events\t" + events);
            Check("tick-and-complete-ecs-mirror-" + Raw(game.Tick), result.Ecs.Tick == game.Tick && game.Session.World.Tick == game.Tick);
            if (game.Tick % 32 == 0) Phase(output, "continuation-progress", game.Tick);
        }
        Check("128-full-state-continuations", continuation.Count == 128 && Game(owner).Tick == 144);
        Check("pending-spawn-and-later-reuse-applied", !Game(owner).Session.TryGetHandle(MutableScene.ActorEntity, out _)
            && Game(owner).Session.TryGetHandle(Id(33), out _) && !Game(owner).Session.TryGetHandle(Id(900), out _));
        File.WriteAllBytes(Path.Combine(output, "continuation.tsv"), Rows(continuation)); File.WriteAllBytes(Path.Combine(output, "events.tsv"), Rows(eventRows));
        Phase(output, "final-strict-replay-start", Game(owner).Tick); Replay("continuation-final", owner); Strict("continuation-final", owner);
        File.WriteAllBytes(Path.Combine(output, "final.devhost"), owner.Save()); Phase(output, "128-continuation-complete", Game(owner).Tick);
    }

    private static void Uuid(BinaryWriter writer, EntityId id) => writer.Write(Encoding.ASCII.GetBytes(id.ToString()));
    private static void Vector(BinaryWriter writer, PhysicsVector3 vector) { writer.Write(vector.XRaw); writer.Write(vector.YRaw); writer.Write(vector.ZRaw); }
    private static void Trigger(BinaryWriter writer, TriggerEvent value)
    { writer.Write(value.Tick); writer.Write(value.Pair.ColliderA); writer.Write(value.Pair.ColliderB); writer.Write((uint)value.Kind); }
    private static byte[] RawEvents(long tick, MutableRigidStepResult result, MutableRigidSession? session = null)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, DevelopmentFormat.Utf8, true);
        writer.Write(session is null ? "MUTDEVT1"u8 : "MUTDEVT2"u8); writer.Write(tick);
        var dynamics = result.Dynamics; writer.Write(dynamics.WarmContactCount); writer.Write(dynamics.ContinuousImpactCount);
        writer.Write(dynamics.DiscardedJointWarmStartCount); writer.Write(dynamics.DiscardedContactWarmStartCount);
        writer.Write(dynamics.Events.Length); foreach (var impulse in dynamics.Events)
        {
            writer.Write(impulse.Substep); var contact = impulse.Contact; writer.Write(contact.BodyA); writer.Write(contact.BodyB); writer.Write(contact.FeatureId);
            Vector(writer, contact.Point); Vector(writer, contact.Normal); writer.Write(contact.PenetrationRaw); writer.Write(contact.ChildA); writer.Write(contact.ChildB);
            writer.Write(impulse.NormalImpulseRaw); Vector(writer, impulse.TangentImpulse); writer.Write(impulse.Continuous); writer.Write(impulse.ProximityBand);
        }
        writer.Write(dynamics.TriggerEvents.Length); foreach (var value in dynamics.TriggerEvents) Trigger(writer, value);
        writer.Write(result.TopologyEvents.Length); foreach (var value in result.TopologyEvents)
        {
            Trigger(writer, value.Physics); Uuid(writer, value.EntityA); writer.Write(value.HandleA.Index); writer.Write(value.HandleA.Generation);
            Uuid(writer, value.EntityB); writer.Write(value.HandleB.Index); writer.Write(value.HandleB.Generation);
        }
        writer.Write(result.Ecs.Tick); writer.Write(result.Ecs.Entities.Length); foreach (var entity in result.Ecs.Entities)
        {
            Uuid(writer, entity.Id); writer.Write(entity.Handle.Index); writer.Write(entity.Handle.Generation); writer.Write(entity.Name);
            writer.Write(entity.Components.Length); foreach (var component in entity.Components)
            {
                writer.Write(Encoding.ASCII.GetBytes(component.ComponentId.ToString())); writer.Write(component.Fields.Length);
                foreach (var field in component.Fields)
                {
                    writer.Write(Encoding.ASCII.GetBytes(field.FieldId.ToString())); writer.Write((uint)field.Value.Kind); writer.Write(field.Value.Raw);
                    writer.Write(field.Value.Text is not null); if (field.Value.Text is { } text) writer.Write(text);
                    writer.Write(field.Value.Reference.HasValue); if (field.Value.Reference is { } reference) Uuid(writer, reference);
                }
            }
        }
        if (session is not null)
        {
            var physics = session.Physics; var states = physics.JointStates.ToDictionary(s => s.JointId);
            var diagnostics = physics.JointDiagnostics.ToDictionary(d => d.JointId); var joints = session.JointBindings;
            writer.Write(joints.Length); foreach (var binding in joints)
            {
                var d = binding.Definition; writer.Write(binding.Handle.Id); writer.Write(binding.Handle.Generation);
                Uuid(writer, binding.EntityA); writer.Write(binding.HandleA.Index); writer.Write(binding.HandleA.Generation);
                Uuid(writer, binding.EntityB); writer.Write(binding.HandleB.Index); writer.Write(binding.HandleB.Generation);
                writer.Write(d.Id); writer.Write((uint)d.Kind); writer.Write(d.BodyA); writer.Write(d.BodyB);
                Vector(writer, d.LocalAnchorA); Vector(writer, d.LocalAnchorB); Vector(writer, d.LocalAxisA); Vector(writer, d.LocalAxisB);
                Vector(writer, d.LocalReferenceA); Vector(writer, d.LocalReferenceB); writer.Write(d.LowerAngleRaw); writer.Write(d.UpperAngleRaw);
                writer.Write(d.MotorSpeedRaw); writer.Write(d.MaximumMotorTorqueRaw); writer.Write(d.LimitEnabled); writer.Write(d.MotorEnabled);
                var state = states[d.Id]; writer.Write(state.JointId); Vector(writer, state.LinearImpulse); Vector(writer, state.AlignmentImpulse);
                writer.Write(state.LimitImpulseRaw); writer.Write(state.MotorImpulseRaw);
                var diagnostic = diagnostics[d.Id]; writer.Write(diagnostic.JointId); writer.Write(diagnostic.AnchorErrorRaw);
                writer.Write(diagnostic.AxisErrorRaw); writer.Write(diagnostic.AngleRaw);
            }
        }
        writer.Flush(); return stream.ToArray();
    }
}

internal sealed record MutableDevelopmentReport(string Status, string Runtime, int ProcessId, int Checks, int Rows,
    string PayloadSha256, string StatesSha256, string SourceSha256, string? Failure, string Scope);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(MutableDevelopmentReport))]
internal partial class MutableChecksJson : JsonSerializerContext;
