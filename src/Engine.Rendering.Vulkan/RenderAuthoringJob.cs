using Engine.Rendering;
using System.Diagnostics;
using System.Numerics;

namespace Engine.Rendering.Vulkan;

/// <summary>Convenient authoring uses the same public graph and owned Cook products as advanced composition.</summary>
public sealed partial class RenderAuthoringComposer
{
    private readonly ShaderDevelopmentCooker cooker;
    private readonly CancellationToken cancellation;
    private readonly ShaderProgram? defaultSurface;
    private RenderDeferredPipelineDefinition? deferred;
    private readonly Dictionary<string, MaterialShaderPackage> programs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RenderDirectionalShadow> shadows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RenderDirectionalShadow> materialShadows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RenderAuthoredShaderInspection> shaderInspections = new(StringComparer.Ordinal);
    internal long InspectionTicks { get; private set; }
    internal int InspectionCount { get; private set; }
    internal RenderAuthoredShaderInspection[] ShaderInspections => shaderInspections.Values.ToArray();
    private void CaptureShader(string subject, ShaderProgram program,
        IReadOnlyDictionary<string, ColorSampleBinding>? samples = null, string budgetSource = "shader-program")
    {
        PendingShaderBudgetSource = null;
        LastShaderBudgetSource = budgetSource;
        long start = Stopwatch.GetTimestamp();
        try { shaderInspections[subject] = new(subject, program.EntryPoint, program.Stage, program.IrSha256,
            program.HasComponentAuthoringMetadata, ShaderAuthoringInspection.InspectCost(program),
            ShaderAuthoringInspection.InspectComponents(program)) { Capacity = program.Capacity, InputBudgetBytes = program.InputBudgetBytes, BudgetSource = budgetSource, NativeExpressions = ShaderAuthoringInspection.InspectNative(program), GlslControl = ShaderAuthoringInspection.InspectGlslControl(program), Bindings = samples is null ? [] : samples
                .Select(p => new RenderAuthoredResourceInspection(p.Key, p.Value.Kind, p.Value.Resource,
                    p.Value.Filter, p.Value.Address)).ToArray() }; }
        finally { InspectionTicks += Stopwatch.GetTimestamp() - start; InspectionCount++; }
    }
    internal string? Subject { get; private set; }
    internal string? PendingShaderBudgetSource { get; private set; }
    internal string? LastShaderBudgetSource { get; private set; }
    public RenderTargetCompositionBuilder Graph { get; } = new();
    public ColorPipelineBuilder Resources => Graph.Colors;
    /// <summary>Select the profile-owned final tone and explicit exposure; legacy tone settings are bypassed.</summary>
    public void SetToneMap(ToneMapOperator toneOperator,float exposure)
    {
        Subject="pass:user-target-tone";
        var program=RenderToneMapping.WithExposure(toneOperator,exposure);
        CaptureShader(Subject,program);
        Graph.SetToneMap(toneOperator,exposure,cooker);
    }
    /// <summary>Produce encoded sRGB for an explicitly authored display pass before profile FXAA.</summary>
    public RenderColor ToneMapForDisplay(string id, RenderColor input, ToneMapOperator? toneOperator = null, float exposure = 1f)
        => Graph.ToneMapForDisplay(id, input, cooker, toneOperator, exposure);
    /// <summary>Create a convenience shader using the scene's resource profile. The per-shader
    /// declaration limit is the existing fixed 2 MiB ShaderBudget, independent of scene input bytes.</summary>
    public RenderShaderBuilder CreateShaderBuilder(RenderShaderKind kind, string passId)
    {
        RenderCompositionDeclaration.Id(passId);
        Subject = "pass:user-" + passId;
        PendingShaderBudgetSource = Resources.ResourceProfile == RenderResourceProfile.DeviceBudget
            ? "scene-device-budget:default-shader-input" : null;
        return Resources.ResourceProfile == RenderResourceProfile.DeviceBudget
            ? new RenderShaderBuilder(kind, ShaderCapacity.DeviceBudget) { BudgetSource = "scene-device-budget:default-shader-input" }
            : new RenderShaderBuilder(kind) { BudgetSource = "legacy-shader-default" };
    }
    /// <summary>Release the bounded development Cook cache at an explicit authoring
    /// phase boundary. Previously returned owned packages and graph declarations remain
    /// valid; later repeated recipes may load from disk or compile again. No files,
    /// runtime GPU resources, counters or pipeline declarations are removed.</summary>
    public void ReleaseCookCache()=>cooker.BeginJob();
    internal RenderAuthoringComposer(ShaderDevelopmentCooker cooker, CancellationToken cancellation,ShaderProgram? defaultSurface=null)
    { this.cooker = cooker; this.cancellation = cancellation;this.defaultSurface=defaultSurface; }
    public RenderForwardOutputs Forward(string id, string sceneId, string viewId) => Graph.Forward(id, sceneId, viewId);
    /// <summary>Explicit late premultiplied raster over the author's current HDR result, using the primary opaque depth.</summary>
    public RenderColor PremultipliedLayer(string id,RenderColor input,RenderDepth depth,RenderSceneSelection selection)
    {
        if(deferred is null)throw new RenderContractException("PREMULTIPLIED_LAYER_DEFERRED_REQUIRED");
        return Resources.PremultipliedLayer(id,input,depth,selection);
    }
    /// <summary>Cook registered lighting-free Material surfaces and connect explicit same-pixel HDR lighting. Register Material programs before calling this producer.</summary>
    public RenderDeferredOutputs Deferred(string id,string sceneId,string viewId,RenderGBufferLightingDefinition lighting,
        long memoryBudget=RenderDeferredPipelineDefinition.DefaultMemoryBudget,ShaderProgram? defaultSurface=null,
        IReadOnlyDictionary<string,RenderGBufferLightingDefinition>? outputs=null,
        RenderDeferredGuideStorage guideStorage=RenderDeferredGuideStorage.Decoded,
        IReadOnlyList<RenderDeferredLayerAuthoringDefinition>? layers=null)
    {
        ArgumentNullException.ThrowIfNull(lighting);Subject="deferred:"+id;
        if(programs.Values.Any(p=>p.Fragment.HasGlslTranslucentMaterial))
            throw new RenderContractException("MATERIAL_GLSL_TRANSLUCENT_DEFERRED_UNSUPPORTED",MaterialShaderAuthoring.GlslTranslucentSupport);
        if(programs.Values.Any(p=>MaterialSceneSampling.UsesScene(p.Fragment)))
            throw new RenderContractException("PREMULTIPLIED_LAYER_TEMPORAL_OR_OPAQUE_SAMPLE_UNSUPPORTED",MaterialSceneSampling.ForwardSupport);
        if(programs.Values.Any(p=>p.Vertex.HasGlslVertex))
            throw new RenderContractException("GBUFFER_VERTEX_UNSUPPORTED",ShaderGlslVaryings.ForwardSupport);
        CaptureShader(Subject + "/lighting", lighting.Program);
        var selectedSurface = defaultSurface ?? this.defaultSurface ?? MaterialShaderAuthoring.SurfaceFragment();
        CaptureShader(Subject + "/default-surface", selectedSurface);
        foreach(var shadow in lighting.Binding.Shadows.Values)
            if(!shadows.TryGetValue(shadow.Id,out var declared)||!ReferenceEquals(declared,shadow))throw new RenderContractException("RENDER_SHADOW_OWNER");
        var geometry=cooker.CookGBuffer(selectedSurface,lighting.Layout,cancellation:cancellation).Package;
        var named=new Dictionary<string,RenderGBufferPackage>(StringComparer.Ordinal);
        foreach(var program in programs)if(!MaterialShaderAuthoring.IsPremultiplied(program.Value.Fragment))named.Add(program.Key,cooker.CookGBuffer(program.Value.Fragment,lighting.Layout,cancellation:cancellation).Package);
        var light=cooker.CookGBufferLighting(lighting,cancellation).Package;
        var guides=guideStorage==RenderDeferredGuideStorage.Decoded?cooker.CookGBufferLighting(RenderDeferredGuidesAuthoring.Definition(lighting.Layout),cancellation).Package:null;
        var extra=new Dictionary<string,RenderDeferredLightingOutput>(StringComparer.Ordinal);
        if((outputs?.Count??0)>RenderDeferredLightingOutput.MaximumOutputs)throw new RenderContractException("DEFERRED_OUTPUT_CAPACITY");
        foreach(var pair in outputs??new Dictionary<string,RenderGBufferLightingDefinition>())
        {
            RenderCompositionDeclaration.Id(pair.Key);
            if(pair.Value is null||pair.Value.Layout.ContentSha256!=lighting.Layout.ContentSha256)throw new RenderContractException("DEFERRED_LAYOUT_MISMATCH: "+pair.Key);
            foreach(var shadow in pair.Value.Binding.Shadows.Values)
                if(!shadows.TryGetValue(shadow.Id,out var declared)||!ReferenceEquals(declared,shadow))throw new RenderContractException("RENDER_SHADOW_OWNER");
            Subject="deferred-output:"+pair.Key;
            CaptureShader(Subject, pair.Value.Program);
            extra.Add(pair.Key,new(pair.Key,cooker.CookGBufferLighting(pair.Value,cancellation).Package,pair.Value.Binding));
        }
        var layerDefinitions=new Dictionary<string,RenderDeferredLayerDefinition>(StringComparer.Ordinal);
        if((layers?.Count??0)>RenderDeferredLayerDefinition.MaximumLayers)throw new RenderContractException("DEFERRED_LAYER_CAPACITY");
        foreach(var layer in layers??Array.Empty<RenderDeferredLayerAuthoringDefinition>())
        {
            if(layer is null||layer.Lighting is null||layer.Selection is null||layerDefinitions.ContainsKey(layer.Id))throw new RenderContractException("DEFERRED_LAYER_ID");
            foreach(var shadow in layer.Lighting.Binding.Shadows.Values)
                if(!shadows.TryGetValue(shadow.Id,out var declared)||!ReferenceEquals(declared,shadow))throw new RenderContractException("RENDER_SHADOW_OWNER");
            Subject="deferred-layer:"+layer.Id;
            CaptureShader(Subject + "/lighting", layer.Lighting.Program);
            if(layer.Lighting.Layout.ContentSha256==lighting.Layout.ContentSha256)
                layerDefinitions.Add(layer.Id,new(layer.Id,layer.Selection,cooker.CookGBufferLighting(layer.Lighting,cancellation).Package,layer.Lighting.Binding));
            else
            {
                // The author selected a different layer layout. Re-cook the identical
                // Material surfaces for that explicit packing; no fields are silently
                // removed and the primary packages keep their original byte path.
                var layerGeometry=cooker.CookGBuffer(defaultSurface??this.defaultSurface??MaterialShaderAuthoring.SurfaceFragment(),layer.Lighting.Layout,cancellation:cancellation).Package;
                var layerPrograms=new Dictionary<string,RenderGBufferPackage>(StringComparer.Ordinal);
                foreach(var program in programs)if(!MaterialShaderAuthoring.IsPremultiplied(program.Value.Fragment))layerPrograms.Add(program.Key,cooker.CookGBuffer(program.Value.Fragment,layer.Lighting.Layout,cancellation:cancellation).Package);
                layerDefinitions.Add(layer.Id,new(layer.Id,layer.Selection,cooker.CookGBufferLighting(layer.Lighting,cancellation).Package,
                    layer.Lighting.Binding,layerGeometry,layerPrograms,Resources.SceneScaleBudget));
            }
        }
        var definition=new RenderDeferredPipelineDefinition(id,sceneId,viewId,geometry,light,lighting.Binding,named,memoryBudget,guides,extra,guideStorage,layerDefinitions,Resources.SceneScaleBudget);
        var result=Graph.Deferred(id,sceneId,viewId,definition);deferred=definition;return result;
    }
    /// <summary>Declare an owned depth producer. Bind its typed handle in Material, Color or numerical Compute.</summary>
    public RenderDirectionalShadow DirectionalShadow(string id,string sceneId,RenderLight light,Matrix4x4 viewProjection,int size,float depthBias=.001f,int pcfRadius=1,RenderShadowFilter filter=RenderShadowFilter.Nearest)
    {
        var shadow=new RenderDirectionalShadow(id,sceneId,light,viewProjection,size,depthBias,pcfRadius,filter);
        return DirectionalShadow(shadow);
    }
    /// <summary>Register the author's immutable directional shadow declaration, shared by Scene material
    /// bindings and same-view lighting. Binding an equal but different instance is still refused.</summary>
    public RenderDirectionalShadow DirectionalShadow(RenderDirectionalShadow shadow)
    {
        ArgumentNullException.ThrowIfNull(shadow);Subject="shadow:"+shadow.Id;RenderDirectionalShadow.RejectForwardDrawOptions(shadow,"a render authoring job");
        if(shadows.ContainsKey(shadow.Id))throw new RenderContractException("RENDER_SHADOW_ID");
        if(shadows.Count>=1)throw new RenderContractException("RENDER_SHADOW_CAPACITY");
        shadows.Add(shadow.Id,shadow);return shadow;
    }
    /// <summary>Declare one owned directional producer with independent depth maps and an explicit selection View. Refit and apply a candidate when changing that View.</summary>
    public RenderDirectionalShadow DirectionalCascades(string id,string sceneId,RenderLight light,ForwardCamera selectionView,
        IReadOnlyList<RenderShadowCascade> cascades,float blendFraction=.1f,RenderShadowFilter filter=RenderShadowFilter.Nearest)
    {
        Subject="shadow:"+id;
        var shadow=new RenderDirectionalShadow(id,sceneId,light,selectionView,cascades,blendFraction,filter);
        if(shadows.ContainsKey(id))throw new RenderContractException("RENDER_SHADOW_ID");
        if(shadows.Count>=RenderDirectionalShadow.MaximumMaps)throw new RenderContractException("RENDER_SHADOW_CAPACITY");
        shadows.Add(id,shadow);return shadow;
    }
    public RenderColor Color(string id, RenderColor input, RenderShaderDefinition shader, RenderColor? auxiliary = null)
    {
        Subject = "pass:user-" + id;
        ArgumentNullException.ThrowIfNull(shader); CaptureShader(Subject, shader.Program, shader.Samples, shader.BudgetSource);
        if (shader.Kind != RenderShaderKind.Color) throw new RenderContractException("AUTHORING_SHADER_KIND");
        ValidateSampleShadows(shader);var package = cooker.Cook(shader, cancellation).Package;
        var output = Resources.Shader(id, input, package, shader.Uniforms, auxiliary, shader.Samples);
        foreach(var clock in shader.HistoryClockUniforms)Resources.HistoryClock("user-"+id,clock);
        foreach(var stateInput in shader.NumericHistoryInputUniforms)Resources.NumericHistoryInput("user-"+id,stateInput);
        return output;
    }
    public void Compute(string id, RenderStorageBuffer output, RenderShaderDefinition shader)
        =>Compute(id,output,shader,RenderComputeUpdateMode.EveryFrame);
    public void Compute(string id, RenderStorageBuffer output, RenderShaderDefinition shader, RenderComputeUpdateMode updateMode)
    {
        Subject = "pass:user-" + id;
        ArgumentNullException.ThrowIfNull(shader); CaptureShader(Subject, shader.Program, shader.Samples, shader.BudgetSource);
        if (shader.Kind != RenderShaderKind.Compute) throw new RenderContractException("AUTHORING_SHADER_KIND");
        ValidateSampleShadows(shader);var package = cooker.Cook(shader, output,cancellation).Package;
        Resources.Compute(id, package, output, updateMode, shader.Uniforms, shader.Samples);
        foreach(var clock in shader.HistoryClockUniforms)Resources.HistoryClock("user-"+id,clock);
        foreach(var stateInput in shader.NumericHistoryInputUniforms)Resources.NumericHistoryInput("user-"+id,stateInput);
    }
    public void ComputePair(string id,RenderShaderDefinition shader,RenderComputeOutputBinding first,RenderComputeOutputBinding second,RenderComputeUpdateMode updateMode=RenderComputeUpdateMode.EveryFrame)
        => ComputeOutputs(id, shader, [first, second], updateMode);

    /// <summary>Link a numerical MRT program to all of its ordered RGBA32Float destinations.</summary>
    public void ComputeOutputs(string id, RenderShaderDefinition shader, IReadOnlyList<RenderComputeOutputBinding> outputs, RenderComputeUpdateMode updateMode = RenderComputeUpdateMode.EveryFrame)
    {
        Subject="pass:user-"+id;ArgumentNullException.ThrowIfNull(shader);ArgumentNullException.ThrowIfNull(outputs);
        CaptureShader(Subject, shader.Program, shader.Samples, shader.BudgetSource);
        if(shader.Kind!=RenderShaderKind.Compute)throw new RenderContractException("AUTHORING_SHADER_KIND");
        ValidateSampleShadows(shader);var package=cooker.Cook(shader,RenderBufferFormat.Rgba32Float,cancellation).Package;
        Resources.ComputeOutputs(id,package,outputs,updateMode,shader.Uniforms,shader.Samples);
        foreach(var clock in shader.HistoryClockUniforms)Resources.HistoryClock("user-"+id,clock);
        foreach(var stateInput in shader.NumericHistoryInputUniforms)Resources.NumericHistoryInput("user-"+id,stateInput);
    }
    public MaterialProgramBinding Material(string id, RenderShaderDefinition shader)
        =>Material(id,shader,null,null);
    /// <summary>Register a material with an authored local vertex program and its additional uniform values.</summary>
    public MaterialProgramBinding Material(string id, RenderShaderDefinition shader,ShaderProgram? vertex,IReadOnlyDictionary<string,float[]>? vertexUniforms)
        => Material(id,shader,vertex,vertexUniforms,null);

    /// <summary>Bind vertex field samplers to current CPU data textures or GLSL targets. Shared names use the same binding in both stages.</summary>
    public MaterialProgramBinding Material(string id, RenderShaderDefinition shader,ShaderProgram? vertex,
        IReadOnlyDictionary<string,float[]>? vertexUniforms,IReadOnlyDictionary<string,ColorSampleBinding>? vertexFields)
        => Material(id, shader, default, vertex, vertexUniforms, vertexFields);

    /// <summary>Register a material program with the raster state used by its Forward material.</summary>
    public MaterialProgramBinding Material(string id, RenderShaderDefinition shader, ForwardRasterState rasterState,
        ShaderProgram? vertex = null, IReadOnlyDictionary<string,float[]>? vertexUniforms = null,
        IReadOnlyDictionary<string,ColorSampleBinding>? vertexFields = null)
    {
        Subject = "material-program:" + id;
        ArgumentNullException.ThrowIfNull(shader); CaptureShader(Subject, shader.Program, shader.Samples, shader.BudgetSource);
        if(deferred is not null)throw new RenderContractException("DEFERRED_MATERIAL_REGISTRATION_ORDER");
        if (shader.Kind != RenderShaderKind.Material) throw new RenderContractException("AUTHORING_SHADER_KIND");
        if (vertex is null && vertexFields?.Count>0)
            throw new RenderContractException("MATERIAL_GLSL_VERTEX_FIELD_SOURCE","Supply a GLSL vertex program for the vertex field bindings.");
        // Validate the public ID and binding before invoking the compiler.
        var binding = shader.MaterialBinding(id);
        if(vertex is not null)
        {
            var values=binding.Uniforms.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
            foreach(var p in vertexUniforms??new Dictionary<string,float[]>())
            {
                if(values.TryGetValue(p.Key,out var existing)&&!existing.SequenceEqual(p.Value))throw new RenderContractException("MATERIAL_UNIFORM_BINDING",$"Uniform {p.Key} has different vertex and fragment values.");
                values[p.Key]=p.Value;
            }
            binding=binding.WithUniforms(values);
            if(vertex.UsesGlslVertexFields||vertexFields?.Count>0)
            {
                var fields=binding.Fields.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
                var reads=MaterialShaderAuthoring.FieldResources(vertex).Select(r=>r.Name).ToHashSet(StringComparer.Ordinal);
                foreach(var (name,sample) in vertexFields??new Dictionary<string,ColorSampleBinding>())
                {
                    if(!reads.Contains(name)||sample?.BufferProducer is not {} source||
                       source.DataTexture is null&&!source.IsDeclaredGlslTarget)
                        throw new RenderContractException("MATERIAL_GLSL_VERTEX_FIELD_SOURCE","Bind vertex sampler '"+name+"' to a CPU data texture or a GLSL target in the current plan.");
                    var value=new RenderMaterialFieldBinding(source.ResourceId,source.Extent.Width,source.Extent.Height,sample.Filter,sample.Address);
                    if(fields.TryGetValue(name,out var existing))
                    {
                        if(existing!=value||!ReferenceEquals(source,shader.Samples[name].BufferProducer))
                            throw new RenderContractException("MATERIAL_FIELD_DECLARATION_MISMATCH","Vertex and fragment must use the same source, filter and address for '"+name+"'.");
                    }
                    else fields.Add(name,value);
                }
                foreach(var name in reads)
                {
                    var source=vertexFields?.GetValueOrDefault(name)?.BufferProducer??shader.Samples.GetValueOrDefault(name)?.BufferProducer;
                    if(source is null||source.DataTexture is null&&!source.IsDeclaredGlslTarget)
                        throw new RenderContractException("MATERIAL_GLSL_VERTEX_FIELD_SOURCE","Bind vertex sampler '"+name+"' to a CPU data texture or a GLSL target in the current plan.");
                }
                if(!MaterialShaderAuthoring.UsesDeviceAbi(shader.Program)&&fields.Count>MaterialProgramBinding.MaximumFields)
                    MaterialShaderAuthoring.Validate(shader.Program,vertex);
                binding=binding.WithFields(fields);
            }
            MaterialShaderAuthoring.ValidateBindingForMaterial(shader.Program, vertex, binding,
                projectedMip: cooker.ShadowDepth == ShadowDepthMode.CoverageProjectedMip && MaterialShaderAuthoring.CastsMaskedShadow(shader.Program));
        }
        foreach(var shadow in binding.Shadows.Values)
            if(!shadows.TryGetValue(shadow.Id,out var declared)||!ReferenceEquals(declared,shadow))throw new RenderContractException("RENDER_SHADOW_OWNER");
        if (programs.ContainsKey(id)) throw new RenderContractException("MATERIAL_PROGRAM_ID");
        if (Resources.SceneScaleBudget is null&&programs.Count >= MaterialProgramLibrary.MaximumPrograms) throw new RenderContractException("MATERIAL_PROGRAM_CAPACITY");
        foreach(var sample in shader.Samples.Where(p=>p.Value.BufferProducer is not null))
            Resources.MaterialField(id,sample.Key,sample.Value.BufferProducer!,sample.Value.Filter,sample.Value.Address);
        if(vertexFields is not null)
            foreach(var (name,sample) in vertexFields)
                if(!shader.Samples.ContainsKey(name))
                    Resources.MaterialField(id,name,sample.BufferProducer!,sample.Filter,sample.Address);
        programs.Add(id, cooker.CookMaterial(shader.Program, rasterState, UseSceneLighting, UseLocalShadows, vertex, cancellation, screenData:true).Package);
        foreach(var shadow in binding.Shadows.Values)materialShadows.TryAdd(shadow.Id,shadow);
        return binding;
    }
    /// <summary>Cook GLSL material products that can receive the additional Forward scene lights.</summary>
    public bool UseSceneLighting { get; set; }
    /// <summary>Cook GLSL material products that can receive point and spot shadows.</summary>
    public bool UseLocalShadows { get; set; }
    // Deferred owns its lighting maps in Definition.Binding. Do not also create legacy Forward shadow producers for those maps.
    internal MaterialProgramLibrary? Programs => programs.Count == 0 ? null : new(programs,shadows:deferred is null?shadows:materialShadows,defaults:null,deviceBudget:Resources.SceneScaleBudget);
    private void ValidateSampleShadows(RenderShaderDefinition shader)
    {foreach(var sample in shader.Samples.Values)if(sample.ShadowProducer is {} shadow&&(!shadows.TryGetValue(shadow.Id,out var declared)||!ReferenceEquals(declared,shadow)))throw new RenderContractException("RENDER_SHADOW_OWNER");}
    internal void ValidateShadows(ColorPipelinePlan plan)
    {
        foreach(var shadow in shadows.Values)
            if(plan.Composition?.SceneId!=shadow.SceneId)throw new RenderContractException("RENDER_SHADOW_SCENE");
        if(shadows.Count>0&&programs.Count==0&&plan.Deferred is null&&!plan.UsesGenericShadows)throw new RenderContractException("RENDER_SHADOW_PROGRAM_REQUIRED");
    }
}

public sealed record RenderAuthoringBuildResult(bool Succeeded, ColorPipelinePlan? Plan, MaterialProgramLibrary? MaterialPrograms,
    RenderingAuthoringDiagnostic[] Diagnostics, int CookCount, int CacheHits)
{
    /// <summary>CacheHits is the existing in-memory count. These fields report this job's persistent cache activity separately.</summary>
    public int PersistentCacheHits { get; init; }
    public int PersistentCacheMisses { get; init; }
    public int PersistentCacheOversizeWrites { get; init; }
    public string? PersistentCacheOversizeDiagnostic { get; init; }
    /// <summary>CPU wall time. Inspection is nested inside Compose; never add it twice.</summary>
    public RenderAuthoringCpuTiming? CpuTiming { get; init; }
    /// <summary>Development diagnostics captured before Cook; independent of Plan/IR serialization.</summary>
    private readonly RenderAuthoredShaderInspection[] shaderInspections = [];
    public RenderAuthoredShaderInspection[] ShaderInspections {
        get => shaderInspections.Select(RenderAuthoredShaderInspection.Copy).ToArray();
        init => shaderInspections = value.Select(RenderAuthoredShaderInspection.Copy).ToArray();
    }
    public ColorPipelinePlan RequirePlan() => Plan ?? throw new RenderContractException(Diagnostics.FirstOrDefault()?.Code ?? "AUTHORING_PLAN_MISSING");
}
public sealed record RenderAuthoringCpuTiming(double ComposeMilliseconds, double TargetCompileMilliseconds,
    double MaterialLibraryMilliseconds, double InspectionMilliseconds, int InspectionCount,
    double ResultInspectionCopyMilliseconds, double TotalMilliseconds);
public sealed record RenderAuthoringApplyResult(bool Applied, long Revision, RenderAuthoringBuildResult? Build,
    PipelineApplyResult? Application, RenderingAuthoringDiagnostic[] Diagnostics);

/// <summary>Synchronous one-owner development operation; no Compiler or LLM dependency is added to Runtime restore.</summary>
public sealed partial class RenderAuthoringJob
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly ShaderDevelopmentCooker cooker;
    public RenderAuthoringJob(ShaderDevelopmentCooker cooker) { ArgumentNullException.ThrowIfNull(cooker); this.cooker = cooker; }
    private void Own() { if (Environment.CurrentManagedThreadId != owner) throw new RenderContractException("AUTHORING_THREAD"); }
    public PipelineDevelopmentSession CreateSession(ForwardShaderPaths basePaths, RenderPipelineSettings settings, RenderPipelineShaderPaths effects)
    {
        Own(); var material = basePaths.MaterialPackage ?? cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(),screenData:true).Package;
        return new(basePaths with { MaterialPackage = material }, settings, effects);
    }
    public RenderAuthoringBuildResult Build(Func<RenderAuthoringComposer, RenderColor> compose, RenderTargetProfile profile,
        RenderDeviceCapabilities capabilities, IEnumerable<RenderRequirement>? requirements = null, CancellationToken cancellation = default,
        ShaderProgram? defaultSurface = null)
    {
        Own(); ArgumentNullException.ThrowIfNull(compose); int cooked = cooker.CookCount, hits = cooker.CacheHits;
        int diskHits=cooker.PersistentCacheHits,diskMisses=cooker.PersistentCacheMisses,oversize=cooker.PersistentCacheOversizeWrites;
        using var notices = cooker.CollectOversizeNotices();
        var builder = new RenderAuthoringComposer(cooker, cancellation,defaultSurface);
        long begin = Stopwatch.GetTimestamp(), stage = begin;
        double composeMilliseconds = 0, targetMilliseconds = 0, libraryMilliseconds = 0;
        int currentStage = 1;
        RenderAuthoringBuildResult Finish(RenderAuthoringBuildResult result)
        {
            long copyStart = Stopwatch.GetTimestamp();
            var copied = result with { ShaderInspections = builder.ShaderInspections, Diagnostics = result.Diagnostics.Concat(notices.Notices).ToArray(),
                PersistentCacheHits=cooker.PersistentCacheHits-diskHits,PersistentCacheMisses=cooker.PersistentCacheMisses-diskMisses,
                PersistentCacheOversizeWrites=cooker.PersistentCacheOversizeWrites-oversize,
                PersistentCacheOversizeDiagnostic=cooker.PersistentCacheOversizeWrites>oversize?cooker.PersistentCacheLastOversizeDiagnostic:null };
            double copiedMilliseconds = Stopwatch.GetElapsedTime(copyStart).TotalMilliseconds;
            return copied with { CpuTiming = new(composeMilliseconds, targetMilliseconds, libraryMilliseconds,
                builder.InspectionTicks * 1000d / Stopwatch.Frequency, builder.InspectionCount,
                copiedMilliseconds, Stopwatch.GetElapsedTime(begin).TotalMilliseconds) };
        }
        try
        {
            cancellation.ThrowIfCancellationRequested(); var output = compose(builder); cancellation.ThrowIfCancellationRequested();
            composeMilliseconds = Stopwatch.GetElapsedTime(stage).TotalMilliseconds; currentStage = 2; stage = Stopwatch.GetTimestamp();
            var plan = builder.Graph.Compile(output, profile, capabilities, requirements);builder.ValidateShadows(plan);
            targetMilliseconds = Stopwatch.GetElapsedTime(stage).TotalMilliseconds; currentStage = 3; stage = Stopwatch.GetTimestamp();
            var programs = builder.Programs;
            libraryMilliseconds = Stopwatch.GetElapsedTime(stage).TotalMilliseconds; currentStage = 0;
            return Finish(new(true, plan, programs, [], cooker.CookCount - cooked, cooker.CacheHits - hits));
        }
        catch (Exception e) when (Recoverable(e))
        {
            double failedMilliseconds = Stopwatch.GetElapsedTime(stage).TotalMilliseconds;
            if (currentStage == 1) composeMilliseconds = failedMilliseconds;
            else if (currentStage == 2) targetMilliseconds = failedMilliseconds;
            else if (currentStage == 3) libraryMilliseconds = failedMilliseconds;
            var diagnostic = RenderingAuthoringDiagnostics.FromException(e, builder.Subject, target: profile.Target,
                connectionPath: builder.Subject is { } subject ? [subject] : []);
            if (e is RenderContractException { Code: "DEVICE_BUDGET_INPUT" } && builder.PendingShaderBudgetSource is { } source)
                diagnostic = diagnostic with { Message = diagnostic.Message + "; shader budget source=" + source };
            if (diagnostic.Code == "SHADER_SOURCE_BOUNDS" && builder.LastShaderBudgetSource is { } shaderSource)
                diagnostic = diagnostic with { Hint = (diagnostic.Hint ?? "") + "; shader budget source=" + shaderSource };
            return Finish(new(false, null, null, [diagnostic], cooker.CookCount - cooked, cooker.CacheHits - hits));
        }
    }
    public RenderAuthoringApplyResult TryApply(PipelineDevelopmentSession session, long expectedRevision, RenderSceneFrame scene,
        string sceneId, RenderPipelineSettings settings, RenderPipelineShaderPaths effects,
        Func<RenderAuthoringComposer, RenderColor> compose, RenderTargetProfile profile,
        IEnumerable<RenderRequirement>? requirements = null, CancellationToken cancellation = default)
    {
        Own(); if (expectedRevision != session.Revision)
            return new(false, session.Revision, null, null, [RenderingAuthoringDiagnostics.Create("PIPELINE_REVISION_CONFLICT",
                "The active rendering revision changed; inspect it before applying this candidate.", expected: expectedRevision.ToString(),
                actual: session.Revision.ToString(), revision: session.Revision)]);
        bool sceneLighting = scene.HasAdditionalLighting;
        bool localShadows = scene.HasLocalShadows;
        var build = Build(builder =>
        {
            builder.UseSceneLighting = sceneLighting;
            builder.UseLocalShadows = localShadows;
            return compose(builder);
        }, profile, session.Capabilities, requirements, cancellation, session.MaterialPackage?.Fragment);
        if (!build.Succeeded) return new(false, session.Revision, build, null, build.Diagnostics);
        if (cancellation.IsCancellationRequested)
            return new(false, session.Revision, build, null, [RenderingAuthoringDiagnostics.Create("AUTHORING_CANCELLED", "Candidate was cancelled before GPU application.", revision: session.Revision)]);
        var applied = session.TryApplyAuthoring(expectedRevision, build.RequirePlan(), settings, effects, scene, sceneId, build.MaterialPrograms);
        var diagnostics = applied.Applied ? Array.Empty<RenderingAuthoringDiagnostic>() : applied.AuthoringDiagnostics.Length>0?applied.AuthoringDiagnostics:[RenderingAuthoringDiagnostics.Create(applied.Code ?? "AUTHORING_APPLY_FAILED",
            "The candidate was rejected. The previous renderer and warm History were retained.", subject: sceneId, revision: applied.Revision,
            target: profile.Target, connectionPath: ["scene:" + sceneId])];
        if(!applied.Applied)
        {
            var passes=build.RequirePlan().Passes;
            diagnostics=diagnostics.Select(d=>
            {
                if(!d.Code.Contains("NONFINITE",StringComparison.Ordinal))return d;
                const string resourceMarker="resource=";
                int resourceIndex=d.Code.IndexOf(resourceMarker,StringComparison.Ordinal);
                string? resource=resourceIndex<0?null:d.Code[(resourceIndex+resourceMarker.Length)..];
                bool Matches(ColorPassDefinition p) => d.Subject=="pass:"+p.Id||resource is not null&&p.Writes(resource)
                    ||d.ConnectionPath.Any(x=>x.StartsWith("resource:",StringComparison.Ordinal)&&p.Writes(x[9..]));
                var glslSource = passes.FirstOrDefault(p => p.Shader?.Program.IsGlslPass == true && Matches(p))?.Shader?.Program.GlslPassSource;
                if (glslSource is not null) d = d with { Source = glslSource };
                bool perNode = passes.Any(p => p.Shader?.Program.NumericChecks == ShaderNumericChecks.PerNode && Matches(p));
                if(!perNode)return d;
                const string hint="For a GLSL output, new RenderShaderBuilder(kind, capacity, ShaderNumericChecks.FinalOutput) or new ShaderGraphBuilder(capacity, ShaderNumericChecks.FinalOutput) checks only the final value; use PerNode to locate intermediate NaN.";
                return d with { Hint=string.IsNullOrEmpty(d.Hint)?hint:d.Hint+" "+hint };
            }).ToArray();
        }
        return new(applied.Applied, applied.Revision, build, applied, diagnostics);
    }
    /// <summary>Validated value update: the identical program/ABI is required. This does not evaluate arbitrary shader outputs.</summary>
    public long SetParameters(PipelineDevelopmentSession session, long expectedRevision, string passId, RenderShaderDefinition values)
    { Own(); return session.SetParameters(expectedRevision, passId, values); }
    public long SetDeferredLighting(PipelineDevelopmentSession session,long expectedRevision,RenderGBufferLightingDefinition values)
    {Own();return session.SetDeferredLighting(expectedRevision,values);}
    /// <summary>Explicit current Shadow value update; the existing compiled programs and native map layout remain accepted.</summary>
    public long SetDirectionalShadowValues(PipelineDevelopmentSession session,long expectedRevision,RenderDirectionalShadow values,RenderSceneFrame? frame=null)
    {Own();return session.SetDirectionalShadowValues(expectedRevision,values,frame);}
    /// <summary>Save the current accepted program library and current values, not the originally authored defaults.</summary>
    public byte[] SaveCurrent(PipelineDevelopmentSession session, RenderPipelineSettings settings, ForwardShaderPaths basePaths, string effectsPath)
    {
        Own(); if (settings != session.Settings) throw new RenderContractException("AUTHORING_SAVE_SETTINGS");
        var active=session.ActiveForward;
        if (basePaths.Vertex!=active.Vertex||basePaths.Fragment!=active.Fragment||basePaths.ShadowVertex!=active.ShadowVertex
            ||basePaths.UiVertex!=active.UiVertex||basePaths.UiFragment!=active.UiFragment||basePaths.ReflectionJson!=active.ReflectionJson
            ||effectsPath!=session.ActiveEffects.EffectsCompute) throw new RenderContractException("AUTHORING_SAVE_RESOURCES");
        var material = session.MaterialPackage ?? throw new RenderContractException("AUTHORING_SAVE_MATERIAL_REQUIRED");
        return DevelopmentPipelinePackage.CreateAccepted(material, settings, active, session.ActiveEffects, session.ExportColorPipeline(), session.MaterialPrograms);
    }
    public byte[] SaveCurrent(PipelineDevelopmentSession session)
    { Own(); return SaveCurrent(session, session.Settings, session.ActiveForward, session.ActiveEffects.EffectsCompute); }
    private static bool Recoverable(Exception e) => e is ShaderBuildException or RenderContractException or IOException or InvalidDataException
        or System.Text.Json.JsonException or InvalidOperationException or ArgumentException or OperationCanceledException;
}
