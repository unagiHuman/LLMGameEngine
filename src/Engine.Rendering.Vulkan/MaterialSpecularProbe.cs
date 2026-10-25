using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>One donor's typed lookup inputs. DefaultDirection includes its declared Box approximation.
/// Direction edits do not select a donor or supply missing Capture data.</summary>
public sealed record StaticSpecularProbeDirectionContext(ShaderGraphBuilder Graph, ShaderMaterialSurface Surface,
    StaticSpecularProbe Probe, int ProbeIndex, ShaderExpr<ShaderFloat3> WorldPosition,
    ShaderExpr<ShaderFloat3> ReflectionDirection, ShaderExpr<ShaderFloat3> DefaultDirection);

public delegate ShaderExpr<ShaderFloat3> StaticSpecularProbeDirectionBuilder(StaticSpecularProbeDirectionContext context);

/// <summary>One or two owned scene-reflection Cubes through ordinary Material/G-buffer Cube sampling. Specular only; diffuse, emission and direct light are explicit separate expressions.</summary>
public static partial class MaterialSpecularProbe
{
    /// <summary>
    /// World direction used by this donor's reflection lookup, including its optional box projection.
    /// It does not apply influence/coverage weights, roughness LOD or BRDF. Authors may visualize it or
    /// connect it to an explicit Cube recipe. Box projection is an approximation to the declared bounds.
    /// </summary>
    public static ShaderExpr<ShaderFloat3> SampleDirection(RenderShaderBuilder builder,
        ShaderMaterialSurface surface, StaticSpecularProbe probe)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (builder.Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        return SampleDirection(builder.Graph, surface, probe);
    }

    /// <summary>Same lookup direction on the captured same-pixel G-buffer Surface.</summary>
    public static ShaderExpr<ShaderFloat3> SampleDirection(RenderGBufferLightingBuilder builder,
        ShaderMaterialSurface surface, StaticSpecularProbe probe)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return SampleDirection(builder.Graph, surface, probe);
    }

    private static ShaderExpr<ShaderFloat3> SampleDirection(ShaderGraphBuilder graph,
        ShaderMaterialSurface surface, StaticSpecularProbe probe)
    {
        ArgumentNullException.ThrowIfNull(surface); ArgumentNullException.ThrowIfNull(probe);
        var source = new ShaderSourceSpan("<MaterialSpecularProbe.SampleDirection>", Symbol: "MaterialSpecularProbe.SampleDirection");
        var position = graph.ReuseInput<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition, source);
        return StaticLocalProbeShader.Parallax(graph, position,
            StaticLocalProbeShader.Reflection(graph, surface.Normal, source), probe, source);
    }

    /// <summary>Build specular radiance from the declared reflection donors.</summary>
    /// <param name="builder">Material shader builder.</param>
    /// <param name="surface">Receiver surface.</param>
    /// <param name="probes">Declared reflection donors.</param>
    /// <param name="intensity">Radiance multiplier.</param>
    /// <param name="name">Expression name.</param>
    /// <param name="coverage">Optional influence expression.</param>
    /// <param name="sampleDirection">Optional donor lookup direction.</param>
    /// <param name="outsideRadiance">Already shaded LinearColor radiance used outside the donor influence. It is not unweighted incident illumination.</param>
    public static ShaderExpr<ShaderFloat3> Radiance(RenderShaderBuilder builder,ShaderMaterialSurface surface,
        IEnumerable<StaticSpecularProbe> probes,float intensity=1,Vector3 outsideRadiance=default,string name="reflection",StaticProbeCoverageBuilder? coverage=null,StaticSpecularProbeDirectionBuilder? sampleDirection=null)
    {
        ArgumentNullException.ThrowIfNull(builder);ArgumentNullException.ThrowIfNull(surface);
        if(builder.Kind!=RenderShaderKind.Material)throw new RenderContractException("AUTHORING_SHADER_KIND");
        return Build(builder.Graph,surface,probes,intensity,outsideRadiance,name,builder.Cube,
            (id,value)=>builder.Uniform(id,value).Expression,coverage,sampleDirection);
    }
    public static ShaderExpr<ShaderFloat3> Radiance(RenderGBufferLightingBuilder builder,ShaderMaterialSurface surface,
        IEnumerable<StaticSpecularProbe> probes,float intensity=1,Vector3 outsideRadiance=default,string name="reflection",StaticProbeCoverageBuilder? coverage=null,StaticSpecularProbeDirectionBuilder? sampleDirection=null)
    {
        ArgumentNullException.ThrowIfNull(builder);ArgumentNullException.ThrowIfNull(surface);
        return Build(builder.Graph,surface,probes,intensity,outsideRadiance,name,builder.Cube,
            (id,value)=>builder.Uniform(id,value).Expression,coverage,sampleDirection);
    }
    private static ShaderExpr<ShaderFloat3> Build(ShaderGraphBuilder graph,ShaderMaterialSurface surface,IEnumerable<StaticSpecularProbe> probes,
        float intensity,Vector3 outside,string name,Func<string,TextureCubeAsset,ShaderSampledCube> cube,Func<string,float,ShaderExpr<ShaderFloat>> uniform,StaticProbeCoverageBuilder? coverage,StaticSpecularProbeDirectionBuilder? sampleDirection)
    {
        StaticLocalProbeShader.Name(name);StaticLocalProbeShader.Values(intensity,outside);var owned=StaticLocalProbeShader.Donors(probes,p=>p.Id);
        var source=new ShaderSourceSpan("<MaterialSpecularProbe.Radiance>",Symbol:"MaterialSpecularProbe.Radiance");
        var position=graph.ReuseInput<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition,source);
        var reflection=StaticLocalProbeShader.Reflection(graph,surface.Normal,source);
        var weighted=graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor,source);var total=graph.Constant(0f,source);
        for(int index=0;index<owned.Length;index++)
        {
            var probe=owned[index];var weight=StaticLocalProbeShader.Weight(graph,position,probe.Position,probe.InfluenceRadius,source);
            weight=StaticLocalProbeShader.Coverage(graph,surface,position,weight,probe.Id,index,probe.Position,probe.InfluenceRadius,coverage,source);
            var direction=StaticLocalProbeShader.Parallax(graph,position,reflection,probe,source);
            if(sampleDirection is not null)
                direction=sampleDirection(new(graph,surface,probe,index,position,reflection,direction));
            var radiance=MaterialEnvironment.SpecularRadiance(graph,surface,cube(name+"_"+index,probe.SpecularCube),probe.SpecularCube.MipCount,
                graph.Constant(1f,source),graph.Constant(0f,source),direction);
            weighted=graph.Add(weighted,graph.Scale(radiance,weight,source),source);total=graph.Add(total,weight,source);
        }
        return graph.Scale(StaticLocalProbeShader.Blend(graph,weighted,total,outside,source),uniform(name+"_intensity",intensity),source);
    }
}
