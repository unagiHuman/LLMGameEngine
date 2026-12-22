using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public sealed partial class WebGLRenderer
    {
        private Dictionary<Scene, uint> sceneLayers = new();
        private readonly Dictionary<Scene, int> sceneRevisions = new();
        private RenderViewInstanceLayers[] instanceLayers = [];
        private ThreeRasterSequence?[] sequences = [];
        private uint[] drawLayers = [];
        private uint cubeLayers;
        private ThreeDraw[] layerDraws = [];
        private bool useInstanceLayers;
        private bool layersChanged;
        private long layerMembership;
        private sealed record LayerBindings(long Membership, ThreeDraw[] Selection, uint[] Masks,
            ThreeRasterSequence?[] Sequences, RenderViewInstanceLayers[] Instances, bool UsesLayers, uint CubeLayers, ThreeDraw? CubeSelection);

        private void FreezeSceneLayers()
        {
            sceneLayers = SceneLayers(declaration);
            drawLayers = new uint[declaration.Length];
            sequences = new ThreeRasterSequence?[declaration.Length];
        }

        private Dictionary<Scene, uint> SceneLayers(ThreeDraw[] draws)
        {
            var layers = new Dictionary<Scene, uint>();
            foreach (var scene in draws.Select(draw => draw.Scene).Append(cookedCube?.Selection.Scene).OfType<Scene>())
            {
                if (layers.ContainsKey(scene)) continue;
                if (layers.Count == 32)
                    throw new RenderContractException("THREE_SCENE_LAYERS", "One renderer supports at most 32 distinct Scene roots.");
                layers.Add(scene, 1u << layers.Count);
            }
            return layers;
        }

        private readonly Stack<(Object3D Node, bool ParentHidden)> visibilityStack = new();

        private readonly HashSet<Object3D> hiddenScratch = [];

        private HashSet<Object3D>? HiddenMeshes(Scene scene, Object3D? viewer = null, HashSet<Object3D>? previous = null)
        {
            // The scratch set never leaves this call. Only a complete, immutable
            // selection may be shared by previously accepted draw plans.
            var hidden = hiddenScratch;
            hidden.Clear();
            foreach (var mesh in scene.InvisibleMaterials()) hidden.Add(mesh);
            // Layers are tested per mesh (not inherited), as in Three.js. Skip the walk while every object is on layer 0.
            int viewMask = viewer?.layers.mask ?? 1;
            bool layered = Layers.NonDefaultCount != 0 || (viewMask & 1) == 0;
            if (layered || scene.HiddenSubtreeCount != 0) visibilityStack.Push((scene, false));
            while (visibilityStack.TryPop(out var item))
            {
                var (node, parentHidden) = item;
                bool hide = parentHidden || !node.visible;
                if (node is Mesh && (hide || layered && (node.layers.mask & viewMask) == 0)) hidden.Add(node);
                var children = node.children;
                for (int i = 0; i < children.Count; i++)
                {
                    var child = children[i];
                    if (hide || layered || child.HiddenSubtreeCount != 0) visibilityStack.Push((child, hide));
                }
            }
            if (hidden.Count == 0) return null;
            var snapshot = previous is not null && previous.SetEquals(hidden) ? previous : new HashSet<Object3D>(hidden);
            hidden.Clear();
            return snapshot;
        }

        // Three.js calls these while drawing each listed object. Here a render call is recorded and submitted later,
        // so they run once per render call for each visible mesh the camera's layers include.
        private void CallRenderCallbacks(Scene scene, Object3D viewer, HashSet<Object3D>? hidden, bool before)
        {
            if (Object3D.BeforeRenderCount == 0) return;
            visibilityStack.Push((scene, false));
            while (visibilityStack.TryPop(out var item))
            {
                var (node, _) = item;
                if (!node.visible) continue;
                if (node is Mesh mesh && node.HasRenderCallbacks && hidden?.Contains(node) != true)
                {
                    if (before) mesh.BeforeRender(this, scene, viewer, mesh.geometry, mesh.material);
                    else mesh.AfterRender(this, scene, viewer, mesh.geometry, mesh.material);
                }
                for (int i = node.children.Count - 1; i >= 0; i--) visibilityStack.Push((node.children[i], false));
            }
        }

        private static bool SameSelection(ThreeDraw first, ThreeDraw second)
            => first.Scene == second.Scene && SameSet(first.Hidden, second.Hidden) && SameSet(first.Members, second.Members) &&
                SameMaterials(first.Materials, second.Materials);

        private static bool SameSet(HashSet<Object3D>? first, HashSet<Object3D>? second)
            => first is { } set ? second is { } other && set.SetEquals(other) : second is null;

        /// <summary>Three.js draws each render with the scene tree of that call. A subtree moved to another root
        /// later in the frame (for example a group added to a private shadow Scene, drawn, and added back) keeps the
        /// root it had at each earlier draw: those draws list it in Members, or in Hidden when it arrived later.</summary>
        private void ResolveTreeMoves()
        {
            // The lambda below captures method-scope locals; keep it in a separate method so the common
            // frame without tree moves does not allocate its closure (steady frames allocate 0 B).
            if (MaterialAssignments.Moves is { } moves) ResolveTreeMoves(moves);
        }

        private readonly HashSet<Object3D> moveSeen = [], moveMembers = [], moveAbsent = [];
        private readonly Stack<Object3D> moveWalk = new();

        private void ResolveTreeMoves(List<(Object3D Child, Object3D Root, int Draws)> moves)
        {
            for (int i = 0; i < commands.Count; i++)
            {
                var draw = commands[i];
                if (draw.Scene is not { } scene) continue;
                moveSeen.Clear();
                moveMembers.Clear();
                moveAbsent.Clear();
                foreach (var (child, root, recorded) in moves)
                {
                    // The first removal after draw i of a subtree holding the mesh names the root the mesh had at draw i.
                    if (recorded <= i) continue;
                    moveWalk.Push(child);
                    while (moveWalk.TryPop(out var node))
                    {
                        for (int c = node.children.Count - 1; c >= 0; c--) moveWalk.Push(node.children[c]);
                        if (node is not Mesh || !moveSeen.Add(node)) continue;
                        var end = node;
                        while (end.parent is { } up) end = up;
                        if (root == scene && end != scene)
                        {
                            if (!RendersScene(end))
                            {
                                moveWalk.Clear();
                                throw new RenderContractException("THREE_SCENE_MOVE_DETACHED",
                                    $"{ObjectLabel(node)} was drawn by render {i + 1} ({draw.Label}) and is in no rendered Scene at the end of the frame.")
                                {
                                    Hint = "Add the object back to a Scene that this frame renders (as after shadowScene.add(group); renderer.render(shadowScene, camera); scene.add(group))."
                                };
                            }
                            moveMembers.Add(node);
                        }
                        else if (root != scene && end == scene) moveAbsent.Add(node);
                    }
                }
                if (moveMembers.Count == 0 && moveAbsent.Count == 0) continue;
                // A subtree moved the same way every frame gives the same sets. Reuse the last accepted
                // recording's (immutable once published) instead of allocating them again.
                var prior = i < previousCommands.Count && previousCommands[i].CookIndex == draw.CookIndex ? previousCommands[i] : null;
                var members = moveMembers.Count == 0 ? null
                    : prior?.Members is { } priorMembers && priorMembers.SetEquals(moveMembers) ? priorMembers : new HashSet<Object3D>(moveMembers);
                var hidden = draw.Hidden;
                if (moveAbsent.Count != 0)
                {
                    if (prior?.Hidden is { } priorHidden && HoldsUnion(priorHidden, draw.Hidden, moveAbsent)) hidden = priorHidden;
                    else
                    {
                        hidden = draw.Hidden is null ? new HashSet<Object3D>(moveAbsent) : new HashSet<Object3D>(draw.Hidden);
                        hidden.UnionWith(moveAbsent);
                    }
                }
                commands[i] = draw with { Members = members, Hidden = hidden };
            }
            moveSeen.Clear();
            moveMembers.Clear();
            moveAbsent.Clear();
        }

        private bool RendersScene(Object3D root)
        {
            foreach (var other in commands)
                if (other.Scene == root) return true;
            return false;
        }

        /// <summary>Whether <paramref name="set"/> equals <paramref name="first"/> ∪ <paramref name="second"/>, without allocating.</summary>
        private static bool HoldsUnion(HashSet<Object3D> set, HashSet<Object3D>? first, HashSet<Object3D> second)
        {
            int count = first?.Count ?? 0;
            if (first is not null)
                foreach (var node in first)
                    if (!set.Contains(node)) return false;
            foreach (var node in second)
            {
                if (!set.Contains(node)) return false;
                if (first?.Contains(node) != true) count++;
            }
            return count == set.Count;
        }

        private ThreeDraw? layerCubeSelection;

        private void CheckVisibilityCapacity()
        {
            var cube = acceptedCube?.Selection;
            if (commands.Count + (cube is null ? 0 : 1) <= 32 ||
                cube?.Hidden is null && !commands.Any(draw => draw.Hidden is not null || draw.Members is not null)) return;
            var selections = new List<ThreeDraw>();
            foreach (var draw in commands.Append(cube).OfType<ThreeDraw>())
            {
                if (draw.Scene is null || selections.Any(other => SameSelection(draw, other))) continue;
                if (selections.Count == 32)
                    throw new RenderContractException("THREE_SCENE_LAYERS", "One renderer supports at most 32 distinct scene visibility selections per frame.");
                selections.Add(draw);
            }
        }

        private void RefreshLayers(bool membershipChanged = true, bool switchedPlan = false)
        {
            if (membershipChanged) layerMembership++;
            if (!membershipChanged && !switchedPlan && SameVisibility(layerDraws) && SameCubeSelection(layerCubeSelection)) return;
            if (activePlan.LayerCache is { } cached && cached.Membership == layerMembership && SameVisibility(cached.Selection) && SameCubeSelection(cached.CubeSelection))
            {
                (layerDraws, drawLayers, sequences, instanceLayers, useInstanceLayers, cubeLayers, layerCubeSelection) =
                    (cached.Selection, cached.Masks, cached.Sequences, cached.Instances, cached.UsesLayers, cached.CubeLayers, cached.CubeSelection);
                layersChanged = true;
                return;
            }

            bool hasHidden = commands.Any(draw => draw.Hidden is not null || draw.Members is not null || draw.Materials is not null) ||
                acceptedCube?.Selection.Hidden is not null;
            // Reuse the Scene masks when visibility is unmodified. Otherwise assign one bit
            // per distinct draw selection so the same scene can have different visible objects.
            var selections = new List<ThreeDraw>();
            uint[] masks = new uint[commands.Count];
            uint Select(ThreeDraw draw)
            {
                if (draw.Scene is null) return 0;
                if (!hasHidden) return sceneLayers[draw.Scene];
                int selection = selections.FindIndex(other => SameSelection(draw, other));
                if (selection < 0)
                {
                    if (selections.Count == 32)
                        throw new RenderContractException("THREE_SCENE_LAYERS", "One renderer supports at most 32 distinct scene visibility selections per frame.");
                    selection = selections.Count;
                    selections.Add(draw);
                }
                return 1u << selection;
            }
            for (int i = 0; i < commands.Count; i++) masks[i] = Select(commands[i]);
            layerCubeSelection = acceptedCube?.Selection;
            cubeLayers = layerCubeSelection is { } cube ? Select(cube) : 0;

            foreach (var scene in sceneLayers.Keys) sceneRevisions[scene] = scene.TreeRevision;
            useInstanceLayers = hasHidden || sceneLayers.Count > 1;
            var layers = new Dictionary<uint, uint>();
            if (useInstanceLayers)
            {
                Scene root = null!;
                foreach (var (node, parent) in nodes)
                {
                    if (parent < 0) root = (Scene)node;
                    if (node is not Mesh) continue;
                    uint mask = hasHidden ? 0 : sceneLayers[root];
                    for (int i = 0; i < selections.Count; i++)
                        if ((selections[i].Scene == root || selections[i].Members?.Contains(node) == true) &&
                            selections[i].Hidden?.Contains(node) != true &&
                            selections[i].Materials?.ContainsKey((Mesh)node) != true) mask |= 1u << i;
                    if (node is Mesh batch && IsBatch(batch))
                    {
                        var entry = batches[batch];
                        for (uint i = 0; i < entry.Worlds.Length; i++) layers.Add(entry.FirstObject + i, mask);
                    }
                    else if (node is Mesh mesh) layers.Add(instances[mesh].ObjectId, mask);
                }
                foreach (var ((mesh, material), entry) in swapBatches)
                {
                    uint mask = 0;
                    for (int i = 0; i < selections.Count; i++)
                        if (selections[i].Materials is { } materials && materials.TryGetValue(mesh, out var used) && used == material)
                            mask |= 1u << i;
                    for (uint i = 0; i < entry.Worlds.Length; i++) layers.Add(entry.FirstObject + i, mask);
                }
                foreach (var ((mesh, material), entry) in swapInstances)
                {
                    uint mask = 0;
                    for (int i = 0; i < selections.Count; i++)
                        if (selections[i].Materials is { } materials && materials.TryGetValue(mesh, out var used) && used == material)
                            mask |= 1u << i;
                    layers.Add(entry.ObjectId, mask);
                }
            }
            instanceLayers = layers.Select(row => new RenderViewInstanceLayers(row.Key, row.Value)).ToArray();
            drawLayers = new uint[declaration.Length];
            sequences = new ThreeRasterSequence?[declaration.Length];
            for (int i = 0; i < declaration.Length; i++)
            {
                drawLayers[i] = 0;
                for (int j = i; j < groupEnds[i]; j++) drawLayers[i] |= masks[j];
                if (groupEnds[i] > i + 1) sequences[i] = new(masks[i..groupEnds[i]], layers);
            }
            layerDraws = commands.ToArray();
            // Selection masks may grow with the scene. The plan cache retains only masks whose
            // size was already charged to the input budget and presence needs no Hidden set.
            if (!hasHidden && sequences.All(sequence => sequence is null) && instanceLayers.Length * 32L <= layerDraws.Length * 384L)
                activePlan.LayerCache = new(layerMembership, layerDraws, drawLayers, sequences, instanceLayers, useInstanceLayers, cubeLayers, layerCubeSelection);
            else activePlan.LayerCache = null;
            layersChanged = true;
        }

        private bool SameCubeSelection(ThreeDraw? selection)
            => acceptedCube?.Selection is { } cube ? selection is not null && SameSelection(cube, selection) : selection is null;

        private bool SameVisibility(ThreeDraw[] previous)
        {
            if (commands.Count != previous.Length) return false;
            for (int i = 0; i < commands.Count; i++)
                if (!SameSelection(commands[i], previous[i])) return false;
            return true;
        }

        private readonly record struct CameraCache(ThreeDraw Draw, bool PerView, bool OffCenter, bool Ordered,
            bool Compensate, ForwardCamera Camera);
        private CameraCache[] cameraCache = [];

        private ThreePresentation.Slot? presentation;

        internal ForwardCamera UpdatePresentation(ThreePresentation.Slot slot, RenderSceneBuilder builder,
            double milliseconds, Action<string, string, ThreeUniformValue> setUniform)
        {
            presentation = slot;
            try
            {
                var camera = Update(builder, milliseconds, setUniform);
                slot.Views = BuildViews(slot);
                slot.Plan = activePlan;
                return camera;
            }
            finally { presentation = null; }
        }

        private ForwardCamera DrawCamera(int index)
        {
            var draw = commands[index];
            bool ordered = renderOrders is not null, compensate = draw.Target is null && CompensateScreen;
            // The canvas clear is not tone mapped, also when EffectComposer only draws the scene.
            bool screenClear = compensate || draw.Target is null && ComposerDrawsScreen;
            if (presentation is { } slot && sequences[index] is null)
            {
                if (index >= slot.Cameras.Length) Array.Resize(ref slot.Cameras, commands.Count);
                ref var owned = ref slot.Cameras[index];
                var source = draw.RenderCamera!;
                var pose = usesOffscreenCameras ? PerViewCamera(draw) : source.ThreeCamera;
                var clearValue = screenClear && source.ClearColor is { } linear ? ScreenClear(linear) : source.ClearColor;
                if (owned is null || owned.ThreeRenderOrder != ordered || owned.ClearColor != clearValue ||
                    owned.Orthographic != source.Orthographic || owned.ThreeDepthType != source.ThreeDepthType ||
                    owned.ThreeDisplay != (compensate && usesOffscreenCameras) ||
                    owned.ThreeCamera.HasValue != pose.HasValue)
                    owned = source with { ThreeCamera = pose, ThreeRenderOrder = ordered,
                        ThreeDisplay = compensate && usesOffscreenCameras, ClearColor = clearValue };
                else owned.SetPresentationPose(source.ViewProjection, source.Eye, source.ViewDirection, pose);
                owned.Validate();
                return owned;
            }
            if (index >= cameraCache.Length) Array.Resize(ref cameraCache, commands.Count);
            ref var cached = ref cameraCache[index];
            // Ordered multi-draw clears depend on subsequent commands and must be rebuilt.
            if (sequences[index] is null && ReferenceEquals(cached.Draw, draw) &&
                cached.PerView == usesOffscreenCameras && cached.OffCenter == offCenterCameras &&
                cached.Ordered == ordered && cached.Compensate == screenClear) return cached.Camera;

            var camera = draw.RenderCamera!;
            if (usesOffscreenCameras || ordered || screenClear)
                camera = camera with
                {
                    ThreeCamera = usesOffscreenCameras ? PerViewCamera(draw) : camera.ThreeCamera,
                    ThreeRenderOrder = ordered,
                    ThreeDisplay = compensate && usesOffscreenCameras,
                    ClearColor = screenClear && camera.ClearColor is { } color ? ScreenClear(color) : camera.ClearColor
                };
            if (sequences[index] is not { } sequence)
            {
                cached = new(draw, usesOffscreenCameras, offCenterCameras, ordered, screenClear, camera);
                return camera;
            }
            if (draw.Target is null)
            {
                ThreeAttachmentClear?[]? clears = null;
                for (int i = 0; i < sequence.Masks.Length; i++)
                {
                    if (commands[index + i].Clear is not { } clear) continue;
                    clears ??= new ThreeAttachmentClear?[sequence.Masks.Length];
                    if (CompensateScreen && clear.Colors.FirstOrDefault() is { } color)
                        clear = new([ScreenClear(color)], clear.Depth);
                    clears[i] = clear;
                }
                if (clears is not null) sequence = sequence with { Clears = clears };
            }
            return camera with { ThreeSequence = sequence };
        }

        private static bool OffCenter(System.Numerics.Matrix4x4 projection) => projection.M31 != 0 || projection.M32 != 0;

        private ThreeCameraFrame PerViewCamera(ThreeDraw draw)
        {
            var view = draw.View;
            var x = new System.Numerics.Vector3(view.M11, view.M12, view.M13);
            var y = new System.Numerics.Vector3(view.M21, view.M22, view.M23);
            var z = new System.Numerics.Vector3(view.M31, view.M32, view.M33);
            const float tolerance = 1e-4f;
            if (MathF.Abs(x.LengthSquared() - 1) > tolerance || MathF.Abs(y.LengthSquared() - 1) > tolerance ||
                MathF.Abs(z.LengthSquared() - 1) > tolerance || MathF.Abs(System.Numerics.Vector3.Dot(x, y)) > tolerance ||
                MathF.Abs(System.Numerics.Vector3.Dot(x, z)) > tolerance || MathF.Abs(System.Numerics.Vector3.Dot(y, z)) > tolerance)
                throw new RenderContractException("THREE_VIEW_CAMERA_TRANSFORM",
                    "Additional Three camera renders require a rigid camera transform for the GLSL normalMatrix.");
            var projection = draw.Projection;
            bool orthographic = draw.OrthographicCamera is not null;
            // A perspective filmOffset / setViewOffset camera shifts the image (M31, M32). Programs read the shift only when
            // the Cook already had such a camera; a camera that becomes off-center later is rejected here.
            bool offCenter = !orthographic && offCenterCameras && OffCenter(projection);
            if (projection.M12 != 0 || projection.M13 != 0 || projection.M14 != 0 ||
                projection.M21 != 0 || projection.M23 != 0 || projection.M24 != 0 ||
                !offCenter && (projection.M31 != 0 || projection.M32 != 0) ||
                (orthographic ? projection.M34 != 0 || projection.M44 != 1 :
                    projection.M34 != -1 || projection.M41 != 0 || projection.M42 != 0 || projection.M44 != 0))
                throw new RenderContractException("THREE_VIEW_CAMERA_PROJECTION",
                    OffCenter(projection) && !orthographic
                        ? "A camera with filmOffset or setViewOffset in a render sequence with additional cameras must be off-center when the scene is first rendered (Cook). Set it in ThreeScene.Create()."
                        : "Use camera.updateProjectionMatrix() for a render sequence with additional cameras.");
            return new(view, new(projection.M11, projection.M22, projection.M33, projection.M43),
                    orthographic ? new(projection.M41, projection.M42) : null,
                    offCenter ? new(projection.M31, projection.M32) : null);
        }
    }
}
