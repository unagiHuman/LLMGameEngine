using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal static class WaterProof
{
    private const uint TerrainId = 1, WaterId = 2;
    private const int ShadowSize = 1024;
    private const float ShadowDepthTolerance = .00002f;

    internal static void Verify(string root, string shaders, string output)
    {
        WaterScene.NewOutput(output);
        var paths = WaterScene.Paths(shaders);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, WaterScene.PreviewSettings, effects);
        var water = new WaterScene();
        var frame = water.Frame();
        var input = frame.ToForwardFrameInput();
        var start = water.Build(job, session.Capabilities);
        var plan = RequirePlan(start);
        var active = start.MaterialPrograms!;
        var applied = session.TryApplyAuthoring(session.Revision, plan, WaterScene.PreviewSettings, effects, frame, "world", active);
        Require(applied.Applied, Describe(applied));
        Reclaimed(applied.PreviousTeardown);
        effects = effects with { ColorPipeline = plan };
        paths = paths with { MaterialPackage = session.MaterialPackage, MaterialPrograms = active };

        using var stream = File.Create(Path.Combine(output, "proof.json"));
        using var json = new Utf8JsonWriter(stream, new() { Indented = true });
        json.WriteStartObject();
        json.WriteString("device", session.DeviceInfo.ToString());
        json.WriteNumber("waterVertices", water.Water.Vertices.Length);
        json.WriteNumber("waterTriangles", water.Water.Indices.Length / 3);
        var activeVertex = active.Programs["water"].Vertex;
        var restoredVertex = ShaderProgram.ParseJson(activeVertex.CanonicalJson);
        Require(restoredVertex.DisplacementBound == .51f && restoredVertex.IrSha256 == activeVertex.IrSha256, "Displacement bound failed IR roundtrip.");
        foreach (float invalid in new[] { -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            var graph = new ShaderGraphBuilder();
            try
            {
                GlslInputs.Vertex(graph, graph.Constant(0f)).CompileVertex("void main() {}", invalid);
                throw new InvalidOperationException("Invalid displacement bound accepted.");
            }
            catch (ShaderBuildException error) when (error.Diagnostic.Code == "SHADER_GLSL_VERTEX_DISPLACEMENT_BOUND") { }
        }
        json.WriteNumber("invalidBoundsRejected", 4);
        json.WriteNumber("boundIrSchema", activeVertex.IrSchemaVersion);
        json.WriteNumber("boundLocalUnits", restoredVertex.DisplacementBound!.Value);
        VerifyRaster(water, paths, effects, job, session.Capabilities, input, active, output, json);
        VerifySwap(water, job, session, effects, input, active, output, json);
        session.Dispose();
        var resources = session.Resources();
        Reclaimed(resources);
        json.WriteNumber("live", resources.Live);
        json.WriteNumber("allocationBytes", resources.AllocationBytes);
        json.WriteEndObject();
        Console.WriteLine("Passed displacement bounds, two animated wave/shadow comparisons and transactional GPU material swap.");
    }

    private static void VerifyRaster(WaterScene water, ForwardShaderPaths paths, RenderPipelineShaderPaths effects,
        RenderAuthoringJob job, RenderDeviceCapabilities device, ForwardFrameInput input, MaterialProgramLibrary active,
        string output, Utf8JsonWriter json)
    {
        // The reference uses the same topology but supplies the displaced positions from the CPU.
        var cpuBuild = water.Build(job, device, "uniform float time; varying float waveHeight; void main() { waveHeight = 0.0 * time; }", bound: 0);
        var cpuPlan = RequirePlan(cpuBuild);
        using var renderer = ForwardRenderer.CreatePipeline(paths, WaterScene.Settings, effects, gpuPresentation: true);
        using var cpu = ForwardRenderer.CreatePipeline(paths with { MaterialPrograms = cpuBuild.MaterialPrograms },
            WaterScene.Settings, effects with { ColorPipeline = cpuPlan }, gpuPresentation: true);
        float[]? previousShadow = null;
        ForwardFrameCapture? previousFrame = null;
        bool[]? previousTerrainShadow = null;
        json.WriteStartArray("phases");
        foreach (var (label, time) in new[] { ("phase-a", WaterScene.FirstTime), ("phase-b", WaterScene.SecondTime) })
        {
            var timed = WaterScene.AtTime(input, active, time);
            var gpuFrame = renderer.CapturePipelineDevelopment(timed);
            var shadow = renderer.ReadDirectionalShadow(WaterScene.ShadowId);
            var noCaster = PlaceWater(timed, instance => instance with { CastShadow = false });
            var unshadowed = renderer.CapturePipelineDevelopment(noCaster);
            Require(gpuFrame.ObjectIds.SequenceEqual(unshadowed.ObjectIds) && gpuFrame.Depth.SequenceEqual(unshadowed.Depth),
                "Disabling shadow casting changed raster geometry.");
            var terrainShadow = new bool[gpuFrame.ObjectIds.Length];
            for (int i = 0; i < terrainShadow.Length; i++)
                terrainShadow[i] = gpuFrame.ObjectIds[i] == TerrainId && !SamePixel(gpuFrame, unshadowed, i);
            int terrainShadowPixels = terrainShadow.Count(value => value);
            Require(terrainShadowPixels > 0, "Water cast no visible shadow on the terrain.");

            var cpuInput = input with { Scene = input.Scene with
            {
                Meshes = input.Scene.Meshes.Select(mesh => mesh.Id == "water" ? CpuWave(mesh, time) : mesh).ToArray()
            }};
            _ = cpu.CapturePipeline(cpuInput);
            var cpuShadow = cpu.ReadDirectionalShadow(WaterScene.ShadowId);
            var (common, edge, maxDepthError) = CompareShadow(shadow, cpuShadow);
            int changedDepth = previousShadow is null ? 0 : previousShadow.Zip(shadow).Count(p => p.First != p.Second);
            int movedWaterPixels = previousFrame is null ? 0 : Enumerable.Range(0, gpuFrame.ObjectIds.Length)
                .Count(i => (gpuFrame.ObjectIds[i] == WaterId || previousFrame.ObjectIds[i] == WaterId) && gpuFrame.Depth[i] != previousFrame.Depth[i]);
            int movedTerrainShadowPixels = previousTerrainShadow is null ? 0 : Enumerable.Range(0, terrainShadow.Length)
                .Count(i => gpuFrame.ObjectIds[i] == TerrainId && previousFrame!.ObjectIds[i] == TerrainId && terrainShadow[i] != previousTerrainShadow[i]);
            if (previousFrame is not null)
                Require(changedDepth > 0 && movedWaterPixels > 0 && movedTerrainShadowPixels > 0, "The surface and the terrain shadow must both move with time.");

            Save(output, label, gpuFrame.ColorRgba);
            Save(output, label + "-no-caster", unshadowed.ColorRgba);
            json.WriteStartObject();
            json.WriteNumber("timeSeconds", time);
            json.WriteNumber("waterPixels", gpuFrame.ObjectIds.Count(id => id == WaterId));
            json.WriteNumber("terrainShadowPixels", terrainShadowPixels);
            json.WriteNumber("waveDepthPixelsChangedFromFirst", movedWaterPixels);
            json.WriteNumber("terrainShadowMaskPixelsChangedFromFirst", movedTerrainShadowPixels);
            json.WriteNumber("shadowDepthTexelsChangedFromFirst", changedDepth);
            json.WriteNumber("shadowTexelsCoveredByBoth", common);
            json.WriteNumber("shadowCoverageTexelsDifferingAtBoundary", edge);
            json.WriteNumber("maxAbsoluteShadowDepthDifference", maxDepthError);
            json.WriteEndObject();
            previousFrame = gpuFrame;
            previousShadow = shadow;
            previousTerrainShadow = terrainShadow;
            json.Flush();
        }
        json.WriteEndArray();

        // View-space x is local y in this test. The whole rest mesh is outside, but its lowered crests enter.
        var edgeView = new Matrix4x4(0, .23f, 0, 0, 1, 0, 0, 0, 0, 0, .2f, 0, 0, 0, .5f, 1);
        var timedEdge = WaterScene.AtTime(input, active, WaterScene.FirstTime);
        var cameraEdge = timedEdge with { Scene = timedEdge.Scene with { Camera = timedEdge.Scene.Camera with
        {
            ViewProjection = edgeView, Orthographic = true
        }}};
        var scaled = Matrix4x4.CreateScale(1, 2, 1);
        var near = PlaceWater(cameraEdge, water => water with { World = scaled * Matrix4x4.CreateTranslation(0, -1, 0) });
        var far = PlaceWater(cameraEdge, water => water with { World = scaled * Matrix4x4.CreateTranslation(0, 1, 0) });
        Require(!PreparedRenderWorld.IsVisible(near.Scene, near.Scene.Instances.Single(i => i.ObjectId == WaterId)), "Rest water should be outside the frustum.");
        var nearDraw = renderer.CapturePipelineDevelopment(near);
        var farDraw = renderer.CapturePipelineDevelopment(far);
        int edgePixels = nearDraw.ObjectIds.Count(id => id == WaterId);
        Require(edgePixels > 0 && nearDraw.CulledCount == 0 && !farDraw.ObjectIds.Contains(WaterId) && farDraw.CulledCount == 1,
            "Displacement bound should keep the entering mesh and cull the mesh beyond the bound.");
        json.WriteNumber("waterPixelsEnteringFrustum", edgePixels);
        json.WriteNumber("instancesCulledBeyondDisplacementBound", farDraw.CulledCount);
        renderer.Dispose();
        cpu.Dispose();
        Reclaimed(renderer.Resources());
        Reclaimed(cpu.Resources());
    }

    private static void VerifySwap(WaterScene water, RenderAuthoringJob job, PipelineDevelopmentSession session,
        RenderPipelineShaderPaths effects, ForwardFrameInput input, MaterialProgramLibrary active, string output, Utf8JsonWriter json)
    {
        var before = session.Capture(input);
        var beforeDepth = session.ReadDirectionalShadow(WaterScene.ShadowId);
        var previous = Programs();
        var movedVertex = WaterScene.VertexSource.Replace("vec3(0.0, waveHeight, 0.0)", "vec3(0.42, waveHeight, 0.0)", StringComparison.Ordinal);
        var newColor = WaterScene.FragmentSource.Replace("0.01, 0.14, 0.27", "0.19, 0.01, 0.04", StringComparison.Ordinal)
            .Replace("0.15, 0.65, 0.84", "0.84, 0.29, 0.09", StringComparison.Ordinal);
        var candidate = water.Build(job, session.Capabilities, movedVertex, newColor, .67f);
        _ = RequirePlan(candidate);
        long revision = session.Revision;
        var success = session.TryApplyPrograms(revision, candidate.MaterialPrograms!, WaterScene.PreviewSettings, effects, input);
        Require(success.Applied && session.Revision == revision + 1 && success.Frame is not null, Describe(success));
        Reclaimed(success.PreviousTeardown);
        var after = session.Capture(input);
        var afterDepth = session.ReadDirectionalShadow(WaterScene.ShadowId);
        var accepted = Programs();
        Require(previous.VertexSha256 != accepted.VertexSha256 && previous.FragmentSha256 != accepted.FragmentSha256
            && previous.ShadowSha256 != accepted.ShadowSha256 && accepted.DrawnForward && accepted.DrawnShadow,
            "The Forward vertex, fragment and shadow vertex must all reach the accepted GPU frame.");
        Require(accepted.CacheKey == candidate.MaterialPrograms!.Programs["water"].Manifest.CacheKey
            && previous.CacheKey == active.Programs["water"].Manifest.CacheKey
            && success.Frame!.ColorRgba.SequenceEqual(after.ColorRgba)
            && !before.ColorRgba.SequenceEqual(after.ColorRgba) && !beforeDepth.SequenceEqual(afterDepth),
            "Accepted renderer did not draw the new water program.");
        byte[] saved = job.SaveCurrent(session);
        string invalidVertex = movedVertex.Replace("0.34 * sin(a) + 0.16 * sin(b)", "0.0 / time", StringComparison.Ordinal);
        var invalid = water.Build(job, session.Capabilities, invalidVertex, WaterScene.FragmentSource, .67f);
        _ = RequirePlan(invalid);
        var rejection = session.TryApplyPrograms(session.Revision, invalid.MaterialPrograms!, WaterScene.PreviewSettings, effects, input);
        var diagnostic = rejection.AuthoringDiagnostics.SingleOrDefault(d => d.Code == "MATERIAL_NONFINITE_RESULT");
        Require(!rejection.Applied && rejection.Revision == success.Revision && session.Revision == success.Revision
            && diagnostic?.Source is { File: "water.vert.glsl", Line: > 0 }, Describe(rejection));
        Reclaimed(rejection.CandidateTeardown);
        var retained = session.Capture(input);
        var retainedProgram = Programs();
        Require(retainedProgram.CacheKey == accepted.CacheKey && retainedProgram.Pipeline == accepted.Pipeline
            && retainedProgram.ShadowPipeline == accepted.ShadowPipeline
            && retained.ColorRgba.SequenceEqual(after.ColorRgba) && session.ReadDirectionalShadow(WaterScene.ShadowId).SequenceEqual(afterDepth)
            && job.SaveCurrent(session).SequenceEqual(saved), "Rejection changed the previously accepted material or persisted state.");
        Samples.Scene.Png.Write(Path.Combine(output, "live-before.png"), before.ColorRgba, before.OutputWidth, before.OutputHeight);
        Samples.Scene.Png.Write(Path.Combine(output, "live-accepted.png"), after.ColorRgba, after.OutputWidth, after.OutputHeight);

        json.WriteStartObject("liveSwap");
        json.WriteNumber("revisionBefore", revision);
        json.WriteNumber("revisionAfter", success.Revision);
        json.WriteNumber("revisionAfterRejection", rejection.Revision);
        json.WriteString("beforeImageSha256", Hash(before.ColorRgba));
        json.WriteString("acceptedImageSha256", Hash(after.ColorRgba));
        json.WriteString("retainedImageSha256", Hash(retained.ColorRgba));
        json.WriteString("retainedSaveSha256", Hash(saved));
        json.WriteBoolean("retainedShadowDepth", true);
        json.WriteNumber("previousLive", success.PreviousTeardown!.Live);
        json.WriteNumber("rejectedLive", rejection.CandidateTeardown!.Live);
        json.WriteNumber("rejectedAllocationBytes", rejection.CandidateTeardown.AllocationBytes);
        WriteProgram("before", previous);
        WriteProgram("accepted", accepted);
        json.WritePropertyName("rejection");
        RenderingAuthoringDiagnostics.WriteTo(json, diagnostic!);
        json.WriteEndObject();

        MaterialProgramObservation Programs() => session.InspectMaterialPrograms().Single(p => p.MaterialId == "water");
        void WriteProgram(string name, MaterialProgramObservation program)
        {
            json.WriteStartObject(name);
            json.WriteString("vertex", program.VertexSha256);
            json.WriteString("fragment", program.FragmentSha256);
            json.WriteString("shadowVertex", program.ShadowSha256);
            json.WriteEndObject();
        }
    }

    internal static void Stats(string root, string shaders, string output)
    {
        WaterScene.NewOutput(output);
        var paths = WaterScene.Paths(shaders);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var job = new RenderAuthoringJob(cooker);
        using var session = job.CreateSession(paths, WaterScene.PreviewSettings, effects);
        var water = new WaterScene();
        var input = water.Frame().ToForwardFrameInput();
        var build = water.Build(job, session.Capabilities);
        var plan = RequirePlan(build);
        var materials = build.MaterialPrograms!;
        Environment.SetEnvironmentVariable("ENGINE_GPU_PROFILE_DIRECTORY", Path.Combine(output, "profile"));
        using var window = new GameWindow(new InputActionMap([new("exit", InputSource.Keyboard, "escape")]),
            new("GLSL vertex water – GPU timing", WaterScene.Width, WaterScene.Height));
        using var renderer = ForwardRenderer.CreatePipeline(paths with { MaterialPackage = session.MaterialPackage, MaterialPrograms = materials },
            WaterScene.Settings, effects with { ColorPipeline = plan }, gpuPresentation: true);
        session.Dispose();
        Reclaimed(session.Resources());
        using var presenter = renderer.CreateWindowPresenter(window.Handle, RenderPresentMode.Immediate);
        Require(renderer.IsGpuProfilingEnabled, "Producer GPU profile was not enabled.");
        var clock = Stopwatch.StartNew();
        var duration = TimeSpan.FromSeconds(30);
        var frameMilliseconds = new List<double>();
        while (clock.Elapsed < duration)
        {
            long start = Stopwatch.GetTimestamp();
            window.PumpEvents();
            Require(window.IsOpen, "Window closed before GPU timing finished.");
            _ = presenter.Present(WaterScene.AtTime(input, materials, (float)clock.Elapsed.TotalSeconds));
            frameMilliseconds.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        var elapsed = clock.Elapsed.TotalSeconds;
        var observed = presenter.Observation();
        Require(observed.PresentCount == frameMilliseconds.Count && observed.ImageReadbackBytes == 0 && observed.CpuImageTransferBytes == 0,
            "Timing must cover shared GPU presentation without color readback.");
        Console.WriteLine(FormattableString.Invariant($"STATS frames={observed.PresentCount} seconds={elapsed:F6} meanFrameMs={frameMilliseconds.Average():F3} present={observed.PresentMode}"));
        presenter.Dispose();
        renderer.Dispose();
        Reclaimed(renderer.Resources());
    }

    private static ForwardFrameInput PlaceWater(ForwardFrameInput frame, Func<ForwardInstance, ForwardInstance> update)
        => frame with { Scene = frame.Scene with
        {
            Instances = frame.Scene.Instances.Select(i => i.ObjectId == WaterId ? update(i) : i).ToArray()
        }};

    private static ForwardMesh CpuWave(ForwardMesh mesh, float time)
    {
        var vertices = mesh.Vertices.Select(vertex =>
        {
            float x = vertex.Position.X, z = vertex.Position.Z;
            float height = .34f * MathF.Sin(2.8f * x + 1.3f * z + 2f * time)
                + .16f * MathF.Sin(-.9f * x + 4.2f * z - 1.4f * time);
            vertex.Position.Y += height;
            return vertex;
        }).ToArray();
        return mesh with { Vertices = vertices, AssetSha256 = WaterScene.Hash("CPU reference water") };
    }

    private static (int Common, int Edge, float MaxDepthError) CompareShadow(float[] gpu, float[] cpu)
    {
        Require(gpu.Length == ShadowSize * ShadowSize && cpu.Length == gpu.Length, "Unexpected directional shadow extent.");
        int common = 0, edge = 0;
        float maxError = 0;
        for (int i = 0; i < gpu.Length; i++)
        {
            bool gpuCovered = gpu[i] < 1, cpuCovered = cpu[i] < 1;
            if (gpuCovered && cpuCovered)
            {
                common++;
                maxError = Math.Max(maxError, Math.Abs(gpu[i] - cpu[i]));
            }
            if (gpuCovered == cpuCovered) continue;
            edge++;
            int x = i % ShadowSize, y = i / ShadowSize;
            float[] missed = gpuCovered ? cpu : gpu;
            bool hasNeighbor = false;
            for (int v = Math.Max(0, y - 1); v <= Math.Min(ShadowSize - 1, y + 1); v++)
            for (int u = Math.Max(0, x - 1); u <= Math.Min(ShadowSize - 1, x + 1); u++)
                hasNeighbor |= missed[v * ShadowSize + u] < 1;
            Require(hasNeighbor, "The GPU shadow coverage differs from the CPU reference away from a raster edge.");
        }
        Require(common > 0 && maxError <= ShadowDepthTolerance, $"Analytic shadow reference depth error {maxError:R} exceeds {ShadowDepthTolerance:R}.");
        return (common, edge, maxError);
    }

    private static bool SamePixel(ForwardFrameCapture a, ForwardFrameCapture b, int pixel)
        => a.ColorRgba.AsSpan(pixel * 4, 4).SequenceEqual(b.ColorRgba.AsSpan(pixel * 4, 4));
    private static void Save(string output, string name, byte[] rgba)
        => Samples.Scene.Png.Write(Path.Combine(output, name + ".png"), rgba, WaterScene.Width, WaterScene.Height);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static ColorPipelinePlan RequirePlan(RenderAuthoringBuildResult result)
    {
        Require(result.Succeeded, string.Join("; ", result.Diagnostics.Select(d => d.Code + ": " + d.Message)));
        return result.RequirePlan();
    }
    private static string Describe(PipelineApplyResult result)
        => result.Code + ": " + string.Join("; ", result.AuthoringDiagnostics.Select(d => d.Code + ": " + d.Message));
    private static void Reclaimed(ForwardNativeResources? resources)
        => Require(resources is { Live: 0, AllocationBytes: 0, Poisoned: false }, "GPU owner retained resources or was poisoned.");
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
