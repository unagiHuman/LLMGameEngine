using System.Globalization;
using System.Text.Json;
using Engine.Assets;
using Engine.Rendering;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>J9a: draws the page's visible HTML (the display list of js/engine/ui.js, CSS pixels) as an engine UI layer
/// over the WebGL2 output with <see cref="HtmlUiPainter"/> and the engine's UI font (<see cref="HtmlTextRasterizer"/>).</summary>
internal sealed class JsHtmlUi
{
    private readonly HtmlUiPainter painter;
    public Action<string> Note { get; init; } = _ => { };
    public JsHtmlUi() => painter = new(HtmlTextRasterizer.Shared) { Note = n => Note("JS_UI_QUAD_LIMIT: " + n) };

    /// <summary>The right edge of each UTF-16 unit, comma separated; empty when it is not known.</summary>
    public static string Advances(string text, double px, int weight, int font)
        => HtmlTextRasterizer.Shared.Advances(text, px, weight, font) is { } edges ? string.Join(',', edges.Select(e => e.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))) : "";
    /// <summary>Width and height (device pixels) of one line of text at <paramref name="px"/> device pixels; for the page's own fonts
    /// (font: the number of their list) then the ascent, the line gap and the height of an x.</summary>
    public static string Measure(string text, double px, int weight, int font)
    {
        var (w, h) = HtmlTextRasterizer.Shared.Measure(text, px, weight, font);
        string size = w.ToString(CultureInfo.InvariantCulture) + "," + h.ToString(CultureInfo.InvariantCulture); if (font == 0) return size;
        var (ascent, _, gap) = HtmlTextRasterizer.Shared.Line(px, font);
        return size + "," + ascent.ToString(CultureInfo.InvariantCulture) + "," + gap.ToString(CultureInfo.InvariantCulture) + "," + HtmlTextRasterizer.Shared.XHeight(px, font).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The layer for one display list (null when it draws nothing).</summary>
    public UiLayer Build(string json, int width, int height, double dpr)
    {
        using var doc = JsonDocument.Parse(json);
        return painter.Build([.. doc.RootElement.EnumerateArray().Select(Item)], width, height, dpr);
    }

    /// <summary>The pixels of one of the page's images (RGBA8, not premultiplied, top row first), or null when it is gone.</summary>
    public JSValue Image(JSCallbackArgs a)
    {
        int width = a[1].GetValueInt32(), height = a[2].GetValueInt32();
        painter.SetImage(a[0].GetValueInt32(), width, height, width == 0 ? null : a[3].GetTypedArrayData<byte>().ToArray(), a.Length > 4 && a[4].IsBoolean() && (bool)a[4]);
        return JSValue.Undefined;
    }

    // ["f", x, y, w, h, radius, color, clip], ["F", ..., radius, border, color, clip], ["b", ..., widths, colors, clip],
    // ["g", ..., "h" | "v", stops, radius, clip], ["t", ..., text, size, weight, color, clip], ["T", ..., text, size, weight, color, blur, clip],
    // ["s", ..., radius, dx, dy, blur, spread, color, inset, clip] and ["i", ..., image, [sx, sy, sw, sh], radius, opacity, clip],
    // ["p", ..., image | ["h" | "v" | [kind, a, b, c, d, repeat], stops], [x, y, w, h, step x, step y], radius, opacity, clip]. A text with letter-spacing is [text, spacing]; a weight in the page's own fonts is [weight, their list].
    // Under a CSS transform two more follow: [a, b, c, d, e, f, scale to make textures at] and the clips outside it, each [x, y, w, h, a, b, c, d, e, f, ...round].
    // ["B", ..., widths, colors, radii, clip]: a border whose sides or corners differ; radii: across and down of each corner from the top left, as they can
    // also stand for the radius of "s". ["G", effects, masks, opacity, items, clip]: a box with a filter or a mask and all in it (HtmlDrawItem.Items).
    // ["D", x, y, w, h, radius, blur deviation, colour matrix or 0, opacity, clip]: what is under the box, for backdrop-filter.
    // A clip is [x, y, w, h, ...round]; round: x, y, w, h, radius across, radius down of each box with round corners around it.
    private static HtmlDrawItem Item(JsonElement e)
    {
        HtmlDrawItem Of(HtmlDrawKind kind, int clip) => new(kind, e[1].GetDouble(), e[2].GetDouble(), e[3].GetDouble(), e[4].GetDouble())
            { Clip = e[clip].ValueKind == JsonValueKind.Array ? Numbers(e[clip]) : null, Transform = e.GetArrayLength() > clip + 1 ? Numbers(e[clip + 1]) : null,
              OuterClips = e.GetArrayLength() > clip + 2 ? [.. e[clip + 2].EnumerateArray().Select(Numbers)] : [] };
        HtmlDrawItem Cornered(HtmlDrawItem i, JsonElement radius) => radius.ValueKind == JsonValueKind.Array ? i with { Radii = Numbers(radius) } : i with { Radius = radius.GetDouble() };
        if (e[0].GetString() == "G")
            return new(HtmlDrawKind.Group, 0, 0, 0, 0)
            {
                Effects = [.. e[1].EnumerateArray().Select(Numbers)], Masks = [.. e[2].EnumerateArray().Select(m => new HtmlMask([.. m[0].EnumerateArray().Select(Item)], m[1].GetInt32(), m[2].GetInt32() != 0))],
                Opacity = e[3].GetDouble(), Items = [.. e[4].EnumerateArray().Select(Item)], Clip = e[5].ValueKind == JsonValueKind.Array ? Numbers(e[5]) : null,
                Transform = e.GetArrayLength() > 6 ? Numbers(e[6]) : null, OuterClips = e.GetArrayLength() > 7 ? [.. e[7].EnumerateArray().Select(Numbers)] : []
            };
        return e[0].GetString() switch
        {
            "B" => Of(HtmlDrawKind.RoundEdges, 8) with { Borders = Numbers(e[5]), Colors = [.. e[6].EnumerateArray().Select(Numbers)], Radii = Numbers(e[7]) },
            "f" => Of(HtmlDrawKind.Fill, 7) with { Radius = e[5].GetDouble(), Colors = [Numbers(e[6])] },
            "D" => Of(HtmlDrawKind.Backdrop, 9) with { Radius = e[5].GetDouble(), Blur = e[6].GetDouble(), Effects = e[7].ValueKind == JsonValueKind.Array ? [Numbers(e[7])] : [], Opacity = e[8].GetDouble() },
            "F" => Of(HtmlDrawKind.Ring, 8) with { Radius = e[5].GetDouble(), Borders = [e[6].GetDouble()], Colors = [Numbers(e[7])] },
            "b" => Of(HtmlDrawKind.Edges, 7) with { Borders = Numbers(e[5]), Colors = [.. e[6].EnumerateArray().Select(Numbers)] },
            "g" => Of(HtmlDrawKind.Gradient, 8) with { Radius = e[7].GetDouble(), Horizontal = e[5].GetString() == "h", Stops = [.. e[6].EnumerateArray().Select(Numbers)] },
            "t" => Of(HtmlDrawKind.Text, 9) with { Text = Text(e[5]), LetterSpacing = Spacing(e[5]), FontSize = e[6].GetDouble(), FontWeight = First(e[7]).GetInt32(), Font = e[7].ValueKind == JsonValueKind.Array ? e[7][1].GetInt32() : 0, Colors = [Numbers(e[8])] },
            "T" => Of(HtmlDrawKind.TextShadow, 10) with { Text = Text(e[5]), LetterSpacing = Spacing(e[5]), FontSize = e[6].GetDouble(), FontWeight = First(e[7]).GetInt32(), Font = e[7].ValueKind == JsonValueKind.Array ? e[7][1].GetInt32() : 0, Colors = [Numbers(e[8])], Blur = e[9].GetDouble() },
            "s" => Cornered(Of(HtmlDrawKind.Shadow, 12), e[5]) with { OffsetX = e[6].GetDouble(), OffsetY = e[7].GetDouble(), Blur = e[8].GetDouble(), Spread = e[9].GetDouble(), Colors = [Numbers(e[10])], Inset = e[11].GetInt32() != 0 },
            "i" => Of(HtmlDrawKind.Image, 9) with { Image = e[5].GetInt32(), Source = Numbers(e[6]), Radius = e[7].GetDouble(), Opacity = e[8].GetDouble() },
            "p" => (e[5].ValueKind == JsonValueKind.Array ? Of(HtmlDrawKind.Pattern, 9) with { Horizontal = e[5][0].ValueKind == JsonValueKind.String && e[5][0].GetString() == "h", Shape = e[5][0].ValueKind == JsonValueKind.Array ? Numbers(e[5][0]) : [], Stops = [.. e[5][1].EnumerateArray().Select(Numbers)] }
                : Of(HtmlDrawKind.Pattern, 9) with { Image = e[5].GetInt32() }) with { Tile = Numbers(e[6]), Radius = e[7].GetDouble(), Opacity = e[8].GetDouble() },
            var kind => throw new InvalidDataException("JS_UI_ITEM: " + kind)
        };
    }

    private static JsonElement First(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e[0] : e;
    private static string Text(JsonElement e) => First(e).GetString()!;
    private static double Spacing(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e[1].GetDouble() : 0;
    private static double[] Numbers(JsonElement e) => [.. e.EnumerateArray().Select(v => v.GetDouble())];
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
