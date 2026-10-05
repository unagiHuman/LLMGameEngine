using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

/// <summary>CPU-only Game3/full Development owner fixtures. No compiler, IL update, GPU or build is invoked.</summary>
internal static class AuthoringGameChecks
{
    private const long S = MutableScene.S;
    private const string Source = "public static class ReloadGameplay { public static long Step(long stateRaw, long deltaRaw) => checked(stateRaw + deltaRaw); }\n";
    private static readonly string DoubleSource = Source.Replace("stateRaw + deltaRaw", "stateRaw + deltaRaw * 2", StringComparison.Ordinal);
    private static readonly List<(string Name, bool Passed)> Checks = [];
    private static readonly List<string> States = [], Events = [], Payload = [];
    private static string Raw(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static EntityId Id(uint value) => EntityId.Parse("79000000-0000-4000-8000-" + value.ToString("x12", CultureInfo.InvariantCulture));
    private static long Add(long state, long delta) => checked(state + delta);
    private static long Double(long state, long delta) => checked(state + delta * 2);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static PhysicsMutableGame Fresh() => new(PhysicsMutableProfile.Authoring);
    private static PhysicsMutableGame Game(DevelopmentOwner owner) => (PhysicsMutableGame)owner.Game;
    private static Func<long, long, long> Logic(DevelopmentOwner owner) => owner.ActiveSource == Source ? Add
        : owner.ActiveSource == DoubleSource ? Double : throw new DevelopmentException("AUTHORING_VERIFY_SOURCE");
    private static DevelopmentCommand Command(string action, params string[] args) => new(action, args);
    private static void Execute(PhysicsMutableGame game, DevelopmentCommand command) => game.Execute(command, Add);
    private static DevelopmentOwner Apply(DevelopmentOwner owner, DevelopmentCommand command) => owner.Prepare(command, Logic(owner));
    private static void Check(string name, bool passed)
    {
        Checks.Add((name, passed)); if (!passed) throw new InvalidOperationException("Check failed: " + name);
    }
    private static void Equal(string name, byte[] a, byte[] b) => Check(name, a.AsSpan().SequenceEqual(b));
    private static string Code(Action action)
    {
        try { action(); return "accepted"; }
        catch (DevelopmentException e) { return e.Message; }
        catch (EcsException e) { return e.Code; }
        catch (RigidBodyException e) { return e.Code; }
        catch (RenderContractException e) { return e.Code; }
    }
    private static void Reject(string name, PhysicsMutableGame game, Action action, string expected)
    {
        byte[] before = game.Save(); string code = Code(action);
        Check(name + "-diagnostic-" + code, code == expected);
        Equal(name + "-all-game-bytes-held", before, game.Save());
        Payload.Add(name + "\t" + code + "\t" + Hash(before) + "\t" + Convert.ToBase64String(before));
    }

    internal static int Run(string[] args)
    {
        string? output = null, resume = null; bool verify = false;
        try
        {
            for (int i = 0; i < args.Length; i++)
                if (args[i] == "--authoring-verify") verify = true;
                else if (args[i] == "--authoring-resume" && i + 1 < args.Length) resume = Path.GetFullPath(args[++i]);
                else if (args[i] == "--output" && i + 1 < args.Length) output = Path.GetFullPath(args[++i]);
                else throw new ArgumentException("Unknown authoring verification argument.");
            if (output is null || verify == (resume is not null) || Path.Exists(output))
                throw new ArgumentException("Use --authoring-verify --output <new>, or --authoring-resume <pending.devhost> --output <new>.");
            Directory.CreateDirectory(output);
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        Checks.Clear(); States.Clear(); Events.Clear(); Payload.Clear(); string? failure = null;
        try
        {
            if (verify)
            {
                Compatibility(); MeshWire(); LifetimesAndCas(); CapturePreflight();
                var owner = PendingFixture(); byte[] pending = owner.Save();
                File.WriteAllBytes(Path.Combine(output, "pending.devhost"), pending);
                WriteProducer(Path.Combine(output, "producer.json"), pending);
                owner = Continue(owner);
                File.WriteAllBytes(Path.Combine(output, "final.devhost"), owner.Save());
                Equal("authoring-final-full-external-owner-replay", owner.Save(), DevelopmentOwner.Load(owner.Save(), Fresh(), Double).Save());
            }
            else
            {
                string origin = Path.GetDirectoryName(resume!)!;
                using var producer = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(origin, "producer.json")));
                Check("authoring-resume-different-real-pid", producer.RootElement.GetProperty("pid").GetInt32() != Environment.ProcessId);
                byte[] pending = File.ReadAllBytes(resume!); var owner = DevelopmentOwner.Load(pending, Fresh(), Double);
                Equal("authoring-resume-owned-input-canonical", pending, owner.Save());
                owner = Continue(owner);
                Equal("authoring-resume-all-owner-state-rows", DevelopmentFormat.Utf8.GetBytes(string.Join('\n', States) + "\n"), File.ReadAllBytes(Path.Combine(origin, "states.tsv")));
                Equal("authoring-resume-all-raw-events", DevelopmentFormat.Utf8.GetBytes(string.Join('\n', Events) + "\n"), File.ReadAllBytes(Path.Combine(origin, "events.tsv")));
                Equal("authoring-resume-final-full-owner", owner.Save(), File.ReadAllBytes(Path.Combine(origin, "final.devhost")));
                File.WriteAllBytes(Path.Combine(output, "final.devhost"), owner.Save());
            }
        }
        catch (Exception e) { failure = e.ToString(); }
        File.WriteAllText(Path.Combine(output!, "states.tsv"), string.Join('\n', States) + "\n", DevelopmentFormat.Utf8);
        File.WriteAllText(Path.Combine(output!, "events.tsv"), string.Join('\n', Events) + "\n", DevelopmentFormat.Utf8);
        File.WriteAllText(Path.Combine(output!, "payload.tsv"), string.Join('\n', Payload) + "\n", DevelopmentFormat.Utf8);
        WriteReport(Path.Combine(output!, "report.json"), failure);
        Console.WriteLine(failure ?? ("Authoring Game CPU checks passed: " + Checks.Count.ToString(CultureInfo.InvariantCulture)));
        return failure is null ? 0 : 1;
    }

    private static void Compatibility()
    {
        foreach (bool joint in new[] { false, true })
        {
            var old = new PhysicsMutableGame(joint);
            var explicitOld = new PhysicsMutableGame(joint ? PhysicsMutableProfile.Joints : PhysicsMutableProfile.LegacyBodies);
            Equal("authoring-bool-enum-old-initial-" + joint, old.Save(), explicitOld.Save());
            Execute(old, Command("step")); Execute(old, Command("rng")); byte[] bytes = old.Save();
            var load = PhysicsMutableGame.FromSave(bytes);
            Check("authoring-old-profile-preserved-" + joint, !load.AuthoringEditingEnabled && load.JointEditingEnabled == joint
                && !load.Session.AuthoringTopologyEnabled && bytes.AsSpan(0, 8).SequenceEqual(joint ? "MUTGAME2"u8 : "MUTGAME1"u8));
            Equal("authoring-old-load-fork-" + joint, bytes, ((PhysicsMutableGame)load.Fork()).Save());
            foreach (string action in new[] { "terrain-spawn", "mesh-spawn", "terrain-destroy", "body-edit", "terrain-preset" })
                Reject("authoring-old-refuses-" + joint + "-" + action, load, () => Execute(load, Command(action)), "MUTABLE_GAME_AUTHORING_PROFILE");
            Execute(load, Command("reset"));
            Equal("authoring-old-reset-state-" + joint, load.StateBytes, new PhysicsMutableGame(joint).StateBytes);
            Check("authoring-old-inspect-unchanged-" + joint, load.Inspect().SelectMany(e => e.Fields).All(f => f.Name != "PhysicsAuthoring.definitions"));
        }
        var game = Fresh();
        Check("authoring-v3-profile-magic-and-nested-v14", game.AuthoringEditingEnabled && game.JointEditingEnabled
            && game.Save().AsSpan(0, 8).SequenceEqual("MUTGAME3"u8) && game.StateBytes.AsSpan(0, 8).SequenceEqual("RIGSES14"u8));
        Execute(game, Command("step"));
        var field = game.Inspect().SelectMany(e => e.Fields).Single(f => f.Name == "PhysicsAuthoring.definitions");
        using var json = JsonDocument.Parse(field.Value);
        Check("authoring-compact-protected-inspect", !field.Writable && field.Kind == "Json"
            && json.RootElement.GetProperty("bodies").GetArrayLength() == 3 && json.RootElement.GetProperty("terrain").GetArrayLength() == 0);
        Reject("authoring-protected-inspect-edit", game, () => Execute(game, Command("set-field", MutableScene.FloorEntity.ToString(),
            field.ComponentId, field.FieldId, "[]")), "MUTABLE_GAME_PROTECTED_COMPONENT");
        Reject("authoring-pinned-body-edit", game, () => Execute(game, game.BodyEditCommand(MutableScene.FloorEntity,
            game.BodyDefinition(MutableScene.FloorEntity))), "MUTABLE_GAME_PINNED_ENTITY");
        Reject("authoring-pinned-terrain-destroy", game, () => Execute(game, game.TerrainDestroyCommand(MutableScene.FloorEntity)), "MUTABLE_GAME_PINNED_ENTITY");
        Reject("authoring-reserved-terrain-id", game, () => Execute(game, Command("terrain-spawn", Id(501).ToString(), "100", "Plane", Raw(S), "0", "0", Raw(-2 * S))), "MUTABLE_GAME_COLLIDER_ID");
    }

    private static void MeshWire()
    {
        var game = Fresh(); var shortCommand = game.MeshPresetCommand(Id(502), 502);
        Check("authoring-short-mesh-fixed-seven-chunks", shortCommand.Arguments.Length == 7 && shortCommand.Arguments[6] == "");
        var triangles = Enumerable.Range(0, 1024).Select(i =>
        {
            long x = i % 32 * (S / 4), z = i / 32 * (S / 4);
            return new RigidMeshTriangle((uint)i + 1, new(x, 0, z), new(x, 0, z + S / 8), new(x + S / 8, 0, z));
        });
        var mesh = RigidStaticMesh.Cook(triangles, RigidMeshSidedness.FrontOnly);
        var command = game.CreateMeshCommand(Id(510), new(510, mesh, new(-8 * S, 0, -8 * S)));
        Check("authoring-max-mesh-canonical-two-chunks", mesh.Save().Length == 77908 && command.Arguments[5].Length == 65536
            && command.Arguments[6].Length == 38344 && command.Arguments.Length == 7);
        Execute(game, command); byte[] pending = game.Save();
        Equal("authoring-max-pending-cook-full-replay", pending, PhysicsMutableGame.FromSave(pending).Save());
        var malformed = shortCommand.Arguments.ToArray(); malformed[5] = "AAAA";
        Reject("authoring-mesh-size-before-load", game, () => Execute(game, new("mesh-spawn", malformed)), "MUTABLE_GAME_MESH_SIZE");
        malformed = command.Arguments.ToArray(); string all = malformed[5] + malformed[6];
        malformed[5] = all[..65532]; malformed[6] = all[65532..];
        Reject("authoring-mesh-noncanonical-split", game, () => Execute(game, new("mesh-spawn", malformed)), "MUTABLE_GAME_MESH_CHUNKS");
        malformed = shortCommand.Arguments.ToArray(); malformed[5] = "!" + malformed[5][1..];
        Reject("authoring-mesh-invalid-base64", game, () => Execute(game, new("mesh-spawn", malformed)), "MUTABLE_GAME_MESH_BASE64");
        var corrupt = Convert.FromBase64String(shortCommand.Arguments[5]); corrupt[^1] ^= 1;
        malformed = shortCommand.Arguments.ToArray(); malformed[5] = Convert.ToBase64String(corrupt);
        Reject("authoring-mesh-inner-sha", game, () => Execute(game, new("mesh-spawn", malformed)), "MESH_SNAPSHOT_HASH");
        var fresh = Fresh(); Execute(fresh, Command("terrain-preset", Id(503).ToString(), "503", "Ramp"));
        var raw = Fresh(); Execute(raw, raw.MeshPresetCommand(Id(503), 503, true));
        Equal("authoring-convenience-expands-primary-owned-cook", fresh.Save(), raw.Save());
        var owner = new DevelopmentOwner(Fresh(), Source).Prepare(Command("terrain-preset", Id(503).ToString(), "503", "Ramp"), Add);
        Equal("authoring-convenience-outer-journal-replay", owner.Save(), DevelopmentOwner.Load(owner.Save(), Fresh(), Add).Save());
    }

    private static void LifetimesAndCas()
    {
        var game = Fresh(); Execute(game, Command("step")); var entity = Id(601);
        var mesh = new RigidStaticMeshCollider(601, MutableAuthoringPresets.Mesh(false), new(S, S / 2, 0));
        Execute(game, game.CreateMeshCommand(entity, mesh)); Execute(game, Command("step"));
        var old = game.Session.Get(entity);
        Check("authoring-mesh-enter-full-owner", game.LastStep!.TopologyEvents.Any(e => e.Physics.Kind == TriggerEventKind.Enter
            && e.Physics.Pair == new TriggerPair(200, 601) && e.EntityA == MutableScene.TriggerEntity && e.EntityB == entity && e.HandleB == old.Handle));
        Execute(game, game.TerrainDestroyCommand(entity)); var deletion = game.PendingTerrainDeletions.Single();
        Check("authoring-pending-terrain-exact-observation", deletion.Entity == entity && deletion.Handle == old.Handle
            && deletion.ColliderId == 601 && deletion.Kind == MutableTerrainKind.Mesh && deletion.MeshHash == mesh.Mesh.AssetHash && deletion.Position == mesh.Position);
        var replacementEntity = Id(602); Execute(game, game.CreateMeshCommand(replacementEntity, mesh));
        byte[] pending = game.Save(); var external = PhysicsMutableGame.FromSave(pending);
        Check("authoring-deletion-fork-load-observation", ((PhysicsMutableGame)game.Fork()).PendingTerrainDeletions.SequenceEqual(game.PendingTerrainDeletions)
            && external.PendingTerrainDeletions.SequenceEqual(game.PendingTerrainDeletions));
        var projection = external.PendingTerrainDeletions; projection[0] = default;
        Check("authoring-deletion-projection-owned", external.PendingTerrainDeletions.Single() == deletion);
        Execute(game, Command("step")); var current = game.Session.Get(replacementEntity);
        Check("authoring-terrain-reuse-full-new-lifetime", current.Handle != old.Handle && game.PendingTerrainDeletions.Length == 0
            && game.CommittedTerrainDeletions.Single() == deletion);
        var events = game.LastStep!.TopologyEvents;
        Check("authoring-reuse-exit-old-enter-new-owner", events.Any(e => e.Physics.Kind == TriggerEventKind.Exit && e.EntityB == entity && e.HandleB == old.Handle)
            && events.Any(e => e.Physics.Kind == TriggerEventKind.Enter && e.EntityB == replacementEntity && e.HandleB == current.Handle));
        Reject("authoring-stale-terrain-fullhandle", game, () => Execute(game, Command("terrain-destroy", replacementEntity.ToString(), Raw(old.Handle.Index), Raw(old.Handle.Generation))), "MUTABLE_GAME_STALE_HANDLE");
        Reject("authoring-body-destroy-terrain", game, () => Execute(game, Command("body-destroy", replacementEntity.ToString(), Raw(current.Handle.Index), Raw(current.Handle.Generation))), "MUTABLE_GAME_BODY_ENTITY");
        var actor = MutableScene.ActorEntity; var beforeDefinition = game.BodyDefinition(actor);
        var desired = beforeDefinition with { MassRaw = 2 * S };
        Execute(game, game.BodyEditCommand(actor, desired)); var edit = game.PendingBodyEdits.Single();
        Reject("authoring-one-pending-body-edit", game, () => Execute(game, game.BodyEditCommand(actor, desired)), "MUTABLE_BODY_EDIT_PENDING");
        Check("authoring-pending-edit-full-replay-and-fork", PhysicsMutableGame.FromSave(game.Save()).PendingBodyEdits.SequenceEqual([edit])
            && ((PhysicsMutableGame)game.Fork()).PendingBodyEdits.SequenceEqual([edit]));
        Execute(game, Command("step"));
        Check("authoring-edit-committed-definition-handle", game.BodyDefinition(actor) == desired && game.PendingBodyEdits.Length == 0
            && game.CommittedBodyEdits.Single() == edit && game.Session.Get(actor).Handle == edit.Handle);
        Reject("authoring-stale-definition-CAS", game, () => Execute(game, game.BodyEditCommand(edit)), "MUTABLE_BODY_EDIT_CAS");
        var saved = game.Save(); var wrong = game.Session;
        wrong.QueueEditBody(wrong.Get(actor).Handle, desired, desired with { MassRaw = 3 * S }); wrong.Step();
        Reject("authoring-valid-nested-state-forgery-replay", game, () => PhysicsMutableGame.FromSave(ReplaceCurrent(saved, wrong.Save())), "MUTABLE_GAME_SAVE_REPLAY");
        Execute(game, Command("reset"));
        Check("authoring-reset-profile-and-observations", game.AuthoringEditingEnabled && game.CommittedBodyEdits.Length == 0
            && game.PendingBodyEdits.Length == 0 && game.CommittedTerrainDeletions.Length == 0 && game.PendingTerrainDeletions.Length == 0);
        Equal("authoring-reset-external-replay", game.Save(), PhysicsMutableGame.FromSave(game.Save()).Save());
        Equal("authoring-reset-initial-state", game.StateBytes, Fresh().StateBytes);
    }

    private static byte[] ReplaceCurrent(byte[] game, byte[] current)
    {
        int start = 24 + BinaryPrimitives.ReadInt32LittleEndian(game.AsSpan(16));
        int length = BinaryPrimitives.ReadInt32LittleEndian(game.AsSpan(20));
        var result = new byte[game.Length - length + current.Length];
        game.AsSpan(0, start).CopyTo(result); current.CopyTo(result.AsSpan(start));
        game.AsSpan(start + length).CopyTo(result.AsSpan(start + current.Length));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(20), current.Length);
        SHA256.HashData(result.AsSpan(0, result.Length - 32)).CopyTo(result.AsSpan(result.Length - 32)); return result;
    }

    private static void CapturePreflight()
    {
        string build = Hash([]); var frame = new PhysicsMutablePresentation(build).Frame(Fresh());
        // Prepare/Dispose only. Shader paths are intentionally unreadable so a
        // mistaken native renderer construction cannot masquerade as this CPU fixture.
        using var capture = new PhysicsMutableCapture(new("unused", "unused", "unused", "unused", "unused", "unused"), build);
        var quad = new UiQuad(.1f, .1f, .1f, .1f, new(1, 1, 1, 1));
        string invalidUi = Code(() => { using var candidate = capture.PrepareFrame(frame with { Ui = Enumerable.Repeat(quad, 513).ToArray() }); });
        Check("authoring-capture-preflight-ui513-native-free", invalidUi == "FRAME_PROFILE" && capture.Generation == 0
            && capture.Resources().Live == 0 && capture.Resources().Created == 0);
        string invalidBinding = Code(() => { using var candidate = capture.PrepareFrame(frame with { Binding = frame.Binding with { SimEpoch = 0 } }); });
        Check("authoring-capture-preflight-invalid-binding-native-free", invalidBinding == "FRAME_BINDING" && capture.Generation == 0
            && capture.Resources().Live == 0 && capture.Resources().Created == 0);
        using (var candidate = capture.PrepareFrame(frame with { Ui = Enumerable.Repeat(quad, 512).ToArray() }))
            Check("authoring-capture-preflight-512-normal-retry", candidate.Isolated && capture.Generation == 0 && capture.Resources().Created == 0);
        using (var candidate = capture.PrepareFrame(frame))
            Check("authoring-capture-preflight-lease-returned", candidate.Isolated && capture.Generation == 0
                && capture.Resources().Live == 0 && capture.Resources().AllocationBytes == 0);
    }

    private static DevelopmentOwner PendingFixture()
    {
        var owner = new DevelopmentOwner(Fresh(), Source);
        owner = Apply(owner, Command("body-spawn", Id(3).ToString(), "3", "Sphere", "0", Raw(3 * S), Raw(-S)));
        owner = Apply(owner, Command("step")); var game = Game(owner);
        owner = Apply(owner, game.JointPresetCommand(1, JointKind.BallSocket, MutableScene.FloorEntity, Id(3)));
        while (Game(owner).Tick < 8) owner = Apply(owner, Command("step"));
        byte[] beforeCode = Game(owner).Save(); owner = owner.PrepareCode(DoubleSource);
        Equal("authoring-controlled-code-branch-holds-game", beforeCode, Game(owner).Save());
        while (Game(owner).Tick < 16) owner = Apply(owner, Command("step"));
        Check("authoring-controlled-branch-score24", Game(owner).Score == 24 && owner.Control.SimEpoch == 2);
        game = Game(owner); owner = Apply(owner, game.BodyEditPresetCommand(Id(3), RigidGeometryKind.Capsule, 2 * S));
        owner = Apply(owner, Game(owner).PlanePresetCommand(Id(501), 501));
        owner = Apply(owner, Game(owner).MeshPresetCommand(Id(502), 502));
        Check("authoring-pending-tick16-owned-three-commands", Game(owner).Tick == 16 && Game(owner).PendingCount == 3
            && Game(owner).PendingBodyEdits.Length == 1 && Game(owner).Session.Physics.Planes.Length == 0 && Game(owner).Session.Physics.Meshes.Length == 0);
        Equal("authoring-mixed-pending-full-owner-load", owner.Save(), DevelopmentOwner.Load(owner.Save(), Fresh(), Double).Save());
        return owner;
    }

    private static EntityId TerrainEntity(PhysicsMutableGame game, uint id) => game.Session.PhysicsBindings.Single(b => b.ColliderId == id).EntityId;
    private static DevelopmentOwner Continue(DevelopmentOwner owner)
    {
        Check("authoring-continuation-input-tick-and-pending", Game(owner).Tick == 16 && Game(owner).PendingCount == 3);
        for (int i = 0; i < 128; i++)
        {
            if (i != 0 && i % 16 == 0)
            {
                var game = Game(owner);
                owner = Apply(owner, game.TerrainDestroyCommand(TerrainEntity(game, 501)));
                owner = Apply(owner, Game(owner).TerrainDestroyCommand(TerrainEntity(Game(owner), 502)));
                owner = Apply(owner, Game(owner).PlanePresetCommand(Id((uint)(10501 + i)), 501));
                owner = Apply(owner, Game(owner).MeshPresetCommand(Id((uint)(10502 + i)), 502, i % 32 != 0));
                game = Game(owner);
                owner = Apply(owner, game.BodyEditPresetCommand(Id(3), i % 32 == 0 ? RigidGeometryKind.Capsule : RigidGeometryKind.Sphere, i % 32 == 0 ? S : 2 * S));
            }
            owner = Apply(owner, Command("step")); var accepted = Game(owner); byte[] save = owner.Save(); byte[] events = EventBytes(accepted.LastStep);
            Check("authoring-continuation-owner-authority-" + i, accepted.Tick == 17 + i && accepted.PendingCount == 0
                && accepted.Session.PhysicsBindings.Length == 6 && accepted.JointBindings.Single().Handle == new MutableJointHandle(1, 1));
            Check("authoring-continuation-raw-shape-" + i, accepted.BodyDefinition(Id(3)).Kind == (i < 16 || i / 16 % 2 == 0 ? RigidGeometryKind.Capsule : RigidGeometryKind.Sphere));
            States.Add(Raw(accepted.Tick) + "\t" + Hash(save) + "\t" + Convert.ToBase64String(save));
            Events.Add(Raw(accepted.Tick) + "\t" + Hash(events) + "\t" + Convert.ToBase64String(events));
        }
        Check("authoring-continuation-128-final-score", Game(owner).Tick == 144 && Game(owner).Score == 280 && States.Count == 128);
        return owner;
    }

    private static byte[] EventBytes(MutableRigidStepResult? result)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, DevelopmentFormat.Utf8, true);
        writer.Write("GAMEEV03"u8); writer.Write(result is not null);
        void Vector(PhysicsVector3 v) { writer.Write(v.XRaw); writer.Write(v.YRaw); writer.Write(v.ZRaw); }
        void Trigger(TriggerEvent e) { writer.Write(e.Tick); writer.Write(e.Pair.ColliderA); writer.Write(e.Pair.ColliderB); writer.Write((uint)e.Kind); }
        void Owner(EntityId id, EcsEntityHandle h) { writer.Write(id.ToString()); writer.Write(h.Index); writer.Write(h.Generation); }
        if (result is { } r)
        {
            writer.Write(r.Ecs.Tick); var d = r.Dynamics; writer.Write(d.WarmContactCount); writer.Write(d.ContinuousImpactCount);
            writer.Write(d.DiscardedJointWarmStartCount); writer.Write(d.DiscardedContactWarmStartCount); writer.Write(d.Events.Length);
            foreach (var e in d.Events)
            {
                writer.Write(e.Substep); var c = e.Contact; writer.Write(c.BodyA); writer.Write(c.BodyB); writer.Write(c.FeatureId);
                Vector(c.Point); Vector(c.Normal); writer.Write(c.PenetrationRaw); writer.Write(c.ChildA); writer.Write(c.ChildB);
                writer.Write(e.NormalImpulseRaw); Vector(e.TangentImpulse); writer.Write(e.Continuous); writer.Write(e.ProximityBand);
            }
            writer.Write(d.TriggerEvents.Length); foreach (var e in d.TriggerEvents) Trigger(e);
            writer.Write(r.TopologyEvents.Length);
            foreach (var e in r.TopologyEvents) { Trigger(e.Physics); Owner(e.EntityA, e.HandleA); Owner(e.EntityB, e.HandleB); }
        }
        writer.Flush(); return stream.ToArray();
    }
    private static void WriteProducer(string path, byte[] pending)
    {
        using var stream = File.Create(path); using var json = new Utf8JsonWriter(stream);
        json.WriteStartObject(); json.WriteNumber("pid", Environment.ProcessId); json.WriteString("pendingSha256", Hash(pending)); json.WriteEndObject();
    }
    private static void WriteReport(string path, string? failure)
    {
        using var stream = File.Create(path); using var json = new Utf8JsonWriter(stream, new() { Indented = true });
        json.WriteStartObject(); json.WriteNumber("schemaVersion", 1); json.WriteString("status", failure is null ? "passed" : "failed");
        json.WriteString("runtime", RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT"); json.WriteNumber("processId", Environment.ProcessId);
        json.WriteNumber("checks", Checks.Count); json.WriteString("failure", failure);
        json.WriteString("scope", "Game3 public API; full owned saves/events/replay; controlled source/logic branch fixture; no IL/build/GPU invocation");
        json.WriteStartArray("results"); foreach (var c in Checks) { json.WriteStartObject(); json.WriteString("name", c.Name); json.WriteBoolean("passed", c.Passed); json.WriteEndObject(); }
        json.WriteEndArray(); json.WriteEndObject();
    }
}
