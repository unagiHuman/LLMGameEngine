using System.Numerics;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Physics;

internal static partial class Program
{
    // Frozen before execution: existing CCD analytic oracle tolerance. Numerical
    // proximity classification has its own 4096raw bound, not added to this one.
    private const long MeshCcdOracleBudgetRaw = 4096, MeshCcdProximityRaw = 4096;
    private static RigidStaticMesh MeshCcdWall(RigidMeshSidedness side = RigidMeshSidedness.FrontOnly, bool reverse = false, bool winding = false, long extent = 4 * S)
    {
        PhysicsVector3 a = new(0, -extent, -extent), b = new(0, extent, -extent), c = new(0, extent, extent), d = new(0, -extent, extent);
        RigidMeshTriangle[] triangles = [new(7, a, b, c), new(29, a, c, d)];
        if (winding) triangles = triangles.Select(t => new RigidMeshTriangle(t.Id, t.A, t.C, t.B)).ToArray();
        return RigidStaticMesh.Cook(reverse ? triangles.Reverse() : triangles, side);
    }
    private static RigidDynamicsWorld MeshCcdWallWorld(ContactBody body, RigidStaticMesh? asset = null, long restitution = S / 2)
        => new([body], settings: new(default, restitution, 0, true), continuousBodies: [body.State.Definition.Id], meshes: [new(100, asset ?? MeshCcdWall(), default)]);
    private static void MeshCcdRecord(string name, RigidDynamicsWorld world, DynamicsStepResult step)
    {
        byte[] bytes = world.Save();
        Payload.Add("mesh-ccd\t" + name + "\t" + world.Tick + "\t" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\t" + Convert.ToBase64String(bytes)
            + "\t" + step.ContinuousImpactCount + "\t" + string.Join(';', step.Events.Select(e => $"{e.Substep},{ShapeContacts([e.Contact])},{e.NormalImpulseRaw},{V(e.TangentImpulse)},{e.Continuous},{e.ProximityBand}")));
    }
    private static void MeshCcdBudgets(string name, RigidDynamicsWorld world)
    {
        Check(name + "-mesh-profile", world.MeshCcdProfile && world.Save().AsSpan(0, 8).SequenceEqual("PHYMESH6"u8));
        Check(name + "-contact-residual", world.Contacts.All(c => c.PenetrationRaw <= S / 2048));
        Check(name + "-angular-bound", world.Bodies.Where(b => !b.IsStatic).All(b => RigidContactSolver.AngularVelocity(b).LengthRaw() <= 16 * S));
        Check(name + "-self-save", world.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(world.Save()).Save()));
    }
    private static DynamicsStepResult MeshCcdResumeInput(RigidDynamicsWorld world)
    {
        var step = world.Tick == 24 ? world.Step(impulses: [new(3, new(0, S / 4, 0), default)]) : world.Step();
        MeshCcdRecord("resume", world, step); return step;
    }
    private static RigidDynamicsWorld MeshCcdResumeFixture(bool reverse = false)
    {
        var geometry = RigidGeometry.Sphere(S / 8); var center = new PhysicsVector3(0, S / 8, 0);
        ContactBody[] bodies = [ShapeBody(1, geometry, center, isStatic: true), ShapeBody(2, geometry, center), ShapeBody(3, geometry, new(2 * S, S / 8, 0))];
        var joint = new JointDefinition(7, JointKind.Hinge, 1, 2, default, default,
            PhysicsVector3.UnitY, PhysicsVector3.UnitY, PhysicsVector3.UnitX, PhysicsVector3.UnitX,
            MotorSpeedRaw: S / 8, MaximumMotorTorqueRaw: S / 8, MotorEnabled: true);
        return new(reverse ? bodies.Reverse() : bodies, settings: new(new(0, -8 * S, 0), 0, 0, true),
            joints: [joint], continuousBodies: reverse ? [3, 2] : [2, 3], sleep: new(QuietTicks: 8), meshes: [new(100, MeshFloor(), default)]);
    }
    private static void MeshCcdReject(string name, string code, RigidDynamicsWorld world, Action<RigidDynamicsWorld> action)
    {
        byte[] before = world.Save(); string actual = "none", message = "none";
        try { action(world); } catch (RigidBodyException e) { actual = e.Code; message = e.Message; }
        string diagnostic = message.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
        Payload.Add("mesh-ccd-reject\t" + name + "\texpected=" + code + "\tactual=" + actual + "\tmessage=" + diagnostic + "\t" + Convert.ToHexStringLower(SHA256.HashData(before)));
        Check(name + "-code" + (actual == code ? "" : " (expected=" + code + "; actual=" + actual + "; message=" + diagnostic + ")"), actual == code);
        Check(name + "-full-state-atomic", before.AsSpan().SequenceEqual(world.Save()));
    }
    private static void MeshCcdSphereWitness(string name, ContactBody sphere, RigidStaticMeshCollider mesh, ShapeSweepHit hit, long duration)
    {
        // Reported numerical hit time is checked independently; this does not
        // claim the proximity-band fraction is physical first-touch time.
        long time = QuantizeRational((BigInteger)duration * hit.FractionRaw, S);
        var center = sphere.State.Position + BoundaryScale(sphere.State.Velocity, time);
        var triangle = mesh.Mesh.GetTriangle((uint)hit.FeatureId);
        triangle = triangle with { A = triangle.A + mesh.Position, B = triangle.B + mesh.Position, C = triangle.C + mesh.Position };
        var q = MeshClosestOracle(center, triangle);
        var point = new PhysicsVector3(QuantizeRational(q.X, q.D), QuantizeRational(q.Y, q.D), QuantizeRational(q.Z, q.D));
        long distance = LengthOracle(point - center); var n = new PhysicsVector3(
            QuantizeRational((BigInteger)(point.XRaw - center.XRaw) * S, distance),
            QuantizeRational((BigInteger)(point.YRaw - center.YRaw) * S, distance),
            QuantizeRational((BigInteger)(point.ZRaw - center.ZRaw) * S, distance));
        Check(name + "-finite-proximity-gap", Math.Abs(distance - sphere.State.Definition.Dimensions.XRaw) <= MeshCcdProximityRaw);
        Check(name + "-independent-normal", Near(hit.Normal, n, MeshCcdOracleBudgetRaw));
        Check(name + "-finite-triangle-witness", Near(hit.Point, point, MeshCcdProximityRaw));
        Check(name + "-identity-band", hit.BodyA == sphere.State.Definition.Id && hit.BodyB == mesh.Id && hit.ProximityBand);
    }
    private static void MeshCcdSuite(string output)
    {
        var compound = RigidGeometry.Compound([
            new(5, RigidGeometry.Sphere(S / 8), new(0, -S / 4, 0), PhysicsQuaternion.Identity, S),
            new(19, RigidGeometry.Sphere(S / 8), new(0, S / 4, 0), PhysicsQuaternion.Identity, S)]);
        RigidGeometry[] geometries = [RigidGeometry.Sphere(S / 8), RigidGeometry.Box(new(S / 8, S / 8, S / 8)), RigidGeometry.Capsule(S / 8, S / 4), RigidGeometry.Capsule(S / 8, 0), compound];
        for (int i = 0; i < geometries.Length + 2; i++)
        {
            bool legacy = i >= geometries.Length; string name = "mesh-ccd-wall-" + (legacy ? "legacy-" + (i == geometries.Length ? "Sphere" : "Box") : geometries[i].ShapeKind + "-" + i);
            ContactBody body;
            if (!legacy) body = ShapeBody(1, geometries[i], new(S / 4, 0, 0), velocity: new(-32 * S, 0, 0));
            else
            {
                bool box = i != geometries.Length;
                body = new(new(new(1, box ? RigidShape.Box : RigidShape.Sphere, 2 * S, box ? new(S / 8, S / 8, S / 8) : new(S / 8, 0, 0)),
                    new(S / 4, 0, 0), new(-32 * S, 0, 0), PhysicsQuaternion.Identity, default));
            }
            var world = MeshCcdWallWorld(body); var step = world.Step(); var state = world.Bodies.Single().State;
            Check(name + "-continuous-impact", step.ContinuousImpactCount > 0 && step.Events.Any(e => e.Continuous && e.ProximityBand));
            Check(name + "-analytic-position", Near(state.Position, new(5 * S / 16, 0, 0), MeshCcdOracleBudgetRaw));
            Check(name + "-analytic-velocity", Near(state.Velocity, new(16 * S, 0, 0), MeshCcdOracleBudgetRaw));
            Check(name + "-symmetric-angular-momentum", Near(state.AngularMomentum, default, MeshCcdOracleBudgetRaw));
            long normal = step.Events.Where(e => e.Continuous && e.Contact.BodyB == 100).Sum(e => e.NormalImpulseRaw);
            Check(name + "-analytic-total-impulse", Math.Abs(normal - 96 * S) <= MeshCcdOracleBudgetRaw);
            Check(name + "-mesh-normal", step.Events.Where(e => e.Continuous).All(e => Near(e.Contact.Normal, new(-S, 0, 0), MeshCcdOracleBudgetRaw)));
            MeshCcdBudgets(name, world); MeshCcdRecord(name, world, step);
            if (i == 4) Check(name + "-compound-children", step.Events.Where(e => e.Continuous).Select(e => e.Contact.ChildA).Distinct().Order().SequenceEqual(new uint[] { 5, 19 }));
        }
        var source = ShapeBody(1, RigidGeometry.Sphere(S / 8), new(S / 4, 0, 0), velocity: new(-32 * S, 0, 0));
        var ordered = MeshCcdWallWorld(source); var reordered = MeshCcdWallWorld(source, MeshCcdWall(reverse: true));
        var aStep = ordered.Step(); var bStep = reordered.Step();
        Check("mesh-ccd-cook-author-order", ordered.Save().AsSpan().SequenceEqual(reordered.Save()) && aStep.Events.SequenceEqual(bStep.Events));
        var reversedWinding = MeshCcdWallWorld(source, MeshCcdWall(RigidMeshSidedness.TwoSided, winding: true)); _ = reversedWinding.Step();
        Check("mesh-ccd-two-sided-winding", Near(reversedWinding.Bodies[0].State.Position, ordered.Bodies[0].State.Position, MeshCcdOracleBudgetRaw) && Near(reversedWinding.Bodies[0].State.Velocity, ordered.Bodies[0].State.Velocity, MeshCcdOracleBudgetRaw));
        var wall = new RigidStaticMeshCollider(100, MeshCcdWall(extent: S / 2), default);
        foreach (bool vertex in new[] { false, true })
        {
            string name = "mesh-ccd-finite-" + (vertex ? "vertex" : "edge");
            var sphere = ShapeBody(1, RigidGeometry.Sphere(S / 8), new(S / 5, 9 * S / 16, vertex ? 9 * S / 16 : 0), velocity: new(-32 * S, 0, 0));
            var hit = RigidShapeSweep.AgainstMesh(sphere, wall, S / 256);
            Check(name + "-hit", hit is not null); MeshCcdSphereWitness(name, sphere, wall, hit!.Value, S / 256);
            Check(name + "-literal-finite-point", Math.Abs(hit.Value.Point.YRaw - S / 2) <= MeshCcdProximityRaw && Math.Abs(hit.Value.Point.ZRaw - (vertex ? S / 2 : 0)) <= MeshCcdProximityRaw);
            var miss = sphere with { State = sphere.State with { Position = new(S / 5, S / 2 + S / 8 + S / 64, sphere.State.Position.ZRaw) } };
            Check(name + "-outside-finite-miss", RigidShapeSweep.AgainstMesh(miss, wall, S / 256) is null);
        }
        var holeTriangles = new List<RigidMeshTriangle>(); uint triangleId = 1;
        foreach (var interval in new[] { (-2 * S, -S / 4), (S / 4, 2 * S) })
        {
            PhysicsVector3 a = new(0, interval.Item1, -2 * S), b = new(0, interval.Item2, -2 * S), c = new(0, interval.Item2, 2 * S), d = new(0, interval.Item1, 2 * S);
            holeTriangles.Add(new(triangleId++, a, b, c)); holeTriangles.Add(new(triangleId++, a, c, d));
        }
        var holeAsset = RigidStaticMesh.Cook(holeTriangles, RigidMeshSidedness.FrontOnly); var hole = MeshCcdWallWorld(source, holeAsset); var holeStep = hole.Step();
        Check("mesh-ccd-hole-no-plane-extrapolation", holeStep.ContinuousImpactCount == 0 && hole.Bodies[0].State.Position == new PhysicsVector3(-S / 4, 0, 0) && hole.Bodies[0].State.Velocity == new PhysicsVector3(-32 * S, 0, 0));
        MeshCcdRecord("finite-hole", hole, holeStep);
        var back = source with { State = source.State with { Position = new(-S / 4, 0, 0), Velocity = new(32 * S, 0, 0) } };
        var backWorld = MeshCcdWallWorld(back); var backStep = backWorld.Step();
        Check("mesh-ccd-front-only-outward-back-pass", backStep.ContinuousImpactCount == 0 && backWorld.Bodies[0].State.Position == new PhysicsVector3(S / 4, 0, 0) && backWorld.Bodies[0].State.Velocity == new PhysicsVector3(32 * S, 0, 0));
        MeshCcdRecord("back-outward", backWorld, backStep);
        MeshCcdFloorCases(); MeshCcdSleepExit(); MeshCcdJointClosure();
        var resume = MeshCcdResumeFixture(); var resumeOrder = MeshCcdResumeFixture(true); var first = resume.Step(); var firstOrder = resumeOrder.Step();
        Check("mesh-ccd-resume-author-order", resume.Save().AsSpan().SequenceEqual(resumeOrder.Save()) && first.Events.SequenceEqual(firstOrder.Events));
        Check("mesh-ccd-resume-complete-setup", resume.JointStates.Any(j => j.MotorImpulseRaw != 0) && resume.ContactCache.Any(c => c.NormalImpulseRaw > 0) && resume.SleepConfiguration is not null && resume.SleepStates.Any(s => s.QuietTicks > 0));
        MeshCcdBudgets("mesh-ccd-resume-setup", resume); byte[] checkpoint = resume.Save();
        File.WriteAllBytes(Path.Combine(output, "mesh-ccd-resume-snapshot.bin"), checkpoint); int start = Payload.Count; var replay = RigidDynamicsWorld.Load(checkpoint);
        for (int i = 0; i < 128; i++)
        {
            var step = MeshCcdResumeInput(resume); var other = replay.Tick == 24 ? replay.Step(impulses: [new(3, new(0, S / 4, 0), default)]) : replay.Step();
            Check("mesh-ccd-resume-all-state-" + i, resume.Save().AsSpan().SequenceEqual(replay.Save()) && step.Events.SequenceEqual(other.Events));
            Check("mesh-ccd-resume-fixed-budgets-" + i, resume.Contacts.All(c => c.PenetrationRaw <= S / 2048) && resume.JointDiagnostics.All(j => j.AnchorErrorRaw <= S / 1024 && j.AxisErrorRaw <= S / 1024));
            if (resume.Tick == 24) Check("mesh-ccd-resume-sleep-counter-saved", resume.SleepStates.Single(s => s.BodyId == 3).IsSleeping);
            if (resume.Tick == 25) Check("mesh-ccd-resume-wake-input", !resume.SleepStates.Single(s => s.BodyId == 3).IsSleeping);
        }
        File.WriteAllText(Path.Combine(output, "mesh-ccd-resume-expected.tsv"), string.Join('\n', Payload.Skip(start)) + "\n", new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(output, "mesh-ccd-resume-final.bin"), resume.Save());
        MeshCcdReject("mesh-ccd-input-atomic", "DYNAMICS_BOUNDS", resume, w => w.Step(impulses: [new(3, new(33 * S, 0, 0), default)]));
        var late = new RigidDynamicsWorld([source, ShapeBody(2, RigidGeometry.Sphere(S / 8), new(1024 * S - S / 4, 4 * S, 4 * S), velocity: new(32 * S, 0, 0))],
            settings: new(default, S / 2, 0, true), continuousBodies: [1], meshes: [new(100, MeshCcdWall(), default)]);
        // Shape-body position validation uses DynamicsMath.Bound; the legacy
        // free-rigid validator has a different RIGID_BOUNDS diagnostic.
        MeshCcdReject("mesh-ccd-after-impact-late-bounds", "DYNAMICS_BOUNDS", late, w => w.Step());
        var heavy = MeshCcdWallWorld(ShapeBody(1, RigidGeometry.Sphere(S / 8), new(S / 4, 0, 0), 16 * S, velocity: new(-32 * S, 0, 0)), restitution: S);
        MeshCcdReject("mesh-ccd-impulse1024-over-bound", "DYNAMICS_IMPULSE_BOUNDS", heavy, w => w.Step());
        var corrupted = (byte[])checkpoint.Clone(); corrupted[60] ^= 1;
        MeshCcdReject("mesh-ccd-snapshot-hash", "MESH_SNAPSHOT_HASH", resume, w => w.Restore(corrupted));
        var foreign = new RigidDynamicsWorld(resume.Bodies, settings: resume.Settings, joints: resume.Joints, continuousBodies: resume.ContinuousBodies, sleep: resume.SleepConfiguration,
            meshes: [resume.Meshes[0] with { Position = new(0, -S, 0) }]);
        MeshCcdReject("mesh-ccd-snapshot-foreign-placement", "DYNAMICS_SNAPSHOT_TOPOLOGY", resume, w => w.Restore(foreign.Save()));
    }
    private static void MeshCcdFloorCases()
    {
        var horizontal = new PhysicsQuaternion(0, 0, 3037000500, 3037000500).Canonicalize(); var geometry = RigidGeometry.Capsule(S / 8, S / 4);
        var touch = ShapeBody(1, geometry, new(0, S / 8, 0), q: horizontal);
        var floor = new RigidStaticMeshCollider(100, MeshFloor(), default); var manifold = RigidMeshCollision.AgainstMesh(touch, floor);
        Check("mesh-ccd-floor-three-physical-supports-rank2", manifold.Select(c => c.Point).Distinct().Count() == 3 && manifold.All(c => c.Normal == new PhysicsVector3(0, -S, 0)));
        foreach (bool diagonal in new[] { false, true })
        {
            var moving = touch with { State = touch.State with { Position = new(0, S / 4, 0), Velocity = new(0, -32 * S, 0) } };
            var world = new RigidDynamicsWorld([moving], settings: new(default, S / 2, 0, true), continuousBodies: [1], meshes: [floor with { Mesh = MeshFloor(diagonal) }]);
            var step = world.Step(); var state = world.Bodies[0].State;
            Check("mesh-ccd-floor-normal-basis-" + diagonal, step.ContinuousImpactCount > 0 && Near(state.Position, new(0, 5 * S / 16, 0), MeshCcdOracleBudgetRaw) && Near(state.Velocity, new(0, 16 * S, 0), MeshCcdOracleBudgetRaw));
            Check("mesh-ccd-floor-no-endpoint-spin-" + diagonal, Near(state.AngularMomentum, default, MeshCcdOracleBudgetRaw));
            MeshCcdBudgets("mesh-ccd-floor-" + diagonal, world); MeshCcdRecord("floor-rank2-" + diagonal, world, step);
            var slide = new RigidDynamicsWorld([touch with { State = touch.State with { Position = new(-S, S / 8, 0), Velocity = new(S, 0, 0) } }],
                settings: new(new(0, -8 * S, 0), 0, 0, true), continuousBodies: [1], meshes: [floor with { Mesh = MeshFloor(diagonal) }]);
            for (int tick = 0; tick < 32; tick++)
            {
                var result = slide.Step(); var s = slide.Bodies[0].State;
                Check("mesh-ccd-floor-frictionless-seam-" + diagonal + "-" + tick, s.Velocity.XRaw == S && s.Velocity.ZRaw == 0 && s.AngularMomentum == default && slide.Contacts.All(c => c.Normal.XRaw == 0 && c.Normal.ZRaw == 0));
                MeshCcdRecord("seam-" + diagonal, slide, result);
            }
        }
        foreach (var seamGeometry in new[] { RigidGeometry.Sphere(S / 8), RigidGeometry.Capsule(S / 8, 0) })
        {
            string name = "mesh-ccd-tiny-seam-" + seamGeometry.ShapeKind;
            var seam = new RigidDynamicsWorld([ShapeBody(1, seamGeometry, new(32768, S / 8 - 2, 0), velocity: new(S, 0, 0))],
                settings: new(new(0, -8 * S, 0), 0, 0, true), continuousBodies: [1], meshes: [floor]);
            for (int tick = 0; tick < 8; tick++)
            {
                var step = seam.Step(); var state = seam.Bodies[0].State;
                Check(name + "-no-lateral-ghost-" + tick, state.Velocity.XRaw == S && state.Velocity.ZRaw == 0 && state.AngularMomentum == default
                    && seam.Contacts.All(c => c.Normal.XRaw == 0 && c.Normal.ZRaw == 0)
                    && step.Events.All(e => e.Contact.Normal.XRaw == 0 && e.Contact.Normal.ZRaw == 0 && e.TangentImpulse == default));
                MeshCcdRecord(name, seam, step);
            }
        }
    }
    private static void MeshCcdSleepExit()
    {
        var floor = new RigidStaticMeshCollider(100, RigidStaticMesh.Cook(MeshFloor().Triangles, RigidMeshSidedness.FrontOnly), default);
        var deep = ShapeBody(1, RigidGeometry.Sphere(S / 8), new(0, S / 16, 0), velocity: new(0, S / 1024, 0));
        var awake = new RigidDynamicsWorld([deep], settings: new(default, 0, 0, true), continuousBodies: [1], sleep: new(QuietTicks: 1), meshes: [floor]);
        for (int tick = 0; tick < 8; tick++)
        {
            var step = awake.Step(); var state = awake.Bodies[0].State; var activity = awake.SleepStates.Single();
            Check("mesh-ccd-outgoing-deep-no-sleep-" + tick, !activity.IsSleeping && activity.QuietTicks == 0
                && state.Velocity == new PhysicsVector3(0, S / 1024, 0) && state.Position == new PhysicsVector3(0, S / 16 + (tick + 1) * (S / 65536), 0));
            Check("mesh-ccd-outgoing-deep-suppressed-" + tick, step.ContinuousImpactCount == 0 && awake.Contacts.Length == 0);
            MeshCcdBudgets("mesh-ccd-outgoing-deep-" + tick, awake); MeshCcdRecord("outgoing-deep-" + tick, awake, step);
        }
        MeshCcdSleepSnapshotReject(awake);
        // Representative sleep boundary: 4096raw of initial overlap is below
        // the literal one-tick outward translation S/65536. Sleeping is safe
        // after that translation, without relying on a velocity certificate.
        var near = deep with { State = deep.State with { Position = new(0, S / 8 - 4096, 0) } };
        var exit = new RigidDynamicsWorld([near], settings: awake.Settings, continuousBodies: [1], sleep: new(QuietTicks: 1), meshes: [floor]);
        var exited = exit.Step(); var sleeping = exit.SleepStates.Single();
        Check("mesh-ccd-outgoing-near-exits-then-sleeps", sleeping.IsSleeping && sleeping.QuietTicks == 1
            && exit.Bodies[0].State.Position == new PhysicsVector3(0, S / 8 - 4096 + S / 65536, 0)
            && exit.Bodies[0].State.Velocity == default && exit.Bodies[0].State.AngularMomentum == default && exited.ContinuousImpactCount == 0);
        MeshCcdBudgets("mesh-ccd-outgoing-near-sleep", exit); MeshCcdRecord("outgoing-near-sleep", exit, exited);
        var savedState = exit.Bodies[0].State; var next = exit.Step();
        Check("mesh-ccd-outgoing-near-next-step-stays-valid", exit.Bodies[0].State == savedState && exit.SleepStates.Single() == sleeping
            && next.ContinuousImpactCount == 0 && exit.Contacts.Length == 0);
        MeshCcdBudgets("mesh-ccd-outgoing-near-next", exit); MeshCcdRecord("outgoing-near-next", exit, next);
    }
    private static void MeshCcdSleepSnapshotReject(RigidDynamicsWorld outgoing)
    {
        byte[] forged = outgoing.Save();
        Check("mesh-ccd-forged-sleep-original-setup", outgoing.Tick == 8 && outgoing.Bodies.Length == 1 && outgoing.ContactCache.Length == 0
            && outgoing.Bodies[0].State.Velocity == new PhysicsVector3(0, S / 1024, 0)
            && outgoing.Bodies[0].State.AngularMomentum == default && !outgoing.SleepStates.Single().IsSleeping
            && outgoing.Bodies[0].State.Position.YRaw < S / 8 - 2048);
        Check("mesh-ccd-forged-sleep-mesh-layout", forged.AsSpan(0, 8).SequenceEqual("PHYMESH6"u8)
            && BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(8)) == 6
            && BinaryPrimitives.ReadInt32LittleEndian(forged.AsSpan(44)) == 1);
        // Parse the three independently hashed envelopes. This known fixture has
        // one mesh, one primitive body, one CCD ID, and no cache or joint rows.
        int activityLength = BinaryPrimitives.ReadInt32LittleEndian(forged.AsSpan(48));
        int assetLength = BinaryPrimitives.ReadInt32LittleEndian(forged.AsSpan(80));
        int activityStart = checked(84 + assetLength);
        Check("mesh-ccd-forged-sleep-activity-layout", assetLength >= 84 && activityLength >= 85
            && activityStart + activityLength == forged.Length - 32
            && forged.AsSpan(activityStart, 8).SequenceEqual("PHYACT03"u8)
            && BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(activityStart + 8)) == 3);
        int shapeLength = BinaryPrimitives.ReadInt32LittleEndian(forged.AsSpan(activityStart + 44));
        int ccdCount = BinaryPrimitives.ReadInt32LittleEndian(forged.AsSpan(activityStart + 48));
        int shapeStart = checked(activityStart + 52);
        int sleepStart = checked(shapeStart + shapeLength + 4 * ccdCount);
        Check("mesh-ccd-forged-sleep-shape-layout", shapeLength == 319 && ccdCount == 1
            && forged.AsSpan(shapeStart, 8).SequenceEqual("PHYSHAP2"u8)
            && BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(shapeStart + 93)) == 1
            && BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(shapeStart + 97)) == 0
            && BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(shapeStart + 101)) == 0
            && BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(shapeStart + 105)) == 0
            && forged[sleepStart] == 1 && sleepStart + 38 == activityStart + activityLength - 32
            && BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(sleepStart + 17)) == 1
            && BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(sleepStart + 21)) == 1);
        int bodyStart = checked(shapeStart + 109), sleepState = checked(sleepStart + 25);
        Check("mesh-ccd-forged-sleep-fields", BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(bodyStart)) == 1
            && BinaryPrimitives.ReadInt64LittleEndian(forged.AsSpan(bodyStart + 72)) == S / 1024
            && BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(sleepState)) == 1
            && BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(sleepState + 4)) == 1
            && BinaryPrimitives.ReadUInt32LittleEndian(forged.AsSpan(sleepState + 8)) == 0 && forged[sleepState + 12] == 0);
        BinaryPrimitives.WriteInt64LittleEndian(forged.AsSpan(bodyStart + 72), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(forged.AsSpan(sleepState + 8), 1); forged[sleepState + 12] = 1;
        SHA256.HashData(forged.AsSpan(shapeStart, shapeLength - 32), forged.AsSpan(shapeStart + shapeLength - 32, 32));
        SHA256.HashData(forged.AsSpan(activityStart, activityLength - 32), forged.AsSpan(activityStart + activityLength - 32, 32));
        SHA256.HashData(forged.AsSpan(0, forged.Length - 32), forged.AsSpan(forged.Length - 32, 32));
        Check("mesh-ccd-forged-sleep-all-hashes-valid",
            SHA256.HashData(forged.AsSpan(shapeStart, shapeLength - 32)).AsSpan().SequenceEqual(forged.AsSpan(shapeStart + shapeLength - 32, 32))
            && SHA256.HashData(forged.AsSpan(activityStart, activityLength - 32)).AsSpan().SequenceEqual(forged.AsSpan(activityStart + activityLength - 32, 32))
            && SHA256.HashData(forged.AsSpan(0, forged.Length - 32)).AsSpan().SequenceEqual(forged.AsSpan(forged.Length - 32, 32)));
        Payload.Add("mesh-ccd-rehashed-deep-sleep-fixture\t" + Convert.ToBase64String(forged));
        MeshCcdReject("mesh-ccd-rehashed-deep-sleep-restore", "ACTIVITY_MESH_STOP", outgoing, w => w.Restore(forged));
        MeshCcdReject("mesh-ccd-rehashed-deep-sleep-load", "ACTIVITY_MESH_STOP", outgoing, w => { _ = RigidDynamicsWorld.Load(forged); });
    }
    private static void MeshCcdJointClosure()
    {
        var geometry = RigidGeometry.Capsule(S / 8, S / 4);
        ContactBody[] bodies = [ShapeBody(1, geometry, new(S / 4, 0, 0), velocity: new(-32 * S, 0, 0)), ShapeBody(2, geometry, new(3 * S / 4, 0, 0), velocity: new(-32 * S, 0, 0))];
        var joint = new JointDefinition(7, JointKind.BallSocket, 1, 2, new(S / 4, 0, 0), new(-S / 4, 0, 0), default, default, default, default);
        var world = new RigidDynamicsWorld(bodies, settings: new(default, S / 2, 0, true), joints: [joint], continuousBodies: [1], meshes: [new(100, MeshCcdWall(), default)]);
        var reverse = new RigidDynamicsWorld(bodies.Reverse(), settings: world.Settings, joints: [joint], continuousBodies: [1], meshes: world.Meshes);
        var step = world.Step(); var other = reverse.Step();
        Check("mesh-ccd-joint-closure-profile", world.JointCcdProfile && world.MeshCcdProfile && world.ContinuousBodies.SequenceEqual(new uint[] { 1 }));
        Check("mesh-ccd-joint-closure-order", world.Save().AsSpan().SequenceEqual(reverse.Save()) && step.Events.SequenceEqual(other.Events));
        for (int i = 0; i < 2; i++)
        {
            var state = world.Bodies[i].State;
            Check("mesh-ccd-joint-closure-analytic-" + i, Near(state.Position, new((5 + 8 * i) * S / 16, 0, 0), MeshCcdOracleBudgetRaw) && Near(state.Velocity, new(16 * S, 0, 0), MeshCcdOracleBudgetRaw) && Near(state.AngularMomentum, default, MeshCcdOracleBudgetRaw));
        }
        Check("mesh-ccd-joint-total-impulse", Math.Abs(step.Events.Where(e => e.Continuous).Sum(e => e.NormalImpulseRaw) - 192 * S) <= MeshCcdOracleBudgetRaw);
        Check("mesh-ccd-joint-anchor-bound", world.JointDiagnostics.All(j => j.AnchorErrorRaw <= S / 1024));
        MeshCcdBudgets("mesh-ccd-joint-closure", world); MeshCcdRecord("joint-closure", world, step);
    }
}
