using System.Numerics;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal static class WebGpuNativePredicateReuseVerification
{
    private sealed record Fixture(string Name, ShaderProgram Program, int Groups, int Calls);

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
            if (!passed) throw new InvalidOperationException("Native predicate verification failed: " + name);
        }
        var fixtures = Fixtures().ToArray();
        foreach (var fixture in fixtures)
        {
            string folder = Path.Combine(output, fixture.Name); Directory.CreateDirectory(folder);
            bool compute = fixture.Program.Stage == ShaderStage.Compute;
            var generated = compute ? ComputeShaderAuthoring.Generate(fixture.Program) : ShaderCompiler.Generate(fixture.Program);
            Check(fixture.Name + "/generated", generated.Success);
            var values = WebGpuComputeValueReuse.Lower(fixture.Program, generated, WebGpuSampleReadReuse.Lower(fixture.Program, generated));
            // Engine-prefixed author identifiers are rejected before Cook. Exercise the
            // emitted-source collision boundary without weakening that author validator.
            if (fixture.Name == "reserved-cook-symbol") values = values with { Source = values.Source + " /* _engineCookPredicateAuthor */" };
            string canonical = fixture.Program.CanonicalJson;
            var lowered = WebGpuNativePredicateReuse.Lower(fixture.Program, generated, values.Source);
            Check(fixture.Name + "/exact-receipt", lowered.Applied == (fixture.Groups != 0)
                && lowered.PredicateGroups == fixture.Groups && lowered.ReusedCalls == fixture.Calls);
            var again = compute ? ComputeShaderAuthoring.Generate(fixture.Program) : ShaderCompiler.Generate(fixture.Program);
            Check(fixture.Name + "/windows-ir-source-map-and-line-count", fixture.Program.CanonicalJson == canonical
                && generated.GeneratedSource == again.GeneratedSource && generated.SourceMap.SequenceEqual(again.SourceMap)
                && lowered.Source.Split('\n').Length == values.Source.Split('\n').Length);
            Check(fixture.Name + "/numeric-guard-counts-retained", new[] { "_engineComputeCheck(", "_engineWhenCheck(", "_engineComputeExp(", "_engineSampleDivide(" }
                .All(token => Count(values.Source, token) == Count(lowered.Source, token)));
            string[] oldLines = values.Source.Split('\n'), newLines = lowered.Source.Split('\n');
            Check(fixture.Name + "/original-native-definitions-retained", fixture.Program.NativeFunctions.All(function =>
                oldLines.Where(line => line.Contains(" " + function.Name + "(", StringComparison.Ordinal) && line.Contains("{ return (", StringComparison.Ordinal))
                    .All(line => newLines.Any(candidate => candidate.Contains(line, StringComparison.Ordinal)))));
            Check(fixture.Name + "/eager-input-uniform-constant-lines-retained", fixture.Program.Nodes
                .Where(node => node.Operation is "Input" or "Uniform" or "Constant")
                .All(node => generated.SourceMap.Where(map => map.NodeId == node.Id).All(map =>
                    Enumerable.Range(map.GeneratedLineStart - 1, map.GeneratedLineEnd - map.GeneratedLineStart + 1).All(line => oldLines[line] == newLines[line]))));
            Check(fixture.Name + "/all-node-declarations-retain-order-and-map", fixture.Program.Nodes.All(node =>
                generated.SourceMap.Where(map => map.NodeId == node.Id && map.GeneratedLineStart == map.GeneratedLineEnd
                    && oldLines[map.GeneratedLineStart - 1].Contains(" _engineN" + node.Id + " = ", StringComparison.Ordinal))
                    .All(map => newLines[map.GeneratedLineStart - 1].Contains(" _engineN" + node.Id + " = ", StringComparison.Ordinal))));
            Check(fixture.Name + "/no-private-or-shared-cache-state", Count(values.Source, "static ") == Count(lowered.Source, "static ")
                && Count(values.Source, "groupshared") == Count(lowered.Source, "groupshared"));
            if (fixture.Name == "unary-whitespace-suffix")
                Check(fixture.Name + "/variant-keeps-suffix-tokenization", Count(lowered.Source, "saturate(q - -d*t)") == 2);
            if (fixture.Name == "outlined-native-header")
                Check(fixture.Name + "/variant-keeps-noinline-header", Count(lowered.Source, "[noinline] float4 ") == 2);
            if (!lowered.Applied) Check(fixture.Name + "/unsupported-byte-exact", lowered.Source == values.Source);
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
                        { BindingAbi = "native-predicate-baseline-v1" }, generated.SourceMap, default);
                    var current = await cooker.CookGeneratedAsync(new(newWrapped, "authoredMain", ShaderStage.Compute)
                        { BindingAbi = "native-predicate-candidate-v1:" + WebGpuNativePredicateReuse.Recipe }, generated.SourceMap, default);
                    oldManifest = Path.GetFileName(WebGpuShaderArtifacts.Write(old, folder, "old").ManifestPath);
                    newManifest = Path.GetFileName(WebGpuShaderArtifacts.Write(current, folder, "new").ManifestPath);
                    Check(fixture.Name + "/compiler-cache-and-source-map", old.Manifest.CacheKey != current.Manifest.CacheKey
                        && current.Manifest.SourceMap.SequenceEqual(generated.SourceMap)
                        && current.Manifest.BindingAbi.Contains(WebGpuNativePredicateReuse.Recipe, StringComparison.Ordinal));
                }
            }
            using var stream = File.Create(Path.Combine(folder, "fixture.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
            writer.WriteStartObject(); writer.WriteString("name", fixture.Name); writer.WriteString("recipe", WebGpuNativePredicateReuse.Recipe);
            writer.WriteBoolean("applied", lowered.Applied); writer.WriteNumber("predicateGroups", lowered.PredicateGroups);
            writer.WriteNumber("rewrittenCalls", lowered.ReusedCalls); writer.WriteNumber("savedPredicateEvaluations", lowered.ReusedCalls - lowered.PredicateGroups);
            writer.WriteString("oldManifest", oldManifest); writer.WriteString("newManifest", newManifest);
            writer.WriteString("entryPoint", "authoredMain"); writer.WriteNumber("width", 2); writer.WriteNumber("height", 2);
            writer.WriteStartObject("uniformOffsets"); int offset = 0;
            foreach (var parameter in fixture.Program.Parameters.Where(parameter => parameter.Kind == "uniform"))
            { writer.WriteNumber(parameter.Name, offset); offset += Width(parameter.Type); }
            writer.WriteEndObject(); writer.WriteStartArray("uniformValues");
            foreach (var parameter in fixture.Program.Parameters.Where(parameter => parameter.Kind == "uniform"))
                foreach (float value in Uniform(parameter.Name)) writer.WriteNumberValue(value);
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        var valid = fixtures.First(fixture => fixture.Groups != 0);
        bool foreignRejected = false;
        try { _ = WebGpuNativePredicateReuse.Lower(valid.Program, ComputeShaderAuthoring.Generate(Identity()), ""); }
        catch (WebGpuShaderCookException) { foreignRejected = true; }
        Check("foreign-generated-identity-rejected", foreignRejected);
        CpuChecks(Check);
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("recipe", WebGpuNativePredicateReuse.Recipe);
            writer.WriteNumber("fixtureCount", fixtures.Length); writer.WriteNumber("checksPassed", checks.Count);
            writer.WriteBoolean("realSlangProducts", cooker is not null); writer.WriteBoolean("browserExecutionVerified", false);
            writer.WriteString("cpuScope", "Independent pure predicate/fallback oracle; emitted shader execution and performance require GPU verification.");
            writer.WriteStartArray("checks"); foreach (var check in checks)
            { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteBoolean("passed", check.Passed); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        Console.WriteLine("Native predicate reuse verification passed: " + checks.Count + " checks. Output: " + output);
    }

    private static IEnumerable<Fixture> Fixtures()
    {
        yield return Make("renamed-two-functions", twoFunctions: true, groups: 1, calls: 2);
        yield return Make("same-function-two-offsets", groups: 1, calls: 2);
        yield return Make("raw-bool-conjunction", conjunction: true, groups: 1, calls: 2);
        yield return Make("two-predicate-groups", multipleGroups: true, groups: 2, calls: 4);
        yield return Make("unary-whitespace-suffix", unaryWhitespace: true, groups: 1, calls: 2);
        yield return Make("outlined-native-header", outlined: true, groups: 1, calls: 2);
        yield return Make("same-function-singleton-pairs", mismatch: true);
        yield return Make("mutated-guard", mutation: true);
        yield return Make("guard-below-other-expression", nonPrefix: true);
        yield return Make("single-surviving-call", duplicate: true);
        yield return Make("conditional-region", conditional: true);
        yield return Make("fold-region", fold: true);
        yield return Make("fragment-stage", fragment: true);
        yield return Make("reserved-cook-symbol", reserved: true);
    }

    private static Fixture Make(string name, bool twoFunctions = false, bool conjunction = false,
        bool multipleGroups = false, bool mismatch = false, bool mutation = false, bool nonPrefix = false,
        bool duplicate = false, bool conditional = false, bool fold = false, bool fragment = false,
        bool reserved = false, bool unaryWhitespace = false, bool outlined = false, int groups = 0, int calls = 0)
    {
        var graph = new ShaderGraphBuilder(); if (!fragment) { graph.OutlineComputeValidation(); graph.ReuseComputeConstantProofs(); }
        var uv = graph.Uniform<ShaderFloat2>("location"); var texel = graph.Uniform<ShaderFloat2>("step");
        var otherUv = mismatch || multipleGroups ? graph.Uniform<ShaderFloat2>("otherLocation") : uv;
        var otherTexel = multipleGroups ? graph.Uniform<ShaderFloat2>("otherStep") : texel;
        string firstName = "boundedCoordinate";
        void Register(string function, string q, string t, string d)
        {
            string guard = Guard(q, t); if (mutation) guard = guard.Replace(q + "<1.0", q + "<=1.0", StringComparison.Ordinal);
            string tail = "float4(saturate(" + q + (unaryWhitespace ? " - -" : "-") + d + "*" + t + "),0.0,1.0)";
            string expression = conjunction ? guard + "&&all(" + q + "-" + d + "*" + t + ">=0.0)&&all(" + q + "-" + d + "*" + t + "<1.0)"
                : nonPrefix ? "float4((" + guard + "?saturate(" + q + "-" + d + "*" + t + "):float2(0.5)),0.0,1.0)"
                : "(" + guard + "?" + tail + ":float4(0.5,0.5,0.0,1.0))";
            graph.RegisterNative(new(function, conjunction ? ShaderValueType.Bool : ShaderValueType.Float4, ShaderSemantic.None,
                [new(q, ShaderValueType.Float2), new(t, ShaderValueType.Float2), new(d, ShaderValueType.Float2)], expression,
                fragment ? [ShaderStage.Compute, ShaderStage.Fragment] : [ShaderStage.Compute], ["float32"]));
        }
        Register(firstName, "q", "t", "d"); if (twoFunctions) Register("anotherCoordinate", "point", "scale", "delta");
        if (outlined) graph.OutlineComputeNativeFunctions(firstName);
        var firstOffset = graph.Constant(new Vector2(-1, -1)); var secondOffset = duplicate ? firstOffset : graph.Constant(new Vector2(1, 1));
        ShaderExpr<ShaderFloat4> Call(string function, ShaderExpr<ShaderFloat2> q, ShaderExpr<ShaderFloat2> t, ShaderExpr<ShaderFloat2> d)
        {
            var args = new[] { ShaderValue.From(q), ShaderValue.From(t), ShaderValue.From(d) };
            return conjunction ? graph.Select(graph.Call<ShaderBool>(function, null, args), graph.Constant(Vector4.One), graph.Constant(Vector4.Zero))
                : graph.Call<ShaderFloat4>(function, null, args);
        }
        var first = Call(firstName, uv, texel, firstOffset);
        var second = Call(twoFunctions ? "anotherCoordinate" : firstName, mismatch ? otherUv : uv, texel, secondOffset);
        var result = graph.Add(first, second);
        if (multipleGroups)
        {
            result = graph.Add(result, Call(firstName, otherUv, otherTexel, firstOffset));
            result = graph.Add(result, Call(firstName, otherUv, otherTexel, secondOffset));
        }
        if (conditional) result = graph.When(graph.Constant(true), graph.Constant(Vector4.Zero), () => graph.Scale(result, graph.Constant(1f)));
        if (fold) result = graph.Add(result, graph.FoldRange(2, graph.Constant(Vector4.Zero), (_, accumulator) => graph.Add(accumulator, graph.Constant(Vector4.Zero))));
        return new(name, graph.Build("predicateFixture", result, fragment ? ShaderStage.Fragment : ShaderStage.Compute), groups, calls);
    }

    private static ShaderProgram Identity()
    {
        var graph = new ShaderGraphBuilder(); return graph.Build("identityFixture", graph.Constant(Vector4.Zero));
    }
    private static string Guard(string uv, string texel) => "all((asuint(" + uv + ")&2139095040)!=2139095040)&&all(" + uv + ">=0.0)&&all(" + uv + "<1.0)&&all((asuint(" + texel + ")&2139095040)!=2139095040)&&all(" + texel + ">0.0)&&all(" + texel + "<=1.0)";
    private static int Count(string source, string token) => source.Split(token, StringSplitOptions.None).Length - 1;
    private static int Width(ShaderValueType type) => type switch { ShaderValueType.Float => 1, ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3, _ => 4 };
    private static float[] Uniform(string name) => name switch
    { "location" => [.35f, .55f], "step" => [.1f, .2f], "otherLocation" => [.65f, .25f], "otherStep" => [.2f, .1f], _ => throw new InvalidOperationException("Unknown fixture Uniform.") };

    private static bool Predicate(Vector2 uv, Vector2 texel) => float.IsFinite(uv.X) && float.IsFinite(uv.Y)
        && uv.X >= 0 && uv.Y >= 0 && uv.X < 1 && uv.Y < 1 && float.IsFinite(texel.X) && float.IsFinite(texel.Y)
        && texel.X > 0 && texel.Y > 0 && texel.X <= 1 && texel.Y <= 1;
    private static Vector4 Value(bool valid, Vector2 uv, Vector2 texel, Vector2 offset)
    {
        if (!valid) return new(.5f, .5f, 0, 1);
        // Preserve subtraction after the separately rounded product; no alternate integer or affine shortcut.
        var displacement = offset * texel; var coordinate = uv - displacement;
        return new(Math.Clamp(coordinate.X, 0, 1), Math.Clamp(coordinate.Y, 0, 1), 0, 1);
    }
    private static void CpuChecks(Action<string, bool> check)
    {
        float negativeZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        var cases = new (string Name, Vector2 Uv, Vector2 Texel, bool Valid)[]
        {
            ("finite-interior", new(.35f, .55f), new(.1f, .2f), true),
            ("uv-negative-zero", new(negativeZero, 0), Vector2.One, true),
            ("uv-upper-bound", new(1, .5f), new(.1f), false),
            ("uv-negative", new(-.001f, .5f), new(.1f), false),
            ("uv-nan", new(float.NaN, .5f), new(.1f), false),
            ("uv-infinity", new(.5f, float.PositiveInfinity), new(.1f), false),
            ("texel-zero", new(.5f), new(0, .1f), false),
            ("texel-negative-zero", new(.5f), new(negativeZero, .1f), false),
            ("texel-over-one", new(.5f), new(1.001f, .1f), false),
            ("texel-nan", new(.5f), new(.1f, float.NaN), false),
            ("texel-negative-infinity", new(.5f), new(float.NegativeInfinity, .1f), false)
        };
        foreach (var item in cases)
        {
            bool cached = Predicate(item.Uv, item.Texel);
            check("cpu/" + item.Name + "/predicate", cached == item.Valid);
            foreach (var offset in new Vector2[] { Vector2.Zero, new(-1, 1), new(10, -10) })
            {
                var original = Value(Predicate(item.Uv, item.Texel), item.Uv, item.Texel, offset);
                var current = Value(cached, item.Uv, item.Texel, offset);
                check("cpu/" + item.Name + "/fallback-and-coordinate-bits-" + offset.X + "-" + offset.Y,
                    Bits(original).SequenceEqual(Bits(current)) && (cached || current == new Vector4(.5f, .5f, 0, 1)));
            }
        }
        // Each typed entry invocation creates independent local predicates; valid -> invalid -> valid cannot retain a prior answer.
        var sequence = new[] { cases[0], cases[4], cases[0] }.Select(item => Predicate(item.Uv, item.Texel)).ToArray();
        check("cpu/independent-entry-local-predicates", sequence.SequenceEqual(new[] { true, false, true }));
    }
    private static int[] Bits(Vector4 value) => [BitConverter.SingleToInt32Bits(value.X), BitConverter.SingleToInt32Bits(value.Y),
        BitConverter.SingleToInt32Bits(value.Z), BitConverter.SingleToInt32Bits(value.W)];
}
