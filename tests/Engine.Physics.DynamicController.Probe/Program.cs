using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.DynamicController.Probe;

internal sealed record ProbeCheck(string Name, bool Passed);
internal sealed record ProbeFailure(string Case, string Detail);
internal sealed record Rejection(string Case, string Code, string Detail);
internal sealed record ProbeReport(string Status, string Mode, string? SelectedCase, int ProcessId,
    string Runtime, string Architecture, string StartedUtc, double ElapsedMilliseconds, long AllocatedBytes,
    string ClockScope, string Contract, string? ResumeInputSha256, ProbeCheck[] Checks,
    ProbeFailure[] Failures, Rejection[] Rejections);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ProbeReport))]
internal partial class ProbeJson : JsonSerializerContext;

internal static class Program
{
    private const long S = Fix64.Scale, Skin = S / 4096, ActorY = 3 * S / 8 + Skin;
    // The existing KinematicSuite normal-impact oracle, not a new residual budget.
    private const long NormalOracleRaw = 4096;
    private const uint ActorId = 1, GroundId = 100, WallId = 101;
    private static readonly List<ProbeCheck> checks = [];
    private static readonly List<ProbeFailure> failures = [];
    private static readonly List<Rejection> rejections = [];
    private static string output = "";
    private static string I(long raw) => raw.ToString(CultureInfo.InvariantCulture);
    private static string V(PhysicsVector3 v) => I(v.XRaw) + "," + I(v.YRaw) + "," + I(v.ZRaw);
    private static string Q(PhysicsQuaternion q) => I(q.XRaw) + "," + I(q.YRaw) + "," + I(q.ZRaw) + "," + I(q.WRaw);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static bool Near(long actual, long expected) => Int128.Abs((Int128)actual - expected) <= NormalOracleRaw;
    private static void Check(string name, bool passed)
    {
        checks.Add(new(name, passed));
        if (!passed) throw new InvalidOperationException("Check failed: " + name);
    }
    private static void Equal(string name, byte[] expected, byte[] actual) => Check(name, expected.AsSpan().SequenceEqual(actual));
    private static void RunCase(string name, Action action)
    {
        try { action(); }
        catch (Exception error) { failures.Add(new(name, error.ToString())); Console.Error.WriteLine(name + ": " + error); }
    }
    private static ContactBody Shape(uint id, RigidGeometry geometry, PhysicsVector3 position,
        bool isStatic = false, long mass = S, PhysicsVector3 velocity = default)
        => RigidShapeMassProperties.CreateBody(id, mass, geometry, position, velocity, isStatic: isStatic);
    private static ContactBody Actor(long z = 0)
        => Shape(ActorId, RigidGeometry.Capsule(S / 8, S / 4), new(0, ActorY, z), isStatic: true);
    private static ContactBody Sphere(uint id = 2, long x = 17 * S / 64, long y = ActorY,
        long mass = S, PhysicsVector3 velocity = default)
        => Shape(id, RigidGeometry.Sphere(S / 8), new(x, y, 0), mass: mass, velocity: velocity);
    private static RigidDynamicsWorld World(ContactBody[] bodies, DynamicsSettings? settings = null,
        SleepSettings? sleep = null, RigidCollisionConfiguration? collision = null,
        RigidPlane[]? planes = null, uint[]? continuous = null, bool manifold = true)
        => new(bodies, planes ?? [new(GroundId, PhysicsVector3.UnitY, 0)], settings ?? new(default, 0, 0, true),
            continuousBodies: continuous ?? bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id).ToArray(),
            sleep: sleep, collision: collision, kinematicBodies: [ActorId], contactManifoldCcd: manifold);
    private static DynamicCapsuleControllerWorld Controller(string name, RigidDynamicsWorld world)
    {
        Check(name + "-initial-existing-residual-budget", world.Contacts.All(c => c.PenetrationRaw <= RigidContactWorld.MaximumResidualRaw));
        Check(name + "-initial-required-ccd-profile", world.ContactManifoldCcdProfile
            && world.ContinuousBodies.AsSpan().SequenceEqual(world.Bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id).Order().ToArray()));
        byte[] numeric = world.Save();
        Equal(name + "-initial-numeric-canonical", numeric, RigidDynamicsWorld.Load(numeric).Save());
        var controller = new DynamicCapsuleControllerWorld(world, new(ActorId, Skin));
        File.WriteAllBytes(Path.Combine(output, name + ".initial.bin"), controller.Save());
        return controller;
    }
    private static ContactBody Body(DynamicCapsuleControllerWorld controller, uint id)
        => controller.World.Bodies.Single(b => b.State.Definition.Id == id);
    private static bool Pair(DynamicsImpulseEvent e, uint a, uint b)
        => e.Contact.BodyA == Math.Min(a, b) && e.Contact.BodyB == Math.Max(a, b);
    private static DynamicCapsuleControllerStepResult Advance(DynamicCapsuleControllerWorld controller, PhysicsVector3 input)
    {
        controller.SetInput(new(input)); return controller.Step();
    }
    private static void Budget(string name, DynamicCapsuleControllerWorld controller)
    {
        var world = controller.World;
        Check(name + "-existing-residual-and-angular-budgets", world.Contacts.All(c => c.PenetrationRaw <= RigidContactWorld.MaximumResidualRaw)
            && world.Bodies.Where(b => !b.IsStatic).All(b => RigidContactSolver.AngularVelocity(b).LengthRaw() <= 16 * S));
        byte[] bytes = controller.Save(); Equal(name + "-complete-canonical", bytes, DynamicCapsuleControllerWorld.Load(bytes).Save());
    }
    private static string Reject(string name, Action action, params string[] expectedCodes)
    {
        string code = "none", detail = "";
        try { action(); }
        catch (RigidBodyException error) { code = error.Code; detail = error.Message; }
        rejections.Add(new(name, code, detail));
        Check(name + "-specific-refusal", expectedCodes.Contains(code, StringComparer.Ordinal));
        return code;
    }
    private static void RejectHeld(string name, DynamicCapsuleControllerWorld controller, Action action, params string[] codes)
    {
        byte[] before = controller.Save(); var state = controller.State; var input = controller.PendingInput;
        try { Reject(name, action, codes); }
        finally
        {
            byte[] after = controller.Save();
            File.WriteAllBytes(Path.Combine(output, name + ".before.bin"), before);
            File.WriteAllBytes(Path.Combine(output, name + ".after.bin"), after);
            Equal(name + "-complete-save-held", before, after);
            Check(name + "-state-and-pending-held", controller.State == state && controller.PendingInput == input);
        }
    }

    private static void SphereImpact()
    {
        var controller = Controller("sphere", World([Actor(), Sphere()]));
        var result = Advance(controller, new(S / 32, 0, 0));
        using (var raw = new RawTrace(output, "sphere")) raw.Record(controller, result);
        var body = Body(controller, 2); var actor = Body(controller, ActorId);
        long impulse = result.Dynamics.Events.Where(e => Pair(e, ActorId, 2)).Sum(e => e.NormalImpulseRaw);
        // Centered side impact: prescribed speed=(S/32)*64=2S, m=S, e=0.
        Check("sphere-real-positive-continuous-impulse", result.Dynamics.ContinuousImpactCount > 0 && impulse > 0);
        Check("sphere-independent-normal-speed-and-impulse", Near(body.State.Velocity.XRaw, 2 * S) && Near(impulse, 2 * S)
            && Near(body.State.Velocity.YRaw, 0) && Near(body.State.Velocity.ZRaw, 0));
        Check("sphere-centered-impact-no-spin", Near(body.State.AngularMomentum.XRaw, 0)
            && Near(body.State.AngularMomentum.YRaw, 0) && Near(body.State.AngularMomentum.ZRaw, 0));
        Check("sphere-prescribed-actor-endpoint-exact", actor.State.Position == new PhysicsVector3(S / 32, ActorY, 0)
            && actor.State.Velocity == new PhysicsVector3(2 * S, 0, 0) && actor.State.AngularMomentum == default);
        Check("sphere-order-and-radius-separation", body.State.Position.XRaw > actor.State.Position.XRaw
            && body.State.Position.XRaw - actor.State.Position.XRaw >= S / 4 - RigidContactWorld.MaximumResidualRaw);
        Budget("sphere", controller);
    }

    private static void AngularBox()
    {
        var box = Shape(2, RigidGeometry.Box(new(S / 8, S / 8, S / 2)), new(17 * S / 64, ActorY, 0));
        var controller = Controller("angular", World([Actor(S / 8), box]));
        var result = Advance(controller, new(S / 32, 0, 0));
        using (var raw = new RawTrace(output, "angular")) raw.Record(controller, result);
        var contacts = result.Dynamics.Events.Where(e => Pair(e, ActorId, 2) && e.NormalImpulseRaw > 0).ToArray();
        Check("angular-real-positive-contact", contacts.Length > 0 && contacts.Any(e => e.Continuous));
        // The capsule axis is inside the Box face at positive Z relative to its COM.
        // +X response at that point gives (r cross J).Y = r.Z*J.X > 0.
        Check("angular-independent-positive-yaw-witness", contacts.All(e => e.Contact.Normal.XRaw > 0
            && e.Contact.Point.ZRaw > box.State.Position.ZRaw));
        var moved = Body(controller, 2);
        Check("angular-positive-yaw-and-forward-response", moved.State.AngularMomentum.YRaw > 0
            && moved.State.Velocity.XRaw > 0 && moved.State.Orientation != PhysicsQuaternion.Identity);
        Check("angular-actor-keeps-identity-and-no-momentum", Body(controller, ActorId).State.Orientation == PhysicsQuaternion.Identity
            && Body(controller, ActorId).State.AngularMomentum == default);
        Budget("angular", controller);
    }

    private static void Friction()
    {
        var sphere = Sphere(velocity: new(0, 0, -S));
        var free = Controller("friction0", World([Actor(), sphere], new(default, 0, 0, true)));
        var friction = Controller("frictionHalf", World([Actor(), sphere], new(default, 0, S / 2, true)));
        var a = Advance(free, new(S / 32, 0, 0)); var b = Advance(friction, new(S / 32, 0, 0));
        using (var raw = new RawTrace(output, "friction0")) raw.Record(free, a);
        using (var raw = new RawTrace(output, "frictionHalf")) raw.Record(friction, b);
        var contacts = b.Dynamics.Events.Where(e => Pair(e, ActorId, 2)).ToArray();
        Check("friction-zero-has-no-tangent-impulse", a.Dynamics.Events.All(e => e.TangentImpulse == default));
        Check("friction-real-positive-z-response", contacts.Any(e => e.NormalImpulseRaw > 0 && e.TangentImpulse.ZRaw > 0)
            && Body(friction, 2).State.Velocity.ZRaw > Body(free, 2).State.Velocity.ZRaw);
        Check("friction-existing-coulomb-and-orthogonality", contacts.All(e => e.TangentImpulse.LengthRaw()
            <= (Fix64.FromRaw(e.NormalImpulseRaw) * Fix64.FromRaw(S / 2)).Raw + 64
            && Int128.Abs(PhysicsVector3.Dot(e.TangentImpulse, e.Contact.Normal).Raw) <= 64));
        Check("friction-spin-response-is-observed", Body(friction, 2).State.AngularMomentum != default);
        Budget("friction0", free); Budget("frictionHalf", friction);
    }

    private static void SleepWake()
    {
        var controller = Controller("sleep", World([Actor(), Sphere()], sleep: new(QuietTicks: 2)));
        using var raw = new RawTrace(output, "sleep");
        raw.Record(controller, Advance(controller, default)); raw.Record(controller, Advance(controller, default));
        Check("sleep-target-really-asleep", controller.World.SleepStates.Single(s => s.BodyId == 2).IsSleeping);
        var result = Advance(controller, new(S / 32, 0, 0)); raw.Record(controller, result);
        Check("sleep-prescribed-impact-wakes-target", !controller.World.SleepStates.Single(s => s.BodyId == 2).IsSleeping
            && Body(controller, 2).State.Velocity.XRaw > 0 && result.Dynamics.Events.Any(e => Pair(e, ActorId, 2) && e.NormalImpulseRaw > 0));
        Budget("sleep", controller);
    }

    private static void Chain()
    {
        var first = Sphere(); var second = Sphere(3, first.State.Position.XRaw + S / 4 + S / 1024, mass: 2 * S);
        var controller = Controller("chain", World([Actor(), first, second]));
        var result = Advance(controller, new(S / 32, 0, 0));
        using (var raw = new RawTrace(output, "chain")) raw.Record(controller, result);
        Check("chain-actor-and-neighbour-real-impulses", result.Dynamics.Events.Any(e => Pair(e, ActorId, 2) && e.NormalImpulseRaw > 0)
            && result.Dynamics.Events.Any(e => Pair(e, 2, 3) && e.NormalImpulseRaw > 0));
        var a = Body(controller, ActorId); var b = Body(controller, 2); var c = Body(controller, 3);
        Check("chain-both-bodies-move-forward", b.State.Velocity.XRaw > 0 && c.State.Velocity.XRaw > 0);
        Check("chain-order-and-residual-separation", a.State.Position.XRaw < b.State.Position.XRaw && b.State.Position.XRaw < c.State.Position.XRaw
            && b.State.Position.XRaw - a.State.Position.XRaw >= S / 4 - RigidContactWorld.MaximumResidualRaw
            && c.State.Position.XRaw - b.State.Position.XRaw >= S / 4 - RigidContactWorld.MaximumResidualRaw);
        Budget("chain", controller);
    }

    private static void WallStop()
    {
        long wall = S / 8 + S / 64;
        var controller = Controller("wall", World([Actor()], planes: [new(GroundId, PhysicsVector3.UnitY, 0), new(WallId, -PhysicsVector3.UnitX, -wall)]));
        var result = Advance(controller, new(S / 32, 0, 0));
        using (var raw = new RawTrace(output, "wall")) raw.Record(controller, result);
        var position = Body(controller, ActorId).State.Position;
        Check("wall-static-hit-clips-target", result.StaticHits.Any(h => h.TargetId == WallId) && position.XRaw > 0 && position.XRaw < S / 32);
        Check("wall-independent-solid-halfspace-clearance", position.XRaw + S / 8 <= wall - Skin / 2 && position.YRaw == ActorY);
        Budget("wall", controller);
    }

    private static void Jam()
    {
        long wall = 25 * S / 64;
        var controller = Controller("jam", World([Actor(), Sphere()], planes: [new(GroundId, PhysicsVector3.UnitY, 0), new(WallId, -PhysicsVector3.UnitX, -wall)]));
        controller.SetInput(new(new(S / 32, 0, 0)));
        // At the prescribed endpoint the sphere center must be >=18/64 from
        // actor exclusion and <=17/64 from the right wall: the interval is empty.
        Check("jam-independent-empty-center-interval", S / 32 + S / 4 > wall - S / 8);
        File.WriteAllBytes(Path.Combine(output, "jam.before.bin"), controller.Save());
        RejectHeld("jam-incompatible-prescribed-path", controller, () => _ = controller.Step(),
            "DYNAMICS_CCD_IMPACT_LIMIT", "DYNAMICS_CCD_NO_PROGRESS", "MESH_CCD_FULL_NORMAL_RESIDUAL");
        File.WriteAllBytes(Path.Combine(output, "jam.after.bin"), controller.Save());
        controller.ClearInput(); var result = controller.Step();
        using (var raw = new RawTrace(output, "jam-retry")) raw.Record(controller, result);
        Check("jam-corrected-input-can-retry", controller.Tick == 1 && controller.PendingInput is null);
    }

    private static void Filtering()
    {
        foreach (string mode in new[] { "mask", "disabled", "trigger" })
        {
            RigidCollisionConfiguration collision = mode == "mask" ? new RigidCollisionConfiguration([new(2, 2, 2)])
                : mode == "disabled" ? new(disabledPairs: [new(ActorId, 2)]) : new([new(2, 1, uint.MaxValue, true)]);
            var sphere = Sphere(); var controller = Controller("filter-" + mode, World([Actor(), sphere], collision: collision));
            var result = Advance(controller, new(S / 32, 0, 0));
            using (var raw = new RawTrace(output, "filter-" + mode)) raw.Record(controller, result);
            Check("filter-" + mode + "-no-physical-impulse", result.Dynamics.Events.Length == 0 && result.Dynamics.ContinuousImpactCount == 0
                && Body(controller, 2).State.Position == sphere.State.Position && Body(controller, 2).State.Velocity == default);
            Check("filter-" + mode + "-actor-prescribed-target", Body(controller, ActorId).State.Position == new PhysicsVector3(S / 32, ActorY, 0));
            if (mode == "trigger")
            {
                var pair = new TriggerPair(ActorId, 2);
                Check("trigger-actual-enter", result.Dynamics.TriggerEvents.Any(e => e.Pair == pair && e.Kind == TriggerEventKind.Enter));
                using var lifetimeRaw = new RawTrace(output, "trigger-lifetime");
                var stayed = Advance(controller, default);
                lifetimeRaw.Record(controller, stayed);
                var exited = Advance(controller, new(-S / 32, 0, 0));
                lifetimeRaw.Record(controller, exited);
                Check("trigger-actual-stay-and-exit", stayed.Dynamics.TriggerEvents.Any(e => e.Pair == pair && e.Kind == TriggerEventKind.Stay)
                    && exited.Dynamics.TriggerEvents.Any(e => e.Pair == pair && e.Kind == TriggerEventKind.Exit));
            }
            Budget("filter-" + mode, controller);
        }
    }

    private static void OwnershipAndRefusals()
    {
        var controller = Controller("ownership", World([Actor(), Sphere(x: 4 * S)]));
        controller.SetInput(new(new(S / 64, 0, 0))); _ = controller.Step();
        controller.SetInput(new(new(S / 128, 0, 0))); byte[] before = controller.Save();
        var world = controller.World; _ = world.Step(impulses: [new(2, new(S / 4, 0, 0), default)]);
        var escapedSave = controller.Save(); escapedSave[0] ^= 1;
        Equal("ownership-world-getter-and-save-copy-held", before, controller.Save());
        var fork = controller.Fork(); Equal("ownership-fork-initial-complete-bytes", before, fork.Save());
        fork.SetInput(new(new(-S / 128, 0, 0))); _ = fork.Step();
        Equal("ownership-fork-mutations-original-held", before, controller.Save());
        byte[] forkSave = fork.Save(); controller.ClearInput(); _ = controller.Step();
        Equal("ownership-original-mutations-fork-held", forkSave, fork.Save());
        controller.SetInput(new(new(S / 128, 0, 0))); before = controller.Save();
        File.WriteAllBytes(Path.Combine(output, "ownership.pending.bin"), before);
        var resumeWorld = controller.World; byte[] resumeWorldBefore = resumeWorld.Save();
        var resumed = DynamicCapsuleControllerWorld.Resume(resumeWorld, controller.Settings, controller.State, controller.PendingInput);
        Equal("ownership-public-resume-full-canonical", before, resumed.Save());
        resumed.ClearInput(); Equal("ownership-public-resume-mutation-original-held", before, controller.Save());
        Reject("ownership-public-resume-invalid-ground", () => _ = DynamicCapsuleControllerWorld.Resume(resumeWorld,
            controller.Settings, controller.State with { GroundId = 999 }, controller.PendingInput), "DYNCTL_STATE_GROUND");
        Equal("ownership-failed-resume-external-world-held", resumeWorldBefore, resumeWorld.Save());
        RejectHeld("ownership-jump-input", controller, () => controller.SetInput(new(default, true)), "DYNCTL_JUMP_UNSUPPORTED");
        RejectHeld("ownership-vertical-input", controller, () => controller.SetInput(new(new(0, 1, 0))), "DYNCTL_INPUT");
        RejectHeld("ownership-extreme-input", controller, () => controller.SetInput(new(new(long.MinValue, 0, 0))), "DYNCTL_INPUT");
        var foreign = new DynamicCapsuleControllerWorld(World([Actor(), Sphere(x: 4 * S, mass: 2 * S)]), new(ActorId, Skin));
        RejectHeld("ownership-foreign-restore", controller, () => controller.Restore(foreign.Save()), "DYNAMICS_SNAPSHOT_TOPOLOGY");

        var fields = SnapshotFields(before);
        Check("ownership-mutation-cursor-public-value-crosscheck", BinaryPrimitives.ReadUInt32LittleEndian(before.AsSpan(fields.GroundId)) == controller.State.GroundId
            && BinaryPrimitives.ReadInt64LittleEndian(before.AsSpan(fields.GroundNormalY)) == controller.State.GroundNormal.YRaw
            && BinaryPrimitives.ReadInt64LittleEndian(before.AsSpan(fields.DisplacementX)) == controller.State.Displacement.XRaw
            && fields.InputY is not null && BinaryPrimitives.ReadInt64LittleEndian(before.AsSpan(fields.InputY.Value)) == 0);
        void Invalid(string name, Action<byte[]> edit, string code)
        {
            var changed = before.ToArray(); edit(changed);
            SHA256.HashData(changed.AsSpan(0, changed.Length - 32)).CopyTo(changed.AsSpan(changed.Length - 32));
            File.WriteAllBytes(Path.Combine(output, name + ".candidate.bin"), changed);
            RejectHeld(name, controller, () => controller.Restore(changed), code);
            Reject(name + "-direct-load", () => _ = DynamicCapsuleControllerWorld.Load(changed), code);
        }
        Invalid("rehash-ground-owner", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(fields.GroundId), 999), "DYNCTL_STATE_GROUND");
        Invalid("rehash-ground-normal", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(fields.GroundNormalY), 0), "DYNCTL_STATE");
        Invalid("rehash-state-velocity", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(fields.DisplacementX), 1), "DYNCTL_STATE_VELOCITY");
        Invalid("rehash-pending-y", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(fields.InputY!.Value), 1), "DYNCTL_INPUT");
        Invalid("rehash-pending-jump", b => b[fields.Jump!.Value] = 1, "DYNCTL_JUMP_UNSUPPORTED");
        var badHash = before.ToArray(); badHash[^1] ^= 1;
        RejectHeld("ownership-corrupt-snapshot-restore", controller, () => controller.Restore(badHash), "DYNCTL_SNAPSHOT_HASH");
        Reject("ownership-corrupt-snapshot-load", () => _ = DynamicCapsuleControllerWorld.Load(badHash), "DYNCTL_SNAPSHOT_HASH");
        Equal("ownership-all-rejections-full-save-held", before, controller.Save());
        File.WriteAllBytes(Path.Combine(output, "ownership.after-refusals.bin"), controller.Save());

        var floor = Shape(9, RigidGeometry.Box(new(S, S / 8, S)), new(0, -S / 8, 0), isStatic: true);
        Reject("finite-ground", () => _ = new DynamicCapsuleControllerWorld(World([Actor(), floor], planes: []), new(ActorId, Skin)), "DYNCTL_FINITE_GROUND_UNSUPPORTED");
        Reject("missing-ground", () => _ = new DynamicCapsuleControllerWorld(World([Actor()], planes: []), new(ActorId, Skin)), "DYNCTL_STATIC_GROUND_REQUIRED");
        Reject("missing-explicit-dynamic-ccd", () => _ = new DynamicCapsuleControllerWorld(World([Actor(), Sphere()], continuous: []), new(ActorId, Skin)), "DYNCTL_DYNAMIC_CCD_REQUIRED");
        Reject("missing-manifold-ccd", () => _ = new DynamicCapsuleControllerWorld(World([Actor(), Sphere()], manifold: false), new(ActorId, Skin)), "DYNCTL_MANIFOLD_CCD_REQUIRED");
        Reject("initial-dynamic-residual", () => _ = new DynamicCapsuleControllerWorld(World([Actor(), Sphere(x: S / 8)]), new(ActorId, Skin)), "DYNCTL_CONTACT_RESIDUAL");
    }

    private readonly record struct SnapshotOffsets(int GroundId, int GroundNormalY, int DisplacementX, int? InputY, int? Jump);
    private static SnapshotOffsets SnapshotFields(byte[] bytes)
    {
        int offset = 0;
        int Take(int count) { if (count < 0 || offset > bytes.Length - 32 - count) throw new InvalidOperationException("Truncated DYNCTL16 fixture."); int start = offset; offset += count; return start; }
        if (!bytes.AsSpan(Take(8), 8).SequenceEqual("DYNCTL16"u8)) throw new InvalidOperationException("Wrong DYNCTL16 fixture.");
        _ = Take(sizeof(uint)); _ = Take(32); _ = Take(sizeof(uint)); _ = Take(sizeof(long));
        int ground = Take(sizeof(uint)); int normalY = Take(3 * sizeof(long)) + sizeof(long); int displacementX = Take(3 * sizeof(long));
        int? inputY = null, jump = null;
        byte flag = bytes[Take(1)]; if (flag > 1) throw new InvalidOperationException("Invalid input flag.");
        if (flag == 1) { inputY = Take(3 * sizeof(long)) + sizeof(long); jump = Take(1); }
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(Take(sizeof(int)))); _ = Take(count);
        if (offset != bytes.Length - 32) throw new InvalidOperationException("Trailing DYNCTL16 fixture bytes.");
        return new(ground, normalY, displacementX, inputY, jump);
    }

    private static DynamicCapsuleControllerWorld ResumeFixture()
    {
        // These 32-raw initial overlaps use the existing 2,097,152-raw residual
        // limit. They deliberately allow a real floor/warm contact without an MTD.
        var sphere = Sphere(y: S / 8 - 32);
        var box = Shape(3, RigidGeometry.Box(new(S / 8, S / 8, S / 8)), new(4 * S, S / 8 - 32, 0));
        var capsule = Shape(4, RigidGeometry.Capsule(S / 8, S / 4), new(-4 * S, 3 * S / 8 - 32, 0));
        var trigger = Shape(200, RigidGeometry.Box(new(S / 8, S, S)), new(S / 2, ActorY, 0), isStatic: true);
        return Controller("resume", World([Actor(), sphere, box, capsule, trigger], new(new(0, -8 * S, 0), 0, S / 2, true),
            new(QuietTicks: 16), new([new(200, 1, uint.MaxValue, true)])));
    }
    private static void QueueResumeInput(DynamicCapsuleControllerWorld controller)
    {
        if (controller.PendingInput is null) controller.SetInput(new(new(controller.Tick % 64 < 40 ? S / 128 : -S / 128, 0, 0)));
    }
    private static void ResumeProducer()
    {
        var controller = ResumeFixture(); bool impulseSeen = false, warmSeen = false;
        using (var raw = new RawTrace(output, "resume-prelude"))
        {
            for (int i = 0; i < 24; i++)
            {
                QueueResumeInput(controller); var result = controller.Step(); raw.Record(controller, result);
                impulseSeen |= result.Dynamics.Events.Any(e => Pair(e, ActorId, 2) && e.NormalImpulseRaw > 0);
                warmSeen |= controller.World.ContactCache.Any(c => c.NormalImpulseRaw > 0);
            }
        }
        Check("resume-prelude-real-push", impulseSeen);
        Check("resume-prelude-real-warm-state", warmSeen);
        Check("resume-prelude-unrelated-sleeping-body", controller.World.SleepStates.Single(s => s.BodyId == 3).IsSleeping);
        QueueResumeInput(controller); byte[] snapshot = controller.Save(); var replay = DynamicCapsuleControllerWorld.Load(snapshot);
        File.WriteAllBytes(Path.Combine(output, "resume.snapshot.bin"), snapshot);
        Check("resume-snapshot-pending-input-owned", replay.PendingInput == controller.PendingInput && replay.PendingInput is not null);
        Equal("resume-snapshot-full-canonical", snapshot, replay.Save());
        using var expected = new RawTrace(output, "resume.expected"); using var actual = new RawTrace(output, "resume.local-replay");
        bool statesEqual = true, resultsEqual = true, enterSeen = false, exitSeen = false;
        long start = controller.Tick;
        for (int i = 0; i < 128; i++)
        {
            QueueResumeInput(controller); QueueResumeInput(replay);
            var result = controller.Step(); var other = replay.Step(); expected.Record(controller, result); actual.Record(replay, other);
            statesEqual &= controller.Save().AsSpan().SequenceEqual(replay.Save()); resultsEqual &= SameResult(result, other);
            enterSeen |= result.Dynamics.TriggerEvents.Any(e => e.Pair == new TriggerPair(ActorId, 200) && e.Kind == TriggerEventKind.Enter);
            exitSeen |= result.Dynamics.TriggerEvents.Any(e => e.Pair == new TriggerPair(ActorId, 200) && e.Kind == TriggerEventKind.Exit);
        }
        Check("resume-128tick-complete-state", statesEqual && controller.Tick == start + 128);
        Check("resume-128tick-full-contact-trigger-query-results", resultsEqual);
        Check("resume-128tick-actual-trigger-enter-exit", enterSeen && exitSeen);
        File.WriteAllBytes(Path.Combine(output, "resume.expected.final.bin"), controller.Save());
        Budget("resume-final", controller);
    }
    private static bool SameResult(DynamicCapsuleControllerStepResult a, DynamicCapsuleControllerStepResult b)
        => a.State == b.State && a.StaticHits.AsSpan().SequenceEqual(b.StaticHits)
            && a.Dynamics.WarmContactCount == b.Dynamics.WarmContactCount && a.Dynamics.ContinuousImpactCount == b.Dynamics.ContinuousImpactCount
            && a.Dynamics.DiscardedJointWarmStartCount == b.Dynamics.DiscardedJointWarmStartCount
            && a.Dynamics.DiscardedContactWarmStartCount == b.Dynamics.DiscardedContactWarmStartCount
            && a.Dynamics.Events.AsSpan().SequenceEqual(b.Dynamics.Events) && a.Dynamics.TriggerEvents.AsSpan().SequenceEqual(b.Dynamics.TriggerEvents);
    private static void ResumeConsumer(string path)
    {
        byte[] snapshot = File.ReadAllBytes(path); var controller = DynamicCapsuleControllerWorld.Load(snapshot); long start = controller.Tick;
        Equal("consumer-full-snapshot-canonical", snapshot, controller.Save());
        Check("consumer-restores-pending-input", controller.PendingInput is not null);
        using var raw = new RawTrace(output, "resume");
        for (int i = 0; i < 128; i++) { QueueResumeInput(controller); raw.Record(controller, controller.Step()); }
        File.WriteAllBytes(Path.Combine(output, "final.bin"), controller.Save());
        Check("consumer-128tick-suffix-completed", controller.Tick == start + 128);
    }

    // No PID, Runtime, timing, allocation or machine-specific values enter these raw files.
    private sealed class RawTrace : IDisposable
    {
        private readonly StreamWriter states;
        private readonly BinaryWriter events;
        public RawTrace(string directory, string name)
        {
            states = new StreamWriter(Path.Combine(directory, name + ".states.tsv"), false, new UTF8Encoding(false));
            events = new BinaryWriter(File.Create(Path.Combine(directory, name + ".events.bin")), new UTF8Encoding(false));
            events.Write("DYNTRACE1"u8); events.Write(1u);
        }
        public void Record(DynamicCapsuleControllerWorld controller, DynamicCapsuleControllerStepResult result)
        {
            byte[] saved = controller.Save(); var world = controller.World;
            states.Write(I(controller.Tick)); states.Write('\t'); states.Write(Hash(saved)); states.Write('\t'); states.Write(Convert.ToBase64String(saved));
            states.Write('\t'); states.Write(I(controller.State.GroundId) + "," + V(controller.State.GroundNormal) + "," + V(controller.State.Displacement));
            states.Write('\t'); states.Write(string.Join(';', world.Bodies.Select(b => I(b.State.Definition.Id) + "," + V(b.State.Position) + "," + V(b.State.Velocity)
                + "," + Q(b.State.Orientation) + "," + V(b.State.AngularMomentum) + "," + (b.IsStatic ? "1" : "0") + "," + (b.IsKinematic ? "1" : "0"))));
            states.Write('\t'); states.Write(string.Join(';', world.SleepStates.Select(s => I(s.BodyId) + "," + I(s.IslandId) + "," + I(s.QuietTicks) + "," + (s.IsSleeping ? "1" : "0"))));
            states.Write('\n');
            var dynamics = result.Dynamics;
            events.Write(controller.Tick); events.Write(dynamics.WarmContactCount); events.Write(dynamics.ContinuousImpactCount);
            events.Write(dynamics.DiscardedJointWarmStartCount); events.Write(dynamics.DiscardedContactWarmStartCount); events.Write(dynamics.Events.Length);
            foreach (var e in dynamics.Events)
            {
                events.Write(e.Substep); Contact(e.Contact); events.Write(e.NormalImpulseRaw); Vector(e.TangentImpulse); events.Write(e.Continuous); events.Write(e.ProximityBand);
            }
            events.Write(dynamics.TriggerEvents.Length);
            foreach (var e in dynamics.TriggerEvents) { events.Write(e.Tick); events.Write(e.Pair.ColliderA); events.Write(e.Pair.ColliderB); events.Write((uint)e.Kind); }
            events.Write(result.StaticHits.Length);
            foreach (var h in result.StaticHits)
            {
                events.Write(h.TargetId); events.Write(h.ChildId); events.Write(h.TriangleId); events.Write(h.SourceChildId); events.Write(h.FeatureId);
                events.Write(h.FractionRaw); events.Write(h.DistanceRaw); Vector(h.Point); Vector(h.Normal); events.Write(h.StartedInside); events.Write(h.ProximityBand);
            }
            var currentContacts = world.Contacts; events.Write(currentContacts.Length);
            foreach (var contact in currentContacts) Contact(contact);
        }
        private void Contact(RigidContact c)
        {
            events.Write(c.BodyA); events.Write(c.BodyB); events.Write(c.FeatureId); events.Write(c.ChildA); events.Write(c.ChildB);
            Vector(c.Point); Vector(c.Normal); events.Write(c.PenetrationRaw);
        }
        private void Vector(PhysicsVector3 v) { events.Write(v.XRaw); events.Write(v.YRaw); events.Write(v.ZRaw); }
        public void Dispose() { states.Dispose(); events.Dispose(); }
    }

    public static int Main(string[] args)
    {
        string? directory = null, resume = null, selected = null;
        try
        {
            for (int i = 0; i < args.Length; i++) switch (args[i])
            {
                case "--output" when i + 1 < args.Length: directory = args[++i]; break;
                case "--resume" when i + 1 < args.Length: resume = args[++i]; break;
                case "--case" when i + 1 < args.Length: selected = args[++i]; break;
                default: throw new ArgumentException("Unknown or incomplete argument: " + args[i]);
            }
            if (directory is null || Path.Exists(directory) || resume is not null && selected is not null)
                throw new ArgumentException("Use --output <new> [--case <name> | --resume <snapshot>].");
        }
        catch (ArgumentException error) { Console.Error.WriteLine(error.Message); return 2; }
        output = directory!; Directory.CreateDirectory(output);
        DateTime started = DateTime.UtcNow; long allocations = GC.GetTotalAllocatedBytes(true); var watch = Stopwatch.StartNew();
        var cases = new (string Name, Action Run)[] { ("sphere", SphereImpact), ("angular", AngularBox), ("friction", Friction),
            ("sleep", SleepWake), ("chain", Chain), ("wall", WallStop), ("jam", Jam), ("filter", Filtering),
            ("ownership", OwnershipAndRefusals), ("resume", ResumeProducer) };
        if (resume is not null) RunCase("consumer", () => ResumeConsumer(resume));
        else if (selected is not null && !cases.Any(c => c.Name == selected)) failures.Add(new("arguments", "Unknown case: " + selected));
        else foreach (var item in cases.Where(c => selected is null || c.Name == selected)) RunCase(item.Name, item.Run);
        watch.Stop();
        File.WriteAllBytes(Path.Combine(output, "report.json"), JsonSerializer.SerializeToUtf8Bytes(new ProbeReport(
            failures.Count == 0 ? "passed" : "failed", resume is null ? "producer" : "consumer", selected, Environment.ProcessId,
            RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", RuntimeInformation.ProcessArchitecture.ToString(),
            started.ToString("O", CultureInfo.InvariantCulture), watch.Elapsed.TotalMilliseconds, GC.GetTotalAllocatedBytes(true) - allocations,
            "Whole in-process CPU Probe including validation, copies and raw IO; Build and GPU excluded; elapsed is not a TPS/frame latency benchmark.",
            DynamicCapsuleControllerWorld.ContractId, resume is not null && File.Exists(resume) ? Hash(File.ReadAllBytes(resume)) : null,
            checks.ToArray(), failures.ToArray(), rejections.ToArray()), ProbeJson.Default.ProbeReport));
        return failures.Count == 0 ? 0 : 1;
    }
}
