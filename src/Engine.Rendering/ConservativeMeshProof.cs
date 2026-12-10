using System.Numerics;
using System.Runtime.CompilerServices;
namespace Engine.Rendering;

// Only builder-owned, independently validated arrays can acquire a certificate. Weak keys
// prevent a retired mesh or an abandoned candidate from extending its private lifetime.
internal static class ConservativeMeshProof
{
    internal sealed record Bounds(double X,double Y,double Z,double MinNormalSquared,double MaxNormalSquared);
    private static readonly ConditionalWeakTable<ForwardMesh,Bounds> certificates=new();
    private sealed record ClipBounds(ForwardClipBounds Value);
    private static readonly ConditionalWeakTable<ForwardMesh, ClipBounds> clipBounds = new();

    internal static ForwardClipBounds CaptureOwnedClipBounds(ForwardMesh mesh)
        => certificates.TryGetValue(mesh, out _)
            ? clipBounds.GetValue(mesh, static owned => new(ForwardClipBounds.Capture(owned.Vertices))).Value
            : ForwardClipBounds.Capture(mesh.Vertices);
    internal static void Attach(ForwardMesh owned,RenderBudgetPolicy? policy)
    {
        double x=0,y=0,z=0,minNormal=double.PositiveInfinity,maxNormal=0;
        owned.ValidateForBounds(policy,vertex=>
        {
            x=Math.Max(x,Math.Abs((double)vertex.Position.X));
            y=Math.Max(y,Math.Abs((double)vertex.Position.Y));
            z=Math.Max(z,Math.Abs((double)vertex.Position.Z));
            double nx=vertex.Normal.X,ny=vertex.Normal.Y,nz=vertex.Normal.Z;
            double squared=nx*nx+ny*ny+nz*nz;
            minNormal=Math.Min(minNormal,squared);maxNormal=Math.Max(maxNormal,squared);
        });
        certificates.Add(owned,new(x,y,z,minNormal,maxNormal));
    }
    // The renderer calls this only on its private arrays after the complete frame validator
    // has checked every vertex and before it publishes the new isolated receipt.
    internal static Bounds CaptureValidated(ForwardVertex[] vertices)
    {
        double x=0,y=0,z=0,minNormal=double.PositiveInfinity,maxNormal=0;
        foreach(var vertex in vertices)
        {x=Math.Max(x,Math.Abs((double)vertex.Position.X));y=Math.Max(y,Math.Abs((double)vertex.Position.Y));z=Math.Max(z,Math.Abs((double)vertex.Position.Z));
            double nx=vertex.Normal.X,ny=vertex.Normal.Y,nz=vertex.Normal.Z;
            double squared=nx*nx+ny*ny+nz*nz;minNormal=Math.Min(minNormal,squared);maxNormal=Math.Max(maxNormal,squared);}
        return new(x,y,z,minNormal,maxNormal);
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
        // For identity the original mesh check is exactly the transformed-normal check.
        // Otherwise prove both a lower and upper norm bound for the actual float inverse
        // transpose supplied to the original validator; no assumption is made about its
        // proximity to the mathematical inverse. Uncertain and near-singular cases fall back.
        bool identity=n.M11==1&&n.M22==1&&n.M33==1&&n.M12==0&&n.M13==0&&n.M21==0&&n.M23==0&&n.M31==0&&n.M32==0;
        if(!identity&&!NormalProves(b,n))return false;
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

    private static bool NormalProves(Bounds b,Matrix4x4 n)
    {
        double a=n.M11,c=n.M12,d=n.M13,e=n.M21,f=n.M22,g=n.M23,h=n.M31,i=n.M32,j=n.M33;
        // Gershgorin lower bound on the least eigenvalue of N*N^T, for row-vector normals.
        double aa=a*a+c*c+d*d,bb=e*e+f*f+g*g,cc=h*h+i*i+j*j;
        double ab=a*e+c*f+d*g,ac=a*h+c*i+d*j,bc=e*h+f*i+g*j;
        double norm=aa+bb+cc;
        double lower=Math.Min(aa-Math.Abs(ab)-Math.Abs(ac),Math.Min(bb-Math.Abs(ab)-Math.Abs(bc),cc-Math.Abs(ac)-Math.Abs(bc)));
        // The 1e-12 double arithmetic allowance is much larger than the accumulated
        // double roundoff of the dot products and row sums, including cancellation.
        lower-=norm*1e-12+1e-280;
        double upper=b.MaxNormalSquared*norm*(1+1e-12);
        if(!(lower>0)||!double.IsFinite(upper)||upper>=(double)float.MaxValue/64d)return false;
        // For three float products and two additions, 1e-5 times this Frobenius
        // bound plus 1e-40 covers rounding and subnormals in every component.
        double error=Math.Sqrt(upper)*1e-5+1e-40;
        double length=Math.Sqrt(b.MinNormalSquared*lower*(1-1e-12))-error;
        // Extra margin covers squared-length float arithmetic and threshold rounding.
        return double.IsFinite(length)&&length>Math.Sqrt(ForwardScene.MinimumWorldNormalSquared)*1.0001;
    }
}
