using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

/// <summary>Resources and initial uniforms for the skeleton's final author pass.</summary>
public sealed record SkeletonPostPass(RenderColor Input, IReadOnlyDictionary<string, float[]>? Uniforms = null,
    IReadOnlyDictionary<string, ColorSampleBinding>? Samples = null);

/// <summary>Explicit skeleton output settings. Null ToneMap keeps the legacy tone settings.</summary>
public sealed record SkeletonPostSettings(ToneMapOperator? ToneMap = null, float Exposure = 1f, bool AfterToneMap = false)
{
    /// <summary>Select Forward TAA instead of FXAA. Its default policy preserves TAA across appearance value changes.</summary>
    public ForwardTemporalAntialiasingSettings? TemporalAntialiasing { get; init; }
    /// <summary>Apply motion blur in HDR after the optional TAA resolve and before tone mapping.</summary>
    public ForwardMotionBlurSettings? MotionBlur { get; init; }
    /// <summary>Optional view-depth fog before the skeleton's author post pass.</summary>
    public ForwardDepthFogSettings? DepthFog { get; init; }
    /// <summary>Optional screen-space reflection before the skeleton's author post pass.</summary>
    public ForwardScreenSpaceReflectionSettings? ScreenSpaceReflection { get; init; }
    /// <summary>Optional single-sampled Forward SSAO before reflection, fog and author post. Defaults to depth-derived normals when enabled.</summary>
    public ForwardAmbientOcclusionSettings? AmbientOcclusion { get; init; }
}

/// <summary>Shared skeleton composition for cooked author material and post shaders.</summary>
public sealed partial class AuthorShaderComposition
{
    internal const string PerNodeHint = "To locate intermediate NaN, use new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.PerNode) in MaterialModule or PostModule.";
    /// <summary>The scene id of the skeleton's Forward binding; present skeleton frames with this id.</summary>
    public const string SceneId = "scene";
    private readonly string validator;
    private bool validated;
    private readonly bool usesTime, usesResolution;
    private readonly bool postPerNode;
    private readonly bool usesThreeGpuMath;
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
        var plan = target.Compile(target.Colors.SceneColor, profile.WithHdrColor(settings.HdrColor), SkeletonCapabilities(), requirements);
        var forward = paths with { Fragment = Path.Combine(shaders, "hdr.frag.spv"), DefaultFxaaCompute = null };
        var pipeline = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = plan };
        if (presentation && (settings.OutputWidth != 1920 || settings.OutputHeight != 1080))
            return ForwardRenderer.CreateWindowPipeline(forward, settings, pipeline, profileInitialization, pipelineCacheDirectory);
        return ForwardRenderer.CreatePipeline(forward,
            settings, pipeline, gpuPresentation: presentation,
            profileInitialization: profileInitialization, pipelineCacheDirectory: pipelineCacheDirectory);
    }

    private static RenderDeviceCapabilities SkeletonCapabilities(bool cubeSampling = false)
        => new("declared skeleton", "1.3", true, true, true, true, true, 8, 128u * 1024 * 1024,
            1024, 256, "D32_SFLOAT", false, cubeSamplingSupported: cubeSampling);

    private AuthorShaderComposition(string validator, ForwardShaderPaths forward, RenderPipelineShaderPaths pipeline, string postPassId,
        bool usesTime, bool usesResolution, bool postPerNode, bool usesThreeGpuMath)
        => (this.validator, Forward, Pipeline, PostPassId, this.usesTime, this.usesResolution, this.postPerNode, this.usesThreeGpuMath) =
            (validator, forward, pipeline, postPassId, usesTime, usesResolution, postPerNode, usesThreeGpuMath);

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
        => BuildPlan(post, dataTextures, configureTargets, deviceBudget, enableFxaa, msaa, RenderHdrColorFormat.Rgba32Float);

    /// <summary>Build the author plan with an explicit main HDR attachment format.</summary>
    public static ColorPipelinePlan BuildPlan(PostShaderPackage post,
        IReadOnlyDictionary<string, RenderDataTextureSource>? dataTextures, Action<ColorPipelineBuilder>? configureTargets,
        RenderBudgetPolicy? deviceBudget, bool enableFxaa, RenderMsaaSamples msaa, RenderHdrColorFormat hdrColor)
        => BuildPlanCore(post, dataTextures, configureTargets, deviceBudget, enableFxaa, msaa, hdrColor, null, null, null);

    /// <summary>Compose skeleton Forward with explicit author post settings and bindings.</summary>
    public static ColorPipelinePlan BuildPostPlan(PostShaderPackage post, ShaderDevelopmentCooker cooker,
        SkeletonPostSettings settings, Func<ColorPipelineBuilder, SkeletonPostPass> configurePost,
        RenderBudgetPolicy? deviceBudget = null, bool enableFxaa = true, RenderMsaaSamples msaa = RenderMsaaSamples.Disabled)
        => BuildPostPlan(post, cooker, settings, configurePost, deviceBudget, enableFxaa, msaa, RenderHdrColorFormat.Rgba32Float);

    /// <summary>Compose author post processing with an explicit main HDR attachment format.</summary>
    public static ColorPipelinePlan BuildPostPlan(PostShaderPackage post, ShaderDevelopmentCooker cooker,
        SkeletonPostSettings settings, Func<ColorPipelineBuilder, SkeletonPostPass> configurePost,
        RenderBudgetPolicy? deviceBudget, bool enableFxaa, RenderMsaaSamples msaa, RenderHdrColorFormat hdrColor)
    {
        ArgumentNullException.ThrowIfNull(cooker);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(configurePost);
        return BuildPlanCore(post, null, null, deviceBudget, enableFxaa, msaa, hdrColor, cooker, settings, configurePost);
    }

    /// <summary>Prepare a post plan against the last accepted plan's explicitly keyed immutable data.</summary>
    public static ColorPipelinePlan BuildDevelopmentPostPlan(PostShaderPackage post, ShaderDevelopmentCooker cooker,
        SkeletonPostSettings settings, Func<ColorPipelineBuilder, SkeletonPostPass> configurePost,
        RenderBudgetPolicy? deviceBudget, bool enableFxaa, RenderMsaaSamples msaa, RenderHdrColorFormat hdrColor,
        ColorPipelinePlan? accepted, out int reusedStaticDataTextures)
        => BuildDevelopmentPostPlan(post, cooker, settings, configurePost, deviceBudget, enableFxaa, msaa, hdrColor,
            accepted, null, out reusedStaticDataTextures);

    internal static ColorPipelinePlan BuildDevelopmentPostPlan(PostShaderPackage post, ShaderDevelopmentCooker cooker,
        SkeletonPostSettings settings, Func<ColorPipelineBuilder, SkeletonPostPass> configurePost,
        RenderBudgetPolicy? deviceBudget, bool enableFxaa, RenderMsaaSamples msaa, RenderHdrColorFormat hdrColor,
        ColorPipelinePlan? accepted, Func<string, Func<float[]>, bool, bool>? approveReuse, out int reusedStaticDataTextures)
    {
        int hits = 0;
        var plan = BuildPostPlan(post, cooker, settings, colors =>
        {
            colors.PreviousStaticDataTextures = accepted;
            colors.ApproveStaticTextureReuse = approveReuse;
            try { return configurePost(colors); }
            finally
            {
                hits = colors.StaticDataTextureHits;
                colors.PreviousStaticDataTextures = null;
                colors.ApproveStaticTextureReuse = null;
            }
        }, deviceBudget, enableFxaa, msaa, hdrColor);
        reusedStaticDataTextures = hits;
        return plan;
    }

    /// <summary>Cook an explicitly authored skeleton geometry producer and post chain.</summary>
    public static ColorPipelinePlan BuildScenePostPlan(PostShaderPackage post, ShaderDevelopmentCooker cooker,
        SkeletonPostSettings settings, Func<RenderAuthoringComposer, SkeletonPostPass> configureScene,
        RenderBudgetPolicy? deviceBudget, bool enableFxaa, RenderMsaaSamples msaa, RenderHdrColorFormat hdrColor)
    {
        ArgumentNullException.ThrowIfNull(cooker);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(configureScene);
        return BuildPlanCore(post, null, null, deviceBudget, enableFxaa, msaa, hdrColor, cooker, settings, null, configureScene);
    }

    private static ColorPipelinePlan BuildPlanCore(PostShaderPackage post,
        IReadOnlyDictionary<string, RenderDataTextureSource>? dataTextures, Action<ColorPipelineBuilder>? configureTargets,
        RenderBudgetPolicy? deviceBudget, bool enableFxaa, RenderMsaaSamples msaa, RenderHdrColorFormat hdrColor,
        ShaderDevelopmentCooker? cooker, SkeletonPostSettings? settings, Func<ColorPipelineBuilder, SkeletonPostPass>? configurePost,
        Func<RenderAuthoringComposer, SkeletonPostPass>? configureScene = null)
    {
        var temporal = settings?.TemporalAntialiasing;
        if (temporal?.AppearancePolicy == ForwardTaaAppearancePolicy.Default)
            temporal = temporal with { AppearancePolicy = ForwardTaaAppearancePolicy.PreserveOnValueChange };
        var motionBlur = settings?.MotionBlur;
        var ambientOcclusion = settings?.AmbientOcclusion;
        if (ambientOcclusion is not null && msaa != RenderMsaaSamples.Disabled)
            throw new RenderContractException("FORWARD_AO_MSAA_UNSUPPORTED",
                "Disable MSAA to use SkeletonPostSettings.AmbientOcclusion, or omit AmbientOcclusion.");
        if (temporal is not null)
        {
            if (msaa != RenderMsaaSamples.Disabled) throw new RenderContractException("FORWARD_TAA_PROFILE_CONFLICT",
                "Set MSAA to Disabled for TemporalAntialiasing, or omit TemporalAntialiasing to use MSAA.");
            enableFxaa = false;
        }
        if(msaa!=RenderMsaaSamples.Disabled&&enableFxaa)
            throw new RenderContractException("FORWARD_MSAA_FXAA_CONFLICT","Omit FXAA when selecting MSAA.");
        var composer = configureScene is null ? null : new RenderAuthoringComposer(cooker!, default);
        var target = composer?.Graph ?? new RenderTargetCompositionBuilder();
        if (deviceBudget is not null) target.Colors.UseDeviceBudget(deviceBudget);
        if (composer is null) target.Forward("geometry", SceneId, "main");
        configureTargets?.Invoke(target.Colors);
        var author = composer is null ? configurePost?.Invoke(target.Colors) : configureScene!(composer);
        if ((configurePost is not null || composer is not null) && author is null) throw new RenderContractException("SKELETON_POST_PASS_REQUIRED");
        bool deferred = target.IsDeferred;
        if (deferred && ambientOcclusion is not null)
            throw new RenderContractException("FORWARD_AO_DEFERRED_UNSUPPORTED",
                "SkeletonPostSettings.AmbientOcclusion requires Forward scene geometry. Omit AmbientOcclusion for Deferred.");
        if (deferred && (temporal is not null || msaa != RenderMsaaSamples.Disabled || motionBlur is not null
            || settings?.ScreenSpaceReflection is not null || settings?.DepthFog is not null || hdrColor != RenderHdrColorFormat.Rgba32Float))
            throw new RenderContractException("SKELETON_DEFERRED_FORWARD_EFFECT", "Select RGBA32F and omit Forward TAA, MSAA, motion blur, SSR and depth fog for this Deferred scene. Use FXAA or author compatible passes on the composer.");
        var input = author?.Input ?? target.Colors.SceneColor;
        if (ambientOcclusion is not null)
        {
            var normalSource = ambientOcclusion.NormalSource ?? ForwardAmbientOcclusionNormalSource.DepthReconstruction;
            input = ForwardAmbientOcclusion.Add(target.Colors, cooker!, "post-ssao", input, ambientOcclusion with { NormalSource = normalSource });
        }
        if (settings?.ScreenSpaceReflection is { } reflection)
            input = ForwardScreenSpaceReflection.Add(target.Colors, cooker!, "post-ssr", input, reflection);
        if (settings?.DepthFog is { } depthFog)
            input = ForwardDepthFog.Add(target.Colors, cooker!, "post-depth-fog", input, depthFog);
        if (settings is { ToneMap: null, Exposure: not 1f })
            throw new RenderContractException("SKELETON_TONEMAP_EXPOSURE_OPERATOR", "Select a tone operator to set its exposure.");
        if (settings?.AfterToneMap == true)
        {
            if(post.Program.ColorOutputEncoding != ColorOutputEncoding.DisplaySrgb)
                throw new RenderContractException("SKELETON_DISPLAY_OUTPUT_REQUIRED", "Declare DisplaySrgb output for a post pass after tone mapping.");
            if (temporal is not null)
                input = ForwardTemporalAntialiasing.AddWithStableHistory(target.Colors, cooker!, "post-taa", input, temporal);
            if (motionBlur is not null)
                input = ForwardLensEffects.MotionBlur(target.Colors, cooker!, "post-motion-blur", input, motionBlur);
            input = target.ToneMapForDisplay("post-tone", input, cooker!, settings.ToneMap, settings.Exposure);
        }
        else if (settings?.ToneMap is { } tone)
            target.SetToneMap(tone, settings.Exposure, cooker!);
        bool usesTime=post.Program.Parameters.Any(p=>p.Kind=="uniform"&&p.Name=="glslTime"&&p.Type==ShaderValueType.Float);
        bool usesResolution=post.Program.Parameters.Any(p=>p.Kind=="uniform"&&p.Name=="glslResolution"&&p.Type==ShaderValueType.Float2);
        var uniforms = author?.Uniforms?.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
            ?? new(StringComparer.Ordinal);
        if (usesTime && !uniforms.TryAdd("glslTime", [0f]) || usesResolution && !uniforms.TryAdd("glslResolution", [1920f,1080f]))
            throw new RenderContractException("SKELETON_POST_RESERVED_UNIFORM", "glslTime and glslResolution are supplied by the skeleton.");
        var other=post.Program.Parameters.Where(p=>p.Kind=="uniform"&&!uniforms.ContainsKey(p.Name)).Select(p=>p.Name).ToArray();
        if(other.Length!=0)throw new RenderContractException("COLOR_PLAN_UNIFORMS",
            $"The final post shader is missing initial values for {string.Join(", ",other)}. "
            +"Provide them in SkeletonPostPass.Uniforms in ConfigurePost, then use SceneDraw.SetPostShaderValue(name, value) during Describe. "
            +"glslTime and glslResolution are supplied by the skeleton.");
        var samples = author?.Samples?.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)
            ?? new(StringComparer.Ordinal);
        RenderHistory? history = null;
        foreach(var resource in post.Program.Resources)
        {
            if (samples.ContainsKey(resource.Name)) continue;
            if(resource.Name=="glslSceneColor"&&resource.Kind=="colorBuffer"&&resource.Semantic==input.ColorSpace)
                samples.Add(resource.Name,ColorSampleBinding.Color(input));
            else if(author is not null && resource.Name=="sceneWorldNormal"&&resource.Kind==RenderSurfaceSampling.NormalKind)
                samples.Add(resource.Name,ColorSampleBinding.Normal(target.Colors.SceneNormal));
            else if(author is not null && resource.Name=="sceneMotion"&&resource.Kind==RenderMotionSampling.Kind)
                samples.Add(resource.Name,ColorSampleBinding.Motion(target.Colors.SceneMotion));
            else if(author is not null && resource.Name=="previousSceneColor"&&resource.Kind=="colorBuffer"&&resource.Semantic==ShaderSemantic.LinearColor)
            {
                history = target.Colors.History("post-scene-color");
                samples.Add(resource.Name,ColorSampleBinding.History(history));
            }
            else if(resource.Kind=="storageBuffer"&&dataTextures?.TryGetValue(resource.Name,out var data)==true)
                samples.Add(resource.Name,ColorSampleBinding.DataTexture(target.Colors.DataTexture(resource.Name,data.Width,data.Height,data.Values,data.MipFilter,data.Filter,data.Address,data.Format)));
            else if (resource.Kind == "storageBuffer" && target.Colors.FindGlslPostSample(resource.Name) is {} sample)
                samples.Add(resource.Name, sample);
            else if (resource.Kind == "texture2D" && resource.Name.StartsWith(ShaderRasterOutputs.SamplerPrefix, StringComparison.Ordinal))
                samples.Add(resource.Name, target.Colors.RequireRasterOutputSample(resource.Name[ShaderRasterOutputs.SamplerPrefix.Length..]));
        }
        if(dataTextures is not null)
            foreach(var name in dataTextures.Keys)
                if(!post.Program.Resources.Any(r=>r.Name==name&&r.Kind=="storageBuffer"))
                    throw new RenderContractException("DATA_TEXTURE_POST_BINDING", "No numerical post sampler named "+name+".");
        var output = target.Colors.Shader("post", input, post, uniforms.Count==0?null:uniforms, samples:samples.Count==0?null:samples);
        if (history is not null) target.Colors.StoreHistory(history, target.Colors.SceneColor);
        if (temporal is not null && settings?.AfterToneMap != true)
            output = ForwardTemporalAntialiasing.AddWithStableHistory(target.Colors, cooker!, "post-taa", output, temporal);
        if (motionBlur is not null && settings?.AfterToneMap != true)
            output = ForwardLensEffects.MotionBlur(target.Colors, cooker!, "post-motion-blur", output, motionBlur);
        var profile = deferred ? RenderTargetProfile.WindowsDeferred : temporal is not null ? RenderTargetProfile.WindowsForwardTaa
            : enableFxaa ? RenderTargetProfile.WindowsForwardFxaa : RenderTargetProfile.WindowsLight;
        if(msaa!=RenderMsaaSamples.Disabled) profile=profile.WithMsaa(msaa);
        if (target.Colors.HasMaterialFieldDeclarations)
            profile = new(profile.Id, profile.Version, profile.Target, profile.Implementations,
                profile.Backend, [ColorPipelinePlan.ForwardMaterialFieldCapability]);
        RenderRequirement geometry = new("geometry", true, [deferred ? "deferred-surface-v1" : "forward-v1"]);
        string? antialiasing=temporal is not null?ForwardTemporalAntialiasing.Implementation:enableFxaa?"fxaa-v1":profile.MsaaImplementation;
        RenderRequirement[] requirements=antialiasing is null?[geometry]:[geometry,new("anti-aliasing",true,[antialiasing])];
        var plan = target.Compile(output, profile.WithHdrColor(hdrColor), SkeletonCapabilities(cubeSampling: composer is not null), requirements);
        if (composer is not null)
        {
            if (plan.Composition is not { SceneId: SceneId, ViewId: "main" })
                throw new RenderContractException("SKELETON_SCENE_COMPOSITION_VIEW", "Declare geometry for AuthorShaderComposition.SceneId and view main.");
            composer.ValidateShadows(plan);
            if (!deferred && composer.Programs is not null)
                throw new RenderContractException("SKELETON_SCENE_COMPOSITION_MATERIAL", "Declare Forward material programs in MaterialModule. Composer material declarations are used to compile Deferred G-buffer programs.");
        }
        return plan;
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
            post.Program.NumericChecks == ShaderNumericChecks.PerNode,
            post.Program.UsesThreeGpuMath || plan.Passes.Any(pass => pass.Shader?.Program.UsesThreeGpuMath == true) ||
            forward.MaterialPrograms?.Programs.Values.Any(package => package.Fragment.UsesThreeGpuMath || package.Vertex.UsesThreeGpuMath) == true);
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

    /// <summary>Give renderers created by <see cref="CreateRenderer"/> a stencil buffer (<see cref="RenderPipelineSettings.Stencil"/>,
    /// Three.js <c>new WebGLRenderer({ stencil: true })</c>). A game skeleton sets it from hdr-forward stencil in skeleton-render-profile.txt.</summary>
    public bool Stencil { get; set; }

    /// <summary>Build Forward at an explicit scale, with linear HDR reconstructed before the custom DisplaySrgb output.</summary>
    public ForwardRenderer CreateRenderer(int width, int height, float renderScale = 1, bool presentation = false,
        bool development = false, bool profileInitialization = false, string? pipelineCacheDirectory = null)
        => CreateRendererCore(width, height, renderScale, presentation, development, profileInitialization, pipelineCacheDirectory);

#if SHADER_DEVELOPMENT_WORKER
    /// <summary>Prepare a drawing candidate with its own targets on the accepted window's logical device.</summary>
    public ForwardRenderer CreateDevelopmentCandidate(ForwardRenderer accepted, int width, int height,
        float renderScale, bool profileInitialization, string? pipelineCacheDirectory)
    {
        ArgumentNullException.ThrowIfNull(accepted);
        return CreateRendererCore(width, height, renderScale, true, true, profileInitialization, pipelineCacheDirectory, accepted);
    }
#endif

    private ForwardRenderer CreateRendererCore(int width, int height, float renderScale, bool presentation,
        bool development, bool profileInitialization, string? pipelineCacheDirectory
#if SHADER_DEVELOPMENT_WORKER
        , ForwardRenderer? developmentDonor = null
#endif
        )
    {
        if (!float.IsFinite(renderScale) || renderScale < 0.5f || renderScale > 1)
            throw new RenderContractException("COLOR_OUTPUT_DISPLAY_EXTENT_UNSUPPORTED", "AuthorRenderScale must be between 0.5 and 1.");
        var paths = development ? DevelopmentPipeline() : Pipeline;
        var settings = new RenderPipelineSettings(width, height, width, height) { Stencil = Stencil };
        if (renderScale != 1)
        {
            settings = settings with
            {
                RenderWidth = (int)MathF.Round(width * renderScale),
                RenderHeight = (int)MathF.Round(height * renderScale)
            };
            paths = paths with { UpscaleBeforeDisplay = paths.ColorPipeline?.HasDisplaySrgbOutput == true,
                PresentationUpscale = presentation ? RenderSpatialUpscale.Bilinear : null };
        }
#if SHADER_DEVELOPMENT_WORKER
        if (developmentDonor is not null)
        {
            try
            {
                (int Width, int Height)? extent = (width, height) == (1920, 1080) ? null : (width, height);
                return new ForwardRenderer(Forward, settings, paths, null, true, profileInitialization,
                    pipelineCacheDirectory, null, extent, developmentDonor);
            }
            catch (RenderContractException error) when (error.Code == "SHADER_DEV_SHARED_DEVICE_PROFILE")
            {
                // An incompatible device profile uses the established private renderer.
            }
        }
#endif
        if (presentation && (width != 1920 || height != 1080))
            return ForwardRenderer.CreateWindowPipeline(Forward, settings, paths, profileInitialization, pipelineCacheDirectory);
        return ForwardRenderer.CreatePipeline(Forward, settings, paths, gpuPresentation: presentation,
            profileInitialization: profileInitialization, pipelineCacheDirectory: pipelineCacheDirectory);
    }

    /// <summary>Use marked output in Windows development. ENGINE_DEV_NONFINITE=reject restores strict validation.</summary>
    public RenderPipelineShaderPaths DevelopmentPipeline()
        => usesThreeGpuMath && !ThreeGlslMath.CheckNonfinite ||
           string.Equals(Environment.GetEnvironmentVariable("ENGINE_DEV_NONFINITE"), "reject", StringComparison.OrdinalIgnoreCase)
            ? Pipeline
            : Pipeline with { DevelopmentNonfiniteCompute = Path.Combine(Path.GetDirectoryName(validator)!, "development-nonfinite.comp.spv") };

    /// <summary>Validate the first rendered frame once; exceptions remain observable to the caller.</summary>
    public void ValidateInitial(ForwardRenderer renderer)
    {
        if (validated) return;
        ValidateFrame(renderer);
    }

    /// <summary>Validate a rendered frame and record that the initial proof succeeded.</summary>
    public void ValidateFrame(ForwardRenderer renderer)
        => ValidateFrame(renderer, rejectMarkedOutput: false);

    /// <summary>When validating an unpublished candidate, require finite output even with development markers enabled.</summary>
    public void ValidateFrame(ForwardRenderer renderer, bool rejectMarkedOutput)
    {
        if (usesThreeGpuMath && !ThreeGlslMath.CheckNonfinite)
        {
            validated = true;
            return;
        }
        if (renderer.DevelopmentNonfiniteMarkers)
        {
            if (rejectMarkedOutput && renderer.FirstDevelopmentNonfinite is { } details)
                throw new RenderContractException("PIPELINE_NONFINITE_RESULT", details);
            return;
        }
        try { renderer.ValidatePipelineFiniteOutputs(validator); }
        catch(RenderContractException error) when(error.Code.StartsWith("PIPELINE_NONFINITE_RESULT",StringComparison.Ordinal))
        {
            string detail = error.Message == error.Code ? "" : error.Message[(error.Code.Length + 2)..] + " ";
            if (postPerNode)
                detail += "For GLSL post, ShaderNumericChecks.FinalOutput checks only the final value. ";
            detail += PerNodeHint;
            throw error.ShaderSource is { } source
                ? new RenderContractException(error.Code, detail, source, error.ShaderNodeId)
                : new RenderContractException(error.Code, detail);
        }
        validated = true;
    }
}
