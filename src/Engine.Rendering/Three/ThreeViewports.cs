using Engine.Rendering;

namespace Engine.Three;

// Split screen: a screen render(scene, camera) after the first one, with a viewport or scissor
// smaller than the screen, becomes an output view drawn into that rectangle (RenderOutputView).
// The rectangle is cleared to the draw's background and drawn with the draw's own camera.
public static partial class THREE
{
    public sealed partial class Scene
    {
        /// <summary>When set, render(scene, camera) draws every visible Mesh with this material (Three.js semantics).
        /// Line, Points and Sprite are rejected with THREE_OVERRIDE_MATERIAL; CubeCamera.update rejects it.</summary>
        public Material? overrideMaterial { get; set; }
    }

    public sealed partial class PerspectiveCamera
    {
        /// <summary>Pixel rectangle (x, y from the bottom-left, width, height) used when this camera is part of an ArrayCamera.</summary>
        public Vector4? viewport { get; set; }
    }

    /// <summary>Draws each sub camera into its own viewport. Every camera in cameras needs camera.viewport.</summary>
    public sealed class ArrayCamera : Object3D
    {
        public ArrayCamera(IEnumerable<PerspectiveCamera>? array = null) => cameras = array?.ToList() ?? [];
        public List<PerspectiveCamera> cameras { get; }
        public bool isArrayCamera => true;
    }

    public sealed partial class WebGLRenderer
    {
        private (double X, double Y, double Width, double Height)? viewportRect, scissorRect;
        private bool scissorTest;

        /// <summary>x, y are the bottom-left corner in CSS pixels (WebGL convention); the drawing buffer rectangle is
        /// these times getPixelRatio() (Three.js). An ArrayCamera's sub camera viewports are drawing buffer pixels.</summary>
        public void setViewport(double x, double y, double width, double height)
            => viewportRect = Rect(x * pixelRatio, y * pixelRatio, width * pixelRatio, height * pixelRatio, "setViewport");
        public void setViewport(Vector4 rect) => setViewport(rect.x, rect.y, rect.z, rect.w);
        public void setScissor(double x, double y, double width, double height)
            => scissorRect = Rect(x * pixelRatio, y * pixelRatio, width * pixelRatio, height * pixelRatio, "setScissor");
        public void setScissor(Vector4 rect) => setScissor(rect.x, rect.y, rect.z, rect.w);
        public void setScissorTest(bool enable) => scissorTest = enable;
        public bool getScissorTest() => scissorTest;

        public Vector4 getViewport(Vector4 target)
        {
            var (x, y, w, h) = viewportRect ?? (0, 0, viewport.innerWidth, viewport.innerHeight);
            return target.set(x / pixelRatio, y / pixelRatio, w / pixelRatio, h / pixelRatio);
        }

        public Vector4 getScissor(Vector4 target)
        {
            var (x, y, w, h) = scissorRect ?? (0, 0, viewport.innerWidth, viewport.innerHeight);
            return target.set(x / pixelRatio, y / pixelRatio, w / pixelRatio, h / pixelRatio);
        }

        public void render(Scene scene, ArrayCamera camera)
        {
            ArgumentNullException.ThrowIfNull(scene);
            ArgumentNullException.ThrowIfNull(camera);
            if (camera.cameras.Count == 0) throw new RenderContractException("THREE_ARRAY_CAMERA", "ArrayCamera.cameras is empty.");
            var (savedViewport, savedScissor, savedTest) = (viewportRect, scissorRect, scissorTest);
            try
            {
                scissorTest = true;
                foreach (var sub in camera.cameras)
                {
                    var rect = sub.viewport ?? throw new RenderContractException("THREE_ARRAY_CAMERA",
                        "Each ArrayCamera sub camera needs camera.viewport = new THREE.Vector4(x, y, width, height).");
                    viewportRect = Rect(rect.x, rect.y, rect.z, rect.w, "setViewport"); // drawing buffer pixels (Three.js)
                    scissorRect = Rect(rect.x, rect.y, rect.z, rect.w, "setScissor");
                    render(scene, sub);
                }
            }
            finally
            {
                (viewportRect, scissorRect, scissorTest) = (savedViewport, savedScissor, savedTest);
            }
        }

        private static (double, double, double, double) Rect(double x, double y, double width, double height, string call)
            => double.IsFinite(x) && double.IsFinite(y) && double.IsFinite(width) && double.IsFinite(height) && width >= 0 && height >= 0
                ? (x, y, width, height)
                : throw new RenderContractException("THREE_VIEWPORT", $"WebGLRenderer.{call} requires finite x, y and width, height ≥ 0.");

        /// <summary>The screen rectangle (top-left pixels) of the next screen draw, or null when it covers the screen.</summary>
        internal RenderViewportRect? ScreenRect()
        {
            int screenWidth = viewport.innerWidth, screenHeight = viewport.innerHeight;
            var area = Pixels(viewportRect, screenWidth, screenHeight);
            if (scissorTest && scissorRect is { } scissor)
            {
                var clip = Pixels(scissor, screenWidth, screenHeight);
                area = area.Intersect(clip);
            }
            if (area.X == 0 && area.Y == 0 && area.Width == screenWidth && area.Height == screenHeight) return null;
            if (area.Width <= 0 || area.Height <= 0)
                throw new RenderContractException("THREE_VIEWPORT", "The screen viewport (and scissor) is empty or outside the screen.");
            return area;
        }

        private static RenderViewportRect Pixels((double X, double Y, double Width, double Height)? rect, int screenWidth, int screenHeight)
        {
            if (rect is not { } r) return new(0, 0, screenWidth, screenHeight);
            int left = Math.Clamp((int)Math.Round(r.X), 0, screenWidth), right = Math.Clamp((int)Math.Round(r.X + r.Width), 0, screenWidth);
            int bottom = Math.Clamp((int)Math.Round(r.Y), 0, screenHeight), top = Math.Clamp((int)Math.Round(r.Y + r.Height), 0, screenHeight);
            return new(left, screenHeight - top, right - left, top - bottom);
        }

        /// <summary>Output views for split-screen draws (and the first screen draw when it has its own rectangle).</summary>
        private void AddSplitViews(ref List<RenderOutputView>? views, bool useInstanceLayers)
        {
            if (commands[mainDraw].ScreenRect is { } mainRect)
                (views ??= []).Insert(0, new(declaration[mainDraw].Id + "-viewport", DrawCamera(mainDraw), mainRect,
                    Layers: useInstanceLayers ? drawLayers[mainDraw] : uint.MaxValue));
        }
    }
}
