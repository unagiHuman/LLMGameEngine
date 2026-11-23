using System.Numerics;

namespace Engine.Rendering;

public static partial class MaterialEnvironmentShader
{
    internal static ShaderExpr<ShaderFloat3> MultiscatteredRadiance(ShaderGraphBuilder graph, ShaderMaterialSurface surface,
        ShaderSampledCube diffuse, ShaderSampledCube specular, ShaderSampled2D lookup, int specularMips,
        ShaderExpr<ShaderFloat> intensity, ShaderExpr<ShaderFloat> worldToEnvironmentYaw)
    {
        var source = new ShaderSourceSpan("<MaterialEnvironment.Radiance(Cook)>", Symbol: "MaterialEnvironment.Radiance");
        EnsureDirections(graph, source);
        EnsureMultiscatterFunctions(graph, source);

        var view = graph.ReuseInput<ShaderFloat3>("worldViewDirection", ShaderSemantic.WorldDirection, source);
        var normal = graph.Call<ShaderFloat3>("environmentNormalize", source, ShaderValue.From(surface.Normal));
        var reflected = graph.Call<ShaderFloat3>("environmentReflect", source, ShaderValue.From(view), ShaderValue.From(surface.Normal));
        var roughness = graph.Max(graph.Saturate(surface.Roughness), graph.Constant(.045f));
        var bent = graph.Call<ShaderFloat3>("environmentBentReflection", source, ShaderValue.From(reflected), ShaderValue.From(normal), ShaderValue.From(roughness));
        bent = graph.Call<ShaderFloat3>("environmentSafeDirection", source, ShaderValue.From(bent), ShaderValue.From(normal));
        var normalDirection = graph.Call<ShaderFloat3>("environmentRotate", source, ShaderValue.From(normal), ShaderValue.From(worldToEnvironmentYaw));
        var specularDirection = graph.Call<ShaderFloat3>("environmentRotate", source, ShaderValue.From(bent), ShaderValue.From(worldToEnvironmentYaw));
        var specularLod = graph.Call<ShaderFloat>("environmentPerceptualLod", source, ShaderValue.From(roughness), ShaderValue.From(graph.Constant(specularMips - 1f)));
        var irradiance = graph.Rgb(graph.SampleCube(diffuse, normalDirection, graph.Constant(0f), source));
        var radiance = graph.Rgb(graph.SampleCube(specular, specularDirection, specularLod, source));

        var nv = graph.Saturate(graph.Dot(normal, view));
        var uv = graph.Call<ShaderFloat2>("environmentDfgUv", source, ShaderValue.From(roughness), ShaderValue.From(nv));
        var dfg = graph.Call<ShaderFloat2>("environmentDecodeDfg", source, ShaderValue.From(graph.Sample(lookup, uv, graph.Constant(0f), source)));
        var missing = graph.Call<ShaderFloat>("environmentMissingEnergy", source, ShaderValue.From(dfg));
        var baseColor = graph.Rgb(surface.BaseColor);
        var dielectric = Terms(graph.Constant(new Vector3(.04f), ShaderSemantic.LinearColor));
        var metal = Terms(baseColor);
        var single = graph.Lerp(dielectric.Single, metal.Single, surface.Metallic);
        var multiple = graph.Lerp(dielectric.Multiple, metal.Multiple, surface.Metallic);
        var albedo = graph.Call<ShaderFloat3>("environmentDiffuseAlbedo", source, ShaderValue.From(baseColor), ShaderValue.From(surface.Metallic),
            ShaderValue.From(dielectric.Single), ShaderValue.From(dielectric.Multiple));
        return graph.Scale(graph.Add(graph.Multiply(radiance, single), graph.Multiply(irradiance, graph.Add(multiple, albedo))), intensity, source);

        (ShaderExpr<ShaderFloat3> Single, ShaderExpr<ShaderFloat3> Multiple) Terms(ShaderExpr<ShaderFloat3> f0)
        {
            var first = graph.Call<ShaderFloat3>("environmentSingleScatter", source, ShaderValue.From(f0), ShaderValue.From(dfg));
            var average = graph.Call<ShaderFloat3>("environmentAverageFresnel", source, ShaderValue.From(f0));
            var repeated = graph.Call<ShaderFloat3>("environmentMultiScatter", source, ShaderValue.From(first), ShaderValue.From(average), ShaderValue.From(missing));
            return (first, repeated);
        }
    }

    private static void EnsureMultiscatterFunctions(ShaderGraphBuilder graph, ShaderSourceSpan source)
    {
        ShaderNativeParameter Scalar(string name) => new(name, ShaderValueType.Float);
        ShaderNativeParameter Dfg() => new("dfg", ShaderValueType.Float2);
        ShaderNativeParameter Color(string name) => new(name, ShaderValueType.Float3, ShaderSemantic.LinearColor);
        ShaderNativeParameter Direction(string name) => new(name, ShaderValueType.Float3, ShaderSemantic.WorldDirection);
        void Native(string name, ShaderValueType type, ShaderSemantic semantic, params ShaderNativeParameter[] parameters)
            => graph.EnsureNative(new(name, type, semantic, parameters, ReadBrdfExpression(MultiscatterSource.Value, name), [ShaderStage.Fragment], []) { Source = source });

        Native("environmentDfgUv", ShaderValueType.Float2, ShaderSemantic.None, Scalar("rough"), Scalar("nv"));
        Native("environmentDecodeDfg", ShaderValueType.Float2, ShaderSemantic.None, new ShaderNativeParameter("packed", ShaderValueType.Float4));
        Native("environmentMissingEnergy", ShaderValueType.Float, ShaderSemantic.None, Dfg());
        Native("environmentSingleScatter", ShaderValueType.Float3, ShaderSemantic.LinearColor, Color("f0"), Dfg());
        Native("environmentAverageFresnel", ShaderValueType.Float3, ShaderSemantic.LinearColor, Color("f0"));
        Native("environmentMultiScatter", ShaderValueType.Float3, ShaderSemantic.LinearColor, Color("single"), Color("average"), Scalar("missing"));
        Native("environmentDiffuseAlbedo", ShaderValueType.Float3, ShaderSemantic.LinearColor, Color("base"), Scalar("metal"), Color("single"), Color("multiple"));
        Native("environmentPerceptualLod", ShaderValueType.Float, ShaderSemantic.None, Scalar("rough"), Scalar("maxMip"));
        Native("environmentBentReflection", ShaderValueType.Float3, ShaderSemantic.WorldDirection, Direction("reflected"), Direction("normal"), Scalar("rough"));
        Native("environmentSafeDirection", ShaderValueType.Float3, ShaderSemantic.WorldDirection, Direction("direction"), Direction("fallback"));
    }
}
