using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Three.Addons;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

public abstract partial class ThreePostModule<TScene> where TScene : THREE.IScene
{
    private ShaderProgram ComposerOutput()
    {
        var composer = renderer.CookedComposer!;
        var target = composer.Target is not null && composer.Registered.LastOrDefault(pass => pass is ShaderPass or IScreenEffect) is ShaderPass
            ? composer.Target : null;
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
        // Let OutputPass sample the blended image directly. Intermediate filters
        // and explicit targets keep their own storage and scheduling contracts.
        bool sampleImage = target is null && composer.SamplingPass is not null &&
            composer.Registered.All(p => p is SSAARenderPass or RenderPass or OutputPass);
        if (sampleImage) glsl.BindResource("sampleResult", graph.ThreeSampleResult());
        var input = glsl.CompilePost(sampleImage ? copy.Replace("iChannel0", "sampleResult", StringComparison.Ordinal) :
            target is null ? copy : copy.Replace("iChannel0", "composerTarget", StringComparison.Ordinal));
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
        if (composer.SamplingPass is not null) input = CookSamples(colors, cooker);
        RenderStorageBuffer? intermediate = null;
        for (int i = composer.At(0) is SSRPass ? 0 : 1; i < composer.Registered.Count; i++)
        {
            string id = EffectComposer.PassId(i);
            switch (composer.At(i))
            {
                case IScreenEffect effect:
                    input = CookScreenEffect(effect, colors, cooker, input, intermediate, composer.Target);
                    intermediate = null;
                    break;
                case ShaderPass shader:
                    if (composer.TargetExtent is { } extent)
                        intermediate = CookComposerTarget(shader, colors, cooker, buffers, input, intermediate, id, extent, composer.Target!);
                    else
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
        }, intermediate is null ? null : new Dictionary<string, ColorSampleBinding>(StringComparer.Ordinal)
        {
            ["composerTarget"] = ColorSampleBinding.Buffer(intermediate, composer.Target!.texture.SamplingFilter, composer.Target.texture.SamplingAddress)
        });
    }

    private RenderStorageBuffer CookComposerTarget(ShaderPass shader, ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker,
        Dictionary<string, RenderStorageBuffer> buffers, RenderColor scene, RenderStorageBuffer? input, string id,
        THREE.PostTargetExtent extent, THREE.WebGLRenderTarget target)
    {
        var material = shader.material;
        var dest = PostTarget(colors, id, extent, target);
        var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
        var glsl = GlslInputs.ThreeQuad(graph, numerical: true, material.FullscreenDepth, material.uniforms, material.FullscreenVarying);
        glsl.QuantizeThreeColorTarget = target.type == THREE.UnsignedByteType;
        material.BindPassValues(graph, glsl);
        var source = input?.Sampler(graph, shader.textureID) ?? graph.ColorBuffer(shader.textureID);
        source.ThreeTarget = true;
        glsl.BindResource(shader.textureID, source);
        BindComposerSamplers(graph, glsl, shader);
        var output = glsl.CompilePass(material.ThreeFragmentSource(screen: false), id + ".frag");
        var program = dest.BuildGlslPass(graph, "threeComposerTarget", output);
        var samplerState = target.texture;
        var samples = program.Resources.ToDictionary(resource => resource.Name, resource =>
            resource.Name != shader.textureID
                ? ComposerSample(material, resource.Name, program, colors, buffers)
                : input is null ? ColorSampleBinding.Color(scene, samplerState.SamplingFilter, samplerState.SamplingAddress)
                : ColorSampleBinding.Buffer(input, samplerState.SamplingFilter, samplerState.SamplingAddress), StringComparer.Ordinal);
        colors.Compute(id, cooker.Cook(program, RenderShaderKind.Compute).Package, dest, material.InitialValues(program), samples);
        return dest;
    }

    // Extra ShaderPass samplers: cooked data/image textures, or the composer target depthTexture (RenderPass scene depth).
    private bool ComposerDepth(THREE.Texture texture)
        => texture is THREE.DepthTexture && renderer.TextureSource(texture) is { Kind: THREE.SourceKind.Main, Plane: RenderViewPlane.Depth };

    private void BindComposerSamplers(ShaderGraphBuilder graph, ShaderGlslCompiler glsl, ShaderPass shader)
    {
        foreach (var (name, texture) in shader.material.Samplers)
        {
            if (name == shader.textureID) continue;
            if (ComposerDepth(texture))
            {
                var depth = graph.Depth2D(name);
                depth.ThreeTarget = true;
                glsl.BindResource(name, depth);
                continue;
            }
            var sampler = graph.ThreeUploadedImage(name, texture);
            if (texture is THREE.ImageTexture image) image.BindSampler(sampler);
            glsl.BindResource(name, sampler);
        }
    }

    private ColorSampleBinding ComposerSample(THREE.ShaderMaterial material, string name, ShaderProgram program,
        ColorPipelineBuilder colors, Dictionary<string, RenderStorageBuffer> buffers)
    {
        var texture = material.Samplers[name];
        if (ComposerDepth(texture))
            return program.IsGlslPass ? ColorSampleBinding.Depth() : ColorSampleBinding.Depth(colors.SceneDepth);
        return ColorSampleBinding.DataTexture(buffers[renderer.TextureSource(texture).Id]);
    }

    private RenderColor CookComposerShader(ShaderPass shader, ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker,
        Dictionary<string, RenderStorageBuffer> buffers, RenderColor input, string id)
    {
        var material = shader.material;
        var graph = ThreeGlslMath.Graph();
        var glsl = new ShaderGlslCompiler(graph);
        glsl.BindDeferred("uv", graph.ThreeFullscreenUv);
        glsl.BindDeferred("vUv", graph.ThreeFullscreenUv);
        GlslInputs.BindThreeFullscreenFragCoord(graph, glsl, material.FullscreenDepth);
        material.BindPassValues(graph, glsl);
        var source = graph.ColorBuffer(shader.textureID);
        source.ThreeTarget = true;
        glsl.BindResource(shader.textureID, source);
        BindComposerSamplers(graph, glsl, shader);
        var rgba = material.CompileThreePass(glsl, material.ThreeFragmentSource(screen: false), id);
        var program = graph.Build("threeComposerShader", GlslOutputs.Color(graph, rgba));
        var samples = program.Resources.ToDictionary(resource => resource.Name, resource =>
        {
            if (resource.Name == shader.textureID)
                return ColorSampleBinding.Color(input, TextureFilter.Linear);
            return ComposerSample(material, resource.Name, program, colors, buffers);
        }, StringComparer.Ordinal);
        return colors.Shader(id, input, cooker.Cook(program, RenderShaderKind.Color).Package,
            material.InitialValues(program), samples: samples);
    }
}
