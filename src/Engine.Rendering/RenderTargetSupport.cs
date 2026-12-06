using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>Static pass requirements supplied by authoring or an adapter. Counts are declared bindings, not a GPU query.</summary>
public sealed record RenderTargetPassCheck(string Id, string Kind, string[] RequiredFeatures,
    ShaderProgram? Program = null, int? StorageBufferBindings = null);

/// <summary>Conservative declared stage bindings, before compiler optimization or any device query.</summary>
public sealed record RenderTargetStorageBufferBudget(string PassId, string? Stage, int WrapperBindings,
    string[] NamedResources, int MotionTableBindings, int CallerDeclaredBindings, int DeclaredBindings, int? Limit)
{
    public string? ResourceLayoutAbi { get; init; }
    public int? LogicalDeclaredBindings { get; init; }
    public int? PhysicalNamedBindings { get; init; }
}

/// <summary>Owned requirements for a dry target check. An execution profile identifies an existing specific host integration.</summary>
public sealed class RenderTargetCheckRequest
{
    private readonly RenderTargetPassCheck[] passes;
    private readonly RenderTargetFeatureRequirement[] requiredFeatures;
    public RenderTargetPassCheck[] Passes => passes.Select(p => p with { RequiredFeatures = p.RequiredFeatures.ToArray() }).ToArray();
    public RenderTargetFeatureRequirement[] RequiredFeatures => requiredFeatures.ToArray();
    public string? ExecutionProfile { get; }
    public RenderTargetCheckRequest(IEnumerable<RenderTargetPassCheck> passes,
        IEnumerable<RenderTargetFeatureRequirement>? requiredFeatures = null, string? ExecutionProfile = null)
    {
        ArgumentNullException.ThrowIfNull(passes);
        this.passes = passes.Take(97).Select(p => p is null || p.RequiredFeatures is null
            ? throw new RenderContractException("TARGET_CHECK_PASS") : p with { RequiredFeatures = p.RequiredFeatures.ToArray() }).ToArray();
        if (this.passes.Length > 96) throw new RenderContractException("TARGET_CHECK_PASS_CAPACITY");
        if (this.passes.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != this.passes.Length) throw new RenderContractException("TARGET_CHECK_PASS_DUPLICATE");
        foreach (var pass in this.passes)
        {
            if (pass.Id is not { Length: > 0 and <= 128 } || pass.Kind is not { Length: > 0 and <= 64 } || pass.RequiredFeatures.Length > 64 || pass.StorageBufferBindings is < 0 or > 1024)
                throw new RenderContractException("TARGET_CHECK_PASS");
            if (pass.RequiredFeatures.Distinct(StringComparer.Ordinal).Count() != pass.RequiredFeatures.Length) throw new RenderContractException("TARGET_CHECK_FEATURE_DUPLICATE");
            foreach (string feature in pass.RequiredFeatures) RenderAuthoringBuilder.Identifier(feature);
        }
        // Common author requirements (64) plus independently generated mesh subjects (16).
        this.requiredFeatures = requiredFeatures?.Take(81).ToArray() ?? [];
        if (this.requiredFeatures.Length > 80) throw new RenderContractException("TARGET_CHECK_FEATURE_CAPACITY");
        foreach (var feature in this.requiredFeatures)
        {
            if (feature is null || feature.Subject is not { Length: > 0 and <= 1024 }) throw new RenderContractException("TARGET_CHECK_FEATURE");
            RenderAuthoringBuilder.Identifier(feature.Feature);
        }
        if (ExecutionProfile is not null) RenderAuthoringBuilder.Identifier(ExecutionProfile);
        this.ExecutionProfile = ExecutionProfile;
    }
}

/// <summary>Engine software coverage only. A positive static check is neither a compiler run nor device certification.</summary>
public sealed class RenderTargetCheckResult
{
    private readonly RenderingAuthoringDiagnostic[] diagnostics;
    private readonly RenderTargetStorageBufferBudget[] storageBufferBudgets;
    public string Target { get; }
    public string CanonicalTarget { get; }
    public string Backend { get; }
    public string ShaderTarget { get; }
    public bool CompilerImplemented { get; }
    public bool RuntimeImplemented { get; }
    public bool ShaderCompileCompatible { get; }
    public bool CanExecute { get; }
    public bool Succeeded => CanExecute;
    public string? ExecutionProfile { get; }
    public string Scope => "static-engine-coverage; no-compiler-invocation; no-device-query; no-target-certification";
    public RenderingAuthoringDiagnostic[] Diagnostics => diagnostics.Select(Copy).ToArray();
    public RenderTargetStorageBufferBudget[] StorageBufferBudgets => storageBufferBudgets
        .Select(b => b with { NamedResources = b.NamedResources.ToArray() }).ToArray();
    internal RenderTargetCheckResult(string target, string canonicalTarget, string backend, string shaderTarget,
        bool compiler, bool runtime, bool shaderCompatible, bool canExecute, string? profile,
        IEnumerable<RenderingAuthoringDiagnostic> diagnostics, IEnumerable<RenderTargetStorageBufferBudget>? storageBufferBudgets = null)
    {
        Target = target; CanonicalTarget = canonicalTarget; Backend = backend; ShaderTarget = shaderTarget;
        CompilerImplemented = compiler; RuntimeImplemented = runtime; ShaderCompileCompatible = shaderCompatible;
        CanExecute = canExecute; ExecutionProfile = profile; this.diagnostics = diagnostics.Select(Copy).ToArray();
        this.storageBufferBudgets = storageBufferBudgets?.Select(b => b with { NamedResources = b.NamedResources.ToArray() }).ToArray() ?? [];
    }
    private static RenderingAuthoringDiagnostic Copy(RenderingAuthoringDiagnostic diagnostic) => diagnostic with { ConnectionPath = diagnostic.ConnectionPath.ToArray() };
}

/// <summary>Reject unsupported engine paths before shader compilation or NativeAOT publication.</summary>
public static class RenderTargetSupport
{
    public const int WebGpuStorageBufferLimit = 8;
    public const int MaximumDiagnostics = 256;
    public const string GravityGateWebGpuProfile = "gravity-gate-webgpu-v1";
    public const string RenderAuthoringWebGpuProfile = "render-authoring-webgpu-v1";
    private static readonly string[] targets = ["windows", "steam-windows", "steam", "linux", "android", "webgpu", "ios", "macos", "quest3", "switch2"];
    public static string[] Targets => targets.ToArray();
    private static readonly HashSet<string> windowsFeatures = new(StringComparer.Ordinal)
    {
        "forward-v1", "tone-v1", "bloom-v1", "fxaa-v1", "color-shader-v1", "numeric-compute-v1", "numeric-compute-pair-v1",
        "history-v1", "buffer-copy-v1", "sampled-image-v1", "depth-sampling-v1", "surface-data-v1", "rigid-motion-v1",
        "hdr-cube-sampling-v1", "deferred-surface-v1", "compute-geometry-v1", "compute-geometry-history-v1",
        "forward-material-program-v1", "material-field-v1", "forward-material-field-v1", "numeric-history-input-v1", "scoped-temporal-history-v1",
        "transparent-layer-history-appearance-v1", "preserve-appearance-history-v1", "forward-transparent-temporal-v1", "forward-additive-hdr-v1",
        "forward-premultiplied-hdr-v1", "external-gpu-sharing-v1", "directional-shadow-v1", "directional-shadow-cascades-v1",
        "directional-shadow-interpolated-v1", "same-view-deferred-layer-v1", "generic-shadow-v1", "sorted-alpha-layer-v1"
    };
    private static readonly HashSet<string> knownShaderCapabilities = new(StringComparer.Ordinal)
    {
        "compute", "vertex", "fragment", "float32", "sampled2d-explicit-lod", RenderCubeSampling.Capability,
        RenderShadowSampling.Capability, RenderShadowSampling.CascadeCapability, RenderShadowSampling.InterpolatedCapability,
        RenderGBufferSampling.Capability, ComputeShaderAuthoring.PairCapability, ShaderGraphBuilder.ConditionalRegionCapability,
        RenderViewShader.DepthBoundsCapability, RenderViewShader.ProjectedViewDepthCapability, ShaderGraphBuilder.NumericComponentsCapability, ShaderGraphBuilder.NumericExpressionsCapability,
        ShaderGraphBuilder.ComputeNativeFunctionsCapability, ShaderGraphBuilder.FoldRangeCapability,
        RenderPreviousViewShader.IncidentDirectionCapability, MaterialShaderAuthoring.FieldCapability
    };
    public static RenderTargetCheckResult Check(RenderAuthoringPlan plan, string target)
        => Check(plan, target, null);
    /// <summary>An explicit execution profile is checked against the complete owned common declaration, not merely feature strings.</summary>
    public static RenderTargetCheckResult Check(RenderAuthoringPlan plan, string target, string? executionProfile)
    {
        ArgumentNullException.ThrowIfNull(plan);
        bool deferred = plan.InspectGBuffer() is not null;
        var passes = new List<RenderTargetPassCheck> { deferred ? new("scene:gbuffer", "deferred", ["deferred-surface-v1"]) : new("scene:forward", "forward", ["forward-v1"]) };
        var features = plan.RequiredFeatures.ToList();
        var prepasses = plan.InspectGeometryPrepassIds().ToHashSet(StringComparer.Ordinal);
        var declarations = plan.InspectPasses();
        foreach (var material in plan.InspectMaterialPrograms())
        {
            passes.Add(new("material:" + material.Id, "material", ["forward-material-program-v1"], material.Fragment,
                MaterialShaderAuthoring.FieldResources(material.Fragment).Length));
            passes.Add(new("material-vertex:" + material.Id, "material", ["forward-material-program-v1"], material.Vertex));
        }
        bool geometryHistory = declarations.Any(p => prepasses.Contains(p.Id) && p.Samples.Values.Any(s => s.ResourceId.StartsWith("user-history-read-", StringComparison.Ordinal)));
        foreach (var pass in declarations)
        {
            string feature = pass.Kind switch { "gbuffer-lighting" => "deferred-surface-v1", "gbuffer-layer" => "same-view-deferred-layer-v1", "shader" => "color-shader-v1", "compute" => "numeric-compute-v1", "copy" => "buffer-copy-v1", "sorted-alpha-layer" => "sorted-alpha-layer-v1", "bloom" => "bloom-v1", "tone" => "tone-v1", "fxaa" => "fxaa-v1", _ => "unsupported-pass-v1" };
            var required = new List<string> { feature };
            if (pass.ComputePairOutputs is not null) required.Add("numeric-compute-pair-v1");
            if (pass.NumericHistoryInputUniforms.Length > 0) required.Add("numeric-history-input-v1");
            if (geometryHistory && prepasses.Contains(pass.Id)) required.Add("compute-geometry-history-v1");
            // The common Color ABI declares input/output/uniform/aux storage bindings.
            // Compiled reflection remains authoritative for active bindings after optimization.
            int? bindings = pass.TransparentSelection is not null ? 2 : pass.Kind is "gbuffer-lighting" or "gbuffer-layer" ? 1 : pass.Program is null ? pass.Kind == "fxaa" ? 2 : null : target == "webgpu" && executionProfile == RenderAuthoringWebGpuProfile
                ? WebGpuRenderResourceLayout.Create(pass).StorageBufferBindings
                : 4 + pass.Program.Resources.Count(r => RenderSurfaceSampling.IsStorageSample(r.Kind));
            passes.Add(new(pass.Id, pass.Kind, required.ToArray(), pass.TransparentSelection is null?pass.Program:null, bindings));
        }
        var histories = plan.InspectHistories();
        for (int i = 0; i < histories.Length; i++)
        {
            var required = new List<string> { "history-v1" };
            if (histories[i].ResetScope == RenderAuthoringHistoryResetScope.View) required.Add("scoped-temporal-history-v1");
            if (histories[i].ResetScope == RenderAuthoringHistoryResetScope.PreserveAppearance) required.Add("preserve-appearance-history-v1");
            if (histories[i].AppearanceScope == RenderAuthoringHistoryAppearanceScope.TransparentLayer) required.Add("transparent-layer-history-appearance-v1");
            passes.Add(new("history:" + i, "history", required.ToArray()));
        }
        var geometry = plan.InspectGeometryInputs();
        for (int i = 0; i < geometry.Length; i++)
        {
            passes.Add(new("geometry:" + i, "geometry", ["compute-geometry-v1"]));
            features.Add(new("compute-geometry-v1", "mesh:" + geometry[i].MeshId));
        }
        passes.Add(new("output:present", "present", ["tone-v1"]));
        return CheckCore(new RenderTargetCheckRequest(passes, features, executionProfile), target, plan);
    }
    public static RenderTargetCheckResult Check(RenderTargetCheckRequest request, string target)
        => CheckCore(request, target, null);
    private static RenderTargetCheckResult CheckCore(RenderTargetCheckRequest request, string target, RenderAuthoringPlan? authoringPlan)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (target is not { Length: > 0 and <= 128 }) throw new RenderContractException("TARGET_CHECK_TARGET");
        string canonical = target is "steam" or "steam-windows" ? "windows" : target;
        bool known = targets.Contains(target, StringComparer.Ordinal);
        string backend = canonical switch { "windows" or "linux" or "android" or "quest3" => "vulkan", "webgpu" => "webgpu", "ios" or "macos" => "metal", "switch2" => "platform-sdk", _ => "unavailable" };
        string shaderTarget = backend switch { "vulkan" => "spirv", "webgpu" => "wgsl", _ => "unavailable" };
        bool compiler = known && shaderTarget is "spirv" or "wgsl";
        bool runtime = known && canonical is "windows" or "webgpu";
        bool shaderCompatible = compiler, executable = runtime;
        var diagnostics = new List<RenderingAuthoringDiagnostic>();
        int omittedDiagnostics = 0;
        if (canonical == "webgpu" && (authoringPlan?.ResourceProfile == RenderAuthoringResourceProfile.DeviceBudget
            || request.Passes.Any(p => p.Program?.Capacity == ShaderCapacity.DeviceBudget)))
        {
            shaderCompatible = false; executable = false;
            diagnostics.Add(RenderingAuthoringDiagnostics.Create("WEBGPU_DEVICE_BUDGET_UNSUPPORTED",
                "DeviceBudgetはVulkan専用です。WebGPUのdevice limitsと予算は未接続です。", "target",
                expected: "旧preset", actual: "DeviceBudget", target: target));
        }
        void Diagnostic(string code, string message, string subject, string? expected = null, string? actual = null,
            string? hint = null, ShaderSourceSpan? source = null)
        {
            if (diagnostics.Count >= MaximumDiagnostics - 1) { omittedDiagnostics++; return; }
            diagnostics.Add(RenderingAuthoringDiagnostics.Create(code, message, subject, expected, actual, hint,
                target: target, connectionPath: [subject], source: source));
        }
        if (canonical != "windows" && request.Passes.Any(p => p.Program?.IsGlslPass == true))
        {
            shaderCompatible = false; executable = false;
            Diagnostic("GLSL_PASS_TARGET_UNSUPPORTED", "GLSL fullscreen passes require Windows Vulkan.", "target", expected:"windows", actual:canonical);
        }
        if(canonical!="windows"&&request.Passes.Any(p=>p.Program?.ColorOutputEncoding==ColorOutputEncoding.DisplaySrgb))
        {
            shaderCompatible=false;executable=false;
            Diagnostic("COLOR_OUTPUT_DISPLAY_TARGET_UNSUPPORTED","DisplaySrgb presentation is not connected on this target.","target",expected:"windows",actual:canonical);
        }
        if (!known)
            Diagnostic("TARGET_UNKNOWN", "The engine has no registered build route for this target.", "target", string.Join(",", targets), target, "Use an explicit registered target such as windows, steam-windows, android or webgpu.");
        else if (!compiler)
            Diagnostic(canonical == "switch2" ? "TARGET_PLATFORM_SDK_REQUIRED" : "TARGET_COMPILER_NOT_IMPLEMENTED", "The target's shader cook route is not implemented in this engine.", "target", "implemented shader cook route", backend, "Use a registered implemented route or add the target backend and its platform integration.");
        if (known && !runtime)
            Diagnostic("TARGET_RUNTIME_NOT_IMPLEMENTED", "Shader cooking and runtime integration are separate; this target's engine host is not implemented.", "target", "implemented lifecycle/surface/runtime adapter", canonical, "Keep Windows development available; implement and validate the target host before publication.");
        if (authoringPlan?.InspectGBuffer() is not null && canonical is not ("webgpu" or "windows"))
        {
            executable = false;
            Diagnostic("TARGET_COMMON_GBUFFER_BACKEND_UNIMPLEMENTED", "This new common G-buffer declaration is not connected to this backend adapter.", "scene:gbuffer",
                RenderAuthoringWebGpuProfile, backend, "Retain existing Windows Forward and Vulkan Deferred declarations; implement the common adapter before using this new declaration on another target.");
        }
        if (authoringPlan?.InspectLayers().Length > 0 && canonical != "webgpu")
        {
            executable = false;
            Diagnostic("TARGET_COMMON_LAYER_BACKEND_UNIMPLEMENTED", "The new common selected Layer is not connected to this backend adapter.", "scene:layers",
                RenderAuthoringWebGpuProfile, backend, "Keep the existing Windows Deferred Layer entry until its common adapter is implemented.");
        }
        if (authoringPlan?.InspectCubes().Length > 0 && canonical is not ("webgpu" or "windows"))
        {
            executable = false;
            Diagnostic("TARGET_COMMON_CUBE_BACKEND_UNIMPLEMENTED", "The new common owned Cube declaration is not connected to this backend adapter.", "scene:cubes",
                "WebGPU or Windows owned Cube adapter", backend, "Use an implemented common owned Cube adapter.");
        }
        if (authoringPlan?.InspectShadows().Length > 0 && canonical != "webgpu" && !(canonical=="windows" && authoringPlan.InspectGBuffer() is not null))
        {
            executable = false;
            Diagnostic("TARGET_COMMON_SHADOW_BACKEND_UNIMPLEMENTED", "The new common owned Shadow declaration is not connected to this backend adapter.", "scene:shadows",
                RenderAuthoringWebGpuProfile, backend, "Keep the existing Windows Shadow entry until its common owned adapter is implemented.");
        }
        if (canonical == "webgpu")
        {
            foreach (var pass in request.Passes.Where(pass => pass.Program is { } p && PostImageSampling.Names(p).Length != 0))
            {
                executable = false; shaderCompatible = false;
                Diagnostic(PostImageSampling.TargetDiagnostic, "PostTexture2D requires Windows Vulkan image samplers.",
                    pass.Id, "Windows Vulkan", "WebGPU");
            }
            if (request.Passes.Any(pass => pass.Program is { } program && RenderViewShader.RequiresMatrix(program)))
            {
                executable = false; shaderCompatible = false;
                Diagnostic("TARGET_WEBGPU_POST_CAMERA_MATRIX_UNSUPPORTED", "These post camera matrix inputs require Windows Vulkan.",
                    "target", "Windows Vulkan", "WebGPU");
            }
            if (request.Passes.Any(pass => pass.Program?.EntryPoint is
                "targetAgxV1" or "targetNeutralV1" or "forwardSsaoVisibility" or "forwardSsaoComposite" or
                "forwardBokeh" or "forwardSelectionOutline" or "forwardColorLut" or "forwardMotionBlur" or "forwardTaaResolve" or "sceneDepthFog" or
                "forwardScreenSpaceReflection"))
            {
                executable = false; shaderCompatible = false;
                bool depthDerivedAo = request.Passes.Any(pass => pass.Program is { EntryPoint: "forwardSsaoVisibility" } program &&
                    program.Resources.Any(resource => resource.Kind == "depth2D") && !RenderSurfaceSampling.RequiresSurface(program));
                Diagnostic("TARGET_WEBGPU_POST_EFFECT_UNSUPPORTED",
                    depthDerivedAo
                        ? "Forward SSAO requires Windows Vulkan Forward without MSAA. Select Windows or omit AmbientOcclusion."
                        : "This Forward post effect is available on Windows Vulkan.",
                    "target", "Windows Vulkan", "WebGPU");
            }
            if (request.Passes.Any(pass => pass.Program?.ComputePairOutputs is { Third: not null }))
            {
                executable = false; shaderCompatible = false;
                Diagnostic("TARGET_WEBGPU_GLSL_MRT_UNSUPPORTED", "WebGPU numerical GLSL MRT is not supported.", "target",
                    "Windows Vulkan", "WebGPU", "Select a Windows Vulkan composition or use separately authored WGSL passes.");
            }
            if (authoringPlan?.InspectMaterialPrograms().Any(material => material.Fragment.SurfaceOutputs?.FragmentDepth is not null) == true)
            {
                executable = false; shaderCompatible = false;
                Diagnostic("TARGET_WEBGPU_GLSL_FRAG_DEPTH", "WebGPU authored GLSL depth is unsupported.", "target", "Windows Vulkan Forward", "WebGPU", "Select a Windows Forward plan or do not write gl_FragDepth.");
            }
            if (authoringPlan?.InspectMaterialPrograms().Any(material => MaterialShaderAuthoring.ReadsForwardGeometry(material.Fragment)) == true)
            {
                executable = false; shaderCompatible = false;
                Diagnostic("TARGET_WEBGPU_MATERIAL_FORWARD_GEOMETRY", "Camera view and derivative material inputs require Windows Forward.",
                    "target", "Windows Vulkan Forward", "WebGPU", "Select Windows Forward or remove the Forward-only material input.");
            }
            if (authoringPlan?.InspectMaterialPrograms().Any(material => MaterialShaderAuthoring.ClassicLightingModel(material.Fragment) is not null) == true)
            {
                executable = false; shaderCompatible = false;
                Diagnostic("TARGET_WEBGPU_CLASSIC_MATERIAL_UNSUPPORTED", "Classic Lambert, Phong and Toon materials require Windows HDR Forward.",
                    "target", "Windows HDR Forward", "WebGPU");
            }
            if (request.Passes.Any(pass => pass.Program?.UsesGlslRuntimeControl == true)
                || authoringPlan?.InspectMaterialPrograms().Any(material => material.Fragment.UsesGlslRuntimeControl || material.Vertex.UsesGlslRuntimeControl) == true)
            {
                executable = false; shaderCompatible = false;
                Diagnostic(ShaderGlslControl.WebGpuDiagnostic, "WebGPU GLSL runtime control flow is unverified.",
                    "target", "Windows Vulkan", "WebGPU", "Select Windows or use a bounded constant for loop.");
            }
            if (request.Passes.Any(pass => pass.Program?.UsesGlslTypedNumeric == true)
                || authoringPlan?.InspectMaterialPrograms().Any(material => material.Fragment.UsesGlslTypedNumeric || material.Vertex.UsesGlslTypedNumeric) == true)
            {
                executable = false; shaderCompatible = false;
                Diagnostic(ShaderGlslTypedNumeric.WebGpuDiagnostic, "WebGPU typed GLSL numeric operations are unverified.",
                    "target", "Windows Vulkan", "WebGPU", "Select Windows for this shader.");
            }
            if (request.Passes.Any(pass => pass.Program?.UsesGlslNoiseLibrary == true)
                || authoringPlan?.InspectMaterialPrograms().Any(material => material.Fragment.UsesGlslNoiseLibrary || material.Vertex.UsesGlslNoiseLibrary) == true)
            {
                executable = false; shaderCompatible = false;
                Diagnostic("TARGET_WEBGPU_GLSL_NOISE_UNSUPPORTED", "WebGPU does not support the SDK GLSL noise library.",
                    "target", "Windows Vulkan", "WebGPU", "Select Windows for this shader.");
            }
            if (request.Passes.Any(pass => pass.Program?.UsesGlslFragmentDerivatives == true)
                || authoringPlan?.InspectMaterialPrograms().Any(material => material.Fragment.UsesGlslFragmentDerivatives || material.Vertex.UsesGlslFragmentDerivatives || material.Fragment.UsesImplicitImageSampling) == true)
            {
                executable = false; shaderCompatible = false;
                Diagnostic("TARGET_WEBGPU_GLSL_DERIVATIVE_UNSUPPORTED", "WebGPU does not support explicit GLSL derivatives or textureGrad.",
                    "target", "Windows Vulkan", "WebGPU", "Select Windows for this shader.");
            }
            if (request.Passes.Any(pass => pass.Program?.UsesNumericTextures == true || pass.Kind == "glsl-numeric-texture")
                || authoringPlan?.InspectMaterialPrograms().Any(material => material.Fragment.UsesNumericTextures || material.Vertex.UsesNumericTextures) == true)
            {
                executable = false; shaderCompatible = false;
                Diagnostic("TARGET_WEBGPU_GLSL_NUMERIC_TEXTURE_UNSUPPORTED", "WebGPU does not support RGBA16F or mip chains on numerical GLSL resources.",
                    "target", "Windows Vulkan", "WebGPU", "Select Windows for this texture declaration.");
            }
            if (request.ExecutionProfile is null)
            {
                executable = false;
                Diagnostic("TARGET_EXECUTION_PROFILE_REQUIRED", "A Browser execution profile must be selected explicitly and checked against its authored declarations.", "target", GravityGateWebGpuProfile + "," + RenderAuthoringWebGpuProfile, "execution-profile-not-selected", "Choose the explicit common authoring profile for supported common plans or the existing Gravity Gate host profile.");
            }
            else if (request.ExecutionProfile == RenderAuthoringWebGpuProfile && authoringPlan is null)
            {
                executable = false;
                Diagnostic("TARGET_EXECUTION_PROFILE_PLAN_REQUIRED", "The common WebGPU execution profile requires the complete owned common plan for its bounded checks.", "target", "RenderAuthoringPlan", "feature-only-request", "Check the common plan directly. Feature strings do not validate resources, update modes or Geometry layout.");
            }
            else if (request.ExecutionProfile == GravityGateWebGpuProfile && authoringPlan is not null)
            {
                executable = false;
                Diagnostic("TARGET_EXECUTION_PROFILE_PLAN_MISMATCH", "The Gravity Gate host profile does not consume a common authoring declaration.", "target", RenderAuthoringWebGpuProfile,
                    GravityGateWebGpuProfile, "Check common plans with their common executor profile; reserve the Gravity Gate profile for its dedicated packet adapter.");
            }
            else if (request.ExecutionProfile != GravityGateWebGpuProfile && request.ExecutionProfile != RenderAuthoringWebGpuProfile)
            {
                executable = false;
                Diagnostic("TARGET_EXECUTION_PROFILE_UNSUPPORTED", "The Browser execution profile is not implemented.", "target", GravityGateWebGpuProfile + "," + RenderAuthoringWebGpuProfile, request.ExecutionProfile, "Select an existing host profile that matches the authored plan.");
            }
            if (request.ExecutionProfile == RenderAuthoringWebGpuProfile && authoringPlan is not null)
            {
                foreach (var geometry in authoringPlan.InspectGeometryInputs().Where(g => g.WorldGrid is not null))
                    if (authoringPlan.InspectGBuffer() is not { Layout.UsesSurfaceUv: true } || !authoringPlan.UsesMotion)
                    {
                        executable = false;
                        Diagnostic("TARGET_WEBGPU_WORLD_GRID_CONTRACT_REQUIRED", "Fixed-grid correspondence requires full-precision same-view SurfaceUv and explicit Motion metadata.", "mesh:" + geometry.MeshId,
                            "SurfaceUv G-buffer and Motion", "missing correspondence input", "Declare the common geometry Motion composition and retain the fixed grid and identity-instance contract.");
                    }
                if (authoringPlan.InspectGBuffer() is { } gbuffer)
                {
                    if (gbuffer.Layout.ContentSha256 != RenderGBufferLayout.StandardHalf.ContentSha256
                        && gbuffer.Layout.ContentSha256 != RenderGBufferLayout.StandardHalfWithSurfaceUv.ContentSha256
                        && gbuffer.Layout.ContentSha256 != RenderGBufferLayout.StandardHalfWithSurfaceUvAndDeformation.ContentSha256)
                    {
                        executable = false;
                        Diagnostic("TARGET_WEBGPU_GBUFFER_LAYOUT_UNSUPPORTED", "The common G-buffer requires StandardHalf, optionally with full-precision SurfaceUv in a separate raster pass.", "gbuffer:" + gbuffer.Id,
                            "surface-standard-half or surface-standard-half-uv; base MRT 28 bytes/sample", gbuffer.Layout.Id + "; " + (gbuffer.Layout.ColorAttachmentCount + 1) + " logical attachments; " + (gbuffer.Layout.Attachments.Sum(a => a.BytesPerPixel) + 4) + " logical bytes/sample",
                            "Retain full-precision SurfaceUv in the supported split raster; other layouts need an explicit compatible raster contract.");
                    }
                    foreach (var material in authoringPlan.InspectMaterialPrograms())
                    {
                        try { if(!MaterialShaderAuthoring.IsStraightAlpha(material.Fragment))MaterialShaderAuthoring.ValidateGBuffer(material.Fragment, material.Vertex, gbuffer.Layout); }
                        catch (Exception error) when (error is RenderContractException or ShaderBuildException)
                        {
                            executable = false; shaderCompatible = false;
                            var d = RenderingAuthoringDiagnostics.FromException(error, "material-program:" + material.Id, target: "webgpu");
                            Diagnostic(d.Code, d.Message, "material-program:" + material.Id, d.Expected, d.Actual, d.Hint, ProgramSource(material.Fragment));
                        }
                    }
                }
                foreach (var material in authoringPlan.InspectMaterialPrograms())
                    if(MaterialShaderAuthoring.CastsMaskedShadow(material.Fragment)&&(authoringPlan.InspectGBuffer() is null||authoringPlan.InspectGBuffer()!.Layout.UsesDeformationMotion))
                    {executable=false;Diagnostic("TARGET_MASKED_SHADOW_GBUFFER_REQUIRED","Masked caster currently requires the common nondeforming G-buffer vertex interface.","material-program:"+material.Id,"G-buffer without prior-world stream","unsupported raster profile","Use the bounded discrete-LOD caster profile.");}
                foreach (var material in authoringPlan.InspectMaterialPrograms())
                    foreach (var diagnostic in material.CheckWebGpu())
                    {
                        executable = false; shaderCompatible = false;
                        Diagnostic(diagnostic.Code, diagnostic.Message, diagnostic.Subject ?? "material-program:" + material.Id, diagnostic.Expected, diagnostic.Actual, diagnostic.Hint);
                    }
                foreach (var pass in authoringPlan.InspectPasses())
                {
                    if (pass.Program is { } shadowProgram && RenderShadowSampling.RequiresShadow(shadowProgram))
                    {
                        if (pass.UpdateMode == RenderAuthoringComputeUpdateMode.WhenInputsChange || authoringPlan.InspectGeometryPrepassIds().Concat(authoringPlan.InspectMaterialPrepassIds()).Contains(pass.Id, StringComparer.Ordinal))
                        {
                            executable = false;
                            Diagnostic("TARGET_WEBGPU_SHADOW_FRAME_DEPENDENCY", "Current Shadow maps depend on the successfully guarded current caster geometry.", "pass:" + pass.Id,
                                "EveryFrame post-raster consumer", "reuse or pre-raster dependency", "Read current Shadow after its depth producer; no dependency is silently removed.", ProgramSource(shadowProgram));
                        }
                    }

                    if (pass.Kind != "sorted-alpha-layer" && pass.Program is { } lightProgram && MaterialLighting.RequiresLights(lightProgram))
                    {
                        var binding = authoringPlan.InspectLightingBindings().SingleOrDefault(b => b.PassId == pass.Id);
                        if (pass.Kind is not ("gbuffer-lighting" or "gbuffer-layer") || binding is null)
                        {
                            executable = false; shaderCompatible = false;
                            Diagnostic("TARGET_WEBGPU_LIGHTING_BINDING_REQUIRED", "Common sceneLights require an owned primary or selected Layer lighting binding.", "pass:" + pass.Id,
                                "GBufferLightingBound or LayerBound", "missing common lighting ownership", "Bind owned RenderLighting values and any matching owned Shadow producer to this deferred pass before publication.", ProgramSource(lightProgram));
                        }

                    }
                    if (authoringPlan.InspectGeometryPrepassIds().Concat(authoringPlan.InspectMaterialPrepassIds()).Contains(pass.Id, StringComparer.Ordinal)
                        && pass.Program is { } preProgram && (RenderViewInputs.RequiresImplicitDepth(preProgram)
                            || preProgram.Resources.Any(r => r.Kind == "depth2D")))
                    {
                        executable = false;
                        Diagnostic("TARGET_WEBGPU_PREPASS_SCENE_DEPTH_UNSUPPORTED", "Pre-raster writers cannot read the current Scene Depth.", "pass:" + pass.Id,
                            "Camera-only View or prior numeric resources", "current Scene Depth", "Move this read after raster or remove the dependency cycle.", ProgramSource(preProgram));
                    }
                    if (pass.Samples.Values.Any(s => s.Kind is not ("colorBuffer" or "storageBuffer" or "depth2D" or "motion2D" or RenderIdentitySampling.Kind)
                        && !(authoringPlan.InspectGBuffer() is { } surface && (s.ResourceId == surface.GuidesResourceId && s.Kind is RenderSurfaceSampling.NormalBufferKind or RenderSurfaceSampling.RoughnessBufferKind
                            || surface.Layout.UsesSurfaceUv && s.ResourceId == surface.SurfaceUvResourceId && s.Kind == RenderSurfaceSampling.SurfaceUvBufferKind)
                            || s.Kind == "texture2D" && authoringPlan.InspectTextures().Any(t => t.ResourceId == s.ResourceId)
                            || s.Kind == "texture2D" && authoringPlan.InspectGBuffer()?.Layout.Attachments.Any(a => s.ResourceId == "gbuffer-" + authoringPlan.InspectGBuffer()!.Id + "-" + a.Id) == true
                            || s.Kind == RenderLayerSampling.DepthBufferKind && authoringPlan.InspectLayers().Any(l => l.DepthResourceId == s.ResourceId)
                            || s.Kind == "textureCube" && authoringPlan.InspectCubes().Any(c => c.ResourceId == s.ResourceId)
                            || RenderShadowSampling.IsShadow(s.Kind) && authoringPlan.InspectShadows().Any(shadow => shadow.ResourceId == s.ResourceId && RenderShadowSampling.KindFor(shadow.Definition) == s.Kind))))
                    {
                        executable = false;
                        Diagnostic("TARGET_WEBGPU_RESOURCE_UNSUPPORTED", "The common WebGPU executor supports Color, numerical Buffer, History, current Depth and rigid Motion samples.", "pass:" + pass.Id,
                            "colorBuffer,storageBuffer,depth2D,motion2D", string.Join(",", pass.Samples.Values.Select(s => s.Kind).Distinct(StringComparer.Ordinal)),
                            "Keep unsupported depth/image resources explicit and implement their target binding contract before publication.", ProgramSource(pass.Program));
                    }
                }
                foreach (var history in authoringPlan.InspectHistories().Where(h => h.AppearanceScope != RenderAuthoringHistoryAppearanceScope.AllAppearance))
                {
                    executable = false;
                    Diagnostic("TARGET_WEBGPU_HISTORY_APPEARANCE_UNSUPPORTED", "The initial WebGPU profile does not provide transparent MRT appearance dependencies.", "history:" + history.Id,
                        "AllAppearance", history.AppearanceScope.ToString(), "Implement the declared transparent inputs and reset rules before publishing this scope.");
                }
            }
        }
        var passRequirements = new List<RenderTargetFeatureRequirement>();
        var passSources = new Dictionary<string, ShaderSourceSpan?>(StringComparer.Ordinal);
        foreach (var pass in request.Passes)
        {
            passSources.Add("pass:" + pass.Id, ProgramSource(pass.Program));
            string? mandatory = pass.Kind switch
            {
                "forward" or "forward-geometry" => "forward-v1",
                "material" => "forward-material-program-v1",
                "deferred" or "surface-raster" or "gbuffer-lighting" or "authored-gbuffer-lighting" or "authored-gbuffer-output" or "authored-gbuffer-layer" => "deferred-surface-v1",
                "gbuffer-layer" => "same-view-deferred-layer-v1",
                "sorted-alpha-layer" => "sorted-alpha-layer-v1",
                "shader" => "color-shader-v1", "tone" or "present" or "output-compose" or "hdr-extract" => "tone-v1",
                "bloom" => "bloom-v1", "fxaa" => "fxaa-v1", "compute" => "numeric-compute-v1",
                "copy" => "buffer-copy-v1", "image" => "sampled-image-v1", "history" or "history-store" => "history-v1",
                "geometry" or "geometry-validation" => "compute-geometry-v1", "directional-shadow-depth" => "directional-shadow-v1",
                _ => null
            };
            if (mandatory is null)
            {
                executable = false;
                Diagnostic("TARGET_PASS_KIND_UNSUPPORTED", "The engine has no registered implementation contract for this pass kind.", "pass:" + pass.Id,
                    "registered pass kind", pass.Kind, "Use a registered pass kind or implement its target adapter before publication.", ProgramSource(pass.Program));
            }
            var required = new HashSet<string>(pass.RequiredFeatures, StringComparer.Ordinal);
            if (mandatory is not null) required.Add(mandatory);
            if (pass.Program is { } program)
            {
                if (program.ComputePairOutputs is not null) required.Add("numeric-compute-pair-v1");
                if (RenderMotionSampling.RequiresMotion(program)) required.Add("rigid-motion-v1");
                if (RenderSurfaceSampling.RequiresSurface(program)) required.Add("surface-data-v1");
                if (RenderGBufferSampling.RequiresGBuffer(program)) required.Add("deferred-surface-v1");
                if (RenderCubeSampling.RequiresCube(program)) required.Add("hdr-cube-sampling-v1");
                if (RenderShadowSampling.RequiresShadow(program)) required.Add("directional-shadow-v1");
                if (RenderShadowSampling.RequiresCascades(program)) required.Add("directional-shadow-cascades-v1");
                if (program.Resources.Any(r => r.Kind == "depth2D") || program.Parameters.Any(p => p.Kind == "input" && p.Name == "depth")
                    || RenderViewInputs.RequiresImplicitDepth(program)) required.Add("depth-sampling-v1");
            }
            passRequirements.AddRange(required.Order(StringComparer.Ordinal).Select(f => new RenderTargetFeatureRequirement(f, "pass:" + pass.Id)));
        }
        foreach (var feature in request.RequiredFeatures.Concat(passRequirements))
        {
            passSources.TryGetValue(feature.Subject, out var source);
            bool recognized = windowsFeatures.Contains(feature.Feature);
            bool available = canonical == "windows" ? recognized : canonical == "webgpu" &&
                (request.ExecutionProfile == RenderAuthoringWebGpuProfile && authoringPlan is not null
                    ? feature.Feature is "forward-v1" or "tone-v1" or "fxaa-v1" or "color-shader-v1" or "numeric-compute-v1" or "numeric-compute-pair-v1"
                        or "buffer-copy-v1" or "history-v1" or "scoped-temporal-history-v1" or "numeric-history-input-v1" or "sorted-alpha-layer-v1"
                        or "compute-geometry-v1" or "compute-geometry-history-v1" or "depth-sampling-v1" or "rigid-motion-v1" or "forward-material-program-v1" or "material-field-v1" or "forward-material-field-v1"
                        || authoringPlan.InspectGBuffer() is not null && feature.Feature is "deferred-surface-v1" or "surface-data-v1"
                        || authoringPlan.InspectLayers().Length > 0 && feature.Feature == "same-view-deferred-layer-v1"
                        || authoringPlan.InspectCubes().Length > 0 && feature.Feature == "hdr-cube-sampling-v1"
                        || authoringPlan.InspectShadows().Length > 0 && feature.Feature is "directional-shadow-v1" or "directional-shadow-cascades-v1" or "directional-shadow-interpolated-v1" or "generic-shadow-v1"
                    : feature.Feature is "forward-v1" or "tone-v1");
            if (!recognized)
            {
                executable = false;
                Diagnostic("TARGET_FEATURE_UNKNOWN", "This feature has no registered engine implementation contract.", feature.Subject, "registered engine feature", feature.Feature, "Use a known feature or register the corresponding backend implementation.", source);
            }
            else if (runtime && !available)
            {
                executable = false;
                Diagnostic("TARGET_FEATURE_UNSUPPORTED", "The target runtime does not execute this required feature.", feature.Subject, feature.Feature, backend + ":unsupported", "Retain the authored feature and implement its target executor; no pass is silently removed.", source);
            }
        }
        var storageBufferBudgets = new List<RenderTargetStorageBufferBudget>();
        var commonPasses = authoringPlan?.InspectPasses().ToDictionary(p => p.Id, StringComparer.Ordinal);
        foreach (var pass in request.Passes)
        {
            var program = pass.Program;
            bool authoredWrapper = program is not null && pass.Kind is "shader" or "compute";
            string[] namedResources = authoredWrapper ? program!.Resources
                .Where(r => RenderSurfaceSampling.IsStorageSample(r.Kind))
                .Select(r => r.Name + "(" + r.Kind + ")").ToArray() : [];
            var layout = authoredWrapper && canonical == "webgpu" && request.ExecutionProfile == RenderAuthoringWebGpuProfile
                && commonPasses is not null && commonPasses.TryGetValue(pass.Id, out var ownedPass)
                ? WebGpuRenderResourceLayout.Create(ownedPass) : null;
            int wrapperBindings = authoredWrapper ? layout is null ? 4 : 3 : pass.Kind == "fxaa" ? 2 : pass.Kind is "gbuffer-lighting" or "gbuffer-layer" ? 1 : 0;
            int motionBindings = authoredWrapper && RenderMotionSampling.RequiresMotion(program!) ? 1 : 0;
            int callerBindings = pass.StorageBufferBindings ?? 0;
            int physicalNamed = layout?.StorageSampleBindings ?? namedResources.Length;
            int declaredBuffers = Math.Max(callerBindings, wrapperBindings + physicalNamed + motionBindings);
            string? stage = authoredWrapper || pass.Kind is "fxaa" or "gbuffer-lighting" or "gbuffer-layer" ? "compute" : program?.Stage.ToString().ToLowerInvariant();
            if (program is not null || pass.StorageBufferBindings is not null)
                storageBufferBudgets.Add(new(pass.Id, stage, wrapperBindings, namedResources, motionBindings,
                    callerBindings, declaredBuffers, canonical == "webgpu" ? WebGpuStorageBufferLimit : null)
                {
                    ResourceLayoutAbi = layout?.LayoutAbi,
                    LogicalDeclaredBindings = layout is null ? null : 4 + namedResources.Length + motionBindings,
                    PhysicalNamedBindings = layout is null ? null : physicalNamed
                });
            if (canonical == "webgpu" && declaredBuffers > WebGpuStorageBufferLimit)
            {
                shaderCompatible = false; executable = false;
                Diagnostic("TARGET_STORAGE_BUFFER_LIMIT", "The declared " + (stage ?? "unspecified") + " stage bindings exceed this engine's portable WebGPU profile. "
                    + "Conservative wrapper=" + wrapperBindings + (pass.Kind == "fxaa" ? " (input/output)" : layout is null ? " (input/output/uniform/aux)" : " (input/output/aux; metadata in Uniform)") + ", named=" + physicalNamed
                    + " [" + string.Join(",", namedResources) + "], motionTable=" + motionBindings + ", caller=" + callerBindings + ".", "pass:" + pass.Id,
                    "storage-buffer-bindings <= " + WebGpuStorageBufferLimit, declaredBuffers.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "Count is max(caller, wrapper + physical named + motionTable); cooked reflection remains authoritative for active bindings. "
                    + (layout is null ? "Use an owned common plan to apply target resource deduplication and metadata Uniforms. "
                        : layout.ReadOnlyArenaBinding is null ? "Resource aliases and metadata Uniforms are already placed; read-only arena packing is selected when physical samples exceed the profile limit. "
                        : "Read-only arena packing is already placed; check caller-declared lower bounds and fixed/write bindings. ")
                    + "Additional bind groups or buffer suballocation alone do not reduce this per-stage limit.", ProgramSource(program));
            }
            if (program is null) continue;
            if (canonical == "webgpu" && request.ExecutionProfile == RenderAuthoringWebGpuProfile && authoringPlan is not null)
            {
                if (RenderMotionSampling.RequiresMotion(program) && authoringPlan.InspectGeometryPrepassIds().Concat(authoringPlan.InspectMaterialPrepassIds()).Contains(pass.Id, StringComparer.Ordinal))
                {
                    shaderCompatible = false; executable = false;
                    Diagnostic("TARGET_WEBGPU_MOTION_PREPASS", "Current ObjectId/Motion resources belong to the post-raster phase.", "pass:" + pass.Id,
                        "post-raster Motion", "pre-raster Motion",
                        "Keep Motion consumers after raster; no producer dependency is silently removed.", ProgramSource(program));
                }
                if (pass.Kind != "material" && program.Resources.Any(r => r.Kind is not ("colorBuffer" or "storageBuffer" or "depth2D" or "motion2D" or "texture2D" or RenderIdentitySampling.Kind)
                    && !(authoringPlan.InspectGBuffer() is not null && ((pass.Kind is "gbuffer-lighting" or "gbuffer-layer")
                        && (r.Kind == RenderGBufferSampling.Kind || r.Kind == "textureCube" && authoringPlan.InspectCubeBindings().Any(b => b.PassId == pass.Id && b.Name == r.Name) || r.Kind == "sceneLights" && authoringPlan.InspectLightingBindings().Any(b => b.PassId == pass.Id)
                            || RenderShadowSampling.IsShadow(r.Kind) && authoringPlan.InspectShadowBindings().Any(b => b.PassId == pass.Id && b.Name == r.Name))
                        || RenderSurfaceSampling.IsBufferResource(r.Kind))
                        || (pass.Kind is "shader" or "compute") && (r.Kind == "textureCube" && authoringPlan.InspectCubes().Length > 0
                            || RenderShadowSampling.IsShadow(r.Kind) && authoringPlan.InspectShadows().Length > 0))))
                {
                    shaderCompatible = false; executable = false;
                    Diagnostic("TARGET_WEBGPU_SHADER_RESOURCE_UNSUPPORTED", "The pass declares a resource kind or ownership binding unsupported by the common executor.", "pass:" + pass.Id,
                        "supported resource kinds with owned bindings for this pass", string.Join(",", program.Resources.Select(r => r.Kind).Distinct(StringComparer.Ordinal)),
                        "Retain these resources and implement their WebGPU contract; no declared operation is dropped.", ProgramSource(program));
                }
            }
            var availableCapabilities = new HashSet<string>(ShaderCompiler.DefaultCapabilities(program), StringComparer.Ordinal);
            foreach (var function in program.NativeFunctions)
            {
                var source = NativeSource(program, function);
                if (!function.Stages.Contains(program.Stage))
                {
                    shaderCompatible = false; executable = false;
                    Diagnostic("TARGET_SHADER_STAGE_UNSUPPORTED", "The Native shader function does not permit the program's stage.", "pass:" + pass.Id,
                        program.Stage.ToString(), string.Join(",", function.Stages), "Use a function declared for this stage or move the operation to a supported pass.", source);
                }
                foreach (string capability in function.RequiredCapabilities)
                    if (!knownShaderCapabilities.Contains(capability))
                    {
                        shaderCompatible = false; executable = false;
                        Diagnostic("TARGET_SHADER_CAPABILITY_UNKNOWN", "The Native shader function requires a capability with no registered static target support.", "pass:" + pass.Id,
                            "registered shader capability", capability,
                            "Use a supported capability or add a verified compiler-target contract before cooking this function.", source);
                    }
                    else if (!availableCapabilities.Contains(capability))
                    {
                        shaderCompatible = false; executable = false;
                        Diagnostic("TARGET_SHADER_CAPABILITY_UNAVAILABLE", "The Native shader function requires a known capability that is not available in this program's default compiler profile.", "pass:" + pass.Id,
                            capability, string.Join(",", availableCapabilities.Order(StringComparer.Ordinal)),
                            "Match the function requirements to this program's stage and declared resources/operations; recognition alone does not enable a capability.", source);
                    }
            }
        }
        executable &= shaderCompatible;
        if (omittedDiagnostics > 0)
            diagnostics.Add(RenderingAuthoringDiagnostics.Create("TARGET_DIAGNOSTIC_CAPACITY", "Additional diagnostics were omitted from this bounded report.",
                "target", expected: "at most " + MaximumDiagnostics + " diagnostics", actual: omittedDiagnostics.ToString(System.Globalization.CultureInfo.InvariantCulture),
                hint: "Repair the reported requirements and rerun the static check to reveal the remaining diagnostics.", target: target));
        return new(target, canonical, backend, shaderTarget, compiler, runtime, shaderCompatible, executable,
            request.ExecutionProfile, diagnostics, storageBufferBudgets);
    }
    private static ShaderSourceSpan? ProgramSource(ShaderProgram? program)
        => program is null || program.NodeData.Length == 0 ? null : program.NodeData[0].Source;
    private static ShaderSourceSpan? NativeSource(ShaderProgram program, ShaderNativeFunction function)
    {
        if (function.Source is not null) return function.Source;
        foreach (var node in program.NodeData)
            if (node.Operation == ShaderOperation.Native && node.Name == function.Name) return node.Source;
        return null;
    }
}

/// <summary>Explicit NativeAOT-safe report JSON. Capability and execution claims retain their static-check scope.</summary>
public static class RenderTargetSupportJson
{
    public static string Write(RenderTargetCheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("target", result.Target);
            writer.WriteString("canonicalTarget", result.CanonicalTarget); writer.WriteString("backend", result.Backend);
            writer.WriteString("shaderTarget", result.ShaderTarget); writer.WriteBoolean("compilerImplemented", result.CompilerImplemented);
            writer.WriteBoolean("runtimeImplemented", result.RuntimeImplemented); writer.WriteBoolean("shaderCompileCompatible", result.ShaderCompileCompatible);
            writer.WriteBoolean("canExecute", result.CanExecute); writer.WriteBoolean("succeeded", result.Succeeded);
            writer.WriteString("executionProfile", result.ExecutionProfile); writer.WriteString("scope", result.Scope);
            writer.WriteStartArray("storageBufferBudgets");
            foreach (var budget in result.StorageBufferBudgets)
            {
                writer.WriteStartObject(); writer.WriteString("passId", budget.PassId); writer.WriteString("stage", budget.Stage);
                writer.WriteString("basis", budget.ResourceLayoutAbi is null
                    ? "conservative-declared-wrapper; active-bindings-require-cooked-reflection"
                    : "conservative-physical-layout; active-bindings-require-cooked-reflection");
                writer.WriteNumber("wrapperBindings", budget.WrapperBindings); writer.WriteStartArray("namedResources");
                foreach (string name in budget.NamedResources) writer.WriteStringValue(name);
                writer.WriteEndArray(); writer.WriteNumber("motionTableBindings", budget.MotionTableBindings);
                writer.WriteNumber("callerDeclaredBindings", budget.CallerDeclaredBindings); writer.WriteNumber("declaredBindings", budget.DeclaredBindings);
                if (budget.Limit is { } limit) writer.WriteNumber("limit", limit); else writer.WriteNull("limit");
                if (budget.ResourceLayoutAbi is { } abi)
                {
                    writer.WriteString("resourceLayoutAbi", abi); writer.WriteNumber("logicalDeclaredBindings", budget.LogicalDeclaredBindings!.Value);
                    writer.WriteNumber("physicalNamedBindings", budget.PhysicalNamedBindings!.Value);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("diagnostics"); foreach (var diagnostic in result.Diagnostics) RenderingAuthoringDiagnostics.WriteTo(writer, diagnostic);
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
