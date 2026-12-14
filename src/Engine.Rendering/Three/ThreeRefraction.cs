using Engine.Rendering;
using Rgba = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat4>;
using Scalar = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat>;

namespace Engine.Three;

public static partial class THREE
{
    internal sealed partial class ThreeForwardMaterial
    {
        // Trace a single dielectric interface in world space, then project into the
        // active view's opaque snapshot. Keep the read in IR for scheduling and validation.
        private static ShaderMaterialSurface AddRefractedLight(ShaderGraphBuilder g, ShaderMaterialSurface surface,
            Scalar ior, Scalar thickness, Scalar transmission, Rgba specular)
        {
            var view = g.ReuseInput<ShaderFloat3>("worldViewDirection", ShaderSemantic.WorldDirection);
            var world = g.ReuseInput<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
            g.EnsureNative(new("threeVolumeCosine", ShaderValueType.Float, ShaderSemantic.None,
                [new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal), new("v", ShaderValueType.Float3, ShaderSemantic.WorldDirection)],
                "saturate(dot(normalize(n),v))", [ShaderStage.Fragment], ["float32"]));
            var cosine = g.Call<ShaderFloat>("threeVolumeCosine", MapSource, ShaderValue.From(surface.Normal), ShaderValue.From(view));
            g.EnsureNative(new("threeVolumeExit", ShaderValueType.Float3, ShaderSemantic.None,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition), new("n", ShaderValueType.Float3, ShaderSemantic.WorldNormal),
                    new("v", ShaderValueType.Float3, ShaderSemantic.WorldDirection), new("c", ShaderValueType.Float),
                    new("eta", ShaderValueType.Float), new("distance", ShaderValueType.Float), new("scale", ShaderValueType.Float3)],
                "p + scale * distance * ((eta*c - sqrt(max(0.0, 1.0-eta*eta*(1.0-c*c))))*normalize(n) - eta*v)",
                [ShaderStage.Fragment], ["float32"]));
            var exit = g.Call<ShaderFloat3>("threeVolumeExit", MapSource, ShaderValue.From(world), ShaderValue.From(surface.Normal),
                ShaderValue.From(view), ShaderValue.From(cosine), ShaderValue.From(g.Divide(g.Constant(1f), ior)), ShaderValue.From(thickness),
                ShaderValue.From(g.Input<ShaderFloat3>(MaterialSceneSampling.VolumeScale)));
            Rgba Column(int i) => g.ReuseInput<ShaderFloat4>(MaterialShaderAuthoring.CameraProjectionColumns[i], ShaderSemantic.None);
            Rgba Project(ShaderExpr<ShaderFloat3> point)
            {
                var xyz = g.Compose(point, g.Constant(1f));
                var clip = Column(3);
                for (int axis = 0; axis < 3; axis++) clip = g.Add(clip, g.Scale(Column(axis), g.Component(xyz, axis)));
                return clip;
            }
            // Project the entry point too. A screenUv input would require a second
            // push constant block alongside the Forward environment draw parameters.
            g.EnsureNative(new("threeVolumeEntry", ShaderValueType.Float3, ShaderSemantic.None,
                [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "p", [ShaderStage.Fragment], ["float32"]));
            var entry = g.Call<ShaderFloat3>("threeVolumeEntry", MapSource, ShaderValue.From(world));
            g.EnsureNative(new("threeVolumeUv", ShaderValueType.Float2, ShaderSemantic.None,
                [new("p", ShaderValueType.Float4), new("start", ShaderValueType.Float4)],
                "saturate(0.5 + 0.5*(p.w > 1e-6 ? p.xy/p.w : start.xy/max(start.w,1e-6)))", [ShaderStage.Fragment], ["float32"]));
            var uv = g.Call<ShaderFloat2>("threeVolumeUv", MapSource, ShaderValue.From(Project(exit)), ShaderValue.From(Project(entry)));
            // The material supplies the relative blur. Only the active snapshot knows its width.
            var geometric = g.Input<ShaderFloat3>(MaterialShaderAuthoring.ViewNormalInput);
            g.EnsureNative(new("threeNormalSpread", ShaderValueType.Float3, ShaderSemantic.None,
                [new("n", ShaderValueType.Float3)], "max(abs(ddx(n)),abs(ddy(n)))", [ShaderStage.Fragment], ["float32"]));
            var spread = g.Call<ShaderFloat3>("threeNormalSpread", MapSource, ShaderValue.From(geometric));
            g.EnsureNative(new(MaterialSceneSampling.VolumeBlur, ShaderValueType.Float, ShaderSemantic.None,
                [new("rough", ShaderValueType.Float), new("ior", ShaderValueType.Float), new("spread", ShaderValueType.Float3)],
                MaterialSceneSampling.VolumeBlurExpression, [ShaderStage.Fragment], ["float32"]));
            var blur = g.Call<ShaderFloat>(MaterialSceneSampling.VolumeBlur, MapSource,
                ShaderValue.From(surface.Roughness), ShaderValue.From(ior), ShaderValue.From(spread));
            var incident = g.Rgb(g.Sample(g.MaterialOpaqueColor(), uv, blur, MapSource));
            // Split-sum fit, as in ScreenReflectionComposition. The reflection
            // sees the unscaled surface roughness, even for an IOR close to one.
            g.EnsureNative(new("threeVolumeDfg", ShaderValueType.Float, ShaderSemantic.None,
                [new("c", ShaderValueType.Float), new("r", ShaderValueType.Float)],
                "1.04 * ((1-r)*min(exp2(-9.28*c),(1-r)*(1-r)) + .0425 - .0275*r)",
                [ShaderStage.Fragment], ["float32"]));
            g.EnsureNative(new("threeVolumeRoughness", ShaderValueType.Float, ShaderSemantic.None,
                [new("rough", ShaderValueType.Float), new("spread", ShaderValueType.Float3)],
                MaterialSceneSampling.VolumeRoughnessExpression, [ShaderStage.Fragment], ["float32"]));
            var rough = g.Call<ShaderFloat>("threeVolumeRoughness", MapSource,
                ShaderValue.From(surface.Roughness), ShaderValue.From(spread));
            var dfg = g.Call<ShaderFloat>("threeVolumeDfg", MapSource, ShaderValue.From(cosine), ShaderValue.From(rough));
            g.EnsureNative(new("threeVolumeWeight", ShaderValueType.Float3, ShaderSemantic.None,
                [new("r", ShaderValueType.Float), new("d", ShaderValueType.Float), new("ior", ShaderValueType.Float),
                    new("spec", ShaderValueType.Float4), new("baseRgb", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("metal", ShaderValueType.Float)],
                "1 - (1.04-.572*r-d)*lerp(spec.rgb*spec.a*pow((ior-1)/(ior+1),2.0),baseRgb,metal) - (d+.022*r-.04)*lerp(spec.a,1.0,metal)",
                [ShaderStage.Fragment], ["float32"]));
            var weight = g.Call<ShaderFloat3>("threeVolumeWeight", MapSource, ShaderValue.From(rough), ShaderValue.From(dfg),
                ShaderValue.From(ior), ShaderValue.From(specular), ShaderValue.From(g.Rgb(surface.BaseColor)), ShaderValue.From(surface.Metallic));
            var factor = g.Multiply(transmission, g.Subtract(g.Constant(1f), surface.Metallic));
            var through = g.Multiply(g.Multiply(incident, g.Rgb(surface.BaseColor)), g.Scale(weight, factor));
            return surface with { Emission = g.Add(surface.Emission, through) };
        }
    }
}
