using System.Numerics;
using Engine.Rendering;

namespace Samples.BrowserSurface;

/// <summary>One public Shader IR and shadow declaration shared by the game and SDK cook.</summary>
public static class SurfaceRecipe
{
    public const string CodeVersion="ssgi-importance-v1";
    public static Vector3 EmitterCenter=>new(-14,5,10);
    public const float EmitterRadius=2.25f;
    public static Vector3 EmitterRadiance=>new(24,3,.5f);
    public static Vector3 WallCenter=>new(-11,3,7);
    public static Vector3 WallSize=>new(1,6,5);
    public static ScreenGiProxyScene ProxyScene()=>new([new(EmitterCenter,EmitterRadius,EmitterRadiance)],
        [new(new(-4,0,-1),new(-2,2.5f,1)),new(new(-1,0,-1),new(1,2,1)),new(new(2.3f,0,-.7f),new(3.7f,3,.7f)),
        new(new(-12,-.2f,-12),new(12,0,12)),new(WallCenter-WallSize*.5f,WallCenter+WallSize*.5f)],32);
    public const string SceneId="surface-world", ProgramId="surface";
    public static RenderLight Sun()=>RenderLight.Directional("sun",Vector3.Normalize(new Vector3(-6,10,7)),new(1,.88f,.72f),3,true);
    public static RenderLighting Lights()=>new([Sun(),RenderLight.Point("fill",new(4,4,3),new(.2f,.45f,1),95,18),
        RenderLight.Spot("spot",new(-3,6,3),Vector3.Normalize(new Vector3(0,-1,-.25f)),new(1,.25f,.08f),220,18,.22f,.65f)]);
    public static RenderDirectionalShadow Shadow()=>new("sun-map",SceneId,Sun(),
        Matrix4x4.CreateLookAt(new(-6,10,7),Vector3.Zero,Vector3.UnitY)*Matrix4x4.CreateOrthographic(24,24,.1f,45),1024,.0008f,1,RenderShadowFilter.Interpolated);
    public static Texture2DAsset NormalMap()=>new(2,2,[158,128,250,255,98,128,250,255,128,158,250,255,128,98,250,255],
        TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Repeat);
    public static MaterialProgramBinding Binding()=>new(ProgramId,textures:new Dictionary<string,Texture2DAsset>{{"normalMap",NormalMap()}});
    public static RenderGBufferLightingBinding LightingBinding()=>new(lighting:Lights(),shadows:new Dictionary<string,RenderDirectionalShadow>{{"sunDepth",Shadow()}});
    public static ShaderProgram LightingProgram()
    {
        var g=new ShaderGraphBuilder();var buffer=g.GBufferSurface();var pixel=g.CurrentPixel(buffer);
        var radiance=g.Add(g.DirectLighting(pixel.Surface,pixel.WorldPosition,pixel.ViewDirection,g.ShadowMap2D("sunDepth",RenderShadowFilter.Interpolated),g.GeometricNormal(buffer)),pixel.Surface.Emission);
        return g.Build("sdkSurfaceLighting",g.Compose(radiance,g.Constant(1f)));
    }
    public static ShaderProgram Fragment()=>Fragment(false);
    public static ShaderProgram EmitterFragment()=>Fragment(true);
    private static ShaderProgram Fragment(bool emitter)
    {
        var g=new ShaderGraphBuilder();
        var color=g.Multiply(g.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor),g.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor));
        var data=g.Sample(g.Texture2D("normalMap",ShaderSemantic.None),g.Input<ShaderFloat2>("uv"),g.Constant(0f));
        var normal=MaterialNormalMapping.ToWorld(g,MaterialNormalMapping.Decode(g,data,g.Constant(.45f)));
        var surface=new ShaderMaterialSurface(emitter?g.Constant(new Vector4(0,0,0,1),ShaderSemantic.LinearColor):color,g.Uniform<ShaderFloat>("metallic"),g.Uniform<ShaderFloat>("roughness"),emitter?g.Constant(EmitterRadiance,ShaderSemantic.LinearColor):g.Scale(g.Rgb(color),g.Constant(.015f)),normal);
        return g.BuildSurface(emitter?"sdkEmitter":"sdkSurface",surface);
    }
    public static ShaderProgram DonorProgram()
    {
        var g=new ShaderGraphBuilder();var buffer=g.GBufferSurface();var p=g.CurrentPixel(buffer);var normal=g.GeometricNormal(buffer);
        var radiance=g.Add(ScreenSpaceGlobalIllumination.DirectDiffuse(g,p.Surface,p.WorldPosition,p.ViewDirection,g.ShadowMap2D("sunDepth",RenderShadowFilter.Interpolated),normal),p.Surface.Emission);
        radiance=g.Lerp(radiance,g.Uniform<ShaderFloat3>("donorConstant",ShaderSemantic.LinearColor),g.Uniform<ShaderFloat>("constantMode"));
        return g.Build("ssgiDonor",ScreenSpaceGlobalIllumination.DonorRecord(g,radiance));
    }
    public static RenderGBufferLightingBinding DonorBinding()=>new(new Dictionary<string,float[]>{{"donorConstant",[0,0,0]},{"constantMode",[0]}},Lights(),shadows:new Dictionary<string,RenderDirectionalShadow>{{"sunDepth",Shadow()}});
    public static RenderAuthoringPlan Plan()=>Plan(true,true);
    public static RenderAuthoringPlan Plan(bool enabled,bool temporal=false)
    {
        var b=new RenderAuthoringBuilder();b.Shadow(Shadow());b.MaterialProgram(ProgramId,Fragment());b.MaterialProgram("emitter",EmitterFragment());
        var surface=b.GBuffer("surface",RenderGBufferLayout.StandardHalf);
        var lighting=b.GBufferLightingBound("lighting",surface,LightingProgram(),LightingBinding());
        if(!enabled)return b.Build(b.ToneMap("tone",lighting));
        var donor=b.GBufferLightingBound("donor",surface,DonorProgram(),DonorBinding());
        var gi=ScreenSpaceGlobalIllumination.Compose(b,"gi",surface,lighting,donor,new(){Temporal=temporal,Motion=temporal,HiZLevel=6,HierarchicalTraversal=true,OccupiedDepthSkip=true,PrecomputeDepthIntervals=true,OffscreenFallback=ProxyScene().CreateImportanceSampledFallback(includeCosineReference:true)});
        return b.Build(b.ToneMap("tone",gi.Color));
    }
}
