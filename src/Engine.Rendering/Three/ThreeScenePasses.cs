using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public sealed partial class WebGLRenderer
    {
        private readonly Dictionary<Scene, uint> sceneLayers = new();
        private readonly Dictionary<Scene, int> sceneRevisions = new();
        private RenderViewInstanceLayers[] instanceLayers = [];
        private ThreeRasterSequence?[] sequences = [];
        private uint[] drawLayers = [];
        private bool layersChanged;

        private void FreezeSceneLayers()
        {
            sceneLayers.Clear();
            foreach (var draw in declaration)
            {
                if (draw.Scene is not { } scene || sceneLayers.ContainsKey(scene)) continue;
                if (sceneLayers.Count == 32)
                    throw new RenderContractException("THREE_SCENE_LAYERS", "One renderer supports at most 32 distinct Scene roots.");
                sceneLayers.Add(scene, 1u << sceneLayers.Count);
            }
            drawLayers = new uint[declaration.Length];
            sequences = new ThreeRasterSequence?[declaration.Length];
            for (int i = 0; i < declaration.Length; i++)
                for (int draw = i; draw < groupEnds[i]; draw++)
                    if (declaration[draw].Scene is { } scene) drawLayers[i] |= sceneLayers[scene];
        }

        private void RefreshLayers()
        {
            foreach (var scene in sceneLayers.Keys) sceneRevisions[scene] = scene.TreeRevision;
            var layers = new Dictionary<uint, uint>();
            if (sceneLayers.Count > 1)
            {
                uint mask = 0;
                foreach (var (node, parent) in nodes)
                {
                    if (parent < 0) mask = sceneLayers[(Scene)node];
                    if (node is InstancedMesh batch)
                    {
                        var entry = batches[batch];
                        for (uint i = 0; i < entry.Worlds.Length; i++) layers.Add(entry.FirstObject + i, mask);
                    }
                    else if (node is Mesh mesh) layers.Add(instances[mesh].ObjectId, mask);
                }
            }
            instanceLayers = layers.Select(row => new RenderViewInstanceLayers(row.Key, row.Value)).ToArray();
            for (int i = 0; i < declaration.Length; i++)
            {
                if (groupEnds[i] <= i + 1) continue;
                var masks = commands.Skip(i).Take(groupEnds[i] - i).Select(draw => sceneLayers[draw.Scene!]).ToArray();
                sequences[i] = new(masks, layers);
            }
            layersChanged = true;
        }

        private ForwardCamera DrawCamera(int index)
        {
            var draw = commands[index];
            var camera = draw.RenderCamera!;
            if (usesOffscreenCameras)
            {
                var view = draw.View;
                var x = new System.Numerics.Vector3(view.M11, view.M12, view.M13);
                var y = new System.Numerics.Vector3(view.M21, view.M22, view.M23);
                var z = new System.Numerics.Vector3(view.M31, view.M32, view.M33);
                const float tolerance = 1e-4f;
                if (MathF.Abs(x.LengthSquared() - 1) > tolerance || MathF.Abs(y.LengthSquared() - 1) > tolerance ||
                    MathF.Abs(z.LengthSquared() - 1) > tolerance ||
                    MathF.Abs(System.Numerics.Vector3.Dot(x, y)) > tolerance ||
                    MathF.Abs(System.Numerics.Vector3.Dot(x, z)) > tolerance ||
                    MathF.Abs(System.Numerics.Vector3.Dot(y, z)) > tolerance)
                    throw new RenderContractException("THREE_VIEW_CAMERA_TRANSFORM",
                        "Additional Three camera renders require a rigid camera transform for the GLSL normalMatrix.");
                var projection = draw.Projection;
                if (projection.M12 != 0 || projection.M13 != 0 || projection.M14 != 0 ||
                    projection.M21 != 0 || projection.M23 != 0 || projection.M24 != 0 ||
                    projection.M31 != 0 || projection.M32 != 0 || projection.M34 != -1 ||
                    projection.M41 != 0 || projection.M42 != 0 || projection.M44 != 0)
                    throw new RenderContractException("THREE_VIEW_CAMERA_PROJECTION",
                        "Use PerspectiveCamera.updateProjectionMatrix() for a render sequence with additional cameras.");
                camera = camera with { ThreeCamera = new(view, new(projection.M11, projection.M22, projection.M33, projection.M43)) };
            }
            return sequences[index] is { } sequence ? camera with { ThreeSequence = sequence } : camera;
        }
    }
}
