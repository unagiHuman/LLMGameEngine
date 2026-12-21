using Engine.Rendering.Vulkan;
using Engine.Three.Addons;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

public abstract partial class ThreePostModule<TScene> where TScene : THREE.IScene
{
    // The auxiliary view writes camera-space normals. SSR reads depth from the beauty pass.
    // Post UVs start at the top left. The view-space math uses WebGL's upward Y.
    private static RenderColor CookScreenEffect(IScreenEffect effect, ColorPipelineBuilder colors,
        ShaderDevelopmentCooker cooker, RenderColor input, RenderStorageBuffer? intermediate, THREE.WebGLRenderTarget? target)
    {
        var stages = new EffectStages(colors, cooker, effect, intermediate is null ? Read(input) :
            ColorSampleBinding.Buffer(intermediate, target!.texture.SamplingFilter, target.texture.SamplingAddress));
        return effect switch
        {
            GTAOPass ao => CookGtao(stages, input, ao),
            SSRPass ssr => CookSsr(stages, input, ssr),
            _ => throw new RenderContractException("THREE_COMPOSER_PASS_UNSUPPORTED")
        };
    }

    private sealed class EffectStages
    {
        internal readonly ColorPipelineBuilder Colors;
        internal readonly ScreenEffectState State;
        internal readonly ColorSampleBinding Incoming;
        private readonly ShaderDevelopmentCooker cooker;
        private readonly bool effectIsSsr;
        private readonly Dictionary<string, Dictionary<string, float[]>> values = new();

        internal EffectStages(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker, IScreenEffect effect, ColorSampleBinding incoming)
        {
            Incoming = incoming;
            effectIsSsr = effect is SSRPass;
            (Colors, this.cooker, State) = (colors, cooker, effect.State);
            effect.Submit(true, (pass, name, value) =>
            {
                if (!values.TryGetValue(pass!, out var stage)) values.Add(pass!, stage = new());
                stage.Add(name, value.Components());
            });
        }

        internal RenderColor Add(string id, RenderColor input, string fragment,
            params (string Name, ColorSampleBinding Source)[] sources)
        {
            var graph = ThreeGlslMath.Graph();
            // The composite and denoised color can feed a nearest-clamp
            // consumer without a Float4 export. Preserve the software linear
            // filter and the SSR bounce/history inputs at their original precision.
            graph.FullscreenFragment = id == State.Id || !effectIsSsr && id == State.Filter;
            var compiler = new ShaderGlslCompiler(graph);
            compiler.Bind("vUv", graph.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None));
            compiler.Bind("fragCoord", graph.ReuseInput<ShaderFloat2>("uv", ShaderSemantic.None));
            compiler.ThreeControlFlow = true;
            compiler.RuntimeLoopIterationLimit = ShaderGlslControl.MaximumIterations;
            var uniforms = values[id];
            var header = new System.Text.StringBuilder();
            foreach (string key in uniforms.Keys)
            {
                compiler.Bind(key, graph.Uniform<ShaderFloat4>(key));
                header.Append("uniform vec4 ").Append(key).AppendLine(";");
            }
            var bindings = new Dictionary<string, ColorSampleBinding>();
            foreach (var (name, source) in sources)
            {
                bindings.Add(name, source);
                var sampler = source.Asset is not null ? graph.PostTexture2D(name, source.Semantic) :
                    source.DepthProducer is not null ? graph.Depth2D(name) :
                    source.Producer is { } color && (color == Colors.SceneColor || name == "denoised") ?
                        graph.ThreeSampleResult(name) :
                    source.BufferProducer?.Sampler(graph, name) ?? graph.ColorBuffer(name);
                compiler.BindResource(name, sampler);
                header.Append("uniform sampler2D ").Append(name).AppendLine(";");
            }
            var pixel = compiler.CompilePost(header.Append(fragment).ToString(), id + ".frag");
            var entry = effectIsSsr && id == State.Id ? SSRPass.CompositeProgram : "threeScreenEffect";
            var program = graph.Build(entry, GlslOutputs.Color(graph, pixel));
            return Colors.Shader(id, input, cooker.Cook(program, RenderShaderKind.Color).Package, uniforms, samples: bindings);
        }
    }

    private const string Surface = """
        float distanceAt(vec2 q) {
            float z = textureLod(depthMap,q,0.0).x;
            return clipInfo.x*clipInfo.y / (clipInfo.y + z*(clipInfo.x-clipInfo.y));
        }
        vec3 orientation(vec2 q) {
            vec3 n = textureLod(normals,q,0.0).xyz*2.0-1.0;
            return n*inversesqrt(max(dot(n,n),1e-10));
        }
        float depthPreview(vec2 q) {
            return (clipInfo.y-distanceAt(q))/(clipInfo.y-clipInfo.x);
        }

        """;

    private const string Geometry = Surface + """
        vec3 pointAt(vec2 q, float d) {
            vec2 ndc = (q-0.5)*vec2(2.0,-2.0);
            return vec3((ndc+lens.zw)*d/lens.xy,-d);
        }

        """;

    private static ColorSampleBinding Read(RenderColor image) => ColorSampleBinding.Color(image, TextureFilter.Nearest);
}
