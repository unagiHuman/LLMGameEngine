namespace Engine.Rendering;

/// <summary>Correspondence for a declared nearest transparent representative. Identity/depth/coverage are checked;
/// blended vectors and overlapping layers are never accepted as a unique surface donor.</summary>
public static class TransparentTemporalSurface
{
    public static ShaderTemporalSurface Reproject(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat4> motion,
        ShaderExpr<ShaderFloat4> currentGuide,ShaderExpr<ShaderFloat4> previousGuide,ShaderExpr<ShaderFloat> deviceDepthTolerance)
    {
        graph.EnsureNative(new("transparentTemporalDecision",ShaderValueType.Float4,ShaderSemantic.None,
            [new("motion",ShaderValueType.Float4),new("current",ShaderValueType.Float4),new("previous",ShaderValueType.Float4),new("tolerance",ShaderValueType.Float)],
            "float4(motion.xy,(all((asuint(motion)&2139095040)!=2139095040)&&all((asuint(current)&2139095040)!=2139095040)&&all((asuint(previous)&2139095040)!=2139095040)&&motion.w==1.0&&all(motion.xy>=0.0)&&all(motion.xy<=1.0)&&motion.z>=0.0&&motion.z<1.0&&current.y>=1.0&&current.y==previous.y&&current.z>0.0&&previous.z>0.0&&abs(current.z-previous.z)<=0.05&&current.w>=0.0&&current.w<1.0&&previous.w>=0.0&&previous.w<1.0&&abs(motion.z-previous.x)<=tolerance)?float2(1.0):float2(0.0))",
            [ShaderStage.Compute],["float32"]){Source=new("<TransparentTemporalSurface>",Symbol:"Reproject")});
        graph.EnsureNative(new("transparentTemporalUv",ShaderValueType.Float2,ShaderSemantic.None,[new("v",ShaderValueType.Float4)],"v.xy",[ShaderStage.Compute],["float32"]));
        graph.EnsureNative(new("transparentTemporalAccepted",ShaderValueType.Bool,ShaderSemantic.None,[new("v",ShaderValueType.Float4)],"v.z==1.0&&v.w==1.0",[ShaderStage.Compute],["float32"]));
        var decision=graph.Call<ShaderFloat4>("transparentTemporalDecision",null,ShaderValue.From(motion),ShaderValue.From(currentGuide),ShaderValue.From(previousGuide),ShaderValue.From(deviceDepthTolerance));
        return new(graph,decision,graph.Call<ShaderFloat2>("transparentTemporalUv",null,ShaderValue.From(decision)),graph.Call<ShaderBool>("transparentTemporalAccepted",null,ShaderValue.From(decision)));
    }
}
