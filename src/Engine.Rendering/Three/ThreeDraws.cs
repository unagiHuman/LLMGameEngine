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
            if (!autoClear && !clearRequested)
                throw ThreeContract.Unsupported("WebGLRenderer.autoClear = false without clear()",
                    "Each declared pass overwrites its destination. Call clear() before render().");
            if (scene is null && material is null)
                throw new ArgumentNullException(nameof(material));
            commands.Add(new(Name("threePass", (uint)commands.Count), activeTarget, scene, camera, material,
                autoClear ? clearColor : explicitClearColor));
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
            mainDraw = declaration.Length - 1;
            while (mainDraw >= 0 && declaration[mainDraw].Scene is null) mainDraw--;
            if (mainDraw < 0 || declaration[^1].Target is not null)
                throw ThreeContract.Unsupported("WebGLRenderer requires a scene draw and a final screen draw");
            var main = declaration[mainDraw];
            for (int i = 0; i < declaration.Length; i++)
            {
                var draw = declaration[i];
                if (i < mainDraw && draw.Scene is not null && draw.Scene != main.Scene ||
                    i < declaration.Length - 1 && draw.Target is null)
                    throw ThreeContract.Unsupported($"WebGLRenderer draw {i + 1}: {draw.Label}",
                        "Draw additional cameras of the same Scene first, then draw the main camera and any fullscreen passes.");
                if (draw.Target is not { } target) continue;
                target.texture.CheckSampler(draw.Label);
                if (!targetLayouts.TryAdd(target, (target.texture.Layout, target.depthTexture, target.width, target.height)))
                    throw ThreeContract.Unsupported($"WebGLRenderer draws to the same WebGLRenderTarget twice (draw {i + 1})");
                if (draw.Scene is not null && (!target.depthBuffer || target.texture.generateMipmaps || target.texture.wrapS != ClampToEdgeWrapping))
                    throw ThreeContract.Unsupported(draw.Label + " scene target options",
                        "Scene targets require depthBuffer and clamp sampling without mipmaps.");
                if (target.depthTexture is { } depth && (depth.Layout != DepthSampler ||
                    i >= mainDraw || draw.Scene is null))
                    throw ThreeContract.Unsupported(draw.Label + " depthTexture", "Readable depth is available on additional camera targets with nearest clamp.");
            }
        }

        private static TextureLayout DepthSampler => new(NearestFilter, NearestFilter, ClampToEdgeWrapping, ClampToEdgeWrapping, false);

        private void CheckDraws()
        {
            for (int i = 0; i < Math.Max(commands.Count, declaration.Length); i++)
            {
                var expected = i < declaration.Length ? declaration[i] : null;
                var actual = i < commands.Count ? commands[i] : null;
                if (expected is null || actual is null || expected.Target != actual.Target ||
                    expected.Scene != actual.Scene || expected.Camera != actual.Camera || expected.Material != actual.Material)
                {
                    string changed = expected is null ? "extra draw" : actual is null ? "missing draw" :
                        expected.Target != actual.Target ? "target changed" : expected.Scene != actual.Scene ? "scene changed" :
                        expected.Camera != actual.Camera ? "camera changed" : "quad material changed";
                    lastDiagnostic = $"Draw {i + 1} ({changed}): expected {expected?.Label ?? "end of frame"}, received {actual?.Label ?? "end of frame"}.";
                    throw new RenderContractException("THREE_RENDER_ORDER_CHANGED", lastDiagnostic);
                }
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
    }
}
