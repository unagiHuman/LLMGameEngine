using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.StabilizationFocused.Probe;

internal static class PhysicsCases
{
    private const long S = Fixtures.S, R = Fixtures.R, Skin = Fixtures.Skin;
    internal static void Sliding()
    {
        string dir = Path.Combine(Program.Output, "sliding");
        var old = Fixtures.Isolated(Fixtures.Box(1, new(0, R + Skin, 0), new(S / 2, 0, 0)), actor: true);
        var d = DynamicCapsuleControllerWorld.CreateStabilized(old, new(Fixtures.Actor, Skin));
        Directory.CreateDirectory(dir); File.WriteAllBytes(Path.Combine(dir, "initial.bin"), d.Save());
        bool frictionObserved = false;
        using (var trace = new Trace(dir))
            for (int tick = 1; tick <= 64; tick++)
            {
                var r = Program.HeldStep(dir, d.Save, d.Step); var world = d.World;
                trace.Add("isolated-axis-box", 0, d.Save(), world, r.Dynamics, r.StaticHits);
                Observations.Bounds($"slide-{tick}", world);
                var body = world.Bodies.Single(b => b.State.Definition.Id == 1);
                Program.Check($"slide-{tick}-floor-com", body.State.Position.YRaw >= R - RigidContactWorld.SlopRaw && body.State.Position.YRaw <= R + Skin);
                Program.Check($"slide-{tick}-floor-normal", world.Contacts.Where(c => c.BodyA == 1 && c.BodyB == Fixtures.Plane)
                    .All(c => Observations.NormalVelocity(world, c) >= -S / 65536));
                Program.Check($"slide-{tick}-actor-held", world.Bodies.Single(b => b.State.Definition.Id == Fixtures.Actor).State.Position == new PhysicsVector3(-4 * S, 3 * S / 8 + Skin, 0));
                frictionObserved |= r.Dynamics.Events.Any(e => e.TangentImpulse != default && (e.Contact.BodyA == 1 || e.Contact.BodyB == 1));
            }
        var final = d.World.Bodies.Single(b => b.State.Definition.Id == 1);
        Program.Check("slide-nonzero-motion-retained", final.State.Position.XRaw > 0);
        Program.Check("slide-nonzero-friction-observed", frictionObserved);
        Program.Check("slide-64-speed-at-most-S128", Observations.NormSquared(final.State.Velocity) <= (System.Numerics.BigInteger)(S / 128) * (S / 128));
        Program.Check("slide-64-bounded-travel", final.State.Position.XRaw < S);
        Program.Check("slide-body-not-forgotten", d.World.Bodies.Length == 2 && d.World.ContinuousBodies.AsSpan().SequenceEqual(new uint[] { 1 }));
    }
    internal static void Sleep()
    {
        string dir = Path.Combine(Program.Output, "sleep");
        var world = Fixtures.Isolated(Fixtures.Box(1, new(0, R + Skin, 0))).WithStabilizationV19();
        Directory.CreateDirectory(dir); File.WriteAllBytes(Path.Combine(dir, "initial.bin"), world.Save());
        Program.Check("sleep-settings-quiet16", world.SleepConfiguration?.QuietTicks == 16);
        using (var trace = new Trace(dir))
        {
            for (int tick = 1; tick <= 64; tick++)
            {
                var result = Program.HeldStep(dir, world.Save, () => world.Step());
                trace.Add("quiet-box", 0, world.Save(), world, result, []);
                Observations.Bounds($"sleep-{tick}", world);
            }
            Program.Check("sleep-reached-before-persistence", world.SleepStates.Single(s => s.BodyId == 1).IsSleeping);
            byte[] atSleep = world.Save(); var bodyAtSleep = world.Bodies.Single();
            for (int tick = 65; tick <= 80; tick++)
            {
                var result = Program.HeldStep(dir, world.Save, () => world.Step());
                trace.Add("quiet-box", 0, world.Save(), world, result, []);
                Program.Check($"sleep-persist-{tick}", world.SleepStates.Single(s => s.BodyId == 1).IsSleeping && world.Bodies.Single().State == bodyAtSleep.State);
                Program.Check($"sleep-floor-held-{tick}", world.Contacts.Any(c => c.BodyA == 1 && c.BodyB == Fixtures.Plane) && world.Contacts.All(c => c.PenetrationRaw <= RigidContactWorld.MaximumResidualRaw));
            }
            Program.Check("sleep-clock-not-forgotten", world.Tick == 80 && !atSleep.AsSpan().SequenceEqual(world.Save()));
            Program.Refuse("sleep-unknown-external-impulse", "DYNAMICS_UNKNOWN_BODY",
                () => world.Step(impulses: [new(999, new(S / 16, 0, 0), default)]), world.Save);
            var wake = Program.HeldStep(dir, world.Save, () => world.Step(impulses: [new(1, new(S / 8, 0, 0), default)]));
            trace.Add("quiet-box", 0, world.Save(), world, wake, []);
            Program.Check("sleep-external-impulse-wakes", !world.SleepStates.Single(s => s.BodyId == 1).IsSleeping && world.Bodies.Single().State.Velocity.XRaw > 0);
            Observations.Bounds("sleep-wake", world);
        }
        Program.Run("recovered-band-wake", RecoveredBandWake);
    }
    private static void RecoveredBandWake()
    {
        string dir = Path.Combine(Program.Output, "recovered-band-wake");
        var world = new RigidDynamicsWorld([
            Fixtures.Shape(1, RigidGeometry.Sphere(R), new(0, R + Skin, 0)),
            Fixtures.Shape(2, RigidGeometry.Sphere(R), new(S / 2, R + Skin, 0))
        ], [new(Fixtures.Plane, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true),
            continuousBodies: [1, 2], sleep: new(QuietTicks: 16), contactManifoldCcd: true).WithStabilizationV19();
        using var trace = new Trace(dir);
        for (int tick = 1; tick <= 64; tick++)
        {
            var result = Program.HeldStep(dir, world.Save, () => world.Step()); trace.Add("band-wake", 0, world.Save(), world, result, []);
        }
        Program.Check("band-wake-independent-sleepers", world.SleepStates.All(s => s.IsSleeping) && world.Islands.Length == 2);
        bool witness = false;
        for (int step = 0; step < 16; step++)
        {
            var result = Program.HeldStep(dir, world.Save, () => world.Step(impulses: step == 0 ? [new(1, new(4 * S, 0, 0), default)] : []));
            trace.Add("band-wake", 0, world.Save(), world, result, []); Observations.Bounds($"band-wake-{step}", world);
            var impact = result.Events.Where(e => e.Continuous && e.ProximityBand && e.NormalImpulseRaw > 0 && e.Contact.BodyA == 1 && e.Contact.BodyB == 2).ToArray();
            if (impact.Length != 0)
            {
                witness = true;
                Program.Check("band-wake-actual-positive-recovered-witness", !world.SleepStates.Single(s => s.BodyId == 2).IsSleeping && world.Bodies.Single(b => b.State.Definition.Id == 2).State.Velocity.XRaw > 0);
                break;
            }
        }
        // This fixture must reach a real non-Plane recovered witness. An ordinary
        // wake or a missing event cannot silently certify this branch.
        Program.Check("band-wake-recovered-contact-reached", witness);
    }
    internal static void Rolling()
    {
        string dir = Path.Combine(Program.Output, "near-rolling");
        var sphere = Fixtures.Shape(1, RigidGeometry.Sphere(R), new(0, R + Skin, 0));
        var omega = new PhysicsVector3(0, 0, -S / 8);
        sphere = sphere with { State = sphere.State with { AngularMomentum = RigidShapeMassProperties.BodyInertia(sphere) * omega } };
        var actualOmega = RigidContactSolver.AngularVelocity(sphere);
        var bottomAngular = PhysicsVector3.Cross(actualOmega, new(0, -R, 0));
        // Authored slip is +32 raw relative to the public rounded angular velocity.
        sphere = sphere with { State = sphere.State with { Velocity = new(-bottomAngular.XRaw + 32, 0, 0) } };
        Program.Check("rolling-real-linear-and-angular-motion", sphere.State.Velocity.XRaw > 0 && sphere.State.AngularMomentum.ZRaw < 0);
        Program.Check("rolling-initial-slip32", sphere.State.Velocity.XRaw + bottomAngular.XRaw == 32);
        var world = Fixtures.Isolated(sphere).WithStabilizationV19();
        using var trace = new Trace(dir);
        File.WriteAllBytes(Path.Combine(dir, "initial.bin"), world.Save());
        for (int tick = 1; tick <= 32; tick++)
        {
            var result = Program.HeldStep(dir, world.Save, () => world.Step());
            trace.Add("near-rolling-sphere", 0, world.Save(), world, result, []); Observations.Bounds($"rolling-{tick}", world);
            var body = world.Bodies.Single();
            Program.Check($"rolling-{tick}-floor-com", body.State.Position.YRaw >= R - RigidContactWorld.SlopRaw && body.State.Position.YRaw <= R + Skin);
            Program.Check($"rolling-{tick}-floor-normal", world.Contacts.Where(c => c.BodyA == 1 && c.BodyB == Fixtures.Plane).All(c => Observations.NormalVelocity(world, c) >= -S / 65536));
        }
        Program.Check("rolling-travel-retained", world.Bodies.Single().State.Position.XRaw > 0);
        // Public observations do not claim which private alpha/rest branch ran.
    }
    internal static void Matrix()
    {
        foreach (string id in new[] { "D", "J" }) foreach (uint seed in Program.Seeds)
            Program.Run($"matrix-{id}-{seed:x8}", () => MatrixLane(id, seed));
    }
    private static void MatrixLane(string id, uint seed)
    {
        string name = $"matrix-{id}-{seed:x8}", dir = Path.Combine(Program.Output, name);
        var lane = new Lane(id, seed); using var trace = new Trace(dir);
        File.WriteAllBytes(Path.Combine(dir, "initial.bin"), lane.Save());
        bool response = false, warm = false;
        for (int tick = 1; tick <= 32; tick++)
        {
            var result = lane.Step(dir); var world = lane.World;
            trace.Add(id, seed, lane.Save(), world, result.Dynamics, result.Hits);
            Observations.Bounds($"{name}-{tick}", world);
            Program.Check($"{name}-{tick}-clock-and-pending", lane.Tick == tick && !lane.Pending);
            Program.Check($"{name}-{tick}-full-outer-canonical", lane.Save().AsSpan().SequenceEqual(Lane.Load(id, seed, lane.Save()).Save()));
            response |= result.Dynamics.Events.Any(e => e.NormalImpulseRaw > 0 && (e.Contact.BodyA == Fixtures.Actor || e.Contact.BodyB == Fixtures.Actor));
            warm |= result.Dynamics.WarmContactCount > 0;
        }
        Program.Check(name + "-actual-actor-response", response);
        Program.Check(name + "-actual-warm-contact", warm);
        Program.Check(name + "-quiet-box-sleep", lane.World.SleepStates.Single(s => s.BodyId == (id == "D" ? 2u : 3u)).IsSleeping);
        if (id == "J") Program.Check(name + "-joint-retained", lane.World.Joints.AsSpan().SequenceEqual(new[] { Fixtures.Ball }) && lane.World.JointDiagnostics.Single().AnchorErrorRaw <= RigidContactWorld.MaximumResidualRaw);
    }
}
