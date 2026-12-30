using System.Security.Cryptography;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

/// <summary>One mask layer: what it draws, how it goes over those below it (0 add, 1 subtract, 2 intersect, 3 exclude), and whether its light counts instead of its alpha.</summary>
public sealed record HtmlMask(IReadOnlyList<HtmlDrawItem> Items, int Composite, bool Luminance);

// CSS filter and mask: the items of a group are drawn on the CPU into one picture, as the GPU would, then the effects follow. The picture
// is made again only when something in it changes: one that is moved, turned or faded is kept.
public sealed partial class HtmlUiPainter
{
    private readonly Dictionary<string, (Vector4[] Pixels, long Used)> pictures = new(StringComparer.Ordinal); // before the effects, while those move

    private readonly record struct Area(int X, int Y, int Width, int Height)
    {
        public int Right => X + Width;
        public int Bottom => Y + Height;
        public bool Empty => Width <= 0 || Height <= 0;
        public static Area Of(int x, int y, int right, int bottom) => new(x, y, right - x, bottom - y);
        public Area And(Area b) => Of(Math.Max(X, b.X), Math.Max(Y, b.Y), Math.Min(Right, b.Right), Math.Min(Bottom, b.Bottom));
    }

    // How far the effects reach around the picture, in pixels.
    private static (int Left, int Top, int Right, int Bottom) Reach(double[][] effects, double scale)
    {
        double left = 0, top = 0, right = 0, bottom = 0;
        foreach (var f in effects)
        {
            if (f[0] == 0) continue;
            bool cast = f[0] == 2; double dx = cast ? f[1] * scale : 0, dy = cast ? f[2] * scale : 0, across = Math.Ceiling(3 * f[cast ? 3 : 1] * scale) + 1, down = Math.Ceiling(3 * f[cast ? 4 : 2] * scale) + 1;
            left += Math.Max(0, across - dx); right += Math.Max(0, across + dx); top += Math.Max(0, down - dy); bottom += Math.Max(0, down + dy);
        }
        return ((int)Math.Ceiling(left), (int)Math.Ceiling(top), (int)Math.Ceiling(right), (int)Math.Ceiling(bottom));
    }

    private void Group(Sink canvas, HtmlDrawItem e, int width, int height, double scale, Func<int, bool> room)
    {
        var (left, top, right, bottom) = Reach(e.Effects, scale); int reach = Math.Max(Math.Max(left, top), Math.Max(right, bottom));
        // Room around the page for what is outside it and is blurred into it; the items are moved by whole CSS and even device pixels, so that
        // they round as without it.
        double by = 0; int margin = 0; bool moved = canvas.Transformed;
        if (moved) { left++; top++; right++; bottom++; reach = Math.Max(reach + 1, Math.Min(4096, 2 * Math.Max(width, height))); } // all of it, however far it is moved, with a clear pixel around it for a smooth edge
        if (reach > 0) for (int k = Math.Max(1, (int)Math.Ceiling(reach / scale)), end = k + 64; k < end; k++) { double at = k * scale; if (Math.Abs(at - 2 * Math.Round(at / 2)) > 1e-6 && k < end - 1) continue; by = k; margin = (int)Math.Round(at); break; }
        var all = new Area(0, 0, width + 2 * margin, height + 2 * margin);
        IReadOnlyList<UiImageQuad> Quads(IReadOnlyList<HtmlDrawItem> items)
        {
            var into = new UiCanvas(all.Width, all.Height) { Browser = true }; int quads = 0;
            Paint(by == 0 ? items : [.. items.Select(i => Moved(i, by))], into, scale, ref quads); return quads == 0 ? [] : into.Build().Quads;
        }
        var drawn = Quads(e.Items); if (drawn.Count == 0) return;
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        foreach (var q in drawn) { x0 = Math.Min(x0, q.Bounds.X); y0 = Math.Min(y0, q.Bounds.Y); x1 = Math.Max(x1, q.Bounds.X + q.Bounds.Width); y1 = Math.Max(y1, q.Bounds.Y + q.Bounds.Height); }
        var work = Area.Of((int)Math.Floor(x0) - left, (int)Math.Floor(y0) - top, (int)Math.Ceiling(x1) + right, (int)Math.Ceiling(y1) + bottom).And(all);
        var seen = moved ? work : work.And(new(margin, margin, width, height));
        // A long one: what is seen of it, in steps, so that it is not made again for every pixel it moves.
        if (moved && (long)work.Width * work.Height > 4 << 20 && canvas.Shown() is { } shown)
        {
            static int Step(double v, bool up) => 256 * (int)(up ? Math.Ceiling(v / 256) : Math.Floor(v / 256));
            seen = work.And(Area.Of(margin + Step(shown.X, false), margin + Step(shown.Y, false), margin + Step(shown.X + shown.Width, true), margin + Step(shown.Y + shown.Height, true)));
            work = work.And(Area.Of(seen.X - left, seen.Y - top, seen.Right + right, seen.Bottom + bottom));
        }
        if (work.Empty || seen.Empty) return;
        var masks = e.Masks.Select(m => (Quads: Quads(m.Items), m.Composite, m.Luminance)).ToArray();
        string contents = Name(drawn, work), key = (moved ? "G~" : "G") + Key(seen.X - work.X, seen.Y - work.Y, seen.Width, seen.Height, scale) + string.Concat(e.Effects.Select(f => "/" + Key(f))) + string.Concat(masks.Select(m => "/" + m.Composite + m.Luminance + Name(m.Quads, work))) + contents;
        Vector4[]? picture = null; float from = moved ? (float)(by * scale) : margin;
        for (int ty = 0; ty < seen.Height; ty += MaximumSide)
            for (int tx = 0; tx < seen.Width; tx += MaximumSide)
            {
                var part = new Area(seen.X + tx, seen.Y + ty, Math.Min(MaximumSide, seen.Width - tx), Math.Min(MaximumSide, seen.Height - ty));
                if (!room(1)) return;
                var texture = Cached(key + Key(tx, ty), () => Tile(picture ??= Picture(), work, part, moved));
                canvas.AddImage(texture, new(part.X - from, part.Y - from, part.Width, part.Height), new(1, 1, 1, (float)Math.Clamp(e.Opacity, 0, 1)), null, Clip(e.Clip, scale));
            }

        Vector4[] Picture()
        {
            // The effects change (a transition): what they are done to is kept for the next frame.
            string plain = Key(work.Width, work.Height) + contents; if (!pictures.TryGetValue(plain, out var kept)) kept.Pixels = Draw(drawn, work);
            pictures[plain] = (kept.Pixels, frame); var px = (Vector4[])kept.Pixels.Clone(); int w = work.Width, h = work.Height;
            foreach (var f in e.Effects)
                if (f[0] == 0) Tint(px, f);
                else if (f[0] == 1) px = Smooth(px, w, h, f[1] * scale, f[2] * scale);
                else
                {
                    var color = Color([f[5], f[6], f[7], f[8]]); var flat = new Vector4(color.X * color.W, color.Y * color.W, color.Z * color.W, color.W); int dx = (int)Math.Round(f[1] * scale), dy = (int)Math.Round(f[2] * scale);
                    var cast = new Vector4[px.Length]; var from = px;
                    Parallel.For(Math.Max(0, dy), Math.Min(h, h + dy), y => { for (int x = Math.Max(0, dx), end = Math.Min(w, w + dx); x < end; x++) cast[y * w + x] = flat * from[(y - dy) * w + x - dx].W; });
                    cast = Smooth(cast, w, h, f[3] * scale, f[4] * scale); Parallel.For(0, h, y => { for (int i = y * w, end = i + w; i < end; i++) from[i] += cast[i] * (1 - from[i].W); });
                }
            if (masks.Length == 0) return px;
            float[]? cover = null;
            for (int k = masks.Length - 1; k >= 0; k--)
            {
                var (quads, how, light) = masks[k]; var layer = Draw(quads, work); var a = new float[layer.Length];
                for (int i = 0; i < a.Length; i++) a[i] = Math.Clamp(light ? .2126f * layer[i].X + .7152f * layer[i].Y + .0722f * layer[i].Z : layer[i].W, 0, 1);
                if (cover is { } c) for (int i = 0; i < a.Length; i++) a[i] = how switch { 1 => a[i] * (1 - c[i]), 2 => a[i] * c[i], 3 => a[i] * (1 - c[i]) + c[i] * (1 - a[i]), _ => a[i] + c[i] * (1 - a[i]) };
                cover = a;
            }
            for (int i = 0; i < px.Length; i++) px[i] *= cover![i];
            return px;
        }
    }

    private static Texture2DAsset Tile(Vector4[] picture, Area work, Area part, bool moved)
    {
        var px = new byte[part.Width * part.Height * 4];
        Parallel.For(0, part.Height, y =>
        {
            for (int x = 0, i = (part.Y - work.Y + y) * work.Width + part.X - work.X, o = y * part.Width * 4; x < part.Width; x++, i++, o += 4)
            {
                var c = picture[i]; bool clear = c.W < .5f / 255;
                if (clear)
                {
                    if (!moved) continue;
                    // Between the pixels of the window the clear ones are mixed into the edge: they get the colour beside them.
                    int cx = part.X - work.X + x, cy = part.Y - work.Y + y; c = default;
                    for (int v = Math.Max(0, cy - 1); v <= Math.Min(work.Height - 1, cy + 1); v++) for (int u = Math.Max(0, cx - 1); u <= Math.Min(work.Width - 1, cx + 1); u++) c += picture[v * work.Width + u];
                    if (c.W < .5f / 255) continue;
                }
                float k = 255 / c.W; px[o] = (byte)Math.Clamp(c.X * k + .5f, 0, 255); px[o + 1] = (byte)Math.Clamp(c.Y * k + .5f, 0, 255); px[o + 2] = (byte)Math.Clamp(c.Z * k + .5f, 0, 255); px[o + 3] = clear ? (byte)0 : (byte)Math.Clamp(c.W * 255 + .5f, 0, 255);
            }
        });
        return new Texture2DAsset(part.Width, part.Height, px, TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false), null, takeOwnership: true);
    }

    // The item moved by d CSS pixels across and down.
    private static HtmlDrawItem Moved(HtmlDrawItem e, double d)
    {
        double[] Space(double[] m, int at) { var v = (double[])m.Clone(); v[at] += d; v[at + 1] += d; return v; }
        if (e.Transform is { } m) return e with { Transform = Space(m, 4), OuterClips = [.. e.OuterClips.Select(c => Space(c, 8))] };
        double[]? clip = null;
        if (e.Clip is { } c) { clip = Space(c, 0); for (int k = 4; k < clip.Length; k += 6) { clip[k] += d; clip[k + 1] += d; } }
        HtmlMask Mask(HtmlMask k) => k with { Items = [.. k.Items.Select(i => Moved(i, d))] };
        return e with { X = e.X + d, Y = e.Y + d, Clip = clip, Items = [.. e.Items.Select(i => Moved(i, d))], Masks = [.. e.Masks.Select(Mask)] };
    }

    // The quads as a name: the same for the same pixels, wherever the area is.
    private static string Name(IReadOnlyList<UiImageQuad> quads, Area area)
    {
        using var hash = IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256); Span<float> v = stackalloc float[24];
        foreach (var q in quads)
        {
            v.Clear(); var b = q.Bounds; float At(float a, int from) => MathF.Round((a - from) * 1024);
            (v[0], v[1], v[2], v[3]) = (At(b.X, area.X), At(b.Y, area.Y), At(b.Width, 0), At(b.Height, 0)); (v[4], v[5], v[6], v[7]) = (q.Uv.X, q.Uv.Y, q.Uv.Z, q.Uv.W); (v[8], v[9], v[10], v[11]) = (q.ColorLinear.X, q.ColorLinear.Y, q.ColorLinear.Z, q.ColorLinear.W);
            hash.AppendData(System.Text.Encoding.ASCII.GetBytes(q.Texture.ContentSha256)); hash.AppendData(MemoryMarshal.AsBytes(v));
            if (q.Corners is not { } c) continue;
            v.Clear(); var p = (Vector2[])[c.P0, c.P1, c.P2, c.P3]; var t = Places(q);
            for (int k = 0; k < 4; k++) (v[4 * k], v[4 * k + 1], v[4 * k + 2], v[4 * k + 3]) = (At(p[k].X, area.X), At(p[k].Y, area.Y), t[k].X, t[k].Y);
            hash.AppendData(MemoryMarshal.AsBytes(v));
        }
        return "#" + Convert.ToHexString(hash.GetHashAndReset());
    }
    private static Vector2[] Places(UiImageQuad q) => q.UvCorners is { } u ? [u.P0, u.P1, u.P2, u.P3] : [new(q.Uv.X, q.Uv.Y), new(q.Uv.Z, q.Uv.Y), new(q.Uv.Z, q.Uv.W), new(q.Uv.X, q.Uv.W)];

    // The quads one over the other as the GPU blends them, premultiplied: a pixel belongs to a quad when its centre does, and textures are linear.
    private static Vector4[] Draw(IReadOnlyList<UiImageQuad> quads, Area area)
    {
        var px = new Vector4[area.Width * area.Height];
        void Over(ref Vector4 to, Vector4 c) { if (c.W <= 0) return; to = new Vector4(c.X * c.W, c.Y * c.W, c.Z * c.W, c.W) + to * (1 - c.W); }
        foreach (var q in quads)
        {
            var b = q.Bounds; int x0 = Math.Max(0, (int)MathF.Ceiling(b.X - area.X - .5f)), x1 = Math.Min(area.Width, (int)MathF.Ceiling(b.X + b.Width - area.X - .5f)), y0 = Math.Max(0, (int)MathF.Ceiling(b.Y - area.Y - .5f)), y1 = Math.Min(area.Height, (int)MathF.Ceiling(b.Y + b.Height - area.Y - .5f));
            if (x1 <= x0 || y1 <= y0) continue;
            var texture = q.Texture; var color = q.ColorLinear; bool plain = ReferenceEquals(texture, UiCanvas.White);
            void Rows(Action<int> row) { if ((long)(x1 - x0) * (y1 - y0) < 20000) for (int y = y0; y < y1; y++) row(y); else Parallel.For(y0, y1, row); }
            if (q.Corners is not { } corner)
            {
                var uv = q.Uv; float du = (uv.Z - uv.X) / b.Width * texture.Width, dv = (uv.W - uv.Y) / b.Height * texture.Height, u0 = uv.X * texture.Width - .5f + (area.X + .5f - b.X) * du, v0 = uv.Y * texture.Height - .5f + (area.Y + .5f - b.Y) * dv;
                Rows(y =>
                {
                    var row = px.AsSpan(y * area.Width, area.Width);
                    if (plain) { for (int x = x0; x < x1; x++) Over(ref row[x], color); return; }
                    var texels = texture.Mip(0); for (int x = x0; x < x1; x++) Over(ref row[x], Texel(texels, texture.Width, texture.Height, u0 + x * du, v0 + y * dv) * color);
                });
                continue;
            }
            Vector2 origin = new(area.X, area.Y), size = new(texture.Width, texture.Height), half = new(.5f, .5f); var p = (Vector2[])[corner.P0 - origin, corner.P1 - origin, corner.P2 - origin, corner.P3 - origin]; var t = Places(q);
            static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
            float first = Cross(p[1] - p[0], p[2] - p[0]), second = Cross(p[2] - p[0], p[3] - p[0]);
            Rows(y =>
            {
                var row = px.AsSpan(y * area.Width, area.Width); var texels = texture.Mip(0);
                for (int x = x0; x < x1; x++)
                {
                    var at = new Vector2(x + .5f, y + .5f) - p[0]; Vector2 place;
                    // The two triangles share the line from the first corner to the third; a centre on it is the first one's.
                    if (first != 0 && Within(at, p[1] - p[0], p[2] - p[0], first, out float i, out float j)) place = t[0] + (t[1] - t[0]) * i + (t[2] - t[0]) * j;
                    else if (second != 0 && Within(at, p[2] - p[0], p[3] - p[0], second, out i, out j)) place = t[0] + (t[2] - t[0]) * i + (t[3] - t[0]) * j;
                    else continue;
                    place = place * size - half; Over(ref row[x], plain ? color : Texel(texels, texture.Width, texture.Height, place.X, place.Y) * color);
                }
            });
            static bool Within(Vector2 at, Vector2 a, Vector2 b, float area, out float i, out float j) { i = Cross(at, b) / area; j = Cross(a, at) / area; return i >= 0 && j >= 0 && i + j <= 1; }
        }
        return px;
    }
    private static Vector4 Texel(ReadOnlySpan<byte> px, int w, int h, float u, float v)
    {
        u = Math.Clamp(u, 0, w - 1); v = Math.Clamp(v, 0, h - 1); int a = (int)u, b = (int)v; float fu = u - a, fv = v - b; if (fu < .002f) fu = 0; else if (fu > .998f) { fu = 0; a++; } if (fv < .002f) fv = 0; else if (fv > .998f) { fv = 0; b++; }
        static Vector4 At(ReadOnlySpan<byte> px, int i) => new Vector4(px[i], px[i + 1], px[i + 2], px[i + 3]) / 255;
        int o = (b * w + a) * 4; if (fu == 0 && fv == 0) return At(px, o);
        int right = a + 1 < w ? 4 : 0, down = b + 1 < h ? w * 4 : 0;
        return Vector4.Lerp(Vector4.Lerp(At(px, o), At(px, o + right), fu), Vector4.Lerp(At(px, o + down), At(px, o + down + right), fu), fv);
    }

    private static void Tint(Vector4[] px, double[] f)
    {
        var red = new Vector3((float)f[1], (float)f[2], (float)f[3]); var green = new Vector3((float)f[4], (float)f[5], (float)f[6]); var blue = new Vector3((float)f[7], (float)f[8], (float)f[9]); float add = (float)f[10], alpha = (float)f[11];
        Parallel.For(0, (px.Length + 16383) / 16384, n =>
        {
            foreach (ref var c in px.AsSpan(n * 16384, Math.Min(16384, px.Length - n * 16384)))
            {
                if (c.W <= 0) continue;
                var v = new Vector3(c.X, c.Y, c.Z); float more = add * c.W; v = Vector3.Clamp(new Vector3(Vector3.Dot(red, v), Vector3.Dot(green, v), Vector3.Dot(blue, v)) + new Vector3(more), Vector3.Zero, new Vector3(c.W));
                c = new Vector4(v, c.W) * alpha;
            }
        });
    }

    // Gaussian, clear beyond the edges; from a deviation of 4 three box blurs, which take the same time for any size.
    private static Vector4[] Smooth(Vector4[] px, int w, int h, double across, double down)
    {
        if (across >= .05) Lines(h, w, 1, w, across); if (down >= .05) Lines(w, h, w, 1, down); return px;
        void Lines(int count, int n, int step, int next, double sigma)
        {
            var kernel = Array.Empty<float>(); int[] boxes = [];
            if (sigma < 4)
            {
                int m = (int)Math.Ceiling(3 * sigma); kernel = new float[2 * m + 1]; double sum = 0;
                for (int k = -m; k <= m; k++) sum += Math.Exp(-k * k / (2 * sigma * sigma));
                for (int k = -m; k <= m; k++) kernel[k + m] = (float)(Math.Exp(-k * k / (2 * sigma * sigma)) / sum);
            }
            else
            {
                int low = (int)Math.Sqrt(4 * sigma * sigma + 1); if (low % 2 == 0) low--;
                int lows = (int)Math.Round((12 * sigma * sigma - 3.0 * low * low - 12 * low - 9) / (-4.0 * low - 4)); boxes = [.. Enumerable.Range(0, 3).Select(k => k < lows ? low : low + 2)];
            }
            // Sixteen lines at a time: beside each other in memory when they go down.
            const int wide = 16;
            Parallel.For(0, (count + wide - 1) / wide, () => (new Vector4[n * wide], new Vector4[n * wide]), (part, _, buffers) =>
            {
                var (from, to) = buffers; int begin = part * wide, lines = Math.Min(wide, count - begin); bool any = false;
                for (int i = 0; i < n; i++) for (int k = 0; k < lines; k++) { var c = px[(begin + k) * next + i * step]; from[i * wide + k] = c; any |= c.W > 0; }
                if (!any) return buffers;
                if (kernel.Length > 0)
                {
                    int m = kernel.Length / 2;
                    for (int i = 0; i < n; i++)
                    {
                        var o = to.AsSpan(i * wide, lines); o.Clear();
                        for (int j = Math.Max(0, i - m), end = Math.Min(n - 1, i + m); j <= end; j++) { float q = kernel[j - i + m]; var v = from.AsSpan(j * wide, lines); for (int k = 0; k < o.Length; k++) o[k] += v[k] * q; }
                    }
                    (from, to) = (to, from);
                }
                Span<Vector4> sums = stackalloc Vector4[wide];
                foreach (int size in boxes)
                {
                    int m = size / 2; float q = 1f / size; sums.Clear();
                    for (int i = 0; i < Math.Min(m, n); i++) for (int k = 0; k < lines; k++) sums[k] += from[i * wide + k];
                    for (int i = 0; i < n; i++)
                        for (int k = 0; k < lines; k++)
                        {
                            if (i + m < n) sums[k] += from[(i + m) * wide + k];
                            to[i * wide + k] = Vector4.Max(sums[k] * q, Vector4.Zero);
                            if (i - m >= 0) sums[k] -= from[(i - m) * wide + k];
                        }
                    (from, to) = (to, from);
                }
                for (int i = 0; i < n; i++) for (int k = 0; k < lines; k++) px[(begin + k) * next + i * step] = from[i * wide + k];
                return buffers;
            }, _ => { });
        }
    }
}
