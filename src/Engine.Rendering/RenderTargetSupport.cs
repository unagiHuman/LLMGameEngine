using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>Static pass requirements supplied by authoring or an adapter. Counts are declared bindings, not a GPU query.</summary>
public sealed record RenderTargetPassCheck(string Id, string Kind, string[] RequiredFeatures,
    ShaderProgram? Program = null, int? StorageBufferBindings = null);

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
    internal RenderTargetCheckResult(string target, string canonicalTarget, string backend, string shaderTarget,
        bool compiler, bool runtime, bool shaderCompatible, bool canExecute, string? profile,
        IEnumerable<RenderingAuthoringDiagnostic> diagnostics)
    {
        Target = target; CanonicalTarget = canonicalTarget; Backend = backend; ShaderTarget = shaderTarget;
        CompilerImplemented = compiler; RuntimeImplemented = runtime; ShaderCompileCompatible = shaderCompatible;
        CanExecute = canExecute; ExecutionProfile = profile; this.diagnostics = diagnostics.Select(Copy).ToArray();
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
        "transparent-layer-history-appearance-v1", "forward-transparent-temporal-v1", "forward-additive-hdr-v1",
        "forward-premultiplied-hdr-v1", "external-gpu-sharing-v1", "directional-shadow-v1", "directional-shadow-cascades-v1",
        "directional-shadow-interpolated-v1", "same-view-deferred-layer-v1", "generic-shadow-v1"
    };
    private static readonly HashSet<string> knownShaderCapabilities = new(StringComparer.Ordinal)
    {
        "compute", "vertex", "fragment", "float32", "sampled2d-explicit-lod", RenderCubeSampling.Capability,
        RenderShadowSampling.Capability, RenderShadowSampling.CascadeCapability, RenderShadowSampling.InterpolatedCapability,
        RenderGBufferSampling.Capability, ComputeShaderAuthoring.PairCapability, ShaderGraphBuilder.ConditionalRegionCapability,
        RenderViewShader.ProjectedViewDepthCapability, ShaderGraphBuilder.NumericComponentsCapability,
        ShaderGraphBuilder.ComputeNativeFunctionsCapability, ShaderGraphBuilder.FoldRangeCapability,
        RenderPreviousViewShader.IncidentDirectionCapability, MaterialShaderAuthoring.FieldCapability
    };
    public static RenderTargetCheckResult Check(RenderAuthoringPlan plan, string target)
        => Check(plan, target, null);
    /// <summary>An explicit execution profile is checked against the complete owned common declaration, not merely feature strings.</summary>
    public static RenderTargetCheckResult Check(RenderAuthoringPlan plan, string target, string? executionProfile)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var passes = new List<RenderTargetPassCheck> { new("scene:forward", "forward", ["forward-v1"]) };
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
            string feature = pass.Kind switch { "shader" => "color-shader-v1", "compute" => "numeric-compute-v1", "copy" => "buffer-copy-v1", "bloom" => "bloom-v1", "tone" => "tone-v1", "fxaa" => "fxaa-v1", _ => "unsupported-pass-v1" };
            var required = new List<string> { feature };
            if (pass.ComputePairOutputs is not null) required.Add("numeric-compute-pair-v1");
            if (pass.NumericHistoryInputUniforms.Length > 0) required.Add("numeric-history-input-v1");
            if (geometryHistory && prepasses.Contains(pass.Id)) required.Add("compute-geometry-history-v1");
            // The common Color ABI declares input/output/uniform/aux storage bindings.
            // Compiled reflection remains authoritative for active bindings after optimization.
            int? bindings = pass.Program is null ? null : 4 + pass.Program.Resources.Count(r => r.Kind is "colorBuffer" or "storageBuffer" or "normalBuffer" or "roughnessBuffer");
            passes.Add(new(pass.Id, pass.Kind, required.ToArray(), pass.Program, bindings));
        }
        var histories = plan.InspectHistories();
        for (int i = 0; i < histories.Length; i++)
        {
            var required = new List<string> { "history-v1" };
            if (histories[i].ResetScope == RenderAuthoringHistoryResetScope.View) required.Add("scoped-temporal-history-v1");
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
        void Diagnostic(string code, string message, string subject, string? expected = null, string? actual = null,
            string? hint = null, ShaderSourceSpan? source = null)
        {
            if (diagnostics.Count >= MaximumDiagnostics - 1) { omittedDiagnostics++; return; }
            diagnostics.Add(RenderingAuthoringDiagnostics.Create(code, message, subject, expected, actual, hint,
                target: target, connectionPath: [subject], source: source));
        }
        if (!known)
            Diagnostic("TARGET_UNKNOWN", "The engine has no registered build route for this target.", "target", string.Join(",", targets), target, "Use an explicit registered target such as windows, steam-windows, android or webgpu.");
        else if (!compiler)
            Diagnostic(canonical == "switch2" ? "TARGET_PLATFORM_SDK_REQUIRED" : "TARGET_COMPILER_NOT_IMPLEMENTED", "The target's shader cook route is not implemented in this engine.", "target", "implemented shader cook route", backend, "Use a registered implemented route or add the target backend and its platform integration.");
        if (known && !runtime)
            Diagnostic("TARGET_RUNTIME_NOT_IMPLEMENTED", "Shader cooking and runtime integration are separate; this target's engine host is not implemented.", "target", "implemented lifecycle/surface/runtime adapter", canonical, "Keep Windows development available; implement and validate the target host before publication.");
        if (canonical == "webgpu")
        {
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
                foreach (var material in authoringPlan.InspectMaterialPrograms())
                    foreach (var diagnostic in material.CheckWebGpu())
                    {
                        executable = false; shaderCompatible = false;
                        Diagnostic(diagnostic.Code, diagnostic.Message, diagnostic.Subject ?? "material-program:" + material.Id, diagnostic.Expected, diagnostic.Actual, diagnostic.Hint);
                    }
                foreach (var pass in authoringPlan.InspectPasses())
                {
                    if (authoringPlan.InspectGeometryPrepassIds().Concat(authoringPlan.InspectMaterialPrepassIds()).Contains(pass.Id, StringComparer.Ordinal)
                        && pass.Program is { } preProgram && (RenderViewInputs.RequiresImplicitDepth(preProgram)
                            || preProgram.Resources.Any(r => r.Kind == "depth2D")))
                    {
                        executable = false;
                        Diagnostic("TARGET_WEBGPU_PREPASS_SCENE_DEPTH_UNSUPPORTED", "Pre-raster writers cannot read the current Scene Depth.", "pass:" + pass.Id,
                            "Camera-only View or prior numeric resources", "current Scene Depth", "Move this read after raster or remove the dependency cycle.", ProgramSource(preProgram));
                    }
                    if (pass.UpdateMode != RenderAuthoringComputeUpdateMode.EveryFrame)
                    {
                        executable = false;
                        Diagnostic("TARGET_WEBGPU_UPDATE_MODE_UNSUPPORTED", "The initial common WebGPU executor does not implement retained dispatch reuse.", "pass:" + pass.Id,
                            "EveryFrame", pass.UpdateMode.ToString(), "Retain this plan for Windows or implement input-reuse semantics before WebGPU publication.", ProgramSource(pass.Program));
                    }
                    if (pass.Samples.Values.Any(s => s.Kind is not ("colorBuffer" or "storageBuffer" or "depth2D" or "motion2D")))
                    {
                        executable = false;
                        Diagnostic("TARGET_WEBGPU_RESOURCE_UNSUPPORTED", "The common WebGPU executor supports Color, numerical Buffer, History, current Depth and rigid Motion samples.", "pass:" + pass.Id,
                            "colorBuffer,storageBuffer,depth2D,motion2D", string.Join(",", pass.Samples.Values.Select(s => s.Kind).Distinct(StringComparer.Ordinal)),
                            "Keep unsupported depth/image resources explicit and implement their target binding contract before publication.", ProgramSource(pass.Program));
                    }
                }
                foreach (var geometry in authoringPlan.InspectGeometryInputs().Where(g => g.WorldGrid is not null))
                {
                    executable = false;
                    Diagnostic("TARGET_WEBGPU_WORLD_GRID_UNSUPPORTED", "Generated vertex streams are supported; the WorldGrid correspondence and guard contract is not implemented in this WebGPU profile.",
                        "mesh:" + geometry.MeshId, "generated Geometry without WorldGrid", "WorldGrid", "Retain the WorldGrid contract and use Windows until its target guard is implemented.");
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
                "deferred" or "surface-raster" or "authored-gbuffer-lighting" or "authored-gbuffer-output" or "authored-gbuffer-layer" => "deferred-surface-v1",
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
                    ? feature.Feature is "forward-v1" or "tone-v1" or "color-shader-v1" or "numeric-compute-v1" or "numeric-compute-pair-v1"
                        or "buffer-copy-v1" or "history-v1" or "scoped-temporal-history-v1" or "numeric-history-input-v1"
                        or "compute-geometry-v1" or "compute-geometry-history-v1" or "depth-sampling-v1" or "rigid-motion-v1" or "forward-material-program-v1" or "material-field-v1" or "forward-material-field-v1"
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
        foreach (var pass in request.Passes)
        {
            var program = pass.Program;
            int declaredBuffers = pass.StorageBufferBindings ?? 0;
            if (program is not null && pass.Kind is "shader" or "compute")
                declaredBuffers = Math.Max(declaredBuffers, 4 + program.Resources.Count(r => r.Kind is "colorBuffer" or "storageBuffer" or "normalBuffer" or "roughnessBuffer")
                    + (RenderMotionSampling.RequiresMotion(program) ? 1 : 0));
            if (canonical == "webgpu" && declaredBuffers > WebGpuStorageBufferLimit)
            {
                shaderCompatible = false; executable = false;
                Diagnostic("TARGET_STORAGE_BUFFER_LIMIT", "The declared pass bindings exceed this engine's portable WebGPU profile.", "pass:" + pass.Id,
                    "storage-buffer-bindings <= " + WebGpuStorageBufferLimit, declaredBuffers.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "Pack compatible buffers or split the pass. This is the engine profile limit; inspect cooked reflection and actual adapter limits separately.", ProgramSource(program));
            }
            if (program is null) continue;
            if (canonical == "webgpu" && request.ExecutionProfile == RenderAuthoringWebGpuProfile && authoringPlan is not null)
            {
                if (program.UsesFoldRanges || program.UsesOutlinedComputeValidation || program.UsesOutlinedComputeNativeFunctions)
                {
                    shaderCompatible = false; executable = false;
                    Diagnostic("TARGET_WEBGPU_IR_FEATURE_UNVERIFIED", "This shader uses an IR feature guarded by the current WebGPU cooker.", "pass:" + pass.Id,
                        "IR without Fold or outlined validation/native functions", "schema:" + program.IrSchemaVersion,
                        "Retain the authored feature for Windows until WebGPU compiler and browser validation cover it.", ProgramSource(program));
                }
                if (RenderMotionSampling.RequiresMotion(program) && authoringPlan.InspectGeometryPrepassIds().Concat(authoringPlan.InspectMaterialPrepassIds()).Contains(pass.Id, StringComparer.Ordinal))
                {
                    shaderCompatible = false; executable = false;
                    Diagnostic("TARGET_WEBGPU_MOTION_PREPASS", "Current ObjectId/Motion resources belong to the post-raster phase.", "pass:" + pass.Id,
                        "post-raster Motion", "pre-raster Motion",
                        "Keep Motion consumers after raster; no producer dependency is silently removed.", ProgramSource(program));
                }
                if (pass.Kind != "material" && program.Resources.Any(r => r.Kind is not ("colorBuffer" or "storageBuffer" or "depth2D" or "motion2D")))
                {
                    shaderCompatible = false; executable = false;
                    Diagnostic("TARGET_WEBGPU_SHADER_RESOURCE_UNSUPPORTED", "The common executor does not bind normal/roughness, image, shadow, cube or GBuffer resources.", "pass:" + pass.Id,
                        "colorBuffer,storageBuffer,depth2D,motion2D", string.Join(",", program.Resources.Select(r => r.Kind).Distinct(StringComparer.Ordinal)),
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
            request.ExecutionProfile, diagnostics);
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
            writer.WriteStartArray("diagnostics"); foreach (var diagnostic in result.Diagnostics) RenderingAuthoringDiagnostics.WriteTo(writer, diagnostic);
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
