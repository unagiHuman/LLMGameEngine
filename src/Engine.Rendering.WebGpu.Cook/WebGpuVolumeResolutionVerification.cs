using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Pure typed reconstruction/settings checks. Actual transport declarations live in the separate VolumeResolution.Probe.</summary>
internal static class WebGpuVolumeResolutionVerification
{
    private const string Key = "__ENGINE_RENDER_VOLUME_DOWNSAMPLE";
    private const string Recipe = "webgpu-volume-resolution-quality-v1";
    private static readonly ShaderSourceSpan Source = new("<WebGpuVolumeResolutionVerification>");
    private sealed record Fixture(string Name, int Level, RenderAuthoringPass Pass, VolumeTransportResolutionOptions Original);

    public static async Task RunAsync(string outputDirectory, string? compiler, string? nativeBridge = null)
    {
        string output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output) || File.Exists(output)) throw new ArgumentException("Verification output must be new.");
        Directory.CreateDirectory(output);
        var checks = new List<(string Name, bool Passed)>();
        void Check(string name, bool passed)
        { checks.Add((name, passed)); if (!passed) throw new InvalidOperationException("Volume resolution verification failed: " + name); }
        using var cooker = compiler is null ? null : new WebGpuShaderCooker(compiler, Path.Combine(output, "cache"), nativeBridge);
        var baseline = Make("unowned", null, 1);
        var oldProgram = baseline.Pass.Program!; var oldGenerated = ColorShaderAuthoring.Generate(oldProgram);
        Check("unowned/generated", oldGenerated.Success);
        foreach (var config in new[] { new Dictionary<string, string?>(),
            new Dictionary<string, string?> { ["__ENGINE_RENDER_SCOPED_COMPUTE_DOMAINS"] = "webgpu-scoped-v1" },
            new Dictionary<string, string?> { ["__ENGINE_RENDER_SCOPED_COMPUTE_DOMAINS"] = "webgpu-scoped-v2" } })
        {
            var unchanged = Make("key-absent", config, 1).Pass.Program!;
            var generated = ColorShaderAuthoring.Generate(unchanged);
            Check("key-absent/owned-" + config.GetValueOrDefault("__ENGINE_RENDER_SCOPED_COMPUTE_DOMAINS", "empty"),
                unchanged.CanonicalJson == oldProgram.CanonicalJson && generated.GeneratedSource == oldGenerated.GeneratedSource
                && generated.SourceMap.SequenceEqual(oldGenerated.SourceMap));
        }
        var fixtures = new List<Fixture> { baseline };
        for (int level = 0; level <= 3; level++) fixtures.Add(Make("level-" + level, Owned(level.ToString(System.Globalization.CultureInfo.InvariantCulture)), level));
        fixtures.Add(Make("native-limit-32", Owned("2"), 2, nativeLimit: true));
        fixtures.Add(Make("resource-limit-8", Owned("2"), 2, resourceLimit: true));
        foreach (var fixture in fixtures)
        {
            string folder = Path.Combine(output, fixture.Name); Directory.CreateDirectory(folder);
            var program = fixture.Pass.Program!; var generated = ColorShaderAuthoring.Generate(program);
            Check(fixture.Name + "/generated-and-existing-budgets", generated.Success
                && program.NativeFunctions.Length <= ShaderGraphBuilder.MaximumNativeFunctions && ShaderGraphBuilder.MaximumNativeFunctions == 32
                && program.Nodes.Length <= ShaderGraphBuilder.MaximumNodes && ShaderGraphBuilder.MaximumNodes == 4096
                && program.Resources.Length <= ShaderGraphBuilder.MaximumResources && ShaderGraphBuilder.MaximumResources == 8);
            Check(fixture.Name + "/author-options-not-mutated", fixture.Original.DownsampleLevel == 1
                && fixture.Original.RelativeDepthTolerance == .025f && fixture.Original.UseComputePair);
            Check(fixture.Name + "/effective-upsample-scale", Scale(program) == (float)(1 << fixture.Level));
            Check(fixture.Name + "/unchanged-native-guards-and-four-nearest-taps", program.NativeFunctions
                .Where(f => !f.Name.StartsWith("lodSpare", StringComparison.Ordinal))
                .All(f => oldProgram.NativeFunctions.Any(old => SameNative(old, f)))
                && program.Nodes.Count(n => n.Operation == "Sample2D") == 8
                && fixture.Pass.Samples.Values.All(s => s.Filter == TextureFilter.Nearest && s.Address == TextureAddress.Clamp));
            if (fixture.Name is not ("native-limit-32" or "resource-limit-8"))
                Check(fixture.Name + "/only-scale-constant-changes-in-typed-reconstruction", NormalizeScale(program) == NormalizeScale(oldProgram)
                    && generated.SourceMap.SequenceEqual(oldGenerated.SourceMap));
            if (fixture.Name == "native-limit-32") Check(fixture.Name + "/cap-is-not-raised", program.NativeFunctions.Length == 32);
            if (fixture.Name == "resource-limit-8") Check(fixture.Name + "/cap-is-not-raised", program.Resources.Length == 8);
            var layout = WebGpuRenderResourceLayout.Create(fixture.Pass);
            string windows = ColorShaderAuthoring.Wrap(program, generated);
            string lowered = WebGpuAuthoringWrapper.Lower(windows, generated, layout);
            await File.WriteAllTextAsync(Path.Combine(folder, "program.ir.json"), program.CanonicalJson);
            await File.WriteAllTextAsync(Path.Combine(folder, "windows.slang"), windows);
            await File.WriteAllTextAsync(Path.Combine(folder, "webgpu.slang"), lowered);
            string? manifest = null;
            if (cooker is not null)
            {
                var product = await cooker.CookGeneratedAsync(new(lowered, "authoredMain", ShaderStage.Compute)
                    { BindingAbi = Recipe + ":" + WebGpuShaderCooker.Hash(System.Text.Encoding.UTF8.GetBytes(layout.LayoutAbi + ":" + program.IrSha256)) }, generated.SourceMap, default);
                manifest = Path.GetFileName(WebGpuShaderArtifacts.Write(product, folder, "shader").ManifestPath);
                Check(fixture.Name + "/real-slang-and-core-storage-budget", product.Manifest.RequiredLimits.StorageBuffersPerStage <= 8
                    && product.Manifest.SourceMap.SequenceEqual(generated.SourceMap));
            }
            WriteFixture(folder, fixture, layout, manifest);
        }
        foreach (string? bad in new string?[] { null, "", "-1", "4", "+2", "02", " 2", "2 ", "2.0", "NaN", "true", "webgpu-scoped-v3" })
            Reject("bad-owned-value/" + (bad ?? "null"), () => Make("invalid", Owned(bad), 1), "BUILD_CONFIGURATION_VOLUME_DOWNSAMPLE", Check);
        Reject("invalid-author-level-not-hidden", () => Make("invalid", Owned("2"), 2, options: new() { DownsampleLevel = -1 }), "VOLUME_RESOLUTION_LEVEL", Check);
        Reject("invalid-author-tolerance-not-hidden", () => Make("invalid", Owned("2"), 2, options: new() { DownsampleLevel = 1, RelativeDepthTolerance = float.NaN }), "VOLUME_RESOLUTION_DEPTH_TOLERANCE", Check);
        string? previous = Environment.GetEnvironmentVariable(Key);
        try
        {
            foreach (string processValue in new[] { "3", "invalid" })
            {
                Environment.SetEnvironmentVariable(Key, processValue);
                Check("process-environment-ignored/" + processValue, Make("environment", null, 1).Pass.Program!.CanonicalJson == oldProgram.CanonicalJson
                    && Make("environment-owned-empty", new Dictionary<string, string?>(), 1).Pass.Program!.CanonicalJson == oldProgram.CanonicalJson);
            }
        }
        finally { Environment.SetEnvironmentVariable(Key, previous); }
        foreach (var size in new[] { (13, 11), (1, 1), (1920, 1080), (4097, 2049), (16383, 8191) })
            for (int level = 0; level <= 3; level++)
            {
                int scale = 1 << level;
                var actual = RenderAuthoringBufferExtent.RenderLevel(level).Resolve(size.Item1, size.Item2);
                static int Reconstruct(int dimension, int scale) => (int)MathF.Max(1f, MathF.Ceiling(MathF.Round(1f / (1f / dimension)) / scale));
                Check("npot-extent/" + size.Item1 + "x" + size.Item2 + "/" + level,
                    actual.Width == Reconstruct(size.Item1, scale) && actual.Height == Reconstruct(size.Item2, scale));
            }
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var w = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("recipe", Recipe);
            w.WriteNumber("checksPassed", checks.Count); w.WriteNumber("fixtureCount", fixtures.Count);
            w.WriteBoolean("realSlangProducts", cooker is not null); w.WriteBoolean("browserExecutionVerified", false);
            w.WriteString("scope", "Pure typed Upsample target-owned quality setting; no ordinary environment override; existing depth guards, nearest four-tap reconstruction and shader bounds retained. Build/CaptureCommon/Temporal declarations require VolumeResolution.Probe. Quality and GPU timing require separate browser execution.");
            w.WriteStartArray("checks"); foreach (var c in checks) { w.WriteStartObject(); w.WriteString("name", c.Name); w.WriteBoolean("passed", c.Passed); w.WriteEndObject(); }
            w.WriteEndArray(); w.WriteEndObject();
        }
        Console.WriteLine("Volume resolution shader verification passed: " + checks.Count + " checks. Output: " + output);
    }

    private static Fixture Make(string name, IReadOnlyDictionary<string, string?>? config, int level,
        bool nativeLimit = false, bool resourceLimit = false, VolumeTransportResolutionOptions? options = null)
    {
        using var scope = config is null ? null : RenderBuildConfiguration.Own(config);
        options ??= new() { DownsampleLevel = 1, RelativeDepthTolerance = .025f, UseComputePair = true };
        var g = new ShaderGraphBuilder(); var builder = new RenderAuthoringBuilder();
        var uv = g.Input<ShaderFloat2>("uv", source: Source); var depth = g.Uniform<ShaderFloat>("currentDepth", source: Source);
        var samples = new Dictionary<string, RenderAuthoringSample>();
        ShaderSampled2D Resource(string id, Vector4 value)
        {
            var buffer = builder.StorageBuffer(id, RenderAuthoringBufferExtent.RenderLevel(level));
            var producer = new ShaderGraphBuilder(); builder.Compute("make-" + id, producer.Build("volumeFixtureRecord", producer.Constant(value, source: Source)), buffer);
            samples.Add(id, RenderAuthoringSample.Buffer(buffer, TextureFilter.Nearest)); return g.StorageBuffer(id);
        }
        var scattering = Resource("scattering", new(.1f, .2f, .3f, .25f));
        var transmission = Resource("transmission", new(.5f, .6f, .7f, 1f));
        if (resourceLimit) for (int i = 0; i < 6; i++) Resource("spare" + i, Vector4.Zero);
        var result = VolumeTransportShader.Upsample(g, scattering, transmission, uv, depth, options);
        var color = g.Compose(g.Add(result.Transport.ScatteringRadiance,
            g.Constant(new Vector3(.2f), ShaderSemantic.LinearColor, Source)), g.Constant(1f, Source));
        if (nativeLimit)
        {
            int count = Make("count", config, level).Pass.Program!.NativeFunctions.Length;
            for (int i = count; i < 32; i++) g.EnsureNative(new("lodSpare" + i, ShaderValueType.Float, ShaderSemantic.None, [], "1.0", [ShaderStage.Compute], ["float32"]) { Source = Source });
        }
        var program = g.Build("volumeFixtureUpsample", color); var output = builder.Shader("composite", builder.SceneColor, program,
            new Dictionary<string, float[]> { ["currentDepth"] = [.25f] }, samples: samples);
        var pass = builder.Build(builder.ToneMap("tone", output)).InspectPasses().Single(p => p.Id == "composite");
        return new(name, level, pass, options);
    }

    private static Dictionary<string, string?> Owned(string? value) => new(StringComparer.Ordinal) { [Key] = value };
    private static int ScaleId(ShaderProgram program) => program.Nodes.Single(n => n.Operation == "Native" && n.Name == "volumeLowExtent").Arguments[1];
    private static float Scale(ShaderProgram program) => program.Nodes[ScaleId(program)].Values.Single();
    private static string NormalizeScale(ShaderProgram program)
    {
        var root = JsonNode.Parse(program.CanonicalJson)!.AsObject();
        root["nodes"]!.AsArray()[ScaleId(program)]!["values"] = new JsonArray(JsonValue.Create(2f)); return root.ToJsonString();
    }
    private static bool SameNative(ShaderNativeFunction a, ShaderNativeFunction b) => a.Name == b.Name && a.ReturnType == b.ReturnType
        && a.ReturnSemantic == b.ReturnSemantic && a.Expression == b.Expression && a.Parameters.SequenceEqual(b.Parameters)
        && a.Stages.SequenceEqual(b.Stages) && a.RequiredCapabilities.SequenceEqual(b.RequiredCapabilities) && a.Source == b.Source;
    private static void Reject(string name, Action action, string code, Action<string, bool> check)
    { try { action(); check(name, false); } catch (RenderContractException e) { check(name, e.Message == code); } }
    private static void WriteFixture(string folder, Fixture fixture, WebGpuRenderResourceLayout layout, string? manifest)
    {
        using var stream = File.Create(Path.Combine(folder, "fixture.json")); using var w = new Utf8JsonWriter(stream, new() { Indented = true });
        w.WriteStartObject(); w.WriteString("name", fixture.Name); w.WriteNumber("fullWidth", 13); w.WriteNumber("fullHeight", 11);
        w.WriteNumber("downsampleLevel", fixture.Level); var extent = RenderAuthoringBufferExtent.RenderLevel(fixture.Level).Resolve(13, 11);
        w.WriteNumber("transportWidth", extent.Width); w.WriteNumber("transportHeight", extent.Height); w.WriteString("manifest", manifest);
        w.WriteString("entryPoint", "authoredMain"); w.WriteNumber("uniformByteSize", layout.UniformByteSize);
        w.WriteNumber("authorDownsampleLevel", fixture.Original.DownsampleLevel); w.WriteNumber("upsampleScale", Scale(fixture.Pass.Program!));
        w.WriteString("qualityContract", "Full render dimensions unchanged; explicit reduced transport sampling. Same-class View-depth four-tap reconstruction retains exact identity for unmatched surfaces. Thin surfaces can lose volume coverage.");
        w.WriteEndObject();
    }
}
