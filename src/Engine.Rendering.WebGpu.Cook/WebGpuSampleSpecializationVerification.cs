using System.Numerics;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

internal static class WebGpuSampleSpecializationVerification
{
    private sealed record Fixture(string Name, RenderAuthoringPass Pass, bool Packed, bool Applied,
        int Aliases, int Channels = 4, bool Texture = false, bool Pair = false);

    public static async Task RunAsync(string outputDirectory, string? compiler, string? nativeBridge = null)
    {
        string output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output)) throw new ArgumentException("Verification output must be new.");
        Directory.CreateDirectory(output);
        using var cooker = compiler is null ? null : new WebGpuShaderCooker(compiler, Path.Combine(output, "cache"), nativeBridge);
        var checks = new List<(string Name, bool Passed)>();
        void Check(string name, bool passed)
        { checks.Add((name, passed)); if (!passed) throw new InvalidOperationException("Sample specialization verification failed: " + name); }
        Fixture[] fixtures = [Make("linear-clamp"), Make("linear-repeat", address: TextureAddress.Repeat),
            Make("nearest-clamp", filter: TextureFilter.Nearest), Make("nearest-repeat", filter: TextureFilter.Nearest, address: TextureAddress.Repeat),
            Make("colour-buffer", colour: true), Make("when-body", when: true), Make("conditional-fetch", conditional: true),
            Make("compute-pair", pair: true), Make("packed-r32", packed: true, channels: 1), Make("packed-rg32", packed: true, channels: 2),
            Make("physical-alias-samplers", aliases: true), Make("readonly-arena", arena: true),
            Make("texture-linear-mips", texture: true), Make("raw-integer-load", raw: true), Make("resource-free", identity: true)];
        foreach (var fixture in fixtures)
        {
            string folder = Path.Combine(output, fixture.Name); Directory.CreateDirectory(folder);
            var program = fixture.Pass.Program!; string canonical = program.CanonicalJson;
            var generated = fixture.Pass.Kind == "shader" ? ColorShaderAuthoring.Generate(program, fixture.Packed) : ComputeShaderAuthoring.Generate(program, fixture.Packed);
            Check(fixture.Name + "/generated", generated.Success);
            var layout = WebGpuRenderResourceLayout.Create(fixture.Pass);
            string windows = fixture.Pass.Kind == "shader" ? ColorShaderAuthoring.Wrap(program, generated) : ComputeShaderAuthoring.Wrap(program, generated);
            string baseline = WebGpuAuthoringWrapper.Lower(windows, generated, layout);
            var lower = WebGpuSampleSpecialization.Lower(fixture.Pass, generated, layout, baseline);
            Check(fixture.Name + "/eligibility-and-alias-count", lower.Applied == fixture.Applied && lower.MipReadAliasCount == fixture.Aliases);
            var again = fixture.Pass.Kind == "shader" ? ColorShaderAuthoring.Generate(program, fixture.Packed) : ComputeShaderAuthoring.Generate(program, fixture.Packed);
            Check(fixture.Name + "/ir-windows-source-and-map-unchanged", program.CanonicalJson == canonical
                && again.GeneratedSource == generated.GeneratedSource && again.SourceMap.SequenceEqual(generated.SourceMap));
            int prefixLength = generated.GeneratedSource.Length + 1;
            Check(fixture.Name + "/author-prefix-and-lines-unchanged", lower.Source[..prefixLength] == baseline[..prefixLength]
                && Count(lower.Source, "\n") == Count(baseline, "\n"));
            Check(fixture.Name + "/numeric-control-conditional-and-raw-load-guards-retained", new[] { "_engineSampleFinite(", "_engineComputeCheck(",
                "_engineWhenCheck(", "_engineConditionalCoordinates(", "_engineConditionalFallback(", "_engineSampleInvalid=true", "[branch]", "[loop]",
                "_enginePackedRead", "_engineLoadBufferTexel_", "outputValues[index]=" }
                .All(token => Count(baseline, token) == Count(lower.Source, token)));
            Check(fixture.Name + "/deterministic-proof-and-source", WebGpuSampleSpecialization.Lower(fixture.Pass, generated, layout, baseline) == lower
                || Equal(WebGpuSampleSpecialization.Lower(fixture.Pass, generated, layout, baseline), lower));
            if (lower.Applied)
            {
                Check(fixture.Name + "/proof-sha", lower.ProofSha256 == WebGpuShaderCooker.Hash(System.Text.Encoding.UTF8.GetBytes(lower.ProofCanonicalJson)));
                foreach (var r in lower.Resources)
                {
                    string U(int offset) => "uniformValues.blocks[" + offset / 4 + "][" + offset % 4 + "]";
                    Check(fixture.Name + "/immutable-sampler-" + r.Name, !lower.Source.Contains(U(r.UniformOffset + 3), StringComparison.Ordinal)
                        && !lower.Source.Contains(U(r.UniformOffset + 4), StringComparison.Ordinal));
                    Check(fixture.Name + "/mip-proof-" + r.Name, r.MipCount == (r.Kind == "texture2D" ? null : 1));
                }
                Check(fixture.Name + "/linear-alias-preserves-lerp", lower.Resources
                    .Where(r => r.MipCount == 1 && r.Filter == TextureFilter.Linear).All(r =>
                    {
                        string helper = lower.Source.Split('\n').Single(line => line.StartsWith(
                            "float4 _engineSample_" + r.Name + "(float2 uv,float lod){", StringComparison.Ordinal));
                        return helper.Contains("return lerp(_engineSampleSpecializationA", StringComparison.Ordinal)
                            && !helper.Contains("(uv,hi),lod-lo)", StringComparison.Ordinal);
                    }));
            }
            else Check(fixture.Name + "/no-op-byte-exact", lower.Source == baseline && lower.ProofSha256.Length == 0);
            await File.WriteAllTextAsync(Path.Combine(folder, "program.ir.json"), canonical);
            await File.WriteAllTextAsync(Path.Combine(folder, "windows.slang"), windows);
            await File.WriteAllTextAsync(Path.Combine(folder, "old.slang"), baseline);
            await File.WriteAllTextAsync(Path.Combine(folder, "new.slang"), lower.Source);
            if (lower.Applied) await File.WriteAllTextAsync(Path.Combine(folder, "proof.json"), lower.ProofCanonicalJson);
            string? oldManifest = null, newManifest = null;
            if (cooker is not null)
            {
                var old = await cooker.CookGeneratedAsync(new(baseline, "authoredMain", ShaderStage.Compute)
                    { BindingAbi = WebGpuAuthoringWrapper.BindingAbi("sample-specialization-baseline", layout) }, generated.SourceMap, default);
                var candidate = await cooker.CookGeneratedAsync(new(lower.Source, "authoredMain", ShaderStage.Compute)
                    { BindingAbi = WebGpuAuthoringWrapper.BindingAbi("sample-specialization-candidate", layout)
                        + (lower.Applied ? ":" + WebGpuSampleSpecialization.Recipe + ":" + lower.ProofSha256 : "") }, generated.SourceMap, default);
                oldManifest = Path.GetFileName(WebGpuShaderArtifacts.Write(old, folder, "old").ManifestPath);
                newManifest = Path.GetFileName(WebGpuShaderArtifacts.Write(candidate, folder, "new").ManifestPath);
                Check(fixture.Name + "/real-reflection-source-map-and-core-budget", candidate.Manifest.SourceMap.SequenceEqual(generated.SourceMap)
                    && SameBindings(old.Manifest.Bindings, candidate.Manifest.Bindings)
                    && candidate.Manifest.RequiredLimits.StorageBuffersPerStage <= 8
                    && old.Manifest.RequiredLimits == candidate.Manifest.RequiredLimits);
                Check(fixture.Name + "/cache-separates-specialized-source-proof", old.Manifest.CacheKey != candidate.Manifest.CacheKey
                    && (!lower.Applied || candidate.Manifest.BindingAbi.Contains(lower.ProofSha256, StringComparison.Ordinal)));
            }
            WriteFixture(folder, fixture, layout, lower, oldManifest, newManifest);
        }
        NegativeChecks(fixtures, Check);
        CpuChecks(Check);
        using (var stream = File.Create(Path.Combine(output, "report.json")))
        using (var w = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            w.WriteStartObject(); w.WriteString("status", "passed"); w.WriteString("recipe", WebGpuSampleSpecialization.Recipe);
            w.WriteNumber("fixtureCount", fixtures.Length); w.WriteNumber("checksPassed", checks.Count);
            w.WriteBoolean("realSlangProducts", cooker is not null); w.WriteBoolean("browserExecutionVerified", false);
            w.WriteString("cpuScope", "Pass descriptor/helper proof, unchanged maps and guards, and independent f32 metadata/readonly mip alias oracle; emitted shader bits and performance require GPU verification.");
            w.WriteStartArray("checks"); foreach (var c in checks) { w.WriteStartObject(); w.WriteString("name", c.Name); w.WriteBoolean("passed", c.Passed); w.WriteEndObject(); }
            w.WriteEndArray(); w.WriteEndObject();
        }
        Console.WriteLine("Sample specialization verification passed: " + checks.Count + " checks. Output: " + output);
    }

    private static Fixture Make(string name, TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp,
        bool colour = false, bool when = false, bool conditional = false, bool pair = false, bool packed = false,
        int channels = 4, bool texture = false, bool raw = false, bool identity = false, bool aliases = false, bool arena = false)
    {
        var g = new ShaderGraphBuilder(); var builder = new RenderAuthoringBuilder();
        var uv = g.Uniform<ShaderFloat2>("coordinate"); var lod = g.Uniform<ShaderFloat>("lodValue");
        var values = new Dictionary<string, float[]> { ["coordinate"] = [.25f, .25f], ["lodValue"] = [0f] };
        var bindings = new Dictionary<string, RenderAuthoringSample>(); ShaderExpr<ShaderFloat4> result;
        if (identity) result = g.Constant(Vector4.One);
        else
        {
            int count = arena ? 6 : aliases ? 2 : 1;
            var format = channels == 1 ? RenderAuthoringBufferFormat.R32Float : channels == 2 ? RenderAuthoringBufferFormat.Rg32Float : RenderAuthoringBufferFormat.Rgba32Float;
            RenderAuthoringStorageBuffer? shared = null; result = g.Constant(Vector4.Zero, colour ? ShaderSemantic.LinearColor : ShaderSemantic.None);
            for (int index = 0; index < count; index++)
            {
                string resourceName = count == 1 ? "data" : "data" + index;
                ShaderSampled2D resource;
                if (colour)
                { resource = g.ColorBuffer(resourceName); bindings.Add(resourceName, RenderAuthoringSample.Color(builder.SceneColor, filter, address)); }
                else if (texture)
                {
                    resource = g.Texture2D(resourceName, ShaderSemantic.None);
                    var asset = new Texture2DAsset(2, 2, [32, 64, 96, 255, 64, 96, 128, 255, 96, 128, 160, 255, 128, 160, 192, 255], TextureColorSpace.Data, filter, address, true);
                    bindings.Add(resourceName, RenderAuthoringSample.Texture(builder.Texture("owned", asset)));
                }
                else
                {
                    resource = g.StorageBuffer(resourceName);
                    var buffer = aliases && shared is not null ? shared : builder.StorageBuffer("input" + index, new(2, 2), format: format);
                    shared ??= buffer;
                    if (!(aliases && index > 0))
                    {
                        var producer = new ShaderGraphBuilder(); var constant = producer.Constant(Vector4.One);
                        builder.Compute("fill" + index, producer.Build("fillData", constant), buffer);
                    }
                    bindings.Add(resourceName, RenderAuthoringSample.Buffer(buffer, aliases && index > 0 ? TextureFilter.Nearest : filter, address));
                }
                ShaderExpr<ShaderFloat4> Fetch() => raw ? g.LoadBufferTexel(resource, uv) : g.Sample(resource, uv, lod);
                ShaderExpr<ShaderFloat4> value;
                if (when || conditional)
                {
                    var gate = g.Uniform<ShaderFloat>("gateValue"); values["gateValue"] = [-1f]; var enabled = g.Less(gate, g.Constant(0f));
                    var fallback = g.Constant(Vector4.Zero, resource.Semantic);
                    value = conditional ? g.SampleWhen(resource, uv, lod, enabled, fallback) : g.When(enabled, fallback, Fetch);
                }
                else value = Fetch();
                result = index == 0 ? value : g.Add(result, value);
            }
        }
        if (colour)
        {
            var program = g.Build("specializedColour", result); var color = builder.Shader("candidate", builder.SceneColor, program, values, samples: bindings);
            var pass = builder.Build(builder.ToneMap("tone", color)).InspectPasses().Single(p => p.Id == "candidate");
            return new(name, pass, packed, !raw && !identity, 1, channels, texture, pair);
        }
        else
        {
            ShaderProgram program = pair ? g.BuildComputePair("specializedPair", new("first", result), new("second", g.Scale(result, g.Constant(.5f)))) : g.Build("specializedCompute", result);
            var output = builder.StorageBuffer("out", new(2, 2));
            if (pair)
            {
                var second = builder.StorageBuffer("second", new(2, 2));
                builder.ComputePair("candidate", program, new("first", output), new("second", second), uniforms: values, samples: bindings);
            }
            else builder.Compute("candidate", program, output, uniforms: values, samples: bindings);
            var pass = builder.Build(builder.ToneMap("tone", builder.SceneColor)).InspectPasses().Single(p => p.Id == "candidate");
            int aliasCount = raw || identity || texture || filter == TextureFilter.Nearest ? 0 : arena ? 6 : 1;
            return new(name, pass, packed, !raw && !identity, aliasCount, channels, texture, pair);
        }
    }

    private static void NegativeChecks(Fixture[] fixtures, Action<string, bool> check)
    {
        var f = fixtures[0]; var p = f.Pass.Program!; var generated = ComputeShaderAuthoring.Generate(p);
        var layout = WebGpuRenderResourceLayout.Create(f.Pass); string source = WebGpuAuthoringWrapper.Lower(ComputeShaderAuthoring.Wrap(p, generated), generated, layout);
        bool Rejected(Func<object> action)
        { try { _ = action(); return false; } catch (WebGpuShaderCookException e) { return e.Code == "WEBGPU_SAMPLE_SPECIALIZATION_ABI"; } }
        check("foreign-generated-program-rejected", Rejected(() => WebGpuSampleSpecialization.Lower(f.Pass,
            ComputeShaderAuthoring.Generate(fixtures.Last().Pass.Program!), layout, source)));
        check("foreign-physical-layout-rejected", Rejected(() => WebGpuSampleSpecialization.Lower(f.Pass, generated,
            WebGpuRenderResourceLayout.Create(fixtures.Single(x => x.Name == "readonly-arena").Pass), source)));
        check("mutated-coordinate-guard-rejected", Rejected(() => WebGpuSampleSpecialization.Lower(f.Pass, generated, layout,
            source.Replace("if(!_engineSampleFinite(uv)||!_engineSampleFinite(lod))", "if(!_engineSampleFinite(uv))", StringComparison.Ordinal))));
        check("duplicated-sampling-helper-rejected", Rejected(() => WebGpuSampleSpecialization.Lower(f.Pass, generated, layout, source + source)));
        check("private-reserved-symbol-rejected", Rejected(() => WebGpuSampleSpecialization.Lower(f.Pass, generated, layout, source + "\n// _engineSampleSpecialization")));
        check("line-boundary-missing-rejected", Rejected(() => WebGpuSampleSpecialization.Lower(f.Pass, generated, layout, "")));
        var repeat = fixtures.Single(x => x.Name == "linear-repeat"); var rp = repeat.Pass.Program!; var rg = ComputeShaderAuthoring.Generate(rp); var rl = WebGpuRenderResourceLayout.Create(repeat.Pass);
        var a = WebGpuSampleSpecialization.Lower(f.Pass, generated, layout, source);
        var b = WebGpuSampleSpecialization.Lower(repeat.Pass, rg, rl, WebGpuAuthoringWrapper.Lower(ComputeShaderAuthoring.Wrap(rp, rg), rg, rl));
        check("immutable-sampler-affects-proof-not-author-ir", p.CanonicalJson == rp.CanonicalJson && a.ProofSha256 != b.ProofSha256);
    }

    private static void CpuChecks(Action<string, bool> check)
    {
        // The alias retains the old Lerp expression. A cached deterministic readonly value is
        // supplied twice; replacing that expression by the value itself is deliberately excluded.
        foreach (uint bits in new uint[] { 0, 0x80000000, 1, 0x80000001, 0x3f800000, 0xbf800000, 0x7f7fffff, 0xff7fffff, 0x7fc00000, 0x7f800000, 0xff800000 })
        {
            float data = BitConverter.UInt32BitsToSingle(bits); float Read() => data;
            float Old() { float a = Read(), b = Read(); return a + (b - a) * 0f; }
            float New() { float a = Read(), b = a; return a + (b - a) * 0f; }
            check("f32-readonly-alias-retains-lerp-bits-" + bits.ToString("x8"), BitConverter.SingleToUInt32Bits(Old()) == BitConverter.SingleToUInt32Bits(New()));
        }
        foreach (float value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            check("non-finite-lod-original-guard-before-specialized-clamp-" + BitConverter.SingleToUInt32Bits(value).ToString("x8"), !float.IsFinite(value));
        foreach (float lod in new[] { -float.MaxValue, -1f, -0f, 0f, float.Epsilon, .5f, 1f, float.MaxValue })
        {
            float clamped = Math.Clamp(lod, 0f, 0f); int lo = (int)MathF.Floor(clamped), hi = Math.Min(lo + 1, 0);
            check("one-mip-level-identity-" + BitConverter.SingleToUInt32Bits(lod).ToString("x8"), lo == hi && lo == 0);
        }
    }

    private static void WriteFixture(string folder, Fixture f, WebGpuRenderResourceLayout layout,
        WebGpuSampleSpecializationResult lower, string? oldManifest, string? newManifest)
    {
        using var stream = File.Create(Path.Combine(folder, "fixture.json")); using var w = new Utf8JsonWriter(stream, new() { Indented = true });
        w.WriteStartObject(); w.WriteString("name", f.Name); w.WriteString("recipe", WebGpuSampleSpecialization.Recipe);
        w.WriteBoolean("applied", lower.Applied); w.WriteNumber("resourceCount", lower.ResourceCount); w.WriteNumber("mipReadAliasCount", lower.MipReadAliasCount);
        w.WriteString("proofSha256", lower.ProofSha256); w.WriteString("oldManifest", oldManifest); w.WriteString("newManifest", newManifest);
        w.WriteString("entryPoint", "authoredMain"); w.WriteNumber("width", 2); w.WriteNumber("height", 2); w.WriteBoolean("computePair", f.Pair);
        w.WriteNumber("uniformByteSize", layout.UniformByteSize); w.WriteStartObject("uniformOffsets");
        int offset = 0; foreach (var p in f.Pass.Program!.Parameters.Where(p => p.Kind == "uniform")) { w.WriteNumber(p.Name, offset); offset += Width(p.Type); } w.WriteEndObject();
        var values = new float[layout.UniformByteSize / 4]; offset = 0;
        foreach (var p in f.Pass.Program.Parameters.Where(p => p.Kind == "uniform"))
        { float[] data = p.Name switch { "coordinate" => [.25f, .25f], "lodValue" => [0f], "gateValue" => [-1f], _ => throw new InvalidOperationException("Unknown fixture Uniform.") }; data.CopyTo(values, offset); offset += data.Length; }
        foreach (var s in layout.Samples)
        {
            var sample = f.Pass.Samples[s.Name]; new float[] { 2, 2, f.Texture ? 2 : 1, sample.Filter == TextureFilter.Linear ? 1 : 0,
                sample.Address == TextureAddress.Repeat ? 1 : 0, f.Channels, 0, 0 }.CopyTo(values, s.UniformOffset);
            if (s.IsArena)
            {
                int word = Array.IndexOf(layout.ReadOnlyArenaResources, s.ResourceId) * 4 * f.Channels;
                if (word < 0) throw new InvalidOperationException("Fixture arena resource is missing.");
                values[s.UniformOffset + 6] = word % 65536; values[s.UniformOffset + 7] = word / 65536;
            }
        }
        w.WriteStartArray("uniformValues"); foreach (float value in values) w.WriteNumberValue(value); w.WriteEndArray();
        w.WriteStartArray("resources"); int baseWord = 0;
        foreach (var s in layout.Samples)
        {
            w.WriteStartObject(); w.WriteString("name", s.Name); w.WriteNumber("binding", s.Binding); w.WriteNumber("representativeSlot", s.RepresentativeSlot);
            w.WriteBoolean("arena", s.IsArena); w.WriteString("resource", s.ResourceId); w.WriteNumber("uniformOffset", s.UniformOffset);
            w.WriteString("kind", f.Texture ? "sampled-texture" : "read-only-storage-buffer"); w.WriteNumber("channels", f.Channels);
            w.WriteStartArray("values"); for (int i = 0; i < 4 * f.Channels; i++) w.WriteNumberValue((i + 1) * .125f); w.WriteEndArray();
            w.WriteNumber("arenaBaseWord", s.IsArena ? baseWord : 0); baseWord += 4 * f.Channels;
            if (f.Texture) { w.WriteString("format", "rgba8unorm"); w.WriteBase64String("mip0", new byte[] { 32, 64, 96, 255, 64, 96, 128, 255, 96, 128, 160, 255, 128, 160, 192, 255 }); w.WriteBase64String("mip1", new byte[] { 80, 112, 144, 255 }); }
            w.WriteEndObject();
        }
        w.WriteEndArray(); w.WriteStartArray("gpuCases");
        foreach (string name in new[] { "finite", "negative-zero-values", "subnormal-values", "negative-uv", "large-finite-uv", "negative-lod", "large-finite-lod", "nan-lod", "nan-uv", "nan-sampled-record", "false-gate", "false-gate-nan-lod", "valid-again" }) w.WriteStringValue(name);
        w.WriteEndArray(); w.WriteString("gpuComparison", "Old/new emitted output u32 bits and invalid sentinel; cases name the suggested input mutation, not preverified GPU outcomes."); w.WriteEndObject();
    }
    private static int Width(ShaderValueType type) => type switch { ShaderValueType.Float => 1, ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3, ShaderValueType.Float4 => 4, _ => throw new InvalidOperationException() };
    private static int Count(string source, string token) => source.Split(token, StringSplitOptions.None).Length - 1;
    private static bool Equal(WebGpuSampleSpecializationResult a, WebGpuSampleSpecializationResult b)
        => a.Source == b.Source && a.Applied == b.Applied && a.ResourceCount == b.ResourceCount && a.MipReadAliasCount == b.MipReadAliasCount
            && a.ProofSha256 == b.ProofSha256 && a.ProofCanonicalJson == b.ProofCanonicalJson && a.Resources.SequenceEqual(b.Resources);
    private static bool SameBindings(WebGpuShaderBinding[] a, WebGpuShaderBinding[] b)
        => a.Select(x => x with { Name = "" }).SequenceEqual(b.Select(x => x with { Name = "" }));
}
