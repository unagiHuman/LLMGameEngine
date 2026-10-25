using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// Public-API fixture. The baseline-default option deliberately resolves the new
// mode through public reflection so this exact executable can use an older DLL.
internal static class WaterFoamCompositingChecks
{
    private const int Width = 64, Height = 36;
    private const double ColourTolerance = .00003;
    private static readonly Vector3 FoamRadiance = new(1.7f, .85f, .5f);
    private static readonly List<string> Checks = [];
    private static readonly Dictionary<string, double> Metrics = [];
    private static readonly List<ForwardNativeResources> Teardowns = [];

    private sealed class Definitions
    {
        public WaterSurfaceComposition Water = null!;
        public RenderColor Background = null!;
        public RenderShaderParameter<ShaderFloat> Foam = null!, Film = null!, Reveal = null!;
        public int CoverageCalls;
    }

    private static void Check(bool value, string name)
    {
        if (!value) throw new InvalidOperationException("WATER_FOAM_COMPOSITING_CHECK: " + name);
        Checks.Add(name);
    }

    public static int Main(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        bool cpuOnly = false, baselineDefault = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--cpu-only") { cpuOnly = true; continue; }
            if (args[i] == "--baseline-default") { baselineDefault = true; continue; }
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !values.TryAdd(args[i], args[++i])) return 2;
        }
        if (!values.ContainsKey("--output") || !values.ContainsKey("--engine-root")
            || !cpuOnly && !values.ContainsKey("--shaders") || baselineDefault && !cpuOnly) return 2;
        string output = Path.GetFullPath(values["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        string? failure = null; bool gpuPassed = false;
        try
        {
            using var cooker = new ShaderDevelopmentCooker(values["--engine-root"], Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker);
            CpuChecks(job, output, baselineDefault);
            if (!cpuOnly) { GpuChecks(job, cooker, values["--shaders"], output); gpuPassed = true; }
        }
        catch (Exception error) { failure = error.ToString(); Console.Error.WriteLine(error); }
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var json = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            json.WriteStartObject(); json.WriteString("status", failure is null ? "passed" : "failed");
            json.WriteString("gpuStatus", cpuOnly ? "not-requested" : gpuPassed ? "passed" : "failed");
            json.WriteBoolean("baselineDefault", baselineDefault); json.WriteNumber("processId", Environment.ProcessId);
            json.WriteString("fixtureSha256", Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "WaterFoamCompositingChecks.dll"))));
            json.WriteString("vulkanProductSha256", Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Engine.Rendering.Vulkan.dll"))));
            if (failure is not null) json.WriteString("failure", failure);
            json.WriteStartArray("checks"); foreach (string check in Checks) json.WriteStringValue(check); json.WriteEndArray();
            json.WriteStartObject("metrics");
            foreach (var metric in Metrics)
                if (double.IsFinite(metric.Value)) json.WriteNumber(metric.Key, metric.Value); else json.WriteString(metric.Key, metric.Value.ToString("R"));
            json.WriteEndObject(); json.WriteStartArray("teardowns");
            foreach (var resources in Teardowns)
            {
                json.WriteStartObject(); json.WriteNumber("created", resources.Created); json.WriteNumber("destroyed", resources.Destroyed);
                json.WriteNumber("live", resources.Live); json.WriteNumber("allocationBytes", resources.AllocationBytes); json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteString("scope", "Public authored water at fixed 64x36, no FFT/SSR/Cloud/History. FromFoam and FromDonor each use eight HDR tensor conditions and one raw-radiance value reveal; explicit readbacks are diagnostics. Dry .2 and 1e-8 require exact raw Signal and finite guarded output; HDR tolerance does not certify the visibility or quality of tiny colour contributions. Default IR/Source equality is in-process implicit/explicit unless baseline-default output is compared separately against the old product. No reference ocean quality, Present, speed or 60FPS certification.");
            json.WriteEndObject();
        }
        Console.WriteLine((failure is null ? "passed " : "failed ") + Path.Combine(output, "report.json"));
        return failure is null ? 0 : 1;
    }

    private static PropertyInfo ModeProperty() => typeof(WaterSurfaceAppearance).GetProperty("FoamCompositing")
        ?? throw new InvalidOperationException("WATER_FOAM_COMPOSITING_CHECK: missing public FoamCompositing");
    private static WaterSurfaceAppearance Mode(WaterSurfaceAppearance appearance, string name)
    {
        var property = ModeProperty(); property.SetValue(appearance, Enum.Parse(property.PropertyType, name)); return appearance;
    }
    private static void Reject(Action action, string code, string name)
    {
        try { action(); } catch (RenderContractException error) { Check(error.Code == code, name); return; }
        throw new InvalidOperationException("WATER_FOAM_COMPOSITING_CHECK: no refusal for " + name);
    }
    private static void CpuChecks(RenderAuthoringJob job, string output, bool baselineDefault)
    {
        if (!baselineDefault)
        {
            var property = ModeProperty();
            Check(property.PropertyType.IsEnum && Enum.GetNames(property.PropertyType).SequenceEqual(new[] { "WithinSurface", "IndependentCoverage" })
                && property.GetValue(new WaterSurfaceAppearance())?.ToString() == "WithinSurface", "public-enum-and-default");
            var invalidMode = new WaterSurfaceAppearance(); property.SetValue(invalidMode, Enum.ToObject(property.PropertyType, 999));
            Reject(invalidMode.Validate, "WATER_FOAM_COMPOSITING", "invalid-mode-refused");
            Reject(Mode(new() { SurfaceCoverageFromFoam = null, SurfaceCoverageFromDonor = null }, "IndependentCoverage").Validate,
                "WATER_FOAM_INDEPENDENT_COVERAGE_REQUIRED", "independent-requires-foam-or-donor-coverage-callback");
        }
        Definitions? implicitDefinitions = null;
        var implicitBuild = job.Build(c => Compose(c, out implicitDefinitions), RenderTargetProfile.WindowsDeferred, DeclaredCapabilities());
        Check(implicitBuild.Succeeded, "default-public-compose-cook: " + string.Join(";", implicitBuild.Diagnostics.Select(d => d.Code)));
        var implicitWater = implicitDefinitions!.Water;
        SaveProgram(output, "default-signal", implicitWater.SignalShader);
        SaveProgram(output, "default-color", implicitWater.CompositeShader);
        Metrics["defaultSignalNodes"] = implicitWater.SignalShader.Program.Nodes.Length;
        Metrics["defaultColorNodes"] = implicitWater.CompositeShader.Program.Nodes.Length;
        Metrics["defaultColorNativeFunctions"] = implicitWater.CompositeShader.Program.NativeFunctions.Length;
        if (baselineDefault) return;
        Definitions? explicitDefinitions = null;
        var explicitBuild = job.Build(c => Compose(c, out explicitDefinitions, explicitWithin: true), RenderTargetProfile.WindowsDeferred, DeclaredCapabilities());
        Check(explicitBuild.Succeeded, "explicit-within-public-compose-cook: " + string.Join(";", explicitBuild.Diagnostics.Select(d => d.Code)));
        var explicitWater = explicitDefinitions!.Water;
        Check(implicitWater.SignalShader.Program.CanonicalJson == explicitWater.SignalShader.Program.CanonicalJson
            && implicitWater.CompositeShader.Program.CanonicalJson == explicitWater.CompositeShader.Program.CanonicalJson,
            "implicit-explicit-within-canonical-ir-identical");
        Check(Source(implicitWater.SignalShader) == Source(explicitWater.SignalShader)
            && Source(implicitWater.CompositeShader) == Source(explicitWater.CompositeShader), "implicit-explicit-within-generated-source-identical");
    }

    private static string Source(RenderShaderDefinition definition)
    {
        var generated = definition.Kind == RenderShaderKind.Compute ? ComputeShaderAuthoring.Generate(definition.Program)
            : ColorShaderAuthoring.Generate(definition.Program);
        if (!generated.Success) throw new InvalidOperationException("WATER_FOAM_COMPOSITING_CHECK: source generation failed");
        return generated.GeneratedSource;
    }
    private static void SaveProgram(string output, string name, RenderShaderDefinition definition)
    {
        File.WriteAllText(Path.Combine(output, name + ".shader.json"), definition.Program.CanonicalJson, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, name + ".slang"), Source(definition), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(output, name + ".ir-sha256"), definition.Program.IrSha256, new UTF8Encoding(false));
    }
    private static RenderDeviceCapabilities DeclaredCapabilities() => new("declared fixture", "1.3", true, true, true, true, true,
        8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false, null);
    private static RenderGBufferLightingDefinition Lighting(string id, Vector3 radiance)
    {
        var b = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
        return b.BuildRadiance(id, b.Graph.Constant(radiance, ShaderSemantic.LinearColor), addEmission: false);
    }
    private static RenderColor Compose(RenderAuthoringComposer composer, out Definitions definitions,
        bool independent = false, bool explicitWithin = false, bool invalidCoverage = false, bool fromDonor = false)
    {
        var defs = new Definitions(); definitions = defs;
        var view = composer.Deferred("geometry", "world", "view", Lighting("main", new(.25f, .18f, .1f)),
            guideStorage: RenderDeferredGuideStorage.GBufferImage,
            layers: [new("background", RenderSceneSelection.Exclude(1), Lighting("background", new(.12f, .16f, .22f)))]);
        defs.Background = view.Layers["background"].Color;
        var appearance = new WaterSurfaceAppearance
        {
            FoamCoverage = (b, world, normal, original) =>
            {
                defs.Foam = b.Uniform("fixtureFoam", invalidCoverage ? .5f : 0f); return defs.Foam.Expression;
            },
            FoamRadiance = (b, world, normal, rawFoam) =>
            {
                var g = b.Graph; defs.Reveal = b.Uniform("fixtureRevealRawFoam", 0f);
                return g.Select(g.Less(g.Constant(.5f), defs.Reveal.Expression),
                    g.Scale(g.Constant(Vector3.UnitX, ShaderSemantic.LinearColor), rawFoam),
                    g.Constant(FoamRadiance, ShaderSemantic.LinearColor));
            },
            SurfaceCoverageFromFoam = (b, world, rawFoam) =>
            {
                defs.CoverageCalls++; var g = b.Graph; defs.Film = b.Uniform("fixtureFilm", 0f);
                if (invalidCoverage) return g.Scale(rawFoam, g.Constant(.5f));
                return g.Add(rawFoam, g.Multiply(g.Subtract(g.Constant(1f), rawFoam), defs.Film.Expression));
            }
        };
        if (fromDonor) appearance = appearance with
        {
            SurfaceCoverageFromFoam = null,
            SurfaceCoverageFromDonor = (b, donor, rawFoam) =>
            {
                defs.CoverageCalls++; var g = b.Graph; defs.Film = b.Uniform("fixtureFilm", 0f);
                if (invalidCoverage) return g.Scale(rawFoam, g.Constant(.5f));
                // Add-form union keeps s >= f even for dry film and tiny nonzero f.
                return g.Add(rawFoam, g.Multiply(g.Subtract(g.Constant(1f), rawFoam), defs.Film.Expression));
            }
        };
        if (independent) Mode(appearance, "IndependentCoverage"); else if (explicitWithin) Mode(appearance, "WithinSurface");
        defs.Water = WaterSurfaceAuthoring.BuildAuthored(composer, view, view.Layers["background"], "fixture", appearance,
            options: new() { FoamStrength = 0, Absorption = new(.9f, .3f, .1f), ScatteringColour = new(.02f, .3f, .7f),
                RefractionStrength = 0, MaximumOpticalPath = 2 });
        return defs.Water.Color;
    }
    private static RenderSceneFrame Scene()
    {
        string state = "water-foam-compositing-fixed-scene";
        var binding = new ForwardBinding("water-foam-compositing", new string('a', 64), state, Hash(Encoding.UTF8.GetBytes(state)), new string('b', 64), 0, 1, 1);
        var eye = new Vector3(0, 3.5f, 5.5f); var target = Vector3.Zero;
        var camera = ForwardCamera.Create(eye, target, new(-3, 8, 3), Vector3.Zero);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, (float)Width / Height, .1f, 30); projection.M22 *= -1;
        camera = camera with { ViewProjection = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection };
        return new RenderSceneBuilder().AddMesh(ForwardGeometry.Ground("plane"))
            .AddOpaqueMaterial("water", new(.03f, .09f, .14f, 1)).AddOpaqueMaterial("bed", new(.3f, .25f, .15f, 1))
            .AddInstance("water", "plane", "water", Matrix4x4.Identity, 1, false)
            .AddInstance("bed", "plane", "bed", Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(0, -.4f, 0), 2, false)
            .AddCamera("view", camera).BuildFrame(binding, "view", shadowEnabled: false, instanced: false);
    }
    private static void Teardown(RenderAuthoringApplyResult result)
    {
        if (result.Application?.PreviousTeardown is { } previous) Teardowns.Add(previous);
        if (result.Application?.CandidateTeardown is { } candidate) Teardowns.Add(candidate);
    }
    private static void GpuChecks(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, string shaders, string output)
    {
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(Width, Height, Width, Height); var scene = Scene(); var input = scene.ToForwardFrameInput();
        using var session = job.CreateSession(paths, settings, effects);
        try
        {
            Definitions? current = null;
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => Compose(c, out current, independent: true), RenderTargetProfile.WindowsDeferred);
            Teardown(applied); Check(applied.Applied, "independent-gpu-apply: " + string.Join(";", applied.Diagnostics.Select(d => d.Code)));
            var active = current!; Check(active.CoverageCalls == 1, "independent-coverage-callback-evaluated-once");
            SaveProgram(output, "independent-signal", active.Water.SignalShader); SaveProgram(output, "independent-color", active.Water.CompositeShader);
            int cooks = cooker.CookCount; long created = session.Resources().Created;
            void Values(float f, float film, float reveal = 0)
            {
                job.SetParameters(session, session.Revision, active.Water.SignalPassId, active.Water.SignalShader.WithParameter(active.Foam, f));
                job.SetParameters(session, session.Revision, active.Water.CompositePassId,
                    active.Water.CompositeShader.WithParameter(active.Film, film).WithParameter(active.Reveal, reveal));
                _ = session.Draw(input);
            }
            var samples = new List<float[]>(); var signalSamples = new List<float[]>();
            (float Foam, float Film)[] conditions = [(0, 0), (0, 1), (1, 0), (.25f, 0), (.5f, .4f), (.75f, 1), (.2f, 0), (1e-8f, 0)];
            foreach (var condition in conditions)
            {
                Values(condition.Foam, condition.Film);
                samples.Add(session.ReadPipelineTensor(active.Water.Color.ResourceId));
                signalSamples.Add(session.ReadPipelineTensor(active.Water.Signal.ResourceId));
            }
            var background = session.ReadPipelineTensor(active.Background.ResourceId);
            int activePixels = 0; double maximumError = 0, maximumSignalError = 0, maximumBackgroundError = 0;
            for (int pixel = 0; pixel < Width * Height; pixel++)
            {
                int p = pixel * 4; if (signalSamples[0][p] < 0) continue; activePixels++;
                for (int sample = 0; sample < conditions.Length; sample++)
                {
                    double f = conditions[sample].Foam, film = conditions[sample].Film;
                    maximumSignalError = Math.Max(maximumSignalError, Math.Abs(signalSamples[sample][p + 3] - f));
                    for (int channel = 0; channel < 3; channel++)
                    {
                        double b = samples[0][p + channel], w = samples[1][p + channel], foam = samples[2][p + channel];
                        double expected = b * (1 - f) * (1 - film) + w * (1 - f) * film + foam * f;
                        maximumError = Math.Max(maximumError, Math.Abs(samples[sample][p + channel] - expected));
                        maximumBackgroundError = Math.Max(maximumBackgroundError, Math.Abs(b - background[p + channel]));
                    }
                }
            }
            Check(samples.All(s => s.All(float.IsFinite)) && signalSamples.All(s => s.All(float.IsFinite))
                && activePixels > 20 && maximumError <= ColourTolerance && maximumBackgroundError <= ColourTolerance,
                "eight-hdr-colours-match-independent-double-partition");
            Check(maximumSignalError <= 1e-6, "raw-signal-foam-is-not-conditional-weight");
            Check(Enumerable.Range(0, Width * Height).Where(pixel => signalSamples[0][pixel * 4] >= 0)
                .All(pixel => signalSamples[6][pixel * 4 + 3] == .2f && signalSamples[7][pixel * 4 + 3] == 1e-8f),
                "dry-small-and-tiny-foam-guard-finite-and-raw-signal-exact");
            Metrics["activePixels"] = activePixels; Metrics["colourConditions"] = conditions.Length;
            Metrics["maximumPartitionError"] = maximumError; Metrics["maximumBackgroundError"] = maximumBackgroundError;
            Metrics["maximumRawSignalFoamError"] = maximumSignalError; Metrics["absoluteHdrTolerance"] = ColourTolerance;
            Values(.5f, 0, 1); var rawReveal = session.ReadPipelineTensor(active.Water.Color.ResourceId);
            double revealError = 0;
            for (int pixel = 0; pixel < Width * Height; pixel++)
            {
                int p = pixel * 4; if (signalSamples[0][p] < 0) continue;
                for (int channel = 0; channel < 3; channel++)
                    revealError = Math.Max(revealError, Math.Abs(rawReveal[p + channel] - (samples[0][p + channel] * .5 + (channel == 0 ? .25 : 0))));
            }
            Check(rawReveal.All(float.IsFinite) && revealError <= ColourTolerance, "foam-radiance-callback-receives-raw-point-five-not-one");
            Check(cooker.CookCount == cooks && session.Resources().Created == created, "nine-value-frames-without-cook-or-resource-creation");
            Metrics["maximumRawRadianceRevealError"] = revealError; Metrics["valueDraws"] = 9;
            byte[] saved = job.SaveCurrent(session); long revision = session.Revision;
            var rejected = job.TryApply(session, revision, scene, "world", settings, effects,
                c => Compose(c, out _, independent: true, invalidCoverage: true), RenderTargetProfile.WindowsDeferred);
            Teardown(rejected);
            File.WriteAllLines(Path.Combine(output, "insufficient-coverage-diagnostics.ndjson"), rejected.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
            Check(!rejected.Applied && rejected.Diagnostics.Any(d => d.Code.Contains("NONFINITE_RESULT", StringComparison.Ordinal))
                && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved)
                && session.ReadPipelineTensor(active.Water.Color.ResourceId).SequenceEqual(rawReveal), "s-less-than-f-refuses-candidate-and-retains-owned-package-and-hdr");
            var ordinary = session.Draw(input);
            Check(ordinary.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                "ordinary-draw-image-transfer-zero");
            var within = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => Compose(c, out current, explicitWithin: true), RenderTargetProfile.WindowsDeferred);
            Teardown(within); Check(within.Applied, "within-gpu-apply"); active = current!; Values(.25f, 0);
            var legacy = session.ReadPipelineTensor(active.Water.Color.ResourceId); double legacyError = 0, difference = 0;
            for (int pixel = 0; pixel < Width * Height; pixel++)
            {
                int p = pixel * 4; if (signalSamples[0][p] < 0) continue;
                for (int channel = 0; channel < 3; channel++)
                {
                    double expected = samples[0][p + channel] * .75 + samples[1][p + channel] * .1875 + samples[2][p + channel] * .0625;
                    legacyError = Math.Max(legacyError, Math.Abs(legacy[p + channel] - expected));
                    difference = Math.Max(difference, Math.Abs(legacy[p + channel] - samples[3][p + channel]));
                }
            }
            Check(legacy.All(float.IsFinite) && legacyError <= ColourTolerance && difference > .001,
                "within-preserves-default-f-squared-and-differs-from-independent");
            Metrics["maximumWithinReferenceError"] = legacyError; Metrics["maximumWithinIndependentDifference"] = difference;
            File.WriteAllBytes(Path.Combine(output, "accepted-within.dpv"), job.SaveCurrent(session));
            DonorGpuChecks(job, cooker, session, scene, input, settings, effects, output);
            Metrics["acceptedCompositionApplications"] = 3; Metrics["refusedCompositionApplications"] = 2;
        }
        finally { session.Dispose(); Teardowns.Add(session.Resources()); }
        Check(Teardowns.All(t => t.Live == 0 && t.AllocationBytes == 0 && t.Created == t.Destroyed), "all-accepted-refused-and-retired-gpu-resources-recovered");
    }

    private static void DonorGpuChecks(RenderAuthoringJob job, ShaderDevelopmentCooker cooker, PipelineDevelopmentSession session,
        RenderSceneFrame scene, ForwardFrameInput input, RenderPipelineSettings settings, RenderPipelineShaderPaths effects, string output)
    {
        Definitions? current = null; int applyCooks = cooker.CookCount;
        var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
            c => Compose(c, out current, independent: true, fromDonor: true), RenderTargetProfile.WindowsDeferred);
        Teardown(applied); Check(applied.Applied, "donor-independent-gpu-apply: " + string.Join(";", applied.Diagnostics.Select(d => d.Code)));
        var active = current!;
        Check(active.CoverageCalls == 1, "donor-independent-coverage-callback-evaluated-once");
        SaveProgram(output, "donor-independent-signal", active.Water.SignalShader);
        SaveProgram(output, "donor-independent-color", active.Water.CompositeShader);
        Metrics["donorApplyCookDelta"] = cooker.CookCount - applyCooks;
        Metrics["donorAcceptedOwnerCreatedResources"] = session.Resources().Created;
        Metrics["donorAcceptedOwnerAllocationBytes"] = session.Resources().AllocationBytes;
        int cooks = cooker.CookCount; long created = session.Resources().Created;
        void Values(float f, float film, float reveal = 0)
        {
            job.SetParameters(session, session.Revision, active.Water.SignalPassId, active.Water.SignalShader.WithParameter(active.Foam, f));
            job.SetParameters(session, session.Revision, active.Water.CompositePassId,
                active.Water.CompositeShader.WithParameter(active.Film, film).WithParameter(active.Reveal, reveal));
            _ = session.Draw(input);
        }
        (float Foam, float Film)[] conditions = [(0, 0), (0, 1), (1, 0), (.25f, 0), (.5f, .4f), (.75f, 1), (.2f, 0), (1e-8f, 0)];
        var samples = new List<float[]>(); var signals = new List<float[]>();
        foreach (var condition in conditions)
        {
            Values(condition.Foam, condition.Film);
            samples.Add(session.ReadPipelineTensor(active.Water.Color.ResourceId));
            signals.Add(session.ReadPipelineTensor(active.Water.Signal.ResourceId));
        }
        var background = session.ReadPipelineTensor(active.Background.ResourceId);
        int pixels = 0; double maximumError = 0, signalError = 0, backgroundError = 0;
        bool exactDrySignal = true;
        for (int pixel = 0; pixel < Width * Height; pixel++)
        {
            int p = pixel * 4; if (signals[0][p] < 0) continue; pixels++;
            exactDrySignal &= signals[6][p + 3] == .2f && signals[7][p + 3] == 1e-8f;
            for (int sample = 0; sample < conditions.Length; sample++)
            {
                double f = conditions[sample].Foam, film = conditions[sample].Film;
                signalError = Math.Max(signalError, Math.Abs(signals[sample][p + 3] - f));
                for (int channel = 0; channel < 3; channel++)
                {
                    double b = samples[0][p + channel], w = samples[1][p + channel], foam = samples[2][p + channel];
                    double expected = b * (1 - f) * (1 - film) + w * (1 - f) * film + foam * f;
                    maximumError = Math.Max(maximumError, Math.Abs(samples[sample][p + channel] - expected));
                    backgroundError = Math.Max(backgroundError, Math.Abs(b - background[p + channel]));
                }
            }
        }
        Check(samples.All(s => s.All(float.IsFinite)) && signals.All(s => s.All(float.IsFinite)) && pixels > 20
            && maximumError <= ColourTolerance && backgroundError <= ColourTolerance,
            "donor-eight-hdr-colours-match-independent-double-partition");
        Check(signalError <= 1e-6, "donor-raw-signal-foam-is-not-conditional-weight");
        Check(exactDrySignal, "donor-dry-small-and-tiny-foam-guard-finite-and-raw-signal-exact");
        Metrics["donorActivePixels"] = pixels; Metrics["donorColourConditions"] = conditions.Length;
        Metrics["donorMaximumPartitionError"] = maximumError; Metrics["donorMaximumBackgroundError"] = backgroundError;
        Metrics["donorMaximumRawSignalFoamError"] = signalError;
        Values(.5f, 0, 1); var rawReveal = session.ReadPipelineTensor(active.Water.Color.ResourceId); double revealError = 0;
        for (int pixel = 0; pixel < Width * Height; pixel++)
        {
            int p = pixel * 4; if (signals[0][p] < 0) continue;
            for (int channel = 0; channel < 3; channel++)
                revealError = Math.Max(revealError, Math.Abs(rawReveal[p + channel] - (samples[0][p + channel] * .5 + (channel == 0 ? .25 : 0))));
        }
        Check(rawReveal.All(float.IsFinite) && revealError <= ColourTolerance, "donor-foam-radiance-callback-receives-raw-point-five-not-one");
        Check(cooker.CookCount == cooks && session.Resources().Created == created, "donor-nine-value-frames-without-cook-or-resource-creation");
        Metrics["donorMaximumRawRadianceRevealError"] = revealError; Metrics["donorValueDraws"] = 9;
        byte[] saved = job.SaveCurrent(session); long revision = session.Revision; int rejectionCooks = cooker.CookCount;
        var rejected = job.TryApply(session, revision, scene, "world", settings, effects,
            c => Compose(c, out _, independent: true, invalidCoverage: true, fromDonor: true), RenderTargetProfile.WindowsDeferred);
        Teardown(rejected);
        File.WriteAllLines(Path.Combine(output, "donor-insufficient-coverage-diagnostics.ndjson"), rejected.Diagnostics.Select(RenderingAuthoringDiagnostics.Write));
        Check(!rejected.Applied && rejected.Diagnostics.Any(d => d.Code.Contains("NONFINITE_RESULT", StringComparison.Ordinal))
            && session.Revision == revision && job.SaveCurrent(session).SequenceEqual(saved)
            && session.ReadPipelineTensor(active.Water.Color.ResourceId).SequenceEqual(rawReveal),
            "donor-s-less-than-f-refuses-candidate-and-retains-owned-package-and-hdr");
        Metrics["donorRefusalCookDelta"] = cooker.CookCount - rejectionCooks;
        if (rejected.Application?.CandidateTeardown is { } candidate)
        {
            Metrics["donorRefusedCandidateCreatedResources"] = candidate.Created;
            Metrics["donorRefusedCandidateLiveResources"] = candidate.Live;
            Metrics["donorRefusedCandidateAllocationBytes"] = candidate.AllocationBytes;
        }
    }
    private static string Hash(byte[] value) => Convert.ToHexStringLower(SHA256.HashData(value));
}
