using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Appearance erosion from mean cohort age. This does not remove stored coverage or move
/// material coordinates. Detail uses metres in the declared foam plane, with no periodic flow reset.</summary>
public sealed record WaterFoamMaterialDetailOptions
{
    public float PatchWorldSize { get; init; } = 1.8f;
    public float BubbleWorldSize { get; init; } = .4f;
    public float BreakupStrength { get; init; } = .65f;
    public float BubbleStrength { get; init; } = .55f;
    public float CoverageErosion { get; init; } = .65f;
    public float AgeErosionStartSeconds { get; init; } = 2;
    public float AgeErosionEndSeconds { get; init; } = 20;
    public float MaximumAgeCoverageLoss { get; init; } = .25f;
    public void Validate()
    {
        if (!float.IsFinite(PatchWorldSize) || PatchWorldSize is < .01f or > 1000
            || !float.IsFinite(BubbleWorldSize) || BubbleWorldSize is < .001f or > 1000
            || !float.IsFinite(BreakupStrength) || BreakupStrength is < 0 or > 1
            || !float.IsFinite(BubbleStrength) || BubbleStrength is < 0 or > 1
            || !float.IsFinite(CoverageErosion) || CoverageErosion is < 0 or > 1
            || !float.IsFinite(AgeErosionStartSeconds) || AgeErosionStartSeconds < 0
            || !float.IsFinite(AgeErosionEndSeconds) || AgeErosionEndSeconds <= AgeErosionStartSeconds
            || AgeErosionEndSeconds > 86400 || !float.IsFinite(MaximumAgeCoverageLoss)
            || MaximumAgeCoverageLoss is < 0 or > 1)
            throw new RenderContractException("WATER_FOAM_MATERIAL_DETAIL_OPTIONS");
    }
}

/// <summary>Two explicit-LOD reads of the owned detail texture at transported material coordinates.
/// The supplied footprint is in plane metres. Strain and the gradient of transported coordinates
/// are not yet tracked; their filtering needs an independently authored footprint.</summary>
public static class WaterFoamMaterialDetailAuthoring
{
    private static readonly ShaderSourceSpan Source = new("<WaterFoamMaterialDetailAuthoring>");
    public static ShaderExpr<ShaderFloat> SampleMaterialCoverage(this WaterFoamDetailBinding binding,
        ShaderWaterFoamMaterialSample material, ShaderExpr<ShaderFloat> materialFootprint,
        WaterFoamMaterialDetailOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(binding); options ??= new(); options.Validate();
        var g = binding.Shader.Graph;
        Require(g, material.Coverage, ShaderValueType.Float);
        Require(g, material.Age, ShaderValueType.Float);
        Require(g, material.MaterialCoordinate, ShaderValueType.Float2);
        Require(g, materialFootprint, ShaderValueType.Float);
        void Bounded<T>(ShaderExpr<T> expression, float minimum, float maximum) where T : struct
        {
            var node = g.Node(expression.NodeId);
            if (node.Operation == ShaderOperation.Constant && node.Values.Any(v => !float.IsFinite(v) || v < minimum || v > maximum))
                throw ShaderErrors.Fail("WATER_FOAM_MATERIAL_DETAIL_INPUT", "Foam material input exceeds its declared numerical range.", node);
        }
        Bounded(material.Coverage, 0, 1); Bounded(material.Age, 0, 86400);
        Bounded(material.MaterialCoordinate, -1000000, 1000000); Bounded(materialFootprint, 0, 100000);
        void Native(string name, ShaderValueType type, ShaderNativeParameter[] args, string expression)
            => g.EnsureNative(new(name, type, ShaderSemantic.None, args, expression,
                [ShaderStage.Compute, ShaderStage.Fragment], ["float32"]) { Source = Source with { Symbol = name } });
        Native("waterFoamMaterialDetailLod", ShaderValueType.Float,
            [new("footprint", ShaderValueType.Float), new("scale", ShaderValueType.Float), new("resolution", ShaderValueType.Float)],
            "clamp(log2(max(footprint*resolution/scale,1.0)),0.0,log2(resolution))");
        ShaderExpr<ShaderFloat4> Sample(float scale)
        {
            var uv = g.Scale(material.MaterialCoordinate, g.Constant(1f / scale));
            var lod = g.Call<ShaderFloat>("waterFoamMaterialDetailLod", Source, ShaderValue.From(materialFootprint),
                ShaderValue.From(g.Constant(scale)), ShaderValue.From(g.Constant((float)binding.Source.Texture.Width)));
            return g.Sample(binding.Texture, uv, lod);
        }
        Native("waterFoamMaterialDetailCoverage", ShaderValueType.Float,
            [new("patch", ShaderValueType.Float4), new("bubble", ShaderValueType.Float4),
             new("coverage", ShaderValueType.Float), new("age", ShaderValueType.Float),
             new("coordinate", ShaderValueType.Float2), new("footprint", ShaderValueType.Float),
             new("scales", ShaderValueType.Float2), new("detail", ShaderValueType.Float4), new("agePolicy", ShaderValueType.Float3)],
            "(all((asuint(patch)&2139095040)!=2139095040)&&all((asuint(bubble)&2139095040)!=2139095040)"
            + "&&all((asuint(coordinate)&2139095040)!=2139095040)&&all(abs(coordinate)<=1000000.0)"
            + "&&(asuint(coverage)&2139095040)!=2139095040&&coverage>=0.0&&coverage<=1.0"
            + "&&(asuint(age)&2139095040)!=2139095040&&age>=0.0&&age<=86400.0"
            + "&&(asuint(footprint)&2139095040)!=2139095040&&footprint>=0.0&&footprint<=100000.0?"
            + "coverage*(1.0-smoothstep(agePolicy.x,agePolicy.y,age)*agePolicy.z)"
            + "*lerp(1.0,lerp(smoothstep((1.0-coverage)*detail.z,(1.0-coverage)*detail.z+0.25,patch.r),"
            + "patch.r,smoothstep(scales.x*0.125,scales.x*0.5,footprint)),detail.x)"
            + "*lerp(1.0,lerp(bubble.g,detail.w,smoothstep(scales.y*0.25,scales.y,footprint)),detail.y):asfloat(2143289344))");
        var d = options;
        return g.Call<ShaderFloat>("waterFoamMaterialDetailCoverage", Source, ShaderValue.From(Sample(d.PatchWorldSize)),
            ShaderValue.From(Sample(d.BubbleWorldSize)), ShaderValue.From(material.Coverage), ShaderValue.From(material.Age),
            ShaderValue.From(material.MaterialCoordinate), ShaderValue.From(materialFootprint),
            ShaderValue.From(g.Constant(new Vector2(d.PatchWorldSize, d.BubbleWorldSize))),
            ShaderValue.From(g.Constant(new Vector4(d.BreakupStrength, d.BubbleStrength, d.CoverageErosion, binding.Source.BubbleMean))),
            ShaderValue.From(g.Constant(new Vector3(options.AgeErosionStartSeconds, options.AgeErosionEndSeconds, options.MaximumAgeCoverageLoss))));
    }

    private static void Require<T>(ShaderGraphBuilder graph, ShaderExpr<T> expression, ShaderValueType type) where T : struct
    {
        if (!ReferenceEquals(expression.Builder, graph)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Foam material inputs must belong to the bound graph.");
        var node = graph.Node(expression.NodeId);
        if (node.Type != type || node.Semantic != ShaderSemantic.None)
            throw ShaderErrors.Fail("WATER_FOAM_MATERIAL_DETAIL_MEANING", "Material coordinates, age, coverage and footprint are numerical plane values.", node);
    }
}
