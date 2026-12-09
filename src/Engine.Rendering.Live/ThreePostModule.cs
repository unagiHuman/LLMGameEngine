using Engine.Rendering;
using Engine.Rendering.Vulkan;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

/// <summary>Compile recorded fullscreen draws and data sources through the skeleton color pipeline.</summary>
public abstract partial class ThreePostModule<TScene> : ISkeletonPostProcessing, ISkeletonRenderBudget, ISkeletonHdrColor, ISkeletonAntialiasing
    where TScene : THREE.IScene
{
    private THREE.WebGLRenderer? capturedRenderer;
    private THREE.WebGLRenderer renderer => capturedRenderer ??= THREE.WebGLRenderer.CreateScene<TScene>();
    private IReadOnlyList<THREE.ThreeDraw> Draws => renderer.CaptureDraws();
    private THREE.ThreeDraw Final => Draws[^1];
    public RenderBudgetPolicy RenderBudget { get; } = THREE.CurrentDataBudget ??
        new(nativeBytes: 768L << 20, inputBytes: 16L << 20);
    public bool EnableFxaa => !renderer.HasComposer && (renderer.Antialias ?? true);
    public RenderHdrColorFormat HdrColor => renderer.HasComposer ? RenderHdrColorFormat.Rgba16Float :
        Draws[renderer.MainDrawIndex].Target?.type switch
    {
        THREE.HalfFloatType => RenderHdrColorFormat.Rgba16Float,
        THREE.UnsignedByteType => RenderHdrColorFormat.Rgba8Unorm,
        _ => RenderHdrColorFormat.Rgba32Float
    };

    public ShaderProgram BuildShader()
    {
        if (renderer.HasComposer) return ComposerOutput();
        if (Final.Material is not null) return ColorProgram(Final, ColorOutputEncoding.DisplaySrgb);
        if (renderer.ScreenBackground is { } background)
        {
            if (background is THREE.DataTexture) background.CheckSampler("DataTexture background");
            var display = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
            var compiler = GlslInputs.Post(display);
            var sampler = display.StorageBuffer("backgroundMap", background.SamplingMip, background is THREE.DataTexture { IsHalf: true });
            if (background is THREE.ImageTexture image) image.BindSampler(sampler);
            compiler.BindResource("backgroundMap", sampler);
            compiler.BindResource("backgroundDepth", display.Depth2D("backgroundDepth"));
            renderer.Display.BindChunks(display, compiler, toneMapped: true);
            var output = compiler.CompilePost("""
                uniform sampler2D iChannel0;
                uniform sampler2D backgroundMap;
                uniform sampler2D backgroundDepth;
                void mainImage(out vec4 color, in vec2 xy) {
                    vec4 scene = texture(iChannel0, vUv);
                    vec3 back = texture(backgroundMap, vec2(vUv.x, 1.0 - vUv.y)).rgb;
                    vec3 sceneDisplay = engineThreeColorChunk(engineThreeToneChunk(scene.rgb));
                    float depth = texture(backgroundDepth, vUv).r;
                    color = depth >= 1.0 ? vec4(engineThreeColorChunk(back), 1.0) : vec4(sceneDisplay, scene.a);
                }
                """);
            return display.Build("threeScreenBackground", GlslOutputs.Color(display, output, ColorOutputEncoding.DisplaySrgb));
        }
        if (renderer.Display != THREE.ThreeDisplay.Default)
        {
            var display = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
            var scene = GlslInputs.Post(display).CompilePost("""
                uniform sampler2D iChannel0;
                void mainImage(out vec4 color, in vec2 xy) {
                    color = texture(iChannel0, vUv).rgba;
                }
                """);
            var output = renderer.Display.FinishScreen(display, scene);
            display.NoteGlslOutput(output);
            return display.Build("threeScreenOutput", GlslOutputs.Color(display, output, ColorOutputEncoding.DisplaySrgb));
        }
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

    public SkeletonPostPass ConfigurePost(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker)
    {
        if (THREE.CurrentDataBudget is { } dataBudget)
            colors.StorageBudget(ThreeDataBudget.StorageBytes(dataBudget));
        var buffers = new Dictionary<string, RenderStorageBuffer>(StringComparer.Ordinal);
        var images = new Dictionary<string, RenderColor>(StringComparer.Ordinal);
        foreach (var source in renderer.CaptureTextures())
            if (source.Texture is THREE.DataTexture data)
                buffers.Add(source.Id, colors.DataTexture(source.Id, data.width, data.height, data.CopyPixels(),
                    data.SamplingMip, data.SamplingFilter, data.SamplingAddress,
                    data.IsHalf ? RenderBufferFormat.Rgba16Float : RenderBufferFormat.Rgba32Float));
            else if (source.Texture is THREE.ImageTexture image)
            {
                var (width, height, pixels) = image.CookPixels();
                buffers.Add(source.Id, colors.DataTexture(source.Id, width, height, pixels,
                    image.SamplingMip, image.FieldFilter, image.FieldAddress));
            }

        foreach (var draw in Draws.Take(renderer.MainDrawIndex))
        {
            if (draw.Material is not { } material || draw.Target is not { } target) continue;
            var texture = target.texture;
            var dest = colors.GlslTarget(draw.Id, target.width, target.height, texture.SamplingFilter, texture.SamplingAddress,
                texture.SamplingMip, target.type == THREE.HalfFloatType ? RenderBufferFormat.Rgba16Float : RenderBufferFormat.Rgba32Float);
            var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
            var rgba = Compile(graph, GlslInputs.ThreeQuad(graph, numerical: true, draw.Material!.FullscreenDepth, draw.Material.uniforms), draw);
            var program = dest.BuildGlslPass(graph, draw.Id, rgba);
            colors.Compute(draw.Id, cooker.Cook(program, RenderShaderKind.Compute).Package, dest, material.InitialValues(program), Samples(material, program));
            buffers.Add(draw.Id, dest);
        }

        foreach (var recipe in renderer.CapturePrograms())
            foreach (var (name, texture) in recipe.Material.Samplers)
            {
                var source = renderer.TextureSource(texture);
                if (buffers.TryGetValue(source.Id, out var field))
                    colors.ThreeMaterialField(recipe.Id, name, field,
                        texture is THREE.ImageTexture image ? image.FieldFilter : texture.SamplingFilter,
                        texture is THREE.ImageTexture wrapped ? wrapped.FieldAddress : texture.SamplingAddress);
            }

        if (renderer.CookedComposer is { } composer) return ConfigureComposer(composer, colors, cooker, buffers);

        var main = Draws[renderer.MainDrawIndex];
        var input = colors.SceneColor;
        images.Add(main.Id, input);
        foreach (var draw in Draws.Skip(renderer.MainDrawIndex + 1).SkipLast(1))
        {
            if (draw.Material is not { } material) continue;
            if (renderer.ColorTargetExtent(draw.Target) is { } extent)
            {
                var dest = PostTarget(colors, draw.Id, extent, draw.Target!.type);
                var graph = ThreeGlslMath.Graph();
                var output = Compile(graph, GlslInputs.ThreeQuad(graph, numerical: true, draw.Material!.FullscreenDepth, draw.Material.uniforms), draw);
                var compute = dest.BuildGlslPass(graph, draw.Id, output);
                colors.Compute(draw.Id, cooker.Cook(compute, RenderShaderKind.Compute).Package, dest,
                    material.InitialValues(compute), Samples(material, compute));
                buffers.Add(draw.Id, dest);
                continue;
            }
            var program = ColorProgram(draw, ColorOutputEncoding.SceneLinear);
            input = colors.Shader(draw.Id, input, cooker.Cook(program, RenderShaderKind.Color).Package,
                material.InitialValues(program), samples: Samples(material, program));
            images.Add(draw.Id, input);
        }

        foreach (var pass in renderer.CaptureOptionalColors())
        {
            var draw = new THREE.ThreeDraw(pass.Id, null, null, null, pass.Material, null);
            var program = ColorProgram(draw, ColorOutputEncoding.SceneLinear, pass.Type);
            colors.Shader(pass.Id, colors.SceneColor, cooker.Cook(program, RenderShaderKind.Color).Package,
                pass.Material.InitialValues(program), samples: Samples(pass.Material, program));
        }

        if (Final.Material is not { } final)
            return renderer.ScreenBackground is { } background
                ? new(input, Samples: new Dictionary<string, ColorSampleBinding>(StringComparer.Ordinal)
                {
                    ["backgroundMap"] = ColorSampleBinding.DataTexture(buffers[renderer.TextureSource(background).Id]),
                    ["backgroundDepth"] = ColorSampleBinding.Depth(colors.SceneDepth)
                })
                : new(input);
        var finalProgram = BuildShader();
        return new(input, final.InitialValues(finalProgram), Samples(final, finalProgram));

        Dictionary<string, ColorSampleBinding> Samples(THREE.ShaderMaterial material, ShaderProgram program)
        {
            var samples = new Dictionary<string, ColorSampleBinding>(StringComparer.Ordinal);
            foreach (var resource in program.Resources)
            {
                var texture = material.Samplers[resource.Name];
                var source = renderer.TextureSource(texture);
                samples.Add(resource.Name, source.Kind switch
                {
                    THREE.SourceKind.Data => ColorSampleBinding.DataTexture(buffers[source.Id]),
                    THREE.SourceKind.NumericTarget => ColorSampleBinding.Buffer(buffers[source.Id], texture.SamplingFilter, texture.SamplingAddress),
                    THREE.SourceKind.ColorPass when buffers.TryGetValue(source.Id, out var buffer) =>
                        ColorSampleBinding.Buffer(buffer, texture.SamplingFilter, texture.SamplingAddress),
                    THREE.SourceKind.View => ColorSampleBinding.RenderViewInput(source.Plane, texture.SamplingFilter),
                    THREE.SourceKind.Main when source.Plane == RenderViewPlane.Depth => program.IsGlslPass
                        ? ColorSampleBinding.Depth() : ColorSampleBinding.Depth(colors.SceneDepth),
                    _ => ColorSampleBinding.Color(images[source.Id], texture.SamplingFilter, texture.SamplingAddress)
                });
            }
            return samples;
        }
    }

    private static RenderStorageBuffer PostTarget(ColorPipelineBuilder colors, string id, THREE.PostTargetExtent extent, THREE.TextureType type)
        => colors.GlslPostTarget(id, new RenderBufferExtent(extent.Width, extent.Height) { RelativeLevel = extent.RenderLevel },
            type == THREE.HalfFloatType ? RenderBufferFormat.Rgba16Float : RenderBufferFormat.Rgba32Float);

    private ShaderProgram ColorProgram(THREE.ThreeDraw draw, ColorOutputEncoding encoding, THREE.TextureType? targetType = null)
    {
        var graph = ThreeGlslMath.Graph();
        var output = Compile(graph, GlslInputs.ThreeQuad(graph, numerical: false, draw.Material!.FullscreenDepth, draw.Material.uniforms), draw,
            encodeForDisplay: encoding == ColorOutputEncoding.DisplaySrgb, targetType);
        return graph.Build(draw.Id, GlslOutputs.Color(graph, output, encoding));
    }

    private ShaderExpr<ShaderFloat4> Compile(ShaderGraphBuilder graph, ShaderGlslCompiler glsl, THREE.ThreeDraw draw,
        bool encodeForDisplay = false, THREE.TextureType? targetType = null)
    {
        var material = draw.Material!;
        material.BindValues(graph, glsl);
        foreach (var (name, texture) in material.Samplers)
        {
            var source = renderer.TextureSource(texture);
            if (!graph.ThreeAuthoredGlsl && texture is THREE.DataTexture) texture.CheckSampler("Numerical DataTexture");
            var sampler = source.Kind switch
            {
                THREE.SourceKind.Data when graph.ThreeAuthoredGlsl => graph.ThreeUploadedImage(name, texture),
                THREE.SourceKind.Data => graph.StorageBuffer(name, texture.SamplingMip, texture is THREE.DataTexture { IsHalf: true }),
                THREE.SourceKind.NumericTarget => graph.StorageBuffer(name, texture.SamplingMip,
                    ((THREE.RenderTargetTexture)texture).Target.type == THREE.HalfFloatType),
                THREE.SourceKind.ColorPass when texture is THREE.RenderTargetTexture color && renderer.ColorTargetExtent(color.Target) is not null =>
                    graph.StorageBuffer(name, TextureMipFilter.None, color.Target.type == THREE.HalfFloatType),
                THREE.SourceKind.View => graph.PostTexture2D(name,
                    source.Plane == RenderViewPlane.Depth ? ShaderSemantic.None : ShaderSemantic.LinearColor),
                THREE.SourceKind.Main when source.Plane == RenderViewPlane.Depth => graph.Depth2D(name),
                _ => graph.ColorBuffer(name)
            };
            sampler.ThreeTarget = source.Kind != THREE.SourceKind.Data;
            sampler.CompareLessOrEqual = texture is THREE.DepthTexture { compareFunction: THREE.LessEqualCompare };
            if (texture is THREE.ImageTexture image) image.BindSampler(sampler);
            glsl.BindResource(name, sampler);
        }
        glsl.RedThreeColorTarget = draw.Target?.format == THREE.RedFormat;
        glsl.QuantizeThreeColorTarget = (targetType ?? draw.Target?.type) == THREE.UnsignedByteType;
        if (encodeForDisplay && renderer.Display == THREE.ThreeDisplay.Default)
            return material.CompileThreePass(glsl, material.FragmentSource(encodeForDisplay: true), draw.Id);
        if (encodeForDisplay)
            renderer.Display.BindChunks(graph, glsl, material.toneMapped);
        return material.CompileThreePass(glsl, material.ThreeFragmentSource(encodeForDisplay), draw.Id);
    }
}
