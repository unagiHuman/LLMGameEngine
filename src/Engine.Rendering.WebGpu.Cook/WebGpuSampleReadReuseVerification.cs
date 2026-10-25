using System.Numerics;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal static class WebGpuSampleReadReuseVerification
{
    private sealed record Fixture(string Name, ShaderProgram Program, int ExpectedAliases, float[] Expected, bool Reject = false);

    public static async Task RunAsync(string outputDirectory, string? compiler, string? nativeBridge)
    {
        string output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output)) throw new ArgumentException("Verification output must be new.");
        Directory.CreateDirectory(output);
        using var cooker = compiler is null ? null : new WebGpuShaderCooker(compiler, Path.Combine(output, "cache"), nativeBridge);
        var checks = new List<(string Name, bool Passed)>();
        void Check(string name, bool passed) { checks.Add((name, passed)); if (!passed) throw new InvalidOperationException("Sample reuse verification failed: " + name); }
        foreach (var fixture in Fixtures())
        {
            string folder = Path.Combine(output, fixture.Name); Directory.CreateDirectory(folder);
            var generated = ComputeShaderAuthoring.Generate(fixture.Program);
            Check(fixture.Name + "/generated", generated.Success);
            string original = generated.GeneratedSource, canonical = fixture.Program.CanonicalJson;
            var lowered = WebGpuSampleReadReuse.Lower(fixture.Program, generated);
            Check(fixture.Name + "/exact-alias-count", lowered.Aliases.Length == fixture.ExpectedAliases);
            var windowsAgain = ComputeShaderAuthoring.Generate(fixture.Program);
            Check(fixture.Name + "/maps-lines-ir-and-windows-source", lowered.Source.Split('\n').Length == original.Split('\n').Length
                && fixture.Program.CanonicalJson == canonical && windowsAgain.GeneratedSource == original && windowsAgain.SourceMap.SequenceEqual(generated.SourceMap));
            Check(fixture.Name + "/all-checks-and-eager-nodes-retained", new[] { "_engineComputeCheck(", "_engineWhenCheck(", "_engineConditionalCoordinates(", "_engineConditionalFallback(", "[branch]", "[loop]", " = " }
                .All(token => Count(original, token) == Count(lowered.Source, token)));
            foreach (var alias in lowered.Aliases)
            {
                var map = generated.SourceMap.Single(map => map.NodeId == alias.NodeId);
                Check(fixture.Name + "/alias-line-" + alias.NodeId, map.GeneratedLineStart == map.GeneratedLineEnd
                    && lowered.Source.Split('\n')[map.GeneratedLineStart - 1].Contains("_engineN" + alias.EarlierNodeId, StringComparison.Ordinal));
            }
            if (lowered.Aliases.Length == 0) Check(fixture.Name + "/no-op-byte-exact", lowered.Source == original);
            string wrapped = ComputeShaderAuthoring.Wrap(fixture.Program, generated);
            string reusedWrapped = WebGpuSampleReadReuse.ReplacePrefix(wrapped, generated, lowered);
            Check(fixture.Name + "/executor-suffix-byte-exact", reusedWrapped[(lowered.Source.Length + 1)..] == wrapped[(original.Length + 1)..]);
            await File.WriteAllTextAsync(Path.Combine(folder, "program.ir.json"), canonical);
            await File.WriteAllTextAsync(Path.Combine(folder, "windows.slang"), wrapped);
            await File.WriteAllTextAsync(Path.Combine(folder, "webgpu.slang"), reusedWrapped);
            string? oldManifest = null, newManifest = null;
            if (cooker is not null)
            {
                var old = await cooker.CookGeneratedAsync(new(wrapped, "authoredMain", ShaderStage.Compute)
                    { BindingAbi = generated.Manifest!.BindingAbi + ":sample-reuse-baseline" }, generated.SourceMap, default);
                var current = await cooker.CookAuthoringProgramAsync(fixture.Program, false);
                var oldReceipt = WebGpuShaderArtifacts.Write(old, folder, "old");
                var newReceipt = WebGpuShaderArtifacts.Write(current, folder, "new");
                oldManifest = Path.GetFileName(oldReceipt.ManifestPath); newManifest = Path.GetFileName(newReceipt.ManifestPath);
                Check(fixture.Name + "/target-cache-and-map", old.Manifest.CacheKey != current.Manifest.CacheKey
                    && current.Manifest.BindingAbi.Contains(WebGpuSampleReadReuse.Recipe, StringComparison.Ordinal)
                    && current.Manifest.SourceMap.SequenceEqual(generated.SourceMap));
            }
            using var stream = File.Create(Path.Combine(folder, "fixture.json")); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
            writer.WriteStartObject(); writer.WriteString("name", fixture.Name); writer.WriteString("recipe", WebGpuSampleReadReuse.Recipe);
            writer.WriteString("entryPoint", "authoredMain"); writer.WriteString("oldManifest", oldManifest); writer.WriteString("newManifest", newManifest);
            writer.WriteNumber("width", 2); writer.WriteNumber("height", 2); writer.WriteBoolean("expectedReject", fixture.Reject);
            writer.WriteStartArray("expectedPixel"); foreach (float value in fixture.Expected) writer.WriteNumberValue(value); writer.WriteEndArray();
            writer.WriteStartArray("uniformValues");
            foreach (var parameter in fixture.Program.Parameters.Where(parameter => parameter.Kind == "uniform"))
            {
                float[] values = parameter.Name switch { "coordinate" => fixture.Reject ? [-1, 0] : fixture.Name == "duplicate-bilinear-repeat" ? [-.125f, .375f] : [.25f, .25f], "gate" => [-1], "a" => [.125f, .125f], "b" => [.125f, .125f], _ => throw new InvalidOperationException("Unknown fixture Uniform.") };
                foreach (float value in values) writer.WriteNumberValue(value);
            }
            foreach (var resource in fixture.Program.Resources)
                foreach (float value in fixture.Name == "duplicate-bilinear-repeat"
                    ? new float[] { 2, 2, 1, 1, 1, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }
                    : new float[] { 2, 2, 1, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }) writer.WriteNumberValue(value);
            writer.WriteEndArray();
            writer.WriteStartArray("resources");
            for (int slot = 0; slot < fixture.Program.Resources.Length; slot++)
            {
                writer.WriteStartObject(); writer.WriteString("name", fixture.Program.Resources[slot].Name); writer.WriteNumber("binding", 5 + slot);
                writer.WriteString("kind", "read-only-storage-buffer"); writer.WriteStartArray("values");
                foreach (float value in new float[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 }) writer.WriteNumberValue(value);
                writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteStartArray("aliases");
            foreach (var alias in lowered.Aliases) { writer.WriteStartObject(); writer.WriteNumber("nodeId", alias.NodeId); writer.WriteNumber("earlierNodeId", alias.EarlierNodeId); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("recipe", WebGpuSampleReadReuse.Recipe);
            writer.WriteNumber("checksPassed", checks.Count); writer.WriteBoolean("realSlangProducts", cooker is not null);
            writer.WriteStartArray("checks"); foreach (var check in checks) { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteBoolean("passed", check.Passed); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        Console.WriteLine("Sample reuse verification passed: " + checks.Count + " checks. Output: " + output);
    }

    private static int Count(string source, string token) => source.Split(token, StringSplitOptions.None).Length - 1;
    private static float[] Pixel(float multiplier) => [multiplier, 2 * multiplier, 3 * multiplier, 4 * multiplier];
    private static IEnumerable<Fixture> Fixtures()
    {
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var coordinate = b.Uniform<ShaderFloat2>("coordinate");
            b.RegisterNative(new("identityUv", ShaderValueType.Float2, ShaderSemantic.None, [new("v", ShaderValueType.Float2)], "v", [ShaderStage.Compute], []));
            var a = b.Sample(r, b.Call<ShaderFloat2>("identityUv", null, ShaderValue.From(coordinate)), b.Constant(0f));
            var c = b.Sample(r, b.Call<ShaderFloat2>("identityUv", null, ShaderValue.From(coordinate)), b.Constant(0f));
            yield return new("duplicate-sample", b.Build("reuseFixture", a + c), 1, Pixel(2));
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var coordinate = b.Uniform<ShaderFloat2>("coordinate");
            var first = b.Sample(r, coordinate, b.Constant(0f)); var second = b.Sample(r, coordinate, b.Constant(0f));
            yield return new("duplicate-bilinear-repeat", b.Build("reuseFixture", first + second), 1, [12, 14, 16, 18]);
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data");
            var a = b.LoadBufferTexel(r, b.Constant(Vector2.Zero)); var c = b.LoadBufferTexel(r, b.Constant(Vector2.Zero));
            var differentOperation = b.Sample(r, b.Constant(Vector2.Zero), b.Constant(0f));
            yield return new("duplicate-raw-texel", b.Build("reuseFixture", a + c + differentOperation), 1, Pixel(3));
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var uv = b.Uniform<ShaderFloat2>("coordinate");
            var enabled = b.Less(b.Uniform<ShaderFloat>("gate"), b.Constant(0f)); var fallback = b.Constant(Vector4.Zero);
            var parent = b.Sample(r, uv, b.Constant(0f)); var child = b.When(enabled, fallback, () => b.Sample(r, uv, b.Constant(0f)));
            yield return new("parent-to-branch", b.Build("reuseFixture", parent + child), 1, Pixel(2));
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var uv = b.Uniform<ShaderFloat2>("coordinate");
            var enabled = b.Less(b.Uniform<ShaderFloat>("gate"), b.Constant(0f)); var fallback = b.Constant(Vector4.Zero);
            var first = b.When(enabled, fallback, () => b.Sample(r, uv, b.Constant(0f)));
            var second = b.When(enabled, fallback, () => b.Sample(r, uv, b.Constant(0f)));
            yield return new("sibling-branches", b.Build("reuseFixture", first + second), 0, Pixel(2));
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var uv = b.Uniform<ShaderFloat2>("coordinate");
            var enabled = b.Less(b.Uniform<ShaderFloat>("gate"), b.Constant(0f)); var fallback = b.Constant(Vector4.Zero);
            var child = b.When(enabled, fallback, () => b.Sample(r, uv, b.Constant(0f))); var parent = b.Sample(r, uv, b.Constant(0f));
            yield return new("branch-to-parent", b.Build("reuseFixture", child + parent), 0, Pixel(2));
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var uv = b.Uniform<ShaderFloat2>("coordinate");
            var before = b.Sample(r, uv, b.Constant(0f)); var seed = b.Constant(Vector4.Zero);
            var folded = b.FoldRange(3, seed, (index, accumulator) => accumulator + b.Sample(r, uv, b.Constant(0f)) + b.Sample(r, uv, b.Constant(0f)));
            var after = b.Sample(r, uv, b.Constant(0f));
            yield return new("fold-boundaries", b.Build("reuseFixture", before + folded + after), 1, Pixel(8));
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var seed = b.Constant(Vector4.Zero);
            b.RegisterNative(new("indexTexel", ShaderValueType.Float2, ShaderSemantic.None, [new("i", ShaderValueType.Float)], "float2(i,0)", [ShaderStage.Compute], []));
            var folded = b.FoldRange(2, seed, (index, accumulator) =>
            {
                var first = b.LoadBufferTexel(r, b.Call<ShaderFloat2>("indexTexel", null, ShaderValue.From(index)));
                var second = b.LoadBufferTexel(r, b.Call<ShaderFloat2>("indexTexel", null, ShaderValue.From(index)));
                return accumulator + first + second;
            });
            yield return new("fold-varying-index", b.Build("reuseFixture", folded), 1, [12, 16, 20, 24]);
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var seed = b.Constant(Vector4.Zero);
            b.RegisterNative(new("accumulatorTexel", ShaderValueType.Float2, ShaderSemantic.None, [new("a", ShaderValueType.Float4)], "float2(a.x,0)", [ShaderStage.Compute], []));
            var folded = b.FoldRange(2, seed, (index, accumulator) =>
            {
                var first = b.LoadBufferTexel(r, b.Call<ShaderFloat2>("accumulatorTexel", null, ShaderValue.From(accumulator)));
                var second = b.LoadBufferTexel(r, b.Call<ShaderFloat2>("accumulatorTexel", null, ShaderValue.From(accumulator)));
                return b.Scale(first + second, b.Constant(.5f));
            });
            yield return new("fold-varying-accumulator", b.Build("reuseFixture", folded), 1, [5, 6, 7, 8]);
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var uv = b.Uniform<ShaderFloat2>("coordinate");
            var enabled = b.Less(b.Uniform<ShaderFloat>("gate"), b.Constant(0f)); var fallback = b.Constant(Vector4.Zero);
            var before = b.Sample(r, uv, b.Constant(0f));
            var child = b.When(enabled, fallback, () => b.FoldRange(2, fallback, (index, accumulator) => accumulator + b.Sample(r, uv, b.Constant(0f))));
            var after = b.Sample(r, uv, b.Constant(0f));
            yield return new("nested-branch-fold-barrier", b.Build("reuseFixture", before + child + after), 0, Pixel(4));
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data");
            var a = b.LoadBufferTexel(r, b.Constant(Vector2.Zero)); var c = b.LoadBufferTexel(r, b.Constant(new Vector2(-0f, 0f)));
            yield return new("signed-zero-distinct", b.Build("reuseFixture", a + c), 0, Pixel(2));
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var other = b.StorageBuffer("other"); var uv = b.Uniform<ShaderFloat2>("coordinate");
            var a = b.Sample(r, uv, b.Constant(0f)); var c = b.Sample(other, uv, b.Constant(0f)); var d = b.Sample(r, uv, b.Constant(1f));
            yield return new("resource-and-lod-distinct", b.Build("reuseFixture", a + c + d), 0, Pixel(3));
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var uv = b.Uniform<ShaderFloat2>("coordinate");
            var fallback = b.Constant(Vector4.One); var disabled = b.Constant(false);
            var a = b.SampleWhen(r, uv, b.Constant(0f), disabled, fallback); var c = b.SampleWhen(r, uv, b.Constant(0f), disabled, fallback);
            yield return new("conditional-sample-untouched", b.Build("reuseFixture", a + c), 0, [2, 2, 2, 2]);
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var coordinate = b.Uniform<ShaderFloat2>("coordinate");
            var a = b.LoadBufferTexel(r, coordinate); var c = b.LoadBufferTexel(r, coordinate); var bad = a + c;
            yield return new("invalid-eager-select", b.Build("reuseFixture", b.Select(b.Constant(false), bad, b.Constant(Vector4.One))), 1, [], true);
        }
        {
            var b = new ShaderGraphBuilder(); var r = b.StorageBuffer("data"); var a = b.Uniform<ShaderFloat2>("a"); var c = b.Uniform<ShaderFloat2>("b");
            var first = b.Sample(r, a + c, b.Constant(0f)); var second = b.Sample(r, c + a, b.Constant(0f));
            yield return new("ordered-arguments-distinct", b.Build("reuseFixture", first + second), 0, Pixel(2));
        }
    }
}
