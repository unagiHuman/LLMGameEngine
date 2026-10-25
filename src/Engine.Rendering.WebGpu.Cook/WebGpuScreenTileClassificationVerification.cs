using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Typed source proof and independent tile/index checks. GPU execution is a separate gate.</summary>
internal static class WebGpuScreenTileClassificationVerification
{
    private sealed record Fixture(string Name, RenderAuthoringPass Pass, bool Applied, bool? ProductsApplied = true);
    public static async Task RunAsync(string outputDirectory, string? compiler, string? nativeBridge)
    {
        string output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output)) throw new ArgumentException("Verification output must be new.");
        Directory.CreateDirectory(output);
        using var cooker = compiler is null ? null : new WebGpuShaderCooker(compiler, Path.Combine(output, "cache"), nativeBridge);
        var checks = new List<(string Name, bool Passed)>();
        void Check(string name, bool passed)
        {
            checks.Add((name, passed));
            if (!passed) throw new InvalidOperationException("Screen tile verification failed: " + name);
        }
        Fixture[] fixtures = [Make("ordinary"), Make("renamed", renamed: true), Make("nested", nested: true),
            Make("eager-body-uniform", bodyUniform: true), Make("small", count: 2, applied: false),
            Make("multiple-outer", multiple: true, applied: false), Make("no-when", noWhen: true, applied: false),
            Make("fold", fold: true, applied: false), Make("redundant-sampled-predicate", redundant: true)];
        foreach (var fixture in fixtures)
        {
            string folder = Path.Combine(output, fixture.Name); Directory.CreateDirectory(folder);
            var p = fixture.Pass.Program!; string canonical = p.CanonicalJson;
            var generated = ColorShaderAuthoring.Generate(p); Check(fixture.Name + "/generated", generated.Success);
            var layout = WebGpuRenderResourceLayout.Create(fixture.Pass);
            string baseline = WebGpuAuthoringWrapper.Lower(ColorShaderAuthoring.Wrap(p, generated), generated, layout);
            var reused = WebGpuComputeValueReuse.Lower(p, generated, WebGpuSampleReadReuse.Lower(p, generated));
            var predicates = WebGpuNativePredicateReuse.Lower(p, generated, reused.Source);
            baseline = WebGpuComputeValueReuse.ReplacePrefix(baseline, generated, reused with { Source = predicates.Source });
            var lower = WebGpuScreenTileClassification.Lower(fixture.Pass, generated, layout, baseline);
            Check(fixture.Name + "/eligibility", (lower.Proof is not null) == fixture.Applied);
            Check(fixture.Name + "/direct-byte-exact", lower.DirectSource == baseline);
            var again = ColorShaderAuthoring.Generate(p);
            Check(fixture.Name + "/author-ir-windows-source-map-unchanged", canonical == p.CanonicalJson
                && again.GeneratedSource == generated.GeneratedSource && again.SourceMap.SequenceEqual(generated.SourceMap));
            await File.WriteAllTextAsync(Path.Combine(folder, "program.ir.json"), canonical);
            await File.WriteAllTextAsync(Path.Combine(folder, "windows.slang"), ColorShaderAuthoring.Wrap(p, generated));
            await File.WriteAllTextAsync(Path.Combine(folder, "direct.slang"), baseline);
            if (lower.Proof is null) continue;
            var proof = lower.Proof;
            string classify = lower.ClassifierSource!, active = lower.ActiveSource!;
            int prefixLines = generated.GeneratedSource.Split('\n').Length;
            string[] directLines = baseline.Split('\n'), classifyLines = classify.Split('\n'), activeLines = active.Split('\n');
            Check(fixture.Name + "/original-mapped-lines-retained", generated.SourceMap.All(m =>
                Enumerable.Range(m.GeneratedLineStart - 1, m.GeneratedLineEnd - m.GeneratedLineStart + 1).All(i =>
                    activeLines[i] == directLines[i] && (classifyLines[i] == directLines[i]
                        || directLines[i].Trim() == "[branch] if (_engineN" + proof.PredicateNodeId + ") {"
                        && classifyLines[i].Trim().StartsWith("_engineScreenTileLaneRequiresBody=_engineN" + proof.PredicateNodeId + "||_engineWhenInvalid", StringComparison.Ordinal)
                        && classifyLines[i].Trim().EndsWith("; [branch] if (false) {", StringComparison.Ordinal)))));
            Check(fixture.Name + "/only-branch-capture-and-private-declaration-change-prefix", Enumerable.Range(0, prefixLines)
                .Count(i => directLines[i] != classifyLines[i]) == 2
                && classify.Contains("static bool _engineWhenInvalid; static bool _engineScreenTileLaneRequiresBody;", StringComparison.Ordinal));
            Check(fixture.Name + "/inactive-original-output-finite-store", classify.Contains("outputValues[index]=bits.x;", StringComparison.Ordinal)
                && classify.Contains("_engineSampleInvalid||!_engineSampleFinite(result)", StringComparison.Ordinal));
            Check(fixture.Name + "/eager-uniform-input-validation-and-invalid-active", classify.Contains("_engineScreenTileLaneRequiresBody=_engineN" + proof.PredicateNodeId, StringComparison.Ordinal)
                && classify.Contains("||_engineWhenInvalid||_engineSampleInvalid", StringComparison.Ordinal)
                && classify.Contains("_engineScreenTileLaneActive=_engineScreenTileLaneRequiresBody;", StringComparison.Ordinal));
            Check(fixture.Name + "/single-author-evaluation-and-provisional-store-before-barriers", !classify.Contains("_engineScreenTilePredicate", StringComparison.Ordinal)
                && Count(classify, "float4 result=" + p.EntryPoint + "(") == 1
                && Count(classify, "outputValues[index]=bits.x;") == 1
                && classify.IndexOf("_engineScreenTileLaneRequiresBody=false;", StringComparison.Ordinal)
                    < classify.IndexOf("float4 result=" + p.EntryPoint + "(", StringComparison.Ordinal)
                && classify.IndexOf("outputValues[index]=bits.x;", StringComparison.Ordinal)
                    < classify.IndexOf("GroupMemoryBarrierWithGroupSync", StringComparison.Ordinal));
            Check(fixture.Name + "/partial-lanes-false-and-all-reach-both-barriers", classify.Contains("bool _engineScreenTileLaneActive=false;", StringComparison.Ordinal)
                && classify.Contains("if(tid.x<p.outWidth&&tid.y<p.outHeight)", StringComparison.Ordinal)
                && !classify.Contains("if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;", StringComparison.Ordinal)
                && Count(classify, "GroupMemoryBarrierWithGroupSync") == 2
                && classify.IndexOf("return;", classify.IndexOf("void authoredMain", StringComparison.Ordinal), StringComparison.Ordinal)
                    > classify.LastIndexOf("GroupMemoryBarrierWithGroupSync", StringComparison.Ordinal));
            Check(fixture.Name + "/target-supported-atomic-and-readonly-worklist-control", classify.Contains("RWStructuredBuffer<Atomic<uint>>", StringComparison.Ordinal)
                && classify.Contains("_engineScreenTileControl[3].add(1u)", StringComparison.Ordinal)
                && classify.Contains("_engineScreenTileControl[4u+slot].store(", StringComparison.Ordinal)
                && !classify.Contains("Interlocked", StringComparison.Ordinal)
                && active.Contains("StructuredBuffer<uint> _engineScreenTileControl", StringComparison.Ordinal)
                && !active.Contains("Atomic<uint>", StringComparison.Ordinal));
            Check(fixture.Name + "/remap-retains-original-bounds", active.Contains("localId.xy", StringComparison.Ordinal)
                && active.Contains("_engineScreenTileIndex>=_engineScreenTileControl[3]", StringComparison.Ordinal)
                && Count(active, "if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;") == 1);
            await File.WriteAllTextAsync(Path.Combine(folder, "classifier.slang"), classify);
            await File.WriteAllTextAsync(Path.Combine(folder, "active.slang"), active);
            await File.WriteAllTextAsync(Path.Combine(folder, "finalizer.slang"), lower.FinalizerSource);
            await File.WriteAllBytesAsync(Path.Combine(folder, "proof.json"), JsonSerializer.SerializeToUtf8Bytes(proof, WebGpuShaderJson.Default.WebGpuScreenTileProof));
            // Reflection remains authoritative. This fixture supplies runtime parameter placement,
            // rather than making the browser guess author Uniform/sample offsets from shader text.
            using (var fixtureStream = File.Create(Path.Combine(folder, "fixture.json")))
            using (var fw = new Utf8JsonWriter(fixtureStream, new() { Indented = true }))
            {
                fw.WriteStartObject(); fw.WriteString("name", fixture.Name); fw.WriteString("entryPoint", "authoredMain");
                fw.WriteString("program", "program.ir.json"); fw.WriteString("proof", "proof.json");
                fw.WriteStartObject("products");
                foreach (string product in new[] { "direct", "classifier", "active", "finalizer" })
                    fw.WriteString(product, product + ".manifest.json");
                fw.WriteEndObject(); fw.WriteNumber("paramsBinding", 31); fw.WriteNumber("paramsByteSize", 64);
                fw.WriteNumber("uniformBinding", 3); fw.WriteNumber("uniformByteSize", layout.UniformByteSize);
                fw.WriteStartArray("uniforms"); int offset = 0;
                foreach (var parameter in p.Parameters.Where(a => a.Kind == "uniform"))
                {
                    var values = fixture.Pass.Uniforms[parameter.Name];
                    fw.WriteStartObject(); fw.WriteString("name", parameter.Name); fw.WriteNumber("offset", offset);
                    fw.WriteStartArray("values"); foreach (float value in values) fw.WriteNumberValue(value); fw.WriteEndArray();
                    fw.WriteEndObject(); offset += values.Length;
                }
                fw.WriteEndArray(); fw.WriteStartArray("samples");
                foreach (var sample in layout.Samples)
                {
                    var binding = fixture.Pass.Samples[sample.Name];
                    fw.WriteStartObject(); fw.WriteString("name", sample.Name); fw.WriteString("kind", sample.Kind);
                    fw.WriteString("resource", sample.ResourceId); fw.WriteNumber("binding", sample.Binding);
                    fw.WriteNumber("uniformOffset", sample.UniformOffset); fw.WriteNumber("metadataFloats", sample.MetadataFloats);
                    fw.WriteString("filter", binding.Filter.ToString()); fw.WriteString("address", binding.Address.ToString());
                    fw.WriteEndObject();
                }
                fw.WriteEndArray(); fw.WriteEndObject();
            }
            if (cooker is not null)
            {
                var direct = await cooker.CookAuthoringProgramAsync(fixture.Pass);
                var products = await cooker.CookScreenTileProductsAsync(fixture.Pass);
                WebGpuShaderArtifacts.Write(direct, folder, "direct");
                if (fixture.ProductsApplied is bool expected)
                    Check(fixture.Name + "/optional-target-products", (products is not null) == expected);
                else
                {
                    // The redundant branch can retain its read for finite-validation effects.
                    // Do not require Slang to DCE it. Inspect independently cooked target
                    // reflection to decide whether optional resources fit the direct layout.
                    var candidateClassifier = await cooker.CookGeneratedAsync(new(classify, "authoredMain", ShaderStage.Compute)
                        { BindingAbi = direct.Manifest.BindingAbi + ":" + WebGpuScreenTileClassification.Abi + "c" }, generated.SourceMap, default);
                    var candidateActive = await cooker.CookGeneratedAsync(new(active, "authoredMain", ShaderStage.Compute)
                        { BindingAbi = direct.Manifest.BindingAbi + ":" + WebGpuScreenTileClassification.Abi + "a" }, generated.SourceMap, default);
                    bool compatible = direct.Manifest.RequiredLimits.StorageBuffersPerStage < 8
                        && new[] { candidateClassifier, candidateActive }.All(candidate =>
                            WebGpuShaderCooker.ScreenTileBindingsCompatible(direct.Manifest.Bindings, candidate.Manifest.Bindings));
                    Check(fixture.Name + "/actual-reflection-decides-optional-products", (products is not null) == compatible);
                    BindingSubsetChecks(Check, direct.Manifest.Bindings);
                }
                Check(fixture.Name + "/original-direct-cache-remains-identical", (await cooker.CookAuthoringProgramAsync(fixture.Pass)).Manifest.CacheKey == direct.Manifest.CacheKey);
                if (products is null)
                {
                    continue;
                }
                WebGpuShaderArtifacts.Write(products!.Classifier, folder, "classifier");
                WebGpuShaderArtifacts.Write(products.Active, folder, "active");
                WebGpuShaderArtifacts.Write(products.Finalizer, folder, "finalizer");
                Check(fixture.Name + "/reflection-storage-core-limit-and-private-control", new[] { products.Classifier, products.Active }
                    .All(s => s.Manifest.RequiredLimits.StorageBuffersPerStage <= 8
                        && s.Manifest.Bindings.Any(b => b.Group == 1 && b.Binding == 0 && b.Kind == (ReferenceEquals(s, products.Active) ? "read-only-storage-buffer" : "storage-buffer"))
                        && s.Manifest.BindingAbi.Length <= 256 && s.Manifest.SourceMap.SequenceEqual(generated.SourceMap)));
            }
        }
        IndexChecks(Check);
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var w = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("recipe", WebGpuScreenTileClassification.Recipe);
            w.WriteNumber("fixtureCount", fixtures.Length); w.WriteNumber("checksPassed", checks.Count);
            w.WriteBoolean("realSlangProducts", cooker is not null); w.WriteBoolean("browserExecutionVerified", false);
            w.WriteString("cpuScope", "Typed source-map/When proof, target reflection compatibility with explicit ABI mutation negatives, and independent tile coverage/index oracle; not execution of emitted shader.");
            w.WriteStartArray("checks");
            foreach (var c in checks) { w.WriteStartObject(); w.WriteString("name", c.Name); w.WriteBoolean("passed", c.Passed); w.WriteEndObject(); }
            w.WriteEndArray(); w.WriteEndObject();
        }
        Console.WriteLine("Screen tile classification verification passed: " + checks.Count + " checks. Output: " + output);
    }

    private static Fixture Make(string name, bool renamed = false, bool nested = false, bool bodyUniform = false,
        int count = 16, bool multiple = false, bool noWhen = false, bool fold = false, bool applied = true, bool redundant = false)
    {
        var g = new ShaderGraphBuilder(); g.ReuseComputeConstantProofs();
        var uv = g.Input<ShaderFloat2>("uv"); var incoming = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var resource = g.ColorBuffer(renamed ? "differentReadName" : "candidateRead");
        var threshold = g.Uniform<ShaderFloat>("thresholdValue");
        g.RegisterNative(new("candidateCoordinate", ShaderValueType.Float, ShaderSemantic.None,
            [new("point", redundant ? ShaderValueType.Float4 : ShaderValueType.Float2, redundant ? ShaderSemantic.LinearColor : ShaderSemantic.None)],
            "point.x", [ShaderStage.Compute], ["float32"]));
        var coordinate = redundant ? ShaderValue.From(g.Sample(resource, g.Constant(new System.Numerics.Vector2(.25f, .25f)), g.Constant(0f))) : ShaderValue.From(uv);
        var x = g.Call<ShaderFloat>("candidateCoordinate", null, coordinate); var enabled = g.Less(threshold, x);
        ShaderExpr<ShaderFloat4> Heavy()
        {
            var value = g.Sample(resource, uv, g.Constant(0f));
            for (int i = 0; i < count; i++) value = g.Add(value, g.Scale(incoming, g.Constant((i + 1) * .001f)));
            if (bodyUniform) value = g.Scale(value, g.Uniform<ShaderFloat>("insideGain"));
            if (nested) value = g.When(enabled, incoming, () => g.Scale(value, g.Constant(.5f)));
            if (fold)
            {
                var scale = g.FoldRange(2, g.Constant(0f), (_, a) => g.Add(a, g.Constant(1f)));
                value = g.Scale(value, scale);
            }
            return redundant ? incoming : value;
        }
        var result = noWhen ? Heavy() : g.When(enabled, incoming, Heavy);
        if (multiple) result = g.When(enabled, result, Heavy);
        result = g.Scale(result, g.Constant(1f)); // Preserve an eager suffix after the outer result.
        var p = g.Build(renamed ? "differentEntry" : "genericCandidate", result);
        var uniforms = new Dictionary<string, float[]> { ["thresholdValue"] = [.5f] };
        if (bodyUniform) uniforms.Add("insideGain", [1f]);
        var builder = new RenderAuthoringBuilder();
        var color = builder.Shader(renamed ? "different-pass" : "candidate", builder.SceneColor, p, uniforms,
            samples: new Dictionary<string, RenderAuthoringSample> { [resource.Name] = RenderAuthoringSample.Color(builder.SceneColor, TextureFilter.Nearest) });
        var pass = builder.Build(builder.ToneMap("tone", color)).InspectPasses().Single(p => p.Kind == "shader");
        return new(name, pass, applied, redundant ? null : true);
    }

    private static void BindingSubsetChecks(Action<string, bool> check, WebGpuShaderBinding[] direct)
    {
        // These are explicit ABI mutations of actual reflection, not a claim that a
        // particular Slang version will optimize away the redundant fixture's resource.
        var binding = direct.First(b => b.Group == 0);
        bool Fits(WebGpuShaderBinding[] original, params WebGpuShaderBinding[] optional)
            => WebGpuShaderCooker.ScreenTileBindingsCompatible(original, optional);
        check("binding-subset/actual-reflection-identity", Fits(direct, direct));
        check("binding-subset/optional-subset-admitted", Fits(direct, binding));
        check("binding-subset/debug-name-irrelevant", Fits(direct, binding with { Name = binding.Name + "Changed" }));
        check("binding-subset/missing-direct-resource-rejected", !Fits(direct.Where(b => b != binding).ToArray(), binding));
        check("binding-subset/additional-resource-rejected", !Fits(direct, binding with { Binding = direct.Max(b => b.Binding) + 1 }));
        check("binding-subset/kind-mismatch-rejected", !Fits(direct, binding with { Kind = binding.Kind + "Changed" }));
        check("binding-subset/type-mismatch-rejected", !Fits(direct, binding with { WgslType = binding.WgslType + "Changed" }));
        check("binding-subset/size-mismatch-rejected", !Fits(direct, binding with { MinBindingSize = binding.MinBindingSize + 4 }));
        check("binding-subset/duplicate-optional-rejected", !Fits(direct, binding, binding));
        check("binding-subset/duplicate-direct-rejected", !Fits([.. direct, binding], binding));
    }

    private static void IndexChecks(Action<string, bool> check)
    {
        foreach (var (width, height) in new[] { (1, 1), (7, 9), (9, 7), (13, 11), (16, 16), (1920, 1080), (3840, 2160), (4096, 4096) })
        {
            int columns = (width + 7) / 8, rows = (height + 7) / 8, total = columns * rows;
            check(width + "x" + height + "/bounded-control-allocation", WebGpuScreenTileClassification.ControlBytes(width, height) == 16L + total * 4L);
            foreach (int count in new[] { 0, 1, Math.Min(total, 65535), total }.Distinct())
            {
                int dispatchX = Math.Min(count, 65535), dispatchY = count == 0 ? 1 : (count + dispatchX - 1) / dispatchX;
                bool unique = dispatchX <= 65535 && dispatchY <= 65535;
                int[] probes = count == 0 ? [] : new[] { 0, count / 2, count - 1 }.Distinct().ToArray();
                foreach (int i in probes) unique &= (i / dispatchX) * dispatchX + i % dispatchX == i;
                check(width + "x" + height + "/2d-compact-header-" + count, unique && (count == 0 || dispatchX * dispatchY >= count));
                int capacityX = Math.Min(total, 65535), capacityY = (total + 65534) / 65535;
                bool complete = count == 0 || probes.All(i => i % dispatchX < capacityX && i / dispatchX < capacityY);
                bool noDuplicates = count >= 65535 || count == 0 || Enumerable.Range(1, Math.Max(0, capacityY - 1))
                    .All(y => y * dispatchX >= count);
                check(width + "x" + height + "/bounded-capacity-dispatch-" + count, complete && noDuplicates
                    && capacityX <= 65535 && capacityY <= 65535);
            }
            int edgeX = (columns - 1) * 8, edgeY = (rows - 1) * 8;
            int valid = Enumerable.Range(0, 64).Count(i => edgeX + i % 8 < width && edgeY + i / 8 < height);
            check(width + "x" + height + "/all-64-participate-partial-only-valid-write", valid == (width - edgeX) * (height - edgeY));
        }
        bool rejected = false;
        try { _ = WebGpuScreenTileClassification.ControlBytes(4097, 1); } catch (ArgumentOutOfRangeException) { rejected = true; }
        check("out-of-bound-control-allocation-rejected", rejected);
    }
    private static int Count(string text, string value) => text.Split(value, StringSplitOptions.None).Length - 1;
}
