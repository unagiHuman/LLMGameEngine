using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Three;
using THREE = Engine.Three.THREE;

// Shared adapter for the generated game-skeleton's host types.
public abstract class ThreeSceneRules<TScene> : IRetainedSceneRules, ISkeletonThreeAssets, ISkeletonPresentationInput, ISkeletonDevicePixels where TScene : THREE.IScene
{
    public sealed class StateData { public long Tick { get; set; } }
    public StateData State { get; set; } = new();
    public PrimitiveScene? Physics { get; internal set; }
    public PrimitiveScene CreatePhysics() => SkeletonPhysics.CreateFloor();
    public void Step(in Input input) => State.Tick++;
    public void Hud(HudLines hud) { }

    static ThreeSceneRules() => Engine.Assets.WebAudio.WebAudioPlayback.ConnectDecoder();
    private ThreeAssetSnapshot? assets;
    private RenderDeviceCapabilities? device;
    private THREE.WebGLRenderer? createdRenderer;
    private THREE.WebGLRenderer renderer => createdRenderer ??= THREE.WebGLRenderer.CreateHostScene<TScene>(assets, hostWindow);
    // J10: the product window's CSS size and devicePixelRatio (null: captures and development sessions, which draw at the
    // window's pixels with devicePixelRatio 1). setSize × setPixelRatio then decide the output size.
    private (double Width, double Height, double DevicePixelRatio)? hostWindow;

    public (int Width, int Height)? FollowWindowPixels(double cssWidth, double cssHeight, double devicePixelRatio)
    {
        hostWindow = (cssWidth, cssHeight, devicePixelRatio);
        return createdRenderer is { FollowsHostWindow: true } r ? r.UpdateHostWindow(cssWidth, cssHeight, devicePixelRatio) : null;
    }

    private void SetDrawSize(SceneDraw draw)
    {
        if (renderer.FollowsHostWindow) renderer.SetDrawingBuffer(draw.Width, draw.Height);
        else renderer.SetViewport(draw.Width, draw.Height);
    }
    public string? ThreeDirectOutput => createdRenderer?.DirectOutput;
    public string? ThreeFrameRejection => createdRenderer?.frameRejection;
    /// <summary>The scene's visible HTML (THREE.document.page) over the frame; null without one.</summary>
    public UiLayer? ThreeHtml(int width, int height) => createdRenderer?.HtmlLayer(width, height, HtmlTextRasterizer.Shared);
    public void CloseThreeAudio() => createdRenderer?.CloseAudio();
    private SceneDraw draw = null!;
    private Action<string, string, THREE.ThreeUniformValue>? uniform;
    private Action<string, float[]>? texture;
    private Action<string?, string, THREE.ThreeUniformValue>? post;

    public void SetThreeAssets(ThreeAssetSnapshot snapshot)
    {
        if (createdRenderer is not null)
            throw new RenderContractException("THREE_ASSET_HOST", "Supply the owned assets before creating the Three scene.");
        assets = snapshot;
    }

    public void SetThreeDeviceCapabilities(RenderDeviceCapabilities capabilities)
    {
        if (ReferenceEquals(device, capabilities) || capabilities.Limits is not { } limits) return;
        renderer.capabilities.SetDeviceLimits(capabilities.MaxTextureAnisotropy,
            limits.MaxImageDimension2D, limits.MaxImageDimensionCube,
            Math.Min(limits.MaxPerStageDescriptorSamplers, limits.MaxPerStageDescriptorSampledImages), limits.MaxVertexInputAttributes);
        capabilities.BindThreeViewColors(renderer);
        device = capabilities;
    }

    public void PresentPointerInput(ReadOnlySpan<Engine.Gameplay.PointerSample> pointers, double wheelSteps)
    {
        foreach (var pointer in pointers) PresentPointerSample(pointer);
        if (wheelSteps != 0) PresentWheelInput(wheelSteps);
    }

    public bool UsesNativePresentationInput => true;

    public void PresentKeyboardInput(Engine.Platform.Windows.WindowKeyEvent key)
        => createdRenderer?.DispatchKeyboard(key.Down, new(key.Code, key.Key, key.Repeat));

    public void PresentWheelInput(double steps) => createdRenderer?.domElement.DispatchWheel(steps);

    public void PresentPointerSample(Engine.Gameplay.PointerSample pointer)
    {
        // The desktop window cancels every pointer when it loses focus: that is the scene window's blur.
        if (pointer.Kind == PointerEventKind.CancelAll)
        {
            createdRenderer?.domElement.CancelTouches();
            createdRenderer?.DispatchBlur();
            return;
        }
        bool touch = pointer.Pointer.Source == InputSource.Touch;
        if (createdRenderer?.domElement is not { } surface || !touch && pointer.Pointer.Source != InputSource.Mouse ||
            (pointer.SurfaceHeight <= 0 && pointer.Kind is PointerEventKind.Down or PointerEventKind.Move)) return;
        var action = pointer.Kind switch
        {
            PointerEventKind.Down => THREE.PointerAction.Down,
            PointerEventKind.Up => THREE.PointerAction.Up,
            PointerEventKind.Move => THREE.PointerAction.Move,
            _ => THREE.PointerAction.Cancel
        };
        var button = pointer.Button switch
        {
            PointerButton.Middle => THREE.MouseButton.Middle,
            PointerButton.Secondary => THREE.MouseButton.Right,
            _ => THREE.MouseButton.Left
        };
        // J10: the window reports device pixels; the page sees CSS pixels (clientX = device pixels / devicePixelRatio).
        double scale = hostWindow?.DevicePixelRatio ?? 1;
        surface.DispatchPointer(new(action, button, pointer.Position.X / scale, pointer.Position.Y / scale, pointer.SurfaceHeight / scale)
        {
            // The mouse is pointer 1, as in browsers; each finger has its own number.
            pointerId = touch ? pointer.Pointer.Id + 2 : 1,
            pointerType = touch ? "touch" : "mouse"
        });
    }

    public void SetupScene(SceneDraw draw)
    {
        // Replay the same declaration as the shader cooker. The requested view belongs
        // to the first presented UpdateScene, even when starting at a nonzero tick.
        createdRenderer ??= THREE.WebGLRenderer.CreateScene<TScene>(assets, null, draw.RenderBudget, hostWindow);
        renderer.CapturePrograms();
        SetDrawSize(draw);
        draw.Camera = renderer.Setup(draw.Builder, draw.RenderBudget);
        draw.SceneLighting = renderer.SceneLighting;
        draw.Environment = renderer.SceneEnvironment;
        draw.EnvironmentBackground = renderer.SceneEnvironmentBackground;
    }

    public void UpdateScene(SceneDraw draw)
    {
        // Values go through SceneDraw's public setters: a development session compiles this file apart from SceneDraw.
        this.draw = draw;
        renderer.SetCaptureView(draw.CaptureView);
        SetDrawSize(draw);
        double milliseconds = State.Tick * (1000.0 / 64);
        renderer.AdvanceAudio(milliseconds / 1000);
        uniform ??= SetUniform;
        draw.Camera = draw.Presentation is { } frames
            ? frames.Update(renderer, draw.Builder, milliseconds, uniform)
            : renderer.Update(draw.Builder, milliseconds, uniform);
        draw.SceneLighting = renderer.SceneLighting;
        draw.Environment = renderer.SceneEnvironment;
        draw.EnvironmentBackground = renderer.SceneEnvironmentBackground;
        draw.Views = draw.Presentation is { } owner ? owner.Views : renderer.SceneViews();
        renderer.UpdateTextures(texture ??= SetDataTexture);
        renderer.UpdatePostValues(post ??= SetPostValue);
        renderer.FollowAudio();
    }

    private void SetUniform(string program, string name, THREE.ThreeUniformValue value)
    {
        var v = value.Value;
        switch (value.Type)
        {
            case ShaderValueType.Float: draw.SetMaterialShaderValue(program, name, v.X); break;
            case ShaderValueType.Float2: draw.SetMaterialShaderValue(program, name, new System.Numerics.Vector2(v.X, v.Y)); break;
            case ShaderValueType.Float3: draw.SetMaterialShaderValue(program, name, new System.Numerics.Vector3(v.X, v.Y, v.Z)); break;
            case ShaderValueType.Float4: draw.SetMaterialShaderValue(program, name, v); break;
            case ShaderValueType.Bool: draw.SetMaterialShaderValue(program, name, v.X != 0); break;
            default: throw Unsupported(name, value.Type);
        }
    }

    private void SetDataTexture(string id, float[] data) => draw.SetDataTexture(id, data);

    private void SetPostValue(string? pass, string name, THREE.ThreeUniformValue value)
    {
        var v = value.Value;
        if (pass is null)
        {
            switch (value.Type)
            {
                case ShaderValueType.Float: draw.SetPostShaderValue(name, v.X); break;
                case ShaderValueType.Float2: draw.SetPostShaderValue(name, new System.Numerics.Vector2(v.X, v.Y)); break;
                case ShaderValueType.Float3: draw.SetPostShaderValue(name, new System.Numerics.Vector3(v.X, v.Y, v.Z)); break;
                case ShaderValueType.Float4: draw.SetPostShaderValue(name, v); break;
                case ShaderValueType.Bool: draw.SetPostShaderValue(name, v.X != 0); break;
                default: throw Unsupported(name, value.Type);
            }
            return;
        }
        switch (value.Type)
        {
            case ShaderValueType.Float: draw.SetShaderValue(pass, name, v.X); break;
            case ShaderValueType.Float2: draw.SetShaderValue(pass, name, new System.Numerics.Vector2(v.X, v.Y)); break;
            case ShaderValueType.Float3: draw.SetShaderValue(pass, name, new System.Numerics.Vector3(v.X, v.Y, v.Z)); break;
            case ShaderValueType.Float4: draw.SetShaderValue(pass, name, v); break;
            case ShaderValueType.Bool: draw.SetShaderValue(pass, name, v.X != 0); break;
            default: throw Unsupported(name, value.Type);
        }
    }

    private static RenderContractException Unsupported(string name, ShaderValueType type)
        => new("THREE_UNIFORM_TYPE", $"Uniform '{name}' has type {type}; ThreeScene values support float, vec2, vec3, vec4 and bool.");

    public void Describe(SceneDraw draw)
    {
        SetupScene(draw);
        UpdateScene(draw);
    }

    public void Inspect(JsonFields fields)
    {
        if (createdRenderer is null) return;
        fields.Add("threeDeclarationRebuilds", renderer.declarationRebuilds);
        fields.Add("threeTopologyEdits", renderer.topologyEdits);
        fields.Add("threeReplans", renderer.threeReplans);
        fields.Add("threePlanCacheHits", renderer.threePlanCacheHits);
        fields.Add("threeLastReplanMilliseconds", renderer.threeLastReplanMilliseconds);
        if (renderer.lastDiagnostic is { } diagnostic) fields.Add("threeDiagnostic", diagnostic);
    }
}
