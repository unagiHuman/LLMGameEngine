using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Engine.Physics.JointControllerSession.Probe;

internal static partial class Program
{
    private const long S = Fix64.Scale, Skin = S / 4096, ActorY = 3 * S / 8 + Skin;
    private const uint ActorId = 100, GroundId = 300, TriggerId = 400;
    private const string SystemName = "mutable-controller-score";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    // Existing mutable-controller fixture UUID/schema/seed convention; no old golden changes.
    private static readonly ComponentId ScoreId = ComponentId.Parse("7a100000-0000-4000-8000-000000000001");
    private static readonly FieldId ScoreField = FieldId.Parse("7a110000-0000-4000-8000-000000000001");
    private static readonly EcsComponentSchema ScoreSchema = new(ScoreId, "controller-score", 1,
        [new(ScoreField, "score", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, long.MaxValue)]);
    private static readonly List<(string Name, bool Passed)> Checks = [];
    private static readonly List<(string Name, string Detail)> Failures = [];
    private static readonly List<(string Name, string Code, string Detail)> Rejections = [];
    private static readonly List<string> CoverageGaps = [];
    private static string Output = "";
    private static string I(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Hash(ReadOnlySpan<byte> value) => Convert.ToHexStringLower(SHA256.HashData(value));
    private static EntityId Entity(uint value) => EntityId.Parse("7a000000-0000-4000-8000-" + value.ToString("x12", CultureInfo.InvariantCulture));
    private static EcsComponent Score(long value) => new(ScoreId, [new(ScoreField, EcsValue.FromInt64(value))]);
    private static ContactBody Shape(uint id, RigidGeometry geometry, PhysicsVector3 position, bool isStatic = false, long mass = S)
        => RigidShapeMassProperties.CreateBody(id, mass, geometry, position, isStatic: isStatic);
    private static ContactBody Actor => Shape(ActorId, RigidGeometry.Capsule(S / 8, S / 4), new(0, ActorY, 0), true);
    private static ContactBody Sphere(uint id = 1, long x = 17 * S / 64, long y = ActorY, long mass = S)
        => Shape(id, RigidGeometry.Sphere(S / 8), new(x, y, 0), mass: mass);
    private static EcsSystemDefinition ScoreDefinition => new(SystemName,
        reads: [ScoreId, EcsPhysicsSession.PoseComponentId, EcsPhysicsSession.BindingComponentId], writes: [ScoreId], usesRandom: true);
    private static MutableJointControllerSession Fixture(bool body = true, bool trigger = false, bool system = false,
        bool grounded = false, long bodyX = 17 * S / 64, long mass = S, EcsSystemDefinition[]? systems = null)
    {
        var bodies = new List<ContactBody> { Actor };
        if (body) bodies.Add(Sphere(x: bodyX, y: grounded ? S / 8 - 32 : ActorY, mass: mass));
        if (grounded)
        {
            bodies.Add(Shape(2, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(6 * S, S / 8 - 32, 0)));
            bodies.Add(Shape(3, RigidGeometry.Capsule(S / 8, S / 4), new(-6 * S, 3 * S / 8 - 32, 0)));
        }
        if (trigger) bodies.Add(Shape(TriggerId, RigidGeometry.Box(new(grounded ? S / 8 : S / 2, S / 2, S / 2)), new(grounded ? S / 2 : 17 * S / 64, ActorY, 0), true));
        var physics = new RigidDynamicsWorld(bodies, [new(GroundId, PhysicsVector3.UnitY, 0)],
            new(grounded ? new(0, -8 * S, 0) : default, 0, grounded ? S / 2 : 0, true),
            continuousBodies: bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id),
            sleep: grounded ? new(QuietTicks: 16) : null,
            collision: trigger ? new([new(TriggerId, 1, uint.MaxValue, true)]) : null,
            kinematicBodies: [ActorId], contactManifoldCcd: true);
        Check("fixture-initial-existing-residual-budget", physics.Contacts.All(c => c.PenetrationRaw <= RigidContactWorld.MaximumResidualRaw));
        Equal("fixture-initial-numeric-canonical", physics.Save(), RigidDynamicsWorld.Load(physics.Save()).Save());
        var bindings = physics.Bodies.Select(b => b.State.Definition.Id).Concat(physics.Planes.Select(p => p.Id)).Select(id => new PhysicsEntityBinding(Entity(id), id));
        return new(physics, bindings, Entity(ActorId), new(ActorId, Skin), [ScoreSchema], seed: 41,
            systems: systems ?? (system ? [ScoreDefinition] : []));
    }
    private static EcsEntityHandle Handle(MutableJointControllerSession session, uint id) => session.Get(Entity(id)).Handle;
    private static PhysicsVector3 Position(MutableJointControllerSession session) => session.Physics.Bodies.Single(b => b.State.Definition.Id == ActorId).State.Position;
    private static RigidPrimitiveDefinition Definition(MutableRigidSession session, uint id)
    { var b = session.Physics.Bodies.Single(b => b.State.Definition.Id == id); return new(b.Geometry!.ShapeKind, b.Geometry.Dimensions, b.State.Definition.MassRaw); }
    private static void Input(MutableJointControllerSession session, PhysicsVector3 translation = default)
        => session.SetInput(session.ControllerHandle, new(translation));
    private static void Check(string name, bool value)
    { Checks.Add((name, value)); if (!value) throw new InvalidOperationException("Check failed: " + name); }
    private static void Equal(string name, byte[] a, byte[] b) => Check(name, a.AsSpan().SequenceEqual(b));
    private static void RunCase(string name, Action action)
    { try { action(); } catch (Exception error) { Failures.Add((name, error.ToString())); Console.Error.WriteLine(name + ": " + error); } }
    private static void Reject(string name, Action action, params string[] codes)
    {
        string code = "none", detail = "";
        try { action(); } catch (EcsException e) { code = e.Code; detail = e.Message; } catch (RigidBodyException e) { code = e.Code; detail = e.Message; }
        Rejections.Add((name, code, detail)); Check(name + "-specific-refusal", codes.Contains(code, StringComparer.Ordinal));
    }
    private static void RejectHeld(string name, MutableJointControllerSession session, Action action, params string[] codes)
    {
        byte[] before = session.Save(); var state = session.State; var input = session.PendingInput; var ground = session.Ground;
        ulong rng = session.World.RngCursor; long tick = session.Tick; int pending = session.PendingCount;
        try { Reject(name, action, codes); }
        finally
        {
            var after = session.Save(); File.WriteAllBytes(Path.Combine(Output, name + ".before.bin"), before); File.WriteAllBytes(Path.Combine(Output, name + ".after.bin"), after);
            Equal(name + "-full-save-held", before, after);
            Check(name + "-state-owner-input-fifo-rng-clock-held", session.State == state && session.PendingInput == input && session.Ground == ground
                && session.World.RngCursor == rng && session.Tick == tick && session.PendingCount == pending);
        }
    }
    private static void Budget(string name, MutableJointControllerSession session)
    {
        Check(name + "-same-single-clock-and-full-ground-owner", session.World.Tick == session.Tick && session.Physics.Tick == session.Tick
            && session.Ground.Entity == Entity(GroundId) && session.Ground.Handle == Handle(session, GroundId)
            && session.Ground.ColliderId == GroundId && session.Ground.Kind == PhysicsEntityColliderKind.Plane);
        Check(name + "-existing-residual-angular-budgets", session.Physics.Contacts.All(c => c.PenetrationRaw <= RigidContactWorld.MaximumResidualRaw)
            && session.Physics.Bodies.Where(b => !b.IsStatic).All(b => RigidContactSolver.AngularVelocity(b).LengthRaw() <= 16 * S));
        Equal(name + "-complete-canonical", session.Save(), MutableJointControllerSession.Load(session.Save()).Save());
    }
    private static void NumericAndOwner()
    {
        var session = Fixture(); var numeric = session.Controller; var ground = session.Ground;
        Input(session, new(S / 32, 0, 0)); numeric.SetInput(new(new(S / 32, 0, 0))); var pending = session.Save();
        File.WriteAllBytes(Path.Combine(Output, "owner.pending.bin"), pending);
        var loaded = MutableJointControllerSession.Load(pending);
        Check("DS01-pending-owner-input-ground-exact", loaded.PendingInput == session.PendingInput && loaded.ControllerHandle == session.ControllerHandle && loaded.Ground == ground);
        var expected = numeric.Step(); var result = session.Step();
        Equal("DS01-numeric-full-physics", numeric.World.Save(), session.Physics.Save());
        Check("DS01-numeric-all-contact-trigger-query", expected.State == result.Controller.State && SameNumeric(expected, result.Controller));
        Check("DS01-real-impulse-and-independent-speed", result.Controller.Dynamics.Events.Any(e => e.NormalImpulseRaw > 0)
            && Int128.Abs((Int128)session.Physics.Bodies.Single(b => b.State.Definition.Id == 1).State.Velocity.XRaw - 2 * S) <= 4096);
        Check("DS01-impulse-complete-current-owner", result.ImpulseEvents.Length == result.Controller.Dynamics.Events.Length
            && result.ImpulseEvents.All(e => session.Get(e.HandleA).Id == e.BodyA && session.Get(e.HandleB).Id == e.BodyB
                && session.GetColliderId(e.BodyA) == e.Event.Contact.BodyA && session.GetColliderId(e.BodyB) == e.Event.Contact.BodyB));
        Check("DS01-single-tick-mirror", session.Tick == 1 && result.Ecs.Tick == 1 && Position(session).XRaw == S / 32
            && session.GetComponent(Entity(ActorId), EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.PositionXField).Raw == S / 32);
        using var raw = new RawTrace(Output, "owner"); raw.Record(session, result); Budget("DS01", session);
    }
    private static void Lifecycle()
    {
        var session = Fixture(body: false, trigger: true); var ground = session.Ground;
        session.QueueCreateBody(new(Entity(1), "reused-body", [Score(0)]), new(Sphere(), true, new(1, 1, uint.MaxValue)));
        using var raw = new RawTrace(Output, "lifetime"); var created = session.Step(); raw.Record(session, created); var old = Handle(session, 1);
        Check("DS02-create-single-tick-fullhandle", session.Tick == 1 && session.GetColliderId(Entity(1)) == 1 && created.TopologyChanged);
        session.QueueDestroy(old); session.QueueCreateBody(new(Entity(1), "reused-body", [Score(0)]), new(Sphere(), true, new(1, 1, uint.MaxValue)));
        Input(session, new(S / 32, 0, 0)); var result = session.Step(); raw.Record(session, result); var current = Handle(session, 1);
        Check("DS02-same-uuid-collider-new-generation", current.Index == old.Index && current.Generation != old.Generation
            && session.GetColliderId(Entity(1)) == 1 && session.Ground == ground);
        Check("DS03-structural-exit-old-owner", result.TopologyEvents.Any(e => e.Physics.Pair == new TriggerPair(1, TriggerId)
            && e.Physics.Kind == TriggerEventKind.Exit && e.Physics.Tick == 1 && e.EntityA == Entity(1) && e.HandleA == old));
        Check("DS03-structural-enter-new-owner", result.TopologyEvents.Any(e => e.Physics.Pair == new TriggerPair(1, TriggerId)
            && e.Physics.Kind == TriggerEventKind.Enter && e.Physics.Tick == 1 && e.EntityA == Entity(1) && e.HandleA == current));
        Check("DS03-terminal-trigger-current-owner", result.TriggerEvents.Any(e => e.Physics.Pair == new TriggerPair(1, TriggerId)
            && e.Physics.Kind == TriggerEventKind.Stay && e.Physics.Tick == 2 && e.HandleA == current && e.EntityA == Entity(1)));
        Check("DS02-new-lifetime-impulse-owner", result.ImpulseEvents.Any(e => e.Event.NormalImpulseRaw > 0
            && (e.Event.Contact.BodyA == 1 ? e.HandleA : e.HandleB) == current));
        byte[] arraysHeld = session.Save(); result.TopologyEvents[0] = default;
        Equal("DS14-structural-result-array-isolated", arraysHeld, session.Save());
        RejectHeld("DS02-old-handle-destroy", session, () => session.QueueDestroy(old), "ECS_HANDLE_STALE");
        RejectHeld("DS02-old-handle-set", session, () => session.QueueSet(old, Score(1)), "ECS_HANDLE_STALE");
        Budget("DS02-DS03", session);
        // A removed lifetime may legally return with a different authored shape/mass/filter.
        var original = session.Fork(); session.QueueDestroy(current);
        session.QueueCreateBody(new(Entity(1), "new-definition"), new(Shape(1, RigidGeometry.Sphere(S / 4), new(4 * S, ActorY, 0), mass: 2 * S), true, new(1, 2, 2)));
        var changed = session.Step(); raw.Record(session, changed); var replacement = Handle(session, 1); byte[] checkpoint = session.Save();
        original.Restore(checkpoint); Equal("DS11-new-lifetime-definition-filter-restore-legal", checkpoint, original.Save());
        Check("DS11-new-definition-is-distinct-lifetime", replacement != current && Definition(original.Session, 1).MassRaw == 2 * S);
    }
    private static void FifoAndRandom()
    {
        var session = Fixture(body: false, system: true); var actor = session.ControllerHandle; var ground = session.Ground;
        session.QueueCreateBody(new(Entity(1), "fifo-body"), new(Sphere(), true)); session.QueueCreate(new(Entity(900), "game-only", [Score(2)]));
        session.QueueAdd(actor, Score(0)); session.QueueSet(actor, Score(10)); Input(session, new(S / 128, 0, 0));
        var oracle = new EcsWorld([ScoreSchema], seed: 41); uint first = oracle.NextRandomUInt32(), second = oracle.NextRandomUInt32();
        Check("DS04-public-rng-independent-stream", session.NextRandomUInt32() == first && session.World.RngCursor == 1);
        byte[] pending = session.Save(); File.WriteAllBytes(Path.Combine(Output, "fifo.pending.bin"), pending);
        var copy = MutableJointControllerSession.Load(pending);
        Check("DS04-fifo-input-rng-complete-load", copy.PendingCount == 4 && copy.PendingInput == session.PendingInput && copy.World.RngCursor == 1);
        bool fifoSeen = false, mirrorSeen = false;
        var result = session.Step([ScoreSystem(observe: ctx =>
        {
            fifoSeen = ctx.Get(Entity(1), EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw == 1
                && ctx.Get(Entity(900), ScoreId).Get(ScoreField).Raw == 2;
            mirrorSeen = ctx.Tick == 1 && ctx.Get(Entity(ActorId), EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.PositionXField).Raw == S / 128;
        })]);
        var other = copy.Step([ScoreSystem()]);
        Check("DS04-fifo-before-system-and-single-step-mirror", fifoSeen && mirrorSeen && session.Tick == 1 && session.PendingCount == 0 && session.PendingInput is null);
        Check("DS04-add-set-fifo-and-rng-exact", session.GetComponent(Entity(ActorId), ScoreId).Get(ScoreField).Raw == 11 + second % 3
            && session.World.RngCursor == 2 && Handle(session, 1).Index == 2 && Handle(session, 900).Index == 3 && session.Ground == ground);
        Equal("DS04-replay-all-save", session.Save(), copy.Save()); Equal("DS04-replay-all-events", EventBytes(result), EventBytes(other));
        using var raw = new RawTrace(Output, "fifo"); raw.Record(session, result);
        session.QueueCreate(new(Entity(901), "clear-command")); Input(session, new(-S / 128, 0, 0)); session.ClearCommands();
        Check("DS05-clear-only-fifo", session.PendingCount == 0 && session.PendingInput!.Value.Translation.XRaw == -S / 128);
        session.QueueCreate(new(Entity(902), "clear-input")); session.ClearInput(actor);
        Check("DS05-clear-only-input", session.PendingCount == 1 && session.PendingInput is null);
        Equal("DS05-independent-pending-canonical", session.Save(), MutableJointControllerSession.Load(session.Save()).Save());
        var plain = Fixture(body: false); ground = plain.Ground;
        plain.QueueCreate(new(Entity(900), "nonphysics")); var nonphysical = plain.Step();
        Check("DS04-nonphysics-does-not-change-topology-support", !nonphysical.TopologyChanged && plain.Ground == ground
            && plain.Physics.Bodies.Single().State.Position == Actor.State.Position && plain.Entities.Length == 3);
        Budget("DS04-nonphysics", plain);
    }
    private static EcsSystemInvocation ScoreSystem(bool fail = false, Action<EcsSystemContext>? observe = null, Action? reenter = null)
        => new(SystemName, context =>
        {
            observe?.Invoke(context); long score = context.Get(Entity(ActorId), ScoreId).Get(ScoreField).Raw;
            uint value = context.NextRandomUInt32(); context.Set(Entity(ActorId), Score(score + 1 + value % 3));
            reenter?.Invoke(); if (fail) throw new EcsException("PROBE_LATE_SYSTEM_FAILURE");
        });
    private static void SystemsAndRollback()
    {
        Reject("DS12-pose-writes-registration", () => _ = Fixture(body: false, systems: [new("pose-writer", writes: [EcsPhysicsSession.PoseComponentId])]), "MUTABLE_PROTECTED_COMPONENT");
        var readOnly = Fixture(body: false, systems: [new("pose-readonly", reads: [EcsPhysicsSession.PoseComponentId])]); Input(readOnly, new(S / 128, 0, 0));
        bool apiReached = false;
        RejectHeld("DS12-pose-readonly-set", readOnly, () => readOnly.Step([new("pose-readonly", context =>
        { var pose = context.Get(Entity(ActorId), EcsPhysicsSession.PoseComponentId); apiReached = pose.Get(EcsPhysicsSession.PositionXField).Raw == S / 128; context.Set(Entity(ActorId), pose); })]), "ECS_SYSTEM_WRITE");
        Check("DS12-readonly-api-after-mirror", apiReached);
        var session = Fixture(body: false, system: true); session.QueueAdd(session.ControllerHandle, Score(0)); session.Step([ScoreSystem()]);
        session.QueueCreateBody(new(Entity(5), "late-body"), new(Sphere(5, 4 * S), true)); session.QueueCreate(new(Entity(901), "late-game", [Score(2)]));
        session.QueueSet(session.ControllerHandle, Score(10)); Input(session, new(S / 64, 0, 0));
        var expected = session.Fork(); long tick = session.Tick; ulong cursor = session.World.RngCursor; bool lateReached = false;
        RejectHeld("DS12-legal-field-rng-then-throw", session, () => session.Step([ScoreSystem(fail: true, observe: context =>
        { lateReached = context.Tick == tick + 1 && context.Get(Entity(5), EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw == 5
            && context.Get(Entity(901), ScoreId).Get(ScoreField).Raw == 2 && context.Get(Entity(ActorId), EcsPhysicsSession.PoseComponentId).Get(EcsPhysicsSession.PositionXField).Raw == S / 64; })]), "PROBE_LATE_SYSTEM_FAILURE");
        Check("DS12-late-fifo-numeric-mirror-reached", lateReached && session.World.RngCursor == cursor);
        foreach (var action in new Action[] { () => _ = session.Save(), () => _ = session.Fork(), () => session.QueueCreate(new(Entity(950), "reentrant")) })
            RejectHeld("DS13-reentrant-" + Checks.Count.ToString(CultureInfo.InvariantCulture), session, () => session.Step([ScoreSystem(reenter: action)]), "MUTJNT_REENTRANT");
        RejectHeld("DS12-undeclared-invocation", session, () => session.Step([new("undeclared", _ => { })]), "ECS_SYSTEM_INVOCATIONS");
        var result = session.Step([ScoreSystem()]); var other = expected.Step([ScoreSystem()]);
        Equal("DS12-retry-untouched-run-all-save", session.Save(), expected.Save()); Equal("DS12-retry-untouched-run-all-events", EventBytes(result), EventBytes(other));
        Check("DS12-retry-clock-rng-once", session.Tick == tick + 1 && session.World.RngCursor == cursor + 1 && session.PendingInput is null && session.PendingCount == 0);
        using var raw = new RawTrace(Output, "rollback-retry"); raw.Record(session, result); Budget("DS12", session);
    }
    private static void QueueRefusals()
    {
        var session = Fixture(); Input(session, new(S / 128, 0, 0)); session.QueueCreate(new(Entity(900), "existing-pending"));
        RejectHeld("DS07-pinned-destroy", session, () => session.QueueDestroy(session.ControllerHandle), "MUTJNT_PINNED_CONTROLLER");
        RejectHeld("DS07-pinned-uuid", session, () => session.QueueCreateBody(new(Entity(ActorId), "same-actor-uuid"), new(Sphere(5, 4 * S), true)), "MUTJNT_PINNED_CONTROLLER");
        RejectHeld("DS07-pinned-collider", session, () => session.QueueCreateBody(new(Entity(5), "same-actor-collider"), new(Sphere(ActorId, 4 * S), true)), "MUTJNT_PINNED_CONTROLLER");
        RejectHeld("DS07-dynamic-without-ccd", session, () => session.QueueCreateBody(new(Entity(5), "no-ccd"), new(Sphere(5, 4 * S))), "MUTJNT_DYNAMIC_CCD_REQUIRED");
        var kin = new RigidDynamicsWorld([Shape(5, RigidGeometry.Sphere(S / 8), new(4 * S, ActorY, 0), true)], kinematicBodies: [5]).Bodies.Single();
        RejectHeld("DS07-second-kinematic", session, () => session.QueueCreateBody(new(Entity(5), "second-kin"), new(kin)), "MUTJNT_KINEMATIC_PROFILE");
        var compound = Shape(5, RigidGeometry.Compound([new(1, RigidGeometry.Sphere(S / 8), default, PhysicsQuaternion.Identity, S)]), new(4 * S, ActorY, 0));
        RejectHeld("DS07-compound", session, () => session.QueueCreateBody(new(Entity(5), "compound"), new(compound, true)), "MUTJNT_PRIMITIVE_PROFILE");
        var zero = Sphere(5, 4 * S); zero = zero with { State = zero.State with { Definition = zero.State.Definition with { Id = 0 } } };
        RejectHeld("DS07-zero-collider", session, () => session.QueueCreateBody(new(Entity(5), "zero"), new(zero, true)), "CONTACT_ID");
        RejectHeld("DS07-foreign-input-owner", session, () => session.SetInput(Handle(session, GroundId), new(default)), "MUTJNT_INPUT_OWNER");
        RejectHeld("DS10-jump-input", session, () => session.SetInput(session.ControllerHandle, new(default, true)), "JNTCTL_JUMP_UNSUPPORTED");
        RejectHeld("DS10-y-input", session, () => session.SetInput(session.ControllerHandle, new(new(0, 1, 0))), "JNTCTL_INPUT");
        RejectHeld("DS10-extreme-input", session, () => session.SetInput(session.ControllerHandle, new(new(long.MinValue, 0, 0))), "JNTCTL_INPUT");
        session.ClearCommands(); session.QueueCreateBody(new(Entity(5), "id-conflict"), new(Sphere(1, 4 * S), true));
        RejectHeld("DS06-body-collider-conflict-application", session, () => session.Step(), "TOPOLOGY_ID_CONFLICT"); session.ClearCommands();
        session.QueueCreate(new(Entity(1), "duplicate-entity")); RejectHeld("DS06-entity-conflict-application", session, () => session.Step(), "ECS_ENTITY_DUPLICATE"); session.ClearCommands();
        for (uint i = 0; i < 64; i++) session.QueueCreate(new(Entity(1000 + i), "fifo-" + I(i)));
        RejectHeld("DS06-fifo65", session, () => session.QueueCreate(new(Entity(1100), "overflow")), "MUTABLE_PENDING_COUNT");
        session.ClearInput(session.ControllerHandle); var result = session.Step();
        Check("DS06-fifo64-applies-once", session.Tick == 1 && session.PendingCount == 0 && session.Entities.Length == 67);
        using var raw = new RawTrace(Output, "fifo64"); raw.Record(session, result);
        var wall = Fixture(body: false); wall.QueueCreateBody(new(Entity(5), "static-wall"), new(Shape(5, RigidGeometry.Box(new(S / 8, S / 2, S / 2)), new(S / 8 + S / 64 + S / 8, ActorY, 0), true)));
        Input(wall, new(S / 32, 0, 0)); var stopped = wall.Step();
        Check("DS06-static-primitive-authoring-enters-path-proof", stopped.TopologyChanged && stopped.Controller.StaticHits.Any(h => h.TargetId == 5)
            && Position(wall).XRaw > 0 && Position(wall).XRaw < S / 32 && Position(wall).XRaw + S / 8 <= S / 8 + S / 64 - Skin / 2);
        using var wallRaw = new RawTrace(Output, "static-wall"); wallRaw.Record(wall, stopped); Budget("DS06-wall", wall);
        var wallHeld = wall.Save(); stopped.Controller.StaticHits[0] = default;
        Equal("DS14-query-result-array-isolated", wallHeld, wall.Save());
    }
    private static void GetterAndResultOwnership()
    {
        var session = Fixture(trigger: true); Input(session, new(S / 32, 0, 0)); var result = session.Step(); byte[] held = session.Save();
        var world = session.World; world.Create(new(Entity(900), "escaped-world")); world.NextRandomUInt32();
        var physics = session.Physics; _ = physics.Step(); var nested = session.Session; nested.QueueCreate(new(Entity(901), "escaped-session"));
        var controller = session.Controller; controller.SetInput(new(new(-S / 128, 0, 0))); _ = controller.Step();
        var entities = session.Entities; entities[0].Components[0] = Score(99); var bindings = session.PhysicsBindings; bindings[0] = default;
        var save = session.Save(); save[0] ^= 1; Equal("DS14-getter-save-array-mutations-held", held, session.Save());
        var fork = session.Fork(); fork.QueueCreate(new(Entity(902), "fork-only")); fork.Step(); Equal("DS14-fork-to-owner-isolated", held, session.Save());
        var forkHeld = fork.Save(); var untouched = session.Fork();
        Check("DS14-result-actual-owned-arrays-present", result.ImpulseEvents.Length > 0 && result.TriggerEvents.Length > 0 && result.Ecs.Entities.Length > 0);
        result.ImpulseEvents[0] = default; result.TriggerEvents[0] = default; result.Ecs.Entities[0].Components[0] = Score(98);
        result.Controller.Dynamics.Events[0] = default; result.Controller.Dynamics.TriggerEvents[0] = default;
        Equal("DS14-result-array-mutations-held", held, session.Save());
        var a = session.Step(); var b = untouched.Step(); Equal("DS14-next-tick-after-array-mutation", session.Save(), untouched.Save()); Equal("DS14-next-events-after-array-mutation", EventBytes(a), EventBytes(b));
        Equal("DS14-owner-to-fork-isolated", forkHeld, fork.Save()); using var raw = new RawTrace(Output, "ownership"); raw.Record(session, a);
    }
    // Fixed before execution: ID ordering assigns 50 -> 1 and 60 -> 2.
    // The owner oracle is authored from IDs/UUIDs/full handles, not JointBindings.
    private static JointDefinition Ball(uint id = 50, uint a = 10, uint b = 11)
        => new(id, JointKind.BallSocket, a, b, new(S / 8, 0, 0), new(-S / 8, 0, 0),
            default, default, default, default);
    private static JointDefinition Hinge(uint id = 60, uint a = 20, uint b = 21)
        => new(id, JointKind.Hinge, a, b, new(S / 8, 0, 0), new(-S / 8, 0, 0),
            PhysicsVector3.UnitY, PhysicsVector3.UnitY, PhysicsVector3.UnitX, PhysicsVector3.UnitX);
    private static JointDefinition DrivenHinge => Hinge(50, 10, 11) with
    {
        LocalAnchorA = new(0, S / 2, 0), LocalAnchorB = new(0, -S / 2, 0),
        MotorEnabled = true, MotorSpeedRaw = S / 8, MaximumMotorTorqueRaw = S / 64
    };
    private static MutableJointControllerSession JointFixture(bool joints = true, bool system = false,
        bool continuation = false, EcsSystemDefinition[]? systems = null)
    {
        var baseline = Fixture(system: system, grounded: continuation, trigger: continuation).Physics;
        ContactBody[] extra = continuation
            ? [Sphere(10, 12 * S, S), Shape(11, RigidGeometry.Sphere(S / 8), new(12 * S, 2 * S, 0), true),
               Sphere(12, -12 * S, S / 8 - 32), Sphere(13, -12 * S + S / 4, S / 8 - 32),
               Sphere(14, -16 * S, S / 8 - 32), Sphere(15, -16 * S + S / 4, S / 8 - 32)]
            : [Sphere(10, 4 * S), Sphere(11, 4 * S + S / 4), Sphere(20, 8 * S), Sphere(21, 8 * S + S / 4)];
        var bodies = baseline.Bodies.Concat(extra).ToArray();
        JointDefinition[] definitions = !joints ? [] : continuation ? [DrivenHinge, Ball(60, 12, 13)] : [Hinge(), Ball()];
        var physics = new RigidDynamicsWorld(bodies, baseline.Planes, baseline.Settings, definitions,
            bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id), baseline.SleepConfiguration,
            baseline.Meshes, baseline.CollisionConfiguration, [ActorId], contactManifoldCcd: true);
        Equal("S01-joint-fixture-numeric-full-canonical", physics.Save(), RigidDynamicsWorld.Load(physics.Save()).Save());
        var bindings = bodies.Select(b => b.State.Definition.Id).Concat(physics.Planes.Select(p => p.Id))
            .Select(id => new PhysicsEntityBinding(Entity(id), id));
        return new(physics, bindings, Entity(ActorId), new(ActorId, Skin), [ScoreSchema], seed: 41,
            systems: systems ?? (system ? [ScoreDefinition] : []));
    }
    private static void JointOwners(string name, MutableJointControllerSession session,
        params (JointDefinition Definition, ulong Generation)[] expected)
    {
        var actual = session.JointBindings;
        Check(name + "-exact-joint-table-order-count", actual.Length == expected.Length
            && actual.Select(j => j.Handle.Id).SequenceEqual(expected.OrderBy(j => j.Definition.Id).Select(j => j.Definition.Id)));
        foreach (var entry in expected)
        {
            var definition = entry.Definition; var binding = actual.Single(j => j.Handle.Id == definition.Id);
            var handleA = Handle(session, definition.BodyA); var handleB = Handle(session, definition.BodyB);
            Check(name + "-joint-" + definition.Id + "-definition-lifetime-both-endpoints",
                binding == new MutableJointBinding(new(definition.Id, entry.Generation), definition,
                    Entity(definition.BodyA), handleA, Entity(definition.BodyB), handleB)
                && session.GetJointHandle(definition.Id) == new MutableJointHandle(definition.Id, entry.Generation)
                && session.Physics.Joints.Single(j => j.Id == definition.Id) == definition
                && session.Get(handleA).Id == Entity(definition.BodyA) && session.Get(handleB).Id == Entity(definition.BodyB)
                && session.GetColliderId(Entity(definition.BodyA)) == definition.BodyA
                && session.GetColliderId(Entity(definition.BodyB)) == definition.BodyB);
        }
    }
    private static void JointOwnerAndLifecycle()
    {
        var session = JointFixture(); JointOwners("S01-initial", session, (Ball(), 1), (Hinge(), 2));
        byte[] held = session.Save(); var bindings = session.JointBindings; bindings[0] = default;
        var nested = session.Session; nested.QueueDestroyJoint(new(50, 1));
        var physics = session.Physics; var numericBindings = physics.Joints; numericBindings[0] = default;
        var controller = session.Controller; controller.SetInput(new(default)); controller.Step();
        Equal("S01-joint-and-controller-getter-alias-isolated", held, session.Save());
        session.QueueCreateBody(new(Entity(30), "joint-endpoint30"), new(Sphere(30, -4 * S), true));
        session.QueueCreateBody(new(Entity(31), "joint-endpoint31"), new(Sphere(31, -4 * S + S / 4), true));
        using var trace = new RawTrace(Output, "joint-owner");
        var createdBodies = session.Step(); trace.Record(session, createdBodies);
        Check("S02-body-before-joint-current-endpoints", session.Tick == 1 && createdBodies.TopologyChanged);
        var newJoint = Ball(70, 30, 31); session.QueueCreateJoint(newJoint, Handle(session, 30), Handle(session, 31));
        Check("S02-queue-does-not-consume-lifetime", session.JointBindings.Length == 2 && session.PendingCount == 1);
        var made = session.Step(); trace.Record(session, made);
        JointOwners("S02-created", session, (Ball(), 1), (Hinge(), 2), (newJoint, 3));
        Check("S02-created-once-and-cold-passive-joint", made.TopologyChanged && session.Tick == 2
            && session.Physics.JointStates.Single(j => j.JointId == 70) == new JointState(70, default, default, 0, 0));
        var old = new MutableJointHandle(70, 3);
        session.QueueDestroyJoint(old); session.QueueCreateJoint(newJoint, Handle(session, 30), Handle(session, 31));
        var remade = session.Step(); trace.Record(session, remade);
        JointOwners("S03-joint-id-new-generation", session, (Ball(), 1), (Hinge(), 2), (newJoint, 4));
        Check("S03-delete-create-same-id-one-step", remade.TopologyChanged && session.Tick == 3);
        RejectHeld("S03-old-joint-handle", session, () => session.QueueDestroyJoint(old), "MUTABLE_JOINT_STALE_HANDLE");
        session.QueueDestroyJoint(new(70, 4)); var removed = session.Step(); trace.Record(session, removed);
        RejectHeld("S02-destroyed-joint-unknown", session, () => _ = session.GetJointHandle(70), "MUTABLE_JOINT_UNKNOWN");
        JointOwners("S02-destroy-retains-others", session, (Ball(), 1), (Hinge(), 2));
        // Existing topology API's preservation/cold rules are separately checked
        // with a genuinely nonzero retained warm state, before any numeric Step.
        var warm = JointFixture(system: true, continuation: true); warm.QueueAdd(warm.ControllerHandle, Score(0));
        for (int i = 0; i < 24; i++) { QueueResumeInput(warm); warm.Step([ScoreSystem()]); }
        var before = warm.Physics; var retained = before.JointStates.Single(j => j.JointId == 50);
        Check("S02-retained-hinge-has-real-nonzero-warm", retained.LinearImpulse != default);
        var topology = before.WithJointChanges([Ball(70, 14, 15)], []).World;
        Check("S02-added-joint-cold-retained-warm-and-body-raw", topology.JointStates.Single(j => j.JointId == 70) == new JointState(70, default, default, 0, 0)
            && topology.JointStates.Single(j => j.JointId == 50) == retained && topology.Bodies.SequenceEqual(before.Bodies));
        var unrelated = before.ContactCache.Where(c => c.BodyA == 1 || c.BodyB == 1).ToArray();
        Check("S02-unrelated-contact-warm-retained", unrelated.Any(c => c.NormalImpulseRaw > 0)
            && topology.ContactCache.Where(c => c.BodyA == 1 || c.BodyB == 1).SequenceEqual(unrelated));
        Equal("S02-topology-warm-full-canonical", topology.Save(), RigidDynamicsWorld.Load(topology.Save()).Save());
        Budget("S01-S02", session);
    }
    private static void JointFifoAndRollback()
    {
        var reverse = JointFixture(); reverse.QueueDestroy(Handle(reverse, 10)); reverse.QueueDestroyJoint(new(50, 1));
        Input(reverse, new(S / 128, 0, 0));
        RejectHeld("S03-body-before-connected-joint", reverse, () => reverse.Step(), "TOPOLOGY_JOINT_DEPENDENCY");
        reverse.ClearCommands(); reverse.QueueDestroyJoint(new(50, 1)); reverse.QueueDestroy(Handle(reverse, 10));
        var legal = reverse.Step();
        Check("S03-joint-before-body-legal-single-step", legal.TopologyChanged && reverse.Tick == 1
            && !reverse.TryGetHandle(Entity(10), out _) && reverse.JointBindings.Length == 1 && reverse.GetJointHandle(60) == new MutableJointHandle(60, 2));
        var late = JointFixture(joints: false); var original = Handle(late, 10);
        late.QueueCreateJoint(Hinge(), Handle(late, 20), Handle(late, 21));
        late.QueueDestroy(original); late.QueueCreateBody(new(Entity(10), "late-recreated-endpoint"), new(Sphere(10, 4 * S), true));
        late.QueueCreateJoint(Ball(), original, Handle(late, 11));
        Input(late, new(S / 128, 0, 0)); _ = late.NextRandomUInt32();
        byte[] before = late.Save(); var untouched = MutableJointControllerSession.Load(before);
        RejectHeld("S03-late-stale-after-first-joint-allocation", late, () => late.Step(), "ECS_HANDLE_STALE");
        Equal("S08-failed-accepted-full-fork", before, late.Fork().Save());
        late.ClearCommands(); untouched.ClearCommands();
        late.QueueCreateJoint(Ball(), original, Handle(late, 11));
        untouched.QueueCreateJoint(Ball(), original, Handle(untouched, 11));
        var a = late.Step(); var b = untouched.Step();
        JointOwners("S03-first-generation-not-consumed-on-failure", late, (Ball(), 1));
        Equal("S08-late-failure-retry-full-state", late.Save(), untouched.Save());
        Equal("S08-late-failure-retry-full-events", EventBytes(a), EventBytes(b));
        var mixed = JointFixture(system: true); var actor = mixed.ControllerHandle; var expectedBodyIndex = mixed.Entities.Length;
        mixed.QueueDestroyJoint(new(50, 1)); mixed.QueueCreateJoint(Ball(), Handle(mixed, 10), Handle(mixed, 11));
        mixed.QueueCreateBody(new(Entity(30), "mixed-body"), new(Sphere(30, -4 * S), true));
        mixed.QueueCreate(new(Entity(900), "mixed-game", [Score(2)])); mixed.QueueAdd(actor, Score(0)); mixed.QueueSet(actor, Score(10));
        Input(mixed, new(S / 128, 0, 0));
        var oracle = new EcsWorld([ScoreSchema], seed: 41); uint first = oracle.NextRandomUInt32(), second = oracle.NextRandomUInt32();
        Check("S04-independent-public-rng", mixed.NextRandomUInt32() == first);
        byte[] pending = mixed.Save(); File.WriteAllBytes(Path.Combine(Output, "joint-mixed.pending.bin"), pending);
        var copy = MutableJointControllerSession.Load(pending);
        Check("S04-joint-body-game-field-input-rng-complete-pending", copy.PendingCount == 6 && copy.PendingInput == mixed.PendingInput
            && copy.World.RngCursor == 1 && copy.JointBindings.SequenceEqual(mixed.JointBindings));
        bool reached = false;
        var result = mixed.Step([ScoreSystem(observe: context => reached = context.Tick == 1
            && context.Get(Entity(30), EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw == 30
            && context.Get(Entity(900), ScoreId).Get(ScoreField).Raw == 2)]);
        var other = copy.Step([ScoreSystem()]);
        JointOwners("S04-mixed-owner-lifetimes", mixed, (Ball(), 3), (Hinge(), 2));
        Check("S04-independent-fifo-rng-handle-and-mirror", reached && mixed.Tick == 1 && Handle(mixed, 30) == new EcsEntityHandle(expectedBodyIndex, 1)
            && Handle(mixed, 900) == new EcsEntityHandle(expectedBodyIndex + 1, 1)
            && mixed.GetComponent(Entity(ActorId), ScoreId).Get(ScoreField).Raw == 11 + second % 3 && mixed.World.RngCursor == 2
            && Position(mixed).XRaw == S / 128 && mixed.PendingCount == 0 && mixed.PendingInput is null);
        Equal("S04-mixed-all-save", mixed.Save(), copy.Save()); Equal("S04-mixed-all-events", EventBytes(result), EventBytes(other));
        var future = JointFixture(joints: false); future.QueueCreateBody(new(Entity(30), "future-endpoint"), new(Sphere(30, -4 * S), true));
        RejectHeld("S04-future-body-handle-not-current", future, () => future.QueueCreateJoint(Ball(70, 30, 11),
            new(future.Entities.Length, 1), Handle(future, 11)), "ECS_HANDLE_STALE");
        RejectHeld("S04-joint-handle-body-id-owner-mismatch", future, () => future.QueueCreateJoint(Ball(), Handle(future, 20), Handle(future, 11)), "MUTABLE_JOINT_ENDPOINT");
        using var raw = new RawTrace(Output, "joint-fifo"); raw.Record(mixed, result); Budget("S03-S04", mixed);
    }
    private static void JointSystemsAndFork()
    {
        Reject("S07-joint-pose-writes-registration", () => _ = JointFixture(systems: [new("joint-pose-writer",
            writes: [EcsPhysicsSession.PoseComponentId])]), "MUTABLE_PROTECTED_COMPONENT");
        var readonlyPose = JointFixture(systems: [new("joint-pose-readonly", reads: [EcsPhysicsSession.PoseComponentId])]);
        readonlyPose.QueueDestroyJoint(new(50, 1)); readonlyPose.QueueCreateJoint(Ball(), Handle(readonlyPose, 10), Handle(readonlyPose, 11));
        Input(readonlyPose, new(S / 128, 0, 0)); bool poseReached = false;
        RejectHeld("S07-joint-pose-readonly-set-after-mirror", readonlyPose, () => readonlyPose.Step([new("joint-pose-readonly", context =>
        {
            var pose = context.Get(Entity(ActorId), EcsPhysicsSession.PoseComponentId);
            poseReached = context.Tick == 1 && pose.Get(EcsPhysicsSession.PositionXField).Raw == S / 128;
            context.Set(Entity(ActorId), pose);
        })]), "ECS_SYSTEM_WRITE");
        Check("S07-joint-readonly-fifo-numeric-mirror-reached", poseReached && readonlyPose.GetJointHandle(50) == new MutableJointHandle(50, 1));
        readonlyPose.Step([new("joint-pose-readonly", context => _ = context.Get(Entity(ActorId), EcsPhysicsSession.PoseComponentId))]);
        JointOwners("S07-readonly-failure-retry-generation-once", readonlyPose, (Ball(), 3), (Hinge(), 2));
        var session = JointFixture(system: true, continuation: true); session.QueueAdd(session.ControllerHandle, Score(0));
        for (int i = 0; i < 24; i++) { QueueResumeInput(session); session.Step([ScoreSystem()]); }
        Check("S07-real-joint-warm-and-sleep-before-late-failure", session.Physics.JointStates.Single(j => j.JointId == 50).LinearImpulse != default
            && session.Physics.SleepStates.Single(s => s.BodyId == 12).IsSleeping
            && session.Physics.JointStates.Single(j => j.JointId == 60) == new JointState(60, default, default, 0, 0));
        session.QueueDestroyJoint(new(50, 1)); session.QueueCreateJoint(DrivenHinge, Handle(session, 10), Handle(session, 11));
        session.QueueCreateBody(new(Entity(30), "late-joint-body"), new(Sphere(30, 20 * S, S / 8 - 32), true));
        session.QueueCreate(new(Entity(900), "late-joint-game", [Score(2)])); session.QueueSet(session.ControllerHandle, Score(10));
        Input(session, new(S / 128, 0, 0)); var expected = session.Fork(); long tick = session.Tick; ulong cursor = session.World.RngCursor;
        bool reached = false;
        RejectHeld("S07-joint-fifo-numeric-field-rng-late-throw", session, () => session.Step([ScoreSystem(fail: true,
            observe: context => reached = context.Tick == tick + 1
                && context.Get(Entity(30), EcsPhysicsSession.BindingComponentId).Get(EcsPhysicsSession.ColliderIdField).Raw == 30
                && context.Get(Entity(900), ScoreId).Get(ScoreField).Raw == 2)]), "PROBE_LATE_SYSTEM_FAILURE");
        Check("S07-full-pending-lifetimes-sleep-warm-rng-held", reached && session.GetJointHandle(50) == new MutableJointHandle(50, 1)
            && session.PendingCount == 5 && session.World.RngCursor == cursor && session.Physics.SleepStates.Single(s => s.BodyId == 12).IsSleeping);
        var result = session.Step([ScoreSystem()]); var other = expected.Step([ScoreSystem()]);
        using var raw = new RawTrace(Output, "joint-system"); raw.Record(session, result);
        Equal("S08-joint-late-retry-all-state", session.Save(), expected.Save()); Equal("S08-joint-late-retry-all-events", EventBytes(result), EventBytes(other));
        Check("S08-joint-generation-clock-rng-consumed-once", session.GetJointHandle(50) == new MutableJointHandle(50, 3)
            && session.Tick == tick + 1 && session.World.RngCursor == cursor + 1 && session.PendingCount == 0 && session.PendingInput is null);
        byte[] held = session.Save(); var fork = session.Fork(); fork.QueueDestroyJoint(new(50, 3)); fork.Step([ScoreSystem()]);
        Equal("S08-joint-fork-branch-owner-held", held, session.Save()); byte[] forkHeld = fork.Save();
        var next = session.Step([ScoreSystem()]); raw.Record(session, next);
        Equal("S08-joint-owner-branch-fork-held", forkHeld, fork.Save()); Budget("S07-S08", session);
    }
    private static bool SameNumeric(JointCapsuleControllerStepResult a, JointCapsuleControllerStepResult b)
        => a.State == b.State && a.StaticHits.AsSpan().SequenceEqual(b.StaticHits)
            && a.Dynamics.WarmContactCount == b.Dynamics.WarmContactCount && a.Dynamics.ContinuousImpactCount == b.Dynamics.ContinuousImpactCount
            && a.Dynamics.DiscardedContactWarmStartCount == b.Dynamics.DiscardedContactWarmStartCount && a.Dynamics.DiscardedJointWarmStartCount == b.Dynamics.DiscardedJointWarmStartCount
            && a.Dynamics.Events.AsSpan().SequenceEqual(b.Dynamics.Events) && a.Dynamics.TriggerEvents.AsSpan().SequenceEqual(b.Dynamics.TriggerEvents);
    public static int Main(string[] args)
    {
        string? output = null, resume = null, selected = null;
        try
        {
            for (int i = 0; i < args.Length; i++) switch (args[i])
            {
                case "--output" when i + 1 < args.Length: output = Path.GetFullPath(args[++i]); break;
                case "--resume" when i + 1 < args.Length: resume = Path.GetFullPath(args[++i]); break;
                case "--case" when i + 1 < args.Length: selected = args[++i]; break;
                default: throw new ArgumentException("Unknown/incomplete argument: " + args[i]);
            }
            if (output is null || Path.Exists(output) || resume is not null && selected is not null) throw new ArgumentException("Use --output <new> [--case <name> | --resume <pending.bin>].");
        }
        catch (ArgumentException error) { Console.Error.WriteLine(error.Message); return 2; }
        Output = output!; Directory.CreateDirectory(Output); DateTime start = DateTime.UtcNow; var watch = Stopwatch.StartNew();
        var cases = new (string Name, Action Run)[] { ("owner", NumericAndOwner), ("lifetime", Lifecycle), ("fifo", FifoAndRandom),
            ("system", SystemsAndRollback), ("refusal", QueueRefusals), ("snapshot", SnapshotAndRestore), ("ownership", GetterAndResultOwnership),
            ("joint-owner", JointOwnerAndLifecycle), ("joint-fifo", JointFifoAndRollback),
            ("joint-system", JointSystemsAndFork), ("joint-snapshot", JointSnapshotAndRestore), ("resume", Continuations) };
        if (resume is not null) RunCase("consumer", () => Resume128(resume));
        else if (selected is not null && !cases.Any(c => c.Name == selected)) Failures.Add(("arguments", "Unknown case: " + selected));
        else foreach (var c in cases.Where(c => selected is null || selected == c.Name)) RunCase(c.Name, c.Run);
        watch.Stop(); using var report = File.Create(Path.Combine(Output, "report.json")); using var json = new Utf8JsonWriter(report, new() { Indented = true });
        json.WriteStartObject(); json.WriteNumber("schemaVersion", 1); json.WriteString("status", Failures.Count == 0 ? "passed" : "failed");
        json.WriteString("mode", resume is null ? "producer" : "consumer");
        json.WriteString("runtime", RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT"); json.WriteNumber("processId", Environment.ProcessId);
        json.WriteString("architecture", RuntimeInformation.ProcessArchitecture.ToString());
        json.WriteString("contract", MutableJointControllerSession.ContractId); json.WriteString("startedUtc", start.ToString("O", CultureInfo.InvariantCulture));
        json.WriteString("executionContract", JointCapsuleControllerWorld.ExecutionContractId);
        json.WriteString("resumeInputSha256", resume is null ? null : Hash(File.ReadAllBytes(resume)));
        json.WriteNumber("elapsedMilliseconds", watch.Elapsed.TotalMilliseconds); json.WriteNumber("checkCount", Checks.Count); json.WriteString("selectedCase", selected);
        json.WriteString("scope", "Session CPU fixtures and generated external adversarial inputs; no GPU/SDK/other Target/performance acceptance.");
        json.WriteStartArray("checks"); foreach (var c in Checks) { json.WriteStartObject(); json.WriteString("name", c.Name); json.WriteBoolean("passed", c.Passed); json.WriteEndObject(); } json.WriteEndArray();
        json.WriteStartArray("failures"); foreach (var f in Failures) { json.WriteStartObject(); json.WriteString("case", f.Name); json.WriteString("detail", f.Detail); json.WriteEndObject(); } json.WriteEndArray();
        json.WriteStartArray("rejections"); foreach (var r in Rejections) { json.WriteStartObject(); json.WriteString("name", r.Name); json.WriteString("code", r.Code); json.WriteString("detail", r.Detail); json.WriteEndObject(); } json.WriteEndArray();
        json.WriteBoolean("coverageComplete", CoverageGaps.Count == 0 && Failures.Count == 0 && selected is null && resume is null);
        json.WriteStartArray("coverageGaps"); foreach (var gap in CoverageGaps) json.WriteStringValue(gap); json.WriteEndArray(); json.WriteEndObject(); json.Flush();
        File.WriteAllText(Path.Combine(Output, "checks.tsv"), string.Join('\n', Checks.Select(c => c.Name + "\t" + (c.Passed ? "passed" : "failed"))) + "\n", Utf8);
        return Failures.Count == 0 ? 0 : 1;
    }
}
