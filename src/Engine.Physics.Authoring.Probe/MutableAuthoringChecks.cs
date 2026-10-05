using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.Authoring.Probe;

internal static partial class MutableAuthoringChecks
{
    private const long S = Fix64.Scale;
    private const int ContinuationTicks = 128;
    private const string SystemName = "authoring-rng-score";
    private const string FailureMessage = "authoring-late-system-failure";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly ComponentId ScoreId = ComponentId.Parse("79000000-0000-4000-8000-000000000001");
    private static readonly FieldId ScoreField = FieldId.Parse("79100000-0000-4000-8000-000000000001");
    private static Action<string, bool> _check = (_, _) => throw new InvalidOperationException("authoring-check-not-configured");
    private static readonly List<string> Cases = [];

    public static void Run(Action<string, bool> check, string output)
    {
        ArgumentNullException.ThrowIfNull(check); ArgumentNullException.ThrowIfNull(output);
        _check = check; Cases.Clear(); Directory.CreateDirectory(output);
        TerrainLifetimeChecks(); BodyEditChecks(); LateFailureChecks(); PendingCapacityChecks();
        PendingCasCorruptionChecks(); MalformedAuthoringDraftChecks(); ContinuationChecks(output);
        File.WriteAllText(Path.Combine(output, "authoring-session-cases.tsv"), string.Join('\n', Cases) + "\n", Utf8);
    }
    /// <summary>input is a producer's authoring-resume.bin; expected files and producer PID metadata are its siblings.</summary>
    public static void Resume(Action<string, bool> check, string input, string output)
    {
        ArgumentNullException.ThrowIfNull(check); ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(output);
        _check = check; Cases.Clear(); Directory.CreateDirectory(output);
        string source = Path.GetDirectoryName(Path.GetFullPath(input))!;
        using var producer = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(source, "authoring-resume-producer.json")));
        int producerPid = producer.RootElement.GetProperty("pid").GetInt32();
        Check("v14-resume-different-real-pid", producerPid != Environment.ProcessId);
        byte[] snapshot = File.ReadAllBytes(input); var session = MutableRigidSession.Load(snapshot);
        Check("v14-resume-input-owned-canonical", session.Save().AsSpan().SequenceEqual(snapshot)
            && session.AuthoringTopologyEnabled && session.JointTopologyEnabled && session.PendingCount == 4);
        long start = session.Tick; var (rows, events) = Continue128(session, "separate-pid");
        string expectedRows = File.ReadAllText(Path.Combine(source, "authoring-resume-expected.tsv"), Utf8);
        byte[] expectedEvents = File.ReadAllBytes(Path.Combine(source, "authoring-resume-events-expected.bin"));
        byte[] expectedFinal = File.ReadAllBytes(Path.Combine(source, "authoring-resume-final.bin"));
        Check("v14-resume-128-complete-states", string.Join('\n', rows) + "\n" == expectedRows);
        Check("v14-resume-128-all-raw-events", events.AsSpan().SequenceEqual(expectedEvents));
        Check("v14-resume-128-final-full-save", session.Save().AsSpan().SequenceEqual(expectedFinal));
        Check("v14-resume-real-tick-count", rows.Length == ContinuationTicks && session.Tick == start + ContinuationTicks && session.PendingCount == 0);
        File.WriteAllText(Path.Combine(output, "states.tsv"), string.Join('\n', rows) + "\n", Utf8);
        File.WriteAllBytes(Path.Combine(output, "events.bin"), events);
        File.WriteAllBytes(Path.Combine(output, "final.bin"), session.Save());
        WritePid(Path.Combine(output, "authoring-resume-consumer.json"), start, session.Tick, snapshot, session.Save(), producerPid);
    }
    private static void Check(string name, bool value) => _check(name, value);
    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static string I(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static EntityId Entity(uint id) => EntityId.Parse("78000000-0000-4000-8000-" + id.ToString("x12", CultureInfo.InvariantCulture));
    private static EcsComponent Score(long value) => new(ScoreId, [new(ScoreField, EcsValue.FromInt64(value))]);
    private static ContactBody Body(uint id, RigidGeometry shape, PhysicsVector3 position, bool isStatic = false)
        => RigidShapeMassProperties.CreateBody(id, S, shape, position, isStatic: isStatic);
    private static MutableRigidSession FixtureSession(bool system = true)
    {
        var world = new RigidDynamicsWorld([
            Body(1, RigidGeometry.Sphere(S / 8), new(0, 3 * S, 0)),
            Body(2, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(8 * S, S, 0), true),
            Body(3, RigidGeometry.Sphere(S / 8), new(12 * S, 3 * S, 0)),
            Body(100, RigidGeometry.Box(new(4 * S, S / 8, 4 * S)), new(0, -S / 8, 0), true),
            Body(200, RigidGeometry.Box(new(S / 2, S / 2, S / 2)), new(0, 3 * S, 0), true)],
            settings: new(default, 0, S / 2, true), joints: [Joint(7)], continuousBodies: [1, 3],
            sleep: new(QuietTicks: 8), collision: new([new(200, 1, uint.MaxValue, true)]), kinematicBodies: [2]);
        var schema = new EcsComponentSchema(ScoreId, "authoring-score", 1,
            [new(ScoreField, "score", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, long.MaxValue)]);
        var session = new MutableRigidSession(world,
            new uint[] { 1, 2, 3, 100, 200 }.Select(id => new PhysicsEntityBinding(Entity(id), id)), [schema], seed: 41,
            systems: system ? [new(SystemName, writes: [ScoreId], usesRandom: true)] : [], authoringTopology: true);
        session.QueueAdd(session.Get(Entity(100)).Handle, Score(0));
        _ = session.Step(systems: system ? [new(SystemName, _ => { })] : []);
        return session;
    }
    private static JointDefinition Joint(uint id, JointKind kind = JointKind.BallSocket)
        => new(id, kind, 100, id == 53 ? 3u : 1u, new(id == 53 ? 12 * S : 0, 3 * S + S / 8, 0), default,
            kind == JointKind.Hinge ? PhysicsVector3.UnitZ : default,
            kind == JointKind.Hinge ? PhysicsVector3.UnitZ : default,
            kind == JointKind.Hinge ? PhysicsVector3.UnitX : default,
            kind == JointKind.Hinge ? PhysicsVector3.UnitX : default);
    private static PlaneTopologyAddition Plane(uint id = 501)
        => new(new(id, PhysicsVector3.UnitY, 3 * S), new(id, 1, uint.MaxValue, true));
    private static MeshTopologyAddition Mesh(uint id = 502)
    {
        long h = S / 2;
        var cooked = RigidStaticMesh.Cook([
            new(1, new(-h, 0, -h), new(-h, 0, h), new(h, 0, -h)),
            new(2, new(h, 0, -h), new(-h, 0, h), new(h, 0, h))], RigidMeshSidedness.FrontOnly);
        return new(new(id, cooked, new(5 * S, S, 0)), new(id, 1, uint.MaxValue, true));
    }
    private static EcsEntityHandle Handle(MutableRigidSession session, uint collider)
        => session.Get(session.PhysicsBindings.Single(b => b.ColliderId == collider).EntityId).Handle;
    private static RigidPrimitiveDefinition Definition(MutableRigidSession session, uint collider = 1)
    {
        var body = session.Physics.Bodies.Single(b => b.State.Definition.Id == collider);
        return new(body.Geometry?.ShapeKind ?? (RigidGeometryKind)body.State.Definition.Shape,
            body.State.Definition.Dimensions, body.State.Definition.MassRaw);
    }
    private static void QueueMixed(MutableRigidSession session)
    {
        session.QueueEditBody(Handle(session, 1), Definition(session), new(RigidGeometryKind.Capsule, new(S / 8, S / 8, 0), 2 * S));
        session.QueueCreatePlane(new(Entity(501), "pending-plane"), Plane());
        session.QueueCreateMesh(new(Entity(502), "pending-cooked-mesh"), Mesh());
        // Separate dynamic endpoints keep this mixed edit within the existing
        // Joint CCD metric; duplicate constraints would reject before Systems.
        session.QueueCreateJoint(Joint(53), Handle(session, 100), Handle(session, 3));
        var moving = session.Physics.Bodies.Single(b => b.State.Definition.Id == 2);
        session.SetKinematicTargets([new(2, moving.State.Position + new PhysicsVector3(S / 64, 0, 0), moving.State.Orientation)]);
    }
    private static string Code(Action action)
    {
        try { action(); return "accepted"; }
        catch (EcsException error) { return error.Code; }
        catch (RigidBodyException error) { return error.Code; }
        catch (InvalidOperationException error) when (error.Message == FailureMessage) { return error.Message; }
    }
    private static void RejectSession(string name, MutableRigidSession source, Action action, string? expected = null)
    {
        byte[] before = source.Save(); string code = Code(action);
        Check(name + "-rejected-" + code, code != "accepted" && (expected is null || code == expected));
        Check(name + "-full-state-pending-rng-joint-allocator-held", source.Save().AsSpan().SequenceEqual(before));
        Cases.Add("rejected\t" + name + "\t" + code + "\t" + Hash(before) + "\t" + Convert.ToBase64String(before));
    }
    private static void RejectLoad(string name, MutableRigidSession source, byte[] damaged, string? expected = null)
        => RejectSession(name, source, () => source.Restore(damaged), expected);
    private static void RecordSession(string name, MutableRigidSession session, MutableRigidStepResult? result = null)
    {
        byte[] state = session.Save(); byte[] events = EventBytes(result is null ? [] : [result]);
        Check(name + "-canonical-save", state.AsSpan().SequenceEqual(MutableRigidSession.Load(state).Save()));
        Cases.Add("state\t" + name + "\t" + I(session.Tick) + "\t" + Hash(state) + "\t" + Convert.ToBase64String(state)
            + "\t" + Hash(events) + "\t" + Convert.ToBase64String(events));
    }
    private static void TerrainLifetimeChecks()
    {
        var session = FixtureSession(false); var initialJoint = session.JointBindings.Single();
        var loaded = MutableRigidSession.Load(session.Save());
        Check("v14-authoring-implies-joint-owned-profile", session.AuthoringTopologyEnabled && session.JointTopologyEnabled
            && session.Physics.ContactManifoldCcdProfile && session.Save().AsSpan(0, 8).SequenceEqual("RIGSES14"u8)
            && loaded.AuthoringTopologyEnabled && loaded.JointTopologyEnabled && loaded.Physics.ContactManifoldCcdProfile);
        byte[] before = session.Save(); session.QueueCreatePlane(new(Entity(501), "first-plane"), Plane());
        Check("v14-plane-pending-owned-before-entity", session.PendingCount == 1 && !session.TryGetHandle(Entity(501), out _)
            && !before.AsSpan().SequenceEqual(session.Save()));
        var planeResult = session.Step(); var oldPlane = session.Get(Entity(501));
        Check("v14-plane-created-current-raw-definition", session.Physics.Planes.Single() == Plane().Plane);
        Check("v14-plane-binding-without-pose", session.GetColliderId(oldPlane.Id) == 501
            && oldPlane.Components.All(c => c.ComponentId != EcsPhysicsSession.PoseComponentId));
        Check("v14-plane-structural-enter-new-full-owner", planeResult.TopologyEvents.Any(e => e.Physics.Kind == TriggerEventKind.Enter
            && e.Physics.Tick == 1 && e.Physics.Pair == new TriggerPair(1, 501)
            && e.EntityA == Entity(1) && e.EntityB == oldPlane.Id && e.HandleB == oldPlane.Handle));
        RecordSession("plane-created", session, planeResult);
        var meshAddition = Mesh(); session.QueueCreateMesh(new(Entity(502), "first-mesh"), meshAddition);
        byte[] ownedMeshBytes = meshAddition.Mesh.Mesh.Save(); ownedMeshBytes[^1] ^= 1;
        var meshResult = session.Step(); var oldMesh = session.Get(Entity(502)); var mesh = session.Physics.Meshes.Single();
        Check("v14-mesh-owned-cooked-definition", mesh.Mesh.AssetHash == meshAddition.Mesh.Mesh.AssetHash
            && mesh.Position == meshAddition.Mesh.Position && mesh.Mesh.Sidedness == RigidMeshSidedness.FrontOnly);
        Check("v14-mesh-binding-pose-translation", session.GetColliderId(oldMesh.Id) == 502
            && session.GetComponent(oldMesh.Id, EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.PositionXField).Raw == 5 * S);
        RecordSession("mesh-created", session, meshResult);
        RejectSession("v14-generic-destroy-plane", session, () => session.QueueDestroy(oldPlane.Handle), "MUTABLE_TERRAIN_DESTROY_COMMAND");
        RejectSession("v14-terrain-destroy-body", session, () => session.QueueDestroyTerrain(Handle(session, 1)), "MUTABLE_TERRAIN_ENTITY");
        long structuralTick = session.Tick;
        session.QueueDestroyTerrain(oldPlane.Handle); session.QueueDestroyTerrain(oldMesh.Handle);
        session.QueueCreatePlane(new(Entity(1501), "reused-plane-id"), Plane());
        session.QueueCreateMesh(new(Entity(1502), "reused-mesh-id"), Mesh());
        var reused = session.Step(); var newPlane = session.Get(Entity(1501)); var newMesh = session.Get(Entity(1502));
        Check("v14-terrain-reuse-new-full-lifetimes", oldPlane.Handle != newPlane.Handle && oldMesh.Handle != newMesh.Handle
            && !session.TryGetHandle(oldPlane.Id, out _) && !session.TryGetHandle(oldMesh.Id, out _)
            && session.GetColliderId(newPlane.Id) == 501 && session.GetColliderId(newMesh.Id) == 502);
        Check("v14-plane-reuse-exit-old-owner", reused.TopologyEvents.Any(e => e.Physics.Kind == TriggerEventKind.Exit
            && e.Physics.Tick == structuralTick && e.Physics.Pair == new TriggerPair(1, 501)
            && e.EntityB == oldPlane.Id && e.HandleB == oldPlane.Handle));
        Check("v14-plane-reuse-enter-new-owner", reused.TopologyEvents.Any(e => e.Physics.Kind == TriggerEventKind.Enter
            && e.Physics.Tick == structuralTick && e.Physics.Pair == new TriggerPair(1, 501)
            && e.EntityB == newPlane.Id && e.HandleB == newPlane.Handle));
        Check("v14-terrain-joint-full-lifetime-endpoints-held", session.JointBindings.Single() == initialJoint);
        RejectSession("v14-old-plane-fullhandle", session, () => session.QueueDestroyTerrain(oldPlane.Handle), "ECS_HANDLE_STALE");
        RejectSession("v14-old-mesh-fullhandle", session, () => session.QueueDestroyTerrain(oldMesh.Handle), "ECS_HANDLE_STALE");
        var restored = MutableRigidSession.Load(before); restored.Restore(session.Save());
        Check("v14-restore-mutable-terrain-current-coverage", restored.Save().AsSpan().SequenceEqual(session.Save()));
        RecordSession("terrain-reused", session, reused);
    }
    private static void BodyEditChecks()
    {
        var session = FixtureSession(false); var actor = session.Get(Entity(1)); var old = Definition(session);
        var replacement = new RigidPrimitiveDefinition(RigidGeometryKind.Box, new(S / 8, S / 8, S / 8), 2 * S);
        session.QueueEditBody(actor.Handle, old, replacement);
        RejectSession("v14-one-edit-per-lifetime-pending", session, () => session.QueueEditBody(actor.Handle, replacement, old), "MUTABLE_BODY_EDIT_PENDING");
        var applied = session.Step();
        Check("v14-edit-raw-definition-handle-stable", Definition(session) == replacement && session.Get(Entity(1)).Handle == actor.Handle);
        RecordSession("body-box-edit", session, applied);
        RejectSession("v14-stale-definition-cas", session, () => session.QueueEditBody(actor.Handle, old, old), "MUTABLE_BODY_EDIT_CAS");
        session.QueueCreatePlane(new(Entity(501), "body-edit-terrain-rejection"), Plane()); _ = session.Step();
        RejectSession("v14-edit-terrain-entity", session, () => session.QueueEditBody(Handle(session, 501), old, old), "MUTABLE_BODY_EDIT_ENTITY");
        var baseline = MutableRigidSession.Load(session.Save()); session.QueueEditBody(actor.Handle, replacement, replacement);
        var noOp = session.Step(); _ = baseline.Step();
        Check("v14-noop-edit-equals-normal-step-full-save", session.Save().AsSpan().SequenceEqual(baseline.Save()));
        RecordSession("body-noop-edit", session, noOp);

        var stale = FixtureSession(false); var staleHandle = Handle(stale, 1); var definition = Definition(stale);
        stale.QueueDestroyJoint(stale.GetJointHandle(7)); stale.QueueDestroy(staleHandle);
        stale.QueueCreateBody(new(Entity(3001), "new-actor-same-collider"), new(Body(1, RigidGeometry.Sphere(S / 8), new(0, 3 * S, 0)), true));
        stale.QueueEditBody(staleHandle, definition, definition);
        RejectSession("v14-late-edit-old-full-lifetime", stale, () => stale.Step(), "ECS_HANDLE_STALE");
        stale.ClearPending(); stale.QueueDestroyJoint(stale.GetJointHandle(7)); stale.QueueDestroy(staleHandle);
        stale.QueueCreateBody(new(Entity(3001), "new-actor-same-collider"), new(Body(1, RigidGeometry.Sphere(S / 8), new(0, 3 * S, 0)), true));
        _ = stale.Step();
        Check("v14-body-reuse-fullhandle-new", Handle(stale, 1) != staleHandle && stale.Get(Entity(3001)).Handle == Handle(stale, 1));
        RejectSession("v14-old-body-edit-fullhandle", stale, () => stale.QueueEditBody(staleHandle, definition, definition), "ECS_HANDLE_STALE");
    }
    private static void LateFailureChecks()
    {
        var session = FixtureSession(true); QueueMixed(session);
        byte[] before = session.Save(); var oldWorld = session.World; var oldJoints = session.JointBindings;
        var targets = session.Physics.PendingKinematicTargets; var oldDefinition = Definition(session);
        bool systemReached = false, candidateScoreWritten = false, candidateRandomConsumed = false;
        RejectSession("v14-after-mixed-physics-system-failure", session, () => session.Step(systems:
            [new(SystemName, context => { systemReached = true; _ = context.NextRandomUInt32(); candidateRandomConsumed = true;
                context.Set(Entity(100), Score(99)); candidateScoreWritten = context.Get(Entity(100), ScoreId).Equals(Score(99));
                throw new InvalidOperationException(FailureMessage); })]), FailureMessage);
        Check("v14-late-system-reached-after-physics-with-candidate-writes", systemReached && candidateScoreWritten && candidateRandomConsumed);
        Check("v14-system-failure-explicit-rng-and-score-held", session.World.RngState == oldWorld.RngState
            && session.World.RngCursor == oldWorld.RngCursor && session.GetComponent(Entity(100), ScoreId).Equals(Score(0)));
        Check("v14-system-failure-explicit-joint-target-definition-held", session.JointBindings.SequenceEqual(oldJoints)
            && session.Physics.PendingKinematicTargets.SequenceEqual(targets) && Definition(session) == oldDefinition
            && session.Physics.Planes.Length == 0 && session.Physics.Meshes.Length == 0 && session.PendingCount == 4);
        var loaded = MutableRigidSession.Load(before); var successful = session.Step(systems: [SuccessfulSystem()]);
        var resumed = loaded.Step(systems: [SuccessfulSystem()]);
        Check("v14-failed-candidate-then-retry-complete-state", session.Save().AsSpan().SequenceEqual(loaded.Save()));
        Check("v14-failed-candidate-then-retry-complete-events", EventBytes([successful]).AsSpan().SequenceEqual(EventBytes([resumed])));
        Check("v14-retry-joint-generation-not-spent-on-failure", session.GetJointHandle(53) == new MutableJointHandle(53, 2)
            && session.GetJointHandle(7) == oldJoints.Single().Handle);
        RecordSession("late-failure-successful-retry", session, successful);
    }
    private static void PendingCapacityChecks()
    {
        var session = FixtureSession(); var handle = Handle(session, 100);
        for (int i = 0; i < 64; i++) session.QueueSet(handle, Score(i));
        Check("v14-pending-64-owned", session.PendingCount == 64 && MutableRigidSession.Load(session.Save()).PendingCount == 64);
        RejectSession("v14-pending-65-terrain", session, () => session.QueueCreatePlane(new(Entity(501), "too-late-plane"), Plane()), "MUTABLE_PENDING_COUNT");
        session.ClearPending(); Check("v14-clear-pending-only-fifo", session.PendingCount == 0);
    }
    private static void PendingCasCorruptionChecks()
    {
        var session = FixtureSession(); QueueMixed(session); byte[] good = session.Save();
        int ecs = BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(80));
        int physics = BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(84));
        int lifetime = checked(92 + ecs + physics);
        int jointCount = BinaryPrimitives.ReadInt32LittleEndian(good.AsSpan(lifetime + 8));
        int command = checked(lifetime + 12 + jointCount * 12);
        Check("v14-cas-corruption-real-pending-setup", good.AsSpan(0, 8).SequenceEqual("RIGSES14"u8)
            && BinaryPrimitives.ReadUInt32LittleEndian(good.AsSpan(command)) == 12 && session.PendingCount == 4);
        var badExpected = (byte[])good.Clone(); BinaryPrimitives.WriteInt64LittleEndian(badExpected.AsSpan(command + 40), S + 1); Rehash(badExpected);
        RejectLoad("v14-rehashed-owned-expected-cas", session, badExpected, "MUTABLE_BODY_EDIT_CAS");
        var badHandle = (byte[])good.Clone(); uint generation = BinaryPrimitives.ReadUInt32LittleEndian(badHandle.AsSpan(command + 8));
        BinaryPrimitives.WriteUInt32LittleEndian(badHandle.AsSpan(command + 8), generation + 1); Rehash(badHandle);
        RejectLoad("v14-rehashed-owned-edit-fullhandle", session, badHandle, "ECS_HANDLE_STALE");
        // Insert a second complete real edit request, then repair the outer
        // digest/count. A valid CAS cannot bypass the single-pending policy.
        const int editBytes = 4 + 4 + 4 + 36 + 36;
        var duplicate = new byte[good.Length + editBytes];
        good.AsSpan(0, command).CopyTo(duplicate);
        good.AsSpan(command, editBytes).CopyTo(duplicate.AsSpan(command));
        good.AsSpan(command).CopyTo(duplicate.AsSpan(command + editBytes));
        BinaryPrimitives.WriteInt32LittleEndian(duplicate.AsSpan(88), 5); Rehash(duplicate);
        RejectLoad("v14-rehashed-owned-duplicate-pending-edit", session, duplicate, "MUTABLE_BODY_EDIT_PENDING");
    }
    private static void Rehash(byte[] bytes) => SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes.AsSpan(bytes.Length - 32));
    private static EcsSystemInvocation SuccessfulSystem() => new(SystemName, context =>
    {
        long current = context.Get(Entity(100), ScoreId).Get(ScoreField).Raw;
        uint random = context.NextRandomUInt32(); context.Set(Entity(100), Score(checked(current + random % 3)));
    });
    private static MutableRigidStepResult Advance(MutableRigidSession session, int index)
    {
        if (index != 0 && index % 16 == 0)
        {
            session.QueueDestroyTerrain(Handle(session, 501)); session.QueueDestroyTerrain(Handle(session, 502));
            session.QueueCreatePlane(new(Entity((uint)(10000 + index)), "continued-plane"), Plane());
            session.QueueCreateMesh(new(Entity((uint)(20000 + index)), "continued-mesh"), Mesh());
            var next = index % 32 == 0 ? new RigidPrimitiveDefinition(RigidGeometryKind.Capsule, new(S / 8, S / 8, 0), S)
                : new RigidPrimitiveDefinition(RigidGeometryKind.Sphere, new(S / 4, 0, 0), 2 * S);
            session.QueueEditBody(Handle(session, 1), Definition(session), next);
            session.QueueDestroyJoint(session.GetJointHandle(53));
            session.QueueCreateJoint(Joint(53, index % 32 == 0 ? JointKind.BallSocket : JointKind.Hinge), Handle(session, 100), Handle(session, 3));
        }
        var moving = session.Physics.Bodies.Single(b => b.State.Definition.Id == 2);
        session.SetKinematicTargets([new(2, moving.State.Position + new PhysicsVector3(S / 64, 0, 0), moving.State.Orientation)]);
        return session.Step(systems: [SuccessfulSystem()]);
    }
    private static (string[] Rows, byte[] Events) Continue128(MutableRigidSession session, string name)
    {
        var fixedJoint = session.JointBindings.Single(j => j.Handle.Id == 7);
        var fixedBody = session.Physics.Bodies.Single(b => b.State.Definition.Id == 3);
        var rows = new List<string>(); var results = new List<MutableRigidStepResult>();
        for (int i = 0; i < ContinuationTicks; i++)
        {
            var result = Advance(session, i); byte[] state = session.Save(); byte[] events = EventBytes([result]);
            Check("v14-" + name + "-canonical-" + i, state.AsSpan().SequenceEqual(MutableRigidSession.Load(state).Save()));
            Check("v14-" + name + "-authority-" + i, session.Tick == result.Ecs.Tick && session.Tick == session.World.Tick
                && session.PendingCount == 0 && session.PhysicsBindings.Length == 7 && session.JointBindings.Length == 2);
            rows.Add(I(session.Tick) + "\t" + Hash(state) + "\t" + Convert.ToBase64String(state) + "\t" + Hash(events) + "\t" + Convert.ToBase64String(events));
            results.Add(result);
        }
        var finalJoint = session.JointBindings.Single(j => j.Handle.Id == 53);
        Check("v14-" + name + "-fixed-joint-full-binding-held", session.JointBindings.Single(j => j.Handle.Id == 7) == fixedJoint);
        Check("v14-" + name + "-final-joint-recipe-and-lifetime", finalJoint.Handle == new MutableJointHandle(53, 9)
            && finalJoint.Definition == Joint(53, JointKind.Hinge) && finalJoint.EntityA == Entity(100) && finalJoint.EntityB == Entity(3)
            && finalJoint.HandleA == Handle(session, 100) && finalJoint.HandleB == Handle(session, 3));
        Check("v14-" + name + "-final-actor-definition-oracle", Definition(session)
            == new RigidPrimitiveDefinition(RigidGeometryKind.Sphere, new(S / 4, 0, 0), 2 * S));
        Check("v14-" + name + "-unrelated-body-full-raw-held", session.Physics.Bodies.Single(b => b.State.Definition.Id == 3) == fixedBody);
        Check("v14-" + name + "-kinematic-final-pose-oracle", session.Physics.Bodies.Single(b => b.State.Definition.Id == 2).State.Position == new PhysicsVector3(10 * S, S, 0));
        Check("v14-" + name + "-terrain-final-definition-and-owner", session.Physics.Planes.Single() == Plane().Plane
            && session.Physics.Meshes.Single().Mesh.AssetHash == Mesh().Mesh.Mesh.AssetHash
            && session.Get(Entity(10112)).Handle == Handle(session, 501) && session.Get(Entity(20112)).Handle == Handle(session, 502));
        return (rows.ToArray(), EventBytes(results));
    }
    private static void ContinuationChecks(string output)
    {
        var source = FixtureSession(true); QueueMixed(source); byte[] snapshot = source.Save(); long start = source.Tick;
        Check("v14-mixed-pending-save-load-owned", source.PendingCount == 4 && source.Physics.PendingKinematicTargets.Length == 1
            && snapshot.AsSpan().SequenceEqual(MutableRigidSession.Load(snapshot).Save()));
        File.WriteAllBytes(Path.Combine(output, "authoring-resume.bin"), snapshot);
        var replay = MutableRigidSession.Load(snapshot); var (rows, events) = Continue128(source, "producer");
        var (replayRows, replayEvents) = Continue128(replay, "same-pid");
        Check("v14-same-pid-128-complete-save-series", rows.SequenceEqual(replayRows));
        Check("v14-same-pid-128-all-raw-events", events.AsSpan().SequenceEqual(replayEvents));
        Check("v14-same-pid-128-final-save", source.Save().AsSpan().SequenceEqual(replay.Save()) && source.Tick == start + ContinuationTicks);
        File.WriteAllText(Path.Combine(output, "authoring-resume-expected.tsv"), string.Join('\n', rows) + "\n", Utf8);
        File.WriteAllBytes(Path.Combine(output, "authoring-resume-events-expected.bin"), events);
        File.WriteAllBytes(Path.Combine(output, "authoring-resume-final.bin"), source.Save());
        WritePid(Path.Combine(output, "authoring-resume-producer.json"), start, source.Tick, snapshot, source.Save());
    }
    private static byte[] EventBytes(IEnumerable<MutableRigidStepResult> results)
    {
        var frames = results.ToArray(); using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write("AUTHEV14"u8); writer.Write(1u); writer.Write(frames.Length);
        void Vector(PhysicsVector3 value) { writer.Write(value.XRaw); writer.Write(value.YRaw); writer.Write(value.ZRaw); }
        void Trigger(TriggerEvent value) { writer.Write(value.Tick); writer.Write(value.Pair.ColliderA); writer.Write(value.Pair.ColliderB); writer.Write((uint)value.Kind); }
        void Owner(EntityId id, EcsEntityHandle handle) { writer.Write(Encoding.ASCII.GetBytes(id.ToString())); writer.Write(handle.Index); writer.Write(handle.Generation); }
        foreach (var result in frames)
        {
            var dynamics = result.Dynamics; writer.Write(result.Ecs.Tick); writer.Write(dynamics.WarmContactCount); writer.Write(dynamics.ContinuousImpactCount);
            writer.Write(dynamics.DiscardedJointWarmStartCount); writer.Write(dynamics.DiscardedContactWarmStartCount); writer.Write(dynamics.Events.Length);
            foreach (var value in dynamics.Events)
            {
                writer.Write(value.Substep); var contact = value.Contact;
                writer.Write(contact.BodyA); writer.Write(contact.BodyB); writer.Write(contact.FeatureId); Vector(contact.Point); Vector(contact.Normal);
                writer.Write(contact.PenetrationRaw); writer.Write(contact.ChildA); writer.Write(contact.ChildB);
                writer.Write(value.NormalImpulseRaw); Vector(value.TangentImpulse); writer.Write(value.Continuous); writer.Write(value.ProximityBand);
            }
            writer.Write(dynamics.TriggerEvents.Length); foreach (var value in dynamics.TriggerEvents) Trigger(value);
            writer.Write(result.TopologyEvents.Length);
            foreach (var value in result.TopologyEvents) { Trigger(value.Physics); Owner(value.EntityA, value.HandleA); Owner(value.EntityB, value.HandleB); }
        }
        writer.Flush(); return stream.ToArray();
    }
    private static void WritePid(string path, long start, long end, byte[] snapshot, byte[] final, int? producerPid = null)
    {
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("status", "fixture-executed"); writer.WriteNumber("pid", Environment.ProcessId);
            writer.WriteString("runtime", RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT");
            if (producerPid is { } pid) writer.WriteNumber("producerPid", pid);
            writer.WriteNumber("startTick", start); writer.WriteNumber("endTick", end); writer.WriteNumber("ticks", ContinuationTicks);
            writer.WriteString("inputSha256", Hash(snapshot)); writer.WriteString("finalSha256", Hash(final)); writer.WriteEndObject();
        }
        File.WriteAllBytes(path, stream.ToArray());
    }
}
