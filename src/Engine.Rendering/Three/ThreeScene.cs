namespace Engine.Three;

public static partial class THREE
{
    /// <summary>One scene factory shared by Cook and the game.</summary>
    public interface IScene
    {
        static abstract WebGLRenderer Create();
    }

    public readonly record struct Window(double innerWidth, double innerHeight)
    {
        public double devicePixelRatio => 1;
        public Location location { get; internal init; }

        public void addEventListener(string type, Action callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            if (type != "resize" || resizeRegistration is null)
                throw ThreeContract.Unsupported($"window.addEventListener('{type}')", "Register resize callbacks while creating ThreeScene.");
            resizeRegistration.Add(callback);
        }
    }

    /// <summary>The query string supplied by the host for a scene's requested view.</summary>
    public readonly struct Location
    {
        private readonly string? query;
        internal Location(string captureView) => query = "?view=" + Uri.EscapeDataString(captureView);
        public string search => query ?? "";
    }

    [ThreadStatic] private static Window? currentWindow;
    [ThreadStatic] private static Location currentLocation;
    [ThreadStatic] private static List<Action>? resizeRegistration;
    [ThreadStatic] private static CreatedResources? resourceRegistration;

    private sealed class CreatedResources
    {
        internal readonly List<ShaderMaterial> Materials = [];
        internal readonly List<MeshColorMaterial> ForwardMaterials = [];
        internal readonly List<WebGLRenderTarget> Targets = [];
        internal readonly List<WebGLCubeRenderTarget> CubeTargets = [];
        internal readonly List<DataTexture> Textures = [];
        internal readonly List<ImageTexture> Images = [];
        internal readonly List<HDRTexture> Environments = [];
    }

    /// <summary>Host window context for scene creation and callbacks. Cook uses 1280 × 720 and an empty query.</summary>
    public static Window window => (currentWindow ?? new(1280, 720)) with { location = currentLocation };

    public sealed class WebGLRendererParameters
    {
        public bool antialias { get; init; }
    }

    public sealed partial class WebGLRenderer
    {
        private IReadOnlyList<Action> resizeListeners = [];
        private Window lastViewport = new(1280, 720);
        private CreatedResources? createdResources;
        private string? requestedView;
        private Location sceneLocation;

        public WebGLRenderer() { }
        public WebGLRenderer(WebGLRendererParameters parameters)
            => Antialias = (parameters ?? throw new ArgumentNullException(nameof(parameters))).antialias;

        /// <summary>Explicit resize and antialias requests use the desktop host's viewport and FXAA.</summary>
        public bool? Antialias { get; }

        public void setSize(double width, double height)
        {
            if (Math.Floor(width) != viewport.innerWidth || Math.Floor(height) != viewport.innerHeight)
                throw new Engine.Rendering.RenderContractException("THREE_WINDOW_SIZE",
                    "The Windows host owns the backbuffer size. Use window.innerWidth and window.innerHeight.");
        }

        public double getPixelRatio() => 1;
        public void setPixelRatio(double ratio)
        {
            if (ratio != 1)
                throw ThreeContract.Unsupported($"WebGLRenderer.setPixelRatio({ratio})", "The desktop window already reports physical pixels. Use ratio 1.");
        }

        /// <summary>Set the host's view for the next animation callback. An empty view clears the query.</summary>
        public void SetCaptureView(string? captureView)
        {
            if (string.Equals(requestedView, captureView, StringComparison.Ordinal)) return;
            sceneLocation = string.IsNullOrEmpty(captureView) ? default : new(captureView);
            requestedView = captureView;
        }

        /// <summary>Create an author scene and attach its resize callbacks to the returned renderer.</summary>
        public static WebGLRenderer CreateScene<TScene>() where TScene : IScene => CreateScene<TScene>(null);

        public static WebGLRenderer CreateScene<TScene>(ThreeAssetSnapshot? assets) where TScene : IScene
            => CreateScene<TScene>(assets, null);

        /// <summary>Create an author scene with the host's initial requested view.</summary>
        public static WebGLRenderer CreateScene<TScene>(ThreeAssetSnapshot? assets, string? captureView) where TScene : IScene
        {
            var previous = resizeRegistration;
            var previousResources = resourceRegistration;
            var previousAssets = productAssets;
            var previousLocation = currentLocation;
            var listeners = new List<Action>();
            var resources = new CreatedResources();
            resizeRegistration = listeners;
            resourceRegistration = resources;
            productAssets = assets;
            try
            {
                var location = string.IsNullOrEmpty(captureView) ? default : new Location(captureView);
                currentLocation = location;
                var renderer = TScene.Create();
                renderer.resizeListeners = listeners.ToArray();
                renderer.createdResources = resources;
                renderer.requestedView = captureView;
                renderer.sceneLocation = location;
                return renderer;
            }
            finally
            {
                resizeRegistration = previous;
                resourceRegistration = previousResources;
                productAssets = previousAssets;
                currentLocation = previousLocation;
            }
        }
    }
}
