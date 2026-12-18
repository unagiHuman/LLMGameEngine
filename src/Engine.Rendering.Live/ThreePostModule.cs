using Engine.Rendering;
using Engine.Rendering.Vulkan;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

/// <summary>Compile recorded fullscreen draws and data sources through the skeleton color pipeline.</summary>
public abstract partial class ThreePostModule<TScene> : ISkeletonPostProcessing, ISkeletonRenderBudget, ISkeletonHdrColor, ISkeletonAntialiasing, ISkeletonMultisampling
#if SHADER_DEVELOPMENT_WORKER
    , IDevelopmentThreeModule
#endif
    where TScene : THREE.IScene
{
    private THREE.WebGLRenderer? capturedRenderer;
#if SHADER_DEVELOPMENT_WORKER
    THREE.WebGLRenderer IDevelopmentThreeModule.SharedRenderer { set => capturedRenderer = value; }
#endif
    private THREE.WebGLRenderer renderer => capturedRenderer ??= THREE.WebGLRenderer.CreateScene<TScene>();
    private IReadOnlyList<THREE.ThreeDraw> Draws => renderer.CaptureDraws();
    private THREE.ThreeDraw Final => Draws[^1];
    public RenderBudgetPolicy RenderBudget { get; } = THREE.CurrentDataBudget ??
        new(nativeBytes: 768L << 20, inputBytes: 16L << 20);
    public RenderMsaaSamples Msaa => (RenderMsaaSamples)renderer.MainSamples;
    public bool EnableFxaa => renderer.ImplicitFxaa;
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
        if (renderer.DirectScreen) return THREE.DirectPost();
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
        var attachments = new Dictionary<string, RenderImage>(StringComparer.Ordinal);
        foreach (var source in renderer.CaptureTextures())
            if (source.Texture is THREE.DataTexture data)
                buffers.Add(source.Id, colors.ThreeDataTexture(source.Id, data.width, data.height, data.UploadPixels(),
                    data.SamplingMip, data.SamplingFilter, data.SamplingAddress,
                    data.IsHalf ? RenderBufferFormat.Rgba16Float : RenderBufferFormat.Rgba32Float, data.mipmaps.Length != 0));
            else if (source.Texture is THREE.ImageTexture image)
            {
                var (width, height, pixels) = image.CookPixels();
                buffers.Add(source.Id, colors.DataTexture(source.Id, width, height, pixels,
                    image.SamplingMip, image.FieldFilter, image.FieldAddress));
            }

        // Numerical targets whose previous frame another draw reads (ping-pong) are declared first, with a NumericHistory
        // stored after the frame. A cold history (first frame, new dev session) reads 0, like a new WebGL texture.
        var previousWriters = renderer.PreviousFrameWriters;
        var histories = new Dictionary<string, RenderHistory>(StringComparer.Ordinal);
        if (previousWriters.Count != 0)
            foreach (var draw in Draws.Take(renderer.MainDrawIndex))
                if (draw.Material is not null && draw.Target is { } target)
                {
                    foreach (var plane in target.textures)
                    {
                        string id = THREE.WebGLRenderer.AttachmentId(draw.Id, plane.Location);
                        var dest = NumericTarget(id, target);
                        buffers.Add(id, dest);
                        if (!previousWriters.Contains(id)) continue;
                        var history = colors.NumericHistory(id + "-prev", dest.Extent);
                        history.Format = dest.Format;
                        colors.HistoryResetScope(history, RenderHistoryResetScope.PreserveAppearance);
                        histories.Add(id, history);
                    }
                }
        foreach (var draw in Draws.Take(renderer.MainDrawIndex))
        {
            if (draw.Scene is not null && !draw.LoadsTarget && draw.Target is { DepthOnly: false, texture.NeedsResolvedImage: true } view)
            {
                foreach (var plane in view.textures)
                {
                    if (!renderer.NeedsViewCopy(draw, plane)) continue;
                    string id = THREE.WebGLRenderer.AttachmentId(draw.Id, plane.Location);
                    var field = NumericTarget(id, view);
                    CopyResolved(id, field, ColorSampleBinding.RenderViewInput(RenderViewPlane.Color, TextureFilter.Nearest));
                    buffers.Add(id, field);
                }
            }
            if (draw.Material is not { } material || draw.Target is not { } target) continue;
            var dest = previousWriters.Count != 0 ? buffers[draw.Id] : NumericTarget(draw.Id, target);
            var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget,
                target.textures.Count > 1 ? ShaderNumericChecks.PerNode : ShaderNumericChecks.FinalOutput);
            var compiler = GlslInputs.ThreeQuad(graph, numerical: true, material.FullscreenDepth, material.uniforms, material.FullscreenVarying);
            ShaderProgram program;
            if (target.textures.Count > 1)
            {
                BindInputs(graph, compiler, draw);
                string source = material.ThreeFragmentSource(false);
                material.BindInactiveSamplers(compiler, source);
                compiler.ThreeControlFlow = true;
                string stage = draw.Id + ".frag";
                try { program = compiler.CompilePassOutputs(draw.Id, source, stage); }
                catch (ShaderBuildException error) { throw material.GlslDiagnostic(draw.Id, stage, error, material.DefineLines); }
                var outputs = new RenderComputeOutputBinding[target.textures.Count];
                // The simultaneous write has no per-output mip dispatch. Store level zero
                // independently for each attachment before building its chain.
                bool convert = target.type == THREE.HalfFloatType || target.texture.generateMipmaps;
                var destinations = new RenderStorageBuffer[outputs.Length];
                destinations[0] = dest;
                for (int i = 1; i < outputs.Length; i++)
                {
                    string id = THREE.WebGLRenderer.AttachmentId(draw.Id, i);
                    if (previousWriters.Count == 0) buffers.Add(id, NumericTarget(id, target));
                    destinations[i] = buffers[id];
                }
                for (int i = 0; i < outputs.Length; i++)
                    outputs[i] = new(material.OutputNames[i], convert
                        ? colors.GlslTarget(draw.Id + "Full" + i, target.width, target.height)
                        : destinations[i]);
                colors.ComputeOutputs(draw.Id, cooker.Cook(program, RenderShaderKind.Compute).Package, outputs,
                    uniforms: material.InitialValues(program), samples: Samples(draw, program));
                if (convert)
                {
                    for (int i = 0; i < outputs.Length; i++)
                    {
                        var conversion = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
                        var pass = GlslInputs.Pass(conversion);
                        pass.BindResource("src", outputs[i].Buffer.Sampler(conversion, "src"));
                        var pixel = pass.CompilePass("uniform sampler2D src; void main(){gl_FragColor=texelFetch(src,ivec2(gl_FragCoord.xy),0);}");
                        string id = draw.Id + "Half" + i;
                        var store = destinations[i].BuildGlslPass(conversion, id, pixel);
                        colors.Compute(id, cooker.Cook(store, RenderShaderKind.Compute).Package, destinations[i],
                            samples: new Dictionary<string, ColorSampleBinding> { ["src"] = ColorSampleBinding.Buffer(outputs[i].Buffer) });
                    }
                }
            }
            else
            {
                var rgba = Compile(graph, compiler, draw);
                program = dest.BuildGlslPass(graph, draw.Id, rgba);
                var values = draw.QuadValues is { } snapshot
                    ? snapshot.Where(input => program.Parameters.Any(p => p.Kind == "uniform" && p.Name == input.Name))
                        .ToDictionary(input => input.Name, input => input.Value.Components(), StringComparer.Ordinal)
                    : material.InitialValues(program);
                colors.Compute(draw.Id, cooker.Cook(program, RenderShaderKind.Compute).Package, dest, values, Samples(draw, program));
            }
            if (previousWriters.Count == 0) buffers.Add(draw.Id, dest);
        }
        foreach (var (id, history) in histories) colors.StoreHistory(history, buffers[id]);

        foreach (var recipe in renderer.CapturePrograms())
            foreach (var (name, texture) in recipe.Material.Samplers)
            {
                var source = renderer.TextureSource(renderer.VersionedInput(recipe.Material, name, texture));
                // sampler3D / sampler2DArray read raw texels of their backing DataTexture (filtered in the shader).
                var sampled = texture is THREE.Data3DTexture or THREE.DataArrayTexture ? source.Texture : texture;
                // A resolved mip view and its retained depth share an id, but only the
                // color becomes a numerical field. Depth still uses the view descriptor.
                if (source.Plane == RenderViewPlane.Color && buffers.TryGetValue(source.Id, out var field))
                    colors.ThreeMaterialField(recipe.Id, name, field,
                        texture is THREE.ImageTexture image ? image.FieldFilter : sampled.SamplingFilter,
                        texture is THREE.ImageTexture wrapped ? wrapped.FieldAddress : sampled.SamplingAddress);
            }

        if (renderer.CookedComposer is { } composer) return ConfigureComposer(composer, colors, cooker, buffers);

        var main = Draws[renderer.MainDrawIndex];
        var input = colors.SceneColor;
        images.Add(main.Id, input);
        // Main color is the resolved attachment. Vulkan builds its sampled mip
        // chain directly, including after MSAA, without a full-size float pass.
        for (int i = 1; i < renderer.RasterNames.Length; i++)
        {
            var format = main.Target!.type switch
            {
                THREE.HalfFloatType => RenderImageFormat.Rgba16Float,
                THREE.UnsignedByteType => RenderImageFormat.Rgba8Unorm,
                _ => RenderImageFormat.Rgba32Float
            };
            string id = THREE.WebGLRenderer.AttachmentId(main.Id, i);
            var attachment = colors.RasterOutput(renderer.RasterNames[i], format, main.ClearColor ?? default);
            attachments.Add(id, attachment);
            if (main.Target.textures[i].NeedsResolvedImage)
            {
                var dest = PostTarget(colors, id, default, main.Target);
                CopyResolved(id, dest, ColorSampleBinding.Image(attachment, TextureFilter.Nearest), raster: true);
                buffers.Add(id, dest);
            }
        }
        foreach (var draw in Draws.Skip(renderer.MainDrawIndex + 1).SkipLast(1))
        {
            if (draw.Material is not { } material) continue;
            if (renderer.ColorTargetExtent(draw.Target) is { } extent)
            {
                var dest = PostTarget(colors, draw.Id, extent, draw.Target!);
                var graph = ThreeGlslMath.Graph();
                var output = Compile(graph, GlslInputs.ThreeQuad(graph, numerical: true, draw.Material!.FullscreenDepth, draw.Material.uniforms, draw.Material.FullscreenVarying), draw);
                var compute = dest.BuildGlslPass(graph, draw.Id, output);
                colors.Compute(draw.Id, cooker.Cook(compute, RenderShaderKind.Compute).Package, dest,
                    CallValues(draw, material, compute), Samples(draw, compute));
                buffers.Add(draw.Id, dest);
                continue;
            }
            var program = ColorProgram(draw, ColorOutputEncoding.SceneLinear);
            input = colors.Shader(draw.Id, input, cooker.Cook(program, RenderShaderKind.Color).Package,
                CallValues(draw, material, program), samples: Samples(draw, program));
            images.Add(draw.Id, input);
        }

        foreach (var pass in renderer.CaptureOptionalColors())
        {
            var draw = new THREE.ThreeDraw(pass.Id, null, null, null, pass.Material, null);
            var program = ColorProgram(draw, ColorOutputEncoding.SceneLinear, pass.Type);
            colors.Shader(pass.Id, colors.SceneColor, cooker.Cook(program, RenderShaderKind.Color).Package,
                pass.Material.InitialValues(program), samples: Samples(draw, program));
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
        return new(input, final.InitialValues(finalProgram), Samples(Final, finalProgram));

        void CopyResolved(string id, RenderStorageBuffer dest, ColorSampleBinding source, bool raster = false)
        {
            var graph = new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput);
            var pass = GlslInputs.Pass(graph);
            pass.BindResource("resolvedColor", raster ? graph.Texture2D("resolvedColor", ShaderSemantic.None) : source.Kind == "colorBuffer"
                ? graph.ColorBuffer("resolvedColor") : graph.PostTexture2D("resolvedColor"));
            var pixel = pass.CompilePass("uniform sampler2D resolvedColor; void main(){ gl_FragColor=texture(resolvedColor,vUv); }");
            var copy = dest.BuildGlslPass(graph, id, pixel);
            colors.Compute(id, cooker.Cook(copy, RenderShaderKind.Compute).Package, dest,
                samples: new Dictionary<string, ColorSampleBinding> { ["resolvedColor"] = source });
        }

        RenderStorageBuffer NumericTarget(string id, THREE.WebGLRenderTarget target)
        {
            var texture = target.texture;
            return colors.GlslTarget(id, target.width, target.height, texture.SamplingFilter, texture.SamplingAddress,
                texture.SamplingMip, target.type == THREE.HalfFloatType ? RenderBufferFormat.Rgba16Float : RenderBufferFormat.Rgba32Float);
        }

        // A material drawn more than once per frame starts each call with the values that call read in the Cook frame.
        IReadOnlyDictionary<string, float[]> CallValues(THREE.ThreeDraw draw, THREE.ShaderMaterial material, ShaderProgram program)
            => renderer.DrawsPerCall(material) && draw.QuadValues is { } snapshot
                ? snapshot.Where(input => program.Parameters.Any(p => p.Kind == "uniform" && p.Name == input.Name))
                    .ToDictionary(input => input.Name, input => input.Value.Components(), StringComparer.Ordinal)
                : material.InitialValues(program);

        Dictionary<string, ColorSampleBinding> Samples(THREE.ThreeDraw draw, ShaderProgram program)
        {
            var samples = new Dictionary<string, ColorSampleBinding>(StringComparer.Ordinal);
            foreach (var resource in program.Resources)
            {
                var texture = renderer.PassTexture(draw, resource.Name);
                if (renderer.PreviousFrameWriter(draw, resource.Name) is { } writer)
                {
                    samples.Add(resource.Name, ColorSampleBinding.NumericHistory(histories[writer], texture.SamplingFilter, texture.SamplingAddress));
                    continue;
                }
                var source = renderer.TextureSource(texture, draw);
                samples.Add(resource.Name, source.Kind switch
                {
                    THREE.SourceKind.Data => ColorSampleBinding.DataTexture(buffers[source.Id]),
                    THREE.SourceKind.RasterAttachment when texture is THREE.RenderTargetTexture { NeedsResolvedImage: true } =>
                        ColorSampleBinding.Buffer(buffers[source.Id], texture.SamplingFilter, texture.SamplingAddress),
                    THREE.SourceKind.RasterAttachment => ColorSampleBinding.Image(attachments[source.Id], texture.SamplingFilter, texture.SamplingAddress),
                    THREE.SourceKind.NumericTarget => ColorSampleBinding.Buffer(buffers[source.Id], texture.SamplingFilter, texture.SamplingAddress),
                    THREE.SourceKind.ColorPass or THREE.SourceKind.Main when source.Plane == RenderViewPlane.Color &&
                        buffers.TryGetValue(source.Id, out var buffer) =>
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

    private static RenderStorageBuffer PostTarget(ColorPipelineBuilder colors, string id, THREE.PostTargetExtent extent, THREE.WebGLRenderTarget target)
        => colors.GlslPostTarget(id, new RenderBufferExtent(extent.Width, extent.Height) { RelativeLevel = extent.RenderLevel },
            target.type == THREE.HalfFloatType ? RenderBufferFormat.Rgba16Float : RenderBufferFormat.Rgba32Float, target.texture.SamplingMip);

    private ShaderProgram ColorProgram(THREE.ThreeDraw draw, ColorOutputEncoding encoding, THREE.TextureType? targetType = null)
    {
        var graph = ThreeGlslMath.Graph();
        var output = Compile(graph, GlslInputs.ThreeQuad(graph, numerical: false, draw.Material!.FullscreenDepth, draw.Material.uniforms, draw.Material.FullscreenVarying), draw,
            encodeForDisplay: encoding == ColorOutputEncoding.DisplaySrgb, targetType);
        // Keep the target sampler even for ordinary single-level texture()
        // calls so the next quad can read the previous attachment directly.
        return graph.Build(draw.Id, GlslOutputs.Color(graph, output, encoding));
    }

    private void BindInputs(ShaderGraphBuilder graph, ShaderGlslCompiler glsl, THREE.ThreeDraw draw, THREE.TextureType? targetType = null)
    {
        var material = draw.Material!;
        material.BindPassValues(graph, glsl);
        foreach (var name in material.SamplerNames)
        {
            var texture = renderer.PassTexture(draw, name);
            var source = renderer.TextureSource(texture, draw);
            var sampler = source.Kind switch
            {
                THREE.SourceKind.RasterAttachment when texture is THREE.RenderTargetTexture { NeedsResolvedImage: true } =>
                    graph.ThreeTargetImage(name, (THREE.RenderTargetTexture)texture),
                THREE.SourceKind.RasterAttachment => graph.Texture2D(name, ShaderSemantic.None),
                THREE.SourceKind.Data => graph.ThreeUploadedImage(name, texture),
                THREE.SourceKind.NumericTarget => graph.ThreeTargetImage(name, (THREE.RenderTargetTexture)texture,
                    history: renderer.PreviousFrameWriter(draw, name) is not null),
                THREE.SourceKind.ColorPass when texture is THREE.RenderTargetTexture color &&
                    (color.generateMipmaps || renderer.ColorTargetExtent(color.Target) is not null) =>
                    graph.ThreeTargetImage(name, color),
                THREE.SourceKind.Main or THREE.SourceKind.ColorPass when texture is THREE.RenderTargetTexture target =>
                    graph.ThreeTargetImage(name, target, color: true),
                THREE.SourceKind.View => graph.PostTexture2D(name,
                    source.Plane == RenderViewPlane.Depth ? ShaderSemantic.None : ShaderSemantic.LinearColor),
                THREE.SourceKind.Main when source.Plane == RenderViewPlane.Depth => graph.Depth2D(name),
                _ => graph.ColorBuffer(name)
            };
            sampler.ThreeTarget = source.Kind != THREE.SourceKind.Data;
            if (source.Kind == THREE.SourceKind.View && !graph.ThreeAuthoredGlsl && texture.SamplingFilter == TextureFilter.Nearest)
                (graph.ThreeNearestViews ??= []).Add(name);
            sampler.CompareLessOrEqual = texture is THREE.DepthTexture { compareFunction: THREE.LessEqualCompare };
            sampler.ThreeLinearDepthCompare = texture is THREE.DepthTexture { UsesLinearComparison: true };
            if (texture is THREE.ImageTexture image) image.BindSampler(sampler);
            glsl.BindResource(name, sampler);
        }
        glsl.RedThreeColorTarget = draw.Target?.format == THREE.RedFormat;
        glsl.QuantizeThreeColorTarget = (targetType ?? draw.Target?.type) == THREE.UnsignedByteType;
    }

    private ShaderExpr<ShaderFloat4> Compile(ShaderGraphBuilder graph, ShaderGlslCompiler glsl, THREE.ThreeDraw draw,
        bool encodeForDisplay = false, THREE.TextureType? targetType = null)
    {
        var material = draw.Material!;
        BindInputs(graph, glsl, draw, targetType);
        if (encodeForDisplay && renderer.Display == THREE.ThreeDisplay.Default)
            return material.CompileThreePass(glsl, material.FragmentSource(encodeForDisplay: true), draw.Id);
        if (encodeForDisplay)
            renderer.Display.BindChunks(graph, glsl, material.toneMapped);
        return material.CompileThreePass(glsl, material.ThreeFragmentSource(encodeForDisplay), draw.Id);
    }
}
