using System.Globalization;
using System.Numerics;

namespace Engine.Rendering;

/// <summary>Text of an HTML page: the size of one line in device pixels, and its white texture (drawn with a colour).
/// Text uses the engine's UI font, or with a font number the page's own fonts; other CSS font families are not read.</summary>
public interface IHtmlTextRasterizer
{
    /// <summary>Transparent pixels around the text on each side of the cooked texture.</summary>
    int Padding { get; }
    (double Width, double Height) Measure(string text, double pixels, int weight);
    Texture2DAsset Cook(string text, double pixels, int weight);
    /// <summary>With <paramref name="spacing"/> pixels more after each character (CSS letter-spacing).</summary>
    Texture2DAsset Cook(string text, double pixels, int weight, double spacing) => Cook(text, pixels, weight);
    /// <summary>The same in the page's own fonts (font: the number of their list, 0 for the engine's UI font).</summary>
    (double Width, double Height) Measure(string text, double pixels, int weight, int font) => Measure(text, pixels, weight);
    Texture2DAsset Cook(string text, double pixels, int weight, double spacing, int font) => Cook(text, pixels, weight, spacing);
    int PaddingOf(int font, double pixels) => Padding;
}

public enum HtmlDrawKind { Fill, Ring, Edges, Gradient, Text, Shadow, TextShadow, Image, Pattern, RoundEdges, Group, Backdrop }

/// <summary>One item of an HTML display list. Lengths are CSS pixels, colours are sRGB 0-255 with alpha 0-1.</summary>
public sealed record HtmlDrawItem(HtmlDrawKind Kind, double X, double Y, double Width, double Height)
{
    public double Radius { get; init; }
    /// <summary>RoundEdges and Shadow: the radii of corners that differ, across and down of each from the top left (instead of Radius).</summary>
    public double[] Radii { get; init; } = [];
    /// <summary>Group: what is drawn into its picture, in the pixels of the page; then the effects one after the other: 0 and a colour matrix (3 x 3, what is added,
    /// what alpha is multiplied by), 1 and a blur (deviation across and down), 2 and a shadow (moved across and down, deviations, colour); then the masks, the first on top.</summary>
    public IReadOnlyList<HtmlDrawItem> Items { get; init; } = [];
    public double[][] Effects { get; init; } = [];
    /// <summary>Backdrop: a box in which what is under it is drawn blurred (Blur: the deviation) and with the first of Effects, a colour matrix as above.</summary>
    public HtmlMask[] Masks { get; init; } = [];
    /// <summary>Ring: one border width. Edges: top, right, bottom, left.</summary>
    public double[] Borders { get; init; } = [];
    /// <summary>One colour, or for Edges top, right, bottom, left.</summary>
    public double[][] Colors { get; init; } = [];
    public bool Horizontal { get; init; }
    /// <summary>Gradient stops: position 0-1, red, green, blue, alpha.</summary>
    public double[][] Stops { get; init; } = [];
    public string Text { get; init; } = "";
    public double FontSize { get; init; }
    public int FontWeight { get; init; } = 400;
    /// <summary>Text: more room after each character.</summary>
    public double LetterSpacing { get; init; }
    /// <summary>Text: the list of the page's own fonts, 0 for the engine's UI font.</summary>
    public int Font { get; init; }
    /// <summary>Pattern: an image (or, with Stops, a gradient) again and again inside the box: x and y of the first tile from the box,
    /// its width and height, and the steps to the next (0: only one).</summary>
    public double[] Tile { get; init; } = [];
    /// <summary>Pattern with Stops that do not run along the box: 0 (a line), a, b, c, d: the place in the gradient is (x - a) * c + (y - b) * d;
    /// 1 (an ellipse), centre, radii; 2 (around a point), centre, first turn, 0. Then 1 when the stops repeat. In CSS pixels of the tile.</summary>
    public double[] Shape { get; init; } = [];
    /// <summary>Shadow: how far it is moved from the box, its CSS blur (twice the standard deviation) and growth.</summary>
    public double OffsetX { get; init; }
    public double OffsetY { get; init; }
    public double Blur { get; init; }
    public double Spread { get; init; }
    /// <summary>Shadow: inside the box (which is then the padding box) instead of around it.</summary>
    public bool Inset { get; init; }
    /// <summary>Image: the number given to <see cref="HtmlUiPainter.SetImage"/>, and the part of it (x, y, width, height in its pixels).</summary>
    public int Image { get; init; }
    public double[] Source { get; init; } = [];
    public double Opacity { get; init; } = 1;
    /// <summary>x, y, width, height, then for each box with round corners around it x, y, width, height and the radii across and down;
    /// null when nothing clips the item.</summary>
    public double[]? Clip { get; init; }
    /// <summary>A CSS transform of the item and its Clip: the matrix a, b, c, d, e, f, then the scale at which the item's text and
    /// corners are made. Null when there is none.</summary>
    public double[]? Transform { get; init; }
    /// <summary>With Transform: clips outside it, each x, y, width, height, the matrix of its own space, and round boxes as in Clip.</summary>
    public double[][] OuterClips { get; init; } = [];
}

/// <summary>Draws an HTML display list as one engine UI layer: rectangles, rounded corners, linear gradients, text, shadows and images.
/// The js-three backend and Engine.Three share it. Textures are kept while a layer uses them.</summary>
public sealed partial class HtmlUiPainter(IHtmlTextRasterizer text)
{
    private readonly Dictionary<string, (Texture2DAsset Texture, long Used)> textures = new(StringComparer.Ordinal);
    private long frame;
    private bool quadLimitNoted;
    public Action<string> Note { get; init; } = _ => { };

    /// <summary>The layer for one display list (null when it draws nothing).</summary>
    public UiLayer? Build(IReadOnlyList<HtmlDrawItem> items, int width, int height, double scale)
    {
        frame++; int quads = 0;
        var output = new UiCanvas(width, height) { Browser = true }; Paint(items, output, scale, ref quads);
        // Textures no layer used for 120 builds are dropped (the renderer frees its copies when a frame stops using them); a pattern, a corner or a
        // group, which can be as large as the page and new in each frame while it moves, after 2.
        foreach (var key in textures.Where(p => frame - p.Value.Used > (p.Key[0] is 'p' or 'k' or 'G' ? 2 : 120)).Select(p => p.Key).ToList()) textures.Remove(key);
        if (pictures.Count > 0) foreach (var key in pictures.Where(p => frame - p.Value.Used > 2).Select(p => p.Key).ToList()) pictures.Remove(key);
        return quads == 0 ? null : output.Build();
    }

    private void Paint(IReadOnlyList<HtmlDrawItem> items, UiCanvas output, double scale, ref int counted)
    {
        int quads = 0, width = output.Width, height = output.Height; var flat = new Sink(output, Room) { Cached = Cached };
        bool Room(int n)
        {
            if (quads + n <= UiCanvas.MaximumQuads) { quads += n; return true; }
            if (!quadLimitNoted) { quadLimitNoted = true; Note($"the page's visible HTML needs more than {UiCanvas.MaximumQuads} engine UI quads; the rest is not drawn"); }
            return false;
        }
        double page = scale;
        float S(double v) => (float)(v * scale);
        foreach (var e in items.SelectMany(i => Fitting(i, page)))
        {
            var canvas = flat; scale = page;
            if (e.Transform is { } m)
            {
                if (Math.Abs(m[0] * m[3] - m[1] * m[2]) < 1e-7) continue; // seen from its side
                double made = m[6];
                // A long text at a large scale: made smaller, so that its texture stays within the limit.
                if (e.Kind is HtmlDrawKind.Text or HtmlDrawKind.TextShadow) made = Math.Min(made, (MaximumSide - 24 - 6 * e.Blur * page) / ((Math.Max(e.Width, e.Height) + (e.Font != 0 ? e.FontSize : 0)) * page));
                if (made <= 0) continue;
                scale = page * made; canvas = new Sink(output, Room, m, e.OuterClips, scale, page) { Cached = Cached };
            }
            var r = new UiBounds(S(e.X), S(e.Y), S(e.Width), S(e.Height));
            var clip = Clip(e.Clip, scale); canvas.Round(e.Clip, scale);
            float radius = S(e.Radius);
            switch (e.Kind)
            {
                case HtmlDrawKind.Backdrop when Behind(e, r, scale, page, width, height) is { } behind:
                {
                    var solid = new Vector4(1, 1, 1, (float)Math.Clamp(e.Opacity, 0, 1)); if (solid.W <= 0) break;
                    output.Backdrop = behind;
                    try { if (canvas.Tilted) Soft(canvas, r, radius, 0, solid, clip, Room); else if (radius < .75f) { if (Room(1)) canvas.AddPanel(r, solid, clip); } else Rounded(canvas, r, radius, 0, solid, clip, Room); }
                    finally { output.Backdrop = null; }
                    break;
                }
                case HtmlDrawKind.Fill:
                {
                    var color = Color(e.Colors[0]);
                    if (color.W <= 0 || r.Width <= 0 || r.Height <= 0) break;
                    if (canvas.Tilted) { Soft(canvas, r, radius, 0, color, clip, Room); break; }
                    if (radius < 0.75f) { if (Room(1)) canvas.AddPanel(r, color, clip); break; }
                    Rounded(canvas, r, radius, 0, color, clip, Room);
                    break;
                }
                case HtmlDrawKind.Ring:
                {
                    var color = Color(e.Colors[0]);
                    float bw = S(e.Borders[0]);
                    if (color.W <= 0 || bw <= 0 || r.Width <= 0 || r.Height <= 0) break;
                    if (canvas.Tilted) { Soft(canvas, r, radius, bw, color, clip, Room); break; }
                    if (radius < 0.75f) { Edges(canvas, r, [bw, bw, bw, bw], [color, color, color, color], clip, Room); break; }
                    Rounded(canvas, r, radius, bw, color, clip, Room);
                    break;
                }
                case HtmlDrawKind.Edges:
                    Edges(canvas, r, [.. e.Borders.Select(S)], [.. e.Colors.Select(Color)], clip, Room);
                    break;
                case HtmlDrawKind.Gradient:
                    if (r.Width <= 0 || r.Height <= 0) break;
                    if (canvas.Tilted || radius >= 0.75f) { Soft(canvas, r, radius, 0, Vector4.One, clip, Room, e); break; }
                    if (!Room(1)) break;
                    canvas.AddImage(Gradient(e.Horizontal, e.Stops), r, Vector4.One, null, clip);
                    break;
                case HtmlDrawKind.RoundEdges: RoundEdges(canvas, e, r, scale, clip, Room); break;
                case HtmlDrawKind.Group: Group(canvas, e, width, height, scale, Room); break;
                case HtmlDrawKind.Shadow: Shadow(canvas, e, r, scale, clip, Room); break;
                case HtmlDrawKind.TextShadow: TextShadow(canvas, e, r, scale, clip, Room); break;
                case HtmlDrawKind.Image: Image(canvas, e, r, scale, clip, Room); break;
                case HtmlDrawKind.Pattern: Pattern(canvas, e, r, scale, clip, Room); break;
                case HtmlDrawKind.Text:
                {
                    var color = Color(e.Colors[0]);
                    if (color.W <= 0 || string.IsNullOrWhiteSpace(e.Text) || !Room(1)) break;
                    double px = e.FontSize * scale;
                    int light = Lightness(e.Colors[0]);
                    var tex = Cached($"t{light}|{e.FontWeight}|{px.ToString("R", CultureInfo.InvariantCulture)}{Spacing(e, scale)}|{e.Text}", () => Weighed(text.Cook(e.Text, px, e.FontWeight, e.LetterSpacing * scale, e.Font), light));
                    int around = text.PaddingOf(e.Font, px);
                    canvas.AddImage(tex, new((float)Math.Round(r.X) - around, (float)Math.Round(r.Y) - around, tex.Width, tex.Height), color, null, clip);
                    break;
                }
            }
        }
        counted = quads;
    }

    // The area of a backdrop: the box, or what a turned one reaches, in the page. null: it is outside.
    private static UiBackdrop? Behind(HtmlDrawItem e, UiBounds r, double scale, double page, int width, int height)
    {
        float x0 = r.X, y0 = r.Y, x1 = r.X + r.Width, y1 = r.Y + r.Height;
        if (e.Transform is { } m)
        {
            var to = new Matrix3x2((float)m[0], (float)m[1], (float)m[2], (float)m[3], (float)(m[4] * page), (float)(m[5] * page)); float k = (float)(page / scale);
            Vector2[] c = [.. ((Vector2[])[new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)]).Select(p => Vector2.Transform(p * k, to))];
            (x0, y0, x1, y1) = (c.Min(p => p.X), c.Min(p => p.Y), c.Max(p => p.X), c.Max(p => p.Y));
        }
        x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(width, x1); y1 = Math.Min(height, y1); if (!(x1 - x0 >= .5f && y1 - y0 >= .5f)) return null;
        var f = e.Effects.Length > 0 ? e.Effects[0] : [0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 1]; Vector4 Row(int k) => new((float)f[k], (float)f[k + 1], (float)f[k + 2], (float)f[10]);
        return new(new(x0, y0, x1 - x0, y1 - y0), Math.Max(0, e.Blur) * scale, Row(1), Row(4), Row(7));
    }

    // Chrome (Skia) draws the edges of light text stronger and those of dark text a little weaker, by the lightness of its colour in 8 steps:
    // as if it were blended in linear light over its opposite, with more contrast for dark text. Gamma and contrast fit Chrome on Windows.
    private static int Lightness(double[] c) => (int)Math.Clamp(.2126 * c[0] + .7152 * c[1] + .0722 * c[2] + .5, 0, 255) >> 5;
    private static readonly byte[]?[] Weights = new byte[8][];
    private static Texture2DAsset Weighed(Texture2DAsset glyphs, int light)
    {
        var table = Weights[light];
        if (table is null)
        {
            const double gamma = 2.2; double text = light / 7.0, under = 1 - text, a = Math.Pow(text, gamma), b = Math.Pow(under, gamma); table = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                double x = i / 255.0; x += (1 - x) * x * b;
                table[i] = (byte)Math.Clamp(255 * (Math.Pow(a * x + b * (1 - x), 1 / gamma) - under) / (text - under) + .5, 0, 255);
            }
            Weights[light] = table;
        }
        var px = glyphs.Rgba; for (int i = 3; i < px.Length; i += 4) px[i] = table[px[i]];
        return new Texture2DAsset(glyphs.Width, glyphs.Height, px, glyphs.ColorSpace, glyphs.Sampler);
    }

    private static string Spacing(HtmlDrawItem e, double scale) => (e.LetterSpacing == 0 ? "" : "+" + (e.LetterSpacing * scale).ToString("R", CultureInfo.InvariantCulture)) + (e.Font == 0 ? "" : "#" + e.Font.ToString(CultureInfo.InvariantCulture));

    // A line of text longer than one texture, in parts that fit: cut at a space where there is one. (A transformed one is made smaller.)
    private IEnumerable<HtmlDrawItem> Fitting(HtmlDrawItem e, double scale)
    {
        double room = MaximumSide - 2 * text.PaddingOf(e.Font, e.FontSize * scale) - 8 - 6 * e.Blur * scale;
        if (e.Kind is not (HtmlDrawKind.Text or HtmlDrawKind.TextShadow) || e.Transform is not null || e.Width * scale <= room || room < 64) { yield return e; yield break; }
        var ends = StringInfo.ParseCombiningCharacters(e.Text).Skip(1).Append(e.Text.Length).ToArray(); double spacing = e.LetterSpacing * scale, px = e.FontSize * scale;
        double Width(int from, int to) => text.Measure(e.Text[from..to], px, e.FontWeight, e.Font).Width + spacing * ends.Count(k => k > from && k <= to);
        for (int start = 0, first = 0; start < e.Text.Length;)
        {
            int low = first, high = ends.Length - 1; // the last end that fits
            while (low < high) { int middle = (low + high + 1) / 2; if (Width(start, ends[middle]) <= room) low = middle; else high = middle - 1; }
            int cut = low; if (cut < ends.Length - 1) for (int k = low; k > first; k--) if (e.Text[ends[k] - 1] == ' ') { cut = k; break; }
            yield return e with { X = e.X + (Width(0, start) / scale), Width = Width(start, ends[cut]) / scale, Text = e.Text[start..ends[cut]] };
            start = ends[cut]; first = cut + 1;
        }
    }

    private Texture2DAsset Cached(string key, Func<Texture2DAsset> make)
    {
        var tex = textures.TryGetValue(key, out var t) ? t.Texture : make();
        textures[key] = (tex, frame);
        return tex;
    }

    // A white disc (or ring of width bw) of radius r pixels, antialiased: the four quarters are the corners of a box.
    private Texture2DAsset Corner(int r, int bw) => Cached($"c|{r}|{bw}", () =>
    {
        int n = 2 * r; var px = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                double d = Math.Sqrt((x + 0.5 - r) * (x + 0.5 - r) + (y + 0.5 - r) * (y + 0.5 - r));
                double outer = Math.Clamp(r - d + 0.5, 0, 1), inner = bw > 0 ? Math.Clamp(r - bw - d + 0.5, 0, 1) : 0;
                int i = (y * n + x) * 4; px[i] = px[i + 1] = px[i + 2] = 255; px[i + 3] = (byte)Math.Round(255 * (outer - inner));
            }
        return new Texture2DAsset(n, n, px, TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
    });

    private void Rounded(Sink canvas, UiBounds r, float radius, float bw, Vector4 color, UiBounds? clip, Func<int, bool> room)
    {
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        // Never more than half the box: the corners would overlap, a darker line in a translucent colour (55 px high, radius 27.5).
        int R = Math.Max(1, Math.Min((int)Math.Round(radius), (int)(Math.Min(r.Width, r.Height) / 2))), B = (int)Math.Round(bw);
        if (B >= R) { if (bw > 0) Edges(canvas, r, [bw, bw, bw, bw], [color, color, color, color], clip, room); else if (room(1)) canvas.AddPanel(r, color, clip); return; }
        var tex = Corner(R, B);
        float x0 = r.X, y0 = r.Y, x1 = r.X + r.Width, y1 = r.Y + r.Height;
        if (!room(4)) return;
        canvas.AddImage(tex, new(x0, y0, R, R), color, new(0, 0, .5f, .5f), clip);
        canvas.AddImage(tex, new(x1 - R, y0, R, R), color, new(.5f, 0, 1, .5f), clip);
        canvas.AddImage(tex, new(x0, y1 - R, R, R), color, new(0, .5f, .5f, 1), clip);
        canvas.AddImage(tex, new(x1 - R, y1 - R, R, R), color, new(.5f, .5f, 1, 1), clip);
        if (bw <= 0)
        {
            if (!room(3)) return;
            Panel(canvas, x0 + R, y0, x1 - R, y1, color, clip);
            Panel(canvas, x0, y0 + R, x0 + R, y1 - R, color, clip);
            Panel(canvas, x1 - R, y0 + R, x1, y1 - R, color, clip);
        }
        else
        {
            if (!room(4)) return;
            Panel(canvas, x0 + R, y0, x1 - R, y0 + bw, color, clip);
            Panel(canvas, x0 + R, y1 - bw, x1 - R, y1, color, clip);
            Panel(canvas, x0, y0 + R, x0 + bw, y1 - R, color, clip);
            Panel(canvas, x1 - bw, y0 + R, x1, y1 - R, color, clip);
        }
    }

    private void Edges(Sink canvas, UiBounds r, float[] w, Vector4[] c, UiBounds? clip, Func<int, bool> room)
    {
        if (canvas.Tilted)
        {
            if (w.All(v => v == w[0]) && c.All(v => v == c[0])) { if (w[0] > 0 && c[0].W > 0) Soft(canvas, r, 0, w[0], c[0], clip, room); return; }
            if (w[0] > 0 && c[0].W > 0) Soft(canvas, new(r.X, r.Y, r.Width, w[0]), 0, 0, c[0], clip, room);
            if (w[2] > 0 && c[2].W > 0) Soft(canvas, new(r.X, r.Y + r.Height - w[2], r.Width, w[2]), 0, 0, c[2], clip, room);
            float inner = r.Height - w[0] - w[2]; if (inner <= 0) return;
            if (w[3] > 0 && c[3].W > 0) Soft(canvas, new(r.X, r.Y + w[0], w[3], inner), 0, 0, c[3], clip, room);
            if (w[1] > 0 && c[1].W > 0) Soft(canvas, new(r.X + r.Width - w[1], r.Y + w[0], w[1], inner), 0, 0, c[1], clip, room);
            return;
        }
        float x0 = r.X, y0 = r.Y, x1 = r.X + r.Width, y1 = r.Y + r.Height;
        if (w[0] > 0 && c[0].W > 0 && room(1)) Panel(canvas, x0, y0, x1, y0 + w[0], c[0], clip);
        if (w[2] > 0 && c[2].W > 0 && room(1)) Panel(canvas, x0, y1 - w[2], x1, y1, c[2], clip);
        if (w[3] > 0 && c[3].W > 0 && room(1)) Panel(canvas, x0, y0 + w[0], x0 + w[3], y1 - w[2], c[3], clip);
        if (w[1] > 0 && c[1].W > 0 && room(1)) Panel(canvas, x1 - w[1], y0 + w[0], x1, y1 - w[2], c[1], clip);
    }

    private static void Panel(Sink canvas, float x0, float y0, float x1, float y1, Vector4 color, UiBounds? clip)
    {
        if (x1 - x0 <= 0 || y1 - y0 <= 0) return;
        canvas.AddPanel(new(x0, y0, x1 - x0, y1 - y0), color, clip);
    }

    private static string GradientKey(bool horizontal, double[][] stops) => "g|" + (horizontal ? "h" : "v") +
        string.Join('|', stops.Select(s => string.Join(',', s.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))));
    private Texture2DAsset Gradient(bool horizontal, double[][] stops) => Cached(GradientKey(horizontal, stops), () =>
    {
        const int n = 256; var px = new byte[n * 4];
        for (int i = 0; i < n; i++) GradientAt(stops, (i + 0.5) / n, px.AsSpan(i * 4, 4));
        return new Texture2DAsset(horizontal ? n : 1, horizontal ? 1 : n, px, TextureColorSpace.Data,
            TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
    });
    private static void GradientAt(double[][] stops, double t, Span<byte> px)
    {
        int k = 0;
        while (k < stops.Length - 2 && t > stops[k + 1][0]) k++;
        var a = stops[k]; var b = stops[Math.Min(k + 1, stops.Length - 1)];
        double f = b[0] > a[0] ? Math.Clamp((t - a[0]) / (b[0] - a[0]), 0, 1) : t >= b[0] ? 1 : 0;
        // Premultiplied interpolation (CSS), stored straight.
        double alpha = a[4] + (b[4] - a[4]) * f;
        for (int c = 0; c < 3; c++)
            px[c] = (byte)Math.Round(alpha > 0 ? (a[c + 1] * a[4] + (b[c + 1] * b[4] - a[c + 1] * a[4]) * f) / alpha : 0);
        px[3] = (byte)Math.Round(255 * alpha);
    }
    // Where the point (x, y) of a tile is in a gradient with a shape of its own.
    private static double GradientPlace(double[] shape, double[][] stops, double x, double y)
    {
        x -= shape[1]; y -= shape[2];
        double t = shape[0] switch { 0 => x * shape[3] + y * shape[4], 1 => Math.Sqrt(x * x / (shape[3] * shape[3]) + y * y / (shape[4] * shape[4])), _ => Math.Atan2(x, -y) / (2 * Math.PI) - shape[3] };
        if (shape[0] == 2) t -= Math.Floor(t);
        double first = stops[0][0], length = stops[^1][0] - first;
        return shape[5] == 0 ? t : length > 1e-9 ? first + (t - first) - Math.Floor((t - first) / length) * length : stops[^1][0];
    }

    // All colours and textures here are sRGB values and are blended as such, like in a browser (UiImageQuad.Browser).
    private static Vector4 Color(double[] c) => new((float)Math.Clamp(c[0] / 255, 0, 1), (float)Math.Clamp(c[1] / 255, 0, 1), (float)Math.Clamp(c[2] / 255, 0, 1), (float)Math.Clamp(c[3], 0, 1));
    private static UiBounds? Clip(double[]? c, double scale)
    {
        if (c is null) return null;
        float w = (float)(c[2] * scale), h = (float)(c[3] * scale);
        // An empty clip: a one-pixel area outside the layer, so nothing is drawn.
        return w > 0 && h > 0 ? new UiBounds((float)(c[0] * scale), (float)(c[1] * scale), w, h) : new UiBounds(-4, -4, 1, 1);
    }
}
