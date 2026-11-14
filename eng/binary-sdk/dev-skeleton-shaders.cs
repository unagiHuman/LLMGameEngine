// Development host only. Author modules are kept outside the logic assembly.
using Engine.Rendering;
using Engine.Rendering.Live;
using Engine.Rendering.Vulkan;

internal sealed class DevelopmentSkeletonShaders : IDisposable
{
    private readonly string materialFile, postFile, validator;
    private readonly ShaderDevelopmentReload material, post;
    private readonly RenderPipelineSettings settings = new(1920, 1080, 1920, 1080);
    private ForwardShaderPaths paths;
    private RenderPipelineShaderPaths effects;
    private Task<ShaderDevelopmentResult>? request;
    private ShaderDevelopmentResult? prepared;
    private BackgroundMaterialShaderCandidate? materialCandidate;
    private BackgroundColorShaderCandidate? colorCandidate;
    private string? pendingFile, expectedHash;
    private string passId;
    private bool finiteValidatorReady;

    public DevelopmentSkeletonShaders(string game, string sdk, string work, ForwardShaderPaths original)
    {
        materialFile = Path.Combine(game, "AuthorShaders", "MaterialModule.cs.txt");
        postFile = Path.Combine(game, "AuthorShaders", "PostModule.cs.txt");
        string root = Path.Combine(sdk, "tools", "surface-cook", "root");
        string worker = Path.Combine(sdk, "tools", "shader-dev-worker", "slang-worker.exe");
        validator = Path.Combine(sdk, "shaders", "finite-validation.comp.spv");
        material = new(materialFile, "MaterialModule", root, Path.Combine(work, "material-cook"), Path.Combine(work, "material-cache"), ShaderDevelopmentKind.Material, worker);
        post = new(postFile, "PostModule", root, Path.Combine(work, "post-cook"), Path.Combine(work, "post-cache"), ShaderDevelopmentKind.Color, worker);
        material.Ready.GetAwaiter().GetResult(); post.Ready.GetAwaiter().GetResult();
        var initialMaterial = material.RequestAsync(materialFile).GetAwaiter().GetResult();
        var initialPost = post.RequestAsync(postFile).GetAwaiter().GetResult();
        if (!initialMaterial.Prepared || initialMaterial.Material is null) throw Failure(initialMaterial);
        if (!initialPost.Prepared || initialPost.Color is null) throw Failure(initialPost);
        var target = new RenderTargetCompositionBuilder(); target.Forward("geometry", "scene", "main");
        var output = target.Colors.Shader("post", target.Colors.SceneColor, initialPost.Color);
        var plan = target.Compile(output, RenderTargetProfile.WindowsLight,
            new RenderDeviceCapabilities("declared skeleton", "1.3", true, true, true, true, true, 8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false),
            [new RenderRequirement("geometry", true, ["forward-v1"])]);
        passId = plan.Inspect().Single(p => p.ShaderCacheKey == initialPost.Color.Manifest.CacheKey).Id;
        paths = original with { Fragment = Path.Combine(sdk, "shaders", "hdr.frag.spv"), MaterialPackage = initialMaterial.Material };
        effects = new(Path.Combine(sdk, "shaders", "effects.comp.spv")) { ColorPipeline = plan };
    }

    private static Exception Failure(ShaderDevelopmentResult result) => new InvalidOperationException(
        (result.Code ?? "SHADER_DEV_PREPARE_FAILED") + ": " + string.Join(" | ", result.Diagnostics.Select(d => d.Message)));

    public ForwardRenderer CreateRenderer(bool timing, string? cache) =>
        ForwardRenderer.CreatePipeline(paths, settings, effects, gpuPresentation: true, profileInitialization: timing, pipelineCacheDirectory: cache);

    public void ValidateFrame(ForwardRenderer renderer)
    {
        renderer.ValidatePipelineFiniteOutputs(validator);
        finiteValidatorReady = true;
    }
    public void ValidateInitial(ForwardRenderer renderer)
    {
        if (!finiteValidatorReady) ValidateFrame(renderer);
    }

    public void Begin(string kind, string hash)
    {
        if (request is not null || materialCandidate is not null || colorCandidate is not null) throw new InvalidOperationException("SHADER_DEV_BUSY");
        pendingFile = kind switch { "material" => materialFile, "post" => postFile, _ => throw new InvalidOperationException("SHADER_DEV_KIND") };
        expectedHash = hash;
        request = (kind == "material" ? material : post).RequestAsync(pendingFile);
    }

    // Called on the renderer owner each frame. Nothing is installed before the candidate is validated.
    public (bool Applied, bool Fallback, string Reason)? Poll(ForwardRenderer renderer, RenderSceneFrame scene)
    {
        try
        {
            if (request is not null)
            {
                if (!request.IsCompleted) return null;
                prepared = request.GetAwaiter().GetResult(); request = null;
                if (!prepared.Prepared) return Finish(false, false, Failure(prepared).Message);
                if (pendingFile == materialFile)
                    materialCandidate = renderer.BeginBackgroundMaterialShader(prepared.Material!, paths, settings, renderer.DevelopmentActivePipelinePaths(), scene, validator);
                else
                {
                    // The replacement component requires an initialized finite-output validator.
                    // Poll runs after a presented frame, so this checks the accepted pipeline first.
                    ValidateInitial(renderer);
                    var candidate = ColorShaderReplacement.CreateCandidate(renderer.ExportColorPipeline(), passId, prepared.Color!);
                    colorCandidate = renderer.BeginBackgroundColorShader(candidate, validator, passId, prepared.Color!.Manifest.CacheKey);
                }
            }
            if (materialCandidate is not null && !materialCandidate.Ready.IsCompleted || colorCandidate is not null && !colorCandidate.Ready.IsCompleted) return null;
            using var source = new FileStream(pendingFile!, FileMode.Open, FileAccess.Read, FileShare.Read);
            string actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source));
            if (!StringComparer.OrdinalIgnoreCase.Equals(actual, expectedHash))
            {
                if (materialCandidate is not null) renderer.DiscardBackgroundMaterialShader(materialCandidate);
                if (colorCandidate is not null) renderer.DiscardBackgroundColorShader(colorCandidate);
                return Finish(false, false, "SHADER_DEV_SOURCE_CHANGED");
            }
            if (materialCandidate is not null)
            {
                renderer.FinishBackgroundMaterialShader(materialCandidate); paths = paths with { MaterialPackage = prepared!.Material };
            }
            else if (colorCandidate is not null)
            {
                var result = renderer.FinishBackgroundColorShader(colorCandidate);
                if (!result.Applied) return Finish(false, !result.Supported, result.Code ?? "SHADER_DEV_COLOR_REJECTED");
            }
            return Finish(true, false, "SHADER_DEV_APPLIED");
        }
        catch (RenderContractException error)
        {
            DiscardReady(renderer);
            // Contract/shape incompatibilities can be rebuilt. A non-finite result,
            // mismatched candidate, or failed proof teardown remains a hard rejection.
            bool unsupported = error.Code.StartsWith("COLOR_SHADER_REPLACEMENT_", StringComparison.Ordinal)
                && error.Code is not ("COLOR_SHADER_REPLACEMENT_FINITE_RESULT" or "COLOR_SHADER_REPLACEMENT_EXPECTED_CANDIDATE_MISMATCH")
                && !error.Code.StartsWith("COLOR_SHADER_REPLACEMENT_NONFINITE", StringComparison.Ordinal)
                || error.Code.StartsWith("SHADER_DEV_MATERIAL_", StringComparison.Ordinal)
                && error.Code != "SHADER_DEV_MATERIAL_PROOF_TEARDOWN"
                || error.Code == "COLOR_SHADER_PARAMETER";
            return Finish(false, unsupported, error.Code);
        }
        catch (Exception error) { DiscardReady(renderer); return Finish(false, false, error.GetType().Name + ": " + error.Message); }
    }

    private void DiscardReady(ForwardRenderer renderer)
    {
        // Finish consumes a ticket even when validation throws; discard only if it is still owned.
        try { if (materialCandidate is not null && materialCandidate.Ready.IsCompleted) renderer.DiscardBackgroundMaterialShader(materialCandidate); } catch (RenderContractException) { }
        try { if (colorCandidate is not null && colorCandidate.Ready.IsCompleted) renderer.DiscardBackgroundColorShader(colorCandidate); } catch (RenderContractException) { }
    }
    private (bool, bool, string) Finish(bool applied, bool fallback, string reason)
    { request = null; prepared = null; materialCandidate = null; colorCandidate = null; pendingFile = null; expectedHash = null; return (applied, fallback, reason); }
    public void Dispose() { material.Dispose(); post.Dispose(); }
}
