using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

public static partial class RigidCollision
{
    /// <summary>
    /// A caller-prepared current-pose box. The caller validates/canonicalizes the
    /// body exactly as its former query path did; preparation does not relax the
    /// body or child-pose contract. Rebuild after a pose or definition change.
    /// </summary>
    internal readonly struct PreparedBox
    {
        internal readonly FreeRigidBody Body;
        internal readonly PhysicsMatrix3 Rotation;
        internal readonly PhysicsVector3 X, Y, Z;

        internal PreparedBox(FreeRigidBody body)
        {
            if (body.Definition.Shape != RigidShape.Box)
                throw new RigidBodyException("RIGID_CONTACT_SHAPE");
            var box = MakeBox(body);
            Body = body; Rotation = box.Rotation;
            X = box.X; Y = box.Y; Z = box.Z;
        }
    }

    /// <summary>
    /// Private workspace of one sequential collision-batch owner. Four initial
    /// vertices and four clip passes, each emitting at most two vertices per
    /// input, give the conservative capacity 4*2^4=64 even with rounded or
    /// duplicate vertices. No geometric convexity assumption supplies the bound.
    /// The retained manifold has at most four contacts. Do not share an instance
    /// between concurrent workers. BigInteger edge arithmetic keeps its existing
    /// internal allocations; the face path creates no per-pair arrays or lists.
    /// </summary>
    internal sealed class BoxWorkspace
    {
        internal const int ContactCapacity = 4;
        private const int ClipCapacity = 64;
        private readonly ClipVertex[] _clipFirst = new ClipVertex[ClipCapacity];
        private readonly ClipVertex[] _clipSecond = new ClipVertex[ClipCapacity];
        private readonly RigidContact[] _candidates = new RigidContact[ClipCapacity];

        internal Span<RigidContact> Output => _output;
        private readonly RigidContact[] _output = new RigidContact[ContactCapacity];

        internal int Between(in PreparedBox first, in PreparedBox second, Span<RigidContact> output, long marginRaw)
        {
            if (output.Length < ContactCapacity) throw new ArgumentException("Four contact slots are required.", nameof(output));
            if (first.Body.Definition.Id == second.Body.Definition.Id) throw new RigidBodyException("RIGID_CONTACT_ID");
            var preparedA = first.Body.Definition.Id < second.Body.Definition.Id ? first : second;
            var preparedB = first.Body.Definition.Id < second.Body.Definition.Id ? second : first;
            var a = AsBox(preparedA); var b = AsBox(preparedB);
            var delta = b.Body.Position - a.Body.Position;
            var best = new SatResult(-1, PhysicsVector3.Zero, long.MinValue);
            // Same SAT order, strict winner comparison, normalization and tie
            // selection as the independent array-returning BoxBox oracle.
            for (int index = 0; index < 15; index++)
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
                if (gap > marginRaw) return 0;
                var normal = separation < 0 ? -axis : axis;
                if (gap > best.GapRaw) best = new(index, normal, gap);
            }
            if (best.AxisIndex < 6) return Faces(a, b, best, output, marginRaw);
            int pair = best.AxisIndex - 6, axisA = pair / 3, axisB = pair % 3;
            var edgeA = SupportEdge(a, axisA, best.Normal);
            var edgeB = SupportEdge(b, axisB, -best.Normal);
            ClosestSegmentPoints(edgeA.Start, edgeA.End, edgeB.Start, edgeB.End, out var pointA, out var pointB);
            ulong feature = EdgeFeature | (ulong)axisA << 20 | (ulong)axisB << 16
                | (ulong)edgeA.SignBits << 8 | (uint)edgeB.SignBits;
            output[0] = Contact(a.Body.Definition.Id, b.Body.Definition.Id, feature, pointA, pointB, best.Normal, best.GapRaw);
            return 1;
        }

        internal int AgainstPlane(in PreparedBox prepared, RigidPlane plane, Span<RigidContact> output, long marginRaw)
        {
            if (output.Length < ContactCapacity) throw new ArgumentException("Four contact slots are required.", nameof(output));
            var body = prepared.Body;
            if (body.Definition.Id == plane.Id) throw new RigidBodyException("RIGID_CONTACT_ID");
            long authoredLength = plane.Normal.LengthRaw();
            plane = plane with
            {
                Normal = Normalize(plane.Normal),
                OffsetRaw = (Fix64.FromRaw(plane.OffsetRaw) / Fix64.FromRaw(authoredLength)).Raw
            };
            var normal = -plane.Normal; var box = AsBox(prepared);
            int count = 0;
            for (int bits = 0; bits < 8; bits++)
            {
                var witness = box.Vertex(bits);
                long gap = checked(Dot(plane.Normal, witness) - plane.OffsetRaw);
                if (gap <= marginRaw)
                    _candidates[count++] = Contact(body.Definition.Id, plane.Id, PlaneFeature | (uint)bits, witness,
                        witness - plane.Normal * Fix64.FromRaw(gap), normal, gap);
            }
            return ReduceInto(count, output);
        }

        private int Faces(Box a, Box b, SatResult sat, Span<RigidContact> output, long marginRaw)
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
            _clipFirst[0] = new(incident.Vertex(faceBits), (byte)(1 << faceBits), 0);
            int bits = faceBits | 1 << tangent.First;
            _clipFirst[1] = new(incident.Vertex(bits), (byte)(1 << bits), 0);
            bits |= 1 << tangent.Second;
            _clipFirst[2] = new(incident.Vertex(bits), (byte)(1 << bits), 0);
            bits = faceBits | 1 << tangent.Second;
            _clipFirst[3] = new(incident.Vertex(bits), (byte)(1 << bits), 0);
            int polygonCount = 4;
            var polygon = _clipFirst; var scratch = _clipSecond;
            var referenceTangents = OtherAxes(referenceAxis);
            for (int side = 0; side < 4 && polygonCount != 0; side++)
            {
                int clipAxis = side < 2 ? referenceTangents.First : referenceTangents.Second;
                int sign = (side & 1) != 0 ? 1 : -1;
                var planeNormal = Normalize(reference.Axis(clipAxis)) * Fix64.FromInt64(sign);
                var planePoint = center + reference.Axis(clipAxis) * Fix64.FromRaw(sign * reference.Extent(clipAxis));
                polygonCount = ClipInto(polygon.AsSpan(0, polygonCount), scratch, planePoint, planeNormal, side);
                (polygon, scratch) = (scratch, polygon);
            }
            int count = 0;
            for (int i = 0; i < polygonCount; i++)
            {
                var vertex = polygon[i];
                long gap = Dot(vertex.Point - center, outward);
                if (gap > marginRaw) continue;
                ulong feature = FaceFeature | (referenceA ? 1UL << 32 : 0) | (ulong)referenceFace << 24
                    | (ulong)incidentFace << 20 | (ulong)vertex.VertexMask << 8 | vertex.PlaneMask;
                _candidates[count++] = Contact(a.Body.Definition.Id, b.Body.Definition.Id, feature,
                    vertex.Point, vertex.Point - outward * Fix64.FromRaw(gap), sat.Normal, gap);
            }
            return ReduceInto(count, output);
        }

        private static int ClipInto(ReadOnlySpan<ClipVertex> input, Span<ClipVertex> output,
            PhysicsVector3 planePoint, PhysicsVector3 planeNormal, int planeIndex)
        {
            int count = 0;
            var previous = input[^1]; long previousDistance = Dot(previous.Point - planePoint, planeNormal);
            foreach (var current in input)
            {
                long distance = Dot(current.Point - planePoint, planeNormal);
                bool previousInside = previousDistance <= 0, inside = distance <= 0;
                if (previousInside != inside)
                {
                    var point = Interpolate(previous.Point, current.Point, previousDistance, checked((Int128)previousDistance - distance));
                    byte planes = (byte)((previous.PlaneMask & current.PlaneMask) | 1 << planeIndex);
                    AppendClip(output, ref count, new(point, (byte)(previous.VertexMask | current.VertexMask), planes));
                }
                if (inside) AppendClip(output, ref count,
                    distance == 0 ? current with { PlaneMask = (byte)(current.PlaneMask | 1 << planeIndex) } : current);
                previous = current; previousDistance = distance;
            }
            return count;
        }

        private static void AppendClip(Span<ClipVertex> output, ref int count, ClipVertex vertex)
        {
            if (count == output.Length) throw new RigidBodyException("RIGID_CONTACT_WORKSPACE");
            output[count++] = vertex;
        }

        private int ReduceInto(int count, Span<RigidContact> output)
        {
            // Both List.Sort(Comparison<T>) in the oracle and Span.Sort here use
            // the same runtime comparison-sort implementation. Preserve exact
            // feature ties rather than introduce a new point tie-breaker.
            _candidates.AsSpan(0, count).Sort(static (left, right) => left.FeatureId.CompareTo(right.FeatureId));
            int uniqueCount = 0;
            for (int i = 0; i < count; i++)
            {
                var candidate = _candidates[i];
                bool duplicate = false;
                for (int j = 0; j < uniqueCount; j++)
                    if (_candidates[j].Point == candidate.Point) { duplicate = true; break; }
                if (!duplicate) _candidates[uniqueCount++] = candidate;
            }
            if (uniqueCount <= 4)
            {
                _candidates.AsSpan(0, uniqueCount).CopyTo(output);
                return uniqueCount;
            }
            int deepest = 0;
            for (int i = 1; i < uniqueCount; i++)
                if (_candidates[i].PenetrationRaw > _candidates[deepest].PenetrationRaw) deepest = i;
            output[0] = _candidates[deepest]; RemoveCandidate(deepest, ref uniqueCount);
            int selectedCount = 1;
            while (selectedCount < 4)
            {
                int winner = 0; UInt128 largestMinimum = 0;
                for (int i = 0; i < uniqueCount; i++)
                {
                    UInt128 minimum = UInt128.MaxValue;
                    for (int j = 0; j < selectedCount; j++)
                    {
                        UInt128 distance = SquaredDistance(_candidates[i].Point, output[j].Point);
                        if (distance < minimum) minimum = distance;
                    }
                    if (minimum > largestMinimum) { largestMinimum = minimum; winner = i; }
                }
                output[selectedCount++] = _candidates[winner]; RemoveCandidate(winner, ref uniqueCount);
            }
            output.Slice(0, selectedCount).Sort(static (left, right) => left.FeatureId.CompareTo(right.FeatureId));
            return selectedCount;
        }

        private void RemoveCandidate(int index, ref int count)
        {
            _candidates.AsSpan(index + 1, count - index - 1).CopyTo(_candidates.AsSpan(index));
            count--;
        }
    }

    internal static PreparedBox PrepareBoxUnchecked(FreeRigidBody body) => new(body);

    internal static int BetweenPreparedBoxes(in PreparedBox first, in PreparedBox second, BoxWorkspace workspace,
        Span<RigidContact> output, long marginRaw = ContactMarginRaw) => workspace.Between(first, second, output, marginRaw);

    internal static int AgainstPlanePreparedBox(in PreparedBox box, RigidPlane plane, BoxWorkspace workspace,
        Span<RigidContact> output, long marginRaw = ContactMarginRaw) => workspace.AgainstPlane(box, plane, output, marginRaw);

    private static Box AsBox(in PreparedBox prepared) => new(prepared.Body, prepared.Rotation, prepared.X, prepared.Y, prepared.Z);
}
