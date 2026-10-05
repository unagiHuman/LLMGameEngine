using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

internal static partial class Program
{
    private static void RecordDynamics(string scenario, RigidDynamicsWorld world, DynamicsStepResult result)
    {
        byte[] bytes = world.Save();
        string events = string.Join(';', result.Events.Select(e => e.Substep + ":" + C(e.Contact) + ":" + e.NormalImpulseRaw + ":" + V(e.TangentImpulse) + ":" + (e.Continuous ? "1" : "0")));
        Payload.Add("dynamics\t" + scenario + "\t" + world.Tick + "\t" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\t" + Convert.ToBase64String(bytes) + "\t" + result.WarmContactCount + ":" + result.ContinuousImpactCount + ":" + events);
    }
    private static void RejectDynamics(string name, RigidDynamicsWorld world, Action action, string? expected = null)
    {
        byte[] before = world.Save(); string? code = null;
        try { action(); } catch (RigidBodyException e) { code = e.Code; }
        Check(name + "-rejected", code is not null && (expected is null || code == expected));
        Check(name + "-atomic-save", before.AsSpan().SequenceEqual(world.Save()));
    }
    private static JointDefinition DoorJoint(long motor = S / 8) => new(1, JointKind.Hinge, 20, 21, default, default,
        PhysicsVector3.UnitZ, PhysicsVector3.UnitZ, PhysicsVector3.UnitX, PhysicsVector3.UnitX, -S / 8, S / 8, 2 * S, motor, true, true);
    private static RigidDynamicsWorld DynamicsCheckpoint(bool reverse = false)
    {
        ContactBody[] bodies = [new(GBody(1, RigidShape.Box, new(S / 2, S / 2, S / 2), new(0, S / 2, 0), velocity: new(4 * S, 0, 0))),
            new(GBody(20, RigidShape.Box, new(S / 2, S / 2, S / 2), new(20 * S, 3 * S, 0)), true),
            new(GBody(21, RigidShape.Box, new(S / 2, S / 2, S / 2), new(20 * S, 3 * S, 0)))];
        return new(reverse ? bodies.Reverse() : bodies, [new(10, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true), [DoorJoint()]);
    }
    private static void DynamicsResumeInput(RigidDynamicsWorld world)
    {
        long sign = world.Tick % 32 < 16 ? 1 : -1;
        var result = world.Step([new(1, new(sign * S / 8, 0, 0), default)]); RecordDynamics("dynamics-resume", world, result);
    }
    private static void DynamicsSuite(string output)
    {
        // Analytic cube/cube impact: I=2, normal k=2/3, tangent k=5/3.
        var a = new ContactBody(GBody(1, RigidShape.Box, new(S, S, S), velocity: new(S, S, S)));
        var b = new ContactBody(GBody(2, RigidShape.Box, new(S, S, S), new(2 * S, 0, 0)));
        var c = new RigidContact(1, 2, 1, new(S, 0, 0), PhysicsVector3.UnitX, 0);
        foreach (long mu in new[] { 0L, S / 4, S })
        {
            var r = RigidFrictionSolver.ResolveImpact(a, b, c, 0, mu);
            Check("friction-analytic-normal-" + mu, Math.Abs(r.NormalImpulseRaw - 3 * S / 2) <= 1024);
            long tangent = mu == 0 ? 0 : mu == S ? QuantizeRational(3 * S, 5) : IntegerSqrt((BigInteger)(3 * S / 8) * (3 * S / 8) / 2);
            Check("friction-analytic-tangent-" + mu, Math.Abs(r.TangentImpulse.YRaw - tangent) <= 1024 && Math.Abs(r.TangentImpulse.ZRaw - tangent) <= 1024 && r.TangentImpulse.XRaw == 0);
            long cap = Quantize((BigInteger)mu * r.NormalImpulseRaw);
            Check("friction-circle-" + mu, LengthOracle(r.TangentImpulse) <= cap + 64);
            Conservation("friction-conserve-" + mu, [a, b], [r.BodyA, r.BodyB], false);
            Check("friction-work-" + mu, ContactEnergy([r.BodyA, r.BodyB]) <= ContactEnergy([a, b]) + 2 * BigInteger.Pow(S, 3) / 100000);
            Payload.Add("dynamics-math\tfriction-" + mu + "\t" + r.NormalImpulseRaw + ":" + V(r.TangentImpulse) + ":" + V(r.BodyA.State.AngularMomentum) + ":" + V(r.BodyB.State.AngularMomentum));
        }
        Check("friction-tangent-tie", RigidFrictionSolver.Tangents(PhysicsVector3.UnitY).First == -PhysicsVector3.UnitZ);
        var largeClamp = RigidFrictionSolver.ProjectImpulse(new(512 * S, 512 * S, 0), PhysicsVector3.UnitZ, 512 * S, S / 2 + 1);
        long largeRadius = Quantize((BigInteger)(512 * S) * (S / 2 + 1));
        Check("friction-large-clamp-rne", LengthOracle(largeClamp) <= largeRadius + 64 && Math.Abs(DotOracle(largeClamp, PhysicsVector3.UnitZ)) <= 64);
        void CacheChecks(string label, RigidDynamicsWorld w)
        {
            foreach (var p in w.ContactCache)
            {
                Check(label + "-disk-" + p.FeatureId, LengthOracle(p.TangentImpulse) <= Quantize((BigInteger)p.NormalImpulseRaw * w.Settings.FrictionRaw) + 64);
                Check(label + "-orthogonal-" + p.FeatureId, Math.Abs(DotOracle(p.TangentImpulse, p.Normal)) <= 64);
            }
            Check(label + "-self-load", w.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(w.Save()).Save()));
        }
        RigidDynamicsWorld Floor(long vx, long mu, bool warm = true) => new([new(GBody(1, RigidShape.Box, new(S / 2, S / 2, S / 2), new(0, S / 2, 0), velocity: new(vx, 0, 0)))],
            [new(10, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, mu, warm));
        var resting = Floor(0, S / 2); var sliding = Floor(S, S / 2); var noFriction = Floor(S, 0); var cold = Floor(0, S / 2, false);
        long maxDepth = 0, maxSpeed = 0, maxOmega = 0; int warmApplications = 0;
        for (int i = 0; i < 512; i++)
        {
            var r = resting.Step(); warmApplications += r.WarmContactCount; RecordDynamics("resting-friction", resting, r);
            var slide = sliding.Step(); RecordDynamics("sliding-friction", sliding, slide); var none = noFriction.Step(); RecordDynamics("sliding-no-friction", noFriction, none);
            var state = resting.Bodies[0].State; maxDepth = Math.Max(maxDepth, resting.Contacts.Select(x => x.PenetrationRaw).DefaultIfEmpty().Max());
            maxSpeed = Math.Max(maxSpeed, LengthOracle(state.Velocity)); maxOmega = Math.Max(maxOmega, LengthOracle(OmegaOracle(state)));
            Check("friction-rest-depth-" + i, PlaneDepthOracle(state) <= S / 2048);
            Check("friction-rest-velocity-" + i, LengthOracle(state.Velocity) <= S / 1000 && LengthOracle(OmegaOracle(state)) <= S / 1000);
            Check("friction-no-friction-vx-" + i, noFriction.Bodies[0].State.Velocity.XRaw == S);
            if (i < 64) { var coldResult = cold.Step(); Check("warm-disabled-" + i, coldResult.WarmContactCount == 0); }
            CacheChecks("rest-" + i, resting); CacheChecks("slide-" + i, sliding);
        }
        Check("warm-actually-used", warmApplications > 0);
        Check("friction-slide-stops", LengthOracle(sliding.Bodies[0].State.Velocity) < S / 1000 && LengthOracle(OmegaOracle(sliding.Bodies[0].State)) < S / 1000);
        Check("friction-displacement-vs-control", sliding.Bodies[0].State.Position.XRaw < noFriction.Bodies[0].State.Position.XRaw / 2);
        var stack = new RigidDynamicsWorld([new(GBody(1, RigidShape.Box, new(S / 2, S / 2, S / 2), new(0, S / 2, 0))),
            new(GBody(2, RigidShape.Box, new(S / 2, S / 2, S / 2), new(0, 3 * S / 2, 0)))], [new(10, PhysicsVector3.UnitY, 0)], new(new(0, -8 * S, 0), 0, S / 2, true));
        for (int i = 0; i < 256; i++)
        { var r = stack.Step(); RecordDynamics("two-box-stack", stack, r); Check("stack-depth-" + i, stack.Contacts.All(c => c.PenetrationRaw <= S / 2048)); CacheChecks("stack-" + i, stack); }
        foreach (double slope in new[] { 0.1, 1.0 })
        {
            double angle = Math.Atan(slope); var q = FixtureQuaternion(Math.Sin(angle / 2), 0, 0, Math.Cos(angle / 2));
            var normal = new PhysicsVector3(0, (long)Math.Round(Math.Cos(angle) * S), (long)Math.Round(Math.Sin(angle) * S));
            var center = new PhysicsVector3(0, Quantize((BigInteger)normal.YRaw * S / 2), Quantize((BigInteger)normal.ZRaw * S / 2));
            var w = new RigidDynamicsWorld([new(GBody(1, RigidShape.Box, new(S / 2, S / 2, S / 2), center, q))], [new(10, normal, 0)], new(new(0, -8 * S, 0), 0, S / 2, true));
            for (int i = 0; i < 256; i++) { var r = w.Step(); RecordDynamics("slope-" + slope, w, r); }
            if (slope < 0.5) Check("slope-static", LengthOracle(w.Bodies[0].State.Position - center) <= S / 64);
            else Check("slope-sliding", w.Bodies[0].State.Position.ZRaw > center.ZRaw + S);
        }
        var checkpoint = DynamicsCheckpoint(); var reversed = DynamicsCheckpoint(true);
        for (int i = 0; i < 8; i++) { var r = checkpoint.Step(); _ = reversed.Step(); RecordDynamics("prepare-dynamics", checkpoint, r); Check("dynamics-authoring-" + i, checkpoint.Save().AsSpan().SequenceEqual(reversed.Save())); }
        Check("checkpoint-sliding-cache", checkpoint.ContactCache.Any(p => p.NormalImpulseRaw > 0 && p.TangentImpulse != default));
        Check("checkpoint-motor-state", checkpoint.JointStates.Any(j => j.MotorImpulseRaw != 0 && j.LinearImpulse != default));
        CacheChecks("checkpoint", checkpoint);
        byte[] saved = checkpoint.Save(); File.WriteAllBytes(Path.Combine(output, "dynamics-resume-snapshot.bin"), saved); var restored = RigidDynamicsWorld.Load(saved); int start = Payload.Count;
        for (int i = 0; i < 128; i++)
        {
            DynamicsResumeInput(checkpoint); var expected = checkpoint.Save();
            DynamicsResumeInput(restored); string resumedRow = Payload[^1]; Payload.RemoveAt(Payload.Count - 1);
            Check("dynamics-suffix-bytes-" + i, expected.AsSpan().SequenceEqual(restored.Save()));
            Check("dynamics-suffix-events-" + i, Payload[^1] == resumedRow);
        }
        File.WriteAllText(Path.Combine(output, "dynamics-resume-expected.tsv"), string.Join('\n', Payload.Skip(start)) + "\n", new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(output, "dynamics-resume-final.bin"), checkpoint.Save());
        DynamicsSnapshotChecks(saved);
        ContinuousWorldSuite();
        JointCcdSuite(output);
        using var metricsFile = File.Create(Path.Combine(output, "dynamics-metrics.json")); using var metrics = new Utf8JsonWriter(metricsFile, new() { Indented = true });
        metrics.WriteStartObject(); metrics.WriteNumber("restingTicks", 512); metrics.WriteNumber("stackTicks", 256); metrics.WriteNumber("maxDepth", maxDepth);
        metrics.WriteNumber("maxSpeed", maxSpeed); metrics.WriteNumber("maxOmega", maxOmega); metrics.WriteNumber("warmApplications", warmApplications); metrics.WriteEndObject();
    }
    private static void ContinuousWorldSuite()
    {
        foreach (long start in new[] { S / 4, 3 * S / 16 })
        {
            var w = new RigidDynamicsWorld([new(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0), new(start, 0, 0), mass: S, velocity: new(-32 * S, 0, 0)))],
                [new(10, PhysicsVector3.UnitX, 0)], new(default, S), continuousBodies: [1]);
            var r = w.Step(); long expected = S / 8 + S / 2 - (start - S / 8);
            Check("ccd-plane-remaining-" + start, Math.Abs(w.Bodies[0].State.Position.XRaw - expected) <= 4096 && w.Bodies[0].State.Velocity.XRaw == 32 * S);
            Check("ccd-plane-actual-event-" + start, r.ContinuousImpactCount == 1 && r.Events.Count(e => e.Continuous) == 1);
            Check("ccd-plane-self-load-" + start, w.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(w.Save()).Save())); RecordDynamics("ccd-plane-" + start, w, r);
        }
        foreach (long restitution in new[] { 0L, S })
        {
            var w = new RigidDynamicsWorld([new(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0), new(-S / 4, 0, 0), mass: S, velocity: new(32 * S, 0, 0))),
                new(GBody(2, RigidShape.Sphere, new(S / 8, 0, 0), new(S / 4, 0, 0), mass: S, velocity: new(-32 * S, 0, 0)))], settings: new(default, restitution), continuousBodies: [2, 1]);
            var before = w.Bodies; var r = w.Step(); var after = w.Bodies;
            long position = restitution == S ? S / 2 : S / 8, velocity = restitution == S ? 32 * S : 0;
            Check("ccd-moving-spheres-" + restitution, Math.Abs(after[0].State.Position.XRaw + position) <= 4096 && Math.Abs(after[1].State.Position.XRaw - position) <= 4096
                && after[0].State.Velocity.XRaw == -velocity && after[1].State.Velocity.XRaw == velocity);
            Check("ccd-body-id-tie-" + restitution, r.ContinuousImpactCount == 1 && r.Events.Single(e => e.Continuous).Contact.BodyA == 1);
            Conservation("ccd-spheres-" + restitution, before, after, restitution == S); RecordDynamics("ccd-spheres-" + restitution, w, r);
        }
        var tied = new RigidDynamicsWorld([new(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0), new(S / 4, 0, 0), mass: S, velocity: new(-32 * S, 0, 0)))],
            [new(11, PhysicsVector3.UnitX, 0), new(10, PhysicsVector3.UnitX, 0)], new(default, S), continuousBodies: [1]);
        var tie = tied.Step(); Check("ccd-target-id-tie", tie.Events.Single(e => e.Continuous).Contact.BodyB == 10); RecordDynamics("ccd-id-tie", tied, tie);
        var endpoint = new RigidDynamicsWorld([new(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0), new(5 * S / 8, 0, 0), mass: S, velocity: new(-32 * S, 0, 0))),
            new(GBody(2, RigidShape.Sphere, new(S / 8, 0, 0), new(5 * S / 8, S, 0), mass: S, velocity: new(-32 * S, 0, 0)))],
            [new(10, PhysicsVector3.UnitX, 0)], new(default, S), continuousBodies: [2, 1]);
        var simultaneous = endpoint.Step();
        Check("ccd-endpoint-both-impacts", simultaneous.ContinuousImpactCount == 2 && endpoint.Bodies.All(b => b.State.Velocity.XRaw == 32 * S && Math.Abs(b.State.Position.XRaw - S / 8) <= 4096));
        Check("ccd-endpoint-ordered", simultaneous.Events.Where(e => e.Continuous).Select(e => e.Contact.BodyA).SequenceEqual(new uint[] { 1, 2 }));
        RecordDynamics("ccd-final-endpoint", endpoint, simultaneous);
        var corridor = new RigidDynamicsWorld([new(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0), new(S / 4, 0, 0), mass: S, velocity: new(32 * S, 0, 0)))],
            [new(10, PhysicsVector3.UnitX, 0), new(11, -PhysicsVector3.UnitX, -S / 2)], new(default, S), continuousBodies: [1]);
        var two = corridor.Step(); Check("ccd-two-toi-time", two.ContinuousImpactCount == 2 && Math.Abs(corridor.Bodies[0].State.Position.XRaw - S / 4) <= 4096 && corridor.Bodies[0].State.Velocity.XRaw == 32 * S);
        RecordDynamics("ccd-two-toi", corridor, two);
        var box = new RigidDynamicsWorld([new(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0), new(-S / 2, 0, 0), mass: S, velocity: new(32 * S, 0, 0))),
            new(GBody(2, RigidShape.Box, new(S / 8, S / 8, S / 8)), true)], settings: new(default, S), continuousBodies: [1]);
        var impact = box.Step(); Check("ccd-static-box-world", impact.ContinuousImpactCount == 1 && Math.Abs(box.Bodies[0].State.Position.XRaw + S / 2) <= 4096 && box.Bodies[0].State.Velocity.XRaw == -32 * S);
        RecordDynamics("ccd-static-box", box, impact);
        void Unsupported(string name, Func<RigidDynamicsWorld> make, string expected)
        { string? code = null; try { _ = make(); } catch (RigidBodyException e) { code = e.Code; } Check(name, code == expected); }
        Unsupported("ccd-box-authoring", () => new([new(GBody(1, RigidShape.Box, new(S, S, S)))], continuousBodies: [1]), "DYNAMICS_CCD_BODY");
        Unsupported("ccd-dynamic-box-target", () => new([new(GBody(1, RigidShape.Sphere, new(S, 0, 0))), new(GBody(2, RigidShape.Box, new(S, S, S)))], continuousBodies: [1]), "DYNAMICS_CCD_DYNAMIC_BOX");
        var joint = new JointDefinition(1, JointKind.BallSocket, 1, 2, default, default, default, default, default, default);
        Unsupported("ccd-joint-authoring", () => new([new(GBody(1, RigidShape.Sphere, new(S, 0, 0))), new(GBody(2, RigidShape.Sphere, new(S, 0, 0)), true)], joints: [joint], continuousBodies: [1]), "DYNAMICS_CCD_JOINT");
    }
    private static void DynamicsSnapshotChecks(byte[] saved)
    {
        var w = RigidDynamicsWorld.Load(saved); var copied = w.ContactCache; copied[0] = default; var states = w.JointStates; states[0] = default;
        var bodies = w.Bodies; bodies[0] = default; Check("dynamics-public-isolation", saved.AsSpan().SequenceEqual(w.Save()));
        byte[] Bad(int offset, long value) { var bytes = (byte[])saved.Clone(); BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(offset), value); return Rehash(bytes); }
        int nestedLength = BinaryPrimitives.ReadInt32LittleEndian(saved.AsSpan(61)); int jointCount = BinaryPrimitives.ReadInt32LittleEndian(saved.AsSpan(65));
        int ccdCount = BinaryPrimitives.ReadInt32LittleEndian(saved.AsSpan(69)); int cacheOffset = 77 + nestedLength + 262 * jointCount + 4 * ccdCount;
        var badHash = (byte[])saved.Clone(); badHash[cacheOffset] ^= 1; RejectDynamics("dynamics-hash", w, () => w.Restore(badHash), "DYNAMICS_SNAPSHOT_HASH");
        RejectDynamics("dynamics-version", w, () => w.Restore(Bad(8, 2)));
        RejectDynamics("dynamics-cache-negative", w, () => w.Restore(Bad(cacheOffset + 88, -1)), "DYNAMICS_CACHE_IMPULSE");
        RejectDynamics("dynamics-cache-anchor", w, () => w.Restore(Bad(cacheOffset + 16, 100 * S)), "DYNAMICS_CACHE_GEOMETRY");
        RejectDynamics("dynamics-cache-normal", w, () => w.Restore(Bad(cacheOffset + 72, S)), "DYNAMICS_CACHE_GEOMETRY");
        RejectDynamics("dynamics-cache-tangent", w, () => w.Restore(Bad(cacheOffset + 104, S)), "DYNAMICS_CACHE_FRICTION");
        RejectDynamics("dynamics-cache-circle", w, () => w.Restore(Bad(cacheOffset + 96, 512 * S)), "DYNAMICS_CACHE_FRICTION");
        var duplicate = new byte[saved.Length + 120]; saved.AsSpan(0, saved.Length - 32).CopyTo(duplicate);
        saved.AsSpan(cacheOffset, 120).CopyTo(duplicate.AsSpan(saved.Length - 32, 120));
        BinaryPrimitives.WriteInt32LittleEndian(duplicate.AsSpan(73), BinaryPrimitives.ReadInt32LittleEndian(saved.AsSpan(73)) + 1);
        RejectDynamics("dynamics-cache-order", w, () => w.Restore(Rehash(duplicate)), "DYNAMICS_CACHE_ORDER");
        var count = (byte[])saved.Clone(); BinaryPrimitives.WriteInt32LittleEndian(count.AsSpan(73), 8193);
        RejectDynamics("dynamics-cache-count", w, () => w.Restore(Rehash(count)), "DYNAMICS_SNAPSHOT_COUNT");
        var length = (byte[])saved.Clone(); BinaryPrimitives.WriteInt32LittleEndian(length.AsSpan(61), nestedLength + 1);
        RejectDynamics("dynamics-nested-length", w, () => w.Restore(Rehash(length)));
        var extra = new byte[saved.Length + 1]; saved.AsSpan(0, saved.Length - 32).CopyTo(extra);
        RejectDynamics("dynamics-extra-byte", w, () => w.Restore(Rehash(extra)), "DYNAMICS_SNAPSHOT_FORMAT");
        var unknown = (byte[])saved.Clone(); BinaryPrimitives.WriteUInt32LittleEndian(unknown.AsSpan(cacheOffset), 999); RejectDynamics("dynamics-cache-unknown", w, () => w.Restore(Rehash(unknown)), "DYNAMICS_CACHE_GEOMETRY");
        int stateOffset = 77 + nestedLength + 194 * jointCount;
        RejectDynamics("dynamics-motor-state", w, () => w.Restore(Bad(stateOffset + 60, S)), "DYNAMICS_JOINT_STATE");
        var flag = (byte[])saved.Clone(); flag[60] = 2; RejectDynamics("dynamics-invalid-flag", w, () => w.Restore(Rehash(flag)), "DYNAMICS_SNAPSHOT_FLAG");
        RejectDynamics("dynamics-duplicate-input", w, () => w.Step([new(1, default, default), new(1, default, default)]), "DYNAMICS_INPUT_ID");
        RejectDynamics("dynamics-static-input", w, () => w.Step([new(20, default, default)]), "DYNAMICS_STATIC_INPUT");
        var changed = new RigidDynamicsWorld(w.Bodies, w.Planes, w.Settings with { FrictionRaw = S / 4 }, w.Joints);
        RejectDynamics("dynamics-settings-topology", w, () => w.Restore(changed.Save()), "DYNAMICS_SNAPSHOT_TOPOLOGY");
        var changedJoints = w.Joints; changedJoints[0] = changedJoints[0] with { MotorSpeedRaw = -S };
        var jointTopology = new RigidDynamicsWorld(w.Bodies, w.Planes, w.Settings, changedJoints);
        RejectDynamics("dynamics-joint-topology", w, () => w.Restore(jointTopology.Save()), "DYNAMICS_SNAPSHOT_TOPOLOGY");
        var changedBodies = w.Bodies; changedBodies[1] = changedBodies[1] with { State = changedBodies[1].State with { Position = new(21 * S, 3 * S, 0) } };
        var topology = new RigidDynamicsWorld(changedBodies, w.Planes, w.Settings, w.Joints); RejectDynamics("dynamics-static-topology", w, () => w.Restore(topology.Save()), "DYNAMICS_SNAPSHOT_TOPOLOGY");
        changedBodies = w.Bodies; changedBodies[1] = changedBodies[1] with { State = changedBodies[1].State with { Orientation = FixtureQuaternion(0, 0, Math.Sin(0.1), Math.Cos(0.1)) } };
        topology = new RigidDynamicsWorld(changedBodies, w.Planes, w.Settings, w.Joints);
        RejectDynamics("dynamics-static-q-topology", w, () => w.Restore(topology.Save()), "DYNAMICS_SNAPSHOT_TOPOLOGY");
        var ccdTopology = new RigidDynamicsWorld([new(GBody(1, RigidShape.Sphere, new(S, 0, 0)))], continuousBodies: [1]);
        var withoutCcd = new RigidDynamicsWorld(ccdTopology.Bodies);
        RejectDynamics("dynamics-ccd-topology", ccdTopology, () => ccdTopology.Restore(withoutCcd.Save()), "DYNAMICS_SNAPSHOT_TOPOLOGY");
        var lifted = RigidDynamicsWorld.Load(saved); var lift = lifted.Step(impulses: [new(1, new(0, 32 * S, 0), default)]);
        Check("dynamics-cache-expired", lifted.ContactCache.Length == 0 && lifted.Contacts.Length == 0);
        RecordDynamics("lifted-cache", lifted, lift);
        // Existing warm and joint impulses are applied before a later body's drift
        // exceeds bounds; none of the candidate state may leak through failure.
        changedBodies = w.Bodies; changedBodies[2] = changedBodies[2] with { State = changedBodies[2].State with { Position = new(1024 * S - 64, 3 * S, 0), Velocity = PhysicsVector3.UnitX } };
        // Use a disconnected body, preserving a valid active contact cache.
        var late = new RigidDynamicsWorld([w.Bodies[0], new(GBody(99, RigidShape.Sphere, new(S, 0, 0), new(30 * S, 3 * S, 0)))], w.Planes, w.Settings);
        for (int i = 0; i < 4; i++) late.Step(); var lateBytes = late.Save(); var lateBodies = late.Bodies;
        lateBodies[1] = lateBodies[1] with { State = lateBodies[1].State with { Position = new(1024 * S - 64, 3 * S, 0), Velocity = PhysicsVector3.UnitX } };
        var nested = new RigidContactWorld(lateBodies, late.Planes, new(late.Settings.Gravity, late.Settings.RestitutionRaw)).Save(); nested.CopyTo(lateBytes.AsSpan(77));
        late = RigidDynamicsWorld.Load(Rehash(lateBytes)); RejectDynamics("dynamics-late-drift", late, () => late.Step(), "RIGID_BOUNDS");
        var corridor = new RigidDynamicsWorld([new(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0), new(S / 8, 0, 0), mass: S, velocity: new(32 * S, 0, 0)))],
            [new(10, PhysicsVector3.UnitX, 0), new(11, -PhysicsVector3.UnitX, -(S / 4 + S / 10000))], new(default, S), continuousBodies: [1]);
        RejectDynamics("ccd-many-impacts", corridor, () => corridor.Step(), "DYNAMICS_CCD_IMPACT_LIMIT");
        var massive = new RigidDynamicsWorld([new(GBody(1, RigidShape.Sphere, new(S, 0, 0), new(0, S, 0), mass: 16 * S, velocity: new(0, -32 * S, 0)))],
            [new(10, PhysicsVector3.UnitY, 0)], new(default, S));
        RejectDynamics("dynamics-leaving-impulse-bounds", massive, () => massive.Step(), "DYNAMICS_IMPULSE_BOUNDS");
        massive = new([new(GBody(1, RigidShape.Sphere, new(S / 8, 0, 0), new(S / 4, 0, 0), mass: 16 * S, velocity: new(-32 * S, 0, 0)))],
            [new(10, PhysicsVector3.UnitX, 0)], new(default, S), continuousBodies: [1]);
        RejectDynamics("ccd-leaving-impulse-bounds", massive, () => massive.Step(), "DYNAMICS_IMPULSE_BOUNDS");
        var empty = new RigidDynamicsWorld([]); Check("dynamics-empty-load", empty.Save().AsSpan().SequenceEqual(RigidDynamicsWorld.Load(empty.Save()).Save()));
    }
}
