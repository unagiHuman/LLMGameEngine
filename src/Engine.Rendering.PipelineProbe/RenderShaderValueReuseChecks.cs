using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed record ShaderValueFixture(RenderShaderDefinition Definition,
        RenderShaderParameter<ShaderFloat> Clock, RenderShaderParameter<ShaderFloat2> Pair,
        RenderShaderParameter<ShaderFloat3> Triple, RenderShaderParameter<ShaderFloat4> Quad,
        ShaderExpr<ShaderFloat> NonParameter, int Additions);

    // Called by the focused allocation command. No compiler, file, Device, or GPU work.
    private static void RenderShaderValueReuseChecks()
    {
        const string policy = "ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES";
        string? saved = Environment.GetEnvironmentVariable(policy);
        try
        {
            Environment.SetEnvironmentVariable(policy, "1");
            var fixture = ShaderValueData(8, sampled: true);
            var legacy = fixture.Definition;
            Environment.SetEnvironmentVariable(policy, "0");
            var fast = ShaderValueDefinition(fixture.Clock.Owner, legacy);
            Check("shader-values-initial-policy", legacy.ValueUpdateMode == "legacy-declaration"
                && fast.ValueUpdateMode == "validated-values" && ReferenceEquals(legacy.Program, fast.Program),
                "Initial definitions validate the same immutable Program and fix their future update policy.");

            var oldChanged = ShaderValueSequence(legacy, fixture, 3);
            Environment.SetEnvironmentVariable(policy, "1");
            var newChanged = ShaderValueSequence(fast, fixture, 3);
            Check("shader-values-policy-fixed", oldChanged.ValueUpdateMode == "legacy-declaration"
                && newChanged.ValueUpdateMode == "validated-values", "Changing the environment does not change a definition or its derived updates.");
            Check("shader-values-components-exact", ShaderValueBitsEqual(oldChanged.Uniforms, newChanged.Uniforms),
                "Float, float2, float3 and float4 updates preserve all component bits across both policies.");
            Check("shader-values-old-definition-retained", legacy.Uniforms[fixture.Clock.Name][0] == .125f
                && fast.Uniforms[fixture.Clock.Name][0] == .125f && oldChanged.Uniforms[fixture.Clock.Name][0] == 3.25f,
                "Changing a new definition never changes the initial definition's private values.");
            Check("shader-values-program-clock-resources-retained", ReferenceEquals(newChanged.Program, fast.Program)
                && newChanged.Program.CanonicalJson == legacy.Program.CanonicalJson
                && newChanged.Program.IrSha256 == legacy.Program.IrSha256
                && newChanged.HistoryClockUniforms.SequenceEqual(legacy.HistoryClockUniforms)
                && newChanged.Samples.Count == 1
                && ReferenceEquals(newChanged.Samples["sourceData"], legacy.Samples["sourceData"]),
                "A value edit preserves canonical IR, the explicit animation clock, and immutable resource connections.");
            ShaderValueExportIsolation(newChanged, fixture);
            ShaderValueBindingFailures(fast, fixture);
            ShaderValueBindingFailures(legacy, fixture);

            var oldSource = ComputeShaderAuthoring.Generate(oldChanged.Program);
            var newSource = ComputeShaderAuthoring.Generate(newChanged.Program);
            Check("shader-values-cook-identity", oldSource.Success && newSource.Success
                && oldSource.GeneratedSource == newSource.GeneratedSource
                && oldSource.Manifest!.CacheKey == newSource.Manifest!.CacheKey
                && ShaderProgram.ParseJson(newChanged.Program.CanonicalJson).IrSha256 == newChanged.Program.IrSha256,
                "Value changes retain generated source, Cook dependency key and the existing saved IR schema/hash without invoking a compiler.");
            var expected = 3.25f;
            for (int i = 0; i < fixture.Additions; i++) expected += .0009765625f;
            var a = ShaderEvaluator.Evaluate(oldChanged.Program, ShaderValueArguments(oldChanged), (_, _, _) => Vector4.Zero);
            var b = ShaderEvaluator.Evaluate(newChanged.Program, ShaderValueArguments(newChanged), (_, _, _) => Vector4.Zero);
            Check("shader-values-numeric-reference", a == b && a == new Vector4(expected, expected, expected, 1),
                "Both policies produce the same independently accumulated scalar output through the CPU IR reference.");
            ShaderValueColorChecks();
            ShaderValueMaterialChecks();
            ShaderValueAllocationChecks();
        }
        finally { Environment.SetEnvironmentVariable(policy, saved); }
    }

    private static ShaderValueFixture ShaderValueData(int additions, bool sampled)
    {
        var builder = new RenderShaderBuilder(RenderShaderKind.Compute);
        var clock = builder.HistoryClockUniform("animationClock", .125f);
        var pair = builder.Uniform("pairValue", new Vector2(1, 2));
        var triple = builder.Uniform("tripleValue", new Vector3(3, 4, 5));
        var quad = builder.Uniform("quadValue", new Vector4(6, 7, 8, 9));
        var g = builder.Graph; var increment = g.Constant(.0009765625f); var value = clock.Expression;
        for (int i = 0; i < additions; i++) value = g.Add(value, increment);
        var output = g.Compose(g.Broadcast(value), g.Constant(1f));
        if (sampled)
        {
            var resource = builder.Texture("sourceData", new Texture2DAsset(1, 1, [0, 0, 0, 0], TextureColorSpace.Data));
            output = g.Add(output, g.Sample(resource, g.Constant(Vector2.Zero), g.Constant(0f)));
        }
        return new(builder.Build("valueReuseFixture", output), clock, pair, triple, quad, increment, additions);
    }

    private static RenderShaderDefinition ShaderValueDefinition(object owner, RenderShaderDefinition source)
        => new(owner, source.Kind, source.Program, source.Uniforms, source.Samples, source.Lighting,
            source.Cubes, source.Shadows, source.HistoryClockUniforms);

    private static RenderShaderDefinition ShaderValueSequence(RenderShaderDefinition initial, ShaderValueFixture fixture, int index)
        => initial.WithParameter(fixture.Clock, index + .25f)
            .WithParameter(fixture.Pair, new Vector2(index + .5f, -index))
            .WithParameter(fixture.Triple, new Vector3(index + .75f, index, -index))
            .WithParameter(fixture.Quad, new Vector4(index, index + 1, index + 2, -index));

    private static Dictionary<string, Vector4> ShaderValueArguments(RenderShaderDefinition definition)
        => definition.Uniforms.ToDictionary(p => p.Key, p => new Vector4(p.Value[0],
            p.Value.Length > 1 ? p.Value[1] : 0, p.Value.Length > 2 ? p.Value[2] : 0,
            p.Value.Length > 3 ? p.Value[3] : 0), StringComparer.Ordinal);

    private static bool ShaderValueBitsEqual(IReadOnlyDictionary<string, float[]> a, IReadOnlyDictionary<string, float[]> b)
        => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var other)
            && p.Value.Length == other.Length && p.Value.Select(BitConverter.SingleToInt32Bits)
                .SequenceEqual(other.Select(BitConverter.SingleToInt32Bits)));

    private static void ShaderValueExportIsolation(RenderShaderDefinition definition, ShaderValueFixture fixture)
    {
        var values = definition.Uniforms; var before = values[fixture.Clock.Name][0];
        values[fixture.Clock.Name][0] = 999;
        ((IDictionary<string, float[]>)values).Clear();
        var samples = definition.Samples; ((IDictionary<string, ColorSampleBinding>)samples).Clear();
        var nodes = definition.Program.Nodes; var constant = nodes.First(n => n.Values.Length > 0); constant.Values[0] = 999;
        var clocks = definition.HistoryClockUniforms;
        Check("shader-values-public-export-isolation", definition.Uniforms[fixture.Clock.Name][0] == before
            && definition.Samples.Count == 1 && definition.HistoryClockUniforms.SequenceEqual([fixture.Clock.Name])
            && !ReferenceEquals(clocks, definition.HistoryClockUniforms)
            && definition.Program.Nodes.First(n => n.Id == constant.Id).Values[0] != 999,
            "Mutating exported dictionaries, values and node arrays cannot reach shared private declaration storage.");
    }

    private static void ShaderValueReject(string name, string code, Action action)
    {
        try { action(); }
        catch (RenderContractException error) when (error.Code == code) { Check(name, true, code); return; }
        throw new RenderContractException("VERIFY_" + name);
    }

    private static void ShaderValueBindingFailures(RenderShaderDefinition definition, ShaderValueFixture fixture)
    {
        string prefix = "shader-values-" + definition.ValueUpdateMode;
        var accepted = definition.Uniforms;
        var foreign = new RenderShaderBuilder(RenderShaderKind.Compute).Uniform(fixture.Clock.Name, 0f);
        ShaderValueReject(prefix + "-foreign-owner", "AUTHORING_PARAMETER_OWNER", () => definition.WithParameter(foreign, 1f));
        ShaderValueReject(prefix + "-null-handle", "AUTHORING_PARAMETER_OWNER", () => definition.WithParameter((RenderShaderParameter<ShaderFloat>)null!, 1f));
        var renamed = new RenderShaderParameter<ShaderFloat>(fixture.Clock.Owner, "renamedClock", fixture.Clock.Expression);
        ShaderValueReject(prefix + "-wrong-name", "AUTHORING_PARAMETER_BINDING", () => definition.WithParameter(renamed, 1f));
        var constant = new RenderShaderParameter<ShaderFloat>(fixture.Clock.Owner, fixture.Clock.Name, fixture.NonParameter);
        ShaderValueReject(prefix + "-nonuniform-node", "AUTHORING_PARAMETER_BINDING", () => definition.WithParameter(constant, 1f));
        var typed = new RenderShaderParameter<ShaderFloat2>(fixture.Clock.Owner, fixture.Clock.Name, default);
        ShaderValueReject(prefix + "-wrong-type-width", "AUTHORING_PARAMETER_BINDING", () => definition.WithParameter(typed, Vector2.One));
        var otherGraph = new ShaderGraphBuilder(); ShaderExpr<ShaderFloat> outside = default;
        for (int i = 0; i <= definition.Program.Nodes.Length; i++) outside = otherGraph.Constant(0f);
        var missing = new RenderShaderParameter<ShaderFloat>(fixture.Clock.Owner, fixture.Clock.Name, outside);
        ShaderValueReject(prefix + "-missing-node", "AUTHORING_PARAMETER_BINDING", () => definition.WithParameter(missing, 1f));
        ShaderValueReject(prefix + "-nonfinite", "AUTHORING_PARAMETER_NONFINITE", () => definition.WithParameter(fixture.Quad, new Vector4(1, 2, float.PositiveInfinity, 4)));
        Check(prefix + "-failures-retain-values", ShaderValueBitsEqual(accepted, definition.Uniforms),
            "Foreign, malformed, missing and nonfinite handles preserve every accepted Uniform bit.");
    }

    private static void ShaderValueMaterialChecks()
    {
        var builder = new RenderShaderBuilder(RenderShaderKind.Material);
        var gain = builder.Uniform("surfaceGain", .2f); var g = builder.Graph;
        var surface = builder.MaterialSurface();
        var emission = g.Scale(g.Constant(new Vector3(1, .5f, .25f), ShaderSemantic.LinearColor), gain.Expression);
        Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES", "1");
        var legacy = builder.BuildSurface("valueSurface", surface with { Emission = emission });
        Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES", "0");
        var fast = ShaderValueDefinition(gain.Owner, legacy);
        var oldChanged = legacy.WithParameter(gain, .6f); var newChanged = fast.WithParameter(gain, .6f);
        var oldBinding = oldChanged.MaterialBinding("valueMaterial"); var newBinding = newChanged.MaterialBinding("valueMaterial");
        var args = ShaderValueArguments(newChanged);
        args["sampled"] = Vector4.One; args["factor"] = Vector4.One; args["metallic"] = Vector4.Zero;
        args["roughness"] = new(.5f, 0, 0, 0); args["worldNormal"] = new(0, 0, 1, 0);
        var actual = ShaderEvaluator.EvaluateSurface(newChanged.Program, args);
        var control = ShaderEvaluator.EvaluateSurface(oldChanged.Program, args);
        Check("shader-values-material-equivalent", ReferenceEquals(oldChanged.Program, newChanged.Program)
            && oldBinding.ContentSha256 == newBinding.ContentSha256
            && oldBinding.StaticContentSha256 == newBinding.StaticContentSha256
            && actual == control && actual.Emission == new Vector3(.6f, .3f, .15f)
            && legacy.Uniforms[gain.Name][0] == .2f && fast.Uniforms[gain.Name][0] == .2f,
            "Material custom Uniforms preserve surface values, binding hashes, and old definitions.");
        float negativeZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        var minus = fast.WithParameter(gain, negativeZero); var plus = fast.WithParameter(gain, 0f);
        Check("shader-values-signed-zero-preserved", BitConverter.SingleToInt32Bits(minus.Uniforms[gain.Name][0]) == unchecked((int)0x80000000)
            && minus.MaterialBinding("valueMaterial").ContentSha256 != plus.MaterialBinding("valueMaterial").ContentSha256
            && minus.MaterialBinding("valueMaterial").ContentSha256 == legacy.WithParameter(gain, negativeZero).MaterialBinding("valueMaterial").ContentSha256,
            "Finite signed zero retains its bits and value-dependent binding identity in both paths.");
        ShaderValueReject("shader-values-lighting-full-validation", "MATERIAL_LIGHTING_BINDING", () => newChanged.WithLighting(new RenderLighting()));

        var litBuilder = new RenderShaderBuilder(RenderShaderKind.Material); var litGain = litBuilder.Uniform("litGain", 1f);
        litBuilder.SetLighting(new RenderLighting());
        var lit = litBuilder.BuildSurface("litValueSurface", MaterialLighting.Lit(litBuilder.Graph, litBuilder.MaterialSurface()));
        Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES", "1");
        var reLit = lit.WithLighting(new RenderLighting());
        var legacyLit = ShaderValueDefinition(litGain.Owner, lit);
        Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES", "0");
        var reLegacyLit = legacyLit.WithLighting(new RenderLighting());
        Check("shader-values-lighting-policy-fixed", reLit.ValueUpdateMode == "validated-values"
            && reLit.WithParameter(litGain, .5f).ValueUpdateMode == "validated-values"
            && reLegacyLit.ValueUpdateMode == "legacy-declaration"
            && reLegacyLit.WithParameter(litGain, .5f).ValueUpdateMode == "legacy-declaration",
            "A fully validated Lighting edit inherits the initial value-update policy in both directions.");
        ShaderValueReject("shader-values-lighting-shadow-validation", "MATERIAL_SHADOW_REQUIRED", () => lit.WithLighting(
            new RenderLighting([RenderLight.Directional("unboundSun", Vector3.UnitY, Vector3.One, 1f, castShadow: true)])));
    }

    private static void ShaderValueColorChecks()
    {
        var builder = new RenderShaderBuilder(RenderShaderKind.Color); var gain = builder.Uniform("colorGain", 1f);
        var g = builder.Graph;
        var output = g.Compose(g.Scale(g.Constant(new Vector3(1, .5f, .25f), ShaderSemantic.LinearColor), gain.Expression), g.Constant(1f));
        Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES", "1");
        var legacy = builder.Build("valueColor", output);
        Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES", "0");
        var fast = ShaderValueDefinition(gain.Owner, legacy);
        var a = legacy.WithParameter(gain, .5f); var b = fast.WithParameter(gain, .5f);
        Check("shader-values-color-equivalent", ReferenceEquals(a.Program, b.Program)
            && a.Program.OutputSemantic == ShaderSemantic.LinearColor && ShaderValueBitsEqual(a.Uniforms, b.Uniforms)
            && ShaderEvaluator.Evaluate(a.Program, ShaderValueArguments(a)) == new Vector4(.5f, .25f, .125f, 1f)
            && ShaderEvaluator.Evaluate(b.Program, ShaderValueArguments(b)) == new Vector4(.5f, .25f, .125f, 1f),
            "Color intent retains its linear color contract and the same numerical result across both update policies.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (RenderShaderDefinition Last, long Bytes) ShaderValueMeasure(RenderShaderDefinition initial, ShaderValueFixture fixture, int count)
    {
        long before = GC.GetAllocatedBytesForCurrentThread(); var last = initial;
        for (int i = 0; i < count; i++) last = ShaderValueSequence(last, fixture, i);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(last); return (last, bytes);
    }

    private static void ShaderValueAllocationChecks()
    {
        Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES", "1");
        var fixture = ShaderValueData(1024, sampled: false); var legacy = fixture.Definition;
        Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES", "0");
        var fast = ShaderValueDefinition(fixture.Clock.Owner, legacy);
        _ = ShaderValueMeasure(legacy, fixture, 16); _ = ShaderValueMeasure(fast, fixture, 16);
        const int sequences = 96;
        var oldMeasured = ShaderValueMeasure(legacy, fixture, sequences);
        var newMeasured = ShaderValueMeasure(fast, fixture, sequences);
        Check("shader-values-large-graph-identical", ShaderValueBitsEqual(oldMeasured.Last.Uniforms, newMeasured.Last.Uniforms)
            && ReferenceEquals(oldMeasured.Last.Program, newMeasured.Last.Program)
            && ShaderEvaluator.Evaluate(oldMeasured.Last.Program, ShaderValueArguments(oldMeasured.Last))
                == ShaderEvaluator.Evaluate(newMeasured.Last.Program, ShaderValueArguments(newMeasured.Last)),
            "Large-graph value sequences preserve exact final Uniforms, IR identity and numerical result.");
        Check("shader-values-allocation-reduced", newMeasured.Bytes > 0 && newMeasured.Bytes < oldMeasured.Bytes / 4,
            JsonSerializer.Serialize(new ShaderValueAllocationObservation(
                "Current-thread managed allocation of warmed WithParameter loops only; no compiler, GPU, Export, JSON or timing in the measured loops. Not total process allocation or FPS.",
                fixture.Definition.Program.Nodes.Length, sequences, sequences * 4, 16 * 4,
                oldMeasured.Bytes, newMeasured.Bytes), ShaderValueReuseJson.Default.ShaderValueAllocationObservation));
    }
}

internal sealed record ShaderValueAllocationObservation(string Scope, int Nodes, int Sequences, int Updates,
    int WarmupUpdates, long LegacyBytes, long ValidatedValueBytes);
[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase)]
[System.Text.Json.Serialization.JsonSerializable(typeof(ShaderValueAllocationObservation))]
internal sealed partial class ShaderValueReuseJson : System.Text.Json.Serialization.JsonSerializerContext;
