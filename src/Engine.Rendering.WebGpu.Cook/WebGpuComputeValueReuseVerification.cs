using System.Numerics;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal static class WebGpuComputeValueReuseVerification
{
    private sealed record Fixture(string Name, ShaderProgram Program, int SampleAliases, int ValueAliases, float[] Expected, bool Reject = false);

    public static async Task RunAsync(string outputDirectory, string? compiler, string? nativeBridge)
    {
        string output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output)) throw new ArgumentException("Verification output must be new.");
        Directory.CreateDirectory(output);
        using var cooker = compiler is null ? null : new WebGpuShaderCooker(compiler, Path.Combine(output, "cache"), nativeBridge);
        var checks = new List<(string Name, bool Passed)>();
        void Check(string name, bool passed) { checks.Add((name, passed)); if (!passed) throw new InvalidOperationException("Compute reuse verification failed: " + name); }
        var fixtures = Fixtures().ToArray();
        foreach (var fixture in fixtures)
        {
            string folder = Path.Combine(output, fixture.Name); Directory.CreateDirectory(folder);
            var generated = ComputeShaderAuthoring.Generate(fixture.Program);
            Check(fixture.Name + "/generated", generated.Success);
            var sampled = WebGpuSampleReadReuse.Lower(fixture.Program, generated);
            var reused = WebGpuComputeValueReuse.Lower(fixture.Program, generated, sampled);
            Check(fixture.Name + "/exact-sample-alias-count", sampled.Aliases.Length == fixture.SampleAliases);
            Check(fixture.Name + "/exact-value-alias-count", reused.Aliases.Length == fixture.ValueAliases);
            var windowsAgain = ComputeShaderAuthoring.Generate(fixture.Program);
            Check(fixture.Name + "/windows-ir-map-and-lines-unchanged", windowsAgain.GeneratedSource == generated.GeneratedSource
                && windowsAgain.SourceMap.SequenceEqual(generated.SourceMap)
                && sampled.Source.Split('\n').Length == reused.Source.Split('\n').Length);
            Check(fixture.Name + "/numeric-checks-control-and-eager-declarations-retained", new[] { "_engineComputeCheck(", "_engineWhenCheck(", "_engineSampleDivide(", "_engineComputeExp(", "[branch]", "[loop]", " = " }
                .All(token => Count(sampled.Source, token) == Count(reused.Source, token)));
            string[] oldLines = sampled.Source.Split('\n'), newLines = reused.Source.Split('\n');
            foreach (var alias in reused.Aliases)
            {
                var map = generated.SourceMap.Where(map => map.NodeId == alias.NodeId && map.GeneratedLineStart == map.GeneratedLineEnd
                    && oldLines[map.GeneratedLineStart - 1].Contains($" _engineN{alias.NodeId} = ", StringComparison.Ordinal)).ToArray();
                Check(fixture.Name + "/alias-declaration-" + alias.NodeId, map.Length == 1
                    && newLines[map[0].GeneratedLineStart - 1].Contains("_engineN" + alias.EarlierNodeId, StringComparison.Ordinal));
            }
            Check(fixture.Name + "/constant-parameter-effectful-and-native-declarations-unchanged",
                fixture.Program.Nodes.Where(node => node.Operation is "Input" or "Uniform" or "Constant" or "Divide" or "Exp")
                    .All(node => generated.SourceMap.Where(map => map.NodeId == node.Id)
                        .All(map => Enumerable.Range(map.GeneratedLineStart - 1, map.GeneratedLineEnd - map.GeneratedLineStart + 1).All(line => oldLines[line] == newLines[line])))
                && fixture.Program.NativeFunctions.All(function => oldLines.Where(line => line.Contains(" " + function.Name + "(", StringComparison.Ordinal) && line.Contains("{ return (", StringComparison.Ordinal))
                    .SequenceEqual(newLines.Where(line => line.Contains(" " + function.Name + "(", StringComparison.Ordinal) && line.Contains("{ return (", StringComparison.Ordinal)))));
            if (reused.Aliases.Length == 0) Check(fixture.Name + "/no-op-byte-exact", sampled.Source == reused.Source);
            string windowsWrapped = ComputeShaderAuthoring.Wrap(fixture.Program, generated);
            string oldWrapped = WebGpuSampleReadReuse.ReplacePrefix(windowsWrapped, generated, sampled);
            string newWrapped = WebGpuSampleReadReuse.ReplacePrefix(windowsWrapped, generated, new(reused.Source, sampled.Aliases));
            Check(fixture.Name + "/executor-suffix-byte-exact", oldWrapped[(sampled.Source.Length + 1)..] == newWrapped[(reused.Source.Length + 1)..]);
            await File.WriteAllTextAsync(Path.Combine(folder, "program.ir.json"), fixture.Program.CanonicalJson);
            await File.WriteAllTextAsync(Path.Combine(folder, "windows.slang"), windowsWrapped);
            await File.WriteAllTextAsync(Path.Combine(folder, "old-sample-only.slang"), oldWrapped);
            await File.WriteAllTextAsync(Path.Combine(folder, "new-compute.slang"), newWrapped);
            string? oldManifest = null, newManifest = null;
            if (cooker is not null)
            {
                var old = await cooker.CookGeneratedAsync(new(oldWrapped, "authoredMain", ShaderStage.Compute)
                    { BindingAbi = generated.Manifest!.BindingAbi + ":" + WebGpuSampleReadReuse.Recipe + ":compute-reuse-baseline" }, generated.SourceMap, default);
                var current = await cooker.CookAuthoringProgramAsync(fixture.Program, false);
                var oldReceipt = WebGpuShaderArtifacts.Write(old, folder, "old"); var newReceipt = WebGpuShaderArtifacts.Write(current, folder, "new");
                oldManifest = Path.GetFileName(oldReceipt.ManifestPath); newManifest = Path.GetFileName(newReceipt.ManifestPath);
                Check(fixture.Name + "/target-cache-and-map", old.Manifest.CacheKey != current.Manifest.CacheKey
                    && current.Manifest.BindingAbi.Contains(WebGpuComputeValueReuse.Recipe, StringComparison.Ordinal)
                    && current.Manifest.SourceMap.SequenceEqual(generated.SourceMap));
            }
            using var stream = File.Create(Path.Combine(folder, "fixture.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
            writer.WriteStartObject(); writer.WriteString("name", fixture.Name); writer.WriteString("recipe", WebGpuComputeValueReuse.Recipe);
            writer.WriteString("baselineRecipe", WebGpuSampleReadReuse.Recipe); writer.WriteString("entryPoint", "authoredMain");
            writer.WriteString("oldManifest", oldManifest); writer.WriteString("newManifest", newManifest);
            writer.WriteNumber("width", 2); writer.WriteNumber("height", 2); writer.WriteBoolean("expectedReject", fixture.Reject);
            writer.WriteStartArray("expectedPixel"); foreach (float value in fixture.Expected) writer.WriteNumberValue(value); writer.WriteEndArray();
            var uniforms = new List<float>(); writer.WriteStartObject("uniformOffsets");
            foreach (var parameter in fixture.Program.Parameters.Where(parameter => parameter.Kind == "uniform"))
            {
                writer.WriteNumber(parameter.Name, uniforms.Count);
                uniforms.AddRange(parameter.Name switch { "a" => new float[] { 2 }, "b" => new float[] { 3 }, "gate" => new float[] { fixture.Name == "disabled-overflow" ? 1 : -1 }, "big" => new float[] { float.MaxValue }, _ => throw new InvalidOperationException("Unknown fixture Uniform.") });
            }
            writer.WriteEndObject();
            foreach (var resource in fixture.Program.Resources) uniforms.AddRange([2, 2, 1, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
            writer.WriteStartArray("uniformValues"); foreach (float value in uniforms) writer.WriteNumberValue(value); writer.WriteEndArray();
            writer.WriteStartArray("resources");
            for (int slot = 0; slot < fixture.Program.Resources.Length; slot++)
            {
                var resource = fixture.Program.Resources[slot]; writer.WriteStartObject(); writer.WriteString("name", resource.Name); writer.WriteNumber("binding", 5 + slot);
                writer.WriteString("kind", "read-only-storage-buffer"); writer.WriteStartArray("values");
                foreach (float value in Enumerable.Range(1, 16).Select(value => (float)value * (resource.Name == "other" ? 10 : 1))) writer.WriteNumberValue(value);
                writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("sampleAliases");
            foreach (var alias in sampled.Aliases) { writer.WriteStartObject(); writer.WriteNumber("nodeId", alias.NodeId); writer.WriteNumber("earlierNodeId", alias.EarlierNodeId); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteStartArray("valueAliases");
            foreach (var alias in reused.Aliases) { writer.WriteStartObject(); writer.WriteNumber("nodeId", alias.NodeId); writer.WriteNumber("earlierNodeId", alias.EarlierNodeId); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        bool nestedFoldRejected = false;
        try
        {
            var graph = new ShaderGraphBuilder(); var seed = graph.Constant(Vector4.Zero);
            _ = graph.FoldRange(2, seed, (index, accumulated) => graph.FoldRange(2, accumulated, (inner, current) => current));
        }
        catch (ShaderBuildException exception) { nestedFoldRejected = exception.Diagnostic.Code == "SHADER_FOLD_NESTING"; }
        Check("nested-fold-remains-explicitly-unsupported", nestedFoldRejected);
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("recipe", WebGpuComputeValueReuse.Recipe);
            writer.WriteNumber("fixtureCount", fixtures.Length); writer.WriteNumber("checksPassed", checks.Count); writer.WriteBoolean("realSlangProducts", cooker is not null);
            writer.WriteString("baseline", "Existing sample-read reuse only; original Windows source also checked unchanged.");
            writer.WriteStartArray("checks"); foreach (var check in checks) { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteBoolean("passed", check.Passed); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        Console.WriteLine("Compute value reuse verification passed: " + checks.Count + " checks. Output: " + output);
    }

    private static int Count(string source, string token) => source.Split(token, StringSplitOptions.None).Length - 1;
    private static float[] UniformPixel(float value) => [value, value, value, value];
    private static ShaderExpr<ShaderFloat4> Box(ShaderGraphBuilder graph, ShaderExpr<ShaderFloat> value, string name = "box")
    {
        graph.EnsureNative(new(name, ShaderValueType.Float4, ShaderSemantic.None, [new("v", ShaderValueType.Float)], "float4(v)", [ShaderStage.Compute], []));
        return graph.Call<ShaderFloat4>(name, null, ShaderValue.From(value));
    }
    private static IEnumerable<Fixture> Fixtures()
    {
        {
            var b = new ShaderGraphBuilder(); var a = b.Uniform<ShaderFloat>("a"); var first = Box(b, a); var second = Box(b, a);
            yield return new("duplicate-native", b.Build("reuseFixture", first + second), 0, 1, UniformPixel(4));
        }
        {
            var b = new ShaderGraphBuilder(); var a = b.Uniform<ShaderFloat>("a"); var first = Box(b, a, "firstBox"); var second = Box(b, a, "secondBox");
            yield return new("distinct-native-names", b.Build("reuseFixture", first + second), 0, 0, UniformPixel(4));
        }
        {
            var b = new ShaderGraphBuilder(); var a = b.Uniform<ShaderFloat>("a"); var other = b.Uniform<ShaderFloat>("b");
            b.RegisterNative(new("ordered", ShaderValueType.Float4, ShaderSemantic.None, [new("a", ShaderValueType.Float), new("b", ShaderValueType.Float)], "float4(a,b,a-b,a+b)", [ShaderStage.Compute], []));
            var first = b.Call<ShaderFloat4>("ordered", null, ShaderValue.From(a), ShaderValue.From(other)); var second = b.Call<ShaderFloat4>("ordered", null, ShaderValue.From(other), ShaderValue.From(a));
            yield return new("ordered-native-arguments", b.Build("reuseFixture", first + second), 0, 0, [5, 5, 0, 10]);
        }
        {
            var b = new ShaderGraphBuilder(); var first = Box(b, b.Constant(0f)); var second = Box(b, b.Constant(-0f));
            yield return new("signed-zero-distinct", b.Build("reuseFixture", first + second), 0, 0, UniformPixel(0));
        }
        {
            var b = new ShaderGraphBuilder(); var a = b.Uniform<ShaderFloat>("a");
            var first = b.Divide(a, b.Constant(1f)) + b.Constant(1f); var second = b.Divide(a, b.Constant(1f)) + b.Constant(1f);
            var expFirst = b.Exp(b.Constant(0f)); var expSecond = b.Exp(b.Constant(0f));
            yield return new("divide-exp-remain-effectful", b.Build("reuseFixture", Box(b, first + second + expFirst + expSecond)), 0, 0, UniformPixel(8));
        }
        {
            var b = new ShaderGraphBuilder(); var data = b.StorageBuffer("data");
            var first = b.LoadBufferTexel(data, b.Constant(Vector2.Zero)); var second = b.LoadBufferTexel(data, b.Constant(Vector2.Zero));
            var a = b.Multiply(first, b.Constant(new Vector4(2, 3, 4, 5))); var other = b.Multiply(second, b.Constant(new Vector4(2, 3, 4, 5)));
            yield return new("math-after-real-read-alias", b.Build("reuseFixture", a + other), 1, 1, [4, 12, 24, 40]);
        }
        {
            var b = new ShaderGraphBuilder(); var data = b.StorageBuffer("data"); var otherData = b.StorageBuffer("other");
            var first = b.LoadBufferTexel(data, b.Constant(Vector2.Zero)); var second = b.LoadBufferTexel(otherData, b.Constant(Vector2.Zero));
            var a = b.Multiply(first, b.Constant(new Vector4(2, 3, 4, 5))); var other = b.Multiply(second, b.Constant(new Vector4(2, 3, 4, 5)));
            yield return new("different-resource-no-value-reuse", b.Build("reuseFixture", a + other), 0, 0, [22, 66, 132, 220]);
        }
        {
            var b = new ShaderGraphBuilder(); var a = b.Uniform<ShaderFloat>("a"); var enabled = b.Less(b.Uniform<ShaderFloat>("gate"), b.Constant(0f)); var fallback = b.Constant(Vector4.Zero);
            var parent = Box(b, a); var child = b.When(enabled, fallback, () => Box(b, a));
            yield return new("parent-to-branch", b.Build("reuseFixture", parent + child), 0, 1, UniformPixel(4));
        }
        {
            var b = new ShaderGraphBuilder(); var a = b.Uniform<ShaderFloat>("a"); var enabled = b.Less(b.Uniform<ShaderFloat>("gate"), b.Constant(0f)); var fallback = b.Constant(Vector4.Zero);
            var first = b.When(enabled, fallback, () => Box(b, a)); var second = b.When(enabled, fallback, () => Box(b, a));
            yield return new("sibling-branches", b.Build("reuseFixture", first + second), 0, 0, UniformPixel(4));
        }
        {
            var b = new ShaderGraphBuilder(); var a = b.Uniform<ShaderFloat>("a"); var enabled = b.Less(b.Uniform<ShaderFloat>("gate"), b.Constant(0f)); var fallback = b.Constant(Vector4.Zero);
            var child = b.When(enabled, fallback, () => Box(b, a)); var parent = Box(b, a);
            yield return new("branch-to-parent", b.Build("reuseFixture", child + parent), 0, 0, UniformPixel(4));
        }
        {
            var b = new ShaderGraphBuilder(); var seed = b.Constant(Vector4.Zero);
            b.RegisterNative(new("indexValue", ShaderValueType.Float4, ShaderSemantic.None, [new("i", ShaderValueType.Float)], "float4(i+1,i+2,i+3,i+4)", [ShaderStage.Compute], []));
            var folded = b.FoldRange(2, seed, (index, accumulator) =>
            {
                var first = b.Call<ShaderFloat4>("indexValue", null, ShaderValue.From(index)); var second = b.Call<ShaderFloat4>("indexValue", null, ShaderValue.From(index));
                return accumulator + first + second;
            });
            yield return new("fold-varying-index", b.Build("reuseFixture", folded), 0, 1, [6, 10, 14, 18]);
        }
        {
            var b = new ShaderGraphBuilder(); var seed = b.Constant(Vector4.Zero);
            b.RegisterNative(new("advance", ShaderValueType.Float4, ShaderSemantic.None, [new("v", ShaderValueType.Float4)], "v+float4(1)", [ShaderStage.Compute], []));
            var folded = b.FoldRange(3, seed, (index, accumulator) =>
            {
                var first = b.Call<ShaderFloat4>("advance", null, ShaderValue.From(accumulator)); var second = b.Call<ShaderFloat4>("advance", null, ShaderValue.From(accumulator));
                return b.Scale(first + second, b.Constant(.5f));
            });
            yield return new("fold-varying-accumulator", b.Build("reuseFixture", folded), 0, 1, UniformPixel(3));
        }
        {
            var b = new ShaderGraphBuilder(); var a = b.Uniform<ShaderFloat>("a"); var enabled = b.Less(b.Uniform<ShaderFloat>("gate"), b.Constant(0f)); var fallback = b.Constant(Vector4.Zero);
            var before = Box(b, a); var child = b.When(enabled, fallback, () => b.FoldRange(2, fallback, (index, accumulator) => accumulator + Box(b, a))); var after = Box(b, a);
            yield return new("nested-branch-fold-barrier", b.Build("reuseFixture", before + child + after), 0, 0, UniformPixel(8));
        }
        {
            var b = new ShaderGraphBuilder(); var big = b.Uniform<ShaderFloat>("big"); var first = b.Multiply(big, big); var second = b.Multiply(big, big);
            var bad = Box(b, first + second);
            yield return new("eager-overflow-select", b.Build("reuseFixture", b.Select(b.Constant(false), bad, b.Constant(Vector4.One))), 0, 1, [], true);
        }
        {
            var b = new ShaderGraphBuilder(); var big = b.Uniform<ShaderFloat>("big");
            b.RegisterNative(new("nativeSquare", ShaderValueType.Float4, ShaderSemantic.None, [new("v", ShaderValueType.Float)], "float4(v*v)", [ShaderStage.Compute], []));
            var first = b.Call<ShaderFloat4>("nativeSquare", null, ShaderValue.From(big)); var second = b.Call<ShaderFloat4>("nativeSquare", null, ShaderValue.From(big));
            yield return new("eager-native-overflow-select", b.Build("reuseFixture", b.Select(b.Constant(false), first + second, b.Constant(Vector4.One))), 0, 1, [], true);
        }
        {
            var b = new ShaderGraphBuilder(); var big = b.Uniform<ShaderFloat>("big");
            var first = b.Pow(big, b.Constant(2f)); var second = b.Pow(big, b.Constant(2f));
            yield return new("eager-pow-overflow-select", b.Build("reuseFixture", b.Select(b.Constant(false), Box(b, first + second), b.Constant(Vector4.One))), 0, 1, [], true);
        }
        {
            var b = new ShaderGraphBuilder(); var big = b.Uniform<ShaderFloat>("big"); var enabled = b.Less(b.Uniform<ShaderFloat>("gate"), b.Constant(0f)); var fallback = b.Constant(Vector4.One);
            var result = b.When(enabled, fallback, () => Box(b, b.Multiply(big, big) + b.Multiply(big, big)));
            yield return new("disabled-overflow", b.Build("reuseFixture", result), 0, 1, UniformPixel(1));
        }
    }
}
