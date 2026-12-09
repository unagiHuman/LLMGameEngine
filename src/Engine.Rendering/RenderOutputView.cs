namespace Engine.Rendering;

/// <summary>Top-left pixel coordinates in the final output. Width and height are positive.</summary>
public readonly record struct RenderViewportRect(int X, int Y, int Width, int Height)
{
    internal void Validate()
    {
        if (X < 0 || Y < 0 || Width <= 0 || Height <= 0 || (long)X + Width > int.MaxValue || (long)Y + Height > int.MaxValue)
            throw new RenderContractException("RENDER_VIEWPORT_RECT", ToString());
    }

    internal void ValidateBounds(int width, int height)
    {
        if ((long)X + Width > width || (long)Y + Height > height)
            throw new RenderContractException("RENDER_VIEWPORT_BOUNDS", $"{this} in {width}x{height}");
    }

    internal RenderViewportRect Intersect(RenderViewportRect other)
    {
        int left = Math.Max(X, other.X);
        int top = Math.Max(Y, other.Y);
        return new(left, top, Math.Max(0, Math.Min(X + Width, other.X + other.Width) - left),
            Math.Max(0, Math.Min(Y + Height, other.Y + other.Height) - top));
    }
}

/// <summary>An additional camera in an output rectangle, optionally clipped to a smaller scissor rectangle.</summary>
public sealed record RenderOutputView(string Id, ForwardCamera Camera, RenderViewportRect Viewport,
    RenderViewportRect? Scissor = null, uint Layers = uint.MaxValue)
{
    /// <summary>Keep the main color and clear depth before drawing (Three overlay after clearDepth()).</summary>
    internal bool Overlay { get; init; }

    internal void Validate()
    {
        RenderLight.ValidateId(Id);
        if (Camera is null) throw new RenderContractException("RENDER_VIEWPORT_CAMERA", Id);
        Camera.Validate();
        Viewport.Validate();
        Scissor?.Validate();
    }

    internal RenderViewportRect EffectiveScissor => Scissor is { } scissor ? Viewport.Intersect(scissor) : Viewport;
}
