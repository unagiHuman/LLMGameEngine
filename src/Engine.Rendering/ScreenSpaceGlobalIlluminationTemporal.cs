using System.Numerics;

namespace Engine.Rendering;

public static partial class ScreenSpaceGlobalIllumination
{
    private static RenderAuthoringStorageBuffer AttachTemporal(RenderAuthoringBuilder b,string id,RenderAuthoringGBuffer surface,
        RenderAuthoringStorageBuffer current,ScreenGlobalIlluminationOptions options)
    {
        var half=RenderAuthoringBufferExtent.RenderLevel(1);
        var radiance=b.History(id+"-radiance",half);
        var guideHistory=b.NumericHistory(id+"-surface",half);
        var guide=b.StorageBuffer(id+"-surface",half);
        var g=new ShaderGraphBuilder();var inputUv=g.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);var uv=options.Motion?HalfTexelUv(g,inputUv):RenderViewShader.TexelUv(g,inputUv);
        var identity=g.IdentityDepth2D("surfaceIdentity");
        var record=PackedTemporalSurfaceHistory.Record(g,TemporalScreenSpaceEffects.SurfaceGuideRecord(g,g.SampleDepth(identity,uv),g.SampleNormal(g.NormalBuffer("sceneNormal"),uv)),
            RenderMotionShader.SurfaceIdentity(g,identity,uv));
        b.Compute(id+"-surface",g.Build("ssgiSurface",record),guide,samples:new Dictionary<string,RenderAuthoringSample>{
            ["surfaceIdentity"]=RenderAuthoringSample.Identity(),["sceneNormal"]=RenderAuthoringSample.Normal(surface)});
        var resolved=b.StorageBuffer(id+"-temporal",half);
        g=new();
        var value=options.Motion ? ResolveTemporalMotion(g,g.StorageBuffer("current"),g.StorageBuffer("guide"),g.ColorBuffer("previous"),g.StorageBuffer("oldGuide"),g.Motion2D("sceneMotion"),options.HistoryWeight)
            : ResolveTemporal(g,g.StorageBuffer("current"),g.StorageBuffer("guide"),g.ColorBuffer("previous"),g.StorageBuffer("oldGuide"),options.HistoryWeight);
        var uniforms=new Dictionary<string,float[]>();
        for(int i=0;i<(options.Motion?0:16);i++)uniforms.Add("ssgiM"+i,[i%5==0?1:0]);
        uniforms.Add("ssgiReuse",[0]);
        if(options.Motion)for(int i=0;i<32;i++)uniforms.Add("ssgiR"+i,[0]);
        var temporalSamples=new Dictionary<string,RenderAuthoringSample>{
            ["current"]=RenderAuthoringSample.Buffer(current,TextureFilter.Nearest),["guide"]=RenderAuthoringSample.Buffer(guide,TextureFilter.Nearest),
            ["previous"]=RenderAuthoringSample.History(radiance,TextureFilter.Nearest),["oldGuide"]=RenderAuthoringSample.NumericHistory(guideHistory)};
        if(options.Motion)temporalSamples.Add("sceneMotion",RenderAuthoringSample.Motion());
        b.Compute(id+"-temporal",g.Build("ssgiTemporal",value),resolved,uniforms:uniforms,samples:temporalSamples);
        foreach(string name in uniforms.Keys)b.HistoryClock(id+"-temporal",name);
        b.StoreColorHistory(radiance,resolved,ShaderSemantic.LinearColor);
        b.StoreHistory(guideHistory,guide);
        return resolved;
    }

    /// <summary>Static-world camera reprojection. The caller supplies the last successful ViewProjection through
    /// ssgiM0..15 and ssgiReuse=0/1. RGB is irradiance/pi, alpha is bounded history age (not confidence).
    /// The previous color and packed Surface histories must both have the ceil-half render extent.</summary>
    public static ShaderExpr<ShaderFloat4> ResolveTemporal(ShaderGraphBuilder g,ShaderSampled2D current,ShaderSampled2D guide,
        ShaderSampled2D previous,ShaderSampled2D oldGuide,float historyWeight=.9f)
        => ResolveTemporalCore(g,current,guide,previous,oldGuide,historyWeight,null);

    /// <summary>Rigid Motion from the renderer's previous successful frame. Transitioning LOD and missing incarnations reject per object.
    /// Caller must upload ssgiR0..31 (four min/max Float4 records; w=1 enables) for changed donor/occluder influence, or set ssgiReuse=0.</summary>
    public static ShaderExpr<ShaderFloat4> ResolveTemporalMotion(ShaderGraphBuilder g,ShaderSampled2D current,ShaderSampled2D guide,
        ShaderSampled2D previous,ShaderSampled2D oldGuide,ShaderSampled2D motion,float historyWeight=.9f)
    {
        if(motion.Kind!=RenderMotionSampling.Kind)throw new RenderContractException("SCREEN_GI_MOTION_RESOURCE");
        return ResolveTemporalCore(g,current,guide,previous,oldGuide,historyWeight,motion);
    }
    private static ShaderExpr<ShaderFloat4> ResolveTemporalCore(ShaderGraphBuilder g,ShaderSampled2D current,ShaderSampled2D guide,
        ShaderSampled2D previous,ShaderSampled2D oldGuide,float historyWeight,ShaderSampled2D? motion)
    {
        if(current.Kind!="storageBuffer"||guide.Kind!="storageBuffer"||oldGuide.Kind!="storageBuffer"||previous.Kind!="colorBuffer"||previous.Semantic!=ShaderSemantic.LinearColor)
            throw new RenderContractException("SCREEN_GI_TEMPORAL_RESOURCE");
        if(!float.IsFinite(historyWeight)||historyWeight<0||historyWeight>.95f)throw new RenderContractException("SCREEN_GI_HISTORY_WEIGHT");
        var uv=g.ReuseInput<ShaderFloat2>("uv",ShaderSemantic.None);var size=RenderViewShader.TexelSize(g);
        var now=g.Sample(current,uv,g.Constant(0f));var packed=g.Sample(guide,uv,g.Constant(0f));
        var decoded=PackedTemporalSurfaceHistory.DecodeGuide(g,packed);
        Function(g,"ssgiDepth",ShaderValueType.Float,ShaderSemantic.None,[P("p",ShaderValueType.Float4)],"p.x");
        var position=RenderViewShader.Reconstruct(g,motion is null?RenderViewShader.TexelUv(g,uv):HalfTexelUv(g,uv),g.Call<ShaderFloat>("ssgiDepth",null,ShaderValue.From(decoded))).WorldPosition;
        ShaderExpr<ShaderFloat4> clip;
        if(motion is not null){
            var m=RenderMotionShader.Sample(g,motion,HalfTexelUv(g,uv));
            Function(g,"ssgiMotionClip",ShaderValueType.Float4,ShaderSemantic.None,[P("uv",ShaderValueType.Float2),P("depth",ShaderValueType.Float),P("valid",ShaderValueType.Bool)],"float4(uv*2-1,depth,valid?1:0)");
            clip=g.Call<ShaderFloat4>("ssgiMotionClip",null,ShaderValue.From(m.PreviousUv),ShaderValue.From(m.PreviousDeviceDepth),ShaderValue.From(m.Valid));
        }else{
        Function(g,"ssgiMatrixRow",ShaderValueType.Float4,ShaderSemantic.None,[P("a",ShaderValueType.Float),P("b",ShaderValueType.Float),P("c",ShaderValueType.Float),P("d",ShaderValueType.Float)],"float4(a,b,c,d)");
        var parameters=new List<ShaderNativeParameter>{P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)};
        var arguments=new List<ShaderValue>{ShaderValue.From(position)};
        for(int row=0;row<4;row++)
        {
            parameters.Add(P("m"+row,ShaderValueType.Float4));
            arguments.Add(ShaderValue.From(g.Call<ShaderFloat4>("ssgiMatrixRow",null,Enumerable.Range(row*4,4).Select(i=>ShaderValue.From(g.Uniform<ShaderFloat>("ssgiM"+i))).ToArray())));
        }
        Function(g,"ssgiPreviousClip",ShaderValueType.Float4,ShaderSemantic.None,parameters.ToArray(),"p.x*m0+p.y*m1+p.z*m2+m3");
        clip=g.Call<ShaderFloat4>("ssgiPreviousClip",null,arguments.ToArray());
        }
        Function(g,"ssgiOldUv",ShaderValueType.Float2,ShaderSemantic.None,[P("c",ShaderValueType.Float4),P("s",ShaderValueType.Float2)],
            motion is null?"(floor(clamp(c.xy/max(c.w,1e-8)*.5+.5,0,1)*ceil(round(1/s)*.5))+.5)/ceil(round(1/s)*.5)":"(min(floor(clamp(c.xy/max(c.w,1e-8)*.5+.5,0,1)*round(1/s)*.5),ceil(round(1/s)*.5)-1)+.5)/ceil(round(1/s)*.5)");
        var at=g.Call<ShaderFloat2>("ssgiOldUv",null,ShaderValue.From(clip),ShaderValue.From(size));
        var old=g.Sample(previous,at,g.Constant(0f));var oldPacked=g.Sample(oldGuide,at,g.Constant(0f));
        var oldDecoded=PackedTemporalSurfaceHistory.DecodeGuide(g,oldPacked);
        Function(g,"ssgiTemporalNeighbor",ShaderValueType.Float4,ShaderSemantic.None,[P("v",ShaderValueType.Float4),P("p",ShaderValueType.Float4),P("c",ShaderValueType.Float4),P("fallback",ShaderValueType.Float4)],
            "all(p.zw==c.zw)&&c.x<1&&p.x<1&&abs(p.x-c.x)<.00025?v:fallback");
        ShaderExpr<ShaderFloat>? reuseValue=null;
        if(motion is not null)Function(g,"ssgiReactiveVector",ShaderValueType.Float4,ShaderSemantic.None,[P("a",ShaderValueType.Float),P("b",ShaderValueType.Float),P("c",ShaderValueType.Float),P("d",ShaderValueType.Float)],"float4(a,b,c,d)");
        ShaderExpr<ShaderFloat4> RegionVector(int start)=>g.Call<ShaderFloat4>("ssgiReactiveVector",null,Enumerable.Range(start,4).Select(i=>ShaderValue.From(g.Uniform<ShaderFloat>("ssgiR"+i))).ToArray());
        var regions=motion is null?[]:Enumerable.Range(0,4).Select(i=>(RegionVector(i*8),RegionVector(i*8+4))).ToArray();
        ShaderExpr<ShaderBool>? reactive=null;
        if(motion is not null)reactive=Reactive(g,position,regions);
        var lo=now;var hi=now;
        for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)if(x!=0||y!=0)
        {
            var near=g.Add(uv,g.Multiply(g.Constant(new Vector2(x*2,y*2)),size));
            var v=g.Call<ShaderFloat4>("ssgiTemporalNeighbor",null,ShaderValue.From(g.Sample(current,near,g.Constant(0f))),
                ShaderValue.From(g.Sample(guide,near,g.Constant(0f))),ShaderValue.From(packed),ShaderValue.From(now));
            lo=g.Min(lo,v);hi=g.Max(hi,v);
            if(motion is not null){
                var p=PackedTemporalSurfaceHistory.DecodeGuide(g,g.Sample(guide,near,g.Constant(0f)));
                var world=RenderViewShader.Reconstruct(g,HalfTexelUv(g,near),g.Call<ShaderFloat>("ssgiDepth",null,ShaderValue.From(p))).WorldPosition;
                reactive=g.Or(reactive!.Value,Reactive(g,world,regions));
            }
        }
        string finite(string n)=>"all((asuint("+n+")&2139095040)!=2139095040)";
        string accepted="reuse==1&&clip.w>1e-8&&all(abs(clip.xy/clip.w)<1)&&clip.z>=0&&clip.z<clip.w&&p.x<1&&oldP.x<1&&all(p.zw==oldP.zw)&&(p.z!=0||p.w!=0)&&abs(clip.z/clip.w-oldP.x)<=.00025&&dot(n.yzw,oldN.yzw)-.003>=.9&&old.w>=1&&old.w<=32";
        Function(g,"ssgiTemporalResolve",ShaderValueType.Float4,ShaderSemantic.None,
            [P("now",ShaderValueType.Float4),P("old",ShaderValueType.Float4,ShaderSemantic.LinearColor),P("p",ShaderValueType.Float4),P("oldP",ShaderValueType.Float4),P("n",ShaderValueType.Float4),P("oldN",ShaderValueType.Float4),P("clip",ShaderValueType.Float4),P("lo",ShaderValueType.Float4),P("hi",ShaderValueType.Float4),P("reuse",ShaderValueType.Float),P("weight",ShaderValueType.Float)],
            string.Join("&&",new[]{"now","old","p","oldP","n","oldN","clip","lo","hi","reuse"}.Select(finite))+"&&(reuse==0||reuse==1)&&old.w>=0&&old.w<=32&&floor(old.w)==old.w&&all(now.rgb>=0)&&all(old.rgb>=0)?(p.x<1&&(p.z!=0||p.w!=0)?("+accepted+"?float4(lerp(now.rgb,clamp(old.rgb,lo.rgb,hi.rgb),min(weight,old.w/(old.w+1))),min(32.0,old.w+1)):float4(now.rgb,1)):float4(0)):float4(asfloat(2143289344))");
        reuseValue=reactive is null?g.Uniform<ShaderFloat>("ssgiReuse"):g.Select(reactive.Value,g.Constant(0f),g.Uniform<ShaderFloat>("ssgiReuse"));
        return g.Call<ShaderFloat4>("ssgiTemporalResolve",null,ShaderValue.From(now),ShaderValue.From(old),ShaderValue.From(packed),ShaderValue.From(oldPacked),ShaderValue.From(decoded),ShaderValue.From(oldDecoded),ShaderValue.From(clip),ShaderValue.From(lo),ShaderValue.From(hi),ShaderValue.From(reuseValue.Value),ShaderValue.From(g.Constant(historyWeight)));
    }
    private static ShaderExpr<ShaderBool> Reactive(ShaderGraphBuilder g,ShaderExpr<ShaderFloat3> position,(ShaderExpr<ShaderFloat4> Min,ShaderExpr<ShaderFloat4> Max)[] regions)
    {
        Function(g,"ssgiReactive",ShaderValueType.Bool,ShaderSemantic.None,[P("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),P("lo",ShaderValueType.Float4),P("hi",ShaderValueType.Float4)],
            "lo.w==1&&all(p>=lo.xyz)&&all(p<=hi.xyz)");
        var result=g.Constant(false);for(int i=0;i<4;i++)result=g.Or(result,g.Call<ShaderBool>("ssgiReactive",null,ShaderValue.From(position),ShaderValue.From(regions[i].Min),ShaderValue.From(regions[i].Max)));return result;
    }
}

/// <summary>Successful-render metadata only. Prepare is side-effect free; Commit follows completed GPU work.
/// Revision must change for any geometry, material, donor/light or LOD/coverage change. Pixels are not game saves.</summary>
public sealed class ScreenGlobalIlluminationTemporalState
{
    private ForwardCamera? previous;
    private string? revision;
    private int width,height,phase;
    private long version,frames;
    public long Frames=>frames;
    public ScreenGlobalIlluminationTemporalFrame Prepare(ForwardCamera camera,int width,int height,string revision,bool reset=false)
    {
        ArgumentNullException.ThrowIfNull(camera);camera.Validate();
        if(width<1||width>4096||height<1||height>4096||string.IsNullOrEmpty(revision)||revision.Length>256)throw new RenderContractException("SCREEN_GI_TEMPORAL_FRAME");
        bool reuse=!reset&&previous is not null&&this.width==width&&this.height==height&&this.revision==revision
            &&previous.Orthographic==camera.Orthographic&&Vector3.Distance(previous.Eye,camera.Eye)<=2
            &&Vector3.Dot(Vector3.Normalize(previous.ViewDirection),Vector3.Normalize(camera.ViewDirection))>.9f;
        var m=(reuse?previous!:camera).ViewProjection;
        float[] values=[m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44];
        var uniforms=Enumerable.Range(0,16).ToDictionary(i=>"ssgiM"+i,i=>new[]{values[i]});uniforms.Add("ssgiReuse",[reuse?1:0]);
        return new(this,version,camera,width,height,revision,reuse,reuse?phase:0,uniforms);
    }
    public void Commit(ScreenGlobalIlluminationTemporalFrame frame)
    {
        if(frame.Owner!=this||frame.Version!=version)throw new RenderContractException("SCREEN_GI_TEMPORAL_RECEIPT");
        previous=frame.Camera;width=frame.Width;height=frame.Height;revision=frame.Revision;phase=(frame.Phase+1)%64;frames++;version++;
    }
    public void Reset(){previous=null;revision=null;frames=0;phase=0;version++;}
}
public sealed class ScreenGlobalIlluminationTemporalFrame
{
    internal ScreenGlobalIlluminationTemporalState Owner {get;}
    internal long Version {get;}
    internal ForwardCamera Camera {get;}
    internal string Revision {get;}
    public int Width {get;}
    public int Height {get;}
    public bool Reuse {get;}
    public int Phase {get;}
    public IReadOnlyDictionary<string,float[]> Uniforms {get;}
    internal ScreenGlobalIlluminationTemporalFrame(ScreenGlobalIlluminationTemporalState owner,long version,ForwardCamera camera,int width,int height,string revision,bool reuse,int phase,Dictionary<string,float[]> uniforms)
    {Owner=owner;Version=version;Camera=camera;Width=width;Height=height;Revision=revision;Reuse=reuse;Phase=phase;Uniforms=uniforms;}
}
