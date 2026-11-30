using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int SkeletonPostImageProbe(string engineRoot, string shaders, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var graph = new ShaderGraphBuilder();
        var glsl = GlslInputs.Post(graph);
        glsl.BindResource("image", graph.PostTexture2D("image", ShaderSemantic.None));
        var rgba = glsl.CompilePost("""
            uniform sampler2D image;
            void mainImage(out vec4 color, in vec2 pixel) {
                float repeated = textureLod(image, vec2(1.25, -0.25), 0.0).r;
                float mip = textureLod(image, vec2(0.25), 1.0).r;
                color = vec4(repeated, mip, 0.0, 1.0);
            }
            """, "post-image.glsl");
        var program = graph.Build("postImage", GlslOutputs.Color(graph, rgba, ColorOutputEncoding.DisplaySrgb));
        using var cooker = new ShaderDevelopmentCooker(engineRoot, Path.Combine(output, "cook"));
        var post = cooker.Cook(program, RenderShaderKind.Color).Package;
        var sampler = new TextureSampler(TextureFilter.Linear, TextureFilter.Nearest, TextureMipFilter.Nearest,
            TextureWrap.Repeat, TextureWrap.Clamp);
        var asset = new Texture2DAsset(2, 2, [255, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255],
            TextureColorSpace.Data, sampler);
        var plan = AuthorShaderComposition.BuildPostPlan(post, cooker, new(ToneMap: null),
            targets => new(targets.SceneColor, Samples: new Dictionary<string, ColorSampleBinding>
            { ["image"] = ColorSampleBinding.Texture(asset) }), enableFxaa: false);
        string planDirectory = Path.Combine(output, "author");
        string planHash = AuthorShaderTargetProduct.Save(planDirectory, plan, post);
        var restored = AuthorShaderTargetProduct.Load(planDirectory, planHash, post);
        Check("post-image-plan", plan.Composition!.Identity == restored.Composition!.Identity, "target plan and texture hash survive restore");
        Check("post-image-webgpu", restored.CheckTarget("webgpu").Diagnostics.Any(d => d.Code == "TARGET_POST_TEXTURE2D_VULKAN_REQUIRED"),
            "native post sampler has an explicit target diagnostic");

        string S(string name) => Path.Combine(shaders, name);
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        { MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")) };
        const int size = 64;
        var settings = new RenderPipelineSettings(size, size, size, size);
        var frame = AtmosphereScene(new string('0', 64)).ToForwardFrameInput();
        byte[] Capture(ColorPipelinePlan candidate)
        {
            using var renderer = ForwardRenderer.CreatePipeline(paths, settings,
                new(S("effects.comp.spv")) { ColorPipeline = candidate });
            byte[] pixels = renderer.CapturePipeline(frame).ColorRgba;
            renderer.Dispose();
            var resources = renderer.Resources();
            Check("post-image-teardown", resources.Live == 0 && resources.AllocationBytes == 0, "texture and sampler reclaimed");
            return pixels;
        }
        byte[] first = Capture(plan);
        byte[] second = Capture(restored);
        Check("post-image-pixels", first.AsSpan().SequenceEqual(second) && first.AsSpan(0, 4).SequenceEqual(new byte[] { 255, 64, 0, 255 }),
            "repeat/clamp and mip sampling produce the expected RGBA, before and after restore");
        PngCapture.Write(Path.Combine(output, "post-image.png"), second, size, size);
        Console.WriteLine("SKELETON_POST_IMAGE_OK");
        return 0;
    }
}
