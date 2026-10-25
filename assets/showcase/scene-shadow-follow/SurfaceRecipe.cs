using System.Numerics;
using Engine.Rendering;

namespace Samples.ShadowFollow;

/// <summary>One public Shader IR and shadow declaration shared by the game and SDK cook.</summary>
public static class SurfaceRecipe
{
    public const string CodeVersion="v2-receiver-plane";
    public const string SceneId="surface-world", ProgramId="surface";
    public static RenderLight Sun()=>RenderLight.Directional("sun",Vector3.Normalize(new Vector3(-6,10,7)),new(1,.88f,.72f),3,true);
    public static RenderLighting Lights()=>new([Sun(),RenderLight.Point("fill",new(4,4,3),new(.2f,.45f,1),95,18),
        RenderLight.Spot("spot",new(-3,6,3),Vector3.Normalize(new Vector3(0,-1,-.25f)),new(1,.25f,.08f),220,18,.22f,.65f)]);
    public static RenderLighting LightsWithout(RenderLightType type)=>new(Lights().Lights.Select(l=>l.Type switch{
        RenderLightType.Directional=>RenderLight.Directional(l.Id,l.Direction,l.LinearColor,l.Type==type?0:l.Intensity,l.CastShadow),
        RenderLightType.Point=>RenderLight.Point(l.Id,l.Position,l.LinearColor,l.Type==type?0:l.Intensity,l.Range),
        _=>RenderLight.Spot(l.Id,l.Position,l.Direction,l.LinearColor,l.Type==type?0:l.Intensity,l.Range,l.InnerRadians,l.OuterRadians)}));
    public static ForwardCamera SelectionCamera()=>ForwardCamera.Game with{Eye=new(0,3,12),ViewDirection=Vector3.UnitZ};
    public static RenderDirectionalShadow Shadow()
    {
        var view=Matrix4x4.CreateLookAt(new(-6,10,7),Vector3.Zero,Vector3.UnitY);
        return new RenderDirectionalShadow("sun-map",SceneId,Sun(),SelectionCamera(),[
            new("near",view*Matrix4x4.CreateOrthographic(16,16,.1f,45),1024,0,9.5f,.0008f,1),
            new("middle",view*Matrix4x4.CreateOrthographic(24,24,.1f,45),512,9.5f,11,.0008f,1),
            new("far",view*Matrix4x4.CreateOrthographic(40,40,.1f,65),256,11,45,.0008f,1)],.2f,RenderShadowFilter.Interpolated);
    }
    public static Texture2DAsset NormalMap()=>new(2,2,[158,128,250,255,98,128,250,255,128,158,250,255,128,98,250,255],
        TextureColorSpace.Data,TextureFilter.Linear,TextureAddress.Repeat);
    public static MaterialProgramBinding Binding()=>new(ProgramId,textures:new Dictionary<string,Texture2DAsset>{{"normalMap",NormalMap()}});
    public static RenderGBufferLightingBinding LightingBinding()=>new(lighting:Lights(),shadows:new Dictionary<string,RenderDirectionalShadow>{{"sunShadow",Shadow()}});
    public static ShaderProgram LightingProgram()
    {
        var g=new ShaderGraphBuilder();var buffer=g.GBufferSurface();var pixel=g.CurrentPixel(buffer);
        var radiance=g.Add(g.DirectLighting(pixel.Surface,pixel.WorldPosition,pixel.ViewDirection,g.ShadowCascades2D("sunShadow",RenderShadowFilter.Interpolated),g.GeometricNormal(buffer)),pixel.Surface.Emission);
        return g.Build("sdkSurfaceLighting",g.Compose(radiance,g.Constant(1f)));
    }
    public static ShaderProgram Fragment()
    {
        var g=new ShaderGraphBuilder();
        var color=g.Multiply(g.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor),g.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor));
        var data=g.Sample(g.Texture2D("normalMap",ShaderSemantic.None),g.Input<ShaderFloat2>("uv"),g.Constant(0f));
        var normal=MaterialNormalMapping.ToWorld(g,MaterialNormalMapping.Decode(g,data,g.Constant(.45f)));
        var surface=new ShaderMaterialSurface(color,g.Uniform<ShaderFloat>("metallic"),g.Uniform<ShaderFloat>("roughness"),g.Scale(g.Rgb(color),g.Constant(.015f)),normal);
        return g.BuildSurface("sdkSurface",surface);
    }
    public static MaterialProgramBinding AlphaBinding(float gain=1.2f,bool flat=false,RenderLighting? lighting=null)=>new("alpha",lighting:lighting??Lights(),uniforms:new Dictionary<string,float[]>{{"gain",[gain]}},textures:new Dictionary<string,Texture2DAsset>{{"normalMap",flat?new Texture2DAsset(1,1,[128,128,255,255],TextureColorSpace.Data):NormalMap()}},shadows:new Dictionary<string,RenderDirectionalShadow>{{"sunShadow",Shadow()}});
    public static ShaderProgram AlphaFragment()
    {
        var g=new ShaderGraphBuilder();
        var color=g.Multiply(g.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor),g.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor));
        var tex=g.Sample(g.Texture2D("normalMap",ShaderSemantic.None),g.Input<ShaderFloat2>("uv"),g.Constant(0f));
        var geometricNormal=g.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        var normal=MaterialNormalMapping.ToWorld(g,MaterialNormalMapping.Decode(g,tex,g.Constant(.6f)),geometricNormal);
        var surface=new ShaderMaterialSurface(color,g.Uniform<ShaderFloat>("metallic"),g.Uniform<ShaderFloat>("roughness"),g.Scale(g.Rgb(color),g.Constant(.08f)),normal);
        var direct=g.DirectLighting(surface,g.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition),
            g.Input<ShaderFloat3>("worldViewDirection",ShaderSemantic.WorldDirection),g.ShadowCascades2D("sunShadow",RenderShadowFilter.Interpolated),geometricNormal);
        var radiance=g.Scale(g.Add(direct,g.Scale(g.Rgb(color),g.Constant(.12f))),g.Uniform<ShaderFloat>("gain"));
        return g.BuildBoundStraightAlphaSurface("warmGlass",surface with{LightingRadiance=radiance});
    }
    public static RenderAuthoringPlan Plan()
    {
        var b=new RenderAuthoringBuilder();b.Shadow(Shadow());b.MaterialProgram(ProgramId,Fragment());b.MaterialProgram("alpha",AlphaFragment());
        var surface=b.GBuffer("surface",RenderGBufferLayout.StandardHalf);
        var lighting=b.GBufferLightingBound("lighting",surface,LightingProgram(),LightingBinding());
        var alpha=b.SortedAlphaLayer("alpha",lighting,surface,RenderAuthoringSceneSelection.Include(5,6,7),AlphaFragment());
        return b.Build(b.ToneMap("tone",alpha));
    }
}
