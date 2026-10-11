using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.AuthoringProbe;

/// <summary>Focused CoreCLR/Vulkan smoke for the typed common Scene example, not a whole-root or all-target suite.</summary>
internal static class WindowsSceneProbe
{
    public static int Run(Dictionary<string, string> options)
    {
        string output = Path.GetFullPath(options["--output"]); Directory.CreateDirectory(output);
        var checks = new List<(string Name, bool Passed)>();
        var pixels = new List<(string Name, int X, int Y, byte[] Actual, byte[] Expected, int MaximumError)>();
        var walls = new List<double>(); var gpu = new List<double>(); var teardowns = new List<ForwardNativeResources>();
        string? failure = null, adapter = null, sceneSha256 = null, materialKey = null; long peakBytes = 0; int cookCount = 0, compilerStarts = 0;
        void Check(string name, bool passed) { checks.Add((name, passed)); if (!passed) throw new InvalidOperationException(name); }
        try
        {
            var document = RenderSceneDocumentJson.Load(options["--scene-json"]); sceneSha256 = document.Sha256;
            var direct = Showcase.CommonRendering.SceneRecipe.Build().ToForwardScene(); var restored = document.ToForwardScene();
            var binding = Showcase.CommonRendering.SceneRecipe.Binding();
            var baselineFrame = new ForwardFrameInput(binding, direct, "Desktop", false, false, []);
            var restoredFrame = baselineFrame with { Scene = restored };
            string shaders = Path.GetFullPath(options["--shaders"]);
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            var material = cooker.CookMaterial(MaterialShaderAuthoring.Fragment(), MaterialShaderAuthoring.Vertex()).Package;
            materialKey = material.Manifest.CacheKey; cookCount = cooker.CookCount; compilerStarts = cooker.CompilerStarts;
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json")) { MaterialPackage = material };
            var builder = new ColorPipelineBuilder(); var color = builder.Build(builder.ToneMap("scene-tone", builder.SceneColor));
            var settings = new RenderPipelineSettings(121, 81, 121, 81);
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = color };
            using var renderer = new ForwardRenderer(paths, settings, effects);
            try
            {
                adapter = renderer.DeviceInfo.Name;
                var baseline = renderer.CapturePipeline(baselineFrame); var capture = renderer.CapturePipeline(restoredFrame);
                Check("windows-direct-csharp-and-restored-scene-rgba-exact", baseline.ColorRgba.SequenceEqual(capture.ColorRgba));
                Check("windows-two-default-material-textures-execute", restored.Materials.Length == 2 && restored.Instances.Length == 2 && restored.Materials.Any(m => m.BaseTexture?.Filter == TextureFilter.Linear) && restored.Materials.Any(m => m.BaseTexture?.Filter == TextureFilter.Nearest));
                Check("windows-texture-reference-profile", restored.Camera.ViewProjection == Matrix4x4.Identity && restored.Camera.Orthographic && restored.Camera.Ambient == 1 && restored.Camera.LightIntensity == 0 && restored.Camera.Exposure == 1);
                PixelReference("nearest-quarter", capture.ColorRgba, restored, TextureFilter.Nearest, new(.25f, .25f), settings, pixels);
                PixelReference("nearest-three-quarter", capture.ColorRgba, restored, TextureFilter.Nearest, new(.75f, .75f), settings, pixels);
                PixelReference("linear-npot-quarter", capture.ColorRgba, restored, TextureFilter.Linear, new(.25f, .25f), settings, pixels);
                PixelReference("linear-npot-three-quarter", capture.ColorRgba, restored, TextureFilter.Linear, new(.75f, .75f), settings, pixels);
                Check("windows-independent-texture-linear-color-oracle", pixels.All(p => p.MaximumError <= 2));
                // An affine minification fixture activates the NPOT texture's published lower mip.
                int linearInstance = Array.FindIndex(restored.Instances, i => restored.Materials[i.MaterialIndex].BaseTexture?.Filter == TextureFilter.Linear);
                var minifiedInstances = restored.Instances.ToArray(); minifiedInstances[linearInstance] = minifiedInstances[linearInstance] with { World = Matrix4x4.CreateScale(.05f, .07f, 1) * Matrix4x4.CreateTranslation(.55f, -.12f, .35f) };
                var minified = restored with { Instances = minifiedInstances }; var mipCapture = renderer.CapturePipeline(restoredFrame with { Scene = minified });
                PixelReference("linear-npot-minified-mip", mipCapture.ColorRgba, minified, TextureFilter.Linear, new(.5f, .5f), settings, pixels);
                Check("windows-explicit-generated-mips-used", restored.Materials.Any(m => m.BaseTexture is { MipCount: > 1 }) && pixels[^1].MaximumError <= 2);
                Check("windows-restored-after-mip-fixture-exact", renderer.CapturePipeline(restoredFrame).ColorRgba.SequenceEqual(capture.ColorRgba));
                File.WriteAllBytes(Path.Combine(output, "capture.rgba"), capture.ColorRgba);
                File.WriteAllBytes(Path.Combine(output, "capture-minified.rgba"), mipCapture.ColorRgba);
                renderer.DrawPipeline(restoredFrame); Check("windows-normal-draw-readback-zero", renderer.LastReadbackObservation()?.HostMappedBytes == 0);
                var before = renderer.Resources(); var invalidInstances = restored.Instances.ToArray(); invalidInstances[0] = invalidInstances[0] with { World = default };
                bool rejected = false; try { renderer.DrawPipeline(restoredFrame with { Scene = restored with { Instances = invalidInstances } }); } catch (RenderContractException error) { rejected = error.Code == "INSTANCE_INVALID"; }
                var after = renderer.Resources();
                Check("windows-invalid-scene-before-native-mutation", rejected && before.Live == after.Live && before.AllocationBytes == after.AllocationBytes && before.SubmittedSerial == after.SubmittedSerial);
                Check("windows-invalid-scene-keeps-accepted-render", renderer.CapturePipeline(restoredFrame).ColorRgba.SequenceEqual(capture.ColorRgba));
                for (int i = 0; i < 4; i++) renderer.DrawPipeline(restoredFrame);
                for (int i = 0; i < 12; i++)
                {
                    long start = Stopwatch.GetTimestamp(); var measured = renderer.CapturePipeline(restoredFrame); walls.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    var timings = measured.PassTimings.Where(p => p.PassId is not ("readback-pass" or "host-pass")).ToArray();
                    if (timings.Length > 0 && timings.All(p => p.GpuMilliseconds is not null)) gpu.Add(timings.Sum(p => p.GpuMilliseconds!.Value));
                    peakBytes = Math.Max(peakBytes, renderer.Resources().PeakAllocationBytes);
                }
                renderer.DrawPipeline(restoredFrame); Check("windows-normal-draw-after-diagnostics-readback-zero", renderer.LastReadbackObservation()?.HostMappedBytes == 0);
            }
            finally { renderer.Dispose(); teardowns.Add(renderer.Resources()); }
            Check("windows-scene-all-native-resources-reclaimed", teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0 && t.Created == t.Destroyed));
        }
        catch (Exception error) { failure = error.ToString(); }
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", failure is null ? "passed" : "failed"); writer.WriteString("failure", failure);
            writer.WriteString("adapter", adapter); writer.WriteNumber("processId", Environment.ProcessId); writer.WriteString("sceneSha256", sceneSha256); writer.WriteString("materialCacheKey", materialKey);
            writer.WriteNumber("cookCount", cookCount); writer.WriteNumber("materialCompilerInvocations", compilerStarts); writer.WriteNumber("width", 121); writer.WriteNumber("height", 81);
            writer.WriteStartArray("checks"); foreach (var c in checks) { writer.WriteStartObject(); writer.WriteString("name", c.Name); writer.WriteBoolean("passed", c.Passed); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteStartArray("texturePixels"); foreach (var p in pixels) { writer.WriteStartObject(); writer.WriteString("name", p.Name); writer.WriteNumber("x", p.X); writer.WriteNumber("y", p.Y); Bytes(writer, "actual", p.Actual); Bytes(writer, "expected", p.Expected); writer.WriteNumber("maximumByteError", p.MaximumError); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteStartObject("measurement"); writer.WriteNumber("warmFrames", 4); writer.WriteNumber("measuredFrames", walls.Count);
            writer.WriteStartArray("captureWallMilliseconds"); foreach (double v in walls) writer.WriteNumberValue(v); writer.WriteEndArray();
            writer.WriteStartArray("gpuStageMilliseconds"); foreach (double v in gpu) writer.WriteNumberValue(v); writer.WriteEndArray();
            if (walls.Count > 0) { writer.WriteNumber("captureWallMedianMilliseconds", Percentile(walls, .5)); writer.WriteNumber("captureWallP95Milliseconds", Percentile(walls, .95)); }
            if (gpu.Count > 0) { writer.WriteNumber("gpuStageMedianMilliseconds", Percentile(gpu, .5)); writer.WriteNumber("gpuStageP95Milliseconds", Percentile(gpu, .95)); }
            writer.WriteNumber("nativePeakAllocationBytes", peakBytes); writer.WriteString("scope", "Short 121x81 diagnostic capture. GPU stage sum excludes diagnostic copy/host, Present and compositor; wall includes synchronous capture/map. Not a 60 FPS or whole-scene quality claim."); writer.WriteEndObject();
            writer.WriteStartArray("teardowns"); foreach (var t in teardowns) { writer.WriteStartObject(); writer.WriteNumber("created", t.Created); writer.WriteNumber("destroyed", t.Destroyed); writer.WriteNumber("live", t.Live); writer.WriteNumber("allocationBytes", t.AllocationBytes); writer.WriteBoolean("poisoned", t.Poisoned); writer.WriteEndObject(); } writer.WriteEndArray();
            writer.WriteString("scope", "CoreCLR Vulkan default unbound hardware-sRGB Material Package and the exact typed common Scene example. Source C# vs JSON-restored Scene pixel equality, explicit-Lod CPU texture oracle, normal readback zero and teardown. No generated Geometry/History plan rerun, NativeAOT GPU, SDK, other targets or whole-root acceptance."); writer.WriteEndObject();
        }
        File.WriteAllBytes(Path.Combine(output, "report.json"), stream.ToArray()); Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray())); return failure is null ? 0 : 1;
    }

    private static void PixelReference(string name, byte[] image, ForwardScene scene, TextureFilter filter, Vector2 selectedUv, RenderPipelineSettings settings,
        List<(string Name, int X, int Y, byte[] Actual, byte[] Expected, int MaximumError)> result)
    {
        var instance = scene.Instances.First(i => scene.Materials[i.MaterialIndex].BaseTexture?.Filter == filter); var material = scene.Materials[instance.MaterialIndex]; var texture = material.BaseTexture!;
        var selected = Vector4.Transform(new Vector4(selectedUv.X - .5f, selectedUv.Y - .5f, 0, 1), instance.World * scene.Camera.ViewProjection);
        int x = (int)MathF.Floor((selected.X / selected.W + 1) * .5f * settings.RenderWidth), y = (int)MathF.Floor((selected.Y / selected.W + 1) * .5f * settings.RenderHeight);
        if (x < 0 || x >= settings.RenderWidth || y < 0 || y >= settings.RenderHeight) throw new InvalidOperationException("WINDOWS_SCENE_ORACLE_OUTSIDE");
        Matrix4x4.Invert(instance.World, out var inverse); var ndc = new Vector4((x + .5f) * 2 / settings.RenderWidth - 1, (y + .5f) * 2 / settings.RenderHeight - 1, instance.World.M43, 1);
        var local = Vector4.Transform(ndc, inverse); var uv = new Vector2(local.X + .5f, local.Y + .5f);
        if (uv.X <= 0 || uv.X >= 1 || uv.Y <= 0 || uv.Y >= 1) throw new InvalidOperationException("WINDOWS_SCENE_ORACLE_OUTSIDE");
        float derivativeX = 2 * texture.Width / (settings.RenderWidth * MathF.Abs(instance.World.M11)); float derivativeY = 2 * texture.Height / (settings.RenderHeight * MathF.Abs(instance.World.M22));
        float lod = Math.Clamp(MathF.Log2(MathF.Max(derivativeX, derivativeY)), 0, texture.MipCount - 1); var sampled = texture.Sample(uv, lod) * material.BaseColorLinear;
        sampled *= scene.Camera.Ambient * scene.Camera.Exposure; sampled.W = 1;
        var tone = RenderPipelineReference.ToneColor([sampled.X, sampled.Y, sampled.Z, 1], 1, 1, settings); var expected = RenderPipelineReference.ToRgba8(tone, 1, 1); var actual = image.AsSpan((y * settings.RenderWidth + x) * 4, 4).ToArray();
        result.Add((name, x, y, actual, expected, actual.Zip(expected).Max(p => Math.Abs(p.First - p.Second))));
    }
    private static void Bytes(Utf8JsonWriter writer, string name, byte[] values) { writer.WriteStartArray(name); foreach (byte value in values) writer.WriteNumberValue(value); writer.WriteEndArray(); }
    private static double Percentile(List<double> values, double q) { var sorted = values.Order().ToArray(); return sorted[(int)Math.Floor((sorted.Length - 1) * q)]; }
}
