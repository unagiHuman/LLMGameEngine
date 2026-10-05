using Engine.Physics;

namespace Samples.PhysicsMutable;

/// <summary>Convenience authoring recipes, not an independent collision/CCD acceptance guarantee.</summary>
public static class MutableAuthoringPresets
{
    private const long S = MutableScene.S;
    public static RigidStaticMesh Mesh(bool ramp)
    {
        long h = S / 2, rise = ramp ? S / 4 : 0;
        return RigidStaticMesh.Cook([
            new(1, new(-h, 0, -h), new(-h, 0, h), new(h, rise, -h)),
            new(2, new(h, rise, -h), new(-h, 0, h), new(h, rise, h))], RigidMeshSidedness.FrontOnly);
    }
    public static RigidPrimitiveDefinition Primitive(RigidGeometryKind kind, long massRaw) => kind switch
    {
        RigidGeometryKind.Sphere => new(kind, new(S / 8, 0, 0), massRaw),
        RigidGeometryKind.Box => new(kind, new(S / 8, S / 8, S / 8), massRaw),
        RigidGeometryKind.Capsule => new(kind, new(S / 8, S / 8, 0), massRaw),
        _ => throw new Engine.Development.DevelopmentException("MUTABLE_GAME_SHAPE")
    };
    public static bool Fits(RigidDynamicsWorld world, ContactBody original, RigidPrimitiveDefinition replacement)
    {
        var geometry = new RigidGeometry(replacement.Kind, replacement.Dimensions);
        var candidate = original with { Geometry = geometry, State = original.State with
            { Definition = new(original.State.Definition.Id, (RigidShape)replacement.Kind, replacement.MassRaw, replacement.Dimensions) } };
        var collision = world.CollisionConfiguration;
        ColliderCollisionFilter Filter(uint id) => collision?.Filters.SingleOrDefault(f => f.Id == id) is { Id: not 0 } value
            ? value : new(id, 1, uint.MaxValue);
        bool Solid(uint id)
        {
            var a = Filter(original.State.Definition.Id); var b = Filter(id);
            return !a.IsTrigger && !b.IsTrigger && (a.Layer & b.Mask) != 0 && (b.Layer & a.Mask) != 0
                && collision?.DisabledPairs.Any(p => p.ColliderA == Math.Min(id, a.Id) && p.ColliderB == Math.Max(id, a.Id)) != true;
        }
        bool Clear(RigidContact[] contacts) => contacts.All(c => c.PenetrationRaw <= RigidContactWorld.SlopRaw);
        foreach (var body in world.Bodies)
            if (body.State.Definition.Id != original.State.Definition.Id && Solid(body.State.Definition.Id)
                && !world.Joints.Any(j => j.BodyA == original.State.Definition.Id && j.BodyB == body.State.Definition.Id
                    || j.BodyB == original.State.Definition.Id && j.BodyA == body.State.Definition.Id)
                && !Clear(RigidShapeCollision.Between(candidate, body))) return false;
        foreach (var plane in world.Planes) if (Solid(plane.Id) && !Clear(RigidShapeCollision.AgainstPlane(candidate, plane))) return false;
        foreach (var mesh in world.Meshes) if (Solid(mesh.Id) && !Clear(RigidMeshCollision.AgainstMesh(candidate, mesh))) return false;
        return true;
    }
}
