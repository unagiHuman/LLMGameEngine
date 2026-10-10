using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Appearance-only splitting of the transported mean-cohort map. The material coordinates
/// already deform the texture; no second velocity stretch or elapsed-clock remapping is applied.</summary>
public sealed record WaterFoamMaterialDeformationDetailOptions
{
    public WaterFoamMaterialDetailOptions Detail { get; init; } = new();
    public float SplitStretchStart { get; init; } = 1.15f;
    public float SplitStretchEnd { get; init; } = 3;
    public float SplitAgeStartSeconds { get; init; } = .25f;
    public float SplitAgeEndSeconds { get; init; } = 4;
    public float SplitErosion { get; init; } = .35f;
    public float MaximumSplitCoverageLoss { get; init; } = .15f;
    public void Validate()
    {
        if (Detail is null) throw new RenderContractException("WATER_FOAM_DEFORMATION_DETAIL_OPTIONS");
        Detail.Validate();
        static bool Range(float v, float lo, float hi) => float.IsFinite(v) && v >= lo && v <= hi;
        if (!Range(SplitStretchStart, 1, 16) || !Range(SplitStretchEnd, SplitStretchStart, 16)
            || SplitStretchEnd <= SplitStretchStart || !Range(SplitAgeStartSeconds, 0, 86400)
            || !Range(SplitAgeEndSeconds, SplitAgeStartSeconds, 86400) || SplitAgeEndSeconds <= SplitAgeStartSeconds
            || !Range(SplitErosion, 0, 1) || !Range(MaximumSplitCoverageLoss, 0, 1))
            throw new RenderContractException("WATER_FOAM_DEFORMATION_DETAIL_OPTIONS");
    }
}

/// <summary>Two explicit-LOD texture reads with a conservative isotropic material footprint.
/// Confidence zero explicitly uses the reader's identity differential: ordinary age/detail erosion
/// continues, strain-driven splitting stops. This is not an exact area filter or a physical fracture solver.</summary>
public static class WaterFoamMaterialDeformationDetailAuthoring
{
    private static readonly ShaderSourceSpan Source = new("<WaterFoamMaterialDeformationDetailAuthoring>");
    private const string Invalid = "asfloat(2143289344)";
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    public static ShaderExpr<ShaderFloat> SampleDeformedMaterialCoverage(this WaterFoamDetailBinding binding,
        ShaderWaterFoamMaterialDeformationSample deformation, ShaderExpr<ShaderFloat> worldFootprint,
        WaterFoamMaterialDeformationDetailOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(binding); ArgumentNullException.ThrowIfNull(deformation);
        options ??= new(); options.Validate();
        var g = binding.Shader.Graph; var material = deformation.Material;
        ArgumentNullException.ThrowIfNull(material);
        Require(g, material.Coverage, ShaderValueType.Float); Require(g, material.Age, ShaderValueType.Float);
        Require(g, material.MaterialCoordinate, ShaderValueType.Float2); Require(g, deformation.Gradient, ShaderValueType.Float4);
        Require(g, deformation.Metrics, ShaderValueType.Float4); Require(g, worldFootprint, ShaderValueType.Float);
        Bound(g, material.Coverage, 0, 1); Bound(g, material.Age, 0, 86400);
        Bound(g, material.MaterialCoordinate, -1000000, 1000000); Bound(g, deformation.Gradient, -16, 16);
        Bound(g, deformation.Metrics, 0, 16); Bound(g, worldFootprint, 0, 100000);
        void Native(string name, ShaderValueType type, ShaderNativeParameter[] args, string expression)
            => g.EnsureNative(new(name, type, ShaderSemantic.None, args, expression,
                [ShaderStage.Compute, ShaderStage.Fragment], ["float32"]) { Source = Source with { Symbol = name } });
        Native("waterFoamDeformationDetailValid", ShaderValueType.Bool,
            [new("coverage", ShaderValueType.Float), new("age", ShaderValueType.Float), new("coordinate", ShaderValueType.Float2),
             new("gradient", ShaderValueType.Float4), new("metrics", ShaderValueType.Float4), new("footprint", ShaderValueType.Float)],
            Finite("coverage") + "&&coverage>=0.0&&coverage<=1.0&&" + Finite("age") + "&&age>=0.0&&age<=86400.0&&"
            + Finite("coordinate") + "&&all(abs(coordinate)<=1000000.0)&&" + Finite("gradient") + "&&all(abs(gradient)<=16.0)&&"
            + Finite("metrics") + "&&metrics.x>=metrics.y&&metrics.x<=16.0&&metrics.y>0.0&&metrics.z>0.0&&metrics.z<=16.0"
            + "&&abs(metrics.y*metrics.z-1.0)<=0.0001&&metrics.w>=0.0&&metrics.w<=1.0&&"
            + Finite("footprint") + "&&footprint>=0.0&&footprint<=100000.0&&footprint*metrics.x<=100000.0&&"
            + "(metrics.w==0.0?all(metrics.xyz==1.0)&&all(gradient==float4(1.0,0.0,0.0,1.0)):"
            + "gradient.x*gradient.w-gradient.y*gradient.z>0.0"
            + "&&abs(metrics.x*metrics.x+metrics.y*metrics.y-dot(gradient,gradient))<=max(dot(gradient,gradient),1.0)*0.0001"
            + "&&abs(metrics.x*metrics.y-(gradient.x*gradient.w-gradient.y*gradient.z))<=max(metrics.x*metrics.y,1.0)*0.0001)");
        var valid = g.Call<ShaderBool>("waterFoamDeformationDetailValid", Source, ShaderValue.From(material.Coverage),
            ShaderValue.From(material.Age), ShaderValue.From(material.MaterialCoordinate), ShaderValue.From(deformation.Gradient),
            ShaderValue.From(deformation.Metrics), ShaderValue.From(worldFootprint));
        Native("waterFoamDeformationDetailResponse", ShaderValueType.Float2,
            [new("footprint", ShaderValueType.Float), new("age", ShaderValueType.Float), new("metrics", ShaderValueType.Float4),
             new("stretchPolicy", ShaderValueType.Float2), new("agePolicy", ShaderValueType.Float2), new("valid", ShaderValueType.Bool)],
            "(valid?float2(footprint*lerp(1.0,metrics.x,metrics.w),metrics.w*smoothstep(stretchPolicy.x,stretchPolicy.y,metrics.z)"
            + "*smoothstep(agePolicy.x,agePolicy.y,age)):float2(" + Invalid + "))");
        var response = g.Call<ShaderFloat2>("waterFoamDeformationDetailResponse", Source, ShaderValue.From(worldFootprint),
            ShaderValue.From(material.Age), ShaderValue.From(deformation.Metrics),
            ShaderValue.From(g.Constant(new Vector2(options.SplitStretchStart, options.SplitStretchEnd))),
            ShaderValue.From(g.Constant(new Vector2(options.SplitAgeStartSeconds, options.SplitAgeEndSeconds))), ShaderValue.From(valid));
        // Float2 response is consumed inside Native expressions, keeping the Fragment path and Compute ABI alike.
        Native("waterFoamDeformationDetailLod", ShaderValueType.Float,
            [new("response", ShaderValueType.Float2), new("scale", ShaderValueType.Float), new("resolution", ShaderValueType.Float)],
            "clamp(log2(max(response.x*resolution/scale,1.0)),0.0,log2(resolution))");
        ShaderExpr<ShaderFloat4> Sample(float scale)
        {
            var uv = g.Scale(material.MaterialCoordinate, g.Constant(1f / scale));
            var lod = g.Call<ShaderFloat>("waterFoamDeformationDetailLod", Source, ShaderValue.From(response),
                ShaderValue.From(g.Constant(scale)), ShaderValue.From(g.Constant((float)binding.Source.Texture.Width)));
            return g.Sample(binding.Texture, uv, lod);
        }
        const string threshold = "min(0.95,(1.0-coverage)*detail.z+response.y*splitPolicy.x)";
        Native("waterFoamDeformationDetailCoverage", ShaderValueType.Float,
            [new("patch", ShaderValueType.Float4), new("bubble", ShaderValueType.Float4), new("coverage", ShaderValueType.Float),
             new("age", ShaderValueType.Float), new("response", ShaderValueType.Float2), new("scales", ShaderValueType.Float2),
             new("detail", ShaderValueType.Float4), new("agePolicy", ShaderValueType.Float3), new("splitPolicy", ShaderValueType.Float2),
             new("valid", ShaderValueType.Bool)],
            "(valid&&" + Finite("patch") + "&&" + Finite("bubble") + "?"
            + "coverage*(1.0-smoothstep(agePolicy.x,agePolicy.y,age)*agePolicy.z)*(1.0-response.y*splitPolicy.y)"
            + "*lerp(1.0,lerp(smoothstep(" + threshold + "," + threshold + "+0.25,patch.r),patch.r,"
            + "smoothstep(scales.x*0.125,scales.x*0.5,response.x)),detail.x)"
            + "*lerp(1.0,lerp(bubble.g,detail.w,smoothstep(scales.y*0.25,scales.y,response.x)),detail.y):" + Invalid + ")");
        var d = options.Detail;
        return g.Call<ShaderFloat>("waterFoamDeformationDetailCoverage", Source, ShaderValue.From(Sample(d.PatchWorldSize)),
            ShaderValue.From(Sample(d.BubbleWorldSize)), ShaderValue.From(material.Coverage), ShaderValue.From(material.Age), ShaderValue.From(response),
            ShaderValue.From(g.Constant(new Vector2(d.PatchWorldSize, d.BubbleWorldSize))),
            ShaderValue.From(g.Constant(new Vector4(d.BreakupStrength, d.BubbleStrength, d.CoverageErosion, binding.Source.BubbleMean))),
            ShaderValue.From(g.Constant(new Vector3(d.AgeErosionStartSeconds, d.AgeErosionEndSeconds, d.MaximumAgeCoverageLoss))),
            ShaderValue.From(g.Constant(new Vector2(options.SplitErosion, options.MaximumSplitCoverageLoss))), ShaderValue.From(valid));
    }

    private static void Require<T>(ShaderGraphBuilder g, ShaderExpr<T> value, ShaderValueType type) where T : struct
    {
        if (!ReferenceEquals(value.Builder, g)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Foam deformation values must belong to the bound graph.");
        var node = g.Node(value.NodeId);
        if (node.Type != type || node.Semantic != ShaderSemantic.None)
            throw ShaderErrors.Fail("WATER_FOAM_DEFORMATION_DETAIL_MEANING", "Foam deformation inputs are numerical plane values.", node);
    }
    private static void Bound<T>(ShaderGraphBuilder g, ShaderExpr<T> value, float lo, float hi) where T : struct
    {
        var node = g.Node(value.NodeId);
        if (node.Operation == ShaderOperation.Constant && node.Values.Any(v => !float.IsFinite(v) || v < lo || v > hi))
            throw ShaderErrors.Fail("WATER_FOAM_DEFORMATION_DETAIL_INPUT", "Foam deformation input exceeds its numerical range.", node);
    }
}
