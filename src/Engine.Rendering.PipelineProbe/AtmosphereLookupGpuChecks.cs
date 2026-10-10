using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private const int AtmosphereLookupQueryWidth = 16, AtmosphereLookupQueryHeight = 8;
    private const int AtmosphereLookupWorldProbeWidth = 128;
    // Declared before execution. Table arithmetic and bilinear interpolation are compared with their own double reference;
    // the separate table-vs-direct-column error is recorded rather than treating this small LUT as exact transport.
    private const double AtmosphereLookupAbsoluteTolerance = .0001, AtmosphereLookupRelativeTolerance = .0005;

    private static int AtmosphereLookupGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders")
                || !options.TryAdd(args[i], args[++i])) return 2;
        if (!options.ContainsKey("--output") || !options.ContainsKey("--engine-root") || !options.ContainsKey("--shaders")) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport { Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath! };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            AtmosphereLookupGpuCase(cooker, options["--shaders"], output, "earth-log", new AtmosphereModel(),
                new() { Width = 32, Height = 16, RaySteps = 32 }, report);
            AtmosphereLookupGpuCase(cooker, options["--shaders"], output, "small-linear", new AtmosphereModel(new()
            {
                PlanetRadiusMetres = 1_000f, AtmosphereRadiusMetres = 2_000f, ObserverAltitudeMetres = .01f,
                RayleighScaleHeightMetres = 400f, MieScaleHeightMetres = 80f,
                RayleighScatteringPerMetre = new(.0002f, .0004f, .0008f),
                MieScatteringPerMetre = new(.0001f), MieAbsorptionPerMetre = new(.00005f),
                OzoneAbsorptionPerMetre = new(.0001f, .0002f, .00005f),
                OzoneCentreAltitudeMetres = 500f, OzoneHalfWidthMetres = 200f
            }), new() { Width = 16, Height = 16, RaySteps = 16, HeightMapping = AtmosphereLookupHeightMapping.Linear }, report);
            Check("atmosphere-lookup-gpu-scope", true,
                "Two bounded actual GPU transmittance producers and connected Color/Compute consumers; full texel and bilinear oracles, analytic ground occultation, public world-position solar transmission inside the opaque planet, owned cold restore and ordinary Draw observations. The immutable producer executes each Draw; no dirty-only cache, general sky-quality or performance certification.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport) + "\n");
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json"));
        return report.Status == "passed" ? 0 : 1;
    }

    private static RenderColor AtmosphereLookupTestCompose(RenderAuthoringComposer composer, AtmosphereModel model,
        AtmosphereLookupSettings settings, Action<AtmosphereLookupComposition> capture, float altitudeOffset = 0f)
    {
        var source = composer.Forward("scene", "world", "view");
        var lookup = AtmosphereLookupAuthoring.Build(composer, model, "lookup", settings); capture(lookup);
        // Diagnostic-only retained copy. Production readers consume the frame-transient table directly on the GPU.
        var texels = composer.Resources.StorageBuffer("lookup-texels", new(settings.Width, settings.Height));
        composer.Resources.Copy("lookup-texels", lookup.Buffer, texels);
        var witness = new RenderShaderBuilder(RenderShaderKind.Compute);
        var coordinates = AtmosphereLookupQuery(witness, model, altitudeOffset);
        var transmission = AtmosphereLookupShader.Transmittance(witness.Graph, lookup.Bind(witness),
            coordinates.AltitudeMetres, coordinates.SolarCosine, model, settings);
        var record = composer.Resources.StorageBuffer("lookup-query", new(AtmosphereLookupQueryWidth, AtmosphereLookupQueryHeight));
        composer.Compute("lookup-query", record, witness.Build("atmosphereLookupQuery", witness.Graph.Compose(transmission, witness.Graph.Constant(1f))));
        AtmosphereLookupWorldProbe(composer, lookup);
        var color = new RenderShaderBuilder(); var colorCoordinates = AtmosphereLookupQuery(color, model, altitudeOffset);
        var colorTransmission = AtmosphereLookupShader.Transmittance(color.Graph, lookup.Bind(color),
            colorCoordinates.AltitudeMetres, colorCoordinates.SolarCosine, model, settings);
        return composer.Color("lookup-color", source.Color, color.Build("atmosphereLookupColor",
            color.Graph.Compose(VolumeFogShader.LinearRadiance(color.Graph, colorTransmission), color.Graph.Constant(1f))));
    }

    private static void AtmosphereLookupWorldProbe(RenderAuthoringComposer composer, AtmosphereLookupComposition lookup)
    {
        // Diagnostic-only public consumer: left half is one metre inside the opaque planet; right half is the model observer.
        var shader = new RenderShaderBuilder(RenderShaderKind.Compute); var g = shader.Graph;
        var p = lookup.Model.Parameters;
        g.RegisterNative(new("lookupWorldSolarPosition", ShaderValueType.Float3, ShaderSemantic.WorldPosition,
            [new("uv", ShaderValueType.Float2), new("belowY", ShaderValueType.Float)],
            "(uv.x<0.5?float3(0.0,belowY,0.0):float3(0.0))", [ShaderStage.Compute], ["float32"]));
        var position = g.Call<ShaderFloat3>("lookupWorldSolarPosition", null, ShaderValue.From(g.Input<ShaderFloat2>("uv")),
            ShaderValue.From(g.Constant(-(p.ObserverAltitudeMetres + 1f) / p.MetresPerWorldUnit)));
        var frame = new ShaderAtmosphereGpuFrame(g.Constant(p.SunDirection, ShaderSemantic.WorldDirection),
            g.Constant(p.SolarIrradiance, ShaderSemantic.LinearColor), g.Constant(p.ObserverAltitudeMetres),
            g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition));
        var transmission = AtmosphereGpuShader.SolarTransmittance(g, lookup.Bind(shader), position,
            lookup.Model, lookup.Settings, frame);
        var record = composer.Resources.StorageBuffer("lookup-world-solar", new(AtmosphereLookupWorldProbeWidth, 1));
        composer.Compute("lookup-world-solar", record, shader.Build("atmosphereLookupWorldSolar", g.Compose(transmission, g.Constant(1f))));
    }

    private static ShaderAtmosphereLookupCoordinate AtmosphereLookupQuery(RenderShaderBuilder shader, AtmosphereModel model, float altitudeOffset)
    {
        var g = shader.Graph; var uv = g.Input<ShaderFloat2>("uv");
        float top = model.Parameters.AtmosphereRadiusMetres - model.Parameters.PlanetRadiusMetres;
        g.RegisterNative(new("lookupQueryHeight", ShaderValueType.Float, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("top", ShaderValueType.Float), new("offset", ShaderValueType.Float)],
            "(floor(uv.y*8.0)<1.0?0.0:floor(uv.y*8.0)<2.0?0.001:floor(uv.y*8.0)<3.0?top*0.001:floor(uv.y*8.0)<4.0?top*0.015:floor(uv.y*8.0)<5.0?top*0.1:floor(uv.y*8.0)<6.0?top*0.4:floor(uv.y*8.0)<7.0?top*0.8:top)+offset",
            [ShaderStage.Compute], ["float32"]));
        var height = g.Call<ShaderFloat>("lookupQueryHeight", null, ShaderValue.From(uv), ShaderValue.From(g.Constant(top)),
            ShaderValue.From(shader.Uniform("queryAltitudeOffset", altitudeOffset).Expression));
        g.RegisterNative(new("lookupQueryHorizon", ShaderValueType.Float, ShaderSemantic.None,
            [new("height", ShaderValueType.Float), new("radius", ShaderValueType.Float)],
            "(-sqrt(max(0.0,height*(2.0*radius+height)))/(radius+height))", [ShaderStage.Compute], ["float32"]));
        var horizon = g.Call<ShaderFloat>("lookupQueryHorizon", null, ShaderValue.From(height), ShaderValue.From(g.Constant(model.Parameters.PlanetRadiusMetres)));
        g.RegisterNative(new("lookupQueryCosine", ShaderValueType.Float, ShaderSemantic.None,
            [new("uv", ShaderValueType.Float2), new("horizon", ShaderValueType.Float)],
            "clamp(floor(uv.x*16.0)<1.0?-1.0:floor(uv.x*16.0)<2.0?-0.5:floor(uv.x*16.0)<3.0?horizon-0.0001:floor(uv.x*16.0)<4.0?horizon-0.00001:floor(uv.x*16.0)<5.0?horizon+0.00001:floor(uv.x*16.0)<6.0?horizon+0.0001:floor(uv.x*16.0)<7.0?horizon+0.001:floor(uv.x*16.0)<8.0?horizon+0.01:floor(uv.x*16.0)<9.0?-0.001:floor(uv.x*16.0)<10.0?0.0:floor(uv.x*16.0)<11.0?0.05:floor(uv.x*16.0)<12.0?0.2:floor(uv.x*16.0)<13.0?0.6:floor(uv.x*16.0)<14.0?0.95:floor(uv.x*16.0)<15.0?0.999:1.0,-1.0,1.0)",
            [ShaderStage.Compute], ["float32"]));
        return new(height, g.Call<ShaderFloat>("lookupQueryCosine", null, ShaderValue.From(uv), ShaderValue.From(horizon)));
    }

    private static AtmosphereLookupCoordinate AtmosphereLookupExpectedQuery(int x, int y, AtmosphereModel model)
    {
        float top = model.Parameters.AtmosphereRadiusMetres - model.Parameters.PlanetRadiusMetres;
        float height = y switch { 0 => 0f, 1 => .001f, 2 => top * .001f, 3 => top * .015f,
            4 => top * .1f, 5 => top * .4f, 6 => top * .8f, _ => top };
        float radius = model.Parameters.PlanetRadiusMetres;
        float horizon = -MathF.Sqrt(height * (2f * radius + height)) / (radius + height);
        float cosine = x switch { 0 => -1f, 1 => -.5f, 2 => horizon - .0001f, 3 => horizon - .00001f,
            4 => horizon + .00001f, 5 => horizon + .0001f, 6 => horizon + .001f, 7 => horizon + .01f,
            8 => -.001f, 9 => 0f, 10 => .05f, 11 => .2f, 12 => .6f, 13 => .95f, 14 => .999f, _ => 1f };
        return new(height, Math.Clamp(cosine, -1f, 1f));
    }

    private static void AtmosphereLookupGpuCase(ShaderDevelopmentCooker cooker, string shaders, string output,
        string caseId, AtmosphereModel model, AtmosphereLookupSettings lookupSettings, PipelineReport report)
    {
        string caseOutput = Path.Combine(output, caseId); Directory.CreateDirectory(caseOutput);
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var settings = new RenderPipelineSettings(AtmosphereWidth, AtmosphereHeight, AtmosphereWidth, AtmosphereHeight);
        var job = new RenderAuthoringJob(cooker); var scene = AtmosphereScene(report.BuildHash); var input = scene.ToForwardFrameInput();
        using var session = job.CreateSession(paths, settings, effects); report.Device = session.DeviceInfo;
        AtmosphereLookupComposition? lookup = null;
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                c => AtmosphereLookupTestCompose(c, model, lookupSettings, l => lookup = l), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(applied, report);
            Check(caseId + "-lookup-public-apply", applied.Applied, applied.Diagnostics.FirstOrDefault()?.Code ?? "Public LUT producer, bilinear consumers and world-position solar transmission applied.");
            var frame = applied.Application!.Frame!; var plan = applied.Build!.RequirePlan();
            Check(caseId + "-lookup-executed-dependency", frame.Graph.Passes.Any(p => p.Id == lookup!.PassId)
                && frame.Graph.Passes.Any(p => p.Id == "user-lookup-query") && frame.Graph.Passes.Any(p => p.Id == "user-lookup-color")
                && frame.Graph.Passes.Any(p => p.Id == "user-lookup-texels")
                && frame.Graph.Passes.Any(p => p.Id == "user-lookup-world-solar")
                && plan.InspectBuffers().Length == 4 && lookup!.Buffer.Format == RenderBufferFormat.Rgba32Float
                && lookup.Buffer.Extent == new RenderBufferExtent(lookupSettings.Width, lookupSettings.Height)
                && lookup.Buffer.Lifetime == RenderResourceLifetime.FrameTransient && lookupSettings.LogicalBytes <= 16_384,
                "The frame-transient float4 GPU LUT is explicitly produced before connected Color/Compute readers; one retained Copy is an explicit diagnostic witness, with no CPU table upload.");
            string[] resources = ["user-buffer-lookup-texels", "user-buffer-lookup-query", "user-color-lookup-color", "user-buffer-lookup-world-solar"];
            var tensors = resources.ToDictionary(r => r, session.ReadPipelineTensor, StringComparer.Ordinal);
            AtmosphereLookupGpuOracles(caseId, model, lookup!.Reference, tensors[resources[0]], tensors[resources[1]], tensors[resources[2]], tensors[resources[3]]);
            SaveCompositionCapture(caseId + "-lookup", frame, report, caseOutput);
            foreach (var tensor in tensors)
                File.WriteAllBytes(Path.Combine(caseOutput, tensor.Key + ".f32"), MemoryMarshal.AsBytes(tensor.Value.AsSpan()).ToArray());
            File.WriteAllText(Path.Combine(caseOutput, "source.txt"), lookup.SourceHash + "\n"
                + "producer=each-Draw\nformat=RGBA32F\nwidth=" + lookupSettings.Width + "\nheight=" + lookupSettings.Height
                + "\nsteps=" + lookupSettings.RaySteps + "\nheightMapping=" + lookupSettings.HeightMapping
                + "\nlifetime=FrameTransient\nretained-texel-copy=diagnostic-only\nworld-solar-probe=128x1;left=planet-inside-1m;right=model-observer;diagnostic-only\n");
            var changedSun = new AtmosphereModel(model.Parameters with { SunDirection = Vector3.UnitX,
                SolarIrradiance = new(7f, 3f, 11f), ObserverAltitudeMetres = 10f });
            Check(caseId + "-lookup-extinction-source-identity", lookup.SourceHash == new AtmosphereLookupReference(changedSun, lookupSettings).SourceHash,
                "Transmittance source identity excludes sun direction, solar energy and observer altitude; consumer parameters do not redefine the medium table.");
            long created = session.Resources().Created;
            var draw = session.Draw(input);
            Check(caseId + "-lookup-ordinary-draw-gpu-only", draw.ColorRgba.Length == 0
                && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 } && session.Resources().Created == created,
                "Ordinary Draw executes/reuses the immutable LUT and consumers with no image readback, CPU image transfer or native creation.");
            byte[] payload = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(caseOutput, "lookup.dpv"), payload);
            var owned = DevelopmentPipelinePackage.Load(payload);
            Check(caseId + "-lookup-owned-closure-budget", payload.Length <= DevelopmentPipelinePackage.MaximumBytes
                && owned.ColorPipeline!.InspectBuffers().Any(b => b.Resource == lookup.Buffer.ResourceId
                    && b.Extent == lookup.Buffer.Extent && b.Format == RenderBufferFormat.Rgba32Float && b.Lifetime == RenderResourceLifetime.FrameTransient)
                && owned.ColorPipeline!.InspectBuffers().Any(b => b.Resource == "user-buffer-lookup-world-solar"
                    && b.Extent == new RenderBufferExtent(AtmosphereLookupWorldProbeWidth, 1)
                    && b.Format == RenderBufferFormat.Rgba32Float && b.Lifetime == RenderResourceLifetime.Retained)
                && payload.AsSpan(0, 4).SequenceEqual("DPV6"u8),
                "Owned shader products, numerical extent and transient producer/consumer topology use existing compressed DPV6 within the unchanged limit: " + payload.Length + " bytes.");
            long revision = session.Revision;
            var invalid = job.TryApply(session, revision, scene, "world", settings, effects,
                c => AtmosphereLookupTestCompose(c, model, lookupSettings, _ => { },
                    -(model.Parameters.AtmosphereRadiusMetres - model.Parameters.PlanetRadiusMetres)), RenderTargetProfile.WindowsLight);
            AtmosphereTeardowns(invalid, report);
            Check(caseId + "-lookup-invalid-domain-retains-accepted", !invalid.Applied
                && invalid.Application?.CandidateTeardown is { Live: 0, AllocationBytes: 0 } && session.Revision == revision
                && job.SaveCurrent(session).SequenceEqual(payload) && session.Capture(input).ColorRgba.SequenceEqual(frame.ColorRgba)
                && tensors.All(t => MemoryMarshal.AsBytes(session.ReadPipelineTensor(t.Key).AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(t.Value.AsSpan()))),
                "An actual GPU negative-altitude lookup rejects the candidate and retains Revision, owned products, pixels and every tensor: "
                + (invalid.Diagnostics.FirstOrDefault()?.Code ?? "missing diagnostic"));
            string cookPath = Path.GetFullPath(Path.Combine(output, "cook")), detachedPath = Path.GetFullPath(Path.Combine(output, "cook-detached"));
            string outputPrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(output)) + Path.DirectorySeparatorChar;
            if (!cookPath.StartsWith(outputPrefix, StringComparison.OrdinalIgnoreCase) || !detachedPath.StartsWith(outputPrefix, StringComparison.OrdinalIgnoreCase))
                throw new RenderContractException("VERIFY_ATMOSPHERE_LOOKUP_COOK_PATH");
            int cooks = cooker.CookCount; Directory.Move(cookPath, detachedPath);
            try
            {
                using var restored = owned.CreateRenderer();
                try
                {
                    var cold = restored.CaptureComposition(scene, "world");
                    Check(caseId + "-lookup-owned-compiler-free-cold", cold.ColorRgba.SequenceEqual(frame.ColorRgba) && cooker.CookCount == cooks
                        && tensors.All(t => MemoryMarshal.AsBytes(restored.ReadPipelineTensor(t.Key).AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(t.Value.AsSpan()))),
                        "A fresh GPU renderer regenerates the LUT and reproduces full numerical tensors/display pixels while the original Cook folder is absent, with no compiler call.");
                }
                finally { restored.Dispose(); report.Teardowns.Add(restored.Resources()); }
            }
            finally { Directory.Move(detachedPath, cookPath); }
        }
        finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
        Check(caseId + "-lookup-native-resources-returned", report.Teardowns.Count > 0
            && report.Teardowns.All(r => r.Created == r.Destroyed && r.Live == 0 && r.AllocationBytes == 0),
            "Accepted, rejected and compiler-free cold GPU owners return every tracked native resource and allocation.");
    }

    private static void AtmosphereLookupGpuOracles(string caseId, AtmosphereModel model, AtmosphereLookupReference reference,
        float[] table, float[] query, float[] color, float[] worldSolar)
    {
        var settings = reference.Settings;
        Check(caseId + "-lookup-tensor-shapes", table.Length == settings.Width * settings.Height * 4
            && query.Length == AtmosphereLookupQueryWidth * AtmosphereLookupQueryHeight * 4
            && color.Length == AtmosphereWidth * AtmosphereHeight * 4
            && worldSolar.Length == AtmosphereLookupWorldProbeWidth * 4,
            "Producer, bilinear Color/Compute consumers and the diagnostic world-position solar consumer have their actual independent extents.");
        bool tablePassed = true, queryPassed = true, colorPassed = true, alphaExact = true, groundExact = true;
        var expectedQueries = new Vector3[AtmosphereLookupQueryWidth * AtmosphereLookupQueryHeight];
        double tableError = 0d, queryError = 0d, colorError = 0d, interpolationError = 0d, directColumnError = 0d;
        int blocked = 0, visible = 0, spectral = 0;
        static bool Within(float actual, float expected) => float.IsFinite(actual)
            && Math.Abs(actual - expected) <= AtmosphereLookupAbsoluteTolerance + AtmosphereLookupRelativeTolerance * Math.Abs(expected);
        for (int y = 0; y < settings.Height; y++) for (int x = 0; x < settings.Width; x++)
        {
            Vector4 expected = reference.Texel(x, y); int index = (y * settings.Width + x) * 4;
            float[] components = [expected.X, expected.Y, expected.Z];
            for (int c = 0; c < 3; c++)
            { tableError = Math.Max(tableError, Math.Abs(table[index + c] - components[c])); tablePassed &= Within(table[index + c], components[c]); }
            alphaExact &= table[index + 3] == 1f;
            // The x=0 tangent column is intentionally a non-occluded limit; compare physical ground masking through the consumer below.
            if (x > 0)
            {
                var coordinate = reference.TexelCoordinate(x, y);
                Vector3 direct = reference.Transmittance(coordinate.AltitudeMetres, coordinate.SolarCosine);
                directColumnError = Math.Max(directColumnError, Math.Max(Math.Abs(table[index] - direct.X),
                    Math.Max(Math.Abs(table[index + 1] - direct.Y), Math.Abs(table[index + 2] - direct.Z))));
                tablePassed &= Within(table[index], direct.X) && Within(table[index + 1], direct.Y) && Within(table[index + 2], direct.Z);
            }
        }
        for (int y = 0; y < AtmosphereLookupQueryHeight; y++) for (int x = 0; x < AtmosphereLookupQueryWidth; x++)
        {
            var coordinate = AtmosphereLookupExpectedQuery(x, y, model);
            Vector3 expected = reference.Lookup(coordinate.AltitudeMetres, coordinate.SolarCosine);
            expectedQueries[y * AtmosphereLookupQueryWidth + x] = expected;
            Vector3 direct = reference.Transmittance(coordinate.AltitudeMetres, coordinate.SolarCosine);
            int index = (y * AtmosphereLookupQueryWidth + x) * 4; float[] components = [expected.X, expected.Y, expected.Z];
            for (int c = 0; c < 3; c++)
            { queryError = Math.Max(queryError, Math.Abs(query[index + c] - components[c])); queryPassed &= Within(query[index + c], components[c]); }
            alphaExact &= query[index + 3] == 1f;
            interpolationError = Math.Max(interpolationError, Math.Max(Math.Abs(expected.X - direct.X),
                Math.Max(Math.Abs(expected.Y - direct.Y), Math.Abs(expected.Z - direct.Z))));
            if (reference.GroundOccluded(coordinate.AltitudeMetres, coordinate.SolarCosine))
            { blocked++; groundExact &= query[index] == 0f && query[index + 1] == 0f && query[index + 2] == 0f; }
            else { visible++; if (MathF.Abs(expected.X - expected.Z) > .01f) spectral++; }
        }
        for (int y = 0; y < AtmosphereHeight; y++) for (int x = 0; x < AtmosphereWidth; x++)
        {
            int qx = Math.Min(AtmosphereLookupQueryWidth - 1, x * AtmosphereLookupQueryWidth / AtmosphereWidth);
            int qy = Math.Min(AtmosphereLookupQueryHeight - 1, y * AtmosphereLookupQueryHeight / AtmosphereHeight);
            Vector3 expected = expectedQueries[qy * AtmosphereLookupQueryWidth + qx];
            int index = (y * AtmosphereWidth + x) * 4; float[] components = [expected.X, expected.Y, expected.Z];
            for (int c = 0; c < 3; c++)
            { colorError = Math.Max(colorError, Math.Abs(color[index + c] - components[c])); colorPassed &= Within(color[index + c], components[c]); }
            alphaExact &= color[index + 3] == 1f;
        }
        string tolerance = "absolute=" + AtmosphereLookupAbsoluteTolerance + "; relative=" + AtmosphereLookupRelativeTolerance;
        Check(caseId + "-lookup-all-gpu-texels", tablePassed && alphaExact,
            "Every float4 table texel agrees with independent double quadrature; alpha is exact one. max error=" + tableError
            + "; non-tangent direct-column max=" + directColumnError + "; " + tolerance);
        Check(caseId + "-lookup-bilinear-compute", queryPassed && visible > 0 && spectral > 0,
            "128 connected GPU bilinear queries include 1mm altitude, top boundary, zenith and directions on both sides of the horizon. max GPU/reference="
            + queryError + "; table/direct-column interpolation error=" + interpolationError + "; " + tolerance);
        Check(caseId + "-lookup-bilinear-color", colorPassed,
            "Actual linear HDR Color consumer reads the same GPU LUT across the 96x64 view. max GPU/reference=" + colorError + "; " + tolerance);
        Check(caseId + "-lookup-analytic-ground", groundExact && blocked > 0 && visible > 0,
            "Independent spherical ground test identifies " + blocked + " blocked and " + visible + " visible queries; every blocked GPU RGB is exact zero.");
        bool worldGroundExact = true, worldObserverPassed = true, worldAlphaExact = true;
        double worldError = 0d;
        Vector3 observerExpected = reference.Lookup(model.Parameters.ObserverAltitudeMetres, model.Parameters.SunDirection.Y);
        float[] observerComponents = [observerExpected.X, observerExpected.Y, observerExpected.Z];
        for (int x = 0; x < AtmosphereLookupWorldProbeWidth; x++)
        {
            int index = x * 4; worldAlphaExact &= worldSolar[index + 3] == 1f;
            for (int c = 0; c < 3; c++)
                if (x < AtmosphereLookupWorldProbeWidth / 2) worldGroundExact &= worldSolar[index + c] == 0f;
                else
                {
                    worldError = Math.Max(worldError, Math.Abs(worldSolar[index + c] - observerComponents[c]));
                    worldObserverPassed &= Within(worldSolar[index + c], observerComponents[c]);
                }
        }
        Check(caseId + "-lookup-public-world-solar-opaque-planet", worldGroundExact && worldObserverPassed && worldAlphaExact,
            "Public AtmosphereGpuShader.SolarTransmittance consumes this same GPU LUT: 64 world points one metre inside the opaque planet return exact zero, "
            + "64 model-observer points agree with independent reference.Lookup(observer, SunDirection.Y), and all alpha is exact one. max observer error="
            + worldError + "; " + tolerance);
    }
}
