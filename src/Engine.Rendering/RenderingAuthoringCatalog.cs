using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

public sealed record RenderingAuthoringLimit(string Name, long Value, string Unit);
public sealed record RenderingAuthoringContract(string Id, string Layer, string Status, string Purpose,
    string[] PublicApi, string[] Inputs, string[] Outputs, string[] Stages, string[] ResourceKinds,
    string[] RequiredCapabilities, RenderingAuthoringLimit[] Limits, string[] Unsupported,
    string[] Documentation, string ExampleCode, string ExampleScope);
/// <summary>Engine route facts supplied by a backend catalog. These are separate from a queried device and certification.</summary>
public sealed record RenderingAuthoringTargetState(string Target, string Backend, bool CompilerImplemented,
    bool RuntimeImplemented, bool RequiresPlatformSdk, string IntegrationRoute, string VerificationStatus);

/// <summary>
/// Small explicit contract registry for public rendering authoring. It describes existing capabilities;
/// loading it does not compile a Shader, query a device, or imply that a target was tested.
/// </summary>
public static class RenderingAuthoringCatalog
{
    public const int SchemaVersion = 1;
    public const string ApiVersion = "render-authoring-v96";
    public const int ColorPlanSchemaVersion = 36;

    private static readonly RenderingAuthoringContract[] contracts =
    [
        new("color.tonemap", "authoring", "implemented-limited",
            "Linear HDR to display sRGB: Reinhard default, explicit ACES filmic or None (clamp then encode). DisplaySrgb is an explicit final encoded Color.",
            ["RenderAuthoringBuilder.ToneMap", "ToneMapOperator", "ColorOutputEncoding", "GlslOutputs.Color", "RenderToneMapping.AcesFilmic", "RenderToneMapping.WithExposure", "RenderAuthoringComposer.SetToneMap", "RenderTargetCompositionBuilder.SetToneMap"],
            ["LinearColor", "saved explicit exposure for profile tone"], ["SrgbColor"], ["Compute Color"], [], [], [],
            ["explicit profile tone replaces legacy exposure/contrast/saturation", "exposure change requires new candidate"],
            ["eng/binary-sdk/docs/api-authoring.md", "eng/binary-sdk/examples/tonemap/README.md"],
            "composer.SetToneMap(ToneMapOperator.AcesFilmic,1f);",
            "Default Reinhard retains the existing pass and settings. Explicit profile tone uses typed shader graph, saved exposure and normal Cook/Inspect/save/Recompile."),
        new("device.budget", "execution-plan", "implemented-limited",
            "Vulkan explicit input and actual native budgets; unspecified uses legacy preset. Counts and device capabilities are separate.",
            ["RenderBudgetPolicy", "ColorPipelineBuilder.UseDeviceBudget", "ShaderGraphBuilder(ShaderCapacity.DeviceBudget,inputBudgetBytes)", "RenderAuthoringBuilder(resourceProfile:DeviceBudget,deviceBudget:policy)", "ForwardRenderer.QueryMemoryBudget/InspectResourceBudget", "RenderDeviceCapabilities.Limits/Memory", "RenderBudgetSupport.Query", "RenderPipelineArchive.Read/Load/LoadProbe", "PipelineArchiveBudget.FromInputBytes", "IRenderLiveDeviceBudget", "ForwardScene.DeviceBudget", "RenderSceneBuilder(RenderBudgetPolicy)", "RenderSceneDocumentJson.Load(path,policy)", "Texture2DAsset/TextureCubeAssetの明示予算constructor", "UiCanvas(width,height,policy)"],
            ["入力byte", "native byte", "in-flight/upload予約byte"], ["必要量/予算の診断", "旧owner保持"], [], [], [RenderBudgetPolicy.Capability,RenderSceneBudget.Capability],
            [new("defaultInputBytes",RenderBudgetPolicy.DefaultInputBytes,"互換予算byte"),new("compatibilityNativeBytes",RenderBudgetPolicy.CompatibilityMemoryBytes,"互換予算byte")],
            ["WebGPU DeviceBudget", "全VRAM/process heap認証"], ["spec/render-device-budget-v1.md", "spec/material-device-abi-v1.md"],
            "c.Resources.UseDeviceBudget(new RenderBudgetPolicy(nativeBytes:268435456,inputBytes:8388608));",
            "Renderer queries actual device, Catalog not GPU. DPV7/TPB3・Scene10・library7読込は明示予算要。Scene件数・Mesh・Texture寸法・UIは新方式で予算・実deviceを検査。"),
        new("material.device-abi", "authoring", "implemented-limited",
            "Variable Uniform/Texture/Field/Program/Light based on explicit budgets and actual device; legacy ABI retained.",
            ["ShaderGraphBuilder.BuildSurface(entry,surface,deviceMaterialAbi:true)", "RenderShaderBuilder.BuildSurface(entry,surface,deviceMaterialAbi:true)", "MaterialProgramBinding(...,deviceBudget)", "MaterialProgramLibrary(...,deviceBudget)", "RenderLighting(lights,deviceBudget)", "MaterialShaderAuthoring.InspectDeviceAbi", "ForwardRenderer.InspectMaterialPrograms"],
            ["DeviceBudgetのPlanとScene", "Shader入力byte予算", "実deviceのUBO/storage range・stage別descriptor制限"],
            ["IR35", "Material package3/4", "library8", "DPV7可変slot", "全Light走査の費用診断"],
            ["Fragment Surface"], ["texture2D", "textureCube", "storageBuffer", "sceneLights"], [MaterialShaderAuthoring.DeviceMaterialCapability], [],
            ["WebGPU", "clustered lights", "Shadow cascade構成の拡張", "push constant構造の変更"], ["spec/material-device-abi-v1.md"],
            "var g=new ShaderGraphBuilder(ShaderCapacity.DeviceBudget); var p=g.BuildSurface(\"surface\",surface,deviceMaterialAbi:true);",
            "UBO: 16byte slot. Check final layout incl. automatic bindings. Each fragment scans every Light; Inspect reports count and cost."),
        new("resource.field", "authoring", "implemented-limited",
            "Named numeric row-atlas slots and typed channels on an explicit uniform or piecewise world domain.",
            ["RenderFieldAxis", "RenderFieldDomain2D", "RenderFieldLayout", "RenderFieldSlot", "RenderFieldChannel<T>", "RenderFieldCoordinates", "RenderFieldBinding.BindCurrent/BindHistory", "WorldObstacleField.Create/Save/Load/Sample", "WorldObstacleFieldAuthoring.Bind/Sample/ContactSupport"],
            ["finite monotonic world/sample knots", "named RGBA channels", "current buffer or completed numeric History"],
            ["shared Compute/Fragment coordinates", "typed numeric samples"], ["Compute", "Fragment"], ["storageBuffer"], [],
            [new("axis-knots",16,"per-axis"),new("backend-row-slices",4,"Vulkan maximum")],
            ["implicit allocation or History store", "color conversion", "Material History", "world wrap", "automatic physical simulation"],
            ["spec/render-foundation-api-v1.md", "spec/world-obstacle-field-v1.md"],
            "var field=RenderFieldBinding.BindCurrent(b,layout,current); var rho=field.Sample(\"state\",point).Read<ShaderFloat>(\"density\");",
            "CPU authoring declaration lowers to existing resources and Shader IR; backend extent and owner checks remain explicit."),
        new("shader.numeric", "authoring", "implemented-limited",
            "Typed numeric vector construction, component selection, math and Boolean composition.",
            ["ShaderGraphBuilder.Vector2/Vector3/Vector4", "ShaderGraphBuilder.Component/Components", "ShaderGraphBuilder.Abs/Floor/Frac/Clamp/Smoothstep", "ShaderGraphBuilder.Equal/Not/And/Or"],
            ["same-owner numeric None expressions", "explicit source spans"], ["typed numeric expressions"],
            ["Compute", "Fragment"], [], ["typed-numeric-expressions-v1"],
            [new("nodes",4096,"per-program"),new("native-functions",32,"per-program")],
            ["implicit semantic stripping", "arbitrary CLR execution", "recursive GPU functions"],
            ["spec/render-foundation-api-v1.md"],
            "var f=g.Smoothstep(g.Constant(0f),g.Constant(1f),g.Abs(x));",
            "Existing Less/Select/FoldRange/ShaderComponent remain available; reuse returned expressions explicitly."),
        new("diagnostics.render-foundation", "development", "implemented-limited",
            "Native-expression preflight, CPU logical resource budgets and bounded completed geometry guard provenance.",
            ["ShaderAuthoringInspection", "ColorPipelinePlan.InspectResourceBudget", "ForwardRenderer.InspectGeometryFailure", "RenderGeometryGuardReceipt.Decode", "RenderGeometryFailureDiagnostic.ToAuthoringDiagnostic"],
            ["Shader program or Native declaration", "render extent", "completed sixteen-byte GPU receipt"],
            ["used/limit breakdown", "producer navigation", "stream-wide failure reason union"], [], [], [],
            [new("geometry-receipt",16,"bytes-per-stream")],
            ["total driver GPU residency", "automatic image readback", "proven failing intermediate node", "reason details from legacy guard products"],
            ["spec/render-foundation-api-v1.md"],
            "var budget=plan.InspectResourceBudget(1920,1080); var failure=renderer.InspectGeometryFailure();",
            "Guard details require updated fixed Vulkan guards; legacy products remain accepted with unspecified reasons."),
        new("resource.image", "authoring", "implemented-limited",
            "Float Images.",
            ["ColorPipelineBuilder.Image", "ColorSampleBinding.Image", "RenderImageFormat", "RenderResourceLifetime", "ColorPipelineBuilder.UseResourceProfile", "ColorPipelinePlan.InspectImages", "ForwardRenderer.ReadPipelineImage", "ForwardRenderer.InspectTransientBufferReuse"],
            ["owned Float4", "R32Float/Rg32Float/Rgba32Float", "numeric/color"],
            ["Texture2D", "retained diagnostics"], ["Compute", "Color"], ["storageBuffer", "texture2D"], ["sampled-image-v1"],
            [new("images",8,"per-plan"),new("extended-passes",24,"per-plan"),new("extended-graph-resources",96,"per-graph")],
            ["mip/3D/integer/half", "sRGB float", "transient readback", "implicit conversion", "retained/overlap reuse"],
            ["spec/render-image-resources-v1.md"],
            "c.Resources.Image(\"i\",buffer,RenderImageFormat.R32Float);",
            "Extended."),
        new("screen-space.effects", "authoring", "implemented-limited",
            "AO/SSR/GGX/point History; opaque single-bounce SSGI with current-frame fallback.",
            ["ScreenSpaceEffectsAuthoring.Build", "ScreenSpaceEffectsOptions", "ScreenSpaceEffectsOptions.ReuseSpatialCenterFetches", "RenderViewShader.Reconstruct/Project/TexelUv/IncidentDirection/DepthIsMonotonic", "ScreenSpaceAmbientOcclusion.Visibility/Apply", "ScreenSpaceReflection.Trace/Add", "ScreenReflectionComposition.SpecularWeight/BlendShaded", "TemporalScreenSpaceEffects", "RenderMotionShader.SurfaceIdentity", "ScreenDepthHierarchyAuthoring", "ScreenSpaceReflectionQuality.TraceRefined", "ScreenSpaceReflectionProjected.Trace", "ScreenReflectionAuthoring.Build", "ScreenReflectionOptions", "ScreenReflectionHitRecord.Encode/Read/Decode", "ReflectionHistoryValidation.SourceRecord/RequireSource/RequirePoint", "ReflectionSignalFilter.Reflection", "ReflectionSignalFilter.Ggx/GgxSample", "ScreenReflectionFilterMode", "ScreenSpaceDenoise", "ShaderGraphBuilder.SampleWhen/SampleDepthWhen", "ScreenSpaceGlobalIllumination.DirectDiffuse/DonorRecord/Trace/Compose", "ScreenGlobalIlluminationOptions", "ScreenGlobalIlluminationComposition", "ScreenSpaceGlobalIllumination.ResolveTemporal", "ScreenSpaceGlobalIllumination.ResolveTemporalMotion", "ScreenGlobalIlluminationReactiveState.Prepare/Commit/Reset", "ScreenGlobalIlluminationTemporalState.Prepare/Commit/Reset", "RenderAuthoringBuilder.History/StoreColorHistory", "RenderAuthoringSample.Identity", "ScreenSpaceReflectionProjected.TraceRay"],
            ["Depth/Normal/Roughness/Motion", "linear HDR source", "world bounds", "maxRoughness (0,1]"],
            ["AO [0,1]", "reflection/hit/confidence"], ["Compute", "Color"],
            ["depth2D", "normal2D", "roughness2D", "colorBuffer", "storageBuffer", "motion2D"], ["surface-data-v1"],
            [new("aoSamples",ScreenSpaceAmbientOcclusion.MaximumSamples,"8..32"),new("ssrSteps",ScreenSpaceReflection.MaximumSteps,"8..64"),new("ggxSamples",ReflectionSignalFilter.MaximumGgxSamples,"8|16"),new("viewUniform",RenderViewInputs.CoordinateUniformFloatCount,"floats"),new("identityIrSchema",11,"version")],
            ["offscreen hits", "general nonrigid Motion", "implicit BRDF", "Material/Post View"],
            ["spec/screen-reflection-temporal-v1.md", "spec/scene-ssgi-v1.md", "spec/scene-ssgi-temporal-v1.md", "spec/scene-ssgi-motion-v1.md", "spec/scene-ssgi-hiz-v1.md"],
            "ScreenReflectionAuthoring.Build(c,view,\"ssr\",o);",
            "Appearance resets History; one View."),
        new("scene.forward", "authoring", "implemented-limited",
            "Scene.",
            ["RenderSceneBuilder", "RenderSceneFrame", "RenderGeometryHandle", "RenderMaterialHandle", "RenderInstanceHandle", "RenderCameraHandle", "ForwardRenderer.InspectCpuPreparation", "RenderSceneBuilder.InspectValidation", "ForwardRenderer.DrawSharedGpuFrame", "RenderSceneFrame.Camera", "RenderSceneBuilder.BuildFrame(directionalShadowSelectionCamera)", "RenderSceneValidationObservation.CameraHeadroomReuses/CameraHeadroomFallbacks", "ForwardRenderer.DeferredFrameSubmissionMode/IsGpuProfilingEnabled", "ForwardMaterial.Blend", "ForwardMaterialBlend"],
            ["ForwardMesh", "ForwardMaterial", "Texture2DAsset", "ForwardCamera", "RenderDirectionalLight", "ForwardBinding"],
            ["RenderSceneFrame", "ForwardFrameInput"], [], ["owned mesh", "opaque sRGB texture"], ["forward-v1"],
            [new("meshCount",128,"entries"),new("materialCount",128,"entries"),new("instanceCount",4096,"entries")],
            ["hierarchy/prefab/Light handles/alpha-transparency"],
            ["spec/render-60fps-priority-v1.md"],
            "renderer.DrawSharedGpuFrame(scene.BuildFrame(binding,camera),sceneId,sequence);",
            "Exact release."),
        new("scene.change", "authoring", "implemented-limited",
            "Atomic Scene edits.",
            ["RenderSceneBuilder.TryEdit", "RenderSceneBuilder.SetMaterialColor", "RenderSceneBuilder.SetInstanceMaterial", "RenderSceneBuilder.Remove", "RenderSceneBuilder.InspectAuthoring", "RenderSceneEditResult"],
            ["expected Revision", "owned handles/stable IDs", "C# edit callback"],
            ["result", "impact/subjects", "diagnostics"], [], [], [], [],
            ["automatic GPU upload", "impact as GPU proof", "hierarchy/prefab", "removed handles/ID reuse"],
            ["src/Engine.Rendering/RenderSceneBuilder.Authoring.cs", "plans/llm-rendering-authoring-roadmap.md"],
            "scene.TryEdit(revision,e=>e.SetMaterialColor(m,color));",
            "CPU only."),
        new("shader.typed-expression", "declaration", "implemented-limited",
            "Typed IR and GLSL.",
            ["ShaderGlslCompiler.Bind/BindResource/CompileVertex/CompileMaterial/CompileTranslucentMaterial/CompilePost", "GlslInputs.Vertex/Material/Post", "GlslOutputs.Material/Color/TranslucentMaterial", "ShaderExpressionCompiler.Bind/BindResource/Compile", "ShaderGraphBuilder", "ShaderGraphBuilder.BuildVertex", "RenderShaderBuilder.MaterialOpaqueColor/MaterialOpaqueViewDepth/MaterialScreenUv/MaterialFragmentViewDepth", "ShaderGraphBuilder.EnsureNative/OutlineComputeNativeFunctions", "ShaderExpr<T>", "ShaderProgram", "ShaderComponent<TInput,TOutput>/ShaderComponentContract", "ShaderGraphBuilder.InspectComponents/ShaderAuthoringInspection.InspectCost", "ShaderAuthoringInspection.InspectComponents/ShaderProgram.HasComponentAuthoringMetadata", "RenderAuthoringBuildResult.ShaderInspections", "ShaderGraphBuilder.When", "ShaderGraphBuilder.FoldRange", "ShaderGraphBuilder.ReuseComputeConstantProofs", "RenderViewShader.ProjectWithDepth", "RenderViewShader.DepthBounds", "ScreenSpaceRayDepthInterval", "ShaderViewDepthProjection", "ShaderGraphBuilder.Components", "ShaderGraphBuilder.Component"],
            ["ShaderFloat/Float2/Float3/Float4/Bool", "ShaderSemantic", "ShaderSourceSpan", "ShaderNumericChecks.FinalOutput"], ["ShaderProgram"],
            ["Compute", "Vertex", "Fragment"], ["texture2D", "textureCube", "sceneLights", "directionalShadow2D", "directionalShadowCascades2D", "colorBuffer", "storageBuffer", "depth2D", "normal2D", "roughness2D"], [],
            [new("nodes",ShaderGraphBuilder.MaximumNodes,"nodes"),new("parameters",ShaderGraphBuilder.MaximumParameters,"entries"),
             new("nativeFunctions",ShaderGraphBuilder.MaximumNativeFunctions,"entries"),new("sampledResources",ShaderGraphBuilder.MaximumResources,"entries")],
            ["CLR translation", "side effects", "all Stage/Resource pairs", "When outside Compute; body-value escape"],
            ["spec/shader-glsl-subset-v1.md", "spec/shader-authoring-v1.md", "spec/shader-sampling-v1.md", "spec/shader-conditional-regions-v1.md", "spec/compute-constant-proofs-v1.md", "spec/render-projected-view-depth-v1.md", "spec/scene-ssgi-interval-v1.md", "spec/numeric-shader-components-v1.md", "spec/compute-native-function-calls-v1.md", "spec/compute-fold-range-v1.md", "spec/shader-components-v1.md", "spec/shader-component-inspection-v1.md"],
            "g.Build(\"grade\",color);",
            "Compute When24/Depth25/Components27/NativeCalls28/Fold29: Float4/None; opt-in proofs. C#:128 calls; owned ports; eager checks."),
        new("shader.intent", "authoring", "implemented-limited",
            "Value edits.",
            ["RenderShaderBuilder", "RenderShaderParameter<T>", "RenderShaderDefinition", "RenderShaderDefinition.WithParameter", "RenderShaderBuilder.MaterialSurface/BuildSurface"],
            ["Color/Compute/Surface", "finite Float..Float4", "ABI"],
            ["definition", "Parameter", "values/samples"], ["Compute", "Fragment Surface"],
            ["texture2D", "textureCube", "sceneLights", "directionalShadow2D", "directionalShadowCascades2D", "colorBuffer", "storageBuffer", "depth2D", "normal2D", "roughness2D", "previous-frame colorBuffer"], [],
            [new("nodes",ShaderGraphBuilder.MaximumNodes,"nodes"),new("sampledResources",ShaderGraphBuilder.MaximumResources,"entries; ABI may restrict")],
            ["Bool Uniform", "fixed Material inputs", "Material Color/Depth/Normal/Roughness/direct History/Vertex field", "CLR bodies", "all Resource/Kind pairs"],
            ["src/Engine.Rendering.Vulkan/RenderShaderAuthoring.cs", "spec/material-program-bindings-v3.md"],
            "d.WithParameter(gain,.8f);",
            "Stage/resources."),
        new("material.program-binding", "authoring", "implemented-limited",
            "Material bindings.",
            ["MaterialProgramBinding", "RenderSceneBuilder.BindMaterialProgram", "RenderShaderBuilder.Buffer", "MaterialProgramBinding.WithFields", "RenderMaterialFieldBinding", "ColorPipelinePlan.InspectMaterialInputs", "ForwardRenderer.InspectMaterialFields"],
            ["MaterialProgramLibrary", "Fragment Float..Float4/Bool 0|1", "Texture2DAsset/TextureCubeAsset", "sceneLights: RenderLighting", "fixed retained RGBA32F current field"],
            ["owned binding"], ["Fragment"], ["texture2D", "textureCube", "sceneLights", "directionalShadow2D", "directionalShadowCascades2D", "storageBuffer"], ["forward-v1", MaterialShaderAuthoring.FieldCapability,"forward-material-field-v1"],
            [new("numericUniforms",MaterialProgramBinding.MaximumUniforms,"entries"),new("textures",MaterialProgramBinding.MaximumTextures,"2D+Cube entries"),
             new("uniformStorage",MaterialProgramBinding.UniformBytes,"legacy bytes"),new("fieldUniformStorage",MaterialProgramBinding.FieldUniformBytes,"field bytes"),new("fields",4,"per-program"),new("programLibrary",8,"entries")],
            ["Material ColorBuffer/Depth", "RW Image", "general BSDF", "field Forward GPU2/implicit Profile/non-Windows/Vertex/transient/packed/mips", "field source Scene feedback"],
            ["spec/material-program-bindings-v3.md", "spec/material-lighting-environment-v1.md", "spec/material-fields-and-coast-v1.md"],
            "scene.BindMaterialProgram(\"stone\",binding);",
            "WithUniforms: no Cook; retained RGBA32F field prepasses before fused Deferred or explicit HDR Forward GPU1."),
        new("material.normal-mapping", "authoring", "implemented-limited",
            "Normals/explicit Fragment footprint.",
            ["MaterialNormalMapping.Decode/ToWorld", "ShaderTextureFootprint.MipLevel"],
            ["Float4/None Data", "Float/None strength", "Fragment tangents", "footprint:UV/dimensions Float2/None"],
            ["Float3/TangentNormal", "Float3/WorldNormal"], ["Fragment Surface"], ["texture2D"], ["float32", "forward-v1"], [],
            ["MikkTSpace vertex tangents", "degenerate UV derivatives", "implicit -Y conversion"],
            ["spec/material-lighting-environment-v1.md", "spec/ocean-reference-quality-foundation-v1.md"],
            "MaterialNormalMapping.ToWorld(g,normal,surface.Normal);",
            "+Y; rgb*2-1; finite TBN. MipLevel:isotropic Fragment-only ddx/ddy UV; clamp to actual mips."),
        new("material.direct-lighting", "authoring", "implemented-limited",
            "Lighting terms.",
            ["RenderLight", "RenderLighting.WithLight/WithoutLight", "RenderShaderBuilder.SetLighting", "RenderShaderDefinition.WithLighting", "MaterialLighting.Direct/Lit", "ShaderLightingTerms", "SurfaceLightingComposition.Create/ComposeBase/ComposeTotal/ReplaceReflection"],
            ["linear HDR", "Directional:radiance; Point/Spot:radiant intensity", "Light IDs; shaded indirect"],
            ["Float3/LinearColor", "engine-opaque-surface-resources-v4"], ["Fragment Surface", "G-buffer Lighting Compute"], ["sceneLights"], ["forward-v1"],
            [new("lights",RenderLighting.MaximumLights,"entries"),new("lightUbo",RenderLighting.LightBufferBytes,"bytes")],
            ["Point/Spot CastShadow=true", "clustered lights"],
            ["spec/material-lighting-environment-v1.md", "spec/surface-lighting-authoring-v1.md"],
            "shader.SetLighting(lighting);",
            "Emission once; cutoff."),
        new("material.directional-shadow", "authoring", "implemented-limited",
            "Shadow.",
            ["RenderAuthoringComposer.DirectionalShadow/DirectionalCascades", "RenderShadowCascadeFitting.Fit", "RenderDirectionalShadow.WithProjection/WithCascades/Refit/HasSameLayout/WithFilter", "RenderShadowFilter", "RenderSceneFrame.WithDirectionalShadowValues", "RenderAuthoringJob.SetDirectionalShadowValues", "RenderDirectionalSunValues/RenderAuthoringJob.SetDirectionalSunValues", "RenderDirectionalSunDeferredValues", "RenderShaderBuilder.Shadow", "ColorSampleBinding.Shadow", "ShaderGraphBuilder.ShadowVisibility", "MaterialLighting.Direct/Lit", "ForwardRenderer.InspectDirectionalShadows/ReadDirectionalShadow/InspectDeferredShadows/ReadDeferredShadow"],
            ["Directional Shadow", "Scene; ortho VP", "bias [0,1]; radius0/1; Nearest/Interpolated"],
            ["visibility [0,1]", "maps/splits/blend", "telemetry"], ["Fragment Surface", "G-buffer Lighting Compute", "Color", "Compute"], [RenderShadowSampling.Kind, RenderShadowSampling.CascadeKind, RenderShadowSampling.InterpolatedKind, RenderShadowSampling.InterpolatedCascadeKind], [RenderShadowSampling.Capability, RenderShadowSampling.CascadeCapability, RenderShadowSampling.InterpolatedCapability, "depthAttachmentSampled"],
            [new("owners",RenderDirectionalShadow.MaximumMaps,"entries"),new("cascades",RenderDirectionalShadow.MaximumCascades,"maps"),new("maximumSize",RenderDirectionalShadow.MaximumSize,"pixels"),new("cascadeParameters",RenderDirectionalShadow.CascadeParameterBytes,"bytes")],
            ["Point/Spot; legacy Post; skin/transparent", "ordinary layout/direction changes; Sun transaction requires complete Deferred bindings", "RENDER_SUN_DEFERRED_BINDING_REQUIRED", "RENDER_SUN_CLOUD_BINDING_REQUIRED", "RENDER_SHADOW_VALUES_LAYOUT", "MATERIAL_SHADOW_LIGHT", "RENDER_SHADOW_OWNER", "COLOR_SHADOW_PRODUCER_REQUIRED", "RENDER_SHADOW_CASCADE_SPLITS"],
            ["spec/cascaded-directional-shadow-v1.md", "spec/shadow-projection-values-v1.md", "spec/shadow-interpolation-v1.md"],
            "job.SetDirectionalShadowValues(s,s.Revision,next,frame);",
            "Value updates; filter/layout/direction candidates."),
        new("material.environment", "authoring", "implemented-limited",
            "IBL/Probe.",
            ["TextureCubeAsset", "Cube.Direction", "CubePayload.Encode/Decode", "EnvironmentLighting.Bake/FromBaked", "EnvironmentLightingBakeSession.Advance/Complete", "DynamicProbeUpdateJob.Advance/Inspect/Complete", "DynamicProbeFrameBudget", "DynamicGiSceneCapture.AcceptedDependencyKey/AcceptedChangeKey/CreateSource", "DynamicGiCaptureScheduler.ObserveSource/Advance/TryGetReady/AcceptReady/RejectReady/Completion", "DynamicGiCaptureGeneration.RequireCurrent", "DynamicProbeCaptureContext.Inspect/Completion/Dispose", "DevelopmentPipelinePackage.WithDeferredMemoryBudget", "DynamicGiSource.Create", "DynamicGiScope", "DynamicGiUpdatePolicy", "DynamicGiFreshness", "DynamicGiRuntimeController.ObserveSource/Advance/Inspect/Cancel/Retry/Completion", "RenderAuthoringJob.PrepareDynamicGiUpdate/TryCommitDynamicGiUpdate/TryApplyProbeUpdate/PrepareProbeUpdate/TryCommitProbeUpdate", "DynamicProbeUpdateQueue.Schedule/Advance/TakeCompleted", "DynamicProbeSchedulingPolicy", "DynamicProbeBackgroundUpdate.Inspect/Complete/Completion", "PipelineDevelopmentSession.PrepareOwned/TryCommitPrepared", "PreparedPipelineChange.Ready/Inspect/Completion", "RenderBackgroundOptions", "PreparedRendererSet.TakeCandidate/CommitRetire/RejectCandidate/Inspect/Completion", "ForwardRenderer.BeginFrameLatencyObservation/EndFrameLatencyObservation", "PipelineDevelopmentSession.TryApplyOwned", "RenderShaderBuilder.Cube", "ShaderGraphBuilder.SampleCube", "MaterialEnvironment.Radiance/DiffuseRadiance", "StaticDiffuseProbeBakeJob.Bake/RequireCurrentSource", "StaticDiffuseProbeCaptureOptions", "MaterialDiffuseProbe.Radiance", "StaticProbeCoverage.Box/HalfSpace", "StaticProbeCoverageBuilder", "StaticProbeBakePlanning.Estimate/Bake/AssessUpdate", "StaticProbeBakeBudget", "StaticProbeAsset.Create/Save/Load/Inspect/RequireCurrentSource/Rebake", "StaticProbePipelineAsset.Create/WithProbe/WithPipeline/Save/Load/Inspect", "StaticProbePipelineAsset.WithProbe(Probe,Visibility)", "StaticProbeVisibility.Bind", "StaticProbeVisibilityBinding.Factor", "StaticProbePairBakePlanning.Estimate/Bake/AssessUpdate", "StaticProbePairBakeBudget", "StaticProbePairBakeResult.CaptureTeardown", "StaticProbeAuthoringJob.Inspect/Bake", "StaticProbePlacement.Inspect", "StaticProbeVisibilityAsset.Create/Save/Load/Inspect/RequireProbe/RequireCurrentSource", "StaticProbeVisibilityBakeJob.Estimate/Bake", "StaticProbeVisibilityBakeBudget"],
            ["RGBA32F/Linear/alpha1", "yaw radians", "IncludeDeclaredShadows", "MATERIAL_CUBE_DEVICE_UNSUPPORTED"],
            ["diffuse irradiance/pi", "GGX mips", "LightingRadiance"], ["CPU", "Fragment Surface", "G-buffer Lighting Compute"], ["textureCube"], ["forward-v1"],
            [new("cubeSize",TextureCubeAsset.MaximumSize,"face pixels"),new("textures",MaterialProgramBinding.MaximumTextures,"2D+Cube"),new("bakeSamples",EnvironmentLighting.MaximumSamples,"per texel"),new("probeAssetBytes",1048576,"SPB1 bytes"),new("probePipelineBytes",524288,"TPB1/2 bytes")],
            ["Post/Compute Cube", "BRDF LUT", "multibounce/rays/hard deadline", "unnamed Shadow/Deferred capture", "DPV provenance", "TPB1 visibility receipt"],
            ["spec/static-probe-asset-v1.md", "spec/development-probe-pipeline-v1.md", "spec/static-probe-quality-budget-v1.md", "spec/static-probe-visibility-v1.md", "spec/static-probe-shared-capture-v1.md", "spec/static-probe-scene-tuning-v1.md", "spec/development-probe-visibility-v1.md", "spec/dynamic-probe-update-v1.md", "spec/development-probe-background-v1.md"],
            "gi.ObserveSource(source); gi.Advance(tick,frame);",
            "TPB2; active1/latest1; explicit lag."),
        new("material.specular-probe", "authoring", "implemented-limited",
            "Static GGX.",
            ["StaticSpecularProbeBakeJob.Bake/RequireCurrentSource", "StaticSpecularProbeCaptureOptions", "StaticProbeParallaxBox", "MaterialSpecularProbe.Radiance", "MaterialSpecularProbe.SampleDirection", "MaterialSpecularProbe.ProjectedPosition", "StaticProbeReflectionPlacement.Inspect", "StaticProbeVisibilityBinding.TraceReflection/TraceRay", "StaticProbeDepthParallaxOptions/Result", "StaticSpecularProbeDirectionBuilder", "StaticProbeCoverage.Box/HalfSpace", "StaticProbeCoverageBuilder", "MaterialEnvironment.SpecularRadiance", "EnvironmentLighting.FromBaked", "RenderSceneFrame.WithDirectionalShadowSelectionCamera", "StaticProbeAsset.Create/Save/Load/Inspect/RequireCurrentSource/Rebake", "StaticProbePipelineAsset.Create/WithProbe/Save/Load/Inspect", "StaticProbePipelineAsset.WithProbe(Probe,Visibility)", "StaticProbeVisibility.Bind", "StaticProbeVisibilityBinding.Factor", "StaticProbePairBakePlanning.Estimate/Bake/AssessUpdate", "StaticProbePairBakeBudget", "StaticProbePairBakeResult.CaptureTeardown", "StaticProbeAuthoringJob.Inspect/Bake", "StaticProbePlacement.Inspect"],
            ["Source", "1..2 donors", "outsideRadiance"],
            ["GGX mip Cube", "Float3/LinearColor"], ["Fragment Surface", "G-buffer Lighting Compute"], ["textureCube"], ["forward-v1"],
            [new("donors",2,"entries"),new("captureAxis",TextureCubeAsset.MaximumSize,"16+ pixels"),new("specularAxis",TextureCubeAsset.MaximumSize,"1+ pixels"),new("diffuseAxis",16,"1+ pixels"),new("bakeSamples",EnvironmentLighting.MaximumSamples,"1+ per texel"),new("combinedTextures",MaterialProgramBinding.MaximumTextures,"2D+Cube"),new("probeAssetBytes",1048576,"SPB1 bytes"),new("probePipelineBytes",524288,"TPB1/2 bytes")],
            ["multibounce GI", "unnamed Shadow", "exact rays", "DPV receipt", "TPB1 visibility receipt"],
            ["spec/static-probe-asset-v1.md", "spec/development-probe-pipeline-v1.md", "spec/static-probe-quality-budget-v1.md", "spec/static-probe-visibility-v1.md", "spec/static-probe-shared-capture-v1.md", "spec/static-probe-scene-tuning-v1.md", "spec/development-probe-visibility-v1.md", "spec/static-probe-reflection-quality-v1.md"],
            "visibility.TraceReflection(b,surface);",
            "Static donors."),
        new("volume.fog", "authoring", "implemented-limited",
            "Volumes.",
            ["VolumeFogAuthoring.Build", "VolumeFogShader.Ray/Integrate/Composite", "BoundedVolumeAuthoring.Build", "BoundedVolumeOptions", "BoundedVolumeComposition.WithValues", "ShaderBoundedVolumePoint", "ShaderBoundedVolumeSample", "BoundedVolumeMediumBuilder", "BoundedVolumeSampleBuilder", "AtmosphereModel.SampleRay/DirectSunIrradiance", "AtmosphereSky.Create/BakeEnvironment", "AtmosphereSkyAuthoring.Build/SolarDisc", "AtmosphereSolarDiscSettings", "AtmosphereAuthoring.Build", "AtmosphereGpuAuthoring.Build", "AtmosphereLookupAuthoring.Build/BuildReusable", "AtmosphereTransportTable", "AtmosphereRuntimeController", "AtmosphereRuntimeAuthoring.TryApply/PrepareUpdate/TryCommitPrepared", "VolumetricCloudAuthoring.Build", "AtmosphereLowResolutionAuthoring.Build", "VolumetricCloudLowResolutionAuthoring.Build", "VolumeTransportResolutionOptions", "VolumeTransportResolutionOptions.UseComputePair", "VolumeTransportResolutionOptions.Unmatched", "VolumeTransportUnmatchedPolicy", "VolumeTransportAuthoring.Build/Composite", "VolumetricCloudLightingLutAuthoring.Build", "VolumetricCloudLightingLutShader.Generate/Transmittance", "VolumetricCloudLightingLutSettings", "VolumetricCloudShader.SolarTransmittance/Integrate(selfTransmission)", "VolumetricCloudAmbientRadianceFactory", "ShaderGraphBuilder.OutlineComputeValidation", "PreparedAtmosphereUpdate.Inspect/Completion", "CloudGroundShadowAuthoring.Build", "CloudGroundShadowComposition.WithSource", "DirectionalLightShader.Direct", "CloudTemporalAuthoring.Build", "CloudTemporalOptions", "AtmospherePipelineAsset.Create/Load/Save/ApplySun"],
            ["Depth/View; LinearColor; selected Sun/Surface", "Fog/atmosphere metres", "LUT XYZ:8/16/32; X*Z<=512; sun steps4/8/16", "Solar display diameter/limb/pixel edge/optional flare; same HDR Sun", "Cloud8/16/32; ambientRadiance linear RGB; external selfT compact/-3 Native; false:old IR"],
            ["RGB S/T; ground visibility; cloud History", "linear HDR"], ["Compute", "Color", "G-buffer Lighting Compute"], ["depth2D", "storageBuffer", "colorBuffer", "textureCube"], ["numeric-compute-v1", "hdr-cube-sampling-v1"],
            [new("steps",VolumeFogShader.MaximumSteps,"8 or16"),new("maxDistance",1_000_000,"world units"),new("authorPasses",2,"Fog; plus Tone"),new("recordBytesPerPixel",16,"Fog bytes"),new("downsampleLevel",3,"0..3")],
            ["implicit Light/Shadow", "full angular MS; froxel; wind/weather reprojection", "nonfinite optical depth"],
            ["spec/volume-fog-v1.md", "spec/atmosphere-sky-v1.md", "spec/visible-sun-v1.md", "spec/atmosphere-transport-v1.md", "spec/atmosphere-volume-performance-v1.md", "spec/atmosphere-background-and-cloud-lighting-v1.md", "spec/development-atmosphere-and-cloud-v1.md", "spec/water-time-and-optics-v1.md", "spec/vfx-volume-flow-v1.md"],
            "VolumetricCloudAuthoring.Build(c,view,\"c\",o,lightingLut:lut,ambientRadiance:ambient).Output;",
            "LUT128KiB; strict/offscreen; GPU retirement Completion; DPA1; static-world History; Sun Shadow. Bounded ellipsoid:near to opaque,8/16 Fold,zero-extinction emission,2Pass/1Record/0History,amount0 exact RGBA; no volume Temporal or joint sprite optics."),
        new("pipeline.color", "execution-plan", "implemented-limited",
            "Color/samples/values.",
            ["ColorPipelineBuilder", "ColorPipelinePlan", "ForwardRenderer.SetColorUniforms", "RenderShaderBuilder.Cube", "ColorSampleBinding.Cube", "RenderAuthoringBuilder.Cube", "RenderAuthoringSample.Cube", "RenderAuthoringPlan.InspectCubes", "ShaderGraphBuilder.SampleCube", "RenderShaderBuilder.RequireParameter", "LensPsfKernel.FromPupil", "LensPsfAuthoring.Build/Convolve/Evaluate", "LensPsfOptions", "MultiScaleBloomAuthoring.Build", "MultiScaleBloomOptions", "HeatDistortionAuthoring.Build", "HeatDistortionComposition.WithValues", "HeatDistortionOptions"],
            ["SceneColor/Depth", "cooked Color Shader", "Uniforms", "ColorSampleBinding"], ["plan", "Pass/Resource edges"],
            ["Compute"], ["textureCube", "texture2D", "colorBuffer", "storageBuffer", "depth2D"], ["forward-v1"],
            [new("authorPasses",16,"standard entries; includes Compute/Copy"),new("extendedAuthorPasses",24,"explicit Extended entries"),new("histories",4,"entries"),new("planSchema",ColorPlanSchemaVersion,"version"),new("lensTaps",64,"integer pixels; radius32")],
            ["general Raster", "multiple Views", "subresource writes"],
            ["spec/render-composition-v1.md", "spec/render-view-inputs-v1.md", "spec/general-render-passes-v1.md", "spec/lens-psf-v1.md", "spec/vfx-campfire-v1.md"],
            "b.Build(b.ToneMap(\"tone\",c));",
            "One View. Lens:linear HDR/fraction[0,1]/zero-outside; normalized RGB pupil PSF; finite direct convolution, not image FFT. Bloom:levels0..4/radius128;MaximumPrefilterLevel1..2(default2);L3 default5Pass6Buffer, limit1=6Pass7Buffer;max7Pass8Buffer; Heat:offset0..8px/1Pass/foreground clipped; artistic HDR response."),
        new("geometry.cpu-deformation-motion", "authoring", "implemented-limited",
            "Previous successful indexed CPU surface correspondence; current raster triangle interpolation.",
            ["ForwardMesh.FixedTopologyMotion", "RenderMotionFrame.TryGetPreviousDeformationWorldVertices", "RenderGBufferLayout.StandardHalfWithSurfaceUvAndDeformation", "RenderGBufferChannel.PreviousWorldX/PreviousWorldY/PreviousWorldZ/DeformationValid", "CpuDeformationMotionAuthoring.Merge", "ForwardRenderer.InspectCpuDeformationMotion"],
            ["opted-in CPU indexed Mesh", "exact same vertex count/indices and instance incarnation", "completed previous owner / World / Camera"],
            ["previous World XYZ and validity raster attachment", "previous UV / device depth / correspondence validity"],
            ["Vulkan Deferred vertex/Fragment", "Compute"], ["RGBA32F raster attachment", "owner vertex buffer"], ["forward-v1", "surface-data-v1"],
            [new("additionalAuthorPasses",0,"entries when merged"),new("additionalNumericHistories",0,"entries"),new("attachmentBytesPerPixel",16,"bytes"),new("gpuFramesInFlight",1,"completed owner")],
            ["GPU2/scheduled baseline", "multiple instances per opted-in Mesh", "GPU-generated streams", "changing vertex/index correspondence", "skin/custom vertex deformation", "saved previous runtime baseline", "other Target certification"],
            ["spec/cpu-deformation-motion-v1.md"],
            "mesh = mesh with { FixedTopologyMotion = true }; // select the deformation GBuffer layout and Merge in the existing Motion shader",
            "Explicit CPU contract. Old layouts/source/32-byte vertices remain unchanged; cold/reset/topology/incarnation invalidate correspondence. No extra authored Pass or History."),
        new("pipeline.surface-data", "declaration", "implemented-limited",
            "Surface guides.",
            ["RenderForwardOutputs.Normal/Roughness", "RenderDeferredOutputs.Depth/Normal/Roughness/Motion", "RenderDeferredGuidesAuthoring.Definition", "ColorSampleBinding.Normal/Roughness", "RenderShaderBuilder.Normal/Roughness", "RenderShaderBuilder.NormalBuffer/RoughnessBuffer", "ShaderGraphBuilder.SampleNormal/SampleRoughness", "ShaderGraphBuilder.SurfaceUvBuffer/SampleSurfaceUv", "ShaderGraphBuilder.SurfaceUv", "RenderAuthoringSample.SurfaceUv", "RenderDeferredOutputs.Attachment", "RenderGBufferLayout.StandardHalfWithSurfaceUv", "RenderGBufferChannel.SurfaceUvX/SurfaceUvY"],
            ["Normal/Roughness", "UV [0,1]", "same-UV Depth"],
            ["Float3/WorldNormal", "Float/None [0,1]", "Float2/None full-precision Surface UV", "RGBA32F; G-buffer16F"], ["Compute Color", "numerical Compute"], ["normal2D", "roughness2D", "normalBuffer", "roughnessBuffer", "surfaceUvBuffer"], ["surface-data-v1"],
            [new("viewCount",1,"views"),new("maximumLod",0,"LOD")],
            ["linear/repeat sampling", "mips", "tangent normals", "implicit Motion/reprojection", "Material feedback"],
            ["spec/render-surface-data-v1.md", "spec/deferred-pipeline-v1.md", "spec/ocean-rendering-priority-v1.md", "spec/ocean-reference-quality-foundation-v1.md"],
            "g.SampleNormal(s.Normal(\"n\",view.Normal),uv);",
            "Nearest/clamp/LOD0; top-left; Depth<1."),
        new("pipeline.numeric-buffer", "declaration", "implemented-limited",
            "Numeric buffers/water optics.",
            ["ColorPipelineBuilder.StorageBuffer/StorageBudget/Compute/ComputePair", "RenderShaderBuilder.BuildComputePair", "RenderComputeOutputBinding", "RenderAuthoringComposer.ComputePair", "RenderComputeUpdateMode", "ForwardRenderer.InspectComputeReuse/ResetComputeReuse", "ColorPipelineBuilder.Copy", "ColorSampleBinding.Buffer", "RenderBufferFormat", "ShaderGraphBuilder.LoadBufferTexel", "ColorPipelineBuilder.GeometryVertices", "ColorPipelinePlan.InspectGeometryInputs", "ForwardRenderer.InspectGeometryValidation", "OceanWaveAuthoring.Build", "OceanFftAuthoring.Build/BuildForHeightRms", "OceanFftDefinition.MeasureSpectrum/ComposeFields/EvaluateChoppy/EvaluateHeight", "OceanFftSettings.GridResolution/ButterflyStagesPerPass", "GridSplatAuthoring.Build/BuildFromMapping/Pack/Accumulate/Evaluate", "GridSplatAuthoring.BuildTiled/EvaluateTiled", "GridTiledOptions/GridSplatTileOptions/GridSplatMassUnits", "ShaderGridSplatTileContext", "GridTiledComposition.Bind/GridTiledDensityBinding.SampleBlended/SampleWorld", "GridSplatOptions.ReuseGatherCoordinates/Filter", "GridSplatFilter", "WaterForwardCausticsAuthoring.ProjectToHeightfield/Evaluate", "WaterSurfaceAuthoring.Build/BuildAuthored/BuildAuthoredShared", "ShaderWaterSurfaceShading", "WaterSurfaceShadingData.Sample", "WaterSurfaceAppearance", "WaterSurfaceAppearance.ReuseOpticalTerms", "WaterSurfaceDiagnosticView", "WaterSurfaceAppearance.FallbackOpticalPath/FallbackRadiance", "WaterSurfaceAppearance.CompositeClearBackground", "WorldTerrainHeight.Create/Save/Load/SampleWithGradient", "WorldTerrainHeightAuthoring.Bind/BindAtlas/SampleHeightOnly", "CoastalRunupAuthoring.SampleExpressions/Evaluate", "CoastalRunupOptions.ExpandBounds", "WaterFoamFlowSource", "WaterFoamAuthoring.Build/SlopeSource/BuildCoast/JacobianSource/WorldJacobianSource", "WaterCoastComposition.SampleWetness/SampleFlow", "WaterCoastOptions.ExportFlowField", "WaterFilmAuthoring.Surface/Coverage/Evaluate", "WaterSceneReflectionAuthoring.Trace/BlendIncident", "WaterSurfaceAppearance.SurfaceCoverage/RefractedFallbackOpticalPath/RefractionDonorConfidence", "WaterSurfaceAppearance.RefractionDonorSurfaceConfidence", "WaterSurfaceRefractionDonorContext", "WaterSurfaceRefractionDonorContext.DonorIdentity/SameUvIdentity", "WaterSurfaceAppearance.ReadRefractionDonorIdentity/SurfaceCoverageFromDonor", "WaterRefractionSurfaceMatchAuthoring.Confidence", "WaterSurfaceAppearance.SurfaceCoverageFromPosition", "WaterCausticsAuthoring.SampleEnhancement/SampleHeightPatch/Evaluate", "FoamDetailTexture.Create", "WaterFoamDetailAuthoring.Bind/Evaluate", "WaterFoamDetailBinding.SampleCoverage", "WaterFoamDetailOptions", "OceanFftFieldComposition.SampleSurface", "OceanCascadeAuthoring.Build", "OceanGeometryAuthoring.Build", "OceanFarFieldAuthoring.Build/CreateGeometry", "OceanSurfaceRecipe.SampleParameter", "OceanSurfaceData/OceanSurfaceDataRecipe", "OceanShaderComponents.CreateDepthEnvelope/CreateCoverageCore/CreateResidualNormal/CreateOpticalMicroSurface", "OceanResourceShaderComponents.CreatePeriodicFoamSample/CreateMaterialFoamDetail", "OceanSurfaceAuthoring.BlendHorizontal/SetWorldHeight/AddWorldHeight/Normal/HorizontalJacobian", "OceanGeometrySurfaceSampling.SampleRenderedSurface/Interpolate", "OceanGeometrySampleSpace", "OceanEnvironmentReflectionAuthoring.Build", "WorldBathymetry.Create/Save/Load", "WorldBathymetryAuthoring.Bind/AttenuateSurface/ShoreFoamSource", "UnderwaterAuthoring.Build", "OceanInteractionAuthoring.Build"],
            ["render/level0..11/fixed1..512", "RenderBufferUsage", "finite Float4;first N", "pair:RGBA32;equal extent/lifetime;distinct"],
            ["RenderStorageBuffer", "Plan20..25 GPU vertices/Material fields/numeric Geometry History"], ["Compute", "Color", "GPU Copy", "Geometry"], ["storageBuffer"], ["numeric-compute-v1", "buffer-copy-v1"],
            [new("fixedAxis",512,"1..512 pixels"),new("buffers",16,"standard entries"),new("extendedBuffers",24,"explicit Extended entries"),new("resolvedBufferBytes",256*1024*1024,"opt-in;default64MiB;other VRAM excluded"),new("computeGroupAxis",8,"threads")],
            ["Material storageBuffer", "feedback/multiple writers", "atomics/Image stores", "custom dispatch/groups", "parallel Queue"],
            ["spec/render-packed-buffers-and-guide-v1.md", "spec/render-60fps-priority-v1.md", "spec/atmosphere-background-and-cloud-lighting-v1.md", "spec/compute-geometry-and-ocean-v1.md", "spec/water-surface-and-fft-v1.md", "spec/water-surface-appearance-v1.md", "spec/water-shared-shading-v1.md", "spec/water-foam-and-large-fft-v1.md", "spec/ocean-rendering-priority-v1.md", "spec/ocean-reference-quality-foundation-v1.md", "spec/coastal-runup-v1.md", "spec/foam-detail-v1.md", "spec/water-time-and-optics-v1.md", "spec/forward-grid-caustics-v1.md", "spec/water-optical-term-reuse-v1.md", "spec/grid-gather-coordinate-reuse-v1.md", "spec/grid-splat-filter-quality-v1.md", "spec/grid-tiled-splat-v1.md", "spec/water-refraction-surface-match-v1.md", "spec/ocean-surface-consistency-v1.md", "spec/ocean-surface-data-v1.md", "spec/ocean-shader-components-v1.md", "spec/ocean-resource-shader-components-v1.md", "spec/ocean-foam-submersion-v1.md", "spec/deferred-layer-identity-v1.md"],
            "b.Compute(\"c\",code,retained);",
            "Geometry:compute-geometry-v1. Pair:numeric-compute-pair-v1. FFT8..256/grid128/group0 legacy/1..3 explicit. RMS!=bounds; Coast!=SWE. Shared shading:unit Normal/footprint0..10000/same pixel;+1080p31.64MiB. Splat:grid8..256/residual0..8;2Compute;R32/RGBA32;default tent;quadratic opt-in preserves mass, not centroid. Surface donor match multiplies strict confidence; no extra read. No mesh/dispersion. Coordinate/optical reuse:false keeps old graph; true keeps eager guards."),
        new("vfx.gpu-burst", "authoring", "implemented-limited",
            "Finite GPU burst.",
            ["GpuParticleAuthoring.BuildBurst", "GpuParticleAuthoring.CreateMesh", "GpuParticleAuthoring.EmissiveMaterial", "GpuParticleBurstOptions", "GpuParticleBurstComposition.WithTime", "GpuParticleBurstComposition.Positions/Velocities/Vertices", "ColorPipelinePlan.UsesGeometryHistory", "ForwardMaterial.Blend", "ForwardMaterialBlend", "RenderAuthoringJob.SetParameters/SaveCurrent", "ForwardRenderer.InspectGeometryValidation/InspectColorHistory", "PipelineDevelopmentSession.ReadPipelineTensor"],
            ["power-of-two capacity/seed", "Origin/Speed/Gravity/lifetime/radius/Bounds", "absolute clock/gap", "alpha1 texture/HDR radiance"],
            ["position/age;velocity/clock", "fixed tetrahedra", "Additive HDR RGB"],
            ["Compute", "Geometry", "Forward Fragment"], ["storageBuffer", "numeric previous-frame colorBuffer"],
            ["forward-v1", "forward-additive-hdr-v1", "numeric-compute-v1", "numeric-compute-pair-v1", "compute-geometry-v1", "compute-geometry-history-v1", "history-v1"],
            [new("capacity",16384,"power-of-two slots;minimum8"),new("numericHistories",2,"per burst"),new("geometryPlanSchema",25,"version")],
            ["Deferred/GBuffer/probe Additive", "billboard", "rate/events/slot recycling", "alpha-transparency/smoke", "sort/compaction/indirect/atomic", "Forward GPU2", "GPU state checkpoint/Gameplay authority"],
            ["spec/vfx-gpu-particles-v1.md", "plans/vfx-gpu-particles-progress.md"],
            "GpuParticleAuthoring.BuildBurst(c,\"burst\",\"mesh\",options);",
            "Fixed tetrahedra; 2 NumericHistory; conditional JSON25; Forward HDR RGB One+One; alpha/Depth/ID/Surface preserved; CastShadow=false. Clock idempotent; rewind/gap reset; save clock/declarations; load cold. HDR blend/independentBlend required; ordinary particle readback0."),
        new("vfx.gpu-emitter","authoring","implemented-limited","GPU emitter.",
            ["GpuParticleEmitterAuthoring.BuildEmitter/CreateMesh/BuildEmitterWithGeometry","GpuParticleEmitterController","GpuParticleEmitterSnapshotJson","GpuParticleEmitterComposition.WithFrame","RenderShaderBuilder.NumericHistoryInputUniform","GpuParticleEmitterOptions.BirthPath","GpuParticleBirthPathOptions"],
            ["finite rate/burst/clock/epoch"],["birth/velocity/generation","mesh stream"],["Compute","Geometry"],["storageBuffer","numeric History"],
            ["compute-geometry-history-v1","numeric-history-input-v1"],[new("capacity",16384,"slots"),new("sections",16,"events"),new("numericHistories",3,"legacy; packed2"),new("planSchema",26,"legacy; view-scoped27")],
            ["infinite event queue","free-list/indirect/atomic","Color History mixing","Forward GPU2","GPU checkpoint"],
            ["spec/vfx-gpu-emitters-v1.md","spec/vfx-birth-path-v1.md"],"GpuParticleEmitterAuthoring.BuildEmitter(c,id,mesh,options,input);",
            "Finite ring; ordinal%capacity replaces oldest. Same clock holds; new epoch accepts. Opt-in packed2 History; legacy3 unchanged. BirthPath:clamped quadratic offset at birth clock+section Origin; current/previous share saved Birth; path-only JSON3; no ribbon/collision. Owned analytical cold replay."),
        new("vfx.gpu-billboard","authoring","implemented-limited","Sorted GPU sprites.",
            ["GpuBillboardParticleAuthoring.BuildEmitter/CreateMesh/SpriteMaterial","GpuBillboardParticleOptions","GpuBillboardShapeOptions", "GpuBillboardShapeOptions.CurlFlow", "GpuParticleCurlFlowOptions", "GpuParticleCurlFlowAuthoring.Displacement","RenderScalarCurve4","GpuBillboardAppearanceOptions","GpuBillboardAppearanceAuthoring.Material","GpuBillboardParticleComposition.WithFrame","RenderShaderBuilder.BuildPremultipliedSurface/BuildPremultipliedTemporalSurface","RenderShaderBuilder.MaterialOpaqueDeviceDepth/MaterialFragmentDeviceDepth/MaterialOpaqueRayDistanceGap","TransparentTemporalHistoryAuthoring.Build/BuildFromImage","ForwardMaterialBlend.Premultiplied", "GpuParticleEffectAuthoring.Build/CreateMesh/Material", "GpuParticleEffectComposition.WithFrame", "GpuParticleEffectController", "GpuParticleEffectSnapshotJson.Write/Parse", "GpuParticleEffectOptions/Emitter/Frame"],
            ["View/finite emitter/Data atlas"],["sorted quad/HDR smoke"],["Compute","Forward Fragment"],["storageBuffer","numeric History","Depth snapshot"],
            ["forward-premultiplied-hdr-v1","forward-material-field-v1","compute-geometry-history-v1","numeric-history-input-v1","forward-transparent-temporal-v1","scoped-temporal-history-v1"],[new("sortedCapacity",128,"slots"),new("defaultCapacity",64,"slots"),new("numericHistories",3,"legacy; temporal state2+view2"),new("computePasses",6,"legacy; temporal8"),new("effectEmitters",3,"ordered"),new("effectSections",8,"per emitter")],
            ["multiple Premultiplied Instances","nonidentity World","Deferred/Probe/GPU2","multi-layer temporal reconstruction","indirect/large sort"],
            ["spec/vfx-billboard-smoke-v1.md","plans/vfx-billboard-smoke-progress.md","spec/vfx-temporal-appearance-v1.md","plans/vfx-temporal-appearance-progress.md","spec/vfx-transparent-layer-direct-v1.md","plans/vfx-transparent-layer-direct-progress.md","spec/vfx-fire-appearance-v1.md", "spec/vfx-campfire-v1.md", "spec/vfx-volume-flow-v1.md"],"GpuBillboardParticleAuthoring.BuildEmitter(c,id,mesh,options,input);",
            "Camera roll; stable depth rank. Opt-in atlas lerp/ray gap metres; life size/color/opacity/radiance; analytic rotation/sway with Bounds/prior points. Stable-slot Motion; overlap rejection; state2+View2 History; current background attenuation retained. Composite:1..3 emitters/128 total slots/global sort/one premultiplied family/state2+View2; 53 packet Uniforms; snapshot1MiB, DPV512KiB; analytical cold replay. CurlFlow:birth-space analytic displacement, finite Wind/curl Bounds, shared current/prior points; snapshot2 only when opt-in; no fluid solver."),
        new("pipeline.history", "declaration", "implemented-limited",
            "History/TAA.",
            ["ColorPipelineBuilder.History/NumericHistory/StoreHistory", "RenderShaderBuilder.History/NumericHistory/Motion", "RenderShaderBuilder.HistoryClockUniform", "RenderMotionShader.Sample", "CameraJitter.Halton8/ApplyPixels", "TemporalAntiAliasing.Resolve/DepthRecord", "ForwardRenderer.ResetTemporalHistory/InspectRenderMotion/InspectColorHistory", "RenderPreviousViewShader.Project/IncidentDirectionAtUv", "ShaderPreviousViewRay", "ColorPipelineBuilder.NumericHistory(id,extent,initial)", "GeometryDeformationMotionAuthoring.Build", "RenderAuthoringGeometryMotion.Build/InterpolatePrevious", "RenderMotionBufferShader.Sample", "RenderAuthoringMotionBufferShader.Sample", "TemporalScreenSpaceEffects.ReprojectMotion", "TemporalAntiAliasing.ResolveMotion/ResolveSurface", "TemporalAntiAliasing.ResolveSurfaceSampled", "PackedTemporalSurfaceHistory.Record/ReprojectMotion/Encode/Decode", "TemporalSurfaceHistoryAuthoring.Build/BuildWithGuideNormal", "TemporalSurfaceGuideNormalFactory", "TemporalSurfaceAppearanceContext.PreviousGuide/CurrentIdentity/MotionContext", "TemporalSurfaceHistoryComposition.WithOptions", "TemporalAppearanceAuthoring.ColorConfidence/ReactiveConfidence/NormalConfidence", "TemporalNormalAppearanceOptions", "TemporalAppearanceAuthoring.ReflectionConfidence/EvaluateReflectionConfidence", "TemporalReflectionAppearanceOptions", "ColorPipelineBuilder.HistoryAppearanceScope", "TemporalSurfaceHistoryOptions.AppearanceScope", "ColorPipelinePlan.InspectTransparentLayerAppearancePasses", "ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability", "RenderHistoryAppearanceScope"],
            ["rigid or fixed world grid", "Depth/ObjectId/SurfaceUV", "explicit Store", "linear HDR", "weight [0,.95]; depth threshold (0,1)"],
            ["previous UV/depth/valid", "depth-gated/clamped HDR"], ["Compute", "Color"], ["colorBuffer", "storageBuffer", "motion2D"], ["history-v1", "rigid-motion-v1"],
            [new("histories",4,"entries"),new("rigidObjects",4096,"entries")], ["GPU pixel checkpoint", "skin/general multi-layer transparent Motion", "multiple Views", "TAAU/TSR"],
            ["spec/temporal-rendering-v1.md", "spec/render-history-and-portable-plan-v1.md", "spec/temporal-reflection-appearance-v1.md", "spec/ocean-rendering-priority-v1.md", "spec/foam-motion-console-v1.md", "spec/water-time-and-optics-v1.md", "spec/temporal-authored-guide-v1.md", "spec/vfx-campfire-v1.md"],
            "b.StoreHistory(h,current);",
            "Exact ID; oct12x2 Normal/.003 margin; Surface+HDR2; foam+vertices total4. Authored unit guide chooses normal policy on Pack/Resolve; NormalConfidence only lowers weight. Old Build preserved; no extra resources; same View/cold load. Explicit TransparentLayer scope:stored-source closure plus transparent Materials; default AllAppearance retained; mixed View/shared color/HDR or opaque guide/rigid Motion refused; JSON28 only for opt-in."),
        new("pipeline.target", "execution-plan", "implemented-limited",
            "Target selection.",
            ["RenderTargetCompositionBuilder", "RenderTargetProfile", "RenderTargetCatalog", "DevelopmentPipelinePackage.RecompileTarget"],
            ["required/optional", "allowed implementations", "Profile", "Device facts"], ["Forward/Deferred plan", "selection/rejection"],
            ["Compute", "Vertex", "Fragment"], [], ["forward-v1"], [],
            ["Compile as Runtime proof", "silent Pass deletion", "implicit fallback", "Quest stereo/OpenXR"],
            ["spec/render-target-composition-v1.md", "spec/render-target-portability-v2.md"],
            "b.Compile(color,profile,capabilities);",
            "WindowsDeferred; no RecompileTarget; offline != Runtime."),
        new("development.candidate", "development", "implemented-limited",
            "Candidate/save; failure keeps warm.",
            ["PipelineDevelopmentSession.TryApply/TryApplyComposition/TryApplyPrograms", "DevelopmentPipelinePackage", "DevelopmentPipelinePackage.InspectDeferredCapacity", "PreparedRendererSet.AcceptCandidate", "SharedGpuPresenter.PrepareConnection/CommitPreparedConnection/CancelPreparedConnection"],
            ["Revision", "Plan/Shader/Material", "matched Scene"], ["result", "Capture/Inspect", "DPV2..6"], [], [], ["forward-v1"],
            [new("savedPipelineBytes",512*1024,"bytes"),new("materialExpandedBytes",8*1024*1024,"bytes")],
            ["success warm History", "NativeAOT C# compilation", "watch/async"],
            ["spec/development-history-v1.md", "spec/material-program-bindings-v3.md", "spec/resident-probe-capture-v1.md", "spec/owned-deferred-capacity-v1.md"],
            "s.TryApplyComposition(revision,plan,settings,effects,frame,\"world\");",
            "Cold. Capacity:owned instance/no filesystem; static/fixed paths; categories/framing/exact duplicates counted; no Cook/GPU/save."),
        new("development.cook", "development", "implemented-limited",
            "Cook.",
            ["ShaderDevelopmentCooker", "ShaderDevelopmentCooker.Cook", "ShaderDevelopmentCooker.CookMaterial", "ShaderCookReflectionEncoding", "ShaderDevelopmentCooker.ReflectionEncoding/CookRecipe"],
            ["definition/Program", "pinned root/Slang/wrappers", "new output", "CancellationToken"],
            ["PostShaderPackage/MaterialShaderPackage", "dependency key", "CacheHit/CookCount/CacheHits"], ["Compute", "Vertex", "Fragment"], [], [],
            [new("cacheEntries",32,"Post+Material entries"),new("cacheBytes",64*1024*1024,"owned cached file bytes")],
            ["compiler in Shipping/restore", "distributed cache", "C# recompilation", "other Cook backend"],
            ["src/Engine.Rendering.Vulkan/ShaderDevelopmentCooker.cs", "spec/owned-deferred-capacity-v1.md"],
            "cooker.Cook(definition);",
            "Slang. CompactJson keeps the full JSON tree in a separate Cook/cache recipe; legacy bytes unchanged. compiler-free Load."),
        new("development.authoring-job", "development", "implemented-limited",
            "Lighting batch/Reload.",
            ["RenderAuthoringJob", "RenderAuthoringComposer", "RenderAuthoringJob.Build", "RenderAuthoringJob.TryApply", "RenderAuthoringJob.SetParameters", "RenderAuthoringJob.SetDeferredLightingBatch/ReloadDeferredLighting", "RenderAuthoringJob.SaveCurrent", "IStaticProbePipelineAuthor", "RenderAuthoringComposer.Deferred(outputs)", "RenderDeferredOutputs.Lighting/Layers", "RenderDeferredLayerOutputs.Identity", "RenderShaderBuilder.Identity", "RenderIdentitySampling", "ForwardRenderer.InspectDeferredOutput/ReadDeferredOutput/InspectDeferredLayer/ReadDeferredLayerGBuffer/ReadDeferredLayerLighting", "RenderDeferredGuideStorage.GBufferImage", "RenderAuthoringComposer.Deferred(layers)", "RenderDeferredLayerDefinition.DefaultGeometry/GeometryPrograms", "RenderAuthoringComposer.ReleaseCookCache", "RenderSceneSelection", "RenderGBufferLayout.StandardHalf", "RenderGBufferAttachmentFormat", "RenderGBufferAttachment.StorageFormat/BytesPerPixel", "RenderAuthoringBuilder.Layer/CompositeOver", "RenderAuthoringBuilder.GBufferLightingBound/LayerBound", "RenderAuthoringPlan.InspectLightingBindings", "RenderAuthoringSceneSelection.Include/Exclude", "RenderAuthoringLayer.Color/Depth", "RenderAuthoringSample.Depth(layer)", "ShaderGraphBuilder.LayerDepthBuffer/SampleLayerDepth"],
            ["Shader", "Scene/ID", "Revision", "Profile/Capability", "C#"],
            ["diagnostics", "ColorPipelinePlan/MaterialProgramLibrary", "DPV"], [],
            ["Pass/Resource", "Kind samples"], ["forward-v1"], [new("lightingOutputs",4,"per Deferred"),new("sameViewLayers",1,"per Deferred")],
            ["watch/async", "success warm History", "Compile != Runtime", "values != GPU proof", "atomic Scene/GPU"],
            ["src/Engine.Rendering.Vulkan/RenderAuthoringJob.cs", "plans/llm-rendering-authoring-roadmap.md", "spec/surface-lighting-authoring-v1.md", "spec/water-surface-and-fft-v1.md"],
            "job.SetDeferredLightingBatch(s,s.Revision,main,outputs);",
            "Atomic Reload/old hold; layers:same-view-deferred-layer-v1/fused Windows; explicit own layout/products preserve Material IR/key assignment; owned Geometry9/Plan30. Depth/exact ID share one declared identityDepth2D resource, two borrowed images, no Motion table. ReleaseCookCache retains owned graph products and disk cache, bounded32/64MiB. half<=65504; raw normals quantized."),
        new("visual.ocean", "visual", "implemented-limited", "FFT and cascade.",
            ["OceanFftAuthoring.Build", "OceanFftDefinition.Compose", "OceanCascadeAuthoring.Build"], ["bounded spectrum", "owned geometry"], ["Compute geometry"], ["Compute"], ["storageBuffer"], [], [],
            ["OCEAN_FFT_RESOLUTION: 8..256 powers of two", "OCEAN_CASCADE_BANDS: two bands", "OCEAN_CASCADE_NYQUIST / OCEAN_CASCADE_BAND_OVERLAP: resolve and separate bands"],
            ["eng/binary-sdk/examples/coastal-water/README.md"], "var ocean=OceanFftAuthoring.Build(new OceanFftSettings());", "FFT is not a complete scene."),
        new("visual.water", "visual", "implemented-limited", "Water and coast.",
            ["WaterSurfaceAuthoring.Build", "WaterSceneReflectionAuthoring.Trace", "WaterCausticsAuthoring.SampleEnhancement", "CoastalRunupAuthoring.SampleExpressions", "WaterFilmAuthoring.Surface", "WaterFoamAuthoring.Build"], ["same-view water-excluded deferred layer", "terrain and wave derivatives"], ["linear HDR color", "foam History"], ["Compute", "Color"], ["depth2D", "storageBuffer"], [], [],
            ["WATER_BACKGROUND_EXCLUSION_REQUIRED: exclude water", "WATER_REFLECTION_SAME_VIEW_LAYER_REQUIRED: same-view donor", "WATER_CAUSTICS_MEANING: world semantics and derivatives"],
            ["eng/binary-sdk/examples/coastal-water/README.md"], "var water=WaterSurfaceAuthoring.Build(c,view,donor,\"water\");", "Air-side, explicit inputs."),
        new("visual.sky", "visual", "implemented-limited", "Atmosphere and sun.",
            ["AtmosphereSkyAuthoring.Build", "AtmosphereSky", "AtmosphereSolarDiscSettings"], ["same-view depth", "linear HDR", "owned sky"], ["linear HDR"], ["Color"], ["depth2D", "textureCube"], [], [],
            ["COLOR_PLAN_OWNER: same composer", "COLOR_PLAN_SPACE: linear HDR"], ["eng/binary-sdk/docs/getting-started.md"],
            "var skyColor=AtmosphereSkyAuthoring.Build(c,view,view.Color,\"sky\",sky,new AtmosphereSolarDiscSettings()).Output;", "Explicit sky."),
        new("visual.cloud", "visual", "implemented-limited", "Volume clouds.", ["VolumetricCloudAuthoring.Build", "VolumetricCloudOptions"], ["same-view depth", "linear HDR"], ["linear HDR"], ["Compute", "Color"], ["depth2D", "storageBuffer"], [], [],
            ["COLOR_PLAN_OWNER: same composer", "COLOR_PLAN_SPACE: linear HDR"], ["eng/binary-sdk/docs/getting-started.md"],
            "var clouds=VolumetricCloudAuthoring.Build(c,view,\"cloud\",new VolumetricCloudOptions());", "Optional density and lighting callbacks."),
        new("visual.fog", "visual", "implemented-limited", "Volume fog.", ["VolumeFogAuthoring.Build", "VolumeFogOptions"], ["same-view depth", "linear HDR"], ["linear HDR"], ["Compute", "Color"], ["depth2D", "storageBuffer"], [], [],
            ["COLOR_PLAN_OWNER: same composer", "COLOR_PLAN_SPACE: linear HDR", "VOLUME_FOG_PREFIX: at most 28 characters"], ["eng/binary-sdk/docs/getting-started.md"],
            "var fog=VolumeFogAuthoring.Build(c,view,\"fog\",new VolumeFogOptions());", "Before tone mapping."),
        new("visual.bloom", "visual", "implemented-limited", "HDR bloom.", ["MultiScaleBloomAuthoring.Build", "MultiScaleBloomOptions"], ["linear HDR"], ["linear HDR"], ["Compute", "Color"], ["storageBuffer"], [], [],
            ["MULTISCALE_BLOOM_COLOR_SPACE: linear HDR", "RENDER_RESOURCE_OWNER: same composer"], ["eng/binary-sdk/docs/getting-started.md"],
            "var bloom=MultiScaleBloomAuthoring.Build(c,\"bloom\",view.Color);", "Before tone; distinct from profile bloom."),
        new("visual.taa", "visual", "implemented-limited", "Temporal primitives.", ["TemporalAntiAliasing.Resolve", "CameraJitter.Halton8", "RenderAuthoringBuilder.History"], ["current and previous color/depth", "motion", "jitter"], ["resolved color"], ["Compute"], ["history", "motion2D"], [], [],
            ["TARGET_IMPLEMENTATION_UNSUPPORTED: taa-v1 profile", "TARGET_REQUIREMENT_UNSATISFIED: required taa-v1", "History and motion reset are explicit"], ["eng/binary-sdk/docs/getting-started.md"],
            "var jitter=CameraJitter.Halton8(frameIndex);", "Jitter alone is not TAA."),
    ];

    /// <summary>Each request owns its returned arrays; callers cannot mutate the registered contracts.</summary>
    public static RenderingAuthoringContract[] Entries => contracts.Select(Copy).ToArray();
    public static RenderingAuthoringContract Get(string id)
        => Copy(contracts.SingleOrDefault(entry => entry.Id == id)
            ?? throw new RenderContractException("AUTHORING_CATALOG_ENTRY_UNKNOWN: " + id));

    private static RenderingAuthoringContract Copy(RenderingAuthoringContract entry) => entry with
    {
        PublicApi = [.. entry.PublicApi], Inputs = [.. entry.Inputs], Outputs = [.. entry.Outputs], Stages = [.. entry.Stages],
        ResourceKinds = [.. entry.ResourceKinds], RequiredCapabilities = [.. entry.RequiredCapabilities], Limits = entry.Limits.Select(l => LegacyLimit(entry.Id,l)).ToArray(),
        Unsupported = [.. entry.Unsupported], Documentation = [.. entry.Documentation]
    };

    /// <summary>NativeAOT-safe bounded catalog output. Select an ID/layer to acquire only the relevant context.</summary>
    public static string Write(string? id = null, string? layer = null, IEnumerable<RenderingAuthoringTargetState>? targets = null)
    {
        if (id is not null && layer is not null) throw new RenderContractException("AUTHORING_CATALOG_FILTER_CONFLICT");
        RenderingAuthoringContract[] selected = id is not null ? [Get(id)] : layer is not null ? contracts.Where(e => e.Layer == layer).ToArray() : contracts.Where(e => e.Layer != "visual").ToArray();
        if (selected.Length == 0) throw new RenderContractException("AUTHORING_CATALOG_LAYER_UNKNOWN: " + layer);
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream, new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All) }))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", SchemaVersion); writer.WriteString("apiVersion", ApiVersion);
            bool complete = id is not null;
            writer.WriteString("scope", complete ? "Complete selected contract; GPU verification separate" : "Contract summaries; select --id for complete APIs; GPU verification separate");
            writer.WriteString("limitScope", "値は旧preset・ABI。実device限界は別取得。");
            writer.WriteBoolean("declarationsComplete",complete);
            if(!complete)writer.WriteString("detailsCommand","--shader catalog --id <id>（全入力・出力・C#例）");
            if(id is null && layer is null)writer.WriteString("additionalLayerCommand", "--shader catalog --layer visual");
            writer.WriteBoolean("deviceQueried", false); writer.WriteString("gpuStatus", "unverified-by-catalog");
            writer.WriteNumber("entryCount", selected.Length); writer.WriteNumber("totalEntryCount", contracts.Length);
            writer.WriteString("selectedId", id); writer.WriteString("selectedLayer", layer); writer.WriteStartArray("entries");
            foreach (var entry in selected) WriteEntry(writer, entry, complete); writer.WriteEndArray();
            writer.WriteStartArray("targetStates"); foreach (var target in targets?.Take(16) ?? [])
            {
                writer.WriteStartObject(); writer.WriteString("target", target.Target); writer.WriteString("backend", target.Backend);
                writer.WriteBoolean("compilerImplemented", target.CompilerImplemented); writer.WriteBoolean("runtimeImplemented", target.RuntimeImplemented);
                writer.WriteBoolean("requiresPlatformSdk", target.RequiresPlatformSdk); writer.WriteString("integrationRoute", target.IntegrationRoute);
                writer.WriteString("verificationStatus", target.VerificationStatus); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteEntry(Utf8JsonWriter writer, RenderingAuthoringContract entry, bool complete)
    {
        writer.WriteStartObject(); writer.WriteString("id", entry.Id); writer.WriteString("layer", entry.Layer); writer.WriteString("status", entry.Status);
        writer.WriteString("purpose", entry.Purpose);
        bool shortened = !complete && entry.PublicApi.Length > 2;
        Array(writer, "publicApi", shortened ? entry.PublicApi.Take(1).Concat(entry.PublicApi.TakeLast(1)) : entry.PublicApi);
        writer.WriteBoolean("publicApiComplete", !shortened); writer.WriteNumber("publicApiCount", entry.PublicApi.Length);
        if (shortened) writer.WriteString("apiDetailsCommand", "--shader catalog --id " + entry.Id);
        if(complete){Array(writer, "inputs", entry.Inputs);Array(writer,"outputs",entry.Outputs);}
        if(complete){Array(writer, "stages", entry.Stages); Array(writer, "resourceKinds", entry.ResourceKinds);}
        Array(writer, "requiredCapabilities", entry.RequiredCapabilities); writer.WriteStartArray("limits");
        foreach (var limit in entry.Limits.Select(l=>LegacyLimit(entry.Id,l))) { writer.WriteStartObject(); writer.WriteString("name", limit.Name); writer.WriteNumber("value", limit.Value); writer.WriteString("unit", limit.Unit); writer.WriteEndObject(); }
        writer.WriteEndArray(); Array(writer, "unsupported", entry.Unsupported);
        bool documentationShortened=!complete&&entry.Documentation.Length>4;
        Array(writer, "documentation", documentationShortened?entry.Documentation.Take(2):entry.Documentation);
        if(documentationShortened)
        {
            writer.WriteBoolean("documentationComplete",false);writer.WriteNumber("documentationCount",entry.Documentation.Length);
            writer.WriteString("documentationDetailsCommand","--shader catalog --id "+entry.Id);
        }
        writer.WriteString("exampleCode", complete ? entry.ExampleCode : "See details.");
        bool scopeShortened=!complete&&entry.ExampleScope.Length>128;
        writer.WriteString("exampleScope",scopeShortened?"See details.":entry.ExampleScope);
        if(scopeShortened){writer.WriteBoolean("exampleScopeComplete",false);writer.WriteString("exampleScopeDetailsCommand","--shader catalog --id "+entry.Id);}
        writer.WriteEndObject();
    }
    private static RenderingAuthoringLimit LegacyLimit(string id, RenderingAuthoringLimit limit) => id != "device.budget" && !limit.Unit.StartsWith("旧preset: ", StringComparison.Ordinal) && (limit.Name is "nodes" or "native-functions" or "nativeFunctions" or "sampledResources" or "images" or "extended-passes" or "extended-graph-resources" or "histories" or "extendedAuthorPasses" or "buffers" or "extendedBuffers" or "savedPipelineBytes" or "materialExpandedBytes" || id=="scene.forward" && limit.Name is "meshCount" or "materialCount" or "instanceCount" || limit.Name=="rigidObjects" || id=="pipeline.color" && limit.Name=="authorPasses") ? limit with { Unit = "旧preset: " + limit.Unit } : limit;
    private static void Array(Utf8JsonWriter writer, string name, IEnumerable<string> items)
    { writer.WriteStartArray(name); foreach (string item in items) writer.WriteStringValue(item); writer.WriteEndArray(); }
}
