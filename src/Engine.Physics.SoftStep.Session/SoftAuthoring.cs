using Engine.Physics;

namespace Engine.Physics.SoftStep.Session;

/// <summary>
/// Converts the existing author definitions (RigidDynamicsWorld / MutableRigidSession: Q32.32 values) into SoftStep
/// definitions (float32). Accepted: dynamic and static box and sphere bodies, static planes. Everything else stops
/// here with SOFT_SOLVER_UNSUPPORTED_&lt;feature&gt;; nothing falls back to the old solver.
/// </summary>
public static class SoftAuthoring
{
    private const double Scale = 4294967296.0;   // Fix64.Scale

    /// <summary>Q32.32 raw value to float (the nearest float of the exact value).</summary>
    public static float ToFloat(long raw) => (float)(raw / Scale);

    /// <summary>Converts one body addition. <paramref name="material"/> is used because the old body has no friction
    /// or restitution of its own (default: <see cref="SoftMaterial.Default"/>).</summary>
    public static (SoftBodyDefinition Definition, SoftBodyState State) ToSoft(BodyTopologyAddition addition, SoftMaterial? material = null)
    {
        var body = addition.Body;
        var def = body.State.Definition;
        if (addition.Continuous) throw Unsupported("CCD", def.Id, "continuous collision (BodyTopologyAddition.Continuous)");
        if (addition.Filter is { IsTrigger: true }) throw Unsupported("TRIGGER", def.Id, "trigger colliders");
        if (addition.Filter is not null) throw Unsupported("COLLISION_FILTER", def.Id, "collision layers and masks");
        if (body.IsKinematic) throw Unsupported("KINEMATIC", def.Id, "kinematic bodies");
        RigidShape shape = def.Shape;
        if (body.Geometry is { } g)
        {
            shape = g.ShapeKind switch
            {
                RigidGeometryKind.Sphere => RigidShape.Sphere,
                RigidGeometryKind.Box => RigidShape.Box,
                RigidGeometryKind.Capsule => RigidShape.Capsule,
                RigidGeometryKind.Compound => RigidShape.Compound,
                _ => RigidShape.ConvexHull,
            };
            if (shape is RigidShape.Sphere or RigidShape.Box && g.Dimensions != def.Dimensions)
                throw Unsupported("GEOMETRY", def.Id, "a geometry whose dimensions differ from the body definition");
        }
        SoftShapeKind kind = shape switch
        {
            RigidShape.Box => SoftShapeKind.Box,
            RigidShape.Sphere => SoftShapeKind.Sphere,
            RigidShape.Capsule => throw Unsupported("CAPSULE", def.Id, "capsules"),
            RigidShape.Compound => throw Unsupported("COMPOUND", def.Id, "compound shapes"),
            RigidShape.ConvexHull => throw Unsupported("CONVEX_HULL", def.Id, "convex hulls"),
            _ => throw Unsupported("SHAPE", def.Id, $"shape {(uint)shape}"),
        };
        var d = def.Dimensions;
        SoftVector3 half = kind == SoftShapeKind.Sphere ? new(ToFloat(d.XRaw), 0f, 0f) : new(ToFloat(d.XRaw), ToFloat(d.YRaw), ToFloat(d.ZRaw));
        float mass = body.IsStatic ? 0f : ToFloat(def.MassRaw);
        var q = body.State.Orientation;
        var rotation = new SoftQuaternion(ToFloat(q.XRaw), ToFloat(q.YRaw), ToFloat(q.ZRaw), ToFloat(q.WRaw));
        var p = body.State.Position; var v = body.State.Velocity;
        SoftVector3 angular = body.IsStatic ? default : AngularVelocity(kind, half, mass, q, body.State.AngularMomentum);
        var definition = new SoftBodyDefinition(def.Id, kind, half, mass, material ?? SoftMaterial.Default, body.IsStatic);
        var state = new SoftBodyState(new(ToFloat(p.XRaw), ToFloat(p.YRaw), ToFloat(p.ZRaw)), rotation,
            body.IsStatic ? default : new(ToFloat(v.XRaw), ToFloat(v.YRaw), ToFloat(v.ZRaw)), angular);
        return (definition, state);
    }

    /// <summary>Converts a static plane (normal and offset Q32.32).</summary>
    public static SoftPlane ToSoft(RigidPlane plane, SoftMaterial? material = null)
        => new(plane.Id, new(ToFloat(plane.Normal.XRaw), ToFloat(plane.Normal.YRaw), ToFloat(plane.Normal.ZRaw)), ToFloat(plane.OffsetRaw),
            material ?? SoftMaterial.Default);

    /// <summary>Converts a plane addition; a collision filter stops with SOFT_SOLVER_UNSUPPORTED_COLLISION_FILTER.</summary>
    public static SoftPlane ToSoft(PlaneTopologyAddition addition, SoftMaterial? material = null)
    {
        if (addition.Filter is not null) throw Unsupported("COLLISION_FILTER", addition.Plane.Id, "collision layers and masks on planes");
        return ToSoft(addition.Plane, material);
    }

    /// <summary>Joints are not part of SoftStep S3 (S5): always SOFT_SOLVER_UNSUPPORTED_JOINT.</summary>
    public static Exception Joint(JointDefinition joint) => Unsupported("JOINT", joint.Id, $"joints ({joint.Kind})");

    /// <summary>Static meshes are not part of SoftStep S3 (S5): always SOFT_SOLVER_UNSUPPORTED_MESH.</summary>
    public static Exception Mesh(MeshTopologyAddition mesh) => Unsupported("MESH", mesh.Mesh.Id, "static triangle meshes");

    internal static SoftPhysicsException Unsupported(string feature, uint id, string what) =>
        new("SOFT_SOLVER_UNSUPPORTED_" + feature, $"collider {id}: {what} are not supported by SoftStep S3 (box, sphere, static plane, static box). Use MutableRigidSession for it; SoftRigidSession never falls back to the old solver.");

    /// <summary>ω = R diag(1/I) Rᵀ L with SoftStep's inertia of the converted body (double, then float): the angular
    /// velocity <see cref="ToSoft(BodyTopologyAddition, SoftMaterial?)"/> gives a body (S5: public, so a game can convert
    /// raw values without building the author records).</summary>
    public static SoftVector3 AngularVelocity(SoftShapeKind kind, SoftVector3 half, float mass, PhysicsQuaternion q, PhysicsVector3 momentum)
    {
        double lx = momentum.XRaw / Scale, ly = momentum.YRaw / Scale, lz = momentum.ZRaw / Scale;
        if (lx == 0 && ly == 0 && lz == 0) return default;
        double ix, iy, iz;
        if (kind == SoftShapeKind.Sphere) ix = iy = iz = 0.4 * mass * half.X * half.X;
        else
        {
            double x2 = 4.0 * half.X * half.X, y2 = 4.0 * half.Y * half.Y, z2 = 4.0 * half.Z * half.Z, m12 = mass / 12.0;
            ix = m12 * (y2 + z2); iy = m12 * (x2 + z2); iz = m12 * (x2 + y2);
        }
        double x = q.XRaw / Scale, y = q.YRaw / Scale, z = q.ZRaw / Scale, w = q.WRaw / Scale;
        double n = Math.Sqrt(x * x + y * y + z * z + w * w);
        if (n == 0) throw new SoftPhysicsException("SOFT_ROTATION_NOT_UNIT", "the orientation is zero.");
        x /= n; y /= n; z /= n; w /= n;
        double r00 = 1 - 2 * (y * y + z * z), r01 = 2 * (x * y - w * z), r02 = 2 * (x * z + w * y);
        double r10 = 2 * (x * y + w * z), r11 = 1 - 2 * (x * x + z * z), r12 = 2 * (y * z - w * x);
        double r20 = 2 * (x * z - w * y), r21 = 2 * (y * z + w * x), r22 = 1 - 2 * (x * x + y * y);
        // Local L = Rᵀ L, local ω = L / I, world ω = R ω.
        double a = (r00 * lx + r10 * ly + r20 * lz) / ix, b = (r01 * lx + r11 * ly + r21 * lz) / iy, c = (r02 * lx + r12 * ly + r22 * lz) / iz;
        return new((float)(r00 * a + r01 * b + r02 * c), (float)(r10 * a + r11 * b + r12 * c), (float)(r20 * a + r21 * b + r22 * c));
    }
}
