using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public sealed class CanvasRenderingContext2D
    {
        private readonly CanvasElement canvas;
        private readonly CanvasPath path = new();
        private readonly Stack<CanvasState> saved = new();
        private CanvasState state = new();

        private sealed record CanvasState
        {
            internal N.Matrix3x2 Transform = N.Matrix3x2.Identity;
            internal CanvasPaint Fill = "#000", Stroke = "#000";
            internal double Width = 1, Alpha = 1;
            internal string Cap = "butt";
            internal byte[]? Clip;
            internal CanvasFont Font = CanvasFont.Default;
            internal string Align = "start", Baseline = "alphabetic";
        }

        internal CanvasRenderingContext2D(CanvasElement canvas) => this.canvas = canvas;

        internal void Reset()
        {
            state = new();
            saved.Clear();
            beginPath();
        }

        public CanvasPaint fillStyle
        {
            get => state.Fill;
            set => state.Fill = value ?? throw new ArgumentNullException(nameof(value));
        }
        public CanvasPaint strokeStyle
        {
            get => state.Stroke;
            set => state.Stroke = value ?? throw new ArgumentNullException(nameof(value));
        }
        public double globalAlpha { get => state.Alpha; set { if (value >= 0 && value <= 1) state.Alpha = value; } }
        public double lineWidth { get => state.Width; set { if (value > 0 && float.IsFinite((float)value)) state.Width = value; } }
        public string lineCap
        {
            get => state.Cap;
            set
            {
                if (value is not ("butt" or "round" or "square"))
                    throw CanvasError("LINE_CAP", "Use 'butt', 'round' or 'square' for lineCap.");
                state.Cap = value;
            }
        }

        public void save()
        {
            RenderDeclarationBudget.Check(192L * (saved.Count + 1L), canvas.InputBudget ?? InputLimit);
            saved.Push(state with { });
        }

        public void restore()
        {
            if (saved.TryPop(out var snapshot)) state = snapshot;
        }

        public void translate(double x, double y) => Apply(N.Matrix3x2.CreateTranslation(Point(x, y)));
        public void rotate(double angle) => Apply(N.Matrix3x2.CreateRotation(Coordinate(angle)));
        public void scale(double x, double y) => Apply(N.Matrix3x2.CreateScale(Point(x, y)));

        private void Apply(N.Matrix3x2 transform)
        {
            var combined = transform * state.Transform;
            CheckPoint(new(combined.M11, combined.M12));
            CheckPoint(new(combined.M21, combined.M22));
            CheckPoint(combined.Translation);
            state.Transform = combined;
        }

        public CanvasGradient createLinearGradient(double x0, double y0, double x1, double y1)
            => new(state.Transform, Point(x0, y0), Point(x1, y1));

        public CanvasGradient createRadialGradient(double x0, double y0, double r0, double x1, double y1, double r1)
            => new(state.Transform, Point(x0, y0), Point(x1, y1), true, Radius(r0), Radius(r1));

        public void beginPath() => path.Clear();
        public void moveTo(double x, double y) => path.Move(DevicePoint(x, y));
        public void lineTo(double x, double y) => path.Line(DevicePoint(x, y));
        public void closePath() => path.Close();

        public void quadraticCurveTo(double cpx, double cpy, double x, double y)
        {
            var control = DevicePoint(cpx, cpy);
            var end = DevicePoint(x, y);
            var start = path.Current ?? control;
            if (path.Current is null) path.Move(start);
            int steps = CurveSteps(N.Vector2.Distance(start, control) + N.Vector2.Distance(control, end));
            for (int i = 1; i <= steps; i++)
            {
                float t = (float)i / steps;
                path.Line(N.Vector2.Lerp(N.Vector2.Lerp(start, control, t), N.Vector2.Lerp(control, end, t), t));
            }
        }

        public void bezierCurveTo(double cp1x, double cp1y, double cp2x, double cp2y, double x, double y)
        {
            var first = DevicePoint(cp1x, cp1y);
            var second = DevicePoint(cp2x, cp2y);
            var end = DevicePoint(x, y);
            var start = path.Current ?? first;
            if (path.Current is null) path.Move(start);
            int steps = CurveSteps(N.Vector2.Distance(start, first) + N.Vector2.Distance(first, second) + N.Vector2.Distance(second, end));
            for (int i = 1; i <= steps; i++)
            {
                float t = (float)i / steps;
                var middle = N.Vector2.Lerp(first, second, t);
                path.Line(N.Vector2.Lerp(N.Vector2.Lerp(N.Vector2.Lerp(start, first, t), middle, t),
                    N.Vector2.Lerp(middle, N.Vector2.Lerp(second, end, t), t), t));
            }
        }

        public void arc(double x, double y, double radius, double startAngle, double endAngle, bool counterclockwise = false)
            => ellipse(x, y, radius, radius, 0, startAngle, endAngle, counterclockwise);

        public void ellipse(double x, double y, double radiusX, double radiusY, double rotation,
            double startAngle, double endAngle, bool counterclockwise = false)
        {
            var center = Point(x, y);
            var radii = new N.Vector2(Radius(radiusX), Radius(radiusY));
            if (!double.IsFinite(startAngle) || !double.IsFinite(endAngle))
                throw CanvasError("COORDINATE", "Canvas angles must be finite.");
            var rotate = N.Matrix3x2.CreateRotation(Coordinate(rotation));
            double distance = endAngle - startAngle;
            double sign = counterclockwise ? -1 : 1;
            double sweep = distance * sign >= Math.Tau ? Math.Tau : distance % Math.Tau * sign;
            if (sweep < 0) sweep += Math.Tau;
            startAngle %= Math.Tau;
            int steps = CurveSteps(sweep * Math.Max(radii.X, radii.Y) * TransformScale(state.Transform));
            for (int i = 0; i <= steps; i++)
            {
                var (sin, cos) = Math.SinCos(startAngle + sign * sweep * i / steps);
                var p = center + N.Vector2.Transform(new N.Vector2((float)cos, (float)sin) * radii, rotate);
                path.Line(CheckPoint(N.Vector2.Transform(p, state.Transform)));
            }
        }

        public void rect(double x, double y, double width, double height) => Rectangle(path, x, y, width, height);
        public void fillRect(double x, double y, double width, double height) => PaintRectangle(x, y, width, height, false);
        public void clearRect(double x, double y, double width, double height) => PaintRectangle(x, y, width, height, true);

        private void Rectangle(CanvasPath target, double x, double y, double width, double height)
        {
            target.Move(DevicePoint(x, y));
            target.Line(DevicePoint(x + width, y));
            target.Line(DevicePoint(x + width, y + height));
            target.Line(DevicePoint(x, y + height));
            target.Close();
        }

        private void PaintRectangle(double x, double y, double width, double height, bool clear)
        {
            var rectangle = new CanvasPath();
            Rectangle(rectangle, x, y, width, height);
            Raster(rectangle.Bounds, p => rectangle.Contains(p, false), state.Fill, clear);
        }

        public void fill(string fillRule = "nonzero")
        {
            bool evenOdd = EvenOdd(fillRule);
            Raster(path.Bounds, p => path.Contains(p, evenOdd), state.Fill);
        }

        public void clip(string fillRule = "nonzero")
        {
            bool evenOdd = EvenOdd(fillRule);
            int count = checked(canvas.Columns * canvas.Rows);
            long held = saved.Select(snapshot => snapshot.Clip).Append(state.Clip).OfType<byte[]>().Distinct().LongCount();
            RenderDeclarationBudget.Check(checked((held + 1) * count + 4L * count), canvas.InputBudget ?? InputLimit);
            var mask = new byte[count];
            var (left, top, right, bottom) = PixelBounds(path.Bounds);
            bool Contains(N.Vector2 point) => path.Contains(point, evenOdd);
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    int pixel = y * canvas.Columns + x;
                    mask[pixel] = Coverage(x, y, state.Clip is { } prior ? prior[pixel] : (byte)15, Contains);
                }
            state.Clip = mask;
        }

        public void stroke()
        {
            if (!N.Matrix3x2.Invert(state.Transform, out var inverse)) return;
            var stroke = new CanvasPath();
            float half = (float)(state.Width * .5);
            foreach (var contour in path.Contours)
                stroke.AddStroke(contour.Points, contour.Closed, state.Cap, half, state.Transform, inverse);
            Raster(stroke.Bounds, p => stroke.Contains(p, false), state.Stroke);
        }

        /// <summary>CSS font shorthand. Every family draws with the bundled Lato Regular; bold and italic are synthesized.</summary>
        public string font
        {
            get => state.Font.Text;
            set => state.Font = CanvasFont.Parse(value);
        }

        public string textAlign
        {
            get => state.Align;
            set => state.Align = value is "start" or "end" or "left" or "right" or "center" ? value
                : throw CanvasError("TEXT_ALIGN", "Use 'start', 'end', 'left', 'right' or 'center' for textAlign.");
        }

        public string textBaseline
        {
            get => state.Baseline;
            set => state.Baseline = value is "top" or "hanging" or "middle" or "alphabetic" or "ideographic" or "bottom" ? value
                : throw CanvasError("TEXT_BASELINE", "Use 'top', 'hanging', 'middle', 'alphabetic', 'ideographic' or 'bottom' for textBaseline.");
        }

        public void fillText(string text, double x, double y, double? maxWidth = null)
        {
            var layout = Layout(text, maxWidth);
            var origin = Point(x, y);
            var transform = state.Transform;
            var contours = layout.Contours.Select(contour => contour.Select(p => CheckPoint(N.Vector2.Transform(p + origin, transform))).ToList()).ToList();
            var pixels = canvas.Pixels;
            CanvasTextRaster.Fill(contours, canvas.Columns, canvas.Rows, (px, py, coverage) =>
            {
                int pixel = py * canvas.Columns + px;
                if (state.Clip is { } clipMask) coverage *= N.BitOperations.PopCount(clipMask[pixel]) / 4f;
                Blend(pixels.AsSpan(pixel * 4, 4), state.Fill.Sample(new(px + .5f, py + .5f)), coverage);
            });
        }

        public void strokeText(string text, double x, double y, double? maxWidth = null)
        {
            if (!N.Matrix3x2.Invert(state.Transform, out var inverse)) return;
            var layout = Layout(text, maxWidth);
            var origin = Point(x, y);
            var stroke = new CanvasPath();
            float half = (float)(state.Width * .5);
            foreach (var contour in layout.Contours)
            {
                var device = contour.Select(p => CheckPoint(N.Vector2.Transform(p + origin, state.Transform))).ToList();
                device.Add(device[0]);
                stroke.AddStroke(device, true, state.Cap, half, state.Transform, inverse);
            }
            Raster(stroke.Bounds, p => stroke.Contains(p, false), state.Stroke);
        }

        public TextMetrics measureText(string text)
        {
            var layout = Layout(text, null);
            return new()
            {
                width = layout.Width,
                actualBoundingBoxLeft = -layout.Left, actualBoundingBoxRight = layout.Right,
                actualBoundingBoxAscent = -layout.Top, actualBoundingBoxDescent = layout.Bottom,
                // Distances from the textBaseline line; ascents and baselines are positive upward.
                fontBoundingBoxAscent = layout.Ascent - layout.Baseline, fontBoundingBoxDescent = layout.Descent + layout.Baseline,
                emHeightAscent = layout.EmAscent - layout.Baseline, emHeightDescent = layout.EmDescent + layout.Baseline,
                hangingBaseline = layout.Ascent * .8 - layout.Baseline, alphabeticBaseline = -layout.Baseline,
                ideographicBaseline = -layout.Descent - layout.Baseline
            };
        }

        private CanvasTextLayout Layout(string text, double? maxWidth)
        {
            // Flatten curves to a quarter device pixel at the current scale.
            float tolerance = .25f / (float)Math.Max(1e-6, TransformScale(state.Transform));
            return new(text, state.Font, state.Align, state.Baseline, maxWidth, tolerance);
        }

        private void Blend(Span<byte> rgba, N.Vector4 color, float coverage)
        {
            float srcAlpha = color.W * (float)state.Alpha * coverage;
            if (srcAlpha == 0) return;
            float dstWeight = rgba[3] / 255f * (1 - srcAlpha);
            float alpha = srcAlpha + dstWeight;
            rgba[0] = CanvasByte((color.X * srcAlpha + rgba[0] / 255f * dstWeight) / alpha);
            rgba[1] = CanvasByte((color.Y * srcAlpha + rgba[1] / 255f * dstWeight) / alpha);
            rgba[2] = CanvasByte((color.Z * srcAlpha + rgba[2] / 255f * dstWeight) / alpha);
            rgba[3] = CanvasByte(alpha);
        }

        public CanvasImageData getImageData(double sx, double sy, double sw, double sh)
        {
            int x = PixelCoordinate(sx), y = PixelCoordinate(sy), w = PixelCoordinate(sw), h = PixelCoordinate(sh);
            if (w is 0 or int.MinValue || h is 0 or int.MinValue)
                throw CanvasError("IMAGE_DATA", "getImageData requires a nonzero, bounded rectangle.");
            if (w < 0) { x = checked(x + w); w = -w; }
            if (h < 0) { y = checked(y + h); h = -h; }
            var result = new CanvasImageData(w, h, canvas.InputBudget);
            CopyImageRectangle(canvas.Pixels, canvas.Columns, canvas.Rows, result.data, w, h, -(long)x, -(long)y);
            return result;
        }

        public void putImageData(CanvasImageData imageData, double dx, double dy)
        {
            ArgumentNullException.ThrowIfNull(imageData);
            CopyImageRectangle(imageData.data, imageData.width, imageData.height, canvas.Pixels, canvas.Columns, canvas.Rows,
                PixelCoordinate(dx), PixelCoordinate(dy));
        }

        private static void CopyImageRectangle(byte[] source, int sw, int sh, byte[] dest, int dw, int dh, long dx, long dy)
        {
            long firstX = Math.Max(0, -dx), firstY = Math.Max(0, -dy);
            long endX = Math.Min(sw, dw - dx), endY = Math.Min(sh, dh - dy);
            if (endX <= firstX || endY <= firstY) return;
            for (long row = firstY; row < endY; row++)
                source.AsSpan((int)((row * sw + firstX) * 4), (int)((endX - firstX) * 4))
                    .CopyTo(dest.AsSpan((int)(((row + dy) * dw + firstX + dx) * 4)));
        }

        private void Raster((N.Vector2 Min, N.Vector2 Max) bounds, Func<N.Vector2, bool> contains, CanvasPaint paint, bool clear = false)
        {
            var (left, top, right, bottom) = PixelBounds(bounds);
            if (left >= right || top >= bottom) return;
            var pixels = canvas.Pixels;
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    int pixel = y * canvas.Columns + x;
                    int mask = Coverage(x, y, state.Clip is { } clipMask ? clipMask[pixel] : (byte)15, contains);
                    if (mask == 0) continue;
                    float coverage = N.BitOperations.PopCount((uint)mask) / 4f;
                    var rgba = pixels.AsSpan(pixel * 4, 4);
                    if (clear)
                    {
                        rgba[3] = CanvasByte(rgba[3] / 255f * (1 - coverage));
                        if (rgba[3] == 0) rgba.Clear();
                        continue;
                    }
                    var color = paint.Sample(new(x + .5f, y + .5f));
                    float srcAlpha = color.W * (float)state.Alpha * coverage;
                    if (srcAlpha == 0) continue;
                    float dstWeight = rgba[3] / 255f * (1 - srcAlpha);
                    float alpha = srcAlpha + dstWeight;
                    rgba[0] = CanvasByte((color.X * srcAlpha + rgba[0] / 255f * dstWeight) / alpha);
                    rgba[1] = CanvasByte((color.Y * srcAlpha + rgba[1] / 255f * dstWeight) / alpha);
                    rgba[2] = CanvasByte((color.Z * srcAlpha + rgba[2] / 255f * dstWeight) / alpha);
                    rgba[3] = CanvasByte(alpha);
                }
        }

        private static byte Coverage(int x, int y, byte possible, Func<N.Vector2, bool> contains)
        {
            int covered = 0;
            for (int sample = 0; sample < 4; sample++)
                if ((possible & (1 << sample)) != 0 &&
                    contains(new(x + .25f + (sample & 1) * .5f, y + .25f + (sample >> 1) * .5f)))
                    covered |= 1 << sample;
            return (byte)covered;
        }

        private (int Left, int Top, int Right, int Bottom) PixelBounds((N.Vector2 Min, N.Vector2 Max) bounds)
            => ((int)Math.Clamp(Math.Floor(bounds.Min.X), 0, canvas.Columns),
                (int)Math.Clamp(Math.Floor(bounds.Min.Y), 0, canvas.Rows),
                (int)Math.Clamp(Math.Ceiling(bounds.Max.X), 0, canvas.Columns),
                (int)Math.Clamp(Math.Ceiling(bounds.Max.Y), 0, canvas.Rows));

        private static bool EvenOdd(string rule) => rule switch
        {
            "evenodd" => true, "nonzero" => false,
            _ => throw CanvasError("FILL_RULE", "Use 'nonzero' or 'evenodd'.")
        };

        private static byte CanvasByte(float value) => (byte)Math.Clamp(MathF.Round(value * 255), 0, 255);
        private static int CurveSteps(double length) => (int)Math.Clamp(Math.Ceiling(length / 4), 4, 256);
        private static double TransformScale(N.Matrix3x2 matrix)
            => Math.Max(new N.Vector2(matrix.M11, matrix.M12).Length(), new N.Vector2(matrix.M21, matrix.M22).Length());
        private static float Radius(double radius) => radius >= 0 ? Coordinate(radius)
            : throw CanvasError("RADIUS", "Canvas radii must be nonnegative.");
        private static int PixelCoordinate(double value) => double.IsFinite(value) && value >= int.MinValue && value <= int.MaxValue
            ? (int)value : throw CanvasError("IMAGE_DATA", "Use finite image coordinates in the integer range.");
        private static float Coordinate(double value) => float.IsFinite((float)value) ? (float)value
            : throw CanvasError("COORDINATE", "Use finite Canvas coordinates.");
        private static N.Vector2 Point(double x, double y) => new(Coordinate(x), Coordinate(y));
        private static N.Vector2 CheckPoint(N.Vector2 point) => Point(point.X, point.Y);
        private N.Vector2 DevicePoint(double x, double y) => CheckPoint(N.Vector2.Transform(Point(x, y), state.Transform));
    }

    private sealed class CanvasPath
    {
        internal sealed record Contour
        {
            internal List<N.Vector2> Points { get; } = [];
            internal bool Closed { get; set; }
        }

        internal List<Contour> Contours { get; } = [];
        private readonly long inputLimit = InputLimit;
        private int points;
        private N.Vector2 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
        internal (N.Vector2 Min, N.Vector2 Max) Bounds => (min, max);
        private Contour? Last => Contours.Count == 0 ? null : Contours[^1];
        internal N.Vector2? Current => Last is { } last ? last.Points[last.Closed ? 0 : last.Points.Count - 1] : null;

        internal void Clear()
        {
            Contours.Clear();
            points = 0;
            min = new(float.PositiveInfinity);
            max = new(float.NegativeInfinity);
        }

        internal void Move(N.Vector2 point)
        {
            var contour = new Contour();
            Add(contour, point);
            Contours.Add(contour);
        }

        internal void Line(N.Vector2 point)
        {
            if (Last is not { } last) { Move(point); return; }
            if (last.Closed) { Move(last.Points[0]); last = Contours[^1]; }
            if (last.Points[^1] != point) Add(last, point);
        }

        private void Add(Contour contour, N.Vector2 point)
        {
            RenderDeclarationBudget.Check(64L * (points + 1L), inputLimit);
            contour.Points.Add(point);
            points++;
            min = N.Vector2.Min(min, point);
            max = N.Vector2.Max(max, point);
        }

        internal void Close() { if (Last is { } last) last.Closed = true; }

        internal bool Contains(N.Vector2 point, bool evenOdd)
        {
            int winding = 0;
            foreach (var contour in Contours)
            {
                var vertices = contour.Points;
                var first = vertices[^1];
                foreach (var second in vertices)
                {
                    bool up = first.Y <= point.Y && second.Y > point.Y;
                    bool down = first.Y > point.Y && second.Y <= point.Y;
                    if ((up || down) && point.X < first.X + (second.X - first.X) * (point.Y - first.Y) / (second.Y - first.Y))
                        winding += up ? 1 : -1;
                    first = second;
                }
            }
            return evenOdd ? (winding & 1) != 0 : winding != 0;
        }

        internal void AddStroke(List<N.Vector2> points, bool closed, string cap, float radius, N.Matrix3x2 transform, N.Matrix3x2 inverse)
        {
            var vertices = points.Select(point => N.Vector2.Transform(point, inverse)).ToArray();
            if (vertices.Length < 2) return;
            int length = closed && vertices[0] == vertices[^1] ? vertices.Length - 1 : vertices.Length;
            int segments = closed ? length : length - 1;
            for (int i = 0; i < segments; i++)
            {
                int next = (i + 1) % length;
                var (a, b) = (vertices[i], vertices[next]);
                if (a == b) continue;
                var axis = N.Vector2.Normalize(b - a);
                var normal = new N.Vector2(-axis.Y, axis.X) * radius;
                if (!closed && cap == "square")
                {
                    if (i == 0) a -= axis * radius;
                    if (i == segments - 1) b += axis * radius;
                }
                Polygon(a - normal, b - normal, b + normal, a + normal);

                if (closed || i < segments - 1)
                {
                    var nextAxis = vertices[(i + 2) % length] - b;
                    if (nextAxis == N.Vector2.Zero) continue;
                    nextAxis = N.Vector2.Normalize(nextAxis);
                    float cross = Cross(axis, nextAxis);
                    if (Math.Abs(cross) < 1e-6) continue;
                    float side = cross > 0 ? -1 : 1;
                    var outer1 = normal * side;
                    var outer2 = new N.Vector2(-nextAxis.Y, nextAxis.X) * (radius * side);
                    var offset = outer1 + axis * (Cross(outer2 - outer1, nextAxis) / cross);
                    if (offset.LengthSquared() <= 100 * radius * radius) Polygon(b, b + outer1, b + offset, b + outer2);
                    else Polygon(b, b + outer1, b + outer2);
                }
            }
            if (!closed && cap == "round")
            {
                Round(vertices[0]);
                Round(vertices[length - 1]);
            }

            void Round(N.Vector2 center)
            {
                var circle = new N.Vector2[16];
                for (int i = 0; i < circle.Length; i++)
                {
                    var (sin, cos) = MathF.SinCos(MathF.Tau * i / circle.Length);
                    circle[i] = center + new N.Vector2(cos, sin) * radius;
                }
                Polygon(circle);
            }

            void Polygon(params N.Vector2[] polygon)
            {
                // Align all stroke contours so nonzero winding takes their union.
                if (Cross(polygon[1] - polygon[0], polygon[2] - polygon[1]) < 0) Array.Reverse(polygon);
                Move(N.Vector2.Transform(polygon[0], transform));
                for (int i = 1; i < polygon.Length; i++) Line(N.Vector2.Transform(polygon[i], transform));
                Close();
            }
        }

        private static float Cross(N.Vector2 a, N.Vector2 b) => a.X * b.Y - a.Y * b.X;
    }
}
