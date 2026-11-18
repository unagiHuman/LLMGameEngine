using System.Numerics;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int TargetWidth = 13, TargetHeight = 17, TargetFrames = 9;
    private const string TargetResource = "user-buffer-targetImage", PingResource = "user-buffer-state";
    private static readonly Vector4 TargetInitial = new(-2, .25f, .5f, -.75f);
    private static readonly RenderPipelineSettings TargetSettings = new(2 * TargetWidth, TargetHeight, 2 * TargetWidth, TargetHeight);
    private const string Coordinates = """
        void main() {
            vec2 p = gl_FragCoord.xy;
            gl_FragColor = vec4(p.x*0.03125,p.y*0.0625,
                glslResolution.x*0.125-glslResolution.y*0.0625,-0.25-(p.x+p.y)*0.015625);
        }
        """;
    private const string Ping = """
        uniform sampler2D previous;
        void main() {
            vec4 p = texture(previous,vUv);
            gl_FragColor = p*0.5+vec4(1.0);
        }
        """;

    private static ShaderProgram TargetProgram(string source, ShaderNumericChecks checks = ShaderNumericChecks.PerNode)
    {
        var graph = new ShaderGraphBuilder(ShaderCapacity.Standard, checks);
        return graph.Build("targetMain", GlslInputs.Pass(graph).CompilePass(source, "target.glsl"));
    }

    private static RenderShaderDefinition TargetRead(RenderStorageBuffer target, string expression, string samplerName = "inputField")
    {
        var builder = new RenderShaderBuilder(RenderShaderKind.Compute);
        var glsl = GlslInputs.Pass(builder.Graph);
        glsl.BindResource(samplerName, builder.Buffer(samplerName, target, TextureFilter.Nearest));
        return builder.Build("targetRead", glsl.CompilePass($"uniform sampler2D {samplerName};\nvoid main(){{gl_FragColor={expression};}}", "target-read.glsl"));
    }

    private static RenderShaderDefinition TargetMaterial(RenderStorageBuffer target)
    {
        var builder = new RenderShaderBuilder(RenderShaderKind.Material);
        var graph = builder.Graph;
        var glsl = GlslInputs.Material(graph, graph.Constant(0f));
        glsl.BindResource("targetImage", builder.Buffer("targetImage", target, TextureFilter.Nearest));
        var rgba = glsl.CompileMaterial("""
            uniform sampler2D targetImage;
            void main() {
                vec4 value = texture(targetImage, vec2(fract(vUv.x*2.0),1.0-vUv.y));
                gl_FragColor = vUv.x<0.5 ? vec4(value.rgb,1.0) : vec4(-value.a,0.0,0.0,1.0);
            }
            """, "target-material.glsl");
        return builder.BuildSurface("targetMaterial", GlslOutputs.Material(graph, rgba));
    }

    private static ShaderExpr<ShaderFloat4> TargetPost(ShaderGraphBuilder graph, ShaderSampled2D target)
    {
        var glsl = GlslInputs.Post(graph);
        glsl.BindResource("targetImage", target);
        return GlslOutputs.Color(graph, glsl.CompilePost("""
            uniform sampler2D targetImage;
            void mainImage(out vec4 c,in vec2 p) {
                c = texture(targetImage,vec2(fract(vUv.x*2.0),vUv.y));
            }
            """, "target-post.glsl"));
    }

    private static int GlslRenderTargetProbe(string root, string shaders, string output)
    {
        Directory.CreateDirectory(output);
        try
        {
            var paths = TranslucentPaths(shaders);
            string effectsPath = Path.Combine(shaders, "effects.comp.spv");
            var effects = new RenderPipelineShaderPaths(effectsPath);
            var fallback = MaterialShaderPackage.Load(Path.Combine(shaders, "material-default", "package.json"));
            using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker);
            var profile = new RenderTargetProfile("glsl-target-fields", 1, "windows", ["forward-v1"],
                requiredFeatures:[ColorPipelinePlan.ForwardMaterialFieldCapability]);
            var coords = cooker.Cook(TargetProgram(Coordinates), RenderShaderKind.Compute).Package;
            var pingGraph = new ShaderGraphBuilder();
            var pingGlsl = GlslInputs.Pass(pingGraph);
            pingGlsl.BindResource("previous", pingGraph.StorageBuffer("previous"));
            var ping = cooker.Cook(pingGraph.Build("targetHistory", pingGlsl.CompilePass(Ping, "target-history.glsl")), RenderShaderKind.Compute).Package;
            var postGraph = new ShaderGraphBuilder();
            var skeletonPost = cooker.Cook(postGraph.Build("skeletonTargetPost", TargetPost(postGraph, postGraph.StorageBuffer("targetImage"))), RenderShaderKind.Color).Package;
            var cpuUpload = Enumerable.Repeat(.125f, TargetWidth * TargetHeight * 4).ToArray();
            var rejections = new JsonObject();
            var teardowns = new JsonArray();
            var pingStates = new JsonArray();
            var reuse = new JsonArray();
            string? device = null;
            RenderShaderDefinition? material = null;
            RenderShaderDefinition? bake = null;
            RenderShaderParameter<ShaderFloat>? gain = null;
            RenderShaderParameter<ShaderFloat>? clock = null;

            RenderColor Compose(RenderAuthoringComposer c)
            {
                var resources = c.Resources;
                var source = resources.GlslTarget("targetImage", TargetWidth, TargetHeight);
                var chained = resources.GlslTarget("chained", TargetWidth, TargetHeight);
                var data = resources.DataTexture("data", TargetWidth, TargetHeight, cpuUpload);
                var b = new RenderShaderBuilder(RenderShaderKind.Compute);
                var g = b.Graph;
                var glsl = GlslInputs.Pass(g);
                glsl.BindResource("targetImage", b.Buffer("targetImage", source, TextureFilter.Nearest));
                glsl.BindResource("initialData", b.DataTexture("initialData", data));
                var result = glsl.CompilePass("""
                    uniform sampler2D targetImage;
                    uniform sampler2D initialData;
                    void main(){gl_FragColor=texture(targetImage,vUv)+texelFetch(initialData,ivec2(vUv*glslResolution),0);}
                    """, "target-chain.glsl");
                c.Compute("chained", chained, b.Build("targetChain", result));
                resources.Compute("coordinates", coords, source);

                var state = resources.GlslTarget("state", TargetWidth, TargetHeight, previousFrame:"previous", initial:TargetInitial);
                resources.Compute("history", ping, state);
                var bakeTarget = resources.GlslTarget("bake", TargetWidth, TargetHeight);
                var bakeBuilder = new RenderShaderBuilder(RenderShaderKind.Compute, ShaderCapacity.Standard, ShaderNumericChecks.FinalOutput);
                var bakeGraph = bakeBuilder.Graph;
                gain = bakeBuilder.HistoryClockUniform("gain", .25f);
                clock = bakeBuilder.HistoryClockUniform("glslTime", .5f);
                var bakeGlsl = GlslInputs.Pass(bakeGraph, clock.Expression);
                bakeGlsl.Bind("gain", gain.Expression);
                bake = bakeBuilder.Build("targetBake", bakeGlsl.CompilePass("""
                    uniform float gain;
                    void main(){gl_FragColor=vec4(gain,glslTime,gl_FragCoord.x*0.125,glslResolution.y);}
                    """, "target-bake.glsl"));
                c.Compute("bake", bakeTarget, bake, RenderComputeUpdateMode.WhenInputsChange);

                material = TargetMaterial(source);
                c.Material("dataProgram", material);
                var post = new RenderShaderBuilder(RenderShaderKind.Color);
                return c.Color("sample-post", c.Forward("targetForward","dataScene","dataView").Color,
                    post.Build("targetPost", TargetPost(post.Graph, post.Buffer("targetImage", source, TextureFilter.Nearest))));
            }

            using var session = job.CreateSession(paths, TargetSettings, effects);
            var built = job.Build(Compose, profile, session.Capabilities);
            RequireTranslucent(built.Succeeded, "Compose: " + string.Join(", ", built.Diagnostics));
            var plan = built.RequirePlan();
            var scene = DataScene(material);
            var frame = scene.ToForwardFrameInput();
            var library = built.MaterialPrograms!;
            string json = ColorPipelineJson.Write(plan);
            string planPath = Path.Combine(output, "target-plan.json");
            File.WriteAllText(planPath, json);
            RequireTranslucent(JsonNode.Parse(json)!["schemaVersion"]!.GetValue<int>() == 39 &&
                ColorPipelineJson.Write(ColorPipelineJson.Load(planPath)) == json, "Plan schema 39 round trip");
            string irPath = Path.Combine(output, "target.ir.json");
            File.WriteAllText(irPath, coords.Program.CanonicalJson);
            var parsed = ShaderProgram.ParseJson(coords.Program.CanonicalJson);
            RequireTranslucent(parsed.IsGlslPass && parsed.IrSchemaVersion == 47 && parsed.CanonicalJson == coords.Program.CanonicalJson &&
                parsed.GlslPassSource is { File:"target.glsl", Line:3 } &&
                ComputeShaderAuthoring.Generate(parsed).SourceMap.Any(e => e.Source is { File:"target.glsl", Line:3 }),
                "IR schema 47 and restored GLSL line locations");
            RequireTranslucent(plan.ShaderPackage("user-bake").Program.NumericChecks == ShaderNumericChecks.FinalOutput, "FinalOutput lost after Cook");
            var saved = DevelopmentPipelinePackage.Create(fallback, null, TargetSettings, paths, effectsPath, plan, library);
            var package = DevelopmentPipelinePackage.Load(saved);
            RequireTranslucent(package.ColorPipeline!.Composition!.Identity == plan.Composition!.Identity, "Composition identity after reload");
            RequireTranslucent(package.ColorPipeline.InspectHistory().Single().Initial == TargetInitial, "History initial value after reload");
            string[] targetDiagnostics = ["webgpu", "android"];
            foreach (string target in targetDiagnostics)
            {
                var check = plan.CheckTarget(target);
                RequireTranslucent(check.Diagnostics.Any(d => d.Code == "GLSL_PASS_TARGET_UNSUPPORTED"), "Target check accepted " + target);
                rejections[target] = "GLSL_PASS_TARGET_UNSUPPORTED";
            }

            using (var renderer = package.CreateRenderer())
            {
                device = renderer.DeviceInfo.Name;
                VerifyPing(renderer.ReadColorHistory("state"), TargetInitial);
                var first = renderer.CapturePipeline(frame);
                string[] order = first.Graph.Passes.Select(p => p.Id).ToArray();
                File.WriteAllLines(Path.Combine(output, "passes.txt"), order);
                RequireTranslucent(order[..4].SequenceEqual(new[] { "user-coordinates", "user-chained", "user-history", "user-bake" }) &&
                    order.Count(id => id == "history-store-state") == 1 && order.Count(id => id == "user-history") == 1,
                    "GLSL passes did not run in dependency order before raster, or History was duplicated: " + string.Join(" ", order));
                PngCapture.Write(Path.Combine(output, "targets.png"), first.ColorRgba, 2 * TargetWidth, TargetHeight);
                VerifyTargetTexels(renderer.ReadPipelineTensor(TargetResource), renderer.ReadPipelineTensor("extracted"),
                    renderer.ReadPipelineTensor("user-color-sample-post"), renderer.ReadPipelineTensor("user-buffer-chained"));
                int position = 1;
                Vector4 expected = TargetInitial;
                VerifyPing(renderer.ReadPipelineTensor(PingResource), Advance());
                RecordReuse(renderer, 1, 0);
                for (; position <= 4; position++)
                {
                    renderer.CapturePipeline(frame);
                    VerifyPing(renderer.ReadPipelineTensor(PingResource), Advance());
                    RecordReuse(renderer, 1, position);
                }

                // Applying the same values also preserves the retained generation.
                renderer.SetColorUniforms("user-bake", new Dictionary<string,float[]> { ["gain"] = [.25f], ["glslTime"] = [.5f] });
                renderer.CapturePipeline(frame);
                VerifyPing(renderer.ReadPipelineTensor(PingResource), Advance());
                RecordReuse(renderer, 1, 5);
                renderer.SetColorUniforms("user-bake", new Dictionary<string,float[]> { ["gain"] = [.75f], ["glslTime"] = [.5f] });
                renderer.CapturePipeline(frame);
                VerifyPing(renderer.ReadPipelineTensor(PingResource), Advance());
                RecordReuse(renderer, 2, 5);
                var baked = renderer.ReadPipelineTensor("user-buffer-bake");
                EqualData(baked[0], .75f, "Changed uniform");
                EqualData(baked[1], .5f, "GLSL clock");
                EqualData(baked[2], .0625f, "Compute texel center");
                EqualData(baked[3], TargetHeight, "GLSL dispatch extent");
                renderer.CapturePipeline(frame);
                VerifyPing(renderer.ReadPipelineTensor(PingResource), Advance());
                RecordReuse(renderer, 2, 6);
                renderer.ResetComputeReuse("GLSL target proof");
                renderer.CapturePipeline(frame);
                VerifyPing(renderer.ReadPipelineTensor(PingResource), Advance());
                RecordReuse(renderer, 3, 6);
                RequireTranslucent(pingStates.Count == TargetFrames, "Unexpected ping frame count");
                try { renderer.ConfigureGpuFramesInFlight(2); throw new InvalidOperationException("GPU2 Forward accepted fields"); }
                catch (RenderContractException e) when(e.Code == "MATERIAL_FIELD_FORWARD_GPU1_REQUIRED") { rejections["explicit-gpu2"] = e.Code; }
                var retained = renderer.CapturePipeline(frame);
                RequireTranslucent(retained.ColorRgba.SequenceEqual(first.ColorRgba), "Rejected GPU2 changed the active image");
                renderer.Dispose();
                Reclaimed("restored", renderer.Resources());

                Vector4 Advance()
                {
                    expected = expected * .5f + Vector4.One;
                    pingStates.Add((JsonNode)VectorJson(expected));
                    return expected;
                }
            }

            RenderAuthoringApplyResult Apply(Func<RenderAuthoringComposer,RenderColor> compose)
                => job.TryApply(session, session.Revision, scene, "dataScene", TargetSettings, effects, compose, profile);
            var applied = Apply(Compose);
            RequireTranslucent(applied.Applied, "Apply GLSL targets: " + string.Join(", ", applied.Diagnostics));
            Reclaimed("replaced-default", applied.Application!.PreviousTeardown!);
            VerifyPing(session.ReadPipelineTensor(PingResource), new(0,1.125f,1.25f,.625f));
            session.Capture(frame);
            session.Capture(frame);
            VerifyPing(session.ReadPipelineTensor(PingResource), new(1.5f,1.78125f,1.8125f,1.65625f));
            var beforeReject = session.ReadPipelineTensor(PingResource);
            long revision = session.Revision;
            void Reject(string label, string code, Func<RenderAuthoringComposer,RenderColor> attempt, string? hint = null, int? glslLine = null)
            {
                var failure = Apply(attempt);
                var diagnostic = failure.Diagnostics.FirstOrDefault(d => d.Code.StartsWith(code, StringComparison.Ordinal));
                RequireTranslucent(!failure.Applied && failure.Revision == revision && diagnostic is not null,
                    label + ": " + string.Join(", ", failure.Diagnostics));
                if (hint is not null) RequireTranslucent(diagnostic!.Message.Contains(hint, StringComparison.Ordinal), label + " missing " + hint);
                if (glslLine.HasValue) RequireTranslucent(diagnostic!.Source?.Line == glslLine, label + " missing the GLSL source line");
                RequireTranslucent(session.ReadPipelineTensor(PingResource).SequenceEqual(beforeReject), label + " changed active History or target");
                rejections[label] = new JsonObject { ["code"]=diagnostic!.Code, ["message"]=diagnostic.Message, ["line"]=diagnostic.Source?.Line };
                if (failure.Application?.CandidateTeardown is {} released) Reclaimed(label, released);
            }
            static RenderColor Scene(RenderAuthoringComposer c) => c.Forward("targetForward","dataScene","dataView").Color;
            foreach (string name in new[] { "opaqueColor", "opaqueViewDepth", "iChannel0" })
                Reject(name, "SHADER_GLSL_PASS_SCENE_INPUT", c => { _ = TargetProgram($"uniform sampler2D {name};\nvoid main(){{gl_FragColor=vec4(1.0);}}"); return Scene(c); }, "before raster");
            Reject("cycle", "GRAPH_CYCLE", c =>
            {
                var a = c.Resources.GlslTarget("a", 1, 1);
                var b = c.Resources.GlslTarget("b", 1, 1);
                c.Compute("write-a", a, TargetRead(b, "texture(inputField,vUv)"));
                c.Compute("write-b", b, TargetRead(a, "texture(inputField,vUv)"));
                return Scene(c);
            });
            Reject("same-frame-feedback", "GRAPH_FEEDBACK_UNSUPPORTED", c =>
            {
                var a = c.Resources.GlslTarget("a", 1, 1);
                c.Compute("write-a", a, TargetRead(a, "texture(inputField,vUv)"));
                return Scene(c);
            });
            Reject("two-writers", "RENDER_BUFFER_WRITER_DUPLICATE", c =>
            {
                var target = c.Resources.GlslTarget("targetImage", 1, 1);
                c.Resources.Compute("one", coords, target);
                c.Resources.Compute("two", coords, target);
                return Scene(c);
            });
            Reject("material-history", "FIELD_HISTORY_MATERIAL_UNSUPPORTED", c =>
            {
                var state = c.Resources.GlslTarget("state", 1, 1, previousFrame:"previous");
                _ = RenderFieldBinding.BindHistory(new(RenderShaderKind.Material), null!, state.PreviousFrame!, "previous");
                return Scene(c);
            });
            Reject("history-reuse", "RENDER_COMPUTE_REUSE_FRAME_RESOURCE", c =>
            {
                var state = c.Resources.GlslTarget("state", 1, 1, previousFrame:"previous");
                c.Resources.Compute("history", ping, state, RenderComputeUpdateMode.WhenInputsChange);
                return Scene(c);
            });
            Reject("nonzero-lod", "SHADER_GLSL_SAMPLE_LOD0", c =>
            {
                var target = c.Resources.GlslTarget("targetImage", 1, 1);
                _ = TargetRead(target, "textureLod(inputField,vUv,1.0)");
                return Scene(c);
            });
            foreach (var format in new[]{ RenderBufferFormat.R32Float, RenderBufferFormat.Rg32Float })
                Reject(format.ToString(), "GLSL_TARGET_FORMAT", c => { _ = c.Resources.GlslTarget("bad", 1, 1, format); return Scene(c); }, "RGBA32F");
            Reject("size", "RENDER_BUFFER_EXTENT", c => { _ = c.Resources.GlslTarget("bad", 513, 1); return Scene(c); }, "DeviceBudget");
            Reject("target-count", "RENDER_BUFFER_CAPACITY", c =>
            {
                for (int i = 0; i < 17; i++) _ = c.Resources.GlslTarget("target" + i, 1, 1);
                return Scene(c);
            }, "RGBA");
            Reject("history-count", "COLOR_HISTORY_CAPACITY", c =>
            {
                for (int i = 0; i < 5; i++) _ = c.Resources.GlslTarget("state" + i, 1, 1, previousFrame:"previous");
                return Scene(c);
            }, "DeviceBudget");
            Reject("pass-count", "COLOR_PLAN_CAPACITY", c =>
            {
                var target = c.Resources.GlslTarget("targetImage", 1, 1);
                var color = Scene(c);
                for (int i = 0; i < 16; i++) color = c.Resources.Bloom("bloom" + i, color);
                c.Resources.Compute("overflow", coords, target);
                return color;
            }, "DeviceBudget");
            foreach (int limit in new[] { 4, 32 })
                Reject("fields-" + limit, "MATERIAL_FIELD_CAPACITY", c =>
                {
                    var target = c.Resources.GlslTarget("targetImage", 1, 1);
                    c.Resources.Compute("coordinates", coords, target);
                    for (int i = 0; i <= limit; i++)
                        c.Resources.MaterialField(limit == 4 ? "same" : "program" + (i / 4), "sampler" + i, target);
                    return Scene(c);
                }, "DeviceBudget");
            Reject("sampled-asset-count", "COLOR_SAMPLE_CAPACITY", c =>
            {
                var target = c.Resources.GlslTarget("targetImage", 1, 1);
                c.Resources.Compute("coordinates", coords, target);
                var color = Scene(c);
                for (int pass = 0; pass < 3; pass++)
                {
                    var builder = new RenderShaderBuilder(RenderShaderKind.Color);
                    var g = builder.Graph;
                    var uv = g.Input<ShaderFloat2>("uv");
                    var sum = g.Constant(Vector4.Zero, ShaderSemantic.LinearColor);
                    for (int texture = 0; texture < 5; texture++)
                    {
                        var asset = new Texture2DAsset(1, 1, [(byte)(pass*5+texture), 0, 0, 255]);
                        sum = g.Add(sum, g.Sample(builder.Texture("image" + texture, asset), uv, g.Constant(0f)));
                    }
                    color = c.Color("assets" + pass, color, builder.Build("sampleAssets", sum));
                }
                return color;
            }, "RGBA");
            Reject("write-data-texture", "DATA_TEXTURE_CPU_WRITER_REQUIRED", c =>
            {
                var texture = c.Resources.DataTexture("data", 1, 1, [1,2,3,4]);
                c.Resources.Compute("overwrite", coords, texture);
                return Scene(c);
            });

            var invalid = cooker.Cook(TargetProgram("void main(){\n    gl_FragColor=vec4(sqrt(-glslResolution.x));\n}"), RenderShaderKind.Compute).Package;
            Reject("nonfinite-output", "COLOR_PASS_NONFINITE_RESULT", c =>
            {
                var target = c.Resources.GlslTarget("invalid", 1, 1);
                c.Resources.Compute("nonfinite", invalid, target);
                return Compose(c);
            }, glslLine:2);
            session.Capture(frame);
            VerifyPing(session.ReadPipelineTensor(PingResource), new(1.75f,1.890625f,1.90625f,1.828125f));
            var swapped = Apply(Compose);
            RequireTranslucent(swapped.Applied && swapped.Revision == revision + 1, "Candidate swap: " + string.Join(", ", swapped.Diagnostics));
            VerifyPing(session.ReadPipelineTensor(PingResource), new(0,1.125f,1.25f,.625f));
            Reclaimed("replaced-warm", swapped.Application!.PreviousTeardown!);
            session.Dispose();
            Reclaimed("session", session.Resources());

            var skeleton = AuthorShaderComposition.Create(shaders, paths, fallback, skeletonPost, dataTextures:null, configureTargets:r =>
            {
                var target = r.GlslTarget("targetImage", TargetWidth, TargetHeight);
                r.Compute("coordinates", coords, target);
            });
            using (var renderer = ForwardRenderer.CreatePipeline(skeleton.Forward, TargetSettings, skeleton.Pipeline))
            {
                var image = renderer.CapturePipeline(DataScene(null).ToForwardFrameInput());
                VerifyTargetTexels(renderer.ReadPipelineTensor(TargetResource), null, renderer.ReadPipelineTensor("user-color-post"), null);
                PngCapture.Write(Path.Combine(output, "skeleton.png"), image.ColorRgba, 2 * TargetWidth, TargetHeight);
                renderer.Dispose();
                Reclaimed("skeleton", renderer.Resources());
            }

            File.WriteAllText(Path.Combine(output, "summary.json"), new JsonObject
            {
                ["device"]=device, ["width"]=TargetWidth, ["height"]=TargetHeight, ["componentsPerRead"]=TargetWidth*TargetHeight*4,
                ["irSchema"]=parsed.IrSchemaVersion, ["planSchema"]=39, ["pingInitial"]=VectorJson(TargetInitial),
                ["pingFrames"]=pingStates, ["reuse"]=reuse, ["rejections"]=rejections, ["teardowns"]=teardowns
            }.ToJsonString(new() { WriteIndented=true }));
            Console.WriteLine($"GLSL_TARGET_A2_OK texels={TargetWidth*TargetHeight} pingFrames={pingStates.Count} reuseSamples={reuse.Count} rejected={rejections.Count}");
            return 0;

            void Reclaimed(string owner, ForwardNativeResources stats)
            {
                A2Reclaimed(stats);
                RequireTranslucent(stats.Created == stats.Destroyed, owner + " leaked native objects");
                teardowns.Add((JsonNode)new JsonObject { ["owner"]=owner, ["created"]=stats.Created, ["destroyed"]=stats.Destroyed,
                    ["live"]=stats.Live, ["allocationBytes"]=stats.AllocationBytes });
            }
            void RecordReuse(ForwardRenderer renderer, long executions, long reuses)
            {
                var observation = renderer.InspectComputeReuse().Single();
                RequireTranslucent(observation.Executions == executions && observation.Reuses == reuses, "Compute reuse: " + observation);
                reuse.Add((JsonNode)new JsonObject { ["frame"]=reuse.Count+1, ["executions"]=executions, ["reuses"]=reuses, ["reason"]=observation.LastReason });
            }
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static JsonArray VectorJson(Vector4 value) => new(value.X, value.Y, value.Z, value.W);

    private static void VerifyPing(float[] pixels, Vector4 expected)
    {
        RequireTranslucent(pixels.Length == TargetWidth * TargetHeight * 4, "Ping target size");
        for (int i = 0; i < pixels.Length; i++) EqualData(pixels[i], expected[i % 4], "Ping component " + i);
    }

    private static void VerifyTargetTexels(float[] current, float[]? material, float[] post, float[]? chained)
    {
        for (int row = 0; row < TargetHeight; row++)
        for (int column = 0; column < TargetWidth; column++)
        {
            float x = column + .5f, y = row + .5f;
            var expected = new Vector4(x * .03125f, y * .0625f, TargetWidth * .125f - TargetHeight * .0625f,
                -.25f - (x + y) * .015625f);
            int offset = (row * TargetWidth + column) * 4, pixel = (row * 2 * TargetWidth + column) * 4;
            for (int channel = 0; channel < 4; channel++)
            {
                string label = $"({column},{row},{channel})";
                EqualData(current[offset+channel], expected[channel], "Target " + label);
                EqualData(post[pixel+channel], expected[channel], "Post " + label);
                if (chained is not null) EqualData(chained[offset+channel], expected[channel]+.125f, "Chained target/data " + label);
                if (material is not null)
                    EqualData(channel == 3 ? -material[pixel+TargetWidth*4] : material[pixel+channel], expected[channel], "Material " + label);
            }
        }
    }
}
