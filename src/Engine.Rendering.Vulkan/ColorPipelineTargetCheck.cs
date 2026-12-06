using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

public sealed partial class ColorPipelinePlan
{
    /// <summary>Exports this plan's owned pass/resource requirements and dedicated Deferred lighting IR for a GPU-free preflight.
    /// The full Scene and the default/named Forward Material program library are separate inputs and are not included here.</summary>
    public RenderTargetCheckRequest TargetCheckRequest()
    {
        var checks = new List<RenderTargetPassCheck>();
        var featureSubjects = new List<RenderTargetFeatureRequirement>();
        var geometryFeatures = new HashSet<string>(StringComparer.Ordinal) { Deferred is null ? "forward-v1" : "deferred-surface-v1" };
        if (UsesMaterialFields) geometryFeatures.Add(Deferred is null ? ForwardMaterialFieldCapability : MaterialShaderAuthoring.FieldCapability);
        if (UsesTransparentTemporalInputs) geometryFeatures.Add(MaterialShaderAuthoring.TransparentTemporalCapability);
        if (Deferred?.Layers.Count > 0) geometryFeatures.Add(RenderDeferredLayerDefinition.Capability);
        checks.Add(new("target:geometry", Deferred is null ? "forward" : "deferred", geometryFeatures.Order(StringComparer.Ordinal).ToArray()));
        if (UsesNumericTextures)
            checks.Add(new("target:numeric-textures", "glsl-numeric-texture", []));
        var transparentAppearancePasses = InspectTransparentLayerAppearancePasses().ToHashSet(StringComparer.Ordinal);
        foreach (var pass in passes)
        {
            var required = new HashSet<string>(StringComparer.Ordinal)
            {
                pass.Kind switch
                {
                    "shader" => "color-shader-v1", "compute" => "numeric-compute-v1",
                    "copy" => "buffer-copy-v1", "image" => "sampled-image-v1", _ => pass.Kind + "-v1"
                }
            };
            if (pass.ComputePair is not null) required.Add("numeric-compute-pair-v1");
            if (pass.NumericHistoryInputUniforms.Length > 0) required.Add(NumericHistoryInputCapability);
            if (UsesGeometryHistory && GeometryPrepassIds.Contains(pass.Id)) required.Add("compute-geometry-history-v1");
            if (transparentAppearancePasses.Contains(pass.Id)) required.Add(TransparentLayerHistoryAppearanceCapability);
            if (pass.ReadsDepth) required.Add("depth-sampling-v1");
            if (pass.ReadsSurface) required.Add("surface-data-v1");
            if (pass.ReadsMotion) required.Add("rigid-motion-v1");
            if (pass.Samples.Values.Any(sample => sample.CubeAsset is not null)) required.Add("hdr-cube-sampling-v1");
            if (pass.Samples.Values.Any(sample => sample.ShadowProducer is not null || sample.ForwardShadowLightId is not null)) required.Add("directional-shadow-v1");
            checks.Add(new(pass.Id, pass.Kind, required.Order(StringComparer.Ordinal).ToArray(), pass.Shader?.Program));
        }
        for (int index = 0; index < histories.Length; index++)
        {
            var history = histories[index];
            var required = new List<string> { "history-v1" };
            if (history.ResetScope == RenderHistoryResetScope.View) required.Add(ScopedHistoryCapability);
            if (history.ResetScope == RenderHistoryResetScope.PreserveAppearance) required.Add("preserve-appearance-history-v1");
            if (history.AppearanceScope == RenderHistoryAppearanceScope.TransparentLayer) required.Add(TransparentLayerHistoryAppearanceCapability);
            checks.Add(new("target:history:" + index, "history", required.ToArray()));
        }
        for (int index = 0; index < GeometryInputs.Count; index++)
        {
            var geometry = GeometryInputs[index];
            checks.Add(new("target:geometry-input:" + index, "geometry", ["compute-geometry-v1"]));
            // A valid MeshId can occupy all 128 characters. Keep it in the diagnostic subject,
            // while reserved ordinal row IDs cannot collide with legacy user-* pass IDs.
            featureSubjects.Add(new("compute-geometry-v1", "mesh:" + geometry.MeshId));
        }
        if (Deferred is { } deferred)
        {
            checks.Add(new("target:deferred:lighting", "authored-gbuffer-lighting", ["deferred-surface-v1"], deferred.Lighting.Program, 1));
            if (deferred.Guides is { } guides)
                checks.Add(new("target:deferred:guides", "authored-gbuffer-lighting", ["deferred-surface-v1", "surface-data-v1"], guides.Program, 1));
            foreach (var output in deferred.Outputs.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                checks.Add(new("target:deferred:output:" + output.Key, "authored-gbuffer-output", ["deferred-surface-v1"], output.Value.Package.Program, 1));
            foreach (var layer in deferred.Layers.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                checks.Add(new("target:deferred:layer:" + layer.Key, "authored-gbuffer-layer", ["deferred-surface-v1", RenderDeferredLayerDefinition.Capability], layer.Value.Package.Program, 1));
        }
        return new(checks, featureSubjects);
    }

    public RenderTargetCheckResult CheckTarget(string target)
    {
        var check=RenderTargetSupport.Check(TargetCheckRequest(),target);
        if (UsesGlslScreenPasses && (check.CanonicalTarget != "windows" || Deferred is not null ||
            Composition?.Profile.Msaa is { } screenMsaa && screenMsaa != RenderMsaaSamples.Disabled))
        {
            var screen = RenderingAuthoringDiagnostics.Create("GLSL_SCREEN_TARGET_UNSUPPORTED",
                "GlslScreenTarget requires Windows Vulkan Forward without MSAA.", "target:geometry",
                "Windows Vulkan Forward without MSAA", check.CanonicalTarget,
                "Select Windows Forward without MSAA or omit GlslScreenTarget.", target: target);
            return new(check.Target, check.CanonicalTarget, check.Backend, check.ShaderTarget, check.CompilerImplemented,
                check.RuntimeImplemented, false, false, check.ExecutionProfile, [..check.Diagnostics, screen], check.StorageBufferBudgets);
        }
        if (HasRasterOutputs && check.CanonicalTarget != "windows")
        {
            var raster = RenderingAuthoringDiagnostics.Create("MATERIAL_RASTER_MRT_WEBGPU",
                "Raster outputs require opaque Windows Vulkan Forward.", "target:geometry", "Windows Vulkan Forward",
                check.CanonicalTarget, "Select Windows or remove the RasterOutput declarations.", target: target);
            check = new(check.Target, check.CanonicalTarget, check.Backend, check.ShaderTarget, check.CompilerImplemented,
                check.RuntimeImplemented, false, false, check.ExecutionProfile, [..check.Diagnostics, raster], check.StorageBufferBudgets);
        }
        if (Composition?.Profile.HdrColor is { } color && color != RenderHdrColorFormat.Rgba32Float && check.CanonicalTarget != "windows")
        {
            var hdr = RenderingAuthoringDiagnostics.Create("RENDER_HDR_COLOR_FORMAT_UNSUPPORTED",
                $"{color} main HDR requires Windows Vulkan Forward.", "target:geometry", "Windows Vulkan Forward",
                check.CanonicalTarget, "Use the default Rgba32Float setting for this target.", target: target);
            check = new(check.Target,check.CanonicalTarget,check.Backend,check.ShaderTarget,check.CompilerImplemented,
                check.RuntimeImplemented,check.ShaderCompileCompatible,false,check.ExecutionProfile,[..check.Diagnostics,hdr],check.StorageBufferBudgets);
        }
        if(Composition?.Profile.Msaa is not { } samples || samples==RenderMsaaSamples.Disabled || check.CanonicalTarget=="windows")
            return check;
        var diagnostic=RenderingAuthoringDiagnostics.Create("TARGET_FORWARD_MSAA","The profile selects multisampling, which requires Windows Vulkan Forward.",
            "target:geometry","Windows Vulkan Forward",check.CanonicalTarget,"Use a supported target profile.",target:target);
        return new(check.Target,check.CanonicalTarget,check.Backend,check.ShaderTarget,check.CompilerImplemented,check.RuntimeImplemented,
            check.ShaderCompileCompatible,false,check.ExecutionProfile,[..check.Diagnostics,diagnostic],check.StorageBufferBudgets);
    }
}
