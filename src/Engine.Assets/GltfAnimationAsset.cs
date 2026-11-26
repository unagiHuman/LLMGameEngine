using System.Collections.ObjectModel;
using System.Numerics;
using Engine.Gameplay;

namespace Engine.Assets;

public sealed class GltfSkinAsset
{
    public string Name { get; }
    public string? SkeletonRoot { get; }
    public ReadOnlyCollection<string> Joints { get; }
    public ReadOnlyCollection<Matrix4x4> InverseBindMatrices { get; }
    internal GltfSkinAsset(string name, string? root, string[] joints, Matrix4x4[] inverseBind)
    { Name = name; SkeletonRoot = root; Joints = Array.AsReadOnly(joints.ToArray()); InverseBindMatrices = Array.AsReadOnly(inverseBind.ToArray()); }
}

public enum GltfAnimationPath { Translation, Rotation, Scale, Weights }
public enum GltfAnimationInterpolation { Step, Linear, CubicSpline }
public sealed class GltfAnimationTrack
{
    public string NodeId { get; }
    public GltfAnimationPath Path { get; }
    public GltfAnimationInterpolation Interpolation { get; }
    public ReadOnlyCollection<float> Times { get; }
    public ReadOnlyCollection<Vector4> Values { get; }
    /// <summary>Flattened scalar output for weight channels, including cubic spline tangents.</summary>
    public IReadOnlyList<float> WeightValues { get; } = Array.Empty<float>();
    public int WeightCount { get; }
    internal Vector3 Translation { get; }
    internal Quaternion Rotation { get; }
    internal Vector3 Scale { get; }
    internal GltfAnimationTrack(string node, GltfAnimationPath path, GltfAnimationInterpolation interpolation, float[] times,
        Vector4[] values, Vector3 translation, Quaternion rotation, Vector3 scale)
    { NodeId = node; Path = path; Interpolation = interpolation; Times = Array.AsReadOnly(times.ToArray()); Values = Array.AsReadOnly(values.ToArray()); Translation = translation; Rotation = rotation; Scale = scale; }
    internal GltfAnimationTrack(string node, GltfAnimationInterpolation interpolation, float[] times, float[] weights, int count)
        : this(node, GltfAnimationPath.Weights, interpolation, times, [], default, default, default)
    {
        WeightValues = Array.AsReadOnly(weights);
        WeightCount = count;
    }

    public float[] SampleWeights(double seconds)
    {
        if (Path != GltfAnimationPath.Weights || !double.IsFinite(seconds))
            throw new AssetImportException("GLTF_MORPH_ANIMATION_SAMPLE", NodeId);
        int lo = 0, hi = Times.Count - 1;
        if (seconds <= Times[lo]) hi = lo;
        else if (seconds >= Times[hi]) lo = hi;
        else
        {
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (Times[mid] <= seconds) lo = mid;
                else hi = mid;
            }
        }
        int stride = Interpolation == GltfAnimationInterpolation.CubicSpline ? 3 : 1;
        int offset = stride == 3 ? WeightCount : 0;
        var result = new float[WeightCount];
        float dt = Times[hi] - Times[lo];
        float t = dt == 0 ? 0 : (float)((seconds - Times[lo]) / dt);
        for (int i = 0; i < result.Length; i++)
        {
            int a = lo * stride * WeightCount + offset + i;
            int b = hi * stride * WeightCount + offset + i;
            float first = WeightValues[a], second = WeightValues[b];
            float value = first;
            if (t != 0 && Interpolation != GltfAnimationInterpolation.Step)
                value = stride == 3
                    ? Hermite(first, WeightValues[a + WeightCount] * dt, second, WeightValues[b - WeightCount] * dt, t)
                    : float.Lerp(first, second, t);
            if (!float.IsFinite(value)) throw new AssetImportException("GLTF_ANIMATION_NONFINITE", NodeId);
            result[i] = value;
        }
        return result;
    }

    private static float Hermite(float first, float departure, float second, float arrival, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * first + (t3 - 2 * t2 + t) * departure +
            (-2 * t3 + 3 * t2) * second + (t3 - t2) * arrival;
    }

    public Vector4 Sample(double seconds)
    {
        if (Path == GltfAnimationPath.Weights) throw new AssetImportException("GLTF_MORPH_ANIMATION_SAMPLE", NodeId, "Use SampleWeights.");
        if (!double.IsFinite(seconds)) throw new AssetImportException("GLTF_ANIMATION_SAMPLE", "time");
        int last = Times.Count - 1, multiplier = Interpolation == GltfAnimationInterpolation.CubicSpline ? 3 : 1;
        Vector4 Value(int key) => Values[key * multiplier + (multiplier == 3 ? 1 : 0)];
        if (seconds <= Times[0]) return Value(0); if (seconds >= Times[last]) return Value(last);
        int lo = 0, hi = last; while (hi - lo > 1) { int mid = (lo + hi) / 2; if (Times[mid] <= seconds) lo = mid; else hi = mid; }
        if (seconds == Times[lo] || Interpolation == GltfAnimationInterpolation.Step) return Value(lo);
        float dt = Times[hi] - Times[lo], t = (float)((seconds - Times[lo]) / dt); Vector4 a = Value(lo), b = Value(hi), value;
        if (Interpolation == GltfAnimationInterpolation.CubicSpline)
        {
            float t2 = t * t, t3 = t2 * t;
            value = (2 * t3 - 3 * t2 + 1) * a + (t3 - 2 * t2 + t) * dt * Values[lo * 3 + 2]
                + (-2 * t3 + 3 * t2) * b + (t3 - t2) * dt * Values[hi * 3];
        }
        else if (Path == GltfAnimationPath.Rotation)
        { var q = Quaternion.Slerp(new(a.X, a.Y, a.Z, a.W), new(b.X, b.Y, b.Z, b.W), t); value = new(q.X, q.Y, q.Z, q.W); }
        else value = Vector4.Lerp(a, b, t);
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z) || !float.IsFinite(value.W)) throw new AssetImportException("GLTF_ANIMATION_NONFINITE", NodeId);
        if (Path == GltfAnimationPath.Rotation)
        { float length = value.Length(); if (!float.IsFinite(length) || length < 1e-8f) throw new AssetImportException("GLTF_ANIMATION_ROTATION", NodeId); value /= length; }
        return value;
    }
}

public sealed class GltfAnimationClip
{
    public string Name { get; }
    public double Duration { get; }
    public ReadOnlyCollection<GltfAnimationTrack> Tracks { get; }
    internal GltfAnimationClip(string name, GltfAnimationTrack[] tracks)
    { Name = name; Tracks = Array.AsReadOnly(tracks.ToArray()); Duration = tracks.Max(t => (double)t.Times[^1]); }
    internal SceneGraph Sample(SceneGraph rest, double seconds)
    {
        var transforms = new Dictionary<string, (Vector3 Translation, Quaternion Rotation, Vector3 Scale)>(StringComparer.Ordinal);
        var weights = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var track in Tracks)
        {
            if (!rest.Contains(track.NodeId)) continue;
            if (track.Path == GltfAnimationPath.Weights)
            {
                weights.Add(track.NodeId, track.SampleWeights(seconds));
                continue;
            }
            if (!transforms.TryGetValue(track.NodeId, out var trs)) trs = (track.Translation, track.Rotation, track.Scale);
            var v = track.Sample(seconds);
            switch (track.Path) { case GltfAnimationPath.Translation: trs.Translation = new(v.X, v.Y, v.Z); break; case GltfAnimationPath.Rotation: trs.Rotation = new(v.X, v.Y, v.Z, v.W); break; case GltfAnimationPath.Scale: trs.Scale = new(v.X, v.Y, v.Z); break; }
            transforms[track.NodeId] = trs;
        }
        var pose = new SceneGraph(); pose.AddNodes(rest.Nodes.Select(n => new SceneNodeDefinition(n.Id, n.ParentId,
            transforms.TryGetValue(n.Id, out var trs) ? SceneTransform.Trs(trs.Translation, trs.Rotation, trs.Scale) : n.LocalTransform, n.Name, GltfMorphPose.Components(n, weights))));
        return pose;
    }
}
