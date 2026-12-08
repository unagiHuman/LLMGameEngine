using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Three.Addons;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

public abstract partial class ThreePostModule<TScene> where TScene : THREE.IScene
{
    private ShaderProgram ComposerOutput()
    {
        _ = renderer.CookedComposer;
        var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
        var input = GlslInputs.Post(graph).CompilePost("""
            uniform sampler2D iChannel0;
            void mainImage(out vec4 color, in vec2 xy) {
                color = texture(iChannel0, vUv);
            }
            """);
        var enabled = graph.Uniform<ShaderFloat>(THREE.WebGLRenderer.ComposerOutputUniform);
        var display = renderer.Display.FinishScreen(graph, input);
        var output = graph.Select(graph.Less(graph.Constant(.5f), enabled), display, input);
        graph.NoteGlslOutput(output);
        return graph.Build("threeComposerOutput", GlslOutputs.Color(graph, output, ColorOutputEncoding.DisplaySrgb));
    }

    private SkeletonPostPass ConfigureComposer(EffectComposer composer, ColorPipelineBuilder colors,
        ShaderDevelopmentCooker cooker, Dictionary<string, RenderStorageBuffer> buffers)
    {
        var input = colors.SceneColor;
        for (int i = 1; i < composer.Registered.Count; i++)
        {
            string id = EffectComposer.PassId(i);
            switch (composer.At(i))
            {
                case ShaderPass shader:
                    input = CookComposerShader(shader, colors, cooker, buffers, input, id);
                    break;
                case UnrealBloomPass bloom:
                    input = PyramidBloomAuthoring.Add(colors, cooker, id, input, (float)bloom.threshold,
                        bloom.AdditiveIntensity, (float)bloom.radius);
                    break;
            }
        }
        return new(input, new Dictionary<string, float[]>(StringComparer.Ordinal)
        {
            [THREE.WebGLRenderer.ComposerOutputUniform] = [renderer.ComposerOutputEnabled ? 1f : 0f]
        });
    }

    private RenderColor CookComposerShader(ShaderPass shader, ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker,
        Dictionary<string, RenderStorageBuffer> buffers, RenderColor input, string id)
    {
        var material = shader.material;
        var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
        var glsl = new ShaderGlslCompiler(graph);
        glsl.BindDeferred("uv", graph.ThreeFullscreenUv);
        glsl.BindDeferred("vUv", graph.ThreeFullscreenUv);
        material.BindValues(graph, glsl);
        var source = graph.ColorBuffer(shader.textureID);
        source.ThreeTarget = true;
        glsl.BindResource(shader.textureID, source);
        foreach (var (name, texture) in material.Samplers)
        {
            if (name == shader.textureID) continue;
            var sampler = graph.StorageBuffer(name, texture.SamplingMip, texture is THREE.DataTexture { IsHalf: true });
            if (texture is THREE.ImageTexture image) image.BindSampler(sampler);
            glsl.BindResource(name, sampler);
        }
        var rgba = material.CompileThreePass(glsl, material.ThreeFragmentSource(screen: false), id);
        var program = graph.Build("threeComposerShader", GlslOutputs.Color(graph, rgba));
        var samples = program.Resources.ToDictionary(resource => resource.Name, resource =>
        {
            if (resource.Name == shader.textureID)
                return ColorSampleBinding.Color(input, TextureFilter.Linear);
            return ColorSampleBinding.DataTexture(buffers[renderer.TextureSource(material.Samplers[resource.Name]).Id]);
        }, StringComparer.Ordinal);
        return colors.Shader(id, input, cooker.Cook(program, RenderShaderKind.Color).Package,
            material.InitialValues(program), samples: samples);
    }
}
