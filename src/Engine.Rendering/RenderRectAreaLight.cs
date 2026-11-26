using System.Numerics;

namespace Engine.Rendering;

/// <summary>One-sided rectangular emitter. Its front points along cross(up, right).</summary>
public sealed class RenderRectAreaLight
{
    public string Id { get; }
    public Vector3 Position { get; }
    public Vector3 Right { get; }
    public Vector3 Up { get; }
    public float Width { get; }
    public float Height { get; }
    public Vector3 LinearColor { get; }
    public float Intensity { get; }

    public RenderRectAreaLight(string id, Vector3 position, Vector3 right, Vector3 up,
        float width, float height, Vector3 linearColor, float intensity, bool castShadow = false)
    {
        RenderLight.ValidateId(id);
        if (castShadow) throw new RenderContractException("FORWARD_RECT_AREA_SHADOW_UNSUPPORTED");
        if (!RenderMath.Finite(position) || !float.IsFinite(width) || !float.IsFinite(height) || width <= 0 || height <= 0 ||
            !float.IsFinite(intensity) || intensity < 0 || !RenderMath.Finite(linearColor * intensity) ||
            linearColor.X < 0 || linearColor.Y < 0 || linearColor.Z < 0)
            throw new RenderContractException("FORWARD_RECT_AREA_VALUE", "Supply finite position, positive dimensions and nonnegative linear radiance.");
        if (!RenderMath.Finite(right) || !RenderMath.Finite(up) || MathF.Abs(right.LengthSquared() - 1) > 1e-5f ||
            MathF.Abs(up.LengthSquared() - 1) > 1e-5f || MathF.Abs(Vector3.Dot(right, up)) > 1e-5f)
            throw new RenderContractException("FORWARD_RECT_AREA_AXES", "Right and Up must be orthogonal unit axes.");
        Vector3 areaNormal = Vector3.Cross(right * (width * .5f), up * (height * .5f));
        if (!RenderMath.Finite(areaNormal) || areaNormal == Vector3.Zero)
            throw new RenderContractException("FORWARD_RECT_AREA_VALUE", "The half extents must produce a finite, nonzero area.");
        Id = id;
        Position = position;
        Right = right;
        Up = up;
        Width = width;
        Height = height;
        LinearColor = linearColor;
        Intensity = intensity;
    }
}
