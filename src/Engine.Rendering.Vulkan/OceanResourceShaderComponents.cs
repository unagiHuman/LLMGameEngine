using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Real owned Data texture, plane-metres material coordinate and already-authored explicit LOD.
/// The caller owns sampler/asset policy; a graph handle alone does not certify Repeat or mip availability.</summary>
public readonly record struct OceanPeriodicFoamSampleInput(ShaderSampled2D Texture,
    ShaderExpr<ShaderFloat2> MaterialCoordinate, ShaderExpr<ShaderFloat> Lod);

/// <summary>Owned foam detail binding and numerical mean-cohort values. No hidden material reader or clock.</summary>
public readonly record struct OceanMaterialFoamDetailInput(WaterFoamDetailBinding Binding,
    ShaderWaterFoamMaterialSample Material, ShaderExpr<ShaderFloat> MaterialFootprint);

/// <summary>Ocean components with explicitly projected real sampled resources. Resource declarations and
/// parameters are created by the caller; each body retains the existing expression/read order and guards.</summary>
public static class OceanResourceShaderComponents
{
    /// <summary>Map plane-metres coordinates to tile UV, then read the supplied Data texture at the supplied LOD.
    /// TileWorldSize is a static C# coefficient; this component neither creates LOD nor chooses a sampler.</summary>
    public static ShaderComponent<OceanPeriodicFoamSampleInput, ShaderExpr<ShaderFloat4>> CreatePeriodicFoamSample(float tileWorldSize)
    {
        if (!float.IsFinite(tileWorldSize) || tileWorldSize <= 0)
            throw new RenderContractException("OCEAN_COMPONENT_TILE_SIZE");
        if (!float.IsFinite(1f / tileWorldSize))
            throw new RenderContractException("OCEAN_COMPONENT_TILE_COEFFICIENT");
        return new(new("OceanPeriodicFoamSample",
            [ShaderComponentPort.Value<ShaderFloat2>("MaterialCoordinate"), ShaderComponentPort.Value<ShaderFloat>("Lod")],
            [ShaderComponentPort.Value<ShaderFloat4>("Sample")],
            [new("DetailTexture", "texture2D", ShaderValueType.Float4, ShaderSemantic.None)],
            [ShaderStage.Compute, ShaderStage.Fragment]),
            i => new([ShaderComponentValue.From("MaterialCoordinate", i.MaterialCoordinate), ShaderComponentValue.From("Lod", i.Lod)],
                [ShaderComponentResource.From("DetailTexture", i.Texture)]),
            o => new([ShaderComponentValue.From("Sample", o)]),
            (g, i) => g.Sample(i.Texture, g.Scale(i.MaterialCoordinate, g.Constant(1f / tileWorldSize)), i.Lod));
    }

    /// <summary>Reuse the existing two-read material coverage helper, including its age/filter/range guards.
    /// Options are a validated static C# snapshot; width and BubbleMean come from the explicit owned Binding.</summary>
    public static ShaderComponent<OceanMaterialFoamDetailInput, ShaderExpr<ShaderFloat>> CreateMaterialFoamDetail(
        WaterFoamMaterialDetailOptions? options = null)
    {
        var policy = (options ?? new()) with { }; policy.Validate();
        return new(new("OceanMaterialFoamDetail",
            [ShaderComponentPort.Value<ShaderFloat>("Coverage"), ShaderComponentPort.Value<ShaderFloat>("Age"),
             ShaderComponentPort.Value<ShaderFloat2>("MaterialCoordinate"), ShaderComponentPort.Value<ShaderFloat>("MaterialFootprint")],
            [ShaderComponentPort.Value<ShaderFloat>("Coverage")],
            [new("DetailTexture", "texture2D", ShaderValueType.Float4, ShaderSemantic.None)],
            [ShaderStage.Compute, ShaderStage.Fragment]),
            i => MaterialBindings(i), o => new([ShaderComponentValue.From("Coverage", o)]),
            (_, i) => i.Binding.SampleMaterialCoverage(i.Material, i.MaterialFootprint, policy));
    }

    private static ShaderComponentBindings MaterialBindings(OceanMaterialFoamDetailInput input)
    {
        ArgumentNullException.ThrowIfNull(input.Binding); ArgumentNullException.ThrowIfNull(input.Material);
        return new([ShaderComponentValue.From("Coverage", input.Material.Coverage), ShaderComponentValue.From("Age", input.Material.Age),
            ShaderComponentValue.From("MaterialCoordinate", input.Material.MaterialCoordinate), ShaderComponentValue.From("MaterialFootprint", input.MaterialFootprint)],
            [ShaderComponentResource.From("DetailTexture", input.Binding.Texture)]);
    }
}
