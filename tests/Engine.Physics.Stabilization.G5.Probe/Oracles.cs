using System.Numerics;
using Engine.Physics;

namespace Engine.Physics.G5.Probe;

internal static class Oracle
{
    private const long S = NumericLane.S, Skin = NumericLane.Skin, Radius = NumericLane.Radius;
    internal static long Rne(BigInteger n, BigInteger d)
    {
        if (d.Sign <= 0) throw new ArgumentOutOfRangeException(nameof(d));
        bool negative = n.Sign < 0; var q = BigInteger.DivRem(BigInteger.Abs(n), d, out var r);
        if (2 * r > d || 2 * r == d && !q.IsEven) q++;
        return checked((long)(negative ? -q : q));
    }
    private static BigInteger FloorRoot(BigInteger n)
    {
        if (n.Sign < 0) throw new ArgumentOutOfRangeException(nameof(n));
        if (n <= 1) return n;
        BigInteger x = n, next = (x + 1) / 2;
        while (next < x) { x = next; next = (x + n / x) / 2; }
        return x;
    }
    internal static long RootNearest(BigInteger n)
    { var x = FloorRoot(n); if (n - x * x > x) x++; return checked((long)x); }
    private static long RootCeiling(BigInteger n)
    { var x = FloorRoot(n); if (x * x != n) x++; return checked((long)x); }
    private static long Ceil(BigInteger n, BigInteger d) => checked((long)((n + d - 1) / d));
    internal static long Length(PhysicsVector3 p) => RootCeiling((BigInteger)p.XRaw * p.XRaw + (BigInteger)p.YRaw * p.YRaw + (BigInteger)p.ZRaw * p.ZRaw);
    internal static PhysicsQuaternion NormalizeYaw(long y, long w)
    {
        long maximum = Math.Max(Math.Abs(y), Math.Abs(w));
        if (maximum == 0) throw new InvalidDataException("Zero oracle blend.");
        long sy = Rne((BigInteger)y * S, maximum), sw = Rne((BigInteger)w * S, maximum);
        long length = RootNearest((BigInteger)sy * sy + (BigInteger)sw * sw);
        y = Rne((BigInteger)sy * S, length); w = Rne((BigInteger)sw * S, length);
        return w < 0 || w == 0 && y < 0 ? new(0, -y, 0, -w) : new(0, y, 0, w);
    }
    internal static PhysicsQuaternion Sample(PhysicsQuaternion source, PhysicsQuaternion target, int k, int duration)
    {
        if (k < 0 || k > duration) throw new ArgumentOutOfRangeException(nameof(k));
        if (k == 0 || source == target) return source;
        if (k == duration) return target;
        long ty = target.YRaw, tw = target.WRaw;
        if ((BigInteger)source.YRaw * ty + (BigInteger)source.WRaw * tw < 0) { ty = -ty; tw = -tw; }
        return NormalizeYaw(Rne((BigInteger)(duration - k) * source.YRaw + (BigInteger)k * ty, duration),
            Rne((BigInteger)(duration - k) * source.WRaw + (BigInteger)k * tw, duration));
    }
    private static long[] Matrix(PhysicsQuaternion q)
    {
        BigInteger x = q.XRaw, y = q.YRaw, z = q.ZRaw, w = q.WRaw, ss = (BigInteger)S * S;
        return [Rne(ss - 2 * (y * y + z * z), S), Rne(2 * (x * y - z * w), S), Rne(2 * (x * z + y * w), S),
            Rne(2 * (x * y + z * w), S), Rne(ss - 2 * (x * x + z * z), S), Rne(2 * (y * z - x * w), S),
            Rne(2 * (x * z - y * w), S), Rne(2 * (y * z + x * w), S), Rne(ss - 2 * (x * x + y * y), S)];
    }
    internal static PhysicsVector3 Rotate(PhysicsQuaternion q, PhysicsVector3 p)
    {
        var m = Matrix(q);
        return new(Rne((BigInteger)m[0] * p.XRaw + (BigInteger)m[1] * p.YRaw + (BigInteger)m[2] * p.ZRaw, S),
            Rne((BigInteger)m[3] * p.XRaw + (BigInteger)m[4] * p.YRaw + (BigInteger)m[5] * p.ZRaw, S),
            Rne((BigInteger)m[6] * p.XRaw + (BigInteger)m[7] * p.YRaw + (BigInteger)m[8] * p.ZRaw, S));
    }
    internal static PhysicsVector3 YawPosition(PhysicsQuaternion q, PhysicsVector3 anchor)
    { var p = Rotate(q, anchor); return new(p.XRaw, Radius + Radius + S / 4 + Skin, p.ZRaw); }
    private static long Abs(long value) => checked((long)BigInteger.Abs(value));
    private static void Require(bool value, string detail) { if (!value) throw new InvalidDataException(detail); }

    internal static void Free(RigidDynamicsWorld world, uint seed, QualityLog quality)
    {
        long tick = world.Tick; BigInteger initialEnergyNumerator = 0, currentEnergyNumerator = 0;
        BigInteger[] initialMomentum = [0, 0, 0], momentum = [0, 0, 0];
        Require(world.Bodies.Length == 3 && world.Planes.Length == 0 && world.Joints.Length == 0 && world.Contacts.Length == 0, "Closed free scope changed.");
        foreach (var b in world.Bodies)
        {
            uint id = b.State.Definition.Id; long mass = checked((long)id * S);
            var start = NumericLane.InitialFreePosition(id); var v0 = NumericLane.InitialFreeVelocity(id, seed); var v = b.State.Velocity;
            var expected = new PhysicsVector3(checked(start.XRaw + tick * 4 * Rne(v0.XRaw, 256)),
                checked(start.YRaw + tick * 4 * Rne(v0.YRaw, 256)), checked(start.ZRaw + tick * 4 * Rne(v0.ZRaw, 256)));
            long error = Math.Max(Abs(b.State.Position.XRaw - expected.XRaw), Math.Max(Abs(b.State.Position.YRaw - expected.YRaw), Abs(b.State.Position.ZRaw - expected.ZRaw)));
            quality.FreePositionMaximumErrorRaw = Math.Max(quality.FreePositionMaximumErrorRaw, error);
            Require(error <= S / 4096 && b.State.Definition.MassRaw == mass && !b.IsStatic && !b.IsKinematic
                && b.State.AngularMomentum == default && b.State.Orientation == PhysicsQuaternion.Identity, "Independent free pose/mass/zero-spin oracle.");
            initialEnergyNumerator += mass * ((BigInteger)v0.XRaw * v0.XRaw + (BigInteger)v0.YRaw * v0.YRaw + (BigInteger)v0.ZRaw * v0.ZRaw);
            currentEnergyNumerator += mass * ((BigInteger)v.XRaw * v.XRaw + (BigInteger)v.YRaw * v.YRaw + (BigInteger)v.ZRaw * v.ZRaw);
            long[] a = [v0.XRaw, v0.YRaw, v0.ZRaw], c = [v.XRaw, v.YRaw, v.ZRaw];
            for (int i = 0; i < 3; i++) { initialMomentum[i] += (BigInteger)mass * a[i]; momentum[i] += (BigInteger)mass * c[i]; }
            Require(v == v0, "Closed free velocity must remain exact.");
        }
        for (int i = 0; i < 3; i++)
        {
            long error = Abs(Rne(momentum[i], S) - Rne(initialMomentum[i], S));
            quality.FreeMomentumMaximumErrorRaw = Math.Max(quality.FreeMomentumMaximumErrorRaw, error);
            Require(error <= S / 4096, "Independent total momentum oracle.");
        }
        long e0 = Rne(initialEnergyNumerator, 2 * (BigInteger)S * S), e = Rne(currentEnergyNumerator, 2 * (BigInteger)S * S);
        long tolerance = Math.Max(S / 1024, Ceil(BigInteger.Abs(e0), 1000));
        quality.ClosedFreeEnergyInitialRaw = e0; quality.ClosedFreeEnergyMaximumRaw = Math.Max(quality.ClosedFreeEnergyMaximumRaw, e);
        Require((BigInteger)e <= (BigInteger)e0 + tolerance, "Independent closed energy bound.");
    }
    internal static void Dynamics(DynamicsCapture capture, NumericLane lane, QualityLog quality)
    {
        var w = capture.World; var bodies = w.Bodies;
        foreach (var b in bodies)
        {
            Require(Abs(b.State.Position.XRaw) <= 32 * S && Abs(b.State.Position.YRaw) <= 32 * S && Abs(b.State.Position.ZRaw) <= 32 * S,
                "Fixture center exceeded frozen ±32m domain.");
            long norm = Rne((BigInteger)b.State.Orientation.XRaw * b.State.Orientation.XRaw + (BigInteger)b.State.Orientation.YRaw * b.State.Orientation.YRaw
                + (BigInteger)b.State.Orientation.ZRaw * b.State.Orientation.ZRaw + (BigInteger)b.State.Orientation.WRaw * b.State.Orientation.WRaw, S);
            Require(Abs(norm - S) <= 64, "Independent quaternion norm.");
        }
        foreach (var c in w.Contacts)
        { quality.ContactMaximumRaw = Math.Max(quality.ContactMaximumRaw, Math.Max(0, c.PenetrationRaw)); Require(c.PenetrationRaw <= S / 2048, "Declared contact residual."); }
        if (capture.Role != "free")
        {
            // Independent finite primitive-to-UnitY-plane support distances for this
            // exact fixture, including rounded affine Box Y extent. Triggers excluded.
            Require(w.Planes.Length == 1 && w.Planes[0] == new RigidPlane(NumericLane.PlaneId, PhysicsVector3.UnitY, 0), "Fixed support Plane.");
            foreach (var b in bodies.Where(b => !b.IsStatic))
            {
                var geometry = b.Geometry ?? throw new InvalidDataException("Primitive geometry missing.");
                long extent = geometry.ShapeKind switch {
                    RigidGeometryKind.Sphere => geometry.Dimensions.XRaw,
                    RigidGeometryKind.Box => BoxYExtent(b),
                    _ => throw new InvalidDataException("Unexpected supported dynamic shape.") };
                long depth = Math.Max(0, checked(extent - b.State.Position.YRaw));
                quality.IndependentPlaneMaximumRaw = Math.Max(quality.IndependentPlaneMaximumRaw, depth);
                Require(depth <= S / 2048, "Independent Plane penetration oracle.");
            }
        }
        foreach (var j in w.Joints)
        {
            var a = bodies.Single(b => b.State.Definition.Id == j.BodyA); var b = bodies.Single(b => b.State.Definition.Id == j.BodyB);
            Require(j.Kind == JointKind.BallSocket && !j.LimitEnabled && !j.MotorEnabled, "Initial G5 Ball-only Joint fixture.");
            long error = Length((b.State.Position + Rotate(b.State.Orientation, j.LocalAnchorB)) - (a.State.Position + Rotate(a.State.Orientation, j.LocalAnchorA)));
            quality.JointAnchorMaximumRaw = Math.Max(quality.JointAnchorMaximumRaw, error);
            Require(error <= S / 1024, "Independent Ball anchor oracle.");
            var d = w.JointDiagnostics.Single(d => d.JointId == j.Id);
            quality.JointAxisMaximumRaw = Math.Max(quality.JointAxisMaximumRaw, d.AxisErrorRaw);
            Require(d.AnchorErrorRaw <= S / 1024 && d.AxisErrorRaw == 0 && d.AngleRaw == 0, "Public Ball diagnostic residual.");
        }
        if (capture.Role == "free") return;
        if (w.ContactCache.Any(c => c.NormalImpulseRaw > 0 || c.TangentImpulse != default)) quality.ContactWarmTicks++;
        if (w.JointStates.Any(s => s.LinearImpulse != default || s.AlignmentImpulse != default || s.LimitImpulseRaw != 0 || s.MotorImpulseRaw != 0)) quality.JointWarmTicks++;
        var quiet = w.SleepStates.Single(s => s.BodyId == lane.QuietBoxId);
        if (quiet.QuietTicks > 0) quality.QuietBoxQuietTicks++;
        if (quiet.IsSleeping) quality.QuietBoxSleepingTicks++;
        if (lane.Id is "D16" or "J18")
        {
            var actor = bodies.Single(b => b.State.Definition.Id == NumericLane.ActorId);
            long expectedX = ControllerX(lane.Tick);
            Require(actor.State.Position == new PhysicsVector3(expectedX, 3 * S / 8 + Skin, 0) && actor.State.Orientation == PhysicsQuaternion.Identity,
                "Prescribed bounded Actor independent absolute input sum.");
            foreach (var sphere in bodies.Where(b => b.Geometry?.ShapeKind == RigidGeometryKind.Sphere && !b.IsStatic))
            {
                long nearestY = Math.Clamp(sphere.State.Position.YRaw, actor.State.Position.YRaw - S / 4, actor.State.Position.YRaw + S / 4);
                var delta = sphere.State.Position - new PhysicsVector3(actor.State.Position.XRaw, nearestY, actor.State.Position.ZRaw);
                // Ceiling length gives a conservative one-raw lower depth; require the
                // upper depth by using floor square root of the exact raw squared distance.
                long lengthFloor = checked((long)FloorRoot((BigInteger)delta.XRaw * delta.XRaw + (BigInteger)delta.YRaw * delta.YRaw + (BigInteger)delta.ZRaw * delta.ZRaw));
                long depth = Math.Max(0, checked(2 * Radius - lengthFloor));
                quality.IndependentActorSphereMaximumRaw = Math.Max(quality.IndependentActorSphereMaximumRaw, depth);
                Require(depth <= S / 2048, "Independent Capsule-segment Sphere penetration.");
            }
            long count = capture.Result.Events.Count(e => e.NormalImpulseRaw > 0 && e.Contact.BodyA == 1 && e.Contact.BodyB == NumericLane.ActorId);
            if (count > 0 && quality.FirstActorContactTick == 0) quality.FirstActorContactTick = lane.Tick;
            quality.ActorContactEvents += count;
            foreach (var e in capture.Result.TriggerEvents.Where(e => e.Pair == new TriggerPair(NumericLane.ActorId, NumericLane.SensorId)))
            { if (e.Kind == TriggerEventKind.Enter) quality.ActorSensorEnter++; if (e.Kind == TriggerEventKind.Exit) quality.ActorSensorExit++; }
        }
    }
    private static long BoxYExtent(ContactBody b)
    {
        var m = Matrix(b.State.Orientation); var d = b.Geometry!.Dimensions;
        return Rne((BigInteger)Abs(m[3]) * d.XRaw + (BigInteger)Abs(m[4]) * d.YRaw + (BigInteger)Abs(m[5]) * d.ZRaw, S);
    }
    private static long ControllerX(long tick)
    {
        if (tick == 0) return 0;
        // Tick 1 uses S/32; later ticks correspond to pre-Step absolute clocks 1..tick-1.
        long n = tick - 1, cycles = n / 128, rem = n % 128;
        _ = cycles; // Each complete period over clocks 1..128 sums to zero.
        long positive = Math.Min(rem, 63), negative = Math.Max(0, Math.Min(rem - 63, 64));
        return checked(S / 32 + (positive - negative) * (S / 128));
    }
    internal static void Yaw(NumericLane lane, YawBoxCarryStepResult result, QualityLog quality)
    {
        var y = lane.Yaw!; long segment = (lane.Tick - 1) / 64; int k = checked((int)((lane.Tick - 1) % 64 + 1));
        var source = segment == 0 ? PhysicsQuaternion.Identity : NumericLane.YawTarget(segment - 1, lane.Seed);
        var target = NumericLane.YawTarget(segment, lane.Seed); var q = Sample(source, target, k, 64);
        var anchor = NumericLane.YawAnchor(lane.Seed); var expectedPosition = YawPosition(q, anchor);
        var priorPosition = YawPosition(Sample(source, target, k - 1, 64), anchor); var state = y.State;
        Require(y.Tick == lane.Tick && y.PendingTarget is null && y.Plan == new YawBoxCarryPlan(source, target, segment * 64, 64), "Independent absolute plan/clock.");
        Require(state.FloorOrientation == q && state.ActorPosition == expectedPosition && state.Carry == expectedPosition - priorPosition
            && state.GroundId == NumericLane.PlaneId && state.GroundNormal == PhysicsVector3.UnitY && result.Tick == lane.Tick && result.State == state,
            "Independent yaw sampler/forward position/Carry/complete result.");
        long norm = Rne((BigInteger)q.YRaw * q.YRaw + (BigInteger)q.WRaw * q.WRaw, S); Require(Abs(norm - S) <= 8, "Independent yaw norm8.");
        var m = Matrix(q); BigInteger scale2 = (BigInteger)m[0] * m[0] + (BigInteger)m[2] * m[2];
        Require(scale2 >= (BigInteger)(S - 20) * (S - 20) && scale2 <= (BigInteger)(S + 20) * (S + 20), "Independent yaw matrix guard20.");
        long margin = Ceil((BigInteger)(Radius + Skin + 1) * S, S - 20) + 1;
        Require(2 * S - Abs(anchor.XRaw) >= margin && 2 * S - Abs(anchor.ZRaw) >= margin, "Independent finite support margin.");
        long ra = Ceil((BigInteger)(S + 20) * RootCeiling((BigInteger)anchor.XRaw * anchor.XRaw + (BigInteger)anchor.ZRaw * anchor.ZRaw), S) + 1 + Radius + Skin;
        long rf = Ceil((BigInteger)(S + 20) * RootCeiling(8 * (BigInteger)S * S), S) + Skin;
        long ah = S / 4 + Radius + Skin, fh = Radius + Skin;
        Require(y.ActorOrbitBounds == new PhysicsAabb(new(-ra, expectedPosition.YRaw - ah, -ra), new(ra, expectedPosition.YRaw + ah, ra))
            && y.FloorOrbitBounds == new PhysicsAabb(new(-rf, -fh, -rf), new(rf, fh, rf)), "Independent whole-orbit finite enclosures.");
        var query = y.QueryWorld; var actor = query.Bodies.Single(b => b.State.Definition.Id == NumericLane.ActorId);
        var floor = query.Bodies.Single(b => b.State.Definition.Id == NumericLane.PlaneId);
        Require(query.Tick == 0 && actor.State.Position == expectedPosition && floor.State.Position == default && floor.State.Orientation == q
            && query.Bodies.All(b => b.IsStatic && !b.IsKinematic && b.State.Velocity == default && b.State.AngularMomentum == default), "All-static Query Tick0.");
        var hits = query.Raycast(expectedPosition - new PhysicsVector3(0, S / 4 + Radius, 0), -PhysicsVector3.UnitY, Skin + 1,
            new(1, uint.MaxValue, NumericLane.ActorId, false));
        Require(hits.Length == 1 && hits[0].TargetId == NumericLane.PlaneId && hits[0].DistanceRaw == Skin && hits[0].Normal == PhysicsVector3.UnitY
            && !hits[0].StartedInside && !hits[0].ProximityBand && hits.AsSpan().SequenceEqual(result.SupportHits)
            && query.Overlap(actor, new(1, uint.MaxValue, NumericLane.ActorId, false)).Length == 0
            && query.Overlap(floor, new(1, uint.MaxValue, NumericLane.PlaneId, false)).Length == 0, "Exact support/query clearances.");
        quality.YawExactTicks++; if (source == target) quality.YawConstantRawTicks++; if (k == 64) quality.YawTerminalTicks++;
        if ((BigInteger)source.YRaw * target.YRaw + (BigInteger)source.WRaw * target.WRaw < 0) quality.YawSignedShortestTicks++;
    }
}

internal sealed class QualityLog
{
    public long FreePositionMaximumErrorRaw { get; set; }
    public long FreeMomentumMaximumErrorRaw { get; set; }
    public long ClosedFreeEnergyInitialRaw { get; set; }
    public long ClosedFreeEnergyMaximumRaw { get; set; }
    public long ContactMaximumRaw { get; set; }
    public long IndependentPlaneMaximumRaw { get; set; }
    public long IndependentActorSphereMaximumRaw { get; set; }
    public long JointAnchorMaximumRaw { get; set; }
    public long JointAxisMaximumRaw { get; set; }
    public long FirstActorContactTick { get; set; }
    public long ActorContactEvents { get; set; }
    public long ContactWarmTicks { get; set; }
    public long JointWarmTicks { get; set; }
    public long QuietBoxQuietTicks { get; set; }
    public long QuietBoxSleepingTicks { get; set; }
    public long ActorSensorEnter { get; set; }
    public long ActorSensorExit { get; set; }
    public long YawExactTicks { get; set; }
    public long YawConstantRawTicks { get; set; }
    public long YawSignedShortestTicks { get; set; }
    public long YawTerminalTicks { get; set; }
}
