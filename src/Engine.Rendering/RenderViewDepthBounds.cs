using System.Numerics;
using System.Globalization;
namespace Engine.Rendering;
public static partial class RenderViewShader
{
    public const string DepthBoundsCapability="view-depth-bounds-v1";
    public static bool RequiresDepthBounds(ShaderProgram p)=>p.NodeData.ToArray().Any(n=>n.Operation==ShaderOperation.ViewDepthBounds);
    /// <summary>Conservative linear-depth bounds on a texel-center rectangle. XY are bounds, ZW validity flags.</summary>
    public static ShaderExpr<ShaderFloat4> DepthBounds(ShaderGraphBuilder g,ShaderExpr<ShaderFloat2> lo,ShaderExpr<ShaderFloat2> hi,ShaderExpr<ShaderFloat> minimum,ShaderExpr<ShaderFloat> maximum)=>g.ViewDepthBounds(lo,hi,minimum,maximum);
}
public sealed partial class ShaderGraphBuilder
{
    internal ShaderExpr<ShaderFloat4> ViewDepthBounds(ShaderExpr<ShaderFloat2> lo,ShaderExpr<ShaderFloat2> hi,ShaderExpr<ShaderFloat> minimum,ShaderExpr<ShaderFloat> maximum)=>Append<ShaderFloat4>(ShaderOperation.ViewDepthBounds,ShaderSemantic.None,[Own(lo).Id,Own(hi).Id,Own(minimum).Id,Own(maximum).Id],[],null,new("<RenderViewShader.DepthBounds>"));
}
public sealed partial class RenderViewInputs
{
    public Vector4 DepthBounds(Vector2 lo,Vector2 hi,float minimum,float maximum)
    {
        if(!float.IsFinite(lo.X)||!float.IsFinite(lo.Y)||!float.IsFinite(hi.X)||!float.IsFinite(hi.Y)||!float.IsFinite(minimum)||!float.IsFinite(maximum))throw new RenderContractException("COLOR_VIEW_DEPTH_BOUNDS");
        if(lo.X<0||lo.Y<0||hi.X>1||hi.Y>1||lo.X>hi.X||lo.Y>hi.Y||minimum<0||minimum>=1||maximum<minimum||maximum>1)return Vector4.Zero;
        var m=InverseViewProjection;var rows=new[]{new Vector4(m.M11,m.M12,m.M13,m.M14),new Vector4(m.M21,m.M22,m.M23,m.M24),new Vector4(m.M31,m.M32,m.M33,m.M34),new Vector4(m.M41,m.M42,m.M43,m.M44)};
        var n=rows.Select(r=>Vector3.Dot(new Vector3(r.X,r.Y,r.Z)-Eye*r.W,Forward)).ToArray();
        float x0=lo.X*2-1,x1=hi.X*2-1,y0=lo.Y*2-1,y1=hi.Y*2-1;
        float Lower(float x,float y,float c)=>Math.Min(x0*x,x1*x)+Math.Min(y0*y,y1*y)+c;
        float Upper(float x,float y,float c)=>Math.Max(x0*x,x1*x)+Math.Max(y0*y,y1*y)+c;
        float wlo=Lower(rows[0].W,rows[1].W,rows[3].W),whi=Upper(rows[0].W,rows[1].W,rows[3].W);
        float slope=Lower(n[2]*rows[0].W-n[0]*rows[2].W,n[2]*rows[1].W-n[1]*rows[2].W,n[2]*rows[3].W-n[3]*rows[2].W);
        if(!float.IsFinite(slope)||slope<=0||wlo+Math.Min(0,rows[2].W)<=1e-8f)return Vector4.Zero;
        float lowNumerator=Lower(n[0],n[1],n[3])+minimum*n[2],highNumerator=Upper(n[0],n[1],n[3])+maximum*n[2];
        float low=lowNumerator/(whi+minimum*rows[2].W),high=highNumerator/(wlo+maximum*rows[2].W);
        if(!float.IsFinite(low)||!float.IsFinite(high)||lowNumerator<0)return Vector4.Zero;
        return new(low,high,1,maximum<1?1:0);
    }
}
public static partial class ColorShaderAuthoring
{
    private static string DepthBoundsViewSource(int start)
    {
        string V(int i)=>"uniformValues["+(start+i).ToString(CultureInfo.InvariantCulture)+"]";
        string R(int r)=>"float4("+string.Join(",",Enumerable.Range(r*4,4).Select(V))+")";
        string T(int i)=>"float3("+string.Join(",",Enumerable.Range(i,3).Select(V))+")";
        return "float4 _engineViewDepthBounds(float2 lo,float2 hi,float minimum,float maximum){\n"+
            "if(!_engineViewFinite(lo)||!_engineViewFinite(hi)||!_engineViewFinite(minimum)||!_engineViewFinite(maximum)){_engineViewInvalid=true;return float4(0);}\n"+
            "if(any(lo<0)||any(hi>1)||any(lo>hi)||minimum<0||minimum>=1||maximum<minimum||maximum>1)return float4(0);\n"+
            "float4 r0="+R(0)+",r1="+R(1)+",r2="+R(2)+",r3="+R(3)+";float3 eye="+T(16)+",forward="+T(20)+";\n"+
            "float4 n=float4(dot(r0.xyz-eye*r0.w,forward),dot(r1.xyz-eye*r1.w,forward),dot(r2.xyz-eye*r2.w,forward),dot(r3.xyz-eye*r3.w,forward));\n"+
            "if(!_engineViewFinite(n)){_engineViewInvalid=true;return float4(0);}float2 x=float2(lo.x,hi.x)*2-1,y=float2(lo.y,hi.y)*2-1;\n"+
            "float2 wx=x*r0.w,wy=y*r1.w;float wlo=min(wx.x,wx.y)+min(wy.x,wy.y)+r3.w,whi=max(wx.x,wx.y)+max(wy.x,wy.y)+r3.w;\n"+
            "float2 sx=x*(n.z*r0.w-n.x*r2.w),sy=y*(n.z*r1.w-n.y*r2.w);float slope=min(sx.x,sx.y)+min(sy.x,sy.y)+n.z*r3.w-n.w*r2.w;\n"+
            "if(!_engineViewFinite(slope)||slope<=0||wlo+min(0.0,r2.w)<=1e-8)return float4(0);float2 nx=x*n.x,ny=y*n.y;\n"+
            "float nl=min(nx.x,nx.y)+min(ny.x,ny.y)+n.w+minimum*n.z,nh=max(nx.x,nx.y)+max(ny.x,ny.y)+n.w+maximum*n.z;\n"+
            "float low=nl/(whi+minimum*r2.w),high=nh/(wlo+maximum*r2.w);if(!_engineViewFinite(low)||!_engineViewFinite(high)||nl<0)return float4(0);return float4(low,high,1,maximum<1?1:0); }\n";
    }
}
