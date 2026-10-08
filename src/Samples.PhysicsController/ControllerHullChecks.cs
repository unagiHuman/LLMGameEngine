using System.Globalization;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

// Focused numeric/owner checks. Build and execution belong to the parent runner.
internal static class ControllerHullChecks
{
    private const long S = Fix64.Scale, Skin = S / 4096;
    private static EntityId E(uint id) => EntityId.Parse("7e000000-0000-4000-8000-" + id.ToString("x12", CultureInfo.InvariantCulture));
    private static RigidGeometry Hull(long x = S / 4, long y = S / 4, long z = S / 4)
        => RigidGeometry.ConvexHull(RigidConvexHull.Cook(Enumerable.Range(0, 8).Select(i =>
            new PhysicsVector3((i & 1) == 0 ? -x : x, (i & 2) == 0 ? -y : y, (i & 4) == 0 ? -z : z))));
    private static ContactBody Actor(PhysicsVector3 position, long halfSegment = S / 4)
        => RigidShapeMassProperties.CreateKinematicBody(1, S, RigidGeometry.Capsule(S / 8, halfSegment), position);
    private static ContactBody Body(uint id, RigidGeometry geometry, PhysicsVector3 position = default, bool fixedBody = false,
        PhysicsVector3 velocity = default, PhysicsVector3 momentum = default)
        => RigidShapeMassProperties.CreateBody(id, S, geometry, position, velocity, angularMomentum: momentum, isStatic: fixedBody);
    private static RigidDynamicsWorld World(ContactBody[] bodies, RigidPlane[]? planes = null, JointDefinition[]? joints = null,
        bool materials = false, bool jointTypes = false)
        => new(bodies, planes, joints: joints, continuousBodies: bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id),
            kinematicBodies: bodies.Where(b => b.IsKinematic).Select(b => b.State.Definition.Id), contactManifoldCcd: true,
            materials: materials ? [] : null, jointTypes: jointTypes);
    private static CoupledControllerSession Owner(RigidDynamicsWorld world, CapsuleControllerSettings? settings = null,
        EcsSystemDefinition[]? systems = null)
    {
        var bindings = world.Bodies.Select(b => b.State.Definition.Id).Concat(world.Planes.Select(p => p.Id))
            .Concat(world.Meshes.Select(m => m.Id)).Order().Select(id => new PhysicsEntityBinding(E(id), id));
        return new(world, bindings, [new(E(1), settings ?? new(1))], systems: systems);
    }
    private static ContactBody Read(CoupledControllerSession owner, uint id) => owner.Physics.Bodies.Single(b => b.State.Definition.Id == id);
    private static bool Exact(CoupledControllerSession owner, byte[] bytes) => owner.Save().AsSpan().SequenceEqual(bytes);
    private static bool Header(CoupledControllerSession owner, ReadOnlySpan<byte> magic) => owner.Save().AsSpan(0, 8).SequenceEqual(magic);
    private static bool Refused(Action action, string code)
    {
        try { action(); return false; }
        catch (RigidBodyException e) when (e.Code == code) { return true; }
        catch (EcsException e) when (e.Code == code) { return true; }
    }

    internal static IReadOnlyList<string> Run(string output)
    {
        var checks = new List<string>();
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            checks.Add(name);
        }
        StaticGeometry(Check);
        SupportMotion(Check);
        DynamicResponse(Check);
        DefinitionWitness(Check);
        AngularRefusals(Check);
        Persistence(Check);
        LateEcs(Check, output);
        return checks;
    }

    private static void StaticGeometry(Action<bool, string> check)
    {
        var floor = Body(100, Hull(2 * S, S / 8, 2 * S), fixedBody: true);
        var owner = Owner(World([Actor(new(0, S / 2 + Skin + 16, 0)), floor]));
        var handle = owner.Get(E(1)).Handle;
        owner.SetInput(handle, new(new(S / 64, 0, 0)));
        owner.Step();
        check(owner.Controllers[0].State is { Grounded: true, GroundId: 100 }
            && owner.Controllers[0].State.GroundNormal == PhysicsVector3.UnitY
            && Read(owner, 1).State.Position.XRaw > 0 && owner.Ground(handle)?.ColliderId == 100,
            "controller-static-hull-walkable-face-and-owned-support");

        var wall = Body(101, Hull(S / 8, S, S), new(S / 4 + Skin + S / 128, S / 2, 0), true);
        owner = Owner(World([Actor(new(0, 3 * S / 8 + Skin + 16, 0)), wall], [new(100, PhysicsVector3.UnitY, 0)]));
        owner.SetInput(owner.Get(E(1)).Handle, new(new(S / 32, 0, 0)));
        owner.Step();
        check(Read(owner, 1).State.Position.XRaw >= 0 && Read(owner, 1).State.Position.XRaw < S / 32
            && owner.Controllers[0].State.Grounded && owner.Physics.Overlap(Read(owner, 1), new(1, uint.MaxValue, 1, false)).Length == 0,
            "controller-static-hull-side-clips-without-penetration");

        var child = Hull(S / 4, S / 2, S / 2);
        var compound = RigidGeometry.Compound([
            new(7, child, new(-3 * S / 4, 0, 0), PhysicsQuaternion.Identity, S),
            new(9, child, new(3 * S / 4, 0, 0), PhysicsQuaternion.Identity, S)]);
        owner = Owner(World([Actor(new(0, 3 * S / 8 + Skin + 16, 0)), Body(101, compound, new(0, S / 2, 0), true)],
            [new(100, PhysicsVector3.UnitY, 0)]));
        var gap = owner.Physics.Overlap(Read(owner, 1), new(1, uint.MaxValue, 1, false));
        var inChild = Read(owner, 1) with { State = Read(owner, 1).State with { Position = new(3 * S / 4, S / 2, 0) } };
        var occupied = owner.Physics.Overlap(inChild, new(1, uint.MaxValue, 1, false));
        owner.SetInput(owner.Get(E(1)).Handle, new(new(0, 0, S / 64)));
        owner.Step();
        check(gap.Length == 0 && occupied.Any(h => h.TargetId == 101 && h.ChildId == 9)
            && Read(owner, 1).State.Position.ZRaw == S / 64 && owner.Physics.CompoundHullProfileEnabled,
            "controller-flat-compound-hull-gap-uses-leaves-and-child-id");
    }

    private static void SupportMotion(Action<bool, string> check)
    {
        var geometry = Hull(2 * S, S / 8, 2 * S);
        var platform = RigidShapeMassProperties.CreateKinematicBody(100, S, geometry, default);
        var owner = Owner(World([Actor(new(0, S / 2 + Skin + 16, 0)), platform]));
        owner.SetPlatformMotion(E(100), owner.Get(E(100)).Handle, new(S / 32, 0, 0), 2);
        var pending = owner.Save();
        var resumed = CoupledControllerSession.Load(pending);
        owner.Step(); resumed.Step();
        check(owner.Controllers[0].State.Carry.XRaw == S / 64 && Read(owner, 1).State.Position.XRaw == S / 64
            && Read(owner, 100).State.Position.XRaw == S / 64 && owner.Controllers[0].State.GroundId == 100
            && Exact(resumed, owner.Save()), "controller-kinematic-hull-actual-translation-carry-fullsave-resume");

        owner = Owner(World([Actor(new(0, S / 2 + Skin + 16, 0)), Body(100, geometry, velocity: new(S / 4, 0, 0))]));
        owner.Step();
        check(owner.Controllers[0].State.Carry.XRaw == S / 256 && Read(owner, 1).State.Position.XRaw == S / 256
            && Read(owner, 100).State.Position.XRaw == S / 256 && owner.Controllers[0].State is { Grounded: true, GroundId: 100 },
            "controller-nonrotating-dynamic-hull-support-keeps-real-mass-and-carry");
    }

    private static void DynamicResponse(Action<bool, string> check)
    {
        // A zero-length upright Capsule makes this contact exactly central. This
        // isolates finite-mass/Jacobian response from unsupported rotating support.
        var hull = Body(2, Hull(), new(3 * S / 8 + 2 * Skin, 0, 0));
        var owner = Owner(World([Actor(default, 0), hull]), new(1, GravityRaw: 0));
        owner.SetInput(owner.Get(E(1)).Handle, new(new(S / 64, 0, 0)));
        var result = owner.Step();
        check(Read(owner, 2).State.Velocity.XRaw > 0 && Read(owner, 2).State.Position.XRaw > hull.State.Position.XRaw
            && result.Dynamics.ContinuousImpactCount > 0
            && result.Dynamics.Events.Any(e => e.Contact.BodyA == 1 && e.Contact.BodyB == 2 && e.NormalImpulseRaw > 0),
            "controller-central-capsule-pushes-finite-mass-hull-with-real-ccd-impulse");

        var peer = Body(3, RigidGeometry.Sphere(S / 8), hull.State.Position + new PhysicsVector3(S, 0, 0));
        var joint = new JointDefinition(7, JointKind.BallSocket, 2, 3, new(S / 2, 0, 0), new(-S / 2, 0, 0),
            default, default, default, default);
        owner = Owner(World([Actor(default, 0), hull, peer], joints: [joint]), new(1, GravityRaw: 0));
        owner.SetInput(owner.Get(E(1)).Handle, new(new(S / 64, 0, 0)));
        result = owner.Step();
        var saved = owner.Save();
        var resumed = CoupledControllerSession.Load(saved);
        owner.Step(); resumed.Step();
        check(result.Dynamics.ContinuousImpactCount > 0 && Read(owner, 2).State.Velocity.XRaw > 0 && Read(owner, 3).State.Velocity.XRaw > 0
            && owner.Physics.JointDiagnostics[0].AnchorErrorRaw <= S / 1024 && Exact(resumed, owner.Save()),
            "controller-hull-push-reaches-connected-joint-body-and-warm-resume");
    }

    private static void DefinitionWitness(Action<bool, string> check)
    {
        var first = Hull(2 * S, S / 8, 2 * S);
        var second = Hull(3 * S / 2, S / 8, 2 * S);
        var a = Owner(World([Actor(new(0, S / 2 + Skin + 16, 0)), Body(100, first, fixedBody: true)]));
        var b = Owner(World([Actor(new(0, S / 2 + Skin + 16, 0)), Body(100, second, fixedBody: true)]));
        check(first.Dimensions == second.Dimensions && a.Ground(a.Get(E(1)).Handle) is { } wa
            && b.Ground(b.Get(E(1)).Handle) is { } wb && wa.DefinitionSha256 != wb.DefinitionSha256,
            "controller-support-witness-distinguishes-hull-vertices-with-same-dimensions");
    }

    private static void AngularRefusals(Action<bool, string> check)
    {
        var geometry = Hull(2 * S, S / 8, 2 * S);
        var platform = RigidShapeMassProperties.CreateKinematicBody(100, S, geometry, default);
        var owner = Owner(World([Actor(new(0, S / 2 + Skin + 16, 0)), platform]));
        owner.SetInput(owner.Get(E(1)).Handle, new(new(S / 128, 0, 0)));
        var saved = owner.Save(); var physics = owner.Physics; var numeric = physics.Save();
        check(Refused(() => owner.SetPlatformMotion(E(100), owner.Get(E(100)).Handle, default, 4, new(0, S / 4, 0)),
                "CPLCTL_HULL_ANGULAR_PLATFORM_UNSUPPORTED")
            && Refused(() => CoupledCapsuleControllers.ValidateAngularRates(physics, [new(1)], [new(100, new(0, S / 4, 0))]),
                "COUPLED_HULL_ANGULAR_RATE_UNSUPPORTED")
            && Exact(owner, saved) && physics.Save().AsSpan().SequenceEqual(numeric),
            "controller-hull-platform-angular-and-rate-refusal-retains-all-owner-bytes");

        var momentum = geometry.UnitInertia.Transform(new(0, S / 64, 0));
        owner = Owner(World([Actor(new(0, S / 2 + Skin + 16, 0)), Body(100, geometry, momentum: momentum)]));
        owner.SetInput(owner.Get(E(1)).Handle, new(new(S / 128, 0, 0)));
        saved = owner.Save();
        check(owner.Controllers[0].State.GroundId == 100
            && Refused(() => owner.Step(), "COUPLED_HULL_ROTATING_SUPPORT_UNSUPPORTED") && Exact(owner, saved),
            "controller-rotating-dynamic-hull-support-explicit-refusal-retains-all-owner-bytes");
    }

    private static void Persistence(Action<bool, string> check)
    {
        bool exact = true;
        foreach (var flags in new[] { (Materials: false, JointTypes: false), (Materials: true, JointTypes: false), (Materials: true, JointTypes: true) })
        {
            var owner = Owner(World([Actor(new(0, 3 * S / 8 + Skin + 16, 0))], [new(100, PhysicsVector3.UnitY, 0)],
                materials: flags.Materials, jointTypes: flags.JointTypes));
            var initial = owner.Save();
            exact &= !owner.ConvexHullEnabled && owner.ConvexHullExecutionContractId.Length == 0
                && Header(owner, flags.JointTypes ? "CPLSES28"u8 : flags.Materials ? "CPLSES27"u8 : "CPLSES26"u8);
            owner.QueueCreateBody(new(E(2), "Hull pending", []), new(Body(2, Hull(), new(2 * S, 2 * S, 0), true)));
            var pending = owner.Save();
            var loaded = CoupledControllerSession.Load(pending);
            exact &= owner.ConvexHullEnabled && Header(owner, "CPLSES30"u8) && Exact(loaded, pending)
                && loaded.MaterialsEnabled == flags.Materials && loaded.JointTypesEnabled == flags.JointTypes;
            owner.ClearCommands();
            exact &= owner.ConvexHullEnabled && owner.PendingCount == 0 && Header(owner, "CPLSES30"u8);
            owner.Restore(initial);
            exact &= !owner.ConvexHullEnabled && Exact(owner, initial);
            owner.Restore(pending);
            exact &= owner.ConvexHullEnabled && Exact(owner, pending);
            owner.Step();
            owner.QueueDestroy(owner.Get(E(2)).Handle); owner.Step();
            exact &= owner.ConvexHullEnabled && !owner.Physics.ConvexHullProfileEnabled && Header(owner, "CPLSES30"u8)
                && Exact(CoupledControllerSession.Load(owner.Save()), owner.Save());
        }
        check(exact, "controller26-27-28-pending-hull30-sticky-clear-delete-explicit-restore-and-flags-exact");
    }

    private static void LateEcs(Action<bool, string> check, string output)
    {
        var owner = Owner(World([Actor(new(0, 3 * S / 8 + Skin + 16, 0))], [new(100, PhysicsVector3.UnitY, 0)]),
            systems: [new("late", usesRandom: true)]);
        owner.QueueCreateBody(new(E(2), "Hull late", []), new(Body(2, Hull(), new(2 * S, 2 * S, 0), true)));
        owner.SetInput(owner.Get(E(1)).Handle, new(new(S / 128, 0, 0)));
        var pending = owner.Save();
        Directory.CreateDirectory(output);
        File.WriteAllBytes(Path.Combine(output, "controller-hull-pending.cpl"), pending);
        var numeric = owner.Physics.Save(); var ecs = owner.World.Save();
        var refused = Refused(() => owner.Step(systems: [new("late", context =>
            { _ = context.NextRandomUInt32(); throw new EcsException("TEST_HULL_LATE"); })]), "TEST_HULL_LATE");
        bool retained = Exact(owner, pending) && owner.Physics.Save().AsSpan().SequenceEqual(numeric)
            && owner.World.Save().AsSpan().SequenceEqual(ecs) && owner.PendingCount == 1 && owner.PendingInputCount == 1;
        var resumed = CoupledControllerSession.Load(pending);
        EcsSystemInvocation[] invocation = [new("late", context => _ = context.NextRandomUInt32())];
        owner.Step(systems: invocation); resumed.Step(systems: invocation);
        check(refused && retained && Exact(resumed, owner.Save()) && owner.ConvexHullEnabled && owner.Physics.ConvexHullProfileEnabled,
            "controller-pending-hull-input-late-ecs-rng-failure-retains-all-state-and-retry-exact");
    }
}
