using System.Numerics;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GlslNamedMaterialsProbe(string root, string shaders, string output)
    {
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var summary = new JsonObject();
        var rejections = new JsonArray();
        var teardowns = new JsonArray();
        summary["rejections"] = rejections;
        summary["teardowns"] = teardowns;
        try
        {
            using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
            var paths = TranslucentPaths(shaders) with
            {
                MaterialPackage = MaterialShaderPackage.Load(Path.Combine(shaders, "material-default", "package.json"))
            };
            var postGraph = new ShaderGraphBuilder();
            var postColor = GlslInputs.Post(postGraph).CompilePost("""
                uniform sampler2D iChannel0;
                void mainImage(out vec4 color, in vec2 p) { color = texture(iChannel0, vUv); }
                """, "named.post.glsl");
            var post = cooker.Cook(postGraph.Build("namedPost", GlslOutputs.Color(postGraph, postColor)), RenderShaderKind.Color).Package;

            MaterialShaderPackage Cook(string id, string color, bool translucent = false, ShaderProgram? vertex = null,
                bool uniform = false, string[]? fieldNames = null, RenderStorageBuffer? field = null)
            {
                var builder = new RenderShaderBuilder(RenderShaderKind.Material);
                var graph = builder.Graph;
                var glsl = GlslInputs.Material(graph, graph.Constant(0f));
                string declarations = "";
                if (uniform)
                {
                    glsl.Bind("gain", builder.Uniform("gain", .875f).Expression);
                    declarations = "uniform float gain;\n";
                }
                foreach (string name in fieldNames ?? [])
                {
                    glsl.BindResource(name, builder.Buffer(name, field!, TextureFilter.Nearest));
                    declarations += $"uniform sampler2D {name};\n";
                }
                string source = declarations + "\nvoid main() { gl_FragColor = " + color + "; }";
                string module = id + ".frag.glsl";
                var rgba = translucent ? glsl.CompileTranslucentMaterial(source, module, vertex)
                    : vertex is null ? glsl.CompileMaterial(source, module) : glsl.CompileMaterial(source, module, vertex);
                var definition = builder.BuildSurface(id, translucent ? GlslOutputs.TranslucentMaterial(graph, rgba) : GlslOutputs.Material(graph, rgba));
                return cooker.CookMaterial(definition.Program, vertex).Package;
            }

            var red = Cook("red", "vec4(0.25 + gain, 0.125, 0.0625, 1.0)", uniform: true);
            var green = Cook("green", "vec4(0.125, 0.625 + gain, 0.25, 1.0)", uniform: true);
            var glass = Cook("glass", "vUv.x < 0.5 ? vec4(0.75, 0.25, 0.125, 0.5) : vec4(0.125, 0.25, 0.75, 0.5)", true);
            AuthorMaterialProgram[] programs =
            [
                new("red", red, ["red-alias"], new Dictionary<string, float[]> { ["gain"] = [.25f] }),
                new("green", green),
                new("glass", glass, ["glass-blue"])
            ];
            AuthorShaderComposition Compose(IReadOnlyList<AuthorMaterialProgram> declared,
                Action<ColorPipelineBuilder>? configure = null, MaterialShaderPackage? legacy = null)
                => AuthorShaderComposition.Create(shaders, paths, legacy, post, null, configure, declared);
            var active = Compose(programs);
            var constants = Compose([
                new("red", Cook("redConstant", "vec4(0.5, 0.125, 0.0625, 1.0)"), ["red-alias"]),
                new("green", Cook("greenConstant", "vec4(0.125, 0.625, 0.25, 1.0)")),
                programs[2]
            ]);
            var defaultComposition = AuthorShaderComposition.Create(shaders, paths, paths.MaterialPackage!, post);

            ForwardRenderer Open(AuthorShaderComposition composition)
            {
                var renderer = ForwardRenderer.CreatePipeline(composition.Forward, TranslucentSettings, composition.Pipeline);
                summary["device"] = renderer.DeviceInfo.ToString();
                return renderer;
            }
            void Reclaim(string name, ForwardRenderer renderer)
            {
                renderer.Dispose();
                var resources = renderer.Resources();
                A2Reclaimed(resources);
                teardowns.Add((JsonNode)new JsonObject { ["name"] = name, ["live"] = resources.Live, ["allocationBytes"] = resources.AllocationBytes });
            }
            float[] Capture(AuthorShaderComposition composition, ForwardRenderer renderer, ForwardFrameInput input, string? name = null)
            {
                var bound = composition.ApplyFrameValues(renderer, 0, input);
                var capture = renderer.CapturePipeline(bound);
                composition.ValidateInitial(renderer);
                if (name is not null)
                {
                    PngCapture.Write(Path.Combine(output, name + ".png"), capture.ColorRgba, TranslucentExtent, TranslucentExtent);
                    File.WriteAllText(Path.Combine(output, name + "-passes.txt"), string.Join('\n', capture.Graph.Passes.Select(p => p.Id)));
                }
                return renderer.ReadPipelineTensor("extracted");
            }
            void RejectNamed(string code, Action action, Action? verifyRetained = null)
            {
                try { action(); }
                catch (RenderContractException error) when (error.Code == code)
                {
                    verifyRetained?.Invoke();
                    rejections.Add((JsonNode)new JsonObject { ["code"] = code, ["message"] = error.Message, ["previousFrameEqual"] = verifyRetained is not null });
                    return;
                }
                throw new InvalidOperationException("Expected " + code);
            }

            var input = NamedMaterialScene();
            using var defaultRenderer = Open(defaultComposition);
            var reference = Capture(defaultComposition, defaultRenderer, NamedMaterialScene(unmatchedOnly: true));
            Reclaim("default", defaultRenderer);
            using var constantRenderer = Open(constants);
            var fixedColors = Capture(constants, constantRenderer, input, "constant-colors");
            Reclaim("constant-colors", constantRenderer);
            using var renderer = Open(active);
            var first = Capture(active, renderer, input, "named");
            RequireTranslucent(first.SequenceEqual(fixedColors), "Initial author uniforms differ from GLSL literal colors");
            var redColor = new Vector4(.5f, .125f, .0625f, 1f);
            var greenColor = new Vector4(.125f, .625f, .25f, 1f);
            var glassRed = new Vector3(.75f, .25f, .125f);
            var glassBlue = new Vector3(.125f, .25f, .75f);
            RequireTranslucent(NamedPixel(first,16,64) == redColor && NamedPixel(first,48,64) == redColor
                && NamedPixel(first,80,64) == greenColor, "Named opaque or alias pixel mismatch");
            RequireTranslucent(NamedPixel(first,112,64) == NamedPixel(reference,112,64), "Unmatched default shading changed");
            var background = NamedPixel(reference,64,101);
            int blendedPixels = 0;
            double maxUlp = 0;
            var reversed = Capture(active, renderer, NamedMaterialScene(reverse: true), "reversed");
            for (int y = 96; y < 104; y++)
            for (int x = 58; x < 70; x++)
            {
                var dst = NamedPixel(reference,x,y);
                CheckBlend(NamedPixel(first,x,y), dst, glassRed, glassBlue);
                CheckBlend(NamedPixel(reversed,x,y), dst, glassBlue, glassRed);
                RequireTranslucent(NamedPixel(first,x,y) != NamedPixel(reversed,x,y), "Swapping instance order left the same pixels");
                blendedPixels++;
            }
            void CheckBlend(Vector4 actual, Vector4 dst, Vector3 under, Vector3 over)
            {
                for (int lane = 0; lane < 3; lane++)
                {
                    double expected = (double)over[lane] * .5 + ((double)under[lane] * .5 + dst[lane] * .5) * .5;
                    float rounded = (float)expected;
                    double ulp = Math.Abs(actual[lane] - expected) / (MathF.BitIncrement(rounded) - rounded);
                    RequireTranslucent(ulp <= 1, $"Author order lane {lane}: read {actual[lane]:R}, expected {expected:R} ({ulp:R} ULP)");
                    maxUlp = Math.Max(maxUlp, ulp);
                }
                RequireTranslucent(actual.W == dst.W, "Premultiplied draws changed opaque alpha");
            }
            var single = NamedPixel(first,37,101);
            var singleDestination = NamedPixel(reference,37,101);
            var expectedSingle = (new Vector4(glassRed*.5f,0) + singleDestination*.5f) with { W = singleDestination.W };
            RequireTranslucent(single == expectedSingle,
                "Single translucent material pixel mismatch");

            active.QueueMaterialShaderValue("red", "gain", ShaderValueType.Float, new(.5f, 0, 0, 0));
            var updated = Capture(active, renderer, input, "updated");
            RequireTranslucent(NamedPixel(updated,16,64) == redColor with { X = .75f } &&
                NamedPixel(updated,48,64) == redColor with { X = .75f }, "Uniform did not reach both program materials");
            int changedPixels = 0;
            for (int i = 0; i < TranslucentExtent * TranslucentExtent; i++)
            {
                if (first.AsSpan(4*i,4).SequenceEqual(updated.AsSpan(4*i,4))) continue;
                int x = i % TranslucentExtent, y = i / TranslucentExtent;
                RequireTranslucent(x < 64 && y is >= 52 and < 76 && updated[4*i] == .75f, $"Uniform changed another material at {x},{y}");
                changedPixels++;
            }
            RequireTranslucent(changedPixels > 0, "Uniform update changed no pixels");
            void Retained() => RequireTranslucent(Capture(active, renderer, input).SequenceEqual(updated), "Rejected candidate changed current pixels");
            RejectNamed("AUTHOR_MATERIAL_ID_CONFLICT", () => Compose([programs[0] with { MaterialIds = ["green"] }, programs[1]]), Retained);
            RejectNamed("AUTHOR_MATERIAL_FORM_CONFLICT", () => Compose(programs, legacy: red), Retained);
            RejectNamed("MATERIAL_PROGRAM_CAPACITY", () => Compose(Enumerable.Range(0,9).Select(i => new AuthorMaterialProgram("p"+i,red)).ToArray()), Retained);
            var limit = Compose(Enumerable.Range(0,8).Select(i => new AuthorMaterialProgram("p"+i,red)).ToArray());
            RequireTranslucent(limit.Forward.MaterialPrograms!.Programs.Count == 8, "Program limit changed");
            RejectNamed("AUTHOR_MATERIAL_PROGRAM_REQUIRED", () => active.QueueShaderValue(null,"gain",ShaderValueType.Float,new(.1f,0,0,0)), Retained);
            RejectNamed("SKELETON_SHADER_VALUE_NONFINITE", () => active.QueueMaterialShaderValue("red","gain",ShaderValueType.Float,new(float.NaN,0,0,0)), Retained);
            RejectNamed("MATERIAL_PREMULTIPLIED_CAST_SHADOW_UNSUPPORTED", () => Capture(active, renderer, NamedMaterialScene(cast: true)), Retained);
            var worlds = new[] { Matrix4x4.CreateTranslation(-.125f, 0, 0), Matrix4x4.CreateTranslation(.125f, 0, 0) };
            ForwardFrameInput Batch(Matrix4x4[] transforms, bool sortedAlpha = false, bool reversedGroups = false)
            {
                var template = input.Scene.Materials[0];
                var scene = new RenderSceneBuilder().AddCamera("view", ForwardCamera.Patch)
                    .AddMesh(TranslucentQuad("card", .25f))
                    .AddMaterial(template with { Id = "glass" })
                    .AddMaterial(template with { Id = "glass-blue" });
                void Under() => scene.AddInstances("under", "card", "glass-blue", [Matrix4x4.Identity], 1,
                    default, null, castShadow: false, renderOrder: -1);
                if (reversedGroups) Under();
                scene.AddInstances("cards", "card", "glass", transforms, 10, default, null, castShadow: false, renderOrder: 1);
                if (!reversedGroups) Under();
                if (sortedAlpha)
                    scene.AddTransparentMaterial("sorted", new Vector4(1, 1, 1, .5f))
                        .AddInstance("sortedCard", "card", "sorted", Matrix4x4.Identity, 2, false);
                return scene.BuildFrameInAuthorOrder(input.Binding, "view", shadowEnabled: false).ToForwardFrameInput();
            }
            ForwardFrameCapture BatchCapture(ForwardFrameInput frame)
            {
                using var batchRenderer = Open(active);
                try
                {
                    var result = batchRenderer.CapturePipelineDevelopment(active.ApplyFrameValues(batchRenderer, 0, frame));
                    active.ValidateInitial(batchRenderer);
                    return result;
                }
                finally { Reclaim("premultiplied-instances", batchRenderer); }
            }
            var batch = Batch(worlds);
            var merged = BatchCapture(batch);
            var individual = BatchCapture(batch with { Instanced = false });
            RequireTranslucent(merged.DrawCalls == individual.DrawCalls - 1 && merged.InstanceDrawCalls == 1 &&
                individual.InstanceDrawCalls == 0 && merged.ColorRgba.SequenceEqual(individual.ColorRgba),
                "Two translated rows must draw in one batch with the same pixels as individual draws.");
            RequireTranslucent(!merged.ColorRgba.SequenceEqual(BatchCapture(Batch([worlds[1], worlds[0]])).ColorRgba),
                "Swapping two overlapping rows did not change the blended pixels.");
            var culledGap = BatchCapture(Batch([worlds[0], Matrix4x4.CreateTranslation(32, 0, 0), worlds[1]]));
            RequireTranslucent(merged.ColorRgba.SequenceEqual(culledGap.ColorRgba) && culledGap.InstanceDrawCalls == 1 &&
                culledGap.DrawCalls == merged.DrawCalls && culledGap.CulledCount == 1,
                "Culling the middle row must preserve the remaining batch and its order.");
            RequireTranslucent(merged.ColorRgba.SequenceEqual(BatchCapture(Batch(worlds, reversedGroups: true)).ColorRgba),
                "Changing declaration order across different priorities changed the blended pixels.");
            var singleBatch = BatchCapture(Batch([worlds[0]]));
            RequireTranslucent(singleBatch.DrawCalls == merged.DrawCalls && singleBatch.InstanceDrawCalls == 0,
                "A one-row collection did not use one physical draw.");
            RejectNamed("MATERIAL_PREMULTIPLIED_SORTED_ALPHA_UNSUPPORTED",
                () => BatchCapture(Batch(worlds, sortedAlpha: true)), Retained);
            summary["premultipliedInstances"] = new JsonObject
            {
                ["batchedDraws"] = merged.DrawCalls, ["individualDraws"] = individual.DrawCalls,
                ["instanceDraws"] = merged.InstanceDrawCalls, ["singleRowDraws"] = singleBatch.DrawCalls
            };
            RequireTranslucent(Capture(active, renderer, NamedMaterialScene(unmatchedOnly: true)).Length == first.Length, "Unused author programs rejected");

            string libraryPath = Path.Combine(output, "named-library.json");
            string libraryJson = MaterialProgramLibraryJson.Write(active.Forward.MaterialPrograms!);
            File.WriteAllText(libraryPath, libraryJson);
            RequireTranslucent(JsonNode.Parse(libraryJson)!["schemaVersion"]!.GetValue<int>() == 9, "Named save mark missing");
            var saved = MaterialProgramLibraryJson.Load(libraryPath);
            RequireTranslucent(MaterialProgramLibraryJson.Write(saved) == libraryJson, "Named material save round-trip changed bytes");
            var restored = AuthorShaderComposition.RestoreNamedMaterials(shaders, paths, post, active.Pipeline.ColorPipeline!, saved);
            using var restoredRenderer = Open(restored);
            RequireTranslucent(Capture(restored, restoredRenderer, input).SequenceEqual(first), "Saved composition did not restore initial values or assignment");
            Reclaim("restored", restoredRenderer);

            string[] four = ["waves","fieldB","fieldC","fieldD"];
            var sample = new ColorPipelineBuilder().DataTexture("sample", 1, 1, [0,0,0,1], TextureFilter.Nearest);
            var vertex = A3Vertex("uniform sampler2D waves; void main() { transformed=position+vec3(texelFetch(waves,ivec2(0),0).a-1.0,0.0,0.0); }", 1);
            var fieldRed = Cook("fieldRed", "vec4(texelFetch(waves,ivec2(0),0).r + texelFetch(fieldB,ivec2(0),0).g + texelFetch(fieldC,ivec2(0),0).b + texelFetch(fieldD,ivec2(0),0).r,0.0,0.0,1.0)",
                vertex: vertex, fieldNames: four, field: sample);
            var fieldGreen = Cook("fieldGreen", "vec4(0.0,texelFetch(waves,ivec2(0),0).r,0.0,1.0)", fieldNames: ["waves"], field: sample);
            AuthorMaterialProgram[] fieldPrograms = [new("red",fieldRed,["red-alias"]), new("green",fieldGreen), programs[2]];
            void Fields(ColorPipelineBuilder colors, bool excess = false, string greenProgram = "green")
            {
                var redSource = colors.DataTexture("reds",1,1,[.375f,0,0,1],TextureFilter.Nearest);
                var zeros = colors.DataTexture("zeros",1,1,[0,0,0,1],TextureFilter.Nearest);
                var greenSource = colors.DataTexture("greens",1,1,[.875f,0,0,1],TextureFilter.Nearest);
                foreach (string name in four) colors.MaterialField("red",name,name == "waves" ? redSource : zeros,TextureFilter.Nearest);
                if (excess) colors.MaterialField("red","fieldE",zeros,TextureFilter.Nearest);
                colors.MaterialField(greenProgram,"waves",greenSource,TextureFilter.Nearest);
            }
            var fields = Compose(fieldPrograms, c => Fields(c));
            using var fieldRenderer = Open(fields);
            var fieldHdr = Capture(fields, fieldRenderer, input, "fields");
            RequireTranslucent(NamedPixel(fieldHdr,16,64) == new Vector4(.375f,0,0,1) &&
                NamedPixel(fieldHdr,80,64) == new Vector4(0,.875f,0,1), "Per-program fields sampled the wrong resource");
            var boundFields = fieldRenderer.InspectMaterialFields();
            RequireTranslucent(boundFields.Count(f => f.ProgramId == "red") == 4 && boundFields.Count(f => f.ProgramId == "green") == 1
                && boundFields.Single(f => f.ProgramId == "red" && f.SampleName == "waves").ResourceId !=
                   boundFields.Single(f => f.ProgramId == "green" && f.SampleName == "waves").ResourceId, "Shared vertex/fragment slot or field ownership changed");
            void FieldsRetained() => RequireTranslucent(Capture(fields, fieldRenderer, input).SequenceEqual(fieldHdr), "Rejected field candidate changed current pixels");
            RejectNamed("MATERIAL_FIELD_CAPACITY", () => Compose(fieldPrograms, c => Fields(c, excess: true)), FieldsRetained);
            RejectNamed("AUTHOR_MATERIAL_FIELD_PROGRAM", () => Compose(programs, c =>
            {
                var data = c.DataTexture("missing",1,1,[0,0,0,1],TextureFilter.Nearest);
                c.MaterialField("missing", "waves", data, TextureFilter.Nearest);
            }), Retained);
            Reclaim("fields", fieldRenderer);
            Reclaim("active", renderer);

            summary["status"] = "passed";
            summary["red"] = Components(NamedPixel(first,16,64));
            summary["redAlias"] = Components(NamedPixel(first,48,64));
            summary["green"] = Components(NamedPixel(first,80,64));
            summary["default"] = Components(NamedPixel(first,112,64));
            summary["overlapBackground"] = Components(background);
            summary["overlap"] = Components(NamedPixel(first,64,101));
            summary["reversed"] = Components(NamedPixel(reversed,64,101));
            summary["redField"] = Components(NamedPixel(fieldHdr,16,64));
            summary["greenField"] = Components(NamedPixel(fieldHdr,80,64));
            summary["overlapPixelsPerOrder"] = blendedPixels;
            summary["maximumBlendUlp"] = maxUlp;
            summary["uniformChangedPixels"] = changedPixels;
            summary["savedSchema"] = 9;
            Console.WriteLine($"Named GLSL materials passed: {blendedPixels} pixels per order, {maxUlp:R} ULP, {changedPixels} uniform pixels.");
            return 0;
        }
        catch (Exception error)
        {
            summary["status"] = "failed";
            summary["failure"] = error.ToString();
            Console.Error.WriteLine(error);
            return 1;
        }
        finally { File.WriteAllText(Path.Combine(output,"summary.json"), summary.ToJsonString()); }

        static JsonArray Components(Vector4 color) => new(color.X,color.Y,color.Z,color.W);
    }

    private static Vector4 NamedPixel(float[] hdr, int x, int y)
    {
        int i = (y * TranslucentExtent + x) * 4;
        return new(hdr[i],hdr[i+1],hdr[i+2],hdr[i+3]);
    }

    private static ForwardFrameInput NamedMaterialScene(bool reverse = false, bool cast = false, bool unmatchedOnly = false)
    {
        var input = Input(new string('a',64));
        var template = input.Scene.Materials[0] with { BaseColorLinear = new(.25f,.5f,.75f,1) };
        var scene = new RenderSceneBuilder().AddCamera("view", ForwardCamera.Patch with { Ambient = 1, LightIntensity = 0 });
        void Quad(string id, string material, float centerX, float centerY, float width, float height, float z, uint objectId, float uv = 0)
        {
            var mesh = TranslucentQuad(id,z);
            mesh = mesh with { Vertices = mesh.Vertices.Select(v => v with
                { Position = new(v.Position.X*width+centerX,v.Position.Y*height+centerY,z), Uv = new(uv,0) }).ToArray() };
            scene.AddMesh(mesh).AddInstance(id, id, material, Matrix4x4.Identity, objectId, cast && id == "top");
        }
        scene.AddMaterial(template with { Id = "standard" });
        Quad("background","standard",0,0,1,1,.875f,1);
        if (!unmatchedOnly)
        {
            foreach (string id in new[] {"red","red-alias","green","glass","glass-blue"})
                scene.AddMaterial(template with { Id = id });
            Quad("redQuad","red",-.75f,0,.1875f,.1875f,.5f,2);
            Quad("aliasQuad","red-alias",-.25f,0,.1875f,.1875f,.5f,3);
            Quad("greenQuad","green",.25f,0,.1875f,.1875f,.5f,4);
            void Under() => Quad("under","glass",-.25f,.5625f,.375f,.125f,.25f,6);
            void Top() => Quad("top","glass-blue",.25f,.5625f,.375f,.125f,.375f,5,1);
            if (reverse) { Top(); Under(); }
            else { Under(); Top(); }
        }
        return scene.BuildFrameInAuthorOrder(input.Binding,"view",shadowEnabled:false).ToForwardFrameInput();
    }
}
