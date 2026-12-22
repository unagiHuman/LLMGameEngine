namespace Engine.Three;

public static partial class THREE
{
    /// <summary>One scene factory shared by Cook and the game.</summary>
    public interface IScene
    {
        static abstract WebGLRenderer Create();
    }

    public sealed class Window(double innerWidth, double innerHeight)
    {
#if SHADER_DEVELOPMENT_WORKER
        internal DevelopmentGui? Gui;
#endif
        internal WebAudio.Session? Audio;
        internal HtmlPage? Html;
        private readonly EventListeners<KeyboardEvent> keyboard = new();
        private readonly List<Action> resizeListeners = [];
        private readonly List<Action> blurListeners = [];
        private readonly HashSet<string> heldModifiers = new(StringComparer.Ordinal);
        internal (bool Shift, bool Control, bool Alt, bool Meta) Modifiers =>
            (Held("ShiftLeft", "ShiftRight"), Held("ControlLeft", "ControlRight"), Held("AltLeft", "AltRight"), Held("MetaLeft", "MetaRight"));
        private bool Held(string left, string right) => heldModifiers.Contains(left) || heldModifiers.Contains(right);
        public double innerWidth { get; private set; } = innerWidth;
        public double innerHeight { get; private set; } = innerHeight;
        /// <summary>Device pixels per CSS pixel: the display's scale when the host window is per-monitor DPI aware
        /// (J10; a game-three product window), else 1 (captures, development sessions and older hosts).</summary>
        public double devicePixelRatio { get; private set; } = 1;
        public Location location { get; internal set; }

        internal void SetExtent(double width, double height, double ratio = 1)
            => (innerWidth, innerHeight, devicePixelRatio) = (width, height, ratio);

        public void Deconstruct(out double innerWidth, out double innerHeight)
            => (innerWidth, innerHeight) = (this.innerWidth, this.innerHeight);

        /// <summary>resize, or blur (the game window lost keyboard focus; held keys get no keyup).</summary>
        public void addEventListener(string type, Action callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            if (DomElement.IsPointer(type))
            {
                Action<PointerEvent> wrapped = _ => callback();
                if (pointerCallbacks.TryAdd((type, callback), wrapped)) addEventListener(type, wrapped);
                return;
            }
            var listeners = Listeners(type);
            if (!listeners.Contains(callback)) listeners.Add(callback);
        }

        public void removeEventListener(string type, Action callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            if (DomElement.IsPointer(type))
            {
                if (pointerCallbacks.Remove((type, callback), out var wrapped)) removeEventListener(type, wrapped);
                return;
            }
            Listeners(type).Remove(callback);
        }

        private readonly Dictionary<(string Type, Action Callback), Action<PointerEvent>> pointerCallbacks = [];

        /// <summary>Pointer events bubble from the canvas to the window in a browser: they come after
        /// the listeners of the canvas or of the HTML element under the pointer, unless one of those called stopPropagation.</summary>
        public void addEventListener(string type, Action<PointerEvent> callback) => document.body.WindowPointer.Add(DomElement.PointerType(type), callback);
        public void removeEventListener(string type, Action<PointerEvent> callback) => document.body.WindowPointer.Remove(DomElement.PointerType(type), callback);
        public void addEventListener(string type, Action<WheelEvent> callback) => document.body.WindowWheel.Add(DomElement.WheelType(type), callback);
        public void removeEventListener(string type, Action<WheelEvent> callback) => document.body.WindowWheel.Remove(DomElement.WheelType(type), callback);

        private List<Action> Listeners(string type) => type switch
        {
            "resize" => resizeListeners,
            "blur" => blurListeners,
            _ => throw ThreeContract.Unsupported($"window event '{type}'", "Use resize, blur or a pointer event.")
        };

        // e => ... without a parameter type stays a keyboard listener.
        [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
        public void addEventListener(string type, Action<KeyboardEvent> callback)
            => keyboard.Add(KeyboardType(type), callback);
        [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
        public void removeEventListener(string type, Action<KeyboardEvent> callback)
            => keyboard.Remove(KeyboardType(type), callback);

        private static string KeyboardType(string type) => type is "keydown" or "keyup"
            ? type : throw ThreeContract.Unsupported($"window event '{type}'", "Use keydown or keyup.");

        internal void DispatchResize()
        {
            foreach (var callback in resizeListeners.ToArray())
                if (resizeListeners.Contains(callback)) callback();
        }

        internal void DispatchBlur()
        {
            heldModifiers.Clear();
            var previous = currentWindow;
            currentWindow = this;
            try
            {
                foreach (var callback in blurListeners.ToArray())
                    if (blurListeners.Contains(callback)) callback();
            }
            finally { currentWindow = previous; }
        }

        internal void DispatchKeyboard(bool down, KeyboardEvent input)
        {
            if (input.code is "ShiftLeft" or "ShiftRight" or "ControlLeft" or "ControlRight" or "AltLeft" or "AltRight" or "MetaLeft" or "MetaRight")
            {
                if (down) heldModifiers.Add(input.code);
                else heldModifiers.Remove(input.code);
            }
            var previous = currentWindow;
            currentWindow = this;
            try { keyboard.Dispatch(down ? "keydown" : "keyup", input); }
            finally { currentWindow = previous; }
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
#if SHADER_DEVELOPMENT_WORKER
    internal static DevelopmentGui SceneGui =>
        (currentWindow ?? throw new InvalidOperationException("THREE_GUI_SCENE: register controls in IScene.Create().")).Gui ??= new();
#endif
    [ThreadStatic] private static WebGLRenderer? lastCreatedRenderer;
    [ThreadStatic] private static Window? fallbackWindow;
    [ThreadStatic] private static bool inAnimationCallback;
    [ThreadStatic] private static CreatedResources? resourceRegistration;
    [ThreadStatic] internal static Engine.Rendering.RenderBudgetPolicy? CurrentDataBudget;
    // Only the Cook thread has physical limits during declaration. Playback checks the
    // packed buffers and actual images on the device that owns them.
    internal sealed record CookLimits(uint Texture, uint Volume, uint Layers, uint UniformBytes, uint Attributes, uint Varyings);
    [ThreadStatic] internal static CookLimits? CurrentLimits;
    internal static long InputLimit => CurrentDataBudget?.InputBytes ?? Engine.Rendering.RenderBudgetPolicy.DefaultInputBytes;
    internal const string DataBudgetHint =
        "Reduce input, free device memory, or remove a lower skeleton-three-data-budget.txt limit and rebuild or restart.";

    internal static DataBudgetScope UseDataBudget(Engine.Rendering.RenderBudgetPolicy? budget, CookLimits? limits = null)
        => new(budget, limits ?? CurrentLimits);

    internal readonly struct DataBudgetScope : IDisposable
    {
        private readonly Engine.Rendering.RenderBudgetPolicy? previous;
        private readonly CookLimits? previousLimits;
        internal DataBudgetScope(Engine.Rendering.RenderBudgetPolicy? budget, CookLimits? limits)
        {
            previousLimits = CurrentLimits;
            CurrentLimits = limits;
            previous = CurrentDataBudget;
            CurrentDataBudget = budget;
        }
        public void Dispose() => (CurrentDataBudget, CurrentLimits) = (previous, previousLimits);
    }

    private sealed class CreatedResources
    {
        internal readonly List<ShaderMaterial> Materials = [];
        internal readonly List<MeshColorMaterial> ForwardMaterials = [];
        internal readonly List<BillboardMaterial> BillboardMaterials = [];
        internal readonly List<WebGLRenderTarget> Targets = [];
        internal readonly List<WebGLCubeRenderTarget> CubeTargets = [];
        internal readonly List<DataTexture> Textures = [];
        internal readonly List<ImageTexture> Images = [];
        internal readonly List<HDRTexture> Environments = [];
        internal long DataTextureBytes;
    }

    /// <summary>Host window context for scene creation and callbacks. Cook uses 1280 × 720 and an empty query.</summary>
    public static Window window => currentWindow ?? (fallbackWindow ??= new(1280, 720));

    public sealed class WebGLRendererParameters
    {
        /// <summary>Multisample the screen (normally 4x). Off by default. Targets have their own samples.</summary>
        public bool antialias { get; init; }
        /// <summary>Optional desktop screen MSAA override (2, 4 or 8). Zero lets the device choose.</summary>
        public int samples { get; init; }

        // The browser context options. The engine's screen is opaque, has depth and no stencil, and is redrawn every frame:
        // the values that ask for that are accepted, and others stop here instead of being ignored.
        public bool alpha { get; init => field = Only(value, false, "alpha", "The game window is opaque; draw a background."); }
        public bool depth { get; init => field = Only(value, true, "depth", "Set depthTest and depthWrite to false on the material."); } = true;
        public bool stencil { get; init => field = Only(value, false, "stencil", "Use a mask texture or discard."); }
        public bool premultipliedAlpha { get; init => field = Only(value, true, "premultipliedAlpha", "The game window is opaque."); } = true;
        public bool preserveDrawingBuffer { get; init => field = Only(value, false, "preserveDrawingBuffer", "Keep the picture in a WebGLRenderTarget."); }
        public bool logarithmicDepthBuffer { get; init => field = Only(value, false, "logarithmicDepthBuffer", "Raise camera.near."); }
        /// <summary>default, high-performance or low-power. A browser hint; the engine chooses the device itself.</summary>
        public string powerPreference
        {
            get;
            init => field = value is "default" or "high-performance" or "low-power" ? value
                : throw ThreeContract.Unsupported($"WebGLRenderer powerPreference '{value}'", "Use default, high-performance or low-power.");
        } = "default";

        private static bool Only(bool value, bool supported, string name, string hint) => value == supported ? value
            : throw ThreeContract.Unsupported($"WebGLRenderer {name}: {(value ? "true" : "false")}", hint);
    }

    public sealed partial class WebGLRenderer
    {
        private (int innerWidth, int innerHeight) lastViewport = (1280, 720);
        private CreatedResources? createdResources;
        private string? requestedView;
        private Window sceneWindow = new(1280, 720);

        // J10: set while CreateScene runs Create() for a host that follows the drawing buffer.
        [ThreadStatic] private static bool hostWindowFollows;

        public WebGLRenderer() { lastCreatedRenderer = this; FollowHostWindow(); }

        private void FollowHostWindow()
        {
            if (!hostWindowFollows || currentWindow is not { } host) return;
            hostFollowsDrawingBuffer = true;
            sceneWindow = host;
        }
        public WebGLRenderer(WebGLRendererParameters parameters)
        {
            Antialias = (parameters ?? throw new ArgumentNullException(nameof(parameters))).antialias;
            if (parameters.samples != 0 && (!parameters.antialias || parameters.samples is not (2 or 4 or 8)))
                throw new Engine.Rendering.RenderContractException("THREE_SCREEN_SAMPLES",
                    "Use antialias = true with 2, 4 or 8 samples, or omit samples for device selection.");
            if (Antialias == true)
            {
                int automatic = (int)(CurrentDataBudget?.ThreeCapabilities?.ScreenSamples ?? 4);
                ScreenSamples = parameters.samples != 0 ? parameters.samples :
                    LegacyScreenFxaa || automatic == 1 ? 0 : automatic;
            }
            lastCreatedRenderer = this;
            FollowHostWindow();
        }

        /// <summary>The screen request. Null denotes the parameterless constructor.</summary>
        public bool? Antialias { get; }
        internal bool LegacyScreenFxaa { get; } = CurrentDataBudget?.ThreeCapabilities?.LegacyScreenFxaa == true;
        internal int ScreenSamples { get; }

        // The Forward scene can be an input to a later fullscreen pass. Such
        // passes cover every sample with the same value, so their terminal
        // resolve is an identity. Never multisample the input on their behalf.
        internal int MainSamples
        {
            get
            {
                CapturePrograms();
                if (composer?.SamplingPass is not null) return 0;
                if (!LegacyScreenFxaa && composer is { Registered.Count: > 1 }) return composer.Target?.samples ?? 0;
                if (!LegacyScreenFxaa && declaration[mainDraw].Scene == presentationScene) return 0;
                return declaration[mainDraw].Target?.samples ?? ScreenSamples;
            }
        }

        internal bool ImplicitFxaa => LegacyScreenFxaa && !HasComposer && MainSamples == 0 && Antialias != false;

        // J10: with a host that follows the drawing buffer (CreateScene with the host window), setSize and
        // setPixelRatio have the Three.js meaning: the drawing buffer is floor(size × pixelRatio) and the host's output
        // follows it; the canvas fills the window (the presenter scales the buffer into it). Before setSize the size is
        // the window's CSS size (the desktop canvas fills the window; Three.js starts at 300 × 150).
        private double pixelRatio = 1;
        private (double Width, double Height)? canvasSize;
        private bool hostFollowsDrawingBuffer;

        public void setSize(double width, double height) => setSize(width, height, true);
        /// <summary>updateStyle has no effect: the desktop canvas always fills the window.</summary>
        public void setSize(double width, double height, bool updateStyle)
        {
            if (hostFollowsDrawingBuffer)
            {
                if (!double.IsFinite(width) || !double.IsFinite(height) || width < 0 || height < 0)
                    throw new Engine.Rendering.RenderContractException("THREE_WINDOW_SIZE", $"setSize({width}, {height}): finite sizes of 0 or more.");
                canvasSize = (width, height);
                viewportRect = null; // Three.js: setSize also sets the viewport to the whole canvas
                return;
            }
            if (Math.Floor(width) != viewport.innerWidth || Math.Floor(height) != viewport.innerHeight)
                throw new Engine.Rendering.RenderContractException("THREE_WINDOW_SIZE",
                    "This host owns the backbuffer size (regenerate ThreeSceneRules.cs from the SDK for setSize with any size). Use window.innerWidth and window.innerHeight.");
        }

        public double getPixelRatio() => pixelRatio;
        /// <summary>The canvas size in CSS pixels: the setSize values, else the window's (window.innerWidth/innerHeight).</summary>
        public Vector2 getSize(Vector2 target)
        {
            ArgumentNullException.ThrowIfNull(target);
            if (!hostFollowsDrawingBuffer) return target.set(viewport.innerWidth, viewport.innerHeight);
            var (w, h) = CanvasSize;
            return target.set(Math.Floor(w), Math.Floor(h));
        }
        /// <summary>floor(size × pixelRatio), as Three.js. The host's output follows it from the next frame.</summary>
        public Vector2 getDrawingBufferSize(Vector2 target)
        {
            ArgumentNullException.ThrowIfNull(target);
            var (w, h) = DrawingBufferRequest;
            return target.set(w, h);
        }
        public void setPixelRatio(double ratio)
        {
            if (hostFollowsDrawingBuffer)
            {
                if (!double.IsFinite(ratio) || ratio <= 0)
                    throw ThreeContract.Unsupported($"WebGLRenderer.setPixelRatio({ratio})", "Use a finite ratio above 0, normally window.devicePixelRatio.");
                pixelRatio = ratio;
                viewportRect = null; // Three.js: setPixelRatio calls setSize, which sets the whole-canvas viewport
                return;
            }
            if (ratio != 1)
                throw ThreeContract.Unsupported($"WebGLRenderer.setPixelRatio({ratio})",
                    "This host draws at the window's pixels (devicePixelRatio 1): use ratio 1, or regenerate ThreeSceneRules.cs from the SDK.");
        }

        private (double Width, double Height) CanvasSize => canvasSize ?? (sceneWindow.innerWidth, sceneWindow.innerHeight);

        /// <summary>J10: the drawing buffer the scene asks for (floor(setSize × setPixelRatio)); the host's output follows it.
        /// The viewport size itself until the host follows the drawing buffer.</summary>
        public (int Width, int Height) DrawingBufferRequest
        {
            get
            {
                if (!hostFollowsDrawingBuffer) return viewport;
                var (w, h) = CanvasSize;
                return ((int)Math.Floor(w * pixelRatio), (int)Math.Floor(h * pixelRatio));
            }
        }

        /// <summary>Deliver a focused desktop key event to this scene's window.</summary>
        public void DispatchKeyboard(bool down, KeyboardEvent input) => sceneWindow.DispatchKeyboard(down, input);

        /// <summary>Deliver a desktop focus loss to this scene's window as its blur event.</summary>
        public void DispatchBlur() => sceneWindow.DispatchBlur();

        /// <summary>Set the host's view for the next animation callback. An empty view clears the query.</summary>
        public void SetCaptureView(string? captureView)
        {
            if (string.Equals(requestedView, captureView, StringComparison.Ordinal)) return;
            sceneWindow.location = string.IsNullOrEmpty(captureView) ? default : new(captureView);
            requestedView = captureView;
        }

#if SHADER_DEVELOPMENT_WORKER
        // The existing generated adapter calls CreateScene from SetupScene. Allow
        // exactly one matching call on the owner thread to take the prepared scene.
        [ThreadStatic] private static PreparedSetup? preparedSetup;
        private sealed record PreparedSetup(Type Scene, Engine.Rendering.RenderBudgetPolicy? Budget,
            WebGLRenderer Renderer, Action Taken) : IDisposable
        {
            public void Dispose() { if (ReferenceEquals(preparedSetup, this)) preparedSetup = null; }
        }

        internal static IDisposable BeginDevelopmentSetup(Type scene, Engine.Rendering.RenderBudgetPolicy? budget,
            WebGLRenderer renderer, Action taken)
        {
            if (preparedSetup is not null) throw new InvalidOperationException("THREE_SETUP_PENDING");
            return preparedSetup = new(scene, budget, renderer, taken);
        }
#endif

        /// <summary>Create an author scene and attach its resize callbacks to the returned renderer.</summary>
        public static WebGLRenderer CreateScene<TScene>() where TScene : IScene => CreateScene<TScene>(null);

        public static WebGLRenderer CreateScene<TScene>(ThreeAssetSnapshot? assets) where TScene : IScene
            => CreateScene<TScene>(assets, null);

        /// <summary>J10: create a scene for a host that follows the drawing buffer (see the overload with a data budget).</summary>
        public static WebGLRenderer CreateHostScene<TScene>(ThreeAssetSnapshot? assets, (double Width, double Height, double DevicePixelRatio)? hostWindow) where TScene : IScene
            => CreateScene<TScene>(assets, null, CurrentDataBudget, hostWindow);

        /// <summary>Create an author scene with the host's initial requested view.</summary>
        public static WebGLRenderer CreateScene<TScene>(ThreeAssetSnapshot? assets, string? captureView) where TScene : IScene
            => CreateScene<TScene>(assets, captureView, CurrentDataBudget);

        /// <summary>Create a scene with the texture declaration policy recorded by the game Cook.</summary>
        public static WebGLRenderer CreateScene<TScene>(ThreeAssetSnapshot? assets, string? captureView,
            Engine.Rendering.RenderBudgetPolicy? dataBudget) where TScene : IScene
            => CreateScene<TScene>(assets, captureView, dataBudget, null);

        /// <summary>J10: create a scene for a host that follows the drawing buffer. <paramref name="hostWindow"/> is the window's
        /// CSS size and devicePixelRatio, seen by Create(); setSize and setPixelRatio then take any value (see UpdateHostWindow).</summary>
        public static WebGLRenderer CreateScene<TScene>(ThreeAssetSnapshot? assets, string? captureView,
            Engine.Rendering.RenderBudgetPolicy? dataBudget, (double Width, double Height, double DevicePixelRatio)? hostWindow) where TScene : IScene
        {
#if SHADER_DEVELOPMENT_WORKER
            if (preparedSetup is { } setup && setup.Scene == typeof(TScene) && assets is null &&
                captureView is null && Equals(dataBudget, setup.Budget))
            {
                preparedSetup = null;
                setup.Taken();
                return setup.Renderer;
            }
#endif
            using var declarationBudget = UseDataBudget(dataBudget);
            var previousResources = resourceRegistration;
            var previousAssets = productAssets;
            var previousWindow = currentWindow;
            var resources = new CreatedResources();
            resourceRegistration = resources;
            productAssets = assets;
            try
            {
                var sceneWindow = new Window(1280, 720)
                {
                    location = string.IsNullOrEmpty(captureView) ? default : new(captureView)
                };
                if (hostWindow is { } host) sceneWindow.SetExtent(host.Width, host.Height, host.DevicePixelRatio);
                currentWindow = sceneWindow;
                hostWindowFollows = hostWindow is not null;
                WebGLRenderer renderer;
                try { renderer = TScene.Create(); }
                finally { hostWindowFollows = false; }
                renderer.createdResources = resources;
                renderer.requestedView = captureView;
                if (hostWindow is not null) renderer.sceneWindow = sceneWindow;
                else sceneWindow.SetExtent(renderer.viewport.innerWidth, renderer.viewport.innerHeight);
                renderer.sceneWindow = sceneWindow;
                renderer.domElement.SceneWindow = sceneWindow;
                return renderer;
            }
            finally
            {
                resourceRegistration = previousResources;
                productAssets = previousAssets;
                currentWindow = previousWindow;
            }
        }
    }
}
