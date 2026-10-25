using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.WebGpu.Cook;

/// <summary>Ordinary C# authoring of the common encoded-color FXAA pass.</summary>
public static class WebGpuFxaaRecipe
{
    public static RenderAuthoringPlan Build()
    {
        var b = new RenderAuthoringBuilder();
        return b.Build(b.Fxaa("fxaa", b.ToneMap("tone", b.SceneColor)));
    }
}

internal static class PostProbe
{
    public static async Task<IEnumerable<(string, bool)>> Run(WebGpuShaderCooker cooker, string directory, WebGpuPostShaderSources sources)
    {
        var checks = new List<(string, bool)>();
        var plan = WebGpuFxaaRecipe.Build();
        checks.Add(("post-fxaa-common-target-and-roundtrip", WebGpuRenderAuthoring.Check(plan).CanExecute
            && RenderAuthoringPlanJson.Parse(plan.CanonicalJson).Sha256 == plan.Sha256
            && plan.InspectPasses().Last().OutputSpace == ShaderSemantic.SrgbColor));
        var budget = WebGpuRenderAuthoring.Check(plan).StorageBufferBudgets.Single(p => p.PassId == "fxaa");
        checks.Add(("post-fxaa-static-budget-counts-two-storage-bindings", budget.DeclaredBindings == 2 && budget.WrapperBindings == 2 && budget.Stage == "compute" && budget.Limit == 8));
        var b = new RenderAuthoringBuilder();
        bool linearRejected = false;
        try { b.Fxaa("wrong-space", b.SceneColor); }
        catch (RenderContractException error) when (error.Code == "AUTHORING_COLOR_SPACE") { linearRejected = true; }
        checks.Add(("post-fxaa-still-rejects-linear-input", linearRejected));
        var bloom = new RenderAuthoringBuilder();
        checks.Add(("post-fxaa-does-not-enable-bloom", !WebGpuRenderAuthoring.Check(bloom.Build(bloom.ToneMap("tone", bloom.Bloom("bloom", bloom.SceneColor)))).CanExecute));
        checks.Add(("post-fxaa-reuses-exact-windows-kernel-source", WebGpuPostShader.WrapFxaa(sources).StartsWith(sources.Effects + "\n", StringComparison.Ordinal)
            && sources.Effects.Contains("else if(p.mode==3)v=float4(fxaa(xy),1);", StringComparison.Ordinal)));

        string output = Path.Combine(directory, "fxaa");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "plan.json"), plan.CanonicalJson + "\n", new UTF8Encoding(false, true));
        var receipt = await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, postSources: sources);
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(receipt.ManifestPath));
        var pass = manifest.RootElement.GetProperty("passes").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "fxaa");
        var artifact = pass.GetProperty("artifact");
        checks.Add(("post-fxaa-manifest-keeps-exact-builtin-kernel-contract", pass.GetProperty("kernelAbi").GetString() == WebGpuPostShader.FxaaAbi
            && artifact.GetProperty("sourceBindingAbi").GetString() == WebGpuPostShader.FxaaAbi
            && artifact.GetProperty("entryPoint").GetString() == "authoredMain" && artifact.GetProperty("outputChannels").GetInt32() == 4
            && !pass.TryGetProperty("resourceLayout", out _) && pass.GetProperty("uniformFloatCount").GetInt32() == 0
            && pass.GetProperty("viewUniformFloatCount").GetInt32() == 0 && pass.GetProperty("uniforms").GetArrayLength() == 0
            && pass.GetProperty("samples").GetArrayLength() == 0 && !pass.GetProperty("requiresDepth").GetBoolean()));
        var bindings = artifact.GetProperty("bindings").EnumerateArray().ToArray();
        checks.Add(("post-fxaa-reflection-keeps-storage-and-64-byte-parameters", bindings.Length == 3
            && bindings.Single(b => b.GetProperty("binding").GetInt32() == 1).GetProperty("kind").GetString() == "read-only-storage-buffer"
            && bindings.Single(b => b.GetProperty("binding").GetInt32() == 2).GetProperty("kind").GetString() == "storage-buffer"
            && bindings.Single(b => b.GetProperty("binding").GetInt32() == 31).GetProperty("minBindingSize").GetInt32() == 64
            && artifact.GetProperty("requiredLimits").GetProperty("storageBuffersPerStage").GetInt32() == 2
            && artifact.GetProperty("requiredLimits").GetProperty("workgroupX").GetInt32() == 8
            && artifact.GetProperty("requiredLimits").GetProperty("workgroupY").GetInt32() == 8));
        string accepted = File.ReadAllText(receipt.ManifestPath);
        bool missingRejected = false;
        try { await WebGpuRenderAuthoring.CookAsync(plan, cooker, output); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_POST_HOST_SOURCES") { missingRejected = true; }
        bool compilerRejected = false;
        try { await WebGpuRenderAuthoring.CookAsync(plan, cooker, output, postSources: sources with { Effects = sources.Effects + "\nthis is deliberately invalid Slang;\n" }); }
        catch (WebGpuShaderCookException error) when (error.Code == "WEBGPU_COMPILER")
        {
            compilerRejected = true;
            File.WriteAllText(Path.Combine(output, "invalid-source-compiler.txt"), error.Message + "\n", new UTF8Encoding(false, true));
        }
        checks.Add(("post-fxaa-failed-host-candidate-keeps-accepted-manifest", missingRejected && compilerRejected && File.ReadAllText(receipt.ManifestPath) == accepted));
        var warm = await WebGpuRenderAuthoring.CookAsync(plan, cooker, Path.Combine(directory, "fxaa-warm"), postSources: sources);
        checks.Add(("post-fxaa-warm-product-reusable-after-failure", warm.Shaders.All(s => s.Telemetry.CacheHit
            && s.Telemetry.CompileInvocations == 0 && s.Telemetry.ProcessStarts == 0)));
        return checks;
    }
}
