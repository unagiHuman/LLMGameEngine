using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Shared skeleton composition for cooked author material and post shaders.</summary>
public sealed partial class AuthorShaderComposition
{
    /// <summary>The scene id of the skeleton's Forward binding; present skeleton frames with this id.</summary>
    public const string SceneId = "scene";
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

    /// <summary>Create the skeleton's opt-in, standard HDR Forward renderer without an author shader module.</summary>
    public static ForwardRenderer CreateStandardHdrForward(ForwardShaderPaths paths, RenderPipelineSettings settings,
        bool enableFxaa, bool presentation, bool profileInitialization = false, string? pipelineCacheDirectory = null)
    {
        string shaders = Path.GetDirectoryName(paths.Vertex)!;
        var target = new RenderTargetCompositionBuilder();
        target.Forward("geometry", SceneId, "main");
        RenderRequirement geometry = new("geometry", true, ["forward-v1"]);
        RenderRequirement[] requirements = enableFxaa ? [geometry, new("anti-aliasing", true, ["fxaa-v1"])] : [geometry];
        var profile = enableFxaa ? RenderTargetProfile.WindowsForwardFxaa : RenderTargetProfile.WindowsLight;
        var plan = target.Compile(target.Colors.SceneColor, profile, SkeletonCapabilities(), requirements);
        return ForwardRenderer.CreatePipeline(paths with { Fragment = Path.Combine(shaders, "hdr.frag.spv"), DefaultFxaaCompute = null },
            settings, new(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = plan }, gpuPresentation: presentation,
            profileInitialization: profileInitialization, pipelineCacheDirectory: pipelineCacheDirectory);
    }

    private static RenderDeviceCapabilities SkeletonCapabilities()
        => new("declared skeleton", "1.3", true, true, true, true, true, 8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false);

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
        => CreateCooked(shaders, original, material, post, BuildPlan(post, dataTextures, configureTargets));

    /// <summary>Build the standard Forward and post composition from already cooked shaders.</summary>
    public static ColorPipelinePlan BuildPlan(PostShaderPackage post,
        IReadOnlyDictionary<string, RenderDataTextureSource>? dataTextures, Action<ColorPipelineBuilder>? configureTargets)
        => BuildPlan(post, dataTextures, configureTargets, null);

    /// <summary>Build the standard composition; a non-null <paramref name="deviceBudget"/> selects the DeviceBudget
    /// pipeline profile before any declaration, so the renderer validates budgeted scenes and UI against it.</summary>
    public static ColorPipelinePlan BuildPlan(PostShaderPackage post,
        IReadOnlyDictionary<string, RenderDataTextureSource>? dataTextures, Action<ColorPipelineBuilder>? configureTargets,
        RenderBudgetPolicy? deviceBudget)
        => BuildPlan(post, dataTextures, configureTargets, deviceBudget, enableFxaa: true);

    /// <summary>Build the skeleton author composition. Set <paramref name="enableFxaa"/> to false to omit FXAA.</summary>
    public static ColorPipelinePlan BuildPlan(PostShaderPackage post,
        IReadOnlyDictionary<string, RenderDataTextureSource>? dataTextures, Action<ColorPipelineBuilder>? configureTargets,
        RenderBudgetPolicy? deviceBudget, bool enableFxaa)
        => BuildPlan(post,dataTextures,configureTargets,deviceBudget,enableFxaa,RenderMsaaSamples.Disabled);

    /// <summary>Build a skeleton author plan with optional MSAA and no FXAA when it is selected.</summary>
    public static ColorPipelinePlan BuildPlan(PostShaderPackage post,
        IReadOnlyDictionary<string,RenderDataTextureSource>? dataTextures, Action<ColorPipelineBuilder>? configureTargets,
        RenderBudgetPolicy? deviceBudget, bool enableFxaa, RenderMsaaSamples msaa)
    {
        if(msaa!=RenderMsaaSamples.Disabled&&enableFxaa)
            throw new RenderContractException("FORWARD_MSAA_FXAA_CONFLICT","Omit FXAA when selecting MSAA.");
        var target = new RenderTargetCompositionBuilder();
        if (deviceBudget is not null) target.Colors.UseDeviceBudget(deviceBudget);
        target.Forward("geometry", SceneId, "main");
        configureTargets?.Invoke(target.Colors);
        bool usesTime=post.Program.Parameters.Any(p=>p.Kind=="uniform"&&p.Name=="glslTime"&&p.Type==ShaderValueType.Float);
        bool usesResolution=post.Program.Parameters.Any(p=>p.Kind=="uniform"&&p.Name=="glslResolution"&&p.Type==ShaderValueType.Float2);
        var other=post.Program.Parameters.Where(p=>p.Kind=="uniform"&&!(p.Name=="glslTime"&&p.Type==ShaderValueType.Float)&&!(p.Name=="glslResolution"&&p.Type==ShaderValueType.Float2)).Select(p=>p.Name).ToArray();
        if(other.Length!=0)throw new RenderContractException("COLOR_PLAN_UNIFORMS",
            $"the final post shader declares uniforms {string.Join(", ",other)}. The game-skeleton post pass supplies only glslTime (float) and glslResolution (vec2). "
            +"For other per-frame values, add a pass with ColorPipelineBuilder.Compute(id, program, target, initialValues) in PostModule, set it with SceneDraw.SetShaderValue(id, name, value) and sample its target in the post shader; "
            +"or use a material program uniform (SceneDraw.SetMaterialShaderValue).");
        var uniforms=new Dictionary<string,float[]>(StringComparer.Ordinal);
        if(usesTime)uniforms.Add("glslTime",[0f]);
        if(usesResolution)uniforms.Add("glslResolution",[1920f,1080f]);
        var samples=new Dictionary<string,ColorSampleBinding>(StringComparer.Ordinal);
        foreach(var resource in post.Program.Resources)
            if(resource.Name=="glslSceneColor"&&resource.Kind=="colorBuffer"&&resource.Semantic==ShaderSemantic.LinearColor)
                samples.Add(resource.Name,ColorSampleBinding.Color(target.Colors.SceneColor));
            else if(resource.Kind=="storageBuffer"&&dataTextures?.TryGetValue(resource.Name,out var data)==true)
                samples.Add(resource.Name,ColorSampleBinding.DataTexture(target.Colors.DataTexture(resource.Name,data.Width,data.Height,data.Values,data.MipFilter,data.Filter,data.Address,data.Format)));
            else if (resource.Kind == "storageBuffer" && target.Colors.FindGlslPostSample(resource.Name) is {} sample)
                samples.Add(resource.Name, sample);
        if(dataTextures is not null)
            foreach(var name in dataTextures.Keys)
                if(!post.Program.Resources.Any(r=>r.Name==name&&r.Kind=="storageBuffer"))
                    throw new RenderContractException("DATA_TEXTURE_POST_BINDING", "No numerical post sampler named "+name+".");
        var output = target.Colors.Shader("post", target.Colors.SceneColor, post, uniforms.Count==0?null:uniforms, samples:samples.Count==0?null:samples);
        var profile = enableFxaa ? RenderTargetProfile.WindowsForwardFxaa : RenderTargetProfile.WindowsLight;
        if(msaa!=RenderMsaaSamples.Disabled) profile=profile.WithMsaa(msaa);
        if (target.Colors.HasMaterialFieldDeclarations)
            profile = new(profile.Id, profile.Version, profile.Target, profile.Implementations,
                profile.Backend, [ColorPipelinePlan.ForwardMaterialFieldCapability]);
        RenderRequirement geometry = new("geometry", true, ["forward-v1"]);
        string? antialiasing=enableFxaa?"fxaa-v1":profile.MsaaImplementation;
        RenderRequirement[] requirements=antialiasing is null?[geometry]:[geometry,new("anti-aliasing",true,[antialiasing])];
        return target.Compile(output, profile, SkeletonCapabilities(), requirements);
    }

    /// <summary>Attach the same owned target declarations in Live and in a cooked product.</summary>
    public static AuthorShaderComposition CreateCooked(string shaders, ForwardShaderPaths original, MaterialShaderPackage material,
        PostShaderPackage post, ColorPipelinePlan plan)
        => CreateCore(shaders, original, material, post, plan);

    /// <summary>Build the standard Forward and post composition with named author material programs.</summary>
    public static AuthorShaderComposition Create(string shaders, ForwardShaderPaths original, MaterialShaderPackage? material,
        PostShaderPackage post, IReadOnlyDictionary<string, RenderDataTextureSource>? dataTextures,
        Action<ColorPipelineBuilder>? configureTargets, IReadOnlyList<AuthorMaterialProgram> materialPrograms)
    {
        RequireNamedMaterialForm(original, material);
        return CreateCooked(shaders, original, material, post, BuildPlan(post, dataTextures, configureTargets), materialPrograms);
    }

    /// <summary>Attach cooked named author materials and a cooked color plan.</summary>
    public static AuthorShaderComposition CreateCooked(string shaders, ForwardShaderPaths original, MaterialShaderPackage? material,
        PostShaderPackage post, ColorPipelinePlan plan, IReadOnlyList<AuthorMaterialProgram> materialPrograms)
    {
        RequireNamedMaterialForm(original, material);
        return CreateNamedComposition(shaders, original, post, plan, BuildNamedMaterialLibrary(materialPrograms, plan));
    }

    /// <summary>Restore a saved named author material library and color plan.</summary>
    public static AuthorShaderComposition RestoreNamedMaterials(string shaders, ForwardShaderPaths original,
        PostShaderPackage post, ColorPipelinePlan plan, MaterialProgramLibrary materialPrograms)
    {
        RequireNamedMaterialForm(original, null);
        ArgumentNullException.ThrowIfNull(materialPrograms);
        if (!materialPrograms.IsAuthorComposition)
            throw new RenderContractException("AUTHOR_MATERIAL_LIBRARY_REQUIRED", "Restore a library saved by a named author material composition.");
        ValidateNamedMaterialFields(plan, materialPrograms);
        return CreateNamedComposition(shaders, original, post, plan, materialPrograms);
    }

    private static AuthorShaderComposition CreateNamedComposition(string shaders, ForwardShaderPaths original,
        PostShaderPackage post, ColorPipelinePlan plan, MaterialProgramLibrary materialPrograms)
        => CreateCore(shaders, original with
        {
            Fragment = Path.Combine(shaders, "hdr.frag.spv"),
            MaterialPrograms = materialPrograms
        }, null, post, plan);

    private static AuthorShaderComposition CreateCore(string shaders, ForwardShaderPaths forward, MaterialShaderPackage? material,
        PostShaderPackage post, ColorPipelinePlan plan)
    {
        string passId = plan.Passes.Single(p => p.Shader?.Manifest.CacheKey == post.Manifest.CacheKey && p.Kind == "shader").Id;
        bool usesTime = post.Program.Parameters.Any(p => p.Kind == "uniform" && p.Name == "glslTime" && p.Type == ShaderValueType.Float);
        bool usesResolution = post.Program.Parameters.Any(p => p.Kind == "uniform" && p.Name == "glslResolution" && p.Type == ShaderValueType.Float2);
        var composition = new AuthorShaderComposition(Path.Combine(shaders, "finite-validation.comp.spv"),
            material is null ? forward : MaterialPaths(shaders, forward, material, plan),
            new(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = plan }, passId, usesTime, usesResolution,
            post.Program.NumericChecks == ShaderNumericChecks.PerNode);
        composition.InitializeFrameValues(plan, material);
        return composition;
    }

    /// <summary>Update explicitly declared post inputs from the simulation tick and active output extent.</summary>
    public void UpdateFrame(ForwardRenderer renderer,long tick)
    {
        if(!usesTime&&!usesResolution)return;
        var extent=usesResolution?renderer.QueryExtentLimits():null;
        int width=extent?.OutputWidth??0,height=extent?.OutputHeight??0;
        if(ReferenceEquals(inputOwner,renderer)&&(!usesTime||inputTick==tick)&&inputWidth==width&&inputHeight==height)return;
        if (usesTime) renderer.SetAuthorColorUniform(PostPassId, "glslTime", [(float)(tick / 64d)]);
        if (usesResolution) renderer.SetAuthorColorUniform(PostPassId, "glslResolution", [width, height]);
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
