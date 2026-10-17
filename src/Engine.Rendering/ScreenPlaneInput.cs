using System.Numerics;

namespace Engine.Rendering;

/// <summary>Convert screen axes (right, up) to a quantized direction on the world XZ plane.</summary>
public static class ScreenPlaneInput
{
    public const int Units = 1024;
    public static (int X, int Z) Direction(ForwardCamera camera, Vector3 at, int right, int up)
    {
        if (right is < -1 or > 1 || up is < -1 or > 1) throw new ArgumentOutOfRangeException(nameof(right));
        if (right == 0 && up == 0) return (0, 0);
        var m = camera.ViewProjection; var p = Vector4.Transform(new Vector4(at, 1), m);
        // Jacobian of projected XZ at the player. Native and Web use the same Y-down projection contract.
        double a = m.M11 * p.W - p.X * m.M14, b = m.M31 * p.W - p.X * m.M34;
        double c = m.M12 * p.W - p.Y * m.M14, d = m.M32 * p.W - p.Y * m.M34;
        double determinant = a * d - b * c;
        if (!double.IsFinite(determinant) || Math.Abs(determinant) < 1e-12) throw new RenderContractException("INPUT_PLANE_EDGE_ON");
        double x = (right * d + b * up) / determinant, z = (-a * up - right * c) / determinant;
        double scale = Units / Math.Sqrt(x * x + z * z);
        return ((int)Math.Round(x * scale), (int)Math.Round(z * scale));
    }
}
