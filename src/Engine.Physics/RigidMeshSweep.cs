using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    public const string MeshContractId = "physics-mesh-sweep-finitegjk64-ca64-bisect32-radialbvh-guard1024-band4096-frontcertificate-v6";

    public static ShapeSweepHit? AgainstMesh(ContactBody body, RigidStaticMeshCollider mesh, long durationRaw)
    {
        ShapeSweepHit? best = null;
        foreach (var hit in AgainstMeshCandidates(body, mesh, durationRaw)) if (Earlier(hit, best)) best = hit;
        return best;
    }

    /// <summary>Finite triangle candidates, including each owned primitive child. All hits retain the numerical proximity-band contract.</summary>
    public static ShapeSweepHit[] AgainstMeshCandidates(ContactBody body, RigidStaticMeshCollider mesh, long durationRaw)
    {
        Duration(durationRaw); RigidMeshCollision.ValidateCollider(mesh); var motion = new Motion(body);
        if (body.State.Definition.Id == mesh.Id) throw new RigidBodyException("SHAPE_SWEEP_ID");
        // A radial bound covers the entire normalized-Euler rotational path,
        // including a tip outside the union of the two endpoint OBB bounds.
        var start = body.State.Position; var end = motion.At(durationRaw).State.Position;
        long radius = checked(motion.Radius + ContactBandRaw + DistanceGuardRaw);
        var local = new PhysicsAabb(
            new(checked(Math.Min(start.XRaw, end.XRaw) - mesh.Position.XRaw - radius), checked(Math.Min(start.YRaw, end.YRaw) - mesh.Position.YRaw - radius), checked(Math.Min(start.ZRaw, end.ZRaw) - mesh.Position.ZRaw - radius)),
            new(checked(Math.Max(start.XRaw, end.XRaw) - mesh.Position.XRaw + radius), checked(Math.Max(start.YRaw, end.YRaw) - mesh.Position.YRaw + radius), checked(Math.Max(start.ZRaw, end.ZRaw) - mesh.Position.ZRaw + radius)));
        long speed = Speed(motion, null, true); var hits = new List<ShapeSweepHit>();
        foreach (uint id in mesh.Mesh.CandidateTriangleIds(local))
        {
            var authored = mesh.Mesh.GetTriangle(id);
            var triangle = authored with { A = authored.A + mesh.Position, B = authored.B + mesh.Position, C = authored.C + mesh.Position };
            foreach (var leaf in motion.Leaves)
            {
                if (mesh.Mesh.Sidedness == RigidMeshSidedness.FrontOnly && !MeshFront(motion.Place(leaf, 0), triangle)
                    && (durationRaw == 0 || MeshBackPath(motion, leaf, triangle, durationRaw))) continue;
                Distance current = default;
                Distance Sample(long time, long remaining) => current = MeshDistance(motion.Place(leaf, time), triangle, Travel(speed, remaining));
                // A fixed support plane certifies the full translational path.
                // Near a seam the global speed bound is much larger than the
                // rate of distance change, so CA alone can exhaust its budget
                // even while this finite triangle is provably receding.
                if (durationRaw > 0 && RotationSpeed(motion, true) == 0)
                {
                    var initial = Sample(0, durationRaw);
                    var support = MeshMinkowski(motion.Place(leaf, 0), triangle, initial.Normal);
                    var velocity = body.IsStatic ? default : body.State.Velocity;
                    if (!initial.Inside && ExactDot(velocity, initial.Normal) <= 0
                        && ExactDot(support.Difference, initial.Normal) < -(Int128)DistanceGuardRaw * RigidShapeGeometry.LengthCeiling(initial.Normal)) continue;
                }
                long InitialDepth()
                {
                    var p = motion.Place(leaf, 0); var support = MeshMinkowski(p, triangle, current.Normal);
                    Int128 overlap = ExactDot(support.Difference, current.Normal);
                    long length = RigidShapeGeometry.LengthCeiling(current.Normal);
                    return overlap <= 0 ? 0 : checked((long)((overlap + length - 1) / length));
                }
                ShapeSweepHit? candidate;
                try { candidate = Advance(motion, null, leaf, new(mesh.Id, 0, default, default, PhysicsQuaternion.Identity), durationRaw, speed, Sample, InitialDepth, true,
                    leaf.Kind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule ? (time,remaining,normal)=>MeshProjectedSpeed(motion,leaf,time,remaining,normal) : null); }
                catch (RigidBodyException e) { throw new RigidBodyException(e.Code, $"mesh={mesh.Id};triangle={id};body={body.State.Definition.Id};child={leaf.Id};position={body.State.Position};velocity={body.State.Velocity};omega={motion.Omega};duration={durationRaw};distance={current};{e.Message}"); }
                if (candidate is not { } hit) continue;
                var atHit=motion.Place(leaf,(Fix64.FromRaw(durationRaw)*Fix64.FromRaw(hit.FractionRaw)).Raw);
                if(leaf.Kind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule
                    && RigidMeshCollision.CurveTriangleInternalLateral(mesh.Mesh,leaf.Kind,leaf.Dimensions,atHit.Position,atHit.Orientation,triangle))continue;
                if (mesh.Mesh.Sidedness == RigidMeshSidedness.FrontOnly && !MeshFront(atHit, triangle))
                {
                    if (durationRaw == 0 || MeshBackPath(motion, leaf, triangle, durationRaw)) continue;
                    // A rejected early backside candidate must never mask a
                    // later front-facing impact for the same finite triangle.
                    throw new RigidBodyException("MESH_SWEEP_SIDEDNESS_PATH", $"mesh={mesh.Id};triangle={id};child={leaf.Id}");
                }
                if (hits.Count == RigidMeshCollision.MaximumContacts) throw new RigidBodyException("MESH_SWEEP_CANDIDATE_COUNT");
                hits.Add(hit);
            }
        }
        return Ordered(hits);
    }

    private static bool MeshFront(Placed p, RigidMeshTriangle t)
    {
        if (p.Leaf.Kind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule)
            return RigidMeshCollision.CurveTriangleFront(p.Leaf.Kind, p.Leaf.Dimensions, p.Position, p.Orientation, t);
        var n = RigidStaticMesh.Cross(t.B - t.A, t.C - t.A); var delta = p.Position - t.A;
        return n.X * delta.XRaw + n.Y * delta.YRaw + n.Z * delta.ZRaw >= 0;
    }

    private static bool MeshBackPath(Motion motion, Leaf leaf, RigidMeshTriangle t, long duration)
    {
        var raw = RigidStaticMesh.Cross(t.B - t.A, t.C - t.A);
        BigInteger Side(PhysicsVector3 p) => raw.X * (p.XRaw - t.A.XRaw) + raw.Y * (p.YRaw - t.A.YRaw) + raw.Z * (p.ZRaw - t.A.ZRaw);
        var p = motion.Place(leaf, 0);
        // Pure outward translation cannot produce a later closing front face,
        // edge or vertex: only signed normal distance changes along this path.
        var velocity = motion.Body.IsStatic ? default : motion.Body.State.Velocity;
        BigInteger vx = velocity.XRaw, vy = velocity.YRaw, vz = velocity.ZRaw;
        bool alongNormal = vy * raw.Z - vz * raw.Y == 0 && vz * raw.X - vx * raw.Z == 0 && vx * raw.Y - vy * raw.X == 0;
        if (leaf.Kind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule
            && RotationSpeed(motion, true) == 0 && alongNormal && raw.X * vx + raw.Y * vy + raw.Z * vz > 0) return true;
        long half = leaf.Kind == RigidGeometryKind.Capsule ? leaf.Dimensions.YRaw : 0;
        var offset = p.Orientation.Rotate(new(0, half, 0));
        BigInteger maxSide = p.Leaf.Hull is {} hull ? hull.VertexData.Select(v=>Side(p.Position+p.Orientation.Rotate(v))).Max()
            : BigInteger.Max(Side(p.Position - offset), Side(p.Position + offset));
        long travel = checked(Travel(Speed(motion, null, true), duration) + DistanceGuardRaw);
        BigInteger normalLength = BigInteger.Abs(raw.X) + BigInteger.Abs(raw.Y) + BigInteger.Abs(raw.Z);
        return maxSide + (BigInteger)travel * normalLength < 0;
    }

    internal static bool CertifiedCurveMeshExit(ContactBody body,RigidMeshTriangle t)
    {
        var motion=new Motion(body);
        if(motion.Leaves.Any(l=>l.Kind is not(RigidGeometryKind.Sphere or RigidGeometryKind.Capsule))||RotationSpeed(motion,true)!=0)return false;
        var n=RigidStaticMesh.Cross(t.B-t.A,t.C-t.A);var v=body.State.Velocity;
        return n.Y*v.ZRaw==n.Z*v.YRaw&&n.Z*v.XRaw==n.X*v.ZRaw&&n.X*v.YRaw==n.Y*v.XRaw
            &&n.X*v.XRaw+n.Y*v.YRaw+n.Z*v.ZRaw>0;
    }

    private static long MeshProjectedSpeed(Motion motion,Leaf leaf,long time,long remaining,PhysicsVector3 normal)
    {
        var placed=motion.Place(leaf,time);var offset=placed.Position-placed.RootPosition;
        var axis=placed.Orientation.Rotate(new(0,leaf.Kind==RigidGeometryKind.Capsule?leaf.Dimensions.YRaw:0,0));
        var omega=motion.Omega;
        BigInteger ProjectedAngular(PhysicsVector3 r)=>BigInteger.Abs(
            (BigInteger)normal.XRaw*((BigInteger)omega.YRaw*r.ZRaw-(BigInteger)omega.ZRaw*r.YRaw)
            +(BigInteger)normal.YRaw*((BigInteger)omega.ZRaw*r.XRaw-(BigInteger)omega.XRaw*r.ZRaw)
            +(BigInteger)normal.ZRaw*((BigInteger)omega.XRaw*r.YRaw-(BigInteger)omega.YRaw*r.XRaw));
        BigInteger Ceil(BigInteger n,BigInteger d)=>(n+d-1)/d;
        long length=RigidShapeGeometry.LengthCeiling(normal);
        if(length<=1)return Speed(motion,null,true);
        long lowerLength=length-1;
        var v=motion.Body.IsStatic?default:motion.Body.State.Velocity;
        BigInteger translation=Ceil(BigInteger.Max(0,BigDot(v,normal)),lowerLength);
        BigInteger angular=Ceil(BigInteger.Max(ProjectedAngular(offset-axis),ProjectedAngular(offset+axis)),(BigInteger)S*lowerLength);
        long radius=checked(RigidShapeGeometry.LengthCeiling(leaf.LocalPosition)+(leaf.Kind==RigidGeometryKind.Capsule?leaf.Dimensions.YRaw:0)+ContactBandRaw);
        long w=RigidShapeGeometry.LengthCeiling(omega);
        // Normalized Euler is an exact fixed-axis rotation in real arithmetic,
        // theta'=|omega|/(1+|omega|²t²/4) <= |omega|. The projected rate at any
        // remaining time differs by at most |omega|²*radius*remaining.
        // Reserve the full existing pose/support RNE guard over that interval.
        BigInteger variation=Ceil((BigInteger)w*w*radius*remaining*length,(BigInteger)S*S*S*lowerLength);
        BigInteger guard=Ceil((BigInteger)DistanceGuardRaw*S,remaining);
        return checked((long)(translation+angular+variation+guard));
    }

    private static Distance MeshDistance(Placed a, RigidMeshTriangle t, long remainingTravel)
    {
        var direction = t.A - a.Position; if (direction == default) direction = -MeshWinding(t);
        if (a.Leaf.Kind is RigidGeometryKind.Sphere or RigidGeometryKind.Capsule)
        {
            var witness = RigidMeshCollision.CurveTriangleWitness(a.Leaf.Kind, a.Leaf.Dimensions, a.Position, a.Orientation, t);
            var delta = witness.Triangle - witness.Axis;
            var normal = delta == default ? (MeshFront(a, t) ? -MeshWinding(t) : MeshWinding(t)) : Unit(delta);
            var point = witness.Axis + normal * Fix64.FromRaw(a.Leaf.Dimensions.XRaw);
            long gap = checked(RigidShapeGeometry.LengthCeiling(delta) - a.Leaf.Dimensions.XRaw);
            var support = MeshMinkowski(a, t, normal); Int128 projection = ExactDot(support.Difference, normal);
            long lower = projection < 0 ? Math.Max(0, checked((long)(-projection / RigidShapeGeometry.LengthCeiling(normal)) - DistanceGuardRaw)) : 0;
            long upper = gap <= 0 ? DistanceGuardRaw : checked(RigidShapeGeometry.LengthCeiling(witness.Triangle - point) + DistanceGuardRaw);
            var seed = new Distance(lower, upper, point, witness.Triangle, normal, MeshFeature(t.Id, witness.Feature), gap <= 0);
            if (seed.Inside || upper <= ContactBandRaw || upper - lower <= DistanceIntervalRaw || lower > remainingTravel) return seed;
            direction = normal;
        }
        direction = Unit(direction); var simplex = new List<Vertex>(4) { MeshMinkowski(a, t, direction) }; Distance? bestBand = null;
        for (int iteration = 0; iteration < MaximumDistanceIterations; iteration++)
        {
            var closest = ClosestSimplex(simplex); var normal = closest.Point == default ? direction : Unit(-closest.Point);
            long upper = checked(RigidShapeGeometry.LengthCeiling(closest.Point) + DistanceGuardRaw);
            ulong feature = MeshFeature(t.Id, (uint)((closest.Feature >> 16) & 0xffff) << 4 | (uint)(closest.Feature & 0xf));
            if (closest.SquareNumerator.IsZero) return new(0, DistanceGuardRaw, closest.A, closest.B, normal, feature, true);
            var next = MeshMinkowski(a, t, normal); Int128 projection = ExactDot(next.Difference, normal);
            long lower = projection < 0 ? Math.Max(0, checked((long)(-projection / RigidShapeGeometry.LengthCeiling(normal)) - DistanceGuardRaw)) : 0;
            var result = new Distance(lower, upper, closest.A, closest.B, normal, feature, false);
            if (upper <= ContactBandRaw && (bestBand is null || upper < bestBand.Value.Upper)) bestBand = result;
            if (projection < 0 && (upper <= ContactBandRaw || upper - lower <= DistanceIntervalRaw) || lower > remainingTravel) return result;
            var kept = new List<Vertex>(4); for (int i = 0; i < simplex.Count; i++) if (closest.Weights[i].Sign > 0) kept.Add(simplex[i]);
            if (kept.Any(v => v.Difference == next.Difference))
            {
                if (upper <= ContactBandRaw) return result;
                throw new RigidBodyException("MESH_SWEEP_DISTANCE_STAGNATION");
            }
            if (kept.Count == 4) throw new RigidBodyException("SHAPE_SWEEP_SIMPLEX");
            kept.Add(next); simplex = kept; direction = normal;
        }
        if (bestBand is { } near) return near;
        throw new RigidBodyException("MESH_SWEEP_DISTANCE_LIMIT");
    }

    private static Vertex MeshMinkowski(Placed shape, RigidMeshTriangle t, PhysicsVector3 direction)
    {
        var a = Support(shape, direction); var vertices = new[] { t.A, t.B, t.C }; int best = 0;
        for (int i = 1; i < 3; i++) if (ExactDot(vertices[i], direction) < ExactDot(vertices[best], direction)) best = i;
        return new(a.Point, vertices[best], a.Feature, (uint)best);
    }
    private static PhysicsVector3 MeshWinding(RigidMeshTriangle t)
    {
        var n = RigidStaticMesh.Cross(t.B - t.A, t.C - t.A);
        BigInteger max = BigInteger.Max(BigInteger.Abs(n.X), BigInteger.Max(BigInteger.Abs(n.Y), BigInteger.Abs(n.Z)));
        return Unit(new(RigidShapeGeometry.Round(n.X * S, max), RigidShapeGeometry.Round(n.Y * S, max), RigidShapeGeometry.Round(n.Z * S, max)));
    }
    private static ulong MeshFeature(uint triangle, uint feature) => (0xD5UL << 56) | (14UL << 48) | (ulong)feature << 32 | triangle;
}
