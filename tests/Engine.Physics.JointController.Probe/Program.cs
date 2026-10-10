// Scoped v18 acceptance probe. Numerical expectations are declared before execution.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Physics.JointController.Probe;

internal sealed record ProbeCheck(string Name, bool Passed);
internal sealed record ProbeFailure(string Case, string Detail);
internal sealed record Rejection(string Case, string Code, string Detail);
internal sealed record ProbeReport(int SchemaVersion, string Status, string Mode, string? SelectedCase, int ProcessId,
    string Runtime, string Architecture, string StartedUtc, double ElapsedMilliseconds, long AllocatedBytes,
    string Contract, string ExecutionContract, string? ResumeInputSha256, ProbeCheck[] Checks,
    ProbeFailure[] Failures, Rejection[] Rejections, bool CoverageComplete, string[] CoverageGaps, string Scope);
internal sealed record ContinuationReceipt(int Pid, string Runtime, string Mode, string Phase, long StartTick,
    long EndTick, int Ticks, string InputSha256, string FinalSha256, double ElapsedMilliseconds, int? ProducerPid);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ProbeReport))]
[JsonSerializable(typeof(ContinuationReceipt))]
internal partial class ProbeJson : JsonSerializerContext;

internal static partial class Program
{
    private const long S = Fix64.Scale, Skin = S / 4096, Radius = S / 8, ActorY = 3 * S / 8 + Skin;
    // Prior to execution: the existing 4096-raw normal oracle, unchanged for J01/J02/J03.
    private const long NormalOracleRaw = 4096;
    // Propagated error bound for mass<=4, speed near2: 32*4096 raw is above 4*2*4096.
    private const long EnergyOracleRaw = 32 * NormalOracleRaw;
    private const uint ActorId = 1, GroundId = 100, StaticAnchorId = 50, SensorId = 200;
    private static readonly List<ProbeCheck> checks = [];
    private static readonly List<ProbeFailure> failures = [];
    private static readonly List<Rejection> rejections = [];
    // Deliberate gaps are a failed completeness claim, not manufactured successful fixtures.
    private static readonly string[] coverageGaps = [
        "J09: a separately authored fixture that reaches exactly the existing 8-impact-batch limit is not present.",
        "J09: a separately authored fixture that reaches exactly the existing 12-velocity-iteration residual refusal is not present.",
        "J09: a separately authored fixture that reaches the cumulative JOINT_CCD_POSITION_PATH refusal is not present."
    ];
    private static string output = "";
    private static string Runtime => RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    private static string I(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string V(PhysicsVector3 value) => I(value.XRaw) + "," + I(value.YRaw) + "," + I(value.ZRaw);
    private static string Q(PhysicsQuaternion value) => I(value.XRaw) + "," + I(value.YRaw) + "," + I(value.ZRaw) + "," + I(value.WRaw);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static bool Near(long actual, long expected) => Int128.Abs((Int128)actual - expected) <= NormalOracleRaw;
    private static void Check(string name, bool passed)
    { checks.Add(new(name, passed)); if (!passed) throw new InvalidOperationException("Check failed: " + name); }
    private static void Equal(string name, byte[] expected, byte[] actual) => Check(name, expected.AsSpan().SequenceEqual(actual));
    private static void RunCase(string name, Action run)
    { try { run(); } catch (Exception error) { failures.Add(new(name, error.ToString())); Console.Error.WriteLine(name + ": " + error); } }
    private static string Reject(string name, Action run, params string[] codes)
    {
        string code = "none", detail = "";
        try { run(); } catch (RigidBodyException error) { code = error.Code; detail = error.Message; }
        rejections.Add(new(name, code, detail)); Check(name + "-named-refusal", codes.Contains(code, StringComparer.Ordinal)); return code;
    }
    private static void RejectHeld(string name, JointCapsuleControllerWorld owner, Action run, params string[] codes)
    {
        byte[] before = owner.Save(); long tick = owner.Tick; var state = owner.State; var input = owner.PendingInput;
        try { Reject(name, run, codes); }
        finally
        {
            var after = owner.Save(); File.WriteAllBytes(Path.Combine(output, name + ".before.bin"), before);
            File.WriteAllBytes(Path.Combine(output, name + ".after.bin"), after);
            Equal(name + "-full-save-held", before, after);
            Check(name + "-tick-state-input-held", owner.Tick == tick && owner.State == state && owner.PendingInput == input);
        }
    }
    private static ContactBody Shape(uint id, RigidGeometry geometry, PhysicsVector3 position, bool isStatic = false,
        long mass = S, PhysicsVector3 velocity = default, PhysicsVector3 angularMomentum = default)
        => RigidShapeMassProperties.CreateBody(id, mass, geometry, position, velocity,
            angularMomentum: angularMomentum, isStatic: isStatic);
    private static ContactBody Actor(long z = 0) => Shape(ActorId, RigidGeometry.Capsule(Radius, S / 4), new(0, ActorY, z), true);
    private static ContactBody Sphere(uint id, long x, long y = ActorY, long mass = S, long z = 0)
        => Shape(id, RigidGeometry.Sphere(Radius), new(x, y, z), mass: mass);
    private static JointDefinition Ball(uint id, uint a, uint b, PhysicsVector3 localA, PhysicsVector3 localB)
        => new(id, JointKind.BallSocket, a, b, localA, localB, default, default, default, default);
    private static JointDefinition Hinge(uint id, uint a, uint b, PhysicsVector3 localA, PhysicsVector3 localB,
        bool motor = false, long torque = 0, bool limit = false, long lower = -S / 8, long upper = S / 8)
        => new(id, JointKind.Hinge, a, b, localA, localB, PhysicsVector3.UnitY, PhysicsVector3.UnitY,
            PhysicsVector3.UnitX, PhysicsVector3.UnitX, lower, upper, motor ? S / 4 : 0, torque, limit, motor);
    private static RigidDynamicsWorld World(ContactBody[] bodies, JointDefinition[]? joints = null, DynamicsSettings? settings = null,
        SleepSettings? sleep = null, RigidCollisionConfiguration? collision = null, RigidPlane[]? planes = null,
        uint[]? continuous = null, uint[]? kinematic = null, bool manifold = true, RigidStaticMeshCollider[]? meshes = null)
        => new(bodies, planes ?? [new(GroundId, PhysicsVector3.UnitY, 0)], settings ?? new(default, 0, 0, true), joints,
            continuousBodies: continuous ?? bodies.Where(b => !b.IsStatic).Select(b => b.State.Definition.Id).ToArray(),
            sleep: sleep, meshes: meshes, collision: collision, kinematicBodies: kinematic ?? [ActorId], contactManifoldCcd: manifold);
    private static JointCapsuleControllerWorld Owner(string name, RigidDynamicsWorld world)
    {
        Equal(name + "-initial-numeric-canonical", world.Save(), RigidDynamicsWorld.Load(world.Save()).Save());
        var owner = new JointCapsuleControllerWorld(world, new(ActorId, Skin));
        File.WriteAllBytes(Path.Combine(output, name + ".initial.bin"), owner.Save()); return owner;
    }
    private static ContactBody Body(JointCapsuleControllerWorld owner, uint id) => owner.World.Bodies.Single(b => b.State.Definition.Id == id);
    private static bool Pair(DynamicsImpulseEvent e, uint a, uint b) => e.Contact.BodyA == Math.Min(a, b) && e.Contact.BodyB == Math.Max(a, b);
    private static JointCapsuleControllerStepResult Advance(JointCapsuleControllerWorld owner, PhysicsVector3 input)
    { owner.SetInput(new(input)); var result = owner.Step(); Budget("step-" + owner.Tick, owner); return result; }
    private static void Budget(string name, JointCapsuleControllerWorld owner)
    {
        var world = owner.World;
        Check(name + "-existing-contact-angular-budgets", world.Contacts.All(c => c.PenetrationRaw <= RigidContactWorld.MaximumResidualRaw)
            && world.Bodies.Where(b => !b.IsStatic).All(b => RigidContactSolver.AngularVelocity(b).LengthRaw() <= 16 * S));
        Check(name + "-existing-anchor-axis-budgets", world.JointDiagnostics.All(d => d.AnchorErrorRaw <= S / 1024 && d.AxisErrorRaw <= S / 1024));
        foreach (var joint in world.Joints)
        {
            var a = world.Bodies.Single(b => b.State.Definition.Id == joint.BodyA);
            var b = world.Bodies.Single(b => b.State.Definition.Id == joint.BodyB);
            // Independent point-velocity arithmetic is exact BigInteger RNE, not a solver call.
            var ra = Rotate(a.State.Orientation, joint.LocalAnchorA); var rb = Rotate(b.State.Orientation, joint.LocalAnchorB);
            var va = a.State.Velocity + Cross(RigidContactSolver.AngularVelocity(a), ra);
            var vb = b.State.Velocity + Cross(RigidContactSolver.AngularVelocity(b), rb);
            Check(name + "-joint-" + joint.Id + "-point-velocity-residual",
                Rne((BigInteger)CeilingLength(va - vb) * (S / 256), S) <= S / 4096);
            Check(name + "-joint-" + joint.Id + "-independent-anchor-residual",
                CeilingLength((b.State.Position + rb) - (a.State.Position + ra)) <= S / 1024);
            if (joint.LimitEnabled)
                Check(name + "-joint-" + joint.Id + "-existing-limit-budget",
                    RigidJointSolver.LimitViolationRaw(joint, world.JointDiagnostics.Single(d => d.JointId == joint.Id).AngleRaw) <= S / 512);
            var state = world.JointStates.Single(s => s.JointId == joint.Id);
            long cap = Rne((BigInteger)joint.MaximumMotorTorqueRaw * (S / 256), S);
            Check(name + "-joint-" + joint.Id + "-motor-substep-cap", Int128.Abs(state.MotorImpulseRaw) <= cap + 64);
        }
        Equal(name + "-full-canonical", owner.Save(), JointCapsuleControllerWorld.Load(owner.Save()).Save());
    }
    private static long Rne(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.Sign <= 0) throw new ArgumentOutOfRangeException(nameof(denominator));
        bool negative = numerator.Sign < 0; var q = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out var r);
        if (2 * r > denominator || 2 * r == denominator && !q.IsEven) q++;
        return checked((long)(negative ? -q : q));
    }
    private static long CeilingLength(PhysicsVector3 v)
    {
        BigInteger n = (BigInteger)v.XRaw * v.XRaw + (BigInteger)v.YRaw * v.YRaw + (BigInteger)v.ZRaw * v.ZRaw;
        if (n == 0) return 0; BigInteger root = n, next = (root + 1) / 2;
        while (next < root) { root = next; next = (root + n / root) / 2; }
        if (root * root != n) root++; return checked((long)root);
    }
    private static PhysicsVector3 Cross(PhysicsVector3 a, PhysicsVector3 b) => new(
        Rne((BigInteger)a.YRaw * b.ZRaw - (BigInteger)a.ZRaw * b.YRaw, S),
        Rne((BigInteger)a.ZRaw * b.XRaw - (BigInteger)a.XRaw * b.ZRaw, S),
        Rne((BigInteger)a.XRaw * b.YRaw - (BigInteger)a.YRaw * b.XRaw, S));
    private static PhysicsVector3 Rotate(PhysicsQuaternion q, PhysicsVector3 p)
    {
        BigInteger x = q.XRaw, y = q.YRaw, z = q.ZRaw, w = q.WRaw, ss = (BigInteger)S * S;
        long m11 = Rne(ss - 2 * (y * y + z * z), S), m12 = Rne(2 * (x * y - z * w), S), m13 = Rne(2 * (x * z + y * w), S);
        long m21 = Rne(2 * (x * y + z * w), S), m22 = Rne(ss - 2 * (x * x + z * z), S), m23 = Rne(2 * (y * z - x * w), S);
        long m31 = Rne(2 * (x * z - y * w), S), m32 = Rne(2 * (y * z + x * w), S), m33 = Rne(ss - 2 * (x * x + y * y), S);
        return new(Rne((BigInteger)m11 * p.XRaw + (BigInteger)m12 * p.YRaw + (BigInteger)m13 * p.ZRaw, S),
            Rne((BigInteger)m21 * p.XRaw + (BigInteger)m22 * p.YRaw + (BigInteger)m23 * p.ZRaw, S),
            Rne((BigInteger)m31 * p.XRaw + (BigInteger)m32 * p.YRaw + (BigInteger)m33 * p.ZRaw, S));
    }
    private static long KineticRaw(IEnumerable<ContactBody> bodies)
    {
        BigInteger numerator = 0;
        foreach (var b in bodies)
        {
            var v = b.State.Velocity;
            numerator += b.State.Definition.MassRaw * ((BigInteger)v.XRaw * v.XRaw + (BigInteger)v.YRaw * v.YRaw + (BigInteger)v.ZRaw * v.ZRaw);
        }
        return Rne(numerator, 2 * (BigInteger)S * S);
    }
    private static void ActorTarget(string name, JointCapsuleControllerWorld owner, PhysicsVector3 start, PhysicsVector3 input)
    {
        var actor = Body(owner, ActorId);
        Check(name + "-prescribed-exact-target", actor.State.Position == start + input && actor.State.Orientation == PhysicsQuaternion.Identity
            && actor.State.AngularMomentum == default && actor.State.Velocity == new PhysicsVector3(input.XRaw * 64, 0, input.ZRaw * 64));
    }
    private static void CollinearOracle(string name, JointCapsuleControllerWorld owner, JointCapsuleControllerStepResult result,
        uint[] ids, long expectedImpulse, long expectedEnergy)
    {
        long impulse = result.Dynamics.Events.Where(e => Pair(e, ActorId, ids[0])).Sum(e => e.NormalImpulseRaw);
        Check(name + "-real-continuous-actor-response", impulse > 0 && result.Dynamics.ContinuousImpactCount > 0);
        Check(name + "-independent-external-impulse", Near(impulse, expectedImpulse));
        foreach (uint id in ids)
        {
            var b = Body(owner, id);
            Check(name + "-body-" + id + "-independent-vx2", Near(b.State.Velocity.XRaw, 2 * S)
                && Near(b.State.Velocity.YRaw, 0) && Near(b.State.Velocity.ZRaw, 0));
            Check(name + "-body-" + id + "-independent-zero-spin", Near(b.State.AngularMomentum.XRaw, 0)
                && Near(b.State.AngularMomentum.YRaw, 0) && Near(b.State.AngularMomentum.ZRaw, 0));
        }
        Check(name + "-independent-inelastic-energy", Int128.Abs((Int128)KineticRaw(ids.Select(id => Body(owner, id))) - expectedEnergy) <= EnergyOracleRaw);
        ActorTarget(name, owner, new(0, ActorY, 0), new(S / 32, 0, 0)); Budget(name, owner);
    }
    private static RigidDynamicsWorld BallScene(long secondMass = 2 * S, SleepSettings? sleep = null)
    {
        long x = S / 4 + S / 128;
        return World([Actor(), Sphere(2, x), Sphere(3, x + S / 4, mass: secondMass)],
            [Ball(10, 2, 3, new(Radius, 0, 0), new(-Radius, 0, 0))], sleep: sleep);
    }
    private static void J01Control()
    {
        var scene = World([Actor(), Sphere(2, S / 4 + S / 128)]);
        var owner = Owner("J01", scene); var legacy = new DynamicCapsuleControllerWorld(scene, new(ActorId, Skin));
        using var raw = new RawTrace(output, "J01");
        for (int i = 0; i < 8; i++)
        {
            var input = new PhysicsVector3(i < 4 ? S / 32 : -S / 64, 0, 0);
            var result = Advance(owner, input); legacy.SetInput(new(input)); var other = legacy.Step(); raw.Record(owner, result);
            Equal("J01-tick-" + i + "-v16-physics-fullbytes", legacy.World.Save(), owner.World.Save());
            Check("J01-tick-" + i + "-v16-state-events-query", result.State.GroundId == other.State.GroundId
                && result.State.GroundNormal == other.State.GroundNormal && result.State.Displacement == other.State.Displacement
                && SameDynamics(result.Dynamics, other.Dynamics) && result.StaticHits.AsSpan().SequenceEqual(other.StaticHits));
            if (i == 0) CollinearOracle("J01", owner, result, [2], 2 * S, 2 * S);
        }
        Check("J01-separate-outer-contract", !owner.Save().AsSpan().SequenceEqual(legacy.Save()));
    }
    private static void J02Ball()
    {
        var owner = Owner("J02", BallScene()); var result = Advance(owner, new(S / 32, 0, 0));
        using (var raw = new RawTrace(output, "J02")) raw.Record(owner, result);
        CollinearOracle("J02", owner, result, [2, 3], 6 * S, 6 * S);
        Check("J02-joint-connected-pair-excluded", result.Dynamics.Events.All(e => !Pair(e, 2, 3))
            && owner.World.Contacts.All(c => (c.BodyA, c.BodyB) != (2u, 3u)));
    }
    private static void J03Closure()
    {
        long x = S / 4 + S / 128;
        var bodies = new[] { Actor(), Sphere(2, x), Sphere(3, x + S / 4), Sphere(4, x + S / 2 + 32), Sphere(5, x + 3 * S / 4 + 32) };
        var joints = new[] { Ball(10, 2, 3, new(Radius, 0, 0), new(-Radius, 0, 0)), Ball(11, 4, 5, new(Radius, 0, 0), new(-Radius, 0, 0)) };
        Check("J03-independent-positive-band-gap", bodies[3].State.Position.XRaw - bodies[2].State.Position.XRaw - S / 4 == 32);
        var owner = Owner("J03", World(bodies, joints)); var result = Advance(owner, new(S / 32, 0, 0));
        using (var raw = new RawTrace(output, "J03")) raw.Record(owner, result);
        CollinearOracle("J03", owner, result, [2, 3, 4, 5], 8 * S, 8 * S);
        Check("J03-rest-bridge-real-response", result.Dynamics.Events.Any(e => Pair(e, 3, 4) && e.NormalImpulseRaw > 0)
            && owner.World.JointDiagnostics.Length == 2 && Body(owner, 5).State.Velocity.XRaw > 0);
    }
    private static void J04StaticBridge()
    {
        long x = S / 4 + S / 1024;
        var fixedBody = Shape(StaticAnchorId, RigidGeometry.Sphere(Radius), new(2 * S, ActorY + 2 * S, 0), true);
        var d1 = Sphere(2, x); var d2 = Sphere(3, x + 4 * S);
        var owner = Owner("J04", World([Actor(), d1, d2, fixedBody], [
            Ball(10, 2, StaticAnchorId, new(0, S, 0), new(x - 2 * S, -S, 0)),
            Ball(11, 3, StaticAnchorId, new(0, S, 0), new(x + 2 * S, -S, 0))], sleep: new(QuietTicks: 2)));
        using var raw = new RawTrace(output, "J04");
        raw.Record(owner, Advance(owner, default)); raw.Record(owner, Advance(owner, default));
        var beforeBody = Body(owner, 3); var beforeJoint = owner.World.JointStates.Single(s => s.JointId == 11);
        Check("J04-unrelated-group-really-asleep", owner.World.SleepStates.Single(s => s.BodyId == 3).IsSleeping);
        var result = Advance(owner, new(S / 256, 0, 0)); raw.Record(owner, result);
        Check("J04-contacted-group-response", result.Dynamics.Events.Any(e => Pair(e, ActorId, 2) && e.NormalImpulseRaw > 0)
            && !owner.World.SleepStates.Single(s => s.BodyId == 2).IsSleeping);
        Check("J04-static-endpoint-is-not-bridge", Body(owner, 3) == beforeBody
            && owner.World.JointStates.Single(s => s.JointId == 11) == beforeJoint
            && owner.World.SleepStates.Single(s => s.BodyId == 3).IsSleeping
            && result.Dynamics.Events.All(e => e.Contact.BodyA != 3 && e.Contact.BodyB != 3));
    }
    private static RigidDynamicsWorld HingeScene(long actorZ = S / 8, bool motor = false, bool limit = false)
    {
        long x = S / 4 + S / 1024;
        var box = Shape(2, RigidGeometry.Box(new(Radius, Radius, S / 2)), new(x, ActorY, 0));
        var anchor = Shape(StaticAnchorId, RigidGeometry.Sphere(Radius), new(x - Radius, ActorY + S, 0), true);
        return World([Actor(actorZ), box, anchor], [Hinge(10, 2, StaticAnchorId, new(-Radius, 0, 0), new(0, -S, 0),
            motor, motor ? S / 64 : 0, limit)]);
    }
    private static void J05Hinge()
    {
        var scene = HingeScene(); var owner = Owner("J05", scene); var initial = Body(owner, 2);
        var result = Advance(owner, new(S / 256, 0, 0));
        using (var raw = new RawTrace(output, "J05")) raw.Record(owner, result);
        var impact = result.Dynamics.Events.Where(e => Pair(e, ActorId, 2) && e.NormalImpulseRaw > 0).ToArray();
        Check("J05-independent-positive-yaw-contact-witness", impact.Length > 0 && impact.Any(e => e.Continuous)
            && impact.All(e => e.Contact.Normal.XRaw > 0 && e.Contact.Point.ZRaw > initial.State.Position.ZRaw));
        Check("J05-real-hinge-yaw", Body(owner, 2).State.AngularMomentum.YRaw > 0
            && Body(owner, 2).State.Orientation != PhysicsQuaternion.Identity && Body(owner, 2).State.Position.ZRaw < 0);
        ActorTarget("J05", owner, new(0, ActorY, S / 8), new(S / 256, 0, 0)); Budget("J05", owner);
    }
    private static void J06MotorLimit()
    {
        const long torque = S / 64; long cap = Rne((BigInteger)torque * (S / 256), S);
        var box = Shape(2, RigidGeometry.Box(new(Radius, Radius, S / 2)), new(4 * S, ActorY, 0));
        var anchor = Shape(StaticAnchorId, RigidGeometry.Sphere(Radius), new(4 * S, ActorY + S, 0), true);
        // Definition A is the fixed endpoint, so positive relative motor speed gives dynamic +Y.
        var motor = Hinge(10, StaticAnchorId, 2, new(0, -S, 0), default, true, torque, true);
        var free = Owner("J06-free", World([Actor(), box, anchor], [motor]));
        var result = Advance(free, default); using (var raw = new RawTrace(output, "J06-free")) raw.Record(free, result);
        Check("J06-independent-four-substep-motor-work", Near(Body(free, 2).State.AngularMomentum.YRaw, 4 * cap)
            && Body(free, 2).State.Velocity == default && result.Dynamics.ContinuousImpactCount == 0);
        Check("J06-real-nonzero-capped-motor", free.World.JointStates.Single().MotorImpulseRaw > 0
            && free.World.JointStates.Single().MotorImpulseRaw <= cap + 64);
        var q = Body(free, 2).State.Orientation;
        Check("J06-independent-small-angle-inside-limit", q.XRaw == 0 && q.ZRaw == 0 && q.YRaw > 0 && q.WRaw > 0
            && 2 * (BigInteger)q.YRaw * S <= (BigInteger)(S / 8) * q.WRaw);
        var contact = Owner("J06-contact", HingeScene(motor: true, limit: true));
        var hit = Advance(contact, new(S / 256, 0, 0)); using (var raw = new RawTrace(output, "J06-contact")) raw.Record(contact, hit);
        Check("J06-motor-with-real-toi-contact", hit.Dynamics.ContinuousImpactCount > 0 && hit.Dynamics.Events.Any(e => Pair(e, 1, 2) && e.NormalImpulseRaw > 0));
        Check("J06-contact-cannot-increase-motor-cap", Int128.Abs(contact.World.JointStates.Single().MotorImpulseRaw) <= cap + 64);
        // Locked limit exercises a true bilateral angular boundary independently of a non-active interval.
        var lockedDefinition = motor with { LowerAngleRaw = 0, UpperAngleRaw = 0, MotorSpeedRaw = S / 4 };
        var locked = Owner("J06-locked", World([Actor(), box, anchor], [lockedDefinition]));
        var lockedResult = Advance(locked, default); using (var raw = new RawTrace(output, "J06-locked")) raw.Record(locked, lockedResult);
        Check("J06-locked-limit-real-reaction", locked.World.JointStates.Single().MotorImpulseRaw > 0
            && locked.World.JointStates.Single().LimitImpulseRaw < 0 && Body(locked, 2).State.AngularMomentum == default
            && Body(locked, 2).State.Orientation == PhysicsQuaternion.Identity);
        Budget("J06-locked", locked);
    }
    private static RigidDynamicsWorld WarmScene()
    {
        var lower = Sphere(2, 4 * S, Radius - 32); var upper = Sphere(3, 4 * S, 3 * Radius - 32, mass: 2 * S);
        var box = Shape(4, RigidGeometry.Box(new(Radius, Radius, Radius)), new(-4 * S, Radius - 32, 0));
        var sensor = Shape(SensorId, RigidGeometry.Box(new(Radius, S, S)), new(S / 2, ActorY, 0), true);
        return World([Actor(), lower, upper, box, sensor], [Ball(10, 2, 3, new(0, Radius, 0), new(0, -Radius, 0))],
            new(new(0, -8 * S, 0), 0, S / 2, true), new(QuietTicks: 16), new([new(SensorId, 1, uint.MaxValue, true)]));
    }
    private static bool Nonzero(JointState state) => state.LinearImpulse != default || state.AlignmentImpulse != default
        || state.LimitImpulseRaw != 0 || state.MotorImpulseRaw != 0;
    private static void J07SleepWarm()
    {
        var sleeper = Owner("J07-sleep", BallScene(sleep: new(QuietTicks: 2)));
        using (var raw = new RawTrace(output, "J07-sleep"))
        {
            raw.Record(sleeper, Advance(sleeper, default)); raw.Record(sleeper, Advance(sleeper, default));
            Check("J07-real-ball-island-sleep", sleeper.World.SleepStates.Where(s => s.BodyId is 2 or 3).All(s => s.IsSleeping));
            var result = Advance(sleeper, new(S / 32, 0, 0)); raw.Record(sleeper, result);
            Check("J07-real-impact-wakes-both-endpoints", sleeper.World.SleepStates.Where(s => s.BodyId is 2 or 3).All(s => !s.IsSleeping)
                && Body(sleeper, 3).State.Velocity.XRaw > 0 && result.Dynamics.Events.Any(e => Pair(e, 1, 2) && e.NormalImpulseRaw > 0));
        }
        var warm = Owner("J07-warm", WarmScene()); bool jointWarm = false, contactWarm = false, reused = false;
        using var warmRaw = new RawTrace(output, "J07-warm");
        for (int i = 0; i < 4; i++)
        {
            var result = Advance(warm, default); warmRaw.Record(warm, result);
            jointWarm |= warm.World.JointStates.Any(Nonzero); contactWarm |= warm.World.ContactCache.Any(c => c.NormalImpulseRaw > 0);
            reused |= result.Dynamics.WarmContactCount > 0;
        }
        Check("J07-real-joint-contact-warm-and-reuse", jointWarm && contactWarm && reused && warm.World.JointStates.Any(Nonzero));
        File.WriteAllBytes(Path.Combine(output, "J07-warm.checkpoint.bin"), warm.Save());
        for (int i = 0; i < 20; i++) warmRaw.Record(warm, Advance(warm, default));
        Check("J07-sleep-clears-joint-and-contact-warm", warm.World.SleepStates.Where(s => s.BodyId is 2 or 3).All(s => s.IsSleeping)
            && warm.World.JointStates.All(s => !Nonzero(s)) && warm.World.ContactCache.All(c => c.BodyA is not (2 or 3) && c.BodyB is not (2 or 3)));
    }
    private static void J08Filtering()
    {
        foreach (string mode in new[] { "mask", "disabled" })
        {
            var scene = BallScene(); var filter = mode == "mask" ? new RigidCollisionConfiguration([new(ActorId, 1, 1), new(2, 2, 2), new(3, 2, 2)])
                : new RigidCollisionConfiguration(disabledPairs: [new(ActorId, 2)]);
            var owner = Owner("J08-" + mode, World(scene.Bodies, scene.Joints, collision: filter));
            var original = new[] { Body(owner, 2), Body(owner, 3) }; var result = Advance(owner, new(S / 32, 0, 0));
            using (var raw = new RawTrace(output, "J08-" + mode)) raw.Record(owner, result);
            Check("J08-" + mode + "-joint-group-physical-response-excluded", result.Dynamics.Events.Length == 0
                && Body(owner, 2) == original[0] && Body(owner, 3) == original[1]);
        }
        var sensor = Sphere(SensorId, S / 4 + S / 128);
        var trigger = Owner("J08-trigger", World([Actor(), sensor], collision: new([new(SensorId, 1, uint.MaxValue, true)])));
        using var trace = new RawTrace(output, "J08-trigger");
        var enter = Advance(trigger, new(S / 32, 0, 0)); trace.Record(trigger, enter);
        var stay = Advance(trigger, default); trace.Record(trigger, stay);
        var exit = Advance(trigger, new(-S / 32, 0, 0)); trace.Record(trigger, exit);
        var pair = new TriggerPair(ActorId, SensorId);
        Check("J08-trigger-enter-stay-exit", enter.Dynamics.TriggerEvents.Any(e => e.Pair == pair && e.Kind == TriggerEventKind.Enter)
            && stay.Dynamics.TriggerEvents.Any(e => e.Pair == pair && e.Kind == TriggerEventKind.Stay)
            && exit.Dynamics.TriggerEvents.Any(e => e.Pair == pair && e.Kind == TriggerEventKind.Exit));
        Check("J08-trigger-is-not-response-constraint", enter.Dynamics.Events.Length == 0 && stay.Dynamics.Events.Length == 0
            && exit.Dynamics.Events.Length == 0 && Body(trigger, SensorId) == sensor);
    }
    private static void J09Refusals()
    {
        var normal = BallScene(); var body = normal.Bodies;
        Reject("J09-actor-joint-endpoint", () => _ = new JointCapsuleControllerWorld(World(body,
            [Ball(10, ActorId, 2, default, default)]), new(ActorId, Skin)), "JNTCTL_ACTOR_ENDPOINT");
        Reject("J09-trigger-joint-endpoint", () => _ = new JointCapsuleControllerWorld(World(body, normal.Joints,
            collision: new([new(2, 1, uint.MaxValue, true)])), new(ActorId, Skin)), "JNTCTL_TRIGGER_ENDPOINT");
        var fixedBodies = new[] { Actor(), Shape(2, RigidGeometry.Sphere(Radius), new(4 * S, ActorY, 0), true),
            Shape(3, RigidGeometry.Sphere(Radius), new(5 * S, ActorY, 0), true) };
        Reject("J09-staticstatic-base-joint-refusal", () => _ = World(fixedBodies, [Ball(10, 2, 3, default, default)]), "JOINT_BODY");
        Reject("J09-plane-is-not-body-endpoint", () => _ = World(body, [Ball(10, 2, GroundId, default, default)]), "DYNAMICS_JOINT_ID");
        var mesh = RigidStaticMesh.Cook([new(1, default, new(S, 0, 0), new(0, 0, S))]);
        Reject("J09-mesh-is-not-body-endpoint", () => _ = World(body, [Ball(10, 2, 101, default, default)],
            meshes: [new(101, mesh, new(10 * S, 0, 0))]), "DYNAMICS_JOINT_ID");
        var compound = RigidGeometry.Compound([new(1, RigidGeometry.Sphere(Radius), default, PhysicsQuaternion.Identity, S)]);
        Reject("J09-nonprimitive", () => _ = new JointCapsuleControllerWorld(World([Actor(), Shape(2, compound, new(4 * S, ActorY, 0))]), new(ActorId, Skin)), "JNTCTL_PRIMITIVE_PROFILE");
        var secondKinematic = World([Actor(), Shape(2, RigidGeometry.Sphere(Radius), new(4 * S, ActorY, 0), true),
            Sphere(3, 5 * S)], continuous: [3], kinematic: [1, 2]);
        Equal("J09-second-kinematic-general-canonical", secondKinematic.Save(), RigidDynamicsWorld.Load(secondKinematic.Save()).Save());
        Reject("J09-second-kinematic", () => _ = new JointCapsuleControllerWorld(secondKinematic, new(ActorId, Skin)), "JNTCTL_KINEMATIC_PROFILE");
        var finiteFloor = Shape(9, RigidGeometry.Box(new(S, Radius, S)), new(0, -Radius, 0), true);
        Reject("J09-finite-support", () => _ = new JointCapsuleControllerWorld(World([Actor(), finiteFloor], planes: []), new(ActorId, Skin)), "JNTCTL_FINITE_GROUND_UNSUPPORTED");
        Reject("J09-row-budget", () => _ = new JointCapsuleControllerWorld(World(body,
            Enumerable.Range(10, 11).Select(id => normal.Joints[0] with { Id = (uint)id }).ToArray()), new(ActorId, Skin)), "JNTCTL_JOINT_ROW_BUDGET");
        var rank = Owner("J09-rank", World(body, [normal.Joints[0], normal.Joints[0] with { Id = 11 }]));
        rank.SetInput(new(new(S / 32, 0, 0))); RejectHeld("J09-rank-metric", rank, () => _ = rank.Step(), "JOINT_CCD_METRIC");
        var crowded = new List<ContactBody> { Actor() };
        // Legal minimum-radius spheres form 32 exact resting links. The first
        // actor impact adds the 33rd row through dynamic contact closure.
        for (uint id = 2; id < 35; id++) crowded.Add(Sphere(id,
            2 * Radius + S / 128 + ((long)id - 2) * 2 * Radius));
        var crowdedWorld = World(crowded.ToArray());
        Check("J09-contact-fixture-32-resting-links", crowdedWorld.Contacts.Length == 32
            && crowdedWorld.Contacts.All(c => c.BodyA != ActorId && c.BodyB != ActorId && c.PenetrationRaw == 0));
        var contacts = Owner("J09-contacts", crowdedWorld); contacts.SetInput(new(new(S / 32, 0, 0)));
        RejectHeld("J09-contact-row-budget", contacts, () => _ = contacts.Step(), "JOINT_CCD_CONTACT_COUNT");
        var angular = Owner("J09-omega", HingeScene(S / 128)); angular.SetInput(new(new(S / 256, 0, 0)));
        RejectHeld("J09-angular-speed-budget", angular, () => _ = angular.Step(), "RIGID_ANGULAR_SPEED");
        var impulse = Owner("J09-impulse", HingeScene(S / 256)); impulse.SetInput(new(new(S / 256, 0, 0)));
        RejectHeld("J09-impulse-budget", impulse, () => _ = impulse.Step(), "DYNAMICS_IMPULSE_BOUNDS");
    }
    private static void OwnershipSnapshots()
    {
        var owner = Owner("ownership", BallScene()); owner.SetInput(new(new(S / 128, 0, 0))); var before = owner.Save();
        var escaped = owner.World; escaped.SetKinematicTargets([new(ActorId, new(S / 128, ActorY, 0), PhysicsQuaternion.Identity)]);
        var returned = owner.Save(); returned[0] ^= 1; Equal("ownership-getter-and-save-copy", before, owner.Save());
        var fork = owner.Fork(); fork.ClearInput(); _ = fork.Step(); Equal("ownership-fork-original-held", before, owner.Save());
        var resumed = JointCapsuleControllerWorld.Resume(owner.World, owner.Settings, owner.State, owner.PendingInput);
        Equal("ownership-resume-full-save", before, resumed.Save()); resumed.ClearInput(); Equal("ownership-resume-original-held", before, owner.Save());
        RejectHeld("ownership-jump", owner, () => owner.SetInput(new(default, true)), "JNTCTL_JUMP_UNSUPPORTED");
        RejectHeld("ownership-vertical", owner, () => owner.SetInput(new(new(0, 1, 0))), "JNTCTL_INPUT");
        RejectHeld("ownership-extreme", owner, () => owner.SetInput(new(new(long.MinValue, 0, 0))), "JNTCTL_INPUT");
        Check("snapshot-fixed-offset-public-crosscheck", before.AsSpan(0, 8).SequenceEqual("DYNJNT18"u8)
            && BinaryPrimitives.ReadUInt32LittleEndian(before.AsSpan(8)) == 18 && before[108] == 1
            && BinaryPrimitives.ReadUInt32LittleEndian(before.AsSpan(56)) == owner.State.GroundId
            && BinaryPrimitives.ReadInt64LittleEndian(before.AsSpan(68)) == owner.State.GroundNormal.YRaw);
        void Mutate(string name, Action<byte[]> edit, string code, bool rehash = true)
        {
            byte[] changed = before.ToArray(); edit(changed); if (rehash) Rehash(changed);
            File.WriteAllBytes(Path.Combine(output, name + ".candidate.bin"), changed);
            RejectHeld(name, owner, () => owner.Restore(changed), code);
            Reject(name + "-direct-load", () => _ = JointCapsuleControllerWorld.Load(changed), code);
        }
        Mutate("snapshot-hash", b => b[^1] ^= 1, "JNTCTL_SNAPSHOT_HASH", false);
        Mutate("snapshot-magic", b => b[0] ^= 1, "JNTCTL_SNAPSHOT_FORMAT");
        Mutate("snapshot-version", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), 16), "JNTCTL_SNAPSHOT_FORMAT");
        Mutate("snapshot-fingerprint", b => b[12] ^= 1, "JNTCTL_SNAPSHOT_FORMAT");
        Mutate("snapshot-input-flag", b => b[108] = 2, "JNTCTL_SNAPSHOT_FLAG");
        Mutate("snapshot-jump-flag", b => b[133] = 2, "JNTCTL_SNAPSHOT_FLAG");
        Mutate("snapshot-input-y", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(117), 1), "JNTCTL_INPUT");
        Mutate("snapshot-jump", b => b[133] = 1, "JNTCTL_JUMP_UNSUPPORTED");
        Mutate("snapshot-ground", b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(56), 999), "JNTCTL_STATE_GROUND");
        Mutate("snapshot-normal", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(68), 0), "JNTCTL_STATE");
        Mutate("snapshot-displacement", b => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(84), 1), "JNTCTL_STATE");
        Mutate("snapshot-length", b => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(134), int.MaxValue), "JNTCTL_SNAPSHOT_LENGTH");
        var baseWorld = BallScene();
        var triggerWorld = World(baseWorld.Bodies, baseWorld.Joints, collision: new([new(2, 1, uint.MaxValue, true)]));
        Equal("snapshot-semantic-trigger-general-world-canonical", triggerWorld.Save(), RigidDynamicsWorld.Load(triggerWorld.Save()).Save());
        byte[] replaced = ReplaceNested(before, triggerWorld.Save()); File.WriteAllBytes(Path.Combine(output, "snapshot-semantic-trigger.candidate.bin"), replaced);
        RejectHeld("snapshot-semantic-trigger", owner, () => owner.Restore(replaced), "JNTCTL_TRIGGER_ENDPOINT");
        Reject("snapshot-semantic-trigger-direct-load", () => _ = JointCapsuleControllerWorld.Load(replaced), "JNTCTL_TRIGGER_ENDPOINT");
        var foreign = Owner("snapshot-foreign", BallScene(secondMass: S));
        RejectHeld("snapshot-topology-restore", owner, () => owner.Restore(foreign.Save()), "DYNAMICS_SNAPSHOT_TOPOLOGY");
        var legacy = new DynamicCapsuleControllerWorld(World([Actor(), Sphere(2, 4 * S)]), new(ActorId, Skin));
        Reject("snapshot-v16-is-not-v18", () => _ = JointCapsuleControllerWorld.Load(legacy.Save()), "JNTCTL_SNAPSHOT_FORMAT");
        Equal("snapshot-all-refusals-held", before, owner.Save()); File.WriteAllBytes(Path.Combine(output, "snapshot.final.bin"), owner.Save());
    }
    private static void Rehash(byte[] bytes) => SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32)).CopyTo(bytes.AsSpan(bytes.Length - 32));
    private static byte[] ReplaceNested(byte[] original, byte[] nested)
    {
        int lengthOffset = original[108] == 1 ? 134 : 109, start = lengthOffset + 4;
        byte[] result = new byte[start + nested.Length + 32]; original.AsSpan(0, start).CopyTo(result);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(lengthOffset), nested.Length); nested.CopyTo(result.AsSpan(start)); Rehash(result); return result;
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
                default: throw new ArgumentException("Unknown/incomplete argument: " + args[i]);
            }
            if (directory is null || Path.Exists(directory) || resume is not null && selected is not null)
                throw new ArgumentException("Use --output <fresh> [--case <known> | --resume <pending.bin>].");
        }
        catch (ArgumentException error) { Console.Error.WriteLine(error.Message); return 2; }
        output = directory!; Directory.CreateDirectory(output); var started = DateTime.UtcNow; long allocations = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        var cases = new (string Name, Action Run)[] { ("J01", J01Control), ("J02", J02Ball), ("J03", J03Closure), ("J04", J04StaticBridge),
            ("J05", J05Hinge), ("J06", J06MotorLimit), ("J07", J07SleepWarm), ("J08", J08Filtering), ("J09", J09Refusals),
            ("ownership", OwnershipSnapshots), ("resume", ResumeProducer) };
        if (resume is not null) RunCase("consumer", () => ResumeConsumer(resume));
        else if (selected is not null && !cases.Any(c => c.Name == selected)) failures.Add(new("arguments", "Unknown case: " + selected));
        else foreach (var item in cases.Where(c => selected is null || c.Name == selected)) RunCase(item.Name, item.Run);
        watch.Stop();
        var report = new ProbeReport(1, failures.Count == 0 ? "passed" : "failed", resume is null ? "producer" : "consumer", selected,
            Environment.ProcessId, Runtime, RuntimeInformation.ProcessArchitecture.ToString(), started.ToString("O", CultureInfo.InvariantCulture),
            watch.Elapsed.TotalMilliseconds, GC.GetTotalAllocatedBytes(true) - allocations, JointCapsuleControllerWorld.ContractId,
            JointCapsuleControllerWorld.ExecutionContractId, resume is not null && File.Exists(resume) ? Hash(File.ReadAllBytes(resume)) : null,
            checks.ToArray(), failures.ToArray(), rejections.ToArray(), coverageGaps.Length == 0 && failures.Count == 0 && selected is null && resume is null,
            resume is null ? coverageGaps : [],
            "Initial numeric Joint18 fixtures only. Exact collinear independent impulse/velocity/energy expectations precede execution; existing solver budgets are unchanged. All canonical full owned/Physics state plus actual events/query/Joint diagnostics are raw. Coverage gaps remain explicit. No Session/ECS/Game/Lab/SDK/Console/GPU/general ragdoll/G5/performance certification; clocks and PID are JSON-only.");
        File.WriteAllBytes(Path.Combine(output, "report.json"), JsonSerializer.SerializeToUtf8Bytes(report, ProbeJson.Default.ProbeReport));
        return failures.Count == 0 ? 0 : 1;
    }
}
