using System.Numerics;

namespace Engine.Rendering;

/// <summary>One explicitly declared directional-light response. Uses the same GGX/Schlick curve and .045
/// roughness floor as MaterialLighting.Direct, while leaving Light selection and all other terms to the author.</summary>
public static class DirectionalLightShader
{
    private const string NaN = "asfloat(2143289344)";
    private static readonly ShaderSourceSpan Source = new("<DirectionalLightShader>", Symbol: "DirectionalLightShader");

    /// <summary>The numerical direction must be a finite unit surface-to-light vector. Radiance is LinearColor.
    /// This returns only this light's diffuse plus direct specular response, without emission, IBL or any Shadow.</summary>
    public static ShaderExpr<ShaderFloat3> Direct(ShaderGraphBuilder graph, ShaderMaterialSurface surface,
        ShaderExpr<ShaderFloat3> viewDirection, ShaderExpr<ShaderFloat3> directionToLight,
        ShaderExpr<ShaderFloat3> radiance)
    {
        ArgumentNullException.ThrowIfNull(graph); ArgumentNullException.ThrowIfNull(surface);
        Register(graph);
        var n = graph.Call<ShaderFloat3>("directionalLightNormal", Source, ShaderValue.From(surface.Normal));
        var v = graph.Call<ShaderFloat3>("directionalLightView", Source, ShaderValue.From(viewDirection));
        var l = graph.Call<ShaderFloat3>("directionalLightDirection", Source, ShaderValue.From(directionToLight));
        var geometry = graph.Call<ShaderFloat4>("directionalLightGeometry", Source,
            ShaderValue.From(n), ShaderValue.From(v), ShaderValue.From(l));
        var specular = graph.Call<ShaderFloat>("directionalLightSpecular", Source, ShaderValue.From(surface.Roughness), ShaderValue.From(geometry));
        var rgb = graph.Call<ShaderFloat3>("directionalLightResponse", Source, ShaderValue.From(surface.BaseColor),
            ShaderValue.From(surface.Metallic), ShaderValue.From(geometry), ShaderValue.From(specular), ShaderValue.From(radiance));
        // Keep failures observable even when the authored caller later assigns this light zero weight.
        return graph.Divide(rgb, graph.Constant(Vector3.One, source: Source), Source);
    }

    private static void Register(ShaderGraphBuilder graph)
    {
        Function(graph, "directionalLightNormal", ShaderValueType.Float3, ShaderSemantic.WorldNormal,
            [new("value", ShaderValueType.Float3, ShaderSemantic.WorldNormal)],
            "(" + Finite("value") + "&&" + Finite("dot(value,value)") + "&&dot(value,value)>=1e-8?normalize(value):float3(" + NaN + "))");
        Function(graph, "directionalLightView", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("value", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "(" + Finite("value") + "&&" + Finite("dot(value,value)") + "&&dot(value,value)>=1e-8?normalize(value):float3(" + NaN + "))");
        Function(graph, "directionalLightDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
            [new("value", ShaderValueType.Float3)],
            "(" + Finite("value") + "&&abs(dot(value,value)-1.0)<=0.0001?value:float3(" + NaN + "))");
        // Pure half-vector arithmetic has no independent input or public expression handle. Fold it
        // into the two geometry dots, retaining normalizedOr's exact opposite-direction fallback.
        string half = "(dot(view+light,view+light)>=1e-8?normalize(view+light):normal)";
        Function(graph, "directionalLightGeometry", ShaderValueType.Float4, ShaderSemantic.None,
            [new("normal", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("view", ShaderValueType.Float3, ShaderSemantic.WorldDirection),
             new("light", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
            "(" + Finite("normal") + "&&" + Finite("view") + "&&" + Finite("light")
            + "?float4(max(dot(normal,view),0.0),max(dot(normal,light),0.0),max(dot(normal," + half + "),0.0),max(dot(view," + half + "),0.0)):float4(" + NaN + "))");
        string rough = "max(roughness,0.045)", alphaSquared = "pow(" + rough + ",4.0)";
        string denominator = "(geometry.z*geometry.z*(" + alphaSquared + "-1.0)+1.0)";
        string distribution = "(" + alphaSquared + "/(3.141592653589793*" + denominator + "*" + denominator + "))";
        string k = "((" + rough + "+1.0)*(" + rough + "+1.0)/8.0)";
        string visibility = "((geometry.x/(geometry.x*(1.0-" + k + ")+" + k + "))*(geometry.y/(geometry.y*(1.0-" + k + ")+" + k + ")))";
        Function(graph, "directionalLightSpecular", ShaderValueType.Float, ShaderSemantic.None,
            [new("roughness", ShaderValueType.Float), new("geometry", ShaderValueType.Float4)],
            "(" + Finite("roughness") + "&&roughness>=0.0&&roughness<=1.0&&" + Finite("geometry")
            + "?(geometry.x>0.0&&geometry.y>0.0?" + distribution + "*" + visibility + "/max(4.0*geometry.x*geometry.y,0.0001):0.0):" + NaN + ")");
        string f0 = "lerp(float3(0.04),color.rgb,metallic)";
        string fresnel = "(" + f0 + "+(1.0-" + f0 + ")*pow(1.0-geometry.w,5.0))";
        Function(graph, "directionalLightResponse", ShaderValueType.Float3, ShaderSemantic.LinearColor,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("metallic", ShaderValueType.Float),
             new("geometry", ShaderValueType.Float4), new("specular", ShaderValueType.Float), new("radiance", ShaderValueType.Float3, ShaderSemantic.LinearColor)],
            "(" + Finite("color") + "&&all(color.rgb>=0.0)&&" + Finite("metallic") + "&&metallic>=0.0&&metallic<=1.0"
            + "&&" + Finite("geometry") + "&&" + Finite("specular") + "&&" + Finite("radiance") + "&&all(radiance>=0.0)"
            + "?((1.0-" + fresnel + ")*(1.0-metallic)*color.rgb/3.141592653589793+specular*" + fresnel + ")*radiance*geometry.y:float3(" + NaN + "))");
    }

    private static string Finite(string value) => "all((asuint(" + value + ")&2139095040)!=2139095040)";
    private static void Function(ShaderGraphBuilder graph, string name, ShaderValueType type, ShaderSemantic semantic,
        ShaderNativeParameter[] parameters, string expression)
        => graph.EnsureNative(new(name, type, semantic, parameters, expression, [ShaderStage.Compute, ShaderStage.Fragment], ["float32"]) { Source = Source });
}
