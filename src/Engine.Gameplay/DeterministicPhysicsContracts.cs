using Engine.Core.Numerics.Prototypes;

namespace Engine.Gameplay;

/// <summary>A translation-only deterministic sphere world; not the general P4 rigid-body solver.</summary>
public sealed class PhysicsFoundationException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public sealed record PhysicsFoundationSettings(RawVector Gravity, bool FloorEnabled = true,
    long FloorHeightRaw = 0, long FloorRestitutionRaw = 0, long FloorFrictionRaw = Fix64.Scale / 2);

public readonly record struct PhysicsSphere(uint Id, RawVector Position, RawVector Velocity,
    long RadiusRaw, long MassRaw, long RestitutionRaw = 0, long FrictionRaw = Fix64.Scale / 2);

public readonly record struct PhysicsStaticBox(uint Id, RawVector Center, RawVector Half,
    long RestitutionRaw = 0, long FrictionRaw = Fix64.Scale / 2);

public readonly record struct PhysicsImpulse(uint BodyId, RawVector Value);
public readonly record struct PhysicsPair(uint First, uint Second);
public readonly record struct PhysicsAabb(RawVector Minimum, RawVector Maximum);
public readonly record struct PhysicsRayHit(uint BodyId, long DistanceRaw, RawVector Point, RawVector Normal);

/// <summary>Normal points from ColliderId towards SphereId. Tangent impulse is applied to SphereId.</summary>
public readonly record struct PhysicsFoundationContact(uint SphereId, uint ColliderId, int Feature,
    RawVector Normal, RawVector Point, long PenetrationRaw, long NormalImpulseRaw, RawVector TangentImpulse);

public sealed record PhysicsFoundationStep(long Tick, int Substeps, int PairCount, int ContactCount,
    long MaximumPenetrationRaw, string SnapshotSha256);

internal static class PhysicsFixedMath
{
    internal static long Mul(long a, long b) => (Fix64.FromRaw(a) * Fix64.FromRaw(b)).Raw;
    internal static long Div(long a, long b) => (Fix64.FromRaw(a) / Fix64.FromRaw(b)).Raw;
    internal static RawVector Add(RawVector a, RawVector b) => new(checked(a.XRaw + b.XRaw), checked(a.YRaw + b.YRaw), checked(a.ZRaw + b.ZRaw));
    internal static RawVector Sub(RawVector a, RawVector b) => new(checked(a.XRaw - b.XRaw), checked(a.YRaw - b.YRaw), checked(a.ZRaw - b.ZRaw));
    internal static RawVector Scale(RawVector a, long b) => new(Mul(a.XRaw, b), Mul(a.YRaw, b), Mul(a.ZRaw, b));
    internal static long Dot(RawVector a, RawVector b) => checked(Mul(a.XRaw, b.XRaw) + Mul(a.YRaw, b.YRaw) + Mul(a.ZRaw, b.ZRaw));
    internal static long Length(RawVector a) => checked((long)SpherePhysics.SqrtNearest(SpherePhysics.SquaredDistance(a, default)));
    internal static RawVector Normalize(RawVector a, long length)
    {
        // A rounded 1raw length can yield (1,1,0) unit components for a tiny delta.
        // Rescale before taking its length to retain direction and a near-unit normal.
        if (length < Fix64.Scale / 4096)
        {
            long largest = checked((long)Int128.Max(Int128.Abs(a.XRaw), Int128.Max(Int128.Abs(a.YRaw), Int128.Abs(a.ZRaw))));
            var scaled = new RawVector(Div(a.XRaw, largest), Div(a.YRaw, largest), Div(a.ZRaw, largest));
            long scaledLength = Length(scaled);
            return new(Div(scaled.XRaw, scaledLength), Div(scaled.YRaw, scaledLength), Div(scaled.ZRaw, scaledLength));
        }
        return new(Div(a.XRaw, length), Div(a.YRaw, length), Div(a.ZRaw, length));
    }
    internal static bool Bounded(RawVector a, long limit) => Int128.Abs(a.XRaw) <= limit && Int128.Abs(a.YRaw) <= limit && Int128.Abs(a.ZRaw) <= limit;
    internal static RawVector ClampLength(RawVector a, long limit)
    {
        long length = Length(a);
        return length > limit ? Scale(a, Div(limit, length)) : a;
    }
    internal static PhysicsPair Pair(uint a, uint b) => a < b ? new(a, b) : new(b, a);
}
