using System.Security.Cryptography;
using System.Numerics;

namespace Engine.Rendering;

/// <summary>Owned near-to-far mesh IDs and world-distance boundaries for one stable Scene instance.</summary>
public sealed class RenderSceneLodGroup
{
    private readonly string[] meshes;
    private readonly float[] boundaries;
    public string InstanceId { get; }
    public Vector3 LocalCenter { get; }
    public float Hysteresis { get; }
    internal string Definition { get; }
    public string[] MeshIds => meshes.ToArray();
    public float[] Distances => boundaries.ToArray();
    public RenderSceneLodGroup(string instanceId, IEnumerable<string> meshIds, IEnumerable<float> distances, Vector3 localCenter = default)
        : this(instanceId, meshIds, distances, 0, localCenter) { }
    /// <summary>World-distance half width: outward at boundary + width, inward strictly below boundary - width.</summary>
    public RenderSceneLodGroup(string instanceId, IEnumerable<string> meshIds, IEnumerable<float> distances, float hysteresis, Vector3 localCenter = default)
    {
        ArgumentNullException.ThrowIfNull(meshIds); ArgumentNullException.ThrowIfNull(distances);
        meshes = meshIds.Take(9).ToArray(); boundaries = distances.Take(8).ToArray();
        if (string.IsNullOrWhiteSpace(instanceId) || instanceId.Length > 4096 || meshes.Length is < 1 or > 8
            || meshes.Any(string.IsNullOrWhiteSpace) || meshes.Any(m => m.Length > 4096)
            || meshes.Distinct(StringComparer.Ordinal).Count() != meshes.Length || boundaries.Length != meshes.Length - 1
            || boundaries.Any(d => !float.IsFinite(d) || d <= 0) || boundaries.Where((d, i) => i > 0 && d <= boundaries[i - 1]).Any()
            || !RenderMath.Finite(localCenter) || !float.IsFinite(hysteresis) || hysteresis < 0
            || (boundaries.Length == 0 ? hysteresis != 0 : hysteresis >= boundaries[0])) throw new RenderContractException("SCENE_LOD_DECLARATION");
        InstanceId = instanceId; LocalCenter = localCenter; Hysteresis = hysteresis;
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        {
            writer.Write(instanceId); writer.Write(meshes.Length);
            foreach (string mesh in meshes) writer.Write(mesh);
            foreach (float distance in boundaries) writer.Write(distance);
            writer.Write(localCenter.X); writer.Write(localCenter.Y); writer.Write(localCenter.Z); writer.Write(hysteresis);
        }
        Definition = Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
    }
    /// <summary>Exact boundary belongs to the farther level. Double intermediates avoid float distance overflow.</summary>
    public int SelectLevel(Vector3 eye, Matrix4x4 world)
    {
        double square = DistanceSquared(eye, world); int level = 0;
        while (level < boundaries.Length && square >= (double)boundaries[level] * boundaries[level]) level++;
        return level;
    }
    public int SelectLevel(Vector3 eye, Matrix4x4 world, int previousLevel)
    {
        if ((uint)previousLevel >= meshes.Length) throw new RenderContractException("SCENE_LOD_LEVEL");
        double square = DistanceSquared(eye, world); int level = previousLevel;
        while (level < boundaries.Length && square >= Square((double)boundaries[level] + Hysteresis)) level++;
        while (level > 0 && square < Square((double)boundaries[level - 1] - Hysteresis)) level--;
        return level;
    }
    private static double Square(double value) => value * value;
    private double DistanceSquared(Vector3 eye, Matrix4x4 world)
    {
        if (!RenderMath.Finite(eye) || !RenderMath.Finite(world) || world.M14 != 0 || world.M24 != 0 || world.M34 != 0 || world.M44 != 1
            || !Matrix4x4.Invert(world, out var inverse) || !RenderMath.Finite(inverse))
            throw new RenderContractException("SCENE_LOD_VIEW");
        var center = Vector3.Transform(LocalCenter, world);
        if (!RenderMath.Finite(center)) throw new RenderContractException("SCENE_LOD_VIEW");
        double x = (double)eye.X - center.X, y = (double)eye.Y - center.Y, z = (double)eye.Z - center.Z;
        return x * x + y * y + z * z;
    }
    internal string Mesh(int level) => meshes[level];
}

/// <summary>CPU selection shared by Windows and WASM. All meshes remain owned; only instance indices change.</summary>
public static class RenderSceneLod
{
    public static ForwardScene Apply(ForwardScene scene, IEnumerable<RenderSceneLodGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(scene); ArgumentNullException.ThrowIfNull(groups); scene.Validate();
        var owned = groups.Take(4097).ToArray();
        if (owned.Length > 4096 || owned.Any(g => g is null)
            || owned.Select(g => g.InstanceId).Distinct(StringComparer.Ordinal).Count() != owned.Length)
            throw new RenderContractException("SCENE_LOD_GROUPS");
        var instances = scene.Instances.ToArray();
        var meshes = scene.Meshes.Select((m, i) => (m.Id, i)).ToDictionary(p => p.Id, p => p.i, StringComparer.Ordinal);
        foreach (var group in owned)
        {
            int index = Array.FindIndex(instances, i => i.SourceEntityId == group.InstanceId);
            if (index < 0 || instances.Count(i => i.SourceEntityId == group.InstanceId) != 1 || group.MeshIds.Any(id => !meshes.ContainsKey(id)))
                throw new RenderContractException("SCENE_LOD_REFERENCE");
            var instance = instances[index];
            instances[index] = instance with { MeshIndex = meshes[group.Mesh(group.SelectLevel(scene.Camera.Eye, instance.World))] };
        }
        var candidate = scene with { Instances = instances }; candidate.Validate(); return candidate;
    }
}
