using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Mesh.material assignments made after a draw was recorded in the current frame.</summary>
    internal static class MaterialAssignments
    {
        internal const int Capacity = 4096;
        [ThreadStatic] private static List<(Mesh Mesh, Material Previous, int Draws)>? log;
        [ThreadStatic] private static int draws;
        [ThreadStatic] private static bool overflow;

        internal static void Note(Mesh mesh, Material previous)
        {
            if (log is not { } pending || draws == 0) return;
            if (pending.Count < Capacity) pending.Add((mesh, previous, draws));
            else overflow = true;
        }

        /// <summary>Called after each recorded draw with the number of draws recorded so far.</summary>
        internal static void Begin(int recorded)
        {
            log ??= [];
            draws = recorded;
        }

        internal static void End()
        {
            log = null;
            draws = 0;
            overflow = false;
        }

        internal static bool Overflow => overflow;

        internal static List<(Mesh Mesh, Material Previous, int Draws)>? Pending => log is { Count: > 0 } pending ? pending : null;
    }

    internal static string ObjectLabel(Object3D node)
        => node.name.Length != 0 ? $"{node.GetType().Name} '{node.name}'" : $"unnamed {node.GetType().Name}";

    public sealed partial class WebGLRenderer
    {
        /// <summary>Retained instances that draw a mesh with a material it had at an earlier render of the frame.</summary>
        private Dictionary<(Mesh Mesh, Material Material), InstanceRegistration> swapInstances = new();
        private Dictionary<(Mesh Mesh, Material Material), InstanceRegistration>? nextSwapInstances;

        /// <summary>Three.js draws each render with the materials assigned at that call. The engine records the
        /// frame and draws it later, so each draw keeps the meshes whose material changed after it was recorded.</summary>
        private void ResolveMaterialSwaps()
        {
            if (MaterialAssignments.Pending is not { } pending) return;
            if (MaterialAssignments.Overflow)
                throw new RenderContractException("THREE_MATERIAL_SWAP_IN_FRAME",
                    $"More than {MaterialAssignments.Capacity} mesh.material assignments between renders in one frame.")
                { Hint = "Share materials across fewer meshes, or create a second Mesh that shares the geometry for each material." };
            var resolved = new HashSet<Mesh>();
            for (int i = 0; i < commands.Count; i++)
            {
                var draw = commands[i];
                if (draw.Scene is not { } scene) continue;
                Dictionary<Mesh, Material>? materials = null;
                resolved.Clear();
                foreach (var (mesh, previous, recorded) in pending)
                {
                    // The first assignment after draw i holds the material that draw i saw.
                    if (recorded <= i || !resolved.Add(mesh) || previous == mesh.material) continue;
                    Object3D root = mesh;
                    while (root.parent is { } parent) root = parent;
                    if (root != scene || draw.Hidden?.Contains(mesh) == true || !previous.visible) continue;
                    if (mesh is Points or Sprite || IsBatch(mesh) || previous is BillboardMaterial || mesh.material is BillboardMaterial)
                        throw new RenderContractException("THREE_MATERIAL_SWAP_IN_FRAME",
                            $"{ObjectLabel(mesh)}: mesh.material changed after draw {i + 1} ({draw.Label}) in the same frame. " +
                            "Per-render materials are supported on Mesh, not on InstancedMesh, InstancedBufferGeometry, Points or Sprite.")
                        {
                            Hint = "Create a second object that shares the geometry with the other material, add both, " +
                                "and switch visible between the renders, or put the second object in another Scene."
                        };
                    (materials ??= [])[mesh] = previous;
                }
                if (materials is not null) commands[i] = draw with { Materials = materials };
            }
        }

        private static bool SameMaterials(Dictionary<Mesh, Material>? first, Dictionary<Mesh, Material>? second)
        {
            if (first is null || second is null) return first is null && second is null;
            if (first.Count != second.Count) return false;
            foreach (var (mesh, material) in first)
                if (!second.TryGetValue(mesh, out var other) || other != material) return false;
            return true;
        }

        /// <summary>The (mesh, material) pairs that the recorded draws use besides each mesh's final material.</summary>
        private List<(Mesh Mesh, Material Material)>? SwapPairs()
        {
            List<(Mesh, Material)>? pairs = null;
            foreach (var draw in commands)
                if (draw.Materials is { } materials)
                    foreach (var pair in materials)
                        if (pair.Value != pair.Key.material && !(pairs ??= []).Contains((pair.Key, pair.Value)))
                            pairs.Add((pair.Key, pair.Value));
            return pairs;
        }

        private bool SwapInstancesChanged()
        {
            var pairs = SwapPairs();
            if ((pairs?.Count ?? 0) != swapInstances.Count) return true;
            if (pairs is null) return false;
            foreach (var pair in pairs)
                if (!swapInstances.TryGetValue(pair, out var entry) || !ReferenceEquals(entry.Geometry, pair.Mesh.geometry)) return true;
            return false;
        }

        private ThreeMaterialRecipe SwapRecipe(Mesh mesh, Material material)
        {
            material.CheckAlive();
            if (material is ShaderMaterial shader && recipes.TryGetValue(shader, out var recipe)) return recipe;
            if (material is MeshColorMaterial standard)
            {
                bool uv1 = ThreeForwardMaterial.UseSecondaryUv(standard, mesh.geometry);
                var ordinary = uv1 ? forwardUv1Recipes : forwardRecipes;
                var instanced = uv1 ? instancedUv1Recipes : instancedForwardRecipes;
                if (ordinary.TryGetValue(standard, out var forward) || instanced.TryGetValue(standard, out forward)) return forward;
            }
            throw new RenderContractException("THREE_MATERIAL_NOT_COOKED",
                $"{ObjectLabel(mesh)} renders with a material that was not cooked. Create every material inside ThreeScene.Create().");
        }

        /// <summary>Register, update or remove the retained instances for per-render materials.</summary>
        private void ApplySwapInstances(RenderSceneBuilder candidate, N.Matrix4x4 view, Dictionary<BufferGeometry, GeometryRegistration> geometry)
        {
            var next = new Dictionary<(Mesh Mesh, Material Material), InstanceRegistration>();
            if (SwapPairs() is { } pairs)
                foreach (var (mesh, material) in pairs)
                {
                    var recipe = SwapRecipe(mesh, material);
                    recipe.CheckVertexAttributes(mesh.geometry);
                    var registration = geometry[mesh.geometry];
                    var world = DrawWorld(mesh);
                    float order = Order(mesh, view, material);
                    if (swapInstances.TryGetValue((mesh, material), out var previous))
                    {
                        var entry = previous with { Geometry = mesh.geometry, World = world, Order = order };
                        if (!ReferenceEquals(previous.Geometry, mesh.geometry)) candidate.SetInstanceGeometry(entry.Id, registration.Id);
                        ApplyPose(candidate, previous, world, order);
                        SetPoseFlags(entry);
                        next.Add((mesh, material), entry);
                    }
                    else
                    {
                        uint objectId = nextObjectId++;
                        var entry = new InstanceRegistration(Name("threeMesh", objectId), objectId, mesh, mesh.geometry, material)
                            { Swap = true, World = world, Order = order };
                        SetPoseFlags(entry);
                        candidate.AddInstance(entry.Id, registration.Id, recipe.Id, entry.World, objectId, castShadow: entry.CastShadow,
                            renderOrder: order, receiveShadow: entry.ReceiveShadow, frustumCulled: entry.FrustumCulled);
                        next.Add((mesh, material), entry);
                    }
                }
            foreach (var (key, prior) in swapInstances)
                if (!next.ContainsKey(key)) candidate.RemoveInstance(prior.Id);
            nextSwapInstances = next;
        }

        private void CommitSwapInstances()
        {
            if (nextSwapInstances is { } next) swapInstances = next;
            nextSwapInstances = null;
        }
    }
}
