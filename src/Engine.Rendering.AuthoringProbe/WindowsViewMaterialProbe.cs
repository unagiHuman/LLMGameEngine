using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Showcase.CommonRendering;

namespace Engine.Rendering.AuthoringProbe;

/// <summary>Focused CoreCLR/Vulkan execution of one common Material/View/Depth source recipe. No whole-root or other-target acceptance.</summary>
internal static class WindowsViewMaterialProbe
{
    public static int Run(Dictionary<string, string> options)
    {
        string output = Path.GetFullPath(options["--output"]); Directory.CreateDirectory(output);
        var checks = new List<(string Name, bool Passed)>(); var observations = new List<PixelObservation>();
        var walls = new List<double>(); var gpu = new List<double>(); var teardowns = new List<ForwardNativeResources>();
        string? failure = null, adapter = null, sceneHash = null, planHash = null, sourceSceneHash = null, sourcePlanHash = null, materialKey = null;
        long peakBytes = 0; int cookCount = 0, cacheHits = 0, compilerStarts = 0; double maximumViewError = 0, maximumFieldError = 0;
        void Check(string name, bool passed) { checks.Add((name, passed)); if (!passed) throw new InvalidOperationException(name); }
        try
        {
            var source = ViewMaterialRecipe.BuildScene(); var document = RenderSceneDocumentJson.Load(options["--scene-json"]);
            var authored = ViewMaterialRecipe.BuildPlan();
            var declaration = options.TryGetValue("--plan-json", out var planPath) ? RenderAuthoringPlanJson.Load(planPath) : RenderAuthoringPlanJson.Parse(authored.CanonicalJson);
            sceneHash = document.Sha256; planHash = declaration.Sha256;
            sourceSceneHash = source.Sha256; sourcePlanHash = authored.Sha256;
            File.WriteAllText(Path.Combine(output, "original-source-scene.json"), source.CanonicalJson);
            File.WriteAllText(Path.Combine(output, "original-source-plan.json"), authored.CanonicalJson);
            Check("windows-material-source-csharp-and-json-intent-match", source.CanonicalJson == document.CanonicalJson && authored.CanonicalJson == declaration.CanonicalJson);
            Check("windows-material-view-source-target-precheck", document.Check(declaration, "windows").CanExecute);
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            var build = new RenderAuthoringJob(cooker).Build(declaration);
            if (!build.Succeeded) throw new InvalidOperationException(string.Join(';', build.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            Check("windows-common-material-plan-cook-library-returned", build.MaterialPrograms is not null && build.MaterialPrograms.Programs.Count == 1 && build.RequirePlan().UsesMaterialFields);
            var defaultMaterial = cooker.CookMaterial(MaterialShaderAuthoring.Fragment(), MaterialShaderAuthoring.Vertex()).Package;
            materialKey = build.MaterialPrograms!.Package(ViewMaterialRecipe.ProgramId).Manifest.CacheKey;
            cookCount = cooker.CookCount; cacheHits = cooker.CacheHits; compilerStarts = cooker.CompilerStarts;
            string shaders = Path.GetFullPath(options["--shaders"]);
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
                Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"))
                { MaterialPackage = defaultMaterial, MaterialPrograms = build.MaterialPrograms };
            var settings = new RenderPipelineSettings(121, 81, 121, 81);
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = build.RequirePlan() };
            var original = new ForwardFrameInput(ViewMaterialRecipe.Binding(), source.ToForwardScene(), "Desktop", false, false, []);
            var input = original with { Scene = document.ToForwardScene() };
            using var renderer = new ForwardRenderer(paths, settings, effects);
            try
            {
                adapter = renderer.DeviceInfo.Name;
                var originalCapture = renderer.CapturePipeline(original); var capture = renderer.CapturePipeline(input);
                Check("windows-material-csharp-versus-json-rgba-exact", originalCapture.ColorRgba.SequenceEqual(capture.ColorRgba));
                var fields = renderer.InspectMaterialFields(); var field = fields.Single(); var program = renderer.InspectMaterialPrograms().Single();
                Check("windows-material-retained-owner-and-program-bindings", field.ProgramId == ViewMaterialRecipe.ProgramId && field.SampleName == "illumination"
                    && field.ResourceId == ViewMaterialRecipe.FieldResource && field.Width == 4 && field.Height == 3 && field.Buffer != 0 && field.LogicalBytes == 192
                    && program.Textures.Length == 2 && program.Uniforms.Single().Name == "tint" && program.Uniforms.Single().Value.SequenceEqual(new[] { ViewMaterialRecipe.Tint.X, ViewMaterialRecipe.Tint.Y, ViewMaterialRecipe.Tint.Z }));
                int fieldIndex = Array.FindIndex(capture.Graph.Passes, p => p.Id == "user-material-field-update"); int rasterIndex = Array.FindIndex(capture.Graph.Passes, p => p.Id == "forward-pass");
                Check("windows-material-field-before-raster-with-fragment-dependency", fieldIndex >= 0 && rasterIndex > fieldIndex
                    && capture.Graph.Passes[rasterIndex].Accesses.Any(a => a.ResourceId == ViewMaterialRecipe.FieldResource && a.Access == "fragment-read")
                    && capture.ExecutedBarriers.Any(b => b.BufferHandle == field.Buffer && b.Plan.NextAccess == "fragment-read"));
                maximumFieldError = FieldError(renderer.ReadPipelineTensor(ViewMaterialRecipe.FieldResource), ViewMaterialRecipe.FieldStrength);
                Check("windows-material-field-numeric-value-independent-oracle", maximumFieldError <= 2e-5);

                // Actual native depth is read independently. Explicit View Compute buffers and implicit Color tensors retain separate observations.
                var full = renderer.CapturePipelineDevelopment(input);
                var world = renderer.ReadPipelineTensor(ViewMaterialRecipe.WorldResource); var projection = renderer.ReadPipelineTensor(ViewMaterialRecipe.ProjectionResource);
                var implicitWorld = renderer.ReadPipelineTensor(ViewMaterialRecipe.ImplicitWorldResource); var depths = renderer.ReadPipelineTensor(ViewMaterialRecipe.ViewDepthsResource);
                maximumViewError = ViewError(input.Scene.Camera, full.Depth, world, projection, implicitWorld, depths, settings);
                Check("windows-current-view-depth-diagnostics-versus-native-depth", maximumViewError <= 2e-4 && world.Concat(projection).Concat(implicitWorld).Concat(depths).All(float.IsFinite));
                WriteFloats(Path.Combine(output, "native-depth.f32"), full.Depth); WriteFloats(Path.Combine(output, "view-world.f32"), world);
                WriteFloats(Path.Combine(output, "view-projection.f32"), projection); WriteFloats(Path.Combine(output, "view-implicit-world.f32"), implicitWorld); WriteFloats(Path.Combine(output, "view-depths.f32"), depths);
                var hdr = renderer.ReadPipelineTensor("extracted");
                PixelReference("custom-near-quarter", full.ColorRgba, hdr, full.Depth, input.Scene, new(.25f, .25f), ViewMaterialRecipe.FieldStrength, ViewMaterialRecipe.Tint, settings, observations);
                PixelReference("custom-far-quarter", full.ColorRgba, hdr, full.Depth, input.Scene, new(.75f, .75f), ViewMaterialRecipe.FieldStrength, ViewMaterialRecipe.Tint, settings, observations);
                Check("windows-material-independent-emission-and-depth-fog-oracle", observations.All(p => p.MaximumByteError <= 2 && p.MaximumHdrError <= .002));
                File.WriteAllBytes(Path.Combine(output, "capture.rgba"), capture.ColorRgba); WriteFloats(Path.Combine(output, "extracted.f32"), hdr);

                renderer.DrawPipeline(input); Check("windows-material-normal-draw-readback-zero", renderer.LastReadbackObservation()?.HostMappedBytes == 0);
                var beforeUpdate = renderer.Resources(); int beforeCooks = cooker.CookCount; int beforeCompilers = cooker.CompilerStarts;
                renderer.SetColorUniforms("user-material-field-update", new Dictionary<string, float[]> { ["fieldStrength"] = [.8f] });
                var fieldUpdated = renderer.CapturePipeline(input); var afterUpdate = renderer.Resources(); var updatedField = renderer.InspectMaterialFields().Single();
                Check("windows-field-strength-update-without-cook-or-allocation", cooker.CookCount == beforeCooks && cooker.CompilerStarts == beforeCompilers
                    && beforeUpdate.Created == afterUpdate.Created && updatedField.Buffer == field.Buffer && !fieldUpdated.ColorRgba.SequenceEqual(capture.ColorRgba)
                    && FieldError(renderer.ReadPipelineTensor(ViewMaterialRecipe.FieldResource), .8f) <= 2e-5);
                hdr = renderer.ReadPipelineTensor("extracted");
                PixelReference("custom-field-strength-edited", fieldUpdated.ColorRgba, hdr, full.Depth, input.Scene, new(.25f, .25f), .8f, ViewMaterialRecipe.Tint, settings, observations);
                Check("windows-edited-field-emission-oracle", observations[^1].MaximumByteError <= 2 && observations[^1].MaximumHdrError <= .002);
                var tintEdited = input.Scene with { Materials = input.Scene.Materials.ToArray() }; int materialIndex = Array.FindIndex(tintEdited.Materials, m => m.Id == "linear");
                var tint = new Vector3(.5f, .6f, .7f); var acceptedBinding = tintEdited.Materials[materialIndex].ProgramBinding!;
                tintEdited.Materials[materialIndex] = tintEdited.Materials[materialIndex] with { ProgramBinding = acceptedBinding.WithUniforms(new Dictionary<string, float[]> { ["tint"] = [tint.X, tint.Y, tint.Z] }) };
                long beforeTintCreated = renderer.Resources().Created; var tintCapture = renderer.CapturePipeline(input with { Scene = tintEdited }); hdr = renderer.ReadPipelineTensor("extracted");
                PixelReference("custom-tint-edited", tintCapture.ColorRgba, hdr, full.Depth, tintEdited, new(.25f, .25f), .8f, tint, settings, observations);
                Check("windows-material-uniform-value-edit-without-cook-or-resource-change", renderer.Resources().Created == beforeTintCreated && cooker.CookCount == beforeCooks
                    && renderer.InspectMaterialPrograms().Single().UniformBuffer == program.UniformBuffer && observations[^1].MaximumByteError <= 2 && observations[^1].MaximumHdrError <= .002);
                renderer.SetColorUniforms("user-material-field-update", new Dictionary<string, float[]> { ["fieldStrength"] = [ViewMaterialRecipe.FieldStrength] });
                Check("windows-material-values-restored-exact", renderer.CapturePipeline(input).ColorRgba.SequenceEqual(capture.ColorRgba));

                var invalid = input.Scene with { Materials = input.Scene.Materials.ToArray() };
                invalid.Materials[materialIndex] = invalid.Materials[materialIndex] with { ProgramBinding = acceptedBinding.WithFields(new Dictionary<string, RenderMaterialFieldBinding> { ["illumination"] = new("foreign-field", 4, 3) }) };
                var before = renderer.Resources(); bool fieldRejected = RejectDraw(renderer, input with { Scene = invalid }, "MATERIAL_FIELD_DECLARATION_MISMATCH"); var after = renderer.Resources();
                Check("windows-invalid-material-field-before-native-mutation", fieldRejected && Stable(before, after));
                Check("windows-invalid-material-field-keeps-accepted-render", renderer.CapturePipeline(input).ColorRgba.SequenceEqual(capture.ColorRgba));
                var invalidCamera = input.Scene with { Camera = input.Scene.Camera with { ViewProjection = new Matrix4x4() } };
                before = renderer.Resources(); bool cameraRejected = RejectDraw(renderer, input with { Scene = invalidCamera }, "COLOR_VIEW_CAMERA"); after = renderer.Resources();
                Check("windows-invalid-view-camera-before-native-mutation", cameraRejected && Stable(before, after));
                Check("windows-invalid-view-camera-keeps-accepted-render", renderer.CapturePipeline(input).ColorRgba.SequenceEqual(capture.ColorRgba));
                for (int i = 0; i < 4; i++) renderer.DrawPipeline(input);
                for (int i = 0; i < 12; i++)
                {
                    long start = Stopwatch.GetTimestamp(); var measured = renderer.CapturePipeline(input); walls.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    var timings = measured.PassTimings.Where(p => p.PassId is not ("readback-pass" or "host-pass" or "diagnostic-copy-pass")).ToArray();
                    if (timings.Length != 0 && timings.All(p => p.GpuMilliseconds is not null)) gpu.Add(timings.Sum(p => p.GpuMilliseconds!.Value));
                    peakBytes = Math.Max(peakBytes, renderer.Resources().PeakAllocationBytes);
                }
                renderer.DrawPipeline(input); Check("windows-material-final-normal-draw-readback-zero", renderer.LastReadbackObservation()?.HostMappedBytes == 0);
            }
            finally { renderer.Dispose(); teardowns.Add(renderer.Resources()); }
            Check("windows-view-material-all-native-resources-reclaimed", teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0 && t.Created == t.Destroyed));
        }
        catch (Exception error) { failure = error.ToString(); }
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure);
            writer.WriteString("adapter", adapter); writer.WriteNumber("processId", Environment.ProcessId); writer.WriteString("sceneSha256", sceneHash); writer.WriteString("planSha256", planHash);
            writer.WriteString("sourceSceneHash", sourceSceneHash); writer.WriteString("sourcePlanHash", sourcePlanHash); writer.WriteString("materialCacheKey", materialKey);
            writer.WriteNumber("cookCount", cookCount); writer.WriteNumber("cacheHits", cacheHits); writer.WriteNumber("compilerStarts", compilerStarts); writer.WriteNumber("width", 121); writer.WriteNumber("height", 81);
            writer.WriteNumber("maximumViewAbsoluteError", maximumViewError); writer.WriteNumber("maximumFieldAbsoluteError", maximumFieldError);
            writer.WriteStartArray("checks"); foreach (var c in checks) { writer.WriteStartObject(); writer.WriteString("name", c.Name); writer.WriteBoolean("passed", c.Passed); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteStartArray("materialPixels"); foreach (var p in observations)
            { writer.WriteStartObject(); writer.WriteString("name", p.Name); writer.WriteNumber("x", p.X); writer.WriteNumber("y", p.Y); Numbers(writer, "actual", p.Actual.Select(v => (float)v)); Numbers(writer, "expected", p.Expected.Select(v => (float)v)); Numbers(writer, "hdrActual", p.HdrActual); Numbers(writer, "hdrExpected", p.HdrExpected); writer.WriteNumber("maximumByteError", p.MaximumByteError); writer.WriteNumber("maximumHdrAbsoluteError", p.MaximumHdrError); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteStartObject("measurement"); writer.WriteNumber("warmFrames", 4); writer.WriteNumber("measuredFrames", walls.Count);
            Numbers(writer, "captureWallMilliseconds", walls); Numbers(writer, "gpuStageMilliseconds", gpu);
            if (walls.Count > 0) { writer.WriteNumber("captureWallMedianMilliseconds", Percentile(walls, .5)); writer.WriteNumber("captureWallP95Milliseconds", Percentile(walls, .95)); }
            if (gpu.Count > 0) { writer.WriteNumber("gpuStageMedianMilliseconds", Percentile(gpu, .5)); writer.WriteNumber("gpuStageP95Milliseconds", Percentile(gpu, .95)); }
            writer.WriteNumber("nativePeakAllocationBytes", peakBytes); writer.WriteString("scope", "Short 121x81 diagnostic capture; GPU stage sum excludes readback/diagnostic-copy/host, Present and compositor. Wall includes capture/map. No 1080p performance or stable 60 FPS claim."); writer.WriteEndObject();
            writer.WriteStartArray("teardowns"); foreach (var t in teardowns) { writer.WriteStartObject(); writer.WriteNumber("created", t.Created); writer.WriteNumber("destroyed", t.Destroyed); writer.WriteNumber("live", t.Live); writer.WriteNumber("allocationBytes", t.AllocationBytes); writer.WriteBoolean("poisoned", t.Poisoned); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteString("scope", "CoreCLR/Vulkan identity-Vertex opaque Material with named Srgb/Data Texture2D, user Uniform and current retained RGBA32F field; explicit current View and Depth post diagnostics. CPU texture oracle HDR tolerance .002 allows hardware sRGB decode precision; byte tolerance 2. No SDK, NativeAOT GPU, other target or whole-root acceptance."); writer.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), stream.ToArray()); Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray())); return failure is null ? 0 : 1;
    }

    private sealed record PixelObservation(string Name, int X, int Y, byte[] Actual, byte[] Expected, float[] HdrActual, float[] HdrExpected, int MaximumByteError, double MaximumHdrError);
    private static void PixelReference(string name, byte[] image, float[] hdr, float[] depth, ForwardScene scene, Vector2 selectedUv, float strength, Vector3 tint, RenderPipelineSettings settings, List<PixelObservation> result)
    {
        var instance = scene.Instances.Single(i => scene.Materials[i.MaterialIndex].Id == "linear"); var binding = scene.Materials[instance.MaterialIndex].ProgramBinding!;
        var point = Vector4.Transform(new Vector4(selectedUv.X - .5f, selectedUv.Y - .5f, 0, 1), instance.World * scene.Camera.ViewProjection);
        int x = (int)MathF.Floor((point.X / point.W + 1) * .5f * settings.RenderWidth), y = (int)MathF.Floor((point.Y / point.W + 1) * .5f * settings.RenderHeight), pixel = y * settings.RenderWidth + x;
        if (x < 0 || x >= settings.RenderWidth || y < 0 || y >= settings.RenderHeight) throw new InvalidOperationException("WINDOWS_MATERIAL_ORACLE_OUTSIDE");
        Matrix4x4.Invert(instance.World, out var inverse); var world = RenderViewInputs.Create(scene.Camera).Sample(new((x + .5f) / settings.RenderWidth, (y + .5f) / settings.RenderHeight), depth[pixel]);
        var local = Vector3.Transform(world.WorldPosition, inverse); var uv = new Vector2(local.X + .5f, local.Y + .5f);
        if (!world.SurfaceValid || uv.X <= 0 || uv.X >= 1 || uv.Y <= 0 || uv.Y >= 1) throw new InvalidOperationException("WINDOWS_MATERIAL_ORACLE_OUTSIDE");
        var albedo = binding.Textures["albedo"].Sample(uv, 0); float gain = binding.Textures["gainMap"].Sample(uv, 0).X;
        var emission = new Vector3(albedo.X, albedo.Y, albedo.Z) * tint + ViewMaterialRecipe.FieldColor * strength * gain; emission *= scene.Camera.Exposure;
        float factor = ViewMaterialRecipe.DisplayFactor(depth[pixel]); var mapped = RenderPipelineReference.ToneColor([emission.X * factor, emission.Y * factor, emission.Z * factor, factor], 1, 1, settings);
        var expected = RenderPipelineReference.ToRgba8(mapped, 1, 1); var actual = image.AsSpan(pixel * 4, 4).ToArray(); var hdrActual = hdr.AsSpan(pixel * 4, 3).ToArray(); float[] hdrExpected = [emission.X, emission.Y, emission.Z];
        result.Add(new(name, x, y, actual, expected, hdrActual, hdrExpected, actual.Zip(expected).Max(v => Math.Abs(v.First - v.Second)), hdrActual.Zip(hdrExpected).Max(v => Math.Abs(v.First - v.Second))));
    }
    private static double FieldError(float[] values, float strength)
    {
        if (values.Length != 4 * 3 * 4) return double.PositiveInfinity; var expected = ViewMaterialRecipe.FieldColor * strength; double maximum = 0;
        for (int i = 0; i < values.Length; i += 4) maximum = Math.Max(maximum, Maximum(values.AsSpan(i, 4), [expected.X, expected.Y, expected.Z, 1])); return maximum;
    }
    private static double ViewError(ForwardCamera camera, float[] depth, float[] world, float[] projection, float[] implicitWorld, float[] depths, RenderPipelineSettings settings)
    {
        int count = settings.RenderWidth * settings.RenderHeight;
        if (depth.Length != count || new[] { world, projection, implicitWorld, depths }.Any(a => a.Length != count * 4)) return double.PositiveInfinity;
        var view = RenderViewInputs.Create(camera); double maximum = 0;
        for (int y = 0; y < settings.RenderHeight; y++) for (int x = 0; x < settings.RenderWidth; x++)
        {
            int i = y * settings.RenderWidth + x; var uv = new Vector2((x + .5f) / settings.RenderWidth, (y + .5f) / settings.RenderHeight); var sample = view.Sample(uv, depth[i]);
            var projected = view.ProjectWithDepth(sample.WorldPosition); float[] expectedWorld = [sample.WorldPosition.X, sample.WorldPosition.Y, sample.WorldPosition.Z, sample.ViewDepth];
            float[] expectedProjection = sample.SurfaceValid && projected.Valid ? [projected.Uv.X, projected.Uv.Y, projected.DeviceDepth, 1] : [0, 0, 0, 0];
            float[] expectedDepths = sample.SurfaceValid ? [sample.ViewDepth, projected.ViewDepth, projected.DeviceDepth, 1] : [0, 0, 0, 0];
            maximum = Math.Max(maximum, Math.Max(Maximum(world.AsSpan(i * 4, 4), expectedWorld), Math.Max(Maximum(implicitWorld.AsSpan(i * 4, 4), expectedWorld),
                Math.Max(Maximum(projection.AsSpan(i * 4, 4), expectedProjection), Maximum(depths.AsSpan(i * 4, 4), expectedDepths)))));
        }
        return maximum;
    }
    private static double Maximum(ReadOnlySpan<float> actual, ReadOnlySpan<float> expected) { double value = 0; for (int i = 0; i < actual.Length; i++) { if (!float.IsFinite(actual[i])) return double.PositiveInfinity; value = Math.Max(value, Math.Abs(actual[i] - expected[i])); } return value; }
    private static bool RejectDraw(ForwardRenderer renderer, ForwardFrameInput input, string prefix) { try { renderer.DrawPipeline(input); return false; } catch (RenderContractException error) { return error.Code.StartsWith(prefix, StringComparison.Ordinal); } }
    private static bool Stable(ForwardNativeResources before, ForwardNativeResources after) => before.Created == after.Created && before.Live == after.Live && before.AllocationBytes == after.AllocationBytes && before.SubmittedSerial == after.SubmittedSerial;
    private static void WriteFloats(string path, float[] values) { byte[] bytes = new byte[values.Length * 4]; for (int i = 0; i < values.Length; i++) System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4, 4), BitConverter.SingleToInt32Bits(values[i])); File.WriteAllBytes(path, bytes); }
    private static void Numbers(Utf8JsonWriter writer, string name, IEnumerable<float> values) { writer.WriteStartArray(name); foreach (float value in values) writer.WriteNumberValue(value); writer.WriteEndArray(); }
    private static void Numbers(Utf8JsonWriter writer, string name, IEnumerable<double> values) { writer.WriteStartArray(name); foreach (double value in values) writer.WriteNumberValue(value); writer.WriteEndArray(); }
    private static double Percentile(List<double> values, double q) { var sorted = values.Order().ToArray(); return sorted[(int)Math.Floor((sorted.Length - 1) * q)]; }
}
