using System.Globalization;
using System.Numerics;

namespace Engine.Rendering;

/// <summary>Owned static indexed triangles and outgoing radiance. Zero radiance is an opaque blocker.
/// Geometry is transformed once; no material, light, animation or scene capture is inferred.</summary>
public sealed class ScreenGiMesh
{
    private readonly Vector3[] positions;
    private readonly uint[] indices;
    public Vector3[] Positions=>positions.ToArray();
    public uint[] Indices=>indices.ToArray();
    public Vector3 Radiance {get;}
    public ScreenGiMesh(IEnumerable<Vector3> positions,IEnumerable<uint> indices,Vector3 radiance,Matrix4x4? world=null)
    {
        ArgumentNullException.ThrowIfNull(positions);ArgumentNullException.ThrowIfNull(indices);
        this.positions=positions.Take(4097).ToArray();this.indices=indices.Take(ScreenGiMeshScene.MaximumTriangles*3+1).ToArray();
        if(this.positions.Length is <3 or >4096||this.indices.Length is <3||this.indices.Length%3!=0||this.indices.Length>ScreenGiMeshScene.MaximumTriangles*3||
            this.indices.Any(i=>i>=this.positions.Length)||!ScreenGiMeshScene.Energy(radiance))throw new RenderContractException("SCREEN_GI_MESH");
        var transform=world??Matrix4x4.Identity;
        if(transform.M14!=0||transform.M24!=0||transform.M34!=0||transform.M44!=1)throw new RenderContractException("SCREEN_GI_MESH_TRANSFORM");
        for(int i=0;i<this.positions.Length;i++)
        {
            if(!ScreenGiMeshScene.Bounded(this.positions[i]))throw new RenderContractException("SCREEN_GI_MESH_POSITION");
            this.positions[i]=Vector3.Transform(this.positions[i],transform);
            if(!ScreenGiMeshScene.Bounded(this.positions[i]))throw new RenderContractException("SCREEN_GI_MESH_TRANSFORM");
        }
        for(int i=0;i<this.indices.Length;i+=3)
            if(Vector3.Cross(this.positions[this.indices[i+1]]-this.positions[this.indices[i]],this.positions[this.indices[i+2]]-this.positions[this.indices[i]]).LengthSquared()<1e-12f)
                throw new RenderContractException("SCREEN_GI_MESH_DEGENERATE");
        Radiance=radiance;
    }
    public static ScreenGiMesh FromMesh(ForwardMesh mesh,Matrix4x4 world,Vector3 radiance)
    {ArgumentNullException.ThrowIfNull(mesh);mesh.Validate();return new(mesh.Vertices.Select(v=>v.Position),mesh.Indices,radiance,world);}
}

public enum ScreenGiProbeEncoding { Radiance, DiffuseIrradianceOverPi }
/// <summary>A fixed world probe. Radiance cubes are cosine sampled; preconvolved irradiance/pi cubes
/// are sampled by receiver normal and weighted by offscreen visibility. Never pass irradiance as radiance.</summary>
public sealed class ScreenGiProbe
{
    public Vector3 Position {get;}
    public float Radius {get;}
    public TextureCubeAsset Cube {get;}
    public ScreenGiProbeEncoding Encoding {get;}
    public ScreenGiProbe(Vector3 position,float radius,TextureCubeAsset cube,ScreenGiProbeEncoding encoding=ScreenGiProbeEncoding.Radiance)
    {
        ArgumentNullException.ThrowIfNull(cube);
        if(!ScreenGiMeshScene.Bounded(position)||!float.IsFinite(radius)||radius<=0||radius>1024||!Enum.IsDefined(encoding))throw new RenderContractException("SCREEN_GI_PROBE");
        foreach(var face in Enum.GetValues<CubeFace>())if(cube.CopyFace(face).Where((_,i)=>i%4!=3).Any(v=>v>256))throw new RenderContractException("SCREEN_GI_PROBE_ENERGY");
        Position=position;Radius=radius;Cube=cube;Encoding=encoding;
    }
}

public readonly record struct ScreenGiMeshHit(bool Hit,float Distance,Vector3 Radiance,int TriangleIndex);

/// <summary>Portable bounded static triangle scene. Exact two-sided triangles, nearest-hit ownership,
/// and one explicit local probe. Rebuild/reset temporal appearance after changing these owned inputs.</summary>
public sealed partial class ScreenGiMeshScene
{
    public const int MaximumTriangles=96;
    private readonly (Vector3 A,Vector3 B,Vector3 C,Vector3 Radiance)[] triangles;
    public int TriangleCount=>triangles.Length;
    public float MaximumDistance {get;}
    public ScreenGiProbe? Probe {get;}
    internal static bool Bounded(Vector3 v)=>float.IsFinite(v.X)&&float.IsFinite(v.Y)&&float.IsFinite(v.Z)&&Vector3.Abs(v).X<=4096&&Vector3.Abs(v).Y<=4096&&Vector3.Abs(v).Z<=4096;
    internal static bool Energy(Vector3 v)=>Bounded(v)&&v.X>=0&&v.Y>=0&&v.Z>=0&&v.X<=256&&v.Y<=256&&v.Z<=256;
    public ScreenGiMeshScene(IEnumerable<ScreenGiMesh> meshes,ScreenGiProbe? probe=null,float maximumDistance=32)
    {
        ArgumentNullException.ThrowIfNull(meshes);var result=new List<(Vector3,Vector3,Vector3,Vector3)>();
        foreach(var mesh in meshes.Take(MaximumTriangles+1))
        {
            if(mesh is null)throw new RenderContractException("SCREEN_GI_MESH_SCENE");var p=mesh.Positions;var indices=mesh.Indices;
            for(int i=0;i<indices.Length;i+=3){if(result.Count>=MaximumTriangles)throw new RenderContractException("SCREEN_GI_MESH_CAPACITY");result.Add((p[indices[i]],p[indices[i+1]],p[indices[i+2]],mesh.Radiance));}
        }
        if(result.Count==0&&probe is null||!float.IsFinite(maximumDistance)||maximumDistance<=0||maximumDistance>1024)throw new RenderContractException("SCREEN_GI_MESH_SCENE");
        triangles=result.ToArray();Probe=probe;MaximumDistance=maximumDistance;
    }
    public ScreenGiOffscreenFallback CreateFallback(RenderAuthoringBuilder builder,string id="ssgi-probe")
    {
        ArgumentNullException.ThrowIfNull(builder);RenderAuthoringBuilder.Identifier(id);
        var samples=new Dictionary<string,RenderAuthoringSample>();
        if(Probe is not null)samples.Add("ssgiProbe",RenderAuthoringSample.Cube(builder.Cube(id,Probe.Cube)));
        return new(Build,new Dictionary<string,float[]>{{"ssgiOffscreenTint",[1,1,1]},{"ssgiOffscreenOcclusion",[1]},{"ssgiOffscreenSampling",[1]}},samples);
    }
    private static ShaderNativeParameter P(string n,ShaderValueType t,ShaderSemantic s=ShaderSemantic.None)=>new(n,t,s);
    private static void F(ShaderGraphBuilder g,string n,ShaderValueType t,ShaderSemantic s,ShaderNativeParameter[] p,string e)
        =>g.EnsureNative(new(n,t,s,p,e,[ShaderStage.Compute],["float32"]){Source=new("<ScreenGiMeshScene>",Symbol:n)});
    private static string V(Vector3 v)=>"float3("+v.X.ToString("R",CultureInfo.InvariantCulture)+","+v.Y.ToString("R",CultureInfo.InvariantCulture)+","+v.Z.ToString("R",CultureInfo.InvariantCulture)+")";
    private string Lookup(Func<(Vector3 A,Vector3 B,Vector3 C,Vector3 Radiance),Vector3> pick,int start,int count)
    {if(count==1)return V(pick(triangles[start]));int half=count/2;return "(i<"+(start+half)+"?"+Lookup(pick,start,half)+":"+Lookup(pick,start+half,count-half)+")";}
    public ShaderExpr<ShaderFloat4> Build(ScreenGiOffscreenContext c)=>BuildCore(c,false);
    private ShaderExpr<ShaderFloat4> BuildCore(ScreenGiOffscreenContext c,bool importance)
    {
        if(c.Rays is <1 or >32||!float.IsFinite(c.Thickness)||c.Thickness<=0)throw new RenderContractException("SCREEN_GI_MESH_TRACE");
        var g=c.Graph;
        F(g,"meshOrigin",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],"p+n*"+(c.Thickness*.5f).ToString("R",CultureInfo.InvariantCulture));
        F(g,"meshPoint",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("t",ShaderValueType.Float)],"p+d*t");
        if(!importance)F(g,"meshDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("i",ShaderValueType.Float),P("uv",ShaderValueType.Float2),P("s",ShaderValueType.Float2),P("phase",ShaderValueType.Float)],
            "normalize(cross(abs(n.z)<.999?float3(0,0,1):float3(0,1,0),n)*0+n*0+"+
            "normalize(cross(abs(n.z)<.999?float3(0,0,1):float3(0,1,0),n))*sqrt((i+.5)/"+c.Rays+")*cos(frac(i*.61803398875+float((uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).x*1664525^uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).y*1013904223)&65535)/65536.0+phase*.754877666)*6.28318530718)+"+
            "cross(n,normalize(cross(abs(n.z)<.999?float3(0,0,1):float3(0,1,0),n)))*sqrt((i+.5)/"+c.Rays+")*sin(frac(i*.61803398875+float((uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).x*1664525^uint3(float3(floor(uv*ceil(round(1/s)*.5)),0)).y*1013904223)&65535)/65536.0+phase*.754877666)*6.28318530718)+n*sqrt(1-(i+.5)/"+c.Rays+"))");
        F(g,"meshFront",ShaderValueType.Bool,ShaderSemantic.None,[P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal),P("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection)],"dot(n,d)>0");
        F(g,"meshNormalDirection",ShaderValueType.Float3,ShaderSemantic.WorldDirection,[P("n",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],"n");
        F(g,"meshTint",ShaderValueType.Float3,ShaderSemantic.LinearColor,[P("v",ShaderValueType.Float3)],"all(v>=0)&&all(v<=4)?v:float3(asfloat(2143289344))");
        F(g,"meshToggle",ShaderValueType.Float,ShaderSemantic.None,[P("v",ShaderValueType.Float)],"v==0||v==1?v:asfloat(2143289344)");
        if(importance)F(g,"meshPack",ShaderValueType.Float4,ShaderSemantic.None,[P("t",ShaderValueType.Float),P("i",ShaderValueType.Float)],"float4(t,i,0,0)");
        else F(g,"meshPack",ShaderValueType.Float4,ShaderSemantic.None,[P("t",ShaderValueType.Float),P("rgb",ShaderValueType.Float3,ShaderSemantic.LinearColor)],"float4(rgb,t)");
        F(g,"meshRecord",ShaderValueType.Float4,ShaderSemantic.None,[P("rgb",ShaderValueType.Float3,ShaderSemantic.LinearColor)],"float4(rgb,1)");
        var tint=g.Divide(g.Call<ShaderFloat3>("meshTint",null,ShaderValue.From(g.Uniform<ShaderFloat3>("ssgiOffscreenTint"))),g.Constant(Vector3.One,ShaderSemantic.LinearColor));
        ShaderExpr<ShaderFloat> Toggle(string name)=>g.Divide(g.Call<ShaderFloat>("meshToggle",null,ShaderValue.From(g.Uniform<ShaderFloat>(name))),g.Constant(1f));
        var occlusion=Toggle("ssgiOffscreenOcclusion");var probeEnabled=Toggle("ssgiOffscreenSampling");
        var origin=g.Call<ShaderFloat3>("meshOrigin",null,ShaderValue.From(c.Receiver.WorldPosition),ShaderValue.From(c.GeometricNormal));
        if(triangles.Length>0)
        {
            foreach(var field in new[]{"A","B","C","L"})for(int start=0;start<triangles.Length;start+=32)F(g,"mesh"+field+(start/32),ShaderValueType.Float3,field=="L"?ShaderSemantic.LinearColor:ShaderSemantic.WorldPosition,[P("i",ShaderValueType.Float)],Lookup(t=>field=="A"?t.A:field=="B"?t.B:field=="C"?t.C:t.Radiance,start,Math.Min(32,triangles.Length-start)));
            F(g,"meshBary",ShaderValueType.Float4,ShaderSemantic.None,[P("o",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("d",ShaderValueType.Float3,ShaderSemantic.WorldDirection),P("a",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("b",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("c",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
                "float4(dot(c-a,cross(o-a,b-a)),dot(o-a,cross(d,c-a)),dot(d,cross(o-a,b-a)),dot(b-a,cross(d,c-a)))");
            F(g,"meshDistance",ShaderValueType.Float,ShaderSemantic.None,[P("v",ShaderValueType.Float4)],"abs(v.w)>1e-8&&v.y/v.w>=0&&v.z/v.w>=0&&(v.y+v.z)/v.w<=1?v.x/v.w:-1");
            F(g,"meshOpaque",ShaderValueType.Bool,ShaderSemantic.None,[P("l",ShaderValueType.Float3,ShaderSemantic.LinearColor),P("v",ShaderValueType.Float)],"v==1||!all(l<=0)");
        }
        ShaderSampledCube? cube=Probe is null?null:g.TextureCube("ssgiProbe");
        if(Probe is not null)F(g,"meshInfluence",ShaderValueType.Float,ShaderSemantic.None,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"saturate(1-length(p-"+V(Probe.Position)+")/"+Probe.Radius.ToString("R",CultureInfo.InvariantCulture)+")");
        var emitterRays=importance?c.Rays/2:0;var cosineRays=c.Rays-emitterRays;
        if(importance)RegisterImportance(g);
        ShaderExpr<ShaderFloat3> VertexAt(string name,ShaderExpr<ShaderFloat> index)
        {
            int last=(triangles.Length-1)/32;var value=g.Call<ShaderFloat3>(name+last,null,ShaderValue.From(index));
            for(int part=last-1;part>=0;part--)value=g.Select(g.Less(index,g.Constant((float)((part+1)*32))),g.Call<ShaderFloat3>(name+part,null,ShaderValue.From(index)),value);
            return value;
        }
        var sum=g.Constant(Vector4.Zero);
        for(int rayIndex=0;rayIndex<c.Rays;rayIndex++)
        {
            var ray=g.Constant((float)rayIndex);
            var emissionRay=importance&&rayIndex<emitterRays;
            ShaderExpr<ShaderFloat3> direction;ShaderExpr<ShaderFloat3> target=default;ShaderExpr<ShaderFloat> lightIndex=default;
            if(importance)
            {
                var uv=g.Call<ShaderFloat2>("meshRandom",null,ShaderValue.From(c.Uv),ShaderValue.From(RenderViewShader.TexelSize(g)),ShaderValue.From(c.Phase),ShaderValue.From(g.Constant((float)(emissionRay?rayIndex:rayIndex-emitterRays))),ShaderValue.From(g.Constant((float)(emissionRay?emitterRays:cosineRays))));
                if(emissionRay)
                {
                    var emitter=g.Call<ShaderFloat2>("meshEmitter",null,ShaderValue.From(g.Component(uv,0)));lightIndex=g.Component(emitter,0);
                    target=g.Call<ShaderFloat3>("meshEmitterPoint",null,ShaderValue.From(VertexAt("meshA",lightIndex)),ShaderValue.From(VertexAt("meshB",lightIndex)),ShaderValue.From(VertexAt("meshC",lightIndex)),ShaderValue.From(g.Component(emitter,1)),ShaderValue.From(g.Component(uv,1)));
                    direction=g.Call<ShaderFloat3>("meshTargetDirection",null,ShaderValue.From(origin),ShaderValue.From(target));
                }
                else direction=g.Call<ShaderFloat3>("meshCosineDirection",null,ShaderValue.From(c.Normal),ShaderValue.From(uv));
            }
            else direction=g.Call<ShaderFloat3>("meshDirection",null,ShaderValue.From(c.Normal),ShaderValue.From(ray),ShaderValue.From(c.Uv),ShaderValue.From(RenderViewShader.TexelSize(g)),ShaderValue.From(c.Phase));
            var nearest=g.Constant(importance?new Vector4(MaximumDistance,-1,0,0):new Vector4(0,0,0,MaximumDistance));
            if(triangles.Length>0)nearest=g.FoldRange(triangles.Length,nearest,(index,old)=>
            {
                ShaderExpr<ShaderFloat3> Vertex(string name)
                {
                    int last=(triangles.Length-1)/32;var value=g.Call<ShaderFloat3>(name+last,null,ShaderValue.From(index));
                    for(int part=last-1;part>=0;part--)value=g.Select(g.Less(index,g.Constant((float)((part+1)*32))),g.Call<ShaderFloat3>(name+part,null,ShaderValue.From(index)),value);
                    return value;
                }
                var bary=g.Call<ShaderFloat4>("meshBary",null,ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(Vertex("meshA")),ShaderValue.From(Vertex("meshB")),ShaderValue.From(Vertex("meshC")));
                var t=g.Call<ShaderFloat>("meshDistance",null,ShaderValue.From(bary));var l=Vertex("meshL");
                var take=g.And(g.Less(g.Constant(c.Thickness*2),t),g.And(g.Less(t,g.Component(old,importance?0:3)),g.Call<ShaderBool>("meshOpaque",null,ShaderValue.From(l),ShaderValue.From(occlusion))));
                return g.Select(take,importance?g.Call<ShaderFloat4>("meshPack",null,ShaderValue.From(t),ShaderValue.From(index)):g.Call<ShaderFloat4>("meshPack",null,ShaderValue.From(t),ShaderValue.From(l)),old);
            });
            var distance=g.Component(nearest,importance?0:3);var point=g.Call<ShaderFloat3>("meshPoint",null,ShaderValue.From(origin),ShaderValue.From(direction),ShaderValue.From(distance));
            var outside=g.And(g.Not(RenderViewShader.ProjectWithDepth(g,point).Valid),g.Call<ShaderBool>("meshFront",null,ShaderValue.From(c.GeometricNormal),ShaderValue.From(direction)));
            var rgb=importance?(emissionRay?VertexAt("meshL",g.Component(nearest,1)):g.Constant(Vector3.Zero,ShaderSemantic.LinearColor)):g.Rgb(nearest);
            if(Probe is not null&&!emissionRay)
            {
                var sampleDirection=Probe.Encoding==ScreenGiProbeEncoding.Radiance?direction:g.Call<ShaderFloat3>("meshNormalDirection",null,ShaderValue.From(c.Normal));
                var probe=g.Rgb(g.SampleCube(cube!,sampleDirection,g.Constant(0f)));
                var influence=g.Call<ShaderFloat>("meshInfluence",null,ShaderValue.From(c.Receiver.WorldPosition));
                rgb=g.Select(g.Equal(distance,g.Constant(MaximumDistance)),g.Scale(probe,g.Scale(influence,probeEnabled)),rgb);
            }
            if(emissionRay)
            {
                outside=g.And(outside,g.Equal(g.Component(nearest,1),lightIndex));
                var weight=g.Call<ShaderFloat>("meshEmitterWeight",null,ShaderValue.From(origin),ShaderValue.From(target!),ShaderValue.From(VertexAt("meshA",lightIndex!)),ShaderValue.From(VertexAt("meshB",lightIndex!)),ShaderValue.From(VertexAt("meshC",lightIndex!)),ShaderValue.From(c.Normal),ShaderValue.From(distance));
                rgb=g.Scale(rgb,g.Scale(weight,g.Constant((float)c.Rays/emitterRays)));
            }
            else if(importance)rgb=g.Scale(rgb,g.Constant((float)c.Rays/cosineRays));
            sum=g.Add(sum,g.Select(outside,g.Call<ShaderFloat4>("meshRecord",null,ShaderValue.From(g.Multiply(rgb,tint))),g.Constant(Vector4.Zero)));
        }
        g.ReuseComputeConstantProofs();return g.Scale(sum,g.Constant(1f/c.Rays));
    }
    /// <summary>Independent double precision CPU triangle oracle, before the camera exclusion and probe sample.</summary>
    public ScreenGiMeshHit TraceRay(Vector3 origin,Vector3 direction,float minimumDistance=.001f,bool occlusion=true)
    {
        if(!Bounded(origin)||!Bounded(direction)||Math.Abs(direction.LengthSquared()-1)>1e-4||!float.IsFinite(minimumDistance)||minimumDistance<0)throw new RenderContractException("SCREEN_GI_MESH_RAY");
        static (double X,double Y,double Z) Sub(Vector3 a,Vector3 b)=>((double)a.X-b.X,(double)a.Y-b.Y,(double)a.Z-b.Z);
        static (double X,double Y,double Z) Cross((double X,double Y,double Z) a,(double X,double Y,double Z) b)=>(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
        static double Dot((double X,double Y,double Z) a,(double X,double Y,double Z) b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
        double nearest=MaximumDistance;int selected=-1;var d=((double)direction.X,(double)direction.Y,(double)direction.Z);
        for(int i=0;i<triangles.Length;i++)
        {
            var triangle=triangles[i];if(!occlusion&&triangle.Radiance==Vector3.Zero)continue;
            var e1=Sub(triangle.B,triangle.A);var e2=Sub(triangle.C,triangle.A);var p=Cross(d,e2);double det=Dot(e1,p);if(Math.Abs(det)<=1e-8)continue;
            var delta=Sub(origin,triangle.A);double u=Dot(delta,p)/det;if(u<0||u>1)continue;var q=Cross(delta,e1);double v=Dot(d,q)/det;if(v<0||u+v>1)continue;
            double t=Dot(e2,q)/det;if(t>minimumDistance&&t<nearest){nearest=t;selected=i;}
        }
        return selected<0?default:new(true,(float)nearest,triangles[selected].Radiance,selected);
    }
}
