using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>
/// A bounded-distance candidate. StartedOverlap describes the initial rounded
/// support-hull/finite-feature/plane predicate, not exact mathematical overlap.
/// Every candidate has ProximityBand=true. LowerFraction..Fraction brackets a
/// sampled numerical overlap predicate only; it is not a physical first-TOI proof.
/// </summary>
public readonly record struct ShapeSweepHit(uint BodyA, uint BodyB, uint ChildA, uint ChildB, ulong FeatureId,
    long FractionRaw, long LowerFractionRaw, PhysicsVector3 Point, PhysicsVector3 Normal,
    bool StartedOverlap, bool ProximityBand)
{
    public uint TargetId => BodyB;
}

/// <summary>
/// Bounded convex-leaf continuous queries. Translation and normalized Euler
/// rotation match one World PoseDrift segment with its starting world omega.
/// Compound queries enumerate owned primitive children, not their convex hull.
/// A ProximityBand result certifies distance, not an exact first-impact time.
/// </summary>
public static partial class RigidShapeSweep
{
    public const string ContractId = "physics-shape-gjk64-ca64-bisect32-guard1024-band4096-qnorm8-numericalpredicate-certifiedexit-v3";
    public const int MaximumDistanceIterations = 64, MaximumAdvanceIterations = 64, MaximumBisectionIterations = 32;
    public const long ContactBandRaw = 4096, FractionBracketRaw = 4096, DistanceGuardRaw = 1024, DistanceIntervalRaw = 3072;
    private const long S = Fix64.Scale, H = S / 256;
    private readonly record struct Leaf(uint Id, RigidGeometryKind Kind, PhysicsVector3 Dimensions, PhysicsVector3 LocalPosition, PhysicsQuaternion LocalOrientation, RigidConvexHull? Hull = null);
    private readonly record struct Placed(Leaf Leaf, PhysicsVector3 Position, PhysicsQuaternion Orientation, PhysicsVector3 RootPosition, PhysicsVector3 Velocity, PhysicsVector3 Omega);
    private readonly record struct SupportPoint(PhysicsVector3 Point, uint Feature);
    private readonly record struct Vertex(PhysicsVector3 A, PhysicsVector3 B, uint FeatureA, uint FeatureB)
    { internal PhysicsVector3 Difference => A - B; }
    private readonly record struct Distance(long Lower, long Upper, PhysicsVector3 A, PhysicsVector3 B, PhysicsVector3 Normal, ulong Feature, bool Inside);
    private sealed record Closest(BigInteger[] Weights, BigInteger Denominator, BigInteger SquareNumerator, PhysicsVector3 Point, PhysicsVector3 A, PhysicsVector3 B, ulong Feature);
    private readonly record struct Ratio(BigInteger N, BigInteger D) : IComparable<Ratio>
    {
        internal static Ratio Zero => new(0,1);
        internal static Ratio One => new(1,1);
        internal static Ratio Make(BigInteger n,BigInteger d)
        {
            if(d.Sign<0){n=-n;d=-d;}if(d.IsZero)throw new DivideByZeroException();
            var gcd=BigInteger.GreatestCommonDivisor(BigInteger.Abs(n),d);return new(n/gcd,d/gcd);
        }
        public int CompareTo(Ratio other)=>(N*other.D).CompareTo(other.N*D);
        internal Ratio Clamp()=>N.Sign<0?Zero:N>D?One:this;
        internal uint Feature=>N.IsZero?0u:N==D?1u:2u;
        internal static Ratio Midpoint(Ratio a,Ratio b)=>Make(a.N*b.D+b.N*a.D,2*a.D*b.D);
    }
    private sealed class Motion
    {
        internal readonly ContactBody Body;
        internal readonly PhysicsVector3 Omega;
        internal readonly Leaf[] Leaves;
        internal readonly long Radius;
        internal Motion(ContactBody body)
        {
            RigidContactSolver.Validate(body);
            if ((!body.IsStatic || body.IsKinematic) && Int128.Abs((Int128)Norm(body.State.Orientation) - S) > 8) throw new RigidBodyException("SHAPE_SWEEP_UNIT_INPUT");
            Body = body; Omega = RigidContactSolver.AngularVelocity(body); Leaves = ReadLeaves(body);
            Radius = body.Geometry is { ShapeKind: RigidGeometryKind.Compound } compound
                ? compound.Children.Max(c => checked(RigidShapeGeometry.LengthCeiling(c.LocalPosition) + LeafRadius(c.Geometry.ShapeKind, c.Geometry.Dimensions,c.Geometry.Hull)))
                : body.State.Definition.Shape switch
            { RigidShape.ConvexHull => body.Geometry!.Hull!.RadiusRaw, RigidShape.Sphere => body.State.Definition.Dimensions.XRaw, RigidShape.Capsule => checked(body.State.Definition.Dimensions.XRaw + body.State.Definition.Dimensions.YRaw),
                _ => RigidShapeGeometry.LengthCeiling(body.State.Definition.Dimensions) };
        }
        internal ContactBody At(long time)
        {
            if (time == 0 || Body.IsStatic && !Body.IsKinematic) return Body;
            var state = Body.State; var h = Fix64.FromRaw(time);
            if(Body.IsKinematic && Body.KinematicYawRateRaw==0 && Body.KinematicAngularVelocity==default)return Body with { State=state with { Position=state.Position+state.Velocity*h } };
            var derivative = new PhysicsQuaternion(Omega.XRaw, Omega.YRaw, Omega.ZRaw, 0) * state.Orientation;
            var q = state.Orientation + derivative * (h / Fix64.FromInt64(2));
            if (!q.TryNormalize(out q)) throw new RigidBodyException("SHAPE_SWEEP_ORIENTATION");
            return Body with { State = state with { Position = state.Position + state.Velocity * h, Orientation = q.Canonicalize() } };
        }
        internal Placed Place(Leaf leaf, long time)
        {
            var state = At(time).State; var q = state.Orientation;
            if (Body.Geometry is { ShapeKind: RigidGeometryKind.Compound })
            {
                q *= leaf.LocalOrientation; if (!q.TryNormalize(out q)) throw new RigidBodyException("SHAPE_SWEEP_ORIENTATION"); q = q.Canonicalize();
            }
            return new(leaf, state.Position + state.Orientation.Rotate(leaf.LocalPosition), q, state.Position, Body.IsStatic && !Body.IsKinematic ? default : state.Velocity, Omega);
        }
    }

    public static ContactBody PoseAt(ContactBody body, long durationRaw, long fractionRaw)
    {
        Duration(durationRaw);
        if (fractionRaw < 0 || fractionRaw > S) throw new RigidBodyException("SHAPE_SWEEP_FRACTION");
        return new Motion(body).At((Fix64.FromRaw(durationRaw) * Fix64.FromRaw(fractionRaw)).Raw);
    }
    internal static bool JointSupportRotates(ContactBody body)=>RotationSpeed(new Motion(body),true)!=0;
    public static ShapeSweepHit? Between(ContactBody first, ContactBody second, long durationRaw)
    {
        ShapeSweepHit? best = null;
        foreach (var hit in BetweenCandidates(first, second, durationRaw)) if (Earlier(hit, best)) best = hit;
        return best;
    }
    /// <summary>One candidate per owned leaf pair, sorted by time and stable child/feature keys.</summary>
    public static ShapeSweepHit[] BetweenCandidates(ContactBody first, ContactBody second, long durationRaw)
        => BetweenCandidatesCore(first,second,durationRaw,false);
    internal static ShapeSweepHit[] BetweenJointCandidates(ContactBody first,ContactBody second,long durationRaw)
        => BetweenCandidatesCore(first,second,durationRaw,true);
    internal static ShapeSweepHit[] BetweenManifoldCandidates(ContactBody first,ContactBody second,long durationRaw)
        => BetweenCandidatesCore(first,second,durationRaw,true,true);
    internal static ShapeSweepHit[] BetweenControllerCandidates(ContactBody first,ContactBody second,long durationRaw)
        => BetweenCandidatesCore(first,second,durationRaw,true,true,true);
    internal static ShapeSweepHit[] BetweenStabilizedCandidates(ContactBody first,ContactBody second,long durationRaw,bool controllerRest)
        => BetweenCandidatesCore(first,second,durationRaw,true,true,controllerRest,true);
    private static ShapeSweepHit[] BetweenCandidatesCore(ContactBody first,ContactBody second,long durationRaw,bool boundedRest,bool manifoldRest=false,bool controllerRest=false,bool stabilizationProfile=false)
    {
        bool coupled = first.CoupledControllerContext && second.CoupledControllerContext;
        Duration(durationRaw); var a = new Motion(first); var b = new Motion(second);
        if (first.State.Definition.Id == second.State.Definition.Id) throw new RigidBodyException("SHAPE_SWEEP_ID");
        long speed = Speed(a, b,boundedRest); var hits = new List<ShapeSweepHit>();
        foreach (var la in a.Leaves) foreach (var lb in b.Leaves)
        {
            Distance Sample(long time, long remaining)
            {
                try { return ConvexDistance(a.Place(la, time), b.Place(lb, time), Travel(speed, remaining), controllerRest && coupled); }
                catch (RigidBodyException ex) { throw new RigidBodyException(ex.Code, $"body={first.State.Definition.Id}/{second.State.Definition.Id};child={la.Id}/{lb.Id};time={time};remaining={remaining};{ex.Message}"); }
            }
            long InitialDepth() => RigidShapeCollision.Between(first, second).Where(c =>
                first.State.Definition.Id < second.State.Definition.Id ? c.ChildA == la.Id && c.ChildB == lb.Id : c.ChildB == la.Id && c.ChildA == lb.Id)
                .Select(c => c.PenetrationRaw).DefaultIfEmpty(0).Max();
            var hit = Advance(a, b, la, lb, durationRaw, speed, Sample, InitialDepth,boundedRest,
                projectedSpeed: controllerRest ? (_,_,normal) => ControllerProjectedSpeed(a,b,normal) : null,
                controllerProfile: controllerRest,
                certifiedFaceRest: manifoldRest ? () => CertifiedFaceRest(a,b,la,lb,null,durationRaw)
                    || controllerRest && CertifiedFixedSupportRest(a,b,la,lb,null,Sample(0,durationRaw).Normal,durationRaw) : null,
                initialFaceImpact: manifoldRest ? started => InitialFaceImpact(a,b,la,lb,null,started,controllerRest) : null,
                controllerBandRecovery: controllerRest || stabilizationProfile ? started =>
                {
                    ShapeSweepHit? continuation = null;
                    bool proved = controllerRest && TryControllerYawBoxRecovery(a,b,la,lb,durationRaw,started,Sample,InitialDepth,out continuation);
                    if (coupled && !proved) proved=TryCoupledCapsuleBoxRecovery(a,b,la,lb,durationRaw,started,Sample,InitialDepth,out continuation);
                    if ((stabilizationProfile || coupled) && !proved) proved=TryControllerSphereBoxSeparatedRecovery(a,b,la,lb,durationRaw,started,Sample,InitialDepth,out continuation);
                    return(proved,continuation);
                } : null, stabilizationProfile: stabilizationProfile || coupled);
            if (hit is { } value) hits.Add(value);
        }
        return Ordered(hits);
    }
    public static ShapeSweepHit? AgainstPlane(ContactBody body, RigidPlane plane, long durationRaw)
    {
        ShapeSweepHit? best = null;
        foreach (var hit in AgainstPlaneCandidates(body, plane, durationRaw)) if (Earlier(hit, best)) best = hit;
        return best;
    }
    /// <summary>One candidate per primitive child; the plane is always BodyB.</summary>
    public static ShapeSweepHit[] AgainstPlaneCandidates(ContactBody body, RigidPlane plane, long durationRaw)
        => AgainstPlaneCandidatesCore(body,plane,durationRaw,false);
    internal static ShapeSweepHit[] AgainstPlaneJointCandidates(ContactBody body,RigidPlane plane,long durationRaw)
        => AgainstPlaneCandidatesCore(body,plane,durationRaw,true);
    internal static ShapeSweepHit[] AgainstPlaneManifoldCandidates(ContactBody body,RigidPlane plane,long durationRaw)
        => AgainstPlaneCandidatesCore(body,plane,durationRaw,true,true);
    internal static ShapeSweepHit[] AgainstPlaneControllerCandidates(ContactBody body,RigidPlane plane,long durationRaw)
        => AgainstPlaneCandidatesCore(body,plane,durationRaw,true,true,true);
    internal static ShapeSweepHit[] AgainstPlaneStabilizedCandidates(ContactBody body,RigidPlane plane,long durationRaw,bool controllerRest)
        => AgainstPlaneCandidatesCore(body,plane,durationRaw,true,true,controllerRest,true);
    private static ShapeSweepHit[] AgainstPlaneCandidatesCore(ContactBody body,RigidPlane plane,long durationRaw,bool boundedRest,bool manifoldRest=false,bool controllerRest=false,bool stabilizationProfile=false)
    {
        Duration(durationRaw); var a = new Motion(body); RigidCollision.ValidatePlane(plane);
        if (body.State.Definition.Id == plane.Id) throw new RigidBodyException("SHAPE_SWEEP_ID");
        var n = Unit(plane.Normal); long offset = (Fix64.FromRaw(plane.OffsetRaw) / plane.Normal.Length()).Raw;
        long speed = Speed(a, null,boundedRest); var hits = new List<ShapeSweepHit>();
        foreach (var leaf in a.Leaves)
        {
            Distance Sample(long time, long remaining)
            {
                var placed = a.Place(leaf, time); var support = Support(placed, -n); long gap = checked(PhysicsVector3.Dot(n, support.Point).Raw - offset);
                var witness = support.Point - n * Fix64.FromRaw(gap);
                return new(Math.Max(0, checked(gap - DistanceGuardRaw)), Math.Max(0, checked(gap + DistanceGuardRaw)), support.Point, witness, -n,
                    Feature(leaf.Kind, 0, support.Feature, 0), gap <= 0);
            }
            long InitialDepth() => RigidShapeCollision.AgainstPlane(body, plane).Where(c => c.ChildA == leaf.Id).Select(c => c.PenetrationRaw).DefaultIfEmpty(0).Max();
            var other = new Leaf(plane.Id, 0, default, default, PhysicsQuaternion.Identity);
            var hit = Advance(a, null, leaf, other, durationRaw, speed, Sample, InitialDepth,boundedRest,
                projectedSpeed: controllerRest ? (_,_,normal) => ControllerProjectedSpeed(a,null,normal) : null,
                controllerProfile: controllerRest,
                certifiedFaceRest: manifoldRest ? () => CertifiedFaceRest(a,null,leaf,other,plane,durationRaw)
                    || controllerRest && CertifiedFixedSupportRest(a,null,leaf,other,plane,-n,durationRaw)
                    || stabilizationProfile && CertifiedControllerBoxPlaneBand(a,leaf,plane,durationRaw,InitialDepth()) : null,
                initialFaceImpact: manifoldRest ? started => InitialFaceImpact(a,null,leaf,other,plane,started,controllerRest) : null,
                controllerBandRecovery: stabilizationProfile ? started =>
                {
                    bool proved=TryControllerBoxPlanePrefixRecovery(a,leaf,other,plane,durationRaw,started,Sample,InitialDepth,out var continuation);
                    return(proved,continuation);
                } : null, stabilizationProfile: stabilizationProfile);
            if (hit is { } value) hits.Add(value);
        }
        return Ordered(hits);
    }

    private static ShapeSweepHit[] Ordered(List<ShapeSweepHit> hits) => hits.OrderBy(h => h.FractionRaw).ThenBy(h => h.ChildA).ThenBy(h => h.ChildB).ThenBy(h => h.FeatureId).ToArray();
    private static ShapeSweepHit? Advance(Motion a, Motion? b, Leaf la, Leaf lb, long duration, long speed, Func<long, long, Distance> sample, Func<long> initialDepth,bool boundedRest, Func<long,long,PhysicsVector3,long>? projectedSpeed = null,Func<bool>? certifiedFaceRest=null,Func<bool,ShapeSweepHit?>? initialFaceImpact=null,Func<bool,(bool Proved,ShapeSweepHit? Hit)>? controllerBandRecovery=null,bool controllerProfile=false,bool stabilizationProfile=false)
    {
        long time = 0, previous = 0; Distance distance = sample(0, duration); (long Time, Distance Distance)? band = null;
        bool startedOverlap = distance.Inside;
        // A rotating face can certify a separated full path without the slow
        // fixed-axis advance approaching its numerical band. Closing initial
        // contacts still go through the independent manifold impact test below.
        if(!distance.Inside && distance.Upper>ContactBandRaw
            && controllerBandRecovery?.Invoke(false) is {Proved:true} separated)return separated.Hit;
        if (distance.Upper <= ContactBandRaw || distance.Inside)
        {
            // A rounded GJK witness need not be a closing face vertex. Inspect
            // the independently bounded SAT/plane manifold before a witness can
            // classify this initial band as separating or resting.
            if (initialFaceImpact?.Invoke(startedOverlap) is {} initial) return initial;
            band = (0, distance);
            var pa = a.At(0).State.Position; var pb = b is null ? default : b.At(0).State.Position;
            var va = (a.Body.IsStatic && !a.Body.IsKinematic ? default : a.Body.State.Velocity) + PhysicsVector3.Cross(a.Omega, distance.A - pa);
            var vb = b is null ? default : (b.Body.IsStatic && !b.Body.IsKinematic ? default : b.Body.State.Velocity) + PhysicsVector3.Cross(b.Omega, distance.B - pb);
            if (duration != 0 && PhysicsVector3.Dot(vb - va, distance.Normal).Raw >= -S / 65536)
            {
                // The same fixed support plane remains separating up to the
                // distance guard: COM separation dominates both angular support
                // rates. The discrete-depth gate reserves the remaining guard
                // inside the band. This certifies bounded rest, never skips a
                // pair merely because a previous event already processed it.
                if (SeparatingRest(a, b, distance.Normal, duration,boundedRest) && initialDepth() <= ContactBandRaw - DistanceGuardRaw) return null;
                // The joint metric can leave a few raw units of velocity at an
                // inelastic stop. Certify the ENTIRE remaining relative path,
                // including rotation, inside the existing numerical band. This
                // profile-specific check never ignores a previous-hit pair.
                if(boundedRest && checked(initialDepth()+Travel(speed,duration))<=ContactBandRaw-DistanceGuardRaw)return null;
                if(boundedRest && certifiedFaceRest?.Invoke()==true)return null;
                if(controllerBandRecovery?.Invoke(startedOverlap) is {Proved:true} recovered)return recovered.Hit;
                if (stabilizationProfile && boundedRest && CertifiedControllerSphereBoxBand(a,b,la,lb,duration,initialDepth(),fixedNormal:distance.Normal)) return null;
                if (stabilizationProfile && boundedRest && b is not null
                    && TryControllerSphereBoxPrefixRecovery(a,b,la,lb,duration,startedOverlap,sample,initialDepth,out var prefixHit))
                    return prefixHit;
                if (boundedRest?RotationSpeed(a,true)+(b is null?0:RotationSpeed(b,true))!=0:a.Omega != default || b is not null && b.Omega != default)
                    throw new RigidBodyException("SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY",boundedRest?$"pair={a.Body.State.Definition.Id}/{b?.Body.State.Definition.Id??lb.Id},duration={duration},vn={PhysicsVector3.Dot(vb-va,distance.Normal).Raw},depth={initialDepth()},travel={Travel(speed,duration)},aV={a.Body.State.Velocity},bV={b?.Body.State.Velocity},aOmega={a.Omega},bOmega={b?.Omega}":null);
            }
            // The independently recovered first closing manifold is tested above.
            // This final band proof uses the same rounded midpoint as Drift.Select.
            if (stabilizationProfile && boundedRest && b is not null
                && CertifiedControllerSphereBoxBand(a,b,la,lb,duration,initialDepth(),fixedNormal:distance.Normal)
                && RigidContactSolver.NormalVelocity(a.Body,b.Body,new(a.Body.State.Definition.Id,b.Body.State.Definition.Id,
                    distance.Feature,Midpoint(distance.A,distance.B),distance.Normal,0,la.Id,lb.Id)).Raw >= -S/65536)
                return null;
            if (startedOverlap) return Hit(a, b, la, lb, duration, 0, 0, distance, true, true);
        }
        if (duration == 0 || speed == 0) return band is { } start ? Hit(a, b, la, lb, duration, start.Time, start.Time, start.Distance, false, true) : null;
        for (int iteration = 0; iteration < MaximumAdvanceIterations; iteration++)
        {
            long remaining = duration - time;
            if (distance.Inside)
            {
                long lo = previous, hi = time; var atHi = distance;
                for (int bisect = 0; bisect < MaximumBisectionIterations && FractionSpan(lo, hi, duration) > FractionBracketRaw; bisect++)
                {
                    long mid = lo + (hi - lo) / 2; if (mid == lo) break;
                    var candidate = sample(mid, duration - mid);
                    if (candidate.Inside) { hi = mid; atHi = candidate; } else lo = mid;
                }
                if (FractionSpan(lo, hi, duration) > FractionBracketRaw) throw new RigidBodyException("SHAPE_SWEEP_BRACKET_LIMIT");
                return Hit(a, b, la, lb, duration, hi, lo, atHi, false, true);
            }
            if (distance.Upper <= ContactBandRaw) band ??= (time, distance);
            else if (band is { } near) return Hit(a, b, la, lb, duration, near.Time, near.Time, near.Distance, false, true);
            long stepSpeed = remaining == 0 || projectedSpeed is null ? speed : Math.Min(speed, projectedSpeed(time,remaining,distance.Normal));
            if (remaining == 0 || distance.Lower > Travel(stepSpeed, remaining))
                return band is { } last ? Hit(a, b, la, lb, duration, last.Time, last.Time, last.Distance, false, true) : null;
            if(controllerProfile && stepSpeed==0)throw new RigidBodyException("SHAPE_SWEEP_PROJECTED_UNCERTAIN");
            long step;
            if (band is not null)
            {
                // Prefer a bracket of the rounded origin-containing predicate
                // over the first proximity sample. Both are band certificates.
                long spatial = checked((long)((Int128)DistanceGuardRaw * S / speed));
                long temporal = Math.Max(1, checked((long)((Int128)duration * FractionBracketRaw / S)));
                step = Math.Max(1, Math.Min(spatial, temporal));
            }
            else step = checked((long)((Int128)distance.Lower * S / stepSpeed));
            if (step <= 0) throw new RigidBodyException("SHAPE_SWEEP_NO_PROGRESS");
            previous = time; time = checked(time + Math.Min(step, remaining)); distance = sample(time, duration - time);
        }
        if (band is { } provedNear) return Hit(a, b, la, lb, duration, provedNear.Time, provedNear.Time, provedNear.Distance, false, true);
        string? detail=null;
        if(a.Body.KinematicYawRateRaw!=0 || b is not null && b.Body.KinematicYawRateRaw!=0)
        {
            string other=b is null ? "plane" : $"id={b.Body.State.Definition.Id};v={b.Body.State.Velocity};omega={b.Omega}";
            detail=$"id={a.Body.State.Definition.Id};v={a.Body.State.Velocity};omega={a.Omega};other={other};time={time};duration={duration};distanceLower={distance.Lower};distanceUpper={distance.Upper};normal={distance.Normal};speed={speed}";
        }
        throw new RigidBodyException("SHAPE_SWEEP_ADVANCE_LIMIT",detail);
    }
    private static ShapeSweepHit Hit(Motion a, Motion? b, Leaf la, Leaf lb, long duration, long time, long lower, Distance distance, bool started, bool proximity) =>
        new(a.Body.State.Definition.Id, b?.Body.State.Definition.Id ?? lb.Id, la.Id, b is null ? 0 : lb.Id, distance.Feature,
            Fraction(time, duration), Fraction(lower, duration), Midpoint(distance.A, distance.B), distance.Normal, started, proximity);
    private static bool Earlier(ShapeSweepHit hit, ShapeSweepHit? prior) => prior is not { } p ||
        (hit.FractionRaw, hit.ChildA, hit.ChildB, hit.FeatureId).CompareTo((p.FractionRaw, p.ChildA, p.ChildB, p.FeatureId)) < 0;

    private static Distance ConvexDistance(Placed a, Placed b, long remainingTravel, bool controllerHullCurve = false)
    {
        var direction = b.Position - a.Position; if (direction == default) direction = PhysicsVector3.UnitX;
        var seed = (controllerHullCurve ? ControllerHullCurveDistance(a,b) : null) ?? FeatureDistance(a,b);
        if(seed is { } feature)
        {
            if(feature.Inside||feature.Upper<=ContactBandRaw||feature.Upper-feature.Lower<=DistanceIntervalRaw||feature.Lower>remainingTravel)return feature;
            direction=feature.Normal;
        }
        direction = Unit(direction); var simplex = new List<Vertex>(4) { Minkowski(a, b, direction) };
        Distance? last = null, bestBand = null;
        for (int iteration = 0; iteration < MaximumDistanceIterations; iteration++)
        {
            var closest = ClosestSimplex(simplex);
            var normal = closest.Point == default ? direction : Unit(-closest.Point);
            long upper = checked(RigidShapeGeometry.LengthCeiling(closest.Point) + DistanceGuardRaw);
            if (closest.SquareNumerator.IsZero) return new(0, DistanceGuardRaw, closest.A, closest.B, normal, closest.Feature, true);
            var next = Minkowski(a, b, normal); Int128 sum = ExactDot(next.Difference, normal);
            long lower = sum < 0 ? Math.Max(0, checked((long)(-sum / RigidShapeGeometry.LengthCeiling(normal)) - DistanceGuardRaw)) : 0;
            var result = new Distance(lower, upper, closest.A, closest.B, normal, closest.Feature, false); last = result;
            if (upper <= ContactBandRaw && (bestBand is null || upper < bestBand.Value.Upper)) bestBand = result;
            // A negative support projection certifies numerical separation.
            // Otherwise continue to determine rounded-hull containment, even
            // when the present witness already proves a proximity candidate.
            if (sum < 0 && (upper <= ContactBandRaw || upper - lower <= DistanceIntervalRaw) || lower > remainingTravel) return result;
            var kept = new List<Vertex>(4);
            for (int i = 0; i < simplex.Count; i++) if (closest.Weights[i].Sign > 0) kept.Add(simplex[i]);
            if (kept.Any(v => v.Difference == next.Difference))
            {
                if (upper <= ContactBandRaw) return result;
                throw new RigidBodyException("SHAPE_SWEEP_DISTANCE_STAGNATION");
            }
            if (kept.Count == 4) throw new RigidBodyException("SHAPE_SWEEP_SIMPLEX");
            kept.Add(next); simplex = kept; direction = normal;
        }
        // Curved rounded supports can approach zero without a finite simplex
        // containing the origin. Its already proved band certificate remains
        // usable; this does not increase either iteration or distance budget.
        if (bestBand is { } near) return near;
        throw new RigidBodyException("SHAPE_SWEEP_DISTANCE_LIMIT", $"iterations={MaximumDistanceIterations};lower={last?.Lower};upper={last?.Upper};simplex={simplex.Count};kind={a.Leaf.Kind}/{b.Leaf.Kind};position={a.Position}/{b.Position};orientation={a.Orientation}/{b.Orientation}");
    }
    private static Distance? ControllerHullCurveDistance(Placed a,Placed b)
    {
        bool ac=a.Leaf.Kind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule;
        bool bc=b.Leaf.Kind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule;
        if(!(ac&&b.Leaf.Kind==RigidGeometryKind.ConvexHull||bc&&a.Leaf.Kind==RigidGeometryKind.ConvexHull))return null;
        var curve=QueryPrimitive(ac?a:b);var poly=RigidConvexGeometry.Of(QueryPrimitive(ac?b:a));
        var (start,end)=RigidQueryGeometry.Segment(curve);
        var pair=RigidConvexGeometry.SegmentBoundary(poly,start,end);
        var delta=pair.B-pair.A;var towardHull=RigidQueryGeometry.Unit(delta);
        if(towardHull==default)
        {
            var fallback=(ac?b.Position-a.Position:a.Position-b.Position);
            towardHull=Unit(fallback==default?PhysicsVector3.UnitX:fallback);
        }
        long radius=curve.Dimensions.XRaw;
        var witnessCurve=pair.A.Rounded+towardHull*Fix64.FromRaw(radius);var witnessHull=pair.B.Rounded;
        var normal=ac?towardHull:-towardHull;
        var witnessA=ac?witnessCurve:witnessHull;var witnessB=ac?witnessHull:witnessCurve;
        bool inside=RigidConvexGeometry.SegmentIntersects(poly,start,end)
            ||pair.Square.CompareTo(RigidQueryGeometry.Fraction.Of(radius)*RigidQueryGeometry.Fraction.Of(radius))<=0;
        // Enumerated exact-affine face/edge/vertex minima give finite witness
        // points. The unchanged RNE guard covers their coordinate and radial
        // rounding. A separately evaluated support plane certifies the lower
        // bound; a closest-point result never certifies resting contact.
        long upper=inside?DistanceGuardRaw:checked(RigidShapeGeometry.LengthCeiling(witnessB-witnessA)+DistanceGuardRaw);
        Int128 projection=ExactDot(Minkowski(a,b,normal).Difference,normal);
        long lower=inside?0:projection<0?Math.Max(0,checked((long)(-projection/RigidShapeGeometry.LengthCeiling(normal))-DistanceGuardRaw)):0;
        return new(lower,upper,witnessA,witnessB,normal,Feature(a.Leaf.Kind,b.Leaf.Kind,0,0),inside);
    }
    private static Distance? FeatureDistance(Placed a,Placed b)
    {
        bool Curved(Placed p)=>p.Leaf.Kind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule;
        PhysicsVector3 pa,pb;uint fa,fb;long ra=0,rb=0;
        if(Curved(a)&&Curved(b))
        {
            var x=AxisSegment(a);var y=AxisSegment(b);var parameters=ClosestSegments(x.Start,x.End,y.Start,y.End);
            pa=Along(x.Start,x.End,parameters.A);pb=Along(y.Start,y.End,parameters.B);fa=parameters.A.Feature;fb=parameters.B.Feature;
            ra=a.Leaf.Dimensions.XRaw;rb=b.Leaf.Dimensions.XRaw;
        }
        else if(Curved(a)&&b.Leaf.Kind==RigidGeometryKind.Box)
        {
            (pa,pb,fa,fb)=ClosestSegmentBox(a,b);ra=a.Leaf.Dimensions.XRaw;
        }
        else if(a.Leaf.Kind==RigidGeometryKind.Box&&Curved(b))
        {
            (pb,pa,fb,fa)=ClosestSegmentBox(b,a);rb=b.Leaf.Dimensions.XRaw;
        }
        else return null;
        var delta=pb-pa;long centreDistance=RigidShapeGeometry.LengthCeiling(delta),gap=checked(centreDistance-ra-rb);
        var normal=delta==default?Unit(b.Position-a.Position):Unit(delta);
        var witnessA=pa+normal*Fix64.FromRaw(ra);var witnessB=pb-normal*Fix64.FromRaw(rb);
        long upper=gap<=0?DistanceGuardRaw:checked(RigidShapeGeometry.LengthCeiling(witnessB-witnessA)+DistanceGuardRaw);
        // The finite-feature minimizer supplies only valid witness points for
        // an upper bound. The lower bound comes independently from a support
        // plane, never from treating transpose rotation as an exact inverse.
        Int128 projection=ExactDot(Minkowski(a,b,normal).Difference,normal);
        long lower=projection<0?Math.Max(0,checked((long)(-projection/RigidShapeGeometry.LengthCeiling(normal))-DistanceGuardRaw)):0;
        return new(lower,upper,witnessA,witnessB,normal,Feature(a.Leaf.Kind,b.Leaf.Kind,fa,fb),gap<=0);
    }
    private static (PhysicsVector3 Start,PhysicsVector3 End) AxisSegment(Placed p)
    {
        var half=p.Leaf.Kind==RigidGeometryKind.Capsule?p.Leaf.Dimensions.YRaw:0;
        var offset=p.Orientation.Rotate(new(0,half,0));return(p.Position-offset,p.Position+offset);
    }
    private static PhysicsVector3 Along(PhysicsVector3 start,PhysicsVector3 end,Ratio t)
    {
        var d=end-start;return new(checked(start.XRaw+RigidShapeGeometry.Round((BigInteger)d.XRaw*t.N,t.D)),
            checked(start.YRaw+RigidShapeGeometry.Round((BigInteger)d.YRaw*t.N,t.D)),checked(start.ZRaw+RigidShapeGeometry.Round((BigInteger)d.ZRaw*t.N,t.D)));
    }
    private static Ratio PointParameter(PhysicsVector3 point,PhysicsVector3 start,PhysicsVector3 end)
    {var d=end-start;var dd=BigDot(d,d);return dd.IsZero?Ratio.Zero:Ratio.Make(BigDot(point-start,d),dd).Clamp();}
    private static (Ratio A,Ratio B) ClosestSegments(PhysicsVector3 a,PhysicsVector3 ae,PhysicsVector3 b,PhysicsVector3 be)
    {
        var d=ae-a;var e=be-b;var r=a-b;BigInteger dd=BigDot(d,d),ee=BigDot(e,e),de=BigDot(d,e),dr=BigDot(d,r),er=BigDot(e,r),det=dd*ee-de*de;
        var candidates=new List<(Ratio A,Ratio B)>{(Ratio.Zero,PointParameter(a,b,be)),(Ratio.One,PointParameter(ae,b,be)),
            (PointParameter(b,a,ae),Ratio.Zero),(PointParameter(be,a,ae),Ratio.One)};
        if(det>0)
        {
            var t=Ratio.Make(de*er-ee*dr,det);var u=Ratio.Make(dd*er-de*dr,det);
            if(t.N>=0&&t.N<=t.D&&u.N>=0&&u.N<=u.D)candidates.Add((t,u));
        }
        BigInteger bestN=0,bestD=1;var minima=new List<(Ratio A,Ratio B)>();
        foreach(var pair in candidates)
        {
            BigInteger denominator=pair.A.D*pair.B.D;
            BigInteger x=(BigInteger)r.XRaw*denominator+(BigInteger)d.XRaw*pair.A.N*pair.B.D-(BigInteger)e.XRaw*pair.B.N*pair.A.D,
                y=(BigInteger)r.YRaw*denominator+(BigInteger)d.YRaw*pair.A.N*pair.B.D-(BigInteger)e.YRaw*pair.B.N*pair.A.D,
                z=(BigInteger)r.ZRaw*denominator+(BigInteger)d.ZRaw*pair.A.N*pair.B.D-(BigInteger)e.ZRaw*pair.B.N*pair.A.D;
            BigInteger square=x*x+y*y+z*z,squareD=denominator*denominator;
            int cmp=minima.Count==0?-1:(square*bestD).CompareTo(bestN*squareD);
            if(cmp<0){bestN=square;bestD=squareD;minima.Clear();minima.Add(pair);}else if(cmp==0)minima.Add(pair);
        }
        minima.Sort(static(x,y)=>x.A.CompareTo(y.A) is var c&&c!=0?c:x.B.CompareTo(y.B));
        // A convex combination of equal minima stays a minimum. Centre the
        // overlap interval so a parallel side contact has no endpoint spin bias.
        return(Ratio.Midpoint(minima[0].A,minima[^1].A),Ratio.Midpoint(minima[0].B,minima[^1].B));
    }
    private static (PhysicsVector3 Curve,PhysicsVector3 Box,uint CurveFeature,uint BoxFeature) ClosestSegmentBox(Placed curved,Placed box)
    {
        var segment=AxisSegment(curved);var matrix=box.Orientation.ToMatrix3();
        var start=matrix.Transpose().Transform(segment.Start-box.Position);var end=matrix.Transpose().Transform(segment.End-box.Position);var travel=end-start;var dimensions=box.Leaf.Dimensions;
        var cuts=new List<Ratio>{Ratio.Zero,Ratio.One};
        for(int axis=0;axis<3;axis++)
        {
            long velocity=Component(travel,axis);if(velocity==0)continue;
            foreach(long edge in new[]{-Component(dimensions,axis),Component(dimensions,axis)})
            {var t=Ratio.Make((BigInteger)edge-Component(start,axis),velocity);if(t.N>0&&t.N<t.D)cuts.Add(t);}
        }
        cuts.Sort();var unique=new List<Ratio>();foreach(var t in cuts)if(unique.Count==0||unique[^1].CompareTo(t)!=0)unique.Add(t);
        var candidates=new List<Ratio>();
        for(int i=0;i+1<unique.Count;i++)
        {
            var left=unique[i];var right=unique[i+1];var middle=Ratio.Midpoint(left,right);BigInteger aa=0,bb=0;
            for(int axis=0;axis<3;axis++)
            {
                long p=Component(start,axis),v=Component(travel,axis),h=Component(dimensions,axis);BigInteger coordinate=(BigInteger)p*middle.D+(BigInteger)v*middle.N;
                int sign=coordinate<-(BigInteger)h*middle.D?-1:coordinate>(BigInteger)h*middle.D?1:0;
                if(sign!=0){aa+=(BigInteger)v*v;bb+=((BigInteger)p-sign*(BigInteger)h)*v;}
            }
            if(aa.IsZero){candidates.Add(left);candidates.Add(right);}
            else{var t=Ratio.Make(-bb,aa);if(t.CompareTo(left)<0)t=left;if(t.CompareTo(right)>0)t=right;candidates.Add(t);}
        }
        BigInteger bestN=0,bestD=1;var minima=new List<Ratio>();
        foreach(var t in candidates)
        {
            BigInteger square=0;for(int axis=0;axis<3;axis++)
            {BigInteger coordinate=(BigInteger)Component(start,axis)*t.D+(BigInteger)Component(travel,axis)*t.N;var distance=BigInteger.Max(0,BigInteger.Abs(coordinate)-(BigInteger)Component(dimensions,axis)*t.D);square+=distance*distance;}
            BigInteger squareD=t.D*t.D;int cmp=minima.Count==0?-1:(square*bestD).CompareTo(bestN*squareD);
            if(cmp<0){bestN=square;bestD=squareD;minima.Clear();minima.Add(t);}else if(cmp==0)minima.Add(t);
        }
        minima.Sort();var selected=Ratio.Midpoint(minima[0],minima[^1]);var local=Along(start,end,selected);
        var clamped=new PhysicsVector3(Math.Clamp(local.XRaw,-dimensions.XRaw,dimensions.XRaw),Math.Clamp(local.YRaw,-dimensions.YRaw,dimensions.YRaw),Math.Clamp(local.ZRaw,-dimensions.ZRaw,dimensions.ZRaw));
        uint feature=0;for(int axis=0;axis<3;axis++)feature|=(Component(local,axis)<-Component(dimensions,axis)?1u:Component(local,axis)>Component(dimensions,axis)?2u:0u)<<(2*axis);
        return(Along(segment.Start,segment.End,selected),box.Position+matrix.Transform(clamped),selected.Feature,feature);
    }
    private static long Component(PhysicsVector3 v,int axis)=>axis==0?v.XRaw:axis==1?v.YRaw:v.ZRaw;
    private static Vertex Minkowski(Placed a, Placed b, PhysicsVector3 direction)
    { var x = Support(a, direction); var y = Support(b, -direction); return new(x.Point, y.Point, x.Feature, y.Feature); }
    private static SupportPoint Support(Placed shape, PhysicsVector3 direction)
    {
        var kind = shape.Leaf.Kind; var d = shape.Leaf.Dimensions;
        if(shape.Leaf.Hull is {} hull)
        {
            var matrix=shape.Orientation.ToMatrix3();int selected=0;var point=shape.Position+matrix.Transform(hull.VertexData[0]);var best=BigDot(point,direction);
            for(int i=1;i<hull.VertexData.Length;i++){var p=shape.Position+matrix.Transform(hull.VertexData[i]);var projection=BigDot(p,direction);if(projection>best){selected=i;point=p;best=projection;}}
            return new(point,(uint)selected);
        }
        if (kind == RigidGeometryKind.Sphere) return new(shape.Position + Unit(direction) * Fix64.FromRaw(d.XRaw), 0);
        var r = shape.Orientation.ToMatrix3(); var axes = new[] { new PhysicsVector3(r.M11Raw, r.M21Raw, r.M31Raw), new(r.M12Raw, r.M22Raw, r.M32Raw), new(r.M13Raw, r.M23Raw, r.M33Raw) };
        int Sign(int axis)
        {
            Int128 projection = ExactDot(axes[axis], direction);
            if (projection != 0) return projection > 0 ? 1 : -1;
            // Within an exactly tied support face select its most-closing point.
            long angular = PhysicsVector3.Dot(axes[axis], PhysicsVector3.Cross(direction, shape.Omega)).Raw;
            return angular < 0 ? -1 : 1;
        }
        if (kind == RigidGeometryKind.Capsule)
        {
            int sign = Sign(1); return new(shape.Position + r.Transform(new(0, sign * d.YRaw, 0)) + Unit(direction) * Fix64.FromRaw(d.XRaw), sign > 0 ? 1u : 0u);
        }
        int x = Sign(0), y = Sign(1), z = Sign(2); uint feature = (x > 0 ? 1u : 0u) | (y > 0 ? 2u : 0u) | (z > 0 ? 4u : 0u);
        return new(shape.Position + r.Transform(new(x * d.XRaw, y * d.YRaw, z * d.ZRaw)), feature);
    }

    private static Closest ClosestSimplex(List<Vertex> vertices)
    {
        BigInteger[]? bestWeights = null; BigInteger bestD = 1, bestSquare = 0; int bestMask = 0;
        for (int mask = 1; mask < 1 << vertices.Count; mask++)
        {
            int[] selected = Enumerable.Range(0, vertices.Count).Where(i => (mask & (1 << i)) != 0).ToArray(); int size = selected.Length - 1;
            var origin = vertices[selected[0]].Difference; var weights = new BigInteger[vertices.Count]; BigInteger denominator = 1;
            if (size == 0) weights[selected[0]] = 1;
            else
            {
                var directions = selected.Skip(1).Select(i => vertices[i].Difference - origin).ToArray(); var g = new BigInteger[size, size]; var rhs = new BigInteger[size];
                for (int i = 0; i < size; i++) { rhs[i] = -BigDot(directions[i], origin); for (int j = 0; j < size; j++) g[i, j] = BigDot(directions[i], directions[j]); }
                denominator = Determinant(g); if (denominator <= 0) continue;
                BigInteger sum = 0; bool valid = true;
                for (int i = 0; i < size; i++)
                {
                    var replaced = (BigInteger[,])g.Clone(); for (int row = 0; row < size; row++) replaced[row, i] = rhs[row];
                    var numerator = Determinant(replaced); if (numerator < 0) { valid = false; break; }
                    weights[selected[i + 1]] = numerator; sum += numerator;
                }
                if (!valid || sum > denominator) continue; weights[selected[0]] = denominator - sum;
            }
            BigInteger x = 0, y = 0, z = 0;
            for (int i = 0; i < vertices.Count; i++) { var v = vertices[i].Difference; x += weights[i] * v.XRaw; y += weights[i] * v.YRaw; z += weights[i] * v.ZRaw; }
            BigInteger square = x * x + y * y + z * z;
            if (bestWeights is null || square * bestD * bestD < bestSquare * denominator * denominator)
            { bestWeights = weights; bestD = denominator; bestSquare = square; bestMask = mask; }
        }
        if (bestWeights is null) throw new RigidBodyException("SHAPE_SWEEP_SIMPLEX");
        PhysicsVector3 Weighted(Func<Vertex, PhysicsVector3> choose)
        {
            BigInteger x = 0, y = 0, z = 0;
            for (int i = 0; i < vertices.Count; i++) { var v = choose(vertices[i]); x += bestWeights[i] * v.XRaw; y += bestWeights[i] * v.YRaw; z += bestWeights[i] * v.ZRaw; }
            return new(RigidShapeGeometry.Round(x, bestD), RigidShapeGeometry.Round(y, bestD), RigidShapeGeometry.Round(z, bestD));
        }
        int representative = 0;
        for (int i = 1; i < vertices.Count; i++) if (bestWeights[i] > bestWeights[representative]
            || bestWeights[i] == bestWeights[representative] && (vertices[i].FeatureA, vertices[i].FeatureB).CompareTo((vertices[representative].FeatureA, vertices[representative].FeatureB)) < 0) representative = i;
        var selectedVertex = vertices[representative];
        // Mask selection ties retain their first numeric subset. Support feature
        // identities are recorded without object hashes or simplex history IDs.
        _ = bestMask;
        return new(bestWeights, bestD, bestSquare, Weighted(v => v.Difference), Weighted(v => v.A), Weighted(v => v.B),
            (0xCCUL << 56) | (ulong)selectedVertex.FeatureA << 16 | selectedVertex.FeatureB);
    }
    private static BigInteger Determinant(BigInteger[,] m) => m.GetLength(0) switch
    {
        1 => m[0, 0], 2 => m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0],
        _ => m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0])
    };
    private static Leaf[] ReadLeaves(ContactBody body)
    {
        if (body.Geometry is not { ShapeKind: RigidGeometryKind.Compound } compound)
            return [new(0, (RigidGeometryKind)body.State.Definition.Shape, body.State.Definition.Dimensions, default, PhysicsQuaternion.Identity,body.Geometry?.Hull)];
        return compound.Children.Select(c => new Leaf(c.Id, c.Geometry.ShapeKind, c.Geometry.Dimensions, c.LocalPosition, c.LocalOrientation,c.Geometry.Hull)).ToArray();
    }
    private static long Speed(Motion a, Motion? b,bool jointProfile=false)
    {
        var velocity = a.Body.IsStatic && !a.Body.IsKinematic ? default : a.Body.State.Velocity; if (b is not null && (!b.Body.IsStatic || b.Body.IsKinematic)) velocity -= b.Body.State.Velocity;
        long speed = RigidShapeGeometry.LengthCeiling(velocity);
        speed = checked(speed + RotationSpeed(a,jointProfile)); if (b is not null) speed = checked(speed + RotationSpeed(b,jointProfile)); return speed;
    }
    private static long RotationSpeed(Motion motion,bool jointProfile=false)
    {
        if(!jointProfile)return checked((long)(((Int128)RigidShapeGeometry.LengthCeiling(motion.Omega) * checked(motion.Radius + ContactBandRaw) + S - 1) / S));
        // A sphere's support is rotationally invariant. The spherical dilation
        // of a capsule is invariant too; only its centreline rotates. Compound
        // offsets still contribute, including offset sphere children.
        long Radius(Leaf leaf)=>checked(RigidShapeGeometry.LengthCeiling(leaf.LocalPosition)+(leaf.Kind switch
            {RigidGeometryKind.Sphere=>0,RigidGeometryKind.Capsule=>leaf.Dimensions.YRaw,RigidGeometryKind.ConvexHull=>leaf.Hull!.RadiusRaw,_=>RigidShapeGeometry.LengthCeiling(leaf.Dimensions)}));
        long radius=motion.Leaves.Max(Radius);
        return radius==0?0:checked((long)(((Int128)RigidShapeGeometry.LengthCeiling(motion.Omega)*checked(radius+ContactBandRaw)+S-1)/S));
    }
    private static bool SeparatingRest(Motion a, Motion? b, PhysicsVector3 normal, long duration,bool jointProfile=false)
    {
        var relative = (b is null || b.Body.IsStatic && !b.Body.IsKinematic ? default : b.Body.State.Velocity) - (a.Body.IsStatic && !a.Body.IsKinematic ? default : a.Body.State.Velocity);
        Int128 projection = ExactDot(relative, normal);
        long angularRate=checked(RotationSpeed(a,jointProfile)+(b is null?0:RotationSpeed(b,jointProfile)));
        if(jointProfile&&projection>=0&&angularRate==0)return true;
        if (projection <= 0) return false;
        long separation = checked((long)(projection / RigidShapeGeometry.LengthCeiling(normal)));
        long guardRate = checked((long)(((Int128)DistanceGuardRaw * S + duration - 1) / duration));
        long rate = checked(angularRate + guardRate);
        return separation >= rate;
    }
    private static long LeafRadius(RigidGeometryKind kind, PhysicsVector3 d, RigidConvexHull? hull=null) => kind switch
    { RigidGeometryKind.Sphere => d.XRaw, RigidGeometryKind.Capsule => checked(d.XRaw + d.YRaw), RigidGeometryKind.ConvexHull=>hull!.RadiusRaw, _ => RigidShapeGeometry.LengthCeiling(d) };
    private static long Travel(long speed, long time) => checked((long)(((Int128)speed * time + S - 1) / S));
    private static long Fraction(long time, long duration) => duration == 0 ? 0 : DynamicsMath.Divide((Int128)time * S, duration);
    private static long FractionSpan(long lo, long hi, long duration) => checked(Fraction(hi, duration) - Fraction(lo, duration));
    private static ulong Feature(RigidGeometryKind a, RigidGeometryKind b, uint fa, uint fb) => (0xCCUL << 56) | (ulong)a << 48 | (ulong)b << 40 | (ulong)fa << 16 | fb;
    private static PhysicsVector3 Midpoint(PhysicsVector3 a, PhysicsVector3 b) => new(DynamicsMath.Divide((Int128)a.XRaw + b.XRaw, 2), DynamicsMath.Divide((Int128)a.YRaw + b.YRaw, 2), DynamicsMath.Divide((Int128)a.ZRaw + b.ZRaw, 2));
    private static long Norm(PhysicsQuaternion q) => PhysicsMath.RoundProductSum(checked(checked(checked((Int128)q.XRaw * q.XRaw + (Int128)q.YRaw * q.YRaw) + (Int128)q.ZRaw * q.ZRaw) + (Int128)q.WRaw * q.WRaw));
    private static PhysicsVector3 Unit(PhysicsVector3 v)
    {
        long maximum = Math.Max(Abs(v.XRaw), Math.Max(Abs(v.YRaw), Abs(v.ZRaw))); if (maximum == 0) return PhysicsVector3.UnitX;
        var scaled = v / Fix64.FromRaw(maximum); return scaled / scaled.Length();
    }
    private static Int128 ExactDot(PhysicsVector3 a, PhysicsVector3 b) => checked(checked((Int128)a.XRaw * b.XRaw + (Int128)a.YRaw * b.YRaw) + (Int128)a.ZRaw * b.ZRaw);
    private static BigInteger BigDot(PhysicsVector3 a, PhysicsVector3 b) => (BigInteger)a.XRaw * b.XRaw + (BigInteger)a.YRaw * b.YRaw + (BigInteger)a.ZRaw * b.ZRaw;
    private static long Abs(long value) => value < 0 ? checked(-value) : value;
    private static void Duration(long duration) { if (duration < 0 || duration > H) throw new RigidBodyException("SHAPE_SWEEP_DURATION"); }
}
