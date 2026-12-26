using System.Numerics;

namespace Engine.Rendering;

// CSS transforms: an item is laid out in its own space as without one, and its quads are moved, cut and drawn as polygons.
public sealed partial class HtmlUiPainter
{
    private sealed partial class Sink
    {
        private readonly UiCanvas canvas;
        private readonly Func<int, bool> room;
        private readonly Matrix3x2 matrix;
        private readonly (Matrix3x2 Inverse, Vector3[] Sides)[] outer = [];
        public bool Transformed { get; }
        /// <summary>The edges are not along the pixels: they need smooth ones.</summary>
        public bool Tilted { get; }
        public int Width => canvas.Width;
        public int Height => canvas.Height;

        public Sink(UiCanvas canvas, Func<int, bool> room) { this.canvas = canvas; this.room = room; }
        // m and clips in CSS pixels; scale: from CSS pixels to those the item is laid out in, page: to those of the canvas.
        public Sink(UiCanvas canvas, Func<int, bool> room, double[] m, double[][] clips, double scale, double page) : this(canvas, room)
        {
            double k = page / scale;
            Transformed = true; Tilted = Math.Abs(m[1]) + Math.Abs(m[2]) > 1e-6;
            matrix = new((float)(m[0] * k), (float)(m[1] * k), (float)(m[2] * k), (float)(m[3] * k), (float)(m[4] * page), (float)(m[5] * page));
            outer = new (Matrix3x2, Vector3[])[clips.Length];
            for (int i = 0; i < clips.Length; i++)
            {
                var c = clips[i];
                var space = new Matrix3x2((float)(c[4] * page), (float)(c[5] * page), (float)(c[6] * page), (float)(c[7] * page), (float)(c[8] * page), (float)(c[9] * page));
                // A clip in a space seen from its side leaves nothing.
                outer[i] = Matrix3x2.Invert(space, out var inverse) ? (inverse, Sides(c, page)) : (default, [new(0, 0, -1)]);
            }
        }

        /// <summary>The part of the space the items are laid out in that the canvas shows; null: none, or too much to tell.</summary>
        public UiBounds? Shown()
        {
            if (!Matrix3x2.Invert(matrix, out var back)) return null;
            var p = (Vector2[])[Vector2.Transform(default, back), Vector2.Transform(new(Width, 0), back), Vector2.Transform(new(0, Height), back), Vector2.Transform(new(Width, Height), back)];
            float x = p.Min(v => v.X), y = p.Min(v => v.Y), w = p.Max(v => v.X) - x, h = p.Max(v => v.Y) - y; return w < 16384 && h < 16384 ? new(x, y, w, h) : null;
        }

        private void Put(Texture2DAsset texture, UiBounds r, Vector4? color, Vector4? uv, UiBounds? clip)
        {
            if (!Transformed) { canvas.AddImage(texture, r, color, uv, clip); return; }
            float x0 = r.X, y0 = r.Y, x1 = r.X + r.Width, y1 = r.Y + r.Height; var t = uv ?? new(0, 0, 1, 1);
            if (clip is { } c) { x0 = Math.Max(x0, c.X); y0 = Math.Max(y0, c.Y); x1 = Math.Min(x1, c.X + c.Width); y1 = Math.Min(y1, c.Y + c.Height); }
            if (x1 <= x0 || y1 <= y0) return;
            (Vector2, Vector2) At(float x, float y) => (Vector2.Transform(new(x, y), matrix), new(t.X + (t.Z - t.X) * ((x - r.X) / r.Width), t.Y + (t.W - t.Y) * ((y - r.Y) / r.Height)));
            List<(Vector2 P, Vector2 Uv)> points = [At(x0, y0), At(x1, y0), At(x1, y1), At(x0, y1)];
            foreach (var (inverse, sides) in outer)
                foreach (var side in sides)
                {
                    float Inside(Vector2 p) { p = Vector2.Transform(p, inverse); return side.X * p.X + side.Y * p.Y + side.Z; }
                    if (points.Count == 0 || points.TrueForAll(p => Inside(p.P) >= 0)) continue;
                    var kept = new List<(Vector2, Vector2)>(points.Count + 1);
                    for (int i = 0; i < points.Count; i++)
                    {
                        var a = points[i]; var b = points[(i + 1) % points.Count]; float u = Inside(a.P), v = Inside(b.P);
                        if (u >= 0) kept.Add(a);
                        if (u > 0 && v < 0 || u < 0 && v > 0) { float f = u / (u - v); kept.Add((Vector2.Lerp(a.P, b.P, f), Vector2.Lerp(a.Uv, b.Uv, f))); }
                    }
                    points = kept;
                }
            if (points.Count < 3) return;
            int more = (points.Count - 1) / 2 - 1; // the caller counted one quad
            if (more > 0 && !room(more)) return;
            canvas.AddPolygon(texture, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(points), color ?? Vector4.One);
        }
    }

    // A box with smooth edges whichever way it is turned: filled, a ring of width border, or with the gradient of an item. Like
    // the shadows, the texture leaves out the constant middle; one clear texel around it makes the edge.
    private void Soft(Sink canvas, UiBounds box, float radius, float border, Vector4 color, UiBounds? clip, Func<int, bool> room, HtmlDrawItem? gradient = null)
    {
        int left = (int)Math.Round(box.X), top = (int)Math.Round(box.Y);
        int width = Math.Max(1, (int)Math.Round(box.X + box.Width) - left), height = Math.Max(1, (int)Math.Round(box.Y + box.Height) - top);
        double r = Math.Min(radius, Math.Min(width, height) / 2.0), stepX = 1, stepY = 1;
        Axis Cut(double size) => Axis.Of(size, 0, 0, 0, Math.Max(r, border), false);
        Axis Whole(int size, out double step) { int n = Math.Min(size, MaximumSide - 2); step = (double)size / n; return new(n, 0, n, -1, n + 2, -1); }
        Axis x, y;
        if (gradient is { } g) { x = g.Horizontal ? Whole(width, out stepX) : Cut(width); y = g.Horizontal ? Cut(height) : Whole(height, out stepY); }
        else { x = Cut(width); y = Cut(height); }
        if (x.Texels > MaximumSide || y.Texels > MaximumSide) { if (room(1)) canvas.AddImage(gradient is null ? UiCanvas.White : Gradient(gradient.Horizontal, gradient.Stops), new(left, top, width, height), color, null, clip); return; }
        var texture = Cached("e" + Key(x.Size, y.Size, stepX, stepY, r, border) + (gradient is null ? "" : GradientKey(gradient.Horizontal, gradient.Stops)), () =>
        {
            int w = x.Texels, h = y.Texels; double sx = x.Size * stepX, sy = y.Size * stepY; var a = new float[w * h];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    double px = (i + x.From + .5) * stepX, py = (j + y.From + .5) * stepY;
                    a[j * w + i] = Inside(px, py, 0, 0, sx, sy, r) - (border > 0 ? Inside(px, py, border, border, sx - border, sy - border, Math.Max(0, r - border)) : 0);
                }
            if (gradient is null) return White(w, h, a);
            var bytes = new byte[w * h * 4];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    var o = bytes.AsSpan((j * w + i) * 4, 4);
                    GradientAt(gradient.Stops, Math.Clamp(gradient.Horizontal ? (i + x.From + .5) / x.Size : (j + y.From + .5) / y.Size, 0, 1), o);
                    o[3] = (byte)Math.Round(o[3] * a[j * w + i]);
                }
            return new Texture2DAsset(w, h, bytes, TextureColorSpace.Data, TextureSampler.Legacy(TextureFilter.Linear, TextureAddress.Clamp, false));
        });
        foreach (var v in y.Parts(height, stepY))
            foreach (var u in x.Parts(width, stepX))
            {
                if (u.Middle && v.Middle && border > 0) continue;
                float x0 = (float)u.D0, y0 = (float)v.D0, x1 = (float)u.D1, y1 = (float)v.D1;
                if (x1 <= x0 || y1 <= y0) continue;
                if (!room(1)) return;
                canvas.AddImage(texture, new(left + x0, top + y0, x1 - x0, y1 - y0), color,
                    new((float)(u.S0 / x.Texels), (float)(v.S0 / y.Texels), (float)(u.S1 / x.Texels), (float)(v.S1 / y.Texels)), clip);
            }
    }
}
