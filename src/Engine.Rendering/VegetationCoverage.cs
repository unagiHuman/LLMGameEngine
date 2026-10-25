using System.Numerics;
namespace Engine.Rendering;

/// <summary>Reversible distance thinning of nested vegetation cards. The UV rank stays attached to the
/// moving leaf. Use the same observer and Surface evaluation for the raster and masked caster.</summary>
public static class VegetationCoverage
{
    public static float Weight(float distance,float start,float end)
    {
        if(!float.IsFinite(distance)||distance<0||!float.IsFinite(start)||start<0||!float.IsFinite(end)||end<=start)
            throw new RenderContractException("VEGETATION_COVERAGE_RANGE");
        float t=Math.Clamp((distance-start)/(end-start),0,1);return 1-t*t*(3-2*t);
    }
    public static float Rank(Vector2 uv)
    {
        if(!float.IsFinite(uv.X)||!float.IsFinite(uv.Y)||Math.Abs(uv.X)>1024||Math.Abs(uv.Y)>1024)
            throw new RenderContractException("VEGETATION_COVERAGE_UV");
        return RenderLodCrossfade.Rank((int)MathF.Floor(uv.X*64),(int)MathF.Floor(uv.Y*64));
    }
    /// <summary>fade = (detail start/end, population start/end) in horizontal metres. Equal endpoints
    /// disable that band. amount is an authored [0,1] coverage multiplier; production validation is retained.</summary>
    public static ShaderExpr<ShaderFloat> Mask(ShaderGraphBuilder graph,ShaderExpr<ShaderFloat2> uv,
        ShaderExpr<ShaderFloat3> world,ShaderExpr<ShaderFloat3> observer,ShaderExpr<ShaderFloat4> fade,ShaderExpr<ShaderFloat> amount)
    {
        graph.RegisterNative(new("vegetationDistance",ShaderValueType.Float,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("eye",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],
            "length(p.xz-eye.xz)",[ShaderStage.Fragment],["float32"]));
        graph.RegisterNative(new("vegetationWeight",ShaderValueType.Float,ShaderSemantic.None,
            [new("d",ShaderValueType.Float),new("f",ShaderValueType.Float4),new("a",ShaderValueType.Float)],
            "(a>=0&&a<=1)?min(f.y>f.x?1-smoothstep(f.x,f.y,d):1,f.w>f.z?1-smoothstep(f.z,f.w,d):1)*a:-1",[ShaderStage.Fragment],["float32"]));
        // Float-only binary arithmetic is exact on integer UV cells; no transcendental hash or i64 literals.
        string rank="(0.5";
        for(int bit=0;bit<3;bit++){
            int divisor=1<<bit,xorWeight=1<<(6-2*bit),yWeight=1<<(5-2*bit);
            rank+=$"+frac((floor(uv.x*64/{divisor})+floor(uv.y*64/{divisor}))*0.5)*{xorWeight}+frac(floor(uv.y*64/{divisor})*0.5)*{yWeight}";
        }
        rank+=")/64";
        graph.RegisterNative(new("vegetationRankMask",ShaderValueType.Float,ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2),new("w",ShaderValueType.Float)],
            $"(w>=0&&w<=1)?(({rank})<w?1:0):-1",[ShaderStage.Fragment],["float32"]));
        var distance=graph.Call<ShaderFloat>("vegetationDistance",null,ShaderValue.From(world),ShaderValue.From(observer));
        var weight=graph.Call<ShaderFloat>("vegetationWeight",null,ShaderValue.From(distance),ShaderValue.From(fade),ShaderValue.From(amount));
        return graph.Call<ShaderFloat>("vegetationRankMask",null,ShaderValue.From(uv),ShaderValue.From(weight));
    }
}
