using System.Numerics;

namespace Engine.Rendering;

public enum ForwardLocalShadowFilter { Legacy, Pcf, PcfSoft, Variance }

/// <summary>Shadow array settings for a Forward light. Bias is normalized by the shadow depth range.</summary>
public sealed record ForwardLightShadow(int MapSize = 512, float Bias = 0, float NormalBias = 0,
    float Radius = 1, float Near = .5f, float Far = 500)
{
    /// <summary>PCF uses a five-sample disk with bilinear, receiver-plane comparisons. PcfSoft is its r187 alias.</summary>
    public ForwardLocalShadowFilter Filter { get; init; }
    /// <summary>Optional world-to-device shadow matrix for a directional light. Use an orthographic projection and Pcf or PcfSoft.</summary>
    public Matrix4x4? DirectionalProjection { get; init; }

    internal void Validate(RenderLight light)
    {
        if (Filter == ForwardLocalShadowFilter.Variance)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_VSM_UNSUPPORTED", "Variance shadow maps require a moments producer and filter passes unavailable in the Forward shadow array.");
        if (!Enum.IsDefined(Filter))
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_FILTER");
        if (light.Type == RenderLightType.Directional)
        {
            if (DirectionalProjection is not { } projection || Filter == ForwardLocalShadowFilter.Legacy)
                throw new RenderContractException("FORWARD_LOCAL_SHADOW_LIGHT_TYPE", $"Directional light '{light.Id}' requires DirectionalProjection and Pcf or PcfSoft.");
            ValidateDirectionalProjection(projection, light);
        }
        else if (DirectionalProjection is not null)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_LIGHT_TYPE", $"DirectionalProjection is only available for directional lights, not '{light.Id}'.");
        if (MapSize is < 16 or > 4096 || (MapSize & (MapSize - 1)) != 0)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_MAP_SIZE", $"Light '{light.Id}' requires a power-of-two map size from 16 to 4096.");
        if (!float.IsFinite(Bias) || !float.IsFinite(NormalBias) || !float.IsFinite(Radius) || Radius is < 0 or > 8 ||
            !float.IsFinite(Near) || !float.IsFinite(Far) || Near <= 0 || Far <= Near ||
            !float.IsFinite(Far * Near) || !float.IsFinite(Far / (Far - Near)) ||
            light.Type == RenderLightType.Spot && light.OuterRadians >= MathF.PI / 2)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_PROJECTION", $"Invalid shadow clip planes, bias, radius, or spot cone for '{light.Id}'. A spot cone must be less than 90 degrees from its axis.");
    }

    private static void ValidateDirectionalProjection(Matrix4x4 projection, RenderLight light)
    {
        var right = new Vector3(projection.M11, projection.M21, projection.M31);
        var down = new Vector3(projection.M12, projection.M22, projection.M32);
        var depth = new Vector3(projection.M13, projection.M23, projection.M33);
        if (!RenderMath.Finite(projection) || projection.M14 != 0 || projection.M24 != 0 || projection.M34 != 0
            || projection.M44 != 1 || !Matrix4x4.Invert(projection, out var inverse) || !RenderMath.Finite(inverse)
            || !ValidAxis(right) || !ValidAxis(down) || !ValidAxis(depth))
            throw new RenderContractException("FORWARD_DIRECTIONAL_SHADOW_PROJECTION", $"Light '{light.Id}' requires a finite orthographic shadow projection.");
        right = Vector3.Normalize(right);
        down = Vector3.Normalize(down);
        depth = Vector3.Normalize(depth);
        if (Vector3.Dot(depth, -light.DirectionToLight) < 1 - 1e-5f ||
            MathF.Abs(Vector3.Dot(right, down)) > 1e-5f || MathF.Abs(Vector3.Dot(right, depth)) > 1e-5f
            || MathF.Abs(Vector3.Dot(down, depth)) > 1e-5f)
            throw new RenderContractException("FORWARD_DIRECTIONAL_SHADOW_PROJECTION", $"The orthographic axes for '{light.Id}' must align with its shadow direction.");
    }

    private static bool ValidAxis(Vector3 axis) => axis.LengthSquared() >= 1e-12f && float.IsFinite(axis.LengthSquared());

    internal static Matrix4x4 SpotProjection(RenderLight light, float near, float far)
    {
        var up = MathF.Abs(light.Direction.Y) > .99f ? Vector3.UnitZ : Vector3.UnitY;
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(2 * light.OuterRadians, 1, near, far);
        projection.M22 = -projection.M22;
        return Matrix4x4.CreateLookTo(light.Position, light.Direction, up) * projection;
    }
}
