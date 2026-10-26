using System.Numerics;

namespace Engine.Rendering;

// Normalized, top-left viewport coordinates. A press owns its coordinates and sequence.
public readonly record struct PointerSample(int X, int Y, bool Inside = true)
{
    public const int Units = 65535;
    public void Validate() { if (X is < 0 or > Units || Y is < 0 or > Units) throw new ArgumentOutOfRangeException(nameof(PointerSample)); }
}
public readonly record struct QuantizedPoint(int X,int Y,int Z);
public readonly record struct QuantizedAim(int X, int Y, int Z)
{
    // Optional quantized launch origin. Existing plane-point callers retain their original contract.
    public QuantizedPoint? Origin {get;init;}
}
public readonly record struct PrimaryAction(long Sequence, QuantizedAim Target);
public readonly record struct AimRay(Vector3 Origin, Vector3 Direction);
public static class PointerInput
{
    // ForwardCamera uses a Y-down clip matrix and zero-to-one depth on both targets.
    public static AimRay Ray(ForwardCamera camera, PointerSample pointer)
    {
        pointer.Validate();
        if (!pointer.Inside || !Matrix4x4.Invert(camera.ViewProjection, out var inverse)) throw new ArgumentException("POINTER_OUTSIDE_OR_CAMERA_INVALID");
        Vector3 Unproject(float depth)
        {
            var p = Vector4.Transform(new Vector4(2f*pointer.X/PointerSample.Units-1, 2f*pointer.Y/PointerSample.Units-1, depth, 1), inverse);
            if (!float.IsFinite(p.W) || Math.Abs(p.W)<1e-7f) throw new ArgumentException("POINTER_CAMERA_INVALID");
            return new(p.X/p.W,p.Y/p.W,p.Z/p.W);
        }
        var near=Unproject(0);return new(near,Vector3.Normalize(Unproject(1)-near));
    }
    public static QuantizedAim OnPlane(ForwardCamera camera, PointerSample pointer, float height)
    {
        var ray=Ray(camera,pointer);
        float t=(height-ray.Origin.Y)/ray.Direction.Y;
        if (!float.IsFinite(t)||t<0||t>1000) throw new ArgumentException("AIM_PLANE_UNREACHABLE");
        var p=ray.Origin+t*ray.Direction;
        return new(checked((int)MathF.Round(p.X*1000)),checked((int)MathF.Round(p.Y*1000)),checked((int)MathF.Round(p.Z*1000)));
    }
    /// <summary>A straight camera ray with a launch plane, rather than a depth-dependent convergence point.</summary>
    public static QuantizedAim AlongRay(ForwardCamera camera,PointerSample pointer,float launchHeight,float reach)
    {
        var ray=Ray(camera,pointer);
        float t=(launchHeight-ray.Origin.Y)/ray.Direction.Y;
        if(!float.IsFinite(t)||t<0||t>100||!float.IsFinite(reach)||reach is <=0 or >20)
            throw new ArgumentException("AIM_RAY_UNREACHABLE");
        var origin=ray.Origin+ray.Direction*t;var end=origin+ray.Direction*reach;
        static int Mm(float n)=>checked((int)MathF.Round(n*1000));
        return new(Mm(end.X),Mm(end.Y),Mm(end.Z)){Origin=new(Mm(origin.X),Mm(origin.Y),Mm(origin.Z))};
    }
}
