using System.Numerics;
using Engine.Gameplay;

namespace Engine.Assets;

public sealed partial class GltfSceneAsset
{
    /// <summary>Blend authored local TRS, using rest components for channels absent from either clip.</summary>
    public SceneGraph BlendAnimations(int firstClip, double firstSeconds, int secondClip, double secondSeconds, float weight)
    {
        if (firstClip < 0 || firstClip >= Animations.Count || secondClip < 0 || secondClip >= Animations.Count
            || !double.IsFinite(firstSeconds) || !double.IsFinite(secondSeconds) || !float.IsFinite(weight) || weight < 0 || weight > 1)
            throw new AssetImportException("GLTF_ANIMATION_BLEND", "clip/time/weight");
        if (weight == 0) return SampleAnimation(firstClip, firstSeconds);
        if (weight == 1) return SampleAnimation(secondClip, secondSeconds);
        var first = Animations[firstClip]; var second = Animations[secondClip]; var rest = CreateHierarchy();
        var defaults = new Dictionary<string, LocalTrs>(StringComparer.Ordinal);
        foreach (var track in first.Tracks.Concat(second.Tracks)) defaults.TryAdd(track.NodeId, new(track.Translation, track.Rotation, track.Scale));
        Dictionary<string, LocalTrs> Sample(GltfAnimationClip clip, double time)
        {
            var result = new Dictionary<string, LocalTrs>(defaults, StringComparer.Ordinal);
            foreach (var track in clip.Tracks)
            {
                var value = track.Sample(time); var trs = result[track.NodeId];
                result[track.NodeId] = track.Path switch
                {
                    GltfAnimationPath.Translation => trs with { Translation = new(value.X, value.Y, value.Z) },
                    GltfAnimationPath.Rotation => trs with { Rotation = new(value.X, value.Y, value.Z, value.W) },
                    _ => trs with { Scale = new(value.X, value.Y, value.Z) }
                };
            }
            return result;
        }
        var a = Sample(first, firstSeconds); var b = Sample(second, secondSeconds); var pose = new SceneGraph();
        pose.AddNodes(rest.Nodes.Select(node =>
        {
            var matrix = node.LocalTransform;
            if (a.TryGetValue(node.Id, out var x))
            {
                var y = b[node.Id]; matrix = SceneTransform.Trs(Vector3.Lerp(x.Translation, y.Translation, weight),
                    Quaternion.Normalize(Quaternion.Slerp(x.Rotation, y.Rotation, weight)), Vector3.Lerp(x.Scale, y.Scale, weight));
            }
            return new SceneNodeDefinition(node.Id, node.ParentId, matrix, node.Name, node.Components.ToArray());
        }));
        return pose;
    }
    private readonly record struct LocalTrs(Vector3 Translation, Quaternion Rotation, Vector3 Scale);
}
