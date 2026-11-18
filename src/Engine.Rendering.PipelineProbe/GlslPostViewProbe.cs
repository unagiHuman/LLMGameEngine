using System.Numerics;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const string PostViewDepthDeclaration = "uniform sampler2D opaqueViewDepth;";
    private const string PostViewDepthBody = """
        void mainImage(out vec4 c,in vec2 p) {
            c=vec4(texture(opaqueViewDepth,vUv).r, vViewDepth,
                textureLod(opaqueViewDepth,vec2(1.0-vUv.x,vUv.y),0.0).r, vSurfaceValid ? 1.0 : 0.0);
        }
        """;
    private static readonly Vector3 PostViewEye = new(1, 2, 4);

    private static ShaderProgram BuildPostView(string source, bool explicitClock = false)
    {
        var graph = new ShaderGraphBuilder();
        var glsl = explicitClock
            ? GlslInputs.Post(graph, graph.Constant(0f), graph.Constant(new Vector2(TranslucentExtent)))
            : GlslInputs.Post(graph);
        var rgba = glsl.CompilePost(source, "post-view.glsl");
        return graph.Build("postView", GlslOutputs.Color(graph, rgba));
    }

    private static int GlslPostViewProbe(string root, string shaders, string output)
    {
        Directory.CreateDirectory(output);
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var paths = TranslucentPaths(shaders) with
        {
            MaterialPackage = MaterialShaderPackage.Load(Path.Combine(shaders, "material-default", "package.json"))
        };
        var rejections = new JsonArray();
        var measurements = new JsonArray();
        var teardowns = new JsonArray();
        var summary = new JsonObject { ["rejections"] = rejections, ["measurements"] = measurements, ["teardowns"] = teardowns };
        try
        {
            var depthProgram = BuildPostView(PostViewDepthDeclaration + "\n" + PostViewDepthBody);
            var depth = cooker.Cook(depthProgram, RenderShaderKind.Color).Package;
            var world = CookView("vec4(vWorldPosition, vSurfaceValid ? 1.0 : 0.0)");
            var eye = CookView("vec4(cameraPosition, 1.0)", explicitClock: true);
            var unused = BuildPostView("""
                uniform sampler2D opaqueViewDepth;
                uniform vec3 cameraPosition;
                void mainImage(out vec4 c,in vec2 p) { c=vec4(1.0); }
                """);
            var baseline = BuildPostView("void mainImage(out vec4 c,in vec2 p) { c=vec4(1.0); }");
            RequireTranslucent(unused.CanonicalJson == baseline.CanonicalJson && unused.IrSchemaVersion != 48,
                "Unused declarations changed IR");
            RequireTranslucent(ShaderProgram.ParseJson(depthProgram.CanonicalJson).CanonicalJson == depthProgram.CanonicalJson &&
                depthProgram.IrSchemaVersion == 48 && world.Program.IrSchemaVersion == 48 && eye.Program.IrSchemaVersion == 48 &&
                !RenderViewInputs.RequiresImplicitDepth(eye.Program) && eye.Program.Resources.Length == 0,
                "Post view schema round trip or eye demand");
            File.WriteAllText(Path.Combine(output, "new.ir.json"), depthProgram.CanonicalJson);
            File.WriteAllText(Path.Combine(output, "unused.ir.json"), unused.CanonicalJson);
            foreach (var (name, type) in new[]
            {
                ("opaqueViewDepth", "sampler2D"), ("vViewDepth", "float"), ("vWorldPosition", "vec3"),
                ("vSurfaceValid", "bool"), ("cameraPosition", "vec3")
            })
            {
                Reject("SHADER_GLSL_PASS_SCENE_INPUT", () => GlslInputs.Pass(new()).CompilePass(
                    $"uniform {type} {name};\nvoid main() {{ gl_FragColor=vec4(1.0); }}", "pass-view.glsl"));
                string use = type == "sampler2D" ? $"texture({name},vUv).r" : type == "vec3" ? $"{name}.x" :
                    type == "bool" ? $"({name} ? 1.0 : 0.0)" : name;
                Reject("SHADER_GLSL_PASS_SCENE_INPUT", () => GlslInputs.Pass(new()).CompilePass(
                    $"void main() {{ gl_FragColor=vec4({use}); }}", "pass-view.glsl"));
            }
            foreach (var (read, code) in new[]
            {
                ("textureLod(opaqueViewDepth,vUv,1.0).r", "MATERIAL_SCENE_READ_LOD"),
                ("textureLod(opaqueViewDepth,vUv,vViewDepth).r", "MATERIAL_SCENE_READ_LOD"),
                ("texelFetch(opaqueViewDepth,ivec2(0),0).r", "SHADER_GLSL_TEXEL_SAMPLER"),
                ("float(textureSize(opaqueViewDepth,0).x)", "SHADER_GLSL_TEXEL_SAMPLER")
            })
                Reject(code, () => BuildPostView(PostViewDepthDeclaration + "\nvoid mainImage(out vec4 c,in vec2 p) { c=vec4(" + read + "); }"));

            var glass = TranslucentPlate("vec4(1.25, 0.125, 0.75, 0.5)");
            var package = cooker.CookMaterial(glass.Program).Package;
            var composed = AuthorShaderComposition.Create(shaders, paths, null, depth, null, null,
                [new AuthorMaterialProgram(PlateProgram, package)]);
            var builder = new ColorPipelineBuilder();
            var outputDepth = builder.Shader("depth-proof", builder.SceneColor, depth);
            var outputWorld = builder.Shader("world-proof", outputDepth, world);
            var outputEye = builder.Shader("eye-proof", outputWorld, eye);
            var plan = builder.Build(builder.ToneMap("proof-tone", outputEye));
            var eyeBuilder = new ColorPipelineBuilder();
            var eyePlan = eyeBuilder.Build(eyeBuilder.ToneMap("eye-tone", eyeBuilder.Shader("eye", eyeBuilder.SceneColor, eye)));
            RequireTranslucent(!eyePlan.Inspect().First().Samples.Any() &&
                plan.Inspect().First().Samples.Single().Resource == "depth", "Unexpected depth binding");
            var pipeline = composed.Pipeline with { ColorPipeline = plan };
            foreach (bool perspective in new[] { false, true })
            {
                using var renderer = ForwardRenderer.CreatePipeline(composed.Forward, TranslucentSettings, pipeline);
                summary["device"] = renderer.DeviceInfo.ToString();
                var input = composed.ApplyFrameValues(renderer, 0, PostViewScene(perspective, false));
                var frame = renderer.CapturePipelineDevelopment(input);
                var plainDepth = renderer.ReadPipelineTensor("user-color-depth-proof");
                var plainWorld = renderer.ReadPipelineTensor("user-color-world-proof");
                var plainEye = renderer.ReadPipelineTensor("user-color-eye-proof");
                var plainColor = renderer.ReadPipelineTensor("extracted");
                var withGlass = composed.ApplyFrameValues(renderer, 0, PostViewScene(perspective, true));
                var capture = renderer.CapturePipeline(withGlass);
                var withGlassColor = renderer.ReadPipelineTensor("extracted");
                RequireTranslucent(plainDepth.SequenceEqual(renderer.ReadPipelineTensor("user-color-depth-proof")) &&
                    plainWorld.SequenceEqual(renderer.ReadPipelineTensor("user-color-world-proof")) &&
                    plainEye.SequenceEqual(renderer.ReadPipelineTensor("user-color-eye-proof")), "Translucent plate changed depth or reconstructed position");
                int changed = Enumerable.Range(0, frame.ObjectIds.Length).Count(i => frame.ObjectIds[i] == 1 &&
                    !plainColor.AsSpan(i*4,4).SequenceEqual(withGlassColor.AsSpan(i*4,4)));
                RequireTranslucent(changed > 0, "Translucent plate did not draw in front of the opaque plane");
                RequireTranslucent(!capture.Graph.Passes.Any(pass => pass.Id is "opaque-depth-snapshot" or "opaque-color-snapshot") &&
                    !capture.Graph.Resources.Any(resource => resource.Id is "opaque-depth" or "opaque-color-copy"), "Post allocated an opaque copy");
                var measured = Measure(perspective, frame.DepthFormat, frame.ObjectIds, plainDepth, plainWorld, plainEye);
                measured["translucentPixels"] = changed;
                measurements.Add((JsonNode)measured);
                string name = perspective ? "perspective" : "orthographic";
                PngCapture.Write(Path.Combine(output, name + ".png"), frame.ColorRgba, frame.Width, frame.Height);
                File.WriteAllText(Path.Combine(output, name + "-passes.txt"), string.Join('\n', capture.Graph.Passes.Select(p => p.Id)));
                renderer.Dispose();
                var resources = renderer.Resources();
                A2Reclaimed(resources);
                RequireTranslucent(resources.Created == resources.Destroyed, "Post view GPU create/destroy mismatch");
                teardowns.Add((JsonNode)new JsonObject { ["created"] = resources.Created, ["destroyed"] = resources.Destroyed,
                    ["live"] = resources.Live, ["allocationBytes"] = resources.AllocationBytes });
            }
            summary["status"] = "passed";
            Console.WriteLine("GLSL_POST_VIEW_GPU PASS");
            return 0;

            PostShaderPackage CookView(string expression, bool explicitClock = false) => cooker.Cook(
                BuildPostView("void mainImage(out vec4 c,in vec2 p) { c = " + expression + "; }", explicitClock), RenderShaderKind.Color).Package;

            void Reject(string code, Action action)
            {
                try { action(); }
                catch (ShaderBuildException error) when (error.Diagnostic.Code == code)
                {
                    rejections.Add((JsonNode)new JsonObject { ["code"] = code, ["source"] = error.Diagnostic.Source?.File,
                        ["line"] = error.Diagnostic.Source?.Line });
                    return;
                }
                throw new InvalidOperationException("Expected " + code);
            }
        }
        catch (Exception error)
        {
            summary["status"] = "failed";
            summary["error"] = error.ToString();
            Console.Error.WriteLine(error);
            return 1;
        }
        finally { File.WriteAllText(Path.Combine(output, "result.json"), summary.ToJsonString()); }
    }

    private static ForwardFrameInput PostViewScene(bool perspective, bool glass)
    {
        var projection = perspective ? Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI/2, 1, A2Near, A2Far)
            : Matrix4x4.CreateOrthographic(2, 2, A2Near, A2Far);
        projection.M22 = -projection.M22;
        var camera = ForwardCamera.Patch with { Eye = PostViewEye, ViewDirection = Vector3.UnitZ, Orthographic = !perspective,
            ViewProjection = Matrix4x4.CreateLookAt(PostViewEye, PostViewEye - Vector3.UnitZ, Vector3.UnitY) * projection,
            Ambient = 1, LightIntensity = 0 };
        var original = Input(new string('a', 64));
        var material = original.Scene.Materials[0];
        var scene = new RenderSceneBuilder().AddCamera("view", camera)
            .AddMaterial(material with { Id = "opaque" })
            .AddMaterial(material with { Id = PlateProgram, Blend = ForwardMaterialBlend.Premultiplied,
                AuthorOrderedPremultiplied = true, ProgramBinding = new MaterialProgramBinding(PlateProgram) });
        Quad("left", "opaque", 4, -.5f, 1);
        Quad("right", "opaque", 3, .5f, 2);
        if (glass) Quad("glass", PlateProgram, 2, -.5f, 3);
        return scene.BuildFrameInAuthorOrder(original.Binding, "view", shadowEnabled: false).ToForwardFrameInput();

        void Quad(string id, string mat, float z, float center, uint objectId)
        {
            float scale = perspective ? z : 1;
            var mesh = TranslucentQuad(id, PostViewEye.Z-z, .65f*scale, PostViewEye.X + center*scale);
            mesh = mesh with { Vertices = mesh.Vertices.Select(v => v with { Position = v.Position + new Vector3(0, PostViewEye.Y, 0) }).ToArray() };
            scene.AddMesh(mesh).AddInstance(id, id, mat, Matrix4x4.Identity, objectId, false);
        }
    }

    private static JsonObject Measure(bool perspective, string format, uint[] ids, float[] depth, float[] world, float[] eye)
    {
        // Same quantization and arithmetic interval as stage 2b a2. The existing
        // thickness is one world unit, so its relative bound is also the absolute bound here.
        double tolerance = A2DepthTolerance(format, perspective);
        double depthError = 0, currentError = 0, arbitraryError = 0, worldError = 0;
        int[] count = new int[3];
        int size = TranslucentExtent;
        float Z(uint id) => id switch { 1 => 4, 2 => 3, _ => 0 };
        for (int i = 0; i < ids.Length; i++)
        {
            int x = i % size, y = i / size, offset = i*4;
            float z = Z(ids[i]);
            float shifted = Z(ids[y*size + size-1-x]);
            count[ids[i]]++;
            RequireTranslucent(NamedPixel(eye, x, y) == new Vector4(PostViewEye, 1), "Camera eye mismatch");
            RequireTranslucent(depth[offset+3] == (z == 0 ? 0 : 1), "Current surface validity mismatch");
            if (z == 0)
                RequireTranslucent(depth[offset] == 1e6f && depth[offset+1] == 0 &&
                    NamedPixel(world, x, y) == Vector4.Zero, "Background sentinel or invalid current inputs");
            else
            {
                depthError = Math.Max(depthError, Math.Abs(depth[offset]-z));
                currentError = Math.Max(currentError, Math.Abs(depth[offset+1]-z));
                double scale = perspective ? z : 1;
                double expectedX = PostViewEye.X + (2*(x+.5)/size - 1)*scale;
                double expectedY = PostViewEye.Y + (1 - 2*(y+.5)/size)*scale;
                worldError = Math.Max(worldError, Math.Abs(world[offset] - expectedX));
                worldError = Math.Max(worldError, Math.Abs(world[offset+1] - expectedY));
                worldError = Math.Max(worldError, Math.Abs(world[offset+2] - (PostViewEye.Z-z)));
                RequireTranslucent(world[offset+3] == 1, "World output invalid on opaque plane");
            }
            if (shifted == 0)
                RequireTranslucent(depth[offset+2] == 1e6f, "Arbitrary UV background sentinel mismatch");
            else arbitraryError = Math.Max(arbitraryError, Math.Abs(depth[offset+2]-shifted));
        }
        RequireTranslucent(count.All(n => n > 0), "Both planes and background must be observed");
        RequireTranslucent(Math.Max(Math.Max(depthError, currentError), Math.Max(arbitraryError, worldError)) <= tolerance,
            $"CPU reference mismatch: {format} perspective={perspective}: {depthError:R}/{currentError:R}/{arbitraryError:R}/{worldError:R}, tolerance={tolerance:R}");
        return new() { ["perspective"] = perspective, ["format"] = format, ["tolerance"] = tolerance,
            ["depthMaxError"] = depthError, ["currentMaxError"] = currentError, ["arbitraryMaxError"] = arbitraryError,
            ["worldMaxError"] = worldError, ["eyeMaxError"] = 0, ["backgroundPixels"] = count[0], ["distance4Pixels"] = count[1], ["distance3Pixels"] = count[2] };
    }
}
