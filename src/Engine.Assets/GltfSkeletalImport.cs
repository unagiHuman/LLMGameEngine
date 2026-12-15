using System.Numerics;
using Engine.Gameplay;
using Engine.Rendering;

namespace Engine.Assets;

internal sealed partial class GltfReader
{
    private GltfSkinAsset[] ReadSkins(SceneGraph selected, GltfPrimitivePlacement[] placements, GltfPrimitiveAsset[] primitives)
    {
        var entries = Array(root, "skins", Capacity(32, 32)); var nodes = Array(root, "nodes", Capacity(SceneGraph.MaximumNodes - 1, 64));
        var parents = new int[nodes.Length]; System.Array.Fill(parents, -1);
        for (int i = 0; i < nodes.Length; i++) foreach (var child in Array(nodes[i], "children", nodes.Length)) parents[child.GetInt32()] = i;
        var result = new GltfSkinAsset[entries.Length];
        for (int s = 0; s < entries.Length; s++)
        {
            var skin = entries[s]; string path = $"skins[{s}]";
            int jointLimit = skinBudget is null ? CpuSkinning.DefaultMaximumJoints : Capacity(CpuSkinning.BudgetedMaximumJoints, 192);
            var joints = Array(skin, "joints", jointLimit).Select(j => j.GetInt32()).ToArray();
            SkinBudget(joints.Length * 192L, path);
            if (joints.Length == 0 || joints.Any(i => i < 0 || i >= nodes.Length) || joints.Distinct().Count() != joints.Length) Fail("GLTF_SKIN_JOINTS", path);
            bool Ancestor(int parent, int child) { for (int at = child; at >= 0; at = parents[at]) if (at == parent) return true; return false; }
            int common = joints[0]; while (common >= 0 && joints.Any(j => !Ancestor(common, j))) common = parents[common];
            if (common < 0) Fail("GLTF_SKIN_ROOT", path);
            string? skeleton = null;
            if (skin.TryGetProperty("skeleton", out _)) { int rootIndex = Integer(skin, "skeleton", 0, nodes.Length - 1); if (!Ancestor(rootIndex, common)) Fail("GLTF_SKIN_ROOT", path); skeleton = "node/" + rootIndex; }
            var inverse = Enumerable.Repeat(Matrix4x4.Identity, joints.Length).ToArray();
            if (skin.TryGetProperty("inverseBindMatrices", out var index))
            {
                var data = Accessor(index.GetInt32(), 16, 4096);
                if (data.ComponentType != 5126 || data.Normalized || data.Count < joints.Length) Fail("GLTF_INVERSE_BIND", path);
                for (int j = 0; j < joints.Length; j++)
                {
                    var m = data.Values.AsSpan(j * 16, 16).ToArray().Select(v => (float)v).ToArray();
                    inverse[j] = new(m[0],m[1],m[2],m[3],m[4],m[5],m[6],m[7],m[8],m[9],m[10],m[11],m[12],m[13],m[14],m[15]);
                    if (m[3] != 0 || m[7] != 0 || m[11] != 0 || m[15] != 1 || !Matrix4x4.Invert(inverse[j], out _)) Fail("GLTF_INVERSE_BIND", path);
                }
            }
            foreach (var at in placements.Where(p => p.SkinIndex == s))
            {
                if (joints.Any(j => !selected.Contains("node/" + j)) || !selected.Contains("node/" + common)) Fail("GLTF_SKIN_SCENE", path);
                var vertices = primitives[at.PrimitiveIndex].SkinVertices;
                if (vertices.Length == 0 || vertices.Any(v => v.Joints.Any(j => j < 0 || j >= joints.Length))) Fail("GLTF_SKIN_VERTEX_JOINT", path);
            }
            CookedBudget(joints.Length * 80L); result[s] = new(Text(skin, "name", "Skin " + s), skeleton, joints.Select(j => "node/" + j).ToArray(), inverse);
        }
        return result;
    }
    private GltfAnimationClip[] ReadAnimations(int[][] meshes, GltfPrimitiveAsset[] primitives)
    {
        var entries = Array(root, "animations", Capacity(64, 32)); var nodes = Array(root, "nodes", Capacity(SceneGraph.MaximumNodes - 1, 64)); long keys = 0;
        var result = new GltfAnimationClip[entries.Length];
        for (int a = 0; a < entries.Length; a++)
        {
            var entry = entries[a]; var samplers = Array(entry, "samplers", Capacity(128, 32)); var channels = Array(entry, "channels", Capacity(128, 32));
            if (channels.Length == 0) Fail("GLTF_ANIMATION_CHANNELS", "animations");
            var seen = new HashSet<(int, string)>(); var tracks = new List<GltfAnimationTrack>();
            foreach (var channel in channels)
            {
                int sampler = Integer(channel, "sampler", 0, samplers.Length - 1); var target = channel.GetProperty("target");
                if (target.TryGetProperty("extensions", out var targetExtensions) && targetExtensions.EnumerateObject().Any()) Fail("GLTF_ANIMATION_TARGET", "target");
                int node = Integer(target, "node", 0, nodes.Length - 1); string path = Text(target, "path");
                if (!seen.Add((node, path))) Fail("GLTF_ANIMATION_DUPLICATE", "channels");
                var property = path switch { "translation" => GltfAnimationPath.Translation, "rotation" => GltfAnimationPath.Rotation, "scale" => GltfAnimationPath.Scale, "weights" => GltfAnimationPath.Weights, _ => throw new AssetImportException("GLTF_ANIMATION_PATH", path) };
                if (property != GltfAnimationPath.Weights && nodes[node].TryGetProperty("matrix", out _)) Fail("GLTF_ANIMATION_MATRIX_TARGET", "node/" + node);
                var declaration = samplers[sampler]; string interpolation = Text(declaration, "interpolation", "LINEAR");
                var kind = interpolation switch { "LINEAR" => GltfAnimationInterpolation.Linear, "STEP" => GltfAnimationInterpolation.Step, "CUBICSPLINE" => GltfAnimationInterpolation.CubicSpline, _ => throw new AssetImportException("GLTF_ANIMATION_INTERPOLATION", interpolation) };
                var input = Accessor(declaration.GetProperty("input").GetInt32(), 1, 4096); keys += input.Count;
                if (sourceBudget is null && keys > 65536 || input.ComponentType != 5126 || input.Normalized || input.Values.Any(t => t < 0 || sourceBudget is null && t > 1e9)) Fail("GLTF_ANIMATION_TIME", "input");
                for (int i = 1; i < input.Count; i++) if (input.Values[i] <= input.Values[i - 1]) Fail("GLTF_ANIMATION_TIME", "input");
                int multiplier = kind == GltfAnimationInterpolation.CubicSpline ? 3 : 1;
                if (property == GltfAnimationPath.Weights)
                {
                    int count = NodeMorphWeights(nodes[node], meshes, primitives, "node/" + node).Count;
                    if (count == 0) Fail("GLTF_MORPH_ANIMATION_TARGET", "node/" + node);
                    int samples = checked(input.Count * multiplier * count);
                    CookedBudget(input.Count * 4L + samples * 4L);
                    var weights = Accessor(declaration.GetProperty("output").GetInt32(), 1, samples);
                    if (weights.Count != samples || weights.ComponentType != 5126 || weights.Normalized ||
                        (multiplier == 3 && input.Count < 2)) Fail("GLTF_MORPH_ANIMATION_OUTPUT", "output");
                    tracks.Add(new("node/" + node, kind, input.Values.Select(t => (float)t).ToArray(),
                        weights.Values.Select(value => (float)value).ToArray(), count));
                    continue;
                }
                int components = property == GltfAnimationPath.Rotation ? 4 : 3;
                var output = Accessor(declaration.GetProperty("output").GetInt32(), components, 12288);
                if (output.Count != input.Count * multiplier || (multiplier == 3 && input.Count < 2) || !(output.ComponentType == 5126 && !output.Normalized || property == GltfAnimationPath.Rotation && output.ComponentType is 5120 or 5121 or 5122 or 5123 && output.Normalized)) Fail("GLTF_ANIMATION_OUTPUT", "output");
                var values = new Vector4[output.Count];
                for (int i = 0; i < values.Length; i++)
                {
                    int at = i * components; var value = new Vector4((float)output.Values[at], (float)output.Values[at + 1], (float)output.Values[at + 2], components == 4 ? (float)output.Values[at + 3] : 0);
                    if (property == GltfAnimationPath.Rotation && (multiplier == 1 || i % 3 == 1))
                    { if (MathF.Abs(value.LengthSquared() - 1) > .001f) Fail("GLTF_ANIMATION_ROTATION", "output"); value = Vector4.Normalize(value); }
                    values[i] = value;
                }
                float[] t = Vector(nodes[node], "translation", 3, [0,0,0]), r = Vector(nodes[node], "rotation", 4, [0,0,0,1]), scale = Vector(nodes[node], "scale", 3, [1,1,1]);
                tracks.Add(new("node/" + node, property, kind, input.Values.Select(t => (float)t).ToArray(), values, new(t[0],t[1],t[2]), new(r[0],r[1],r[2],r[3]), new(scale[0],scale[1],scale[2])));
                CookedBudget(input.Count * 4L + output.Count * 16L);
            }
            if (tracks.Max(t => t.Times[^1]) <= 0) Fail("GLTF_ANIMATION_DURATION", "animations");
            result[a] = new(Text(entry, "name", "Animation " + a), tracks.ToArray());
        }
        return result;
    }
}
