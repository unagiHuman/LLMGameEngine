using System.Numerics;

namespace Engine.Rendering;

/// <summary>Explicit finite receiver-to-sun Beer–Lambert recipe. This affects one authored direct-light term;
/// it neither changes the shaded total nor adds a new fixed Pass or a cloud Shadow-map Backend.</summary>
public static class CloudGroundShadowShader
{
    private const string NaN = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<CloudGroundShadowShader>", Symbol: "CloudGroundShadowShader");

    /// <summary>Integrate the Box intersection from any finite WorldPosition toward the declared unit Sun.
    /// Midpoint density quadrature is explicit (4/8/16). Coverage zero, vacuum and no intersection are identity.
    /// Scattering, phase, solar energy, IBL and view direction do not participate.</summary>
    public static ShaderExpr<ShaderFloat3> Transmittance(ShaderGraphBuilder graph,
        ShaderExpr<ShaderFloat3> receiverWorldPosition, ShaderVolumetricCloudParameters medium,
        VolumetricCloudDensityBuilder density, int steps = 8)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(medium); ArgumentNullException.ThrowIfNull(density);
        // A miss has zero integration length. Bound its inactive queries to a finite Box point so a density
        // defined on the declared cloud domain remains usable. Active samples are already inside that Box.
        Function(graph, "cloudGroundDensityQuery", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("position", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("minimum", ShaderValueType.Float3), new("maximum", ShaderValueType.Float3)],
            "(" + Finite("position") + "&&" + Finite("minimum") + "&&" + Finite("maximum")
            + "&&all(maximum>minimum)&&all(abs(minimum)<=1000000.0)&&all(abs(maximum)<=1000000.0)"
            + "?clamp(position,minimum,maximum):float3(" + NaN + "))");
        var value = VolumetricCloudShader.SolarTransmittance(graph, receiverWorldPosition, medium,
            position => density(graph.Call<ShaderFloat3>("cloudGroundDensityQuery", Source, ShaderValue.From(position),
                ShaderValue.From(medium.LayerMinimum), ShaderValue.From(medium.LayerMaximum))), steps);
        return Unit(graph, value);
    }

    /// <summary>Multiply only the selected direct-light response by RGB cloud transmission and explicit scalar
    /// geometry visibility. All inputs are checked, even at zero light energy or zero visibility.</summary>
    public static ShaderExpr<ShaderFloat3> Apply(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> selectedDirect,
        ShaderExpr<ShaderFloat3> cloudTransmission, ShaderExpr<ShaderFloat>? geometryVisibility = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        Function(graph, "cloudGroundGeometryVisibility", ShaderValueType.Float, ShaderSemantic.None,
            [new("visibility", ShaderValueType.Float)],
            "(" + Finite("visibility") + "&&visibility>=0.0&&visibility<=1.0?visibility:" + NaN + ")");
        var visibility = graph.Call<ShaderFloat>("cloudGroundGeometryVisibility", Source,
            ShaderValue.From(geometryVisibility ?? graph.Constant(1f, Source)));
        visibility = graph.Divide(visibility, graph.Constant(1f, Source), Source);
        var result = graph.Scale(graph.Multiply(selectedDirect, Unit(graph, cloudTransmission), Source), visibility, Source);
        return graph.Divide(result, graph.Constant(Vector3.One, source: Source), Source);
    }

    private static ShaderExpr<ShaderFloat3> Unit(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat3> value)
    {
        Function(graph, "cloudGroundUnitRgb", ShaderValueType.Float3, ShaderSemantic.None,
            [new("value", ShaderValueType.Float3)],
            "(" + Finite("value") + "&&all(value>=0.0)&&all(value<=1.0)?value:float3(" + NaN + "))");
        return graph.Divide(graph.Call<ShaderFloat3>("cloudGroundUnitRgb", Source, ShaderValue.From(value)),
            graph.Constant(Vector3.One, source: Source), Source);
    }
    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Function(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute], ["float32"]) { Source = Source });
}
