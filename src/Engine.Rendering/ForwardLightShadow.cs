using System.Numerics;

namespace Engine.Rendering;

public enum ForwardLocalShadowFilter { Legacy, Pcf, PcfSoft, Variance }

/// <summary>Shadow array settings for a Forward light. Bias is normalized by the shadow depth range.</summary>
public sealed record ForwardLightShadow(int MapSize = 512, float Bias = 0, float NormalBias = 0,
    float Radius = 1, float Near = .5f, float Far = 500)
{
    // MapSize remains the width and the default height of square maps.
    internal int? HeightOverride { get; init; }
    internal int MapHeight => HeightOverride ?? MapSize;
    internal float Aspect => (float)MapSize / MapHeight;

    /// <summary>PCF uses a five-sample disk with bilinear, receiver-plane comparisons. PcfSoft is its r187 alias.</summary>
    public ForwardLocalShadowFilter Filter { get; init; }
    /// <summary>Optional world-to-device shadow matrix for a directional light. Use an orthographic projection and Pcf or PcfSoft.</summary>
    public Matrix4x4? DirectionalProjection { get; init; }

    internal ThreeCameraFrame? ThreeCamera { get; init; }
    internal ForwardShadowCascades? Cascades { get; init; }
    internal RenderDirectionalShadow? ExplicitCascades { get; init; }
    internal int CascadeCount => ExplicitCascades?.CascadeCount ?? Cascades?.FarDepths.Length ?? 0;
    internal bool PostCompatiblePcf { get; init; }

    /// <summary>Use world-position-only interpolated box PCF for a single directional map, matching the default Forward post shadow lookup.</summary>
    /// <remarks>Use zero NormalBias and an integer Radius from 0 to 4. The existing normalized depth Bias is kept.</remarks>
    public ForwardLightShadow WithPostCompatiblePcf()
    {
        ValidatePostCompatiblePcf();
        return this with { PostCompatiblePcf = true };
    }

    private void ValidatePostCompatiblePcf()
    {
        if (DirectionalProjection is null || CascadeCount != 0 || NormalBias != 0 ||
            !float.IsFinite(Radius) || Radius != MathF.Truncate(Radius) || Radius < 0 || Radius > RenderDirectionalShadow.MaximumCascadePcfRadius)
            throw new RenderContractException("FORWARD_DIRECTIONAL_POST_PCF", "Use a single directional projection, zero NormalBias and an integer Radius from 0 to 4.");
    }

    /// <summary>Use author-projected directional cascades with independent map sizes and normalized depth biases.</summary>
    /// <param name="projection">Orthographic maps and contiguous view-depth selection intervals.</param>
    /// <remarks>Refresh the projection when its selection camera moves. Additional views reuse these maps.</remarks>
    public static ForwardLightShadow ProjectedDirectionalCascades(RenderDirectionalShadow projection)
    {
        ArgumentNullException.ThrowIfNull(projection);
        if (!projection.IsCascaded)
            throw new RenderContractException("FORWARD_DIRECTIONAL_CASCADE_PROJECTION", "Provide a cascaded RenderDirectionalShadow with orthographic projections.");
        return new(projection.Cascades.Max(map => map.Size)) { ExplicitCascades = projection };
    }

    /// <summary>Fit contiguous view-depth slices of the main camera. Far depths are in world units and mapSize accepts every integer from 16 to 2048.</summary>
    /// <remarks>Extra views reuse the main view's maps and select cascades by its view depth.
    /// pcfRadius is the soft-shadow filter radius in shadow-map texels, 0 to 4. Each cascade averages a (2r+1)x(2r+1) texel box,
    /// with bilinear edge weights for Interpolated. Larger radii widen the penumbra and cost (2r+2)^2 depth loads per receiver.</remarks>
    public static ForwardLightShadow DirectionalCascades(IReadOnlyList<float> farDepths, int mapSize = 1024,
        float nearDepth = .1f, float blendFraction = .1f, float casterDepthPadding = 10,
        float depthBias = .001f, int pcfRadius = 1, RenderShadowFilter filter = RenderShadowFilter.Interpolated)
    {
        ArgumentNullException.ThrowIfNull(farDepths);
        if (farDepths.Count is < 1 or > RenderDirectionalShadow.MaximumCascades)
            throw new RenderContractException("FORWARD_DIRECTIONAL_CASCADE_COUNT", "Provide one to four strictly increasing far depths for a directional light.");
        if (mapSize is < RenderDirectionalShadow.MinimumSize or > RenderDirectionalShadow.MaximumSize)
            throw new RenderContractException("FORWARD_DIRECTIONAL_CASCADE_MAP_SIZE", $"Use a cascade map size from {RenderDirectionalShadow.MinimumSize} to {RenderDirectionalShadow.MaximumSize}.");
        var depths = farDepths.ToArray();
        float previous = nearDepth;
        foreach (float depth in depths)
        {
            if (!float.IsFinite(depth) || depth <= previous)
                throw new RenderContractException("FORWARD_DIRECTIONAL_CASCADE_SPLITS", "Provide finite far depths in increasing order after nearDepth.");
            previous = depth;
        }
        if (!float.IsFinite(nearDepth) || nearDepth < 0 || !float.IsFinite(blendFraction) || blendFraction is < 0 or > .5f ||
            !float.IsFinite(casterDepthPadding) || casterDepthPadding <= 0 || !float.IsFinite(depthBias) || depthBias is < 0 or > 1 ||
            pcfRadius < 0 || pcfRadius > RenderDirectionalShadow.MaximumCascadePcfRadius || filter is not (RenderShadowFilter.Nearest or RenderShadowFilter.Interpolated))
            throw new RenderContractException("FORWARD_DIRECTIONAL_CASCADE_SETTINGS",
                $"Use a nonnegative near depth, blend from 0 to 0.5, positive caster padding, bias from 0 to 1, and pcfRadius 0 to {RenderDirectionalShadow.MaximumCascadePcfRadius} with Nearest or Interpolated.");
        return new(mapSize) { Cascades = new(depths, mapSize, nearDepth, blendFraction, casterDepthPadding, depthBias, pcfRadius, filter) };
    }


    /// <summary>Fit a PCF shadow to a world-space sphere. Use the same surface-to-light direction when declaring the light.</summary>
    /// <remarks>By default, the light-space X and Y center snap to world-anchored shadow texels. The depth range follows the sphere.</remarks>
    public static ForwardLightShadow Directional(Vector3 directionToLight, Vector3 center, float radius,
        int mapSize = 512, float bias = 0, float normalBias = 0, float filterRadius = 1, bool stabilize = true)
    {
        const float near = .5f;
        float diameter = 2 * radius;
        float far = near + diameter;
        float lengthSquared = directionToLight.LengthSquared();
        if (!RenderMath.Finite(center) || !float.IsFinite(lengthSquared) || lengthSquared < 1e-8f ||
            !float.IsFinite(diameter) || radius <= 0 || !float.IsFinite(far) || far <= near)
            throw new RenderContractException("FORWARD_DIRECTIONAL_SHADOW_PROJECTION",
                "Directional shadows require a finite nonzero direction to the light, a finite center and a positive world-space radius.");
        if (!ValidMapSize(mapSize))
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_MAP_SIZE", "Use a power-of-two map size from 16 to 4096.");

        var direction = Vector3.Normalize(directionToLight);
        var up = MathF.Abs(direction.Y) > .99f ? Vector3.UnitZ : Vector3.UnitY;
        var view = Matrix4x4.CreateLookTo(center + direction * (near + radius), -direction, up);
        float width = diameter;
        if (stabilize)
        {
            // Pad by half a texel on either side so snapping cannot crop the sphere.
            float texel = diameter / (mapSize - 1);
            width = texel * mapSize;
            view.M41 = MathF.Round(view.M41 / texel) * texel;
            view.M42 = MathF.Round(view.M42 / texel) * texel;
        }
        var lens = Matrix4x4.CreateOrthographic(width, width, near, far);
        lens.M22 = -lens.M22;
        var shadow = new ForwardLightShadow(mapSize, bias, normalBias, filterRadius, near, far)
        {
            Filter = ForwardLocalShadowFilter.Pcf,
            DirectionalProjection = view * lens
        };
        shadow.Validate(RenderLight.Directional("directional-shadow", directionToLight, Vector3.One, 1));
        return shadow;
    }

    private static bool ValidMapSize(int size) => size is >= 16 and <= 4096 && (size & (size - 1)) == 0;

    internal void Validate(RenderLight light, bool deviceBudget = false)
    {
        if (MapHeight != MapSize && (CascadeCount != 0 || PostCompatiblePcf))
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_MAP_SIZE", "Cascade and post-compatible PCF maps must be square.");
        if (PostCompatiblePcf) ValidatePostCompatiblePcf();
        if (ExplicitCascades is { } authored)
        {
            if (!authored.IsCascaded || light.Type != RenderLightType.Directional || authored.LightId != light.Id ||
                Vector3.DistanceSquared(authored.DirectionToLight, light.DirectionToLight) > 1e-10f)
                throw new RenderContractException("FORWARD_DIRECTIONAL_CASCADE_PROJECTION", $"The cascades must target directional light '{light.Id}' and use its direction.");
            if (MapSize != authored.Cascades.Max(map => map.Size) || Cascades is not null ||
                DirectionalProjection is not null || Filter != ForwardLocalShadowFilter.Legacy ||
                Bias != 0 || NormalBias != 0 || Radius != 1 || Near != .5f || Far != 500)
                throw new RenderContractException("FORWARD_DIRECTIONAL_CASCADE_SETTINGS", "Set size and depth bias on the cascade maps passed to ProjectedDirectionalCascades.");
            return;
        }
        if (Cascades is { } cascades)
        {
            if (light.Type != RenderLightType.Directional)
                throw new RenderContractException("FORWARD_DIRECTIONAL_CASCADE_LIGHT_TYPE",
                    $"'{light.Id}' is {light.Type}. Assign DirectionalCascades to DirectionalLight and use a regular ForwardLightShadow for point or spot lights.");
            if (MapSize != cascades.MapSize || DirectionalProjection is not null || Filter != ForwardLocalShadowFilter.Legacy ||
                Bias != 0 || NormalBias != 0 || Radius != 1 || Near != .5f || Far != 500)
                throw new RenderContractException("FORWARD_DIRECTIONAL_CASCADE_SETTINGS", "Pass cascade options to DirectionalCascades.");
            return;
        }
        if (Filter == ForwardLocalShadowFilter.Variance)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_VSM_UNSUPPORTED", "Variance shadow maps require a moments producer and filter passes unavailable in the Forward shadow array.");
        if (!Enum.IsDefined(Filter))
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_FILTER");
        if (light.Type == RenderLightType.Directional)
        {
            if (DirectionalProjection is not { } projection || Filter == ForwardLocalShadowFilter.Legacy)
                throw new RenderContractException("FORWARD_LOCAL_SHADOW_LIGHT_TYPE",
                    $"Use ForwardLightShadow.Directional(directionToLight, center, radius) for '{light.Id}', or set DirectionalProjection and Pcf or PcfSoft.");
            ValidateDirectionalProjection(projection, light);
        }
        else if (DirectionalProjection is not null)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_LIGHT_TYPE", $"DirectionalProjection is only available for directional lights, not '{light.Id}'.");
        if (deviceBudget ? MapSize < 1 || MapHeight < 1 : !ValidMapSize(MapSize) || MapHeight != MapSize)
            throw new RenderContractException("FORWARD_LOCAL_SHADOW_MAP_SIZE", deviceBudget ? $"Light '{light.Id}' requires positive dimensions, got {MapSize}x{MapHeight}." : $"Light '{light.Id}' requires a power-of-two map size from 16 to 4096.");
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

    internal static Matrix4x4 SpotProjection(RenderLight light, float near, float far, float aspect = 1)
    {
        var up = MathF.Abs(light.Direction.Y) > .99f ? Vector3.UnitZ : Vector3.UnitY;
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(2 * light.OuterRadians, aspect, near, far);
        projection.M22 = -projection.M22;
        return Matrix4x4.CreateLookTo(light.Position, light.Direction, up) * projection;
    }
}
