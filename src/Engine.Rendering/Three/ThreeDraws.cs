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
        internal int CookIndex { get; init; }
        internal bool Hold { get; init; }
        internal Object3D? SceneCamera => (Object3D?)Camera ?? OrthographicCamera;
        internal bool LoadsTarget { get; init; }
        internal bool FullscreenCopy { get; init; }
        /// <summary>A screen draw after clearDepth() with autoClear = false: keeps the color and draws with its own camera.</summary>
        internal bool Overlay { get; init; }
        /// <summary>setViewport/setScissor rectangle of a screen draw (top-left pixels); null covers the screen. See ThreeViewports.cs.</summary>
        internal RenderViewportRect? ScreenRect { get; init; }
        internal N.Matrix4x4 View { get; init; }
        internal N.Matrix4x4 Projection { get; init; }
        internal ForwardCamera? RenderCamera { get; init; }
        internal HashSet<Object3D>? Hidden { get; init; }
        /// <summary>Meshes drawn with the material they had at this render, when it differs from the frame's last assignment.</summary>
        internal Dictionary<Mesh, Material>? Materials { get; init; }
        internal TargetLayout? Layout { get; init; }
        /// <summary>Sampler values at the draw call (ping-pong), in <see cref="ShaderMaterial.Samplers"/> order.</summary>
        internal Texture[]? QuadSamplers { get; init; }
        internal (string Name, ThreeUniformValue Value)[]? QuadValues { get; init; }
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
        private bool depthClearRequested;
        private int mainDraw;
        private int[] groupEnds = [];
        private bool usesOffscreenCameras;
        private bool offCenterCameras;

        public bool autoClear { get; set; } = true;

        public void setRenderTarget(WebGLRenderTarget? target)
        {
            if (clearRequested && target != activeTarget)
                throw ThreeContract.Unsupported("WebGLRenderer.clear() without a following draw to that target");
            if (target != activeTarget) depthClearRequested = false;
            activeTarget = target;
        }

        public void clear()
        {
            explicitClearColor = clearValue;
            clearRequested = true;
        }

        /// <summary>Clear the selected buffers. The engine has no stencil, so <paramref name="stencil"/> has no effect.</summary>
        public void clear(bool color, bool depth = true, bool stencil = true)
        {
            if (color && depth) clear();
            else if (color) clearColor();
            else if (depth) clearDepth();
        }

        /// <summary>Clear color only. Supported before the first draw to the target, where depth is also initialized.</summary>
        public void clearColor()
        {
            if (commands.Any(draw => draw.Target == activeTarget))
                throw OverlayUnsupported("clearColor() after a draw to the same target");
            clear();
        }

        /// <summary>Clear the screen depth. The next scene render with autoClear = false draws as an overlay over the screen color.</summary>
        public void clearDepth()
        {
            if (activeTarget is not null && commands.Any(draw => draw.Target == activeTarget))
                throw OverlayUnsupported("clearDepth() on a WebGLRenderTarget after a draw");
            depthClearRequested = true;
        }

        private static RenderContractException OverlayUnsupported(string call)
            => new("THREE_OVERLAY_CLEAR",
                $"WebGLRenderer.{call} is not supported. A screen overlay is: autoClear = false; render(scene, camera); " +
                "clearDepth(); render(hudScene, hudCamera). Or put HUD items in the main scene as Sprite with " +
                "SpriteMaterial { depthTest = false, sizeAttenuation = false } and a high renderOrder.");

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
            // The first write initializes its attachments. No write keeps the previous image.
            bool drawn = false;
            foreach (var command in commands)
                if (command.Target == activeTarget) { drawn = true; break; }
            bool overlay = depthClearRequested && !autoClear && !clearRequested && drawn;
            if (overlay && (scene is null || activeTarget is not null))
                throw OverlayUnsupported(scene is null ? "clearDepth() before a fullscreen pass" : "clearDepth() before a render-target draw");
            if (overlay && scene!.background is not null)
                throw new RenderContractException("THREE_OVERLAY_BACKGROUND",
                    "An overlay scene drawn after clearDepth() with autoClear = false keeps the screen color. Set its background to null.");
            var screenRect = activeTarget is null ? ScreenRect() : null;
            if (screenRect is not null && scene is null)
                throw ThreeContract.Unsupported("A fullscreen pass with setViewport or setScissorTest", "Reset the viewport to the full screen before fullscreen passes.");
            bool split = screenRect is not null && drawn;
            bool load = !overlay && !split && !autoClear && !clearRequested && drawn;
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
            // A Three render target starts at black. Leaving this unset would add
            // Forward's default scene background to even the first additive draw.
            if (activeTarget is not null && scene is not null)
                color ??= new N.Vector4(0, 0, 0, 1);
            TargetLayout? layout = activeTarget is null ? null : TargetLayout.Capture(activeTarget);
            int slot = !frozen ? commands.Count :
                MatchCookDraw(activeTarget, scene, (Object3D?)camera ?? orthographic, material, load, overlay || split, layout);
            string id = frozen ? CookCall(slot).Id : Name("threePass", (uint)slot);
            var previous = commands.Count < layerDraws.Length ? layerDraws[commands.Count] : null;
            var hidden = scene is null ? null : HiddenMeshes(scene, (Object3D?)camera ?? orthographic, previous?.Hidden);
            var overrides = scene?.overrideMaterial is { } overrideMaterial ? OverrideMaterials(scene, overrideMaterial, hidden) : null;
            N.Matrix4x4 view = default, projection = default;
            ForwardCamera? renderCamera = null;
            var depthType = (activeTarget ?? composer?.Target)?.depthTexture?.type;
            if (camera is not null)
            {
                view = camera.View();
                projection = camera.projectionMatrix.value;
                renderCamera = camera.Forward(view, projection) with { ClearColor = color, ThreeDepthType = depthType };
            }
            if (orthographic is not null)
            {
                view = orthographic.View();
                projection = orthographic.projectionMatrix.value;
                renderCamera = orthographic.Forward(view, projection) with { ClearColor = color, ThreeDepthType = depthType };
            }
            var draw = new ThreeDraw(id, activeTarget, scene, camera, material, color)
            {
                CookIndex = slot,
                LoadsTarget = load, Overlay = overlay || split, ScreenRect = screenRect, OrthographicCamera = orthographic,
                Hidden = hidden, Layout = layout, Materials = overrides, View = view, Projection = projection, RenderCamera = renderCamera
            };
            if (scene is not null && Object3D.BeforeRenderCount != 0) CallRenderCallbacks(scene, (Object3D?)camera ?? orthographic!, draw.Hidden, before: true);
            commands.Add(draw);
            MaterialAssignments.Begin(commands.Count);
            if (scene is not null && Object3D.BeforeRenderCount != 0) CallRenderCallbacks(scene, (Object3D?)camera ?? orthographic!, draw.Hidden, before: false);
            clearRequested = false;
            depthClearRequested = false;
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
            // Screen overlays (clearDepth with autoClear = false) follow the main screen draw and its passes.
            int end = Array.FindIndex(draws, draw => draw.Overlay);
            if (end < 0) end = draws.Length;
            int lastScene = Array.FindLastIndex(draws, end - 1, end, draw => draw.Scene is not null);
            if (lastScene < 0 || draws[^1].Target is not null)
                throw ThreeContract.Unsupported("WebGLRenderer requires a scene draw and a final screen draw");
            for (int i = end; i < draws.Length; i++)
                if (draws[i].Target is not null || draws[i].Scene is null)
                    throw new RenderContractException("THREE_OVERLAY_ORDER",
                        $"Draw {i + 1}: {draws[i].Label} follows a clearDepth() overlay. Draw targets and fullscreen passes before the main screen draw; overlays are the last screen draws.");
            if (end < draws.Length && lastScene != end - 1)
                throw new RenderContractException("THREE_OVERLAY_POST",
                    "A clearDepth() overlay after fullscreen passes is not supported: the overlay draws inline with the main Forward pass. Remove the passes or draw the HUD as sprites in the main scene.");
            if (draws[lastScene].OrthographicCamera is not null)
                throw new RenderContractException("THREE_ORTHOGRAPHIC_TARGET", "Follow the orthographic depth render with a PerspectiveCamera main draw.");
            if (frozen) CheckMrtPlan(draws);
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
                if (draw.Overlay)
                {
                    additionalCameras = true;
                    continue;
                }
                if (i < end - 1 && draw.Target is null && (i != main || lastScene != end - 1))
                    throw ThreeContract.Unsupported($"WebGLRenderer draw {i + 1}: {draw.Label}",
                        "Draw offscreen cameras first, then draw the main camera and any fullscreen passes.");
                additionalCameras |= i < main && draw.Scene is not null;
                if (draw.Target is not { } target) continue;
                if (target.DepthOnly && (i >= main || draw.OrthographicCamera is null))
                    throw new RenderContractException("THREE_TARGET_DEPTH_ONLY", "Draw a depth-only target with an offscreen OrthographicCamera before the main scene.");
                target.texture.CheckSampler(draw.Label);
                if (target.samples != 0 && draw.Scene is null)
                    throw new RenderContractException("THREE_TARGET_SAMPLES",
                        $"{draw.Label}: samples = {target.samples} requires render(scene, camera). FullScreenQuad destinations use compute and require samples = 0.");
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
                if (draw.Scene is not null && !draw.FullscreenCopy && !target.depthBuffer)
                    throw ThreeContract.Unsupported(draw.Label + " scene target options",
                        "Scene targets require depthBuffer and clamp sampling without mipmaps.");
                if (i > main && target.format == RedFormat)
                    throw new RenderContractException("THREE_TARGET_RED_COLOR_PASS",
                        $"{draw.Label}: RedFormat belongs to a fullscreen numerical target before the first scene render.");
                if (i > main && target.texture.generateMipmaps)
                    throw new RenderContractException("THREE_TARGET_COLOR_PASS_SAMPLER",
                        $"{draw.Label}: mipmaps require a fullscreen numerical target before the first scene render.");
                if (target.depthTexture is { } depth)
                {
                    if (i > main || draw.Scene is null)
                        throw new RenderContractException("THREE_DEPTH_TARGET", $"{draw.Label}: only a scene draw can produce a DepthTexture.")
                            { Hint = "Render a scene and camera to the depth target before the fullscreen passes." };
                    depth.CheckSceneSampler(draw.Label, offscreen: i < main);
                }
            }
            return (main, ends, additionalCameras);
        }

        /// <summary>a → b → a: a fullscreen pass after the main draw writes a color target a second time.
        /// The engine gives the new write its own attachment; later readers see the latest write.</summary>
        private static void CheckRewrite(ThreeDraw[] draws, int first, int index, int main)
        {
            var draw = draws[index];
            var target = draw.Target!;
            if (index < main && draw.Material is not null && draws[first].Material == draw.Material &&
                draw.Layout == draws[first].Layout && draw.Target!.depthTexture is null)
            {
                // DetectIterations proves the complete alternating chain before any pass is published.
                return;
            }
            if (draw.Scene is not null || first < main || index <= main)
                throw new RenderContractException("THREE_TARGET_LOAD",
                    $"Draw {index + 1} ({draw.Label}) writes a target already drawn this frame. Only a FullScreenQuad after the main " +
                    "scene draw may write a target again, and only the main scene target or a fullscreen pass target. " +
                    "To resume a scene, set autoClear = false and keep the same camera and target layout.");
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
            CheckCubeOrder();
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
                        $"Draw {i + 1} renders the main scene (the last scene render before the screen passes) into a {layout.Width}×{layout.Height} target, " +
                        $"but the main scene target must have the window size, {viewport.innerWidth}×{viewport.innerHeight} at this check (Cook runs Create() at 1280×720).")
                    { Hint = "Create the target with window.innerWidth × window.innerHeight and call rt.setSize in a resize listener. Draw smaller targets before the main scene, or render to the screen last." };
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
                    $"Draw {index + 1}: use scene draws with the same camera and no overlay background. The first draw initializes the target.");
        }
    }
}
