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
        private ThreeDraw[] layerDraws = [];
        private bool useInstanceLayers;
        private bool layersChanged;
        private long layerMembership;
        private sealed record LayerBindings(long Membership, ThreeDraw[] Selection, uint[] Masks,
            ThreeRasterSequence?[] Sequences, RenderViewInstanceLayers[] Instances, bool UsesLayers);

        private void FreezeSceneLayers()
        {
            sceneLayers = SceneLayers(declaration);
            drawLayers = new uint[declaration.Length];
            sequences = new ThreeRasterSequence?[declaration.Length];
        }

        private static Dictionary<Scene, uint> SceneLayers(ThreeDraw[] draws)
        {
            var layers = new Dictionary<Scene, uint>();
            foreach (var draw in draws)
            {
                if (draw.Scene is not { } scene || layers.ContainsKey(scene)) continue;
                if (layers.Count == 32)
                    throw new RenderContractException("THREE_SCENE_LAYERS", "One renderer supports at most 32 distinct Scene roots.");
                layers.Add(scene, 1u << layers.Count);
            }
            return layers;
        }

        private readonly Stack<(Object3D Node, bool ParentHidden)> visibilityStack = new();

        private HashSet<Object3D>? HiddenMeshes(Scene scene)
        {
            var materials = scene.InvisibleMaterials();
            HashSet<Object3D>? hidden = materials.Length == 0 ? null : new(materials);
            if (scene.HiddenSubtreeCount == 0) return hidden;
            visibilityStack.Push((scene, false));
            while (visibilityStack.TryPop(out var item))
            {
                var (node, parentHidden) = item;
                bool hide = parentHidden || !node.visible;
                if (hide && node is Mesh) (hidden ??= []).Add(node);
                foreach (var child in node.children)
                    if (hide || child.HiddenSubtreeCount != 0) visibilityStack.Push((child, hide));
            }
            return hidden;
        }

        private static bool SameSelection(ThreeDraw first, ThreeDraw second)
            => first.Scene == second.Scene && (first.Hidden is { } hidden
                ? second.Hidden is { } other && hidden.SetEquals(other)
                : second.Hidden is null);

        private void RefreshLayers(bool membershipChanged = true, bool switchedPlan = false)
        {
            if (membershipChanged) layerMembership++;
            if (!membershipChanged && !switchedPlan && SameVisibility(layerDraws)) return;
            if (activePlan.LayerCache is { } cached && cached.Membership == layerMembership && SameVisibility(cached.Selection))
            {
                (layerDraws, drawLayers, sequences, instanceLayers, useInstanceLayers) =
                    (cached.Selection, cached.Masks, cached.Sequences, cached.Instances, cached.UsesLayers);
                layersChanged = true;
                return;
            }

            bool hasHidden = commands.Any(draw => draw.Hidden is not null);
            // Reuse the Scene masks when visibility is unmodified. Otherwise assign one bit
            // per distinct draw selection so the same scene can have different visible objects.
            var selections = new List<ThreeDraw>();
            uint[] masks = new uint[commands.Count];
            for (int i = 0; i < commands.Count; i++)
            {
                var draw = commands[i];
                if (draw.Scene is null) continue;
                if (!hasHidden) { masks[i] = sceneLayers[draw.Scene]; continue; }
                int selection = selections.FindIndex(other => SameSelection(draw, other));
                if (selection < 0)
                {
                    if (selections.Count == 32)
                        throw new RenderContractException("THREE_SCENE_LAYERS", "One renderer supports at most 32 distinct scene visibility selections per frame.");
                    selection = selections.Count;
                    selections.Add(draw);
                }
                masks[i] = 1u << selection;
            }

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
                        if (selections[i].Scene == root && selections[i].Hidden?.Contains(node) != true) mask |= 1u << i;
                    if (node is Mesh batch && IsBatch(batch))
                    {
                        var entry = batches[batch];
                        for (uint i = 0; i < entry.Worlds.Length; i++) layers.Add(entry.FirstObject + i, mask);
                    }
                    else if (node is Mesh mesh) layers.Add(instances[mesh].ObjectId, mask);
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
                activePlan.LayerCache = new(layerMembership, layerDraws, drawLayers, sequences, instanceLayers, useInstanceLayers);
            else activePlan.LayerCache = null;
            layersChanged = true;
        }

        private bool SameVisibility(ThreeDraw[] previous)
        {
            if (commands.Count != previous.Length) return false;
            for (int i = 0; i < commands.Count; i++)
                if (!SameSelection(commands[i], previous[i])) return false;
            return true;
        }

        private ForwardCamera DrawCamera(int index)
        {
            var draw = commands[index];
            var camera = usesOffscreenCameras ? PerViewCamera(draw) : draw.RenderCamera!;
            if (draw.Target is null && CompensateScreen)
                camera = camera with { ThreeDisplay = usesOffscreenCameras,
                    ClearColor = camera.ClearColor is { } color ? ScreenClear(color) : null };
            return sequences[index] is { } sequence ? camera with { ThreeSequence = sequence } : camera;
        }

        private static ForwardCamera PerViewCamera(ThreeDraw draw)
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
            if (projection.M12 != 0 || projection.M13 != 0 || projection.M14 != 0 ||
                projection.M21 != 0 || projection.M23 != 0 || projection.M24 != 0 ||
                projection.M31 != 0 || projection.M32 != 0 || projection.M34 != -1 ||
                projection.M41 != 0 || projection.M42 != 0 || projection.M44 != 0)
                throw new RenderContractException("THREE_VIEW_CAMERA_PROJECTION",
                    "Use PerspectiveCamera.updateProjectionMatrix() for a render sequence with additional cameras.");
            return draw.RenderCamera! with
            {
                ThreeCamera = new(view, new(projection.M11, projection.M22, projection.M33, projection.M43))
            };
        }
    }
}
