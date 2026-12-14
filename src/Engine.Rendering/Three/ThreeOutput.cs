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
