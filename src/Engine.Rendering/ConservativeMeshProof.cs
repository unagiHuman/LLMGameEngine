using System.Numerics;
using System.Runtime.CompilerServices;
namespace Engine.Rendering;

// Only builder-owned, independently validated arrays can acquire a certificate. Weak keys
// prevent a retired mesh or an abandoned candidate from extending its private lifetime.
internal static class ConservativeMeshProof
{
    internal sealed record Bounds(double X,double Y,double Z);
    private static readonly ConditionalWeakTable<ForwardMesh,Bounds> certificates=new();
    internal static void Attach(ForwardMesh owned,RenderBudgetPolicy? policy)
    {
        double x=0,y=0,z=0;
        owned.ValidateForBounds(policy,vertex=>
        {
            x=Math.Max(x,Math.Abs((double)vertex.Position.X));
            y=Math.Max(y,Math.Abs((double)vertex.Position.Y));
            z=Math.Max(z,Math.Abs((double)vertex.Position.Z));
        });
        certificates.Add(owned,new(x,y,z));
    }
    // The renderer calls this only on its private arrays after the complete frame validator
    // has checked every vertex and before it publishes the new isolated receipt.
    internal static Bounds CaptureValidated(ForwardVertex[] vertices)
    {
        double x=0,y=0,z=0;
        foreach(var vertex in vertices)
        {x=Math.Max(x,Math.Abs((double)vertex.Position.X));y=Math.Max(y,Math.Abs((double)vertex.Position.Y));z=Math.Max(z,Math.Abs((double)vertex.Position.Z));}
        return new(x,y,z);
    }
    private static bool Transform(Bounds b,Matrix4x4 m,out double x,out double y,out double z)
    {
        x=b.X*Math.Abs((double)m.M11)+b.Y*Math.Abs((double)m.M21)+b.Z*Math.Abs((double)m.M31)+Math.Abs((double)m.M41);
        y=b.X*Math.Abs((double)m.M12)+b.Y*Math.Abs((double)m.M22)+b.Z*Math.Abs((double)m.M32)+Math.Abs((double)m.M42);
        z=b.X*Math.Abs((double)m.M13)+b.Y*Math.Abs((double)m.M23)+b.Z*Math.Abs((double)m.M33)+Math.Abs((double)m.M43);
        double w=b.X*Math.Abs((double)m.M14)+b.Y*Math.Abs((double)m.M24)+b.Z*Math.Abs((double)m.M34)+Math.Abs((double)m.M44);
        const double limit=(double)float.MaxValue/64d;
        return double.IsFinite(x)&&double.IsFinite(y)&&double.IsFinite(z)&&double.IsFinite(w)
            &&x<limit&&y<limit&&z<limit&&w<limit;
    }
    internal static bool Proves(ForwardMesh mesh,Matrix4x4 world,ForwardCamera camera,Matrix4x4 clip,Matrix4x4 lightClip,Matrix4x4 normal)
    {
        if(!certificates.TryGetValue(mesh,out var b))return false;
        return Proves(b,world,camera,clip,lightClip,normal);
    }
    internal static bool Proves(Bounds b,Matrix4x4 world,ForwardCamera camera,Matrix4x4 clip,Matrix4x4 lightClip,Matrix4x4 normal)
    {
        var n=normal;
        // Identity is exact for TransformNormal: finite components are only multiplied by 1
        // and 0. Mesh.Validate already checked the same length-squared threshold.
        if(n.M11!=1||n.M22!=1||n.M33!=1||n.M12!=0||n.M13!=0||n.M21!=0||n.M23!=0||n.M31!=0||n.M32!=0)return false;
        if(!Transform(b,world,out double wx,out double wy,out double wz)
            ||!Transform(b,clip,out _,out _,out _)
            ||!Transform(b,lightClip,out _,out _,out _))return false;
        if(camera.Orthographic)return true;
        // Two times the real-valued sum bounds all float dot-product rounding, including
        // subnormals; 1e-40 exceeds the absolute error of the finite number of operations.
        double x=Math.Abs((double)camera.Eye.X)+2*wx+1e-40;
        double y=Math.Abs((double)camera.Eye.Y)+2*wy+1e-40;
        double z=Math.Abs((double)camera.Eye.Z)+2*wz+1e-40;
        return double.IsFinite(x)&&double.IsFinite(y)&&double.IsFinite(z)
            &&x*x+y*y+z*z<(double)float.MaxValue/64d;
    }
}
