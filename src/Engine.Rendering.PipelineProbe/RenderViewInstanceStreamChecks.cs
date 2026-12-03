using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int RenderViewInstanceStreamsRun(string shaders, string output, string cookDirectory)
    {
        if (Directory.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        string S(string name) => Path.Combine(shaders, name);
        using var cooker = new ShaderDevelopmentCooker(Directory.GetCurrentDirectory(), cookDirectory);
        var vertexGraph = new ShaderGraphBuilder();
        var vertexGlsl = GlslInputs.Vertex(vertexGraph, vertexGraph.Constant(0f));
        vertexGlsl.BindInstanceAttribute<ShaderFloat>("lift");
        var vertex = vertexGraph.BuildVertex(vertexGlsl.CompileVertex("""
            attribute float lift;
            void main() { transformed = position + vec3(0.0, lift, 0.0); }
            """, displacementBound: .5f));
        var graph = new ShaderGraphBuilder();
        var fragment = GlslInputs.Material(graph, graph.Constant(0f));
        var rgba = fragment.CompileMaterial("""
            void main() { gl_FragColor = vec4(0.9, 0.3, 0.08, 1.0); }
            """);
        var program = cooker.CookMaterial(graph.BuildSurface("lifted", GlslOutputs.Material(graph, rgba)), vertex).Package;
        var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"),
            S("ui.vert.spv"), S("ui.frag.spv"), S("forward.frag.spv.reflection.json"))
        {
            MaterialPackage = MaterialShaderPackage.Load(S("material-default/package.json")),
            MaterialPrograms = new(new Dictionary<string, MaterialShaderPackage> { ["lifted"] = program })
        };
        const int size = 128;
        var camera = ForwardCamera.Patch with { Ambient = .85f, LightIntensity = 0 };
        var offscreen = new RenderView2D("stream-feed", camera, RenderViewExtent.Fixed(size, size),
            RenderViewColorFormat.Rgba32Float, Layers: 2);
        var outputView = new RenderOutputView("stream-output", camera, new(0, 0, size, size), Layers: 2);
        var offscreenLayers = new RenderViewInstanceLayers[] { new(1, 2), new(2, 2), new(3, 2), new(4, 4) };
        var selected = new ForwardInstance[]
        {
            new(1, 0, 0, Matrix4x4.CreateScale(.27f) * Matrix4x4.CreateTranslation(-.52f, 0, 0), false, "tint-left")
                { InstanceColor = new(.08f, .75f, .2f) },
            new(2, 0, 1, Matrix4x4.CreateScale(.27f) * Matrix4x4.CreateTranslation(0, 0, 0), false, "lifted-middle")
                { InstanceAttributes = [new("lift", ShaderValueType.Float, new(.5f, 0, 0, 0))] },
            new(3, 0, 0, Matrix4x4.CreateScale(.27f) * Matrix4x4.CreateTranslation(.52f, 0, 0), false, "tint-right")
                { InstanceColor = new(.12f, .16f, .85f) }
        };
        var excluded = selected[0] with { ObjectId = 4, SourceEntityId = "layer-excluded",
            World = Matrix4x4.CreateScale(.7f) * Matrix4x4.CreateTranslation(0, 0, -.1f) };
        ForwardMaterial[] materials = [Material("tints", Vector4.One),
            Material("lift-paint", Vector4.One) with { ProgramBinding = new("lifted") }];
        var scene = new ForwardScene([ForwardGeometry.Cube()], materials, selected, camera);
        var binding = new ForwardBinding("view-instance-streams", new string('0', 64), "{}", Hash("{}"u8), new string('0', 64), 0, 1, 1);
        var input = new ForwardFrameInput(binding, scene, "Desktop", false, true, []);
        var settings = new RenderPipelineSettings(size, size, size, size);
        var effects = new RenderPipelineShaderPaths(S("effects.comp.spv"));
        var renderer = ForwardRenderer.CreatePipeline(paths, settings, effects);
        byte[] expected;
        using (renderer)
        {
            byte[] Capture(ForwardScene viewScene) => renderer.CapturePipeline(input with { Scene = viewScene }).ColorRgba;
            expected = Capture(scene);
            var edited = selected[1] with { InstanceAttributes = [new("lift", ShaderValueType.Float, Vector4.Zero)] };
            var tintDifference = Capture(scene with { Instances = [selected[0] with { InstanceColor = null }, selected[1], selected[2]] });
            var heightDifference = Capture(scene with { Instances = [selected[0], edited, selected[2]] });
            Check("view-stream-reference-uses-values", !expected.AsSpan().SequenceEqual(tintDifference) &&
                !expected.AsSpan().SequenceEqual(heightDifference), Hash(expected));
            var outputScene = scene with { Instances = [.. selected, excluded],
                Views = RenderViews.ForOutput([outputView], offscreenLayers).WithMainLayers(4) };
            var outputPixels = Capture(outputScene);
            Check("view-stream-output-pixel-equivalence", expected.AsSpan().SequenceEqual(outputPixels), Hash(outputPixels));
            var editedOutput = outputScene with { Instances = [selected[0], edited, selected[2], excluded] };
            Check("view-stream-output-updates-named-value", heightDifference.AsSpan().SequenceEqual(Capture(editedOutput)), Hash(heightDifference));
            var bad = outputScene with { Instances = [selected[0], selected[1] with { InstanceAttributes = null }, selected[2], excluded] };
            try
            {
                Capture(bad);
                throw new RenderContractException("VERIFY_VIEW_STREAM_REJECTION_MISSING");
            }
            catch (RenderContractException error) when (error.Code == "MATERIAL_INSTANCE_ATTRIBUTE_BINDING")
            {
                Check("view-stream-rejection-names", new[] { "stream-output", "lifted-middle", "lift-paint", "lift", "layer mask" }
                    .All(part => error.Message.Contains(part, StringComparison.Ordinal)), error.Message);
            }
            Check("view-stream-rejection-keeps-image", heightDifference.AsSpan().SequenceEqual(Capture(editedOutput)), Hash(heightDifference));
            var cube = new RenderCubeCapture("stream-cube", new(0, 0, 2), 64, Layers: 2);
            var cubeScene = outputScene with { Views = RenderViews.ForCube(cube, instanceLayers: offscreenLayers).WithMainLayers(4) };
            Capture(cubeScene);
            var cubePixels = renderer.ReadRenderCube();
            Capture(cubeScene with { Instances = editedOutput.Instances });
            var updatedCube = renderer.ReadRenderCube();
            Check("view-stream-cube-uses-named-value", cubePixels.Zip(updatedCube).Any(face => !face.First.AsSpan().SequenceEqual(face.Second)),
                renderer.InspectRenderCube()!.ToString());
            Capture(cubeScene with { Instances = [selected[0] with { InstanceColor = null }, edited, selected[2], excluded] });
            Check("view-stream-cube-uses-tint", updatedCube.Zip(renderer.ReadRenderCube())
                .Any(face => !face.First.AsSpan().SequenceEqual(face.Second)), renderer.InspectRenderCube()!.ToString());
            PngCapture.Write(Path.Combine(output, "output.png"), outputPixels, size, size);
        }

        var postGraph = new ShaderGraphBuilder();
        var postGlsl = GlslInputs.Post(postGraph);
        postGlsl.BindResource("feed", postGraph.Texture2D("feed", ShaderSemantic.LinearColor));
        var postColor = postGlsl.CompilePost("""
            uniform sampler2D feed;
            void mainImage(out vec4 color, in vec2 point) { color = texture(feed, vUv); }
            """);
        var post = cooker.Cook(postGraph.Build("streamFeed", GlslOutputs.Color(postGraph, postColor)), RenderShaderKind.Color).Package;
        var referenceBuilder = new ColorPipelineBuilder();
        using var referenceRenderer = ForwardRenderer.CreatePipeline(paths, settings,
            effects with { ColorPipeline = referenceBuilder.Build(referenceBuilder.ToneMap("tone", referenceBuilder.SceneColor)) });
        var offscreenReference = referenceRenderer.CapturePipeline(input).ColorRgba;
        var builder = new ColorPipelineBuilder();
        var sampled = builder.Shader("stream-post", builder.SceneColor, post, samples: new Dictionary<string, ColorSampleBinding>
            { ["feed"] = ColorSampleBinding.RenderViewInput() });
        using var offscreenRenderer = ForwardRenderer.CreatePipeline(paths, settings,
            effects with { ColorPipeline = builder.Build(builder.ToneMap("tone", sampled)) });
        var viewScene = scene with { Instances = [.. selected, excluded], Views = new([offscreen], [], offscreenLayers,
            postInputs: [new("stream-post", "feed", offscreen.Id)]) };
        var offscreenImage = offscreenRenderer.CapturePipeline(input with { Scene = viewScene });
        Check("view-stream-offscreen-selection", offscreenRenderer.InspectRenderViews() is [{ VisibleInstances: 3 }],
            offscreenRenderer.InspectRenderViews()[0].ToString());
        PngCapture.Write(Path.Combine(output, "offscreen.png"), offscreenImage.ColorRgba, size, size);
        PngCapture.Write(Path.Combine(output, "offscreen-reference.png"), offscreenReference, size, size);
        Check("view-stream-offscreen-pixel-equivalence", offscreenImage.ColorRgba.AsSpan().SequenceEqual(offscreenReference),
            Hash(offscreenImage.ColorRgba));
        CheckSamplerFieldBudget(offscreen);
        offscreenRenderer.Dispose();
        referenceRenderer.Dispose();
        Check("view-stream-teardown", renderer.Resources().Live == 0 && offscreenRenderer.Resources().Live == 0 &&
            referenceRenderer.Resources().Live == 0, "All three owners released.");
        Console.WriteLine(string.Join(Environment.NewLine, Checks));
        return 0;
    }

    private static void CheckSamplerFieldBudget(RenderView2D offscreen)
    {
        var graph = new ShaderGraphBuilder();
        var glsl = GlslInputs.Material(graph, graph.Constant(0f));
        glsl.BindResource("feed", graph.Texture2D("feed", ShaderSemantic.LinearColor));
        var rgba = glsl.CompileMaterial("""
            uniform sampler2D feed;
            void main() { gl_FragColor = texture(feed, vUv); }
            """);
        var program = graph.BuildSurface("monitor", GlslOutputs.Material(graph, rgba));
        var views = new RenderViews([offscreen], [new("monitor", "feed", offscreen.Id)]);
        var fieldBudget = new RenderBudgetPolicy();
        var declared = new MaterialProgramBinding("monitor", null, null, null, null, null,
            new Dictionary<string, RenderMaterialFieldBinding> { ["flow"] = new("user-buffer-flow", 64, 896) },
            deviceBudget: null, fieldExtentBudget: fieldBudget);
        var prepared = views.MaterialSamplerLayout("monitor", program, declared);
        Check("view-sampler-preserves-field-extent-budget", prepared.DeviceBudget is null &&
            ReferenceEquals(prepared.FieldExtentBudget, fieldBudget) && prepared.Fields["flow"].Height == 896 &&
            prepared.Textures.ContainsKey("feed"), "The named view sampler preserves the existing field budget and material ABI.");
    }
}
