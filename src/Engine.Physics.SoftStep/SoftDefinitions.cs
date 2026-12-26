namespace Engine.Physics.SoftStep;

/// <summary>Shapes of the SoftStep S1 world. Others stop at the entry with SOFT_SOLVER_UNSUPPORTED_SHAPE.</summary>
public enum SoftShapeKind : byte
{
    /// <summary>Oriented box given by half extents.</summary>
    Box = 0,
    /// <summary>Sphere given by its radius (HalfExtents.X).</summary>
    Sphere = 1,
    /// <summary>J24b: cylinder along the local Y axis as a convex prism of <see cref="SoftBodyDefinition.Segments"/> sides
    /// (3..32): HalfExtents = (top radius, half height, bottom radius); a frustum when the radii differ. Vertex k of a ring is
    /// at (r sin(2πk/N), ±h, r cos(2πk/N)). The body position is the centre of the height (the rotation centre).</summary>
    Cylinder = 2,
    /// <summary>J24c: a convex polyhedron (<see cref="SoftBodyDefinition.Convex"/>). The body position is the shape's centre
    /// of mass (<see cref="SoftConvexShape.CenterOfMass"/> in the input frame), its rotation that of the input frame;
    /// HalfExtents are the shape's (<see cref="SoftConvexShape.HalfExtents"/>, set by the engine).</summary>
    Convex = 3,
    /// <summary>Several shapes, or one off the body position (<see cref="SoftBodyDefinition.Compound"/>, spec §20). The body
    /// position is the centre of mass; HalfExtents are the shape's (<see cref="SoftCompoundShape.HalfExtents"/>).</summary>
    Compound = 4,
}

/// <summary>
/// Friction coefficient, restitution and rolling resistance of a body or plane. Pairs combine
/// friction with sqrt(a*b), restitution and rolling resistance with max(a, b). Rolling
/// resistance (0..1, default 0) acts only in pairs with a sphere: the rolling torque is
/// limited to RollingResistance x radius x normal force.
/// </summary>
public readonly record struct SoftMaterial(float Friction, float Restitution, float RollingResistance = 0f)
{
    /// <summary>Friction 0.6, restitution 0.</summary>
    public static SoftMaterial Default => new(0.6f, 0f);
}

/// <summary>
/// Author definition of one body. <paramref name="Mass"/> is ignored for static bodies.
/// For a sphere, HalfExtents.X is the radius and Y, Z must be zero.
/// </summary>
public readonly record struct SoftBodyDefinition(
    uint Id,
    SoftShapeKind Shape,
    SoftVector3 HalfExtents,
    float Mass,
    SoftMaterial Material,
    bool IsStatic = false)
{
    /// <summary>J24: a dynamic body that never turns (zero inverse inertia: contacts and torques leave its angular
    /// velocity as it is). Saved through the inertia columns.</summary>
    public bool FixedRotation { get; init; }

    /// <summary>J24: the body's material class (1..63) for the pair table of <see cref="SoftWorld.SetPairMaterials"/>;
    /// 0 (default) is class 0. Without a table it changes nothing. Not saved.</summary>
    public byte MaterialClass { get; init; }

    /// <summary>J24: a kinematic body: infinite mass, moved only by its own velocity (no gravity, forces or contact
    /// responses; <see cref="SoftWorld.SetVelocity"/> and <see cref="SoftWorld.SetPose"/> change it), never asleep, and
    /// pushes dynamic bodies it touches. It makes no contacts with static or other kinematic bodies or planes. A
    /// kinematic body at rest is treated as static for that tick. <see cref="Mass"/> is ignored; not with IsStatic.</summary>
    public bool IsKinematic { get; init; }

    /// <summary>J24b: collision filter. Two bodies (or a body and a plane) make contacts only when
    /// (groupA &amp; maskB) != 0 and (groupB &amp; maskA) != 0; other pairs are left out in the broad phase. Default group 1,
    /// mask all bits (every pair collides). Saved (PHYSOFT2).</summary>
    public uint FilterGroup { get; init; } = 1u;
    /// <summary>J24b: see <see cref="FilterGroup"/>.</summary>
    public uint FilterMask { get; init; } = uint.MaxValue;

    /// <summary>J24b: a sensor (trigger): its pairs are found and touch when the shapes overlap at the start of a tick
    /// (<see cref="SoftWorld.CopyTouchingPairs"/>), but they are never solved (no push, friction or restitution) and join no
    /// island; an overlap wakes a sleeping body as a contact does. Saved (PHYSOFT2).</summary>
    public bool IsSensor { get; init; }

    /// <summary>J24b: sides of a <see cref="SoftShapeKind.Cylinder"/> (3..32); 0 for other shapes. Saved (PHYSOFT2).</summary>
    public byte Segments { get; init; }

    /// <summary>J24c: the shape of a <see cref="SoftShapeKind.Convex"/> body (null for other shapes). Its volume, centre of
    /// mass and inertia tensor give the body's inertia (uniform density, the full tensor). Saved (PHYSOFT3).</summary>
    public SoftConvexShape? Convex { get; init; }

    /// <summary>The shapes of a <see cref="SoftShapeKind.Compound"/> body (null for other shapes). Saved (PHYSOFT6).</summary>
    public SoftCompoundShape? Compound { get; init; }

    /// <summary>Dynamic box.</summary>
    public static SoftBodyDefinition Box(uint id, SoftVector3 halfExtents, float mass, SoftMaterial material) =>
        new(id, SoftShapeKind.Box, halfExtents, mass, material);
    /// <summary>Dynamic sphere.</summary>
    public static SoftBodyDefinition Sphere(uint id, float radius, float mass, SoftMaterial material) =>
        new(id, SoftShapeKind.Sphere, new(radius, 0f, 0f), mass, material);
    /// <summary>J24b: dynamic cylinder (frustum when the radii differ) along local Y, <paramref name="segments"/> sides.</summary>
    public static SoftBodyDefinition Cylinder(uint id, float radiusTop, float radiusBottom, float height, int segments, float mass, SoftMaterial material) =>
        new(id, SoftShapeKind.Cylinder, new(radiusTop, 0.5f * height, radiusBottom), mass, material) { Segments = (byte)(segments < 0 ? 0 : segments > 255 ? 255 : segments) };
    /// <summary>J24c: dynamic convex polyhedron; the body position is the shape's centre of mass.</summary>
    public static SoftBodyDefinition ConvexHull(uint id, SoftConvexShape shape, float mass, SoftMaterial material) =>
        new(id, SoftShapeKind.Convex, shape.HalfExtents, mass, material) { Convex = shape };
    /// <summary>Dynamic body of several shapes.</summary>
    public static SoftBodyDefinition Shapes(uint id, SoftCompoundShape shape, float mass, SoftMaterial material) =>
        new(id, SoftShapeKind.Compound, shape.HalfExtents, mass, material) { Compound = shape };
    /// <summary>Static box (never moves, infinite mass).</summary>
    public static SoftBodyDefinition StaticBox(uint id, SoftVector3 halfExtents, SoftMaterial material) =>
        new(id, SoftShapeKind.Box, halfExtents, 0f, material, true);
}

/// <summary>Initial state of a body: position, rotation, linear and angular velocity (world space).</summary>
public readonly record struct SoftBodyState(
    SoftVector3 Position,
    SoftQuaternion Rotation,
    SoftVector3 LinearVelocity = default,
    SoftVector3 AngularVelocity = default)
{
    /// <summary>At rest at <paramref name="position"/> without rotation.</summary>
    public static SoftBodyState At(SoftVector3 position) => new(position, SoftQuaternion.Identity);
}

/// <summary>Static infinite plane: points x with Dot(Normal, x) &gt;= Offset are outside.</summary>
public readonly record struct SoftPlane(uint Id, SoftVector3 Normal, float Offset, SoftMaterial Material)
{
    /// <summary>J24: the plane's material class for the pair table (see <see cref="SoftBodyDefinition.MaterialClass"/>).</summary>
    public byte MaterialClass { get; init; }

    /// <summary>J24b: collision filter of the plane (see <see cref="SoftBodyDefinition.FilterGroup"/>).</summary>
    public uint FilterGroup { get; init; } = 1u;
    /// <summary>J24b: see <see cref="SoftBodyDefinition.FilterGroup"/>.</summary>
    public uint FilterMask { get; init; } = uint.MaxValue;
    /// <summary>J24b: a sensor plane (see <see cref="SoftBodyDefinition.IsSensor"/>).</summary>
    public bool IsSensor { get; init; }
}

/// <summary>Pose of a body after the last accepted tick.</summary>
public readonly record struct SoftPose(SoftVector3 Position, SoftQuaternion Rotation);

/// <summary>Velocity of a body after the last accepted tick.</summary>
public readonly record struct SoftVelocity(SoftVector3 Linear, SoftVector3 Angular);

/// <summary>S6: how <see cref="SoftWorld.Load(System.ReadOnlySpan{byte}, SoftLoadOptions)"/> treats a save of an older contract.</summary>
public enum SoftLoadOptions
{
    /// <summary>Only saves of this build's contract load; others stop with SOFT_SAVE_CONTRACT.</summary>
    None = 0,
    /// <summary>A save of a contract in <see cref="SoftSave.OlderContractIds"/> (PHYSOFT3: <see cref="SoftSave.OlderConvexContractIds"/>; the same bytes) also loads and continues
    /// with this build's solver. The results then differ from the build that wrote it; the world's
    /// <see cref="SoftWorld.LoadedContract"/> names the contract it was written under.</summary>
    ContinueOlderContract = 1,
}

/// <summary>Which code path integrates bodies. Both give the same bits; it is not saved.</summary>
public enum SoftSimdMode
{
    /// <summary>Fixed-width Vector128 lanes over four bodies.</summary>
    Vector128 = 0,
    /// <summary>One body at a time.</summary>
    Scalar = 1,
}

/// <summary>
/// World settings. All of them are saved; a loaded world continues with the saved values.
/// Defaults: 64 Hz, 4 substeps, contact 45 Hz / damping ratio 10, push-out at most 3 m/s.
/// </summary>
public sealed record SoftWorldSettings
{
    /// <summary>Gravity in m/s².</summary>
    public SoftVector3 Gravity { get; init; } = new(0f, -9.81f, 0f);
    /// <summary>Ticks per second (1..1024).</summary>
    public int TickRate { get; init; } = 64;
    /// <summary>Substeps per tick (1..16).</summary>
    public int Substeps { get; init; } = 4;
    /// <summary>Contact stiffness in Hz (capped at a quarter of the substep rate).</summary>
    public float ContactHertz { get; init; } = 45f;
    /// <summary>Contact damping ratio.</summary>
    public float ContactDampingRatio { get; init; } = 10f;
    /// <summary>Largest push-out speed for penetration in m/s.</summary>
    public float MaxPushOutSpeed { get; init; } = 3f;
    /// <summary>Penetration allowed without push-out in m.</summary>
    public float LinearSlop { get; init; } = 0.005f;
    /// <summary>Contact points closer than this (plus the relative motion of the tick) are kept as speculative points, m
    /// (S7: 0.005; S1〜S6: 0.02).</summary>
    public float SpeculativeDistance { get; init; } = 0.005f;
    /// <summary>Extra margin of the persistent broad-phase boxes, m (S6: 0.02; S1〜J24c: 0.1).</summary>
    public float AabbMargin { get; init; } = 0.02f;
    /// <summary>Normal approach speed above which restitution applies, m/s.</summary>
    public float RestitutionThreshold { get; init; } = 1f;
    /// <summary>Linear speed limit (clamped and counted), m/s.</summary>
    public float MaxLinearSpeed { get; init; } = 100f;
    /// <summary>Angular speed limit (clamped and counted), rad/s. Default: a quarter turn per substep at 64 Hz x 4.</summary>
    public float MaxAngularSpeed { get; init; } = 0.25f * SoftMath.Pi * 256f;
    /// <summary>Half size of the world cube; positions outside are clamped and counted, m.</summary>
    public float WorldHalfExtent { get; init; } = 16384f;
    /// <summary>
    /// Mid-tick contact refresh: a pair whose relative motion per tick
    /// ((|vB - vA| + |ωA| rA + |ωB| rB) dt, bounding radii) exceeds this gets a new manifold
    /// from the current poses after every substep. 0 refreshes every pair; a large value
    /// turns the refresh off. m.
    /// </summary>
    public float ContactRefreshDistance { get; init; } = 0.04f;
    /// <summary>
    /// Sleep (spec §10): an island (dynamic bodies joined by contacts with points) whose
    /// bodies all stay quiet for <see cref="SleepTime"/> sleeps: no narrow phase, solving or
    /// integration until something wakes it. False turns sleep off (the S2 behaviour).
    /// </summary>
    public bool SleepEnabled { get; init; } = true;
    /// <summary>A body is quiet when |v| and |ω| x bounding radius are both at most this, m/s.</summary>
    public float SleepSpeed { get; init; } = 0.01f;
    /// <summary>Quiet time before an island sleeps, s (rounded up to whole ticks: 32 at 64 Hz).</summary>
    public float SleepTime { get; init; } = 0.5f;
}

/// <summary>An author input or save the SoftStep world rejected. <see cref="Code"/> starts with SOFT_.</summary>
public sealed class SoftPhysicsException(string code, string message) : Exception(code + ": " + message)
{
    /// <summary>Stable diagnostic code.</summary>
    public string Code { get; } = code;
}
