using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.Lightning;

public readonly record struct LightningState(int EventIndex, float Age, float LeaderFraction,
    float ChannelGain, float HaloGain, float ImpactGain, float SparkGain, float Illumination);

/// <summary>Two finite authored strikes. Paths stay fixed during a discharge; CPU lines are uploaded as ordinary meshes.</summary>
public static class LightningGeometry
{
    public const float StrikeOffset = .22f;
    public const float EventDuration = 1.5f;
    public const int BranchCount = 6;
    public const int SparkCount = 20;
    public static float Start(int eventIndex) => eventIndex switch { 0 => .7f, 1 => 3.25f, _ => throw new RenderContractException("LIGHTNING_EVENT") };
    public static LightningState Evaluate(float time)
    {
        if (!float.IsFinite(time) || time is < 0 or > 86400) throw new RenderContractException("LIGHTNING_TIME");
        int index = time >= Start(1) ? 1 : 0;
        float age = time - Start(index);
        if (age < 0 || age >= EventDuration) return new(index, age, 0, 0, 0, 0, 0, 0);
        float leader = Math.Clamp(age / StrikeOffset, 0, 1);
        float after = age - StrikeOffset;
        float Pulse(float start, float duration, float gain) => after >= start && after < start + duration
            ? gain * (1 - .8f * (after - start) / duration) : 0;
        float flash = Pulse(0, .14f, 1) + Pulse(.25f, .075f, .65f) + Pulse(.49f, .105f, .8f);
        float tail = after >= 0 && after < .85f ? .045f * MathF.Exp(-after * 4) * (1 - after / .85f) : 0;
        float impact = after >= 0 && after < .72f ? MathF.Exp(-after * 6) * (1 - after / .72f) : 0;
        float sparks = after >= 0 && after < 1.05f ? MathF.Pow(1 - after / 1.05f, 1.3f) : 0;
        return new(index, age, leader, after < 0 ? .055f : flash + tail,
            after < 0 ? .025f : flash * .8f + tail * 3, impact, sparks, flash);
    }

    public static Vector3[][] Paths(int eventIndex)
    {
        _ = Start(eventIndex);
        uint random = (uint)(41621 + eventIndex * 9173);
        float Noise() { random ^= random << 13; random ^= random >> 17; random ^= random << 5; return (random & 0xffffff) / 8388607.5f - 1; }
        var main = new Vector3[35];
        for (int i = 0; i < main.Length; i++) {
            float u = i / 34f, taper = MathF.Sin(MathF.PI * u);
            main[i] = new(.35f * (1 - u) + (.26f * MathF.Sin(u * 8) + .14f * Noise()) * taper,
                3.85f - 3.68f * u, .19f * Noise() * taper);
        }
        var paths = new Vector3[BranchCount + 1][]; paths[0] = main;
        int[] roots = [5, 9, 14, 19, 24, 28];
        for (int branch = 0; branch < BranchCount; branch++) {
            var points = new Vector3[9]; points[0] = main[roots[branch]];
            float sign = branch % 2 == 0 ? -1 : 1;
            var delta = new Vector3(sign * (.55f + .35f * (1 - branch / 6f)), -.55f - .15f * (branch % 3), (branch % 3 - 1) * .32f);
            for (int i = 1; i < points.Length; i++) {
                float u = i / 8f;
                points[i] = points[0] + delta * u + new Vector3(.08f * Noise(), .06f * Noise(), .06f * Noise()) * MathF.Sin(MathF.PI * u);
            }
            paths[branch + 1] = points;
        }
        return paths;
    }

    public static ForwardMesh Channel(string id, LightningState state, ForwardCamera camera, bool halo)
    {
        var paths = Paths(state.EventIndex); var meshes = new List<ForwardMesh>();
        for (int i = 0; i < paths.Length; i++) {
            Vector3[] points = paths[i];
            if (state.LeaderFraction < 1) {
                if (i != 0) continue;
                float node = state.LeaderFraction * (points.Length - 1); int last = (int)node;
                var partial = points.Take(last + 1).ToList();
                if (last < points.Length - 1) partial.Add(Vector3.Lerp(points[last], points[last + 1], node - last));
                if (partial.Count < 2) partial.Add(partial[0]);
                points = partial.ToArray();
            }
            var line = new RenderLineDefinition(points, new() {
                Width = (halo ? .085f : .018f) * (i == 0 ? 1 : .52f), Corner = RenderLineCorner.Miter,
                MiterLimit = 2, Cap = RenderLineCap.Round, CapSegments = 6,
                WidthCurve = [new(0, 1), new(.7f, i == 0 ? .9f : .65f), new(1, i == 0 ? .65f : 0)] });
            meshes.Add(line.CreateMesh(id, camera));
        }
        return Merge(id, meshes);
    }

    public static ForwardMesh Impact(string id, LightningState state, ForwardCamera camera)
    {
        float after = Math.Clamp(state.Age - StrikeOffset, 0, 1.05f);
        var meshes = new List<ForwardMesh>();
        float radius = .12f + .92f * after;
        var ring = Enumerable.Range(0, 48).Select(i => {
            float a = i * MathF.Tau / 48; return new Vector3(MathF.Cos(a) * radius, .185f, MathF.Sin(a) * radius); });
        meshes.Add(new RenderLineDefinition(ring, new() { Loop = true, Width = .04f * (1 - after / 1.05f),
            Alignment = RenderLineAlignment.FixedNormal, Normal = Vector3.UnitY }).CreateMesh(id));
        for (int i = 0; i < 9; i++) {
            float a = i * 2.3999632f + state.EventIndex;
            Vector3 radial = new(MathF.Cos(a), 0, MathF.Sin(a));
            Vector3[] points = [new(0, .185f, 0), radial * .17f + new Vector3(0, .19f, 0),
                radial * .37f + new Vector3(.055f * MathF.Sin(i * 3), .2f, .055f * MathF.Cos(i * 3)), radial * .59f + new Vector3(0, .185f, 0)];
            meshes.Add(new RenderLineDefinition(points, new() { Width = .027f, Alignment = RenderLineAlignment.FixedNormal,
                Normal = Vector3.UnitY, WidthCurve = [new(0, 1), new(1, 0)], MiterLimit = 2 }).CreateMesh(id));
        }
        return Merge(id, meshes);
    }

    public static ForwardMesh Sparks(string id, LightningState state, ForwardCamera camera)
    {
        float after = Math.Clamp(state.Age - StrikeOffset, 0, 1.05f);
        var meshes = new List<ForwardMesh>();
        for (int i = 0; i < SparkCount; i++) {
            float a = i * 2.3999632f + state.EventIndex * .71f;
            Vector3 velocity = new(MathF.Cos(a) * (.65f + i % 4 * .17f), 1.2f + i % 5 * .27f, MathF.Sin(a) * (.65f + i % 4 * .17f));
            Vector3 At(float t) => new Vector3(0, .19f, 0) + velocity * t + new Vector3(0, -2.4f * t * t, 0);
            var head = At(after); var tail = At(Math.Max(0, after - .045f));
            if (head.Y < .185f) head = tail = new Vector3(0, .17f, 0);
            meshes.Add(new RenderLineDefinition([tail, head], new() { Width = .014f,
                WidthCurve = [new(0, 0), new(1, 1)], Cap = RenderLineCap.Round, CapSegments = 6 }).CreateMesh(id, camera));
        }
        return Merge(id, meshes);
    }

    private static ForwardMesh Merge(string id, IEnumerable<ForwardMesh> meshes)
    {
        var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
        foreach (var mesh in meshes) { uint offset = (uint)vertices.Count; vertices.AddRange(mesh.Vertices); indices.AddRange(mesh.Indices.Select(i => i + offset)); }
        var v = vertices.ToArray(); var ix = indices.ToArray();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes(v.AsSpan())); hash.AppendData(MemoryMarshal.AsBytes(ix.AsSpan()));
        return new(id, v, ix, Convert.ToHexStringLower(hash.GetHashAndReset()), "LightningGeometry.CpuLines");
    }
}
