using System.Numerics;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Structural and independent CPU checks. Browser execution remains a separate verification.</summary>
internal static class WebGpuImageFilterTilingVerification
{
    private sealed record Fixture(string Name, RenderAuthoringPass Pass, bool Applied, int Radius, int SampleCount);

    public static async Task RunAsync(string outputDirectory, string? compiler, string? nativeBridge)
    {
        string output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output)) throw new ArgumentException("Verification output must be new.");
        Directory.CreateDirectory(output);
        using var cooker = compiler is null ? null : new WebGpuShaderCooker(compiler, Path.Combine(output, "cache"), nativeBridge, enableImageFilterTiling: true);
        var checks = new List<(string Name, bool Passed)>();
        void Check(string name, bool passed)
        {
            checks.Add((name, passed));
            if (!passed) throw new InvalidOperationException("Image filter tiling verification failed: " + name);
        }
        var fixtures = Fixtures().ToArray();
        foreach (var fixture in fixtures)
        {
            string folder = Path.Combine(output, fixture.Name); Directory.CreateDirectory(folder);
            ShaderProgram program = fixture.Pass.Program!;
            string canonical = program.CanonicalJson;
            var generated = ColorShaderAuthoring.Generate(program);
            Check(fixture.Name + "/generated", generated.Success);
            var layout = WebGpuRenderResourceLayout.Create(fixture.Pass);
            var reused = WebGpuComputeValueReuse.Lower(program, generated, WebGpuSampleReadReuse.Lower(program, generated));
            string windows = ColorShaderAuthoring.Wrap(program, generated);
            string baseline = WebGpuAuthoringWrapper.Lower(windows, generated, layout);
            baseline = WebGpuComputeValueReuse.ReplacePrefix(baseline, generated, reused);
            var tiled = WebGpuImageFilterTiling.Lower(fixture.Pass, generated, layout, baseline);
            Check(fixture.Name + "/eligibility", tiled.Applied == fixture.Applied);
            var regenerated = ColorShaderAuthoring.Generate(program);
            Check(fixture.Name + "/windows-ir-and-source-map-unchanged", program.CanonicalJson == canonical
                && regenerated.GeneratedSource == generated.GeneratedSource && regenerated.SourceMap.SequenceEqual(generated.SourceMap));
            Check(fixture.Name + "/typed-prefix-byte-exact", tiled.Source.StartsWith(reused.Source + "\n", StringComparison.Ordinal));
            if (fixture.Applied)
            {
                int halo = fixture.Radius + 1, side = 8 + 2 * halo;
                Check(fixture.Name + "/bounded-receipt", tiled.Radius == fixture.Radius
                    && tiled.SampleCount == fixture.SampleCount && tiled.SharedBytes == side * side * 16 && tiled.SharedBytes <= 16384);
                int barrier = tiled.Source.IndexOf("GroupMemoryBarrierWithGroupSync", StringComparison.Ordinal);
                int earlyReturn = tiled.Source.IndexOf("if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;", StringComparison.Ordinal);
                Check(fixture.Name + "/barrier-before-partial-group-return", barrier >= reused.Source.Length && earlyReturn > barrier);
                Check(fixture.Name + "/shared-read-and-fixed-workgroup", tiled.Source.Contains("groupshared", StringComparison.Ordinal)
                    && tiled.Source.Contains("[numthreads(8,8,1)]", StringComparison.Ordinal));
                Check(fixture.Name + "/existing-guard-and-output-store-retained", new[] { "_engineViewInvalid=false;", "_engineSampleInvalid=false;", "outputValues[index]=bits.x;" }
                    .All(token => Count(baseline, token) == Count(tiled.Source, token)));
            }
            else Check(fixture.Name + "/unsupported-byte-exact", tiled.Source == baseline);
            await File.WriteAllTextAsync(Path.Combine(folder, "program.ir.json"), canonical);
            await File.WriteAllTextAsync(Path.Combine(folder, "windows.slang"), windows);
            await File.WriteAllTextAsync(Path.Combine(folder, "old.slang"), baseline);
            await File.WriteAllTextAsync(Path.Combine(folder, "new.slang"), tiled.Source);
            string? oldManifest = null, newManifest = null;
            if (cooker is not null && fixture.Applied)
            {
                var old = await cooker.CookGeneratedAsync(new(baseline, "authoredMain", ShaderStage.Compute)
                    { BindingAbi = "webgpu-filter-tile-baseline-v1" }, generated.SourceMap, default);
                var current = await cooker.CookAuthoringProgramAsync(fixture.Pass);
                oldManifest = Path.GetFileName(WebGpuShaderArtifacts.Write(old, folder, "old").ManifestPath);
                newManifest = Path.GetFileName(WebGpuShaderArtifacts.Write(current, folder, "new").ManifestPath);
                Check(fixture.Name + "/target-cache-source-map-and-workgroup", old.Manifest.CacheKey != current.Manifest.CacheKey
                    && current.Manifest.BindingAbi.Contains(WebGpuImageFilterTiling.Recipe, StringComparison.Ordinal)
                    && current.Manifest.SourceMap.SequenceEqual(generated.SourceMap)
                    && current.Manifest.RequiredLimits.WorkgroupX == 8 && current.Manifest.RequiredLimits.WorkgroupY == 8);
            }
            WriteFixture(Path.Combine(folder, "fixture.json"), fixture, layout, tiled, oldManifest, newManifest);
        }
        var valid = fixtures.First(fixture => fixture.Applied);
        var invalidIdentity = ColorShaderAuthoring.Generate(IdentityProgram());
        var validGenerated = ColorShaderAuthoring.Generate(valid.Pass.Program!);
        var validLayout = WebGpuRenderResourceLayout.Create(valid.Pass);
        string validWrapped = WebGpuAuthoringWrapper.Lower(ColorShaderAuthoring.Wrap(valid.Pass.Program!, validGenerated), validGenerated, validLayout);
        bool identityRejected = false;
        try { _ = WebGpuImageFilterTiling.Lower(valid.Pass, invalidIdentity, validLayout, validWrapped); }
        catch (WebGpuShaderCookException) { identityRejected = true; }
        Check("foreign-generation-rejected", identityRejected);
        CpuChecks(Check);
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteString("status", "passed"); writer.WriteString("recipe", WebGpuImageFilterTiling.Recipe);
            writer.WriteNumber("fixtureCount", fixtures.Length); writer.WriteNumber("checksPassed", checks.Count);
            writer.WriteBoolean("realSlangProducts", cooker is not null); writer.WriteBoolean("browserExecutionVerified", false);
            writer.WriteString("cpuScope", "Independent float32 coordinate/index and raw-tile oracle; not execution of emitted shader.");
            writer.WriteStartArray("checks");
            foreach (var check in checks) { writer.WriteStartObject(); writer.WriteString("name", check.Name); writer.WriteBoolean("passed", check.Passed); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        Console.WriteLine("Image filter tiling verification passed: " + checks.Count + " checks. Output: " + output);
    }

    private static IEnumerable<Fixture> Fixtures()
    {
        yield return Make("guarded-renamed-native", "native", applied: true);
        yield return Make("typed-offset-right", "typed", applied: true);
        yield return Make("typed-offset-left", "typed-reversed", applied: true);
        yield return Make("maximum-shared-radius", "typed", applied: true, radius: 10, count: 25);
        yield return Make("fractional-offset", "typed", fractional: true);
        yield return Make("dynamic-offset", "typed", dynamic: true);
        yield return Make("radius-outside-bound", "typed", radius: 11);
        yield return Make("nonzero-lod", "typed", lod: 1);
        yield return Make("linear-filter", "typed", filter: TextureFilter.Linear);
        yield return Make("repeat-address", "typed", address: TextureAddress.Repeat);
        yield return Make("too-few-reads", "typed", count: 7);
        yield return Make("mutated-native-expression", "native-mutated");
        yield return Make("unguarded-native-expression", "native-unguarded");
        yield return Make("conditional-region", "typed", conditional: true);
        yield return Make("fold-region", "typed", fold: true);
        yield return Make("conditional-read", "typed", conditionalRead: true);
        yield return Make("different-input-resource", "typed", differentInput: true);
    }

    private static Fixture Make(string name, string coordinateKind, bool applied = false, int radius = 1, int count = 9,
        bool fractional = false, bool dynamic = false, float lod = 0, TextureFilter filter = TextureFilter.Nearest,
        TextureAddress address = TextureAddress.Clamp, bool conditional = false, bool fold = false,
        bool conditionalRead = false, bool differentInput = false)
    {
        var graph = new ShaderGraphBuilder(); graph.OutlineComputeValidation(); graph.ReuseComputeConstantProofs();
        var uv = graph.Input<ShaderFloat2>("uv");
        var incoming = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
        var texel = RenderViewShader.TexelSize(graph);
        var resource = graph.ColorBuffer("filterSource");
        var uniforms = new Dictionary<string, float[]>();
        ShaderExpr<ShaderFloat2> dynamicOffset = default;
        if (dynamic) { dynamicOffset = graph.Uniform<ShaderFloat2>("stepPixels"); uniforms.Add("stepPixels", [1, 1]); }
        if (coordinateKind.StartsWith("native", StringComparison.Ordinal))
        {
            const string guard = "all((asuint(q)&2139095040)!=2139095040)&&all(q>=0.0)&&all(q<1.0)&&all((asuint(t)&2139095040)!=2139095040)&&all(t>0.0)&&all(t<=1.0)";
            string expression = coordinateKind switch
            {
                "native-mutated" => "(" + guard + "?saturate(q+d*t):float2(0.5))",
                "native-unguarded" => "saturate(q-d*t)",
                _ => "(" + guard + "?saturate(q-d*t):float2(0.5))"
            };
            graph.RegisterNative(new("boundedOffsetCoordinate", ShaderValueType.Float2, ShaderSemantic.None,
                [new("q", ShaderValueType.Float2), new("t", ShaderValueType.Float2), new("d", ShaderValueType.Float2)],
                expression, [ShaderStage.Compute], ["float32"]));
        }
        var values = new List<ShaderExpr<ShaderFloat4>>();
        Vector2[] offsets = (count > 9
            ? Enumerable.Range(0, 5).SelectMany(y => Enumerable.Range(0, 5).Select(x => new Vector2(-radius + x * radius / 2f, -radius + y * radius / 2f)))
            : Offsets(radius)).Take(count).ToArray();
        for (int i = 0; i < offsets.Length; i++)
        {
            Vector2 value = offsets[i]; if (fractional && i == 0) value.X += .25f;
            var offset = dynamic && i == 0 ? dynamicOffset : graph.Constant(value);
            var coordinate = coordinateKind.StartsWith("native", StringComparison.Ordinal)
                ? graph.Call<ShaderFloat2>("boundedOffsetCoordinate", null, ShaderValue.From(uv), ShaderValue.From(texel), ShaderValue.From(offset))
                : graph.Saturate(graph.Subtract(uv, coordinateKind == "typed-reversed" ? graph.Multiply(offset, texel) : graph.Multiply(texel, offset)));
            var level = graph.Constant(lod);
            values.Add(conditionalRead && i == 0
                ? graph.SampleWhen(resource, coordinate, level, graph.Constant(true), incoming)
                : graph.Sample(resource, coordinate, level));
        }
        var result = values[0]; foreach (var value in values.Skip(1)) result = graph.Add(result, value);
        result = graph.Scale(result, graph.Constant(1f / values.Count));
        if (conditional) result = graph.When(graph.Constant(true), incoming, () => graph.Scale(result, graph.Constant(1f)));
        if (fold)
        {
            var scalar = graph.FoldRange(2, graph.Constant(0f), (_, accumulator) => graph.Add(accumulator, graph.Constant(0f)));
            result = graph.Scale(result, graph.Add(scalar, graph.Constant(1f)));
        }
        var program = graph.Build("genericImageFilter", result);
        var builder = new RenderAuthoringBuilder();
        var input = differentInput ? builder.Shader("other-producer", builder.SceneColor, IdentityProgram()) : builder.SceneColor;
        var filtered = builder.Shader("filter", input, program, uniforms, samples: new Dictionary<string, RenderAuthoringSample>
            { [resource.Name] = RenderAuthoringSample.Color(builder.SceneColor, filter, address) });
        var pass = builder.Build(builder.ToneMap("tone", filtered)).InspectPasses().Single(pass => pass.Id == "filter");
        return new(name, pass, applied, radius, count);
    }

    private static ShaderProgram IdentityProgram()
    {
        var graph = new ShaderGraphBuilder(); return graph.Build("identityColor", graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor));
    }
    private static Vector2[] Offsets(int radius) => [new(-radius, -radius), new(0, -radius), new(radius, -radius),
        new(-radius, 0), Vector2.Zero, new(radius, 0), new(-radius, radius), new(0, radius), new(radius, radius)];
    private static int Count(string source, string token) => source.Split(token, StringSplitOptions.None).Length - 1;

    // These operations deliberately mirror separately rounded float32 shader operations; no integer-offset shortcut.
    private static int OriginalIndex(int pixel, int outputSize, int sampleSize, int viewSize, float offset)
    {
        float center = pixel + .5f, uv = center / outputSize, texel = 1f / viewSize;
        float displacement = offset * texel, coordinate = uv - displacement;
        float bounded = Math.Clamp(coordinate, 0f, 1f), scaled = bounded * sampleSize;
        return Math.Clamp((int)MathF.Floor(scaled), 0, sampleSize - 1);
    }

    private static void CpuChecks(Action<string, bool> check)
    {
        foreach (var extent in new[] { (1, 1), (7, 9), (9, 7), (13, 11), (16, 16), (1920, 1080), (4096, 1) })
        foreach (int radius in new[] { 1, 3, 10 })
        {
            int width = extent.Item1, height = extent.Item2, halo = radius + 1, side = 8 + 2 * halo;
            bool mapping = true, values = true, participation = true;
            IEnumerable<int> xs = width <= 16 ? Enumerable.Range(0, width) : new[] { 0, 1, 7, 8, width / 2, width - 2, width - 1 }.Distinct();
            IEnumerable<int> ys = height <= 16 ? Enumerable.Range(0, height) : new[] { 0, 1, 7, 8, height / 2, height - 2, height - 1 }.Distinct();
            foreach (int y in ys) foreach (int x in xs)
            {
                int originX = x / 8 * 8 - halo, originY = y / 8 * 8 - halo;
                foreach (var offset in Offsets(radius))
                {
                    int sx = OriginalIndex(x, width, width, width, offset.X), sy = OriginalIndex(y, height, height, height, offset.Y);
                    int localX = sx - originX, localY = sy - originY;
                    bool inside = localX >= 0 && localX < side && localY >= 0 && localY < side;
                    mapping &= inside;
                    if (inside)
                    {
                        int rawX = Math.Clamp(originX + localX, 0, width - 1), rawY = Math.Clamp(originY + localY, 0, height - 1);
                        values &= BitConverter.SingleToInt32Bits(Pixel(rawX, rawY)) == BitConverter.SingleToInt32Bits(Pixel(sx, sy));
                    }
                }
            }
            int groupX = (width - 1) / 8 * 8, groupY = (height - 1) / 8 * 8;
            var loaded = new bool[side * side]; int barriers = 0, active = 0;
            for (int thread = 0; thread < 64; thread++)
            {
                for (int index = thread; index < loaded.Length; index += 64) loaded[index] = true;
                barriers++; // All threads participate before the output bounds check.
                if (groupX + thread % 8 < width && groupY + thread / 8 < height) active++;
            }
            participation &= barriers == 64 && active == Math.Min(8, width - groupX) * Math.Min(8, height - groupY) && loaded.All(value => value);
            string id = "cpu/" + width + "x" + height + "/radius-" + radius;
            check(id + "/exact-coordinate-tile-membership", mapping); check(id + "/raw-value-bits", values);
            check(id + "/partial-group-complete-prefetch-and-barrier", participation);
        }
        check("cpu/different-sample-dimensions-require-fallback", OriginalIndex(7, 13, 7, 13, 1) != OriginalIndex(7, 13, 13, 13, 1));
        check("cpu/different-view-dimensions-require-fallback", OriginalIndex(7, 13, 13, 7, 1) != OriginalIndex(7, 13, 13, 13, 1));
        var image = Enumerable.Range(0, 16 * 16).Select(index => Pixel(index % 16, index / 16)).ToArray();
        image[9 * 16 + 9] = float.NaN; // Extra halo of first 8x8 group, beyond all radius-one used taps.
        bool unusedAccepted = true;
        for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) foreach (var offset in Offsets(1))
            unusedAccepted &= float.IsFinite(image[OriginalIndex(y, 16, 16, 16, offset.Y) * 16 + OriginalIndex(x, 16, 16, 16, offset.X)]);
        check("cpu/unused-prefetched-nan-does-not-reject", unusedAccepted && !float.IsFinite(image[9 * 16 + 9]));
        image[0] = float.NaN;
        check("cpu/used-clamped-offscreen-nan-remains-invalid", !float.IsFinite(image[OriginalIndex(0, 16, 16, 16, 1) * 16 + OriginalIndex(0, 16, 16, 16, 1)]));
        image[0] = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        check("cpu/raw-signed-zero-bits-preserved", BitConverter.SingleToInt32Bits(image[OriginalIndex(0, 16, 16, 16, 1)]) == unchecked((int)0x80000000));
    }
    private static float Pixel(int x, int y) => x + y * 4096f + .25f;

    private static void WriteFixture(string path, Fixture fixture, WebGpuRenderResourceLayout layout,
        WebGpuImageFilterTilingResult tiled, string? oldManifest, string? newManifest)
    {
        const int width = 13, height = 11;
        using var stream = File.Create(path); using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("name", fixture.Name); writer.WriteString("recipe", WebGpuImageFilterTiling.Recipe);
        writer.WriteBoolean("applied", tiled.Applied); writer.WriteNumber("radius", tiled.Radius); writer.WriteNumber("sharedBytes", tiled.SharedBytes);
        writer.WriteNumber("sampleCount", tiled.SampleCount); writer.WriteNumber("width", width); writer.WriteNumber("height", height);
        writer.WriteString("entryPoint", "authoredMain"); writer.WriteString("oldManifest", oldManifest); writer.WriteString("newManifest", newManifest);
        float[] uniforms = new float[layout.UniformByteSize / 4]; int cursor = 0;
        foreach (var parameter in fixture.Pass.Program!.Parameters.Where(parameter => parameter.Kind == "uniform"))
            foreach (float value in fixture.Pass.Uniforms[parameter.Name]) uniforms[cursor++] = value;
        foreach (var sample in layout.Samples)
        {
            var declared = fixture.Pass.Samples[sample.Name]; int offset = sample.UniformOffset;
            uniforms[offset] = width; uniforms[offset + 1] = height; uniforms[offset + 2] = 1;
            uniforms[offset + 3] = declared.Filter == TextureFilter.Nearest ? 0 : 1;
            uniforms[offset + 4] = declared.Address == TextureAddress.Clamp ? 0 : 1; uniforms[offset + 5] = 4;
        }
        if (ColorShaderAuthoring.UsesView(fixture.Pass.Program))
        {
            int view = layout.UniformFloatCount + layout.Samples.Length * 16;
            uniforms[view + 19] = width; uniforms[view + 23] = height;
        }
        writer.WriteStartArray("uniformValues"); foreach (float value in uniforms) writer.WriteNumberValue(value); writer.WriteEndArray();
        writer.WriteStartArray("inputValues");
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            foreach (float value in new float[] { x + .25f, y + .5f, x + y + .75f, .5f }) writer.WriteNumberValue(value);
        writer.WriteEndArray(); writer.WriteString("sampleValues", "Same Float4 bytes as inputValues; bindings are recorded by layout.");
        writer.WriteStartArray("sampleBindings"); foreach (var sample in layout.Samples) writer.WriteNumberValue(sample.Binding); writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
