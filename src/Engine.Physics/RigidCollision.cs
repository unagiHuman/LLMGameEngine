using System.Numerics;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>One shared world point, A-to-B normal, and nonnegative penetration in raw metres.</summary>
public readonly record struct RigidContact(uint BodyA, uint BodyB, ulong FeatureId,
    PhysicsVector3 Point, PhysicsVector3 Normal, long PenetrationRaw, uint ChildA = 0, uint ChildB = 0);

/// <summary>Unit normal plane n dot x = offset; its negative halfspace is solid.</summary>
public readonly record struct RigidPlane(uint Id, PhysicsVector3 Normal, long OffsetRaw);

public readonly record struct PhysicsAabb(PhysicsVector3 Min, PhysicsVector3 Max);

/// <summary>
/// Bounded sphere/OBB geometry. Body pairs are canonicalized by ID, SAT uses all
/// fifteen axes, and manifold selection has no hash/enumeration/random dependency.
/// The 64-raw geometry margin is distinct from a solver's penetration slop.
/// </summary>
public static partial class RigidCollision
{
    public const string ContractId = "physics-obb-sat15-manifold4-q32.32-v0";
    public const long ContactMarginRaw = 64;
    private const long S = Fix64.Scale;
    private const ulong SphereSphereFeature = 1UL << 56;
    private const ulong SphereBoxFeature = 2UL << 56;
    private const ulong FaceFeature = 3UL << 56;
    private const ulong EdgeFeature = 4UL << 56;
    private const ulong PlaneFeature = 5UL << 56;

    private readonly record struct Box(FreeRigidBody Body, PhysicsMatrix3 Rotation,
        PhysicsVector3 X, PhysicsVector3 Y, PhysicsVector3 Z)
    {
        public PhysicsVector3 Axis(int index) => index switch { 0 => X, 1 => Y, 2 => Z, _ => throw new ArgumentOutOfRangeException(nameof(index)) };
        public long Extent(int index) => Component(Body.Definition.Dimensions, index);
        public PhysicsVector3 Vertex(int bits) => Body.Position + Rotation.Transform(new(
            (bits & 1) != 0 ? Extent(0) : -Extent(0),
            (bits & 2) != 0 ? Extent(1) : -Extent(1),
            (bits & 4) != 0 ? Extent(2) : -Extent(2)));
    }

    private readonly record struct ClipVertex(PhysicsVector3 Point, byte VertexMask, byte PlaneMask);
    private readonly record struct SatResult(int AxisIndex, PhysicsVector3 Normal, long GapRaw);

    private static Box MakeBox(FreeRigidBody body)
    {
        var r = body.Orientation.ToMatrix3();
        return new(body, r, new(r.M11Raw, r.M21Raw, r.M31Raw),
            new(r.M12Raw, r.M22Raw, r.M32Raw), new(r.M13Raw, r.M23Raw, r.M33Raw));
    }

    public static PhysicsAabb Bounds(FreeRigidBody body)
    {
        body = CanonicalBody(body);
        FreeRigidBodyWorld.Validate(body);
        return BoundsValidated(body);
    }

    internal static PhysicsAabb BoundsValidated(FreeRigidBody body)
    {
        PhysicsVector3 radius;
        if (body.Definition.Shape == RigidShape.Sphere)
            radius = new(body.Definition.Dimensions.XRaw, body.Definition.Dimensions.XRaw, body.Definition.Dimensions.XRaw);
        else
        {
            var box = MakeBox(body);
            // Exact raw projection sum, rounded upwards, encloses every one-round
            // transformed vertex. The margin then includes near-touch pairs.
            radius = new(BoundRadius(box, 0), BoundRadius(box, 1), BoundRadius(box, 2));
        }
        radius += new PhysicsVector3(ContactMarginRaw, ContactMarginRaw, ContactMarginRaw);
        return new(body.Position - radius, body.Position + radius);
    }

    private static long BoundRadius(Box box, int coordinate)
    {
        Int128 sum = checked(checked((Int128)Abs(Component(box.X, coordinate)) * box.Extent(0)
            + (Int128)Abs(Component(box.Y, coordinate)) * box.Extent(1))
            + (Int128)Abs(Component(box.Z, coordinate)) * box.Extent(2));
        return checked((long)((sum + S - 1) / S));
    }

    public static RigidContact[] Between(FreeRigidBody first, FreeRigidBody second)
    {
        first = CanonicalBody(first); second = CanonicalBody(second);
        FreeRigidBodyWorld.Validate(first); FreeRigidBodyWorld.Validate(second);
        return BetweenUnchecked(first, second);
    }
    // Only the geometry adapter may use child poses outside root-state bounds.
    internal static RigidContact[] BetweenUnchecked(FreeRigidBody first, FreeRigidBody second, long marginRaw = ContactMarginRaw)
    {
        if (first.Definition.Id == second.Definition.Id) throw new RigidBodyException("RIGID_CONTACT_ID");
        var a = first.Definition.Id < second.Definition.Id ? first : second;
        var b = first.Definition.Id < second.Definition.Id ? second : first;
        if (a.Definition.Shape == RigidShape.Sphere)
            return b.Definition.Shape == RigidShape.Sphere ? SphereSphere(a, b, marginRaw) : SphereBox(a, MakeBox(b), false, marginRaw);
        return b.Definition.Shape == RigidShape.Sphere ? SphereBox(b, MakeBox(a), true, marginRaw) : BoxBox(MakeBox(a), MakeBox(b), marginRaw);
    }

    /// <summary>Plane pairs retain body first, irrespective of the numeric plane ID.</summary>
    public static RigidContact[] AgainstPlane(FreeRigidBody body, RigidPlane plane)
    {
        body = CanonicalBody(body);
        FreeRigidBodyWorld.Validate(body); ValidatePlane(plane);
        return AgainstPlaneUnchecked(body, plane);
    }
    internal static RigidContact[] AgainstPlaneUnchecked(FreeRigidBody body, RigidPlane plane, long marginRaw = ContactMarginRaw)
    {
        if (body.Definition.Id == plane.Id) throw new RigidBodyException("RIGID_CONTACT_ID");
        // The authored descriptor accepts a 64-raw squared-norm tolerance, while
        // returned normals meet the tighter 8-raw query budget. Normalize only this
        // temporary equation: both n and offset divide by the authored |n|, retaining
        // n dot x = offset up to the explicit scalar/vector nearest-even quantization.
        // The caller's descriptor and saved plane definition remain unchanged.
        long authoredLength = plane.Normal.LengthRaw();
        plane = plane with
        {
            Normal = Normalize(plane.Normal),
            OffsetRaw = (Fix64.FromRaw(plane.OffsetRaw) / Fix64.FromRaw(authoredLength)).Raw
        };
        var normal = -plane.Normal;
        // Identity box over an exact horizontal plane: bottom vertices
        // 0,1,4,5 are already in feature order. Deep overlap (both faces)
        // still uses the complete reducer.
        if (body.Definition.Shape == RigidShape.Box && body.Orientation == PhysicsQuaternion.Identity &&
            plane.Normal == PhysicsVector3.UnitY && body.Definition.Dimensions is { XRaw: > 0, YRaw: > 0, ZRaw: > 0 } d)
        {
            long bottom = checked(body.Position.YRaw - d.YRaw - plane.OffsetRaw);
            if (bottom > marginRaw) return [];
            if (checked(body.Position.YRaw + d.YRaw - plane.OffsetRaw) > marginRaw)
                return HorizontalFace(body.Definition.Id, plane.Id, MakeBox(body), 0, PlaneFeature, normal, bottom);
        }
        var candidates = new List<RigidContact>(8);
        if (body.Definition.Shape == RigidShape.Sphere)
        {
            var witness = body.Position - plane.Normal * Fix64.FromRaw(body.Definition.Dimensions.XRaw);
            long gap = checked(Dot(plane.Normal, body.Position) - plane.OffsetRaw - body.Definition.Dimensions.XRaw);
            if (gap <= marginRaw)
                candidates.Add(Contact(body.Definition.Id, plane.Id, PlaneFeature | 8, witness,
                    witness - plane.Normal * Fix64.FromRaw(gap), normal, gap));
        }
        else
        {
            var box = MakeBox(body);
            for (int bits = 0; bits < 8; bits++)
            {
                var witness = box.Vertex(bits);
                long gap = checked(Dot(plane.Normal, witness) - plane.OffsetRaw);
                if (gap <= marginRaw)
                    candidates.Add(Contact(body.Definition.Id, plane.Id, PlaneFeature | (uint)bits, witness,
                        witness - plane.Normal * Fix64.FromRaw(gap), normal, gap));
            }
        }
        return Reduce(candidates);
    }

    public static void ValidatePlane(RigidPlane plane)
    {
        if (plane.Id == 0 || plane.OffsetRaw < -1024 * S || plane.OffsetRaw > 1024 * S)
            throw new RigidBodyException("RIGID_PLANE");
        try
        {
            if (Int128.Abs((Int128)Dot(plane.Normal, plane.Normal) - S) > 64)
                throw new RigidBodyException("RIGID_PLANE");
        }
        catch (OverflowException) { throw new RigidBodyException("RIGID_PLANE"); }
    }

    private static RigidContact[] SphereSphere(FreeRigidBody a, FreeRigidBody b, long marginRaw)
    {
        var delta = b.Position - a.Position;
        long gap = checked(delta.LengthRaw() - a.Definition.Dimensions.XRaw - b.Definition.Dimensions.XRaw);
        if (gap > marginRaw) return [];
        var normal = delta == PhysicsVector3.Zero ? PhysicsVector3.UnitX : Normalize(delta);
        return [Contact(a.Definition.Id, b.Definition.Id, SphereSphereFeature,
            a.Position + normal * Fix64.FromRaw(a.Definition.Dimensions.XRaw),
            b.Position - normal * Fix64.FromRaw(b.Definition.Dimensions.XRaw), normal, gap)];
    }

    private static RigidContact[] SphereBox(FreeRigidBody sphere, Box box, bool boxIsA, long marginRaw)
    {
        var local = box.Rotation.Transpose().Transform(sphere.Position - box.Body.Position);
        var clamped = new PhysicsVector3(Clamp(local.XRaw, -box.Extent(0), box.Extent(0)),
            Clamp(local.YRaw, -box.Extent(1), box.Extent(1)), Clamp(local.ZRaw, -box.Extent(2), box.Extent(2)));
        PhysicsVector3 normal, boxWitness;
        long gap;
        uint code = 0;
        if (local != clamped)
        {
            boxWitness = box.Body.Position + box.Rotation.Transform(clamped);
            var delta = boxWitness - sphere.Position;
            // With quantized transforms a point just outside can map back onto its
            // closest point. Its local clamp direction still supplies a stable normal.
            normal = delta == PhysicsVector3.Zero ? Normalize(box.Rotation.Transform(clamped - local)) : Normalize(delta);
            gap = checked(delta.LengthRaw() - sphere.Definition.Dimensions.XRaw);
            for (int axis = 0; axis < 3; axis++)
            {
                uint side = Component(local, axis) < -box.Extent(axis) ? 1u : Component(local, axis) > box.Extent(axis) ? 2u : 0u;
                code |= side << (axis * 2);
            }
        }
        else
        {
            // Exit-face order is -X,+X,-Y,+Y,-Z,+Z. The inward normal ensures
            // that applying -J*n to the enclosed sphere moves it toward the exit.
            int face = 0;
            long distance = checked(local.XRaw + box.Extent(0));
            for (int candidate = 1; candidate < 6; candidate++)
            {
                int axis = candidate / 2; bool positive = (candidate & 1) != 0;
                long d = positive ? checked(box.Extent(axis) - Component(local, axis)) : checked(Component(local, axis) + box.Extent(axis));
                if (d < distance) { distance = d; face = candidate; }
            }
            int selectedAxis = face / 2; int sign = (face & 1) != 0 ? 1 : -1;
            var exitNormal = Normalize(box.Axis(selectedAxis)) * Fix64.FromInt64(sign);
            normal = -exitNormal;
            boxWitness = box.Body.Position + box.Rotation.Transform(WithComponent(local, selectedAxis, sign * box.Extent(selectedAxis)));
            gap = checked(-sphere.Definition.Dimensions.XRaw - distance);
            code = 64u | (uint)face;
        }
        if (gap > marginRaw) return [];
        var sphereWitness = sphere.Position + normal * Fix64.FromRaw(sphere.Definition.Dimensions.XRaw);
        var contact = Contact(sphere.Definition.Id, box.Body.Definition.Id,
            SphereBoxFeature | (boxIsA ? 1UL << 16 : 0) | code, sphereWitness, boxWitness, normal, gap);
        if (boxIsA) contact = contact with { BodyA = box.Body.Definition.Id, BodyB = sphere.Definition.Id, Normal = -normal };
        return [contact];
    }

    private static RigidContact[] BoxBox(Box a, Box b, long marginRaw)
    {
        var delta = b.Body.Position - a.Body.Position;
        var best = new SatResult(-1, PhysicsVector3.Zero, long.MinValue);
        // Strictly greater signed gap replaces the winner. Exact ties retain
        // A X/Y/Z, B X/Y/Z, then AXxBX, AXxBY ... AZxBZ in this order.
        // For two identity frames all later axes either vanish or repeat
        // the first three after canonicalization. Strict ties keep A's axis.
        int axisCount = a.Body.Orientation == PhysicsQuaternion.Identity && b.Body.Orientation == PhysicsQuaternion.Identity ? 3 : 15;
        for (int index = 0; index < axisCount; index++)
        {
            PhysicsVector3 axis;
            if (index < 3) axis = Normalize(a.Axis(index));
            else if (index < 6) axis = Normalize(b.Axis(index - 3));
            else
            {
                int cross = index - 6;
                if (!CrossAxis(a.Axis(cross / 3), b.Axis(cross % 3), out axis)) continue;
            }
            axis = CanonicalAxis(axis);
            long separation = Dot(delta, axis);
            long gap = checked(Abs(separation) - Radius(a, axis) - Radius(b, axis));
            if (gap > marginRaw) return [];
            var normal = separation < 0 ? -axis : axis;
            if (gap > best.GapRaw) best = new(index, normal, gap);
        }
        return best.AxisIndex < 6 ? FaceContacts(a, b, best, marginRaw) : EdgeContact(a, b, best);
    }

    private static long Radius(Box box, PhysicsVector3 axis)
    {
        Int128 sum = checked(checked((Int128)Abs(Dot(axis, box.X)) * box.Extent(0)
            + (Int128)Abs(Dot(axis, box.Y)) * box.Extent(1)) + (Int128)Abs(Dot(axis, box.Z)) * box.Extent(2));
        return PhysicsMath.RoundProductSum(sum);
    }

    // The unclipped incident rectangle contributes four distinct corners.
    // Preserve the ordinary vertex masks, midpoint rounding and sort keys.
    private static RigidContact[] HorizontalFace(uint a, uint b, Box incident, int faceBits, ulong feature,
        PhysicsVector3 normal, long gap, bool boundaryX = false, bool boundaryZ = false)
    {
        var result = new RigidContact[4];
        for (int i = 0; i < 4; i++)
        {
            int bits = faceBits | (i & 1) | ((i & 2) << 1);
            var vertex = incident.Vertex(bits);
            ulong key = feature == PlaneFeature ? feature | (uint)bits : feature | (1UL << (bits + 8));
            // Clip retains provenance for a corner exactly on a side.
            if (boundaryX) key |= 1UL << (bits & 1);
            if (boundaryZ) key |= 1UL << (2 + (bits >> 2));
            var other = vertex - (feature == PlaneFeature ? -normal : normal) * Fix64.FromRaw(gap);
            result[i] = Contact(a, b, key, vertex, other, normal, gap);
        }
        return result;
    }

    private static RigidContact[] FaceContacts(Box a, Box b, SatResult sat, long marginRaw)
    {
        bool referenceA = sat.AxisIndex < 3;
        var reference = referenceA ? a : b; var incident = referenceA ? b : a;
        int referenceAxis = referenceA ? sat.AxisIndex : sat.AxisIndex - 3;
        var outward = referenceA ? sat.Normal : -sat.Normal;
        int referenceSign = Dot(outward, reference.Axis(referenceAxis)) < 0 ? -1 : 1;
        int referenceFace = referenceAxis * 2 + (referenceSign > 0 ? 1 : 0);
        var center = reference.Body.Position + reference.Axis(referenceAxis) * Fix64.FromRaw(referenceSign * reference.Extent(referenceAxis));
        int incidentAxis = 0;
        long largest = Abs(Dot(outward, incident.X));
        for (int i = 1; i < 3; i++)
        {
            long d = Abs(Dot(outward, incident.Axis(i)));
            if (d > largest) { largest = d; incidentAxis = i; }
        }
        int incidentSign = Dot(outward, incident.Axis(incidentAxis)) > 0 ? -1 : 1;
        int incidentFace = incidentAxis * 2 + (incidentSign > 0 ? 1 : 0);
        var tangent = OtherAxes(incidentAxis);
        int faceBits = incidentSign > 0 ? 1 << incidentAxis : 0;
        if (sat.AxisIndex == 1 && a.Body.Orientation == PhysicsQuaternion.Identity &&
            b.Body.Orientation == PhysicsQuaternion.Identity &&
            a.Body.Position.XRaw == b.Body.Position.XRaw && a.Body.Position.ZRaw == b.Body.Position.ZRaw &&
            b.Extent(0) > 0 && b.Extent(2) > 0 && b.Extent(0) <= a.Extent(0) && b.Extent(2) <= a.Extent(2))
        {
            ulong feature = FaceFeature | (1UL << 32) | (ulong)referenceFace << 24 | (ulong)incidentFace << 20;
            return HorizontalFace(a.Body.Definition.Id, b.Body.Definition.Id, b, faceBits, feature, sat.Normal, sat.GapRaw,
                b.Extent(0) == a.Extent(0), b.Extent(2) == a.Extent(2));
        }
        int[] corners = [faceBits, faceBits | 1 << tangent.First, faceBits | 1 << tangent.First | 1 << tangent.Second, faceBits | 1 << tangent.Second];
        var polygon = new List<ClipVertex>(8);
        foreach (int bits in corners) polygon.Add(new(incident.Vertex(bits), (byte)(1 << bits), 0));
        var referenceTangents = OtherAxes(referenceAxis);
        int[] clipAxes = [referenceTangents.First, referenceTangents.First, referenceTangents.Second, referenceTangents.Second];
        for (int side = 0; side < 4 && polygon.Count != 0; side++)
        {
            int sign = (side & 1) != 0 ? 1 : -1;
            var planeNormal = Normalize(reference.Axis(clipAxes[side])) * Fix64.FromInt64(sign);
            var planePoint = center + reference.Axis(clipAxes[side]) * Fix64.FromRaw(sign * reference.Extent(clipAxes[side]));
            polygon = Clip(polygon, planePoint, planeNormal, side);
        }
        var candidates = new List<RigidContact>(polygon.Count);
        foreach (var vertex in polygon)
        {
            long gap = Dot(vertex.Point - center, outward);
            if (gap > marginRaw) continue;
            ulong feature = FaceFeature | (referenceA ? 1UL << 32 : 0) | (ulong)referenceFace << 24
                | (ulong)incidentFace << 20 | (ulong)vertex.VertexMask << 8 | vertex.PlaneMask;
            candidates.Add(Contact(a.Body.Definition.Id, b.Body.Definition.Id, feature,
                vertex.Point, vertex.Point - outward * Fix64.FromRaw(gap), sat.Normal, gap));
        }
        return Reduce(candidates);
    }

    private static List<ClipVertex> Clip(List<ClipVertex> input, PhysicsVector3 planePoint, PhysicsVector3 planeNormal, int planeIndex)
    {
        var output = new List<ClipVertex>(input.Count + 1);
        var previous = input[^1]; long previousDistance = Dot(previous.Point - planePoint, planeNormal);
        foreach (var current in input)
        {
            long distance = Dot(current.Point - planePoint, planeNormal);
            bool previousInside = previousDistance <= 0, inside = distance <= 0;
            if (previousInside != inside)
            {
                // Interpolate each raw coordinate directly with one rational RNE,
                // rather than quantizing a Q32.32 interpolation parameter first.
                var point = Interpolate(previous.Point, current.Point, previousDistance, checked((Int128)previousDistance - distance));
                byte planes = (byte)((previous.PlaneMask & current.PlaneMask) | 1 << planeIndex);
                output.Add(new(point, (byte)(previous.VertexMask | current.VertexMask), planes));
            }
            // Preserve active boundary provenance when an authored corner already
            // lies on the plane. Future intersections on this clipping edge then
            // keep both boundary bits instead of losing the earlier plane identity.
            if (inside) output.Add(distance == 0 ? current with { PlaneMask = (byte)(current.PlaneMask | 1 << planeIndex) } : current);
            previous = current; previousDistance = distance;
        }
        return output;
    }

    private static RigidContact[] EdgeContact(Box a, Box b, SatResult sat)
    {
        int pair = sat.AxisIndex - 6, axisA = pair / 3, axisB = pair % 3;
        var edgeA = SupportEdge(a, axisA, sat.Normal);
        var edgeB = SupportEdge(b, axisB, -sat.Normal);
        ClosestSegmentPoints(edgeA.Start, edgeA.End, edgeB.Start, edgeB.End, out var pointA, out var pointB);
        ulong feature = EdgeFeature | (ulong)axisA << 20 | (ulong)axisB << 16
            | (ulong)edgeA.SignBits << 8 | (uint)edgeB.SignBits;
        return [Contact(a.Body.Definition.Id, b.Body.Definition.Id, feature, pointA, pointB, sat.Normal, sat.GapRaw)];
    }

    private static (PhysicsVector3 Start, PhysicsVector3 End, int SignBits) SupportEdge(Box box, int axis, PhysicsVector3 direction)
    {
        int bits = 0;
        for (int i = 0; i < 3; i++)
            if (i != axis && Dot(direction, box.Axis(i)) > 0) bits |= 1 << i; // Exact support ties choose negative.
        return (box.Vertex(bits), box.Vertex(bits | 1 << axis), bits);
    }

    private static void ClosestSegmentPoints(PhysicsVector3 p, PhysicsVector3 pEnd, PhysicsVector3 q, PhysicsVector3 qEnd,
        out PhysicsVector3 pointP, out PhysicsVector3 pointQ)
    {
        var d = pEnd - p; var e = qEnd - q; var r = p - q;
        // Raw segment dot products are exact Q64.64. Their determinant may exceed
        // Int128 even within the shape bounds, so this small helper uses exact
        // integer rationals. No near-parallel epsilon changes the edge geometry.
        BigInteger dd = ExactDot(d, d), ee = ExactDot(e, e), de = ExactDot(d, e);
        BigInteger dr = ExactDot(d, r), er = ExactDot(e, r);
        BigInteger determinant = dd * ee - de * de;
        BigInteger sNumerator = determinant > 0 ? de * er - dr * ee : 0;
        BigInteger sDenominator = determinant > 0 ? determinant : BigInteger.One;
        sNumerator = BigInteger.Clamp(sNumerator, 0, sDenominator);
        BigInteger tNumerator = de * sNumerator + er * sDenominator;
        BigInteger tDenominator = ee * sDenominator;
        if (tNumerator < 0)
        {
            tNumerator = 0; tDenominator = BigInteger.One;
            sNumerator = BigInteger.Clamp(-dr, 0, dd); sDenominator = dd;
        }
        else if (tNumerator > tDenominator)
        {
            tNumerator = BigInteger.One; tDenominator = BigInteger.One;
            sNumerator = BigInteger.Clamp(de - dr, 0, dd); sDenominator = dd;
        }
        pointP = Interpolate(p, pEnd, sNumerator, sDenominator);
        pointQ = Interpolate(q, qEnd, tNumerator, tDenominator);
    }

    private static BigInteger ExactDot(PhysicsVector3 left, PhysicsVector3 right) =>
        (BigInteger)left.XRaw * right.XRaw + (BigInteger)left.YRaw * right.YRaw + (BigInteger)left.ZRaw * right.ZRaw;

    private static RigidContact Contact(uint a, uint b, ulong feature, PhysicsVector3 firstWitness,
        PhysicsVector3 secondWitness, PhysicsVector3 normal, long gap) =>
        new(a, b, feature, Midpoint(firstWitness, secondWitness), normal, gap < 0 ? checked(-gap) : 0);

    private static PhysicsVector3 Midpoint(PhysicsVector3 first, PhysicsVector3 second) => new(
        RoundRatio((Int128)first.XRaw + second.XRaw, 2), RoundRatio((Int128)first.YRaw + second.YRaw, 2),
        RoundRatio((Int128)first.ZRaw + second.ZRaw, 2));

    private static RigidContact[] Reduce(List<RigidContact> candidates)
    {
        // Deduplicate exact shared world points. Sorted features make the retained
        // identity explicit, independently of polygon clipping enumeration.
        candidates.Sort(static (left, right) => left.FeatureId.CompareTo(right.FeatureId));
        var unique = new List<RigidContact>(candidates.Count);
        foreach (var candidate in candidates)
            if (!unique.Any(c => c.Point == candidate.Point)) unique.Add(candidate);
        if (unique.Count <= 4) return unique.ToArray();
        var selected = new List<RigidContact>(4);
        int deepest = 0;
        for (int i = 1; i < unique.Count; i++)
            if (unique[i].PenetrationRaw > unique[deepest].PenetrationRaw) deepest = i;
        selected.Add(unique[deepest]); unique.RemoveAt(deepest);
        while (selected.Count < 4)
        {
            int winner = 0; UInt128 largestMinimum = 0;
            for (int i = 0; i < unique.Count; i++)
            {
                UInt128 minimum = UInt128.MaxValue;
                foreach (var accepted in selected)
                {
                    UInt128 distance = SquaredDistance(unique[i].Point, accepted.Point);
                    if (distance < minimum) minimum = distance;
                }
                if (minimum > largestMinimum) { largestMinimum = minimum; winner = i; }
            }
            selected.Add(unique[winner]); unique.RemoveAt(winner);
        }
        selected.Sort(static (left, right) => left.FeatureId.CompareTo(right.FeatureId));
        return selected.ToArray();
    }

    private static UInt128 SquaredDistance(PhysicsVector3 first, PhysicsVector3 second)
    {
        var d = first - second;
        return checked(checked((UInt128)((Int128)d.XRaw * d.XRaw) + (UInt128)((Int128)d.YRaw * d.YRaw))
            + (UInt128)((Int128)d.ZRaw * d.ZRaw));
    }

    private static PhysicsVector3 Normalize(PhysicsVector3 vector)
    {
        long maximum = Math.Max(Abs(vector.XRaw), Math.Max(Abs(vector.YRaw), Abs(vector.ZRaw)));
        if (maximum == 0) throw new RigidBodyException("RIGID_CONTACT_NORMAL");
        return NormalizeScaled(new(RoundRatio((Int128)vector.XRaw * S, maximum),
            RoundRatio((Int128)vector.YRaw * S, maximum), RoundRatio((Int128)vector.ZRaw * S, maximum)));
    }

    private static PhysicsVector3 NormalizeScaled(PhysicsVector3 scaled)
    {
        var unit = scaled / Fix64.FromRaw(scaled.LengthRaw());
        if (Int128.Abs((Int128)Dot(unit, unit) - S) > 8) throw new RigidBodyException("RIGID_CONTACT_NORMAL");
        return unit;
    }

    private static bool CrossAxis(PhysicsVector3 left, PhysicsVector3 right, out PhysicsVector3 axis)
    {
        Int128 x = checked((Int128)left.YRaw * right.ZRaw - (Int128)left.ZRaw * right.YRaw);
        Int128 y = checked((Int128)left.ZRaw * right.XRaw - (Int128)left.XRaw * right.ZRaw);
        Int128 z = checked((Int128)left.XRaw * right.YRaw - (Int128)left.YRaw * right.XRaw);
        Int128 maximum = Int128.Max(Int128.Abs(x), Int128.Max(Int128.Abs(y), Int128.Abs(z)));
        if (maximum == 0) { axis = PhysicsVector3.Zero; return false; }
        // Skip only an exact zero unrounded cross. Maximum-component rescaling
        // retains even an axis whose ordinary Q32.32 cross would round to zero.
        axis = NormalizeScaled(new(RoundRatio(checked(x * S), maximum),
            RoundRatio(checked(y * S), maximum), RoundRatio(checked(z * S), maximum)));
        return true;
    }

    private static PhysicsVector3 CanonicalAxis(PhysicsVector3 axis)
    {
        long first = axis.XRaw != 0 ? axis.XRaw : axis.YRaw != 0 ? axis.YRaw : axis.ZRaw;
        return first < 0 ? -axis : axis;
    }

    private static PhysicsVector3 Interpolate(PhysicsVector3 first, PhysicsVector3 second, Int128 numerator, Int128 denominator) => new(
        RoundRatio(checked((Int128)first.XRaw * denominator + checked(((Int128)second.XRaw - first.XRaw) * numerator)), denominator),
        RoundRatio(checked((Int128)first.YRaw * denominator + checked(((Int128)second.YRaw - first.YRaw) * numerator)), denominator),
        RoundRatio(checked((Int128)first.ZRaw * denominator + checked(((Int128)second.ZRaw - first.ZRaw) * numerator)), denominator));

    private static PhysicsVector3 Interpolate(PhysicsVector3 first, PhysicsVector3 second, BigInteger numerator, BigInteger denominator) => new(
        RoundRatio((BigInteger)first.XRaw * denominator + ((BigInteger)second.XRaw - first.XRaw) * numerator, denominator),
        RoundRatio((BigInteger)first.YRaw * denominator + ((BigInteger)second.YRaw - first.YRaw) * numerator, denominator),
        RoundRatio((BigInteger)first.ZRaw * denominator + ((BigInteger)second.ZRaw - first.ZRaw) * numerator, denominator));

    private static long RoundRatio(Int128 numerator, Int128 denominator)
    {
        if (denominator == 0) throw new DivideByZeroException();
        bool negative = (numerator < 0) != (denominator < 0);
        static UInt128 Magnitude(Int128 value) => value < 0 ? (UInt128)(-(value + 1)) + 1 : (UInt128)value;
        UInt128 n = Magnitude(numerator), d = Magnitude(denominator), q = n / d, r = n % d;
        if (r > d - r || r == d - r && (q & 1) != 0) q++;
        if (!negative) return checked((long)q);
        if (q > (UInt128)1 << 63) throw new OverflowException();
        return q == (UInt128)1 << 63 ? long.MinValue : checked(-(long)q);
    }

    private static long RoundRatio(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.IsZero) throw new DivideByZeroException();
        bool negative = numerator.Sign != 0 && numerator.Sign != denominator.Sign;
        BigInteger d = BigInteger.Abs(denominator);
        BigInteger q = BigInteger.DivRem(BigInteger.Abs(numerator), d, out var r);
        if (r > d - r || r == d - r && !q.IsEven) q++;
        return checked((long)(negative ? -q : q));
    }

    private static (int First, int Second) OtherAxes(int axis) => axis switch { 0 => (1, 2), 1 => (0, 2), 2 => (0, 1), _ => throw new ArgumentOutOfRangeException(nameof(axis)) };
    // Query authoring accepts either quaternion sign on its own local value copy;
    // body validity remains strict after canonicalization, as in world construction.
    private static FreeRigidBody CanonicalBody(FreeRigidBody body) => body with { Orientation = body.Orientation.Canonicalize() };
    private static long Dot(PhysicsVector3 first, PhysicsVector3 second) => PhysicsVector3.Dot(first, second).Raw;
    private static long Abs(long value) => value < 0 ? checked(-value) : value;
    private static long Clamp(long value, long minimum, long maximum) => Math.Clamp(value, minimum, maximum);
    private static long Component(PhysicsVector3 vector, int index) => index switch { 0 => vector.XRaw, 1 => vector.YRaw, 2 => vector.ZRaw, _ => throw new ArgumentOutOfRangeException(nameof(index)) };
    private static PhysicsVector3 WithComponent(PhysicsVector3 vector, int axis, long raw) => axis switch
    { 0 => vector with { XRaw = raw }, 1 => vector with { YRaw = raw }, 2 => vector with { ZRaw = raw }, _ => throw new ArgumentOutOfRangeException(nameof(axis)) };
}
