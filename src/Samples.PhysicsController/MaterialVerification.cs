using System.Security.Cryptography;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsController;

internal static class MaterialVerification
{
    private const long S = Fix64.Scale;
    private static readonly List<string> results = [];
    private static EntityId E(uint id) => ControllerScene.Entity(id);
    private static void Check(bool value, string name)
    { if (!value) throw new InvalidOperationException(name); results.Add(name); }
    private static void Do(PhysicsControllerGame game, DevelopmentCommand command)
        => game.Execute(command, (score, delta) => checked(score + delta));
    private static void Step(PhysicsControllerGame game, int count = 1)
    { for (int i = 0; i < count; i++) Do(game, new("step", [])); }
    private static bool Refused(Action action)
    { try { action(); return false; } catch (Exception e) when (e is RigidBodyException or EcsException or DevelopmentException) { return true; } }
    private static ContactBody Sphere(uint id, PhysicsVector3 position, PhysicsVector3 velocity = default)
    { var b = RigidShapeMassProperties.CreateBody(id, S, RigidGeometry.Sphere(S / 8), position); return b with { State = b.State with { Velocity = velocity } }; }
    private static readonly PhysicsMaterial grip = new(S / 2, S / 4);
    public static int Run(string[] args)
    {
        string output = args.SkipWhile(a => a != "--output").Skip(1).FirstOrDefault() ?? throw new ArgumentException("--output required");
        if (Path.Exists(output)) throw new ArgumentException("new output required"); Directory.CreateDirectory(output); string? failure = null;
        try
        {
            if (args.Contains("--resume-materials", StringComparer.Ordinal))
            {
                string input = args.SkipWhile(a => a != "--resume-materials").Skip(1).First();
                var game = PhysicsControllerGame.FromSave(File.ReadAllBytes(input));
                Check(game.ControllerProfile == PhysicsControllerProfile.Material27, "resume-material27-profile");
                Step(game, 8); File.WriteAllBytes(Path.Combine(output, "resumed.game"), game.Save()); Check(game.Replay(), "resume-replay");
            }
            else { Numeric(); Session(); Game(output); }
        }
        catch (Exception e) { failure = e.ToString(); }
        using var report = new MemoryStream();
        using (var writer = new Utf8JsonWriter(report, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed");
            writer.WriteNumber("processId", Environment.ProcessId); writer.WriteNumber("checks", results.Count);
            writer.WriteStartArray("results"); foreach (var name in results) writer.WriteStringValue(name); writer.WriteEndArray();
            if (failure is null) writer.WriteNull("failure"); else writer.WriteString("failure", failure);
            writer.WriteString("scope", "Material27 combine/impulse, ordinary/CCD/Joint/Mesh, selective cache/sleep, owned FIFO, Game save/replay. Windows CoreCLR targeted.");
            writer.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), report.ToArray());
        Console.WriteLine($"Material27: {results.Count} checks; {failure ?? "passed"}"); return failure is null ? 0 : 1;
    }
    private static void Numeric()
    {
        var a = new PhysicsMaterial(S, S / 2, S / 2); var b = new PhysicsMaterial(S / 2, S / 4, S / 4);
        foreach (var mode in Enum.GetValues<PhysicsMaterialCombine>())
        {
            var left = a with { FrictionCombine = mode, RestitutionCombine = mode };
            long friction = mode switch { PhysicsMaterialCombine.Average => 3 * S / 4, PhysicsMaterialCombine.Minimum => S / 2, PhysicsMaterialCombine.Multiply => S / 2, _ => S };
            long restitution = mode switch { PhysicsMaterialCombine.Average => 3 * S / 8, PhysicsMaterialCombine.Minimum => S / 4, PhysicsMaterialCombine.Multiply => S / 8, _ => S / 2 };
            var result = PhysicsMaterial.Combine(left, b);
            Check(result.StaticFrictionRaw == friction && result.RestitutionRaw == restitution && result == PhysicsMaterial.Combine(b, left), "combine-" + mode + "-symmetric-priority");
        }
        var multiply = new PhysicsMaterial(2 * S, S, S / 2, PhysicsMaterialCombine.Multiply, PhysicsMaterialCombine.Multiply);
        Check(PhysicsMaterial.Combine(multiply, multiply) == new PhysicsMaterial(2 * S, S, S / 4, PhysicsMaterialCombine.Multiply, PhysicsMaterialCombine.Multiply)
            && PhysicsMaterial.Combine(new(2, 1), new(1, 0)).StaticFrictionRaw == 2
            && PhysicsMaterial.Combine(new(1, 0), new(0, 0)).StaticFrictionRaw == 0, "saturation-and-nearest-even-ties");
        Check(Refused(() => new PhysicsMaterial(S / 4, S / 2).Validate()) && Refused(() => new PhysicsMaterial(0, 0, S + 1).Validate())
            && Refused(() => new PhysicsMaterial(0, 0, 0, (PhysicsMaterialCombine)4).Validate()), "invalid-coefficients-and-modes-rejected");
        var fixedBody = RigidShapeMassProperties.CreateBody(2, S, RigidGeometry.Sphere(S / 8), default, isStatic: true);
        var contact = new RigidContact(1, 2, 1, default, -PhysicsVector3.UnitY, 0);
        var stick = RigidFrictionSolver.ResolveMaterialImpact(Sphere(1, default, new(3 * S / 8, -S, 0)), fixedBody, contact, grip);
        var slide = RigidFrictionSolver.ResolveMaterialImpact(Sphere(1, default, new(S, -S, 0)), fixedBody, contact, grip);
        var bounce = RigidFrictionSolver.ResolveMaterialImpact(Sphere(1, default, new(0, -S, 0)), fixedBody, contact, new(0, 0, S / 2));
        Check(stick.NormalImpulseRaw == S && stick.TangentImpulse.XRaw == 3 * S / 8 && stick.BodyA.State.Velocity == default, "analytic-static-friction-sticks");
        Check(slide.NormalImpulseRaw == S && slide.TangentImpulse.XRaw == S / 4 && slide.BodyA.State.Velocity.XRaw == 3 * S / 4, "analytic-sliding-uses-dynamic-cone");
        Check(bounce.NormalImpulseRaw == 3 * S / 2 && bounce.BodyA.State.Velocity.YRaw == S / 2, "analytic-restitution-rebounds");

        var ball = Sphere(1, new(0, S / 8, 0), new(2 * S, 0, 0));
        var world = new RigidDynamicsWorld([ball], [new(100, PhysicsVector3.UnitY, 0)], new(new(0, -10 * S, 0)),
            materials: [new(1, grip), new(100, grip)]); var step = world.Step();
        Check(world.Bodies[0].State.Velocity.XRaw < 2 * S && step.Events.Any(e => e.TangentImpulse != default)
            && world.ContactCache.Any(c => c.TangentImpulse != default), "ordinary-plane-contact-authored-friction-cache");
        var resumed = RigidDynamicsWorld.Load(world.Save());
        for (int i = 0; i < 4; i++) { world.Step(); resumed.Step(); }
        Check(world.Save().AsSpan().SequenceEqual(resumed.Save()), "material-cache-over-zero-world-mu-resume-exact");
        var legacy = new RigidDynamicsWorld([ball], [new(100, PhysicsVector3.UnitY, 0)], new(new(0, -10 * S, 0), 0, S / 4));
        var inherited = new RigidDynamicsWorld([ball], [new(100, PhysicsVector3.UnitY, 0)], legacy.Settings, materials: []);
        legacy.Step(); inherited.Step();
        Check(legacy.Bodies.SequenceEqual(inherited.Bodies) && legacy.ContactCache.SequenceEqual(inherited.ContactCache), "unassigned-pair-exact-legacy-math");
        CcdAndJoint(); ProjectedJoint(); Selective();
    }
    private static void CcdAndJoint()
    {
        var ball = Sphere(1, new(-5 * S / 16, S, 0), new(8 * S, 0, 0));
        var wall = RigidShapeMassProperties.CreateBody(2, S, RigidGeometry.Box(new(S / 8, S, S)), new(0, S, 0), isStatic: true);
        var material = new PhysicsMaterial(0, 0, S, RestitutionCombine: PhysicsMaterialCombine.Maximum);
        var world = new RigidDynamicsWorld([ball, wall], continuousBodies: [1], contactManifoldCcd: true, materials: [new(1, material)]);
        var impact = world.Step();
        Check(impact.ContinuousImpactCount > 0 && world.Bodies[0].State.Velocity.XRaw < 0
            && RigidDynamicsWorld.Load(world.Save()).Save().AsSpan().SequenceEqual(world.Save()), "shape-ccd-material-rebound-canonical");
        var mesh = RigidStaticMesh.Cook([new(1, new(0, -2 * S, -2 * S), new(0, 4 * S, -2 * S), new(0, S, 4 * S))], RigidMeshSidedness.TwoSided);
        var meshWorld = new RigidDynamicsWorld([Sphere(1, new(-3 * S / 16, S, 0), new(8 * S, 0, 0))], meshes: [new(100, mesh, default)], continuousBodies: [1], contactManifoldCcd: true, materials: [new(100, material)]);
        var meshImpact = meshWorld.Step();
        Check(meshImpact.ContinuousImpactCount > 0 && meshWorld.Bodies[0].State.Velocity.XRaw < 0, "mesh-ccd-material-rebound");
        var sphereA = Sphere(1, new(0, S / 8, 0)); var sphereB = Sphere(2, new(S / 2, S / 8, 0));
        var joint = new JointDefinition(10, JointKind.BallSocket, 1, 2, new(S / 4, 0, 0), new(-S / 4, 0, 0), default, default, default, default);
        var jointWorld = new RigidDynamicsWorld([sphereA, sphereB], [new(100, PhysicsVector3.UnitY, 0)], new(new(0, -10 * S, 0)), [joint],
            continuousBodies: [1, 2], contactManifoldCcd: true, materials: [new(1, grip), new(2, new(S, S / 2)), new(100, grip)]);
        var jointStep = jointWorld.Step(impulses: [new(1, new(S / 4, 0, 0), default)]);
        Check(jointStep.Events.Any(e => e.TangentImpulse != default) && jointWorld.JointDiagnostics.Single().AnchorErrorRaw <= S / 1024
            && RigidDynamicsWorld.Load(jointWorld.Save()).Save().AsSpan().SequenceEqual(jointWorld.Save()), "heterogeneous-joint-contact-friction-and-fullsave");
        var stabilized = new RigidDynamicsWorld([Sphere(1, new(0, S / 8, 0))], [new(100, PhysicsVector3.UnitY, 0)],
            contactManifoldCcd: true, materials: []).WithStabilizationV19(); var old = stabilized.Save();
        Check(Refused(() => stabilized.WithMaterialChanges([new(1, null, material)])) && old.AsSpan().SequenceEqual(stabilized.Save()), "stabilization-restitution-rejected-holds-owner");
    }
    private static void Selective()
    {
        var floor = RigidShapeMassProperties.CreateBody(100, S, RigidGeometry.Box(new(S, S / 8, S)), new(0, -S / 8, 0), isStatic: true);
        var farFloor = RigidShapeMassProperties.CreateBody(200, S, floor.Geometry!, new(4 * S, -S / 8, 0), isStatic: true);
        var world = new RigidDynamicsWorld([Sphere(1, new(0, S / 8, 0)), Sphere(2, new(4 * S, S / 8, 0)), floor, farFloor],
            sleep: new(QuietTicks: 1), materials: []); world.Step(); var before = world.Save();
        var changed = world.WithMaterialChanges([new(100, null, grip)]);
        Check(world.SleepStates.Where(s => s.BodyId is 1 or 2).All(s => s.IsSleeping)
            && !changed.SleepStates.Single(s => s.BodyId == 1).IsSleeping && changed.SleepStates.Single(s => s.BodyId == 1).QuietTicks == 0
            && changed.SleepStates.Single(s => s.BodyId == 2) == world.SleepStates.Single(s => s.BodyId == 2)
            && changed.Bodies.SequenceEqual(world.Bodies)
            && changed.ContactCache.SequenceEqual(world.ContactCache.Where(c => c.BodyA != 100 && c.BodyB != 100)), "changed-static-support-selective-wake-cache-pose-retained");
        Check(world.WithMaterialChanges([new(100, null, null)]).Save().AsSpan().SequenceEqual(before)
            && Refused(() => world.WithMaterialChanges([new(100, grip, null)])) && world.Save().AsSpan().SequenceEqual(before), "material-noop-and-cas-failure-exact");
        var warm = new RigidDynamicsWorld([Sphere(1, new(0, S / 8, 0), new(2 * S, 0, 0)), Sphere(2, new(4 * S, S / 8, 0), new(2 * S, 0, 0)), floor, farFloor],
            settings: new(new(0, -10 * S, 0), 0, S / 4), materials: []); warm.Step();
        var warmChanged = warm.WithMaterialChanges([new(100, null, grip)]);
        Check(warm.ContactCache.Any(c => c.BodyA == 1 && c.BodyB == 100 && c.TangentImpulse != default)
            && warm.ContactCache.Any(c => c.BodyA == 2 && c.BodyB == 200 && c.TangentImpulse != default)
            && warmChanged.ContactCache.SequenceEqual(warm.ContactCache.Where(c => c.BodyA != 100 && c.BodyB != 100)), "real-warm-material-edit-selectively-retains-unrelated-friction");
        var bodyMaterial = changed.WithMaterialChanges([new(1, null, grip)]);
        var removed = bodyMaterial.WithBodyChanges([], [1]).World;
        var recreated = removed.WithBodyChanges([new(Sphere(1, new(0, S / 8, 0)))], []).World;
        Check(recreated.MaterialFor(1) is null && recreated.MaterialFor(100) == grip, "body-reuse-clears-only-removed-material");
        var planeWorld = new RigidDynamicsWorld([Sphere(1, new(0, S, 0))], [new(100, PhysicsVector3.UnitY, 0)], materials: [new(100, grip)]);
        var planeRemoved = planeWorld.WithTerrainChanges([], [], [100]).World;
        var planeRecreated = planeRemoved.WithTerrainChanges([new(new(100, PhysicsVector3.UnitY, 0))], [], []).World;
        Check(planeRecreated.MaterialFor(100) is null && planeRecreated.MaterialProfileEnabled, "terrain-reuse-clears-binding-keeps-explicit-profile");
    }
    private static void ProjectedJoint()
    {
        // The stationary actor selects the Coupled26 Joint velocity policy.
        // Two sliding spheres supply real Plane contacts without rotating-floor
        // predictive targets or an initial Actor/Dynamic overlap.
        var actor = RigidShapeMassProperties.CreateKinematicBody(1, S,
            RigidGeometry.Capsule(S / 8, S / 4), new(-S, 3 * S / 8 + S / 4096, 0));
        var a = Sphere(2, new(0, S / 8, 0), new(2 * S, 0, 0));
        var b = Sphere(3, new(S / 2, S / 8, 0), new(2 * S, 0, 0));
        var joint = new JointDefinition(10, JointKind.BallSocket, 2, 3,
            new(S / 4, 0, 0), new(-S / 4, 0, 0), default, default, default, default);
        var world = new RigidDynamicsWorld([actor, a, b], [new(100, PhysicsVector3.UnitY, 0)],
            settings: new(new(0, -10 * S, 0)), joints: [joint],
            continuousBodies: [2, 3], kinematicBodies: [1], contactManifoldCcd: true,
            materials: [new(2, grip), new(3, new(S / 4, S / 8)), new(100, grip)]);
        var session = new CoupledControllerSession(world, ControllerScene.Bindings(world), [new(E(1), new(1))]);
        session.SetInput(session.Get(E(1)).Handle, new(default));
        var step = session.Step(); var actual = session.Physics;
        var saved = session.Save();
        Check(step.Dynamics.Events.Any(e => e.Contact.BodyA == 2 && e.Contact.BodyB == 100 && e.TangentImpulse != default)
            && step.Dynamics.Events.Any(e => e.Contact.BodyA == 3 && e.Contact.BodyB == 100 && e.TangentImpulse != default)
            && actual.Bodies.Where(body => body.State.Definition.Id is 2 or 3).All(body => body.State.Velocity.XRaw < 2 * S)
            && actual.JointDiagnostics.Single().AnchorErrorRaw <= S / 1024
            && CoupledControllerSession.Load(saved).Save().AsSpan().SequenceEqual(saved),
            "projected-controller-joint-per-row-material-response");
    }
    private static void Session()
    {
        var physics = new RigidDynamicsWorld([Sphere(1, new(0, S, 0)), Sphere(2, new(2 * S, S, 0))], [new(100, PhysicsVector3.UnitY, 0)], materials: []);
        var session = new MutableRigidSession(physics, ControllerScene.Bindings(physics), systems: [new("late", usesRandom: true)]);
        var h = session.Get(E(100)).Handle; session.QueueEditMaterial(h, null, grip); var pending = session.Save();
        Check(MutableRigidSession.Load(pending).Save().AsSpan().SequenceEqual(pending) && session.PendingMaterialEdits.Length == 1, "general-ecs-material-pending-canonical");
        Check(Refused(() => session.QueueEditMaterial(h, null, grip)) && pending.AsSpan().SequenceEqual(session.Save())
            && Refused(() => session.QueueEditMaterial(new(h.Index, h.Generation + 1), null, grip)), "duplicate-and-stale-material-owner-held");
        Check(Refused(() => session.Step([ ], [ ], [new("late", context => { _ = context.NextRandomUInt32(); throw new EcsException("TEST_LATE"); })]))
            && pending.AsSpan().SequenceEqual(session.Save()), "late-system-rng-failure-retains-material-fifo-and-world");
        var loaded = MutableRigidSession.Load(pending); EcsSystemInvocation[] invocation = [new("late", context => _ = context.NextRandomUInt32())];
        session.Step(systems: invocation); loaded.Step(systems: invocation);
        Check(session.Save().AsSpan().SequenceEqual(loaded.Save()) && session.Physics.MaterialFor(100) == grip, "material-late-retry-exact");
        session.Restore(pending); Check(session.Save().AsSpan().SequenceEqual(pending), "restore-material-pending-within-lineage");
        session.ClearPending(); var b = session.Get(E(1)).Handle; session.QueueDestroy(b); session.QueueEditMaterial(b, null, grip); var fail = session.Save();
        Check(Refused(() => session.Step(systems: invocation)) && fail.AsSpan().SequenceEqual(session.Save()), "fifo-delete-before-material-late-cas-atomic");
        var legacy = new MutableRigidSession(new([Sphere(1, new(0, S, 0))]), [new(E(1), 1)]);
        Check(Refused(() => legacy.QueueEditMaterial(legacy.Get(E(1)).Handle, null, grip)), "legacy-session-material-edit-explicit-rejection");
    }
    private static void Game(string output)
    {
        var game = new PhysicsControllerGame(PhysicsControllerProfile.Material27); var floor = E(100); var dynamicFloor = E(101);
        Do(game, game.MaterialEditCommand(floor, grip));
        Do(game, game.MaterialEditCommand(dynamicFloor, new(S / 4, S / 8)));
        Do(game, game.PlatformAngularCommand(floor, game.Handle(floor), new(S / 8, S / 8, S / 8), 16));
        foreach (var actor in game.CoupledSession.Controllers) Do(game, game.ControllerInputCommand(actor.Entity, actor.Handle, new(new(0, 0, S / 4096))));
        Do(game, game.BodyImpulseCommand(dynamicFloor, game.Handle(dynamicFloor), new(S / 2, 0, 0), default));
        var pending = game.Save(); File.WriteAllBytes(Path.Combine(output, "pending.game"), pending);
        Check(game.ControllerProfile == PhysicsControllerProfile.Material27 && game.CoupledSession.PendingMaterialEdits.Length == 2
            && PhysicsControllerGame.FromSave(pending).Save().AsSpan().SequenceEqual(pending), "game-material-angular-three-input-impulse-pending-fullsave");
        var expected = PhysicsControllerGame.FromSave(pending); Step(expected, 8); var bytes = expected.Save();
        File.WriteAllBytes(Path.Combine(output, "expected.game"), bytes); File.WriteAllText(Path.Combine(output, "expected.sha256"), Convert.ToHexStringLower(SHA256.HashData(bytes)));
        Check(expected.MaterialOf(floor) == grip && expected.CoupledSession.PendingMaterialEdits.Length == 0 && expected.Replay(), "game-material-apply-and-replay");
        Check(expected.AuthoringInspectJson().Contains("effectiveMaterial", StringComparison.Ordinal) && expected.StateInspectJson().Contains("materialsEnabled", StringComparison.Ordinal), "inspect-authored-effective-and-profile");
        var old = File.ReadAllBytes("artifacts/coupled26/evidence/cpu-pending.game");
        Check(PhysicsControllerGame.FromSave(old).Save().AsSpan().SequenceEqual(old), "previous26-pending-bytes-unchanged");
    }
}
