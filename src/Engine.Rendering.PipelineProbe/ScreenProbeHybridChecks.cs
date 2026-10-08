using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int HybridWidth = 256, HybridHeight = 144;
    private const uint HybridMirrorId = 0x80010001;
    private static readonly string[] HybridModes = ["probe", "screen-only", "hard", "confidence"];
    private sealed class HybridDefinitions
    {
        public RenderShaderDefinition Composite = null!;
        public RenderShaderParameter<ShaderFloat> Mode = null!;
    }
    private sealed class HybridViewMetric
    {
        public int Camera, MirrorPixels, ScreenHits, ConfidenceZeroHits, ConfidenceFadeHits;
        public int ReferenceQueries, VisibleHits, OffscreenHits, HiddenHits, PhysicalMisses, FalseScreenHits;
        public double WeightMean, MaximumBlendError, MaximumOtherSurfaceChange;
        public Dictionary<string, double> MeanReferenceError = new(StringComparer.Ordinal);
        public Dictionary<string, int> ReferenceCounts = new(StringComparer.Ordinal);
    }
    private static ForwardCamera HybridCamera(int camera)
    {
        var eye = camera == 0 ? new Vector3(0, 2.4f, 5.2f) : new Vector3(3.5f, 2f, 3.8f);
        var p = Matrix4x4.CreatePerspectiveFieldOfView(camera == 0 ? 1.05f : .85f, 16f / 9, .1f, 20);
        p.M22 = -p.M22;
        return ForwardCamera.Patch with { Eye = eye, Orthographic = false, LightIntensity = 0, Ambient = 0,
            ViewProjection = Matrix4x4.CreateLookAt(eye, new(0, .6f, -.8f), Vector3.UnitY) * p };
    }
    private static RenderShaderDefinition HybridSurface(bool mirror)
    {
        var b = new RenderShaderBuilder(RenderShaderKind.Material); var s = b.MaterialSurface();
        return b.BuildSurface(mirror ? "hybridMirror" : "hybridRoom", s with
        {
            Emission = mirror ? b.Graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor) : b.Uniform("radiance", Vector3.Zero, ShaderSemantic.LinearColor).Expression
        });
    }
    private static RenderSceneFrame HybridScene(string hash, int camera, bool bindings = true)
    {
        var input = Input(hash); var b = new RenderSceneBuilder();
        b.AddMesh(ForwardGeometry.Quad("panel", 0)); b.AddMesh(ForwardGeometry.Ground()); b.AddMesh(ForwardGeometry.Cube());
        var material = input.Scene.Materials[0];
        b.AddMaterial(material with { Id = "mirror", BaseColorLinear = Vector4.One, Metallic = 1, Roughness = .1f,
            ProgramBinding = bindings ? HybridSurface(true).MaterialBinding("mirror") : new MaterialProgramBinding("mirror") });
        foreach (var pair in new (string Id, Vector3 Rgb)[] { ("wall", new(.18f, .2f, .24f)),
            ("red", new(2.5f, .07f, .02f)), ("blue", new(.02f, .15f, 3f)), ("gold", new(1.4f, .65f, .08f)) })
        {
            var values = new Dictionary<string, float[]> { ["radiance"] = [pair.Rgb.X, pair.Rgb.Y, pair.Rgb.Z] };
            b.AddMaterial(material with { Id = pair.Id, BaseColorLinear = new(Vector3.Min(pair.Rgb, Vector3.One), 1), Metallic = 0, Roughness = .85f,
                ProgramBinding = bindings ? HybridSurface(false).MaterialBinding("room").WithUniforms(values) : new MaterialProgramBinding("room", values) });
        }
        b.AddInstance("floor", "ground", "mirror", Matrix4x4.Identity, HybridMirrorId, false);
        b.AddInstance("back", "panel", "wall", Matrix4x4.CreateScale(6, 3.4f, 1) * Matrix4x4.CreateTranslation(0, 1.7f, -3), 2, false);
        b.AddInstance("left", "panel", "wall", Matrix4x4.CreateScale(6, 3.4f, 1) * Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(-3, 1.7f, 0), 3, false);
        b.AddInstance("right", "panel", "wall", Matrix4x4.CreateScale(6, 3.4f, 1) * Matrix4x4.CreateRotationY(-MathF.PI / 2) * Matrix4x4.CreateTranslation(3, 1.7f, 0), 4, false);
        b.AddInstance("redPanel", "panel", "red", Matrix4x4.CreateScale(1.25f, 1.4f, 1) * Matrix4x4.CreateTranslation(-1.5f, 1.7f, -2.85f), 5, false);
        b.AddInstance("bluePanel", "panel", "blue", Matrix4x4.CreateScale(1.2f, 1.2f, 1) * Matrix4x4.CreateTranslation(1.7f, 1.85f, -2.85f), 6, false);
        b.AddInstance("pillar", "cube", "wall", Matrix4x4.CreateScale(.6f, 1.8f, .6f) * Matrix4x4.CreateTranslation(.5f, .9f, -1.2f), 7, false);
        b.AddInstance("slanted", "cube", "wall", Matrix4x4.CreateScale(.12f, 1.5f, 1.6f) * Matrix4x4.CreateRotationY(.55f) * Matrix4x4.CreateTranslation(-.8f, .75f, -.7f), 8, false);
        b.AddInstance("goldBox", "cube", "gold", Matrix4x4.CreateScale(.75f, 1.1f, .75f) * Matrix4x4.CreateTranslation(2, .55f, 1), 9, false);
        return b.AddCamera("view", HybridCamera(camera)).BuildFrame(input.Binding, "view", shadowEnabled: false);
    }
    private static ShaderScreenReflection HybridTrace(RenderShaderBuilder b, IRenderScreenOutputs scene)
        => ScreenSpaceReflectionQuality.TraceRefined(b.Graph, b.Color("source", scene.Color, TextureFilter.Nearest),
            b.Depth("depth", scene.Depth), b.NormalBuffer("normal", scene.Normal), b.RoughnessBuffer("rough", scene.Roughness),
            b.Graph.Constant(8f), b.Graph.Constant(.12f), b.Graph.Constant(.55f), 16, 4);
    private static RenderColor HybridCompose(RenderAuthoringComposer c, StaticSpecularProbe? probe, HybridDefinitions definitions, bool invalidWeight = false)
    {
        c.Material("mirror", HybridSurface(true)); c.Material("room", HybridSurface(false));
        var l = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard); var g = l.Graph;
        var reflection = probe is null ? g.Constant(Vector3.Zero, ShaderSemantic.LinearColor)
            : MaterialSpecularProbe.Radiance(l, l.Surface, [probe]);
        g.RegisterNative(new("hybridLightingMirror", ShaderValueType.Bool, ShaderSemantic.None,
            [new("identity", ShaderValueType.Float2), new("coverage", ShaderValueType.Float)],
            "identity.x==1.0&&identity.y==32769.0&&coverage>0.5", [ShaderStage.Compute], []));
        reflection = g.Select(g.Call<ShaderBool>("hybridLightingMirror", null,
            ShaderValue.From(l.Pixel.Identity), ShaderValue.From(l.Pixel.Coverage)), reflection, g.Constant(Vector3.Zero, ShaderSemantic.LinearColor));
        // The example's metal floor is explicitly reflection-only. Other surfaces have authored emission.
        var source = c.Deferred("geometry", "world", "view", l.BuildRadiance("hybridLighting", reflection), 64L * 1024 * 1024);
        c.Resources.StorageBudget(64L * 1024 * 1024);
        var raw = c.Resources.StorageBuffer("hybrid-ssr", RenderBufferExtent.Render);
        var s = new RenderShaderBuilder(RenderShaderKind.Compute); var ssr = HybridTrace(s, source);
        s.Graph.RegisterNative(new("hybridScreenRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("rgb", ShaderValueType.Float3, ShaderSemantic.LinearColor), new("confidence", ShaderValueType.Float)],
            "float4(rgb,confidence)", [ShaderStage.Compute], []));
        c.Compute("hybrid-ssr", raw, s.Build("hybridScreen", s.Graph.Call<ShaderFloat4>("hybridScreenRecord", null,
            ShaderValue.From(ssr.Radiance), ShaderValue.From(ssr.Confidence))));
        var hit = c.Resources.StorageBuffer("hybrid-hit", RenderBufferExtent.Render);
        var h = new RenderShaderBuilder(RenderShaderKind.Compute); var ht = HybridTrace(h, source);
        h.Graph.RegisterNative(new("hybridHitRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("distance", ShaderValueType.Float), new("hit", ShaderValueType.Bool)],
            "float4(uv,distance,hit?1.0:0.0)", [ShaderStage.Compute], []));
        c.Compute("hybrid-hit", hit, h.Build("hybridHit", h.Graph.Call<ShaderFloat4>("hybridHitRecord", null,
            ShaderValue.From(ht.HitUv), ShaderValue.From(ht.HitDistance), ShaderValue.From(ht.Hit))));
        var surface = c.Resources.StorageBuffer("hybrid-surface", RenderBufferExtent.Render);
        var d = new RenderShaderBuilder(RenderShaderKind.Compute); var duv = d.Graph.Input<ShaderFloat2>("uv");
        var ids = RenderMotionShader.SurfaceIdentity(d.Graph, d.Motion("identity", source.Motion), duv);
        var depth = d.Graph.SampleDepth(d.Depth("depth", source.Depth), duv);
        d.Graph.RegisterNative(new("hybridSurfaceRecord", ShaderValueType.Float4, ShaderSemantic.None,
            [new("depth", ShaderValueType.Float), new("id", ShaderValueType.Float4)], "float4(depth,id.x,id.y,id.w)", [ShaderStage.Compute], []));
        c.Compute("hybrid-surface", surface, d.Build("hybridSurface", d.Graph.Call<ShaderFloat4>("hybridSurfaceRecord", null,
            ShaderValue.From(depth), ShaderValue.From(ids))));
        var b = new RenderShaderBuilder(); var q = b.Graph; var uv = q.Input<ShaderFloat2>("uv");
        var original = q.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var record = q.Sample(b.Buffer("screen", raw, TextureFilter.Nearest), uv, q.Constant(0f));
        var hitRecord = q.Sample(b.Buffer("hit", hit, TextureFilter.Nearest), uv, q.Constant(0f));
        var id = RenderMotionShader.SurfaceIdentity(q, b.Motion("identity", source.Motion), uv);
        var deviceDepth = q.SampleDepth(b.Depth("depth", source.Depth), uv);
        q.RegisterNative(new("hybridIsMirror", ShaderValueType.Bool, ShaderSemantic.None,
            [new("id", ShaderValueType.Float4), new("depth", ShaderValueType.Float)],
            "id.x==1.0&&id.y==32769.0&&id.w==1.0&&depth>=0.0&&depth<1.0", [ShaderStage.Compute], []));
        q.RegisterNative(new("hybridHitFlag", ShaderValueType.Bool, ShaderSemantic.None,
            [new("record", ShaderValueType.Float4)], "record.w>0.5", [ShaderStage.Compute], []));
        q.RegisterNative(new("hybridMode", ShaderValueType.Bool, ShaderSemantic.None,
            [new("mode", ShaderValueType.Float), new("expected", ShaderValueType.Float)],
            "mode==expected", [ShaderStage.Compute], []));
        q.RegisterNative(new("hybridAlpha", ShaderValueType.Float, ShaderSemantic.None,
            [new("record", ShaderValueType.Float4)], "record.w", [ShaderStage.Compute], []));
        q.RegisterNative(new("hybridSceneAlpha", ShaderValueType.Float, ShaderSemantic.None,
            [new("color", ShaderValueType.Float4, ShaderSemantic.LinearColor)], "color.w", [ShaderStage.Compute], []));
        var mask = q.Call<ShaderBool>("hybridIsMirror", null, ShaderValue.From(id), ShaderValue.From(deviceDepth));
        var normal = q.Select(mask, q.SampleNormal(b.NormalBuffer("normal", source.Normal), uv), q.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal));
        var position = RenderViewShader.Reconstruct(q, RenderViewShader.TexelUv(q, uv), q.Select(mask, deviceDepth, q.Constant(0f))).WorldPosition;
        var view = q.Scale(RenderViewShader.IncidentDirection(q, position), q.Constant(-1f));
        var response = ScreenReflectionComposition.SpecularWeight(q, new(q.Constant(Vector4.One, ShaderSemantic.LinearColor),
            q.Constant(1f), q.Constant(.1f), q.Constant(Vector3.Zero, ShaderSemantic.LinearColor), normal), view);
        var screen = new ShaderScreenReflection(q.Rgb(record), q.Call<ShaderBool>("hybridHitFlag", null, ShaderValue.From(hitRecord)),
            q.Call<ShaderFloat>("hybridAlpha", null, ShaderValue.From(record)), q.Constant(Vector2.Zero), q.Constant(0f));
        var mode = b.Uniform("mode", 3f);
        ShaderExpr<ShaderBool> Is(float value) => q.Call<ShaderBool>("hybridMode", null, ShaderValue.From(mode.Expression), ShaderValue.From(q.Constant(value)));
        var fallback = q.Select(Is(1), q.Constant(Vector3.Zero, ShaderSemantic.LinearColor), q.Rgb(original));
        var requested = q.Select(Is(0), q.Constant(0f), q.Select(Is(3), screen.Confidence, q.Constant(1f)));
        if (invalidWeight) requested = q.Divide(q.Constant(0f), b.Uniform("invalidDivisor", 0f).Expression);
        var blend = ScreenReflectionComposition.BlendShaded(q, screen, q.Multiply(screen.Radiance, response), fallback, requested);
        definitions.Composite = b.Build("hybridComposite", q.Compose(q.Select(mask, blend.Radiance, q.Rgb(original)),
            q.Call<ShaderFloat>("hybridSceneAlpha", null, ShaderValue.From(original))));
        definitions.Mode = mode;
        return c.Color("hybrid-composite", source.Color, definitions.Composite);
    }
    private static int ScreenProbeHybridRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        if (options.Count != 3) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath)); report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        var metrics = new List<HybridViewMetric>(); double postGpuMs = 0, drawWallMs = 0; int timingFrames = 0, gpuFrames = 0; long peakBytes = 0; int ownedBytes = 0;
        try
        {
            Check("hybrid-catalog-budget", System.Text.Encoding.UTF8.GetByteCount(ShaderCommands.AuthoringCatalogJson()) < 32768 && RenderingAuthoringCatalog.Get("screen-space.effects").PublicApi.Contains("ScreenReflectionComposition.SpecularWeight/BlendShaded"), "Public discovery fits the unchanged 32KiB contract: " + System.Text.Encoding.UTF8.GetByteCount(ShaderCommands.AuthoringCatalogJson()));
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook")); var job = new RenderAuthoringJob(cooker);
            string shaders = options["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
                Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var settings = new RenderPipelineSettings(HybridWidth, HybridHeight, HybridWidth, HybridHeight);
            byte[] sourceBytes; var source = HybridScene(report.BuildHash, 0);
            var captureSettings = new RenderPipelineSettings(32, 32, 32, 32);
            using (var captureSession = job.CreateSession(paths, captureSettings, effects))
            {
                var definitions = new HybridDefinitions(); var applied = job.TryApply(captureSession, captureSession.Revision, source, "world", captureSettings, effects,
                    c => { c.Material("mirror", HybridSurface(true)); c.Material("room", HybridSurface(false)); return c.Forward("source", "world", "view").Color; }, RenderTargetProfile.WindowsLight);
                Check("hybrid-capture-source", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Same Room/mirror/objects; direct and emission source only.");
                if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
                sourceBytes = job.SaveCurrent(captureSession); report.Device = captureSession.DeviceInfo;
                captureSession.Dispose(); report.Teardowns.Add(captureSession.Resources());
            }
            var capturePackage = DevelopmentPipelinePackage.Load(sourceBytes);
            var optionsCapture = new StaticSpecularProbeCaptureOptions("room", new(0, 1.1f, -.1f), 100, 32, StaticDiffuseProbeSource.DirectAndEmissionOnly)
            { DiffuseSize = 3, SpecularSize = 8, Samples = 32, NearPlane = .05f, FarPlane = 20,
                BackgroundRadiance = new(.02f, .03f, .05f), ParallaxBox = new(new(-3, 0, -3), new(3, 3.4f, 3)) };
            var baked = new StaticSpecularProbeBakeJob().Bake(capturePackage, source.ToForwardFrameInput(), optionsCapture); report.Teardowns.Add(baked.Teardown);
            StaticSpecularProbeBakeJob.RequireCurrentSource(baked.Probe, capturePackage, source.ToForwardFrameInput(), optionsCapture);
            File.WriteAllBytes(Path.Combine(output, "room.spb"), StaticProbeAsset.Create(baked.Probe, optionsCapture).Save());
            Check("hybrid-single-same-scene-bake", baked.CapturedFaces == 6, "Room geometry is present in source and consumer; one static Probe Capture reused by every mode/View.");
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                var definitions = new HybridDefinitions(); var applied = job.TryApply(session, session.Revision, source, "world", settings, effects,
                    c => HybridCompose(c, baked.Probe, definitions), RenderTargetProfile.WindowsDeferred);
                Check("hybrid-public-apply", applied.Applied, applied.Diagnostics.FirstOrDefault() is { } diagnostic ? diagnostic.Code + ": " + diagnostic.Message : "Deferred Scene plus public SSR/response/replacement passes.");
                if (applied.Application?.PreviousTeardown is { } retired) report.Teardowns.Add(retired);
                foreach (int camera in new[] { 0, 1 })
                {
                    var frame = HybridScene(report.BuildHash, camera).ToForwardFrameInput(); var results = new Dictionary<string, float[]>();
                    float[] record = [], hit = [], surface = []; byte[] lastRgba = [];
                    for (int mode = 0; mode < HybridModes.Length; mode++)
                    {
                        var value = definitions.Composite.WithParameter(definitions.Mode, mode);
                        session.SetParameters(session.Revision, "hybrid-composite", value);
                        var captured = session.Capture(frame); var hdr = session.ReadPipelineTensor("user-color-hybrid-composite"); results.Add(HybridModes[mode], hdr);
                        if (captured.PassTimings.Length > 0 && captured.PassTimings.All(p => p.GpuMilliseconds is not null)) { postGpuMs += captured.PassTimings.Sum(p => p.GpuMilliseconds!.Value); gpuFrames++; }
                        PngCapture.Write(Path.Combine(output, HybridModes[mode] + "-c" + camera + ".png"), captured.ColorRgba, HybridWidth, HybridHeight);
                        if (mode == 3) { record = session.ReadPipelineTensor("user-buffer-hybrid-ssr"); hit = session.ReadPipelineTensor("user-buffer-hybrid-hit"); surface = session.ReadPipelineTensor("user-buffer-hybrid-surface"); lastRgba = captured.ColorRgba; }
                    }
                    File.WriteAllBytes(Path.Combine(output, "reflection-c" + camera + ".raw"), MemoryMarshal.AsBytes(record.AsSpan()).ToArray());
                    File.WriteAllBytes(Path.Combine(output, "hit-c" + camera + ".raw"), MemoryMarshal.AsBytes(hit.AsSpan()).ToArray());
                    File.WriteAllBytes(Path.Combine(output, "surface-c" + camera + ".raw"), MemoryMarshal.AsBytes(surface.AsSpan()).ToArray());
                    var metric = HybridMeasure(camera, frame.Scene, results, record, hit, surface); metrics.Add(metric);
                    Check("hybrid-replacement-contract-c" + camera, metric.MirrorPixels > 100 && metric.MaximumBlendError < .0003 && metric.MaximumOtherSurfaceChange == 0,
                        "Explicit response replacement; all other Surface HDR unchanged. max=" + metric.MaximumBlendError);
                    Check("hybrid-screen-fallback-c" + camera, metric.ScreenHits > 0 && metric.ScreenHits < metric.MirrorPixels,
                        "Real Scene contains SSR hits and Probe fallback: hits=" + metric.ScreenHits + "/" + metric.MirrorPixels);
                    _ = session.Draw(frame);
                    Check("hybrid-normal-readback-zero-c" + camera, session.LastReadbackObservation() is { Copies.Length: 0, HostMappedBytes: 0 }, "Normal display performs no image/diagnostic readback.");
                    if (camera == 0)
                    {
                        var bytes = job.SaveCurrent(session); ownedBytes = bytes.Length; File.WriteAllBytes(Path.Combine(output, "hybrid.dpv"), bytes);
                        using var cold = DevelopmentPipelinePackage.Load(bytes).CreateRenderer();
                        try
                        {
                            var restored = cold.CaptureComposition(HybridScene(report.BuildHash, camera, false), "world");
                            Check("hybrid-owned-cold", restored.ColorRgba.AsSpan().SequenceEqual(lastRgba), "One representative owned DPV restore, with no author/Cook/source Probe file.");
                        }
                        finally { cold.Dispose(); report.Teardowns.Add(cold.Resources()); }
                    }
                }
                var warmInput = HybridScene(report.BuildHash, 0).ToForwardFrameInput();
                for (int i = 0; i < 10; i++)
                {
                    var clock = Stopwatch.StartNew(); var draw = session.Draw(warmInput); clock.Stop();
                    if (i >= 2) { drawWallMs += clock.Elapsed.TotalMilliseconds; timingFrames++; }
                }
                peakBytes = session.Resources().PeakAllocationBytes;
                // One malformed replacement candidate must preserve the accepted renderer and pixels.
                var oldPixels = session.Capture(warmInput).ColorRgba; var oldRevision = session.Revision;
                var bad = job.TryApply(session, oldRevision, HybridScene(report.BuildHash, 0), "world", settings, effects,
                    c => HybridCompose(c, baked.Probe, new HybridDefinitions(), true), RenderTargetProfile.WindowsDeferred);
                Check("hybrid-failed-candidate-keeps-old", !bad.Applied && session.Revision == oldRevision && session.Capture(warmInput).ColorRgba.AsSpan().SequenceEqual(oldPixels),
                    "Nonfinite blend weight, including pixels with SSR miss, rejected before exchange; accepted pixels retained.");
                if (bad.Application?.CandidateTeardown is { } rejected) report.Teardowns.Add(rejected);
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("hybrid-resource-recovery", report.Teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0 && t.Created == t.Destroyed), "Every observed renderer released its GPU resources.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        HybridWriteSummary(output, report, metrics, ownedBytes, peakBytes, timingFrames, drawWallMs, gpuFrames, postGpuMs);
        Console.WriteLine(report.Status + " " + output); return report.Status == "passed" ? 0 : 1;
    }
    private static HybridViewMetric HybridMeasure(int camera, ForwardScene scene, Dictionary<string, float[]> images, float[] record, float[] hit, float[] surface)
    {
        var result = new HybridViewMetric { Camera = camera };
        var errorSums = HybridModes.ToDictionary(m => m, _ => 0.0); var count = 0;
        Matrix4x4.Invert(scene.Camera.ViewProjection, out var inverse);
        for (int y = 0; y < HybridHeight; y++) for (int x = 0; x < HybridWidth; x++)
        {
            int i = (y * HybridWidth + x) * 4;
            bool mirror = surface[i] < 1 && surface[i + 1] == 1 && surface[i + 2] == 32769 && surface[i + 3] == 1;
            if (!mirror) { foreach (string mode in HybridModes) for (int c = 0; c < 3; c++) result.MaximumOtherSurfaceChange = Math.Max(result.MaximumOtherSurfaceChange, Math.Abs(images[mode][i + c] - images["probe"][i + c])); continue; }
            result.MirrorPixels++; bool found = hit[i + 3] > .5f; float weight = found ? record[i + 3] : 0;
            if (found) { result.ScreenHits++; if (weight == 0) result.ConfidenceZeroHits++; if (weight > 0 && weight < .95f) result.ConfidenceFadeHits++; }
            result.WeightMean += weight;
            for (int c = 0; c < 3; c++)
            {
                var expected = images["probe"][i + c] * (1 - weight) + images["screen-only"][i + c] * weight;
                result.MaximumBlendError = Math.Max(result.MaximumBlendError, Math.Abs(images["confidence"][i + c] - expected));
            }
            // Fixed sparse ROI grid. Geometry labels never use SSR Hit as the ray oracle.
            if (x % 24 != 12 || y % 20 != 10) continue;
            var p = Vector4.Transform(new Vector4(2f * (x + .5f) / HybridWidth - 1, 2f * (y + .5f) / HybridHeight - 1, surface[i], 1), inverse);
            var position = new Vector3(p.X, p.Y, p.Z) / p.W;
            var incident = Vector3.Normalize(position - scene.Camera.Eye); var ray = Vector3.Reflect(incident, Vector3.UnitY);
            var actual = HybridTriangleHit(scene, position + Vector3.UnitY * .06f, ray, true);
            result.ReferenceQueries++;
            if (actual is null) { result.PhysicalMisses++; if (found) result.FalseScreenHits++; continue; }
            var target = actual.Value; var projected = Vector4.Transform(new Vector4(target.Position, 1), scene.Camera.ViewProjection);
            var uv = new Vector2(projected.X, projected.Y) / projected.W * .5f + new Vector2(.5f);
            bool inView = projected.W > 0 && projected.Z / projected.W is >= 0 and < 1 && uv.X is >= 0 and <= 1 && uv.Y is >= 0 and <= 1;
            var visible = HybridTriangleHit(scene, scene.Camera.Eye, Vector3.Normalize(target.Position - scene.Camera.Eye), false);
            bool seen = visible is not null && visible.Value.Id == target.Id && Vector3.Distance(visible.Value.Position, target.Position) < .04f;
            string category = !inView ? "offscreen" : !seen ? "hidden" : "visible";
            if (!inView) result.OffscreenHits++; else if (!seen) result.HiddenHits++; else result.VisibleHits++;
            var nv = Math.Clamp(Vector3.Dot(Vector3.UnitY, -incident), 0, 1); float rough = .1f;
            float a004 = MathF.Min((1 - rough) * (1 - rough), MathF.Pow(2, -9.28f * nv)) * (1 - rough) + .0425f - .0275f * rough;
            float response = MathF.Max(-1.04f * a004 + 1.04f - .572f * rough + 1.04f * a004 - .04f + .022f * rough, 0);
            var oracle = target.Color * response;
            foreach (string mode in HybridModes)
            {
                double error = (Math.Abs(images[mode][i] - oracle.X) + Math.Abs(images[mode][i + 1] - oracle.Y) + Math.Abs(images[mode][i + 2] - oracle.Z)) / 3;
                errorSums[mode] += error;
                string key = category + ":" + mode; result.MeanReferenceError[key] = result.MeanReferenceError.GetValueOrDefault(key) + error;
                result.ReferenceCounts[category] = result.ReferenceCounts.GetValueOrDefault(category) + (mode == "probe" ? 1 : 0);
            }
            count++;
        }
        result.WeightMean /= Math.Max(1, result.MirrorPixels);
        foreach (string key in result.MeanReferenceError.Keys.ToArray()) result.MeanReferenceError[key] /= result.ReferenceCounts[key.Split(':')[0]];
        foreach (string mode in HybridModes) result.MeanReferenceError["all-hits:" + mode] = errorSums[mode] / Math.Max(1, count);
        return result;
    }
    private readonly record struct HybridGeometryHit(Vector3 Position, Vector3 Color, uint Id, double Distance);
    private static HybridGeometryHit? HybridTriangleHit(ForwardScene scene, Vector3 position, Vector3 direction, bool ignoreMirror)
    {
        var origin = new VisibilityD3(position); var ray = new VisibilityD3(direction); HybridGeometryHit? closest = null;
        foreach (var instance in scene.Instances)
        {
            if (ignoreMirror && instance.ObjectId == HybridMirrorId) continue;
            var mesh = scene.Meshes[instance.MeshIndex];
            for (int i = 0; i < mesh.Indices.Length; i += 3)
            {
                var a = new VisibilityD3(Vector3.Transform(mesh.Vertices[mesh.Indices[i]].Position, instance.World));
                var b = new VisibilityD3(Vector3.Transform(mesh.Vertices[mesh.Indices[i + 1]].Position, instance.World));
                var c = new VisibilityD3(Vector3.Transform(mesh.Vertices[mesh.Indices[i + 2]].Position, instance.World));
                var e1 = b - a; var e2 = c - a; var p = ray.Cross(e2); double det = e1.Dot(p); if (Math.Abs(det) < 1e-10) continue;
                var t = origin - a; double u = t.Dot(p) / det; if (u < 0 || u > 1) continue;
                var q = t.Cross(e1); double v = ray.Dot(q) / det; if (v < 0 || u + v > 1) continue;
                double distance = e2.Dot(q) / det; if (distance < .001 || closest is not null && distance >= closest.Value.Distance) continue;
                var material = scene.Materials[instance.MaterialIndex];
                var values = material.ProgramBinding?.Uniforms.GetValueOrDefault("radiance");
                var color = values is null ? Vector3.Zero : new Vector3(values[0], values[1], values[2]);
                closest = new(position + direction * (float)distance, color, instance.ObjectId, distance);
            }
        }
        return closest;
    }
    private static void HybridWriteSummary(string output, PipelineReport report, List<HybridViewMetric> metrics, int bytes, long peak, int frames, double wall, int gpuFrames, double gpu)
    {
        using var stream = File.Create(Path.Combine(output, "summary.json")); using var w = new Utf8JsonWriter(stream, new() { Indented = true });
        w.WriteStartObject(); w.WriteString("status", report.Status); w.WriteString("runtime", report.Runtime);
        w.WriteString("scope", "One full Room with 9 instances and reflection-only metal floor; same-scene C32/Spec8 Probe; 2 Cameras/4 modes. No additive double reflection, general base/specular split, GGX screen filtering, Temporal,1080p or cross-runtime certification.");
        w.WriteNumber("width", HybridWidth); w.WriteNumber("height", HybridHeight); w.WriteNumber("ownedDpvBytes", bytes); w.WriteNumber("peakAllocationBytes", peak);
        w.WriteNumber("timingFrames", frames); w.WriteNumber("meanDrawWallMilliseconds", wall / Math.Max(1, frames)); w.WriteNumber("gpuCaptureFrames", gpuFrames); if (gpuFrames > 0) w.WriteNumber("meanCapturePassGpuMilliseconds", gpu / gpuFrames); else w.WriteNull("meanCapturePassGpuMilliseconds");
        w.WriteString("timingScope", "Small 256x144 normal Draw wall; separately measured Capture GPU pass sum includes readback and excludes Deferred source stages. Probe-only uses the same eager SSR graph, not a SSR-disabled performance baseline.");
        w.WriteStartArray("views"); foreach (var m in metrics)
        {
            w.WriteStartObject(); w.WriteNumber("camera", m.Camera); w.WriteNumber("mirrorPixels", m.MirrorPixels); w.WriteNumber("screenHits", m.ScreenHits);
            w.WriteNumber("confidenceZeroHits", m.ConfidenceZeroHits); w.WriteNumber("confidenceFadeHits", m.ConfidenceFadeHits); w.WriteNumber("meanScreenWeight", m.WeightMean);
            w.WriteNumber("referenceQueries", m.ReferenceQueries); w.WriteNumber("visibleHits", m.VisibleHits); w.WriteNumber("offscreenHits", m.OffscreenHits); w.WriteNumber("hiddenHits", m.HiddenHits);
            w.WriteNumber("physicalMisses", m.PhysicalMisses); w.WriteNumber("falseScreenHits", m.FalseScreenHits); w.WriteNumber("maximumBlendError", m.MaximumBlendError); w.WriteNumber("maximumOtherSurfaceChange", m.MaximumOtherSurfaceChange);
            w.WriteStartObject("meanReferenceError"); foreach (var e in m.MeanReferenceError) w.WriteNumber(e.Key, e.Value); w.WriteEndObject(); w.WriteEndObject();
        }
        w.WriteEndArray(); w.WriteEndObject(); w.Flush();
    }
}
