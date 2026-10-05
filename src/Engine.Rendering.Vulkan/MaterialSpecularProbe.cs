using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One or two owned scene-reflection Cubes through ordinary Material/G-buffer Cube sampling. Specular only; diffuse, emission and direct light are explicit separate expressions.</summary>
public static class MaterialSpecularProbe
{
    /// <param name="outsideRadiance">Already shaded LinearColor radiance used outside the donor influence. It is not unweighted incident illumination.</param>
    public static ShaderExpr<ShaderFloat3> Radiance(RenderShaderBuilder builder,ShaderMaterialSurface surface,
        IEnumerable<StaticSpecularProbe> probes,float intensity=1,Vector3 outsideRadiance=default,string name="reflection")
    {
        ArgumentNullException.ThrowIfNull(builder);ArgumentNullException.ThrowIfNull(surface);
        if(builder.Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");
        return Build(builder.Graph,surface,probes,intensity,outsideRadiance,name,builder.Cube,
            (id,value)=>builder.Uniform(id,value).Expression);
    }
    public static ShaderExpr<ShaderFloat3> Radiance(RenderGBufferLightingBuilder builder,ShaderMaterialSurface surface,
        IEnumerable<StaticSpecularProbe> probes,float intensity=1,Vector3 outsideRadiance=default,string name="reflection")
    {
        ArgumentNullException.ThrowIfNull(builder);ArgumentNullException.ThrowIfNull(surface);
        return Build(builder.Graph,surface,probes,intensity,outsideRadiance,name,builder.Cube,
            (id,value)=>builder.Uniform(id,value).Expression);
    }
    private static ShaderExpr<ShaderFloat3> Build(ShaderGraphBuilder graph,ShaderMaterialSurface surface,IEnumerable<StaticSpecularProbe> probes,
        float intensity,Vector3 outside,string name,Func<string,TextureCubeAsset,ShaderSampledCube> cube,Func<string,float,ShaderExpr<ShaderFloat>> uniform)
    {
        StaticLocalProbeShader.Name(name);StaticLocalProbeShader.Values(intensity,outside);var owned=StaticLocalProbeShader.Donors(probes,p=>p.Id);
        var source=new ShaderSourceSpan("<MaterialSpecularProbe.Radiance>",Symbol:"MaterialSpecularProbe.Radiance");
        var position=graph.ReuseInput<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition,source);
        var reflection=StaticLocalProbeShader.Reflection(graph,surface.Normal,source);
        var weighted=graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor,source);var total=graph.Constant(0f,source);
        for(int index=0;index<owned.Length;index++)
        {
            var probe=owned[index];var weight=StaticLocalProbeShader.Weight(graph,position,probe.Position,probe.InfluenceRadius,source);
            var direction=StaticLocalProbeShader.Parallax(graph,position,reflection,probe,source);
            var radiance=MaterialEnvironment.SpecularRadiance(graph,surface,cube(name+"_"+index,probe.SpecularCube),probe.SpecularCube.MipCount,
                graph.Constant(1f,source),graph.Constant(0f,source),direction);
            weighted=graph.Add(weighted,graph.Scale(radiance,weight,source),source);total=graph.Add(total,weight,source);
        }
        return graph.Scale(StaticLocalProbeShader.Blend(graph,weighted,total,outside,source),uniform(name+"_intensity",intensity),source);
    }
}
