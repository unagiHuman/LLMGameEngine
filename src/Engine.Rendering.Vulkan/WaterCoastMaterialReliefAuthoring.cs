using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Authored height from current transported coverage and mean age. This does not integrate
/// foam volume or expose a continuous time derivative of the discrete Coast state.</summary>
public sealed record WaterCoastMaterialReliefOptions
{
    public float MaximumHeight { get; init; } = .035f;
    public float AgeFadeStartSeconds { get; init; } = 1.5f;
    public float AgeFadeEndSeconds { get; init; } = 8;
    public void Validate()
    {
        if (!float.IsFinite(MaximumHeight) || MaximumHeight is < 0 or > 1
            || !float.IsFinite(AgeFadeStartSeconds) || AgeFadeStartSeconds < 0
            || !float.IsFinite(AgeFadeEndSeconds) || AgeFadeEndSeconds <= AgeFadeStartSeconds
            || AgeFadeEndSeconds > 86400 || AgeFadeEndSeconds - AgeFadeStartSeconds < .0001f)
            throw new RenderContractException("WATER_COAST_MATERIAL_RELIEF_OPTIONS");
    }
}

/// <summary>Height in world units and its spatial derivative in the declared world axes.
/// The current retained field is sample-and-hold during a rendered frame. No temporal rate is returned.</summary>
public sealed record ShaderWaterCoastMaterialReliefSample(ShaderExpr<ShaderFloat> Height,
    ShaderExpr<ShaderFloat3> WorldGradient);

public static partial class WaterFoamAuthoring
{
    private static readonly ShaderSourceSpan ReliefSource = new("<WaterCoastMaterialReliefAuthoring>");
    private static void ReliefNative(ShaderGraphBuilder g, string name, ShaderValueType result,
        ShaderNativeParameter[] parameters, string expression)
        => g.EnsureNative(new(name, result, ShaderSemantic.None, parameters, expression,
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"])
        { Source = ReliefSource with { Symbol = name } });

    /// <summary>Read current 2R-by-R Coast/material state with eight numerical taps and four Native declarations.
    /// h=MaximumHeight*coverage*(1-smoothstep(AgeFadeStart,AgeFadeEnd,meanAge)). Spatial derivatives use
    /// the same bilinear coverage and coverage-weighted age quotient. The clamped first/last texel centre
    /// has zero derivative along each clamped direction; an interior knot selects the forward cell.
    /// Clear-domain exterior and expired/empty coverage return zero. Corrupt metadata/moments remain an
    /// invalid sentinel, including outside the domain. Four valid records must share one completed clock;
    /// expectedClock additionally requires that epoch to match the caller's current frame. Cold records are zero.
    /// Compose the Coast producer before this reader. This method allocates no Pass, Buffer or History.</summary>
    public static ShaderWaterCoastMaterialReliefSample SampleMaterialRelief(RenderShaderBuilder shader,
        WaterCoastMaterialComposition composition, ShaderExpr<ShaderFloat3> worldPosition,
        WaterCoastMaterialReliefOptions? reliefOptions = null, ShaderExpr<ShaderFloat>? expectedClock = null,
        string bindingName = "waterCoastMaterialRelief")
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(composition);
        return SampleMaterialRelief(shader, composition.Field, worldPosition, composition.Options,
            reliefOptions, expectedClock, bindingName);
    }

    /// <summary>Same relief contract over a caller-authored retained Coast/material atlas. Its metadata,
    /// moments, completed epoch, plane and ownership must obey materialOptions. This entrance makes
    /// current-state relief available without requiring the built-in transport producer.</summary>
    public static ShaderWaterCoastMaterialReliefSample SampleMaterialRelief(RenderShaderBuilder shader,
        RenderStorageBuffer field, ShaderExpr<ShaderFloat3> worldPosition, WaterCoastMaterialOptions materialOptions,
        WaterCoastMaterialReliefOptions? reliefOptions = null, ShaderExpr<ShaderFloat>? expectedClock = null,
        string bindingName = "waterCoastMaterialRelief")
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(field); ArgumentNullException.ThrowIfNull(materialOptions);
        reliefOptions ??= new(); reliefOptions.Validate(); materialOptions.Validate();
        if (shader.Kind is not (RenderShaderKind.Compute or RenderShaderKind.Color))
            throw new RenderContractException("WATER_COAST_MATERIAL_RELIEF_SHADER_KIND");
        var g = shader.Graph;
        if (!ReferenceEquals(worldPosition.Builder, g) || worldPosition.Semantic != ShaderSemantic.WorldPosition)
            throw new RenderContractException("WATER_COAST_MATERIAL_WORLD");
        if (expectedClock is { } clock && (!ReferenceEquals(clock.Builder, g) || clock.Semantic != ShaderSemantic.None
            || g.Node(clock.NodeId).Type != ShaderValueType.Float))
            throw new RenderContractException("WATER_COAST_MATERIAL_RELIEF_CLOCK");
        if (expectedClock is { } literal && g.Node(literal.NodeId) is { Operation: ShaderOperation.Constant } clockNode
            && clockNode.Values.Any(value => !float.IsFinite(value) || MathF.Abs(value) > 86400))
            throw new RenderContractException("WATER_COAST_MATERIAL_RELIEF_CLOCK");

        var options = materialOptions; var foam = options.Coast.Foam; int n = foam.Resolution;
        if (field.Extent != new RenderBufferExtent(2 * n, n) || field.Format != RenderBufferFormat.Rgba32Float
            || field.Lifetime != RenderResourceLifetime.Retained)
            throw new RenderContractException("WATER_COAST_MATERIAL_FIELD");
        var bindings = MaterialBindings.GetOrCreateValue(shader);
        if (bindings.Values.Any(value => !ReferenceEquals(value.Field.Owner, field.Owner)))
            throw new RenderContractException("WATER_COAST_MATERIAL_FIELD");
        ShaderSampled2D resource;
        if (bindings.TryGetValue(bindingName, out var prior))
        {
            if (!ReferenceEquals(prior.Field, field)) throw new RenderContractException("WATER_COAST_MATERIAL_BINDING_CONFLICT");
            resource = prior.Resource;
        }
        else
        {
            resource = shader.Buffer(bindingName, field, TextureFilter.Linear, TextureAddress.Clamp);
            bindings.Add(bindingName, new(field, resource));
        }
        // Typed projection avoids an additional Native WorldUv declaration in Geometry's bounded graph.
        var u = g.Scale(g.Subtract(g.Dot(worldPosition, g.Constant(foam.AxisU)),
            g.Constant(Vector3.Dot(foam.Origin, foam.AxisU))), g.Constant(1f / foam.Size.X));
        var v = g.Scale(g.Subtract(g.Dot(worldPosition, g.Constant(foam.AxisV)),
            g.Constant(Vector3.Dot(foam.Origin, foam.AxisV))), g.Constant(1f / foam.Size.Y));
        var uv = g.Add(g.Scale(g.Constant(Vector2.UnitX), u), g.Scale(g.Constant(Vector2.UnitY), v));
        string point = "(clamp(uv,0.5/n,1.0-0.5/n)*n-0.5)";
        ReliefNative(g, "waterCoastReliefCell", ShaderValueType.Float4,
            [new("uv", ShaderValueType.Float2), F("n")],
            "(" + Finite("uv") + "?float4(floor(" + point + "),frac(" + point + ")):float4(" + Invalid + "))");
        var cell = g.Call<ShaderFloat4>("waterCoastReliefCell", ReliefSource,
            ShaderValue.From(uv), ShaderValue.From(g.Constant((float)n)));
        ReliefNative(g, "waterCoastReliefTapUv", ShaderValueType.Float2,
            [V("cell"), new("corner", ShaderValueType.Float2), F("n"), F("slot")],
            "((clamp(cell.xy+corner,0.0,n-1.0)+0.5)/n*float2(0.5,1.0)+float2(slot*0.5,0.0))");
        ShaderExpr<ShaderFloat4> Tap(int x, int y, int slot)
            => g.Sample(resource, g.Call<ShaderFloat2>("waterCoastReliefTapUv", ReliefSource,
                ShaderValue.From(cell), ShaderValue.From(g.Constant(new Vector2(x, y))),
                ShaderValue.From(g.Constant((float)n)), ShaderValue.From(g.Constant((float)slot))), g.Constant(0f));
        ReliefNative(g, "waterCoastReliefRecord", ShaderValueType.Float4,
            [V("meta"), V("moments"), V("bounds")],
            "(" + MaterialMomentsValid("meta", "moments", "bounds")
            + "?(meta.w==1.0?float4(meta.x,moments.x,meta.y,1.0):float4(0.0)):float4(" + Invalid + "))");
        var bounds = g.Constant(new Vector4(options.MaximumAgeSeconds, options.MaximumMaterialCoordinateMagnitude,
            options.MinimumLiveCoverage, 0));
        ShaderExpr<ShaderFloat4> Record(int x, int y)
            => g.Call<ShaderFloat4>("waterCoastReliefRecord", ReliefSource,
                ShaderValue.From(Tap(x, y, 0)), ShaderValue.From(Tap(x, y, 1)), ShaderValue.From(bounds));
        var a = Record(0, 0); var b = Record(1, 0); var c = Record(0, 1); var d = Record(1, 1);
        string cold = "(a.w==0.0&&b.w==0.0&&c.w==0.0&&d.w==0.0)";
        string epoch = "(a.w==1.0&&b.w==1.0&&c.w==1.0&&d.w==1.0&&a.z==b.z&&a.z==c.z&&a.z==d.z)";
        ReliefNative(g, "waterCoastReliefEpochDomain", ShaderValueType.Float,
            [V("a"), V("b"), V("c"), V("d"), new("uv", ShaderValueType.Float2), F("time"), new("requireClock", ShaderValueType.Bool)],
            "(" + Finite("a") + "&&" + Finite("b") + "&&" + Finite("c") + "&&" + Finite("d") + "&&" + Finite("uv")
            + "&&(" + cold + "||" + epoch + ")&&(!requireClock||(" + Finite("time") + "&&abs(time)<=86400.0&&(" + cold + "||a.z==time)))"
            + "?(all(uv>=0.0)&&all(uv<1.0)&&!" + cold + "?1.0:0.0):" + Invalid + ")");
        var guard = g.Call<ShaderFloat>("waterCoastReliefEpochDomain", ReliefSource,
            ShaderValue.From(a), ShaderValue.From(b), ShaderValue.From(c), ShaderValue.From(d), ShaderValue.From(uv),
            ShaderValue.From(expectedClock ?? g.Constant(0f)), ShaderValue.From(g.Constant(expectedClock.HasValue)));
        var fx = g.Component(cell, 2); var fy = g.Component(cell, 3);
        var packed = g.Lerp(g.Lerp(a, b, fx), g.Lerp(c, d, fx), fy);
        var dx = g.Scale(g.Lerp(g.Subtract(b, a), g.Subtract(d, c), fy), g.Constant(n / foam.Size.X));
        var dy = g.Scale(g.Lerp(g.Subtract(c, a), g.Subtract(d, b), fx), g.Constant(n / foam.Size.Y));
        ShaderExpr<ShaderFloat> ClampedDerivative(ShaderExpr<ShaderFloat> value, ShaderExpr<ShaderFloat> coordinate)
            => g.Select(g.Less(g.Constant(.5f / n), coordinate),
                g.Select(g.Less(coordinate, g.Constant(1f - .5f / n)), value, g.Constant(0f)), g.Constant(0f));
        var q = g.Component(packed, 0); var moment = g.Component(packed, 1);
        var live = g.Less(g.Constant(options.MinimumLiveCoverage), q);
        var denominator = g.Select(live, q, g.Constant(1f));
        var rawAge = g.Divide(moment, denominator);
        var age = g.Min(rawAge, g.Constant(options.MaximumAgeSeconds));
        var ageU = g.Saturate(g.Scale(g.Subtract(age, g.Constant(reliefOptions.AgeFadeStartSeconds)),
            g.Constant(1f / (reliefOptions.AgeFadeEndSeconds - reliefOptions.AgeFadeStartSeconds))));
        var fade = g.Subtract(g.Constant(1f), g.Multiply(g.Multiply(ageU, ageU),
            g.Subtract(g.Constant(3f), g.Scale(ageU, g.Constant(2f)))));
        var fadeDerivative = g.Scale(g.Multiply(ageU, g.Subtract(g.Constant(1f), ageU)),
            g.Constant(-6f / (reliefOptions.AgeFadeEndSeconds - reliefOptions.AgeFadeStartSeconds)));
        ShaderExpr<ShaderFloat> HeightDerivative(ShaderExpr<ShaderFloat4> derivative, ShaderExpr<ShaderFloat> coordinate)
        {
            var qd = ClampedDerivative(g.Component(derivative, 0), coordinate);
            var md = ClampedDerivative(g.Component(derivative, 1), coordinate);
            var ageDerivative = g.Select(g.Less(rawAge, g.Constant(options.MaximumAgeSeconds)),
                g.Divide(g.Subtract(md, g.Multiply(rawAge, qd)), denominator), g.Constant(0f));
            return g.Select(live, g.Scale(g.Add(g.Multiply(qd, fade),
                g.Multiply(g.Multiply(q, fadeDerivative), ageDerivative)), g.Constant(reliefOptions.MaximumHeight)), g.Constant(0f));
        }
        var height = g.Select(live, g.Scale(g.Multiply(q, fade), g.Constant(reliefOptions.MaximumHeight)), g.Constant(0f));
        var gradient = g.Add(g.Scale(g.Constant(foam.AxisU), HeightDerivative(dx, u)),
            g.Scale(g.Constant(foam.AxisV), HeightDerivative(dy, v)));
        return new(g.Multiply(height, guard), g.Scale(gradient, guard));
    }
}
