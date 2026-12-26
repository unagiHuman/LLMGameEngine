using System.Globalization;
using System.Numerics;

namespace Engine.Rendering;

// CSS shadows and <img>. Their textures are made on the CPU at the size they are drawn, and kept like the text's.
public sealed partial class HtmlUiPainter
{
    private const int MaximumSide = 1024; // of one UI texture
    private readonly Dictionary<int, (int Width, int Height, byte[] Rgba)> images = [];
    private readonly HashSet<int> films = []; // images that change every few frames: the GPU scales them

    /// <summary>The pixels of an image of the page (RGBA8 sRGB, not premultiplied, top row first), or null to let go of it.</summary>
    public void SetImage(int image, int width, int height, byte[]? rgba, bool film = false)
    {
        // Its textures too: a drawing that changes every frame has a new number each time.
        string made = "i" + Key(image) + "|"; foreach (var key in textures.Keys.Where(k => k.StartsWith(made, StringComparison.Ordinal)).ToList()) textures.Remove(key);
        if (rgba is null) { images.Remove(image); films.Remove(image); return; }
        if (width < 1 || height < 1 || rgba.LongLength != (long)width * height * 4) throw new RenderContractException("UI_IMAGE");
        images[image] = (width, height, rgba); if (film) films.Add(image); else films.Remove(image);
    }

    private static string Key(params ReadOnlySpan<double> v)
    {
        var s = new System.Text.StringBuilder();
        foreach (double x in v) s.Append('|').Append(x.ToString("R", CultureInfo.InvariantCulture));
        return s.ToString();
    }

    private static Texture2DAsset White(int w, int h, float[] alpha)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < alpha.Length; i++) { px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = 255; px[i * 4 + 3] = (byte)Math.Round(255 * Math.Clamp(alpha[i], 0, 1)); }
        return new Texture2DAsset(w, h, px, TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
    }

    // A box's shadow is constant along the straight middle of each side: the texture leaves that part out (three equal
    // texels stand for it), so its size depends on the blur and the corners, not on the box.
    private void Shadow(Sink canvas, HtmlDrawItem e, UiBounds box, double scale, UiBounds? clip, Func<int, bool> room)
    {
        double alpha = Math.Clamp(e.Colors[0][3], 0, 1);
        int left = (int)Math.Round(box.X), top = (int)Math.Round(box.Y), width = (int)Math.Round(box.X + box.Width) - left, height = (int)Math.Round(box.Y + box.Height) - top;
        if (alpha <= 0 || width <= 0 || height <= 0) return;
        double sigma = e.Blur * scale / 2, spread = e.Spread * scale, dx = Math.Round(e.OffsetX * scale), dy = Math.Round(e.OffsetY * scale), radius = Math.Min(e.Radius * scale, Math.Min(width, height) / 2.0);
        double[] own = e.Radii.Length > 0 ? Fitted(e.Radii, width, height, scale) : []; if (own.Length > 0) radius = own.Max(); // corners that differ
        // Very large blurs are made at a part of the size.
        double step = 1; Axis x, y;
        while (true)
        {
            x = Axis.Of(width / step, dx / step, sigma / step, spread / step, radius / step, e.Inset);
            y = Axis.Of(height / step, dy / step, sigma / step, spread / step, radius / step, e.Inset);
            if (x.Texels <= MaximumSide && y.Texels <= MaximumSide) break;
            step *= 2;
        }
        double sr = Grown(radius / step, (e.Inset ? -spread : spread) / step);
        string key = "s" + (e.Inset ? "i" : "o") + Key(x.Size, y.Size, x.From, y.From, x.Texels, y.Texels, x.A0, x.A1, y.A0, y.A1, sigma / step, radius / step, sr) + Key(own);
        var texture = Cached(key, () =>
        {
            // The edges repeat in the blur: an inset shadow needs what is around its box.
            int w = x.Texels, h = y.Texels, pad = e.Inset ? (int)Math.Ceiling(3 * sigma / step) + 1 : 0, pw = w + 2 * pad, ph = h + 2 * pad; var shape = new float[pw * ph]; double[] at = [.. own.Select(v => v / step)], cast = [.. at.Select(v => Grown(v, (e.Inset ? -spread : spread) / step))];
            for (int j = 0; j < ph; j++) for (int i = 0; i < pw; i++) shape[j * pw + i] = own.Length > 0 ? (float)Inside(i - pad + x.From + .5, j - pad + y.From + .5, x.A0, y.A0, x.A1, y.A1, cast.AsSpan()) : Inside(i - pad + x.From + .5, j - pad + y.From + .5, x.A0, y.A0, x.A1, y.A1, sr);
            Blur(shape, pw, ph, sigma / step); var all = shape; if (pad > 0) { shape = new float[w * h]; for (int j = 0; j < h; j++) all.AsSpan((j + pad) * pw + pad, w).CopyTo(shape.AsSpan(j * w, w)); }
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    float inside = own.Length > 0 ? (float)Inside(i + x.From + .5, j + y.From + .5, 0, 0, x.Size, y.Size, at.AsSpan()) : Inside(i + x.From + .5, j + y.From + .5, 0, 0, x.Size, y.Size, radius / step);
                    double a = e.Inset ? (1 - shape[j * w + i]) * inside : shape[j * w + i] * (1 - inside);
                    shape[j * w + i] = (float)a;
                }
            return White(w, h, shape);
        });
        var color = Color(e.Colors[0]);
        foreach (var v in y.Parts(height, step))
            foreach (var u in x.Parts(width, step))
            {
                // Nothing of an outer shadow shows in the middle of its box.
                if (u.Middle && v.Middle && !e.Inset) continue;
                float x0 = (float)u.D0, y0 = (float)v.D0, x1 = (float)u.D1, y1 = (float)v.D1;
                if (x1 <= x0 || y1 <= y0) continue;
                if (!room(1)) return;
                canvas.AddImage(texture, new(left + x0, top + y0, x1 - x0, y1 - y0), color,
                    new((float)(u.S0 / x.Texels), (float)(v.S0 / y.Texels), (float)(u.S1 / x.Texels), (float)(v.S1 / y.Texels)), clip);
            }
    }

    // One axis of the shadow's texture, in texels from the box's edge: the box (Size, without the part left out), the
    // shadow's shape (A0..A1), the texture's first texel (From) and size, and where the constant part is (Cut, -1: none).
    private readonly record struct Axis(double Size, double A0, double A1, int From, int Texels, int Cut)
    {
        public static Axis Of(double size, double offset, double sigma, double spread, double radius, bool inset)
        {
            double grow = inset ? -spread : spread, reach = Math.Ceiling(3 * sigma) + 1, corner = radius + Math.Abs(spread);
            int near = (int)Math.Ceiling(Math.Max(radius, offset - grow + corner + reach)) + 1, far = (int)Math.Ceiling(Math.Max(radius, -offset - grow + corner + reach)) + 1;
            near = Math.Max(near, 1); far = Math.Max(far, 1);
            double kept = Math.Min(size, near + far + 3); int cut = kept < size ? near : -1;
            // The left out part is a whole number of texels where the texture is at full size.
            double a0 = offset - grow, a1 = kept + offset + grow;
            int from = inset ? 0 : (int)Math.Floor(Math.Min(0, a0 - reach)), to = inset ? (int)Math.Ceiling(kept) : (int)Math.Ceiling(Math.Max(kept, a1 + reach));
            return new(kept, a0, a1, from, Math.Max(1, to - from), cut);
        }
        // Destination (pixels from the box's edge) and source (texels) of the parts.
        public IEnumerable<(double D0, double D1, double S0, double S1, bool Middle)> Parts(double full, double step)
        {
            double end = From + Texels, more = full - Size * step;
            if (Cut < 0) { yield return (From * step, end * step, 0, Texels, false); yield break; }
            yield return (From * step, Cut * step, 0, Cut - From, false);
            yield return (Cut * step, (Cut + 3) * step + more, Cut - From + 1, Cut - From + 2, true);
            yield return ((Cut + 3) * step + more, end * step + more, Cut - From + 3, Texels, false);
        }
    }

    // CSS: a corner that is sharp stays sharp, and a small one grows by less than the spread.
    private static double Grown(double radius, double spread)
    {
        if (radius <= 0) return 0;
        if (spread <= 0) return Math.Max(0, radius + spread);
        double k = radius < spread ? 1 + Math.Pow(radius / spread - 1, 3) : 1;
        return radius + spread * k;
    }

    // How much of the pixel around (x, y) a rounded rectangle covers.
    private static float Inside(double x, double y, double x0, double y0, double x1, double y1, double r)
    {
        if (x1 <= x0 || y1 <= y0) return 0;
        r = Math.Min(r, Math.Min(x1 - x0, y1 - y0) / 2);
        double cx = Math.Max(x0 + r - x, x - (x1 - r)), cy = Math.Max(y0 + r - y, y - (y1 - r));
        if (cx > 0 && cy > 0 && r > 0) return (float)Math.Clamp(r - Math.Sqrt(cx * cx + cy * cy) + .5, 0, 1);
        return (float)(Math.Clamp(Math.Min(x + .5, x1) - Math.Max(x - .5, x0), 0, 1) * Math.Clamp(Math.Min(y + .5, y1) - Math.Max(y - .5, y0), 0, 1));
    }

    // Gaussian; from a deviation of 8 three box blurs, which take the same time for any size. Values beyond the edges repeat.
    private static void Blur(float[] a, int w, int h, double sigma)
    {
        if (sigma < 0.05) return;
        double[] kernel = [];
        int[] boxes = [];
        if (sigma < 8)
        {
            int n = (int)Math.Ceiling(3 * sigma); kernel = new double[2 * n + 1]; double sum = 0;
            for (int k = -n; k <= n; k++) sum += kernel[k + n] = Math.Exp(-k * k / (2 * sigma * sigma));
            for (int k = 0; k < kernel.Length; k++) kernel[k] /= sum;
        }
        else
        {
            // Odd widths whose variances add up to sigma squared.
            int low = (int)Math.Sqrt(4 * sigma * sigma + 1); if (low % 2 == 0) low--;
            int lows = (int)Math.Round((12 * sigma * sigma - 3.0 * low * low - 12 * low - 9) / (-4.0 * low - 4));
            boxes = [.. Enumerable.Range(0, 3).Select(k => k < lows ? low : low + 2)];
        }
        var from = new float[Math.Max(w, h)]; var to = new float[Math.Max(w, h)];
        void Line(int start, int stride, int n)
        {
            for (int i = 0; i < n; i++) from[i] = a[start + i * stride];
            if (kernel.Length > 0)
            {
                int m = kernel.Length / 2;
                for (int i = 0; i < n; i++) { double v = 0; for (int k = -m; k <= m; k++) v += kernel[k + m] * from[Math.Clamp(i + k, 0, n - 1)]; to[i] = (float)v; }
                (from, to) = (to, from);
            }
            foreach (int size in boxes)
            {
                int m = size / 2; double sum = 0;
                for (int k = -m; k <= m; k++) sum += from[Math.Clamp(k, 0, n - 1)];
                for (int i = 0; i < n; i++) { to[i] = (float)(sum / size); sum += from[Math.Min(i + m + 1, n - 1)] - from[Math.Max(i - m, 0)]; }
                (from, to) = (to, from);
            }
            for (int i = 0; i < n; i++) a[start + i * stride] = from[i];
        }
        for (int j = 0; j < h; j++) Line(j * w, 1, w);
        for (int i = 0; i < w; i++) Line(i, w, h);
    }

    private void TextShadow(Sink canvas, HtmlDrawItem e, UiBounds r, double scale, UiBounds? clip, Func<int, bool> room)
    {
        double alpha = Math.Clamp(e.Colors[0][3], 0, 1), px = e.FontSize * scale, sigma = e.Blur * scale / 2;
        if (alpha <= 0 || string.IsNullOrWhiteSpace(e.Text) || !room(1)) return;
        int pad = (int)Math.Ceiling(3 * sigma), around = text.PaddingOf(e.Font, px);
        var tex = Cached("b" + Key(e.FontWeight, px, sigma) + Spacing(e, scale) + "|" + e.Text, () =>
        {
            var glyphs = text.Cook(e.Text, px, e.FontWeight, e.LetterSpacing * scale, e.Font); var source = glyphs.Rgba;
            int w = Math.Min(MaximumSide, glyphs.Width + 2 * pad), h = Math.Min(MaximumSide, glyphs.Height + 2 * pad); var a = new float[w * h];
            for (int y = 0; y < glyphs.Height && y + pad < h; y++) for (int x = 0; x < glyphs.Width && x + pad < w; x++) a[(y + pad) * w + x + pad] = source[(y * glyphs.Width + x) * 4 + 3] / 255f;
            Blur(a, w, h, sigma);
            return White(w, h, a);
        });
        canvas.AddImage(tex, new((float)Math.Round(r.X) - around - pad, (float)Math.Round(r.Y) - around - pad, tex.Width, tex.Height), Color(e.Colors[0]), null, clip);
    }

    // The image at the size it is drawn, in pieces of at most one UI texture.
    private void Image(Sink canvas, HtmlDrawItem e, UiBounds r, double scale, UiBounds? clip, Func<int, bool> room)
    {
        if (!images.TryGetValue(e.Image, out var image)) return;
        int left = (int)Math.Round(r.X), top = (int)Math.Round(r.Y), width = (int)Math.Round(r.X + r.Width) - left, height = (int)Math.Round(r.Y + r.Height) - top;
        if (width <= 0 || height <= 0) return;
        double radius = Math.Min(e.Radius * scale, Math.Min(width, height) / 2.0); var s = e.Source;
        var view = new UiBounds(0, 0, canvas.Width, canvas.Height);
        if (films.Contains(e.Image) && radius <= 0 && !canvas.Tilted && s[2] <= 2 * width && s[3] <= 2 * height) { Film(canvas, e, image, left, top, width, height, clip, room); return; }
        for (int ty = 0; ty < height; ty += MaximumSide)
            for (int tx = 0; tx < width; tx += MaximumSide)
            {
                int w = Math.Min(MaximumSide, width - tx), h = Math.Min(MaximumSide, height - ty), px = tx, py = ty;
                if (!canvas.Transformed && (left + tx >= view.Width || top + ty >= view.Height || left + tx + w <= 0 || top + ty + h <= 0)) continue;
                if (!room(1)) return;
                var tex = Cached("i" + Key(e.Image, width, height, tx, ty, s[0], s[1], s[2], s[3], radius) + (canvas.Tilted ? "~" : ""), () => Resample(image, s, width, height, px, py, w, h, radius, canvas.Tilted));
                canvas.AddImage(tex, new(left + tx, top + ty, w, h), new(1, 1, 1, (float)Math.Clamp(e.Opacity, 0, 1)), null, clip);
            }
    }

    // The picture of a film in pieces of its own pixels, each with its neighbours' next pixels around it for the linear filter.
    private void Film(Sink canvas, HtmlDrawItem e, (int Width, int Height, byte[] Rgba) image, int left, int top, int width, int height, UiBounds? clip, Func<int, bool> room)
    {
        const int Side = MaximumSide - 2; var s = e.Source; double x1 = Math.Min(image.Width, s[0] + s[2]), y1 = Math.Min(image.Height, s[1] + s[3]);
        for (double y = Math.Max(0, s[1]); y < y1; y = Math.Floor(y) + Side)
            for (double x = Math.Max(0, s[0]); x < x1; x = Math.Floor(x) + Side)
            {
                if (!room(1)) return;
                double right = Math.Min(x1, Math.Floor(x) + Side), bottom = Math.Min(y1, Math.Floor(y) + Side);
                int a = Math.Max(0, (int)Math.Floor(x) - 1), b = Math.Max(0, (int)Math.Floor(y) - 1), w = Math.Min(image.Width, (int)Math.Ceiling(right) + 1) - a, h = Math.Min(image.Height, (int)Math.Ceiling(bottom) + 1) - b;
                var texture = Cached("i" + Key(e.Image, a, b, w, h) + "f", () =>
                {
                    var px = new byte[w * h * 4]; for (int j = 0; j < h; j++) image.Rgba.AsSpan(((b + j) * image.Width + a) * 4, w * 4).CopyTo(px.AsSpan(j * w * 4));
                    return Texture2DAsset.Passing(w, h, px, TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
                });
                float X(double v) => (float)(left + (v - s[0]) / s[2] * width); float Y(double v) => (float)(top + (v - s[1]) / s[3] * height);
                canvas.AddImage(texture, new(X(x), Y(y), X(right) - X(x), Y(bottom) - Y(y)), new(1, 1, 1, (float)Math.Clamp(e.Opacity, 0, 1)),
                    new((float)((x - a) / w), (float)((y - b) / h), (float)((right - a) / w), (float)((bottom - b) / h)), clip);
            }
    }

    // A background in tiles: one tile at the size it is drawn, then the part of the box that each texture covers.
    private void Pattern(Sink canvas, HtmlDrawItem e, UiBounds r, double scale, UiBounds? clip, Func<int, bool> room)
    {
        bool gradient = e.Stops.Length > 0; var image = (Width: 0, Height: 0, Rgba: Array.Empty<byte>());
        if (!gradient && !images.TryGetValue(e.Image, out image)) return;
        int left = (int)Math.Round(r.X), top = (int)Math.Round(r.Y), width = (int)Math.Round(r.X + r.Width) - left, height = (int)Math.Round(r.Y + r.Height) - top;
        if (width <= 0 || height <= 0) return;
        double x0 = e.Tile[0] * scale, y0 = e.Tile[1] * scale, stepX = e.Tile[4] * scale, stepY = e.Tile[5] * scale, radius = Math.Min(e.Radius * scale, Math.Min(width, height) / 2.0);
        // Whole pixels, so that the edges of a tile are as sharp as those of the image. A tile larger than the box is only as fine as needed.
        int tw = Math.Max(1, (int)Math.Round(e.Tile[2] * scale)), th = Math.Max(1, (int)Math.Round(e.Tile[3] * scale));
        double kx = Math.Max(1, tw / 4096.0), ky = Math.Max(1, th / 4096.0); int mw = (int)(tw / kx), mh = (int)(th / ky);
        byte[]? tile = null;
        byte[] Tile()
        {
            if (!gradient) return Resample(image, [0, 0, image.Width, image.Height], mw, mh, 0, 0, mw, mh, 0, false).Rgba.ToArray();
            if (e.Shape.Length > 0)
            {
                var shaped = new byte[mw * mh * 4]; double sx = e.Tile[2] / mw, sy = e.Tile[3] / mh;
                Parallel.For(0, mh, j => { for (int i = 0; i < mw; i++) GradientAt(e.Stops, GradientPlace(e.Shape, e.Stops, (i + .5) * sx, (j + .5) * sy), shaped.AsSpan((j * mw + i) * 4, 4)); });
                return shaped;
            }
            var px = new byte[mw * mh * 4]; int n = e.Horizontal ? mw : mh; var line = new byte[n * 4];
            for (int i = 0; i < n; i++) GradientAt(e.Stops, (i + .5) / n, line.AsSpan(i * 4, 4));
            for (int j = 0; j < mh; j++) { if (e.Horizontal) line.CopyTo(px, j * mw * 4); else for (int i = 0; i < mw; i++) line.AsSpan(j * 4, 4).CopyTo(px.AsSpan((j * mw + i) * 4)); }
            return px;
        }
        // The texel of the tile that each pixel of an axis shows (-1: none). A step within half a pixel of the tile's size leaves no line between.
        static int[] Map(int from, int count, double first, double step, int size, double k)
        {
            var map = new int[count]; if (step > 0 && Math.Abs(step - size) < .51) size = (int)Math.Ceiling(step);
            for (int i = 0; i < count; i++) { double at = from + i + .5 - first; if (step > 0) at -= Math.Floor(at / step) * step; map[i] = at < 0 || at >= size ? -1 : (int)(at / k); }
            return map;
        }
        string key = "p" + Key(e.Image, width, height, x0, y0, tw, th, stepX, stepY, radius) + (gradient ? GradientKey(e.Horizontal, e.Stops) + Key(e.Shape) : "") + (canvas.Tilted ? "~" : "");
        for (int ty = 0; ty < height; ty += MaximumSide)
            for (int tx = 0; tx < width; tx += MaximumSide)
            {
                int w = Math.Min(MaximumSide, width - tx), h = Math.Min(MaximumSide, height - ty), ox = tx, oy = ty;
                if (!canvas.Transformed && (left + tx >= canvas.Width || top + ty >= canvas.Height || left + tx + w <= 0 || top + ty + h <= 0)) continue;
                if (!room(1)) return;
                var texture = Cached(key + Key(tx, ty), () =>
                {
                    var source = tile ??= Tile(); int[] xs = Map(ox, w, x0, stepX, tw, kx), ys = Map(oy, h, y0, stepY, th, ky); var px = new byte[w * h * 4];
                    for (int j = 0; j < h; j++)
                    {
                        if (ys[j] < 0) continue;
                        int row = Math.Min(ys[j], mh - 1) * mw;
                        for (int i = 0; i < w; i++)
                        {
                            if (xs[i] < 0) continue;
                            int o = (j * w + i) * 4, p = (row + Math.Min(xs[i], mw - 1)) * 4;
                            px[o] = source[p]; px[o + 1] = source[p + 1]; px[o + 2] = source[p + 2]; double a = source[p + 3];
                            if (canvas.Tilted && (ox + i == 0 || oy + j == 0 || ox + i == width - 1 || oy + j == height - 1)) a = 0;
                            if (radius > 0) a *= Inside(ox + i + .5, oy + j + .5, 0, 0, width, height, radius);
                            px[o + 3] = (byte)Math.Clamp(a + .5, 0, 255);
                        }
                    }
                    return new Texture2DAsset(w, h, px, TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
                });
                canvas.AddImage(texture, new(left + tx, top + ty, w, h), new(1, 1, 1, (float)Math.Clamp(e.Opacity, 0, 1)), null, clip);
            }
    }

    // A triangle as wide as one drawn pixel covers in the image (at least one image pixel): bilinear when it grows, an
    // average when it shrinks. On premultiplied sRGB values, as browsers scale.
    private static Texture2DAsset Resample((int Width, int Height, byte[] Rgba) image, double[] s, int width, int height, int tx, int ty, int w, int h, double radius, bool soft)
    {
        static (int First, float[] Weight)[] Weights(double from, double size, int full, int start, int count, int limit)
        {
            double k = size / full, reach = Math.Max(1, k);
            int lowest = Math.Clamp((int)Math.Floor(from), 0, limit - 1), highest = Math.Clamp((int)Math.Ceiling(from + size) - 1, lowest, limit - 1);
            var all = new (int, float[])[count];
            for (int i = 0; i < count; i++)
            {
                double centre = from + (start + i + .5) * k - .5; int a = (int)Math.Ceiling(centre - reach), b = (int)Math.Floor(centre + reach);
                int first = Math.Clamp(a, lowest, highest), last = Math.Clamp(b, lowest, highest); var v = new float[last - first + 1]; double sum = 0;
                for (int j = a; j <= b; j++) { double q = Math.Max(0, 1 - Math.Abs(j - centre) / reach); v[Math.Clamp(j, lowest, highest) - first] += (float)q; sum += q; }
                for (int j = 0; j < v.Length; j++) v[j] /= (float)sum;
                all[i] = (first, v);
            }
            return all;
        }
        // As large as it is drawn: the pixels as they are (clear ones as zero, like below).
        if (!soft && radius <= 0 && s[0] == Math.Floor(s[0]) && s[1] == Math.Floor(s[1]) && s[2] == width && s[3] == height && s[0] + width <= image.Width && s[1] + height <= image.Height && s[0] >= 0 && s[1] >= 0)
        {
            var same = new byte[w * h * 4];
            for (int j = 0; j < h; j++)
            {
                var row = image.Rgba.AsSpan((((int)s[1] + ty + j) * image.Width + (int)s[0] + tx) * 4, w * 4); var to = same.AsSpan(j * w * 4, w * 4); row.CopyTo(to);
                for (int i = 3; i < row.Length; i += 4) if (row[i] == 0) to[i - 3] = to[i - 2] = to[i - 1] = 0;
            }
            return new Texture2DAsset(w, h, same, TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
        }
        var xs = Weights(s[0], s[2], width, tx, w, image.Width); var ys = Weights(s[1], s[3], height, ty, h, image.Height);
        int top = ys.Min(v => v.First), rows = ys.Max(v => v.First + v.Weight.Length) - top;
        var across = new float[rows * w * 4]; var src = image.Rgba;
        Parallel.For(0, rows, j =>
        {
            int row = (top + j) * image.Width * 4, o = j * w * 4;
            for (int i = 0; i < w; i++, o += 4)
            {
                var (first, weight) = xs[i]; float r = 0, g = 0, b = 0, a = 0; int p = row + first * 4;
                foreach (float q in weight) { float qa = q * src[p + 3]; r += src[p] * qa; g += src[p + 1] * qa; b += src[p + 2] * qa; a += qa; p += 4; }
                across[o] = r; across[o + 1] = g; across[o + 2] = b; across[o + 3] = a;
            }
        });
        var px = new byte[w * h * 4];
        Parallel.For(0, h, j =>
        {
            var (first, weight) = ys[j]; int o = j * w * 4;
            for (int i = 0; i < w; i++, o += 4)
            {
                float r = 0, g = 0, b = 0, a = 0; int p = ((first - top) * w + i) * 4;
                foreach (float q in weight) { r += q * across[p]; g += q * across[p + 1]; b += q * across[p + 2]; a += q * across[p + 3]; p += w * 4; }
                if (a <= 0) continue;
                px[o] = (byte)Math.Clamp(r / a + .5f, 0, 255); px[o + 1] = (byte)Math.Clamp(g / a + .5f, 0, 255); px[o + 2] = (byte)Math.Clamp(b / a + .5f, 0, 255);
                // The outermost pixels of a turned image are left clear: the filter makes a smooth edge of them.
                if (soft && (tx + i == 0 || ty + j == 0 || tx + i == width - 1 || ty + j == height - 1)) a = 0;
                if (radius > 0) a *= Inside(tx + i + .5, ty + j + .5, 0, 0, width, height, radius);
                px[o + 3] = (byte)Math.Clamp(a + .5f, 0, 255);
            }
        });
        return new Texture2DAsset(w, h, px, TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
    }
}
