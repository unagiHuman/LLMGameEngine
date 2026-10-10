using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics.Batched;

internal sealed partial class BatchedConstraintSolver
{
    private const int MaximumSurfacePoints = 8;
    private const long MaximumSurfaceImpulse = 2 * MaximumSurfacePoints * MaximumImpulse;
    private struct SurfaceRow
    {
        internal int Start, Count;
        internal byte EligibleMask;
        internal ScalarRow X, Y, Twist;
        internal PhysicsVector3 Normal, TangentX, TangentY, LocalA, LocalB;
        internal long InverseXX, InverseXY, InverseYY, XImpulse, YImpulse, TwistImpulse, MaximumRadius;
        internal bool Coupled;
    }
    private readonly record struct WarmSurface(ContactKey Key, int Start, int Count, byte EligibleMask,
        PhysicsVector3 Normal, PhysicsVector3 LocalA, PhysicsVector3 LocalB, long NormalSum,
        PhysicsVector3 TangentImpulse, long TwistImpulse, long MaximumRadius);
    private SurfaceRow[] _surfaces = [];
    private long[] _surfaceRadii = [];
    private WarmSurface[] _surfaceWarm = [], _nextSurfaceWarm = [];
    private readonly Dictionary<ContactKey, int> _surfaceWarmIndex = new();
    private int _surfaceWarmCount, _surfaceFrictionCount;
    internal bool LegacySurfaceDiagonalPreparation { get; set; }
    internal int SurfaceDiagonalReuseCountForProbe { get; private set; }
    internal int SurfaceDiagonalLegacyMetricCountForProbe { get; private set; }
    internal int ContactManifoldCount { get; private set; }
    internal int SurfaceFrictionFallbackCount { get; private set; }

    private void EnsureSurfaceCapacity(int count)
    {
        if (_surfaces.Length >= count) return;
        int capacity = Math.Min(BatchedRigidWorld.MaximumContacts, Math.Max(count, Math.Max(16, _surfaces.Length * 2)));
        Array.Resize(ref _surfaces, capacity); Array.Resize(ref _surfaceWarm, capacity); Array.Resize(ref _nextSurfaceWarm, capacity);
    }
    private void ResetSurfaceFrom(BatchedConstraintSolver accepted)
    {
        EnsureSurfaceCapacity(accepted._surfaceWarmCount);
        Array.Copy(accepted._surfaceWarm, _surfaceWarm, accepted._surfaceWarmCount);
        _surfaceWarmCount = accepted._surfaceWarmCount;
        ContactManifoldCount = SurfaceFrictionFallbackCount = _surfaceFrictionCount = 0;
        _surfaceWarmIndex.Clear();
    }
    private void PrepareSurfaces(BatchedBodyStore store, BatchedSolverSettings settings)
    {
        ContactManifoldCount = SurfaceFrictionFallbackCount = _surfaceFrictionCount = 0;
        SurfaceDiagonalReuseCountForProbe = SurfaceDiagonalLegacyMetricCountForProbe = 0;
        if (_contactSolveMode != BatchedContactSolveMode.SurfaceManifolds) return;
        EnsureSurfaceCapacity(ContactCount);
        if (_surfaceRadii.Length < ContactCount) Array.Resize(ref _surfaceRadii, _contacts.Length);
        _surfaceWarmIndex.Clear();
        for (int i = 0; i < _surfaceWarmCount; i++) _surfaceWarmIndex.Add(_surfaceWarm[i].Key, i);
        int first = 0;
        while (first < ContactCount)
        {
            int end = first + 1; var key = _warm[first].Key; var normal = _warm[first].Normal;
            while (end < ContactCount && SamePair(key, _warm[end].Key) && _warm[end].Normal == normal) end++;
            int count = end - first;
            if (count > MaximumSurfacePoints) throw new RigidBodyException("BATCHED_SURFACE_POINTS");
            ref var surface = ref _surfaces[ContactManifoldCount++]; surface = default;
            surface.Start = first; surface.Count = count; surface.Normal = normal;
            PhysicsVector3 offsetA = default, offsetB = default, planePoint = default; int eligible = 0;
            Int128 ax = 0, ay = 0, az = 0, bx = 0, by = 0, bz = 0, px = 0, py = 0, pz = 0;
            for (int i = first; i < end; i++)
            {
                _surfaceRadii[i] = 0;
                if (!_contacts[i].FrictionEnabled) continue;
                surface.EligibleMask |= (byte)(1 << (i - first)); eligible++;
                var a = _contacts[i].OffsetA; var b = _contacts[i].OffsetB; var plane = _warm[i].LocalB;
                ax += a.XRaw; ay += a.YRaw; az += a.ZRaw; bx += b.XRaw; by += b.YRaw; bz += b.ZRaw;
                px += plane.XRaw; py += plane.YRaw; pz += plane.ZRaw;
            }
            if (eligible != 0)
            {
                offsetA = Mean(ax, ay, az, eligible); offsetB = Mean(bx, by, bz, eligible); planePoint = Mean(px, py, pz, eligible);
                int a = _contacts[first].Normal.A, b = _contacts[first].Normal.B;
                surface.LocalA = TransformToLocalFrame(store, a, offsetA);
                surface.LocalB = b < 0 ? planePoint : TransformToLocalFrame(store, b, offsetB);
                (surface.TangentX, surface.TangentY) = RigidFrictionSolver.Tangents(normal);
                surface.X = PointRow(store, a, b, offsetA, offsetB, surface.TangentX, 0, settings.SoftnessRaw,
                    -MaximumSurfaceImpulse, MaximumSurfaceImpulse, out long xDiagonal);
                surface.Y = PointRow(store, a, b, offsetA, offsetB, surface.TangentY, 0, settings.SoftnessRaw,
                    -MaximumSurfaceImpulse, MaximumSurfaceImpulse, out long yDiagonal);
                surface.Twist = MakeRow(store, a, b, default, default, -normal, normal,
                    0, settings.SoftnessRaw, -MaximumSurfaceImpulse, MaximumSurfaceImpulse, -1);
                // MakeRow already evaluated the identical left-associated self
                // metric, before softness. Keep both scalar inverses for fallback,
                // and add softness here after X, Y and Twist preparation as before.
                long xx = checked((LegacySurfaceDiagonalPreparation ? BlockMetric(store, surface.X, surface.X) : xDiagonal) + settings.SoftnessRaw);
                long yy = checked((LegacySurfaceDiagonalPreparation ? BlockMetric(store, surface.Y, surface.Y) : yDiagonal) + settings.SoftnessRaw);
                if (LegacySurfaceDiagonalPreparation) SurfaceDiagonalLegacyMetricCountForProbe += 2;
                else SurfaceDiagonalReuseCountForProbe += 2;
                long xy = BatchedLocalBlock.SymmetricAverage(BlockMetric(store, surface.X, surface.Y), BlockMetric(store, surface.Y, surface.X));
                surface.Coupled = BatchedSurfaceFriction.TryInvert(xx, xy, yy, out surface.InverseXX, out surface.InverseXY, out surface.InverseYY);
                if (!surface.Coupled) SurfaceFrictionFallbackCount++;
                _surfaceFrictionCount++;
                for (int i = first; i < end; i++)
                {
                    if (!_contacts[i].FrictionEnabled) continue;
                    var displacement = _contacts[i].OffsetA - offsetA;
                    var tangent = displacement - normal * PhysicsVector3.Dot(displacement, normal);
                    long radius = tangent.LengthRaw();
                    if (b >= 0)
                    {
                        displacement = _contacts[i].OffsetB - offsetB;
                        tangent = displacement - normal * PhysicsVector3.Dot(displacement, normal);
                        radius = DynamicsMath.Divide((Int128)radius + tangent.LengthRaw(), 2);
                    }
                    _surfaceRadii[i] = radius; surface.MaximumRadius = Math.Max(surface.MaximumRadius, radius);
                }
                if (_surfaceWarmIndex.TryGetValue(key, out int oldIndex))
                {
                    var old = _surfaceWarm[oldIndex];
                    if (old.Count == count && old.EligibleMask == surface.EligibleMask
                        && PhysicsVector3.Dot(old.Normal, normal).Raw >= 99 * S / 100
                        && (old.LocalA - surface.LocalA).LengthRaw() <= S / 32 && (old.LocalB - surface.LocalB).LengthRaw() <= S / 32)
                    {
                        surface.XImpulse = PhysicsVector3.Dot(old.TangentImpulse, surface.TangentX).Raw;
                        surface.YImpulse = PhysicsVector3.Dot(old.TangentImpulse, surface.TangentY).Raw;
                        BatchedSurfaceFriction.ClampDisk(ref surface.XImpulse, ref surface.YImpulse, SurfaceFrictionRadius(surface));
                        long twistLimit = SurfaceTwistLimit(surface);
                        surface.TwistImpulse = Math.Clamp(old.TwistImpulse, -twistLimit, twistLimit);
                    }
                }
            }
            _nextSurfaceWarm[ContactManifoldCount - 1] = new(key, first, count, surface.EligibleMask, normal,
                surface.LocalA, surface.LocalB, 0, default, 0, surface.MaximumRadius);
            first = end;
        }
        (_surfaceWarm, _nextSurfaceWarm) = (_nextSurfaceWarm, _surfaceWarm); _surfaceWarmCount = ContactManifoldCount;
    }
    private static PhysicsVector3 Mean(Int128 x, Int128 y, Int128 z, int count) => new(
        DynamicsMath.Divide(x, count), DynamicsMath.Divide(y, count), DynamicsMath.Divide(z, count));
    private static bool SamePair(ContactKey a, ContactKey b) => a.BodyA == b.BodyA && a.BodyB == b.BodyB && a.ChildA == b.ChildA && a.ChildB == b.ChildB;
    private long SurfaceNormalSum(in SurfaceRow surface)
    {
        long sum = 0;
        for (int i = surface.Start; i < surface.Start + surface.Count; i++)
            if (_contacts[i].FrictionEnabled) sum = checked(sum + _contacts[i].NormalImpulse);
        return sum;
    }
    private long SurfaceFrictionRadius(in SurfaceRow surface) => FrictionRadius(SurfaceNormalSum(surface));
    private long SurfaceTwistLimit(in SurfaceRow surface)
    {
        long moment = 0;
        for (int i = surface.Start; i < surface.Start + surface.Count; i++)
            if (_contacts[i].FrictionEnabled) moment = checked(moment + (Fix64.FromRaw(_contacts[i].NormalImpulse) * Fix64.FromRaw(_surfaceRadii[i])).Raw);
        return FrictionRadius(moment);
    }
    private void WarmSurfaces(BatchedBodyStore store)
    {
        for (int i = 0; i < ContactManifoldCount; i++)
        {
            ref var surface = ref _surfaces[i]; if (surface.EligibleMask == 0) continue;
            Apply(store, surface.X, surface.XImpulse); Apply(store, surface.Y, surface.YImpulse); Apply(store, surface.Twist, surface.TwistImpulse);
        }
    }
    private void SolveSurface(BatchedBodyStore store, int index)
    {
        if (LegacySurfaceBodyAccess) SolveSurfaceLegacy(store, index);
        else SolveSurfaceLocal(store, index);
    }
    private void SolveSurfaceLegacy(BatchedBodyStore store, int index)
    {
        ref var surface = ref _surfaces[index];
        for (int i = surface.Start; i < surface.Start + surface.Count; i++)
            SolveRow(store, _contacts[i].Normal, ref _contacts[i].NormalImpulse, 0, MaximumImpulse);
        if (surface.EligibleMask == 0) return;
        long x = surface.XImpulse, y = surface.YImpulse;
        if (surface.Coupled)
        {
            var residualX = -Fix64.FromRaw(Velocity(store, surface.X)) - Fix64.FromRaw(surface.X.Softness) * Fix64.FromRaw(x);
            var residualY = -Fix64.FromRaw(Velocity(store, surface.Y)) - Fix64.FromRaw(surface.Y.Softness) * Fix64.FromRaw(y);
            BatchedSurfaceFriction.Multiply(surface.InverseXX, surface.InverseXY, surface.InverseYY, residualX.Raw, residualY.Raw,
                out long deltaX, out long deltaY);
            x = checked(x + deltaX); y = checked(y + deltaY);
            BatchedSurfaceFriction.ClampDisk(ref x, ref y, SurfaceFrictionRadius(surface));
            Apply(store, surface.X, checked(x - surface.XImpulse)); Apply(store, surface.Y, checked(y - surface.YImpulse));
        }
        else
        {
            // First restore feasibility if normal load decreased; then constrained coordinate descent.
            // Simultaneous diagonal correction plus radial projection can inject energy for anisotropic metrics.
            long radius = SurfaceFrictionRadius(surface);
            BatchedSurfaceFriction.ClampDisk(ref x, ref y, radius);
            Apply(store, surface.X, checked(x - surface.XImpulse)); Apply(store, surface.Y, checked(y - surface.YImpulse));
            long bound = BatchedSurfaceFriction.CoordinateBound(radius, y);
            SolveRow(store, surface.X, ref x, -bound, bound);
            bound = BatchedSurfaceFriction.CoordinateBound(radius, x);
            SolveRow(store, surface.Y, ref y, -bound, bound);
        }
        surface.XImpulse = x; surface.YImpulse = y;
        long twistLimit = SurfaceTwistLimit(surface);
        SolveRow(store, surface.Twist, ref surface.TwistImpulse, -twistLimit, twistLimit);
    }
    private void FinishSurfaceWarmState()
    {
        for (int i = 0; i < ContactManifoldCount; i++)
        {
            ref var surface = ref _surfaces[i];
            _surfaceWarm[i] = _surfaceWarm[i] with { NormalSum = SurfaceNormalSum(surface),
                TangentImpulse = surface.TangentX * Fix64.FromRaw(surface.XImpulse) + surface.TangentY * Fix64.FromRaw(surface.YImpulse),
                TwistImpulse = surface.TwistImpulse };
        }
    }
    private void WriteSurfaceState(BinaryWriter writer)
    {
        if (_contactSolveMode != BatchedContactSolveMode.SurfaceManifolds) return;
        writer.Write(_surfaceWarmCount);
        for (int i = 0; i < _surfaceWarmCount; i++)
        {
            var warm = _surfaceWarm[i]; var key = warm.Key;
            writer.Write(key.BodyA); writer.Write(key.BodyB); writer.Write(key.ChildA); writer.Write(key.ChildB); writer.Write(key.FeatureId);
            writer.Write(warm.Start); writer.Write(warm.Count); writer.Write(warm.EligibleMask);
            WriteVector(writer, warm.Normal); WriteVector(writer, warm.LocalA); WriteVector(writer, warm.LocalB);
            writer.Write(warm.NormalSum); WriteVector(writer, warm.TangentImpulse); writer.Write(warm.TwistImpulse); writer.Write(warm.MaximumRadius);
        }
    }
    private void ReadSurfaceState(BinaryReader reader)
    {
        if (_contactSolveMode != BatchedContactSolveMode.SurfaceManifolds) return;
        int count = reader.ReadInt32();
        if (count < 0 || count > _warmCount || reader.BaseStream.CanSeek && (long)count * 153 > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new RigidBodyException("BATCHED_SURFACE_WARM_COUNT");
        EnsureSurfaceCapacity(count); int next = 0;
        for (int i = 0; i < count; i++)
        {
            var key = new ContactKey(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt64());
            int start = reader.ReadInt32(), points = reader.ReadInt32(); byte mask = reader.ReadByte();
            var normal = ReadVector(reader); var localA = ReadVector(reader); var localB = ReadVector(reader);
            long sum = reader.ReadInt64(); var tangent = ReadVector(reader); long twist = reader.ReadInt64(), radius = reader.ReadInt64();
            if (start != next || points is < 1 or > MaximumSurfacePoints || points > _warmCount - next || mask >= 1 << points)
                throw new RigidBodyException("BATCHED_SURFACE_WARM_GROUP");
            CheckKey(key); CheckNormal(normal);
            if (key != _warm[start].Key) throw new RigidBodyException("BATCHED_SURFACE_WARM_GROUP");
            long normalSum = 0;
            for (int point = 0; point < points; point++)
            {
                var contact = _warm[start + point];
                if (!SamePair(key, contact.Key) || contact.Normal != normal) throw new RigidBodyException("BATCHED_SURFACE_WARM_GROUP");
                if ((mask & 1 << point) != 0) normalSum = checked(normalSum + contact.NormalImpulse);
            }
            if (start + points < _warmCount && SamePair(key, _warm[start + points].Key) && normal == _warm[start + points].Normal)
                throw new RigidBodyException("BATCHED_SURFACE_WARM_GROUP");
            DynamicsMath.Bound(localA, 1040 * S); DynamicsMath.Bound(localB, 1040 * S);
            if (sum != normalSum || radius < 0 || radius > 2080 * S
                || System.Numerics.BitOperations.PopCount((uint)mask) <= 1 && radius != 0 || radius == 0 && twist != 0)
                throw new RigidBodyException("BATCHED_SURFACE_WARM_IMPULSE");
            long limit = checked(2 * sum), tolerance = checked((long)((Int128)limit * 256 >> 32) + 64);
            DynamicsMath.Bound(tangent, MaximumSurfaceImpulse);
            long twistLimit = (Fix64.FromRaw(limit) * Fix64.FromRaw(radius)).Raw;
            if (Math.Abs(PhysicsVector3.Dot(normal, tangent).Raw) > tolerance || tangent.LengthRaw() > limit + tolerance
                || Int128.Abs((Int128)twist) > (Int128)twistLimit + 64
                || mask == 0 && (sum != 0 || tangent != default || twist != 0 || radius != 0 || localA != default || localB != default)
                || sum == 0 && (tangent != default || twist != 0))
                throw new RigidBodyException("BATCHED_SURFACE_WARM_FRICTION");
            _surfaceWarm[i] = new(key, start, points, mask, normal, localA, localB, sum, tangent, twist, radius);
            next = checked(start + points);
        }
        if (next != _warmCount) throw new RigidBodyException("BATCHED_SURFACE_WARM_GROUP");
        _surfaceWarmCount = count;
    }
}
