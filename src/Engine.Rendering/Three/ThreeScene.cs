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
        private readonly EventListeners<KeyboardEvent> keyboard = new();
        private readonly List<Action> resizeListeners = [];
        private readonly List<Action> blurListeners = [];
        private readonly HashSet<string> heldModifiers = new(StringComparer.Ordinal);
        internal (bool Shift, bool Control, bool Alt, bool Meta) Modifiers =>
            (Held("ShiftLeft", "ShiftRight"), Held("ControlLeft", "ControlRight"), Held("AltLeft", "AltRight"), Held("MetaLeft", "MetaRight"));
        private bool Held(string left, string right) => heldModifiers.Contains(left) || heldModifiers.Contains(right);
        public double innerWidth { get; private set; } = innerWidth;
        public double innerHeight { get; private set; } = innerHeight;
        public double devicePixelRatio => 1;
        public Location location { get; internal set; }

        internal void SetExtent(double width, double height)
            => (innerWidth, innerHeight) = (width, height);

        public void Deconstruct(out double innerWidth, out double innerHeight)
            => (innerWidth, innerHeight) = (this.innerWidth, this.innerHeight);

        /// <summary>resize, or blur (the game window lost keyboard focus; held keys get no keyup).</summary>
        public void addEventListener(string type, Action callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            var listeners = Listeners(type);
            if (!listeners.Contains(callback)) listeners.Add(callback);
        }

        public void removeEventListener(string type, Action callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            Listeners(type).Remove(callback);
        }

        private List<Action> Listeners(string type) => type switch
        {
            "resize" => resizeListeners,
            "blur" => blurListeners,
            _ => throw ThreeContract.Unsupported($"window event '{type}'", "Use resize or blur.")
        };

        public void addEventListener(string type, Action<KeyboardEvent> callback)
            => keyboard.Add(KeyboardType(type), callback);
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
    internal sealed record CookLimits(uint Texture, uint Volume, uint Layers, uint UniformBytes, uint Attributes);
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
    }

    public sealed partial class WebGLRenderer
    {
        private (int innerWidth, int innerHeight) lastViewport = (1280, 720);
        private CreatedResources? createdResources;
        private string? requestedView;
        private Window sceneWindow = new(1280, 720);

        public WebGLRenderer() => lastCreatedRenderer = this;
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
                if (!LegacyScreenFxaa && composer is { Registered.Count: > 1 }) return composer.Target?.samples ?? 0;
                if (!LegacyScreenFxaa && declaration[mainDraw].Scene == presentationScene) return 0;
                return declaration[mainDraw].Target?.samples ?? ScreenSamples;
            }
        }

        internal bool ImplicitFxaa => LegacyScreenFxaa && !HasComposer && MainSamples == 0 && Antialias != false;

        public void setSize(double width, double height)
        {
            if (Math.Floor(width) != viewport.innerWidth || Math.Floor(height) != viewport.innerHeight)
                throw new Engine.Rendering.RenderContractException("THREE_WINDOW_SIZE",
                    "The Windows host owns the backbuffer size. Use window.innerWidth and window.innerHeight.");
        }

        public double getPixelRatio() => 1;
        /// <summary>The host window size in pixels (the same values as window.innerWidth/innerHeight).</summary>
        public Vector2 getSize(Vector2 target)
            => (target ?? throw new ArgumentNullException(nameof(target))).set(viewport.innerWidth, viewport.innerHeight);
        public Vector2 getDrawingBufferSize(Vector2 target) => getSize(target);
        public void setPixelRatio(double ratio)
        {
            if (ratio != 1)
                throw ThreeContract.Unsupported($"WebGLRenderer.setPixelRatio({ratio})", "The desktop window already reports physical pixels. Use ratio 1.");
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

        /// <summary>Create an author scene with the host's initial requested view.</summary>
        public static WebGLRenderer CreateScene<TScene>(ThreeAssetSnapshot? assets, string? captureView) where TScene : IScene
            => CreateScene<TScene>(assets, captureView, CurrentDataBudget);

        /// <summary>Create a scene with the texture declaration policy recorded by the game Cook.</summary>
        public static WebGLRenderer CreateScene<TScene>(ThreeAssetSnapshot? assets, string? captureView,
            Engine.Rendering.RenderBudgetPolicy? dataBudget) where TScene : IScene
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
                currentWindow = sceneWindow;
                var renderer = TScene.Create();
                renderer.createdResources = resources;
                renderer.requestedView = captureView;
                sceneWindow.SetExtent(renderer.viewport.innerWidth, renderer.viewport.innerHeight);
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
