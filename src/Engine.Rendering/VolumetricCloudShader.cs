using System.Numerics;

namespace Engine.Rendering;

/// <summary>One finite world-space cloud layer. Coefficients are per world unit; sunlight is beam-normal linear RGB irradiance.</summary>
public sealed record VolumetricCloudParameters
{
    public Vector3 LayerMinimum { get; init; } = new(-32f, 8f, -32f);
    public Vector3 LayerMaximum { get; init; } = new(32f, 20f, 32f);
    public Vector3 ExtinctionPerWorldUnit { get; init; } = new(.12f);
    public Vector3 SingleScatteringAlbedo { get; init; } = new(.95f);
    public Vector3 SunDirection { get; init; } = Vector3.UnitY;
    public Vector3 SolarIrradiance { get; init; } = new(6f);
    public float Anisotropy { get; init; } = .6f;
    /// <summary>Density multiplier in [0,1]. Zero coverage is identity transport, including a custom density.</summary>
    public float Coverage { get; init; } = .8f;
    public float DetailFrequency { get; init; } = .35f;
    /// <summary>World-space offset of the procedural detail, suitable for explicit wind animation.</summary>
    public Vector3 DensityOffset { get; init; }

    public void Validate()
    {
        if (!Finite(LayerMinimum) || !Finite(LayerMaximum) || LayerMinimum.X >= LayerMaximum.X
            || LayerMinimum.Y >= LayerMaximum.Y || LayerMinimum.Z >= LayerMaximum.Z
            || Vector3.Abs(LayerMinimum).X > 1_000_000f || Vector3.Abs(LayerMinimum).Y > 1_000_000f || Vector3.Abs(LayerMinimum).Z > 1_000_000f
            || Vector3.Abs(LayerMaximum).X > 1_000_000f || Vector3.Abs(LayerMaximum).Y > 1_000_000f || Vector3.Abs(LayerMaximum).Z > 1_000_000f)
            throw new RenderContractException("CLOUD_LAYER_BOUNDS");
        if (!Positive(ExtinctionPerWorldUnit) || ExtinctionPerWorldUnit.X > 1000f || ExtinctionPerWorldUnit.Y > 1000f || ExtinctionPerWorldUnit.Z > 1000f
            || !Positive(SingleScatteringAlbedo) || SingleScatteringAlbedo.X > 1f || SingleScatteringAlbedo.Y > 1f || SingleScatteringAlbedo.Z > 1f
            || !Positive(SolarIrradiance)) throw new RenderContractException("CLOUD_MEDIUM_VALUES");
        if (!Finite(SunDirection) || MathF.Abs(SunDirection.LengthSquared() - 1f) > .0001f)
            throw new RenderContractException("CLOUD_SUN_DIRECTION");
        if (!float.IsFinite(Anisotropy) || Anisotropy is < -.95f or > .95f
            || !float.IsFinite(Coverage) || Coverage is < 0f or > 1f
            || !float.IsFinite(DetailFrequency) || DetailFrequency is < 0f or > 100f || !Finite(DensityOffset))
            throw new RenderContractException("CLOUD_DENSITY_VALUES");
    }
    internal static bool Finite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    internal static bool Positive(Vector3 value) => Finite(value) && value.X >= 0f && value.Y >= 0f && value.Z >= 0f;
}

/// <summary>Explicit author expressions. Numeric uniforms remain separate from world position, direction and linear radiance meanings.</summary>
public sealed record ShaderVolumetricCloudParameters(ShaderExpr<ShaderFloat3> LayerMinimum, ShaderExpr<ShaderFloat3> LayerMaximum,
    ShaderExpr<ShaderFloat3> ExtinctionPerWorldUnit, ShaderExpr<ShaderFloat3> SingleScatteringAlbedo,
    ShaderExpr<ShaderFloat3> SunDirection, ShaderExpr<ShaderFloat3> SolarIrradiance,
    ShaderExpr<ShaderFloat> Anisotropy, ShaderExpr<ShaderFloat> Coverage);
public sealed record ShaderVolumetricCloudResult(ShaderExpr<ShaderFloat3> ScatteringRadiance, ShaderExpr<ShaderFloat3> Transmittance);
/// <summary>Build-time pure expression factory. It does not execute CLR code per GPU sample.</summary>
public delegate ShaderExpr<ShaderFloat> VolumetricCloudDensityBuilder(ShaderExpr<ShaderFloat3> worldPosition);
/// <summary>Explicit RGB atmosphere-to-sun transmittance in [0,1], with numerical meaning.</summary>
public delegate ShaderExpr<ShaderFloat3> VolumetricCloudSolarTransmissionBuilder(ShaderExpr<ShaderFloat3> worldPosition);
/// <summary>Explicit world occlusion in [0,1], typically from a declared same-scene directional Shadow resource.</summary>
public delegate ShaderExpr<ShaderFloat> VolumetricCloudWorldShadowBuilder(ShaderExpr<ShaderFloat3> worldPosition);
/// <summary>Explicit RGB cloud-to-sun self-transmission in [0,1], separate from atmospheric solar transmission.</summary>
public delegate ShaderExpr<ShaderFloat3> VolumetricCloudSelfTransmissionBuilder(ShaderExpr<ShaderFloat3> worldPosition);
/// <summary>Explicit numerical RGB (None semantic) diffuse ambient radiance at a world point, validated finite and nonnegative.
/// The author supplies any Sky or occlusion approximation; no solar phase or self-shadow is applied.</summary>
public delegate ShaderExpr<ShaderFloat3> VolumetricCloudAmbientRadianceBuilder(ShaderExpr<ShaderFloat3> worldPosition);

/// <summary>Bounded single scattering: 8/16/32 view segments and 4 sun segments inside one box. No multiple scattering, temporal cache or cloud Shadow map is implied.</summary>
public static class VolumetricCloudShader
{
    public const int MinimumSteps = 8, MaximumSteps = 32, SunSteps = 4;
    private const string NaN = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<VolumetricCloudShader>", Symbol: "VolumetricCloudShader");

    public static void ValidateSteps(int steps)
    { if (steps is not (8 or 16 or 32)) throw new RenderContractException("CLOUD_STEPS"); }

    /// <summary>Soft ellipsoid in the layer, modulated by bounded analytic sine detail. Density itself is [0,1]; coverage is applied by Integrate.</summary>
    public static ShaderExpr<ShaderFloat> AnalyticDensity(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> worldPosition,
        ShaderExpr<ShaderFloat3> minimum, ShaderExpr<ShaderFloat3> maximum,
        ShaderExpr<ShaderFloat> frequency, ShaderExpr<ShaderFloat3> offset)
    {
        ArgumentNullException.ThrowIfNull(graph);
        string q = "((position-(minimum+maximum)*0.5)/((maximum-minimum)*0.5))";
        Function(graph, "cloudAnalyticDensity", ShaderValueType.Float, ShaderSemantic.None,
            [new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("minimum", ShaderValueType.Float3),
             new("maximum", ShaderValueType.Float3), new("frequency", ShaderValueType.Float), new("offset", ShaderValueType.Float3)],
            "(" + Finite("position") + "&&" + Finite("minimum") + "&&" + Finite("maximum") + "&&all(maximum>minimum)"
            + "&&" + Finite("frequency") + "&&frequency>=0.0&&frequency<=100.0&&" + Finite("offset")
            + "&&" + Finite("(position+offset)*frequency")
            + "?saturate((1.0-dot(" + q + "," + q + "))*2.0)*(0.65+0.35*sin((position.x+offset.x)*frequency)"
            + "*sin((position.y+offset.y)*frequency*1.31)*sin((position.z+offset.z)*frequency*0.83)):" + NaN + ")");
        return graph.Call<ShaderFloat>("cloudAnalyticDensity", Source, ShaderValue.From(worldPosition), ShaderValue.From(minimum),
            ShaderValue.From(maximum), ShaderValue.From(frequency), ShaderValue.From(offset));
    }

    /// <summary>Use the same compact clipping declarations as the explicit self-transmission LUT recipe.
    /// This allows an authored lazy region to test box intersection without duplicate Native declarations.
    /// False preserves the original clipping graph. The finite ray and box guards are unchanged.</summary>
    public static ShaderVolumeFogRay ClipToLayer(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        ShaderExpr<ShaderFloat3> minimum, ShaderExpr<ShaderFloat3> maximum, bool compactDeclarations)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(ray);
        if (!compactDeclarations) return ClipToLayer(graph, ray, minimum, maximum);
        RegisterTransport(graph, true);
        return ClipToLayerCompact(graph, ray, minimum, maximum);
    }

    /// <summary>Intersect the explicit finite ray with a box. Exactly parallel axes are clipped without division by zero. No hit has zero length.</summary>
    public static ShaderVolumeFogRay ClipToLayer(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        ShaderExpr<ShaderFloat3> minimum, ShaderExpr<ShaderFloat3> maximum)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(ray);
        RegisterTransport(graph);
        Function(graph, "cloudCoordinatePosition", ShaderValueType.Float, ShaderSemantic.None,
            [new("value", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("axis", ShaderValueType.Float3)], "dot(value,axis)");
        Function(graph, "cloudCoordinateDirection", ShaderValueType.Float, ShaderSemantic.None,
            [new("value", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("axis", ShaderValueType.Float3)], "dot(value,axis)");
        Function(graph, "cloudCoordinateNumeric", ShaderValueType.Float, ShaderSemantic.None,
            [new("value", ShaderValueType.Float3), new("axis", ShaderValueType.Float3)], "dot(value,axis)");
        string near = "min((minimum-origin)/direction,(maximum-origin)/direction)";
        string far = "max((minimum-origin)/direction,(maximum-origin)/direction)";
        Function(graph, "cloudAxisInterval", ShaderValueType.Float2, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float), new("direction", ShaderValueType.Float), new("minimum", ShaderValueType.Float), new("maximum", ShaderValueType.Float)],
            "(" + Finite("origin") + "&&" + Finite("direction") + "&&" + Finite("minimum") + "&&" + Finite("maximum") + "&&maximum>minimum&&abs(minimum)<=1000000.0&&abs(maximum)<=1000000.0"
            + "?(direction==0.0?(origin>=minimum&&origin<=maximum?float2(-1000000.0,1000000.0):float2(1000000.0,-1000000.0))"
            + ":float2(clamp(" + near + ",-1000000.0,1000000.0),clamp(" + far + ",-1000000.0,1000000.0))):float2(" + NaN + "))");
        Function(graph, "cloudIntervalNear", ShaderValueType.Float, ShaderSemantic.None, [new("interval", ShaderValueType.Float2)], "interval.x");
        Function(graph, "cloudIntervalFar", ShaderValueType.Float, ShaderSemantic.None, [new("interval", ShaderValueType.Float2)], "interval.y");
        // Recheck the original inputs after interval min/max: those operations can choose a finite operand over a NaN.
        Function(graph, "cloudClippedLength", ShaderValueType.Float, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("distance", ShaderValueType.Float), new("minimum", ShaderValueType.Float3), new("maximum", ShaderValueType.Float3),
             new("begin", ShaderValueType.Float), new("end", ShaderValueType.Float)],
            "(" + Finite("origin") + "&&" + Finite("direction") + "&&abs(dot(direction,direction)-1.0)<=0.0001"
            + "&&" + Finite("distance") + "&&distance>=0.0&&distance<=1000000.0"
            + "&&" + Finite("minimum") + "&&" + Finite("maximum") + "&&all(maximum>minimum)"
            + "&&all(abs(minimum)<=1000000.0)&&all(abs(maximum)<=1000000.0)"
            + "&&" + Finite("begin") + "&&begin>=0.0&&begin<=distance&&" + Finite("end")
            + "?max(end-begin,0.0):" + NaN + ")");
        var begin = graph.Constant(0f, Source); var end = graph.Call<ShaderFloat>("cloudDistance", Source, ShaderValue.From(ray.Distance));
        foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
        {
            var a = graph.Constant(axis, source: Source);
            var o = graph.Call<ShaderFloat>("cloudCoordinatePosition", Source, ShaderValue.From(ray.Origin), ShaderValue.From(a));
            var d = graph.Call<ShaderFloat>("cloudCoordinateDirection", Source, ShaderValue.From(ray.Direction), ShaderValue.From(a));
            var lo = graph.Call<ShaderFloat>("cloudCoordinateNumeric", Source, ShaderValue.From(minimum), ShaderValue.From(a));
            var hi = graph.Call<ShaderFloat>("cloudCoordinateNumeric", Source, ShaderValue.From(maximum), ShaderValue.From(a));
            var interval = graph.Call<ShaderFloat2>("cloudAxisInterval", Source, ShaderValue.From(o), ShaderValue.From(d), ShaderValue.From(lo), ShaderValue.From(hi));
            begin = graph.Max(begin, graph.Call<ShaderFloat>("cloudIntervalNear", Source, ShaderValue.From(interval)), Source);
            end = graph.Min(end, graph.Call<ShaderFloat>("cloudIntervalFar", Source, ShaderValue.From(interval)), Source);
        }
        begin = graph.Min(begin, graph.Call<ShaderFloat>("cloudDistance", Source, ShaderValue.From(ray.Distance)), Source);
        var distance = graph.Call<ShaderFloat>("cloudClippedLength", Source, ShaderValue.From(ray.Origin), ShaderValue.From(ray.Direction),
            ShaderValue.From(ray.Distance), ShaderValue.From(minimum), ShaderValue.From(maximum), ShaderValue.From(begin), ShaderValue.From(end));
        var origin = Point(graph, ray.Origin, ray.Direction, begin);
        return new(origin, ray.Direction, distance);
    }

    /// <summary>Preserve the original CLR method signature for already compiled clients. All arguments are explicit; omitted arguments use the extended overload.</summary>
    public static ShaderVolumetricCloudResult Integrate(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        ShaderVolumetricCloudParameters parameters, VolumetricCloudDensityBuilder density,
        int steps, VolumetricCloudSolarTransmissionBuilder? solarTransmission,
        VolumetricCloudWorldShadowBuilder? worldShadow, VolumetricCloudSelfTransmissionBuilder? selfTransmission)
        => IntegrateCore(graph, ray, parameters, density, steps, solarTransmission, worldShadow, selfTransmission, false, null);

    public static ShaderVolumetricCloudResult Integrate(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        ShaderVolumetricCloudParameters parameters, VolumetricCloudDensityBuilder density,
        int steps = MinimumSteps, VolumetricCloudSolarTransmissionBuilder? solarTransmission = null,
        VolumetricCloudWorldShadowBuilder? worldShadow = null,
        VolumetricCloudSelfTransmissionBuilder? selfTransmission = null,
        VolumetricCloudAmbientRadianceBuilder? ambientRadiance = null)
        => IntegrateCore(graph, ray, parameters, density, steps, solarTransmission, worldShadow, selfTransmission, false, ambientRadiance);

    /// <summary>Preserve the original compact CLR method signature for already compiled clients, with all arguments explicit.</summary>
    public static ShaderVolumetricCloudResult Integrate(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        ShaderVolumetricCloudParameters parameters, VolumetricCloudDensityBuilder density, bool compactDeclarations,
        int steps, VolumetricCloudSolarTransmissionBuilder? solarTransmission,
        VolumetricCloudWorldShadowBuilder? worldShadow, VolumetricCloudSelfTransmissionBuilder? selfTransmission)
        => IntegrateCore(graph, ray, parameters, density, steps, solarTransmission, worldShadow, selfTransmission, compactDeclarations, null);

    /// <summary>Explicitly share identical unit-scalar guards and fold the numeric Sun validation into phase.
    /// Compact declarations require an external cloud-only self-transmission callback. The same density, Sun,
    /// atmospheric transmission, world visibility and finite/range guards remain eager; no Pass is removed.
    /// False preserves the former declarations, node order and IR. This opt-in saves three Native declarations.</summary>
    public static ShaderVolumetricCloudResult Integrate(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        ShaderVolumetricCloudParameters parameters, VolumetricCloudDensityBuilder density, bool compactDeclarations,
        int steps = MinimumSteps, VolumetricCloudSolarTransmissionBuilder? solarTransmission = null,
        VolumetricCloudWorldShadowBuilder? worldShadow = null,
        VolumetricCloudSelfTransmissionBuilder? selfTransmission = null,
        VolumetricCloudAmbientRadianceBuilder? ambientRadiance = null)
        => IntegrateCore(graph, ray, parameters, density, steps, solarTransmission, worldShadow, selfTransmission, compactDeclarations, ambientRadiance);

    private static ShaderVolumetricCloudResult IntegrateCore(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        ShaderVolumetricCloudParameters parameters, VolumetricCloudDensityBuilder density, int steps,
        VolumetricCloudSolarTransmissionBuilder? solarTransmission, VolumetricCloudWorldShadowBuilder? worldShadow,
        VolumetricCloudSelfTransmissionBuilder? selfTransmission, bool compactDeclarations,
        VolumetricCloudAmbientRadianceBuilder? ambientRadiance)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(ray);
        ArgumentNullException.ThrowIfNull(parameters); ArgumentNullException.ThrowIfNull(density); ValidateSteps(steps);
        if (compactDeclarations && selfTransmission is null) throw new RenderContractException("CLOUD_COMPACT_SELF_TRANSMISSION_REQUIRED");
        if (RenderBuildConfiguration.UseVolumeSpatialSkipping || RenderBuildConfiguration.VolumeTransmittanceCutoff > 0f)
            return IntegrateScoped(graph, ray, parameters, density, steps, solarTransmission, worldShadow,
                selfTransmission, compactDeclarations, ambientRadiance);
        // The large 32-step graph requires retained validation calls on the verified compiler.
        // Smaller graphs keep ordinary inlining unless their author explicitly selects this policy.
        if (steps == 32) graph.OutlineComputeValidation();
        RegisterTransport(graph, compactDeclarations);
        var sun = compactDeclarations ? default : graph.Call<ShaderFloat3>("cloudSunDirection", Source, ShaderValue.From(parameters.SunDirection));
        var extinction = graph.Call<ShaderFloat3>("cloudExtinction", Source, ShaderValue.From(parameters.ExtinctionPerWorldUnit));
        var albedo = graph.Call<ShaderFloat3>("cloudUnitRgb", Source, ShaderValue.From(parameters.SingleScatteringAlbedo));
        var solar = VolumeFogShader.LinearRadiance(graph, parameters.SolarIrradiance);
        var coverage = graph.Call<ShaderFloat>("cloudUnitScalar", Source, ShaderValue.From(parameters.Coverage));
        var phase = graph.Call<ShaderFloat>(compactDeclarations ? "cloudSharedGuardPhase" : "cloudPhase", Source,
            ShaderValue.From(ray.Direction), ShaderValue.From(compactDeclarations ? parameters.SunDirection : sun), ShaderValue.From(parameters.Anisotropy));
        var clipped = selfTransmission is null
            ? ClipToLayer(graph, ray, parameters.LayerMinimum, parameters.LayerMaximum)
            : ClipToLayerCompact(graph, ray, parameters.LayerMinimum, parameters.LayerMaximum);
        var delta = graph.Scale(clipped.Distance, graph.Constant(1f / steps, Source), Source);
        var scattering = graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor, Source);
        var transmission = graph.Constant(Vector3.One, source: Source);
        for (int i = 0; i < steps; i++)
        {
            var position = Point(graph, clipped.Origin, clipped.Direction, graph.Scale(delta, graph.Constant(i + .5f, Source), Source));
            var rho = Density(graph, density(position), coverage, compactDeclarations);
            ShaderExpr<ShaderFloat3> self;
            if (selfTransmission is null)
            {
                self = IntegrateSolarTransmittance(graph, position, sun, extinction, coverage,
                    parameters.LayerMinimum, parameters.LayerMaximum, density, SunSteps);
            }
            else
            {
                // A no-hit clipped ray can retain an outside origin with zero length. Query only a finite
                // box-bound position: active samples already lie inside, and inactive queries cannot leak
                // an outside-domain NaN through a mathematically zero scattering contribution.
                Function(graph, "cloudBoundedSelfQuery", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
                    [new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("minimum", ShaderValueType.Float3), new("maximum", ShaderValueType.Float3)],
                    "(" + Finite("position") + "&&" + Finite("minimum") + "&&" + Finite("maximum")
                    + "&&all(maximum>minimum)&&all(abs(minimum)<=1000000.0)&&all(abs(maximum)<=1000000.0)"
                    + "?clamp(position,minimum,maximum):float3(" + NaN + "))");
                var query = graph.Call<ShaderFloat3>("cloudBoundedSelfQuery", Source, ShaderValue.From(position),
                    ShaderValue.From(parameters.LayerMinimum), ShaderValue.From(parameters.LayerMaximum));
                self = graph.Call<ShaderFloat3>("cloudUnitRgb", Source, ShaderValue.From(selfTransmission(query)));
            }
            var air = graph.Call<ShaderFloat3>("cloudUnitRgb", Source, ShaderValue.From(solarTransmission?.Invoke(position) ?? graph.Constant(Vector3.One, source: Source)));
            var visibility = graph.Call<ShaderFloat>("cloudUnitScalar", Source, ShaderValue.From(worldShadow?.Invoke(position) ?? graph.Constant(1f, Source)));
            var illumination = graph.Scale(graph.Multiply(graph.Multiply(graph.Multiply(solar, albedo, Source), self, Source), air, Source),
                graph.Multiply(phase, visibility, Source), Source);
            if (ambientRadiance is not null)
            {
                // Explicit authored diffuse fill, independent of direct Sun phase, air transmission,
                // self-transmission and world Shadow. Density/opacity and front-to-back T still apply.
                var ambient = VolumeFogShader.LinearRadiance(graph, ambientRadiance(position));
                illumination = graph.Add(illumination, graph.Multiply(albedo, ambient, Source), Source);
            }
            var tau = graph.Scale(extinction, graph.Multiply(rho, delta, Source), Source);
            var opacity = graph.Call<ShaderFloat3>("cloudOpacity", Source, ShaderValue.From(tau));
            scattering = graph.Add(scattering, graph.Multiply(graph.Multiply(illumination, opacity, Source), transmission, Source), Source);
            transmission = graph.Multiply(transmission, graph.Call<ShaderFloat3>("cloudAttenuation", Source, ShaderValue.From(tau)), Source);
        }
        return new(scattering, transmission);
    }

    // An explicit target-owned execution policy. The ordinary path above retains its former
    // declarations and exact graph order. Four original midpoint samples form one empty-lighting
    // group; density never implies a conservative hierarchy for an arbitrary author callback.
    // The RGB transmission threshold is an approximation policy, not an HDR radiance error bound.
    private static ShaderVolumetricCloudResult IntegrateScoped(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        ShaderVolumetricCloudParameters parameters, VolumetricCloudDensityBuilder density, int steps,
        VolumetricCloudSolarTransmissionBuilder? solarTransmission, VolumetricCloudWorldShadowBuilder? worldShadow,
        VolumetricCloudSelfTransmissionBuilder? selfTransmission, bool compactDeclarations,
        VolumetricCloudAmbientRadianceBuilder? ambientRadiance)
    {
        bool skipSpace = RenderBuildConfiguration.UseVolumeSpatialSkipping;
        float cutoff = RenderBuildConfiguration.VolumeTransmittanceCutoff;
        graph.OutlineComputeValidation();
        RegisterTransport(graph, compactDeclarations);
        var sun = compactDeclarations ? default : graph.Call<ShaderFloat3>("cloudSunDirection", Source, ShaderValue.From(parameters.SunDirection));
        var extinction = graph.Call<ShaderFloat3>("cloudExtinction", Source, ShaderValue.From(parameters.ExtinctionPerWorldUnit));
        var albedo = graph.Call<ShaderFloat3>("cloudUnitRgb", Source, ShaderValue.From(parameters.SingleScatteringAlbedo));
        var solar = VolumeFogShader.LinearRadiance(graph, parameters.SolarIrradiance);
        var coverage = graph.Call<ShaderFloat>("cloudUnitScalar", Source, ShaderValue.From(parameters.Coverage));
        var phase = graph.Call<ShaderFloat>(compactDeclarations ? "cloudSharedGuardPhase" : "cloudPhase", Source,
            ShaderValue.From(ray.Direction), ShaderValue.From(compactDeclarations ? parameters.SunDirection : sun), ShaderValue.From(parameters.Anisotropy));
        var clipped = selfTransmission is null
            ? ClipToLayer(graph, ray, parameters.LayerMinimum, parameters.LayerMaximum)
            : ClipToLayerCompact(graph, ray, parameters.LayerMinimum, parameters.LayerMaximum);
        var delta = graph.Scale(clipped.Distance, graph.Constant(1f / steps, Source), Source);
        var zero = graph.Constant(0f, Source);
        var enabled = graph.Constant(true, Source); var disabled = graph.Constant(false, Source);
        var rayActive = skipSpace ? graph.Less(zero, clipped.Distance, Source) : enabled;
        var scattering = graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor, Source);
        var transmission = graph.Constant(Vector3.One, source: Source);
        var threshold = graph.Constant(cutoff, Source);
        var axes = new[] { graph.Constant(Vector3.UnitX, source: Source), graph.Constant(Vector3.UnitY, source: Source), graph.Constant(Vector3.UnitZ, source: Source) };
        ShaderExpr<ShaderBool> Continue(ShaderExpr<ShaderFloat3> value)
        {
            if (cutoff == 0f) return rayActive;
            // Stop only when every channel is at or below the threshold. Testing min(T)
            // would incorrectly terminate coloured media with a still transparent channel.
            var x = graph.Less(threshold, graph.Dot(value, axes[0], Source), Source);
            var y = graph.Less(threshold, graph.Dot(value, axes[1], Source), Source);
            var z = graph.Less(threshold, graph.Dot(value, axes[2], Source), Source);
            return graph.Select(rayActive, graph.Select(x, enabled, graph.Select(y, enabled, z, Source), Source), disabled, Source);
        }
        for (int first = 0; first < steps; first += 4)
        {
            var positions = new ShaderExpr<ShaderFloat3>[4];
            var opacities = new ShaderExpr<ShaderFloat3>[4];
            var precedingTransmission = new ShaderExpr<ShaderFloat3>[4];
            var contributes = new ShaderExpr<ShaderBool>[4];
            var groupActive = disabled;
            for (int local = 0; local < 4; local++)
            {
                var position = Point(graph, clipped.Origin, clipped.Direction,
                    graph.Scale(delta, graph.Constant(first + local + .5f, Source), Source));
                var active = Continue(transmission);
                var rho = graph.When(active, zero, () => Density(graph, density(position), coverage, compactDeclarations), Source);
                // The zero-density rule belongs solely to the spatial-skipping policy.
                // A threshold-only build still validates lighting at each retained midpoint.
                var contribution = skipSpace ? graph.Select(active, graph.Less(zero, rho, Source), disabled, Source) : active;
                groupActive = graph.Select(contribution, enabled, groupActive, Source);
                positions[local] = position; contributes[local] = contribution;
                precedingTransmission[local] = transmission;
                var tau = graph.Scale(extinction, graph.Multiply(rho, delta, Source), Source);
                opacities[local] = graph.Call<ShaderFloat3>("cloudOpacity", Source, ShaderValue.From(tau));
                transmission = graph.Multiply(transmission, graph.Call<ShaderFloat3>("cloudAttenuation", Source, ShaderValue.From(tau)), Source);
            }
            var precedingScattering = scattering;
            scattering = graph.When(groupActive, precedingScattering, () =>
            {
                var result = precedingScattering;
                for (int local = 0; local < 4; local++)
                {
                    int sample = local;
                    var prior = result;
                    result = graph.When(contributes[sample], prior, () =>
                    {
                        var position = positions[sample];
                        ShaderExpr<ShaderFloat3> self;
                        if (selfTransmission is null)
                            self = IntegrateSolarTransmittance(graph, position, sun, extinction, coverage,
                                parameters.LayerMinimum, parameters.LayerMaximum, density, SunSteps);
                        else
                        {
                            Function(graph, "cloudBoundedSelfQuery", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
                                [new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("minimum", ShaderValueType.Float3), new("maximum", ShaderValueType.Float3)],
                                "(" + Finite("position") + "&&" + Finite("minimum") + "&&" + Finite("maximum")
                                + "&&all(maximum>minimum)&&all(abs(minimum)<=1000000.0)&&all(abs(maximum)<=1000000.0)"
                                + "?clamp(position,minimum,maximum):float3(" + NaN + "))");
                            var query = graph.Call<ShaderFloat3>("cloudBoundedSelfQuery", Source, ShaderValue.From(position),
                                ShaderValue.From(parameters.LayerMinimum), ShaderValue.From(parameters.LayerMaximum));
                            self = graph.Call<ShaderFloat3>("cloudUnitRgb", Source, ShaderValue.From(selfTransmission(query)));
                        }
                        var air = graph.Call<ShaderFloat3>("cloudUnitRgb", Source, ShaderValue.From(solarTransmission?.Invoke(position) ?? graph.Constant(Vector3.One, source: Source)));
                        var visibility = graph.Call<ShaderFloat>("cloudUnitScalar", Source, ShaderValue.From(worldShadow?.Invoke(position) ?? graph.Constant(1f, Source)));
                        var illumination = graph.Scale(graph.Multiply(graph.Multiply(graph.Multiply(solar, albedo, Source), self, Source), air, Source),
                            graph.Multiply(phase, visibility, Source), Source);
                        if (ambientRadiance is not null)
                            illumination = graph.Add(illumination, graph.Multiply(albedo, VolumeFogShader.LinearRadiance(graph, ambientRadiance(position)), Source), Source);
                        return graph.Add(prior, graph.Multiply(graph.Multiply(illumination, opacities[sample], Source), precedingTransmission[sample], Source), Source);
                    }, Source);
                }
                return result;
            }, Source);
        }
        return new(scattering, transmission);
    }

    // The explicit LUT recipe needs room for its reader together with atmosphere and world Shadow.
    // Fold coordinate extraction/interval endpoints into three pure functions on this new path. The
    // former direct recipe keeps its exact ClipToLayer declarations and node order above.
    private static ShaderVolumeFogRay ClipToLayerCompact(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        ShaderExpr<ShaderFloat3> minimum, ShaderExpr<ShaderFloat3> maximum)
    {
        string o = "dot(origin,axis)", d = "dot(direction,axis)";
        string lo = "dot(minimum,axis)", hi = "dot(maximum,axis)";
        string near = "min((" + lo + "-" + o + ")/" + d + ",(" + hi + "-" + o + ")/" + d + ")";
        string far = "max((" + lo + "-" + o + ")/" + d + ",(" + hi + "-" + o + ")/" + d + ")";
        Function(graph, "cloudCompactAxis", ShaderValueType.Float2, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("minimum", ShaderValueType.Float3), new("maximum", ShaderValueType.Float3), new("axis", ShaderValueType.Float3)],
            "(" + Finite("origin") + "&&" + Finite("direction") + "&&" + Finite("minimum") + "&&" + Finite("maximum")
            + "?(" + d + "==0.0?(" + o + ">=" + lo + "&&" + o + "<=" + hi
            + "?float2(-1000000.0,1000000.0):float2(1000000.0,-1000000.0))"
            + ":float2(clamp(" + near + ",-1000000.0,1000000.0),clamp(" + far + ",-1000000.0,1000000.0))):float2(" + NaN + "))");
        Function(graph, "cloudCompactBegin", ShaderValueType.Float, ShaderSemantic.None,
            [new("x", ShaderValueType.Float2), new("y", ShaderValueType.Float2), new("z", ShaderValueType.Float2), new("distance", ShaderValueType.Float)],
            "min(max(max(max(x.x,0.0),y.x),z.x),distance)");
        Function(graph, "cloudCompactLength", ShaderValueType.Float, ShaderSemantic.None,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("distance", ShaderValueType.Float), new("minimum", ShaderValueType.Float3), new("maximum", ShaderValueType.Float3),
             new("begin", ShaderValueType.Float), new("x", ShaderValueType.Float2), new("y", ShaderValueType.Float2), new("z", ShaderValueType.Float2)],
            "(" + Finite("origin") + "&&" + Finite("direction") + "&&abs(dot(direction,direction)-1.0)<=0.0001"
            + "&&" + Finite("distance") + "&&distance>=0.0&&distance<=1000000.0"
            + "&&" + Finite("minimum") + "&&" + Finite("maximum") + "&&all(maximum>minimum)"
            + "&&all(abs(minimum)<=1000000.0)&&all(abs(maximum)<=1000000.0)"
            + "&&" + Finite("begin") + "&&begin>=0.0&&begin<=distance&&" + Finite("x") + "&&" + Finite("y") + "&&" + Finite("z")
            + "?max(min(min(min(x.y,distance),y.y),z.y)-begin,0.0):" + NaN + ")");
        var intervals = new ShaderExpr<ShaderFloat2>[3];
        var axes = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        for (int i = 0; i < 3; i++)
            intervals[i] = graph.Call<ShaderFloat2>("cloudCompactAxis", Source, ShaderValue.From(ray.Origin), ShaderValue.From(ray.Direction),
                ShaderValue.From(minimum), ShaderValue.From(maximum), ShaderValue.From(graph.Constant(axes[i], source: Source)));
        var begin = graph.Call<ShaderFloat>("cloudCompactBegin", Source, ShaderValue.From(intervals[0]), ShaderValue.From(intervals[1]),
            ShaderValue.From(intervals[2]), ShaderValue.From(ray.Distance));
        var distance = graph.Call<ShaderFloat>("cloudCompactLength", Source, ShaderValue.From(ray.Origin), ShaderValue.From(ray.Direction),
            ShaderValue.From(ray.Distance), ShaderValue.From(minimum), ShaderValue.From(maximum), ShaderValue.From(begin),
            ShaderValue.From(intervals[0]), ShaderValue.From(intervals[1]), ShaderValue.From(intervals[2]));
        return new(Point(graph, ray.Origin, ray.Direction, begin), ray.Direction, distance);
    }

    /// <summary>Integrate cloud-only RGB transmission from an explicit world position toward the declared sun.
    /// The same finite Box, density, Coverage and Extinction are used as the view ray. Atmospheric transmission,
    /// solar energy, albedo, phase and camera do not participate. Four steps preserve the former self-shadow recipe.</summary>
    public static ShaderExpr<ShaderFloat3> SolarTransmittance(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat3> worldPosition, ShaderVolumetricCloudParameters parameters,
        VolumetricCloudDensityBuilder density, int sunSteps = SunSteps)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(density);
        if (sunSteps is not (4 or 8 or 16)) throw new RenderContractException("CLOUD_SUN_STEPS");
        RegisterTransport(graph);
        var sun = graph.Call<ShaderFloat3>("cloudSunDirection", Source, ShaderValue.From(parameters.SunDirection));
        var extinction = graph.Call<ShaderFloat3>("cloudExtinction", Source, ShaderValue.From(parameters.ExtinctionPerWorldUnit));
        var coverage = graph.Call<ShaderFloat>("cloudUnitScalar", Source, ShaderValue.From(parameters.Coverage));
        return IntegrateSolarTransmittance(graph, worldPosition, sun, extinction, coverage,
            parameters.LayerMinimum, parameters.LayerMaximum, density, sunSteps);
    }

    private static ShaderExpr<ShaderFloat3> IntegrateSolarTransmittance(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat3> position, ShaderExpr<ShaderFloat3> sun, ShaderExpr<ShaderFloat3> extinction,
        ShaderExpr<ShaderFloat> coverage, ShaderExpr<ShaderFloat3> minimum, ShaderExpr<ShaderFloat3> maximum,
        VolumetricCloudDensityBuilder density, int sunSteps)
    {
        var solarPath = ClipToLayer(graph, new(position, sun, graph.Constant(VolumeFogShader.MaximumDistance, Source)), minimum, maximum);
        var solarDelta = graph.Scale(solarPath.Distance, graph.Constant(1f / sunSteps, Source), Source);
        var solarDensityPath = graph.Constant(0f, Source);
        for (int j = 0; j < sunSteps; j++)
        {
            var sample = Point(graph, solarPath.Origin, sun, graph.Scale(solarDelta, graph.Constant(j + .5f, Source), Source));
            solarDensityPath = graph.Add(solarDensityPath, graph.Multiply(Density(graph, density(sample), coverage), solarDelta, Source), Source);
        }
        return graph.Call<ShaderFloat3>("cloudAttenuation", Source, ShaderValue.From(graph.Scale(extinction, solarDensityPath, Source)));
    }

    /// <summary>Linear HDR output RGB = input RGB * RGB transmission + RGB scattering; input alpha is retained.</summary>
    public static ShaderExpr<ShaderFloat4> Composite(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat4> color, ShaderVolumetricCloudResult result)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(result);
        Function(graph, "cloudComposite", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("scatter", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("transmission", ShaderValueType.Float3)],
            "(" + Finite("color") + "&&" + Finite("scatter") + "&&all(scatter>=0.0)&&" + Finite("transmission")
            + "&&all(transmission>=0.0)&&all(transmission<=1.0)?float4(color.rgb*transmission+scatter,color.a):float4(" + NaN + "))");
        return graph.Call<ShaderFloat4>("cloudComposite", Source, ShaderValue.From(color), ShaderValue.From(result.ScatteringRadiance), ShaderValue.From(result.Transmittance));
    }

    private static ShaderExpr<ShaderFloat> Density(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> density, ShaderExpr<ShaderFloat> coverage,
        bool sharedGuard = false)
        => graph.Multiply(graph.Call<ShaderFloat>(sharedGuard ? "cloudUnitScalar" : "cloudDensity", Source, ShaderValue.From(density)), coverage, Source);
    private static ShaderExpr<ShaderFloat3> Point(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> origin, ShaderExpr<ShaderFloat3> direction, ShaderExpr<ShaderFloat> distance)
        => graph.Call<ShaderFloat3>("cloudPoint", Source, ShaderValue.From(origin), ShaderValue.From(direction), ShaderValue.From(distance));
    private static void RegisterTransport(ShaderGraphBuilder graph, bool sharedGuards = false)
    {
        if (!sharedGuards) Function(graph, "cloudDistance", ShaderValueType.Float, ShaderSemantic.None, [new("value", ShaderValueType.Float)], "(" + Finite("value") + "&&value>=0.0&&value<=1000000.0?value:" + NaN + ")");
        Function(graph, "cloudPoint", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("distance", ShaderValueType.Float)],
            "(" + Finite("origin") + "&&" + Finite("direction") + "&&abs(dot(direction,direction)-1.0)<=0.0001"
            + "&&" + Finite("distance") + "&&distance>=0.0&&distance<=1000000.0&&" + Finite("origin+direction*distance")
            + "?origin+direction*distance:float3(" + NaN + "))");
        if (!sharedGuards) Function(graph, "cloudSunDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection, [new("value", ShaderValueType.Float3)],
            "(" + Finite("value") + "&&abs(dot(value,value)-1.0)<=0.0001?value:float3(" + NaN + "))");
        if (!sharedGuards) Function(graph, "cloudDensity", ShaderValueType.Float, ShaderSemantic.None, [new("value", ShaderValueType.Float)],
            "(" + Finite("value") + "&&value>=0.0&&value<=1.0?value:" + NaN + ")");
        Function(graph, "cloudUnitScalar", ShaderValueType.Float, ShaderSemantic.None, [new("value", ShaderValueType.Float)],
            "(" + Finite("value") + "&&value>=0.0&&value<=1.0?value:" + NaN + ")");
        Function(graph, "cloudUnitRgb", ShaderValueType.Float3, ShaderSemantic.None, [new("value", ShaderValueType.Float3)],
            "(" + Finite("value") + "&&all(value>=0.0)&&all(value<=1.0)?value:float3(" + NaN + "))");
        Function(graph, "cloudExtinction", ShaderValueType.Float3, ShaderSemantic.None, [new("value", ShaderValueType.Float3)],
            "(" + Finite("value") + "&&all(value>=0.0)&&all(value<=1000.0)?value:float3(" + NaN + "))");
        Function(graph, sharedGuards ? "cloudSharedGuardPhase" : "cloudPhase", ShaderValueType.Float, ShaderSemantic.None,
            [new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("sun", ShaderValueType.Float3, sharedGuards ? ShaderSemantic.None : ShaderSemantic.WorldDirection), new("anisotropy", ShaderValueType.Float)],
            "(" + Finite("direction") + "&&abs(dot(direction,direction)-1.0)<=0.0001"
            + "&&" + Finite("sun") + "&&abs(dot(sun,sun)-1.0)<=0.0001&&" + Finite("dot(direction,sun)")
            + "&&" + Finite("anisotropy") + "&&abs(anisotropy)<=0.95"
            + "?(1.0-anisotropy*anisotropy)/(12.566370614359172*pow(1.0+anisotropy*anisotropy-2.0*anisotropy*clamp(dot(direction,sun),-1.0,1.0),1.5)):" + NaN + ")");
        Function(graph, "cloudAttenuation", ShaderValueType.Float3, ShaderSemantic.None, [new("tau", ShaderValueType.Float3)],
            "(" + Finite("tau") + "&&all(tau>=0.0)?exp(-tau):float3(" + NaN + "))");
        Function(graph, "cloudOpacity", ShaderValueType.Float3, ShaderSemantic.None, [new("tau", ShaderValueType.Float3)],
            "(" + Finite("tau") + "&&all(tau>=0.0)?float3(" + Opacity("tau.x") + "," + Opacity("tau.y") + "," + Opacity("tau.z") + "):float3(" + NaN + "))");
    }
    private static string Opacity(string tau) => "(" + tau + "<0.001?" + tau + "*(1.0+" + tau + "*(-0.5+" + tau + "*(0.16666666666666667-" + tau + "*0.041666666666666667))):1.0-exp(-" + tau + "))";
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Function(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic, ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = Source });
}

public sealed record VolumetricCloudSample(Vector3 ScatteringRadiance, Vector3 Transmittance, float DistanceWorldUnits)
{
    public Vector4 Composite(Vector4 linearColor) => new(new Vector3(linearColor.X, linearColor.Y, linearColor.Z) * Transmittance + ScatteringRadiance, linearColor.W);
}

/// <summary>Separate trusted CPU midpoint reference. Custom CPU density/transmittance/ambient callbacks are explicit and are not inferred from Native Shader expressions.</summary>
public static class VolumetricCloudReference
{
    public static float AnalyticDensity(VolumetricCloudParameters medium, Vector3 position)
    {
        ArgumentNullException.ThrowIfNull(medium); medium.Validate();
        var q = (position - (medium.LayerMinimum + medium.LayerMaximum) * .5f) / ((medium.LayerMaximum - medium.LayerMinimum) * .5f);
        var detail = (position + medium.DensityOffset) * medium.DetailFrequency;
        return Math.Clamp((1f - q.LengthSquared()) * 2f, 0f, 1f)
            * (.65f + .35f * MathF.Sin(detail.X) * MathF.Sin(detail.Y * 1.31f) * MathF.Sin(detail.Z * .83f));
    }
    /// <summary>Preserve the original CLR reference signature for already compiled clients, with all arguments explicit.</summary>
    public static VolumetricCloudSample Evaluate(VolumetricCloudParameters medium, Vector3 origin, Vector3 direction,
        float distance, int steps, Func<Vector3, float>? density,
        Func<Vector3, Vector3>? solarTransmission, Func<Vector3, float>? worldShadow)
        => Evaluate(medium, origin, direction, distance, steps, density, solarTransmission, worldShadow, null);

    public static VolumetricCloudSample Evaluate(VolumetricCloudParameters medium, Vector3 origin, Vector3 direction,
        float distance, int steps = VolumetricCloudShader.MinimumSteps, Func<Vector3, float>? density = null,
        Func<Vector3, Vector3>? solarTransmission = null, Func<Vector3, float>? worldShadow = null,
        Func<Vector3, Vector3>? ambientRadiance = null)
    {
        ArgumentNullException.ThrowIfNull(medium); medium.Validate(); VolumetricCloudShader.ValidateSteps(steps);
        if (!VolumetricCloudParameters.Finite(origin) || !VolumetricCloudParameters.Finite(direction) || MathF.Abs(direction.LengthSquared() - 1f) > .0001f
            || !float.IsFinite(distance) || distance is < 0f or > VolumeFogShader.MaximumDistance) throw new RenderContractException("CLOUD_REFERENCE_RAY");
        density ??= p => AnalyticDensity(medium, p);
        float Density(Vector3 p)
        { float value = density(p); if (!float.IsFinite(value) || value is < 0f or > 1f) throw new RenderContractException("CLOUD_REFERENCE_DENSITY"); return value * medium.Coverage; }
        var range = Clip(origin, direction, distance, medium.LayerMinimum, medium.LayerMaximum);
        var start = origin + direction * range.Begin; float delta = range.Distance / steps;
        float g = medium.Anisotropy, cosine = Math.Clamp(Vector3.Dot(direction, medium.SunDirection), -1f, 1f);
        float phase = (1f - g * g) / (4f * MathF.PI * MathF.Pow(1f + g * g - 2f * g * cosine, 1.5f));
        var scatter = Vector3.Zero; var transmittance = Vector3.One;
        for (int i = 0; i < steps; i++)
        {
            var position = start + direction * ((i + .5f) * delta);
            float rho = Density(position);
            var solar = Clip(position, medium.SunDirection, VolumeFogShader.MaximumDistance, medium.LayerMinimum, medium.LayerMaximum);
            float sunDelta = solar.Distance / VolumetricCloudShader.SunSteps, opticalLength = 0f;
            for (int j = 0; j < VolumetricCloudShader.SunSteps; j++)
                opticalLength += Density(position + medium.SunDirection * (solar.Begin + (j + .5f) * sunDelta)) * sunDelta;
            var air = solarTransmission?.Invoke(position) ?? Vector3.One;
            float visibility = worldShadow?.Invoke(position) ?? 1f;
            if (!VolumetricCloudParameters.Positive(air) || air.X > 1f || air.Y > 1f || air.Z > 1f || !float.IsFinite(visibility) || visibility is < 0f or > 1f)
                throw new RenderContractException("CLOUD_REFERENCE_LIGHT");
            var illumination = medium.SolarIrradiance * medium.SingleScatteringAlbedo * Exp(-medium.ExtinctionPerWorldUnit * opticalLength) * air * (phase * visibility);
            if (ambientRadiance is not null)
            {
                var ambient = ambientRadiance(position);
                if (!VolumetricCloudParameters.Positive(ambient)) throw new RenderContractException("CLOUD_REFERENCE_SOURCE");
                illumination += medium.SingleScatteringAlbedo * ambient;
            }
            var tau = medium.ExtinctionPerWorldUnit * (rho * delta);
            scatter += transmittance * new Vector3(Opacity(tau.X), Opacity(tau.Y), Opacity(tau.Z)) * illumination;
            transmittance *= Exp(-tau);
        }
        if (!VolumetricCloudParameters.Positive(scatter) || !VolumetricCloudParameters.Positive(transmittance)) throw new RenderContractException("CLOUD_REFERENCE_NONFINITE");
        return new(scatter, transmittance, range.Distance);
    }
    private static (float Begin, float Distance) Clip(Vector3 origin, Vector3 direction, float distance, Vector3 minimum, Vector3 maximum)
    {
        float begin = 0f, end = distance;
        for (int i = 0; i < 3; i++)
        {
            float o = Component(origin, i), d = Component(direction, i), lo = Component(minimum, i), hi = Component(maximum, i);
            if (d == 0f) { if (o < lo || o > hi) return (distance, 0f); continue; }
            float a = Math.Clamp((lo - o) / d, -VolumeFogShader.MaximumDistance, VolumeFogShader.MaximumDistance);
            float b = Math.Clamp((hi - o) / d, -VolumeFogShader.MaximumDistance, VolumeFogShader.MaximumDistance);
            begin = MathF.Max(begin, MathF.Min(a, b)); end = MathF.Min(end, MathF.Max(a, b));
        }
        begin = MathF.Min(begin, distance); return (begin, MathF.Max(end - begin, 0f));
    }
    private static float Component(Vector3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;
    private static Vector3 Exp(Vector3 v) => new(MathF.Exp(v.X), MathF.Exp(v.Y), MathF.Exp(v.Z));
    private static float Opacity(float tau) => tau < .001f ? tau * (1f + tau * (-.5f + tau * (1f / 6f - tau / 24f))) : 1f - MathF.Exp(-tau);
}
