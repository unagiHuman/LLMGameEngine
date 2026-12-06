using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Fullscreen triangle using the standard vUv (or uv) input and a fragment shader.</summary>
    public sealed class FullScreenQuad(ShaderMaterial material)
    {
        public ShaderMaterial material { get; set; } = material;
        public void render(WebGLRenderer renderer) => renderer.RenderQuad(this);
    }

    /// <summary>A captured scene or fullscreen draw. The destination and shader layout are frozen at Cook.</summary>
    public sealed record ThreeDraw(string Id, WebGLRenderTarget? Target, Scene? Scene, PerspectiveCamera? Camera,
        ShaderMaterial? Material, N.Vector4? ClearColor)
    {
        internal bool LoadsTarget { get; init; }
        internal N.Matrix4x4 View { get; init; }
        internal N.Matrix4x4 Projection { get; init; }
        internal ForwardCamera? RenderCamera { get; init; }
        internal HashSet<Object3D>? Hidden { get; init; }
        internal string Label => (Scene is null ? "quad" : "render(scene, camera)") +
            (Target is { } target ? $" → target {target.width}×{target.height}" : " → screen");
    }

    public sealed partial class WebGLRenderer
    {
        private readonly List<ThreeDraw> commands = [];
        private ThreeDraw[] declaration = [];
        private WebGLRenderTarget? activeTarget;
        private N.Vector4? clearColor;
        private N.Vector4? explicitClearColor;
        private bool clearRequested;
        private int mainDraw;
        private int[] groupEnds = [];
        private bool usesOffscreenCameras;
        private readonly Dictionary<WebGLRenderTarget, (TextureLayout Format, DepthTexture? Depth, int Width, int Height)> targetLayouts = new();

        public bool autoClear { get; set; } = true;

        public void setRenderTarget(WebGLRenderTarget? target)
        {
            if (clearRequested && target != activeTarget)
                throw ThreeContract.Unsupported("WebGLRenderer.clear() without a following draw to that target");
            activeTarget = target;
        }

        public void clear()
        {
            explicitClearColor = clearColor;
            clearRequested = true;
        }

        public void setClearColor(Color color, float alpha = 1)
        {
            ArgumentNullException.ThrowIfNull(color);
            var value = new N.Vector4(color.r, color.g, color.b, alpha);
            if (!RenderMath.Finite(value) || alpha is < 0 or > 1)
                throw new RenderContractException("THREE_CLEAR_COLOR", "setClearColor requires finite linear RGB and alpha in [0,1].");
            clearColor = value;
        }

        public void setClearColor(int color, float alpha = 1) => setClearColor(new Color(color), alpha);

        private void AddDraw(Scene? scene, PerspectiveCamera? camera, ShaderMaterial? material)
        {
            if (scene is null && material is null)
                throw new ArgumentNullException(nameof(material));
            // The owned target starts a new lifetime each frame. The first draw must
            // initialize its attachments even when subsequent draws will load them.
            bool load = !autoClear && !clearRequested && commands.Any(draw => draw.Target == activeTarget);
            N.Vector4? color = scene?.background is { } background
                ? new(background.r, background.g, background.b, 1)
                : clearRequested ? explicitClearColor : clearColor;
            var draw = new ThreeDraw(Name("threePass", (uint)commands.Count), activeTarget, scene, camera, material, color)
            {
                LoadsTarget = load,
                Hidden = scene is null ? null : HiddenMeshes(scene)
            };
            if (camera is not null)
            {
                var view = camera.View();
                var projection = camera.projectionMatrix.value;
                draw = draw with
                {
                    View = view, Projection = projection,
                    RenderCamera = camera.Forward(view, projection) with { ClearColor = color }
                };
            }
            commands.Add(draw);
            clearRequested = false;
        }

        internal void RenderQuad(FullScreenQuad quad) => AddDraw(null, null, quad.material);

        public IReadOnlyList<ThreeDraw> CaptureDraws()
        {
            CapturePrograms();
            return Array.AsReadOnly(declaration);
        }

        public int MainDrawIndex { get { CapturePrograms(); return mainDraw; } }

        private void FreezeDraws()
        {
            declaration = commands.ToArray();
            usesOffscreenCameras = false;
            int lastScene = Array.FindLastIndex(declaration, draw => draw.Scene is not null);
            if (lastScene < 0 || declaration[^1].Target is not null)
                throw ThreeContract.Unsupported("WebGLRenderer requires a scene draw and a final screen draw");
            mainDraw = lastScene;
            while (mainDraw > 0 && declaration[mainDraw].LoadsTarget && declaration[mainDraw - 1].Target == declaration[mainDraw].Target)
                mainDraw--;
            groupEnds = new int[declaration.Length];
            int start = 0;
            for (int i = 0; i < declaration.Length; i++)
            {
                var draw = declaration[i];
                if (draw.LoadsTarget)
                {
                    CheckLoad(declaration, start, i);
                    groupEnds[start] = i + 1;
                    continue;
                }
                start = i;
                groupEnds[i] = i + 1;
                if (i < declaration.Length - 1 && draw.Target is null && (i != mainDraw || lastScene != declaration.Length - 1))
                    throw ThreeContract.Unsupported($"WebGLRenderer draw {i + 1}: {draw.Label}",
                        "Draw offscreen cameras first, then draw the main camera and any fullscreen passes.");
                usesOffscreenCameras |= i < mainDraw && draw.Scene is not null;
                if (draw.Target is not { } target) continue;
                target.texture.CheckSampler(draw.Label);
                if (!targetLayouts.TryAdd(target, (target.texture.Layout, target.depthTexture, target.width, target.height)))
                    throw new RenderContractException("THREE_TARGET_LOAD",
                        $"Draw {i + 1} reuses a target. Keep its scene draws consecutive, and set autoClear = false after the first clear.");
                if (draw.Scene is not null && (!target.depthBuffer || target.texture.generateMipmaps || target.texture.wrapS != ClampToEdgeWrapping))
                    throw ThreeContract.Unsupported(draw.Label + " scene target options",
                        "Scene targets require depthBuffer and clamp sampling without mipmaps.");
                if (target.depthTexture is { } depth && (depth.Layout != DepthSampler ||
                    i > mainDraw || draw.Scene is null))
                    throw ThreeContract.Unsupported(draw.Label + " depthTexture", "Use a scene target with nearest clamp depth sampling.");
            }
            FreezeSceneLayers();
            if (usesOffscreenCameras)
                for (int i = 0; i < declaration.Length; i++)
                    if (declaration[i].Scene is not null && !declaration[i].LoadsTarget) _ = DrawCamera(i);
        }

        private static TextureLayout DepthSampler => new(NearestFilter, NearestFilter, ClampToEdgeWrapping, ClampToEdgeWrapping, false);

        private void CheckDraws()
        {
            int start = 0;
            for (int i = 0; i < Math.Max(commands.Count, declaration.Length); i++)
            {
                var expected = i < declaration.Length ? declaration[i] : null;
                var actual = i < commands.Count ? commands[i] : null;
                if (expected is null || actual is null || expected.Target != actual.Target || expected.LoadsTarget != actual.LoadsTarget ||
                    expected.Scene != actual.Scene || expected.Camera != actual.Camera || expected.Material != actual.Material)
                {
                    string changed = expected is null ? "extra draw" : actual is null ? "missing draw" :
                        expected.Target != actual.Target ? "target changed" : expected.Scene != actual.Scene ? "scene changed" :
                        expected.Camera != actual.Camera ? "camera changed" : expected.LoadsTarget != actual.LoadsTarget ?
                        "clear/load changed" : "quad material changed";
                    lastDiagnostic = $"Draw {i + 1} ({changed}): expected {expected?.Label ?? "end of frame"}, received {actual?.Label ?? "end of frame"}.";
                    throw new RenderContractException("THREE_RENDER_ORDER_CHANGED", lastDiagnostic);
                }
                if (!actual.LoadsTarget) start = i;
                else CheckLoad(commands, start, i);
                if (actual.Target is not { } target) continue;
                var layout = targetLayouts[target];
                if (target.texture.Layout != layout.Format || target.depthTexture != layout.Depth ||
                    target.depthTexture is { } depth && depth.Layout != DepthSampler ||
                    i < mainDraw && actual.Scene is null && (target.width != layout.Width || target.height != layout.Height))
                    throw new RenderContractException("THREE_TARGET_LAYOUT_CHANGED", $"Draw {i + 1}: target sampler, depth attachment or fullscreen extent changed after Cook.");
                if (i >= mainDraw && (target.width != viewport.innerWidth || target.height != viewport.innerHeight))
                    throw new RenderContractException("THREE_MAIN_TARGET_SIZE",
                        $"The main scene target must match THREE.window ({viewport.innerWidth}×{viewport.innerHeight}). Call rt.setSize inside the callback.");
            }
        }

        private static void CheckLoad(IReadOnlyList<ThreeDraw> draws, int start, int index)
        {
            var first = draws[start];
            var load = draws[index];
            if (start == index || first.Target != load.Target || first.Scene is null || load.Scene is null ||
                first.Camera != load.Camera || first.View != load.View || first.Projection != load.Projection ||
                load.Scene.background is not null)
                throw new RenderContractException("THREE_TARGET_LOAD",
                    $"Draw {index + 1}: use consecutive scene draws with the same camera and no overlay background. The first draw initializes the target.");
        }
    }
}
