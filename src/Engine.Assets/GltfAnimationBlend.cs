using System.Numerics;
using Engine.Gameplay;

namespace Engine.Assets;

public readonly record struct GltfAnimationAction(int ClipIndex, double Seconds, float Weight);

/// <summary>Optional joint mask and additive reference time for a weighted glTF action.</summary>
public sealed record GltfAnimationLayer(GltfAnimationAction Action, IReadOnlySet<string>? JointMask = null,
    double? AdditiveReferenceSeconds = null);

public sealed partial class GltfSceneAsset
{
    public const int MaximumWeightedActions = 8;

    /// <summary>Blend normal actions per track. Rest values supply any weight below one.</summary>
    public SceneGraph BlendWeightedAnimations(ReadOnlySpan<GltfAnimationAction> actions)
        => BlendAnimationLayersCore(actions, default);

    /// <summary>Blend normal actions, then apply weighted deltas from additive layers in declaration order.</summary>
    public SceneGraph BlendAnimationLayers(ReadOnlySpan<GltfAnimationLayer> layers)
    {
        if (layers.Length > MaximumWeightedActions)
            throw new AssetImportException("GLTF_ANIMATION_ACTION_CAPACITY", "layers");
        var joints = new HashSet<string>(Skins.SelectMany(skin => skin.Joints), StringComparer.Ordinal);
        Span<GltfAnimationAction> actions = stackalloc GltfAnimationAction[layers.Length];
        for (int i = 0; i < layers.Length; i++)
        {
            var layer = layers[i] ?? throw new AssetImportException("GLTF_ANIMATION_LAYER", "layers");
            if (layer.JointMask is { } mask && mask.Any(node => !joints.Contains(node)))
                throw new AssetImportException("GLTF_ANIMATION_JOINT_MASK", "layers", "Mask entries must name joints in the asset.");
            if (layer.AdditiveReferenceSeconds is { } seconds && !double.IsFinite(seconds))
                throw new AssetImportException("GLTF_ANIMATION_ADDITIVE_REFERENCE", "layers");
            actions[i] = layer.Action;
        }
        return BlendAnimationLayersCore(actions, layers);
    }

    private SceneGraph BlendAnimationLayersCore(ReadOnlySpan<GltfAnimationAction> actions, ReadOnlySpan<GltfAnimationLayer> layers)
    {
        if (actions.Length > MaximumWeightedActions)
            throw new AssetImportException("GLTF_ANIMATION_ACTION_CAPACITY", "actions", $"At most {MaximumWeightedActions} actions can contribute to a pose.");
        var morphTracks = new Dictionary<string, (float[] Values, float Weight)>(StringComparer.Ordinal);
        var tracks = new Dictionary<(string Node, GltfAnimationPath Path), (GltfAnimationTrack Track, Vector4 Value, float Weight)>();
        for (int i = 0; i < actions.Length; i++)
        {
            var action = actions[i];
            if (action.ClipIndex < 0 || action.ClipIndex >= Animations.Count || !double.IsFinite(action.Seconds) ||
                !float.IsFinite(action.Weight) || action.Weight < 0 || action.Weight > 1)
                throw new AssetImportException("GLTF_ANIMATION_ACTION", "clip/time/weight");
            var layer = layers.IsEmpty ? null : layers[i];
            if (action.Weight == 0 || layer?.AdditiveReferenceSeconds is not null) continue;
            foreach (var track in Animations[action.ClipIndex].Tracks)
            {
                if (layer?.JointMask is { } mask && !mask.Contains(track.NodeId)) continue;
                if (track.Path == GltfAnimationPath.Weights)
                {
                    var weights = track.SampleWeights(action.Seconds);
                    float total = action.Weight;
                    if (morphTracks.TryGetValue(track.NodeId, out var previous))
                    {
                        total += previous.Weight;
                        GltfMorphPose.Lerp(previous.Values, weights, action.Weight / total, weights);
                    }
                    morphTracks[track.NodeId] = (weights, total);
                    continue;
                }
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
        var blendedMorphs = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var (node, (values, weight)) in morphTracks)
        {
            var defaults = DefaultMorphWeights(node);
            if (defaults is null) continue;
            if (weight < 1) GltfMorphPose.Lerp(defaults, values, weight, values);
            blendedMorphs.Add(node, values);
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
            blended[node] = SetComponent(trs, path, result);
        }
        foreach (var layer in layers)
        {
            var action = layer.Action;
            if (action.Weight == 0 || layer.AdditiveReferenceSeconds is not { } reference) continue;
            foreach (var track in Animations[action.ClipIndex].Tracks)
            {
                if (layer.JointMask is { } mask && !mask.Contains(track.NodeId)) continue;
                if (track.Path == GltfAnimationPath.Weights)
                {
                    var defaults = DefaultMorphWeights(track.NodeId);
                    if (defaults is null) continue;
                    if (!blendedMorphs.TryGetValue(track.NodeId, out var weights))
                        blendedMorphs.Add(track.NodeId, weights = defaults.ToArray());
                    var sampleWeights = track.SampleWeights(action.Seconds);
                    var referenceWeights = track.SampleWeights(reference);
                    for (int i = 0; i < weights.Length; i++)
                        weights[i] += (sampleWeights[i] - referenceWeights[i]) * action.Weight;
                    continue;
                }
                if (!blended.TryGetValue(track.NodeId, out var trs)) trs = new(track.Translation, track.Rotation, track.Scale);
                var sample = track.Sample(action.Seconds);
                var baseline = track.Sample(reference);
                if (track.Path == GltfAnimationPath.Rotation)
                {
                    var delta = Quaternion.Conjugate(new(baseline.X, baseline.Y, baseline.Z, baseline.W)) * new Quaternion(sample.X, sample.Y, sample.Z, sample.W);
                    trs = trs with { Rotation = Quaternion.Normalize(trs.Rotation * Quaternion.Slerp(Quaternion.Identity, delta, action.Weight)) };
                }
                else
                {
                    var delta = new Vector3(sample.X - baseline.X, sample.Y - baseline.Y, sample.Z - baseline.Z) * action.Weight;
                    trs = track.Path == GltfAnimationPath.Translation
                        ? trs with { Translation = trs.Translation + delta }
                        : trs with { Scale = trs.Scale + delta };
                }
                blended[track.NodeId] = trs;
            }
        }
        var hierarchy = CreateHierarchy();
        if (blended.Count == 0 && blendedMorphs.Count == 0) return hierarchy;
        var pose = new SceneGraph();
        pose.AddNodes(hierarchy.Nodes.Select(node => new SceneNodeDefinition(node.Id, node.ParentId,
            blended.TryGetValue(node.Id, out var value) ? SceneTransform.Trs(value.Translation, value.Rotation, value.Scale) : node.LocalTransform,
            node.Name, GltfMorphPose.Components(node, blendedMorphs))));
        return pose;

        static LocalTrs SetComponent(LocalTrs trs, GltfAnimationPath path, Vector4 value) => path switch
        {
            GltfAnimationPath.Translation => trs with { Translation = new(value.X, value.Y, value.Z) },
            GltfAnimationPath.Rotation => trs with { Rotation = new(value.X, value.Y, value.Z, value.W) },
            _ => trs with { Scale = new(value.X, value.Y, value.Z) }
        };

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
        foreach (var track in first.Tracks.Concat(second.Tracks))
            if (track.Path != GltfAnimationPath.Weights) defaults.TryAdd(track.NodeId, new(track.Translation, track.Rotation, track.Scale));
        Dictionary<string, LocalTrs> Sample(GltfAnimationClip clip, double time)
        {
            var result = new Dictionary<string, LocalTrs>(defaults, StringComparer.Ordinal);
            foreach (var track in clip.Tracks)
            {
                if (track.Path == GltfAnimationPath.Weights) continue;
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
        var firstWeights = first.Tracks.Where(track => track.Path == GltfAnimationPath.Weights)
            .ToDictionary(track => track.NodeId, track => track.SampleWeights(firstSeconds), StringComparer.Ordinal);
        var secondWeights = second.Tracks.Where(track => track.Path == GltfAnimationPath.Weights)
            .ToDictionary(track => track.NodeId, track => track.SampleWeights(secondSeconds), StringComparer.Ordinal);
        var morphs = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (string node in firstWeights.Keys.Union(secondWeights.Keys))
        {
            var defaultsForNode = DefaultMorphWeights(node);
            if (defaultsForNode is null) continue;
            IReadOnlyList<float> x = firstWeights.GetValueOrDefault(node) ?? defaultsForNode;
            IReadOnlyList<float> y = secondWeights.GetValueOrDefault(node) ?? defaultsForNode;
            var weights = new float[x.Count];
            GltfMorphPose.Lerp(x, y, weight, weights);
            morphs.Add(node, weights);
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
            return new SceneNodeDefinition(node.Id, node.ParentId, matrix, node.Name, GltfMorphPose.Components(node, morphs));
        }));
        return pose;
    }
    private readonly record struct LocalTrs(Vector3 Translation, Quaternion Rotation, Vector3 Scale);
}
