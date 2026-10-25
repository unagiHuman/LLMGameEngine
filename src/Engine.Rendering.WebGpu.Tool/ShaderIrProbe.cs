using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

/// <summary>Small public C# declaration of bounded Compute control flow; it performs no device operation.</summary>
public static class WebGpuShaderIrRecipe
{
    public static RenderAuthoringPlan Build(bool invalidNative = false)
    {
        var b = new RenderAuthoringBuilder();
        var output = b.StorageBuffer("fold-output", new(2, 2));
        var g = new ShaderGraphBuilder();
        g.OutlineComputeValidation();
        g.RegisterNative(new("irStep", ShaderValueType.Float4, ShaderSemantic.None,
            [new("value", ShaderValueType.Float4), new("scale", ShaderValueType.Float)],
            invalidNative ? "float4(dot(value,value,value))" : "value*scale", [ShaderStage.Compute], ["float32"]));
        g.OutlineComputeNativeFunctions("irStep");
        var gain = g.Uniform<ShaderFloat>("gain");
        var divisor = g.Uniform<ShaderFloat>("divisor");
        var folded = g.FoldRange(4, g.Constant(Vector4.Zero), (index, accumulated) =>
        {
            var weight = g.Add(index, g.Constant(1f));
            var next = g.Add(accumulated, g.Scale(g.Constant(new Vector4(1, 2, 3, 4)), weight));
            var transformed = g.Call<ShaderFloat4>("irStep", null, ShaderValue.From(next), ShaderValue.From(gain));
            return g.Divide(transformed, g.Scale(g.Constant(Vector4.One), divisor));
        });
        b.Compute("fold", g.Build("commonIrFold", folded), output,
            uniforms: new Dictionary<string, float[]> { ["gain"] = [1], ["divisor"] = [1] });
        return b.Build(b.ToneMap("tone", b.SceneColor));
    }
}

internal static class ShaderIrProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory)
    {
        var checks = new List<(string, bool)>();
        var plan = WebGpuShaderIrRecipe.Build();
        var program = plan.InspectPasses().Single(p => p.Program is not null).Program!;
        var generated = ComputeShaderAuthoring.Generate(program);
        string legacySource = ComputeShaderAuthoring.Wrap(program, generated);
        checks.Add(("shader-ir-common-target-accepts-fold-and-outlined-functions", WebGpuRenderAuthoring.Check(plan).CanExecute
            && program.UsesFoldRanges && program.UsesOutlinedComputeValidation && program.UsesOutlinedComputeNativeFunctions));
        checks.Add(("shader-ir-owned-policy-and-sourcemap-roundtrip", program.IrSchemaVersion == 29
            && ShaderProgram.ParseJson(program.CanonicalJson).IrSha256 == program.IrSha256
            && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).Sha256 == plan.Sha256
            && generated.SourceMap.Length > 0 && legacySource.StartsWith(generated.GeneratedSource + "\n", StringComparison.Ordinal)));
        checks.Add(("shader-ir-generated-bounded-loop-and-outlined-guards", legacySource.Contains("[loop] for (uint _engineFoldIteration", StringComparison.Ordinal)
            && legacySource.Contains("<4u;", StringComparison.Ordinal) && legacySource.Contains("[noinline] float4 irStep(", StringComparison.Ordinal)
            && legacySource.Contains("[noinline] float4 _engineSampleDivide(", StringComparison.Ordinal)
            && legacySource.Contains("_engineSampleInvalid=true", StringComparison.Ordinal) && legacySource.Contains("uint4(0x7fc00000u)", StringComparison.Ordinal)));
        checks.Add(("shader-ir-keeps-unapproved-generator-target-rejected", !ShaderCompiler.Generate(program, new(Backend: "wgsl", Profile: "webgpu-core-v1")).Success));
        checks.Add(("shader-ir-fold-bounds-and-nesting-remain-rejected", Reject(FoldBounds, "SHADER_FOLD_COUNT") && Reject(FoldNesting, "SHADER_FOLD_NESTING")));

        string output = Path.Combine(directory, "shader-ir");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "plan.json"), plan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        File.WriteAllText(Path.Combine(output, "windows-wrapper.slang"), legacySource, new UTF8Encoding(false, true));
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, output);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(receipt.ManifestPath));
        var artifact = manifest.RootElement.GetProperty("passes")[0].GetProperty("artifact");
        var bindings = artifact.GetProperty("bindings").EnumerateArray().ToArray();
        var wgsl = File.ReadAllText(receipt.Shaders.Single().WgslPath);
        checks.Add(("shader-ir-wgsl-loop-and-uniform-dispatch-abi", Regex.IsMatch(wgsl, @"\b(?:loop|for)\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2))
            && bindings.Single(b => b.GetProperty("binding").GetInt32() == 3).GetProperty("kind").GetString() == "uniform-buffer"
            && bindings.Single(b => b.GetProperty("binding").GetInt32() == 3).GetProperty("minBindingSize").GetInt32() == 16
            && artifact.GetProperty("requiredLimits").GetProperty("workgroupX").GetInt32() == 8
            && artifact.GetProperty("requiredLimits").GetProperty("workgroupY").GetInt32() == 8));
        using var shaderManifest = JsonDocument.Parse(File.ReadAllBytes(receipt.Shaders.Single().ManifestPath));
        var sourceMap = shaderManifest.RootElement.GetProperty("sourceMap");
        checks.Add(("shader-ir-emitted-manifest-retains-function-source-map", sourceMap.GetArrayLength() == generated.SourceMap.Length
            && sourceMap.EnumerateArray().Select(e => e.GetProperty("generatedLineStart").GetInt32()).SequenceEqual(generated.SourceMap.Select(e => e.GeneratedLineStart))));
        string accepted = File.ReadAllText(receipt.ManifestPath);
        bool rejected = false;
        try { await WebGpuRenderAuthoring.CookAsync(WebGpuShaderIrRecipe.Build(invalidNative: true), cooker, output); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_COMPILER")
        {
            rejected = true;
            File.WriteAllText(Path.Combine(output, "invalid-native-compiler.txt"), error.Message + "\n", new UTF8Encoding(false, true));
        }
        checks.Add(("shader-ir-invalid-native-candidate-keeps-accepted-manifest", rejected && File.ReadAllText(receipt.ManifestPath) == accepted));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "shader-ir-warm"));
        checks.Add(("shader-ir-accepted-product-reusable-after-failure", warm.Shaders.All(s => s.Telemetry.CacheHit
            && s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        return checks;
    }

    private static bool Reject(Action action, string code)
    {
        try { action(); return false; }
        catch (ShaderBuildException error) when (error.Diagnostic.Code == code) { return true; }
    }
    private static void FoldBounds()
    {
        var g = new ShaderGraphBuilder();
        g.FoldRange(ShaderGraphBuilder.MaximumFoldCount + 1, g.Constant(0f), (_, accumulated) => accumulated);
    }
    private static void FoldNesting()
    {
        var g = new ShaderGraphBuilder();
        g.FoldRange(2, g.Constant(0f), (_, accumulated) => g.FoldRange(2, accumulated, (_, value) => value));
    }
}
