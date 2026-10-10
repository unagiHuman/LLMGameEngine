using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Focused B2 specification/oracle and opt-in tiny GPU checks. No prior FFT suite is repeated.</summary>
public static class WaterCoastMaterialChecks
{
    private const int N = 8;
    private sealed record Result(string Name, bool Passed, string Detail);
    private sealed class Receipt
    {
        internal readonly List<Result> Checks = [];
        internal readonly List<ForwardNativeResources> Teardowns = [];
        internal readonly Dictionary<string, double> Measurements = new(StringComparer.Ordinal);
        internal void Check(string name, bool passed, string detail)
        { Checks.Add(new(name, passed, detail)); if (!passed) throw new RenderContractException("VERIFY_COAST_MATERIAL_" + name); }
        internal void Reject(string name, Action action, string expectedCode)
        {
            try { action(); }
            catch (RenderContractException error) { Check(name, error.Code == expectedCode, error.Code + "; expected=" + expectedCode); return; }
            catch (ShaderBuildException error) { Check(name, error.Diagnostic.Code == expectedCode, error.Diagnostic.Code + "; expected=" + expectedCode); return; }
            Check(name, false, "Invalid input was accepted.");
        }
        internal void Applied(RenderAuthoringApplyResult result)
        {
            if (result.Application?.CandidateTeardown is { } a) Teardowns.Add(a);
            if (result.Application?.PreviousTeardown is { } b) Teardowns.Add(b);
        }
    }
    public static int Run(string root, string shaders, string output, bool gpu)
    {
        output = Path.GetFullPath(output); if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output); var r = new Receipt(); string? failure = null;
        try { Cpu(r); if (gpu) Gpu(root, shaders, output, r); }
        catch (Exception error) { failure = error.ToString(); Console.Error.WriteLine(error); }
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var w = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            w.WriteStartObject(); w.WriteNumber("schemaVersion", 1); w.WriteString("status", failure is null ? "passed" : "failed");
            w.WriteString("scope", "B2 premultiplied foam age/material-coordinate transport, independently authored flow and fixed-ground wetness; compact event reader regression only. Tiny Windows CoreCLR GPU1; no full old suite, quality, simulation velocity or stable60 certification.");
            w.WriteString("gpuStatus", gpu ? failure is null ? "passed" : "failed" : "not-requested"); w.WriteString("failure", failure);
            w.WriteNumber("checkCount", r.Checks.Count); w.WriteStartArray("checks");
            foreach (var c in r.Checks) { w.WriteStartObject(); w.WriteString("name", c.Name); w.WriteBoolean("passed", c.Passed); w.WriteString("detail", c.Detail); w.WriteEndObject(); }
            w.WriteEndArray(); w.WriteStartObject("measurements"); foreach (var p in r.Measurements) w.WriteNumber(p.Key, p.Value); w.WriteEndObject();
            w.WriteStartArray("teardowns"); foreach (var t in r.Teardowns)
            { w.WriteStartObject(); w.WriteNumber("created", t.Created); w.WriteNumber("destroyed", t.Destroyed); w.WriteNumber("live", t.Live); w.WriteNumber("allocationBytes", t.AllocationBytes); w.WriteEndObject(); }
            w.WriteEndArray(); w.WriteEndObject();
        }
        Console.WriteLine((failure is null ? "passed " : "failed ") + Path.Combine(output, "report.json")); return failure is null ? 0 : 1;
    }

    private static readonly WaterCoastMaterialOptions Options = new()
    {
        Coast = new() { ExportFlowField = true, WettingRate = 4, DryingRate = .5f,
            Foam = new() { Resolution = N, Origin = new(-2, 0, -2), Size = new(4), Boundary = WaterFoamBoundary.Clear,
                MaximumFlowSpeed = 4, ProductionRate = 3, DecayRate = .4f, MaximumDeltaSeconds = .25f } },
        MaximumAgeSeconds = .12f, MaximumMaterialCoordinateMagnitude = 8, MinimumLiveCoverage = 1e-6f
    };
    private static void Cpu(Receipt r)
    {
        Options.Validate(); (Options with { MinimumLiveCoverage = 0 }).Validate();
        r.Check("options-default-and-zero-expiry", new WaterCoastMaterialOptions().MaximumAgeSeconds == 64
            && new WaterCoastMaterialOptions().MaximumMaterialCoordinateMagnitude == 2048
            && new WaterCoastMaterialOptions().MinimumLiveCoverage == 1e-6f, "Defaults are finite declarations; explicitly zero expiry keeps every positive mass.");
        r.Reject("invalid-age", () => (Options with { MaximumAgeSeconds = -1 }).Validate(), "WATER_COAST_MATERIAL_OPTIONS");
        r.Reject("nonfinite-age", () => (Options with { MaximumAgeSeconds = float.NaN }).Validate(), "WATER_COAST_MATERIAL_OPTIONS");
        r.Reject("nonfinite-coordinate-bound", () => (Options with { MaximumMaterialCoordinateMagnitude = float.NaN }).Validate(), "WATER_COAST_MATERIAL_OPTIONS");
        r.Reject("coordinate-bound-smaller-than-domain", () => (Options with { MaximumMaterialCoordinateMagnitude = 3 }).Validate(), "WATER_COAST_MATERIAL_OPTIONS");
        r.Reject("negative-live-coverage", () => (Options with { MinimumLiveCoverage = -.01f }).Validate(), "WATER_COAST_MATERIAL_OPTIONS");
        r.Reject("unbounded-live-coverage", () => (Options with { MinimumLiveCoverage = 1.01f }).Validate(), "WATER_COAST_MATERIAL_OPTIONS");
        r.Reject("unsupported-periodic-material-boundary", () => (Options with { Coast = Options.Coast with { Foam = Options.Coast.Foam with { Boundary = WaterFoamBoundary.Repeat } } }).Validate(), "WATER_COAST_MATERIAL_BOUNDARY");
        double error = 0;
        foreach (var sample in new[] { (0f, 1f, .0625f), (.3f, 0f, .125f), (.8f, .7f, .25f) })
        {
            double a = sample.Item1 * Math.Exp(-Options.Coast.Foam.DecayRate * (double)sample.Item3);
            double b = (1 - a) * (1 - Math.Exp(-Options.Coast.Foam.ProductionRate * (double)sample.Item2 * sample.Item3));
            error = Math.Max(error, Math.Abs(a + b - WaterFoamAuthoring.EvaluateCoverage(sample.Item1, sample.Item2, sample.Item3, Options.Coast.Foam)));
        }
        r.Check("coverage-decomposition-matches-existing-contract", error < 6e-8, "Independent retained/new masses preserve the existing exponential scalar coverage contract; this does not certify the new GPU moments.");
        r.Measurements["cpuCoverageDecompositionMaximumError"] = error;
        // Verify the oracle's sensitive identities before using it against GPU results.
        var initial = Step(new Cell[N * N], .0625f, new(1, 0, 0, 0), initialDelta: .0625);
        var aged = Step(initial, .1875f, new(0, 0, 0, 0));
        r.Check("oracle-birth-age-zero-and-age-cap", initial.Where(c => c.Q > 0).All(c => c.Age == 0)
            && aged.Where(c => c.Q > 0).All(c => Math.Abs(c.Age - Options.MaximumAgeSeconds) < 1e-10), "Reference births have age zero and surviving old mass ages to the explicit cap.");
        var mixed = Sample(initial, 2.25 / N, 3.375 / N);
        r.Check("oracle-mixed-coordinate-is-mass-weighted", mixed.Q > 0 && Math.Abs(mixed.U - .75) < 1e-10,
            "Bilinear premultiplied coordinate moments decode after interpolation; a zero-coverage neighbour adds no coordinate.");
        var expired = Step(initial, .125f, new(0, 0, 0, 0), expiry: 1);
        r.Check("oracle-expiry-clears-only-material-mass", expired.All(c => c.Q == 0 && c.AgeMoment == 0 && c.UMoment == 0 && c.VMoment == 0 && c.Valid && c.Clock == .125),
            "Explicit expiry clears coverage and all moments while retaining the completed clock and fixed-ground state.");
        DetailCpu(r);
    }

    private static readonly WaterFoamMaterialDetailOptions DetailOptions = new()
    { AgeErosionStartSeconds = .05f, AgeErosionEndSeconds = .1f, MaximumAgeCoverageLoss = .5f };
    private static readonly FoamDetailTexture DetailTexture = FoamDetailTexture.Create(32);
    private static void DetailCpu(Receipt r)
    {
        DetailOptions.Validate();
        r.Reject("detail-negative-age-start", () => (DetailOptions with { AgeErosionStartSeconds = -1 }).Validate(), "WATER_FOAM_MATERIAL_DETAIL_OPTIONS");
        r.Reject("detail-empty-age-interval", () => (DetailOptions with { AgeErosionEndSeconds = DetailOptions.AgeErosionStartSeconds }).Validate(), "WATER_FOAM_MATERIAL_DETAIL_OPTIONS");
        r.Reject("detail-unbounded-age-loss", () => (DetailOptions with { MaximumAgeCoverageLoss = 1.1f }).Validate(), "WATER_FOAM_MATERIAL_DETAIL_OPTIONS");
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
        var binding = WaterFoamDetailAuthoring.Bind(b, DetailTexture);
        var sample = new ShaderWaterFoamMaterialSample(g.Constant(.6f), g.Constant(.08f), g.Constant(new Vector2(1, 2)));
        var detail = binding.SampleMaterialCoverage(sample, g.Constant(10f), DetailOptions);
        var program = b.Build("materialDetailCpu", g.Compose(g.Constant(Vector3.Zero), detail)).Program;
        var generated = ComputeShaderAuthoring.Generate(program);
        r.Check("detail-plane-coordinate-public-contract", generated.Success && program.NativeFunctions.Length == 2 && program.Resources.Length == 1
            && program.Nodes.Count(n => n.Operation == "Sample2D") == 2 && program.Parameters.All(p => p.Name == "uv")
            && !program.Nodes.Any(n => n.Semantic == ShaderSemantic.WorldPosition),
            "Two explicit-LOD texture taps and two Native declarations consume numerical material metres/age/footprint, with no clock, flow, History or WorldPosition conversion.");
        r.Check("detail-owned-ir-roundtrip", ShaderProgram.ParseJson(program.CanonicalJson).CanonicalJson == program.CanonicalJson,
            "The new material-coordinate appearance uses the existing typed owned IR.");
        RejectInput("detail-negative-age-expression", (graph, s) => s with { Age = graph.Constant(-1f) }, graph => graph.Constant(0f), "WATER_FOAM_MATERIAL_DETAIL_INPUT");
        RejectInput("detail-negative-footprint", (graph, s) => s, graph => graph.Constant(-1f), "WATER_FOAM_MATERIAL_DETAIL_INPUT");
        RejectInput("detail-coverage-envelope", (graph, s) => s with { Coverage = graph.Constant(1.1f) }, graph => graph.Constant(0f), "WATER_FOAM_MATERIAL_DETAIL_INPUT");
        RejectInput("detail-foreign-coordinate-owner", (graph, s) => s with { MaterialCoordinate = new RenderShaderBuilder(RenderShaderKind.Compute).Graph.Constant(Vector2.Zero) },
            graph => graph.Constant(0f), "SHADER_GRAPH_OWNER");
        void RejectInput(string name, Func<ShaderGraphBuilder, ShaderWaterFoamMaterialSample, ShaderWaterFoamMaterialSample> change,
            Func<ShaderGraphBuilder, ShaderExpr<ShaderFloat>> footprint, string code)
            => r.Reject(name, () =>
            {
                // Each refusal gets a fresh unfrozen owner; a post-Build write cannot mask the intended guard.
                var fresh = new RenderShaderBuilder(RenderShaderKind.Compute); var graph = fresh.Graph;
                var freshBinding = WaterFoamDetailAuthoring.Bind(fresh, DetailTexture);
                var freshSample = new ShaderWaterFoamMaterialSample(graph.Constant(.6f), graph.Constant(.08f), graph.Constant(new Vector2(1, 2)));
                freshBinding.SampleMaterialCoverage(change(graph, freshSample), footprint(graph), DetailOptions);
            }, code);
    }

    private readonly record struct Cell(double Q, double Clock, double Wet, bool Valid, double AgeMoment, double UMoment, double VMoment)
    {
        internal double Age => Q > 0 ? AgeMoment / Q : 0;
        internal double U => Q > 0 ? UMoment / Q : 0;
        internal double V => Q > 0 ? VMoment / Q : 0;
    }
    // Controls=(source gain, source phase, explicit flow U, explicit flow V).
    private static double Source(double u, Vector4 controls)
    { double p = u + controls.Y; p -= Math.Floor(p); return controls.X * (p < .25 ? 1 : p >= .5 && p < .75 ? .4 : 0); }
    private static Cell[] Step(Cell[] old, float time, Vector4 controls, double initialDelta = 0, double? expiry = null)
    {
        var result = new Cell[old.Length]; var foam = Options.Coast.Foam;
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
        {
            int i = y * N + x; var current = old[i]; double u = (x + .5) / N, v = (y + .5) / N;
            if (current.Valid && time == current.Clock) { result[i] = current; continue; }
            bool cold = current.Valid && (time < current.Clock || time - current.Clock > foam.MaximumDeltaSeconds);
            double dt = cold ? 0 : current.Valid ? time - current.Clock : initialDelta;
            var donor = cold ? default : Sample(old, u - controls.Z * dt / foam.Size.X, v - controls.W * dt / foam.Size.Y);
            double a = donor.Q * Math.Exp(-foam.DecayRate * dt), b = (1 - a) * (1 - Math.Exp(-foam.ProductionRate * Source(u, controls) * dt));
            double q = a + b, age = a * Math.Min(donor.Age + dt, Options.MaximumAgeSeconds);
            double coordU = a * donor.U + b * u * foam.Size.X, coordV = a * donor.V + b * v * foam.Size.Y;
            double wet = cold ? 0 : 1 - (1 - current.Wet * Math.Exp(-Options.Coast.DryingRate * dt)) * Math.Exp(-Options.Coast.WettingRate * (u < .5 ? 1 : 0) * dt);
            if (q <= (expiry ?? Options.MinimumLiveCoverage)) q = age = coordU = coordV = 0;
            result[i] = new(q, time, wet, true, age, coordU, coordV);
        }
        return result;
    }
    private static Cell Sample(Cell[] cells, double u, double v)
    {
        if (u < 0 || v < 0 || u >= 1 || v >= 1) return default;
        double sx = Math.Clamp(u * N - .5, 0, N - 1), sy = Math.Clamp(v * N - .5, 0, N - 1);
        int x = (int)Math.Floor(sx), y = (int)Math.Floor(sy); double fx = sx - x, fy = sy - y;
        var a = cells[y * N + x]; var b = cells[y * N + Math.Min(x + 1, N - 1)];
        var c = cells[Math.Min(y + 1, N - 1) * N + x]; var d = cells[Math.Min(y + 1, N - 1) * N + Math.Min(x + 1, N - 1)];
        double M(Func<Cell, double> f) => (f(a) * (1 - fx) + f(b) * fx) * (1 - fy) + (f(c) * (1 - fx) + f(d) * fx) * fy;
        return new(M(c => c.Q), M(c => c.Clock), M(c => c.Wet), a.Valid && b.Valid && c.Valid && d.Valid,
            M(c => c.AgeMoment), M(c => c.UMoment), M(c => c.VMoment));
    }
    private static readonly Vector2[] ReadUvs = [new(-.25f, .25f), new(.5f / N, .5f / N), new(1.25f / N, 3.375f / N),
        new(2.5f / N, 1.5f / N), new(.95f, .6875f), new(1, .5f), new(1.1f, .2f)];
    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    private static ShaderExpr<ShaderFloat3> ReaderWorld(RenderShaderBuilder b)
    {
        var g = b.Graph; string text = "float3(-2.0+4.0*" + F(ReadUvs[^1].X) + ",0.0,-2.0+4.0*" + F(ReadUvs[^1].Y) + ")";
        for (int i = ReadUvs.Length - 2; i >= 0; i--) text = "(uv.x<" + F((i + 1d) / ReadUvs.Length) + "?float3(-2.0+4.0*" + F(ReadUvs[i].X) + ",0.0,-2.0+4.0*" + F(ReadUvs[i].Y) + "):" + text + ")";
        g.EnsureNative(new("coastMaterialReaderWorld", ShaderValueType.Float3, ShaderSemantic.WorldPosition, [new("uv", ShaderValueType.Float2)], text, [ShaderStage.Compute], ["float32"]));
        return g.Call<ShaderFloat3>("coastMaterialReaderWorld", null, ShaderValue.From(g.Input<ShaderFloat2>("uv")));
    }
    private static void Gpu(string root, string shaders, string output, Receipt r)
    {
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook")); var job = new RenderAuthoringJob(cooker);
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")); var settings = new RenderPipelineSettings(16, 16, 16, 16);
        var binding = new ForwardBinding("coast-material", Hash("coast-material-build"), "coast-material-state", Hash("coast-material-state"), Hash("coast-material-assets"), 0, 1, 1);
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddOpaqueMaterial("surface", new(.2f, .4f, .6f, 1), 0, .3f)
            .AddInstance("fixture", "quad", "surface", Matrix4x4.Identity, 1, false).AddCamera("view", ForwardCamera.Patch).BuildFrame(binding, "view", shadowEnabled: false);
        var input = scene.ToForwardFrameInput(); var session = job.CreateSession(paths, settings, effects);
        WaterCoastMaterialComposition? coast = null; RenderShaderParameter<ShaderFloat4>? controls = null;
        RenderStorageBuffer? materialOutput = null, otherOutput = null, eventOutput = null, eventDirectOutput = null, detailOutput = null;
        OceanInteractionTemporalComposition? interaction = null;
        RenderColor Compose(RenderAuthoringComposer c)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
            coast = WaterFoamAuthoring.BuildCoastMaterial(c, "material", (b, uv, world) =>
            {
                controls = b.NumericHistoryInputUniform("materialControl", new Vector4(1, 0, 4, 0)); var g = b.Graph;
                g.EnsureNative(new("materialSourceStripe", ShaderValueType.Float, ShaderSemantic.None, [new("uv", ShaderValueType.Float2), new("c", ShaderValueType.Float4)],
                    "c.x*(frac(uv.x+c.y)<0.25?1.0:(frac(uv.x+c.y)>=0.5&&frac(uv.x+c.y)<0.75?0.4:0.0))", [ShaderStage.Compute], ["float32"]));
                return g.Call<ShaderFloat>("materialSourceStripe", null, ShaderValue.From(uv), ShaderValue.From(controls.Expression));
            }, (b, uv, world) =>
            {
                var g = b.Graph; g.EnsureNative(new("materialGroundContact", ShaderValueType.Float, ShaderSemantic.None, [new("uv", ShaderValueType.Float2)], "uv.x<0.5?1.0:0.0", [ShaderStage.Compute], ["float32"]));
                return g.Call<ShaderFloat>("materialGroundContact", null, ShaderValue.From(uv));
            }, Options, 0, (b, uv, world) => b.Graph.Components<ShaderFloat2>(controls!.Expression, 2, 3));
            var view = c.Forward("scene", "world", "view");
            materialOutput = c.Resources.StorageBuffer("material-reader", new(ReadUvs.Length, 1)); otherOutput = c.Resources.StorageBuffer("material-other", new(ReadUvs.Length, 1));
            var reader = new RenderShaderBuilder(RenderShaderKind.Compute); var rg = reader.Graph; var point = ReaderWorld(reader);
            var material = coast.SampleMaterial(reader, point); var wet = coast.SampleWetness(reader, point); var flow = coast.SampleFlow(reader, point); var coverage = coast.Sample(reader, point);
            rg.EnsureNative(new("materialWitness", ShaderValueType.Float4, ShaderSemantic.None, [new("q", ShaderValueType.Float), new("age", ShaderValueType.Float), new("coord", ShaderValueType.Float2)], "float4(q,age,coord)", [ShaderStage.Compute], ["float32"]));
            rg.EnsureNative(new("materialOtherWitness", ShaderValueType.Float4, ShaderSemantic.None, [new("wet", ShaderValueType.Float), new("flow", ShaderValueType.Float2), new("q", ShaderValueType.Float)], "float4(wet,flow,q)", [ShaderStage.Compute], ["float32"]));
            var read = reader.BuildComputePair("materialReaderMain", new("material", rg.Call<ShaderFloat4>("materialWitness", null, ShaderValue.From(material.Coverage), ShaderValue.From(material.Age), ShaderValue.From(material.MaterialCoordinate))),
                new("other", rg.Call<ShaderFloat4>("materialOtherWitness", null, ShaderValue.From(wet), ShaderValue.From(flow), ShaderValue.From(coverage))));
            r.Check("material-reader-native-budget", read.Program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions, "Public readers compose within the existing Native32 budget.");
            c.ComputePair("material-reader", read, new("material", materialOutput), new("other", otherOutput));
            detailOutput = c.Resources.StorageBuffer("material-detail", new(ReadUvs.Length, 1));
            var db = new RenderShaderBuilder(RenderShaderKind.Compute); var dg2 = db.Graph;
            var materialState = coast.SampleMaterial(db, ReaderWorld(db));
            var detailBinding = WaterFoamDetailAuthoring.Bind(db, DetailTexture);
            var resolvedDetail = detailBinding.SampleMaterialCoverage(materialState, dg2.Constant(10f), DetailOptions);
            dg2.EnsureNative(new("materialDetailWitness", ShaderValueType.Float4, ShaderSemantic.None,
                [new("detail", ShaderValueType.Float), new("q", ShaderValueType.Float), new("age", ShaderValueType.Float)], "float4(detail,q,age,0.0)", [ShaderStage.Compute], ["float32"]));
            var detailShader = db.Build("materialDetailMain", dg2.Call<ShaderFloat4>("materialDetailWitness", null,
                ShaderValue.From(resolvedDetail), ShaderValue.From(materialState.Coverage), ShaderValue.From(materialState.Age)));
            r.Check("detail-gpu-native-budget", detailShader.Program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions,
                "Transported state and the public two-tap detail helper stay inside Native32 without explicit flow/time.");
            c.Compute("material-detail", detailOutput, detailShader);
            interaction = OceanInteractionAuthoring.BuildTemporal(c, "compact-event", Events, EventOptions, EventTime);
            eventOutput = c.Resources.StorageBuffer("compact-event-reader", new(ReadUvs.Length, 1)); eventDirectOutput = c.Resources.StorageBuffer("compact-event-direct", new(ReadUvs.Length, 1));
            var eb = new RenderShaderBuilder(RenderShaderKind.Compute); var eg = eb.Graph; var ew = ReaderWorld(eb);
            eg.EnsureNative(new("materialWorldXZ", ShaderValueType.Float2, ShaderSemantic.None, [new("p", ShaderValueType.Float3, ShaderSemantic.WorldPosition)], "p.xz", [ShaderStage.Compute], ["float32"]));
            var ep = eg.Call<ShaderFloat2>("materialWorldXZ", null, ShaderValue.From(ew)); var es = interaction.Sample(eb, ep);
            var direct = OceanInteractionAuthoring.SampleTemporalExpressions(eb, ep, eg.Constant(EventTime), Events, EventOptions);
            eg.EnsureNative(new("eventWitness", ShaderValueType.Float4, ShaderSemantic.None, [new("gradient", ShaderValueType.Float2), new("rate", ShaderValueType.Float), new("height", ShaderValueType.Float)], "float4(gradient,rate,height)", [ShaderStage.Compute], ["float32"]));
            var er = eb.BuildComputePair("compactEventReaderMain", new("sampled", eg.Call<ShaderFloat4>("eventWitness", null, ShaderValue.From(es.HeightGradient), ShaderValue.From(es.HeightRate), ShaderValue.From(eg.Component(es.Signal, 0)))),
                new("direct", eg.Call<ShaderFloat4>("eventWitness", null, ShaderValue.From(direct.HeightGradient), ShaderValue.From(direct.HeightRate), ShaderValue.From(direct.Height))));
            r.Check("compact-event-reader-two-natives", er.Program.NativeFunctions.Count(n => n.Name is "oceanInteractionTemporalMeta" or "oceanInteractionTemporalGradientRate") == 2
                && er.Program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions, "Compute keeps the two compact reader declarations; direct analytic expressions are an independent witness.");
            c.ComputePair("compact-event-reader", er, new("sampled", eventOutput), new("direct", eventDirectOutput));
            var display = new RenderShaderBuilder(); var dg = display.Graph; var pixel = dg.Sample(display.Buffer("material", materialOutput, TextureFilter.Nearest), dg.Input<ShaderFloat2>("uv"), dg.Constant(0f));
            dg.EnsureNative(new("materialDisplay", ShaderValueType.Float4, ShaderSemantic.LinearColor, [new("p", ShaderValueType.Float4)], "float4(0.2+p.x,0.2+p.y,0.2+0.05*p.z,1.0)", [ShaderStage.Compute], ["float32"]));
            return c.Color("material-display", view.Color, display.Build("materialDisplayMain", dg.Call<ShaderFloat4>("materialDisplay", null, ShaderValue.From(pixel))));
        }
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, Compose, RenderTargetProfile.WindowsLight); r.Applied(applied);
            r.Check("gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var accepted = coast!; var plan = session.ExportColorPipeline();
            r.Check("one-history-and-original-budgets", plan.InspectHistory().Length == 1 && accepted.Field.Extent == new RenderBufferExtent(2 * N, N)
                && accepted.FlowField?.Extent == accepted.Field.Extent && plan.InspectBuffers().Length <= 24 && plan.Inspect().Length <= 24
                && accepted.Shader.Program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions, "One double-width coast history and optional same-pass current flow stay inside the existing Extended24/Native32 limits.");
            var owner = new RenderShaderBuilder(RenderShaderKind.Compute); var foreign = new RenderShaderBuilder(RenderShaderKind.Compute);
            r.Reject("foreign-material-world", () => accepted.SampleMaterial(owner, foreign.Graph.Constant(Vector3.Zero, ShaderSemantic.WorldPosition)), "WATER_COAST_MATERIAL_WORLD");
            r.Reject("material-world-semantic", () => accepted.SampleMaterial(owner, owner.Graph.Constant(Vector3.Zero)), "WATER_COAST_MATERIAL_WORLD");
            long generation = session.InspectColorHistory().Single().Generation; int cooks = cooker.CookCount; long created = session.Resources().Created;
            var expected = new Cell[N * N]; double fieldError = 0, readerError = 0, detailError = 0; float[]? held = null;
            var steps = new (string Name, float Clock, Vector4 Control)[]
            {
                ("cold",0,new(1,0,4,0)), ("birth",.0625f,new(1,0,4,0)), ("forward-half-cell",.125f,new(0,.125f,4,0)),
                ("flow-stopped",.1875f,new(0,.125f,0,0)), ("same-time-flow-reverse",.1875f,new(1,.25f,-4,0)),
                ("reverse-half-cell",.25f,new(0,.125f,-4,0)), ("phase-reverse-and-new-birth",.3125f,new(1,0,0,0)),
                ("rewind",0,new(1,0,-4,0)), ("rebirth",.0625f,new(1,.125f,0,0)), ("long-gap",1,new(1,.25f,4,0)),
                ("after-gap-birth",1.0625f,new(1,.25f,0,0))
            };
            foreach (var step in steps)
            {
                job.SetParameters(session, session.Revision, accepted.PassId, accepted.WithTime(step.Clock).WithParameter(controls!, step.Control));
                expected = Step(expected, step.Clock, step.Control); var draw = session.Draw(input);
                r.Check("ordinary-transfer-zero-" + step.Name, draw.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }, "Only the following explicit tiny tensor diagnosis maps GPU data.");
                var actual = session.ReadPipelineTensor(accepted.Field.ResourceId); var flow = session.ReadPipelineTensor(accepted.FlowField!.ResourceId);
                double e = FieldError(actual, expected); fieldError = Math.Max(fieldError, e);
                bool currentFlow = true;
                for (int i = 0; i < flow.Length; i += 4) currentFlow &= flow[i] == step.Control.Z && flow[i + 1] == step.Control.W && flow[i + 2] == 0 && flow[i + 3] == 1;
                r.Check("independent-full-field-" + step.Name, actual.All(float.IsFinite) && e < .00002 && currentFlow,
                    "Every one of the 128 atlas texels matches independent double donor/production/moment/ground integration; both flow tiles publish current input. max=" + F(e));
                double re = ReaderError(session.ReadPipelineTensor(materialOutput!.ResourceId), session.ReadPipelineTensor(otherOutput!.ResourceId), expected, step.Control);
                readerError = Math.Max(readerError, re); r.Check("independent-public-readers-" + step.Name, re < .00004,
                    "Mass is interpolated before mean age/coordinate decoding; fixed-ground wetness and Clear outside-zero readers agree. max=" + F(re));
                double de = DetailError(session.ReadPipelineTensor(detailOutput!.ResourceId), expected);
                detailError = Math.Max(detailError, de);
                r.Check("material-detail-mean-and-age-" + step.Name, de < .000005,
                    "Large explicit material footprints converge to owned patch/bubble means, with independent age erosion and exact zero source coverage. max=" + F(de));
                if (step.Name == "same-time-flow-reverse") r.Check("same-time-entire-atlas-bit-hold", held!.SequenceEqual(actual), "Changing phase/source/flow at an identical completed clock holds both state tiles exactly; current flow still changes.");
                if (step.Name == "flow-stopped") held = actual;
                if (step.Name is "birth" or "rebirth" or "after-gap-birth") r.Check("fresh-birth-age-zero-" + step.Name,
                    ZeroAgeMoments(actual) && expected.Any(c => c.Q > 0), "A bounded first integration after an empty state creates nonempty age-zero material on the GPU.");
                r.Check("history-generation-held-" + step.Name, session.InspectColorHistory().Single().Generation == generation,
                    "Clock, source phase and explicit flow inputs reuse the same world-state history; shader phase is not used as velocity.");
            }
            r.Measurements["gpuMaterialAtlasMaximumError"] = fieldError; r.Measurements["gpuMaterialReaderMaximumError"] = readerError;
            r.Measurements["gpuMaterialDetailMeanMaximumError"] = detailError;
            r.Check("ordinary-owner-and-cook-reused", cooker.CookCount == cooks && session.Resources().Created == created,
                "All ordinary clock, source phase and flow edits retain the accepted Cook products and GPU owner.");
            CheckCompactEvent(session, interaction!, eventOutput!, eventDirectOutput!, r);
            var before = session.ReadPipelineTensor(accepted.Field.ResourceId); var moved = input with { Scene = input.Scene with { Camera = input.Scene.Camera with { Eye = new(.5f, 0, 4), ViewProjection = Matrix4x4.CreateTranslation(-.25f, 0, 0) } } };
            session.Draw(moved); r.Check("camera-move-holds-world-material", before.SequenceEqual(session.ReadPipelineTensor(accepted.Field.ResourceId))
                && session.InspectColorHistory().Single().Generation == generation, "A camera move at the same clock keeps world foam age/material coordinates bit for bit.");
            RejectCandidate("source-envelope", (b, uv, world) => b.Graph.Constant(1.1f), (b, uv, world) => b.Graph.Constant(Vector2.Zero));
            RejectCandidate("flow-envelope", (b, uv, world) => b.Graph.Constant(0f), (b, uv, world) => b.Graph.Constant(new Vector2(4.1f, 0)));
            var foreignSource = new RenderShaderBuilder(RenderShaderKind.Compute);
            RejectCandidate("foreign-source", (b, uv, world) => foreignSource.Graph.Constant(0f), (b, uv, world) => b.Graph.Constant(Vector2.Zero));
            RejectCandidate("foreign-flow", (b, uv, world) => b.Graph.Constant(0f), (b, uv, world) => foreignSource.Graph.Constant(Vector2.Zero));
            RejectDetailCandidate();
            r.Check("rejected-candidates-retain-owner", session.Resources().Created == created,
                "The accepted GPU owner remains identical after explicit rejected candidates; their separate Cook/teardown observations are retained.");
            var epoch = moved with { Binding = moved.Binding with { RenderEpoch = moved.Binding.RenderEpoch + 1 } };
            session.Draw(epoch); expected = Step(new Cell[N * N], steps[^1].Clock, steps[^1].Control);
            r.Check("epoch-cold-both-tiles", FieldError(session.ReadPipelineTensor(accepted.Field.ResourceId), expected) < .00002
                && session.InspectColorHistory().Single().Generation > generation, "An explicit render epoch restarts both foam material tiles and wetness cold without adding history.");
            var expiryControl = new Vector4(1e-7f, 0, 0, 0); float expiryClock = steps[^1].Clock + .0625f;
            job.SetParameters(session, session.Revision, accepted.PassId, accepted.WithTime(expiryClock).WithParameter(controls!, expiryControl));
            expected = Step(expected, expiryClock, expiryControl); session.Draw(epoch); var expired = session.ReadPipelineTensor(accepted.Field.ResourceId);
            r.Check("explicit-live-coverage-expiry", FieldError(expired, expected) < .00002 && AllMassZero(expired) && expected.Any(c => c.Wet > 0),
                "Sub-threshold newborn coverage expires with all moments zero; fixed-ground wetness and the completed clock still advance.");
            void RejectCandidate(string name, WaterFoamSource source, WaterFoamFlowSource flowSource)
            {
                long revision = session.Revision; var old = session.ReadPipelineTensor(accepted.Field.ResourceId);
                var bad = job.TryApply(session, revision, scene, "world", settings, effects, c =>
                {
                    var view = c.Forward("scene", "world", "view"); WaterFoamAuthoring.BuildCoastMaterial(c, "bad-material", source,
                        (b, uv, world) => b.Graph.Constant(0f), Options, 0, flowSource); return view.Color;
                }, RenderTargetProfile.WindowsLight); r.Applied(bad);
                r.Check("candidate-refused-" + name, !bad.Applied && session.Revision == revision, string.Join(';', bad.Diagnostics.Select(d => d.Code)));
                session.Draw(moved); r.Check("candidate-old-material-retained-" + name, old.SequenceEqual(session.ReadPipelineTensor(accepted.Field.ResourceId)), "Failure preserves the accepted warm state and exact two-tile output.");
            }
            void RejectDetailCandidate()
            {
                long revision = session.Revision; var old = session.ReadPipelineTensor(accepted.Field.ResourceId);
                var bad = job.TryApply(session, revision, scene, "world", settings, effects, c =>
                {
                    var view = c.Forward("scene", "world", "view"); var field = c.Resources.StorageBuffer("bad-detail", new(1, 1));
                    var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph; var age = b.Uniform("badMaterialAge", -1f);
                    var detail = WaterFoamDetailAuthoring.Bind(b, DetailTexture).SampleMaterialCoverage(
                        new(g.Constant(.6f), age.Expression, g.Constant(Vector2.Zero)), g.Constant(.1f), DetailOptions);
                    c.Compute("bad-detail", field, b.Build("badDetailMain", g.Compose(g.Constant(Vector3.Zero), detail))); return view.Color;
                }, RenderTargetProfile.WindowsLight); r.Applied(bad);
                r.Check("detail-runtime-output-guard", !bad.Applied && session.Revision == revision, string.Join(';', bad.Diagnostics.Select(d => d.Code)));
                session.Draw(moved); r.Check("detail-failed-candidate-keeps-material", old.SequenceEqual(session.ReadPipelineTensor(accepted.Field.ResourceId)),
                    "A finite but negative dynamic age is refused by the public detail output guard and preserves both warm material tiles.");
            }
        }
        finally { session.Dispose(); r.Teardowns.Add(session.Resources()); }
        r.Check("all-observed-owners-reclaimed", r.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0), "Initial, accepted and rejected native owners reclaim all observed GPU resources.");
    }
    private static double FieldError(float[] actual, Cell[] cells)
    {
        if (actual.Length != N * N * 8) return double.PositiveInfinity; double error = 0;
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
        {
            var c = cells[y * N + x]; int left = (y * 2 * N + x) * 4, right = left + N * 4;
            double[] values = [c.Q, c.Clock, c.Wet, c.Valid ? 1 : 0, c.AgeMoment, c.UMoment, c.VMoment, 0];
            for (int k = 0; k < 4; k++) { error = Math.Max(error, Math.Abs(actual[left + k] - values[k])); error = Math.Max(error, Math.Abs(actual[right + k] - values[k + 4])); }
        }
        return error;
    }
    private static bool ZeroAgeMoments(float[] actual)
    {
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            if (actual[(y * 2 * N + x + N) * 4] != 0) return false;
        return true;
    }
    private static bool AllMassZero(float[] actual)
    {
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
        {
            int left = (y * 2 * N + x) * 4, right = left + N * 4;
            if (actual[left] != 0 || actual[right] != 0 || actual[right + 1] != 0 || actual[right + 2] != 0 || actual[right + 3] != 0) return false;
        }
        return true;
    }
    private static double ReaderError(float[] material, float[] other, Cell[] cells, Vector4 controls)
    {
        double error = 0; for (int i = 0; i < ReadUvs.Length; i++)
        {
            var uv = ReadUvs[i]; var c = Sample(cells, uv.X, uv.Y); bool inside = uv.X >= 0 && uv.Y >= 0 && uv.X < 1 && uv.Y < 1;
            double[] a = [c.Q, c.Age, c.U, c.V], b = [c.Wet, inside ? controls.Z : 0, inside ? controls.W : 0, c.Q];
            for (int k = 0; k < 4; k++) { error = Math.Max(error, Math.Abs(material[i * 4 + k] - a[k])); error = Math.Max(error, Math.Abs(other[i * 4 + k] - b[k])); }
        }
        return error;
    }
    private static double DetailError(float[] actual, Cell[] cells)
    {
        double error = 0; var o = DetailOptions;
        double Lerp(double a, double b, double t) => a * (1 - t) + b * t;
        for (int i = 0; i < ReadUvs.Length; i++)
        {
            var uv = ReadUvs[i]; var c = Sample(cells, uv.X, uv.Y);
            double ageFade = Math.Clamp((c.Age - o.AgeErosionStartSeconds) / (o.AgeErosionEndSeconds - o.AgeErosionStartSeconds), 0, 1);
            ageFade = ageFade * ageFade * (3 - 2 * ageFade);
            double value = c.Q * (1 - ageFade * o.MaximumAgeCoverageLoss)
                * Lerp(1, DetailTexture.PatchMean, o.BreakupStrength) * Lerp(1, DetailTexture.BubbleMean, o.BubbleStrength);
            double[] expected = [value, c.Q, c.Age, 0];
            for (int k = 0; k < 4; k++) error = Math.Max(error, Math.Abs(actual[i * 4 + k] - expected[k]));
        }
        return error;
    }

    private const float EventTime = .6f;
    private static readonly OceanInteractionOptions EventOptions = new() { Resolution = N, Origin = new(-2), Size = new(4),
        MinimumWavelength = 1, MinimumWidth = .5f, MaximumHeightDisplacement = .2f, MaximumLifetimeSeconds = 3 };
    private static readonly OceanInteractionEvent[] Events = [new() { Kind = OceanInteractionKind.Ring, Position = new(-.25f, .1f),
        Amplitude = .1f, Wavelength = 1.5f, Width = .6f, PropagationSpeed = .8f, DecayRate = .25f, Lifetime = 2 }];
    private static double EventHeight(double x, double z, double time)
    {
        var e = Events[0]; double age = time - e.StartTime; if (age <= 0 || age >= e.Lifetime) return 0;
        double radius = Math.Sqrt((x - e.Position.X) * (x - e.Position.X) + (z - e.Position.Y) * (z - e.Position.Y) + e.Width * e.Width * .01);
        double d = radius - e.PropagationSpeed * age, fade = Math.Sin(Math.PI * age / e.Lifetime);
        return e.Amplitude * Math.Exp(-e.DecayRate * age - d * d / (e.Width * e.Width)) * fade * fade * Math.Cos(2 * Math.PI * d / e.Wavelength);
    }
    private static double EventRate(double x, double z, double time)
    { const double step = .0001; return (EventHeight(x, z, time + step) - EventHeight(x, z, time - step)) / (2 * step); }
    private static double[] EventReference(Vector2 uv, bool sampled)
    {
        double wx = -2 + 4d * uv.X, wz = -2 + 4d * uv.Y;
        if (!sampled)
        {
            const double step = .0001; return [(EventHeight(wx + step, wz, EventTime) - EventHeight(wx - step, wz, EventTime)) / (2 * step),
                (EventHeight(wx, wz + step, EventTime) - EventHeight(wx, wz - step, EventTime)) / (2 * step), EventRate(wx, wz, EventTime), EventHeight(wx, wz, EventTime)];
        }
        double rawX = uv.X * N - .5, rawY = uv.Y * N - .5, sx = Math.Clamp(rawX, 0, N - 1), sy = Math.Clamp(rawY, 0, N - 1);
        int x = (int)Math.Floor(sx), y = (int)Math.Floor(sy); double fx = sx - x, fy = sy - y;
        double V(int dx, int dy, bool rate) { double px = -2 + (Math.Min(x + dx, N - 1) + .5) * .5, py = -2 + (Math.Min(y + dy, N - 1) + .5) * .5; return rate ? EventRate(px, py, EventTime) : EventHeight(px, py, EventTime); }
        double Mix(bool rate) => (V(0, 0, rate) * (1 - fx) + V(1, 0, rate) * fx) * (1 - fy) + (V(0, 1, rate) * (1 - fx) + V(1, 1, rate) * fx) * fy;
        return [rawX <= 0 || rawX >= N - 1 ? 0 : ((V(1, 0, false) - V(0, 0, false)) * (1 - fy) + (V(1, 1, false) - V(0, 1, false)) * fy) * 2,
            rawY <= 0 || rawY >= N - 1 ? 0 : ((V(0, 1, false) - V(0, 0, false)) * (1 - fx) + (V(1, 1, false) - V(1, 0, false)) * fx) * 2, Mix(true), Mix(false)];
    }
    private static void CheckCompactEvent(PipelineDevelopmentSession session, OceanInteractionTemporalComposition interaction, RenderStorageBuffer sampledOutput, RenderStorageBuffer directOutput, Receipt r)
    {
        var sampled = session.ReadPipelineTensor(sampledOutput.ResourceId); var direct = session.ReadPipelineTensor(directOutput.ResourceId); var atlas = session.ReadPipelineTensor(interaction.Field.ResourceId);
        double error = 0; bool padding = true;
        for (int i = 0; i < ReadUvs.Length; i++)
        {
            var a = EventReference(ReadUvs[i], true); var b = EventReference(ReadUvs[i], false);
            for (int k = 0; k < 4; k++) { error = Math.Max(error, Math.Abs(sampled[i * 4 + k] - a[k])); error = Math.Max(error, Math.Abs(direct[i * 4 + k] - b[k])); }
        }
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
        {
            int offset = (y * 2 * N + x + N) * 4; double wx = -2 + (x + .5) * .5, wz = -2 + (y + .5) * .5;
            error = Math.Max(error, Math.Abs(atlas[offset] - EventRate(wx, wz, EventTime))); padding &= atlas[offset + 1] == 0 && atlas[offset + 2] == 0 && atlas[offset + 3] == 0;
        }
        r.Measurements["gpuCompactEventMaximumError"] = error;
        r.Check("compact-event-independent-height-differences", padding && atlas.All(float.IsFinite) && sampled.All(float.IsFinite) && direct.All(float.IsFinite) && error < .00003,
            "The compact reader retains interior four-knot height derivatives, axis-zero clamp boundaries and atlas rate padding; direct expressions match independent scalar height differences. max=" + F(error));
    }
}
