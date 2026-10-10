using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed record AtmosphereSkyComposition(RenderColor Output, RenderShaderDefinition Shader, string AtmosphereSourceHash,
    string SkyContentSha256);

/// <summary>Public Color Pass background sampling from an owned linear HDR atmosphere Cube and a separately resolved solar disc.</summary>
public static class AtmosphereSkyAuthoring
{
    /// <summary>Opt-in display-disc recipe. The same source Sun supplies direction and attenuated irradiance;
    /// only its apparent size, normalized limb darkening and pixel edge filtering are changed.</summary>
    public static AtmosphereSkyComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source, RenderColor input,
        string prefix, AtmosphereSky sky, AtmosphereSolarDiscSettings solarDisc)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(sky);
        ArgumentNullException.ThrowIfNull(solarDisc); solarDisc.Validate();
        if (prefix is not { Length: > 0 and <= 28 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("ATMOSPHERE_PREFIX");
        if (source.Color.Owner != composer.Resources || source.Depth.Owner != composer.Resources || input.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (input.ColorSpace != ShaderSemantic.LinearColor || source.Color.ColorSpace != ShaderSemantic.LinearColor)
            throw new RenderContractException("COLOR_PLAN_SPACE");
        var shader = new RenderShaderBuilder(RenderShaderKind.Color); var graph = shader.Graph;
        var uv = graph.Input<ShaderFloat2>("uv");
        var color = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var depth = graph.SampleDepth(shader.Depth("atmosphereDepth", source.Depth), uv);
        var point = RenderViewShader.Reconstruct(graph, uv, graph.Constant(0f));
        var direction = RenderViewShader.IncidentDirection(graph, point.WorldPosition);
        ShaderExpr<ShaderFloat>? footprint = null;
        if (solarDisc.PixelEdgeFiltering)
        {
            var texel = RenderViewShader.TexelSize(graph);
            var xUv = graph.Add(uv, graph.Multiply(texel, graph.Constant(new Vector2(1, 0))));
            var yUv = graph.Add(uv, graph.Multiply(texel, graph.Constant(new Vector2(0, 1))));
            var xPoint = RenderViewShader.Reconstruct(graph, xUv, graph.Constant(0f));
            var yPoint = RenderViewShader.Reconstruct(graph, yUv, graph.Constant(0f));
            var xRay = RenderViewShader.IncidentDirection(graph, xPoint.WorldPosition);
            var yRay = RenderViewShader.IncidentDirection(graph, yPoint.WorldPosition);
            graph.EnsureNative(new("atmosphereSolarPixelChord", ShaderValueType.Float, ShaderSemantic.None,
                [new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                    new("xRay", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                    new("yRay", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
                "0.5*(length(xRay-ray)+length(yRay-ray))", [ShaderStage.Compute, ShaderStage.Fragment], ["float32"])
                { Source = new("<AtmosphereSkyAuthoring>", Symbol: "SolarPixelChordFootprint") });
            footprint = graph.Call<ShaderFloat>("atmosphereSolarPixelChord", null,
                ShaderValue.From(direction), ShaderValue.From(xRay), ShaderValue.From(yRay));
        }
        var background = graph.Rgb(graph.SampleCube(shader.Cube("atmosphereSky", sky.Radiance), direction, graph.Constant(0f)));
        var solar = SolarDisc(graph, direction, sky.Model, solarDisc, footprint);
        var result = graph.Select(graph.Less(depth, graph.Constant(1f)), color,
            graph.Compose(graph.Add(background, solar), graph.Constant(1f)));
        var definition = shader.Build("atmosphereSkyColor", result);
        return new(composer.Color(prefix + "-sky", input, definition), definition, sky.SourceHash, sky.Radiance.ContentSha256);
    }

    public static AtmosphereSkyComposition Build(RenderAuthoringComposer composer, IRenderScreenOutputs source, RenderColor input,
        string prefix, AtmosphereSky sky)
    {
        ArgumentNullException.ThrowIfNull(composer); ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(input); ArgumentNullException.ThrowIfNull(sky);
        if (prefix is not { Length: > 0 and <= 28 } || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            throw new RenderContractException("ATMOSPHERE_PREFIX");
        if (source.Color.Owner != composer.Resources || source.Depth.Owner != composer.Resources || input.Owner != composer.Resources)
            throw new RenderContractException("COLOR_PLAN_OWNER");
        if (input.ColorSpace != ShaderSemantic.LinearColor || source.Color.ColorSpace != ShaderSemantic.LinearColor)
            throw new RenderContractException("COLOR_PLAN_SPACE");
        var shader = new RenderShaderBuilder(RenderShaderKind.Color); var graph = shader.Graph;
        var uv = graph.Input<ShaderFloat2>("uv");
        var color = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var depth = graph.SampleDepth(shader.Depth("atmosphereDepth", source.Depth), uv);
        var point = RenderViewShader.Reconstruct(graph, uv, graph.Constant(0f));
        var direction = RenderViewShader.IncidentDirection(graph, point.WorldPosition);
        var background = graph.Rgb(graph.SampleCube(shader.Cube("atmosphereSky", sky.Radiance), direction, graph.Constant(0f)));
        var solar = SolarDisc(graph, direction, sky.Model);
        var result = graph.Select(graph.Less(depth, graph.Constant(1f)), color,
            graph.Compose(graph.Add(background, solar), graph.Constant(1f)));
        var definition = shader.Build("atmosphereSkyColor", result);
        return new(composer.Color(prefix + "-sky", input, definition), definition, sky.SourceHash, sky.Radiance.ContentSha256);
    }

    /// <summary>Uniform solar disc radiance from beam-normal irradiance divided by its projected solid angle. No empirical halo is added.</summary>
    public static ShaderExpr<ShaderFloat3> SolarDisc(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> direction, AtmosphereModel model)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(model);
        float radius = model.Parameters.SolarAngularRadiusRadians;
        var solarRadiance = model.DirectSunIrradiance / (MathF.PI * MathF.Pow(MathF.Sin(radius), 2f));
        var solarDirection = graph.Constant(model.Parameters.SunDirection, ShaderSemantic.WorldDirection);
        var alignment = graph.Dot(direction, solarDirection);
        // The phase function already produces the circumsolar aureole. Keep the finite disc separate from the IBL Cube.
        return graph.Select(graph.Less(alignment, graph.Constant(MathF.Cos(radius))),
            graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor), graph.Constant(solarRadiance, ShaderSemantic.LinearColor));
    }

    /// <summary>Display the source Sun with an optional apparent diameter and normalized limb darkening.
    /// Direction must be a finite unit WorldDirection. Filtering requires the full nonnegative pixel chord footprint;
    /// a chord is the distance between unit rays, not an angle in degrees or radians. The edge filter is an approximate
    /// angular-plane pixel reconstruction, not exact subpixel integration. Its uniform-disc area is normalized and
    /// unresolved limb darkening approaches its projected mean to avoid tiny-disc brightness blowup.
    /// Zero footprint uses a small numerical floor.</summary>
    public static ShaderExpr<ShaderFloat3> SolarDisc(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> direction,
        AtmosphereModel model, AtmosphereSolarDiscSettings settings, ShaderExpr<ShaderFloat>? pixelChordFootprint = null)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(settings); settings.Validate();
        if (settings.PixelEdgeFiltering && pixelChordFootprint is null)
            throw new RenderContractException("ATMOSPHERE_SOLAR_FOOTPRINT_REQUIRED");
        float radius = settings.ApparentAngularDiameterDegrees is { } diameter
            ? diameter * (MathF.PI / 360f) : model.Parameters.SolarAngularRadiusRadians;
        float sine = MathF.Sin(radius), sineSquared = sine * sine;
        var radiance = graph.Constant(model.DirectSunIrradiance / (MathF.PI * sineSquared), ShaderSemantic.LinearColor);
        var sun = graph.Constant(model.Parameters.SunDirection, ShaderSemantic.WorldDirection);
        var shape = graph.Constant(new Vector4(2f * MathF.Sin(radius * .5f), sineSquared,
            settings.LimbDarkening, 1f - settings.LimbDarkening / 3f));
        const string delta = "(ray-sun)", square = "dot((ray-sun),(ray-sun))";
        const string projected = "saturate((" + square + ")*(1.0-0.25*(" + square + "))/shape.y)";
        const string coverage = "(filter?saturate(0.5+(shape.x-length(" + delta + "))/max(footprint,0.0000001)):(length(" + delta + ")<=shape.x?1.0:0.0))";
        const string limb = "(1.0-shape.z+shape.z*sqrt(max(0.0,1.0-(" + projected + "))))/shape.w";
        const string width = "max(footprint,0.0000001)";
        // The radial linear edge ramp has integral pi*(r*r+w*w/12) when r>=w/2,
        // or pi*(r+w/2)^3/(3*w) otherwise. Normalize to pi*r*r in the chord plane.
        const string area = "(2.0*shape.x>=(" + width + ")?shape.x*shape.x/(shape.x*shape.x+(" + width + ")*(" + width + ")/12.0)"
            + ":3.0*(" + width + ")*shape.x*shape.x/pow(shape.x+0.5*(" + width + "),3.0))";
        const string shapeWeight = "(1.0+((" + limb + ")-1.0)*(filter?saturate(2.0*shape.x/(" + width + ")-1.0):1.0))";
        const string valid = "all((asuint(ray)&2139095040)!=2139095040)&&abs(dot(ray,ray)-1.0)<=0.00001"
            + "&&(asuint(footprint)&2139095040)!=2139095040&&footprint>=0.0&&footprint<=4.0";
        ShaderNativeParameter[] parameters =
            [new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("shape", ShaderValueType.Float4), new("footprint", ShaderValueType.Float), new("filter", ShaderValueType.Bool)];
        // Separate shallow declarations retain the pure-expression sandbox's existing 64-parenthesis bound.
        graph.EnsureNative(new("atmosphereSolarDisplayCoverage", ShaderValueType.Float, ShaderSemantic.None,
            parameters, "(" + valid + "?(" + coverage + ")*(filter?(" + area + "):1.0):asfloat(2143289344))",
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"])
            { Source = new("<AtmosphereSkyAuthoring>", Symbol: "SolarDiscCoverage") });
        graph.EnsureNative(new("atmosphereSolarDisplayLimb", ShaderValueType.Float, ShaderSemantic.None,
            parameters, shapeWeight,
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"])
            { Source = new("<AtmosphereSkyAuthoring>", Symbol: "SolarDiscLimb") });
        ShaderValue[] arguments = [ShaderValue.From(direction), ShaderValue.From(sun), ShaderValue.From(shape),
            ShaderValue.From(settings.PixelEdgeFiltering ? pixelChordFootprint!.Value : graph.Constant(0f)),
            ShaderValue.From(graph.Constant(settings.PixelEdgeFiltering))];
        var resolvedCoverage = graph.Call<ShaderFloat>("atmosphereSolarDisplayCoverage", null, arguments);
        var resolvedLimb = graph.Call<ShaderFloat>("atmosphereSolarDisplayLimb", null, arguments);
        var disc = graph.Scale(radiance, graph.Multiply(resolvedCoverage, resolvedLimb));
        if (settings.FlareAngularDiameterDegrees == 0f || settings.FlareMultiplier == 0f) return disc;
        // This explicitly authored display glow adds energy. It is neither atmosphere multiple scattering
        // nor the energy-normalized finite solar disc, and it remains excluded from the IBL Cube.
        float flareRadius = settings.FlareAngularDiameterDegrees * (MathF.PI / 360f);
        graph.EnsureNative(new("atmosphereSolarArtisticFlare", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("sun", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
                new("peak", ShaderValueType.Float3, ShaderSemantic.LinearColor),
                new("radius", ShaderValueType.Float), new("falloff", ShaderValueType.Float)],
            "peak*pow(saturate(1.0-length(ray-sun)/radius),falloff)",
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"])
            { Source = new("<AtmosphereSkyAuthoring>", Symbol: "SolarDiscArtisticFlare") });
        var flare = graph.Call<ShaderFloat3>("atmosphereSolarArtisticFlare", null,
            ShaderValue.From(direction), ShaderValue.From(sun),
            ShaderValue.From(graph.Constant(model.DirectSunIrradiance * settings.FlareMultiplier, ShaderSemantic.LinearColor)),
            ShaderValue.From(graph.Constant(2f * MathF.Sin(flareRadius * .5f))),
            ShaderValue.From(graph.Constant(settings.FlareFalloff)));
        return graph.Add(disc, flare);
    }
}
