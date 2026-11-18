using System.Numerics;
using System.Text.Json.Nodes;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int DataWidth = 64, DataHeight = 32, DataOutputWidth = 128;
    private const string DataName = "waveData", ComputeData = "user-buffer-cache";
    private static readonly RenderPipelineSettings DataSettings = new(DataOutputWidth, DataHeight, DataOutputWidth, DataHeight);

    private static float[] DataPattern(int phase)
    {
        var values = new float[DataWidth * DataHeight * 4];
        for (int y = 0; y < DataHeight; y++)
        for (int x = 0; x < DataWidth; x++)
        {
            int i = (y * DataWidth + x) * 4;
            values[i] = .125f + .03125f * (x + phase);
            values[i + 1] = -.375f - .0625f * y - .125f * phase;
            values[i + 2] = 123456.75f + x * 4.25f + y * 11.5f + phase;
            values[i + 3] = (2 * x + y + phase + 1) * MathF.ScaleB(-1f, -24);
        }
        return values;
    }

    private static RenderShaderDefinition DataMaterial(RenderStorageBuffer texture, string? expression = null)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material);
        var g = b.Graph;
        var glsl = GlslInputs.Material(g, g.Constant(0f));
        glsl.BindResource(DataName, b.DataTexture(DataName, texture));
        string body = expression is not null ? "gl_FragColor=" + expression + ";" : """
            ivec2 size = textureSize(waveData,0);
            vec2 pos = vec2(fract(vUv.x*2.0),1.0-vUv.y)*vec2(size);
            vec4 t = texelFetch(waveData,ivec2(pos),0);
            float signs = (t.r<0.0?1.0:0.0)+(t.g<0.0?2.0:0.0)+(t.b<0.0?4.0:0.0)+(t.a<0.0?8.0:0.0);
            gl_FragColor = vUv.x<0.5 ? vec4(abs(t.rgb),1.0) : vec4(abs(t.a),signs,1.0,1.0);
            """;
        var rgba = glsl.CompileMaterial("uniform sampler2D waveData;\nvoid main(){\n" + body + "\n}", "data.frag.glsl");
        return b.BuildSurface("dataMaterial", GlslOutputs.Material(g, rgba));
    }

    private static ShaderExpr<ShaderFloat4> DataPost(ShaderGraphBuilder g, ShaderSampled2D sampler, bool linear)
    {
        var glsl = GlslInputs.Post(g);
        glsl.BindResource(DataName, sampler);
        return glsl.CompilePost(linear ? """
            uniform sampler2D waveData;
            void mainImage(out vec4 c,in vec2 p) {
                vec2 size=vec2(textureSize(waveData,0));
                vec2 pos=floor(vec2(fract(vUv.x*2.0),vUv.y)*size)+vec2(0.75,0.875);
                c=textureLod(waveData,pos/size,0.0);
            }
            """ : """
            uniform sampler2D waveData;
            void mainImage(out vec4 c,in vec2 p) {
                ivec2 size=textureSize(waveData,0);
                vec4 value=texelFetch(waveData,ivec2(vec2(fract(vUv.x*2.0),vUv.y)*vec2(size)),0);
                vec4 edge=texelFetch(waveData,ivec2(-600,900),0);
                c=vUv.x<0.5?value:vec4(vec2(size),edge.r,edge.g);
            }
            """, "data-post.glsl");
    }

    private static RenderSceneFrame DataScene(RenderShaderDefinition? material)
    {
        var eye = new Vector3(0, 0, 4);
        var projection = Matrix4x4.CreateOrthographic(2, 2, .25f, 32);
        projection.M22 = -projection.M22;
        var input = Input(new string('a', 64));
        var camera = ForwardCamera.Patch with
        {
            Eye = eye, Orthographic = true, Ambient = 0, LightIntensity = 0,
            ViewProjection = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * projection
        };
        return new RenderSceneBuilder().AddCamera("dataView", camera)
            .AddMesh(TranslucentQuad("dataQuad", 0, 2))
            .AddMaterial(input.Scene.Materials[0] with { Id = "data", ProgramBinding = material?.MaterialBinding("dataProgram") })
            .AddInstance("dataObject", "dataQuad", "data", Matrix4x4.Identity, 1, false)
            .BuildFrame(input.Binding, "dataView", shadowEnabled: false);
    }

    private static int GlslDataTextureProbe(string root, string shaders, string output)
    {
        Directory.CreateDirectory(output);
        try
        {
            var a = DataPattern(0);
            var b = DataPattern(7);
            var bad = (float[])b.Clone();
            bad[69] = float.NaN;
            bad[83] = float.PositiveInfinity;
            var paths = TranslucentPaths(shaders);
            string effectsPath = Path.Combine(shaders, "effects.comp.spv");
            var effects = new RenderPipelineShaderPaths(effectsPath);
            var fallback = MaterialShaderPackage.Load(Path.Combine(shaders, "material-default", "package.json"));
            using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker);
            var profile = new RenderTargetProfile("data-fields", 1, "windows", ["forward-v1"],
                requiredFeatures: [ColorPipelinePlan.ForwardMaterialFieldCapability]);
            RenderShaderDefinition? material = null;
            var cases = new List<string>();
            var rejected = new JsonObject();
            var resources = new JsonArray();
            const int byteCount = DataWidth * DataHeight * 16;

            RenderColor Compose(RenderAuthoringComposer c, float[] initial)
            {
                var texture = c.Resources.DataTexture(DataName, DataWidth, DataHeight, initial, TextureFilter.Linear, TextureAddress.Repeat);
                material = DataMaterial(texture);
                c.Material("dataProgram", material);
                var cached = c.Resources.StorageBuffer("cache", new(DataWidth, DataHeight));
                var compute = new RenderShaderBuilder(RenderShaderKind.Compute);
                var cg = compute.Graph;
                var coords = cg.Floor(cg.Multiply(cg.Input<ShaderFloat2>("uv"), cg.Constant(new Vector2(DataWidth, DataHeight))));
                c.Compute("compute-data", cached, compute.Build("copyData", cg.LoadBufferTexel(compute.DataTexture(DataName, texture), coords)),
                    RenderComputeUpdateMode.WhenInputsChange);
                var history = c.Resources.NumericHistory("previous-data", new RenderBufferExtent(DataWidth, DataHeight));
                c.Resources.StoreHistory(history, cached);
                var post = new RenderShaderBuilder(RenderShaderKind.Color);
                var g = post.Graph;
                var rgba = DataPost(g, post.DataTexture(DataName, texture), linear: false);
                return c.Color("data-post", c.Forward("dataForward", "dataScene", "dataView").Color,
                    post.Build("dataPost", GlslOutputs.Color(g, rgba)));
            }

            using var session = job.CreateSession(paths, DataSettings, effects);
            var initial = (float[])a.Clone();
            var built = job.Build(c => Compose(c, initial), profile, session.Capabilities);
            RequireTranslucent(built.Succeeded, "Compose: " + string.Join(", ", built.Diagnostics));
            var plan = built.RequirePlan();
            var library = built.MaterialPrograms!;
            var scene = DataScene(material);
            var frame = scene.ToForwardFrameInput();
            initial[0] = float.NaN;
            RequireTranslucent(plan.UsesDataTextures && plan.Inspect().All(p => p.Output != "user-buffer-" + DataName),
                "CPU texture unexpectedly has an authored GPU producer");
            var materialPackage = library.Programs["dataProgram"];
            var postPackage = plan.ShaderPackage("user-data-post");
            RequireTranslucent(materialPackage.Fragment.IrSchemaVersion == 44 && postPackage.Program.IrSchemaVersion == 44, "Missing IR schema 44");
            ExportTranslucentPackage(materialPackage, Path.Combine(output, "material"));
            var postFolder = Path.Combine(output, "post");
            Directory.CreateDirectory(postFolder);
            foreach (var file in postPackage.ExportFiles()) File.WriteAllBytes(Path.Combine(postFolder, file.Key), file.Value);
            string json = ColorPipelineJson.Write(plan);
            string jsonPath = Path.Combine(output, "data-plan.json");
            File.WriteAllText(jsonPath, json);
            RequireTranslucent(ColorPipelineJson.Write(ColorPipelineJson.Load(jsonPath)) == json, "Plan schema 38 round trip");
            byte[] saved = DevelopmentPipelinePackage.Create(fallback, null, DataSettings, paths, effectsPath, plan, library);
            var package = DevelopmentPipelinePackage.Load(saved);
            RequireTranslucent(package.ColorPipeline!.Composition!.Identity == plan.Composition!.Identity, "Composition identity after reload");
            var changed = job.Build(c => Compose(c, b), profile, session.Capabilities).RequirePlan();
            RequireTranslucent(changed.Composition!.Identity != plan.Composition.Identity, "Initial bytes must affect composition identity");
            cases.Add("schema-44-and-38-initial-content-identity");

            var renderer = package.CreateRenderer();
            long managedBytes;
            long createdDelta;
            long allocationDelta;
            int cookDelta;
            int compilerDelta;
            try
            {
                var first = renderer.CapturePipeline(frame);
                RequireTranslucent(first.Graph.Passes.All(p => !p.Id.Contains("upload", StringComparison.Ordinal)), "Upload introduced a GPU pass");
                File.WriteAllLines(Path.Combine(output, "passes.txt"), first.Graph.Passes.Select(p => p.Id));
                PngCapture.Write(Path.Combine(output, "initial.png"), first.ColorRgba, DataOutputWidth, DataHeight);
                VerifyData(renderer, a);
                RequireTranslucent(renderer.ReadPipelineTensor(ComputeData).SequenceEqual(a), "C# Compute first read");
                renderer.CapturePipeline(frame);
                var warm = renderer.InspectColorHistory().Single();
                var native = renderer.Resources();
                int cooks = cooker.CookCount, starts = cooker.CompilerStarts;
                // Game Tick runs on the product renderer owner before the next Draw.
                void Tick(float[] texels) => renderer.ReplaceDataTexture(DataName, texels);
                Tick(a);
                renderer.CapturePipeline(frame);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 16; i++) Tick(b);
                managedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
                var updated = renderer.CapturePipeline(frame);
                var after = renderer.Resources();
                VerifyData(renderer, b);
                createdDelta = after.Created - native.Created;
                allocationDelta = after.AllocationBytes - native.AllocationBytes;
                cookDelta = cooker.CookCount - cooks;
                compilerDelta = cooker.CompilerStarts - starts;
                RequireTranslucent(managedBytes == 0 && createdDelta == 0 && allocationDelta == 0 && cookDelta == 0 && compilerDelta == 0,
                    $"Warm replacements allocated or rebuilt: managed={managedBytes}, native={createdDelta}/{allocationDelta}, cook={cookDelta}/{compilerDelta}");
                RequireTranslucent(renderer.ReadPipelineTensor(ComputeData).SequenceEqual(b), "Retained Compute reused stale data");
                RequireTranslucent(renderer.InspectComputeReuse().Single().Executions == 3, "Compute reuse did not track CPU generations");
                var continued = renderer.InspectColorHistory().Single();
                RequireTranslucent(continued.Frames == warm.Frames + 2 && continued.Generation == warm.Generation, "Replacement reset History");
                PngCapture.Write(Path.Combine(output, "replacement.png"), updated.ColorRgba, DataOutputWidth, DataHeight);
                cases.Add("product-tick-next-frame-compute-and-history");

                void RejectUpdate(string label, string code, Action action, string message)
                {
                    try { action(); }
                    catch (RenderContractException error) when (error.Code == code && error.Message.Contains(message, StringComparison.Ordinal))
                    { rejected[label] = error.Message; return; }
                    throw new InvalidOperationException("Expected " + code + ": " + label);
                }
                RejectUpdate("NaN", "DATA_TEXTURE_NONFINITE", () => Tick(bad), "x=17, y=0, component=G");
                RejectUpdate("length", "DATA_TEXTURE_LENGTH", () => renderer.ReplaceDataTexture(DataName, b.AsSpan(0, b.Length-1)), "x=63, y=31, component=A");
                RejectUpdate("size", "DATA_TEXTURE_REPLACEMENT_LAYOUT", () => renderer.ReplaceDataTexture(DataName, b, width: 32), "TryApply");
                RejectUpdate("format", "DATA_TEXTURE_REPLACEMENT_LAYOUT", () => renderer.ReplaceDataTexture(DataName, b, format: RenderBufferFormat.R32Float), "TryApply");
                RejectUpdate("filter", "DATA_TEXTURE_REPLACEMENT_LAYOUT", () => renderer.ReplaceDataTexture(DataName, b, filter: TextureFilter.Nearest), "TryApply");
                RejectUpdate("address", "DATA_TEXTURE_REPLACEMENT_LAYOUT", () => renderer.ReplaceDataTexture(DataName, b, address: TextureAddress.Clamp), "TryApply");
                RejectUpdate("forward-gpu2", "MATERIAL_FIELD_FORWARD_GPU1_REQUIRED", () => renderer.ConfigureGpuFramesInFlight(2), "MATERIAL_FIELD_FORWARD_GPU1_REQUIRED");
                var unchanged = renderer.CapturePipeline(frame);
                VerifyData(renderer, b);
                RequireTranslucent(updated.ColorRgba.SequenceEqual(unchanged.ColorRgba), "Rejected updates changed the frame");
                RequireTranslucent(DevelopmentPipelinePackage.Create(fallback, null, DataSettings, paths, effectsPath, plan, library).SequenceEqual(saved),
                    "Runtime replacement changed saved initial values");
            }
            finally { renderer.Dispose(); }
            TrackReclaimed(renderer);

            var apply = job.TryApply(session, session.Revision, scene, "dataScene", DataSettings, effects, c => Compose(c, a), profile);
            RequireTranslucent(apply.Applied, "Initial candidate: " + string.Join(", ", apply.Diagnostics));
            var accepted = session.Capture(frame).ColorRgba;
            long revision = session.Revision;
            void RejectCandidate(string label, string code, Func<RenderAuthoringComposer, RenderColor> candidate)
            {
                var outcome = job.TryApply(session, revision, scene, "dataScene", DataSettings, effects, candidate, profile);
                RequireTranslucent(!outcome.Applied && outcome.Revision == revision && outcome.Diagnostics.Any(d => d.Code == code),
                    label + ": " + string.Join(", ", outcome.Diagnostics));
                RequireTranslucent(session.Capture(frame).ColorRgba.SequenceEqual(accepted), label + " changed the active frame");
                rejected[label] = code;
            }
            RejectCandidate("initial-nonfinite", "DATA_TEXTURE_NONFINITE", c => Compose(c, bad));
            RejectCandidate("initial-format", "DATA_TEXTURE_FORMAT", c => { c.Resources.DataTexture(DataName, 1, 1, [1, 2, 3, 4], format: RenderBufferFormat.R32Float); return c.Resources.SceneColor; });
            RejectCandidate("standard-extent", "RENDER_BUFFER_EXTENT", c => { c.Resources.DataTexture(DataName, 513, 1, []); return c.Resources.SceneColor; });
            RejectCandidate("write-to-texture", "DATA_TEXTURE_CPU_WRITER_REQUIRED", c =>
            {
                var texture = c.Resources.DataTexture(DataName, 1, 1, [1, 2, 3, 4]);
                c.Resources.Copy("bad", texture, texture);
                return c.Resources.SceneColor;
            });
            foreach (var expression in new[] { "texelFetch(waveData,ivec2(0),1)", "vec4(vec2(textureSize(waveData,1)),0.0,1.0)", "textureLod(waveData,vUv,1.0)" })
                RejectCandidate(expression, "SHADER_GLSL_SAMPLE_LOD0", c =>
                {
                    var texture = c.Resources.DataTexture(DataName, DataWidth, DataHeight, a);
                    _ = DataMaterial(texture, expression);
                    return c.Resources.SceneColor;
                });
            RejectCandidate("non-buffer-sampler", "SHADER_GLSL_TEXEL_SAMPLER", c =>
            {
                var g = new ShaderGraphBuilder();
                var glsl = GlslInputs.Post(g);
                _ = glsl.CompilePost("uniform sampler2D iChannel0;void mainImage(out vec4 c,in vec2 p){c=texelFetch(iChannel0,ivec2(0),0);}");
                return c.Resources.SceneColor;
            });
            RejectCandidate("field-program-capacity", "MATERIAL_FIELD_CAPACITY", c =>
            {
                var texture = c.Resources.DataTexture(DataName, 1, 1, [1, 2, 3, 4]);
                for(int i=0;i<5;i++)c.Resources.MaterialField("oneProgram","texture"+i,texture);
                return c.Forward("dataForward","dataScene","dataView").Color;
            });
            RejectCandidate("field-plan-capacity", "MATERIAL_FIELD_CAPACITY", c =>
            {
                var texture = c.Resources.DataTexture(DataName,1,1,[1,2,3,4]);
                for(int i=0;i<33;i++)c.Resources.MaterialField("program"+(i/4),"texture"+i,texture);
                return c.Forward("dataForward","dataScene","dataView").Color;
            });
            RejectCandidate("rgba8-size", "SHADER_GLSL_TEXEL_SAMPLER", c =>
            {
                var g = new ShaderGraphBuilder();
                var glsl = GlslInputs.Post(g);
                glsl.BindResource("image",g.Texture2D("image"));
                _ = glsl.CompilePost("uniform sampler2D image;void mainImage(out vec4 c,in vec2 p){c=vec4(vec2(textureSize(image,0)),0.0,1.0);}");
                return c.Resources.SceneColor;
            });
            session.Dispose();
            var closed = session.Resources();
            A2Reclaimed(closed);
            resources.Add(JsonNode.Parse("{\"created\":"+closed.Created+",\"destroyed\":"+closed.Destroyed+",\"live\":"+closed.Live+",\"allocationBytes\":"+closed.AllocationBytes+"}"));

            var pg = new ShaderGraphBuilder();
            var postRgba = DataPost(pg, pg.StorageBuffer(DataName), linear: true);
            var linearPackage = cooker.Cook(pg.Build("skeletonData", GlslOutputs.Color(pg, postRgba)), RenderShaderKind.Color).Package;
            var skeleton = AuthorShaderComposition.Create(shaders, paths, fallback, linearPackage,
                new Dictionary<string,RenderDataTextureSource> { [DataName] = new(DataWidth, DataHeight, a, TextureFilter.Linear, TextureAddress.Repeat) });
            var linear = ForwardRenderer.CreatePipeline(skeleton.Forward, DataSettings, skeleton.Pipeline);
            double maxError = 0, maxAllowance = 0;
            try
            {
                var image = linear.CapturePipeline(DataScene(null).ToForwardFrameInput());
                var pixels = linear.ReadPipelineTensor("user-color-post");
                (maxError,maxAllowance) = VerifyBilinear(pixels,a);
                PngCapture.Write(Path.Combine(output, "linear-skeleton.png"), image.ColorRgba, DataOutputWidth, DataHeight);
            }
            finally { linear.Dispose(); }
            TrackReclaimed(linear);
            cases.Add("skeleton-linear-repeat");
            var nearestComposition = AuthorShaderComposition.Create(shaders, paths, fallback, linearPackage,
                new Dictionary<string,RenderDataTextureSource> { [DataName] = new(DataWidth, DataHeight, a, TextureFilter.Nearest, TextureAddress.Clamp) });
            var nearest = ForwardRenderer.CreatePipeline(nearestComposition.Forward, DataSettings, nearestComposition.Pipeline);
            try
            {
                nearest.CapturePipeline(DataScene(null).ToForwardFrameInput());
                var pixels = nearest.ReadPipelineTensor("user-color-post");
                for(int y=0;y<DataHeight;y++)
                    RequireTranslucent(pixels.AsSpan(y*DataOutputWidth*4,DataWidth*4).SequenceEqual(a.AsSpan(y*DataWidth*4,DataWidth*4)),
                        "Nearest clamp differs from the CPU texel");
            }
            finally { nearest.Dispose(); }
            TrackReclaimed(nearest);
            cases.Add("skeleton-nearest-clamp");

            var largeBuilder = new ColorPipelineBuilder();
            var largeValues = new float[512*512*4];
            largeValues[0] = -.12345678f;
            largeValues[^1] = 4.7683716e-7f;
            largeBuilder.DataTexture("standard-limit",512,512,largeValues);
            var largePlan = largeBuilder.Build(largeBuilder.ToneMap("finish",largeBuilder.SceneColor));
            byte[] largeArchive = DevelopmentPipelinePackage.Create(fallback,null,DataSettings,paths,effectsPath,largePlan);
            var restoredLarge = DevelopmentPipelinePackage.Load(largeArchive).ColorPipeline!;
            RequireTranslucent(restoredLarge.Buffers.Single().DataTexture!.Initial.AsSpan().SequenceEqual(largeValues),"4 MiB data payload did not roundtrip");
            cases.Add("standard-512x512-split-payload");
            File.WriteAllText(Path.Combine(output, "summary.json"), new JsonObject
            {
                ["width"] = DataWidth, ["height"] = DataHeight, ["texels"] = DataWidth*DataHeight, ["uploadBytes"] = byteCount,
                ["materialBitExactComponents"] = a.Length, ["postBitExactComponents"] = a.Length,
                ["nearestComponents"] = a.Length, ["standardTextureArchiveBytes"] = largeArchive.Length,
                ["bilinearComponents"] = DataWidth*DataHeight*4, ["bilinearMaxError"] = maxError, ["bilinearMaxAllowance"] = maxAllowance,
                ["managedBytesFor16Replacements"] = managedBytes, ["warmCreatedDelta"] = createdDelta, ["warmAllocationDelta"] = allocationDelta,
                ["cookDelta"] = cookDelta, ["compilerDelta"] = compilerDelta,
                ["cases"] = new JsonArray(cases.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray()), ["rejections"] = rejected, ["teardown"] = resources,
                ["device"] = renderer.DeviceInfo.Name
            }.ToJsonString(new(){WriteIndented=true}));
            Console.WriteLine($"DATA_TEXTURE_A1_OK texels={DataWidth*DataHeight} bilinearMax={maxError:R} addedManaged={managedBytes} addedNative={createdDelta}/{allocationDelta} rejected={rejected.Count}");
            return 0;

            void TrackReclaimed(ForwardRenderer owner)
            {
                var released = owner.Resources();
                A2Reclaimed(released);
                RequireTranslucent(released.Created == released.Destroyed, "Native resources did not balance");
                resources.Add(JsonNode.Parse("{\"created\":"+released.Created+",\"destroyed\":"+released.Destroyed+",\"live\":"+released.Live+",\"allocationBytes\":"+released.AllocationBytes+"}"));
            }
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void VerifyData(ForwardRenderer renderer, float[] reference)
    {
        var material = renderer.ReadPipelineTensor("extracted");
        var post = renderer.ReadPipelineTensor("user-color-data-post");
        for (int y = 0; y < DataHeight; y++)
        for (int x = 0; x < DataWidth; x++)
        {
            int src = (y*DataWidth+x)*4, dst = (y*DataOutputWidth+x)*4;
            int signs = (int)material[dst+DataWidth*4+1];
            for (int channel=0; channel<4; channel++)
            {
                float magnitude = material[channel == 3 ? dst+DataWidth*4 : dst+channel];
                float decoded = (signs & (1<<channel)) != 0 ? -magnitude : magnitude;
                EqualData(decoded,reference[src+channel],$"material {x},{y},{channel}");
                EqualData(post[dst+channel],reference[src+channel],$"post {x},{y},{channel}");
            }
            int edge = (DataHeight-1)*DataWidth*4, metadata=dst+DataWidth*4;
            EqualData(post[metadata],DataWidth,"textureSize width");
            EqualData(post[metadata+1],DataHeight,"textureSize height");
            EqualData(post[metadata+2],reference[edge],"clamped x/y R");
            EqualData(post[metadata+3],reference[edge+1],"clamped x/y G");
        }
    }

    private static void EqualData(float actual, float expected, string label)
        => RequireTranslucent(BitConverter.SingleToInt32Bits(actual) == BitConverter.SingleToInt32Bits(expected),
            $"{label}: {actual:R} vs {expected:R}");

    private static (double MaxError,double MaxAllowance) VerifyBilinear(float[] readback,float[] data)
    {
        double maxError=0, maxAllowance=0;
        // Coordinates and weights are binary exact. Three bilinear lerps each require at most
        // three binary32 roundings, each bounded by unit roundoff times the maximum tap magnitude.
        const double unitRoundoff = 1d / (1 << 24);
        for(int y=0;y<DataHeight;y++)
        for(int x=0;x<DataWidth;x++)
        for(int ch=0;ch<4;ch++)
        {
            double Tap(int dx,int dy)=>data[(((y+dy)%DataHeight)*DataWidth+(x+dx)%DataWidth)*4+ch];
            double a=Tap(0,0),b=Tap(1,0),c=Tap(0,1),d=Tap(1,1);
            double expected=(a*.75+b*.25)*.625+(c*.75+d*.25)*.375;
            double allowance=9*unitRoundoff*Math.Max(Math.Max(Math.Abs(a),Math.Abs(b)),Math.Max(Math.Abs(c),Math.Abs(d)));
            double error=Math.Abs(readback[(y*DataOutputWidth+x)*4+ch]-expected);
            RequireTranslucent(error<=allowance,$"bilinear {x},{y},{ch}: error={error:R}, allowance={allowance:R}");
            maxError=Math.Max(maxError,error);
            maxAllowance=Math.Max(maxAllowance,allowance);
        }
        return (maxError,maxAllowance);
    }

    private static int GlslDataTextureOldReader(string ir, string plan)
    {
        try { _=ShaderProgram.ParseJson(File.ReadAllText(ir)); throw new InvalidOperationException("Old reader accepted schema 44"); }
        catch (ShaderBuildException error) when (error.Diagnostic.Code=="SHADER_SCHEMA_UNSUPPORTED") { Console.WriteLine(error.Diagnostic.Code); }
        try { _=ColorPipelineJson.Load(plan); throw new InvalidOperationException("Old reader accepted plan schema 38"); }
        catch (RenderContractException error) when (error.Code=="COLOR_PLAN_JSON_VERSION") { Console.WriteLine(error.Code); }
        return 0;
    }
}
