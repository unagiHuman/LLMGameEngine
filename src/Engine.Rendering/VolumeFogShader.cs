using System.Numerics;

namespace Engine.Rendering;

/// <summary>A single View ray beginning on an explicit device-depth plane. Distance is measured in world units.</summary>
public sealed record ShaderVolumeFogRay(ShaderExpr<ShaderFloat3> Origin, ShaderExpr<ShaderFloat3> Direction,
    ShaderExpr<ShaderFloat> Distance);

/// <summary>A midpoint on a finite ray; the direction points from the camera into the Scene.</summary>
public sealed record ShaderVolumeFogPoint(ShaderExpr<ShaderFloat3> WorldPosition, ShaderExpr<ShaderFloat3> RayDirection,
    ShaderExpr<ShaderFloat> Distance, int StepIndex, int StepCount);

/// <summary>
/// Extinction is nonnegative inverse world distance. ScatteringRadiance is nonnegative linear HDR
/// albedo * incident radiance * phase, so the source per distance is Extinction * ScatteringRadiance.
/// A zero radiance gives pure absorption; zero extinction gives no scattering or absorption.
/// </summary>
public sealed record ShaderVolumeFogSample(ShaderExpr<ShaderFloat> Extinction, ShaderExpr<ShaderFloat3> ScatteringRadiance);

/// <summary>Integrated linear HDR scattering and scalar transmission, plus a numerical float4(RGB scattering, transmission).</summary>
public sealed record ShaderVolumeFogResult(ShaderExpr<ShaderFloat3> ScatteringRadiance,
    ShaderExpr<ShaderFloat> Transmission, ShaderExpr<ShaderFloat4> Record);

/// <summary>A build-time callback. It creates pure expressions; it does not run once per GPU sample in the CLR.</summary>
public delegate ShaderVolumeFogSample VolumeFogSampleBuilder(ShaderVolumeFogPoint point);

/// <summary>
/// Single-scattering integration using public View and typed Shader expressions, including explicit midpoint Shadow visibility.
/// Steps are expanded while building C#; resources, synchronization and execution stay in the owning Pass.
/// </summary>
public static class VolumeFogShader
{
    public const int MinimumSteps = 8;
    public const int MaximumSteps = 16;
    public const float MaximumDistance = 1_000_000f;
    private const string NaN = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<VolumeFogShader>", Symbol: "VolumeFogShader");

    /// <summary>
    /// Start at the per-pixel position of startDeviceDepth in [0,1). Foreground ends at the same-UV
    /// Depth; clear Depth 1 ends at maxDistance. The origin also remains per pixel for orthographic Views.
    /// A foreground in front of the start plane has zero length. Unsupported/invalid rays remain diagnostic NaNs.
    /// </summary>
    public static ShaderVolumeFogRay Ray(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat2> uv,
        ShaderExpr<ShaderFloat> deviceDepth, ShaderExpr<ShaderFloat> startDeviceDepth, ShaderExpr<ShaderFloat> maxDistance)
    {
        ArgumentNullException.ThrowIfNull(graph);
        var start = RenderViewShader.Reconstruct(graph, uv, startDeviceDepth, Source);
        var end = RenderViewShader.Reconstruct(graph, uv, deviceDepth, Source);
        var direction = RenderViewShader.IncidentDirection(graph, start.WorldPosition, Source);
        Function(graph, "volumeFogRayLength", ShaderValueType.Float, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("depth", ShaderValueType.Float), new("startDepth", ShaderValueType.Float),
             new("maximum", ShaderValueType.Float), new("startValid", ShaderValueType.Bool), new("endValid", ShaderValueType.Bool),
             new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("end", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "(" + Finite("uv") + "&&all(uv>=0.0)&&all(uv<=1.0)&&" + Finite("depth") + "&&depth>=0.0&&depth<=1.0"
            + "&&" + Finite("startDepth") + "&&startDepth>=0.0&&startDepth<1.0&&" + Finite("maximum") + "&&maximum>0.0&&maximum<=1000000.0"
            + "&&startValid&&" + Finite("origin") + "&&" + Finite("direction") + "&&dot(direction,direction)>0.5"
            + "?(depth==1.0?maximum:(endValid&&" + Finite("end") + "&&" + Finite("dot(end-origin,direction)")
            + "?(depth<=startDepth?0.0:(dot(end-origin,direction)>=0.0?min(dot(end-origin,direction),maximum):" + NaN + ")):" + NaN + ")):" + NaN + ")");
        var length = graph.Call<ShaderFloat>("volumeFogRayLength", Source, ShaderValue.From(uv), ShaderValue.From(deviceDepth),
            ShaderValue.From(startDeviceDepth), ShaderValue.From(maxDistance), ShaderValue.From(start.Valid), ShaderValue.From(end.Valid),
            ShaderValue.From(start.WorldPosition), ShaderValue.From(end.WorldPosition), ShaderValue.From(direction));
        return new(start.WorldPosition, direction, length);
    }

    /// <summary>
    /// Explicitly convert a numerical RGB Uniform or data expression to nonnegative linear HDR radiance.
    /// This is useful because the ordinary Compute ABI requires numerical Uniform semantics.
    /// </summary>
    public static ShaderExpr<ShaderFloat3> LinearRadiance(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> numericRgb)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Function(graph, "volumeFogLinearRadiance", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("value", ShaderValueType.Float3)],
            "(" + Finite("value") + "&&all(value>=0.0)?value:float3(" + NaN + "))");
        return graph.Call<ShaderFloat3>("volumeFogLinearRadiance", Source, ShaderValue.From(numericRgb));
    }

    /// <summary>Exponential height density, constant below baseHeight and decreasing above it. Values must be finite and nonnegative.</summary>
    public static ShaderExpr<ShaderFloat> HeightExtinction(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> worldPosition,
        ShaderExpr<ShaderFloat> baseExtinction, ShaderExpr<ShaderFloat> baseHeight, ShaderExpr<ShaderFloat> heightFalloff)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Function(graph, "volumeFogHeightExtinction", ShaderValueType.Float, ShaderSemantic.None,
            [new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("density", ShaderValueType.Float),
             new("height", ShaderValueType.Float), new("falloff", ShaderValueType.Float)],
            "(" + Finite("position") + "&&" + Finite("density") + "&&density>=0.0&&" + Finite("height")
            + "&&" + Finite("falloff") + "&&falloff>=0.0&&" + Finite("position.y-height")
            + "&&" + Finite("max(position.y-height,0.0)*falloff")
            + "?density*exp(-max(position.y-height,0.0)*falloff):" + NaN + ")");
        return graph.Call<ShaderFloat>("volumeFogHeightExtinction", Source, ShaderValue.From(worldPosition),
            ShaderValue.From(baseExtinction), ShaderValue.From(baseHeight), ShaderValue.From(heightFalloff));
    }

    /// <summary>A world-space box density. The box and extinction are explicit author expressions; no Scene lookup is implicit.</summary>
    public static ShaderExpr<ShaderFloat> BoxExtinction(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> worldPosition,
        ShaderExpr<ShaderFloat3> minimum, ShaderExpr<ShaderFloat3> maximum, ShaderExpr<ShaderFloat> extinction)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Function(graph, "volumeFogBoxExtinction", ShaderValueType.Float, ShaderSemantic.None,
            [new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("minimum", ShaderValueType.Float3, ShaderSemantic.WorldPosition),
             new("maximum", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("density", ShaderValueType.Float)],
            "(" + Finite("position") + "&&" + Finite("minimum") + "&&" + Finite("maximum")
            + "&&all(minimum<=maximum)&&" + Finite("density") + "&&density>=0.0"
            + "?(all(position>=minimum)&&all(position<=maximum)?density:0.0):" + NaN + ")");
        return graph.Call<ShaderFloat>("volumeFogBoxExtinction", Source, ShaderValue.From(worldPosition), ShaderValue.From(minimum),
            ShaderValue.From(maximum), ShaderValue.From(extinction));
    }

    /// <summary>
    /// Midpoint sample each of 8 or 16 segments. Within a segment, extinction and source radiance are
    /// treated as constant and integrated analytically. The opacity expression preserves small optical depth.
    /// Callback expressions share the same graph and may use declared resources or numerical Uniforms.
    /// </summary>
    public static ShaderVolumeFogResult Integrate(ShaderGraphBuilder graph, ShaderVolumeFogRay ray,
        VolumeFogSampleBuilder sample, int steps = MinimumSteps)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(ray); ArgumentNullException.ThrowIfNull(sample);
        ValidateSteps(steps);
        Function(graph, "volumeFogDistance", ShaderValueType.Float, ShaderSemantic.None,
            [new("value", ShaderValueType.Float)], "(" + Finite("value") + "&&value>=0.0&&value<=1000000.0?value:" + NaN + ")");
        Function(graph, "volumeFogPoint", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("origin", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("direction", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("distance", ShaderValueType.Float)], "origin+direction*distance");
        Function(graph, "volumeFogExtinction", ShaderValueType.Float, ShaderSemantic.None,
            [new("value", ShaderValueType.Float)], "(" + Finite("value") + "&&value>=0.0?value:" + NaN + ")");
        Function(graph, "volumeFogRadiance", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("value", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "(" + Finite("value") + "&&all(value>=0.0)?value:float3(" + NaN + "))");
        Function(graph, "volumeFogStepOpacity", ShaderValueType.Float, ShaderSemantic.None,
            [new("tau", ShaderValueType.Float)],
            "(" + Finite("tau") + "&&tau>=0.0?(tau<0.001?tau*(1.0+tau*(-0.5+tau*(0.16666666666666667-tau*0.041666666666666667))):1.0-exp(-tau)):" + NaN + ")");
        Function(graph, "volumeFogAttenuation", ShaderValueType.Float, ShaderSemantic.None,
            [new("tau", ShaderValueType.Float)], "(" + Finite("tau") + "&&tau>=0.0?exp(-tau):" + NaN + ")");
        Function(graph, "volumeFogRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("radiance", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("transmission", ShaderValueType.Float)],
            "(" + Finite("radiance") + "&&all(radiance>=0.0)&&" + Finite("transmission")
            + "&&transmission>=0.0&&transmission<=1.0?float4(radiance,transmission):float4(" + NaN + "))");

        var checkedDistance = graph.Call<ShaderFloat>("volumeFogDistance", Source, ShaderValue.From(ray.Distance));
        var stepLength = graph.Scale(checkedDistance, graph.Constant(1f / steps, Source), Source);
        var scattering = graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor, Source);
        var transmission = graph.Constant(1f, Source);
        for (int i = 0; i < steps; i++)
        {
            var distance = graph.Scale(stepLength, graph.Constant(i + .5f, Source), Source);
            var position = graph.Call<ShaderFloat3>("volumeFogPoint", Source, ShaderValue.From(ray.Origin),
                ShaderValue.From(ray.Direction), ShaderValue.From(distance));
            var medium = sample(new(position, ray.Direction, distance, i, steps))
                ?? throw new RenderContractException("VOLUME_FOG_SAMPLE_REQUIRED");
            var extinction = graph.Call<ShaderFloat>("volumeFogExtinction", Source, ShaderValue.From(medium.Extinction));
            var radiance = graph.Call<ShaderFloat3>("volumeFogRadiance", Source, ShaderValue.From(medium.ScatteringRadiance));
            var tau = graph.Multiply(extinction, stepLength, Source);
            var opacity = graph.Call<ShaderFloat>("volumeFogStepOpacity", Source, ShaderValue.From(tau));
            var attenuation = graph.Call<ShaderFloat>("volumeFogAttenuation", Source, ShaderValue.From(tau));
            scattering = graph.Add(scattering, graph.Scale(radiance, graph.Multiply(transmission, opacity, Source), Source), Source);
            transmission = graph.Multiply(transmission, attenuation, Source);
        }
        var record = graph.Call<ShaderFloat4>("volumeFogRecord", Source, ShaderValue.From(scattering), ShaderValue.From(transmission));
        return new(scattering, transmission, record);
    }

    /// <summary>Linear HDR composition: output RGB = input RGB * transmission + scattering. Input alpha is retained.</summary>
    public static ShaderExpr<ShaderFloat4> Composite(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat4> color,
        ShaderExpr<ShaderFloat4> numericalRecord)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Function(graph, "volumeFogComposite", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("fog", ShaderValueType.Float4)],
            "(" + Finite("color") + "&&" + Finite("fog") + "&&all(fog.rgb>=0.0)&&fog.w>=0.0&&fog.w<=1.0"
            + "?float4(color.rgb*fog.w+fog.rgb,color.a):float4(" + NaN + "))");
        return graph.Call<ShaderFloat4>("volumeFogComposite", Source, ShaderValue.From(color), ShaderValue.From(numericalRecord));
    }

    public static void ValidateSteps(int steps)
    { if (steps is not (MinimumSteps or MaximumSteps)) throw new RenderContractException("VOLUME_FOG_STEPS"); }

    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Function(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = Source });
}
