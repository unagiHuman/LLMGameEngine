using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;
using Engine.Simulation;

namespace Engine.Gameplay.Scene;

/// <summary>One fixed pose/dimension source for gameplay identity, collider and visible geometry.</summary>
public sealed class PrimitiveSceneObject
{
    private readonly ForwardMaterial material;
    public EcsEntityDefinition Entity { get; }
    public PrimitiveAsset Primitive { get; }
    public ForwardMaterial Material => material with { BaseColorSrgbRgba = material.BaseColorSrgbRgba.ToArray() };
    public PhysicsVector3 Position { get; }
    public PhysicsQuaternion Orientation { get; }
    public Fix64 Mass { get; }
    public bool IsStatic { get; }
    public PhysicsVector3 Velocity { get; }
    public PrimitiveSceneObject(EcsEntityDefinition entity, PrimitiveAsset primitive, ForwardMaterial material,
        PhysicsVector3 position, PhysicsQuaternion? orientation = null, Fix64? mass = null, bool isStatic = false,
        PhysicsVector3 velocity = default)
    {
        ArgumentNullException.ThrowIfNull(entity); ArgumentNullException.ThrowIfNull(primitive); ArgumentNullException.ThrowIfNull(material);
        if (primitive.Kind == PrimitiveKind.Plane && (!isStatic || velocity != default))
            throw new AssetImportException("PRIMITIVE_PLANE_STATIC", primitive.Id);
        Entity = entity; Primitive = primitive; this.material = material with { BaseColorSrgbRgba = material.BaseColorSrgbRgba.ToArray() };
        Position = position; Orientation = (orientation ?? PhysicsQuaternion.Identity).Canonicalize();
        Mass = mass ?? Fix64.FromInt64(1); IsStatic = isStatic; Velocity = velocity;
    }
}

/// <summary>Small-scene authoring over the existing general rigid/ECS session. Save, Step and Restore remain owned by Session.</summary>
public sealed class PrimitiveScene
{
    private readonly PrimitiveSceneObject[] objects;
    public IReadOnlyList<PrimitiveSceneObject> Objects { get; }
    public MutableRigidSession Session { get; }
    internal RigidDynamicsWorld InitialPhysics { get; }
    private PrimitiveScene(PrimitiveSceneObject[] objects, MutableRigidSession session, RigidDynamicsWorld initialPhysics)
    { this.objects = objects; Objects = Array.AsReadOnly(objects); Session = session; InitialPhysics = initialPhysics; }
    public static PrimitiveScene Create(IEnumerable<PrimitiveSceneObject> objects, DynamicsSettings settings = default,
        IEnumerable<EcsComponentSchema>? schemas = null, ulong seed = 1, IEnumerable<EcsSystemDefinition>? systems = null)
        => CreateCore(objects, settings, schemas, seed, systems, null);
    /// <summary>Same primitive/UUID binding with explicit solid/trigger layer metadata. Collider IDs follow object order.</summary>
    public static PrimitiveScene CreateWithCollision(IEnumerable<PrimitiveSceneObject> objects, RigidCollisionConfiguration collision,
        DynamicsSettings settings = default, IEnumerable<EcsComponentSchema>? schemas = null, ulong seed = 1, IEnumerable<EcsSystemDefinition>? systems = null)
    {
        ArgumentNullException.ThrowIfNull(collision); return CreateCore(objects, settings, schemas, seed, systems, collision);
    }
    private static PrimitiveScene CreateCore(IEnumerable<PrimitiveSceneObject> objects, DynamicsSettings settings,
        IEnumerable<EcsComponentSchema>? schemas, ulong seed, IEnumerable<EcsSystemDefinition>? systems, RigidCollisionConfiguration? collision)
    {
        ArgumentNullException.ThrowIfNull(objects);
        // The default session accepts up to 96 collider bindings; the World enforces its tighter per-kind budgets.
        var owned = objects.Take(97).ToArray();
        if (owned.Length is 0 or > 96 || owned.Any(o => o is null)) throw new AssetImportException("PRIMITIVE_SCENE_COUNT", "objects");
        if (owned.Select(o => o.Entity.Id).Distinct().Count() != owned.Length) throw new AssetImportException("PRIMITIVE_SCENE_ID", "objects");
        var bodies = new List<ContactBody>(); var meshes = new List<RigidStaticMeshCollider>(); var bindings = new List<PhysicsEntityBinding>();
        for (int i = 0; i < owned.Length; i++)
        {
            var o = owned[i]; uint id = checked((uint)i + 1); bindings.Add(new(o.Entity.Id, id));
            if (o.Primitive.Kind == PrimitiveKind.Plane) meshes.Add(PrimitivePhysics.CreatePlane(o.Primitive, id, o.Position, o.Orientation));
            else bodies.Add(PrimitivePhysics.CreateBody(o.Primitive, id, o.Mass, o.Position, o.Orientation, o.IsStatic, o.Velocity));
        }
        var physics = new RigidDynamicsWorld(bodies, settings: settings, meshes: meshes, collision: collision);
        var session = MutableRigidSession.CreateWithInitialEntities(physics, bindings, owned.Select(o => o.Entity), schemas, seed, systems);
        return new(owned, session, physics);
    }
    /// <summary>Typed physics-to-render binding. Assigns stable sequential objectIds starting at firstObjectId
    /// (default 1), so authors do not supply an id for each instance. Reserve disjoint ranges for multiple
    /// bindings on one builder; duplicate ids are rejected. The returned binding owns synchronization.</summary>
    public PrimitiveRenderBinding Bind(RenderSceneBuilder builder, string scope, uint firstObjectId = 1)
        => PrimitiveRenderBinding.Create(this, builder, scope, firstObjectId);
}
