using System.Numerics;

namespace Engine.Rendering;

// Borders whose sides or corners differ: the corners are textures with both colours, cut along the line between the outer and the inner corner.
public sealed partial class HtmlUiPainter
{
    // Radii: across and down of each corner from the top left. How much of the pixel around (x, y) the box from (x0, y0) to (x1, y1) covers.
    private static double Inside(double x, double y, double x0, double y0, double x1, double y1, ReadOnlySpan<double> radii)
    {
        double straight = x1 <= x0 || y1 <= y0 ? 0 : Math.Clamp(Math.Min(x + .5, x1) - Math.Max(x - .5, x0), 0, 1) * Math.Clamp(Math.Min(y + .5, y1) - Math.Max(y - .5, y0), 0, 1); if (straight <= 0) return 0;
        for (int k = 0; k < 4; k++)
        {
            double rx = radii[2 * k], ry = radii[2 * k + 1]; if (rx <= 0 || ry <= 0) continue;
            double u = k is 0 or 3 ? x0 + rx - x : x - x1 + rx, v = k < 2 ? y0 + ry - y : y - y1 + ry; if (u <= 0 || v <= 0) continue;
            if (rx == ry) return straight * Math.Clamp(rx - Math.Sqrt(u * u + v * v) + .5, 0, 1);
            double f = Math.Sqrt(u * u / (rx * rx) + v * v / (ry * ry)); if (f < .25) return straight;
            return straight * Math.Clamp((1 - f) * f / Math.Sqrt(u * u / Math.Pow(rx, 4) + v * v / Math.Pow(ry, 4)) + .5, 0, 1);
        }
        return straight;
    }

    // CSS: an ellipse too large for its box makes all of them smaller.
    private static double[] Fitted(double[] radii, double width, double height, double scale)
    {
        var c = radii.Select(v => v * scale).ToArray(); double f = 1;
        foreach (var (sum, side) in ((double, double)[])[(c[0] + c[2], width), (c[4] + c[6], width), (c[1] + c[7], height), (c[3] + c[5], height)]) if (sum > side && sum > 0) f = Math.Min(f, side / sum);
        return f < 1 ? [.. c.Select(v => v * f)] : c;
    }

    private void RoundEdges(Sink canvas, HtmlDrawItem e, UiBounds r, double scale, UiBounds? clip, Func<int, bool> room)
    {
        int left = (int)Math.Round(r.X), top = (int)Math.Round(r.Y), width = (int)Math.Round(r.X + r.Width) - left, height = (int)Math.Round(r.Y + r.Height) - top;
        if (width <= 0 || height <= 0) return;
        double[] w = [.. e.Borders.Select(v => v * scale)], c = Fitted(e.Radii, width, height, scale); Vector4[] colors = [.. e.Colors.Select(Color)];
        int Need(int corner, int side, int axis) => (int)Math.Ceiling(Math.Max(c[2 * corner + axis], w[side]));
        int l = Math.Max(Need(0, 3, 0), Need(3, 3, 0)), t = Math.Max(Need(0, 0, 1), Need(1, 0, 1)), q = Math.Max(Need(1, 1, 0), Need(2, 1, 0)), b = Math.Max(Need(2, 2, 1), Need(3, 2, 1));
        // In one piece where the corners meet, and where turned edges need smooth outsides.
        int pad = canvas.Tilted ? 1 : 0; bool whole = canvas.Tilted || l + q > width || t + b > height;
        string key = "o" + Key(c) + Key(w) + Key(width, height) + string.Concat(colors.Select(v => Key(v.X, v.Y, v.Z, v.W)));
        void Part(int x, int y, int pw, int ph)
        {
            for (int j = y; j < y + ph; j += MaximumSide)
                for (int i = x; i < x + pw; i += MaximumSide)
                {
                    int px = i, py = j, aw = Math.Min(MaximumSide, x + pw - i), ah = Math.Min(MaximumSide, y + ph - j); if (aw <= 0 || ah <= 0) continue;
                    if (!room(1)) return;
                    canvas.AddImage(Cached(key + Key(px, py, aw, ah), () => Piece(px, py, aw, ah)), new(left + px, top + py, aw, ah), Vector4.One, null, clip);
                }
        }
        if (whole) { Part(-pad, -pad, width + 2 * pad, height + 2 * pad); return; }
        Part(0, 0, l, t); Part(width - q, 0, q, t); Part(width - q, height - b, q, b); Part(0, height - b, l, b);
        float x0 = left, y0 = top, x1 = left + width, y1 = top + height;
        void Side(int k, float a, float o, float d, float f) { if (w[k] > 0 && colors[k].W > 0 && d > a && f > o && room(1)) Panel(canvas, a, o, d, f, colors[k], clip); }
        Side(0, x0 + l, y0, x1 - q, y0 + (float)w[0]); Side(2, x0 + l, y1 - (float)w[2], x1 - q, y1); Side(3, x0, y0 + t, x0 + (float)w[3], y1 - b); Side(1, x1 - (float)w[1], y0 + t, x1, y1 - b);

        Texture2DAsset Piece(int x, int y, int pw, int ph)
        {
            double[] inner = [c[0] - w[3], c[1] - w[0], c[2] - w[1], c[3] - w[0], c[4] - w[1], c[5] - w[2], c[6] - w[3], c[7] - w[2]]; var bytes = new byte[pw * ph * 4];
            static double Middle(int size, double near, double far) => Math.Max(near, far) > size / 2.0 ? size * near / (near + far) : size / 2.0; // sides that meet: where they do
            for (int j = 0; j < ph; j++)
                for (int i = 0; i < pw; i++)
                {
                    double u = x + i + .5, v = y + j + .5, a = Inside(u, v, 0, 0, width, height, c) - Inside(u, v, w[3], w[0], width - w[1], height - w[2], inner); if (a <= 0 && !canvas.Tilted) continue; // turned, the clear pixels beside the edge are mixed in: they have its colour
                    // The nearest corner, from its sides: how far the pixel is from the line between the two colours.
                    bool right = u > Middle(width, w[3], w[1]), low = v > Middle(height, w[0], w[2]); int down = low ? 2 : 0, across = right ? 1 : 3; double du = right ? width - u : u, dv = low ? height - v : v, length = Math.Sqrt(w[across] * w[across] + w[down] * w[down]);
                    double part = length > 0 ? Math.Clamp((du * w[down] - dv * w[across]) / length + .5, 0, 1) : 0; // of the upper or lower side
                    Vector4 p = colors[down], s = colors[across]; double one = part * p.W, other = (1 - part) * s.W, alpha = one + other; if (alpha <= 0) continue;
                    var o = bytes.AsSpan((j * pw + i) * 4, 4); o[0] = (byte)Math.Round(255 * (p.X * one + s.X * other) / alpha); o[1] = (byte)Math.Round(255 * (p.Y * one + s.Y * other) / alpha); o[2] = (byte)Math.Round(255 * (p.Z * one + s.Z * other) / alpha); o[3] = (byte)Math.Round(255 * alpha * Math.Max(0, a));
                }
            return new Texture2DAsset(pw, ph, bytes, TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
        }
    }
}
