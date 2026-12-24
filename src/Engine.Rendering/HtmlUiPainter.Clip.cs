using System.Numerics;
using System.Runtime.InteropServices;

namespace Engine.Rendering;

// Boxes that clip with round corners. The parts of a quad in a corner get textures of their own, with the corner cut out of them;
// the rest is drawn as it is.
public sealed partial class HtmlUiPainter
{
    private sealed partial class Sink
    {
        /// <summary>The round boxes that clip the item, in the pixels it is laid out in: x, y, right, bottom and the radii.</summary>
        public Vector4[] Rounds = [];
        public Vector2[] Radii = [];
        public Func<string, Func<Texture2DAsset>, Texture2DAsset> Cached = null!;

        public void Round(double[]? clip, double scale)
        {
            int n = clip is null ? 0 : (clip.Length - 4) / 6;
            Rounds = n == 0 ? [] : new Vector4[n]; Radii = n == 0 ? [] : new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var c = clip.AsSpan(4 + i * 6, 6);
                Rounds[i] = new((float)(c[0] * scale), (float)(c[1] * scale), (float)((c[0] + c[2]) * scale), (float)((c[1] + c[3]) * scale));
                Radii[i] = new((float)(c[4] * scale), (float)(c[5] * scale));
            }
        }

        public void AddPanel(UiBounds r, Vector4 color, UiBounds? clip) => AddImage(UiCanvas.White, r, color, null, clip);
        public void AddImage(Texture2DAsset texture, UiBounds r, Vector4? color, Vector4? uv, UiBounds? clip)
        {
            if (Rounds.Length == 0) { Put(texture, r, color, uv, clip); return; }
            float x0 = r.X, y0 = r.Y, x1 = r.X + r.Width, y1 = r.Y + r.Height;
            if (clip is { } c) { x0 = Math.Max(x0, c.X); y0 = Math.Max(y0, c.Y); x1 = Math.Min(x1, c.X + c.Width); y1 = Math.Min(y1, c.Y + c.Height); }
            if (!Transformed) { x0 = Math.Max(x0, 0); y0 = Math.Max(y0, 0); x1 = Math.Min(x1, Width); y1 = Math.Min(y1, Height); }
            if (x1 <= x0 || y1 <= y0) return;
            List<(int X0, int Y0, int X1, int Y1)> corners = [];
            for (int i = 0; i < Rounds.Length; i++)
            {
                var b = Rounds[i];
                int left = (int)Math.Floor(b.X), top = (int)Math.Floor(b.Y), right = (int)Math.Ceiling(b.Z), bottom = (int)Math.Ceiling(b.W);
                int innerLeft = (int)Math.Ceiling(b.X + Radii[i].X), innerRight = (int)Math.Floor(b.Z - Radii[i].X), innerTop = (int)Math.Ceiling(b.Y + Radii[i].Y), innerBottom = (int)Math.Floor(b.W - Radii[i].Y);
                // (Of a tilted item every quad is cut at the same places: a vertex on the side of the next one would leave a gap of a pixel.)
                if (innerRight < innerLeft) innerLeft = innerRight = (left + right) / 2;
                if (innerBottom < innerTop) innerTop = innerBottom = (top + bottom) / 2;
                Corner(left, top, innerLeft, innerTop); Corner(innerRight, top, right, innerTop);
                Corner(left, innerBottom, innerLeft, bottom); Corner(innerRight, innerBottom, right, bottom);
            }
            void Corner(int a, int b, int c, int d)
            {
                for (int y = b; y < d; y += MaximumSide)
                    for (int x = a; x < c; x += MaximumSide)
                    {
                        var part = (X0: x, Y0: y, X1: Math.Min(c, x + MaximumSide), Y1: Math.Min(d, y + MaximumSide));
                        if (Tilted || part.X0 < x1 && part.X1 > x0 && part.Y0 < y1 && part.Y1 > y0) corners.Add(part);
                    }
            }
            if (corners.Count == 0) { Put(texture, r, color, uv, clip); return; }
            var xs = Cuts(x0, x1, corners.SelectMany(p => (int[])[p.X0, p.X1])); var ys = Cuts(y0, y1, corners.SelectMany(p => (int[])[p.Y0, p.Y1]));
            List<(UiBounds Area, int Corner)> pieces = [];
            for (int j = 0; j + 1 < ys.Length; j++)
            {
                float from = x0;
                for (int i = 0; i + 1 < xs.Length; i++)
                {
                    float mx = (xs[i] + xs[i + 1]) / 2, my = (ys[j] + ys[j + 1]) / 2;
                    int k = corners.FindIndex(p => mx > p.X0 && mx < p.X1 && my > p.Y0 && my < p.Y1);
                    if (k >= 0)
                    {
                        if (xs[i] > from) pieces.Add((new(from, ys[j], xs[i] - from, ys[j + 1] - ys[j]), -1));
                        pieces.Add((new(xs[i], ys[j], xs[i + 1] - xs[i], ys[j + 1] - ys[j]), k)); from = xs[i + 1];
                    }
                    else if (Tilted) { pieces.Add((new(from, ys[j], xs[i + 1] - from, ys[j + 1] - ys[j]), -1)); from = xs[i + 1]; }
                }
                if (x1 > from) pieces.Add((new(from, ys[j], x1 - from, ys[j + 1] - ys[j]), -1));
            }
            // The caller counted one quad.
            if (pieces.Count > 1 && !room(pieces.Count - 1)) return;
            foreach (var (area, k) in pieces)
            {
                if (k < 0) { Put(texture, r, color, uv, area); continue; }
                var p = corners[k]; bool plain = ReferenceEquals(texture, UiCanvas.White); var t = uv ?? new(0, 0, 1, 1);
                string key = "k" + (plain ? "" : texture.ContentSha256 + Key(r.X - p.X0, r.Y - p.Y0, r.Width, r.Height, t.X, t.Y, t.Z, t.W)) + Key(p.X1 - p.X0, p.Y1 - p.Y0);
                for (int i = 0; i < Rounds.Length; i++) key += Key(Rounds[i].X - p.X0, Rounds[i].Y - p.Y0, Rounds[i].Z - p.X0, Rounds[i].W - p.Y0, Radii[i].X, Radii[i].Y);
                Put(Cached(key, () => Cut(texture, r, t, p.X0, p.Y0, p.X1 - p.X0, p.Y1 - p.Y0)), new(p.X0, p.Y0, p.X1 - p.X0, p.Y1 - p.Y0), color, null, area);
            }
        }
        private static float[] Cuts(float from, float to, IEnumerable<int> at) => [from, .. at.Distinct().Where(v => v > from && v < to).Order(), to];

        // The texture as it is drawn at r, in the pixels x..x + w and y..y + h, without what is outside the round boxes.
        private Texture2DAsset Cut(Texture2DAsset texture, UiBounds r, Vector4 uv, int x, int y, int w, int h)
        {
            var source = texture.Rgba; int tw = texture.Width, th = texture.Height; bool srgb = texture.ColorSpace == TextureColorSpace.Srgb; var px = new byte[w * h * 4];
            Span<int> at = stackalloc int[4]; Span<float> part = stackalloc float[4];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    float cx = x + i + .5f, cy = y + j + .5f; double inside = 1;
                    for (int k = 0; k < Rounds.Length && inside > 0; k++) inside *= Covered(cx, cy, Rounds[k], Radii[k]);
                    if (inside <= 0) continue;
                    // As the GPU's linear filter.
                    double u = Math.Clamp((uv.X + (uv.Z - uv.X) * ((cx - r.X) / r.Width)) * tw - .5, 0, tw - 1), v = Math.Clamp((uv.Y + (uv.W - uv.Y) * ((cy - r.Y) / r.Height)) * th - .5, 0, th - 1);
                    if (Math.Abs(u - Math.Round(u)) < .002) u = Math.Round(u); if (Math.Abs(v - Math.Round(v)) < .002) v = Math.Round(v);
                    int u0 = (int)u, v0 = (int)v, u1 = Math.Min(u0 + 1, tw - 1), v1 = Math.Min(v0 + 1, th - 1); float fu = (float)(u - u0), fv = (float)(v - v0); var o = px.AsSpan((j * w + i) * 4, 4);
                    if (fu == 0 && fv == 0) source.AsSpan((v0 * tw + u0) * 4, 4).CopyTo(o);
                    else
                    {
                        (at[0], at[1], at[2], at[3]) = ((v0 * tw + u0) * 4, (v0 * tw + u1) * 4, (v1 * tw + u0) * 4, (v1 * tw + u1) * 4);
                        (part[0], part[1], part[2], part[3]) = ((1 - fu) * (1 - fv), fu * (1 - fv), (1 - fu) * fv, fu * fv);
                        for (int c = 0; c < 4; c++)
                        {
                            float sum = 0; bool light = srgb && c < 3;
                            for (int q = 0; q < 4; q++) sum += part[q] * (light ? Lin(source[at[q] + c]) : source[at[q] + c]);
                            o[c] = (byte)Math.Clamp((light ? 255 * (sum <= .0031308f ? sum * 12.92f : 1.055f * MathF.Pow(sum, 1 / 2.4f) - .055f) : sum) + .5f, 0, 255);
                        }
                    }
                    o[3] = (byte)Math.Round(o[3] * inside);
                }
            return new Texture2DAsset(w, h, px, texture.ColorSpace, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
        }

        // How much of the pixel around (x, y) the corners of a round box leave (its straight sides are the item's clip).
        private static double Covered(double x, double y, Vector4 b, Vector2 r)
        {
            double u = Math.Max(b.X + r.X - x, x - b.Z + r.X), v = Math.Max(b.Y + r.Y - y, y - b.W + r.Y);
            if (u <= 0 || v <= 0) return 1;
            double f = Math.Sqrt(u * u / (r.X * r.X) + v * v / (r.Y * r.Y)); if (f < .25) return 1;
            double slope = Math.Sqrt(u * u / Math.Pow(r.X, 4) + v * v / Math.Pow(r.Y, 4)) / f; // of f, per pixel
            return Math.Clamp((1 - f) / slope + .5, 0, 1);
        }

        // The sides of a clip in another space as lines (x, y and offset: inside where x * px + y * py + offset >= 0), the round corners as short ones.
        private static Vector3[] Sides(double[] c, double scale)
        {
            List<Vector3> all = [new(1, 0, -(float)c[0]), new(0, 1, -(float)c[1]), new(-1, 0, (float)(c[0] + c[2])), new(0, -1, (float)(c[1] + c[3]))];
            for (int k = 10; k + 5 < c.Length; k += 6)
            {
                double rx = c[k + 4], ry = c[k + 5], midX = c[k] + c[k + 2] / 2, midY = c[k + 1] + c[k + 3] / 2, w = c[k + 2] / 2 - rx, h = c[k + 3] / 2 - ry;
                int n = Math.Clamp((int)Math.Ceiling(Math.Sqrt(Math.Max(rx, ry) * scale)), 3, 16);
                for (int corner = 0; corner < 4; corner++)
                    for (int i = 0; i < n; i++)
                    {
                        double sx = corner is 0 or 3 ? 1 : -1, sy = corner < 2 ? 1 : -1, a = Math.PI / 2 * i / n, b = Math.PI / 2 * (i + 1) / n;
                        double ax = midX + sx * (w + rx * Math.Cos(a)), ay = midY + sy * (h + ry * Math.Sin(a)), bx = midX + sx * (w + rx * Math.Cos(b)), by = midY + sy * (h + ry * Math.Sin(b));
                        double nx = by - ay, ny = ax - bx; if (nx * sx > 0 || ny * sy > 0) (nx, ny) = (-nx, -ny);
                        double length = Math.Sqrt(nx * nx + ny * ny); nx /= length; ny /= length;
                        all.Add(new((float)nx, (float)ny, (float)-(nx * ax + ny * ay)));
                    }
            }
            return CollectionsMarshal.AsSpan(all).ToArray();
        }
    }
}
