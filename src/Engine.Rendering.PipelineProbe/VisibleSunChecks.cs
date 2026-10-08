using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int VisibleSunSamples = 256;
    private const float VisibleSunRadius = .03f, VisibleSunSmallRadius = .001f, VisibleSunFootprint = .02f;
    private static readonly Vector3 VisibleSunEnergy = new(1f, .8f, .6f);
    private static AtmosphereModel VisibleSunVacuum(Vector3 direction, float radius = VisibleSunRadius)
        => new(new() { SunDirection = direction, SolarAngularRadiusRadians = radius, SolarIrradiance = VisibleSunEnergy,
            RayleighScatteringPerMetre = Vector3.Zero, MieScatteringPerMetre = Vector3.Zero,
            MieAbsorptionPerMetre = Vector3.Zero, OzoneAbsorptionPerMetre = Vector3.Zero });

    private static void VisibleSunCpuChecks()
    {
        var model = VisibleSunVacuum(Vector3.UnitY);
        ShaderExpr<ShaderFloat4> NumericRecord(ShaderGraphBuilder g, ShaderExpr<ShaderFloat3> value)
        {
            g.EnsureNative(new("visibleSunCpuRecord", ShaderValueType.Float4, ShaderSemantic.None,
                [new("rgb", ShaderValueType.Float3, ShaderSemantic.LinearColor)], "float4(rgb,1.0)", [ShaderStage.Compute], ["float32"]));
            return g.Call<ShaderFloat4>("visibleSunCpuRecord", null, ShaderValue.From(value));
        }
        ShaderProgram Declare(AtmosphereSolarDiscSettings? settings, bool manualLegacy = false, bool numeric = false)
        {
            var g = new ShaderGraphBuilder(); var ray = g.Constant(Vector3.UnitY, ShaderSemantic.WorldDirection);
            ShaderExpr<ShaderFloat3> value;
            if (manualLegacy)
            {
                float r = model.Parameters.SolarAngularRadiusRadians;
                value = g.Select(g.Less(g.Dot(ray, g.Constant(Vector3.UnitY, ShaderSemantic.WorldDirection)), g.Constant(MathF.Cos(r))),
                    g.Constant(Vector3.Zero, ShaderSemantic.LinearColor),
                    g.Constant(model.DirectSunIrradiance / (MathF.PI * MathF.Pow(MathF.Sin(r), 2)), ShaderSemantic.LinearColor));
            }
            else value = settings is null ? AtmosphereSkyAuthoring.SolarDisc(g, ray, model)
                : AtmosphereSkyAuthoring.SolarDisc(g, ray, model, settings, g.Constant(.001f));
            return g.Build("visibleSunContract", numeric ? NumericRecord(g, value) : g.Compose(value, g.Constant(1f)));
        }
        var legacy = Declare(null); var reference = Declare(null, true); var optIn = Declare(new());
        Check("visible-sun-legacy-hard-disc-ir", legacy.CanonicalJson == reference.CanonicalJson && legacy.IrSha256 == reference.IrSha256,
            "The existing overload retains its exact hard-edge, uniform-disc declaration and canonical IR.");
        Check("visible-sun-opt-in-current-schema", optIn.IrSchemaVersion == legacy.IrSchemaVersion && optIn.Resources.Length == 0
            && optIn.NativeFunctions.Length is >= 1 and <= 32 && optIn.Parameters.Length == legacy.Parameters.Length,
            "Opt-in limb/footprint stays within the unchanged Native limit, with no hidden resource or new IR schema.");
        Check("visible-sun-color-compute-products", ColorShaderAuthoring.Generate(optIn).Success
            && ComputeShaderAuthoring.Generate(Declare(new(), numeric: true)).Success,
            "The same public RGB expression generates a linear Color product and an explicitly unmarked numerical Compute record.");
        var cube = model.BakeSkyRadiance(1);
        Check("visible-sun-ibl-remains-disc-free", Enumerable.Range(0, 6).All(face => cube.CopyFace(face)[0] == 0),
            "A luminous Sun in vacuum leaves the source IBL black; the display disc remains separate from environment light.");
        void RejectSettings(string name, AtmosphereSolarDiscSettings settings, string? code = null)
        {
            string expected = code ?? (name.Contains("limb", StringComparison.Ordinal) ? "ATMOSPHERE_SOLAR_LIMB_DARKENING" : "ATMOSPHERE_SOLAR_DISC");
            try { _ = Declare(settings); }
            catch (RenderContractException error) { Check(name, error.Code == expected, "Expected " + expected + "; actual " + error.Code); return; }
            throw new RenderContractException("VERIFY_REJECTION_" + name);
        }
        RejectSettings("visible-sun-diameter-nan", new() { ApparentAngularDiameterDegrees = float.NaN });
        RejectSettings("visible-sun-diameter-below-minimum", new() { ApparentAngularDiameterDegrees = AtmosphereSolarDiscSettings.MinimumAngularDiameterDegrees * .9f });
        RejectSettings("visible-sun-diameter-above-maximum", new() { ApparentAngularDiameterDegrees = AtmosphereSolarDiscSettings.MaximumAngularDiameterDegrees * 1.1f });
        RejectSettings("visible-sun-limb-nan", new() { LimbDarkening = float.NaN });
        RejectSettings("visible-sun-limb-negative", new() { LimbDarkening = -.01f });
        RejectSettings("visible-sun-limb-above-one", new() { LimbDarkening = 1.01f });
        var flare = Declare(new() { FlareAngularDiameterDegrees = 12, FlareFalloff = 4, FlareMultiplier = .4f });
        Check("visible-sun-artistic-flare-color-product", ColorShaderAuthoring.Generate(flare).Success && flare.Resources.Length == 0
            && flare.IrSchemaVersion == optIn.IrSchemaVersion && flare.NativeFunctions.Length <= 32,
            "Explicit artistic flare generates a bounded linear HDR Color product on the same public Sun without hidden resources.");
        Check("visible-sun-disabled-flare-old-opt-in-ir", Declare(new() { FlareAngularDiameterDegrees = 0, FlareMultiplier = .4f }).CanonicalJson == optIn.CanonicalJson
            && Declare(new() { FlareAngularDiameterDegrees = 12, FlareMultiplier = 0 }).CanonicalJson == optIn.CanonicalJson,
            "Zero diameter or multiplier omits flare from the prior opt-in declaration.");
        const string flareCode = "ATMOSPHERE_SOLAR_FLARE";
        RejectSettings("visible-sun-flare-diameter-nan", new() { FlareAngularDiameterDegrees = float.NaN }, flareCode);
        RejectSettings("visible-sun-flare-diameter-negative", new() { FlareAngularDiameterDegrees = -.1f }, flareCode);
        RejectSettings("visible-sun-flare-diameter-too-wide", new() { FlareAngularDiameterDegrees = 90.1f }, flareCode);
        RejectSettings("visible-sun-flare-diameter-underflow", new() { FlareAngularDiameterDegrees = float.Epsilon, FlareMultiplier = 1 }, flareCode);
        RejectSettings("visible-sun-flare-falloff-too-small", new() { FlareFalloff = .09f }, flareCode);
        RejectSettings("visible-sun-flare-falloff-too-large", new() { FlareFalloff = 16.1f }, flareCode);
        RejectSettings("visible-sun-flare-multiplier-nan", new() { FlareMultiplier = float.NaN }, flareCode);
        RejectSettings("visible-sun-flare-multiplier-negative", new() { FlareMultiplier = -.01f }, flareCode);
        RejectSettings("visible-sun-flare-multiplier-too-large", new() { FlareMultiplier = 8.1f }, flareCode);
        Reject("visible-sun-filter-requires-footprint", () =>
        {
            var g = new ShaderGraphBuilder(); _ = AtmosphereSkyAuthoring.SolarDisc(g,
                g.Constant(Vector3.UnitY, ShaderSemantic.WorldDirection), model, new());
        });
        var hard = new ShaderGraphBuilder(); var hardValue = AtmosphereSkyAuthoring.SolarDisc(hard,
            hard.Constant(Vector3.UnitY, ShaderSemantic.WorldDirection), model, new() { PixelEdgeFiltering = false });
        Check("visible-sun-explicit-hard-without-footprint", ComputeShaderAuthoring.Generate(hard.Build("visibleSunHard", NumericRecord(hard, hardValue))).Success,
            "Explicit hard-edge rendering does not require pixel geometry.");
    }

    private static RenderSceneFrame VisibleSunScene(string hash)
    {
        var original = Input(hash); var eye = new Vector3(0, 2, 3); var sun = Vector3.Normalize(new Vector3(0, .4f, -1));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, 4f / 3, .1f, 10); projection.M22 = -projection.M22;
        var camera = ForwardCamera.Patch with { Eye = eye, ViewDirection = -sun, Orthographic = false,
            ViewProjection = Matrix4x4.CreateLookAt(eye, eye + sun, Vector3.UnitY) * projection,
            DirectionToLight = sun, LightIntensity = 0, Ambient = .1f, Exposure = 1 };
        var material = original.Scene.Materials[0] with { Id = "sunOccluder", ProgramBinding = null };
        return new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad("sunQuad")).AddMaterial(material)
            .AddInstance("sunBlocker", "sunQuad", material.Id, VisibleSunBlockerWorld(camera, false), 1, false)
            .AddCamera("view", camera).BuildFrame(original.Binding, "view", shadowEnabled: false);
    }

    private static Matrix4x4 VisibleSunBlockerWorld(ForwardCamera camera, bool centered)
    {
        // The quad faces the observer at an explicit three-world-unit distance. Account for its local z=.25.
        // Its 1.2m width covers the 10-degree flare, the filtered disc and their complete pixel footprint.
        Vector3 center = camera.Eye + camera.DirectionToLight * 3f + (centered ? Vector3.Zero : Vector3.UnitX * 2.5f);
        var world = Matrix4x4.CreateScale(centered ? 1.2f : .3f) * Matrix4x4.CreateWorld(Vector3.Zero, camera.DirectionToLight, Vector3.UnitY);
        var offset = Vector3.TransformNormal(new Vector3(0, 0, .25f), world);
        world.M41 = center.X - offset.X; world.M42 = center.Y - offset.Y; world.M43 = center.Z - offset.Z;
        return world;
    }

    private static int VisibleSunGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        if (options.Count != 3) return 2;
        string output = Path.GetFullPath(options["--output"]); if (Directory.Exists(output) || File.Exists(output)) return 2; Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, RuntimeFeature.IsDynamicCodeSupported
            ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            string shaders = options["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var settings = new RenderPipelineSettings(64, 48, 64, 48); var job = new RenderAuthoringJob(cooker);
            var scene = VisibleSunScene(report.BuildHash); var input = scene.ToForwardFrameInput();
            // Numerical products deliberately override a distinct source-disc size. Direct lighting and IBL stay on that source.
            var model = VisibleSunVacuum(Vector3.UnitY, .005f); var smallModel = VisibleSunVacuum(Vector3.UnitY, .005f);
            var sky = AtmosphereSky.Create(VisibleSunVacuum(input.Scene.Camera.DirectionToLight), 1);
            RenderStorageBuffer? energyField = null, edgeField = null, smallField = null, depthField = null; RenderColor? skyColor = null;
            RenderColor Compose(RenderAuthoringComposer c, bool invalid = false)
            {
                var source = c.Forward("visibleSunView", "world", "view");
                string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
                void Numeric(string id, AtmosphereModel sourceModel, bool edge, bool small, out RenderStorageBuffer field)
                {
                    var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph; var uv = g.Input<ShaderFloat2>("uv");
                    float radius = small ? VisibleSunSmallRadius : VisibleSunRadius;
                    float range = small ? 2f * MathF.Sin(radius / 2) + VisibleSunFootprint / 2 : MathF.Sin(radius);
                    string q = edge ? "sin(" + F(radius) + "+(uv.x*2.0-1.0)*0.004)" : "sqrt(uv.x)*" + F(range);
                    g.EnsureNative(new("visibleSun" + id + "Ray", ShaderValueType.Float3, ShaderSemantic.WorldDirection,
                        [new("uv", ShaderValueType.Float2)], invalid ? "float3(0.0)" : "float3(" + q + ",sqrt(max(0.0,1.0-(" + q + ")*(" + q + "))),0.0)",
                        [ShaderStage.Compute], ["float32"]));
                    var ray = g.Call<ShaderFloat3>("visibleSun" + id + "Ray", null, ShaderValue.From(uv));
                    var solar = AtmosphereSkyAuthoring.SolarDisc(g, ray, sourceModel,
                        new() { ApparentAngularDiameterDegrees = 2 * radius * 180 / MathF.PI,
                            LimbDarkening = edge ? 0 : .6f, PixelEdgeFiltering = edge || small },
                        g.Constant(small ? VisibleSunFootprint : .004f));
                    // Numerical witness has no Color semantic. Its contents remain the linear HDR disc radiance.
                    g.EnsureNative(new("visibleSun" + id + "Record", ShaderValueType.Float4, ShaderSemantic.None,
                        [new("rgb", ShaderValueType.Float3, ShaderSemantic.LinearColor)], "float4(rgb,1.0)", [ShaderStage.Compute], ["float32"]));
                    field = c.Resources.StorageBuffer("sun-" + id, new RenderBufferExtent(VisibleSunSamples, 1));
                    c.Compute("sun-" + id, field, b.Build("visibleSun" + id, g.Call<ShaderFloat4>("visibleSun" + id + "Record", null, ShaderValue.From(solar))));
                }
                Numeric("energy", model, false, false, out var energy); energyField = energy;
                Numeric("edge", model, true, false, out var edge); edgeField = edge;
                Numeric("small", smallModel, false, true, out var small); smallField = small;
                var depthBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var depthGraph = depthBuilder.Graph;
                var depthSample = depthGraph.SampleDepth(depthBuilder.Depth("visibleSunDepth", source.Depth), depthGraph.Input<ShaderFloat2>("uv"));
                depthField = c.Resources.StorageBuffer("sun-depth", RenderBufferExtent.Render);
                c.Compute("sun-depth", depthField, depthBuilder.Build("visibleSunDepthRecord", depthGraph.Compose(depthGraph.Broadcast(depthSample), depthGraph.Constant(1f))));
                skyColor = AtmosphereSkyAuthoring.Build(c, source, source.Color, "visible", sky,
                    new() { FlareAngularDiameterDegrees = 10, FlareFalloff = 4, FlareMultiplier = .8f }).Output;
                return skyColor;
            }
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                report.Device = session.DeviceInfo;
                var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c => Compose(c), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(applied, report);
                Check("visible-sun-public-gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                var activeSky = skyColor!; var activeEnergy = energyField!; var activeEdge = edgeField!; var activeSmall = smallField!; var activeDepth = depthField!;
                var energy = session.ReadPipelineTensor(activeEnergy.ResourceId); var edge = session.ReadPipelineTensor(activeEdge.ResourceId);
                var small = session.ReadPipelineTensor(activeSmall.ResourceId);
                Check("visible-sun-hdr-finite", energy.All(float.IsFinite) && edge.All(float.IsFinite) && small.All(float.IsFinite)
                    && energy.Max() > 100 && small.Max() > 100, "Actual public Compute outputs preserve finite linear HDR solar radiance.");
                Check("visible-sun-source-rgb-retained", Enumerable.Range(0, VisibleSunSamples).All(i =>
                    Math.Abs(energy[i * 4 + 1] - VisibleSunEnergy.Y * energy[i * 4]) < .001f
                    && Math.Abs(energy[i * 4 + 2] - VisibleSunEnergy.Z * energy[i * 4]) < .001f),
                    "Apparent diameter overrides preserve all RGB channels of the same source beam-normal irradiance.");
                double sine = Math.Sin(VisibleSunRadius), projectedArea = Math.PI * sine * sine;
                double integrated = Enumerable.Range(0, VisibleSunSamples).Sum(i => (double)energy[i * 4]) * projectedArea / VisibleSunSamples;
                double maxRelative = 0;
                for (int i = 0; i < VisibleSunSamples; i++)
                {
                    // Independent projected-area annuli: mu=sqrt(1-rho^2), normalized linear limb mean=1-u/3.
                    double rhoSquared = (i + .5) / VisibleSunSamples;
                    double expected = (1 - .6 + .6 * Math.Sqrt(1 - rhoSquared)) / (1 - .6 / 3) / projectedArea;
                    maxRelative = Math.Max(maxRelative, Math.Abs(energy[i * 4] / expected - 1));
                }
                Check("visible-sun-independent-limb-annuli", maxRelative < .0006, "GPU radial radiance matches independently sampled projected annuli; max relative error=" + maxRelative.ToString("R", CultureInfo.InvariantCulture));
                Check("visible-sun-projected-energy", Math.Abs(integrated - VisibleSunEnergy.X) < .0006 && energy[0] > energy[(VisibleSunSamples - 1) * 4] * 1.9,
                    "Independent projected solid-angle quadrature recovers source beam-normal energy while the centre is brighter than the limb; E=" + integrated.ToString("R", CultureInfo.InvariantCulture));
                double smallRange = 2 * Math.Sin(VisibleSunSmallRadius / 2d) + VisibleSunFootprint / 2d;
                double smallEnergy = Enumerable.Range(0, VisibleSunSamples).Sum(i => (double)small[i * 4]) * Math.PI * smallRange * smallRange / VisibleSunSamples;
                Check("visible-sun-unresolved-energy-bounded", Math.Abs(smallEnergy - VisibleSunEnergy.X) < .002,
                    "A radius twenty times smaller than the pixel footprint keeps finite projected energy under the documented plane approximation; E=" + smallEnergy.ToString("R", CultureInfo.InvariantCulture));
                double baseRadiance = VisibleSunEnergy.X / projectedArea;
                double largestStep = Enumerable.Range(1, VisibleSunSamples - 1).Max(i => Math.Abs((double)edge[i * 4] - edge[(i - 1) * 4]) / baseRadiance);
                Check("visible-sun-filter-edge-continuity", edge[0] > baseRadiance * .98 && edge[^4] == 0
                    && largestStep < .012 && Enumerable.Range(1, VisibleSunSamples - 1).All(i => edge[i * 4] <= edge[(i - 1) * 4] + .001f)
                    && Enumerable.Range(0, VisibleSunSamples).Any(i => edge[i * 4] > 0 && edge[i * 4] < baseRadiance * .9),
                    "A densely shifted radial edge fades monotonically through fractional coverage; max normalized adjacent step=" + largestStep.ToString("R", CultureInfo.InvariantCulture));
                var skyImage = session.ReadPipelineTensor(activeSky.ResourceId); double peak = skyImage.Max();
                Check("visible-sun-same-view-sky", peak > 100 && Enumerable.Range(0, 64 * 48).Count(i => skyImage[i * 4] > 10) >= 2,
                    "The real perspective Sky Pass resolves a finite visible Sun from the same model and current View.");
                var view = RenderViewInputs.Create(input.Scene.Camera); int flareWitnessPixels = 0;
                for (int i = 0; i < 64 * 48; i++)
                {
                    var point = view.Sample(new((i % 64 + .5f) / 64, (i / 64 + .5f) / 48), 0f);
                    var ray = view.IncidentDirection(point.WorldPosition); float chord = Vector3.Distance(ray, sky.Model.Parameters.SunDirection);
                    if (chord is > .05f and < .07f && skyImage[i * 4] > .0001f) flareWitnessPixels++;
                }
                Check("visible-sun-explicit-flare-outside-disc", flareWitnessPixels > 0,
                    "In a black vacuum Sky, the enabled artistic flare contributes radiance beyond the complete filtered disc footprint; witness pixels=" + flareWitnessPixels);
                long created = session.Resources().Created; int cooks = cooker.CookCount;
                static (double Energy, double Centroid) SkyMeasure(float[] pixels)
                {
                    double energy = 0, weightedX = 0;
                    for (int i = 0; i < 64 * 48; i++) { energy += pixels[i * 4]; weightedX += pixels[i * 4] * (i % 64 + .5); }
                    return (energy, weightedX / energy);
                }
                var initialMeasure = SkyMeasure(skyImage); double minimumViewEnergy = initialMeasure.Energy, maximumViewEnergy = initialMeasure.Energy;
                (double Energy, double Centroid) finalMeasure = initialMeasure;
                for (int step = 1; step <= 8; step++)
                {
                    var camera = input.Scene.Camera; float shift = (float)(2 * Math.Tan(Math.PI / 6) / 48 * step / 8);
                    var forward = Vector3.Normalize(camera.DirectionToLight + Vector3.UnitX * shift);
                    var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, 4f / 3, .1f, 10); projection.M22 = -projection.M22;
                    camera = camera with { ViewDirection = -forward, ViewProjection = Matrix4x4.CreateLookAt(camera.Eye, camera.Eye + forward, Vector3.UnitY) * projection };
                    _ = session.Draw(input with { Binding = input.Binding with { Tick = step }, Scene = input.Scene with { Camera = camera } });
                    var moving = session.ReadPipelineTensor(activeSky.ResourceId); finalMeasure = SkyMeasure(moving);
                    minimumViewEnergy = Math.Min(minimumViewEnergy, finalMeasure.Energy); maximumViewEnergy = Math.Max(maximumViewEnergy, finalMeasure.Energy);
                    if (!moving.All(float.IsFinite)) throw new RenderContractException("VERIFY_VISIBLE_SUN_MOVING_NONFINITE");
                }
                Check("visible-sun-moving-view-keeps-disc", minimumViewEnergy > 50 && maximumViewEnergy / minimumViewEnergy < 2
                    && Math.Abs(finalMeasure.Centroid - initialMeasure.Centroid) > .5 && session.Resources().Created == created && cooker.CookCount == cooks,
                    "Eight subpixel camera rotations move the resolved Sun without disappearance, Cook or new native allocations; centroid shift="
                    + (finalMeasure.Centroid - initialMeasure.Centroid).ToString("R", CultureInfo.InvariantCulture)
                    + "; filtered flux range=" + (maximumViewEnergy / minimumViewEnergy).ToString("R", CultureInfo.InvariantCulture));
                int centerIndex = (24 * 64 + 32) * 4; float unblockedCenterDepth = session.ReadPipelineTensor(activeDepth.ResourceId)[centerIndex];
                var blockerWorld = VisibleSunBlockerWorld(input.Scene.Camera, true);
                var blocked = input with { Binding = input.Binding with { Tick = 9 }, Scene = input.Scene with { Instances = input.Scene.Instances.Select(instance => instance with
                    { World = blockerWorld }).ToArray() } };
                _ = session.Draw(blocked); var blockedImage = session.ReadPipelineTensor(activeSky.ResourceId);
                var blockedDepth = session.ReadPipelineTensor(activeDepth.ResourceId); float blockedPeak = blockedImage.Max(), blockedCenterDepth = blockedDepth[centerIndex];
                var blockerCenter = Vector3.Transform(new Vector3(0, 0, .25f), blockerWorld); var centerProjection = view.Project(blockerCenter);
                using (var occlusionStream = File.Create(Path.Combine(output, "occlusion.json")))
                using (var occlusion = new Utf8JsonWriter(occlusionStream, new() { Indented = true }))
                {
                    occlusion.WriteStartObject(); occlusion.WriteNumber("unblockedPeak", peak); occlusion.WriteNumber("blockedPeak", blockedPeak);
                    occlusion.WriteNumber("unblockedCenterDeviceDepth", unblockedCenterDepth); occlusion.WriteNumber("blockedCenterDeviceDepth", blockedCenterDepth);
                    occlusion.WriteNumber("blockerProjectedU", centerProjection.Uv.X); occlusion.WriteNumber("blockerProjectedV", centerProjection.Uv.Y);
                    occlusion.WriteNumber("blockerDeviceDepth", centerProjection.DeviceDepth); occlusion.WriteNumber("blockerDistance", Vector3.Distance(blockerCenter, input.Scene.Camera.Eye));
                    occlusion.WriteNumber("blockedDepthPixelCount", Enumerable.Range(0, 64 * 48).Count(i => blockedDepth[i * 4] < 1)); occlusion.WriteEndObject();
                }
                Check("visible-sun-geometry-depth-occults", blockedPeak < 10 && unblockedCenterDepth == 1 && blockedCenterDepth is > 0 and < 1
                    && Vector2.Distance(centerProjection.Uv, new(.5f)) < .00001f,
                    "The explicitly ray-aligned opaque quad covers both disc and artistic flare via actual scene Depth; blocked peak=" + blockedPeak
                    + ", center Depth=" + blockedCenterDepth + "; diagnostic geometry saved in occlusion.json.");
                _ = session.Draw(input with { Binding = input.Binding with { Tick = 10 } });
                Check("visible-sun-normal-transfer-zero", session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                    "The ordinary restored visible Sun uses no image readback or CPU image transfer; all tensor reads above are explicit fixture diagnostics.");
                long revision = session.Revision; var accepted = session.ReadPipelineTensor(activeSky.ResourceId); byte[] owned = job.SaveCurrent(session);
                var failed = job.TryApply(session, revision, scene, "world", settings, effects, c => Compose(c, true), RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(failed, report);
                Check("visible-sun-invalid-ray-retains-owner", !failed.Applied && failed.Build is { Succeeded: true }
                    && failed.Diagnostics.Any(d => d.Code == "COLOR_PASS_NONFINITE_RESULT") && session.Revision == revision
                    && owned.SequenceEqual(job.SaveCurrent(session)) && accepted.SequenceEqual(session.ReadPipelineTensor(activeSky.ResourceId)),
                    "A dynamically generated non-unit zero ray fails GPU candidate validation and retains the accepted declaration, Revision and Sky pixels.");
                using var stream = File.Create(Path.Combine(output, "metrics.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
                writer.WriteStartObject(); writer.WriteNumber("width", 64); writer.WriteNumber("height", 48); writer.WriteNumber("limbRelativeError", maxRelative);
                writer.WriteNumber("projectedEnergy", integrated); writer.WriteNumber("unresolvedProjectedEnergy", smallEnergy);
                writer.WriteNumber("edgeMaximumNormalizedStep", largestStep); writer.WriteNumber("skyPeakLinearRadiance", peak); writer.WriteNumber("ownedBytes", owned.Length); writer.WriteEndObject();
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("visible-sun-resources-recovered", report.Teardowns.All(r => r.Live == 0 && r.AllocationBytes == 0 && r.Created == r.Destroyed),
                "Accepted and failed Sun owners recover every observed native allocation.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray(); File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }
}
