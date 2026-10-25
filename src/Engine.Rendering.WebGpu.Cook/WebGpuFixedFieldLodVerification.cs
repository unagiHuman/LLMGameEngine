using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Actual public factory Plans come from FixedFieldLod.Probe, which alone references Vulkan.</summary>
internal static class WebGpuFixedFieldLodVerification
{
    public static async Task RunAsync(string outputDirectory, string? compiler, string? nativeBridge = null, string? fixturesDirectory = null)
    {
        if (fixturesDirectory is null) throw new ArgumentException("Pass --fixtures from Engine.Rendering.FixedFieldLod.Probe; actual standard factories are required.");
        string input = Path.GetFullPath(fixturesDirectory), output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output) || File.Exists(output)) throw new ArgumentException("Verification output must be new.");
        Directory.CreateDirectory(output);
        using var index = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(input, "fixtures.json")));
        if (index.RootElement.TryGetProperty("verification", out var selected) && selected.GetString() == "production-abi-regression")
        {
            await ProductionAbiRegressionAsync(output, input, compiler ?? throw new ArgumentException("This regression requires --compiler."), nativeBridge, index);
            return;
        }
        using var cooker = compiler is null ? null : new WebGpuShaderCooker(compiler, Path.Combine(output, "cache"), nativeBridge);
        var checks = new List<(string Name, bool Passed)>(); var fixtures = new List<(string Name, string Family)>();
        void Check(string name, bool passed)
        { checks.Add((name, passed)); if (!passed) throw new InvalidOperationException("Fixed-field LOD verification failed: " + name); }
        void Reject(string name, Action action, string code)
        { bool rejected = false; try { action(); } catch (WebGpuShaderCookException e) { rejected = e.Code == code; } Check(name, rejected); }
        foreach (var item in index.RootElement.GetProperty("fixtures").EnumerateArray())
        {
            string name = item.GetProperty("name").GetString()!, family = item.GetProperty("family").GetString()!;
            string planText = await File.ReadAllTextAsync(Path.Combine(input, item.GetProperty("plan").GetString()!));
            var plan = RenderAuthoringPlanJson.Parse(planText); string originalPlan = plan.CanonicalJson;
            var pass = plan.InspectPasses().Single(p => p.Id == item.GetProperty("passId").GetString());
            var buffer = plan.InspectBuffers().Single(b => b.ResourceId == pass.Output);
            var second = pass.ComputePairOutputs is { } pair ? plan.InspectBuffers().Single(b => b.ResourceId == pair.SecondResource) : null;
            bool packed = buffer.Format != RenderAuthoringBufferFormat.Rgba32Float;
            var program = pass.Program!; var generated = ComputeShaderAuthoring.Generate(program, packed);
            Check(name + "/actual-factory-generated", generated.Success);
            var layout = WebGpuRenderResourceLayout.Create(pass);
            string windows = ComputeShaderAuthoring.Wrap(program, generated), baseline = WebGpuAuthoringWrapper.Lower(windows, generated, layout);
            var level0 = WebGpuFixedFieldLod.Lower(pass, generated, baseline, 1, buffer, second);
            Check(name + "/level0-byte-exact-and-no-proof", level0.Source == baseline && level0.Proof is null);
            Check(name + "/original-logical-storage-and-history", buffer.Extent.RelativeLevel == 0
                && plan.InspectHistories().All(h => h.Extent == buffer.Extent));
            foreach (int stride in new[] { 2, 4 })
            {
                string test = name + "-s" + stride, folder = Path.Combine(output, test);
                if (item.GetProperty("invalidStride").GetInt32() == stride)
                { Reject(test + "/reject-partial-tile", () => WebGpuFixedFieldLod.Lower(pass, generated, baseline, stride, buffer, second), "WEBGPU_FIXED_FIELD_LOD_LAYOUT"); continue; }
                var lowered = WebGpuFixedFieldLod.Lower(pass, generated, baseline, stride, buffer, second);
                var proof = lowered.Proof ?? throw new InvalidOperationException(test + "/not-qualified");
                Check(test + "/qualifies-by-standard-family", proof.Family == family && proof.Stride == stride
                    && proof.LogicalWidth == buffer.Extent.Width && proof.LogicalHeight == buffer.Extent.Height
                    && proof.Channels == (int)buffer.Format && proof.AtlasColumns == (family == "coast-material" ? 2 : 1) && proof.Paired == (second is not null));
                Check(test + "/deterministic-source-and-proof", WebGpuFixedFieldLod.Lower(pass, generated, baseline, stride, buffer, second) == lowered);
                int start = baseline.IndexOf("void authoredMain(uint3 tid:SV_DispatchThreadID)", StringComparison.Ordinal);
                Check(test + "/typed-function-and-wrapper-before-executor-unchanged", lowered.Source[..start] == baseline[..start]);
                Check(test + "/fine-centre-and-guarded-nearest-copy", lowered.Source.Contains("tid.xy*" + stride + "u", StringComparison.Ordinal)
                    && lowered.Source.Contains("float2(_engineFixedFieldLodPixel)+.5", StringComparison.Ordinal)
                    && lowered.Source.Contains("outputValues[index]=_engineComputeBits.x", StringComparison.Ordinal)
                    && (!proof.Paired || lowered.Source.Contains("secondOutputValues[index]=_engineComputeSecondBits.x", StringComparison.Ordinal))
                    && Count(lowered.Source, "!_engineSampleFinite(_engineComputeResult)") == Count(baseline, "!_engineSampleFinite(_engineComputeResult)")
                    && Count(lowered.Source, "!_engineSampleFinite(_engineComputeSecondResult)") == Count(baseline, "!_engineSampleFinite(_engineComputeSecondResult)")
                    && Count(lowered.Source, "_engineSampleInvalid=true") == Count(baseline, "_engineSampleInvalid=true"));
                Check(test + "/public-ir-and-source-map-not-mutated", plan.CanonicalJson == originalPlan
                    && ComputeShaderAuthoring.Generate(program, packed).GeneratedSource == generated.GeneratedSource
                    && ComputeShaderAuthoring.Generate(program, packed).SourceMap.SequenceEqual(generated.SourceMap));
                var proofText = string.Join('\n', WebGpuFixedFieldLod.Recipe, program.IrSha256, family, stride.ToString(), buffer.Extent.Width.ToString(),
                    buffer.Extent.Height.ToString(), proof.AtlasColumns.ToString(), proof.Channels.ToString(), proof.Paired ? "pair" : "single", WebGpuShaderCooker.Hash(Encoding.UTF8.GetBytes(lowered.Source)));
                Check(test + "/proof-binds-ir-layout-source-policy", proof.ProofSha256 == WebGpuShaderCooker.Hash(Encoding.UTF8.GetBytes(proofText)));
                Directory.CreateDirectory(folder);
                await File.WriteAllTextAsync(Path.Combine(folder, "plan.json"), originalPlan);
                await File.WriteAllTextAsync(Path.Combine(folder, "windows.slang"), windows);
                await File.WriteAllTextAsync(Path.Combine(folder, "old.slang"), baseline);
                await File.WriteAllTextAsync(Path.Combine(folder, "new.slang"), lowered.Source);
                string? oldManifest = null, newManifest = null;
                if (cooker is not null)
                {
                    bool mask = WebGpuShaderCooker.UsesUnifiedValidationMask(program);
                    var oldRequest = new WebGpuShaderRequest(baseline, "authoredMain", ShaderStage.Compute)
                        { BindingAbi = WebGpuAuthoringWrapper.BindingAbi("fixed-field-verification-baseline", layout), UnifyComputeValidationMask = mask };
                    var candidateRequest = new WebGpuShaderRequest(lowered.Source, "authoredMain", ShaderStage.Compute)
                        { BindingAbi = WebGpuAuthoringWrapper.BindingAbi("fixed-field-verification", layout) + ":" + proof.Recipe + ":" + proof.ProofSha256,
                            UnifyComputeValidationMask = mask, FixedFieldLod = proof };
                    var old = await cooker.CookGeneratedAsync(oldRequest, generated.SourceMap, default);
                    var candidate = await cooker.CookGeneratedAsync(candidateRequest, generated.SourceMap, default);
                    var hit = await cooker.CookGeneratedAsync(candidateRequest, generated.SourceMap, default);
                    oldManifest = Path.GetFileName(WebGpuShaderArtifacts.Write(old, folder, "old").ManifestPath);
                    newManifest = Path.GetFileName(WebGpuShaderArtifacts.Write(candidate, folder, "new").ManifestPath);
                    Check(test + "/real-slang-reflection-unchanged", old.Manifest.Bindings.SequenceEqual(candidate.Manifest.Bindings)
                        && old.Manifest.RequiredLimits == candidate.Manifest.RequiredLimits && candidate.Manifest.RequiredLimits.StorageBuffersPerStage <= 8
                        && candidate.Manifest.SourceMap.SequenceEqual(generated.SourceMap) && candidate.Manifest.FixedFieldLod == proof);
                    Check(test + "/distinct-cache-and-zero-compile-hit", old.Manifest.CacheKey != candidate.Manifest.CacheKey
                        && hit.Telemetry.CacheHit && hit.Telemetry.CompileInvocations == 0 && hit.Wgsl == candidate.Wgsl && hit.Manifest.CacheKey == candidate.Manifest.CacheKey
                        && hit.Manifest.FixedFieldLod == candidate.Manifest.FixedFieldLod && hit.Manifest.SourceMap.SequenceEqual(candidate.Manifest.SourceMap));
                }
                WriteFixture(folder, test, family, pass, layout, proof, oldManifest, newManifest);
                fixtures.Add((test, family));
            }
            foreach (int bad in new[] { 0, 3, 8 }) Reject(name + "/invalid-stride-" + bad, () => WebGpuFixedFieldLod.Lower(pass, generated, baseline, bad, buffer, second), "WEBGPU_FIXED_FIELD_LOD_POLICY");
            Reject(name + "/wrong-logical-layout", () => WebGpuFixedFieldLod.Lower(pass, generated, baseline, 2,
                buffer with { Extent = new(buffer.Extent.Width + 2, buffer.Extent.Height) }, second), "WEBGPU_FIXED_FIELD_LOD_LAYOUT");
            Reject(name + "/missing-executor-finite-guard", () => WebGpuFixedFieldLod.Lower(pass, generated,
                baseline.Replace("!_engineSampleFinite(_engineComputeResult)", "false", StringComparison.Ordinal), 2, buffer, second), "WEBGPU_FIXED_FIELD_LOD_ABI");
            var clone = JsonNode.Parse(originalPlan)!;
            var clonePass = clone["passes"]!.AsArray().Single(p => p!["id"]!.GetValue<string>() == pass.Id)!;
            string rootName = family switch { "grid-splat-density" => "gridSplatDensityRecord", "coast-material" => "waterCoastMaterialAdvance", "coast" => "waterCoastAdvance", _ => "waterFoamAdvance" };
            var native = clonePass["program"]!["nativeFunctions"]!.AsArray().Single(f => f!["name"]!.GetValue<string>() == rootName)!;
            native["expression"] = "(" + native["expression"]!.GetValue<string>() + ")+float4(0.0)";
            bool unqualified = false;
            try
            {
                var mutant = RenderAuthoringPlanJson.Parse(clone.ToJsonString()).InspectPasses().Single(p => p.Id == pass.Id);
                var mutantGenerated = ComputeShaderAuthoring.Generate(mutant.Program!, packed);
                var mutantSource = WebGpuAuthoringWrapper.Lower(ComputeShaderAuthoring.Wrap(mutant.Program!, mutantGenerated), mutantGenerated, WebGpuRenderResourceLayout.Create(mutant));
                unqualified = WebGpuFixedFieldLod.Lower(mutant, mutantGenerated, mutantSource, 2, buffer, second).Proof is null;
            }
            catch (RenderContractException) { unqualified = true; }
            Check(name + "/native-clone-mutation-never-qualifies", unqualified);
        }
        foreach (string entry in new[] { "gridSplatDensityMain", "waterFoamFieldMain", "waterCoastFieldMain", "waterCoastMaterialFieldMain" })
        {
            var b = new RenderAuthoringBuilder(); var g = new ShaderGraphBuilder();
            var buffer = b.StorageBuffer("fake", new(16, 16)); b.Compute("fake", g.Build(entry, g.Constant(Vector4.One)), buffer);
            var plan = b.Build(b.ToneMap("tone", b.SceneColor)); var pass = plan.InspectPasses().Single(p => p.Kind == "compute");
            var generated = ComputeShaderAuthoring.Generate(pass.Program!); var layout = WebGpuRenderResourceLayout.Create(pass);
            string source = WebGpuAuthoringWrapper.Lower(ComputeShaderAuthoring.Wrap(pass.Program!, generated), generated, layout);
            var unchanged = WebGpuFixedFieldLod.Lower(pass, generated, source, 4, plan.InspectBuffers().Single());
            Check("arbitrary-same-entry/" + entry, unchanged.Source == source && unchanged.Proof is null);
        }
        foreach (int width in new[] { 16, 32, 256, 512 }) foreach (int stride in new[] { 2, 4 })
        {
            int columns = width == 32 || width == 512 ? 2 : 1, tile = width / columns;
            Check("atlas-blocks-stay-within-slot/" + width + "/" + stride, Enumerable.Range(0, width / stride)
                .All(group => group * stride / tile == (group * stride + stride - 1) / tile));
        }
        using (var stream = File.Create(Path.Combine(output, "fixtures.json"))) using (var w = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            w.WriteStartObject(); w.WriteStartArray("fixtures"); foreach (var f in fixtures) { w.WriteStartObject(); w.WriteString("name", f.Name); w.WriteString("family", f.Family); w.WriteString("directory", f.Name); w.WriteEndObject(); } w.WriteEndArray(); w.WriteEndObject();
        }
        using (var stream = File.Create(Path.Combine(output, "report.json"))) using (var w = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("recipe", WebGpuFixedFieldLod.Recipe);
            w.WriteNumber("checksPassed", checks.Count); w.WriteNumber("fixtureCount", fixtures.Count);
            w.WriteBoolean("realSlangProducts", cooker is not null); w.WriteBoolean("browserExecutionVerified", false);
            w.WriteString("scope", "Actual factory IR, exact helper qualification, target executor proof; compiler/reflection/cache if provided. GPU tests have a separate receipt. Sparse approximation preserves full logical storage, not original fine-grid results or conservative flux.");
            w.WriteStartArray("checks"); foreach (var c in checks) { w.WriteStartObject(); w.WriteString("name", c.Name); w.WriteBoolean("passed", c.Passed); w.WriteEndObject(); } w.WriteEndArray(); w.WriteEndObject();
        }
        Console.WriteLine("Fixed-field LOD verification passed: " + checks.Count + " checks. Output: " + output);
    }

    private static int Count(string source, string token) => source.Split(token, StringSplitOptions.None).Length - 1;
    private static async Task ProductionAbiRegressionAsync(string output, string input, string compiler, string? nativeBridge, JsonDocument index)
    {
        var checks = new List<(string Name, bool Passed)>();
        void Check(string name, bool passed)
        { checks.Add((name, passed)); if (!passed) throw new InvalidOperationException("Fixed-field production ABI regression failed: " + name); }
        using var baseline = new WebGpuShaderCooker(compiler, Path.Combine(output, "cache"), nativeBridge);
        using var lowered = new WebGpuShaderCooker(compiler, Path.Combine(output, "cache"), nativeBridge, fixedFieldDownsampleLevel: 1);
        var declarations = index.RootElement.GetProperty("fixtures").EnumerateArray().ToArray();
        Check("selected-actual-factories-only", declarations.Length == 2
            && declarations.Select(d => d.GetProperty("name").GetString()).Order().SequenceEqual(new[] { "density-rgba", "material-pair" }));
        foreach (var declaration in declarations)
        {
            string name = declaration.GetProperty("name").GetString()!;
            var plan = RenderAuthoringPlanJson.Parse(await File.ReadAllTextAsync(Path.Combine(input, declaration.GetProperty("plan").GetString()!)));
            var pass = plan.InspectPasses().Single(p => p.Id == declaration.GetProperty("passId").GetString());
            var first = plan.InspectBuffers().Single(b => b.ResourceId == pass.Output);
            var second = pass.ComputePairOutputs is { } pair ? plan.InspectBuffers().Single(b => b.ResourceId == pair.SecondResource) : null;
            var layout = WebGpuRenderResourceLayout.Create(pass);
            var original = await baseline.CookAuthoringProgramAsync(pass, false, default, first, second);
            var candidate = await lowered.CookAuthoringProgramAsync(pass, false, default, first, second);
            var hit = await lowered.CookAuthoringProgramAsync(pass, false, default, first, second);
            Check(name + "/actual-authoring-pipeline-proof", original.Manifest.FixedFieldLod is null
                && candidate.Manifest.FixedFieldLod is { Stride: 2 } proof && proof.Paired == (second is not null)
                && proof.LogicalWidth == first.Extent.Width && proof.LogicalHeight == first.Extent.Height);
            Check(name + "/resource-layout-abi-survives-target-recipe", candidate.Manifest.BindingAbi.StartsWith("engine-webgpu-wgsl-v1:" + layout.LayoutAbi + ":fflod1:", StringComparison.Ordinal)
                && candidate.Manifest.BindingAbi.Split(':')[^1].Length == 64 && candidate.Manifest.BindingAbi.Length <= 256);
            Check(name + "/same-reflected-layout-and-map", original.Manifest.Bindings.SequenceEqual(candidate.Manifest.Bindings)
                && original.Manifest.RequiredLimits == candidate.Manifest.RequiredLimits && original.Manifest.SourceMap.SequenceEqual(candidate.Manifest.SourceMap));
            Check(name + "/actual-cache-policy-and-proof", original.Manifest.CacheKey != candidate.Manifest.CacheKey
                && hit.Telemetry.CacheHit && hit.Telemetry.CompileInvocations == 0 && hit.Manifest.FixedFieldLod == candidate.Manifest.FixedFieldLod
                && hit.Manifest.BindingAbi == candidate.Manifest.BindingAbi && hit.Wgsl == candidate.Wgsl);
            string folder = Path.Combine(output, name); Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, "plan.json"), plan.CanonicalJson);
            WebGpuShaderArtifacts.Write(original, folder, "production-old");
            WebGpuShaderArtifacts.Write(candidate, folder, "production-new");
        }
        using var stream = File.Create(Path.Combine(output, "report.json")); using var w = new Utf8JsonWriter(stream, new() { Indented = true });
        w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("verification", "production-abi-regression");
        w.WriteNumber("fixtureCount", declarations.Length); w.WriteNumber("checksPassed", checks.Count); w.WriteBoolean("realSlangProducts", true);
        w.WriteBoolean("browserExecutionVerified", false);
        w.WriteString("scope", "Selected actual CookAuthoringProgramAsync pipelines preserve layout ABI alongside target LOD, reflected bindings, source map, cache and typed proof. This regression addresses the production startup RESOURCE_LAYOUT failure; it does not relabel the previous direct executor GPU receipt as production-owner verification.");
        w.WriteStartArray("checks"); foreach (var c in checks) { w.WriteStartObject(); w.WriteString("name", c.Name); w.WriteBoolean("passed", c.Passed); w.WriteEndObject(); } w.WriteEndArray(); w.WriteEndObject();
        Console.WriteLine("Fixed-field production ABI regression passed: " + checks.Count + " checks, two actual factories.");
    }
    private static void WriteFixture(string folder, string name, string family, RenderAuthoringPass pass,
        WebGpuRenderResourceLayout layout, WebGpuFixedFieldLodProof proof, string? oldManifest, string? newManifest)
    {
        var values = new float[layout.UniformByteSize / 4]; var offsets = new Dictionary<string, int>(); int offset = 0;
        foreach (var p in pass.Program!.Parameters.Where(p => p.Kind == "uniform")) { offsets.Add(p.Name, offset); var v = pass.Uniforms[p.Name]; v.CopyTo(values, offset); offset += v.Length; }
        if (offset != layout.UniformFloatCount || layout.ReadOnlyArenaBinding is not null) throw new Exception("Unexpected field fixture layout.");
        foreach (var s in layout.Samples) { int o = s.UniformOffset; values[o] = proof.LogicalWidth; values[o + 1] = proof.LogicalHeight; values[o + 2] = 1; values[o + 3] = (int)pass.Samples[s.Name].Filter; values[o + 4] = (int)pass.Samples[s.Name].Address; values[o + 5] = 4; }
        using var stream = File.Create(Path.Combine(folder, "fixture.json")); using var w = new Utf8JsonWriter(stream, new() { Indented = true });
        w.WriteStartObject(); w.WriteString("name", name); w.WriteString("family", family); w.WriteNumber("width", proof.LogicalWidth); w.WriteNumber("height", proof.LogicalHeight);
        w.WriteNumber("channels", proof.Channels); w.WriteNumber("stride", proof.Stride); w.WriteNumber("atlasColumns", proof.AtlasColumns); w.WriteBoolean("paired", proof.Paired);
        w.WriteString("oldManifest", oldManifest); w.WriteString("newManifest", newManifest); w.WriteString("oldWgsl", "old.wgsl"); w.WriteString("newWgsl", "new.wgsl");
        w.WriteString("irSha256", pass.Program.IrSha256); w.WriteString("proofSha256", proof.ProofSha256);
        w.WriteStartObject("uniformOffsets"); foreach (var p in offsets) w.WriteNumber(p.Key, p.Value); w.WriteEndObject();
        w.WriteStartArray("uniformValues"); foreach (float v in values) w.WriteNumberValue(v); w.WriteEndArray();
        w.WriteStartArray("samples"); foreach (var s in layout.Samples) { w.WriteStartObject(); w.WriteString("name", s.Name); w.WriteNumber("binding", s.Binding); w.WriteString("resource", pass.Samples[s.Name].ResourceId); w.WriteEndObject(); } w.WriteEndArray();
        w.WriteEndObject();
    }
}
