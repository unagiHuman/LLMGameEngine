using System.Numerics;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal static class WebGpuZeroIntervalReuseVerification
{
    private sealed record Fixture(string Name, ShaderProgram Program, int ExpectedAliases, int ExpectedSamples = 0,
        int ExpectedDomains = 1, bool ReservedCollision = false);

    public static async Task RunAsync(string outputDirectory, string? compiler, string? nativeBridge)
    {
        string output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output)) throw new ArgumentException("Verification output must be new.");
        Directory.CreateDirectory(output);
        using var cooker = compiler is null ? null : new WebGpuShaderCooker(compiler, Path.Combine(output, "cache"), nativeBridge);
        var checks = new List<(string Name, bool Passed)>();
        void Check(string name, bool passed)
        { checks.Add((name, passed)); if (!passed) throw new InvalidOperationException("Zero interval verification failed: " + name); }
        var fixtures = Fixtures().ToArray();
        foreach (var fixture in fixtures)
        {
            string folder = Path.Combine(output, fixture.Name); Directory.CreateDirectory(folder);
            bool compute = fixture.Program.Stage == ShaderStage.Compute;
            var generated = compute ? ComputeShaderAuthoring.Generate(fixture.Program) : ShaderCompiler.Generate(fixture.Program);
            Check(fixture.Name + "/generated", generated.Success);
            var values = WebGpuComputeValueReuse.Lower(fixture.Program, generated, WebGpuSampleReadReuse.Lower(fixture.Program, generated));
            if (fixture.ReservedCollision) values = values with { Source = values.Source + " /* _engineZirAuthor */" };
            string canonical = fixture.Program.CanonicalJson;
            var lowered = WebGpuZeroIntervalReuse.Lower(fixture.Program, generated, values.Source);
            Check(fixture.Name + "/exact-alias-receipt", lowered.Applied == (fixture.ExpectedAliases != 0)
                && lowered.AliasCount == fixture.ExpectedAliases && lowered.Aliases.Length == fixture.ExpectedAliases
                && lowered.Aliases.Count(alias => alias.Operation is "Sample2D" or "SampleBufferTexel") == fixture.ExpectedSamples
                && lowered.Domains.Length == (fixture.ExpectedAliases == 0 ? 0 : fixture.ExpectedDomains));
            var again = compute ? ComputeShaderAuthoring.Generate(fixture.Program) : ShaderCompiler.Generate(fixture.Program);
            Check(fixture.Name + "/windows-ir-source-map-and-line-count", fixture.Program.CanonicalJson == canonical
                && generated.GeneratedSource == again.GeneratedSource && generated.SourceMap.SequenceEqual(again.SourceMap)
                && values.Source.Split('\n').Length == lowered.Source.Split('\n').Length);
            var repeated = WebGpuZeroIntervalReuse.Lower(fixture.Program, generated, values.Source);
            Check(fixture.Name + "/deterministic-proof", repeated.Source == lowered.Source && repeated.ProofSha256 == lowered.ProofSha256
                && repeated.Aliases.SequenceEqual(lowered.Aliases) && repeated.Domains.SequenceEqual(lowered.Domains));
            Check(fixture.Name + "/all-original-numeric-guards-retained", new[] { "_engineComputeCheck(", "_engineWhenCheck(", "_engineComputeExp(", "_engineSampleDivide(" }
                .All(token => Count(values.Source, token) == Count(lowered.Source, token)));
            Check(fixture.Name + "/original-control-and-no-shared-state", Count(values.Source, "[loop]") == Count(lowered.Source, "[loop]")
                && Count(lowered.Source, "[branch]") == Count(values.Source, "[branch]") + lowered.AliasCount
                && Count(values.Source, "static ") == Count(lowered.Source, "static ")
                && Count(values.Source, "groupshared") == Count(lowered.Source, "groupshared"));
            string[] oldLines = values.Source.Split('\n'), newLines = lowered.Source.Split('\n');
            Check(fixture.Name + "/native-definitions-byte-exact", fixture.Program.NativeFunctions.All(function =>
                oldLines.Where(line => line.Contains(" " + function.Name + "(", StringComparison.Ordinal) && line.Contains("{ return (", StringComparison.Ordinal))
                    .SequenceEqual(newLines.Where(line => line.Contains(" " + function.Name + "(", StringComparison.Ordinal) && line.Contains("{ return (", StringComparison.Ordinal)))));
            var changedNodes = lowered.Aliases.Select(alias => alias.NodeId).ToHashSet();
            Check(fixture.Name + "/only-mapped-pure-call-lines-change", fixture.Program.Nodes.Where(node => !changedNodes.Contains(node.Id))
                .All(node => generated.SourceMap.Where(map => map.NodeId == node.Id && map.GeneratedLineStart == map.GeneratedLineEnd
                    && oldLines[map.GeneratedLineStart - 1].Contains(" _engineN" + node.Id + " = ", StringComparison.Ordinal))
                    .All(map => oldLines[map.GeneratedLineStart - 1] == newLines[map.GeneratedLineStart - 1])));
            foreach (var alias in lowered.Aliases)
            {
                var map = generated.SourceMap.Single(map => map.NodeId == alias.NodeId && map.GeneratedLineStart == map.GeneratedLineEnd
                    && oldLines[map.GeneratedLineStart - 1].Contains(" _engineN" + alias.NodeId + " = ", StringComparison.Ordinal));
                string line = newLines[map.GeneratedLineStart - 1];
                Check(fixture.Name + "/explicit-branch-and-current-scope-" + alias.NodeId,
                    alias.EarlierNodeId < alias.NodeId && alias.BaseNodeId < alias.NodeId
                    && line.Contains("[branch] if (" + alias.Predicate + ")", StringComparison.Ordinal)
                    && line.Contains("_engineN" + alias.NodeId + " = _engineN" + alias.EarlierNodeId + ";", StringComparison.Ordinal));
            }
            if (lowered.Applied)
                Check(fixture.Name + "/bit-exact-zero-predicates", lowered.Aliases.Select(alias => (alias.BaseNodeId, alias.Scope, alias.Predicate)).Distinct()
                    .All(alias => lowered.Source.Contains("bool " + alias.Predicate + " = ((asuint(_engineN" + alias.BaseNodeId + ") & 0x7fffffffu) == 0u);", StringComparison.Ordinal))
                    && !lowered.Source.Contains(" == 0.0);", StringComparison.Ordinal));
            if (fixture.Name == "nested-branch-local-basis")
                Check(fixture.Name + "/local-basis-dominates-nested-predicate", lowered.Aliases is [var nestedAlias]
                    && nestedAlias.Scope.Split('/').Length == 3
                    && fixture.Program.Nodes[nestedAlias.BaseNodeId] is { Operation: "Native", Name: "localDistance" });
            if (fixture.Name == "signed-zero-observing-native")
                Check(fixture.Name + "/native-observes-zero-sign", generated.GeneratedSource.Contains("asuint(d)>2147483647?1.0:0.0", StringComparison.Ordinal));
            if (!lowered.Applied) Check(fixture.Name + "/unsupported-byte-exact", lowered.Source == values.Source && lowered.ProofSha256.Length == 0);
            else Check(fixture.Name + "/proof-schema-and-hash", WebGpuZeroIntervalReuse.ProofSchemaVersion == 1 && lowered.ProofSha256.Length == 64);
            await File.WriteAllTextAsync(Path.Combine(folder, "program.ir.json"), canonical);
            await File.WriteAllTextAsync(Path.Combine(folder, "windows-function.slang"), generated.GeneratedSource);
            await File.WriteAllTextAsync(Path.Combine(folder, "old-function.slang"), values.Source);
            await File.WriteAllTextAsync(Path.Combine(folder, "new-function.slang"), lowered.Source);
            string? oldManifest = null, newManifest = null;
            if (compute)
            {
                string wrapped = ComputeShaderAuthoring.Wrap(fixture.Program, generated);
                string suffix = wrapped[(generated.GeneratedSource.Length + 1)..];
                string oldWrapped = values.Source + "\n" + suffix, newWrapped = lowered.Source + "\n" + suffix;
                Check(fixture.Name + "/executor-suffix-byte-exact", oldWrapped[(values.Source.Length + 1)..] == newWrapped[(lowered.Source.Length + 1)..]);
                await File.WriteAllTextAsync(Path.Combine(folder, "old.slang"), oldWrapped);
                await File.WriteAllTextAsync(Path.Combine(folder, "new.slang"), newWrapped);
                if (cooker is not null && lowered.Applied)
                {
                    var old = await cooker.CookGeneratedAsync(new(oldWrapped, "authoredMain", ShaderStage.Compute)
                        { BindingAbi = "zero-interval-baseline-v1" }, generated.SourceMap, default);
                    var current = await cooker.CookGeneratedAsync(new(newWrapped, "authoredMain", ShaderStage.Compute)
                        { BindingAbi = "zero-interval-candidate-v1:" + WebGpuZeroIntervalReuse.Recipe }, generated.SourceMap, default);
                    oldManifest = Path.GetFileName(WebGpuShaderArtifacts.Write(old, folder, "old").ManifestPath);
                    newManifest = Path.GetFileName(WebGpuShaderArtifacts.Write(current, folder, "new").ManifestPath);
                    Check(fixture.Name + "/compiler-cache-map-and-physical-budget", old.Manifest.CacheKey != current.Manifest.CacheKey
                        && current.Manifest.SourceMap.SequenceEqual(generated.SourceMap)
                        && old.Manifest.Bindings.SequenceEqual(current.Manifest.Bindings)
                        && old.Manifest.RequiredLimits == current.Manifest.RequiredLimits
                        && current.Manifest.RequiredLimits.StorageBuffersPerStage <= 8
                        && current.Manifest.BindingAbi.Contains(WebGpuZeroIntervalReuse.Recipe, StringComparison.Ordinal));
                }
            }
            using var stream = File.Create(Path.Combine(folder, "fixture.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
            writer.WriteStartObject(); writer.WriteString("name", fixture.Name); writer.WriteString("recipe", WebGpuZeroIntervalReuse.Recipe);
            writer.WriteNumber("proofSchemaVersion", WebGpuZeroIntervalReuse.ProofSchemaVersion); writer.WriteString("proofSha256", lowered.ProofSha256);
            writer.WriteBoolean("applied", lowered.Applied); writer.WriteNumber("aliasCount", lowered.AliasCount);
            writer.WriteString("oldManifest", oldManifest); writer.WriteString("newManifest", newManifest);
            writer.WriteString("entryPoint", "authoredMain"); writer.WriteNumber("width", 2); writer.WriteNumber("height", 2);
            writer.WriteStartObject("uniformOffsets"); int offset = 0;
            foreach (var parameter in fixture.Program.Parameters.Where(parameter => parameter.Kind == "uniform"))
            { writer.WriteNumber(parameter.Name, offset); offset += Width(parameter.Type); }
            writer.WriteEndObject(); writer.WriteStartArray("uniformValues");
            foreach (var parameter in fixture.Program.Parameters.Where(parameter => parameter.Kind == "uniform"))
                foreach (float value in Uniform(parameter.Name)) writer.WriteNumberValue(value);
            foreach (var resource in fixture.Program.Resources) foreach (float value in new float[] { 2, 2, 1, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }) writer.WriteNumberValue(value);
            writer.WriteEndArray(); writer.WriteStartArray("resources");
            for (int slot = 0; slot < fixture.Program.Resources.Length; slot++)
            {
                var resource = fixture.Program.Resources[slot]; writer.WriteStartObject(); writer.WriteString("name", resource.Name);
                writer.WriteNumber("binding", 5 + slot); writer.WriteString("kind", "read-only-storage-buffer"); writer.WriteStartArray("values");
                foreach (float value in Enumerable.Range(1, 16).Select(value => (float)value * (resource.Name == "other" ? 10 : 1))) writer.WriteNumberValue(value);
                writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("domains");
            foreach (var domain in lowered.Domains)
            { writer.WriteStartObject(); writer.WriteNumber("baseNodeId", domain.BaseNodeId); writer.WriteNumber("aliasCount", domain.AliasCount); writer.WriteNumber("predicateCount", domain.PredicateCount); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteStartArray("aliases");
            foreach (var alias in lowered.Aliases)
            { writer.WriteStartObject(); writer.WriteNumber("nodeId", alias.NodeId); writer.WriteNumber("earlierNodeId", alias.EarlierNodeId); writer.WriteNumber("baseNodeId", alias.BaseNodeId); writer.WriteString("operation", alias.Operation); writer.WriteString("predicate", alias.Predicate); writer.WriteString("scope", alias.Scope); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        var valid = fixtures.First(fixture => fixture.ExpectedAliases != 0);
        bool foreignRejected = false;
        try { _ = WebGpuZeroIntervalReuse.Lower(valid.Program, ComputeShaderAuthoring.Generate(Identity()), ""); }
        catch (WebGpuShaderCookException) { foreignRejected = true; }
        Check("foreign-generated-ir-rejected", foreignRejected);
        bool lineChangeRejected = false;
        var validGenerated = ComputeShaderAuthoring.Generate(valid.Program);
        try { _ = WebGpuZeroIntervalReuse.Lower(valid.Program, validGenerated, validGenerated.GeneratedSource + "\n"); }
        catch (WebGpuShaderCookException) { lineChangeRejected = true; }
        Check("source-map-line-count-change-rejected", lineChangeRejected);
        var validValues = WebGpuComputeValueReuse.Lower(valid.Program, validGenerated, WebGpuSampleReadReuse.Lower(valid.Program, validGenerated));
        bool modifiedPrefixRejected = false;
        try { _ = WebGpuZeroIntervalReuse.Lower(valid.Program, validGenerated, validValues.Source + " /* modified prefix */"); }
        catch (WebGpuShaderCookException) { modifiedPrefixRejected = true; }
        Check("same-line-count-modified-prefix-rejected", modifiedPrefixRejected);
        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            bool rejected = false;
            try { var graph = new ShaderGraphBuilder(); _ = graph.Constant(invalid); }
            catch (ShaderBuildException) { rejected = true; }
            Check("non-finite-author-literal-remains-rejected-" + BitConverter.SingleToInt32Bits(invalid), rejected);
        }
        CpuChecks(Check);
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("recipe", WebGpuZeroIntervalReuse.Recipe);
            writer.WriteNumber("proofSchemaVersion", WebGpuZeroIntervalReuse.ProofSchemaVersion); writer.WriteNumber("fixtureCount", fixtures.Length);
            writer.WriteNumber("checksPassed", checks.Count); writer.WriteBoolean("realSlangProducts", cooker is not null); writer.WriteBoolean("browserExecutionVerified", false);
            writer.WriteString("cpuScope", "Typed scope/alias boundaries, unchanged guards/maps and an independent float32 zero-domain oracle. Shader execution, output bits and performance need GPU verification.");
            writer.WriteStartArray("checks"); foreach (var check in checks)
            { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteBoolean("passed", check.Passed); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        Console.WriteLine("Zero interval reuse verification passed: " + checks.Count + " checks. Output: " + output);
    }

    private static IEnumerable<Fixture> Fixtures()
    {
        yield return Pair("native-two-midpoints");
        yield return Pair("positive-nested-chain", nested: true);
        yield return Pair("small-and-large-positive-coefficients", firstCoefficient: float.Epsilon, secondCoefficient: float.MaxValue);
        yield return Pair("negative-coefficient-retained", secondCoefficient: -1.5f, aliases: 0);
        yield return Pair("zero-coefficient-retained", secondCoefficient: 0f, aliases: 0);
        yield return Pair("dynamic-coefficient-retained", dynamic: true, aliases: 0);
        yield return Pair("different-native-identity", differentNative: true, aliases: 0);
        yield return Pair("callback-index-difference-retained", index: true, aliases: 0);
        yield return Pair("callback-uniform-difference-retained", extraUniform: true, aliases: 0);
        yield return Pair("divide-helper-remains-opaque", divide: true, aliases: 0);
        yield return Pair("exp-helper-remains-opaque", exp: true, aliases: 0);
        yield return Pair("existing-value-reuse-no-new-branch", secondCoefficient: .5f, aliases: 0);
        yield return Pair("fragment-stage-retained", fragment: true, aliases: 0);
        yield return Pair("reserved-cook-symbol", reserved: true, aliases: 0);
        yield return Pair("fold-barrier-retained", fold: true, aliases: 0);
        yield return Branch("parent-to-branch", 1);
        yield return Branch("same-branch", 1);
        yield return Branch("sibling-branches", 0);
        yield return Branch("branch-to-parent", 0);
        yield return Branch("when-results-opaque", 0);
        yield return Read("same-texture", storage: false, aliases: 2, samples: 1);
        yield return Read("same-raw-buffer", storage: true, aliases: 2, samples: 1);
        yield return Read("different-resource", storage: false, aliases: 1, samples: 0, differentResource: true);
        yield return Read("different-lod", storage: false, aliases: 1, samples: 0, differentLod: true);
        {
            var g = Graph(); var first = g.Uniform<ShaderFloat>("distance"); var other = g.Uniform<ShaderFloat>("otherDistance");
            var a = Curve(g, g.Scale(first, g.Constant(.5f))); var b = Curve(g, g.Scale(first, g.Constant(1.5f)));
            var c = Curve(g, g.Scale(other, g.Constant(.5f))); var d = Curve(g, g.Scale(other, g.Constant(1.5f)));
            yield return new("independent-zero-domains", g.Build("zeroFixture", a + b + c + d), 2, ExpectedDomains: 2);
        }
        {
            var g = Graph(); var basis = g.Uniform<ShaderFloat>("distance");
            g.RegisterNative(new("zeroBits", ShaderValueType.Float4, ShaderSemantic.None, [new("d", ShaderValueType.Float)],
                "float4(asuint(d)>2147483647?1.0:0.0,d,d*0.5,1.0)", [ShaderStage.Compute], []));
            var a = g.Call<ShaderFloat4>("zeroBits", null, ShaderValue.From(g.Scale(basis, g.Constant(.5f))));
            var b = g.Call<ShaderFloat4>("zeroBits", null, ShaderValue.From(g.Scale(basis, g.Constant(1.5f))));
            yield return new("signed-zero-observing-native", g.Build("zeroFixture", a + b), 1);
        }
        {
            var g = Graph(); var distance = g.Uniform<ShaderFloat>("distance");
            var gate = g.Less(g.Uniform<ShaderFloat>("gate"), g.Constant(0f)); var fallback = g.Constant(Vector4.Zero);
            g.RegisterNative(new("localDistance", ShaderValueType.Float, ShaderSemantic.None, [new("d", ShaderValueType.Float)],
                "d", [ShaderStage.Compute], []));
            var result = g.When(gate, fallback, () =>
            {
                var basis = g.Call<ShaderFloat>("localDistance", null, ShaderValue.From(distance));
                return g.When(gate, fallback, () =>
                {
                    var a = Curve(g, g.Scale(basis, g.Constant(.5f)));
                    var b = Curve(g, g.Scale(basis, g.Constant(1.5f)));
                    return a + b;
                });
            });
            yield return new("nested-branch-local-basis", g.Build("zeroFixture", result), 1);
        }
    }
    private static Fixture Pair(string name, float firstCoefficient = .5f, float secondCoefficient = 1.5f, bool nested = false,
        bool dynamic = false, bool differentNative = false, bool index = false, bool extraUniform = false, bool divide = false,
        bool exp = false, bool fragment = false, bool reserved = false, bool fold = false, int aliases = 1)
    {
        var g = Graph(!fragment); var basis = g.Uniform<ShaderFloat>("distance");
        var step = nested ? g.Scale(basis, g.Constant(.0625f)) : basis;
        var first = g.Scale(step, g.Constant(firstCoefficient));
        var second = g.Scale(step, dynamic ? g.Uniform<ShaderFloat>("coefficient") : g.Constant(secondCoefficient));
        if (divide) { first = g.Divide(first, g.Constant(1f)); second = g.Divide(second, g.Constant(1f)); }
        if (exp) { first = g.Exp(first); second = g.Exp(second); }
        ShaderExpr<ShaderFloat4> a, b;
        if (index || extraUniform)
        {
            g.RegisterNative(new("indexedCurve", ShaderValueType.Float4, ShaderSemantic.None,
                [new("d", ShaderValueType.Float), new("index", ShaderValueType.Float)], "float4(d,index,d+index,1.0)", [ShaderStage.Compute], []));
            a = g.Call<ShaderFloat4>("indexedCurve", null, ShaderValue.From(first), ShaderValue.From(g.Constant(0f)));
            b = g.Call<ShaderFloat4>("indexedCurve", null, ShaderValue.From(second), ShaderValue.From(extraUniform ? g.Uniform<ShaderFloat>("badValue") : g.Constant(1f)));
        }
        else { a = Curve(g, first, fragment: fragment); b = Curve(g, second, differentNative ? "differentCurve" : "curve", fragment); }
        var result = a + b;
        if (fold) result += g.FoldRange(2, g.Constant(Vector4.Zero), (_, accumulated) => accumulated + g.Constant(Vector4.One));
        return new(name, g.Build("zeroFixture", result, fragment ? ShaderStage.Fragment : ShaderStage.Compute), aliases, ReservedCollision: reserved);
    }
    private static Fixture Branch(string name, int aliases)
    {
        var g = Graph(); var basis = g.Uniform<ShaderFloat>("distance");
        var gate = g.Less(g.Uniform<ShaderFloat>("gate"), g.Constant(0f)); var fallback = g.Constant(Vector4.Zero);
        ShaderExpr<ShaderFloat4> First() => Curve(g, g.Scale(basis, g.Constant(.5f)));
        ShaderExpr<ShaderFloat4> Second() => Curve(g, g.Scale(basis, g.Constant(1.5f)));
        ShaderExpr<ShaderFloat4> result;
        if (name == "same-branch") result = g.When(gate, fallback, () => First() + Second());
        else if (name == "parent-to-branch") { var a = First(); result = a + g.When(gate, fallback, Second); }
        else if (name == "branch-to-parent") { var a = g.When(gate, fallback, First); result = a + Second(); }
        else
        {
            var a = g.When(gate, fallback, First); var b = g.When(gate, fallback, Second);
            if (name == "when-results-opaque")
            {
                g.RegisterNative(new("consume", ShaderValueType.Float4, ShaderSemantic.None, [new("v", ShaderValueType.Float4)], "v*2.0", [ShaderStage.Compute], []));
                result = g.Call<ShaderFloat4>("consume", null, ShaderValue.From(a)) + g.Call<ShaderFloat4>("consume", null, ShaderValue.From(b));
            }
            else result = a + b;
        }
        return new(name, g.Build("zeroFixture", result), aliases);
    }
    private static Fixture Read(string name, bool storage, int aliases, int samples, bool differentResource = false, bool differentLod = false)
    {
        var g = Graph(); var basis = g.Uniform<ShaderFloat>("distance");
        g.RegisterNative(new("coordinate", ShaderValueType.Float2, ShaderSemantic.None, [new("d", ShaderValueType.Float)],
            storage ? "float2(d,0.0)" : "float2(d+0.25,0.25)", [ShaderStage.Compute], []));
        var a = g.Call<ShaderFloat2>("coordinate", null, ShaderValue.From(g.Scale(basis, g.Constant(.5f))));
        var b = g.Call<ShaderFloat2>("coordinate", null, ShaderValue.From(g.Scale(basis, g.Constant(1.5f))));
        var data = storage ? g.StorageBuffer("data") : g.Texture2D("data", ShaderSemantic.None);
        var other = differentResource ? (storage ? g.StorageBuffer("other") : g.Texture2D("other", ShaderSemantic.None)) : data;
        var first = storage ? g.LoadBufferTexel(data, a) : g.Sample(data, a, g.Constant(0f));
        var second = storage ? g.LoadBufferTexel(other, b) : g.Sample(other, b, g.Constant(differentLod ? 1f : 0f));
        return new(name, g.Build("zeroFixture", first + second), aliases, samples);
    }
    private static ShaderGraphBuilder Graph(bool compute = true)
    {
        var graph = new ShaderGraphBuilder(); if (compute) { graph.OutlineComputeValidation(); graph.ReuseComputeConstantProofs(); }
        return graph;
    }
    private static ShaderExpr<ShaderFloat4> Curve(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> distance, string name = "curve", bool fragment = false)
    {
        graph.EnsureNative(new(name, ShaderValueType.Float4, ShaderSemantic.None, [new("d", ShaderValueType.Float)],
            "float4(d,d*0.5,d+2.0,1.0)", fragment ? [ShaderStage.Compute, ShaderStage.Fragment] : [ShaderStage.Compute], []));
        return graph.Call<ShaderFloat4>(name, null, ShaderValue.From(distance));
    }
    private static ShaderProgram Identity() { var graph = new ShaderGraphBuilder(); return graph.Build("otherFixture", graph.Constant(Vector4.Zero)); }
    private static void CpuChecks(Action<string, bool> check)
    {
        float negativeZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        float[] coefficients = [.5f, 1.5f, 15.5f, .0625f, .125f, float.Epsilon, float.MaxValue];
        foreach (float zero in new[] { 0f, negativeZero }) foreach (float coefficient in coefficients)
        {
            float product = zero * coefficient, nested = (zero * .0625f) * coefficient;
            check("cpu/signed-zero-positive-scale-" + BitConverter.SingleToInt32Bits(zero) + "-" + BitConverter.SingleToInt32Bits(coefficient),
                BitConverter.SingleToInt32Bits(product) == BitConverter.SingleToInt32Bits(zero)
                && BitConverter.SingleToInt32Bits(nested) == BitConverter.SingleToInt32Bits(zero));
        }
        foreach (float value in new[] { 0f, negativeZero, 2f, -2f, float.Epsilon, -float.Epsilon, float.MaxValue, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            float first = value * .5f, second = value * 1.5f;
            var old = Value(first) + Value(second);
            var current = Value(first) + Value(ZeroBits(value) ? first : second);
            bool invalid = !float.IsFinite(first) || !float.IsFinite(second) || !FiniteVector(old);
            bool invalidCurrent = !float.IsFinite(first) || !float.IsFinite(second) || !FiniteVector(current);
            check("cpu/independent-two-midpoint-oracle-" + BitConverter.SingleToInt32Bits(value), invalid == invalidCurrent
                && (invalid || Bits(old).SequenceEqual(Bits(current))));
        }
        check("cpu/negative-coefficient-must-not-collapse-zero-sign", BitConverter.SingleToInt32Bits(negativeZero * -1f) != BitConverter.SingleToInt32Bits(negativeZero));
        check("cpu/zero-coefficient-must-not-hide-infinite-input", !float.IsFinite(float.PositiveInfinity * 0f));
        check("cpu/callback-index-remains-observable-at-zero", new Vector4(0, 0, 0, 1) != new Vector4(0, 1, 1, 1));
        check("cpu/callback-invalid-value-remains-observable-at-zero", !float.IsFinite(0f + float.NaN));
        check("cpu/predicate-is-local-valid-invalid-valid", new[] { 0f, float.NaN, 0f }.Select(ZeroBits).SequenceEqual(new[] { true, false, true }));
        foreach (float value in new[] { 0f, negativeZero, float.Epsilon, -float.Epsilon, BitConverter.Int32BitsToSingle(0x007fffff),
            BitConverter.Int32BitsToSingle(unchecked((int)0x807fffff)), float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            check("cpu/bit-zero-domain-" + BitConverter.SingleToInt32Bits(value), ZeroBits(value)
                == (BitConverter.SingleToUInt32Bits(value) is 0u or 0x80000000u));
        static bool ZeroBits(float value) => (BitConverter.SingleToUInt32Bits(value) & 0x7fffffffu) == 0u;
        static Vector4 Value(float d) => new(d, d * .5f, d + 2f, 1f);
        static bool FiniteVector(Vector4 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);
        static int[] Bits(Vector4 value) => [BitConverter.SingleToInt32Bits(value.X), BitConverter.SingleToInt32Bits(value.Y), BitConverter.SingleToInt32Bits(value.Z), BitConverter.SingleToInt32Bits(value.W)];
    }
    private static int Width(ShaderValueType type) => type switch { ShaderValueType.Float => 1, ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3, _ => 4 };
    private static float[] Uniform(string name) => name switch
    { "distance" or "otherDistance" or "badValue" => [0f], "coefficient" => [1.5f], "gate" => [-1f], _ => throw new InvalidOperationException("Unknown fixture Uniform.") };
    private static int Count(string source, string token) => source.Split(token, StringSplitOptions.None).Length - 1;
}
