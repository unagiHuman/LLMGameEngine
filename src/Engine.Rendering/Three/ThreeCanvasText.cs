using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Canvas measureText result in CSS pixels, measured with the bundled Lato Regular outlines.</summary>
    public sealed class TextMetrics
    {
        internal TextMetrics() { }
        public double width { get; internal init; }
        public double actualBoundingBoxLeft { get; internal init; }
        public double actualBoundingBoxRight { get; internal init; }
        public double actualBoundingBoxAscent { get; internal init; }
        public double actualBoundingBoxDescent { get; internal init; }
        public double fontBoundingBoxAscent { get; internal init; }
        public double fontBoundingBoxDescent { get; internal init; }
        public double emHeightAscent { get; internal init; }
        public double emHeightDescent { get; internal init; }
        public double hangingBaseline { get; internal init; }
        public double alphabeticBaseline { get; internal init; }
        public double ideographicBaseline { get; internal init; }
    }

    /// <summary>Parsed CSS font shorthand. Every family resolves to the bundled Lato Regular.</summary>
    internal sealed record CanvasFont(string Text, float Size, bool Bold, bool Oblique)
    {
        internal static readonly CanvasFont Default = Parse("10px sans-serif");

        internal static CanvasFont Parse(string value)
        {
            ArgumentNullException.ThrowIfNull(value);
            var tokens = value.Trim().Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
            bool bold = false, oblique = false;
            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i].ToLowerInvariant();
                if (token is "normal" or "small-caps") continue;
                if (token is "italic" or "oblique") { oblique = true; continue; }
                if (token is "bold" or "bolder") { bold = true; continue; }
                if (token is "lighter") continue;
                if (token.Length == 3 && token[1..] == "00" && token[0] is >= '1' and <= '9')
                {
                    bold = token[0] >= '6';
                    continue;
                }
                int slash = token.IndexOf('/');
                string sizeText = slash >= 0 ? token[..slash] : token;
                float size = sizeText.EndsWith("px") ? Number(sizeText[..^2], 1)
                    : sizeText.EndsWith("pt") ? Number(sizeText[..^2], 4f / 3)
                    : sizeText.EndsWith("rem") ? Number(sizeText[..^3], 10)
                    : sizeText.EndsWith("em") ? Number(sizeText[..^2], 10)
                    : float.NaN;
                if (float.IsNaN(size) || i == tokens.Length - 1)
                    break;
                if (!float.IsFinite(size) || size <= 0 || size > float.MaxValue / ushort.MaxValue)
                    throw CanvasError("FONT", $"Canvas font size in '{value}' must be positive and representable in glyph coordinates.");
                return new(value, size, bold, oblique);
            }
            throw CanvasError("FONT",
                $"Unsupported Canvas font '{value}'. Use the CSS shorthand '[italic] [bold|100-900] <size>px|pt|em <family>', e.g. '32px sans-serif'. " +
                "Every family draws with the bundled Lato Regular.");

            static float Number(string text, float scale) =>
                float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && float.IsFinite(number)
                    ? number * scale : float.NaN;
        }

        // Synthetic styles: bold strikes the outline twice, offset along the baseline; oblique shears it.
        internal float BoldOffset => Bold ? Size / 24 : 0;
        internal float Shear => Oblique ? .2f : 0;
    }

    /// <summary>Minimal TrueType reader for the bundled Lato Regular: cmap, hmtx, loca and glyf outlines.</summary>
    internal sealed class TrueTypeFont
    {
        private static TrueTypeFont? lato;
        private static readonly object gate = new();
        private readonly byte[] data;
        private readonly int glyf, loca, hmtx, cmap;
        private readonly bool longLoca;
        private readonly int glyphCount, metricCount;
        private readonly bool cmapFormat12;
        internal readonly int UnitsPerEm, Ascender, Descender;

        internal static TrueTypeFont Lato
        {
            get
            {
                lock (gate)
                {
                    if (lato is not null) return lato;
                    using var stream = typeof(TrueTypeFont).Assembly.GetManifestResourceStream("llmge/Lato-Regular.ttf")
                        ?? throw CanvasError("FONT", "The bundled Lato-Regular.ttf resource is missing from Engine.Rendering.");
                    var bytes = new byte[stream.Length];
                    stream.ReadExactly(bytes);
                    return lato = new TrueTypeFont(bytes);
                }
            }
        }

        private TrueTypeFont(byte[] data)
        {
            this.data = data;
            int tables = U16(4);
            int head = -1, maxp = -1, hhea = -1;
            glyf = loca = hmtx = cmap = -1;
            for (int i = 0; i < tables; i++)
            {
                int record = 12 + 16 * i;
                string tag = Encoding.ASCII.GetString(data, record, 4);
                int offset = checked((int)U32(record + 8));
                switch (tag)
                {
                    case "head": head = offset; break;
                    case "maxp": maxp = offset; break;
                    case "hhea": hhea = offset; break;
                    case "glyf": glyf = offset; break;
                    case "loca": loca = offset; break;
                    case "hmtx": hmtx = offset; break;
                    case "cmap": cmap = offset; break;
                }
            }
            if (head < 0 || maxp < 0 || hhea < 0 || glyf < 0 || loca < 0 || hmtx < 0 || cmap < 0)
                throw CanvasError("FONT", "The bundled font lacks a required TrueType table.");
            UnitsPerEm = U16(head + 18);
            longLoca = S16(head + 50) == 1;
            glyphCount = U16(maxp + 4);
            Ascender = S16(hhea + 4);
            Descender = S16(hhea + 6);
            metricCount = U16(hhea + 34);
            int best = -1;
            for (int i = 0, count = U16(cmap + 2); i < count; i++)
            {
                int platform = U16(cmap + 4 + 8 * i), encoding = U16(cmap + 6 + 8 * i);
                int sub = cmap + checked((int)U32(cmap + 8 + 8 * i));
                int format = U16(sub);
                if (platform == 3 && encoding == 10 && format == 12) { best = sub; cmapFormat12 = true; break; }
                if (format == 4 && (platform == 3 && encoding == 1 || platform == 0) && best < 0) best = sub;
            }
            cmap = best >= 0 ? best : throw CanvasError("FONT", "The bundled font has no Unicode cmap.");
        }

        private int U16(int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at, 2));
        private short S16(int at) => BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(at, 2));
        private uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at, 4));

        internal int Glyph(int codepoint)
        {
            if (cmapFormat12)
            {
                for (int i = 0, groups = checked((int)U32(cmap + 12)); i < groups; i++)
                {
                    int at = cmap + 16 + 12 * i;
                    uint first = U32(at), last = U32(at + 4);
                    if (codepoint >= first && codepoint <= last) return checked((int)(U32(at + 8) + (codepoint - first)));
                }
                return 0;
            }
            if (codepoint > 0xFFFF) return 0;
            int segments = U16(cmap + 6) / 2;
            int ends = cmap + 14, starts = ends + 2 * segments + 2, deltas = starts + 2 * segments, ranges = deltas + 2 * segments;
            for (int i = 0; i < segments; i++)
            {
                if (codepoint > U16(ends + 2 * i)) continue;
                int start = U16(starts + 2 * i);
                if (codepoint < start) return 0;
                int range = U16(ranges + 2 * i);
                if (range == 0) return (codepoint + S16(deltas + 2 * i)) & 0xFFFF;
                int glyph = U16(ranges + 2 * i + range + 2 * (codepoint - start));
                return glyph == 0 ? 0 : (glyph + S16(deltas + 2 * i)) & 0xFFFF;
            }
            return 0;
        }

        internal int Advance(int glyph) => U16(hmtx + 4 * Math.Min(glyph, metricCount - 1));

        private (int Start, int End) GlyphRange(int glyph)
        {
            if (glyph < 0 || glyph >= glyphCount) throw CanvasError("FONT", $"Glyph {glyph} is outside the bundled font.");
            return longLoca
                ? (checked((int)U32(loca + 4 * glyph)), checked((int)U32(loca + 4 * glyph + 4)))
                : (U16(loca + 2 * glyph) * 2, U16(loca + 2 * glyph + 2) * 2);
        }

        /// <summary>Appends the glyph contours in font units, transformed by <paramref name="transform"/>.</summary>
        internal void Outline(int glyph, N.Matrix3x2 transform, List<List<N.Vector2>> contours, float tolerance, int depth = 0)
        {
            var (start, end) = GlyphRange(glyph);
            if (end <= start) return;
            int at = glyf + start;
            int count = S16(at);
            if (count >= 0) SimpleOutline(at, count, transform, contours, tolerance);
            else if (depth < 8) CompositeOutline(at + 10, transform, contours, tolerance, depth);
            else throw CanvasError("FONT", $"Glyph {glyph} nests composite glyphs too deeply.");
        }

        private void SimpleOutline(int at, int count, N.Matrix3x2 transform, List<List<N.Vector2>> contours, float tolerance)
        {
            if (count == 0) return;
            int endsAt = at + 10;
            int points = U16(endsAt + 2 * (count - 1)) + 1;
            int cursor = endsAt + 2 * count;
            cursor += 2 + U16(cursor);
            var flags = new byte[points];
            for (int i = 0; i < points;)
            {
                byte flag = data[cursor++];
                flags[i++] = flag;
                if ((flag & 8) != 0)
                    for (int repeat = data[cursor++]; repeat > 0 && i < points; repeat--) flags[i++] = flag;
            }
            var xs = new int[points];
            var ys = new int[points];
            ReadCoordinates(xs, 2, 16);
            ReadCoordinates(ys, 4, 32);

            int first = 0;
            for (int c = 0; c < count; c++)
            {
                int last = U16(endsAt + 2 * c);
                if (last >= first) AddContour(first, last);
                first = last + 1;
            }

            void ReadCoordinates(int[] values, int shortFlag, int sameFlag)
            {
                int value = 0;
                for (int i = 0; i < points; i++)
                {
                    byte flag = flags[i];
                    if ((flag & shortFlag) != 0)
                    {
                        int delta = data[cursor++];
                        value += (flag & sameFlag) != 0 ? delta : -delta;
                    }
                    else if ((flag & sameFlag) == 0)
                    {
                        value += S16(cursor);
                        cursor += 2;
                    }
                    values[i] = value;
                }
            }

            void AddContour(int from, int to)
            {
                int n = to - from + 1;
                N.Vector2 Point(int i) => N.Vector2.Transform(new N.Vector2(xs[from + i], ys[from + i]), transform);
                bool On(int i) => (flags[from + i] & 1) != 0;
                // Start on an on-curve point, or on the implied midpoint of two off-curve points.
                int origin = -1;
                for (int i = 0; i < n; i++) if (On(i)) { origin = i; break; }
                N.Vector2 begin = origin >= 0 ? Point(origin) : (Point(0) + Point(n - 1)) * .5f;
                if (origin < 0) origin = 0;
                else origin = (origin + 1) % n;
                var contour = new List<N.Vector2> { begin };
                var current = begin;
                N.Vector2? control = null;
                for (int k = 0, i = origin; k < n; k++, i = (i + 1) % n)
                {
                    var p = Point(i);
                    if (On(i))
                    {
                        if (control is { } c) Quadratic(contour, ref current, c, p, tolerance);
                        else Line(contour, ref current, p);
                        control = null;
                    }
                    else
                    {
                        if (control is { } c)
                        {
                            var middle = (c + p) * .5f;
                            Quadratic(contour, ref current, c, middle, tolerance);
                        }
                        control = p;
                    }
                }
                if (control is { } tail) Quadratic(contour, ref current, tail, begin, tolerance);
                else Line(contour, ref current, begin);
                if (contour.Count > 2) contours.Add(contour);
            }
        }

        private static void Line(List<N.Vector2> contour, ref N.Vector2 current, N.Vector2 point)
        {
            if (point == current) return;
            contour.Add(point);
            current = point;
        }

        private static void Quadratic(List<N.Vector2> contour, ref N.Vector2 current, N.Vector2 control, N.Vector2 end, float tolerance)
        {
            // Flatten until the control polygon deviates from its chord by less than the tolerance.
            var start = current;
            float deviation = N.Vector2.Distance(start - 2 * control + end, N.Vector2.Zero) * .25f;
            int steps = (int)Math.Clamp(MathF.Ceiling(MathF.Sqrt(deviation / tolerance)), 1, 64);
            for (int i = 1; i <= steps; i++)
            {
                float t = (float)i / steps, u = 1 - t;
                Line(contour, ref current, u * u * start + 2 * u * t * control + t * t * end);
            }
        }

        private void CompositeOutline(int at, N.Matrix3x2 transform, List<List<N.Vector2>> contours, float tolerance, int depth)
        {
            int flags;
            do
            {
                flags = U16(at);
                int component = U16(at + 2);
                at += 4;
                float dx, dy;
                if ((flags & 1) != 0) { dx = S16(at); dy = S16(at + 2); at += 4; }
                else { dx = (sbyte)data[at]; dy = (sbyte)data[at + 1]; at += 2; }
                if ((flags & 2) == 0)
                    throw CanvasError("FONT", "Composite glyphs anchored by point numbers are not supported.");
                float a = 1, b = 0, c = 0, d = 1;
                if ((flags & 8) != 0) { a = d = F2Dot14(at); at += 2; }
                else if ((flags & 0x40) != 0) { a = F2Dot14(at); d = F2Dot14(at + 2); at += 4; }
                else if ((flags & 0x80) != 0) { a = F2Dot14(at); b = F2Dot14(at + 2); c = F2Dot14(at + 4); d = F2Dot14(at + 6); at += 8; }
                var local = new N.Matrix3x2(a, b, c, d, dx, dy);
                Outline(component, local * transform, contours, tolerance, depth + 1);
            }
            while ((flags & 0x20) != 0);
        }

        private float F2Dot14(int at) => S16(at) / 16384f;
    }

    /// <summary>Lays out a single line with the bundled font in text space (CSS px, y down, origin at the anchor).</summary>
    internal sealed class CanvasTextLayout
    {
        internal readonly List<List<N.Vector2>> Contours = [];
        internal float Width, Left, Right, Top, Bottom;
        internal float EmAscent, EmDescent, Ascent, Descent, Baseline;

        internal CanvasTextLayout(string text, CanvasFont font, string align, string baseline, double? maxWidth, float tolerance)
        {
            ArgumentNullException.ThrowIfNull(text);
            var face = TrueTypeFont.Lato;
            float scale = font.Size / face.UnitsPerEm;
            Ascent = face.Ascender * scale;
            Descent = -face.Descender * scale;
            EmAscent = font.Size * Ascent / (Ascent + Descent);
            EmDescent = font.Size - EmAscent;
            Baseline = baseline switch
            {
                "alphabetic" => 0,
                "top" => EmAscent,
                "hanging" => Ascent * .8f,
                "middle" => (EmAscent - EmDescent) / 2,
                "ideographic" => -Descent,
                "bottom" => -EmDescent,
                _ => 0
            };

            var glyphs = new List<(int Glyph, float X)>();
            float pen = 0, bold = font.BoldOffset;
            foreach (var rune in text.EnumerateRunes())
            {
                int value = Rune.IsWhiteSpace(rune) ? ' ' : rune.Value;
                int glyph = face.Glyph(value);
                if (glyph == 0)
                    throw CanvasError("GLYPH",
                        $"Character U+{value:X4} is not in the bundled Lato Regular font (Latin, Greek and Cyrillic). Use characters the font covers or draw the shape with paths.");
                glyphs.Add((glyph, pen));
                pen += face.Advance(glyph) * scale + bold;
            }
            RenderDeclarationBudget.Check(64L * glyphs.Count, InputLimit);
            Width = pen;
            float squeeze = 1;
            if (maxWidth is { } limit)
            {
                if (!double.IsFinite(limit)) throw CanvasError("COORDINATE", "maxWidth must be finite.");
                if (limit <= 0) { Width = 0; return; }
                if (pen > limit) { squeeze = (float)(limit / pen); Width = (float)limit; }
            }
            float anchor = align switch
            {
                "right" or "end" => -Width,
                "center" => -Width / 2,
                _ => 0
            };
            // Font units are y-up; text space is y-down with the baseline at y = Baseline.
            var shear = new N.Matrix3x2(1, 0, -font.Shear, 1, 0, 0);
            Left = Top = float.PositiveInfinity;
            Right = Bottom = float.NegativeInfinity;
            foreach (var (glyph, x) in glyphs)
                for (int strike = 0; strike < (bold > 0 ? 2 : 1); strike++)
                {
                    var place = N.Matrix3x2.CreateScale(scale, -scale) * shear *
                        N.Matrix3x2.CreateTranslation(x + strike * bold, Baseline) *
                        N.Matrix3x2.CreateScale(squeeze, 1) * N.Matrix3x2.CreateTranslation(anchor, 0);
                    int before = Contours.Count;
                    face.Outline(glyph, place, Contours, tolerance);
                    for (int i = before; i < Contours.Count; i++)
                    {
                        RenderDeclarationBudget.Check(16L * Contours[i].Count, InputLimit);
                        foreach (var p in Contours[i])
                        {
                            Left = Math.Min(Left, p.X); Right = Math.Max(Right, p.X);
                            Top = Math.Min(Top, p.Y); Bottom = Math.Max(Bottom, p.Y);
                        }
                    }
                }
            if (float.IsPositiveInfinity(Left)) Left = Right = Top = Bottom = 0;
        }
    }

    /// <summary>Nonzero scanline coverage: 16 sample rows per pixel with exact horizontal span coverage.</summary>
    internal static class CanvasTextRaster
    {
        private const int Rows = 16;

        internal static void Fill(List<List<N.Vector2>> contours, int columns, int rowsTotal, Action<int, int, float> blend)
        {
            var edges = new List<(N.Vector2 A, N.Vector2 B, int Winding)>();
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity, minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            foreach (var contour in contours)
            {
                var previous = contour[^1];
                foreach (var point in contour)
                {
                    if (point.Y != previous.Y)
                        edges.Add(point.Y > previous.Y ? (previous, point, 1) : (point, previous, -1));
                    previous = point;
                    minY = Math.Min(minY, point.Y); maxY = Math.Max(maxY, point.Y);
                    minX = Math.Min(minX, point.X); maxX = Math.Max(maxX, point.X);
                }
            }
            if (edges.Count == 0) return;
            int top = (int)Math.Clamp(MathF.Floor(minY), 0, rowsTotal), bottom = (int)Math.Clamp(MathF.Ceiling(maxY), 0, rowsTotal);
            int left = (int)Math.Clamp(MathF.Floor(minX), 0, columns), right = (int)Math.Clamp(MathF.Ceiling(maxX) + 1, 0, columns);
            if (top >= bottom || left >= right) return;
            edges.Sort((x, y) => x.A.Y.CompareTo(y.A.Y));
            var coverage = new float[right - left];
            var crossings = new List<(float X, int Winding)>();
            for (int y = top; y < bottom; y++)
            {
                Array.Clear(coverage);
                bool any = false;
                for (int sub = 0; sub < Rows; sub++)
                {
                    float sy = y + (sub + .5f) / Rows;
                    crossings.Clear();
                    for (int e = 0; e < edges.Count; e++)
                    {
                        var (a, b, winding) = edges[e];
                        if (a.Y > sy) break;
                        if (b.Y <= sy) continue;
                        crossings.Add((a.X + (b.X - a.X) * (sy - a.Y) / (b.Y - a.Y), winding));
                    }
                    if (crossings.Count < 2) continue;
                    crossings.Sort((p, q) => p.X != q.X ? p.X.CompareTo(q.X) : p.Winding.CompareTo(q.Winding));
                    int sum = 0;
                    for (int i = 0; i < crossings.Count - 1; i++)
                    {
                        sum += crossings[i].Winding;
                        if (sum == 0) continue;
                        Span(crossings[i].X, crossings[i + 1].X);
                        any = true;
                    }
                }
                if (!any) continue;
                for (int x = left; x < right; x++)
                {
                    float value = Math.Min(1, coverage[x - left] / Rows);
                    if (value > 0) blend(x, y, value);
                }

                void Span(float from, float to)
                {
                    from = Math.Clamp(from, left, right);
                    to = Math.Clamp(to, left, right);
                    if (to <= from) return;
                    int a = (int)MathF.Floor(from), b = (int)MathF.Floor(to);
                    if (a == b) { coverage[a - left] += to - from; return; }
                    coverage[a - left] += a + 1 - from;
                    for (int x = a + 1; x < b; x++) coverage[x - left] += 1;
                    if (b < right) coverage[b - left] += to - b;
                }
            }
        }
    }
}
