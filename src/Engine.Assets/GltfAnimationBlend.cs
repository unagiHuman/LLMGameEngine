using System.Numerics;
using Engine.Gameplay;

namespace Engine.Assets;

public readonly record struct GltfAnimationAction(int ClipIndex, double Seconds, float Weight);

public sealed partial class GltfSceneAsset
{
    public const int MaximumWeightedActions = 8;

    /// <summary>Blend normal actions per track. Rest values supply any weight below one.</summary>
    public SceneGraph BlendWeightedAnimations(ReadOnlySpan<GltfAnimationAction> actions)
    {
        if (actions.Length > MaximumWeightedActions)
            throw new AssetImportException("GLTF_ANIMATION_ACTION_CAPACITY", "actions", $"At most {MaximumWeightedActions} actions can contribute to a pose.");
        var tracks = new Dictionary<(string Node, GltfAnimationPath Path), (GltfAnimationTrack Track, Vector4 Value, float Weight)>();
        foreach (var action in actions)
        {
            if (action.ClipIndex < 0 || action.ClipIndex >= Animations.Count || !double.IsFinite(action.Seconds) ||
                !float.IsFinite(action.Weight) || action.Weight < 0 || action.Weight > 1)
                throw new AssetImportException("GLTF_ANIMATION_ACTION", "clip/time/weight");
            if (action.Weight == 0) continue;
            foreach (var track in Animations[action.ClipIndex].Tracks)
            {
                var key = (track.NodeId, track.Path);
                var value = track.Sample(action.Seconds);
                if (tracks.TryGetValue(key, out var prior))
                {
                    float total = prior.Weight + action.Weight;
                    value = Interpolate(track.Path, prior.Value, value, action.Weight / total);
                    tracks[key] = (track, value, total);
                }
                else tracks.Add(key, (track, value, action.Weight));
            }
        }
        var blended = new Dictionary<string, LocalTrs>(StringComparer.Ordinal);
        foreach (var ((node, path), (track, value, weight)) in tracks)
        {
            if (!blended.TryGetValue(node, out var trs)) trs = new(track.Translation, track.Rotation, track.Scale);
            var rest = path switch
            {
                GltfAnimationPath.Translation => new Vector4(track.Translation, 0),
                GltfAnimationPath.Rotation => new Vector4(track.Rotation.X, track.Rotation.Y, track.Rotation.Z, track.Rotation.W),
                _ => new Vector4(track.Scale, 0)
            };
            var result = weight < 1 ? Interpolate(path, value, rest, 1 - weight) : value;
            blended[node] = path switch
            {
                GltfAnimationPath.Translation => trs with { Translation = new(result.X, result.Y, result.Z) },
                GltfAnimationPath.Rotation => trs with { Rotation = new(result.X, result.Y, result.Z, result.W) },
                _ => trs with { Scale = new(result.X, result.Y, result.Z) }
            };
        }
        var hierarchy = CreateHierarchy();
        if (blended.Count == 0) return hierarchy;
        var pose = new SceneGraph();
        pose.AddNodes(hierarchy.Nodes.Select(node => new SceneNodeDefinition(node.Id, node.ParentId,
            blended.TryGetValue(node.Id, out var value) ? SceneTransform.Trs(value.Translation, value.Rotation, value.Scale) : node.LocalTransform,
            node.Name, node.Components.ToArray())));
        return pose;

        static Vector4 Interpolate(GltfAnimationPath path, Vector4 first, Vector4 second, float weight)
        {
            if (path != GltfAnimationPath.Rotation) return Vector4.Lerp(first, second, weight);
            var rotation = Quaternion.Normalize(Quaternion.Slerp(new(first.X, first.Y, first.Z, first.W),
                new(second.X, second.Y, second.Z, second.W), weight));
            return new(rotation.X, rotation.Y, rotation.Z, rotation.W);
        }
    }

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
