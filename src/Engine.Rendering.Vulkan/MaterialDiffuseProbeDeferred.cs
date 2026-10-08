using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public static partial class MaterialDiffuseProbe
{
    /// <summary>The same explicit local irradiance/pi blend over an actual same-pixel Deferred Surface. This adds no hidden light or GPU capture.</summary>
    public static ShaderExpr<ShaderFloat3> Radiance(RenderGBufferLightingBuilder builder,ShaderMaterialSurface surface,
        IEnumerable<StaticDiffuseProbe> probes,float intensity=1,Vector3 outsideIrradiance=default,string name="probe",StaticProbeCoverageBuilder? coverage=null)
    {
        ArgumentNullException.ThrowIfNull(builder);ArgumentNullException.ThrowIfNull(surface);
        StaticLocalProbeShader.Name(name);StaticLocalProbeShader.Values(intensity,outsideIrradiance);var owned=StaticLocalProbeShader.Donors(probes,p=>p.Id);
        var graph=builder.Graph;var source=new ShaderSourceSpan("<MaterialDiffuseProbe.Radiance>",Symbol:"MaterialDiffuseProbe.Radiance");
        var position=graph.ReuseInput<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition,source);
        var direction=StaticLocalProbeShader.Direction(graph,surface.Normal,source);
        var weighted=graph.Constant(Vector3.Zero,ShaderSemantic.LinearColor,source);var total=graph.Constant(0f,source);
        for(int index=0;index<owned.Length;index++)
        {
            var probe=owned[index];var weight=StaticLocalProbeShader.Weight(graph,position,probe.Position,probe.InfluenceRadius,source);
            weight=StaticLocalProbeShader.Coverage(graph,surface,position,weight,probe.Id,index,probe.Position,probe.InfluenceRadius,coverage,source);
            var color=graph.Rgb(graph.SampleCube(builder.Cube(name+"_"+index,probe.DiffuseCube),direction,graph.Constant(0f,source),source));
            weighted=graph.Add(weighted,graph.Scale(color,weight,source),source);total=graph.Add(total,weight,source);
        }
        var irradiance=StaticLocalProbeShader.Blend(graph,weighted,total,outsideIrradiance,source);
        var reflectance=graph.Scale(graph.Rgb(surface.BaseColor),graph.Subtract(graph.Constant(1f,source),surface.Metallic,source),source);
        return graph.Scale(graph.Multiply(irradiance,reflectance,source),builder.Uniform(name+"_intensity",intensity).Expression,source);
    }
}
