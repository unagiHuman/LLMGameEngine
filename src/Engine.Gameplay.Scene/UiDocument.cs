using System.Collections.ObjectModel;
using System.Numerics;
using Engine.Rendering;

namespace Engine.Gameplay.Scene;

public readonly record struct UiWidgetHandle(Guid Document, long Generation, string Name);
public enum UiWidgetKind { Panel, Image, Button }

/// <summary>Normalized parent anchors plus pixel offsets to the four edges, with Y increasing downward.</summary>
public readonly record struct UiRectTransform(Vector2 AnchorMin, Vector2 AnchorMax, Vector2 OffsetMin, Vector2 OffsetMax)
{
    public static UiRectTransform Fixed(float x, float y, float width, float height) => new(Vector2.Zero, Vector2.Zero, new(x, y), new(x + width, y + height));
    public static UiRectTransform Stretch(float left = 0, float top = 0, float right = 0, float bottom = 0) => new(Vector2.Zero, Vector2.One, new(left, top), new(-right, -bottom));
    public static UiRectTransform Anchored(Vector2 anchor, Vector2 pivot, Vector2 size, Vector2 offset = default)
    {
        if (!Finite(pivot) || pivot.X is < 0 or > 1 || pivot.Y is < 0 or > 1 || !Finite(size) || size.X <= 0 || size.Y <= 0) throw new GameException("UI_TRANSFORM");
        return new(anchor, anchor, offset - pivot * size, offset + (Vector2.One - pivot) * size);
    }
    internal void Validate()
    {
        if (!Finite(AnchorMin) || !Finite(AnchorMax) || !Finite(OffsetMin) || !Finite(OffsetMax)
            || AnchorMin.X is < 0 or > 1 || AnchorMin.Y is < 0 or > 1 || AnchorMax.X is < 0 or > 1 || AnchorMax.Y is < 0 or > 1
            || AnchorMin.X > AnchorMax.X || AnchorMin.Y > AnchorMax.Y || MathF.Abs(OffsetMin.X) > 32768 || MathF.Abs(OffsetMin.Y) > 32768
            || MathF.Abs(OffsetMax.X) > 32768 || MathF.Abs(OffsetMax.Y) > 32768) throw new GameException("UI_TRANSFORM");
    }
    internal UiBounds Resolve(UiBounds parent)
    {
        var origin = new Vector2(parent.X, parent.Y); var size = new Vector2(parent.Width, parent.Height);
        var a = origin + size * AnchorMin + OffsetMin; var b = origin + size * AnchorMax + OffsetMax;
        return new(a.X, a.Y, Math.Max(0, b.X - a.X), Math.Max(0, b.Y - a.Y));
    }
    private static bool Finite(Vector2 p) => float.IsFinite(p.X) && float.IsFinite(p.Y);
}

public sealed record UiButtonStyle
{
    public Vector4 Normal { get; init; } = new(.035f, .07f, .13f, 1);
    public Vector4 Hover { get; init; } = new(.06f, .15f, .26f, 1);
    public Vector4 Pressed { get; init; } = new(.015f, .035f, .07f, 1);
    public Vector4 Disabled { get; init; } = new(.025f, .025f, .03f, 1);
    public Vector4 Label { get; init; } = Vector4.One;
    public Vector4 Focus { get; init; } = new(.4f, .7f, 1, 1);
    public Vector2 Padding { get; init; } = new(12, 8);
    public float FocusWidth { get; init; } = 2;
    internal void Validate()
    {
        foreach (var color in new[] { Normal, Hover, Pressed, Disabled, Label, Focus }) UiDocument.Color(color);
        if (!float.IsFinite(Padding.X) || !float.IsFinite(Padding.Y) || Padding.X is < 0 or > 128 || Padding.Y is < 0 or > 128
            || !float.IsFinite(FocusWidth) || FocusWidth is < 0 or > 32) throw new GameException("UI_STYLE");
    }
}

public sealed record UiResolvedWidget(UiWidgetHandle Handle, UiWidgetKind Kind, UiBounds Bounds, UiBounds Clip,
    bool Enabled, bool BlocksInput, int TabIndex, Vector4 Color, Texture2DAsset? Image, UiButtonStyle? Style)
{
    public UiBounds VisibleBounds => UiDocument.Intersect(Bounds, Clip);
    public bool Focusable => Kind == UiWidgetKind.Button && Enabled && VisibleBounds.Width > 0 && VisibleBounds.Height > 0;
}

/// <summary>Immutable layout and paint order. Texture assets and immutable styles are shared; node arrays are owned.</summary>
public sealed class UiLayoutFrame
{
    private readonly Dictionary<UiWidgetHandle, UiResolvedWidget> lookup;
    private readonly RenderBudgetPolicy? deviceBudget;
    internal UiLayoutFrame(int width, int height, UiResolvedWidget[] nodes, RenderBudgetPolicy? deviceBudget)
    { Width = width; Height = height; Nodes = Array.AsReadOnly(nodes); lookup = nodes.ToDictionary(n => n.Handle); this.deviceBudget = deviceBudget; }
    public int Width { get; }
    public int Height { get; }
    public ReadOnlyCollection<UiResolvedWidget> Nodes { get; }
    public bool TryGet(UiWidgetHandle handle, out UiResolvedWidget node) => lookup.TryGetValue(handle, out node!);
    public UiResolvedWidget? HitTest(Vector2 pixel)
    {
        if (!float.IsFinite(pixel.X) || !float.IsFinite(pixel.Y)) throw new GameException("UI_PIXEL");
        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            var node = Nodes[i]; var b = node.VisibleBounds;
            if (node.BlocksInput && pixel.X >= b.X && pixel.Y >= b.Y && pixel.X < b.X + b.Width && pixel.Y < b.Y + b.Height) return node;
        }
        return null;
    }
    /// <summary>Draws the same clipped rectangles used for hit testing. Labels retain native pixel size and clip to button padding.</summary>
    public UiLayer Draw(UiInteraction interaction) => Draw(interaction, deviceBudget);
    /// <summary>Draw with the renderer's input budget, overriding the document default for this layer.</summary>
    public UiLayer Draw(UiInteraction interaction, RenderBudgetPolicy? deviceBudget)
    {
        ArgumentNullException.ThrowIfNull(interaction); var canvas = new UiCanvas(Width, Height, deviceBudget);
        foreach (var node in Nodes)
        {
            if (node.VisibleBounds.Width <= 0 || node.VisibleBounds.Height <= 0) continue;
            if (node.Kind != UiWidgetKind.Button)
            {
                if (node.Image is { } image) canvas.AddImage(image, node.Bounds, node.Color, clip: node.Clip);
                else canvas.AddPanel(node.Bounds, node.Color, node.Clip);
                continue;
            }
            var style = node.Style!; var b = node.Bounds;
            Vector4 background = !node.Enabled ? style.Disabled : interaction.IsPressed(node.Handle) ? style.Pressed : interaction.IsHovered(node.Handle) ? style.Hover : style.Normal;
            canvas.AddPanel(b, background * node.Color, node.Clip);
            if (node.Image is { } label)
            {
                var inner = new UiBounds(b.X + style.Padding.X, b.Y + style.Padding.Y, Math.Max(0, b.Width - 2 * style.Padding.X), Math.Max(0, b.Height - 2 * style.Padding.Y));
                var clip = UiDocument.Intersect(node.Clip, inner);
                if (clip.Width > 0 && clip.Height > 0) canvas.AddImage(label, new(b.X + (b.Width - label.Width) / 2, b.Y + (b.Height - label.Height) / 2, label.Width, label.Height),
                    (node.Enabled ? style.Label : style.Label * new Vector4(1, 1, 1, .45f)) * node.Color, clip: clip);
            }
            float t = Math.Min(style.FocusWidth, Math.Min(b.Width, b.Height) / 2);
            if (interaction.Focused == node.Handle && t > 0)
            {
                canvas.AddPanel(new(b.X, b.Y, b.Width, t), style.Focus * node.Color, node.Clip).AddPanel(new(b.X, b.Y + b.Height - t, b.Width, t), style.Focus * node.Color, node.Clip)
                    .AddPanel(new(b.X, b.Y, t, b.Height), style.Focus * node.Color, node.Clip).AddPanel(new(b.X + b.Width - t, b.Y, t, b.Height), style.Focus * node.Color, node.Clip);
            }
        }
        return canvas.Build();
    }
}

/// <summary>Small retained UI tree. Handles include document and lifetime; remove/recreate cannot inherit an old press.</summary>
public sealed class UiDocument
{
    private readonly RenderBudgetPolicy? deviceBudget;
    public UiDocument() : this(null) { }
    /// <summary>Use the same policy as UiCanvas for all layouts drawn from this document.</summary>
    public UiDocument(RenderBudgetPolicy? deviceBudget) => this.deviceBudget = deviceBudget;
    public const int MaximumNodes = 128;
    private sealed class Node
    {
        internal required UiWidgetHandle Handle;
        internal required UiWidgetKind Kind;
        internal required UiRectTransform Transform;
        internal Node? Parent;
        internal List<Node> Children = [];
        internal bool Enabled = true, Visible = true, ClipChildren, BlocksInput;
        internal int TabIndex;
        internal Vector4 Color;
        internal Texture2DAsset? Image;
        internal UiButtonStyle? Style;
    }
    private readonly Guid owner = Guid.NewGuid();
    private long generation;
    private readonly Dictionary<string, Node> nodes = new(StringComparer.Ordinal);
    private readonly List<Node> roots = [];
    public int Count => nodes.Count;
    public UiWidgetHandle AddPanel(string name, UiRectTransform transform, Vector4 color, UiWidgetHandle? parent = null, bool blocksInput = false, bool clipChildren = true)
        => Add(name, UiWidgetKind.Panel, transform, color, null, null, parent, blocksInput, clipChildren, 0);
    public UiWidgetHandle AddImage(string name, UiRectTransform transform, Texture2DAsset image, UiWidgetHandle? parent = null, Vector4? color = null, bool blocksInput = false)
        => Add(name, UiWidgetKind.Image, transform, color ?? Vector4.One, image ?? throw new ArgumentNullException(nameof(image)), null, parent, blocksInput, false, 0);
    public UiWidgetHandle AddButton(string name, UiRectTransform transform, Texture2DAsset? label = null, UiWidgetHandle? parent = null, UiButtonStyle? style = null, int tabIndex = 0)
        => Add(name, UiWidgetKind.Button, transform, Vector4.One, label, style ?? new(), parent, true, true, tabIndex);
    private UiWidgetHandle Add(string name, UiWidgetKind kind, UiRectTransform transform, Vector4 color, Texture2DAsset? image, UiButtonStyle? style,
        UiWidgetHandle? parent, bool blocksInput, bool clipChildren, int tabIndex)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl) || nodes.ContainsKey(name)) throw new GameException("UI_NAME");
        if (nodes.Count >= MaximumNodes) throw new GameException("UI_NODE_CAPACITY");
        transform.Validate(); Color(color); Image(image); style?.Validate(); if (tabIndex is < -1 or > 32767) throw new GameException("UI_TAB_INDEX");
        var parentNode = parent is { } parentHandle ? Require(parentHandle) : null;
        int depth = 0; for (var ancestor = parentNode; ancestor is not null; ancestor = ancestor.Parent) if (++depth >= 32) throw new GameException("UI_DEPTH");
        var handle = new UiWidgetHandle(owner, checked(++generation), name);
        var node = new Node { Handle = handle, Kind = kind, Transform = transform, Parent = parentNode, Color = color, Image = image, Style = style,
            BlocksInput = blocksInput, ClipChildren = clipChildren, TabIndex = tabIndex };
        nodes.Add(name, node); (parentNode?.Children ?? roots).Add(node); return handle;
    }
    public void SetTransform(UiWidgetHandle handle, UiRectTransform transform) { var node = Require(handle); transform.Validate(); node.Transform = transform; }
    public void SetVisible(UiWidgetHandle handle, bool visible) => Require(handle).Visible = visible;
    public void SetEnabled(UiWidgetHandle handle, bool enabled) => Require(handle).Enabled = enabled;
    public void SetImage(UiWidgetHandle handle, Texture2DAsset? image) { var node = Require(handle); Image(image); node.Image = image; }
    public void SetColor(UiWidgetHandle handle, Vector4 color) { var node = Require(handle); Color(color); node.Color = color; }
    public void SetStyle(UiWidgetHandle handle, UiButtonStyle style)
    { var node = Require(handle); ArgumentNullException.ThrowIfNull(style); if (node.Kind != UiWidgetKind.Button) throw new GameException("UI_NOT_BUTTON"); style.Validate(); node.Style = style; }
    public void Remove(UiWidgetHandle handle)
    {
        var node = Require(handle); (node.Parent?.Children ?? roots).Remove(node); RemoveBranch(node);
        void RemoveBranch(Node current) { foreach (var child in current.Children) RemoveBranch(child); nodes.Remove(current.Handle.Name); }
    }
    public UiLayoutFrame Layout(int width, int height)
    {
        if (width is < 1 or > 32768 || height is < 1 or > 32768) throw new GameException("UI_LAYOUT_EXTENT");
        var list = new List<UiResolvedWidget>(); var root = new UiBounds(0, 0, width, height);
        foreach (var node in roots) Visit(node, root, root, true);
        return new(width, height, list.ToArray(), deviceBudget);
        void Visit(Node node, UiBounds parentBounds, UiBounds inheritedClip, bool enabled)
        {
            if (!node.Visible) return;
            var b = node.Transform.Resolve(parentBounds); if (b.Width <= 0 || b.Height <= 0) return;
            bool active = enabled && node.Enabled;
            list.Add(new(node.Handle, node.Kind, b, inheritedClip, active, node.BlocksInput, node.TabIndex, node.Color, node.Image, node.Style));
            var childClip = node.ClipChildren ? Intersect(inheritedClip, b) : inheritedClip;
            foreach (var child in node.Children) Visit(child, b, childClip, active);
        }
    }
    private Node Require(UiWidgetHandle handle) => handle.Document == owner && handle.Name is not null && nodes.TryGetValue(handle.Name, out var node) && node.Handle == handle
        ? node : throw new GameException("UI_STALE_HANDLE");
    internal static UiBounds Intersect(UiBounds a, UiBounds b)
    { float x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y); return new(x, y, Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - x), Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - y)); }
    internal static void Color(Vector4 c)
    { if (!RenderMath.Finite(c) || c.X is < 0 or > 1 || c.Y is < 0 or > 1 || c.Z is < 0 or > 1 || c.W is < 0 or > 1) throw new GameException("UI_COLOR"); }
    private static void Image(Texture2DAsset? image) { if (image is not null && image.MipCount != 1) throw new GameException("UI_IMAGE_MIPS"); }
}
