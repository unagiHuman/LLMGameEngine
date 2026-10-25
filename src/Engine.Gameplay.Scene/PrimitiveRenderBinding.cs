using System.Numerics;
using Engine.Assets;
using Engine.Physics;
using Engine.Rendering;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Gameplay.Scene;

public readonly record struct PrimitivePickTarget(EntityId Entity, EcsEntityHandle Handle, RenderPickIdentity RenderIdentity);

/// <summary>Explicit, atomic physics-to-render synchronization. Resolves current UUIDs after lifetime changes and Restore.</summary>
public sealed class PrimitiveRenderBinding : IDisposable
{
    private readonly PrimitiveScene scene;
    private readonly RenderSceneBuilder builder;
    private readonly string scope;
    private readonly uint firstObjectId;
    private readonly RenderGeometryHandle[] geometry;
    private readonly RenderMaterialHandle[] materials;
    private readonly Dictionary<uint, ContactBody> initialBodies;
    private readonly Dictionary<uint, RigidStaticMeshCollider> initialMeshes;
    private readonly ForwardMesh[] meshValues;
    private readonly ForwardMaterial[] materialValues;
    private RenderInstanceHandle?[] instances;
    private EcsEntityHandle?[] synchronizedHandles;
    private bool disposed;
    private PrimitiveRenderBinding(PrimitiveScene scene, RenderSceneBuilder builder, string scope, uint firstObjectId,
        RenderGeometryHandle[] geometry, RenderMaterialHandle[] materials, RenderInstanceHandle?[] instances)
    {
        synchronizedHandles = new EcsEntityHandle?[instances.Length];
        this.scene = scene; this.builder = builder; this.scope = scope; this.firstObjectId = firstObjectId;
        this.geometry = geometry; this.materials = materials; this.instances = instances;
        var physics = scene.InitialPhysics;
        initialBodies = physics.Bodies.ToDictionary(b => b.State.Definition.Id);
        initialMeshes = physics.Meshes.ToDictionary(m => m.Id);
        meshValues = scene.Objects.Select(o => o.Primitive.Mesh).ToArray();
        materialValues = scene.Objects.Select(o => o.Material).ToArray();
    }
    internal static PrimitiveRenderBinding Create(PrimitiveScene scene, RenderSceneBuilder builder, string scope, uint firstObjectId)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (string.IsNullOrWhiteSpace(scope)) throw new AssetImportException("PRIMITIVE_BINDING_ID", "scope");
        var geometry = new RenderGeometryHandle[scene.Objects.Count]; var materials = new RenderMaterialHandle[geometry.Length];
        var instances = new RenderInstanceHandle?[geometry.Length];
        var binding = new PrimitiveRenderBinding(scene, builder, scope, firstObjectId, geometry, materials, instances);
        var worlds = binding.Worlds();
        Require(builder.TryEdit(builder.Revision, candidate =>
        {
            var shared = new Dictionary<string, RenderGeometryHandle>();
            for (int i = 0; i < geometry.Length; i++)
            {
                var o = scene.Objects[i];
                if (!shared.TryGetValue(o.Primitive.GeometrySha256, out var handle))
                { handle = candidate.CreateGeometry(binding.meshValues[i] with { Id = scope + "/mesh/" + i }); shared.Add(o.Primitive.GeometrySha256, handle); }
                geometry[i] = handle;
                materials[i] = candidate.CreateMaterial(binding.materialValues[i] with { Id = scope + "/material/" + i });
                if (worlds[i] is { } world) instances[i] = candidate.CreateInstance(scope + "/draw/" + i, geometry[i], materials[i], world,
                    checked(firstObjectId + (uint)i), o.Material.Blend == ForwardMaterialBlend.Opaque);
            }
        }));
        binding.synchronizedHandles = binding.CurrentHandles();
        return binding;
    }
    private Matrix4x4?[] Worlds()
    {
        var physics = scene.Session.Physics;
        var bodies = physics.Bodies.ToDictionary(b => b.State.Definition.Id); var meshes = physics.Meshes.ToDictionary(m => m.Id);
        var bindings = scene.Session.PhysicsBindings.ToDictionary(b => b.EntityId, b => b.ColliderId);
        var worlds = new Matrix4x4?[instances.Length];
        for (int i = 0; i < worlds.Length; i++)
        {
            var o = scene.Objects[i]; uint expected = checked((uint)i + 1);
            if (!bindings.TryGetValue(o.Entity.Id, out uint id)) continue;
            if (id != expected) throw new AssetImportException("PRIMITIVE_BINDING_COLLIDER_CHANGED", o.Entity.Name);
            if (initialBodies.TryGetValue(id, out var initial))
            {
                if (!bodies.TryGetValue(id, out var actual) || !Equals(actual.Geometry, initial.Geometry) || actual.State.Definition.Dimensions != initial.State.Definition.Dimensions
                    || actual.State.Definition.Shape != initial.State.Definition.Shape)
                    throw new AssetImportException("PRIMITIVE_BINDING_SHAPE_CHANGED", o.Entity.Name);
                worlds[i] = PhysicsPresentation.World(actual.State.Position, actual.State.Orientation);
            }
            else
            {
                if (!meshes.TryGetValue(id, out var actual) || actual.Mesh.AssetHash != initialMeshes[id].Mesh.AssetHash)
                    throw new AssetImportException("PRIMITIVE_BINDING_SHAPE_CHANGED", o.Entity.Name);
                worlds[i] = PhysicsPresentation.World(actual.Position, o.Orientation);
            }
            new ForwardScene([meshValues[i]], [materialValues[i]], [new(1, 0, 0, worlds[i]!.Value,
                materialValues[i].Blend == ForwardMaterialBlend.Opaque, "primitive-world-validation")], ForwardCamera.Patch).Validate();
        }
        return worlds;
    }
    public void Synchronize()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var worlds = Worlds(); var next = instances.ToArray(); var nextHandles = CurrentHandles();
        Require(builder.TryEdit(builder.Revision, candidate =>
        {
            for (int i = 0; i < worlds.Length; i++)
            {
                if (worlds[i] is { } world)
                {
                    if (instances[i] is { } handle && nextHandles[i] == synchronizedHandles[i]) candidate.SetTransform(handle, world);
                    else
                    {
                        if (instances[i] is { } retired) candidate.Remove(retired);
                        next[i] = candidate.CreateInstance(scope + "/draw/" + i, geometry[i], materials[i], world,
                            checked(firstObjectId + (uint)i), materialValues[i].Blend == ForwardMaterialBlend.Opaque);
                    }
                }
                else if (instances[i] is { } handle) { candidate.Remove(handle); next[i] = null; }
            }
        }));
        instances = next; synchronizedHandles = nextHandles;
    }
    private EcsEntityHandle?[] CurrentHandles() => scene.Objects.Select(o => scene.Session.TryGetHandle(o.Entity.Id, out var handle) ? (EcsEntityHandle?)handle : null).ToArray();
    /// <summary>Resolve a current render registration to the full synchronized ECS lifetime. Stale frames/lifetimes return false.</summary>
    public bool TryResolve(RenderPickIdentity identity, out PrimitivePickTarget target)
    {
        ObjectDisposedException.ThrowIf(disposed, this); target = default;
        for (int i = 0; i < instances.Length; i++)
        {
            if (instances[i] is not { } instance || synchronizedHandles[i] is not { } synchronized
                || !scene.Session.TryGetHandle(scene.Objects[i].Entity.Id, out var current) || current != synchronized) continue;
            RenderPickIdentity accepted;
            try { accepted = builder.GetPickIdentity(instance); } catch (RenderContractException) { continue; }
            if (accepted != identity) continue;
            target = new(scene.Objects[i].Entity.Id, current, accepted); return true;
        }
        return false;
    }
    public void Dispose()
    {
        if (disposed) return;
        Require(builder.TryEdit(builder.Revision, candidate =>
        {
            foreach (var instance in instances) if (instance is { } handle) candidate.Remove(handle);
            foreach (var material in materials) candidate.Remove(material);
            foreach (var mesh in geometry.Distinct()) candidate.Remove(mesh);
        }));
        disposed = true;
    }
    private static void Require(RenderSceneEditResult result)
    {
        if (!result.Applied) throw new AssetImportException("PRIMITIVE_BINDING_REJECTED", "scene",
            string.Join("; ", result.Diagnostics.Select(d => d.Code + ": " + d.Message)));
    }
}
