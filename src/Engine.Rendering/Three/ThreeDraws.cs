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
        internal string? AttachmentGroup { get; init; }
        internal bool Resume { get; init; }
        internal ThreeAttachmentClear? Clear { get; init; }
        internal bool FullscreenCopy { get; init; }
        /// <summary>A screen draw after clearDepth() with autoClear = false: keeps the color and draws with its own camera.</summary>
        internal bool Overlay { get; init; }
        /// <summary>setViewport/setScissor rectangle of a screen draw (top-left pixels); null covers the screen. See ThreeViewports.cs.</summary>
        internal RenderViewportRect? ScreenRect { get; init; }
        private N.Matrix4x4 view, projection;
        internal N.Matrix4x4 View { get => view; init => view = value; }
        internal N.Matrix4x4 Projection { get => projection; init => projection = value; }
        internal void SetPose(N.Matrix4x4 nextView, N.Matrix4x4 nextProjection, Object3D source)
        {
            (view, projection) = (nextView, nextProjection);
            var clip = N.Matrix4x4.Identity;
            clip.M22 = -1;
            clip.M33 = clip.M43 = .5f;
            RenderCamera!.SetPresentationPose(view * projection * clip, source.World.Translation,
                N.Vector3.Normalize(N.Vector3.TransformNormal(N.Vector3.UnitZ, source.World)), null);
        }
        internal ForwardCamera? RenderCamera { get; init; }
        internal HashSet<Object3D>? Hidden { get; init; }
        /// <summary>Meshes that were in <see cref="Scene"/> at this render and moved to another root later in the frame.</summary>
        internal HashSet<Object3D>? Members { get; init; }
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

        internal (int Width, int Height) Resolve((int innerWidth, int innerHeight) viewport)
            => Width == 0 ? ResolveLevel(viewport, RenderLevel) : (Width, Height);

        internal void Check(TargetLayout layout, (int innerWidth, int innerHeight) viewport)
        {
            var expected = Resolve(viewport);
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
        private N.Vector4?[]? colorClears;
        private Scene? clearScene;
        private PerspectiveCamera? clearCamera;
        private int mainDraw;
        private int[] groupEnds = [];
        private bool usesOffscreenCameras;
        private bool offCenterCameras;

        public bool autoClear { get; set; } = true;

        public void setRenderTarget(WebGLRenderTarget? target)
        {
            if (target != activeTarget)
            {
                if (activeTarget is not null && (clearRequested || depthClearRequested || colorClears is not null))
                    RecordStandaloneClear();
                else if (clearRequested) throw ThreeContract.Unsupported("WebGLRenderer.clear() without a following screen draw");
                depthClearRequested = false;
            }
            activeTarget = target;
        }

        public void clear()
        {
            colorClears = null;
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

        /// <summary>Clear all colors, keeping the depth samples.</summary>
        public void clearColor()
        {
            if (activeTarget is null && !commands.Any(draw => draw.Target is null)) { clear(); return; }
            for (int i = 0; i < (activeTarget?.textures.Count ?? 1); i++) clearColor(i);
        }

        /// <summary>Clear only the selected color attachment to the current clear value.</summary>
        public void clearColor(int attachment)
        {
            int count = activeTarget?.textures.Count ?? 1;
            if ((uint)attachment >= count) throw new RenderContractException("THREE_CLEAR_ATTACHMENT",
                $"Attachment {attachment} is outside the selected target's {count} color planes.");
            colorClears ??= new N.Vector4?[count];
            colorClears[attachment] = clearValue ?? new N.Vector4(0, 0, 0, 1);
        }

        public void clearDepth() => depthClearRequested = true;

        private void RecordStandaloneClear()
        {
            var prior = commands.FindLast(draw => draw.Target == activeTarget && draw.Scene is not null);
            clearScene ??= new Scene();
            clearCamera ??= new PerspectiveCamera(60, 1, .1, 10);
            bool previous = autoClear;
            autoClear = false;
            try { AddDraw(clearScene, prior?.Camera ?? clearCamera, null); }
            finally { autoClear = previous; }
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

        private void AddDraw(Scene? scene, PerspectiveCamera? camera, ShaderMaterial? material, OrthographicCamera? orthographic = null,
            Addons.IScreenEffect? effect = null)
        {
            if (scene is null && material is null)
                throw new ArgumentNullException(nameof(material));
            if (scene is not null) scene.UpdateLods((Object3D?)camera ?? orthographic!);
            // The first write initializes its attachments. No write keeps the previous image.
            bool drawn = false;
            foreach (var command in commands)
                if (command.Target == activeTarget) { drawn = true; break; }
            bool overlay = activeTarget is null && depthClearRequested && colorClears is null && !autoClear && !clearRequested && drawn;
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
            // Three.js clears the canvas and render targets to black. Leaving this unset would add
            // Forward's default scene background to even the first additive draw.
            if (scene is not null && (activeTarget is not null || scene.background is null && !overlay && !split && !load))
                color ??= new N.Vector4(0, 0, 0, 1);
            ThreeAttachmentClear? clear = null;
            if (!overlay && (colorClears is not null || depthClearRequested) && (!autoClear || !drawn))
            {
                clear = new(colorClears ?? [], depthClearRequested);
                if (!drawn && colorClears is not null && !clearRequested)
                    color = new N.Vector4(0, 0, 0, 1);
            }
            TargetLayout? layout = activeTarget is null ? null : TargetLayout.Capture(activeTarget);
            int slot = !frozen ? commands.Count :
                MatchCookDraw(activeTarget, scene, (Object3D?)camera ?? orthographic, material, load, overlay || split, layout);
            string id = frozen ? CookCall(slot).Id : Name("threePass", (uint)slot);
            var previous = commands.Count < layerDraws.Length ? layerDraws[commands.Count] : null;
            var hidden = scene is null ? null : HiddenMeshes(scene, (Object3D?)camera ?? orthographic, previous?.Hidden);
            var overrides = effect is not null ? EffectMaterials(effect, ref hidden, previous) :
                scene?.overrideMaterial is { } overrideMaterial ? OverrideMaterials(scene, overrideMaterial, hidden,
                frozen && commands.Count < previousCommands.Count ? previousCommands[commands.Count].Materials : null) : null;
            if (effect is not null) color = new N.Vector4(.5f, .5f, .5f, 1);
            N.Matrix4x4 view = default, projection = default;
            ForwardCamera? renderCamera = null;
            var depthType = (activeTarget ?? composer?.Target)?.depthTexture?.type;
            var source = (Object3D?)camera ?? orthographic;
            if (source is not null)
            {
                view = camera is not null ? camera.View() : orthographic!.View();
                projection = camera is not null ? camera.projectionMatrix.value : orthographic!.projectionMatrix.value;
            }
            // Only reuse a complete, unmodified recording. Later phases may have replaced
            // a command (sampler snapshots, split attachments, material swaps, held targets).
            var prior = frozen && slot < previousCommands.Count && previousCommands[slot].CookIndex == slot
                ? previousCommands[slot]
                : frozen && commands.Count < previousCommands.Count ? previousCommands[commands.Count] : null;
            ThreeDraw draw;
            // A slot owns its raw pose, including the camera. Never edit the last
            // accepted recording or the immutable Cook declaration.
            var rotating = frozen && presentation is not null && source is not null && clear is null && overrides is null;
            if (rotating && presentation!.Draws.Length <= commands.Count)
                Array.Resize(ref presentation.Draws, Math.Max(commands.Count + 1, presentation.Draws.Length * 2));
            if (rotating && presentation!.Draws[commands.Count] is { } saved &&
                !ReferenceEquals(saved, prior) && saved.CookIndex == slot && saved.Id == id &&
                saved.Target == activeTarget && saved.Scene == scene && saved.Camera == camera &&
                saved.OrthographicCamera == orthographic && saved.Material == material && saved.ClearColor == color &&
                saved.LoadsTarget == load && saved.Overlay == (overlay || split) && saved.ScreenRect == screenRect &&
                saved.Layout == layout && ReferenceEquals(saved.Hidden, hidden) && saved.RenderCamera!.ThreeDepthType == depthType)
            {
                saved.SetPose(view, projection, source!);
                draw = saved;
            }
            else if (!rotating && prior is { Hold: false, Resume: false, AttachmentGroup: null, FullscreenCopy: false,
                    QuadSamplers: null, QuadValues: null, Clear: null } &&
                prior.CookIndex == slot && prior.Id == id && prior.Target == activeTarget && prior.Scene == scene &&
                prior.Camera == camera && prior.OrthographicCamera == orthographic && prior.Material == material &&
                prior.ClearColor == color && prior.LoadsTarget == load && prior.Overlay == (overlay || split) &&
                prior.ScreenRect == screenRect && prior.Layout == layout && ReferenceEquals(prior.Hidden, hidden) &&
                clear is null && (overrides is null || effect is not null) && ReferenceEquals(prior.Materials, overrides) &&
                prior.View == view && prior.Projection == projection &&
                (source is null ? prior.RenderCamera is null : prior.RenderCamera is { } recorded &&
                    recorded.ThreeDepthType == depthType && recorded.ClearColor == color &&
                    recorded.Eye == source.World.Translation &&
                    recorded.ViewDirection == N.Vector3.Normalize(N.Vector3.TransformNormal(N.Vector3.UnitZ, source.World))))
                draw = prior;
            else
            {
                if (camera is not null) renderCamera = camera.Forward(view, projection, color, depthType);
                if (orthographic is not null) renderCamera = orthographic.Forward(view, projection, color, depthType);
                draw = new ThreeDraw(id, activeTarget, scene, camera, material, color)
                {
                    CookIndex = slot, Clear = clear,
                    LoadsTarget = load, Overlay = overlay || split, ScreenRect = screenRect, OrthographicCamera = orthographic,
                    Hidden = hidden, Layout = layout, Materials = overrides, View = view, Projection = projection, RenderCamera = renderCamera
                };
                if (rotating) presentation!.Draws[commands.Count] = draw;
            }
            if (scene is not null && Object3D.BeforeRenderCount != 0) CallRenderCallbacks(scene, (Object3D?)camera ?? orthographic!, draw.Hidden, before: true);
            commands.Add(draw);
            MaterialAssignments.Begin(commands.Count);
            if (scene is not null && Object3D.BeforeRenderCount != 0) CallRenderCallbacks(scene, (Object3D?)camera ?? orthographic!, draw.Hidden, before: false);
            clearRequested = false;
            colorClears = null;
            depthClearRequested = false;
        }

        private static bool WritesPartially(ShaderMaterial material)
            => System.Text.RegularExpressions.Regex.IsMatch(material.fragmentShader ?? "", @"\bdiscard\b");

        /// <summary>
        /// The material of a scene that only holds a visible 2x2 PlaneGeometry or one oversized triangle whose
        /// ShaderMaterial uses a screen-plane vertex shader (varying vec2 U; U = uv or position.xy * 0.5 + 0.5;
        /// gl_Position = vec4(position.xy, 0, 1)), or null.
        /// </summary>
        private static ShaderMaterial? ScreenPlane(Scene scene)
        {
            if (scene.background is not null || scene.overrideMaterial is not null || !scene.visible) return null;
            ShaderMaterial? found = null;
            int count = 0;
            bool other = false;
            void Visit(Object3D node)
            {
                foreach (var child in node.children)
                {
                    if (!child.visible) continue;
                    if (child is Mesh { material: ShaderMaterial material } mesh && mesh.GetType() == typeof(Mesh) && material.visible &&
                        material.CustomVertexShader && CoversScreen(mesh.geometry, material))
                    {
                        found = material;
                        count++;
                    }
                    else if (child is Mesh) other = true;
                    Visit(child);
                }
            }
            Visit(scene);
            return count == 1 && !other ? found : null;
        }

        /// <summary>Whether the geometry covers the screen and carries the 0-1 uv that a fullscreen pass supplies.</summary>
        internal static bool CoversScreen(BufferGeometry geometry, ShaderMaterial material)
            => material.FullscreenVarying is not null &&
                (CoversScreen(geometry) || IsScreenTriangle(geometry, material.FullscreenFromPosition, material.side));

        /// <summary>One front-facing triangle (-1,-1), (3,-1), (-1,3): the usual fullscreen triangle.</summary>
        private static bool IsScreenTriangle(BufferGeometry geometry, bool fromPosition, Side side)
        {
            if (geometry.GetType() != typeof(BufferGeometry) || side == BackSide ||
                geometry.getAttribute("position") is not { itemSize: 2 or 3, array.Length: > 0 } position ||
                position.array.Length != 3 * position.itemSize || geometry.index is not null) return false;
            var values = position.array;
            int size = position.itemSize;
            int first = -1;
            for (int i = 0; i < 3; i++) if (values[i * size] == -1 && values[i * size + 1] == -1) first = i;
            if (first < 0) return false;
            int right = (first + 1) % 3 * size, top = (first + 2) % 3 * size;
            if (values[right] != 3 || values[right + 1] != -1 || values[top] != -1 || values[top + 1] != 3) return false;
            if (fromPosition) return true;
            if (geometry.getAttribute("uv") is not { itemSize: 2 } uv || uv.array.Length != 6) return false;
            for (int i = 0; i < 3; i++)
                if (uv.array[i * 2] != values[i * size] * .5f + .5f || uv.array[i * 2 + 1] != values[i * size + 1] * .5f + .5f) return false;
            return true;
        }

        /// <summary>
        /// WebGL never rejects a fragment on a target without a depth buffer. The engine's scene passes always own one,
        /// so the picture is the same only when no drawn material tests depth.
        /// </summary>
        private static void CheckDepthless(ThreeDraw draw)
        {
            void Visit(Object3D node)
            {
                if (!node.visible) return;
                if (node is Mesh mesh && draw.Hidden?.Contains(mesh) != true)
                {
                    var material = draw.Materials is { } overrides && overrides.TryGetValue(mesh, out var replaced) ? replaced : mesh.material;
                    if (material.visible && (material switch { ShaderMaterial shader => shader.depthTest, BillboardMaterial billboard => billboard.depthTest, _ => true }))
                        throw new RenderContractException("THREE_TARGET_DEPTHLESS",
                            $"{draw.Label}: a scene drawn into a target with depthBuffer: false needs depthTest: false on every material.")
                        { Hint = "Set depthTest: false on the scene's materials, or depthBuffer: true on the WebGLRenderTarget." };
                }
                foreach (var child in node.children) Visit(child);
            }
            Visit(draw.Scene!);
        }

        internal static bool CoversScreen(BufferGeometry geometry)
        {
            if (geometry is not PlaneGeometry || geometry.getAttribute("position") is not { itemSize: 3 } position) return false;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            var values = position.array;
            for (int i = 0; i + 2 < values.Length; i += 3)
            {
                minX = Math.Min(minX, values[i]); maxX = Math.Max(maxX, values[i]);
                minY = Math.Min(minY, values[i + 1]); maxY = Math.Max(maxY, values[i + 1]);
            }
            return minX == -1 && maxX == 1 && minY == -1 && maxY == 1;
        }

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
                if (i < end - 1 && draw.Target is null && (presentationScene is null || draw.Scene != presentationScene) && (i != main || lastScene != end - 1))
                    throw ThreeContract.Unsupported($"WebGLRenderer draw {i + 1}: {draw.Label}",
                        "Draw offscreen cameras first, then draw the main camera and any fullscreen passes.");
                additionalCameras |= i < main && draw.Scene is not null;
                if (draw.Target is not { } target) continue;
                if (target.DepthOnly && (i >= main || draw.OrthographicCamera is null))
                    throw new RenderContractException("THREE_TARGET_DEPTH_ONLY", "Draw a depth-only target with an offscreen OrthographicCamera before the main scene.");
                target.texture.CheckSampler(draw.Label);
                // A full-coverage opaque quad writes the same value at every
                // sample, so its resolved value is the fragment result itself.
                if (target.samples != 0 && draw.Material is { } quad && WritesPartially(quad))
                    throw new RenderContractException("THREE_TARGET_SAMPLES", "Use an opaque fullscreen write or a scene for partial multisample coverage.");
                if (!targets.TryAdd(target, i))
                {
                    CheckRewrite(draws, targets[target], i, main);
                    continue;
                }
                if (draw.Scene is not null && target.format == RedFormat)
                    throw new RenderContractException("THREE_TARGET_RED_RASTER",
                        $"{draw.Label}: use RedFormat on a fullscreen numerical target before the first scene render.");
                if (draw.Scene is not null && !draw.FullscreenCopy && !target.depthBuffer)
                    CheckDepthless(draw);
                if (i > main && target.format == RedFormat)
                    throw new RenderContractException("THREE_TARGET_RED_COLOR_PASS",
                        $"{draw.Label}: RedFormat belongs to a fullscreen numerical target before the first scene render.");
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

        /// <summary>a → b → a: each fullscreen write has its own slot. Readers see the latest write.</summary>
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
            bool numerical = index < main && draws[first].Material is not null;
            if (draw.Scene is not null || !numerical && (first < main || index <= main))
                throw new RenderContractException("THREE_TARGET_LOAD",
                    $"Draw {index + 1} ({draw.Label}) writes a target already drawn this frame. Keep repeated FullScreenQuad writes " +
                    "on the same side of the main draw, or overwrite its color in a post pass. " +
                    "To resume a scene, set autoClear = false and keep the same camera and target layout.");
            if (target.depthTexture is not null)
                throw new RenderContractException("THREE_TARGET_LOAD",
                    $"Draw {index + 1} ({draw.Label}) writes a target with depthTexture again. Write the fullscreen result to another WebGLRenderTarget.");
            if (draws[first].Layout != draw.Layout)
                throw new RenderContractException("THREE_TARGET_LOAD",
                    $"Draw {index + 1} ({draw.Label}) changes the target's size or sampler between two writes in one frame.");
            foreach (var name in draw.Material!.Samplers.Keys)
                if (QuadSampler(draw, draw.Material, name) is RenderTargetTexture color && color.Target == target)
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
                    if (postTargets.TryGetValue(target, out var extent))
                    {
                        if (!target.texture.generateMipmaps) extent.Check(postLayout, viewport);
                    }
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
