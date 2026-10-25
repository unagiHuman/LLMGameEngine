using System.Numerics;

namespace Engine.Rendering;

/// <summary>Client-pixel viewport. Integer positions address pixel centers; Project reverses the half-pixel convention.</summary>
public readonly record struct ScreenViewport(int X, int Y, int Width, int Height)
{
    public void Validate()
    { if (Width is < 1 or > 32768 || Height is < 1 or > 32768) throw new RenderContractException("PICK_VIEWPORT"); }
}

/// <summary>World-space ray starting at the raster near plane, limited by the raster far plane.</summary>
public readonly record struct ScreenRay(Vector3 Origin, Vector3 Direction, float MaximumDistance)
{
    public static bool TryCreate(ForwardCamera camera, Vector2 pixel, ScreenViewport viewport, out ScreenRay ray, bool allowOutside = false)
    {
        ArgumentNullException.ThrowIfNull(camera); viewport.Validate();
        if (!float.IsFinite(pixel.X) || !float.IsFinite(pixel.Y)) throw new RenderContractException("PICK_PIXEL");
        ray = default;
        var relative = pixel - new Vector2(viewport.X, viewport.Y);
        if (!allowOutside && (relative.X < 0 || relative.Y < 0 || relative.X >= viewport.Width || relative.Y >= viewport.Height)) return false;
        var view = RenderViewInputs.Create(camera);
        Vector2 uv = (relative + new Vector2(.5f)) / new Vector2(viewport.Width, viewport.Height);
        var near = view.Sample(uv, 0); var middle = view.Sample(uv, .5f);
        if (!near.SurfaceValid || !middle.SurfaceValid) return false;
        var delta = middle.WorldPosition - near.WorldPosition; float length = delta.Length();
        if (!float.IsFinite(length) || length < 1e-12f) return false;
        var direction = delta / length;
        if (Vector3.Dot(direction, view.Forward) <= 0) throw new RenderContractException("PICK_DEPTH_DIRECTION");
        Vector4 far = Vector4.Transform(new Vector4(uv * 2 - Vector2.One, 1, 1), view.InverseViewProjection);
        float maximum = float.PositiveInfinity;
        if (MathF.Abs(far.W) >= RenderViewInputs.MinimumHomogeneousW)
        {
            maximum = Vector3.Distance(new(far.X / far.W, far.Y / far.W, far.Z / far.W), near.WorldPosition);
            if (!float.IsFinite(maximum) || maximum <= 0) return false;
        }
        ray = new(near.WorldPosition, direction, maximum); return true;
    }
    public static RenderViewProjection Project(ForwardCamera camera, Vector3 point, ScreenViewport viewport, out Vector2 pixel)
    {
        viewport.Validate(); var projected = RenderViewInputs.Create(camera).Project(point);
        pixel = projected.Uv * new Vector2(viewport.Width, viewport.Height) + new Vector2(viewport.X, viewport.Y) - new Vector2(.5f);
        return projected;
    }
    public bool TryPlane(Vector3 point, Vector3 normal, out Vector3 intersection)
    {
        intersection = default;
        if (!RenderMath.Finite(point) || !RenderMath.Finite(normal)) throw new RenderContractException("PICK_PLANE");
        double denominator = (double)normal.X * Direction.X + (double)normal.Y * Direction.Y + (double)normal.Z * Direction.Z;
        if (Math.Abs(denominator) < 1e-10) return false;
        double distance = ((double)normal.X * (point.X - Origin.X) + (double)normal.Y * (point.Y - Origin.Y) + (double)normal.Z * (point.Z - Origin.Z)) / denominator;
        if (distance < 0 || distance > MaximumDistance) return false;
        intersection = Origin + Direction * (float)distance; return RenderMath.Finite(intersection);
    }
}
