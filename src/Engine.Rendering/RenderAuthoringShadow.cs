using System.Numerics;

namespace Engine.Rendering;

/// <summary>One owned directional producer, with one to four maps and an immutable scene identity.</summary>
public sealed class RenderAuthoringShadow
{
    internal RenderAuthoringBuilder Owner { get; }
    public string Id => Definition.Id;
    public string ResourceId => "directional-shadow-" + Id;
    public RenderDirectionalShadow Definition { get; }
    internal RenderAuthoringShadow(RenderAuthoringBuilder owner, RenderDirectionalShadow definition) { Owner = owner; Definition = definition; }
}
public sealed record RenderAuthoringShadowInspection(string Id, string ResourceId, RenderDirectionalShadow Definition);
public sealed record RenderAuthoringShadowBindingInspection(string PassId, string Name, string ResourceId);

public sealed partial class RenderAuthoringPlan
{
    private readonly RenderAuthoringShadowInspection[] shadows;
    private readonly RenderAuthoringShadowBindingInspection[] shadowBindings;
    public RenderAuthoringShadowInspection[] InspectShadows() => shadows.ToArray();
    public RenderAuthoringShadowBindingInspection[] InspectShadowBindings() => shadowBindings.ToArray();
}
public sealed partial class RenderAuthoringBuilder
{
    public const int MaximumShadows = RenderDirectionalShadow.MaximumMaps;
    private readonly Dictionary<string, RenderAuthoringShadow> shadows = new(StringComparer.Ordinal);
    private readonly List<RenderAuthoringShadowBindingInspection> shadowBindings = [];
    public RenderAuthoringShadow Shadow(RenderDirectionalShadow definition)
    {
        ArgumentNullException.ThrowIfNull(definition); Identifier(definition.Id); RenderDirectionalShadow.RejectForwardDrawOptions(definition, "a render authoring plan");
        if (shadows.ContainsKey(definition.Id)) throw new RenderContractException("AUTHORING_SHADOW_DUPLICATE");
        if (shadows.Count >= MaximumShadows) throw new RenderContractException("AUTHORING_SHADOW_CAPACITY");
        var shadow = new RenderAuthoringShadow(this, definition); shadows.Add(shadow.Id, shadow); return shadow;
    }
    private void ValidateOwnedShadowBinding(RenderGBufferLightingBinding binding)
    {
        foreach (var shadow in binding.Shadows.Values)
            if (!shadows.TryGetValue(shadow.Id, out var owned) || owned.Definition.ContentSha256 != shadow.ContentSha256 || owned.Definition.SceneId != shadow.SceneId)
                throw new RenderContractException("AUTHORING_SHADOW_PRODUCER_REQUIRED");
    }
    private void CaptureShadows(string id, RenderGBufferLightingBinding binding)
    {
        foreach (var pair in binding.Shadows.OrderBy(p => p.Key, StringComparer.Ordinal))
            shadowBindings.Add(new(id, pair.Key, shadows[pair.Value.Id].ResourceId));
    }
}
public sealed partial class RenderAuthoringSample
{
    public static RenderAuthoringSample Shadow(RenderAuthoringShadow shadow)
    {
        ArgumentNullException.ThrowIfNull(shadow);
        return new(shadow.Owner, RenderShadowSampling.KindFor(shadow.Definition), shadow.ResourceId, ShaderSemantic.None, TextureFilter.Nearest, TextureAddress.Clamp);
    }
}

/// <summary>Conservative pre-raster proof for affine caster transforms. It includes generated vertex bounds.</summary>
public static class RenderAuthoringShadowGeometry
{
    public const float MaximumEnvelope = float.MaxValue / 64;
    public static void Validate(ForwardScene scene, RenderAuthoringPlan plan)
    {
        foreach (var instance in scene.Instances.Where(i => i.CastShadow))
        {
            var world = instance.World;
            if (world.M14 != 0 || world.M24 != 0 || world.M34 != 0 || world.M44 != 1) throw new RenderContractException("AUTHORING_SHADOW_WORLD_AFFINE");
            var mesh = scene.Meshes[instance.MeshIndex]; var geometry = plan.InspectGeometryInputs().SingleOrDefault(g => g.MeshId == mesh.Id);
            Vector3 bounds = geometry is not null ? Vector3.Max(Vector3.Abs(geometry.Bounds.Minimum), Vector3.Abs(geometry.Bounds.Maximum))
                : mesh.Vertices.Aggregate(Vector3.Zero, (b, v) => Vector3.Max(b, Vector3.Abs(v.Position)));
            double[] local = [bounds.X, bounds.Y, bounds.Z, 1];
            var afterWorld = Envelope(local, world);
            foreach (var shadow in plan.InspectShadows()) foreach (var map in shadow.Definition.Cascades) _ = Envelope(afterWorld, map.ViewProjection);
        }
    }
    private static double[] Envelope(double[] input, Matrix4x4 matrix)
    {
        double[] m = [matrix.M11, matrix.M12, matrix.M13, matrix.M14, matrix.M21, matrix.M22, matrix.M23, matrix.M24,
            matrix.M31, matrix.M32, matrix.M33, matrix.M34, matrix.M41, matrix.M42, matrix.M43, matrix.M44];
        var output = new double[4];
        for (int column = 0; column < 4; column++)
        {
            for (int row = 0; row < 4; row++) output[column] += input[row] * Math.Abs(m[row * 4 + column]);
            if (!double.IsFinite(output[column]) || output[column] > MaximumEnvelope) throw new RenderContractException("AUTHORING_SHADOW_CLIP_ENVELOPE");
        }
        return output;
    }
}
