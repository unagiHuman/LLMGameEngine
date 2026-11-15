using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Shared skeleton composition for cooked author material and post shaders.</summary>
public sealed class AuthorShaderComposition
{
    private readonly string validator;
    private bool validated;
    public ForwardShaderPaths Forward { get; }
    public RenderPipelineShaderPaths Pipeline { get; }
    public string PostPassId { get; }

    private AuthorShaderComposition(string validator, ForwardShaderPaths forward, RenderPipelineShaderPaths pipeline, string postPassId)
        => (this.validator, Forward, Pipeline, PostPassId) = (validator, forward, pipeline, postPassId);

    public static AuthorShaderComposition Create(string shaders, ForwardShaderPaths original, MaterialShaderPackage material, PostShaderPackage post)
    {
        var target = new RenderTargetCompositionBuilder(); target.Forward("geometry", "scene", "main");
        var output = target.Colors.Shader("post", target.Colors.SceneColor, post);
        var plan = target.Compile(output, RenderTargetProfile.WindowsLight,
            new RenderDeviceCapabilities("declared skeleton", "1.3", true, true, true, true, true, 8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false),
            [new RenderRequirement("geometry", true, ["forward-v1"])]);
        string passId = plan.Inspect().Single(p => p.ShaderCacheKey == post.Manifest.CacheKey).Id;
        return new(Path.Combine(shaders, "finite-validation.comp.spv"),
            original with { Fragment = Path.Combine(shaders, "hdr.frag.spv"), MaterialPackage = material },
            new(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = plan }, passId);
    }

    /// <summary>Validate the first rendered frame once; exceptions remain observable to the caller.</summary>
    public void ValidateInitial(ForwardRenderer renderer)
    {
        if (validated) return;
        ValidateFrame(renderer);
    }

    /// <summary>Validate a rendered frame and record that the initial proof succeeded.</summary>
    public void ValidateFrame(ForwardRenderer renderer)
    {
        renderer.ValidatePipelineFiniteOutputs(validator);
        validated = true;
    }
}

