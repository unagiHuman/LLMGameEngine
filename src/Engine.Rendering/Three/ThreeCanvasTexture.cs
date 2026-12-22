using System.Globalization;
using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public static CanvasDocument document { get; } = new();

    public sealed class CanvasDocument
    {
        public CanvasElement createElement(string tagName)
            => string.Equals(tagName, "canvas", StringComparison.OrdinalIgnoreCase) ? new()
                : throw CanvasError("ELEMENT", "document.createElement supports 'canvas'.");

        /// <summary>
        /// The page body stands for the presentation surface: the domElement of the WebGLRenderer created last on this
        /// thread (create the renderer first). Pointer events on the window reach it as they bubble to body in a browser.
        /// </summary>
        public DomElement body => lastCreatedRenderer?.domElement ?? throw new RenderContractException("THREE_DOCUMENT_BODY",
            "document.body is the renderer's input surface. Create the WebGLRenderer before using document.body or document.addEventListener.");

        /// <summary>Pointer events ("click", "pointerdown", ...) of the window: on the canvas and on the visible HTML.</summary>
        public void addEventListener(string type, Action callback) => window.addEventListener(type, callback);
        public void addEventListener(string type, Action<PointerEvent> callback) => window.addEventListener(type, callback);

        /// <summary>The visible HTML of this scene's window, drawn over the scene. Add elements to <c>page.body</c>.</summary>
        public HtmlPage page => window.Html ??= new();
        /// <summary>Adds a page's HTML (style sheets, body and its elements) to <see cref="page"/>. Call it in IScene.Create.</summary>
        public void loadHtml(string html) => page.Load(html);
        /// <summary>An element of the visible HTML (createElement makes a canvas).</summary>
        public HtmlElement createHtmlElement(string tagName) => new(tagName);
        public HtmlElement? getElementById(string id) => window.Html?.Find(e => e.id == id);
        public HtmlElement? querySelector(string selector)
        {
            var tests = HtmlCss.Split(selector, ',').Select(s => page.Selector(s)?.Match ?? throw HtmlError("SELECTOR", $"'{s}' is outside the supported selectors.")).ToList();
            return page.Find(e => tests.Exists(t => t(e)));
        }
    }

    public sealed class CanvasElement
    {
        private int columns = 300, rows = 150;
        private byte[]? pixels;
        private CanvasRenderingContext2D? context;
        internal long? InputBudget { get; } = CurrentDataBudget?.InputBytes;

        public double width
        {
            get => columns;
            set => Resize(CanvasDimension(value), rows);
        }
        public double height
        {
            get => rows;
            set => Resize(columns, CanvasDimension(value));
        }

        public CanvasRenderingContext2D getContext(string contextId)
            => contextId == "2d" ? context ??= new(this)
                : throw CanvasError("CONTEXT", "canvas.getContext supports '2d'.");

        internal int Columns => columns;
        internal int Rows => rows;
        internal byte[] Pixels
        {
            get
            {
                if (pixels is not null) return pixels;
                CanvasBudget(columns, rows, InputBudget);
                return pixels = new byte[checked(columns * rows * 4)];
            }
        }

        private void Resize(int width, int height)
        {
            CanvasBudget(width, height, InputBudget);
            (columns, rows, pixels) = (width, height, null);
            context?.Reset();
        }
    }

    /// <summary>A canvas uploaded through the same Cooked sRGB path as PNG textures.</summary>
    public sealed class CanvasTexture : ImageTexture
    {
        public CanvasElement image { get; }

        public CanvasTexture(CanvasElement canvas) : base("CanvasTexture", null)
        {
            image = canvas ?? throw new ArgumentNullException(nameof(canvas));
            colorSpace = SRGBColorSpace;
            resourceRegistration?.Images.Add(this);
        }

        internal override ThreeImage ReadImage()
        {
            if (image.Columns == 0 || image.Rows == 0)
                throw CanvasError("SIZE", "CanvasTexture requires a canvas with positive width and height.");
            if (CurrentLimits is { } limits && (image.Columns > limits.Texture || image.Rows > limits.Texture))
                throw CanvasError("SIZE", $"CanvasTexture {image.Columns}x{image.Rows} exceeds maxImageDimension2D={limits.Texture}.");
            return new(image.Columns, image.Rows, image.Pixels);
        }
    }

    /// <summary>Top-left-origin, unpremultiplied RGBA8 image data.</summary>
    public sealed class CanvasImageData
    {
        public int width { get; }
        public int height { get; }
        public byte[] data { get; }

        internal CanvasImageData(int width, int height, long? budget)
        {
            CanvasBudget(width, height, budget);
            (this.width, this.height) = (width, height);
            data = new byte[checked(width * height * 4)];
        }
    }

    public abstract class CanvasPaint
    {
        private protected CanvasPaint() { }
        internal abstract N.Vector4 Sample(N.Vector2 point);

        public static implicit operator CanvasPaint(string color) => new CanvasColor(ParseCanvasColor(color));

        private sealed class CanvasColor(N.Vector4 color) : CanvasPaint
        {
            internal override N.Vector4 Sample(N.Vector2 point) => color;
        }
    }

    public sealed class CanvasGradient : CanvasPaint
    {
        private readonly N.Vector2 start, delta;
        private readonly float startRadius, radiusDelta;
        private readonly bool radial, valid;
        private readonly N.Matrix3x2 inverse;
        private readonly List<(double Offset, N.Vector4 Color)> stops = [];

        internal CanvasGradient(N.Matrix3x2 transform, N.Vector2 start, N.Vector2 end,
            bool radial = false, float startRadius = 0, float endRadius = 0)
        {
            this.start = start;
            delta = end - start;
            this.radial = radial;
            this.startRadius = startRadius;
            radiusDelta = endRadius - startRadius;
            valid = N.Matrix3x2.Invert(transform, out inverse) && (delta != N.Vector2.Zero || radiusDelta != 0);
        }

        public void addColorStop(double offset, string color)
        {
            if (!(offset >= 0 && offset <= 1))
                throw CanvasError("GRADIENT", "Gradient stop offsets must be in [0, 1].");
            RenderDeclarationBudget.Check(32L * (stops.Count + 1L), InputLimit);
            int i = stops.FindLastIndex(stop => stop.Offset <= offset) + 1;
            stops.Insert(i, (offset, ParseCanvasColor(color)));
        }

        internal override N.Vector4 Sample(N.Vector2 point)
        {
            if (!valid || stops.Count == 0) return N.Vector4.Zero;
            var local = N.Vector2.Transform(point, inverse) - start;
            double distance = radial ? RadialOffset(local) : N.Vector2.Dot(local, delta) / delta.LengthSquared();
            if (!double.IsFinite(distance)) return N.Vector4.Zero;
            int right = stops.FindIndex(stop => stop.Offset > distance);
            if (right < 0) return stops[^1].Color;
            if (right == 0) return stops[0].Color;
            var (leftOffset, leftColor) = stops[right - 1];
            var (rightOffset, rightColor) = stops[right];
            return N.Vector4.Lerp(leftColor, rightColor, (float)((distance - leftOffset) / (rightOffset - leftOffset)));
        }

        private double RadialOffset(N.Vector2 point)
        {
            double a = delta.LengthSquared() - (double)radiusDelta * radiusDelta;
            double b = -2 * (N.Vector2.Dot(point, delta) + (double)startRadius * radiusDelta);
            double c = point.LengthSquared() - (double)startRadius * startRadius;
            if (Math.Abs(a) < 1e-12)
                return Math.Abs(b) >= 1e-12 && PositiveRadius(-c / b) ? -c / b : double.NaN;
            double discriminant = b * b - 4 * a * c;
            if (discriminant < 0) return double.NaN;
            double root = Math.Sqrt(discriminant);
            double first = (-b - root) / (2 * a), second = (-b + root) / (2 * a);
            if (!PositiveRadius(first)) return PositiveRadius(second) ? second : double.NaN;
            return PositiveRadius(second) ? Math.Max(first, second) : first;
        }

        private bool PositiveRadius(double t) => startRadius + t * radiusDelta >= 0;
    }

    private static int CanvasDimension(double value)
    {
        if (!double.IsFinite(value) || value < 0 || value > int.MaxValue)
            throw CanvasError("SIZE", "Canvas dimensions must be finite and nonnegative.");
        return (int)value;
    }

    private static void CanvasBudget(int width, int height, long? budget)
    {
        // The clip mask and linear upload can coexist with the RGBA8 bitmap.
        long limit = budget ?? RenderBudgetPolicy.DefaultInputBytes;
        long pixels = (long)width * height;
        if (pixels <= limit / 24 && pixels <= int.MaxValue / 4) return;
        if (budget is null)
            throw CanvasError("SIZE", "Canvas pixels and their linear upload exceed the CPU declaration budget.");
        throw CanvasError("SIZE",
            $"Canvas {width}×{height} requires {(decimal)pixels * 24} bytes; input limit {limit} bytes, GPU available at Cook {CurrentDataBudget?.NativeBytes} bytes. {DataBudgetHint}");
    }

    private static RenderContractException CanvasError(string operation, string message) => new("THREE_CANVAS_" + operation, message);

    private static N.Vector4 ParseCanvasColor(string color)
    {
        ArgumentNullException.ThrowIfNull(color);
        string text = color.Trim().ToLowerInvariant();
        if (text is "black" or "white" or "transparent")
            return text == "transparent" ? N.Vector4.Zero : new(text == "white" ? N.Vector3.One : N.Vector3.Zero, 1);
        if (text.StartsWith('#') && (text.Length is 4 or 7) &&
            uint.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint hex))
        {
            if (text.Length == 4)
                hex = ((hex >> 8) & 15) * 17 * 65536 + ((hex >> 4) & 15) * 17 * 256 + (hex & 15) * 17;
            return new((hex >> 16) / 255f, ((hex >> 8) & 255) / 255f, (hex & 255) / 255f, 1);
        }

        int open = text.IndexOf('(');
        if (open > 0 && text.EndsWith(')'))
        {
            string name = text[..open];
            string body = text[(open + 1)..^1];
            var values = body.Split([',', '/', ' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (values.Length is 3 or 4)
            {
                float alpha = values.Length == 4 ? Unit(values[3], 1) : 1;
                if (name is "rgb" or "rgba")
                    return new(Unit(values[0], 255), Unit(values[1], 255), Unit(values[2], 255), alpha);
                if (name is "hsl" or "hsla" && values[1].EndsWith('%') && values[2].EndsWith('%'))
                {
                    string hue = values[0];
                    double turns = hue.EndsWith("deg") ? Number(hue[..^3]) / 360
                        : hue.EndsWith("grad") ? Number(hue[..^4]) / 400
                        : hue.EndsWith("rad") ? Number(hue[..^3]) / (2 * Math.PI)
                        : hue.EndsWith("turn") ? Number(hue[..^4]) : Number(hue) / 360;
                    double h = (turns - Math.Floor(turns)) * 12;
                    var s = Unit(values[1], 100);
                    var l = Unit(values[2], 100);
                    return new(Channel(0), Channel(8), Channel(4), alpha);

                    float Channel(int n)
                    {
                        double k = (n + h) % 12;
                        return (float)(l - s * Math.Min(l, 1 - l) * Math.Max(-1, Math.Min(k - 3, Math.Min(9 - k, 1))));
                    }
                }
            }
        }
        throw CanvasError("COLOR", $"Unsupported Canvas color '{color}'. Use #rgb, #rrggbb, rgb(), rgba(), hsl() or hsla().");

        static float Unit(string value, double divisor) => (float)Math.Clamp(value.EndsWith('%')
            ? Number(value[..^1]) / 100 : Number(value) / divisor, 0, 1);

        static double Number(string value) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number)
                ? number : throw CanvasError("COLOR", $"Invalid numeric color component '{value}'.");
    }
}
