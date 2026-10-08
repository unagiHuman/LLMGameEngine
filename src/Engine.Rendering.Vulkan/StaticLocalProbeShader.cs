using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Shared public-graph building blocks. These are pure recipe functions, without new GPU resources or renderer branches.</summary>
internal static class StaticLocalProbeShader
{
    internal static void Name(string name)
    {if(name is not{Length:>0 and <=32}||!(char.IsAsciiLetter(name[0])||name[0]=='_')||!name.All(c=>char.IsAsciiLetterOrDigit(c)||c=='_'))throw new RenderContractException("PROBE_SHADER_NAME");}
    internal static T[] Donors<T>(IEnumerable<T> probes,Func<T,string> id)where T:class
    {
        ArgumentNullException.ThrowIfNull(probes);var owned=probes.Take(3).ToArray();
        if(owned.Length is <1 or >2||owned.Any(p=>p is null)||owned.Select(id).Distinct(StringComparer.Ordinal).Count()!=owned.Length)throw new RenderContractException("PROBE_LIGHTING_CAPACITY");return owned;
    }
    internal static void Values(float intensity,Vector3 outside)
    {if(!float.IsFinite(intensity)||intensity<0||!StaticDiffuseProbe.Nonnegative(outside))throw new RenderContractException("PROBE_LIGHTING_VALUE");}
    private static void Native(ShaderGraphBuilder graph,string name,ShaderValueType type,ShaderSemantic semantic,ShaderNativeParameter[] parameters,string expression,ShaderSourceSpan source)
        =>graph.EnsureNative(new(name,type,semantic,parameters,expression,graph.UsesGBufferSurface?[ShaderStage.Compute]:[ShaderStage.Fragment],[]){Source=source});
    internal static ShaderExpr<ShaderFloat> Weight(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> position,Vector3 center,float radius,ShaderSourceSpan source)
    {
        Native(graph,"localProbeWeight",ShaderValueType.Float,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("radius",ShaderValueType.Float)],
            "(all((asuint(p)&2139095040)!=2139095040)&&all((asuint(center)&2139095040)!=2139095040)"
            +"&&(asuint(radius)&2139095040)!=2139095040&&radius>=0.0001&&radius<=1000000"
            +"&&(asuint(dot(p-center,p-center))&2139095040)!=2139095040?pow(max(1.0-dot(p-center,p-center)/(radius*radius),0.0),2.0):asfloat(2143289344))",source);
        return graph.Call<ShaderFloat>("localProbeWeight",source,ShaderValue.From(position),ShaderValue.From(graph.Constant(center,ShaderSemantic.WorldPosition,source)),ShaderValue.From(graph.Constant(radius,source)));
    }
    internal static ShaderExpr<ShaderFloat> Coverage(ShaderGraphBuilder graph, ShaderMaterialSurface surface, ShaderExpr<ShaderFloat3> position,
        ShaderExpr<ShaderFloat> weight, string id, int index, Vector3 center, float radius, StaticProbeCoverageBuilder? coverage, ShaderSourceSpan source)
        => coverage is null ? weight : graph.Multiply(weight, StaticProbeCoverage.RequireFactor(graph,
            coverage(new(graph, position, surface, id, index, center, radius)), source), source);
    internal static ShaderExpr<ShaderFloat3> Blend(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> weighted,ShaderExpr<ShaderFloat> total,Vector3 outside,ShaderSourceSpan source)
    {
        Native(graph,"localProbeBlend",ShaderValueType.Float3,ShaderSemantic.LinearColor,
            [new("sum",ShaderValueType.Float3,ShaderSemantic.LinearColor),new("weight",ShaderValueType.Float),new("outside",ShaderValueType.Float3,ShaderSemantic.LinearColor)],
            "(sum+outside*max(1.0-weight,0.0))/max(1.0,weight)",source);
        return graph.Call<ShaderFloat3>("localProbeBlend",source,ShaderValue.From(weighted),ShaderValue.From(total),ShaderValue.From(graph.Constant(outside,ShaderSemantic.LinearColor,source)));
    }
    internal static ShaderExpr<ShaderFloat3> Direction(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> normal,ShaderSourceSpan source)
    {
        Native(graph,"localProbeNormalDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[new("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],"normalize(n)",source);
        return graph.Call<ShaderFloat3>("localProbeNormalDirection",source,ShaderValue.From(normal));
    }
    internal static ShaderExpr<ShaderFloat3> Reflection(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> normal,ShaderSourceSpan source)
    {
        Native(graph,"localProbeReflectionDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,
            [new("view",ShaderValueType.Float3,ShaderSemantic.WorldDirection),new("normal",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
            "normalize(2.0*normalize(normal)*dot(normalize(view),normalize(normal))-normalize(view))",source);
        var view=graph.ReuseInput<ShaderFloat3>("worldViewDirection",ShaderSemantic.WorldDirection,source);
        return graph.Call<ShaderFloat3>("localProbeReflectionDirection",source,ShaderValue.From(view),ShaderValue.From(normal));
    }
    internal static ShaderExpr<ShaderFloat3> Parallax(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat3> position,ShaderExpr<ShaderFloat3> reflection,StaticSpecularProbe probe,ShaderSourceSpan source)
    {
        if(probe.ParallaxBox is not{} box)return reflection;
        // Positive exit distance from an inside point. A nearly parallel axis never divides by zero or limits the other axes.
        string Axis(string axis)=>$"(abs(r.{axis})>0.00000001?((r.{axis}>0?upper.{axis}-p.{axis}:p.{axis}-lower.{axis})/max(abs(r.{axis}),0.00000001)):1.0e30)";
        string distance="min("+Axis("x")+",min("+Axis("y")+","+Axis("z")+"))";
        Native(graph,"localProbeBoxDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("r",ShaderValueType.Float3,ShaderSemantic.WorldDirection),new("center",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("lower",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("upper",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
            "(all(p>=lower)&&all(p<=upper)?normalize(p+r*"+distance+"-center):r)",source);
        return graph.Call<ShaderFloat3>("localProbeBoxDirection",source,ShaderValue.From(position),ShaderValue.From(reflection),
            ShaderValue.From(graph.Constant(probe.Position,ShaderSemantic.WorldPosition,source)),ShaderValue.From(graph.Constant(box.Minimum,ShaderSemantic.WorldPosition,source)),ShaderValue.From(graph.Constant(box.Maximum,ShaderSemantic.WorldPosition,source)));
    }
}
