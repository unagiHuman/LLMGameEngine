namespace Engine.Rendering;

/// <summary>Perspective map settings for a Forward point or spot light. Bias is normalized by the shadow depth range.</summary>
public sealed record ForwardLightShadow(int MapSize = 512, float Bias = 0, float NormalBias = 0,
    float Radius = 1, float Near = .5f, float Far = 500)
{
    internal void Validate(RenderLight light)
    {
        if (light.Type == RenderLightType.Directional)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_LIGHT_TYPE", $"Light '{light.Id}' must be a point or spot light.");
        if (MapSize is < 16 or > 4096 || (MapSize & (MapSize - 1)) != 0)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_MAP_SIZE", $"Light '{light.Id}' requires a power-of-two map size from 16 to 4096.");
        if (!float.IsFinite(Bias) || !float.IsFinite(NormalBias) || !float.IsFinite(Radius) || Radius is < 0 or > 8 ||
            !float.IsFinite(Near) || !float.IsFinite(Far) || Near <= 0 || Far <= Near ||
            !float.IsFinite(Far * Near) || !float.IsFinite(Far / (Far - Near)) ||
            light.Type == RenderLightType.Spot && light.OuterRadians >= MathF.PI / 2)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_PROJECTION", $"Invalid shadow clip planes, bias, radius, or spot cone for '{light.Id}'. A spot cone must be less than 90 degrees from its axis.");
    }
}
