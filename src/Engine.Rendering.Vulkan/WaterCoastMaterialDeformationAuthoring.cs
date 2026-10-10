using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Support and numerical limits for the apparent deformation of a mass-averaged material map.
/// Unsupported finite maps return identity with confidence zero; corrupt records return the rejection sentinel.</summary>
public sealed record WaterCoastMaterialDeformationOptions
{
    public const float MinimumAllowedSupportCoverage = 1e-6f;
    public const float MaximumAllowedGradient = 16;
    public const float MaximumAllowedStretch = 16;
    public float MinimumSupportCoverage { get; init; } = .001f;
    /// <summary>Maximum accepted singular value of the world-to-material map, not only a component bound.</summary>
    public float MaximumGradient { get; init; } = 8;
    public float MaximumStretch { get; init; } = 8;
    public void Validate()
    {
        static bool Range(float value, float lo, float hi) => float.IsFinite(value) && value >= lo && value <= hi;
        if (!Range(MinimumSupportCoverage, MinimumAllowedSupportCoverage, .5f)
            || !Range(MaximumGradient, 1, MaximumAllowedGradient)
            || !Range(MaximumStretch, 1, MaximumAllowedStretch))
            throw new RenderContractException("WATER_COAST_MATERIAL_DEFORMATION_OPTIONS");
    }
}

/// <summary>Material is the bilinear mass quotient. Gradient=(dU/dx,dU/dy,dV/dx,dV/dy), where x/y are
/// metres along Foam.AxisU/AxisV. Metrics=(sigmaMax,sigmaMin,1/sigmaMin,confidence).
/// Confidence rises smoothly as the least supported tap grows from MinimumSupportCoverage to twice that value.
/// This mean-cohort map is neither physical strain nor individual-particle identity.</summary>
public sealed record ShaderWaterFoamMaterialDeformationSample(ShaderWaterFoamMaterialSample Material,
    ShaderExpr<ShaderFloat4> Gradient, ShaderExpr<ShaderFloat4> Metrics);

public static partial class WaterFoamAuthoring
{
    private static readonly ShaderSourceSpan DeformationSource = new("<WaterCoastMaterialDeformationAuthoring>");
    private static void DeformationNative(ShaderGraphBuilder g, string name, ShaderValueType result,
        ShaderNativeParameter[] parameters, string expression)
        => g.EnsureNative(new(name, result, ShaderSemantic.None, parameters, expression,
            [ShaderStage.Compute, ShaderStage.Fragment], ["float32"])
        { Source = DeformationSource with { Symbol = name } });

    /// <summary>Read a caller-authored retained RGBA32F 2R-by-R atlas with the Coast/material layout.
    /// The field must share its eventual Composer owner; all eight numerical records are validated.
    /// Four taps use selected-tile texel centres through the existing Linear binding, without tile mixing.
    /// Interior knots use the forward cell. The clamped first/last centre and outside domains have confidence zero.
    /// Mean coordinates are the accepted moment/coverage quotient, including its declared f32 rounding margin,
    /// rather than a coordinate-clamped map. The returned gradient differentiates that same quotient.</summary>
    public static ShaderWaterFoamMaterialDeformationSample SampleMaterialDeformation(RenderShaderBuilder shader,
        RenderStorageBuffer field, ShaderExpr<ShaderFloat3> worldPosition, WaterCoastMaterialOptions materialOptions,
        WaterCoastMaterialDeformationOptions? deformationOptions = null, string bindingName = "waterCoastMaterial")
    {
        ArgumentNullException.ThrowIfNull(shader); ArgumentNullException.ThrowIfNull(field); ArgumentNullException.ThrowIfNull(materialOptions);
        materialOptions.Validate(); deformationOptions ??= new(); deformationOptions.Validate();
        if (shader.Kind is not (RenderShaderKind.Compute or RenderShaderKind.Color or RenderShaderKind.Material))
            throw new RenderContractException("WATER_COAST_MATERIAL_SHADER_KIND");
        var g = shader.Graph;
        if (!ReferenceEquals(worldPosition.Builder, g) || worldPosition.Semantic != ShaderSemantic.WorldPosition)
            throw new RenderContractException("WATER_COAST_MATERIAL_WORLD");
        var foam = materialOptions.Coast.Foam; int n = foam.Resolution;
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
        // The identical existing declaration allows SampleRecord/SampleMaterial and this reader to share WorldUv.
        MaterialNative(g, "waterCoastMaterialWorldUv", ShaderValueType.Float2,
            [new("world", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("origin", ShaderValueType.Float3),
                new("u", ShaderValueType.Float3), new("v", ShaderValueType.Float3), new("size", ShaderValueType.Float2)],
            "(" + Finite("world") + "?float2(dot(world-origin,u),dot(world-origin,v))/size:float2(" + Invalid + "))", reader: true);
        var uv = g.Call<ShaderFloat2>("waterCoastMaterialWorldUv", MaterialSource, ShaderValue.From(worldPosition),
            ShaderValue.From(g.Constant(foam.Origin)), ShaderValue.From(g.Constant(foam.AxisU)),
            ShaderValue.From(g.Constant(foam.AxisV)), ShaderValue.From(g.Constant(foam.Size)));
        string point = "(clamp(uv,0.5/n,1.0-0.5/n)*n-0.5)";
        DeformationNative(g, "waterCoastDeformationCell", ShaderValueType.Float4,
            [new("uv", ShaderValueType.Float2), F("n")],
            "(" + Finite("uv") + "?float4(floor(" + point + "),frac(" + point + ")):float4(" + Invalid + "))");
        var cell = g.Call<ShaderFloat4>("waterCoastDeformationCell", DeformationSource, ShaderValue.From(uv), ShaderValue.From(g.Constant((float)n)));
        DeformationNative(g, "waterCoastDeformationTapUv", ShaderValueType.Float2,
            [V("cell"), new("corner", ShaderValueType.Float2), F("n"), F("slot")],
            "((clamp(cell.xy+corner,0.0,n-1.0)+0.5)/n*float2(0.5,1.0)+float2(slot*0.5,0.0))");
        ShaderExpr<ShaderFloat4> Tap(int x, int y, int slot)
        {
            var tapUv = g.Call<ShaderFloat2>("waterCoastDeformationTapUv", DeformationSource, ShaderValue.From(cell),
                ShaderValue.From(g.Constant(new Vector2(x, y))), ShaderValue.From(g.Constant((float)n)), ShaderValue.From(g.Constant((float)slot)));
            return g.Sample(resource, tapUv, g.Constant(0f));
        }
        var meta = new[] { Tap(0, 0, 0), Tap(1, 0, 0), Tap(0, 1, 0), Tap(1, 1, 0) };
        var moments = new[] { Tap(0, 0, 1), Tap(1, 0, 1), Tap(0, 1, 1), Tap(1, 1, 1) };
        var bounds = g.Constant(new Vector4(materialOptions.MaximumAgeSeconds, materialOptions.MaximumMaterialCoordinateMagnitude,
            materialOptions.MinimumLiveCoverage, 0));
        DeformationNative(g, "waterCoastDeformationRecord", ShaderValueType.Float4,
            [V("v"), V("moments"), V("bounds")],
            "(" + MaterialMomentsValid("v", "moments", "bounds") + "?(v.w==1.0?float4(v.x,moments.xyz):float4(0.0)):float4(" + Invalid + "))");
        var packed = meta.Select((value, i) => g.Call<ShaderFloat4>("waterCoastDeformationRecord", DeformationSource,
            ShaderValue.From(value), ShaderValue.From(moments[i]), ShaderValue.From(bounds))).ToArray();
        DeformationNative(g, "waterCoastDeformationReconstruct", ShaderValueType.Float4,
            [V("a"), V("b"), V("c"), V("d"), V("cell")],
            "(" + Finite("a") + "&&" + Finite("b") + "&&" + Finite("c") + "&&" + Finite("d") + "&&" + Finite("cell")
            + "?lerp(lerp(a,b,cell.z),lerp(c,d,cell.z),cell.w):float4(" + Invalid + "))");
        var reconstructed = g.Call<ShaderFloat4>("waterCoastDeformationReconstruct", DeformationSource,
            ShaderValue.From(packed[0]), ShaderValue.From(packed[1]), ShaderValue.From(packed[2]), ShaderValue.From(packed[3]), ShaderValue.From(cell));
        DeformationNative(g, "waterCoastDeformationDecode", ShaderValueType.Float4,
            [V("v"), new("uv", ShaderValueType.Float2), V("bounds")],
            "(" + Finite("v") + "&&" + Finite("uv") + "?"
            + "(all(uv>=0.0)&&all(uv<1.0)&&v.x>bounds.z?float4(v.x,min(v.y/v.x,bounds.x),v.zw/v.x):float4(0.0)):float4(" + Invalid + "))");
        var mean = g.Call<ShaderFloat4>("waterCoastDeformationDecode", DeformationSource,
            ShaderValue.From(reconstructed), ShaderValue.From(uv), ShaderValue.From(bounds));
        var policy = g.Constant(new Vector4(deformationOptions.MinimumSupportCoverage,
            deformationOptions.MaximumGradient, deformationOptions.MaximumStretch, n));
        string interior = "(all(uv>0.5/policy.w)&&all(uv<1.0-0.5/policy.w))";
        string massSupport = "all(float4(a.x,b.x,c.x,d.x)>=policy.x)";
        // Supported q>=1e-6, accepted |mean UV|<=1e6*(1+1e-5), n<=256 and Size>=.001 bound
        // every quotient-gradient component below 7.681e17. This division is finite before policy fallback.
        string dx = "((lerp(b.zw-a.zw,d.zw-c.zw,cell.w)-mean.zw*lerp(b.x-a.x,d.x-c.x,cell.w))*step.x/mean.x)";
        string dy = "((lerp(c.zw-a.zw,d.zw-b.zw,cell.z)-mean.zw*lerp(c.x-a.x,d.x-b.x,cell.z))*step.y/mean.x)";
        DeformationNative(g, "waterCoastDeformationGradient", ShaderValueType.Float4,
            [V("a"), V("b"), V("c"), V("d"), V("mean"), V("cell"), new("step", ShaderValueType.Float2),
                new("uv", ShaderValueType.Float2), V("policy")],
            "(" + Finite("mean") + "&&" + Finite("cell") + "&&" + Finite("step") + "&&" + Finite("uv")
            + "?(" + interior + "&&" + massSupport + "&&mean.x>0.0?float4(" + dx + "," + dy + ").xzyw:float4(1.0,0.0,0.0,1.0)):float4(" + Invalid + "))");
        var gradient = g.Call<ShaderFloat4>("waterCoastDeformationGradient", DeformationSource,
            ShaderValue.From(packed[0]), ShaderValue.From(packed[1]), ShaderValue.From(packed[2]), ShaderValue.From(packed[3]),
            ShaderValue.From(mean), ShaderValue.From(cell), ShaderValue.From(g.Constant(new Vector2(n / foam.Size.X, n / foam.Size.Y))),
            ShaderValue.From(uv), ShaderValue.From(policy));
        var j = Enumerable.Range(0, 4).Select(i => MaterialReadScalar(shader, gradient, i)).ToArray();
        // Bound before trace squared: a finite but unsupported map must reach identity fallback,
        // rather than overflow during SVD before its declared MaximumGradient check.
        var absolute = j.Select(value => g.Max(value, g.Multiply(value, g.Constant(-1f)))).ToArray();
        var maximumComponent = g.Max(g.Max(absolute[0], absolute[1]), g.Max(absolute[2], absolute[3]));
        var exceedsGradient = g.Less(g.Constant(deformationOptions.MaximumGradient), maximumComponent);
        var identity = new[] { 1f, 0f, 0f, 1f };
        var bounded = j.Select((value, i) => g.Select(exceedsGradient, g.Constant(identity[i]), value)).ToArray();
        var squared = bounded.Select(value => g.Multiply(value, value)).ToArray();
        var columnA = g.Add(squared[0], squared[2]);
        var columnB = g.Add(squared[1], squared[3]);
        var columnCross = g.Add(g.Multiply(bounded[0], bounded[1]), g.Multiply(bounded[2], bounded[3]));
        var columnDifference = g.Subtract(columnA, columnB);
        var trace = g.Add(columnA, columnB);
        var determinant = g.Subtract(g.Multiply(bounded[0], bounded[3]), g.Multiply(bounded[1], bounded[2]));
        // J^T J's column form avoids subtracting two almost equal trace^2 / 4det^2 terms near identity.
        var discriminant = g.Add(g.Multiply(columnDifference, columnDifference),
            g.Multiply(g.Constant(4f), g.Multiply(columnCross, columnCross)));
        var sigmaMax = g.Pow(g.Max(g.Multiply(g.Constant(.5f), g.Add(trace, g.Pow(discriminant, g.Constant(.5f)))), g.Constant(0f)), g.Constant(.5f));
        // At the ramp's exact lower endpoint confidence is zero, with the same explicit identity as unsupported cells.
        string rawSupport = "all(float4(a.x,b.x,c.x,d.x)>policy.x)&&a.w==1.0&&b.w==1.0&&c.w==1.0&&d.w==1.0"
            + "&&a.y==b.y&&a.y==c.y&&a.y==d.y";
        // Positive determinant gives the second singular value without subtractive cancellation.
        // Sorting the rounded pair repairs possible f32 one-ulp order reversal; it neither clamps
        // an invalid map into its declared envelope nor relaxes the strict public singular-value order.
        string upperSingular = "max(sigma,det/sigma)";
        string lowerSingular = "min(sigma,det/sigma)";
        DeformationNative(g, "waterCoastDeformationMetrics", ShaderValueType.Float4,
            [V("gradient"), F("sigma"), F("det"), F("coverage"), V("a"), V("b"), V("c"), V("d"), new("uv", ShaderValueType.Float2), V("policy")],
            "(" + Finite("gradient") + "&&" + Finite("sigma") + "&&" + Finite("det") + "&&" + Finite("coverage") + "&&" + Finite("uv")
            + "?(" + interior + "&&" + rawSupport + "&&coverage>0.0&&all(abs(gradient)<=policy.y)&&det>0.0&&sigma>0.0&&"
            + upperSingular + "<=policy.y&&" + lowerSingular + ">=1.0/policy.z"
            + "?float4(" + upperSingular + "," + lowerSingular + ",1.0/" + lowerSingular
            + ",smoothstep(policy.x,policy.x*2.0,min(min(a.x,b.x),min(c.x,d.x))))"
            + ":float4(1.0,1.0,1.0,0.0)):float4(" + Invalid + "))");
        var metrics = g.Call<ShaderFloat4>("waterCoastDeformationMetrics", DeformationSource, ShaderValue.From(gradient),
            ShaderValue.From(sigmaMax), ShaderValue.From(determinant), ShaderValue.From(MaterialReadScalar(shader, mean, 0)), ShaderValue.From(meta[0]), ShaderValue.From(meta[1]),
            ShaderValue.From(meta[2]), ShaderValue.From(meta[3]), ShaderValue.From(uv), ShaderValue.From(policy));
        // A finite edge, empty footprint, fold or declared numerical-limit failure uses explicit identity.
        // NaN confidence does not select this fallback, so corrupt records retain their rejection sentinel.
        var confidence = MaterialReadScalar(shader, metrics, 3);
        var resolvedGradient = g.Select(g.Less(g.Constant(0f), confidence), gradient,
            g.Select(g.Less(confidence, g.Constant(1f)), g.Constant(new Vector4(1, 0, 0, 1)), gradient));
        ShaderExpr<ShaderFloat2> coordinate;
        if (shader.Kind != RenderShaderKind.Material) coordinate = g.Components<ShaderFloat2>(mean, 2, 3);
        else
        {
            MaterialNative(g, "waterCoastMaterialCoordinate", ShaderValueType.Float2, [V("v")], "v.zw", reader: true);
            coordinate = g.Call<ShaderFloat2>("waterCoastMaterialCoordinate", MaterialSource, ShaderValue.From(mean));
        }
        return new(new(MaterialReadScalar(shader, mean, 0), MaterialReadScalar(shader, mean, 1), coordinate), resolvedGradient, metrics);
    }
}
