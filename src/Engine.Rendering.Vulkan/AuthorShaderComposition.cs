using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Shared skeleton composition for cooked author material and post shaders.</summary>
public sealed class AuthorShaderComposition
{
    private readonly string validator;
    private bool validated;
    private readonly bool usesTime, usesResolution;
    public ForwardShaderPaths Forward { get; }
    public RenderPipelineShaderPaths Pipeline { get; }
    public string PostPassId { get; }

    private AuthorShaderComposition(string validator, ForwardShaderPaths forward, RenderPipelineShaderPaths pipeline, string postPassId, bool usesTime, bool usesResolution)
        => (this.validator, Forward, Pipeline, PostPassId, this.usesTime, this.usesResolution) = (validator, forward, pipeline, postPassId, usesTime, usesResolution);

    public static AuthorShaderComposition Create(string shaders, ForwardShaderPaths original, MaterialShaderPackage material, PostShaderPackage post)
    {
        var target = new RenderTargetCompositionBuilder(); target.Forward("geometry", "scene", "main");
        bool usesTime=post.Program.Parameters.Any(p=>p.Kind=="uniform"&&p.Name=="glslTime"&&p.Type==ShaderValueType.Float);
        bool usesResolution=post.Program.Parameters.Any(p=>p.Kind=="uniform"&&p.Name=="glslResolution"&&p.Type==ShaderValueType.Float2);
        var uniforms=new Dictionary<string,float[]>(StringComparer.Ordinal);
        if(usesTime)uniforms.Add("glslTime",[0f]);
        if(usesResolution)uniforms.Add("glslResolution",[1920f,1080f]);
        var samples=new Dictionary<string,ColorSampleBinding>(StringComparer.Ordinal);
        foreach(var resource in post.Program.Resources)
            if(resource.Name=="glslSceneColor"&&resource.Kind=="colorBuffer"&&resource.Semantic==ShaderSemantic.LinearColor)
                samples.Add(resource.Name,ColorSampleBinding.Color(target.Colors.SceneColor));
        var output = target.Colors.Shader("post", target.Colors.SceneColor, post, uniforms.Count==0?null:uniforms, samples:samples.Count==0?null:samples);
        var plan = target.Compile(output, RenderTargetProfile.WindowsLight,
            new RenderDeviceCapabilities("declared skeleton", "1.3", true, true, true, true, true, 8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false),
            [new RenderRequirement("geometry", true, ["forward-v1"])]);
        string passId = plan.Inspect().Single(p => p.ShaderCacheKey == post.Manifest.CacheKey).Id;
        return new(Path.Combine(shaders, "finite-validation.comp.spv"),
            original with { Fragment = Path.Combine(shaders, "hdr.frag.spv"), MaterialPackage = material },
            new(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = plan }, passId, usesTime, usesResolution);
    }

    /// <summary>Update explicitly declared post inputs from the simulation tick and active output extent.</summary>
    public void UpdateFrame(ForwardRenderer renderer,long tick)
    {
        if(!usesTime&&!usesResolution)return;
        var values=new Dictionary<string,float[]>(StringComparer.Ordinal);
        if(usesTime)values.Add("glslTime",[(float)(tick/64d)]);
        if(usesResolution){var extent=renderer.QueryExtentLimits();values.Add("glslResolution",[extent.OutputWidth,extent.OutputHeight]);}
        renderer.SetColorUniforms(PostPassId,values);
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
