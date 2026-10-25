using System.Numerics;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Gameplay.Scene;

/// <summary>Read-only sphere sweeps over the existing bounded physics query. Pass the current World on every call after a Session step/restore.</summary>
public static class CameraPhysicsObstruction
{
    public static CameraObstruction Resolve(RigidDynamicsWorld world, CameraObstructionProbe probe, RigidQueryFilter? filter = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        float length = Vector3.Distance(probe.Pivot, probe.Eye);
        if (!CameraRigMath.Finite(probe.Pivot) || !CameraRigMath.Finite(probe.Eye) || !float.IsFinite(length) || length > 64
            || !float.IsFinite(probe.Radius) || probe.Radius < .125f || probe.Radius > 4 || !float.IsFinite(probe.Skin) || probe.Skin < 0
            || Max(probe.Pivot) > 1024 || Max(probe.Eye) > 1024) throw new GameException("CAMERA_PHYSICS_BOUNDS");
        var source = Point(probe.Pivot); var radius = Fix64.FromRaw(Raw(probe.Radius));
        // 0.124m leaves a fixed-point rounding guard under the existing 1/8m translation-component limit.
        int count = Math.Max(1, (int)MathF.Ceiling(length / .124f)); var current = source;
        for (int i = 0; i < count; i++)
        {
            var endpoint = Point(Vector3.Lerp(probe.Pivot, probe.Eye, (i + 1f) / count)); var shape = RigidQueryShape.Sphere(current, radius);
            var hits = world.Queries.ShapeCastAll(shape, endpoint - current, filter ?? RigidQueryFilter.Solid());
            if (hits.Length != 0)
            {
                var hit = hits[0]; float prefix = Vector3.Distance(probe.Pivot, Float(current));
                float allowed = Math.Clamp(prefix + (float)(hit.DistanceRaw / (double)Fix64.Scale) - probe.Skin, 0, length);
                return new(allowed, i == 0 && hit.StartedInside);
            }
            current = endpoint;
        }
        return new(length);
    }
    private static float Max(Vector3 p) => Math.Max(Math.Abs(p.X), Math.Max(Math.Abs(p.Y), Math.Abs(p.Z)));
    private static long Raw(float n) => checked((long)Math.Round((double)n * Fix64.Scale, MidpointRounding.ToEven));
    private static PhysicsVector3 Point(Vector3 p) => new(Raw(p.X), Raw(p.Y), Raw(p.Z));
    private static Vector3 Float(PhysicsVector3 p) => new((float)(p.XRaw / (double)Fix64.Scale), (float)(p.YRaw / (double)Fix64.Scale), (float)(p.ZRaw / (double)Fix64.Scale));
}
