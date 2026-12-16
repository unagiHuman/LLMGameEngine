using System.Collections.ObjectModel;
using System.Numerics;

namespace Engine.Rendering;

/// <summary>Pixel-space, axis-aligned UI bounds. Clipping is performed before GPU upload, including UV adjustment.</summary>
public readonly record struct UiBounds(float X, float Y, float Width, float Height)
{
    internal void Validate()
    {
        if (!float.IsFinite(X) || !float.IsFinite(Y) || !float.IsFinite(Width) || !float.IsFinite(Height)
            || Width <= 0 || Height <= 0 || !float.IsFinite(X + Width) || !float.IsFinite(Y + Height)) throw new RenderContractException("UI_BOUNDS");
    }
}
/// <summary>Ordered top-left, top-right, bottom-right, bottom-left pixel-space corners. Convex quads of either winding are supported.</summary>
public readonly record struct UiQuadCorners(Vector2 P0, Vector2 P1, Vector2 P2, Vector2 P3)
{
    internal UiBounds Validate()
    {
        Vector2[] points = [P0,P1,P2,P3]; double sign = 0;
        for (int i = 0; i < 4; i++)
        {
            var p = points[i]; var q = points[(i+1)%4]; var r = points[(i+2)%4];
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || Math.Abs(p.X) > 1e9f || Math.Abs(p.Y) > 1e9f) throw new RenderContractException("UI_QUAD_CORNERS");
            double cross = ((double)q.X-p.X)*((double)r.Y-q.Y)-((double)q.Y-p.Y)*((double)r.X-q.X);
            if (cross == 0 || !double.IsFinite(cross) || sign != 0 && Math.Sign(cross) != Math.Sign(sign)) throw new RenderContractException("UI_QUAD_CORNERS");
            sign = cross;
        }
        float x = points.Min(p=>p.X), y = points.Min(p=>p.Y);
        var bounds = new UiBounds(x,y,points.Max(p=>p.X)-x,points.Max(p=>p.Y)-y); bounds.Validate(); return bounds;
    }
}
public sealed record UiImageQuad(Texture2DAsset Texture, UiBounds Bounds, Vector4 Uv, Vector4 ColorLinear)
{
    public UiQuadCorners? Corners { get; init; }
}

/// <summary>Owned UI display list; order is painter's order. It never changes world Depth/ObjectIds or performs input routing.</summary>
public sealed class UiLayer
{
    internal UiLayer(int width, int height, UiImageQuad[] quads,RenderBudgetPolicy? deviceBudget=null)
    { Width = width; Height = height; Quads = Array.AsReadOnly(quads);DeviceBudget=deviceBudget; }
    // Only the synchronous product HUD opts into a live coverage plane. Ordinary
    // UiCanvas layers and Texture2DAsset snapshots never expose writable pixels.
    internal byte[]? LiveCoverage { get; init; }
    internal long CoverageRevision { get; set; }
    public RenderBudgetPolicy? DeviceBudget {get;}
    public int Width { get; }
    public int Height { get; }
    public ReadOnlyCollection<UiImageQuad> Quads { get; }
    /// <summary>Painter's order across compatible display lists, for example world sprites followed by HUD.</summary>
    public static UiLayer Compose(params UiLayer[] layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        if (layers.Length == 0 || layers.Any(l=>l is null)) throw new RenderContractException("UI_LAYER_EXTENT");
        int width=layers[0].Width,height=layers[0].Height;
        if (layers.Any(l=>l.Width!=width||l.Height!=height)) throw new RenderContractException("UI_LAYER_EXTENT");
        var policy=layers[0].DeviceBudget;if(layers.Any(l=>l.DeviceBudget!=policy))throw new RenderContractException("UI_LAYER_BUDGET_MISMATCH");
        if (policy is null) UiCanvas.ValidateCapacityCore(layers.Sum(l=>(long)l.Quads.Count), layers.SelectMany(l=>l.Quads).Select(q=>q.Texture.ContentSha256).Distinct(StringComparer.Ordinal).Count(), "composed UI layers");
        policy?.ValidateInput(checked(layers.Sum(l=>(long)l.Quads.Count)*192+layers.SelectMany(l=>l.Quads).DistinctBy(q=>q.Texture.ContentSha256).Sum(q=>(long)q.Texture.LogicalBytes)));
        return new(width,height,layers.SelectMany(l=>l.Quads).ToArray(),policy);
    }
}

/// <summary>Generic text/image/panel drawing in one virtual pixel canvas. Texture assets are immutable and shared across snapshots.</summary>
public sealed class UiCanvas
{
    public const int MaximumQuads = 512;
    public const int MaximumTextures = 32;
    private static readonly Texture2DAsset white = new(1, 1, [255, 255, 255, 255], TextureColorSpace.Data);
    private readonly List<UiImageQuad> quads = [];
    private readonly HashSet<string> textures = new(StringComparer.Ordinal);
    private readonly RenderBudgetPolicy? deviceBudget;
    private long textureBytes;
    public int Count => quads.Count;
    /// <summary>Remaining fixed quad capacity, or null when an explicit device budget is used.</summary>
    public int? RemainingQuadCapacity => deviceBudget is null ? MaximumQuads - quads.Count : null;
    /// <summary>Remaining fixed distinct-texture capacity, or null when an explicit device budget is used.</summary>
    public int? RemainingTextureCapacity => deviceBudget is null ? MaximumTextures - textures.Count : null;
    /// <summary>Validate candidate counts against the fixed canvas limits before constructing a canvas.</summary>
    public static void ValidateCapacity(int quadCount, int textureCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(quadCount);
        ArgumentOutOfRangeException.ThrowIfNegative(textureCount);
        ValidateCapacityCore(quadCount, textureCount);
    }
    internal static void ValidateCapacityCore(long quadCount, long textureCount, string source = "UI canvas", string? imageSha256 = null)
    {
        const string remedy = "Pass the renderer's RenderBudgetPolicy to new UiCanvas(width, height, policy) to replace the fixed 512/32 limits with budget validation; reuse identical text textures instead of recreating them. " + RenderBudgetPipelineDiagnostics.SkeletonDeclaration;
        if (quadCount <= MaximumQuads && textureCount <= MaximumTextures) return;
        string element = imageSha256 is null ? source : $"{source} (image SHA-256={imageSha256})";
        if (quadCount > MaximumQuads)
            throw new RenderContractException("UI_CANVAS_CAPACITY", $"quads={quadCount} maximum={MaximumQuads}; {element}. Remove a quad. {remedy}");
        throw new RenderContractException("UI_CANVAS_CAPACITY", $"textures={textureCount} maximum={MaximumTextures}; {element}. {remedy}");
    }
    public int Width { get; }
    public int Height { get; }
    public UiCanvas(int width, int height)
        :this(width,height,null){}
    public UiCanvas(int width,int height,RenderBudgetPolicy? deviceBudget)
    {
        if (width is < 1 or > 32768 || height is < 1 or > 32768) throw new RenderContractException("UI_CANVAS_EXTENT");
        Width = width; Height = height;this.deviceBudget=deviceBudget;
    }
    public UiCanvas AddPanel(UiBounds bounds, Vector4 colorLinear, UiBounds? clip = null) => AddImage(white, bounds, colorLinear, clip: clip);
    public UiCanvas AddImage(Texture2DAsset texture, UiBounds bounds, Vector4? colorLinear = null, Vector4? uv = null, UiBounds? clip = null)
    {
        ArgumentNullException.ThrowIfNull(texture); bounds.Validate();
        Vector4 color = colorLinear ?? Vector4.One, coordinates = uv ?? new Vector4(0, 0, 1, 1);
        if (!RenderMath.Finite(color) || color.X is < 0 or > 1 || color.Y is < 0 or > 1 || color.Z is < 0 or > 1 || color.W is < 0 or > 1
            || !RenderMath.Finite(coordinates) || coordinates.X is < 0 or > 1 || coordinates.Y is < 0 or > 1 || coordinates.Z is < 0 or > 1 || coordinates.W is < 0 or > 1
            || coordinates.Z <= coordinates.X || coordinates.W <= coordinates.Y || texture.MipCount != 1)
            throw new RenderContractException("UI_IMAGE");
        var area = new UiBounds(0, 0, Width, Height);
        if (clip is { } requested) { requested.Validate(); area = Intersect(area, requested); }
        var visible = Intersect(area, bounds);
        if (visible.Width <= 0 || visible.Height <= 0 || color.W == 0) return this;
        if (deviceBudget is null) ValidateCapacityCore((long)quads.Count + 1, textures.Count + (textures.Contains(texture.ContentSha256) ? 0 : 1), "UiCanvas.AddImage", texture.ContentSha256);
        Charge(texture);
        float u0 = coordinates.X + (coordinates.Z - coordinates.X) * ((visible.X - bounds.X) / bounds.Width);
        float v0 = coordinates.Y + (coordinates.W - coordinates.Y) * ((visible.Y - bounds.Y) / bounds.Height);
        float u1 = coordinates.X + (coordinates.Z - coordinates.X) * ((visible.X + visible.Width - bounds.X) / bounds.Width);
        float v1 = coordinates.Y + (coordinates.W - coordinates.Y) * ((visible.Y + visible.Height - bounds.Y) / bounds.Height);
        quads.Add(new(texture, visible, new(u0, v0, u1, v1), color)); textures.Add(texture.ContentSha256); return this;
    }
    public UiLayer Build() => new(Width, Height, quads.ToArray(),deviceBudget);
    /// <summary>Unclipped convex geometry; the GPU clips to the viewport. UV endpoints may be reversed for Flip or equal for a one-texel region.</summary>
    public UiCanvas AddImageQuad(Texture2DAsset texture, UiQuadCorners corners, Vector4? colorLinear = null, Vector4? uv = null)
    {
        ArgumentNullException.ThrowIfNull(texture); var bounds=corners.Validate();
        Vector4 color=colorLinear??Vector4.One, coordinates=uv??new Vector4(0,0,1,1);
        if (!RenderMath.Finite(color) || color.X is <0 or >1 || color.Y is <0 or >1 || color.Z is <0 or >1 || color.W is <0 or >1
            || !RenderMath.Finite(coordinates) || coordinates.X is <0 or >1 || coordinates.Y is <0 or >1 || coordinates.Z is <0 or >1 || coordinates.W is <0 or >1 || texture.MipCount!=1)
            throw new RenderContractException("UI_IMAGE");
        if (bounds.X+bounds.Width<=0 || bounds.Y+bounds.Height<=0 || bounds.X>=Width || bounds.Y>=Height || color.W==0) return this;
        if (deviceBudget is null) ValidateCapacityCore((long)quads.Count + 1, textures.Count + (textures.Contains(texture.ContentSha256) ? 0 : 1), "UiCanvas.AddImageQuad", texture.ContentSha256);
        Charge(texture);
        quads.Add(new(texture,bounds,coordinates,color){Corners=corners}); textures.Add(texture.ContentSha256); return this;
    }
    private static UiBounds Intersect(UiBounds a, UiBounds b)
    {
        float x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y);
        return new(x, y, Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - x), Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - y));
    }
    private void Charge(Texture2DAsset texture)
    {
        if(deviceBudget is null&&(texture.Width>1024||texture.Height>1024))throw new RenderContractException("TEXTURE_SHAPE");
        long next=checked(textureBytes+(textures.Contains(texture.ContentSha256)?0:texture.LogicalBytes));
        deviceBudget?.ValidateInput(checked(next+((long)quads.Count+1)*192));textureBytes=next;
    }
}
