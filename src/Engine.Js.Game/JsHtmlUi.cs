using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Engine.Assets;
using Engine.Rendering;

namespace Engine.Js.Game;

/// <summary>J9a: draws the page's visible HTML (the display list of js/engine/ui.js, CSS pixels) as an engine UI layer
/// over the WebGL2 output: rectangles, rounded corners, linear gradients and text cooked with the engine's UI font
/// (DirectWrite, <see cref="FontFamily"/>). Textures are kept while a frame uses them.</summary>
internal sealed class JsHtmlUi
{
    /// <summary>Every text of the page is drawn with this font (CSS font-family is not read).</summary>
    public const string FontFamily = "Yu Gothic UI";
    private const int Pad = 2;
    private readonly Dictionary<string, (Texture2DAsset Texture, long Used)> textures = new(StringComparer.Ordinal);
    private long frame;
    private bool quadLimitNoted;
    public Action<string> Note { get; init; } = _ => { };

    /// <summary>Width and height (device pixels) of one line of text at <paramref name="px"/> device pixels.</summary>
    public static string Measure(string text, double px, int weight)
    {
        text = Clean(text);
        if (text.Length == 0) return "0,0";
        var m = WindowsTextRasterizer.Measure(text, Options(text, px, weight, 1024, 1024));
        return (m.RequiredWidth - 2 * Pad).ToString(CultureInfo.InvariantCulture) + "," + (m.RequiredHeight - 2 * Pad).ToString(CultureInfo.InvariantCulture);
    }

    private static TextCookOptions Options(string text, double px, int weight, int w, int h)
        => new(FontFamily, (float)Math.Clamp(px, 1, 256), w, h, Pad, Wrap: false, Weight: Math.Clamp(weight / 100 * 100, 100, 900), AllowClipping: true);

    private static string Clean(string s)
    {
        if (s.Length > 4000) s = s[..4000];
        var b = new System.Text.StringBuilder(s.Length);
        foreach (char c in s) b.Append(char.IsControl(c) ? ' ' : c);
        return b.ToString();
    }

    /// <summary>The layer for one display list (null when it draws nothing).</summary>
    public UiLayer Build(string json, int width, int height, double dpr)
    {
        frame++;
        var canvas = new UiCanvas(width, height);
        using var doc = JsonDocument.Parse(json);
        int quads = 0;
        bool Room(int n)
        {
            if (quads + n <= UiCanvas.MaximumQuads) { quads += n; return true; }
            if (!quadLimitNoted) { quadLimitNoted = true; Note($"JS_UI_QUAD_LIMIT: the page's visible HTML needs more than {UiCanvas.MaximumQuads} engine UI quads; the rest is not drawn"); }
            return false;
        }
        float S(JsonElement e, int i) => (float)(e[i].GetDouble() * dpr);
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            string kind = e[0].GetString();
            switch (kind)
            {
                case "f":
                {
                    var r = new UiBounds(S(e, 1), S(e, 2), S(e, 3), S(e, 4));
                    float radius = S(e, 5); var color = Color(e[6]); var clip = Clip(e[7], dpr);
                    if (color.W <= 0 || r.Width <= 0 || r.Height <= 0) break;
                    if (radius < 0.75f) { if (Room(1)) canvas.AddPanel(r, color, clip); break; }
                    Rounded(canvas, r, radius, 0, color, clip, Room);
                    break;
                }
                case "F":
                {
                    var r = new UiBounds(S(e, 1), S(e, 2), S(e, 3), S(e, 4));
                    float radius = S(e, 5), bw = S(e, 6); var color = Color(e[7]); var clip = Clip(e[8], dpr);
                    if (color.W <= 0 || bw <= 0 || r.Width <= 0 || r.Height <= 0) break;
                    if (radius < 0.75f) { Edges(canvas, r, [bw, bw, bw, bw], [color, color, color, color], clip, Room); break; }
                    Rounded(canvas, r, radius, bw, color, clip, Room);
                    break;
                }
                case "b":
                {
                    var r = new UiBounds(S(e, 1), S(e, 2), S(e, 3), S(e, 4));
                    var w = e[5].EnumerateArray().Select(v => (float)(v.GetDouble() * dpr)).ToArray();
                    var c = e[6].EnumerateArray().Select(Color).ToArray();
                    Edges(canvas, r, w, c, Clip(e[7], dpr), Room);
                    break;
                }
                case "g":
                {
                    var r = new UiBounds(S(e, 1), S(e, 2), S(e, 3), S(e, 4));
                    if (r.Width <= 0 || r.Height <= 0 || !Room(1)) break;
                    canvas.AddImage(Gradient(e[5].GetString() == "h", e[6]), r, Vector4.One, null, Clip(e[7], dpr));
                    break;
                }
                case "t":
                {
                    var color = Color(e[8]);
                    string text = Clean(e[5].GetString());
                    if (color.W <= 0 || string.IsNullOrWhiteSpace(text) || !Room(1)) break;
                    var tex = Text(text, e[6].GetDouble() * dpr, e[7].GetInt32());
                    var r = new UiBounds((float)Math.Round(S(e, 1)) - Pad, (float)Math.Round(S(e, 2)) - Pad, tex.Width, tex.Height);
                    canvas.AddImage(tex, r, color, null, Clip(e[9], dpr));
                    break;
                }
            }
        }
        // Textures no frame used for 2 seconds are dropped (the renderer frees its copies when a frame stops using them).
        foreach (var key in textures.Where(p => frame - p.Value.Used > 120).Select(p => p.Key).ToList()) textures.Remove(key);
        return quads == 0 ? null : canvas.Build();
    }

    private Texture2DAsset Cached(string key, Func<Texture2DAsset> make)
    {
        if (textures.TryGetValue(key, out var t)) { textures[key] = (t.Texture, frame); return t.Texture; }
        var tex = make();
        textures[key] = (tex, frame);
        return tex;
    }

    private Texture2DAsset Text(string text, double px, int weight) => Cached($"t|{weight}|{px.ToString("R", CultureInfo.InvariantCulture)}|{text}", () =>
    {
        var m = WindowsTextRasterizer.Measure(text, Options(text, px, weight, 1024, 1024));
        return WindowsTextRasterizer.Cook(text, Options(text, px, weight, Math.Clamp(m.RequiredWidth, 2 * Pad + 1, 1024), Math.Clamp(m.RequiredHeight, 2 * Pad + 1, 1024))).Texture;
    });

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

    private void Rounded(UiCanvas canvas, UiBounds r, float radius, float bw, Vector4 color, UiBounds? clip, Func<int, bool> room)
    {
        radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2);
        int R = Math.Max(1, (int)Math.Round(radius)), B = (int)Math.Round(bw);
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

    private static void Edges(UiCanvas canvas, UiBounds r, float[] w, Vector4[] c, UiBounds? clip, Func<int, bool> room)
    {
        float x0 = r.X, y0 = r.Y, x1 = r.X + r.Width, y1 = r.Y + r.Height;
        if (w[0] > 0 && c[0].W > 0 && room(1)) Panel(canvas, x0, y0, x1, y0 + w[0], c[0], clip);
        if (w[2] > 0 && c[2].W > 0 && room(1)) Panel(canvas, x0, y1 - w[2], x1, y1, c[2], clip);
        if (w[3] > 0 && c[3].W > 0 && room(1)) Panel(canvas, x0, y0 + w[0], x0 + w[3], y1 - w[2], c[3], clip);
        if (w[1] > 0 && c[1].W > 0 && room(1)) Panel(canvas, x1 - w[1], y0 + w[0], x1, y1 - w[2], c[1], clip);
    }

    private static void Panel(UiCanvas canvas, float x0, float y0, float x1, float y1, Vector4 color, UiBounds? clip)
    {
        if (x1 - x0 <= 0 || y1 - y0 <= 0) return;
        canvas.AddPanel(new(x0, y0, x1 - x0, y1 - y0), color, clip);
    }

    // sRGB stops in an sRGB texture (the GPU decodes to linear as it samples).
    private Texture2DAsset Gradient(bool horizontal, JsonElement stops) => Cached("g|" + (horizontal ? "h" : "v") + stops.GetRawText(), () =>
    {
        var s = stops.EnumerateArray().Select(v => (T: v[0].GetDouble(), R: v[1].GetDouble(), G: v[2].GetDouble(), B: v[3].GetDouble(), A: v[4].GetDouble())).ToArray();
        const int n = 256; var px = new byte[n * 4];
        for (int i = 0; i < n; i++)
        {
            double t = (i + 0.5) / n; int k = 0;
            while (k < s.Length - 2 && t > s[k + 1].T) k++;
            var a = s[k]; var b = s[Math.Min(k + 1, s.Length - 1)];
            double f = b.T > a.T ? Math.Clamp((t - a.T) / (b.T - a.T), 0, 1) : t >= b.T ? 1 : 0;
            // Premultiplied interpolation (CSS), stored straight.
            double A = a.A + (b.A - a.A) * f, R = (a.R * a.A + (b.R * b.A - a.R * a.A) * f), G = (a.G * a.A + (b.G * b.A - a.G * a.A) * f), B = (a.B * a.A + (b.B * b.A - a.B * a.A) * f);
            px[i * 4] = (byte)Math.Round(A > 0 ? R / A : 0); px[i * 4 + 1] = (byte)Math.Round(A > 0 ? G / A : 0); px[i * 4 + 2] = (byte)Math.Round(A > 0 ? B / A : 0); px[i * 4 + 3] = (byte)Math.Round(A * 255);
        }
        return horizontal ? new Texture2DAsset(n, 1, px, TextureColorSpace.Srgb, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false))
            : new Texture2DAsset(1, n, px, TextureColorSpace.Srgb, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
    });

    private static float Lin(double c) { c /= 255; return (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)); }
    private static Vector4 Color(JsonElement c) => new(Lin(c[0].GetDouble()), Lin(c[1].GetDouble()), Lin(c[2].GetDouble()), (float)Math.Clamp(c[3].GetDouble(), 0, 1));
    private static UiBounds? Clip(JsonElement c, double dpr)
    {
        if (c.ValueKind != JsonValueKind.Array) return null;
        float w = (float)(c[2].GetDouble() * dpr), h = (float)(c[3].GetDouble() * dpr);
        // An empty clip: a one-pixel area outside the layer, so nothing is drawn.
        return w > 0 && h > 0 ? new UiBounds((float)(c[0].GetDouble() * dpr), (float)(c[1].GetDouble() * dpr), w, h) : new UiBounds(-4, -4, 1, 1);
    }
}

/// <summary>RGBA8 (top row first) as a PNG file (zlib, no filter).</summary>
internal static class Png
{
    private static readonly uint[] Crc = Enumerable.Range(0, 256).Select(n => { uint c = (uint)n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; return c; }).ToArray();
    public static byte[] Encode(byte[] rgba, int width, int height)
    {
        if (rgba.Length < width * height * 4) throw new ArgumentException("PNG: " + rgba.Length + " bytes for " + width + "x" + height);
        using var raw = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(raw, System.IO.Compression.CompressionLevel.Fastest, true))
            for (int y = 0; y < height; y++) { z.WriteByte(0); z.Write(rgba, y * width * 4, width * 4); }
        using var o = new MemoryStream();
        o.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; ihdr[9] = 6;
        Chunk(o, "IHDR", ihdr); Chunk(o, "IDAT", raw.ToArray()); Chunk(o, "IEND", []);
        return o.ToArray();
    }
    private static void Chunk(Stream o, string type, byte[] data)
    {
        Span<byte> b = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(b, data.Length); o.Write(b);
        var t = System.Text.Encoding.ASCII.GetBytes(type); o.Write(t); o.Write(data);
        uint c = 0xFFFFFFFFu;
        foreach (byte x in t) c = Crc[(c ^ x) & 0xFF] ^ (c >> 8);
        foreach (byte x in data) c = Crc[(c ^ x) & 0xFF] ^ (c >> 8);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(b, c ^ 0xFFFFFFFFu); o.Write(b);
    }
}
