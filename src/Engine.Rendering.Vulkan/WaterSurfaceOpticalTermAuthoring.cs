using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public static partial class WaterSurfaceAuthoring
{
    private static ShaderExpr<ShaderFloat4> SharedOpticalBlend(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat4> accepted, ShaderExpr<ShaderFloat4> fallback, ShaderExpr<ShaderFloat4> reflection,
        ShaderExpr<ShaderFloat4> signal, ShaderExpr<ShaderFloat> path, ShaderExpr<ShaderFloat> confidence,
        ShaderExpr<ShaderFloat3> absorption, ShaderExpr<ShaderFloat3> scatter, ShaderExpr<ShaderFloat3> foam,
        ShaderExpr<ShaderFloat> ior, ShaderExpr<ShaderFloat> cosine, ShaderExpr<ShaderFloat> weighted,
        ShaderExpr<ShaderFloat3>? transmissionRadiance = null)
    {
        var g = b.Graph;
        Native(g, "waterAppearanceTransmittance", ShaderValueType.Float3, ShaderSemantic.None,
            [new("a", ShaderValueType.Float3), new("path", ShaderValueType.Float)],
            "exp(-min(a*path,float3(80.0)))");
        ShaderExpr<ShaderFloat3> Transmission(ShaderExpr<ShaderFloat> distance)
            => g.Divide(g.Call<ShaderFloat3>("waterAppearanceTransmittance", null,
                ShaderValue.From(absorption), ShaderValue.From(distance)), g.Constant(Vector3.One));
        var fallbackTransmission = Transmission(path);
        var acceptedTransmission = Transmission(g.Component(signal, 2));
        // Keep the legacy pow operation and arithmetic order. The identical f0 is declared once.
        var one = g.Constant(1f);
        var f0 = g.Pow(g.Divide(g.Subtract(ior, one), g.Add(ior, one)), g.Constant(2f));
        Native(g, "waterAppearanceOpticalFresnel", ShaderValueType.Float, ShaderSemantic.None,
            [new("f0", ShaderValueType.Float), new("cosine", ShaderValueType.Float)],
            "f0+(1.0-f0)*pow(1.0-cosine,5.0)");
        var fresnel = g.Divide(g.Call<ShaderFloat>("waterAppearanceOpticalFresnel", null,
            ShaderValue.From(f0), ShaderValue.From(cosine)), one);
        Native(g, "waterAppearanceOpticalBlendShared", ShaderValueType.Float4, ShaderSemantic.LinearColor,
            [new("accepted", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("fallback", ShaderValueType.Float4, ShaderSemantic.LinearColor),
             new("reflection", ShaderValueType.Float4, ShaderSemantic.LinearColor), new("s", ShaderValueType.Float4),
             new("fallbackTransmission", ShaderValueType.Float3), new("acceptedTransmission", ShaderValueType.Float3),
             new("confidence", ShaderValueType.Float), new("scatter", ShaderValueType.Float3, ShaderSemantic.LinearColor),
             new("foam", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("fresnel", ShaderValueType.Float), new("weighted", ShaderValueType.Float),
             .. transmissionRadiance is null ? Array.Empty<ShaderNativeParameter>() : [new("transmission", ShaderValueType.Float3, ShaderSemantic.LinearColor)]],
            "float4(lerp(" + (transmissionRadiance is null ? "" : "(")
            + "lerp(fallback.rgb*fallbackTransmission+scatter*(1.0-fallbackTransmission),"
            + "accepted.rgb*acceptedTransmission+scatter*(1.0-acceptedTransmission),confidence)"
            + (transmissionRadiance is null ? "" : "+transmission)")
            + "*(1.0-fresnel)+reflection.rgb*lerp(fresnel,1.0,weighted),foam,s.w),1.0)");
        return g.Divide(g.Call<ShaderFloat4>("waterAppearanceOpticalBlendShared", null, [
            ShaderValue.From(accepted), ShaderValue.From(fallback), ShaderValue.From(reflection), ShaderValue.From(signal),
            ShaderValue.From(fallbackTransmission), ShaderValue.From(acceptedTransmission), ShaderValue.From(confidence),
            ShaderValue.From(scatter), ShaderValue.From(foam), ShaderValue.From(fresnel), ShaderValue.From(weighted),
            .. transmissionRadiance is { } additional ? new[] { ShaderValue.From(additional) } : Array.Empty<ShaderValue>()]), g.Constant(Vector4.One));
    }
}
