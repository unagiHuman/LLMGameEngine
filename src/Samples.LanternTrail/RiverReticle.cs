using System.Numerics;
using Engine.Rendering;
namespace Samples.LanternTrail;

// Drawn after water and tone mapping on both targets. No fish position/AI data enters this shader.
public static class RiverReticle
{
    public static ShaderProgram Program()
    {
        var g=new ShaderGraphBuilder();
        g.RegisterNative(new("riverReticleCoverage",ShaderValueType.Float,ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2),new("aim",ShaderValueType.Float4)],
            "aim.w*(1-smoothstep(.8,1.8,min(max(abs((uv.x-aim.x)*1280)-9,abs((uv.y-aim.y)*720)-.7),max(abs((uv.y-aim.y)*720)-9,abs((uv.x-aim.x)*1280)-.7))))",
            [ShaderStage.Compute],[]));
        var aim=g.Uniform<ShaderFloat4>("aim");
        var coverage=g.Call<ShaderFloat>("riverReticleCoverage",null,ShaderValue.From(g.Input<ShaderFloat2>("uv")),ShaderValue.From(aim));
        g.RegisterNative(new("decodeReticleBackground",ShaderValueType.Float3,ShaderSemantic.LinearColor,
            [new("c",ShaderValueType.Float4,ShaderSemantic.SrgbColor)],
            "float3(c.r<=.04045?c.r/12.92:pow((c.r+.055)/1.055,2.4),c.g<=.04045?c.g/12.92:pow((c.g+.055)/1.055,2.4),c.b<=.04045?c.b/12.92:pow((c.b+.055)/1.055,2.4))",
            [ShaderStage.Compute],[]));
        var encoded=g.Input<ShaderFloat4>("color",ShaderSemantic.SrgbColor);
        var background=g.Call<ShaderFloat3>("decodeReticleBackground",null,ShaderValue.From(encoded));
        var linear=g.Lerp(background,g.Rgb(g.Uniform<ShaderFloat4>("ink",ShaderSemantic.LinearColor)),coverage);
        var overlay=g.Compose(g.LinearToSrgb(linear),g.Constant(1f));
        return g.Build("riverReticle",g.Select(g.Less(coverage,g.Constant(.0001f)),encoded,overlay));
    }
    public static IReadOnlyDictionary<string,float[]> Values(SpearWorld world,ForwardCamera camera,bool ended)
    {
        var p=Vector4.Transform(new Vector4(world.Aim.Metres,1),camera.ViewProjection);
        float x=MathF.Abs(p.W)<1e-6f?.5f:p.X/p.W*.5f+.5f,y=MathF.Abs(p.W)<1e-6f?.5f:p.Y/p.W*.5f+.5f;
        bool visible=!ended&&p.W>0&&x is >=0 and <=1&&y is >=0 and <=1;
        return new Dictionary<string,float[]>{{"aim",[x,y,0,visible?1:0]},
            {"ink",world.Phase==1?[1,.48f,.09f,1]:world.InRange?[.93f,.95f,.87f,1]:[1,.16f,.10f,1]}};
    }
}
