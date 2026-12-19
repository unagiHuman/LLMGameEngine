using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Mesh.material assignments made after a draw was recorded in the current frame.</summary>
    internal static class MaterialAssignments
    {
        [ThreadStatic] private static List<(Mesh Mesh, Material Previous, int Draws)>? log;
        [ThreadStatic] private static int draws;

        internal static void Note(Mesh mesh, Material previous)
        {
            if (log is not { } pending || draws == 0) return;
            CurrentDataBudget?.ValidateInput(24L * (pending.Count + 1L));
            pending.Add((mesh, previous, draws));
        }

        /// <summary>Called after each recorded draw with the number of draws recorded so far.</summary>
        internal static void Begin(int recorded)
        {
            log ??= [];
            draws = recorded;
        }

        internal static void End()
        {
            log?.Clear();
            moves?.Clear();
            draws = 0;
        }

        [ThreadStatic] private static List<(Object3D Child, Object3D Root, int Draws)>? moves;

        /// <summary>Three.js draws each render with the scene tree of that call. A subtree removed from a
        /// root after a draw of this frame was part of that root for the earlier draws.</summary>
        internal static void NoteRemoved(Object3D child, Object3D root)
        {
            if (log is null || draws == 0) return;
            CurrentDataBudget?.ValidateInput(24L * ((moves?.Count ?? 0) + 1L));
            (moves ??= []).Add((child, root, draws));
        }

        internal static List<(Object3D Child, Object3D Root, int Draws)>? Moves => moves is { Count: > 0 } pending ? pending : null;

        internal static List<(Mesh Mesh, Material Previous, int Draws)>? Pending => log is { Count: > 0 } pending ? pending : null;
    }

    internal static string ObjectLabel(Object3D node)
        => node.name.Length != 0 ? $"{node.GetType().Name} '{node.name}'" : $"unnamed {node.GetType().Name}";

    public sealed partial class WebGLRenderer
    {
        /// <summary>Retained instances that draw a mesh with a material it had at an earlier render of the frame.</summary>
        private Dictionary<(Mesh Mesh, Material Material), InstanceRegistration> swapInstances = new();
        private Dictionary<(Mesh Mesh, Material Material), InstanceRegistration>? nextSwapInstances;
        /// <summary>Instance batches (InstancedMesh, InstancedBufferGeometry) drawn with another material by some renders.</summary>
        private Dictionary<(Mesh Mesh, Material Material), Batch> swapBatches = new();
        private Dictionary<(Mesh Mesh, Material Material), Batch>? nextSwapBatches;
        private readonly Dictionary<(Mesh Mesh, Material Material), ThreeMaterialRecipe> swapBatchRecipes = new();

        /// <summary>Cook the instanced program of each (batch, material) pair that the first frame draws. Runs before
        /// the unused created materials are cooked, so a material drawn only on instances (it may read instanceMatrix)
        /// gets no ordinary program; one that a render also draws on a Mesh gets both.</summary>
        private void CaptureSwapBatches()
        {
            List<(Mesh Mesh, Material Material)>? ordinary = null;
            foreach (var draw in declaration)
                if (draw.Materials is { } materials)
                    foreach (var (mesh, material) in materials)
                    {
                        if (material == mesh.material) continue;
                        if (!IsBatch(mesh)) (ordinary ??= []).Add((mesh, material));
                        else if (!swapBatchRecipes.ContainsKey((mesh, material)))
                            swapBatchRecipes.Add((mesh, material), CaptureSwapBatch(mesh, material));
                    }
            if (ordinary is null || swapBatchRecipes.Count == 0) return;
            var instancedOnly = swapBatchRecipes.Keys.Select(pair => pair.Material).ToHashSet();
            foreach (var (mesh, material) in ordinary)
                if (instancedOnly.Contains(material))
                {
                    if (material is ShaderMaterial shader) CaptureMaterial(shader);
                    else if (material is MeshColorMaterial standard)
                        CaptureForwardMaterial(standard, aoUv1: ThreeForwardMaterial.UseSecondaryUv(standard, mesh.geometry));
                }
        }

        private ThreeMaterialRecipe CaptureSwapBatch(Mesh mesh, Material material)
        {
            material.CheckAlive();
            CheckCookMaterial(material);
            if (mesh is InstancedMesh && material is MeshColorMaterial standard)
                return CaptureForwardMaterial(standard, instanced: true, aoUv1: ThreeForwardMaterial.UseSecondaryUv(standard, mesh.geometry));
            if (material is not ShaderMaterial shader)
                throw new RenderContractException("THREE_MATERIAL_SWAP_IN_FRAME",
                    $"{ObjectLabel(mesh)}: InstancedBufferGeometry draws only ShaderMaterial; a render uses {material.GetType().Name}.");
            var recipe = new ThreeMaterialRecipe(Name("threeMaterial", (uint)recipeOrder.Count), shader)
            {
                Instanced = mesh as InstancedMesh,
                PerViewCamera = usesOffscreenCameras, OffCenterCamera = offCenterCameras,
                ScreenOutput = CompensateScreen ? Display : null,
                InstanceAttributes = mesh.geometry.InstanceAttributes.ToDictionary(pair => pair.Key, pair => pair.Value.Type, StringComparer.Ordinal),
                Sample = (name, graph) => MaterialSampler(graph, name, shader)
            };
            hasShaderBatches = true;
            recipeOrder.Add(recipe);
            return recipe;
        }

        private ThreeMaterialRecipe SwapBatchRecipe(Mesh mesh, Material material)
            => swapBatchRecipes.TryGetValue((mesh, material), out var recipe) ? recipe
                : throw new RenderContractException("THREE_MATERIAL_NOT_COOKED",
                    $"{ObjectLabel(mesh)} renders with a material that its instances did not use in the first frame.")
                { Hint = "Make every per-render material of an InstancedMesh (or override of a scene with one) appear in the first animation frame." };

        private readonly HashSet<Mesh> swapResolved = [];
        private readonly Dictionary<Mesh, Material> swapScratch = new();
        private static readonly List<(Mesh Mesh, Material Previous, int Draws)> noAssignments = [];

        /// <summary>Three.js draws each render with the materials assigned at that call. The engine records the
        /// frame and draws it later, so each draw keeps the meshes whose material changed after it was recorded.</summary>
        private void ResolveMaterialSwaps()
        {
            var pending = MaterialAssignments.Pending;
            if (pending is null && !commands.Any(static draw => draw.Materials is not null)) return;
            budget.ValidateInput(24L * (pending?.Count ?? 0));
            for (int i = 0; i < commands.Count; i++)
            {
                var draw = commands[i];
                if (draw.Scene is not { } scene) continue;
                var materials = swapScratch;
                materials.Clear();
                // Scene.overrideMaterial at draw i (recorded in AddDraw) replaces every visible mesh's material.
                var overridden = draw.Materials;
                if (overridden is not null)
                    foreach (var (mesh, material) in overridden)
                        if (material != mesh.material) materials[mesh] = material;
                swapResolved.Clear();
                foreach (var (mesh, previous, recorded) in pending ?? noAssignments)
                {
                    // The first assignment after draw i holds the material that draw i saw.
                    if (recorded <= i || !swapResolved.Add(mesh) || previous == mesh.material) continue;
                    if (overridden?.ContainsKey(mesh) == true) continue;
                    Object3D root = mesh;
                    while (root.parent is { } parent) root = parent;
                    if (root != scene || draw.Hidden?.Contains(mesh) == true || !previous.visible) continue;
                    if (mesh is Points or Sprite || previous is BillboardMaterial || mesh.material is BillboardMaterial)
                        throw new RenderContractException("THREE_MATERIAL_SWAP_IN_FRAME",
                            $"{ObjectLabel(mesh)}: mesh.material changed after draw {i + 1} ({draw.Label}) in the same frame. " +
                            "Per-render materials are supported on Mesh, InstancedMesh and InstancedBufferGeometry, not on Points or Sprite.")
                        {
                            Hint = "Create a second object that shares the geometry with the other material, add both, " +
                                "and switch visible between the renders, or put the second object in another Scene."
                        };
                    materials[mesh] = previous;
                }
                if (materials.Count == 0 && overridden is null) continue;
                // The selection is immutable once recorded. Keep the draw's own (or the last accepted frame's)
                // selection when it has the same pairs, so an override drawn every frame allocates no copy.
                var prior = i < previousCommands.Count && previousCommands[i].CookIndex == draw.CookIndex ? previousCommands[i].Materials : null;
                var selection = materials.Count == 0 ? null
                    : overridden is not null && SameMaterials(materials, overridden) ? overridden
                    : prior is not null && SameMaterials(materials, prior) ? prior
                    : new Dictionary<Mesh, Material>(materials);
                materials.Clear();
                swapResolved.Clear();
                if (!ReferenceEquals(selection, overridden)) commands[i] = draw with { Materials = selection };
            }
        }

        private readonly Stack<Object3D> overrideWalk = new();

        /// <summary>Scene.overrideMaterial: every mesh the draw shows uses the override (the final pruning against
        /// mesh.material happens in ResolveMaterialSwaps, after the frame's last assignment).</summary>
        private Dictionary<Mesh, Material> OverrideMaterials(Scene scene, Material material, HashSet<Object3D>? hidden, Dictionary<Mesh, Material>? previous)
        {
            material.CheckAlive();
            if (material is BillboardMaterial)
                throw new RenderContractException("THREE_OVERRIDE_MATERIAL",
                    "Scene.overrideMaterial cannot be a SpriteMaterial or PointsMaterial.")
                { Hint = "Use a mesh material (MeshBasicMaterial, MeshNormalMaterial, ShaderMaterial, ...)." };
            var result = swapScratch;
            result.Clear();
            var stack = overrideWalk;
            stack.Clear();
            stack.Push(scene);
            while (stack.TryPop(out var node))
            {
                if (!node.visible) continue;
                if (node is Mesh mesh && hidden?.Contains(mesh) != true && mesh.material != material)
                {
                    if (mesh is Points or Sprite or Line || mesh.material is BillboardMaterial)
                    {
                        stack.Clear();
                        result.Clear();
                        throw new RenderContractException("THREE_OVERRIDE_MATERIAL",
                            $"{ObjectLabel(mesh)}: Scene.overrideMaterial is drawn on Mesh, InstancedMesh and InstancedBufferGeometry, not on Line, Points or Sprite.")
                        {
                            Hint = "Hide those objects (visible = false) for the override render, or put the meshes to override in their own Scene."
                        };
                    }
                    result[mesh] = material;
                }
                for (int i = node.children.Count - 1; i >= 0; i--) stack.Push(node.children[i]);
            }
            // The same render of the last accepted frame drew the same override: share its immutable selection.
            var selection = previous is not null && SameMaterials(result, previous) ? previous : new Dictionary<Mesh, Material>(result);
            result.Clear();
            return selection;
        }

        private static bool SameMaterials(Dictionary<Mesh, Material>? first, Dictionary<Mesh, Material>? second)
        {
            if (first is null || second is null) return first is null && second is null;
            if (first.Count != second.Count) return false;
            foreach (var (mesh, material) in first)
                if (!second.TryGetValue(mesh, out var other) || other != material) return false;
            return true;
        }

        private readonly List<(Mesh Mesh, Material Material)> swapPairs = [];

        /// <summary>The (mesh, material) pairs that the recorded draws use besides each mesh's final material.
        /// A reused list: read it before the next call.</summary>
        private List<(Mesh Mesh, Material Material)>? SwapPairs()
        {
            var pairs = swapPairs;
            pairs.Clear();
            foreach (var draw in commands)
                if (draw.Materials is { } materials)
                    foreach (var pair in materials)
                        if (pair.Value != pair.Key.material && !pairs.Contains((pair.Key, pair.Value)))
                            pairs.Add((pair.Key, pair.Value));
            return pairs.Count == 0 ? null : pairs;
        }

        private bool SwapInstancesChanged()
        {
            var pairs = SwapPairs();
            if ((pairs?.Count ?? 0) != swapInstances.Count + swapBatches.Count) return true;
            if (pairs is null) return false;
            foreach (var pair in pairs)
                if (swapBatches.TryGetValue(pair, out var batch) ? !ReferenceEquals(batch.Geometry, pair.Mesh.geometry)
                    : !swapInstances.TryGetValue(pair, out var entry) || !ReferenceEquals(entry.Geometry, pair.Mesh.geometry)) return true;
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
            var nextBatches = new Dictionary<(Mesh Mesh, Material Material), Batch>();
            if (SwapPairs() is { } pairs)
                foreach (var (mesh, material) in pairs)
                {
                    if (IsBatch(mesh))
                    {
                        var batchRecipe = SwapBatchRecipe(mesh, material);
                        nextBatches.Add((mesh, material), ApplyBatch(candidate, mesh, geometry[mesh.geometry].Id, batchRecipe,
                            swapBatches.GetValueOrDefault((mesh, material)), view, material));
                        continue;
                    }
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
            foreach (var (key, prior) in swapBatches)
                if (!nextBatches.ContainsKey(key)) RemoveBatch(candidate, prior);
            nextSwapInstances = next;
            nextSwapBatches = nextBatches;
        }

        private void CommitSwapInstances()
        {
            if (nextSwapInstances is { } next) swapInstances = next;
            if (nextSwapBatches is { } batches) swapBatches = batches;
            nextSwapInstances = null;
            nextSwapBatches = null;
        }

        private bool SwapBatchChanged(KeyValuePair<(Mesh Mesh, Material Material), Batch> pair, N.Matrix4x4 view)
            => BatchChanged(pair.Value, false, SwapBatchReceiveShadow(pair.Key.Mesh, pair.Key.Material), BatchOrder(pair.Key.Mesh, view));

        private bool SwapBatchReceiveShadow(Mesh mesh, Material material)
            => material is ShaderMaterial || mesh.receiveShadow || OmitShadowlessBinding;
    }
}
