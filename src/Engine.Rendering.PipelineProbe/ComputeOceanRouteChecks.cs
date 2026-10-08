using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void ComputeOceanAdditionalRoutes(ShaderDevelopmentCooker cooker, string shaders, string output, PipelineReport report)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(OceanWidth, OceanHeight, OceanWidth, OceanHeight);
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var job = new RenderAuthoringJob(cooker);
        ComputeOceanForwardShadowRoute(job, paths, settings, effects, output, report);
        ComputeOceanDeferredRoute(job, paths, settings, effects, cooker, output, report);
        Check("ocean-additional-routes-reclaimed", report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0),
            "Representative generated Forward Shadow, CPU shadow-reference and fused Deferred owners release all native resources, including failure paths.");
    }

    private static RenderSceneFrame OceanShadowRouteScene(string hash, OceanWaveShaderDefinition waves, RenderShaderDefinition material, float? referenceTime = null)
    {
        var original = OceanScene(hash, waves, material, referenceTime).ToForwardFrameInput(); var scene = new RenderSceneBuilder();
        foreach (var mesh in original.Scene.Meshes) scene.AddMesh(mesh);
        foreach (var value in original.Scene.Materials) scene.AddMaterial(value);
        scene.AddInstance("ocean", "water", "water-material", Matrix4x4.Identity, 1, true);
        return scene.AddCamera("view", original.Scene.Camera).BuildFrame(original.Binding, "view", shadowEnabled: false, instanced: false);
    }

    private static RenderAuthoringBuildResult OceanShadowRouteBuild(RenderAuthoringJob job, RenderDeviceCapabilities capabilities,
        OceanWaveShaderDefinition waves, bool generated, Action<RenderShaderDefinition> capture)
    {
        return job.Build(c =>
        {
            if (generated) waves.Compose(c, "ocean-waves", "water", "ocean-vertices");
            var camera = ForwardCamera.Create(new(3.5f, 2.8f, 4f), Vector3.Zero, new(-3, 8, 4), Vector3.Zero);
            var sun = RenderLight.Directional("oceanSun", camera.DirectionToLight, new(1f, .95f, .82f), 2f, true);
            var shadow = c.DirectionalShadow("oceanMap", "world", sun, camera.LightViewProjection, 128, .0001f, 0);
            var shader = new RenderShaderBuilder(RenderShaderKind.Material); shader.SetLighting(new([sun]));
            var surface = shader.MaterialSurface();
            var material = shader.BuildSurface("oceanShadowSurface", MaterialLighting.Lit(shader.Graph, surface, shader.Shadow("oceanDepth", shadow)));
            capture(material); c.Material("waterSurface", material);
            return c.Forward("scene", "world", "view").Color;
        }, RenderTargetProfile.WindowsLight, capabilities);
    }

    private static void OceanRouteTeardowns(PipelineApplyResult result, PipelineReport report)
    {
        if (result.PreviousTeardown is { } previous) report.Teardowns.Add(previous);
        if (result.CandidateTeardown is { } candidate) report.Teardowns.Add(candidate);
    }

    private static void ComputeOceanForwardShadowRoute(RenderAuthoringJob job, ForwardShaderPaths paths, RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects, string output, PipelineReport report)
    {
        var waves = OceanDefinition(); using var gpu = job.CreateSession(paths, settings, effects);
        try
        {
            RenderShaderDefinition? material = null;
            var build = OceanShadowRouteBuild(job, gpu.Capabilities, waves, true, value => material = value);
            Check("ocean-forward-shadow-build", build.Succeeded, string.Join(";", build.Diagnostics.Select(d => d.Code)));
            var scene = OceanShadowRouteScene(report.BuildHash, waves, material!); var input = scene.ToForwardFrameInput();
            var applied = gpu.TryApplyAuthoring(gpu.Revision, build.RequirePlan(), settings, effects, scene, "world", build.MaterialPrograms);
            OceanRouteTeardowns(applied, report); Check("ocean-forward-shadow-apply", applied.Applied, applied.Code ?? "Generated stream and explicit directional map applied.");
            var firstDepth = gpu.ReadDirectionalShadow("oceanMap");
            job.SetParameters(gpu, gpu.Revision, "ocean-waves", waves.WithTime(.75f));
            var frame = gpu.Capture(input); SaveCompositionCapture("ocean-forward-shadow-075", frame, report, output);
            var animatedDepth = gpu.ReadDirectionalShadow("oceanMap"); var observed = gpu.InspectDirectionalShadows().Single();
            bool changed = firstDepth.Zip(animatedDepth, (a, b) => Math.Abs(a - b)).Any(d => d > .00001f);
            var shadowPass = frame.Graph.Passes.Single(p => p.Id == observed.PassId);
            var depthDifference = firstDepth.Zip(animatedDepth, (a, b) => Math.Abs((double)a - b)).ToArray();
            var diagnostics = new OceanShadowRouteDiagnostic(observed, input.Scene.Instances.Count(i => i.CastShadow),
                firstDepth.Length, animatedDepth.Length, animatedDepth.All(float.IsFinite), changed,
                depthDifference.Count(d => d > .00001d), depthDifference.Where(double.IsFinite).DefaultIfEmpty(0d).Max(),
                firstDepth.Where(float.IsFinite).DefaultIfEmpty(1f).Min(), animatedDepth.Where(float.IsFinite).DefaultIfEmpty(1f).Min(),
                shadowPass.Accesses.Any(a => a.Access == "vertex-input-read"), shadowPass.Accesses);
            File.WriteAllText(Path.Combine(output, "ocean-forward-shadow-diagnostic.json"), JsonSerializer.Serialize(diagnostics, OceanRouteJson.Default.OceanShadowRouteDiagnostic) + "\n");
            File.WriteAllBytes(Path.Combine(output, "ocean-forward-shadow-time0.f32"), MemoryMarshal.AsBytes(firstDepth.AsSpan()).ToArray());
            File.WriteAllBytes(Path.Combine(output, "ocean-forward-shadow-time075.f32"), MemoryMarshal.AsBytes(animatedDepth.AsSpan()).ToArray());
            Check("ocean-forward-shadow-generated-caster", observed.CasterDraws == 1 && animatedDepth.All(float.IsFinite)
                && animatedDepth.Any(d => d < .99f) && changed
                && diagnostics.GraphVertexInputRead,
                "The real directional Shadow producer reads the guarded generated vertex stream; changing Time changes its nonempty depth map. casterDraws="
                + observed.CasterDraws + ", finite=" + diagnostics.AllFinite + ", changed=" + changed + ", changedTexels=" + diagnostics.ChangedTexels
                + ", minDepth=" + diagnostics.AnimatedMinimumDepth.ToString("R", CultureInfo.InvariantCulture) + ", vertexInputRead=" + diagnostics.GraphVertexInputRead);
            using var cpu = job.CreateSession(paths, settings, effects);
            try
            {
                RenderShaderDefinition? cpuMaterial = null;
                var cpuBuild = OceanShadowRouteBuild(job, cpu.Capabilities, waves, false, value => cpuMaterial = value);
                Check("ocean-forward-shadow-cpu-build", cpuBuild.Succeeded, string.Join(";", cpuBuild.Diagnostics.Select(d => d.Code)));
                var cpuScene = OceanShadowRouteScene(report.BuildHash, waves, cpuMaterial!, .75f);
                var cpuApply = cpu.TryApplyAuthoring(cpu.Revision, cpuBuild.RequirePlan(), settings, effects, cpuScene, "world", cpuBuild.MaterialPrograms);
                OceanRouteTeardowns(cpuApply, report); Check("ocean-forward-shadow-cpu-apply", cpuApply.Applied, cpuApply.Code ?? "Independent CPU displaced grid applied.");
                var referenceDepth = cpu.ReadDirectionalShadow("oceanMap"); double maximum = 0;
                for (int i = 0; i < Math.Min(animatedDepth.Length, referenceDepth.Length); i++) maximum = Math.Max(maximum, Math.Abs((double)animatedDepth[i] - referenceDepth[i]));
                Check("ocean-forward-shadow-cpu-reference", animatedDepth.Length == referenceDepth.Length && maximum < .0002d,
                    "Every actual Shadow depth texel agrees with an independent CPU deformed mesh at the same Time/camera/map; max=" + maximum.ToString("R", CultureInfo.InvariantCulture));
            }
            finally { cpu.Dispose(); report.Teardowns.Add(cpu.Resources()); }
        }
        finally { gpu.Dispose(); report.Teardowns.Add(gpu.Resources()); }
    }

    private static void ComputeOceanDeferredRoute(RenderAuthoringJob job, ForwardShaderPaths paths, RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects, ShaderDevelopmentCooker cooker, string output, PipelineReport report)
    {
        var waves = OceanDefinition(); var surfaceBuilder = new RenderShaderBuilder(RenderShaderKind.Material);
        var surface = surfaceBuilder.BuildSurface("oceanDeferredSurface", surfaceBuilder.MaterialSurface());
        var lighting = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
        lighting.SetLighting(new([RenderLight.Directional("oceanSun", new(-.4f, 1f, .6f), new(1f, .95f, .82f), 2f)]));
        var environment = EnvironmentLighting.Bake(AtmosphereGradientCube(), 2, 4, 16);
        var direct = lighting.Graph.DirectLighting(lighting.Surface, lighting.Pixel.WorldPosition, lighting.Pixel.ViewDirection);
        var authoredLight = lighting.BuildRadiance("oceanDeferredLighting", lighting.Graph.Add(direct, MaterialEnvironment.Radiance(lighting, lighting.Surface, environment)));
        var scene = OceanScene(report.BuildHash, waves, surface); byte[] payload;
        using (var session = job.CreateSession(paths, settings, effects))
        {
            try
            {
                var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c =>
                {
                    waves.Compose(c, "ocean-waves", "water", "ocean-vertices"); c.Material("waterSurface", surface);
                    return c.Deferred("oceanGeometry", "world", "view", authoredLight).Color;
                }, RenderTargetProfile.WindowsDeferred);
                AtmosphereTeardowns(applied, report);
                Check("ocean-deferred-generated-apply", applied.Applied, string.Join(";", applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                payload = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "ocean-deferred.dpv"), payload);
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        }
        using var renderer = DevelopmentPipelinePackage.Load(payload).CreateRenderer();
        try
        {
            Check("ocean-deferred-fused-mode", renderer.DeferredFrameSubmissionMode == "frame-batch", "Generated geometry uses the public fused same-frame Deferred Source/Post mode.");
            var first = renderer.CaptureComposition(scene, "world");
            renderer.SetColorUniforms("user-ocean-waves", waves.WithTime(.75f).Uniforms);
            var changed = renderer.CaptureComposition(scene, "world"); SaveCompositionCapture("ocean-deferred-075", changed, report, output);
            var geometry = renderer.InspectDeferredGeometry(); var light = renderer.InspectDeferredLighting(); var receipt = renderer.InspectGeometryValidation().Single();
            Check("ocean-deferred-same-frame-animation", geometry.DrawRevision == light.SourceDrawRevision && receipt.Frames >= 2
                && !first.ColorRgba.SequenceEqual(changed.ColorRgba) && renderer.ReadDeferredLighting().Values.All(float.IsFinite),
                "Generated positions/normals feed the completed G-buffer and current Direct+IBL lighting generation, and Time changes the actual Deferred image.");
            for (int i = 0; i < 3; i++) _ = renderer.DrawComposition(scene, "world");
            int cooks = cooker.CookCount; var nativeBefore = renderer.Resources(); var observations = new List<OceanRouteDrawObservation>();
            for (int i = 0; i < 24; i++)
            {
                float time = .75f + (i + 1) / 60f; var before = renderer.Resources(); long mappedBefore = renderer.InspectGeometryValidation().Single().HostMappedBytes;
                long start = Stopwatch.GetTimestamp(); renderer.SetColorUniforms("user-ocean-waves", waves.WithTime(time).Uniforms);
                double uniformMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                start = Stopwatch.GetTimestamp(); var frame = renderer.DrawComposition(scene, "world"); double drawMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                var after = renderer.Resources(); var readback = renderer.LastReadbackObservation(); var generated = renderer.InspectGeometryValidation().Single();
                geometry = renderer.InspectDeferredGeometry(); light = renderer.InspectDeferredLighting();
                start = Stopwatch.GetTimestamp(); int metadataBytes = JsonSerializer.SerializeToUtf8Bytes(frame, OceanRouteJson.Default.PipelineFrameCapture).Length;
                double metadataMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                observations.Add(new(i + 1, time, uniformMilliseconds, drawMilliseconds, metadataMilliseconds, metadataBytes,
                    after.SubmittedSerial - before.SubmittedSerial, after.AllocationBytes, after.Created - before.Created,
                    readback?.HostMappedBytes ?? 0, generated.HostMappedBytes - mappedBefore, geometry.DrawRevision, light.SourceDrawRevision,
                    frame.PassTimings, frame.GpuTimestamps, renderer.LastDeferredGpuStageTimings()));
            }
            var memory = renderer.PipelineMemoryObservation();
            File.WriteAllText(Path.Combine(output, "ocean-deferred-draw-timing.json"), JsonSerializer.Serialize(observations.ToArray(), OceanRouteJson.Default.OceanRouteDrawObservationArray) + "\n");
            File.WriteAllText(Path.Combine(output, "ocean-deferred-memory.json"), JsonSerializer.Serialize(memory, OceanRouteJson.Default.GpuProfileMemoryArray) + "\n");
            Check("ocean-deferred-24-ordinary-draws", observations.Count == 24 && observations.All(o => o.OwnerSubmissions == 1
                && o.ImageHostMappedBytes == 0 && o.GeometryValidationHostMappedBytes == 16 && o.NewNativeObjects == 0
                && o.SourceDrawRevision == o.LightingSourceDrawRevision) && renderer.Resources().Created == nativeBefore.Created && cooker.CookCount == cooks,
                "24 animated ordinary Draws each complete one owner submission with same-frame Source/lighting, no image transfer, one explicit 16-byte geometry receipt, no Cook or new native object.");
            var walls = observations.Select(o => o.DrawWallMilliseconds).Order().ToArray();
            Check("ocean-deferred-timing-evidence", observations.All(o => double.IsFinite(o.DrawWallMilliseconds) && o.DrawWallMilliseconds >= 0
                && o.FrameMetadataBytes > 0 && o.NativeAllocationBytes > 0),
                "Recorded 192x128 representative Draw wall, separate Uniform/metadata serialization costs, metadata bytes, native memory and optional GPU receipts; wall median="
                + ((walls[11] + walls[12]) * .5).ToString("R", CultureInfo.InvariantCulture) + "ms, max=" + walls[^1].ToString("R", CultureInfo.InvariantCulture)
                + "ms. Empty GPU receipt arrays mean unavailable. Explicit captures are separate; no 60FPS/1080p/whole-water quality claim.");
        }
        finally { renderer.Dispose(); report.Teardowns.Add(renderer.Resources()); }
    }
}

internal sealed record OceanRouteDrawObservation(int Sequence, float Time, double UniformMilliseconds, double DrawWallMilliseconds,
    double MetadataSerializeMilliseconds, int FrameMetadataBytes, long OwnerSubmissions, long NativeAllocationBytes, long NewNativeObjects,
    ulong ImageHostMappedBytes, long GeometryValidationHostMappedBytes, long SourceDrawRevision, long LightingSourceDrawRevision,
    ForwardPassTiming[] PassTimings, ForwardGpuTimestamp[] GpuTimestamps, DeferredGpuStageTiming[] DeferredStages);

internal sealed record OceanShadowRouteDiagnostic(DirectionalShadowObservation Observed, int InputCasterInstances,
    int InitialDepthLength, int AnimatedDepthLength, bool AllFinite, bool Changed, int ChangedTexels, double MaximumDepthDifference,
    float InitialMinimumDepth, float AnimatedMinimumDepth, bool GraphVertexInputRead, GraphAccess[] ShadowPassAccesses);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(OceanRouteDrawObservation[]))]
[JsonSerializable(typeof(GpuProfileMemory[]))]
[JsonSerializable(typeof(PipelineFrameCapture))]
[JsonSerializable(typeof(OceanShadowRouteDiagnostic))]
internal sealed partial class OceanRouteJson : JsonSerializerContext;
