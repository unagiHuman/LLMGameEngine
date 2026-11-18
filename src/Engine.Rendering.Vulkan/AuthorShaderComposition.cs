using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Shared skeleton composition for cooked author material and post shaders.</summary>
public sealed class AuthorShaderComposition
{
    private readonly string validator;
    private bool validated;
    private readonly bool usesTime, usesResolution;
    private readonly bool postPerNode;
    private ForwardRenderer? inputOwner;
    private long inputTick;
    private int inputWidth,inputHeight;
    public ForwardShaderPaths Forward { get; }
    public RenderPipelineShaderPaths Pipeline { get; }
    public string PostPassId { get; }

    private AuthorShaderComposition(string validator, ForwardShaderPaths forward, RenderPipelineShaderPaths pipeline, string postPassId, bool usesTime, bool usesResolution, bool postPerNode)
        => (this.validator, Forward, Pipeline, PostPassId, this.usesTime, this.usesResolution, this.postPerNode) = (validator, forward, pipeline, postPassId, usesTime, usesResolution, postPerNode);

    public static AuthorShaderComposition Create(string shaders, ForwardShaderPaths original, MaterialShaderPackage material, PostShaderPackage post)
        => Create(shaders,original,material,post,null);

    /// <summary>Bind the skeleton post's numerical samplers by their GLSL resource names.</summary>
    public static AuthorShaderComposition Create(string shaders, ForwardShaderPaths original, MaterialShaderPackage material,
        PostShaderPackage post, IReadOnlyDictionary<string,RenderDataTextureSource>? dataTextures)
    {
        return Create(shaders, original, material, post, dataTextures, null);
    }

    /// <summary>Include cooked GLSL target passes and bind their outputs to numerical post samplers of the same name.</summary>
    public static AuthorShaderComposition Create(string shaders, ForwardShaderPaths original, MaterialShaderPackage material,
        PostShaderPackage post, IReadOnlyDictionary<string,RenderDataTextureSource>? dataTextures,
        Action<ColorPipelineBuilder>? configureTargets)
    {
        var target = new RenderTargetCompositionBuilder(); target.Forward("geometry", "scene", "main");
        configureTargets?.Invoke(target.Colors);
        bool usesTime=post.Program.Parameters.Any(p=>p.Kind=="uniform"&&p.Name=="glslTime"&&p.Type==ShaderValueType.Float);
        bool usesResolution=post.Program.Parameters.Any(p=>p.Kind=="uniform"&&p.Name=="glslResolution"&&p.Type==ShaderValueType.Float2);
        var uniforms=new Dictionary<string,float[]>(StringComparer.Ordinal);
        if(usesTime)uniforms.Add("glslTime",[0f]);
        if(usesResolution)uniforms.Add("glslResolution",[1920f,1080f]);
        var samples=new Dictionary<string,ColorSampleBinding>(StringComparer.Ordinal);
        foreach(var resource in post.Program.Resources)
            if(resource.Name=="glslSceneColor"&&resource.Kind=="colorBuffer"&&resource.Semantic==ShaderSemantic.LinearColor)
                samples.Add(resource.Name,ColorSampleBinding.Color(target.Colors.SceneColor));
            else if(resource.Kind=="storageBuffer"&&dataTextures?.TryGetValue(resource.Name,out var data)==true)
                samples.Add(resource.Name,ColorSampleBinding.DataTexture(target.Colors.DataTexture(resource.Name,data.Width,data.Height,data.Values,data.Filter,data.Address)));
            else if (resource.Kind == "storageBuffer" && target.Colors.FindWrittenGlslTarget(resource.Name) is {} buffer)
                samples.Add(resource.Name, ColorSampleBinding.Buffer(buffer, TextureFilter.Nearest));
        if(dataTextures is not null)
            foreach(var name in dataTextures.Keys)
                if(!post.Program.Resources.Any(r=>r.Name==name&&r.Kind=="storageBuffer"))
                    throw new RenderContractException("DATA_TEXTURE_POST_BINDING", "No numerical post sampler named "+name+".");
        var output = target.Colors.Shader("post", target.Colors.SceneColor, post, uniforms.Count==0?null:uniforms, samples:samples.Count==0?null:samples);
        var plan = target.Compile(output, RenderTargetProfile.WindowsLight,
            new RenderDeviceCapabilities("declared skeleton", "1.3", true, true, true, true, true, 8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false),
            [new RenderRequirement("geometry", true, ["forward-v1"])]);
        string passId = plan.Inspect().Single(p => p.ShaderCacheKey == post.Manifest.CacheKey).Id;
        return new(Path.Combine(shaders, "finite-validation.comp.spv"),
            original with { Fragment = Path.Combine(shaders, "hdr.frag.spv"), MaterialPackage = material },
            new(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = plan }, passId, usesTime, usesResolution, post.Program.NumericChecks==ShaderNumericChecks.PerNode);
    }

    /// <summary>Update explicitly declared post inputs from the simulation tick and active output extent.</summary>
    public void UpdateFrame(ForwardRenderer renderer,long tick)
    {
        if(!usesTime&&!usesResolution)return;
        var extent=usesResolution?renderer.QueryExtentLimits():null;
        int width=extent?.OutputWidth??0,height=extent?.OutputHeight??0;
        if(ReferenceEquals(inputOwner,renderer)&&(!usesTime||inputTick==tick)&&inputWidth==width&&inputHeight==height)return;
        var values=new Dictionary<string,float[]>(StringComparer.Ordinal);
        if(usesTime)values.Add("glslTime",[(float)(tick/64d)]);
        if(usesResolution)values.Add("glslResolution",[width,height]);
        renderer.SetColorUniforms(PostPassId,values);
        inputOwner=renderer;inputTick=tick;inputWidth=width;inputHeight=height;validated=false;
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
        try { renderer.ValidatePipelineFiniteOutputs(validator); }
        catch(RenderContractException error) when(postPerNode && error.Code.StartsWith("PIPELINE_NONFINITE_RESULT",StringComparison.Ordinal))
        {
            throw new RenderContractException(error.Code, error.Message + " If the post output is GLSL, new ShaderGraphBuilder(capacity, ShaderNumericChecks.FinalOutput) or new RenderShaderBuilder(kind, capacity, ShaderNumericChecks.FinalOutput) checks only its final value; use PerNode to locate intermediate NaN.");
        }
        validated = true;
    }
}
