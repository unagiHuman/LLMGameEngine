using System.Numerics;

namespace Engine.Rendering;

// Bounds belong to the uploaded position bytes. Project both the center and the
// absolute radius, with slack for the rounding in the CPU and GPU matrix products.
internal readonly record struct ForwardClipBounds(Vector4 Center, Vector4 Radius)
{
    internal ForwardClipBounds Expanded(float displacement) => new(Center, Radius + new Vector4(displacement, displacement, displacement, 0));

    internal static ForwardClipBounds Capture(ReadOnlySpan<ForwardVertex> vertices)
    {
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        foreach (var vertex in vertices)
        {
            min = Vector3.Min(min, vertex.Position);
            max = Vector3.Max(max, vertex.Position);
        }
        var center = min * .5f + max * .5f;
        var magnitude = Vector3.Max(Vector3.Abs(min), Vector3.Abs(max));
        var radius = Vector3.Max(max - center, center - min) + magnitude * 1e-6f + new Vector3(1e-35f);
        return new(new(center, 1), new(radius, 0));
    }

    internal bool TryProject(Matrix4x4 transform, out ForwardClipBounds projected)
    {
        var rowX = Vector4.Abs(new(transform.M11, transform.M12, transform.M13, transform.M14));
        var rowY = Vector4.Abs(new(transform.M21, transform.M22, transform.M23, transform.M24));
        var rowZ = Vector4.Abs(new(transform.M31, transform.M32, transform.M33, transform.M34));
        var rowW = Vector4.Abs(new(transform.M41, transform.M42, transform.M43, transform.M44));
        var radius = Radius.X * rowX + Radius.Y * rowY + Radius.Z * rowZ + Radius.W * rowW;
        var magnitude = MathF.Abs(Center.X) * rowX + MathF.Abs(Center.Y) * rowY
            + MathF.Abs(Center.Z) * rowZ + MathF.Abs(Center.W) * rowW + radius;
        var center = Vector4.Transform(Center, transform);
        // Stay well below float overflow for all intermediate products, sums and
        // plane comparisons. Uncertain inputs retain the original exact check.
        if (!RenderMath.Finite(magnitude) || Vector4.Max(magnitude, new Vector4(1e30f)) != new Vector4(1e30f)
            || !RenderMath.Finite(center))
        {
            projected = default;
            return false;
        }
        projected = new(center, radius + magnitude * 1e-5f + new Vector4(1e-35f));
        return true;
    }

    internal bool OutsideSides => MathF.Abs(Center.X) - Radius.X > Center.W + Radius.W
        || MathF.Abs(Center.Y) - Radius.Y > Center.W + Radius.W;

    internal bool Outside => OutsideSides || Center.Z + Radius.Z < 0
        || Center.Z - Radius.Z > Center.W + Radius.W;

    internal bool Inside => MathF.Abs(Center.X) + Radius.X < Center.W - Radius.W
        && MathF.Abs(Center.Y) + Radius.Y < Center.W - Radius.W
        && Center.Z - Radius.Z > 0 && Center.Z + Radius.Z < Center.W - Radius.W;
}
