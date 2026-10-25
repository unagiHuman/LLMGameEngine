using System.Numerics;

namespace Engine.Rendering;

/// <summary>A local light evaluated through a SceneGraph world transform. Disabling retains its binding slot.</summary>
public sealed record RenderSceneLight(RenderLight Light, Matrix4x4 World, bool Enabled = true)
{
    public RenderLight Resolve()
    {
        ArgumentNullException.ThrowIfNull(Light);
        if (!RenderMath.Finite(World) || World.M14 != 0 || World.M24 != 0 || World.M34 != 0 || World.M44 != 1
            || !Matrix4x4.Invert(World, out var inverse) || !RenderMath.Finite(inverse))
            throw new RenderContractException("SCENE_LIGHT_TRANSFORM");
        if (World == Matrix4x4.Identity) return Enabled ? Light : Light.WithIntensity(0);
        // Direction vectors follow the node's linear transform and are normalized by RenderLight.
        return new(Light.Id, Light.Type, Vector3.Transform(Light.Position, World),
            Vector3.TransformNormal(Light.Direction, World), Light.LinearColor, Enabled ? Light.Intensity : 0,
            Light.Range, Light.InnerRadians, Light.OuterRadians, Light.CastShadow);
    }

    public static RenderLighting Resolve(IEnumerable<RenderSceneLight> lights)
    {
        ArgumentNullException.ThrowIfNull(lights);
        var entries = lights.Take(RenderLighting.MaximumLights + 1).ToArray();
        if (entries.Length > RenderLighting.MaximumLights || entries.Any(l => l is null))
            throw new RenderContractException("RENDER_LIGHT_CAPACITY");
        return new(entries.Select(l => l.Resolve()));
    }
}
