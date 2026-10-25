using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

namespace Engine.Gameplay.Scene;

/// <summary>Uses the fixed dimensions retained by PrimitiveFactory. No mesh-to-simulation float conversion.</summary>
public static class PrimitivePhysics
{
    /// <summary>Check retained primitive dimensions before CreateBody; no geometry/body is allocated.
    /// Plane still requires CreatePlane. After creation use RigidDynamicsWorld.ValidateBody, then ValidateConfiguration.</summary>
    public static RigidProfileValidation ValidateBodyDimensions(PrimitiveAsset primitive)
    {
        ArgumentNullException.ThrowIfNull(primitive);
        var kind = BodyKind(primitive); var d = primitive.Dimensions;
        return RigidGeometry.ValidatePrimitiveDimensions(kind, new(d.XRaw, d.YRaw, d.ZRaw));
    }
    private static RigidGeometryKind BodyKind(PrimitiveAsset primitive) => primitive.Kind switch
    {
        PrimitiveKind.Box => RigidGeometryKind.Box, PrimitiveKind.Sphere => RigidGeometryKind.Sphere,
        PrimitiveKind.Capsule => RigidGeometryKind.Capsule,
        _ => throw new AssetImportException("PRIMITIVE_PHYSICS_BODY", primitive.Id, "Plane requires a finite static mesh collider.")
    };
    public static ContactBody CreateBody(PrimitiveAsset primitive, uint colliderId, Fix64 mass,
        PhysicsVector3 position, PhysicsQuaternion? orientation = null, bool isStatic = false,
        PhysicsVector3 velocity = default, PhysicsVector3 angularMomentum = default)
    {
        ArgumentNullException.ThrowIfNull(primitive);
        var d = primitive.Dimensions;
        var kind = BodyKind(primitive);
        return RigidShapeMassProperties.CreateBody(colliderId, mass.Raw, new(kind, new(d.XRaw, d.YRaw, d.ZRaw)),
            position, velocity, orientation, angularMomentum, isStatic);
    }

    /// <summary>Finite XZ plane, with fixed rotation baked into two triangles. Existing mesh quantization/limits apply.</summary>
    public static RigidStaticMeshCollider CreatePlane(PrimitiveAsset primitive, uint colliderId,
        PhysicsVector3 position, PhysicsQuaternion? orientation = null)
    {
        ArgumentNullException.ThrowIfNull(primitive);
        if (primitive.Kind != PrimitiveKind.Plane) throw new AssetImportException("PRIMITIVE_PHYSICS_PLANE", primitive.Id);
        var d = primitive.Dimensions; var rotation = (orientation ?? PhysicsQuaternion.Identity).ToMatrix3();
        var a = rotation * new PhysicsVector3(-d.XRaw, 0, -d.ZRaw);
        var b = rotation * new PhysicsVector3(d.XRaw, 0, -d.ZRaw);
        var c = rotation * new PhysicsVector3(d.XRaw, 0, d.ZRaw);
        var e = rotation * new PhysicsVector3(-d.XRaw, 0, d.ZRaw);
        return new(colliderId, RigidStaticMesh.Cook([new(1, a, c, b), new(2, a, e, c)]), position);
    }
}

/// <summary>One-way, row-vector presentation of an authoritative fixed pose.</summary>
public static class PhysicsPresentation
{
    private static float Float(long raw) => (float)(raw / (double)Fix64.Scale);
    public static Matrix4x4 World(PhysicsVector3 position, PhysicsQuaternion orientation)
    {
        var r = orientation.ToMatrix3();
        return new(Float(r.M11Raw), Float(r.M21Raw), Float(r.M31Raw), 0,
            Float(r.M12Raw), Float(r.M22Raw), Float(r.M32Raw), 0,
            Float(r.M13Raw), Float(r.M23Raw), Float(r.M33Raw), 0,
            Float(position.XRaw), Float(position.YRaw), Float(position.ZRaw), 1);
    }
}
