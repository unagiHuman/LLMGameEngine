using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    /// <summary>Fullscreen triangle using the standard vUv (or uv) input and a fragment shader.</summary>
    public sealed class FullScreenQuad
    {
        private ShaderMaterial shader = null!;
        public FullScreenQuad(ShaderMaterial material) => this.material = material;
        public ShaderMaterial material
        {
            get => shader;
            set
            {
                shader = value;
                if (resourceRegistration is not null) value.UsedAsQuad = true;
            }
        }
        public void render(WebGLRenderer renderer) => renderer.RenderQuad(this);
    }

    /// <summary>A captured scene or fullscreen draw with a snapshot of its target layout.</summary>
    public sealed record ThreeDraw(string Id, WebGLRenderTarget? Target, Scene? Scene, PerspectiveCamera? Camera,
        ShaderMaterial? Material, N.Vector4? ClearColor)
    {
        internal OrthographicCamera? OrthographicCamera { get; init; }
        internal Object3D? SceneCamera => (Object3D?)Camera ?? OrthographicCamera;
        internal bool LoadsTarget { get; init; }
        internal N.Matrix4x4 View { get; init; }
        internal N.Matrix4x4 Projection { get; init; }
        internal ForwardCamera? RenderCamera { get; init; }
        internal HashSet<Object3D>? Hidden { get; init; }
        internal TargetLayout? Layout { get; init; }
        /// <summary>Sampler values at the draw call (ping-pong), in <see cref="ShaderMaterial.Samplers"/> order.</summary>
        internal Texture[]? QuadSamplers { get; init; }
        internal string Label => (Scene is null ? "quad" : "render(scene, camera)") +
            (Layout is { } layout ? $" → target {layout.Width}×{layout.Height}" : " → screen");
    }

    internal readonly record struct TargetLayout(TextureLayout Sampler, DepthTexture? Depth, TextureLayout? DepthSampler,
        int Width, int Height)
    {
        internal static TargetLayout Capture(WebGLRenderTarget target) => new(target.texture.Layout, target.depthTexture,
            target.depthTexture?.CookSampler(), target.width, target.height);
    }

    internal readonly record struct PostTargetExtent(int Width, int Height, int RenderLevel)
    {
        internal static PostTargetExtent Capture(TargetLayout layout, (int innerWidth, int innerHeight) viewport)
        {
            for (int level = 0; level <= 11; level++)
                if ((layout.Width, layout.Height) == ResolveLevel(viewport, level))
                    return new(0, 0, level);
            return new(layout.Width, layout.Height, 0);
        }

        private static (int Width, int Height) ResolveLevel((int innerWidth, int innerHeight) viewport, int level)
            => (Math.Max(1, viewport.innerWidth >> level), Math.Max(1, viewport.innerHeight >> level));

        internal void Check(TargetLayout layout, (int innerWidth, int innerHeight) viewport)
        {
            var expected = Width == 0 ? ResolveLevel(viewport, RenderLevel) : (Width, Height);
            if ((layout.Width, layout.Height) != expected)
                throw new RenderContractException("THREE_COLOR_TARGET_SIZE",
                    $"The post target requires {expected.Item1}×{expected.Item2}. Call setSize using its Cook-time window divisor, or keep its fixed dimensions.");
        }
    }

    public sealed partial class WebGLRenderer
    {
        private List<ThreeDraw> commands = [];
        private ThreeDraw[] declaration = [];
        private WebGLRenderTarget? activeTarget;
        private N.Vector4? clearValue;
        private N.Vector4? explicitClearColor;
        private bool clearRequested;
        private int mainDraw;
        private int[] groupEnds = [];
        private bool usesOffscreenCameras;

        public bool autoClear { get; set; } = true;

        public void setRenderTarget(WebGLRenderTarget? target)
        {
            if (clearRequested && target != activeTarget)
                throw ThreeContract.Unsupported("WebGLRenderer.clear() without a following draw to that target");
            activeTarget = target;
        }

        public void clear()
        {
            explicitClearColor = clearValue;
            clearRequested = true;
        }

        public void clear(bool color, bool depth = true, bool stencil = true)
        {
            if (!color || !depth)
                throw OverlayUnsupported(color ? "clear(true, false)" : "clear(false, ...)");
            clear();
        }

        public void clearColor() => throw OverlayUnsupported("clearColor()");

        public void clearDepth() => throw OverlayUnsupported("clearDepth()");

        private static RenderContractException OverlayUnsupported(string call)
            => new("THREE_OVERLAY_CLEAR",
                $"WebGLRenderer.{call} for a second camera overlay is not supported. Put HUD items in the main scene as " +
                "Sprite with SpriteMaterial { depthTest = false, sizeAttenuation = false } and a high renderOrder, " +
                "or render the HUD scene to a WebGLRenderTarget and composite it with a fullscreen pass.");

        public void setClearColor(Color color, double alpha = 1)
        {
            ArgumentNullException.ThrowIfNull(color);
            var value = new N.Vector4(color.value, ToFloat(alpha));
            if (!RenderMath.Finite(value) || alpha is < 0 or > 1)
                throw new RenderContractException("THREE_CLEAR_COLOR", "setClearColor requires finite linear RGB and alpha in [0,1].");
            clearValue = value;
        }

        public void setClearColor(int color, double alpha = 1) => setClearColor(new Color(color), alpha);

        private void AddDraw(Scene? scene, PerspectiveCamera? camera, ShaderMaterial? material, OrthographicCamera? orthographic = null)
        {
            if (scene is null && material is null)
                throw new ArgumentNullException(nameof(material));
            if (scene is not null) scene.UpdateLods((Object3D?)camera ?? orthographic!);
            // The owned target starts a new lifetime each frame. The first draw must
            // initialize its attachments even when subsequent draws will load them.
            bool load = !autoClear && !clearRequested && commands.Any(draw => draw.Target == activeTarget);
            if (load && scene is null && activeTarget is not null)
            {
                // An opaque fullscreen pass writes every pixel, so loading the earlier content changes nothing
                // unless the shader discards. The engine starts each fullscreen pass on a new attachment.
                if (WritesPartially(material!))
                    throw new RenderContractException("THREE_TARGET_LOAD",
                        "A FullScreenQuad with discard cannot keep the earlier content of its target (autoClear = false). " +
                        "Write the kept value explicitly: read the earlier result from another target and output it instead of discard.");
                load = false;
            }
            N.Vector4? color = scene?.background is Color background
                ? new(background.value, 1)
                : clearRequested ? explicitClearColor : clearValue;
            var draw = new ThreeDraw(Name("threePass", (uint)commands.Count), activeTarget, scene, camera, material, color)
            {
                LoadsTarget = load,
                OrthographicCamera = orthographic,
                Hidden = scene is null ? null : HiddenMeshes(scene),
                Layout = activeTarget is null ? null : TargetLayout.Capture(activeTarget)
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
            if (orthographic is not null)
            {
                var view = orthographic.View();
                var projection = orthographic.projectionMatrix.value;
                draw = draw with
                {
                    View = view, Projection = projection,
                    RenderCamera = orthographic.Forward(view, projection) with { ClearColor = color }
                };
            }
            commands.Add(draw);
            clearRequested = false;
        }

        private static bool WritesPartially(ShaderMaterial material)
            => System.Text.RegularExpressions.Regex.IsMatch(material.fragmentShader ?? "", @"\bdiscard\b");

        internal void RenderQuad(FullScreenQuad quad)
        {
            quad.material.CheckAlive();
            AddDraw(null, null, quad.material);
            SnapshotQuadSamplers(quad.material);
        }

        public IReadOnlyList<ThreeDraw> CaptureDraws()
        {
            CapturePrograms();
            return Array.AsReadOnly(declaration);
        }

        public int MainDrawIndex { get { CapturePrograms(); return mainDraw; } }

        private (int Main, int[] Ends, bool AdditionalCameras) DescribeDraws(ThreeDraw[] draws)
        {
            int lastScene = Array.FindLastIndex(draws, draw => draw.Scene is not null);
            if (lastScene < 0 || draws[^1].Target is not null)
                throw ThreeContract.Unsupported("WebGLRenderer requires a scene draw and a final screen draw");
            if (draws[lastScene].OrthographicCamera is not null)
                throw new RenderContractException("THREE_ORTHOGRAPHIC_TARGET", "Follow the orthographic depth render with a PerspectiveCamera main draw.");
            int main = lastScene;
            while (main > 0 && draws[main].LoadsTarget && draws[main - 1].Target == draws[main].Target) main--;
            int[] ends = new int[draws.Length];
            var targets = new Dictionary<WebGLRenderTarget, int>();
            bool additionalCameras = false;
            int start = 0;
            for (int i = 0; i < draws.Length; i++)
            {
                var draw = draws[i];
                if (draw.LoadsTarget)
                {
                    CheckLoad(draws, start, i);
                    ends[start] = i + 1;
                    continue;
                }
                start = i;
                ends[i] = i + 1;
                if (i < draws.Length - 1 && draw.Target is null && (i != main || lastScene != draws.Length - 1))
                    throw ThreeContract.Unsupported($"WebGLRenderer draw {i + 1}: {draw.Label}",
                        "Draw offscreen cameras first, then draw the main camera and any fullscreen passes.");
                additionalCameras |= i < main && draw.Scene is not null;
                if (draw.Target is not { } target) continue;
                if (target.DepthOnly && (i >= main || draw.OrthographicCamera is null))
                    throw new RenderContractException("THREE_TARGET_DEPTH_ONLY", "Draw a depth-only target with an offscreen OrthographicCamera before the main scene.");
                target.texture.CheckSampler(draw.Label);
                if (!targets.TryAdd(target, i))
                {
                    CheckRewrite(draws, targets[target], i, main);
                    continue;
                }
                if (draw.Scene is not null && target.format == RedFormat)
                    throw new RenderContractException("THREE_TARGET_RED_RASTER",
                        $"{draw.Label}: use RedFormat on a fullscreen numerical target before the first scene render.");
                if (draw.Scene is not null && (target.texture.generateMipmaps || target.texture.wrapS != ClampToEdgeWrapping))
                    throw new RenderContractException("THREE_TARGET_RASTER_SAMPLER",
                        $"{draw.Label}: scene targets support clamp without mipmaps. Use a fullscreen numerical target before the first scene render for mipmaps or repeat.");
                if (draw.Scene is not null && !target.depthBuffer)
                    throw ThreeContract.Unsupported(draw.Label + " scene target options",
                        "Scene targets require depthBuffer and clamp sampling without mipmaps.");
                if (i > main && target.format == RedFormat)
                    throw new RenderContractException("THREE_TARGET_RED_COLOR_PASS",
                        $"{draw.Label}: RedFormat belongs to a fullscreen numerical target before the first scene render.");
                if (i > main && target.texture.generateMipmaps)
                    throw new RenderContractException("THREE_TARGET_COLOR_PASS_SAMPLER",
                        $"{draw.Label}: mipmaps require a fullscreen numerical target before the first scene render.");
                if (target.depthTexture is { } depth && (depth.Layout != DepthSampler ||
                    i > main || draw.Scene is null))
                    throw ThreeContract.Unsupported(draw.Label + " depthTexture", "Use a scene target with nearest clamp depth sampling.");
            }
            return (main, ends, additionalCameras);
        }

        /// <summary>a → b → a: a fullscreen pass after the main draw writes a color target a second time.
        /// The engine gives the new write its own attachment; later readers see the latest write.</summary>
        private static void CheckRewrite(ThreeDraw[] draws, int first, int index, int main)
        {
            var draw = draws[index];
            var target = draw.Target!;
            if (draw.Scene is not null || first < main || index <= main)
                throw new RenderContractException("THREE_TARGET_LOAD",
                    $"Draw {index + 1} ({draw.Label}) writes a target already drawn this frame. Only a FullScreenQuad after the main " +
                    "scene draw may write a target again, and only the main scene target or a fullscreen pass target. " +
                    "Keep scene draws to one target consecutive and set autoClear = false after the first clear.");
            if (target.depthTexture is not null)
                throw new RenderContractException("THREE_TARGET_LOAD",
                    $"Draw {index + 1} ({draw.Label}) writes a target with depthTexture again. Write the fullscreen result to another WebGLRenderTarget.");
            if (draws[first].Layout != draw.Layout)
                throw new RenderContractException("THREE_TARGET_LOAD",
                    $"Draw {index + 1} ({draw.Label}) changes the target's size or sampler between two writes in one frame.");
            foreach (var name in draw.Material!.Samplers.Keys)
                if (draw.Material.SamplerValue(name) is RenderTargetTexture color && color.Target == target)
                    throw new RenderContractException("THREE_TARGET_FEEDBACK",
                        $"Draw {index + 1} ({draw.Label}) reads uniform '{name}' from the target it writes. This is a feedback loop, " +
                        "which WebGL rejects too. Write the result to another WebGLRenderTarget and read that one.")
                    { Hint = "For a → b → a, the second pass into a reads b (and any other target), not a itself." };
        }

        private static TextureLayout DepthSampler =>new(NearestFilter, NearestFilter, ClampToEdgeWrapping, ClampToEdgeWrapping, false);

        private void CheckFrameValues()
        {
            CheckVisibilityCapacity();
            int start = 0;
            for (int i = 0; i < commands.Count; i++)
            {
                var actual = commands[i];
                if (actual.Target is { Disposed: true })
                    throw new RenderContractException("THREE_TARGET_DISPOSED", $"Draw {i + 1} renders to a disposed WebGLRenderTarget.");
                if (!actual.LoadsTarget) start = i;
                else CheckLoad(commands, start, i);
                if (actual.Scene is not null && i >= mainDraw && actual.Layout is { } layout &&
                    (layout.Width != viewport.innerWidth || layout.Height != viewport.innerHeight))
                    throw new RenderContractException("THREE_MAIN_TARGET_SIZE",
                        $"The main scene target must match THREE.window ({viewport.innerWidth}×{viewport.innerHeight}). Call rt.setSize inside the callback.");
                if (i > mainDraw && actual.Target is { } target && actual.Layout is { } postLayout)
                {
                    if (postTargets.TryGetValue(target, out var extent)) extent.Check(postLayout, viewport);
                    else if ((postLayout.Width, postLayout.Height) != viewport)
                        throw new RenderContractException("THREE_COLOR_TARGET_SIZE",
                            "This color slot was cooked at window size. Create and draw reduced targets in the initial callback.");
                }
            }
        }

        private static void CheckLoad(IReadOnlyList<ThreeDraw> draws, int start, int index)
        {
            var first = draws[start];
            var load = draws[index];
            if (start == index || first.Target != load.Target || first.Scene is null || load.Scene is null ||
                first.SceneCamera != load.SceneCamera || first.View != load.View || first.Projection != load.Projection || first.Layout != load.Layout ||
                load.Scene.background is not null)
                throw new RenderContractException("THREE_TARGET_LOAD",
                    $"Draw {index + 1}: use consecutive scene draws with the same camera and no overlay background. The first draw initializes the target.");
        }
    }
}
