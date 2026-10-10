using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>A focused standalone fixture. No existing suite, sample, baseline or acceptance limit is changed.</summary>
public static class OceanSurfaceTemporalChecks
{
    private const int Width = 9, Height = 7;
    private sealed record Result(string Name, bool Passed, string Detail);
    private sealed class Receipt
    {
        internal readonly List<Result> Checks = [];
        internal readonly List<ForwardNativeResources> Teardowns = [];
        internal readonly Dictionary<string, double> Measurements = new(StringComparer.Ordinal);
        internal void Check(string name, bool passed, string detail)
        {
            Checks.Add(new(name, passed, detail));
            if (!passed) throw new RenderContractException("VERIFY_OCEAN_TEMPORAL_" + name);
        }
        internal void Reject(string name, Action action)
        {
            try { action(); }
            catch (RenderContractException error) { Check(name, true, error.Code); return; }
            catch (ShaderBuildException error) { Check(name, true, error.Diagnostic.Code); return; }
            Check(name, false, "An invalid expression was accepted.");
        }
        internal void Applied(RenderAuthoringApplyResult result)
        {
            if (result.Application?.CandidateTeardown is { } candidate) Teardowns.Add(candidate);
            if (result.Application?.PreviousTeardown is { } previous) Teardowns.Add(previous);
        }
    }

    /// <summary>Output must be a new directory. GPU work is opt-in and must run serially with other GPU fixtures.</summary>
    public static int Run(string root, string shaders, string output, bool gpu)
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var receipt = new Receipt(); string? failure = null;
        try
        {
            Cpu(receipt); CpuCoastalAndEvents(receipt);
            if (gpu) { Gpu(root, shaders, output, receipt); GpuCoastalAndEvents(root, shaders, output, receipt); }
        }
        catch (Exception error) { failure = error.ToString(); Console.Error.WriteLine(error); }
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1);
            writer.WriteString("status", failure is null ? "passed" : "failed");
            writer.WriteString("scope", "Independent decoded-spectrum double DFT, finite time differences, local bilinear cell derivatives and public temporal modifiers. Tiny Windows CoreCLR GPU1 fixture; no full prior suite, image quality, simulation fluid velocity or stable60 certification.");
            writer.WriteString("gpuStatus", gpu ? failure is null ? "passed" : "failed" : "not-requested");
            writer.WriteString("failure", failure); writer.WriteNumber("checkCount", receipt.Checks.Count);
            writer.WriteStartArray("checks");
            foreach (var check in receipt.Checks)
            { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteBoolean("passed", check.Passed); writer.WriteString("detail", check.Detail); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteStartObject("measurements");
            foreach (var pair in receipt.Measurements) writer.WriteNumber(pair.Key, pair.Value);
            writer.WriteEndObject(); writer.WriteStartArray("teardowns");
            foreach (var teardown in receipt.Teardowns)
            {
                writer.WriteStartObject(); writer.WriteNumber("created", teardown.Created); writer.WriteNumber("destroyed", teardown.Destroyed);
                writer.WriteNumber("live", teardown.Live); writer.WriteNumber("allocationBytes", teardown.AllocationBytes); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        Console.WriteLine((failure is null ? "passed " : "failed ") + Path.Combine(output, "report.json"));
        return failure is null ? 0 : 1;
    }

    private static OceanFftDefinition Fft(float speed = .7f, float choppy = .2f) => OceanFftAuthoring.Build(new()
    {
        Resolution = 8, ButterflyStagesPerPass = 2, Size = new(5, 4), Origin = new(.3f, .02f, -.2f),
        MaximumAmplitude = .6f, WindDirection = new(1, .3f), WindSpeed = 12, Seed = 7,
        TimeScale = speed, Choppiness = choppy
    });

    private static void Cpu(Receipt r)
    {
        double rateError = 0, differenceError = 0;
        foreach (float speed in new[] { 0f, .7f, -.7f })
        foreach (float choppy in new[] { 0f, .2f })
        {
            var fft = Fft(speed, choppy); var coefficients = Decode(fft);
            foreach (float time in new[] { -.25f, .37f, 6f })
            foreach (var uv in new[] { new Vector2(.17f, .31f), new(.61f, .78f), new(0, .5f) })
            {
                var expected = Dft(fft, coefficients, uv.X, uv.Y, time, derivative: true);
                var actual = fft.EvaluateParameterTimeDerivative(uv, time);
                rateError = Math.Max(rateError, Vector3.Distance(actual, expected));
                const float epsilon = .002f;
                float before = time - epsilon, after = time + epsilon;
                // The actual f32 timestamps determine the denominator; epsilon is not exact after rounding.
                var difference = (fft.Evaluate(uv, after).Position - fft.Evaluate(uv, before).Position) / (after - before);
                differenceError = Math.Max(differenceError, Vector3.Distance(actual, difference));
                if (speed == 0) r.Check("zero-clock-" + choppy + "-" + time + "-" + uv, actual == Vector3.Zero,
                    "A static phase returns zero parameter derivative; no slope/phase-speed proxy is substituted.");
            }
            var left = fft.EvaluateParameterTimeDerivative(new(0, .37f), .43f);
            var right = fft.EvaluateParameterTimeDerivative(new(1, .37f), .43f);
            r.Check("periodic-rate-" + speed + "-" + choppy, Vector3.Distance(left, right) < 1e-6,
                "Duplicate periodic endpoints share rate, although rest position differs by the patch size.");
            r.Reject("rate-time-domain-" + speed + "-" + choppy,
                () => fft.EvaluateParameterTimeDerivative(Vector2.Zero, float.PositiveInfinity));
        }
        r.Measurements["cpuDftRateMaximumError"] = rateError;
        r.Measurements["cpuTimeDifferenceMaximumError"] = differenceError;
        r.Check("independent-decoded-dft-rate", rateError < 2e-6,
            "Decode the immutable signed16 RGBA8 seed using its declared scale, evolve each mode independently in double complex arithmetic, and sum i*omega times its two phase terms. max=" + F(rateError));
        r.Check("independent-position-time-difference", differenceError < .0004,
            "Existing position evaluation, including choppy displacement, agrees with the new derivative at fixed parameter. max=" + F(differenceError));

        // A moving, non-diagonal parameter map with static spatially varying taper separates
        // fixed-parameter derivatives from fixed-world derivatives. Newton inversion below uses
        // independently evaluated positions at both timestamps, not the rate conversion itself.
        const double px = .21, pz = -.31, instant = .37;
        var affine = Modify(Analytic(px, pz, instant), new((float)px, 0, (float)pz), instant);
        var target = new Vector2(affine.Position.X, affine.Position.Z);
        var fixedWorldRate = OceanSurfaceTemporalAuthoring.EvaluateFixedWorldHeightRate(affine.X, affine.Z, affine.Rate);
        double AtFixedWorld(double time)
        {
            double x = px, z = pz;
            for (int iteration = 0; iteration < 12; iteration++)
            {
                var value = Modify(Analytic(x, z, time), new((float)x, 0, (float)z), time);
                double ex = value.Position.X - target.X, ez = value.Position.Z - target.Y;
                x -= (value.Z.Z * ex - value.Z.X * ez) / value.J;
                z -= (-value.X.Z * ex + value.X.X * ez) / value.J;
            }
            var final = Modify(Analytic(x, z, time), new((float)x, 0, (float)z), time);
            r.Check("inverse-residual-" + time, Vector2.Distance(new(final.Position.X, final.Position.Z), target) < 2e-6,
                "The independent nearby-time solve returns to the same world XZ.");
            return final.Position.Y;
        }
        const double dt = .002;
        double inverseDifference = (AtFixedWorld(instant + dt) - AtFixedWorld(instant - dt)) / (2 * dt);
        r.Measurements["cpuFixedWorldInverseDifferenceError"] = Math.Abs(fixedWorldRate - inverseDifference);
        r.Check("fixed-world-inverse-time-difference", Math.Abs(fixedWorldRate - inverseDifference) < .0002,
            "The generic rate agrees with fixed-world inverse mapping, rather than the moving parameter's vertical derivative. max=" + F(Math.Abs(fixedWorldRate - inverseDifference)));
        r.Check("fixed-world-and-parametric-distinct", Math.Abs(fixedWorldRate - affine.Rate.Y) > .0001,
            "Horizontal movement through the height gradient is observable and cannot be omitted.");
        r.Reject("cpu-singular-jacobian", () => OceanSurfaceTemporalAuthoring.EvaluateFixedWorldHeightRate(Vector3.UnitX, Vector3.UnitX, Vector3.UnitY));
        r.Reject("cpu-folded-jacobian", () => OceanSurfaceTemporalAuthoring.EvaluateFixedWorldHeightRate(Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY));
        r.Reject("cpu-nonfinite-derivative", () => OceanSurfaceTemporalAuthoring.EvaluateFixedWorldHeightRate(Vector3.UnitX, Vector3.UnitZ, new(float.NaN, 0, 0)));

        var builder = new RenderShaderBuilder(RenderShaderKind.Compute); var g = builder.Graph;
        var surface = new OceanSurfaceTemporalExpressions(new(g.Constant(new Vector3(.2f, .1f, -.4f)),
            g.Constant(new Vector3(1.1f, .3f, -.08f)), g.Constant(new Vector3(.06f, -.2f, .94f))), g.Constant(new Vector3(.03f, -.12f, .07f)));
        var tapered = OceanSurfaceTemporalAuthoring.BlendHorizontal(builder, g.Constant(Vector3.Zero), surface, g.Constant(.7f), g.Constant(new Vector2(.04f, -.02f)));
        var replaced = OceanSurfaceTemporalAuthoring.SetWorldHeight(builder, tapered, g.Constant(.2f), g.Constant(new Vector2(.12f, -.08f)), g.Constant(.03f));
        var detailed = OceanSurfaceTemporalAuthoring.AddWorldHeight(builder, replaced, g.Constant(.001f), g.Constant(new Vector2(.02f, .01f)), g.Constant(-.005f));
        var definition = builder.Build("temporalContract", g.Compose(detailed.ParameterTimeDerivative,
            OceanSurfaceTemporalAuthoring.FixedWorldHeightRate(builder, detailed)));
        r.Check("ordinary-typed-ir-budget", ComputeShaderAuthoring.Generate(definition.Program).Success
            && definition.Program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions
            && definition.Program.Nodes.Length < ShaderGraphBuilder.MaximumNodes && definition.Program.Resources.Length == 0,
            "The temporal composition is an ordinary pure graph with no resource, clock, History or implicit simulation velocity.");
        r.Check("ordinary-ir-roundtrip", ShaderProgram.ParseJson(definition.Program.CanonicalJson).CanonicalJson == definition.Program.CanonicalJson,
            "The same declaration restores through the existing IR format.");
        var worldBuilder = new RenderShaderBuilder(RenderShaderKind.Compute); var worldGraph = worldBuilder.Graph;
        var worldSurface = new OceanSurfaceTemporalExpressions(new(worldGraph.Constant(new Vector3(.2f, .1f, -.4f), ShaderSemantic.WorldPosition),
            worldGraph.Constant(new Vector3(1.1f, .3f, -.08f)), worldGraph.Constant(new Vector3(.06f, -.2f, .94f))), worldGraph.Constant(new Vector3(.03f, -.12f, .07f)));
        var worldMotion = OceanSurfaceTemporalAuthoring.ToWorldHeight(worldBuilder, worldSurface);
        var worldDefinition = worldBuilder.Build("temporalWorldPosition", worldGraph.Compose(worldSurface.ParameterTimeDerivative, worldMotion.Height));
        r.Check("explicit-world-position-height", ComputeShaderAuthoring.Generate(worldDefinition.Program).Success && worldMotion.Height.Semantic == ShaderSemantic.None,
            "WorldPosition stays semantic WorldPosition until explicit scalar height extraction; it is never packed into a numeric Float4 without conversion.");
        var foreign = new RenderShaderBuilder(RenderShaderKind.Compute);
        r.Reject("foreign-parameter-derivative", () => OceanSurfaceTemporalAuthoring.FixedWorldHeightRate(builder,
            surface with { ParameterTimeDerivative = foreign.Graph.Constant(Vector3.Zero) }));
        r.Reject("foreign-height-rate", () => OceanSurfaceTemporalAuthoring.AddWorldHeight(builder, surface, g.Constant(0f), g.Constant(Vector2.Zero), foreign.Graph.Constant(0f)));
        r.Reject("foreign-fade", () => OceanSurfaceTemporalAuthoring.BlendHorizontal(builder, g.Constant(Vector3.Zero), surface, foreign.Graph.Constant(.5f), g.Constant(Vector2.Zero)));
        r.Reject("derivative-semantic", () => OceanSurfaceTemporalAuthoring.FixedWorldHeightRate(builder,
            surface with { ParameterTimeDerivative = g.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal) }));
        r.Reject("default-temporal-result", () => OceanSurfaceTemporalAuthoring.FixedWorldHeightRate(builder, default));
        var wrongStage = new RenderShaderBuilder(RenderShaderKind.Color);
        r.Reject("wrong-stage", () => OceanSurfaceTemporalAuthoring.FixedWorldHeightRate(wrongStage, default));
    }

    private static Complex[] Decode(OceanFftDefinition recipe)
    {
        int n = recipe.Settings.Resolution; var bytes = recipe.InitialSpectrum.CopyMip(0); var values = new Complex[n * n];
        for (int i = 0; i < values.Length; i++)
        {
            int x = i % n, z = i / n;
            if (x == n / 2 || z == n / 2 || x == 0 && z == 0) continue;
            float One(int offset) => ((bytes[i * 4 + offset] / 255f * 65280f + bytes[i * 4 + offset + 1] / 255f * 255f) / 65535f * 2f - 1f) * recipe.SeedCoefficientScale;
            values[i] = new(One(0), One(2));
        }
        return values;
    }

    private static Vector3 Dft(OceanFftDefinition recipe, Complex[] coefficients, double u, double v, double time, bool derivative)
    {
        int n = recipe.Settings.Resolution; double h = 0, dx = 0, dz = 0;
        for (int z = 0; z < n; z++) for (int x = 0; x < n; x++)
        {
            int sx = x < n / 2 ? x : x - n, sz = z < n / 2 ? z : z - n;
            double kx = 2 * Math.PI * sx / recipe.Settings.Size.X, kz = 2 * Math.PI * sz / recipe.Settings.Size.Y;
            double length = Math.Sqrt(kx * kx + kz * kz); if (length == 0) continue;
            float omega = MathF.Sqrt(9.81f * MathF.Sqrt((float)(kx * kx + kz * kz))) * recipe.Settings.TimeScale;
            var phase = Complex.FromPolarCoordinates(1, omega * time);
            var a = coefficients[z * n + x] * phase;
            var b = Complex.Conjugate(coefficients[((n - z) % n) * n + (n - x) % n]) * Complex.Conjugate(phase);
            var modal = derivative ? Complex.ImaginaryOne * omega * (a - b) : a + b;
            var spatial = modal * Complex.FromPolarCoordinates(1, 2 * Math.PI * (sx * u + sz * v));
            h += spatial.Real; dx -= kx / length * spatial.Imaginary; dz -= kz / length * spatial.Imaginary;
        }
        double normalization = 1d / (n * n), lambda = recipe.Settings.Choppiness;
        return new((float)(dx * normalization * lambda), (float)(h * normalization), (float)(dz * normalization * lambda));
    }

    private readonly record struct Expected(Vector3 Position, Vector3 Rate, Vector3 X, Vector3 Z)
    {
        internal double J => X.X * Z.Z - Z.X * X.Z;
        internal double WorldRate => Rate.Y - ((X.Y * Z.Z - Z.Y * X.Z) / J * Rate.X + (Z.Y * X.X - X.Y * Z.X) / J * Rate.Z);
    }
    private static Expected Analytic(double x, double z, double time) => new(
        new((float)(x + .08 * z + .03 * time), (float)(.2 * x * x + .1 * x * z - .15 * z * z + time * (.1 + .05 * x)), (float)(z - .06 * x - .04 * time)),
        new(.03f, (float)(.1 + .05 * x), -.04f),
        new(1, (float)(.4 * x + .1 * z + .05 * time), -.06f), new(.08f, (float)(.1 * x - .3 * z), 1));
    private static Vector2 SampleUv(int x, int y) => new(x == 0 ? 0 : x == Width - 1 ? 1 : (x + .21f) / (Width - 1),
        y == 0 ? 0 : y == Height - 1 ? 1 : (y + .29f) / (Height - 1));
    private static Expected Bilinear(OceanFftDefinition recipe, Complex[] coefficients, Vector2 uv, float time)
    {
        int n = recipe.Settings.Resolution; double sx = (uv.X - Math.Floor(uv.X)) * n, sz = (uv.Y - Math.Floor(uv.Y)) * n;
        int x = (int)Math.Floor(sx), z = (int)Math.Floor(sz); float a = (float)(sx - x), b = (float)(sz - z);
        Vector3 Knot(int ox, int oz, bool derivative) => Dft(recipe, coefficients, ((x + ox) % n) / (double)n, ((z + oz) % n) / (double)n, time, derivative);
        var p00 = Knot(0, 0, false); var p10 = Knot(1, 0, false); var p01 = Knot(0, 1, false); var p11 = Knot(1, 1, false);
        Vector3 Blend(bool derivative) => Vector3.Lerp(Vector3.Lerp(Knot(0, 0, derivative), Knot(1, 0, derivative), a), Vector3.Lerp(Knot(0, 1, derivative), Knot(1, 1, derivative), a), b);
        var rest = recipe.Settings.Origin + new Vector3((uv.X - .5f) * recipe.Settings.Size.X, 0, (uv.Y - .5f) * recipe.Settings.Size.Y);
        var tx = Vector3.UnitX + Vector3.Lerp(p10 - p00, p11 - p01, b) * (n / recipe.Settings.Size.X);
        var tz = Vector3.UnitZ + Vector3.Lerp(p01 - p00, p11 - p10, a) * (n / recipe.Settings.Size.Y);
        return new(rest + Blend(false), Blend(true), tx, tz);
    }

    private static Expected Modify(Expected raw, Vector3 rest, double time)
    {
        double factor = .6 + .04 * rest.X - .03 * rest.Z + .02 * rest.X * rest.Z;
        var gradient = new Vector2((float)(.04 + .02 * rest.Z), (float)(-.03 + .02 * rest.X));
        var delta = raw.Position - rest; var position = rest + new Vector3((float)(factor * delta.X), delta.Y, (float)(factor * delta.Z));
        var rate = new Vector3((float)(factor * raw.Rate.X), raw.Rate.Y, (float)(factor * raw.Rate.Z));
        Vector3 Tangent(Vector3 t, Vector3 axis, double derivative) => new((float)(axis.X + factor * (t.X - axis.X) + delta.X * derivative), t.Y,
            (float)(axis.Z + factor * (t.Z - axis.Z) + delta.Z * derivative));
        var tx = Tangent(raw.X, Vector3.UnitX, gradient.X); var tz = Tangent(raw.Z, Vector3.UnitZ, gradient.Y);
        double x = position.X, z = position.Z, phase = 7 * x - 5 * z - 1.4 * time + .43;
        double h = .12 + .17 * x * x + .09 * x * z - .11 * z * z + .03 * time + .01 * Math.Sin(phase);
        double gx = .34 * x + .09 * z + .07 * Math.Cos(phase), gz = .09 * x - .22 * z - .05 * Math.Cos(phase);
        double worldRate = .03 - .014 * Math.Cos(phase);
        return new(new(position.X, (float)h, position.Z), new(rate.X, (float)(worldRate + gx * rate.X + gz * rate.Z), rate.Z),
            new(tx.X, (float)(gx * tx.X + gz * tx.Z), tx.Z), new(tz.X, (float)(gx * tz.X + gz * tz.Z), tz.Z));
    }

    private static OceanSurfaceTemporalExpressions ModifyShader(RenderShaderBuilder b, OceanSurfaceTemporalExpressions raw,
        ShaderExpr<ShaderFloat3> rest, ShaderExpr<ShaderFloat> time)
    {
        var g = b.Graph;
        void Native(string name, ShaderValueType type, ShaderNativeParameter[] parameters, string expression) => g.EnsureNative(new(name, type,
            ShaderSemantic.None, parameters, expression, [ShaderStage.Compute], ["float32"]));
        Native("temporalFade", ShaderValueType.Float, [new("p", ShaderValueType.Float3)], "0.6+0.04*p.x-0.03*p.z+0.02*p.x*p.z");
        Native("temporalFadeGradient", ShaderValueType.Float2, [new("p", ShaderValueType.Float3)], "float2(0.04+0.02*p.z,-0.03+0.02*p.x)");
        var result = OceanSurfaceTemporalAuthoring.BlendHorizontal(b, rest, raw,
            g.Call<ShaderFloat>("temporalFade", null, ShaderValue.From(rest)), g.Call<ShaderFloat2>("temporalFadeGradient", null, ShaderValue.From(rest)));
        var p = result.Surface.Position;
        ShaderNativeParameter[] args = [new("p", ShaderValueType.Float3), new("time", ShaderValueType.Float)];
        Native("temporalHeight", ShaderValueType.Float, args, "0.12+0.17*p.x*p.x+0.09*p.x*p.z-0.11*p.z*p.z+0.03*time");
        Native("temporalGradient", ShaderValueType.Float2, [new("p", ShaderValueType.Float3)], "float2(0.34*p.x+0.09*p.z,0.09*p.x-0.22*p.z)");
        result = OceanSurfaceTemporalAuthoring.SetWorldHeight(b, result,
            g.Call<ShaderFloat>("temporalHeight", null, ShaderValue.From(p), ShaderValue.From(time)),
            g.Call<ShaderFloat2>("temporalGradient", null, ShaderValue.From(p)), g.Constant(.03f));
        string phase = "(7.0*p.x-5.0*p.z-1.4*time+0.43)";
        Native("temporalDetail", ShaderValueType.Float, args, "0.01*sin(" + phase + ")");
        Native("temporalDetailGradient", ShaderValueType.Float2, args, "float2(0.07,-0.05)*cos(" + phase + ")");
        Native("temporalDetailRate", ShaderValueType.Float, args, "-0.014*cos(" + phase + ")");
        return OceanSurfaceTemporalAuthoring.AddWorldHeight(b, result,
            g.Call<ShaderFloat>("temporalDetail", null, ShaderValue.From(p), ShaderValue.From(time)),
            g.Call<ShaderFloat2>("temporalDetailGradient", null, ShaderValue.From(p), ShaderValue.From(time)),
            g.Call<ShaderFloat>("temporalDetailRate", null, ShaderValue.From(p), ShaderValue.From(time)));
    }

    private static void Gpu(string root, string shaders, string output, Receipt r)
    {
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(16, 16, 16, 16); var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var binding = new ForwardBinding("ocean-temporal", Hash("temporal-build"), "temporal-state", Hash("temporal-state"), Hash("temporal-assets"), 0, 1, 1);
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddOpaqueMaterial("surface", new(.2f, .4f, .6f, 1), 0, .3f)
            .AddInstance("fixture", "quad", "surface", Matrix4x4.Identity, 1, false).AddCamera("view", ForwardCamera.Patch)
            .BuildFrame(binding, "view", shadowEnabled: false);
        var input = scene.ToForwardFrameInput(); var job = new RenderAuthoringJob(cooker); var session = job.CreateSession(paths, settings, effects);
        var recipe = Fft(); var coefficients = Decode(recipe); OceanFftTemporalFieldComposition? temporal = null; OceanFftFieldComposition? legacy = null;
        RenderStorageBuffer? positionOutput = null, rateOutput = null; RenderShaderDefinition? sampler = null; RenderShaderParameter<ShaderFloat>? clock = null;
        try
        {
            RenderColor Compose(RenderAuthoringComposer c)
            {
                // This diagnostic owns both old and temporal FFT chains simultaneously.
                // Select the existing public capacity before any declarations; no limit changes.
                c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
                temporal = recipe.ComposeTemporalFields(c, "temporal"); legacy = recipe.ComposeFields(c, "legacy", includeChoppyMetrics: false);
                var view = c.Forward("scene", "world", "view");
                positionOutput = c.Resources.StorageBuffer("temporal-position", new(Width, Height)); rateOutput = c.Resources.StorageBuffer("temporal-rate", new(Width, Height));
                var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph; clock = b.HistoryClockUniform("temporalFixtureTime", 0f);
                string X = "floor(uv.x*9.0)", Z = "floor(uv.y*7.0)";
                g.EnsureNative(new("temporalFixtureUv", ShaderValueType.Float2, ShaderSemantic.None, [new("uv", ShaderValueType.Float2)],
                    "float2(" + X + "==0.0?0.0:(" + X + "==8.0?1.0:(" + X + "+0.21)/8.0)," + Z + "==0.0?0.0:(" + Z + "==6.0?1.0:(" + Z + "+0.29)/6.0))", [ShaderStage.Compute], ["float32"]));
                var uv = g.Call<ShaderFloat2>("temporalFixtureUv", null, ShaderValue.From(g.Input<ShaderFloat2>("uv")));
                g.EnsureNative(new("temporalRest", ShaderValueType.Float3, ShaderSemantic.None,
                    [new("uv", ShaderValueType.Float2), new("origin", ShaderValueType.Float3), new("size", ShaderValueType.Float2)],
                    "origin+float3((uv.x-0.5)*size.x,0.0,(uv.y-0.5)*size.y)", [ShaderStage.Compute], ["float32"]));
                var rest = g.Call<ShaderFloat3>("temporalRest", null, ShaderValue.From(uv), ShaderValue.From(g.Constant(recipe.Settings.Origin)), ShaderValue.From(g.Constant(recipe.Settings.Size)));
                // The position-only inverse-query reader and the complete temporal reader must
                // share the same builder binding prefix; this used to require duplicate bindings.
                _ = temporal.SampleParameterPosition(b, uv);
                var sampled = ModifyShader(b, temporal.SampleTemporalSurface(b, uv), rest, clock.Expression);
                var jacobian = OceanSurfaceAuthoring.HorizontalJacobian(b, sampled.Surface);
                sampler = b.BuildComputePair("temporalSampleMain", new("position", g.Compose(sampled.Surface.Position, g.Component(jacobian, 0))),
                    new("rate", g.Compose(sampled.ParameterTimeDerivative, OceanSurfaceTemporalAuthoring.FixedWorldHeightRate(b, sampled))));
                c.ComputePair("temporal-sample", sampler, new("position", positionOutput), new("rate", rateOutput));
                r.Check("gpu-sampler-native-budget", sampler.Program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions
                    && sampler.Program.Resources.Length == 1, "Position-only and complete temporal sampling share one 2N atlas/prefix binding; no history or added implicit clock.");
                var display = new RenderShaderBuilder(); var dg = display.Graph;
                var pixel = dg.Sample(display.Buffer("rates", rateOutput, TextureFilter.Nearest), dg.Input<ShaderFloat2>("uv"), dg.Constant(0f));
                dg.EnsureNative(new("temporalDisplay", ShaderValueType.Float4, ShaderSemantic.LinearColor, [new("p", ShaderValueType.Float4)],
                    "float4(0.25+0.1*abs(p.xyz),1.0)", [ShaderStage.Compute], ["float32"]));
                return c.Color("temporal-display", view.Color, display.Build("temporalDisplayMain", dg.Call<ShaderFloat4>("temporalDisplay", null, ShaderValue.From(pixel))));
            }
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, Compose, RenderTargetProfile.WindowsLight);
            r.Applied(applied); r.Check("gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            r.Check("five-fft-passes-one-clock", temporal!.Stages.Count == 5 && temporal.SpatialBuffer.Extent == new RenderBufferExtent(16, 8),
                "N8 uses five ordinary producers over a double-width atlas, with one evolution clock.");
            double maximumAtlasError = 0, maximumPositionError = 0, maximumRateError = 0, maximumJError = 0;
            foreach (float time in new[] { 0f, .37f })
            {
                if (time != 0)
                {
                    job.SetParameters(session, session.Revision, "user-" + temporal.TimePassId, temporal.WithTime(time));
                    job.SetParameters(session, session.Revision, "user-" + legacy!.TimePassId, legacy.WithTime(time));
                    job.SetParameters(session, session.Revision, "user-temporal-sample", sampler!.WithParameter(clock!, time));
                }
                session.Draw(input); var atlas = session.ReadPipelineTensor(temporal.SpatialBuffer.ResourceId);
                var old = session.ReadPipelineTensor(legacy!.SpatialBuffer.ResourceId);
                bool currentBits = true;
                for (int z = 0; z < 8; z++) for (int x = 0; x < 8; x++)
                {
                    int left = (z * 16 + x) * 4, right = left + 8 * 4, previous = (z * 8 + x) * 4;
                    for (int k = 0; k < 4; k++) currentBits &= BitConverter.SingleToInt32Bits(atlas[left + k]) == BitConverter.SingleToInt32Bits(old[previous + k]);
                    var expected = Dft(recipe, coefficients, x / 8d, z / 8d, time, true);
                    var actual = new Vector3(atlas[right + 1] * recipe.Settings.Choppiness, atlas[right], atlas[right + 2] * recipe.Settings.Choppiness);
                    maximumAtlasError = Math.Max(maximumAtlasError, Vector3.Distance(actual, expected));
                }
                r.Check("gpu-current-field-bit-preservation-" + time, currentBits, "Every left-half spatial RGBA bit matches the unchanged old FFT at the same clock.");
                var positions = session.ReadPipelineTensor(positionOutput!.ResourceId); var rates = session.ReadPipelineTensor(rateOutput!.ResourceId);
                for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++)
                {
                    var uv = SampleUv(x, y); var rest = recipe.Settings.Origin + new Vector3((uv.X - .5f) * 5, 0, (uv.Y - .5f) * 4);
                    var expected = Modify(Bilinear(recipe, coefficients, uv, time), rest, time); int offset = (y * Width + x) * 4;
                    maximumPositionError = Math.Max(maximumPositionError, Vector3.Distance(new(positions[offset], positions[offset + 1], positions[offset + 2]), expected.Position));
                    maximumRateError = Math.Max(maximumRateError, Vector3.Distance(new(rates[offset], rates[offset + 1], rates[offset + 2]), expected.Rate));
                    maximumRateError = Math.Max(maximumRateError, Math.Abs(rates[offset + 3] - expected.WorldRate));
                    maximumJError = Math.Max(maximumJError, Math.Abs(positions[offset + 3] - expected.J));
                }
                r.Check("gpu-all-finite-" + time, atlas.All(float.IsFinite) && positions.All(float.IsFinite) && rates.All(float.IsFinite), "Both current/rate atlas halves and the full 9x7 witness pair are finite.");
            }
            r.Measurements["gpuAtlasDerivativeMaximumError"] = maximumAtlasError; r.Measurements["gpuModifierPositionMaximumError"] = maximumPositionError;
            r.Measurements["gpuModifierRateMaximumError"] = maximumRateError; r.Measurements["gpuCellJacobianMaximumError"] = maximumJError;
            r.Check("gpu-independent-temporal-oracle", maximumAtlasError < .00003 && maximumPositionError < .00003 && maximumRateError < .00004 && maximumJError < .00003,
                "Independent decoded DFT knots, manual periodic bilinear reconstruction and double product/chain rule. Position=" + F(maximumPositionError) + "; rate=" + F(maximumRateError) + "; J=" + F(maximumJError));
            int cooks = cooker.CookCount; long created = session.Resources().Created; var ordinary = session.Draw(input);
            r.Check("gpu-ordinary-no-transfer-or-cook", ordinary.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }
                && cooker.CookCount == cooks && session.Resources().Created == created, "Diagnostic tensor reads were explicit; a normal repeated draw has zero image/tensor transfer and no new Cook/resource.");
            long revision = session.Revision; var accepted = session.ReadPipelineTensor(rateOutput!.ResourceId);
            var rejected = job.TryApply(session, revision, scene, "world", settings, effects, c =>
            {
                var view = c.Forward("scene", "world", "view"); var outputField = c.Resources.StorageBuffer("invalid-rate", new(1, 1));
                var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
                var invalid = new OceanSurfaceTemporalExpressions(new(g.Constant(Vector3.Zero), g.Constant(Vector3.UnitX), g.Constant(Vector3.UnitX)), g.Constant(Vector3.UnitY));
                var rate = OceanSurfaceTemporalAuthoring.FixedWorldHeightRate(b, invalid);
                c.Compute("invalid-rate", outputField, b.Build("invalidRateMain", g.Compose(g.Constant(Vector3.Zero), rate)));
                return view.Color;
            }, RenderTargetProfile.WindowsLight);
            r.Applied(rejected);
            r.Check("gpu-singular-world-rate-rejected", !rejected.Applied && session.Revision == revision, string.Join(';', rejected.Diagnostics.Select(d => d.Code)));
            session.Draw(input);
            r.Check("gpu-failed-candidate-old-tensor", accepted.SequenceEqual(session.ReadPipelineTensor(rateOutput.ResourceId)), "A singular horizontal map rejects the candidate instead of substituting a rate; the previous successful data remains usable.");
        }
        finally { session.Dispose(); r.Teardowns.Add(session.Resources()); }
        r.Check("gpu-all-owners-reclaimed", r.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0),
            "Accepted, replaced initialization and rejected candidate owners reclaim all tracked GPU objects and allocations.");
    }

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static readonly CoastalRunupOptions CoastOptions = new()
    {
        SourceMaximumHeightDisplacement = 2, SourceMaximumSlope = 5, SourceMaximumHeightRate = 2,
        RunupGain = 2, MaximumRunupHeight = .6f, MaximumBackwashDepth = .3f,
        CoastBlendDepth = .05f, OffshoreBlendDepth = 1, MinimumBeachSlope = .02f, MaximumFlowSpeed = 2
    };
    private static readonly WaterFilmOptions FilmOptions = new();
    private static readonly Vector2 WaveGradient = new(.17f, -.11f), GroundGradient = new(.03f, .04f);
    private readonly record struct CoastCase(string Name, Vector2 Point, float Ground, float Height, float Rate);
    private static readonly CoastCase[] CoastCases =
    [
        new("deep", new(.25f, .25f), -2, .13f, .4f),
        new("coastal-blend", new(-.31f, .61f), -.35f, .05f, .4f),
        new("upper-cap", new(-1.5f, -1.5f), .1f, .5f, .4f),
        new("lower-cap-dry", new(1.5f, 1.5f), -.1f, -.2f, -.2f),
        new("dry-land", new(-2, -.4f), .3f, .05f, .4f),
        new("film-transition", new(-.65f, -.15f), .1f, .055f, .12f),
        new("static-source", new(.19f, .46f), .08f, .05f, 0),
        new("backwash", new(.75f, -.61f), .02f, .06f, -.2f)
    ];
    private static readonly OceanInteractionOptions EventOptions = new()
    {
        Origin = new(-1.5f), Size = new(3), Resolution = 16, MaximumHeightDisplacement = .4f,
        MinimumWavelength = .5f, MinimumWidth = .4f, MaximumLifetimeSeconds = 3, FoamGain = 3
    };
    private static readonly OceanInteractionEvent[] Events =
    [
        new() { Kind = OceanInteractionKind.Ring, Position = new(-.2f, .1f), StartTime = .25f,
            Amplitude = .12f, Wavelength = .7f, PropagationSpeed = .8f, Width = .5f, DecayRate = .2f, Lifetime = 2 },
        new() { Kind = OceanInteractionKind.Wake, Position = new(-.9f, -.2f), Direction = new(.8f, .6f), Length = 1.5f,
            StartTime = .5f, Amplitude = -.06f, Wavelength = 1.1f, PropagationSpeed = .65f, Width = .4f, DecayRate = .35f, Lifetime = 2.5f }
    ];

    private readonly record struct CoastExpected(double Height, double Rate, Vector2 Gradient, double FilmHeight, double FilmRate, Vector2 FilmGradient);
    private static CoastExpected CoastOracle(double height, Vector2 gradient, double rate, double ground)
    {
        var o = CoastOptions; var film = FilmOptions;
        double excursion = (height - o.MeanWaterHeight) * o.RunupGain;
        double coast = o.MeanWaterHeight + Math.Clamp(excursion, -o.MaximumBackwashDepth, o.MaximumRunupHeight);
        double gain = excursion > -o.MaximumBackwashDepth && excursion < o.MaximumRunupHeight ? o.RunupGain : 0;
        double width = o.OffshoreBlendDepth - (double)o.CoastBlendDepth;
        double u = Math.Clamp((o.MeanWaterHeight - ground - o.CoastBlendDepth) / width, 0, 1);
        double weight = u * u * (3 - 2 * u), dw = -6 * u * (1 - u) / width;
        double h = coast * (1 - weight) + height * weight, multiplier = gain * (1 - weight) + weight;
        var slope = gradient * (float)multiplier + GroundGradient * (float)((height - coast) * dw);
        double hdot = rate * multiplier, thickness = Math.Max(h - ground, 0);
        double v = Math.Clamp(thickness / film.TransitionThickness, 0, 1), fw = v * v * (3 - 2 * v);
        double fdw = thickness > 0 && thickness < film.TransitionThickness ? 6 * v * (1 - v) / film.TransitionThickness : 0;
        double factor = fw + fdw * (thickness + film.DrySeparation);
        return new(h, hdot, slope, ground - film.DrySeparation + fw * (thickness + film.DrySeparation), hdot * factor,
            GroundGradient + (slope - GroundGradient) * (float)factor);
    }

    private static void CpuCoastalAndEvents(Receipt r)
    {
        double oracleError = 0, filmOracleError = 0, coastDifferenceError = 0, filmDifferenceError = 0;
        foreach (var sample in CoastCases)
        {
            var wave = new CoastalRunupWave(sample.Height, WaveGradient, sample.Rate);
            var actual = CoastalRunupAuthoring.EvaluateTemporal(new(sample.Point.X, 0, sample.Point.Y), sample.Ground, GroundGradient, wave, CoastOptions);
            var filmed = WaterFilmAuthoring.EvaluateTemporal(actual.Surface.SurfaceHeight, actual.Surface.HeightGradient, actual.HeightRate,
                sample.Ground, GroundGradient, FilmOptions);
            var expected = CoastOracle(sample.Height, WaveGradient, sample.Rate, sample.Ground);
            oracleError = Math.Max(oracleError, Math.Max(Math.Abs(actual.Surface.SurfaceHeight - expected.Height), Math.Abs(actual.HeightRate - expected.Rate)));
            oracleError = Math.Max(oracleError, Vector2.Distance(actual.Surface.HeightGradient, expected.Gradient));
            filmOracleError = Math.Max(filmOracleError, Math.Max(Math.Abs(filmed.Surface.Height - expected.FilmHeight), Math.Abs(filmed.HeightRate - expected.FilmRate)));
            filmOracleError = Math.Max(filmOracleError, Vector2.Distance(filmed.Surface.HeightGradient, expected.FilmGradient));
            const double step = .0001;
            double HeightAt(double time, bool useFilm)
            {
                var coastal = CoastalRunupAuthoring.Evaluate(new(sample.Point.X, 0, sample.Point.Y), sample.Ground, GroundGradient,
                    new((float)(sample.Height + sample.Rate * time), WaveGradient, sample.Rate), CoastOptions);
                return useFilm ? WaterFilmAuthoring.Evaluate(coastal.SurfaceHeight, coastal.HeightGradient, sample.Ground, GroundGradient, FilmOptions).Height : coastal.SurfaceHeight;
            }
            coastDifferenceError = Math.Max(coastDifferenceError, Math.Abs((HeightAt(step, false) - HeightAt(-step, false)) / (2 * step) - actual.HeightRate));
            filmDifferenceError = Math.Max(filmDifferenceError, Math.Abs((HeightAt(step, true) - HeightAt(-step, true)) / (2 * step) - filmed.HeightRate));
            r.Check("coastal-cpu-signal-preserved-" + sample.Name,
                actual.Surface == CoastalRunupAuthoring.Evaluate(new(sample.Point.X, 0, sample.Point.Y), sample.Ground, GroundGradient, wave, CoastOptions),
                "Adding an explicit rate preserves the original contact, thickness, coastal weight and capped flow signal.");
        }
        r.Measurements["cpuCoastalDoubleOracleMaximumError"] = oracleError;
        r.Measurements["cpuFilmDoubleOracleMaximumError"] = filmOracleError;
        r.Measurements["cpuCoastalTimeDifferenceMaximumError"] = coastDifferenceError;
        r.Measurements["cpuFilmTimeDifferenceMaximumError"] = filmDifferenceError;
        r.Check("coastal-film-independent-double-oracle", oracleError < 2e-6 && filmOracleError < 3e-6,
            "Interior, capped, dry, transition, static and retreat cases use an independent double clamp/blend/film formula over static ground.");
        r.Check("coastal-film-time-difference", coastDifferenceError < .0007 && filmDifferenceError < .0007,
            "Nearby old height-only evaluations agree with each new rate away from excursion nondifferentiability.");
        r.Reject("coastal-cpu-rate-bound", () => CoastalRunupAuthoring.EvaluateTemporal(Vector3.Zero, 0, GroundGradient, new(0, WaveGradient, 3), CoastOptions));
        r.Reject("film-cpu-rate-nonfinite", () => WaterFilmAuthoring.EvaluateTemporal(0, WaveGradient, float.NaN, 0, GroundGradient));
        var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph; var other = new RenderShaderBuilder(RenderShaderKind.Compute);
        r.Reject("coastal-temporal-foreign-rate", () => CoastalRunupAuthoring.SampleTemporalExpressions(b,
            g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), g.Constant(0f), g.Constant(Vector2.Zero),
            new(g.Constant(0f), g.Constant(Vector2.Zero), other.Graph.Constant(0f)), CoastOptions));
        r.Reject("film-temporal-foreign-rate", () => WaterFilmAuthoring.TemporalSurface(b,
            g.Constant(0f), g.Constant(Vector2.Zero), other.Graph.Constant(0f), g.Constant(0f), g.Constant(Vector2.Zero)));

        double eventDifferenceError = 0, eventOracleError = 0;
        foreach (var e in Events)
        {
            OceanInteractionEvent[] single = [e];
            var point = e.Kind == OceanInteractionKind.Ring ? new Vector2(.3f, .2f)
                : e.Position + Vector2.Normalize(e.Direction) * .6f + new Vector2(-e.Direction.Y, e.Direction.X) * .15f;
            foreach (float time in new[] { .9f, 1.7f })
            {
                var temporal = OceanInteractionAuthoring.EvaluateTemporal(point, time, single, EventOptions);
                const float step = .001f; float before = time - step, after = time + step;
                double difference = (EventHeight(point, after, single) - EventHeight(point, before, single)) / (after - before);
                eventDifferenceError = Math.Max(eventDifferenceError, Math.Abs(temporal.HeightRate - difference));
                eventOracleError = Math.Max(eventOracleError, Math.Abs(temporal.HeightRate - EventRate(point, time, single)));
                r.Check("event-cpu-signal-preserved-" + e.Kind + "-" + time,
                    temporal.Signal == OceanInteractionAuthoring.Evaluate(point, time, single, EventOptions), "The added derivative retains the exact old height/analytic-gradient/foam signal.");
            }
            foreach (float time in new[] { e.StartTime - .001f, e.StartTime, e.StartTime + e.Lifetime, e.StartTime + e.Lifetime + .001f })
            {
                var actual = OceanInteractionAuthoring.EvaluateTemporal(point, time, single, EventOptions);
                r.Check("event-inactive-boundary-" + e.Kind + "-" + time, actual.HeightRate == 0 && actual.Signal == Vector4.Zero,
                    "Exact binary fixture birth/expiry and the inactive side have zero height, rate and foam.");
            }
            foreach (float boundary in new[] { e.StartTime, e.StartTime + e.Lifetime })
            {
                const double step = .0001;
                double limit = (EventHeight(point, boundary + step, single) - EventHeight(point, boundary - step, single)) / (2 * step);
                r.Check("event-boundary-limiting-rate-" + e.Kind + "-" + boundary, Math.Abs(limit) < .0001,
                    "Independent height-only limiting differences approach the declared C1 zero-rate boundary.");
            }
        }
        r.Measurements["cpuEventHeightTimeDifferenceMaximumError"] = eventDifferenceError;
        r.Measurements["cpuEventDoubleRateOracleMaximumError"] = eventOracleError;
        r.Check("event-independent-height-time-difference", eventDifferenceError < .00002 && eventOracleError < 1e-6,
            "Both Ring and finite Wake include propagation, packet envelope, exponential decay and lifetime fade; no foam channel is interpreted as rate.");
    }

    // Height-only scalar packets are independent of the derivative implementation. The rate oracle
    // uses a separately written log-envelope derivative, and finite differences above check its sign.
    private static double EventHeight(Vector2 point, double time, IReadOnlyList<OceanInteractionEvent> events)
        => EventScalar(point, time, events, false);
    private static double EventRate(Vector2 point, double time, IReadOnlyList<OceanInteractionEvent> events)
        => EventScalar(point, time, events, true);
    private static double EventScalar(Vector2 point, double time, IReadOnlyList<OceanInteractionEvent> events, bool derivative)
    {
        double value = 0;
        foreach (var e in events)
        {
            double age = time - e.StartTime; if (age <= 0 || age >= e.Lifetime) continue;
            double x = (double)point.X - e.Position.X, z = (double)point.Y - e.Position.Y, radius, alongWindow = 1;
            double core = e.Width * .1;
            if (e.Kind == OceanInteractionKind.Ring) radius = Math.Sqrt(x * x + z * z + core * core);
            else
            {
                double d = Math.Sqrt((double)e.Direction.X * e.Direction.X + (double)e.Direction.Y * e.Direction.Y);
                double dx = e.Direction.X / d, dz = e.Direction.Y / d, across = -dz * x + dx * z, along = dx * x + dz * z;
                if (along <= 0 || along >= e.Length) continue;
                radius = Math.Sqrt(across * across + core * core); double window = Math.Sin(Math.PI * along / e.Length); alongWindow = window * window;
            }
            double displacement = radius - e.PropagationSpeed * age, q = displacement / e.Width;
            double angle = Math.PI * age / e.Lifetime, s = Math.Sin(angle), fade = s * s;
            double phase = 2 * Math.PI * displacement / e.Wavelength, decay = Math.Exp(-e.DecayRate * age - q * q);
            double amplitude = e.Amplitude * alongWindow * decay;
            value += derivative ? amplitude * ((-e.DecayRate + 2 * q * e.PropagationSpeed / e.Width) * fade * Math.Cos(phase)
                + Math.PI / e.Lifetime * Math.Sin(2 * angle) * Math.Cos(phase)
                + fade * 2 * Math.PI * e.PropagationSpeed / e.Wavelength * Math.Sin(phase)) : amplitude * fade * Math.Cos(phase);
        }
        return value;
    }

    private readonly record struct EventExpected(double Height, Vector2 Gradient, double Rate, double Foam);
    private static EventExpected EventField(Vector2 point, float time)
    {
        var o = EventOptions; int n = o.Resolution;
        double rawX = ((double)point.X - o.Origin.X) / o.Size.X * n - .5, rawZ = ((double)point.Y - o.Origin.Y) / o.Size.Y * n - .5;
        double sx = Math.Clamp(rawX, 0, n - 1), sz = Math.Clamp(rawZ, 0, n - 1);
        int ix = (int)Math.Floor(sx), iz = (int)Math.Floor(sz); double x = sx - ix, z = sz - iz;
        Vector2 P(int dx, int dz) => o.Origin + new Vector2((Math.Min(ix + dx, n - 1) + .5f) * o.Size.X / n, (Math.Min(iz + dz, n - 1) + .5f) * o.Size.Y / n);
        double[] Heights() => [EventHeight(P(0, 0), time, Events), EventHeight(P(1, 0), time, Events), EventHeight(P(0, 1), time, Events), EventHeight(P(1, 1), time, Events)];
        double Mix(Func<Vector2, double> value) => (value(P(0, 0)) * (1 - x) + value(P(1, 0)) * x) * (1 - z)
            + (value(P(0, 1)) * (1 - x) + value(P(1, 1)) * x) * z;
        var h = Heights(); double gx = rawX <= 0 || rawX >= n - 1 ? 0 : ((h[1] - h[0]) * (1 - z) + (h[3] - h[2]) * z) * n / o.Size.X;
        double gz = rawZ <= 0 || rawZ >= n - 1 ? 0 : ((h[2] - h[0]) * (1 - x) + (h[3] - h[1]) * x) * n / o.Size.Y;
        return new(Mix(p => EventHeight(p, time, Events)), new((float)gx, (float)gz), Mix(p => EventRate(p, time, Events)),
            Mix(p => OceanInteractionAuthoring.Evaluate(p, time, Events, EventOptions).W));
    }

    private static void GpuCoastalAndEvents(string root, string shaders, string output, Receipt r)
    {
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "coastal-event-cook"));
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"), Path.Combine(shaders, "shadow.vert.spv"),
            Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(16, 16, 16, 16); var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        var binding = new ForwardBinding("coastal-temporal", Hash("coastal-build"), "coastal-state", Hash("coastal-state"), Hash("coastal-assets"), 0, 1, 1);
        var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddOpaqueMaterial("surface", new(.2f, .4f, .6f, 1), 0, .3f)
            .AddInstance("fixture", "quad", "surface", Matrix4x4.Identity, 1, false).AddCamera("view", ForwardCamera.Patch).BuildFrame(binding, "view", shadowEnabled: false);
        var input = scene.ToForwardFrameInput(); var job = new RenderAuthoringJob(cooker); var session = job.CreateSession(paths, settings, effects);
        OceanInteractionTemporalComposition? temporal = null; OceanInteractionComposition? legacy = null;
        RenderStorageBuffer? coastalOutput = null, eventOutput = null; RenderShaderDefinition? reader = null;
        try
        {
            var applied = job.TryApply(session, session.Revision, scene, "world", settings, effects, c =>
            {
                c.Resources.UseResourceProfile(RenderResourceProfile.Extended);
                temporal = OceanInteractionAuthoring.BuildTemporal(c, "event-time", Events, EventOptions);
                legacy = OceanInteractionAuthoring.Build(c, "event-old", Events, EventOptions);
                var view = c.Forward("scene", "world", "view");
                coastalOutput = c.Resources.StorageBuffer("coastal-time", new(CoastCases.Length, 1)); eventOutput = c.Resources.StorageBuffer("event-sample", new(CoastCases.Length, 1));
                var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
                string CaseValue(Func<CoastCase, string> literal)
                {
                    string expression = literal(CoastCases[^1]);
                    for (int i = CoastCases.Length - 2; i >= 0; i--) expression = "(uv.x<" + F((i + 1d) / CoastCases.Length) + "?" + literal(CoastCases[i]) + ":" + expression + ")";
                    return expression;
                }
                g.EnsureNative(new("coastalCaseData", ShaderValueType.Float3, ShaderSemantic.None, [new("uv", ShaderValueType.Float2)],
                    CaseValue(v => "float3(" + F(v.Ground) + "," + F(v.Height) + "," + F(v.Rate) + ")"), [ShaderStage.Compute], ["float32"]));
                g.EnsureNative(new("coastalCasePoint", ShaderValueType.Float2, ShaderSemantic.None, [new("uv", ShaderValueType.Float2)],
                    CaseValue(v => "float2(" + F(v.Point.X) + "," + F(v.Point.Y) + ")"), [ShaderStage.Compute], ["float32"]));
                g.EnsureNative(new("coastalWorld", ShaderValueType.Float3, ShaderSemantic.WorldPosition, [new("point", ShaderValueType.Float2)],
                    "float3(point.x,0.0,point.y)", [ShaderStage.Compute], ["float32"]));
                var invocation = g.Input<ShaderFloat2>("uv"); var data = g.Compose(g.Call<ShaderFloat3>("coastalCaseData", null, ShaderValue.From(invocation)), g.Constant(0f));
                var point = g.Call<ShaderFloat2>("coastalCasePoint", null, ShaderValue.From(invocation)); var sampled = temporal.Sample(b, point);
                var world = g.Call<ShaderFloat3>("coastalWorld", null, ShaderValue.From(point));
                var sourceHeight = g.Add(g.Component(data, 1), g.Component(sampled.Signal, 0));
                var sourceRate = g.Add(g.Component(data, 2), sampled.HeightRate); var sourceGradient = g.Add(g.Constant(WaveGradient), sampled.HeightGradient);
                var coast = CoastalRunupAuthoring.SampleTemporalExpressions(b, world, g.Component(data, 0), g.Constant(GroundGradient),
                    new(sourceHeight, sourceGradient, sourceRate), CoastOptions);
                var film = WaterFilmAuthoring.TemporalSurface(b, coast.Surface.SurfaceHeight, coast.Surface.HeightGradient, coast.HeightRate,
                    g.Component(data, 0), g.Constant(GroundGradient), FilmOptions);
                g.EnsureNative(new("coastalTemporalRecord", ShaderValueType.Float4, ShaderSemantic.None,
                    [new("height", ShaderValueType.Float), new("rate", ShaderValueType.Float), new("film", ShaderValueType.Float), new("filmRate", ShaderValueType.Float)],
                    "float4(height,rate,film,filmRate)", [ShaderStage.Compute], ["float32"]));
                g.EnsureNative(new("eventTemporalRecord", ShaderValueType.Float4, ShaderSemantic.None,
                    [new("gradient", ShaderValueType.Float2), new("rate", ShaderValueType.Float), new("source", ShaderValueType.Float)],
                    "float4(gradient,rate,source)", [ShaderStage.Compute], ["float32"]));
                reader = b.BuildComputePair("coastalEventTemporalMain",
                    new("coastal", g.Call<ShaderFloat4>("coastalTemporalRecord", null, ShaderValue.From(coast.Surface.SurfaceHeight), ShaderValue.From(coast.HeightRate), ShaderValue.From(film.Surface.Height), ShaderValue.From(film.HeightRate))),
                    new("event", g.Call<ShaderFloat4>("eventTemporalRecord", null, ShaderValue.From(sampled.HeightGradient), ShaderValue.From(sampled.HeightRate), ShaderValue.From(g.Component(sampled.Signal, 3)))));
                c.ComputePair("coastal-event-sample", reader, new("coastal", coastalOutput), new("event", eventOutput));
                r.Check("coastal-event-gpu-native-budget", reader.Program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions
                    && reader.Program.Resources.Length == 1, "One event atlas reader and runup/film temporal pair retain the existing Native32 limit.");
                var display = new RenderShaderBuilder(); var dg = display.Graph;
                var pixel = dg.Sample(display.Buffer("coastal", coastalOutput, TextureFilter.Nearest), dg.Input<ShaderFloat2>("uv"), dg.Constant(0f));
                dg.EnsureNative(new("coastalTemporalDisplay", ShaderValueType.Float4, ShaderSemantic.LinearColor, [new("p", ShaderValueType.Float4)],
                    "float4(0.25+0.1*abs(p.xyz),1.0)", [ShaderStage.Compute], ["float32"]));
                return c.Color("coastal-temporal-display", view.Color, display.Build("coastalTemporalDisplayMain", dg.Call<ShaderFloat4>("coastalTemporalDisplay", null, ShaderValue.From(pixel))));
            }, RenderTargetProfile.WindowsLight);
            r.Applied(applied); r.Check("coastal-event-gpu-apply", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            double fieldRateError = 0, readerError = 0, chainError = 0;
            foreach (float time in new[] { 0f, .9f })
            {
                if (time != 0)
                {
                    job.SetParameters(session, session.Revision, temporal!.PassId, temporal.WithState(Events, time));
                    job.SetParameters(session, session.Revision, legacy!.PassId, legacy.WithState(Events, time));
                }
                session.Draw(input); var atlas = session.ReadPipelineTensor(temporal!.Field.ResourceId); var old = session.ReadPipelineTensor(legacy!.Field.ResourceId);
                bool bits = true, paddingZero = true;
                for (int z = 0; z < EventOptions.Resolution; z++) for (int x = 0; x < EventOptions.Resolution; x++)
                {
                    int n = EventOptions.Resolution, left = (z * n * 2 + x) * 4, right = left + n * 4, oldIndex = (z * n + x) * 4;
                    for (int k = 0; k < 4; k++) bits &= BitConverter.SingleToInt32Bits(atlas[left + k]) == BitConverter.SingleToInt32Bits(old[oldIndex + k]);
                    var point = EventOptions.Origin + new Vector2((x + .5f) * EventOptions.Size.X / n, (z + .5f) * EventOptions.Size.Y / n);
                    fieldRateError = Math.Max(fieldRateError, Math.Abs(atlas[right] - EventRate(point, time, Events)));
                    paddingZero &= atlas[right + 1] == 0 && atlas[right + 2] == 0 && atlas[right + 3] == 0;
                }
                r.Check("event-rate-padding-" + time, paddingZero, "The second event tile contains rate only, without reusing the foam channel.");
                r.Check("event-current-field-all-bit-preserved-" + time, bits, "The current height/analytic-gradient/foam tile matches the original single-tile producer in every float bit.");
                var coastValues = session.ReadPipelineTensor(coastalOutput!.ResourceId); var eventValues = session.ReadPipelineTensor(eventOutput!.ResourceId);
                for (int i = 0; i < CoastCases.Length; i++)
                {
                    var sample = CoastCases[i]; var events = EventField(sample.Point, time);
                    double[] expectedEvent = [events.Gradient.X, events.Gradient.Y, events.Rate, events.Foam];
                    var coastal = CoastOracle(sample.Height + events.Height, WaveGradient + events.Gradient, sample.Rate + events.Rate, sample.Ground);
                    double[] expectedCoast = [coastal.Height, coastal.Rate, coastal.FilmHeight, coastal.FilmRate];
                    for (int k = 0; k < 4; k++)
                    { readerError = Math.Max(readerError, Math.Abs(eventValues[i * 4 + k] - expectedEvent[k])); chainError = Math.Max(chainError, Math.Abs(coastValues[i * 4 + k] - expectedCoast[k])); }
                }
                r.Check("coastal-event-gpu-finite-" + time, atlas.All(float.IsFinite) && coastValues.All(float.IsFinite) && eventValues.All(float.IsFinite), "Both event tiles and the two witness outputs are finite.");
            }
            r.Measurements["gpuEventAtlasRateMaximumError"] = fieldRateError; r.Measurements["gpuEventBilinearReaderMaximumError"] = readerError;
            r.Measurements["gpuCoastalFilmRateChainMaximumError"] = chainError;
            r.Check("coastal-event-gpu-independent-oracle", fieldRateError < .00001 && readerError < .00002 && chainError < .00004,
                "Independent event packet/decay/fade, manual tile clamping and four-knot height gradient, plus double runup/film derivative chain; gradient and analytic gradient-field interpolation retain different meanings.");
            int cooks = cooker.CookCount; long created = session.Resources().Created; var ordinary = session.Draw(input);
            r.Check("coastal-event-ordinary-no-transfer", ordinary.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 }
                && cooker.CookCount == cooks && session.Resources().Created == created && session.InspectColorHistory().Length == 0,
                "The normal frame needs no image/tensor transfer, Cook, allocation or History; prior tensor retrieval was explicit diagnosis.");
            long revision = session.Revision; var before = session.ReadPipelineTensor(coastalOutput!.ResourceId);
            var rejected = job.TryApply(session, revision, scene, "world", settings, effects, c =>
            {
                var view = c.Forward("scene", "world", "view"); var field = c.Resources.StorageBuffer("bad-coastal-rate", new(1, 1));
                var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
                var sample = CoastalRunupAuthoring.SampleTemporalExpressions(b, g.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), g.Constant(0f), g.Constant(GroundGradient),
                    new(g.Constant(0f), g.Constant(WaveGradient), g.Constant(3f)), CoastOptions);
                c.Compute("bad-coastal-rate", field, b.Build("badCoastalRateMain", g.Compose(g.Constant(Vector3.Zero), sample.HeightRate)));
                return view.Color;
            }, RenderTargetProfile.WindowsLight);
            r.Applied(rejected); r.Check("coastal-gpu-source-rate-bound-rejected", !rejected.Applied && session.Revision == revision,
                string.Join(';', rejected.Diagnostics.Select(d => d.Code)));
            session.Draw(input); r.Check("coastal-rejected-old-output-preserved", before.SequenceEqual(session.ReadPipelineTensor(coastalOutput.ResourceId)),
                "Rejecting an out-of-envelope rate retains the previous exact witness output.");
        }
        finally { session.Dispose(); r.Teardowns.Add(session.Resources()); }
        r.Check("coastal-event-owners-reclaimed", r.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0),
            "All initialization, accepted and rejected owners observed by both focused fixtures reclaim their GPU resources.");
    }
}
