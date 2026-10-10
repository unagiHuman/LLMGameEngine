using Engine.Core.Numerics.Prototypes;
using System.Numerics;

namespace Engine.Physics.Grains;

public readonly record struct RiceGrainState(PhysicsVector3 Position, PhysicsVector3 Axis,
    PhysicsVector3 Velocity, PhysicsVector3 AngularVelocity);
public readonly record struct RiceBowlPose(PhysicsVector3 Position, PhysicsQuaternion Orientation,
    PhysicsVector3 LinearVelocity, PhysicsVector3 AngularVelocity);
public readonly record struct RiceGrainStatistics(int Substeps, int Contacts, int CandidatePairs,
    long MaximumPairPenetrationRaw, long MaximumBowlPenetrationRaw, int EscapedGrains, int AirborneGrains,
    int PositionIterations = 2, int RetryCount = 0);

/// <summary>Explicit equal-capsule granular prototype. One unit is one centimetre, one Tick 1/64 second.
/// The prescribed open spherical bowl has infinite mass. No general rigid-world contract is changed.</summary>
public sealed partial class RiceGrainWorld
{
    public const string ContractId = "physics-rice-capsule-bowl-q16-v2-experimental";
    private const long S = GrainScalar.Scale, Radius = S / 10, Half = 3 * S / 20;
    private const long BowlRadius = 10 * S, BowlDepth = 3 * S, Cell = 3 * S / 5;
    private const long MaximumDepth = Radius / 4;
    public const long MaximumPenetrationRaw = (Fix64.Scale / 10) / 4;
    private readonly GrainScalar inverseAxial, inverseTransverse;
    private readonly GrainVector[] position, axis, velocity, momentum;
    private readonly GrainVector[] candidatePosition, candidateAxis, candidateVelocity, candidateMomentum, previousPosition, previousAxis;
    private readonly GrainGrid grid;
    private readonly (int A, int B)[] pairs = new (int, int)[65536];
    private static readonly long[] TossX = [0, -S / 2, -S, S / 2, S, S / 2, 0, 0, 0];
    private static readonly long[] TossY = [0, S / 2, 2 * S, 3 * S / 2, S, S / 2, 0, 0, 0];
    private static readonly long[] TossTilt = [0, -S / 20, -S / 10, -S / 20, S / 20, S / 20, 0, 0, 0];
    private int pairCount, contactCount;
    private readonly GrainVector[] pairOrigin;
    private long tossStart = -1;
    private bool stepping;
    public int Count => position.Length;
    public long Tick { get; private set; }
    public long RadiusRaw => Radius << 16;
    public long HalfSegmentRaw => Half << 16;
    public long BowlRadiusRaw => BowlRadius << 16;
    public long BowlDepthRaw => BowlDepth << 16;
    private GrainBowlPose acceptedBowl = new(default, S, 0, default, default);
    public RiceBowlPose Bowl => acceptedBowl.Export();
    public RiceGrainStatistics LastStatistics { get; private set; }
    public RiceGrainState[] Grains
    {
        get
        {
            var result = new RiceGrainState[Count];
            for (int i = 0; i < Count; i++) result[i] = new(position[i].Export(), axis[i].Export(), velocity[i].Export(), Response(momentum[i], axis[i]).Export());
            return result;
        }
    }

    public RiceGrainWorld(int count = 1000)
    {
        if (count is < 1 or > 1000) throw new RigidBodyException("RICE_COUNT");
        position = new GrainVector[count]; axis = new GrainVector[count]; velocity = new GrainVector[count]; momentum = new GrainVector[count];
        candidatePosition = new GrainVector[count]; candidateAxis = new GrainVector[count];
        candidateVelocity = new GrainVector[count]; candidateMomentum = new GrainVector[count];
        pairOrigin = new GrainVector[count]; previousPosition = new GrainVector[count]; previousAxis = new GrainVector[count]; grid = new(count, Cell);
        // The existing homogeneous capsule formula, evaluated once without the general-world authoring bounds.
        BigInteger r = Radius, h = Half, total = 3 * h + 2 * r;
        long iy = Rne(3 * h * 5 * r * r + 2 * r * 4 * r * r, 10 * total * S);
        long ix = Rne(3 * h * (15 * r * r + 20 * h * h) + 2 * r * (24 * r * r + 60 * h * h + 45 * h * r), 60 * total * S);
        inverseAxial = GrainScalar.One / F(iy); inverseTransverse = GrainScalar.One / F(ix);
        int placed = 0;
        for (int layer = 0; placed < count; layer++)
        for (int z = -5; z <= 5 && placed < count; z++)
        for (int x = -11; x <= 11 && placed < count; x++)
        {
            long px = x * 6 * S / 25, pz = z * 11 * S / 20;
            if (px * (Int128)px + pz * (Int128)pz > (Int128)3 * S * 3 * S) continue;
            position[placed] = new(px, (layer + 1) * 23 * S / 100 + 3 * S / 5, pz);
            axis[placed] = GrainVector.UnitZ; placed++;
        }
    }

    private static long Rne(BigInteger numerator, BigInteger denominator)
    {
        var q = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out var r);
        if (2 * r > denominator || 2 * r == denominator && !q.IsEven) q++;
        return checked((long)(numerator.Sign < 0 ? -q : q));
    }
    private static GrainScalar F(long raw) => GrainScalar.FromRaw(raw);
    private GrainVector Response(GrainVector impulse, GrainVector direction)
        => impulse * inverseTransverse + direction * (GrainVector.Dot(impulse, direction) * (inverseAxial - inverseTransverse));
    private static GrainVector Normalize(GrainVector value)
    {
        if (!value.TryNormalize(out var normalized)) throw new RigidBodyException("RICE_AXIS");
        return normalized;
    }

    public void Step(bool toss = false)
    {
        if (stepping) throw new RigidBodyException("RICE_REENTRANT");
        stepping = true;
        try
        {
            if (Tick > long.MaxValue / S - 64) throw new RigidBodyException("RICE_CLOCK");
            long proposedToss = toss && (tossStart < 0 || Tick - tossStart >= 32) ? Tick : tossStart;
            int substeps = SelectSubsteps(proposedToss);
            for (int retry = 0, iterations = 2; ; retry++, iterations *= 2)
            {
                position.CopyTo(candidatePosition, 0); axis.CopyTo(candidateAxis, 0);
                velocity.CopyTo(candidateVelocity, 0); momentum.CopyTo(candidateMomentum, 0);
                contactCount = 0; int maximumPairs = 0;
                GrainBowlPose pose = acceptedBowl;
                var dt = F(S / (64 * substeps));
                for (int part = 0; part < substeps; part++)
                {
                    GrainBowlPose startPose = PoseAt(Tick * S + part * S / substeps, proposedToss);
                    pose = PoseAt(Tick * S + (part + 1) * S / substeps, proposedToss);
                    var middle = PoseAt(Tick * S + (2 * part + 1) * S / (2 * substeps), proposedToss);
                    pose = pose with { LinearVelocity = (pose.Position - startPose.Position) / dt, AngularVelocity = middle.AngularVelocity };
                    candidatePosition.CopyTo(previousPosition, 0); candidateAxis.CopyTo(previousAxis, 0);
                    for (int i = 0; i < Count; i++)
                    {
                        candidateVelocity[i] += new GrainVector(0, -981 * S, 0) * dt;
                        candidatePosition[i] += candidateVelocity[i] * dt;
                        var omega = Response(candidateMomentum[i], candidateAxis[i]);
                        candidateAxis[i] = Normalize(candidateAxis[i] + GrainVector.Cross(omega, candidateAxis[i]) * dt);
                    }
                    BuildPairs(candidatePosition); maximumPairs = Math.Max(maximumPairs, pairCount);
                    for (int iteration = 0; iteration < iterations; iteration++)
                    {
                        if (PairMarginExhausted()) { BuildPairs(candidatePosition); maximumPairs = Math.Max(maximumPairs, pairCount); }
                        for (int p = 0; p < pairCount; p++) SolvePair(pairs[p].A, pairs[p].B);
                        for (int i = 0; i < Count; i++) SolveBowl(i, startPose, pose);
                    }
                }
                BuildPairs(candidatePosition); long maximumPair = 0, maximumBowl = 0;
                for (int p = 0; p < pairCount; p++)
                {
                    Closest(candidatePosition[pairs[p].A], candidateAxis[pairs[p].A], candidatePosition[pairs[p].B], candidateAxis[pairs[p].B], out var a, out var b);
                    maximumPair = Math.Max(maximumPair, 2 * Radius - (b - a).LengthRaw());
                }
                int escaped = 0, airborne = 0;

                for (int i = 0; i < Count; i++)
                {
                    Bound(candidatePosition[i], 64 * S, "RICE_POSITION"); Bound(candidateVelocity[i], 400 * S, "RICE_SPEED");
                    Bound(Response(candidateMomentum[i], candidateAxis[i]), 512 * S, "RICE_ANGULAR_SPEED");
                    if (Math.Abs(GrainVector.Dot(candidateAxis[i], candidateAxis[i]).Raw - S) > 4) throw new RigidBodyException("RICE_AXIS_NORM");
                    var local = pose.InverseRotate(candidatePosition[i] - pose.Position);
                    var direction = pose.InverseRotate(candidateAxis[i]) * F(Half);
                    long depth = Math.Max(InsideDepth(local + direction), InsideDepth(local - direction));
                    maximumBowl = Math.Max(maximumBowl, depth);
                    maximumBowl = Math.Max(maximumBowl, -4 * S - (candidatePosition[i].YRaw - Math.Abs(candidateAxis[i].YRaw * Half / S) - Radius));
                    if (local.YRaw > BowlDepth || candidateVelocity[i].YRaw > 5 * S && depth == 0) airborne++;
                    if (local.YRaw < BowlDepth && (local - new GrainVector(0, BowlRadius, 0)).LengthRaw() > BowlRadius + Radius) escaped++;
                }
                if (maximumPair > MaximumDepth || maximumBowl > MaximumDepth)
                {
                    if (iterations < 32) continue;
                    throw new RigidBodyException("RICE_CONTACT_RESIDUAL");
                }
                candidatePosition.CopyTo(position, 0); candidateAxis.CopyTo(axis, 0);
                candidateVelocity.CopyTo(velocity, 0); candidateMomentum.CopyTo(momentum, 0);
                tossStart = proposedToss; Tick = checked(Tick + 1); acceptedBowl = PoseAt(Tick * S, proposedToss);
                LastStatistics = new(substeps, contactCount, maximumPairs, maximumPair << 16, maximumBowl << 16, escaped, airborne, iterations, retry);
                break;
            }
        }
        finally { stepping = false; }
    }

    private int SelectSubsteps(long start)
    {
        long speed = 0;
        for (int i = 0; i < Count; i++)
            // Axial spin changes contact slip, but does not move this axisymmetric shape.
            // Only the centreline endpoint displacement belongs in the geometric sweep bound.
            speed = Math.Max(speed, velocity[i].LengthRaw() + (GrainVector.Cross(Response(momentum[i], axis[i]), axis[i]) * F(Half)).LengthRaw());
        var current = PoseAt(Tick * S, start); var next = PoseAt((Tick + 1) * S, start);
        speed += Math.Max(current.LinearVelocity.LengthRaw(), next.LinearVelocity.LengthRaw())
            + Math.Max((current.AngularVelocity * F(BowlRadius)).LengthRaw(), (next.AngularVelocity * F(BowlRadius)).LengthRaw()) + 16 * S;
        int steps = 4;
        while (steps < 32 && speed / (64 * steps) > Radius / 2) steps *= 2;
        if (speed / (64 * steps) > Radius) throw new RigidBodyException("RICE_SWEEP_SPEED");
        return steps;
    }

    private bool PairMarginExhausted()
    {
        for (int i = 0; i < Count; i++)
        {
            var delta = candidatePosition[i] - pairOrigin[i];
            if (checked(delta.XRaw * delta.XRaw + delta.YRaw * delta.YRaw + delta.ZRaw * delta.ZRaw) > (S / 20) * (S / 20)) return true;
        }
        return false;
    }

    private void BuildPairs(GrainVector[] positions)
    {
        grid.Build(positions); positions.CopyTo(pairOrigin, 0); pairCount = 0;
        long reach = Cell;
        for (int i = 0; i < Count; i++)
        {
            var cell = grid.CellOf(positions[i]);
            for (int dz = -1; dz <= 1; dz++) for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
            for (int j = grid.Head(cell.X + dx, cell.Y + dy, cell.Z + dz); j >= 0; j = grid.Next[j])
            {
                if (j <= i) continue;
                var delta = positions[j] - positions[i];
                if (Math.Abs(delta.XRaw) > reach || Math.Abs(delta.YRaw) > reach || Math.Abs(delta.ZRaw) > reach) continue;
                if (GrainVector.Dot(delta, delta).Raw > (F(reach) * F(reach)).Raw) continue;
                if (pairCount == pairs.Length) throw new RigidBodyException("RICE_PAIR_COUNT");
                pairs[pairCount++] = (i, j);
            }
        }
    }

    // Equal normalized axes make this bounded closest-segment solve independent of general BigInteger geometry.
    internal static void Closest(GrainVector pa, GrainVector aa, GrainVector pb, GrainVector ab,
        out GrainVector a, out GrainVector b)
    {
        var delta = pa - pb; var c = GrainVector.Dot(aa, ab);
        var d = GrainVector.Dot(aa, delta); var e = GrainVector.Dot(ab, delta);
        var denominator = GrainScalar.One - c * c;
        var s = denominator.Raw > 4 ? (c * e - d) / denominator : GrainScalar.Zero;
        s = F(Math.Clamp(s.Raw, -Half, Half)); var t = c * s + e;
        if (t.Raw < -Half) { t = F(-Half); s = F(Math.Clamp((c * t - d).Raw, -Half, Half)); }
        else if (t.Raw > Half) { t = F(Half); s = F(Math.Clamp((c * t - d).Raw, -Half, Half)); }
        a = pa + aa * s; b = pb + ab * t;
    }

    private void SolvePair(int a, int b)
    {
        Closest(candidatePosition[a], candidateAxis[a], candidatePosition[b], candidateAxis[b], out var pa, out var pb);
        var delta = pb - pa;
        if (GrainVector.Dot(delta, delta).Raw > (F(2 * Radius) * F(2 * Radius)).Raw) return;
        long length = delta.LengthRaw(), depth = 2 * Radius - length;
        var basis = Math.Abs(candidateAxis[a].XRaw) < S / 2 ? GrainVector.UnitX : GrainVector.UnitZ;
        var normal = length > 4 ? delta / F(length) : Normalize(GrainVector.Cross(candidateAxis[a], basis));
        var ra = pa + normal * F(Radius) - candidatePosition[a];
        var rb = pb - normal * F(Radius) - candidatePosition[b];
        Resolve(a, b, ra, rb, normal, default);
        if (depth > 0)
        {
            var shift = normal * F(depth / 2 + 1);
            candidatePosition[a] -= shift; candidatePosition[b] += shift;
        }
        contactCount++;
    }

    private void SolveBowl(int i, GrainBowlPose previous, GrainBowlPose pose)
    {
        for (int end = -1; end <= 1; end += 2)
        {
            var offset = candidateAxis[i] * F(end * Half);
            var point = candidatePosition[i] + offset; var local = pose.InverseRotate(point - pose.Position);
            var radial = local - new GrainVector(0, BowlRadius, 0);
            if (local.YRaw <= BowlDepth)
            {
                long length = radial.LengthRaw(), depth = length - (BowlRadius - Radius);
                var oldLocal = previous.InverseRotate(previousPosition[i] + previousAxis[i] * F(end * Half) - previous.Position);
                bool insideBefore = oldLocal.YRaw <= BowlDepth && (oldLocal - new GrainVector(0, BowlRadius, 0)).LengthRaw() <= BowlRadius;
                if (depth >= 0 && (length <= BowlRadius + 3 * Radius || insideBefore))
                {
                    var normal = pose.Rotate(radial / F(length));
                    var contactOffset = offset + normal * F(Radius);
                    var surfaceVelocity = pose.LinearVelocity + GrainVector.Cross(pose.AngularVelocity, point + normal * F(Radius) - pose.Position);
                    Resolve(i, -1, contactOffset, default, normal, surfaceVelocity);
                    candidatePosition[i] -= normal * F(depth + 1); contactCount++;
                }
            }
            // Catch real spills on a stationary tabletop, four centimetres below the bowl bottom.
            long floorDepth = -4 * S - (point.YRaw - Radius);
            if (floorDepth >= 0)
            {
                Resolve(i, -1, offset - GrainVector.UnitY * F(Radius), default, -GrainVector.UnitY, default);
                candidatePosition[i] += GrainVector.UnitY * F(floorDepth + 1); contactCount++;
            }
        }
    }

    private static long InsideDepth(GrainVector local)
    {
        if (local.YRaw > BowlDepth) return 0;
        long length = (local - new GrainVector(0, BowlRadius, 0)).LengthRaw();
        // Exterior grains have escaped through the opening and are not teleported back into the pan.
        return length > BowlRadius + 3 * Radius ? 0 : Math.Max(0, length - (BowlRadius - Radius));
    }

    private void Resolve(int a, int b, GrainVector ra, GrainVector rb, GrainVector normal, GrainVector wallVelocity)
    {
        var va = candidateVelocity[a] + GrainVector.Cross(Response(candidateMomentum[a], candidateAxis[a]), ra);
        var vb = b >= 0 ? candidateVelocity[b] + GrainVector.Cross(Response(candidateMomentum[b], candidateAxis[b]), rb) : wallVelocity;
        var relative = vb - va; var closing = GrainVector.Dot(relative, normal);
        if (closing.Raw >= 0) return;
        var ja = GrainVector.Cross(ra, normal); var responseA = Response(ja, candidateAxis[a]);
        var jb = GrainVector.Cross(rb, normal); var responseB = b >= 0 ? Response(jb, candidateAxis[b]) : default;
        var normalSquare = GrainVector.Dot(normal, normal);
        var k = F(b >= 0 ? 2 * S : S) * normalSquare + GrainVector.Dot(ja, responseA) + GrainVector.Dot(jb, responseB);
        var impulse = -closing / k; Apply(a, b, ra, rb, normal * impulse);
        va = candidateVelocity[a] + GrainVector.Cross(Response(candidateMomentum[a], candidateAxis[a]), ra);
        vb = b >= 0 ? candidateVelocity[b] + GrainVector.Cross(Response(candidateMomentum[b], candidateAxis[b]), rb) : wallVelocity;
        relative = vb - va;
        var tangent = relative - normal * (GrainVector.Dot(relative, normal) / normalSquare); long speed = tangent.LengthRaw();
        if (speed <= 1) return;
        var direction = tangent / F(speed); ja = GrainVector.Cross(ra, direction); jb = GrainVector.Cross(rb, direction);
        k = F(b >= 0 ? 2 * S : S) * GrainVector.Dot(direction, direction) + GrainVector.Dot(ja, Response(ja, candidateAxis[a]))
            + (b >= 0 ? GrainVector.Dot(jb, Response(jb, candidateAxis[b])) : GrainScalar.Zero);
        var friction = F(Math.Min((F(speed) / k).Raw, (impulse * F(3 * S / 10)).Raw));
        Apply(a, b, ra, rb, -direction * friction);
    }
    private void Apply(int a, int b, GrainVector ra, GrainVector rb, GrainVector impulse)
    {
        candidateVelocity[a] -= impulse; candidateMomentum[a] -= GrainVector.Cross(ra, impulse);
        if (b >= 0) { candidateVelocity[b] += impulse; candidateMomentum[b] += GrainVector.Cross(rb, impulse); }
    }
    private static void Bound(GrainVector value, long maximum, string diagnostic)
    {
        if (Math.Abs(value.XRaw) > maximum || Math.Abs(value.YRaw) > maximum || Math.Abs(value.ZRaw) > maximum) throw new RigidBodyException(diagnostic);
    }

    // Author keyframes, expressed exclusively as integer Tick fractions. Their derivative supplies contact speed.
    private static GrainBowlPose PoseAt(long clock, long start)
    {
        if (start < 0 || clock < start * S || clock >= (start + 32) * S) return new(default, S, 0, default, default);
        long t = clock - start * S; int segment = (int)(t / (4 * S));
        var x = TossX; var y = TossY; var tilt = TossTilt;
        var f = F((t - segment * 4 * S) / 4);
        long Interpolate(long a, long b) => checked(a + (F(b - a) * f).Raw);
        var v = new GrainVector((x[segment + 1] - x[segment]) * 16, (y[segment + 1] - y[segment]) * 16, 0);
        // q=(0,0,u,1)/sqrt(1+u²), angle rate=2*u'/(1+u²).
        long u = Interpolate(tilt[segment], tilt[segment + 1]);
        long omega = (F(32 * (tilt[segment + 1] - tilt[segment])) / (GrainScalar.One + F(u) * F(u))).Raw;
        var denominator = GrainScalar.One + F(u) * F(u);
        return new(new(Interpolate(x[segment], x[segment + 1]), Interpolate(y[segment], y[segment + 1]), 0),
            ((GrainScalar.One - F(u) * F(u)) / denominator).Raw, (F(2 * u) / denominator).Raw, v, new(0, 0, omega));
    }
}
