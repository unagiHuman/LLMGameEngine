using System.Globalization;
using System.Numerics;

namespace Engine.Rendering;

public sealed partial class ScreenGiMeshScene
{
    /// <summary>Split estimator: half the rays sample emissive triangle area, the remainder sample
    /// cosine-weighted probe visibility. The estimators have disjoint sources and independent PDFs.
    /// Limited to 32 total / 16 emissive triangles to retain the portable native-function budget.
    /// The original 96-triangle cosine fallback remains available through CreateFallback.</summary>
    public ScreenGiOffscreenFallback CreateImportanceFallback(RenderAuthoringBuilder builder,string id="ssgi-probe")
    {
        ArgumentNullException.ThrowIfNull(builder);RenderAuthoringBuilder.Identifier(id);
        var emitters=EmittingTriangles();
        if(triangles.Length>32||emitters.Length>16)throw new RenderContractException("SCREEN_GI_MESH_IMPORTANCE_CAPACITY");
        if(emitters.Length==0)return CreateFallback(builder,id);
        var samples=new Dictionary<string,RenderAuthoringSample>();
        if(Probe is not null)samples.Add("ssgiProbe",RenderAuthoringSample.Cube(builder.Cube(id,Probe.Cube)));
        return new(c=>
        {
            if(c.Rays<4)throw new RenderContractException("SCREEN_GI_MESH_IMPORTANCE_RAYS");
            return BuildCore(c,true);
        },new Dictionary<string,float[]>{{"ssgiOffscreenTint",[1,1,1]},{"ssgiOffscreenOcclusion",[1]},{"ssgiOffscreenSampling",[1]}},samples,ScreenGiOffscreenBlendMode.DisjointVisibility);
    }

    private (int Index,double Area)[] EmittingTriangles()=>triangles.Select((t,i)=>(Index:i,Area:t.Radiance==Vector3.Zero?0:.5*(double)Vector3.Cross(t.B-t.A,t.C-t.A).Length())).Where(t=>t.Area>0).ToArray();
    private void RegisterImportance(ShaderGraphBuilder g)
    {
        var lights=EmittingTriangles();double area=lights.Sum(t=>t.Area),cumulative=0;
        string Number(double value)=>value.ToString("R",CultureInfo.InvariantCulture);
        var intervals=new List<(double End,string Value)>();
        foreach(var light in lights)
        {
            double begin=cumulative/area;cumulative+=light.Area;double end=cumulative/area;
            intervals.Add((end,"float2("+light.Index+",saturate((u-"+Number(begin)+")/"+Number(end-begin)+"))"));
        }
        string LookupEmitter(int begin,int count)
        {if(count==1)return intervals[begin].Value;int half=count/2;return "(u<"+Number(intervals[begin+half-1].End)+"?"+LookupEmitter(begin,half)+":"+LookupEmitter(begin+half,count-half)+")";}
        F(g,"meshEmitter",ShaderValueType.Float2,ShaderSemantic.None,[P("u",ShaderValueType.Float)],LookupEmitter(0,lights.Length));
        // Two independently mixed integer hashes scramble BOTH coordinates. Fixed radial rings in the
        // original sampler otherwise quantize a planar receiver's frustum visibility into screen bands.
        F(g,"meshRandom",ShaderValueType.Float2,ShaderSemantic.None,[P("uv",ShaderValueType.Float2),P("s",ShaderValueType.Float2),P("phase",ShaderValueType.Float),P("i",ShaderValueType.Float),P("count",ShaderValueType.Float)],
            "frac(float2((i+.5)/count,i*.61803398875)+float2(float(((uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).x*1597334677^uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).y*381201581)*1103515245)&16777215),float(((uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).x*1013904223^uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).y*1664525)*1597334677)&16777215))/16777216.0+phase*float2(.754877666,.569840296))");
        F(g,"meshEmitterPoint",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[P("a",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("b",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("c",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("u",ShaderValueType.Float),P("v",ShaderValueType.Float)],"a*(1-sqrt(u))+b*(sqrt(u)*(1-v))+c*(sqrt(u)*v)");
        F(g,"meshTargetDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[P("o",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"(p-o)/max(length(p-o),.000001)");
        F(g,"meshCosineDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("u",ShaderValueType.Float2)],
            "normalize(normalize(cross(abs(n.z)<.999?float3(0,0,1):float3(0,1,0),n))*sqrt(u.x)*cos(u.y*6.28318530718)+cross(n,normalize(cross(abs(n.z)<.999?float3(0,0,1):float3(0,1,0),n)))*sqrt(u.x)*sin(u.y*6.28318530718)+n*sqrt(1-u.x))");
        F(g,"meshEmitterWeight",ShaderValueType.Float,ShaderSemantic.None,[P("o",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("a",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("b",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("c",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("t",ShaderValueType.Float)],
            "abs(t-length(p-o))<max(.0001,length(p-o)*.00001)&&t>0?"+Number(area)+"*max(dot(n,normalize(p-o)),0)*abs(dot(normalize(cross(b-a,c-a)),normalize(p-o)))/(3.14159265359*max(dot(p-o,p-o),.00000001)):0");
    }
}
