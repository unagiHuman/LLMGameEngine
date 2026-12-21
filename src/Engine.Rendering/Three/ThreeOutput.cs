using Engine.Rendering;
using N = System.Numerics;
using Rgb = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat3>;
using Rgba = Engine.Rendering.ShaderExpr<Engine.Rendering.ShaderFloat4>;

namespace Engine.Three;

public static partial class THREE
{
    public enum ToneMapping { None = 0, Linear = 1, Reinhard = 2, Cineon = 3, AcesFilmic = 4, AgX = 6, Neutral = 7 }
    public const ToneMapping NoToneMapping = ToneMapping.None;
    public const ToneMapping LinearToneMapping = ToneMapping.Linear;
    public const ToneMapping ReinhardToneMapping = ToneMapping.Reinhard;
    public const ToneMapping CineonToneMapping = ToneMapping.Cineon;
    public const ToneMapping ACESFilmicToneMapping = ToneMapping.AcesFilmic;
    public const ToneMapping AgXToneMapping = ToneMapping.AgX;
    public const ToneMapping NeutralToneMapping = ToneMapping.Neutral;
    public const string NoColorSpace = "";
    public const string SRGBColorSpace = "srgb";
    public const string LinearSRGBColorSpace = "srgb-linear";

    public sealed partial class WebGLRenderer
    {
        public ToneMapping toneMapping { get; set; }
        public double toneMappingExposure { get; set; } = 1;
        public string outputColorSpace { get; set; } = SRGBColorSpace;
        internal ThreeDisplay Display { get; private set; } = ThreeDisplay.Default;
        internal Texture? ScreenBackground { get; private set; }
        private bool CompensateScreen => composer is null && declaration[^1].Scene is not null;
        private ShaderProgram? compensateClear;
        private readonly Dictionary<N.Vector4, N.Vector4> screenClears = new();

        /// <summary>Cook declaration. The host also checks the concrete pipeline and frame before presenting.</summary>
        public string DirectOutput { get; private set; } = "fallback:disabled";
        internal bool DirectScreen => DirectOutput == "direct";

        private void SelectDirectOutput()
        {
            if (LegacyScreenFxaa && ScreenSamples != 0 && (HasComposer || declaration[mainDraw].Target is not null))
                throw new RenderContractException("THREE_SCREEN_SAMPLES", "Set samples on the main render target instead.");
            var mode = DirectOutputMode();
            if (mode == "0") return;
            if (DirectOutputBlocker() is { } reason)
            {
                DirectOutput = DirectFallback(mode, reason);
                return;
            }
            // Set before capturing *any* recipes, including swaps, billboards and retained batches.
            Display = Display with { BlendOnScreen = true };
            DirectOutput = "direct";
        }

        private string? DirectOutputBlocker()
        {
            static string? Blocker(MeshColorMaterial material) => material switch
            {
                MeshPhysicalMaterial { transmission: > 0 } => "transmission",
                MeshStandardMaterial { Imported: { } imported } when imported is not
                    { Blend: ForwardMaterialBlend.Opaque, AlphaCutoff: null, PbrMaps: null, VertexColors: false } => "native-gltf",
                _ => null
            };
            foreach (var (node, _) in nodes)
                if (node is Mesh { material: MeshColorMaterial material } && Blocker(material) is { } reason) return reason;
            if (createdResources is { } resources)
                foreach (var material in resources.ForwardMaterials)
                    if (!material.Disposed && Blocker(material) is { } reason) return reason;
            if (HasComposer) return "composer";
            if (cookedCube is not null) return "cube-camera";
            if (cookedTargets.Keys.Any(target => target.textures.Count > 1)) return "mrt";
            if (usesOffscreenCameras) return "additional-view";
            if (declaration[^1].Material is not null) return "final-quad";
            if (declaration.Length != 1 || cookedTargets.Count != 0 || optionalColors.Length != 0) return "additional-pass";
            if (ScreenBackground is not null || declaration[0].Scene?.background is HDRTexture) return "texture-background";
            if (!Display.Srgb) return "linear-output";
            if (ThreeGlslMath.CheckNonfinite) return "nonfinite-diagnostics";
            return null;
        }

        private ThreeDisplay DisplaySettings()
        {
            var tone = toneMapping switch
            {
                NoToneMapping => ToneMapOperator.None,
                LinearToneMapping => ToneMapOperator.Linear,
                ReinhardToneMapping => ToneMapOperator.Reinhard,
                CineonToneMapping => ToneMapOperator.Cineon,
                ACESFilmicToneMapping => ToneMapOperator.AcesDisplayFit,
                AgXToneMapping => ToneMapOperator.AgX,
                NeutralToneMapping => ToneMapOperator.Neutral,
                _ => throw ThreeContract.Unsupported($"WebGLRenderer.toneMapping ({(int)toneMapping})",
                    "Use NoToneMapping, LinearToneMapping, ReinhardToneMapping, CineonToneMapping, ACESFilmicToneMapping, AgXToneMapping or NeutralToneMapping.")
            };
            if (!double.IsFinite(toneMappingExposure) || toneMappingExposure is < .0001 or > 10000)
                throw new RenderContractException("THREE_TONE_EXPOSURE", "WebGLRenderer.toneMappingExposure requires a finite value in [0.0001, 10000].");
            if (outputColorSpace is not (SRGBColorSpace or LinearSRGBColorSpace))
                throw ThreeContract.Unsupported($"WebGLRenderer.outputColorSpace ({outputColorSpace})", "Use SRGBColorSpace or LinearSRGBColorSpace.");
            return new(tone, (float)toneMappingExposure, outputColorSpace == SRGBColorSpace);
        }

        private void CheckDisplaySettings()
        {
            if (DisplaySettings() != (Display with { BlendOnScreen = false }))
                throw new RenderContractException("THREE_DISPLAY_LAYOUT_CHANGED",
                    "Set WebGLRenderer toneMapping, toneMappingExposure and outputColorSpace in Create(), then Cook the scene.");
        }

        private Texture? ReadScreenBackground(IReadOnlyList<ThreeDraw> draws)
        {
            Texture? background = null;
            for (int i = 0; i < draws.Count; i++)
            {
                var draw = draws[i];
                if (draw.Scene?.background is null or Color or HDRTexture) continue;
                if (draw.Scene.background is not (ImageTexture or DataTexture) || draw.Target is not null || !CompensateScreen)
                    throw ThreeContract.Unsupported("Scene.background",
                        "Use Color on any view, or an ImageTexture or DataTexture on a scene drawn directly to the screen.");
                background = (Texture)draw.Scene.background;
            }
            return background;
        }

        private N.Vector4 ScreenClear(N.Vector4 color)
        {
            if (Display.BlendOnScreen ? !Display.Srgb : Display.Tone == ToneMapOperator.None) return color;
            if (screenClears.TryGetValue(color, out var previous)) return previous;
            if (compensateClear is null)
            {
                var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget);
                var input = graph.Input<ShaderFloat4>("clear");
                var rgb = graph.Rgb(input);
                var clearRgb = Display.BlendOnScreen ? Display.Encode(graph, rgb) : Display.UndoTone(graph, rgb);
                compensateClear = graph.Build("threeScreenClear", graph.Compose(clearRgb, graph.Component(input, 3)));
            }
            var clear = ShaderEvaluator.Evaluate(compensateClear, new Dictionary<string, N.Vector4> { ["clear"] = color });
            if (screenClears.Count == 16) screenClears.Clear();
            screenClears.Add(color, clear);
            return clear;
        }
    }

    internal static string DirectOutputMode() => Environment.GetEnvironmentVariable("ENGINE_RENDER_THREE_DIRECT_OUTPUT") switch
    {
        null or "" or "0" => "0",
        "auto" => "auto",
        "1" => "1",
        _ => throw new RenderContractException("THREE_DIRECT_OUTPUT_MODE", "Use 0 (default), auto or 1 (required).")
    };

    internal static string DirectFallback(string mode, string reason) => mode == "1"
        ? throw new RenderContractException("THREE_DIRECT_OUTPUT_UNAVAILABLE", reason)
        : "fallback:" + reason;

    // Keep a real identity post in the saved plan for diagnostic readbacks and late fallback.
    // Verify its entire IR before omitting it. An author entry point alone cannot opt in.
    internal const string DirectEntry = "threeDirectOutput";
    internal static ShaderProgram DirectPost()
    {
        var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
        var scene = GlslInputs.Post(graph).CompilePost("""
            uniform sampler2D iChannel0;
            void mainImage(out vec4 color, in vec2 xy) {
                color = texture(iChannel0, vUv).rgba;
            }
            """);
        return graph.Build(DirectEntry, GlslOutputs.Color(graph, scene, ColorOutputEncoding.DisplaySrgb));
    }

    internal static ShaderProgram ComposerProgram(ThreeDisplay settings, WebGLRenderTarget? target, bool sampleImage)
    {
        var graph = ThreeGlslMath.Graph();
        var glsl = GlslInputs.Post(graph);
        if (target is not null)
            glsl.BindResource("composerTarget", graph.StorageBuffer("composerTarget", TextureMipFilter.None, target.type == THREE.HalfFloatType));
        const string copy = """
            uniform sampler2D iChannel0;
            void mainImage(out vec4 color, in vec2 xy) {
                color = texture(iChannel0, vUv);
            }
            """;
        if (sampleImage) glsl.BindResource("sampleResult", graph.ThreeSampleResult());
        var input = glsl.CompilePost(sampleImage ? copy.Replace("iChannel0", "sampleResult", StringComparison.Ordinal) :
            target is null ? copy : copy.Replace("iChannel0", "composerTarget", StringComparison.Ordinal));
        var enabled = graph.Uniform<ShaderFloat>(THREE.WebGLRenderer.ComposerOutputUniform);
        var display = settings.FinishScreen(graph, input);
        var output = graph.Select(graph.Less(graph.Constant(.5f), enabled), display, input);
        graph.NoteGlslOutput(output);
        return graph.Build("threeComposerOutput", GlslOutputs.Color(graph, output, ColorOutputEncoding.DisplaySrgb));
    }

    internal static ShaderProgram BasicScreenProgram()
    {
        // Without a final quad, match the WebGLRenderer defaults: NoToneMapping and SRGBColorSpace output.
        var graph = new ShaderGraphBuilder();
        var rgba = GlslInputs.Post(graph).CompilePost("""
            uniform sampler2D iChannel0;
            void mainImage(out vec4 color, in vec2 xy) {
                vec4 linear = texture(iChannel0, vUv);
                vec3 c = max(linear.rgb, vec3(0.0));
                vec3 srgb = mix(pow(c, vec3(0.41666)) * 1.055 - vec3(0.055), c * 12.92, step(c, vec3(0.0031308)));
                color = vec4(srgb, linear.a);
            }
            """);
        return graph.Build("threeBasicPost", GlslOutputs.Color(graph, rgba, ColorOutputEncoding.DisplaySrgb));
    }

    internal readonly record struct ThreeDisplay(ToneMapOperator Tone, float Exposure, bool Srgb)
    {
        internal bool BlendOnScreen { get; init; }
        internal static ThreeDisplay Default => new(ToneMapOperator.None, 1, true);
        internal Rgb ApplyTone(ShaderGraphBuilder b, Rgb rgb) => RenderToneMapping.MapDisplayLinear(b, rgb, Tone, Exposure);
        internal Rgb UndoTone(ShaderGraphBuilder b, Rgb rgb) => RenderToneMapping.UndoDisplayLinear(b, rgb, Tone, Exposure);

        internal Rgb Encode(ShaderGraphBuilder b, Rgb rgb)
        {
            if (!Srgb) return rgb;
            ShaderExpr<ShaderFloat> Channel(int index)
            {
                var x = b.Component(rgb, index);
                return b.Select(b.Less(x, b.Constant(.0031308f)), b.Scale(x, b.Constant(12.92f)),
                    b.Subtract(b.Scale(b.Pow(b.Max(x, b.Constant(0f)), b.Constant(1f / 2.4f)), b.Constant(1.055f)), b.Constant(.055f)));
            }
            return b.Vector3(Channel(0), Channel(1), Channel(2));
        }

        internal Rgb Decode(ShaderGraphBuilder b, Rgb rgb)
        {
            if (!Srgb) return rgb;
            ShaderExpr<ShaderFloat> Channel(int index)
            {
                var x = b.Component(rgb, index);
                return b.Select(b.Less(x, b.Constant(.04045f)), b.Scale(x, b.Constant(1f / 12.92f)),
                    b.Pow(b.Max(b.Scale(b.Add(x, b.Constant(.055f)), b.Constant(1f / 1.055f)), b.Constant(0f)), b.Constant(2.4f)));
            }
            return b.Vector3(Channel(0), Channel(1), Channel(2));
        }

        internal Rgba FinishScreen(ShaderGraphBuilder graph, Rgba rgba)
            => BlendOnScreen ? rgba : graph.Compose(Encode(graph, ApplyTone(graph, graph.Rgb(rgba))), graph.Component(rgba, 3));

        internal void BindChunks(ShaderGraphBuilder graph, ShaderGlslCompiler compiler, bool toneMapped)
        {
            var display = this;
            compiler.ThreeColorChunk = (name, rgb) => name == "engineThreeToneChunk"
                ? toneMapped ? display.ApplyTone(graph, rgb) : rgb : display.Encode(graph, rgb);
        }

        internal void BindMaterialOutput(ShaderGraphBuilder graph, ShaderGlslCompiler compiler, bool toneMapped, bool perView)
        {
            ShaderExpr<ShaderBool> Screen() => graph.Less(graph.ReuseInput<ShaderFloat>("engineThreeDisplayView", ShaderSemantic.None), graph.Constant(0f));
            BindChunks(graph, compiler, toneMapped);
            if (perView)
            {
                var chunk = compiler.ThreeColorChunk!;
                compiler.ThreeColorChunk = (name, rgb) => graph.Select(Screen(), chunk(name, rgb), rgb);
            }
            if (BlendOnScreen || !Srgb && Tone == ToneMapOperator.None) return;
            var display = this;
            compiler.ThreeMaterialOutput = rgba =>
            {
                var compensated = display.UndoTone(graph, display.Decode(graph, graph.Rgb(rgba)));
                var rgb = perView ? graph.Select(Screen(), compensated, graph.Rgb(rgba)) : compensated;
                return graph.Compose(rgb, graph.Component(rgba, 3));
            };
        }
    }
}
