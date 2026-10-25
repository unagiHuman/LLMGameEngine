using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Packed world height and X/Z gradient; terrain height/gradient use the same Y-up world frame.</summary>
public readonly record struct OceanDepthEnvelopeInput(ShaderExpr<ShaderFloat3> HeightGradient,
    ShaderExpr<ShaderFloat> GroundHeight, ShaderExpr<ShaderFloat3> GroundGradient);
/// <summary>Requested minus represented height/gradient may have either sign; the base Normal is world-space.</summary>
public readonly record struct OceanResidualNormalInput(ShaderExpr<ShaderFloat3> BaseNormal,
    ShaderExpr<ShaderFloat3> ResidualHeightGradient);
/// <summary>World position/Normal from one represented surface plus an explicitly chosen optical residual.</summary>
public readonly record struct OceanOpticalMicroSurfaceInput(ShaderExpr<ShaderFloat3> Position,
    ShaderExpr<ShaderFloat3> Normal, ShaderExpr<ShaderFloat3> ResidualHeightGradient);
public enum OceanFoamCoverageShape { Squared, Boosted }
/// <summary>Coverage response and its derivative with respect to the supplied effective coverage.</summary>
public readonly record struct OceanFoamCoverageResult(ShaderExpr<ShaderFloat> Value, ShaderExpr<ShaderFloat> Derivative);

/// <summary>Public standard-C# wave, foam and optics components built solely on the typed expression API.
/// Factory options are explicit C# structural choices, baked into the declaration; none is an implicit Uniform.
/// Compose once and reuse the returned fields, or exchange a component with the same port contract.</summary>
public static class OceanShaderComponents
{
    /// <summary>Apply a cubic depth envelope and its terrain-gradient product rule to (height,dHeight/dX,dHeight/dZ).
    /// FullWaveDepth is a finite positive host value; its float32 coefficients must remain finite.</summary>
    public static ShaderComponent<OceanDepthEnvelopeInput, ShaderExpr<ShaderFloat3>> CreateDepthEnvelope(float fullWaveDepth)
    {
        if (!float.IsFinite(fullWaveDepth) || fullWaveDepth <= 0)
            throw new RenderContractException("OCEAN_COMPONENT_DEPTH");
        if (!float.IsFinite(-1f / fullWaveDepth) || !float.IsFinite(-6f / fullWaveDepth))
            throw new RenderContractException("OCEAN_COMPONENT_DEPTH_COEFFICIENT");
        return new(new("OceanDepthEnvelope",
            [ShaderComponentPort.Value<ShaderFloat3>("HeightGradient"), ShaderComponentPort.Value<ShaderFloat>("GroundHeight"), ShaderComponentPort.Value<ShaderFloat3>("GroundGradient")],
            [ShaderComponentPort.Value<ShaderFloat3>("HeightGradient")]),
            i => new([ShaderComponentValue.From("HeightGradient", i.HeightGradient), ShaderComponentValue.From("GroundHeight", i.GroundHeight), ShaderComponentValue.From("GroundGradient", i.GroundGradient)]),
            o => new([ShaderComponentValue.From("HeightGradient", o)]), (g, i) =>
            {
                var s = g.Saturate(g.Scale(i.GroundHeight, g.Constant(-1f / fullWaveDepth)));
                var oneMinus = g.Subtract(g.Constant(1f), s);
                var envelope = g.Multiply(g.Multiply(s, s), g.Subtract(g.Constant(3f), g.Multiply(g.Constant(2f), s)));
                var derivative = g.Multiply(g.Multiply(s, oneMinus), g.Constant(-6f / fullWaveDepth));
                var height = g.Dot(i.HeightGradient, g.Constant(Vector3.UnitX));
                var slopeX = g.Dot(i.HeightGradient, g.Constant(Vector3.UnitY));
                var slopeZ = g.Dot(i.HeightGradient, g.Constant(Vector3.UnitZ));
                var ax = g.Multiply(derivative, g.Dot(i.GroundGradient, g.Constant(Vector3.UnitX)));
                var az = g.Multiply(derivative, g.Dot(i.GroundGradient, g.Constant(Vector3.UnitZ)));
                var filteredHeight = g.Multiply(envelope, height);
                var filteredX = g.Add(g.Multiply(envelope, slopeX), g.Multiply(height, ax));
                var filteredZ = g.Add(g.Multiply(envelope, slopeZ), g.Multiply(height, az));
                return g.Add(g.Add(g.Scale(g.Constant(Vector3.UnitX), filteredHeight), g.Scale(g.Constant(Vector3.UnitY), filteredX)),
                    g.Scale(g.Constant(Vector3.UnitZ), filteredZ));
            });
    }

    /// <summary>Combine a chosen residual gradient with the base Normal. UpwardOnly gates its contribution with
    /// max(baseNormal.Y,0); Signed uses baseNormal.Y directly. NormalizeBaseNormal is a host structural policy.</summary>
    public static ShaderComponent<OceanResidualNormalInput, ShaderExpr<ShaderFloat3>> CreateResidualNormal(
        bool normalizeBaseNormal = false, bool upwardOnly = true)
        => new(new("OceanResidualNormal",
            [ShaderComponentPort.Value<ShaderFloat3>("BaseNormal", ShaderSemantic.WorldNormal), ShaderComponentPort.Value<ShaderFloat3>("Residual")],
            [ShaderComponentPort.Value<ShaderFloat3>("Normal", ShaderSemantic.WorldNormal)]),
            i => new([ShaderComponentValue.From("BaseNormal", i.BaseNormal), ShaderComponentValue.From("Residual", i.ResidualHeightGradient)]),
            o => new([ShaderComponentValue.From("Normal", o)]), (g, i) =>
            {
                var packed = i.ResidualHeightGradient;
                var slope = g.Add(g.Scale(g.Constant(Vector3.UnitX, ShaderSemantic.WorldNormal), g.Dot(packed, g.Constant(Vector3.UnitY))),
                    g.Scale(g.Constant(Vector3.UnitZ, ShaderSemantic.WorldNormal), g.Dot(packed, g.Constant(Vector3.UnitZ))));
                var basis = normalizeBaseNormal
                    ? g.Scale(i.BaseNormal, g.Pow(g.Max(g.Dot(i.BaseNormal, i.BaseNormal), g.Constant(1e-12f)), g.Constant(-.5f))) : i.BaseNormal;
                var gate = upwardOnly ? g.Max(g.Dot(basis, g.Constant(Vector3.UnitY)), g.Constant(0f)) : g.Dot(basis, g.Constant(Vector3.UnitY));
                var combined = g.Subtract(basis, g.Scale(slope, gate));
                return g.Scale(combined, g.Pow(g.Max(g.Dot(combined, combined), g.Constant(1e-12f)), g.Constant(-.5f)));
            });

    /// <summary>Shape the already authored effective coverage (typically stored coverage times age fade).
    /// This does not clamp, invent an age, modify transport state or remove the derivative output.</summary>
    public static ShaderComponent<ShaderExpr<ShaderFloat>, OceanFoamCoverageResult> CreateCoverageCore(OceanFoamCoverageShape shape)
    {
        if (!Enum.IsDefined(shape)) throw new RenderContractException("OCEAN_COMPONENT_COVERAGE_SHAPE");
        return new(new("OceanFoamCoverageCore", [ShaderComponentPort.Value<ShaderFloat>("EffectiveCoverage")],
            [ShaderComponentPort.Value<ShaderFloat>("Value"), ShaderComponentPort.Value<ShaderFloat>("Derivative")]),
            i => new([ShaderComponentValue.From("EffectiveCoverage", i)]),
            o => new([ShaderComponentValue.From("Value", o.Value), ShaderComponentValue.From("Derivative", o.Derivative)]), (g, i) =>
                shape == OceanFoamCoverageShape.Boosted
                    ? new(g.Multiply(i, g.Subtract(g.Constant(1.8f), g.Scale(i, g.Constant(.8f)))),
                        g.Subtract(g.Constant(1.8f), g.Scale(i, g.Constant(1.6f))))
                    : new(g.Multiply(i, i), g.Scale(i, g.Constant(2f))));
    }

    /// <summary>Add residual height to represented Position before constructing the signed-Y residual Normal.
    /// This keeps caustics' signed policy distinct from the upward-only visible shading policy.</summary>
    public static ShaderComponent<OceanOpticalMicroSurfaceInput, ShaderOceanRenderedSurfaceSample> CreateOpticalMicroSurface()
        => new(new("OceanOpticalMicroSurface",
            [ShaderComponentPort.Value<ShaderFloat3>("Position", ShaderSemantic.WorldPosition), ShaderComponentPort.Value<ShaderFloat3>("Normal", ShaderSemantic.WorldNormal),
             ShaderComponentPort.Value<ShaderFloat3>("Residual")],
            [ShaderComponentPort.Value<ShaderFloat3>("Position", ShaderSemantic.WorldPosition), ShaderComponentPort.Value<ShaderFloat3>("Normal", ShaderSemantic.WorldNormal)]),
            i => new([ShaderComponentValue.From("Position", i.Position), ShaderComponentValue.From("Normal", i.Normal), ShaderComponentValue.From("Residual", i.ResidualHeightGradient)]),
            o => new([ShaderComponentValue.From("Position", o.Position), ShaderComponentValue.From("Normal", o.Normal)]), (g, i) =>
            {
                var ripple = i.ResidualHeightGradient;
                var point = g.Add(i.Position, g.Scale(g.Constant(Vector3.UnitY), g.Dot(ripple, g.Constant(Vector3.UnitX))));
                var slope = g.Add(g.Scale(g.Constant(Vector3.UnitX, ShaderSemantic.WorldNormal), g.Dot(ripple, g.Constant(Vector3.UnitY))),
                    g.Scale(g.Constant(Vector3.UnitZ, ShaderSemantic.WorldNormal), g.Dot(ripple, g.Constant(Vector3.UnitZ))));
                var combined = g.Subtract(i.Normal, g.Scale(slope, g.Dot(i.Normal, g.Constant(Vector3.UnitY))));
                return new(point, g.Scale(combined, g.Pow(g.Max(g.Dot(combined, combined), g.Constant(1e-12f)), g.Constant(-.5f))));
            });
}
