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
    public const string ApiVersion = "render-authoring-v66";
    public const int ColorPlanSchemaVersion = 26;

    private static readonly RenderingAuthoringContract[] contracts =
    [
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
            "AO/SSR/GGX/point History.",
            ["ScreenSpaceEffectsAuthoring.Build", "ScreenSpaceEffectsOptions", "ScreenSpaceEffectsOptions.ReuseSpatialCenterFetches", "RenderViewShader.Reconstruct/Project/TexelUv/IncidentDirection/DepthIsMonotonic", "ScreenSpaceAmbientOcclusion.Visibility/Apply", "ScreenSpaceReflection.Trace/Add", "ScreenReflectionComposition.SpecularWeight/BlendShaded", "TemporalScreenSpaceEffects", "RenderMotionShader.SurfaceIdentity", "ScreenDepthHierarchyAuthoring", "ScreenSpaceReflectionQuality.TraceRefined", "ScreenSpaceReflectionProjected.Trace", "ScreenReflectionAuthoring.Build", "ScreenReflectionOptions", "ScreenReflectionHitRecord.Encode/Read/Decode", "ReflectionHistoryValidation.SourceRecord/RequireSource/RequirePoint", "ReflectionSignalFilter.Reflection", "ReflectionSignalFilter.Ggx/GgxSample", "ScreenReflectionFilterMode", "ScreenSpaceDenoise", "ShaderGraphBuilder.SampleWhen/SampleDepthWhen"],
            ["Depth/Normal/Roughness/Motion", "linear HDR source", "world bounds", "maxRoughness (0,1]"],
            ["AO [0,1]", "reflection/hit/confidence"], ["Compute", "Color"],
            ["depth2D", "normal2D", "roughness2D", "colorBuffer", "storageBuffer", "motion2D"], ["surface-data-v1"],
            [new("aoSamples",ScreenSpaceAmbientOcclusion.MaximumSamples,"8..32"),new("ssrSteps",ScreenSpaceReflection.MaximumSteps,"8..64"),new("ggxSamples",ReflectionSignalFilter.MaximumGgxSamples,"8|16"),new("viewUniform",RenderViewInputs.CoordinateUniformFloatCount,"floats"),new("identityIrSchema",11,"version")],
            ["offscreen hits", "general nonrigid Motion", "implicit BRDF", "Material/Post View"],
            ["spec/screen-reflection-temporal-v1.md"],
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
            "Typed Shader IR.",
            ["ShaderGraphBuilder", "ShaderGraphBuilder.EnsureNative", "ShaderExpr<T>", "ShaderProgram"],
            ["ShaderFloat/Float2/Float3/Float4/Bool", "ShaderSemantic", "ShaderSourceSpan"], ["ShaderProgram"],
            ["Compute", "Vertex", "Fragment"], ["texture2D", "textureCube", "sceneLights", "directionalShadow2D", "directionalShadowCascades2D", "colorBuffer", "storageBuffer", "depth2D", "normal2D", "roughness2D"], [],
            [new("nodes",ShaderGraphBuilder.MaximumNodes,"nodes"),new("parameters",ShaderGraphBuilder.MaximumParameters,"entries"),
             new("nativeFunctions",ShaderGraphBuilder.MaximumNativeFunctions,"entries"),new("sampledResources",ShaderGraphBuilder.MaximumResources,"entries")],
            ["CLR translation", "side effects", "all Stage/Resource pairs"],
            ["spec/shader-authoring-v1.md", "spec/shader-sampling-v1.md"],
            "g.Build(\"grade\",color);",
            "IR only."),
        new("shader.intent", "authoring", "implemented-limited",
            "Value edits.",
            ["RenderShaderBuilder", "RenderShaderParameter<T>", "RenderShaderDefinition", "RenderShaderDefinition.WithParameter", "RenderShaderBuilder.MaterialSurface", "RenderShaderBuilder.BuildSurface"],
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
            ["owned binding"], ["Fragment"], ["texture2D", "textureCube", "sceneLights", "directionalShadow2D", "directionalShadowCascades2D", "storageBuffer"], ["forward-v1", MaterialShaderAuthoring.FieldCapability],
            [new("numericUniforms",MaterialProgramBinding.MaximumUniforms,"entries"),new("textures",MaterialProgramBinding.MaximumTextures,"2D+Cube entries"),
             new("uniformStorage",MaterialProgramBinding.UniformBytes,"legacy bytes"),new("fieldUniformStorage",MaterialProgramBinding.FieldUniformBytes,"field bytes"),new("fields",4,"per-program"),new("programLibrary",8,"entries")],
            ["Material ColorBuffer/Depth", "RW Image", "alpha-transparency/BSDF", "field Forward/non-Windows/Vertex/transient/packed/mips", "field source Scene feedback"],
            ["spec/material-program-bindings-v3.md", "spec/material-lighting-environment-v1.md", "spec/material-fields-and-coast-v1.md"],
            "scene.BindMaterialProgram(\"stone\",binding);",
            "WithUniforms: no Cook; field prepass before fused Deferred."),
        new("material.normal-mapping", "authoring", "implemented-limited",
            "Normals and explicit Fragment texture footprint.",
            ["MaterialNormalMapping.Decode", "MaterialNormalMapping.ToWorld", "ShaderTextureFootprint.MipLevel"],
            ["Float4/None Data", "Float/None strength", "Fragment tangents", "footprint:UV/dimensions Float2/None"],
            ["Float3/TangentNormal", "Float3/WorldNormal"], ["Fragment Surface"], ["texture2D"], ["float32", "forward-v1"], [],
            ["MikkTSpace vertex tangents", "degenerate UV derivatives", "implicit -Y conversion"],
            ["spec/material-lighting-environment-v1.md", "spec/ocean-reference-quality-foundation-v1.md"],
            "MaterialNormalMapping.ToWorld(g,normal,surface.Normal);",
            "+Y; rgb*2-1; finite TBN. MipLevel: isotropic ddx/ddy UV footprint, Fragment-only; caller clamps to actual mip count."),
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
            ["RenderAuthoringComposer.DirectionalShadow/DirectionalCascades", "RenderShadowCascadeFitting.Fit", "RenderDirectionalShadow.WithProjection/WithCascades/Refit/HasSameLayout/WithFilter", "RenderShadowFilter", "RenderSceneFrame.WithDirectionalShadowValues", "RenderAuthoringJob.SetDirectionalShadowValues", "RenderShaderBuilder.Shadow", "ColorSampleBinding.Shadow", "ShaderGraphBuilder.ShadowVisibility", "MaterialLighting.Direct/Lit", "ForwardRenderer.InspectDirectionalShadows/ReadDirectionalShadow/InspectDeferredShadows/ReadDeferredShadow"],
            ["Directional Shadow", "Scene; ortho VP", "bias [0,1]; radius0/1; Nearest/Interpolated"],
            ["visibility [0,1]", "maps/splits/blend", "telemetry"], ["Fragment Surface", "G-buffer Lighting Compute", "Color", "Compute"], [RenderShadowSampling.Kind, RenderShadowSampling.CascadeKind, RenderShadowSampling.InterpolatedKind, RenderShadowSampling.InterpolatedCascadeKind], [RenderShadowSampling.Capability, RenderShadowSampling.CascadeCapability, RenderShadowSampling.InterpolatedCapability, "depthAttachmentSampled"],
            [new("owners",RenderDirectionalShadow.MaximumMaps,"entries"),new("cascades",RenderDirectionalShadow.MaximumCascades,"maps"),new("maximumSize",RenderDirectionalShadow.MaximumSize,"pixels"),new("cascadeParameters",RenderDirectionalShadow.CascadeParameterBytes,"bytes")],
            ["Point/Spot; legacy Post; skin/transparent", "layout/direction value changes", "RENDER_SHADOW_VALUES_LAYOUT", "MATERIAL_SHADOW_LIGHT", "RENDER_SHADOW_OWNER", "COLOR_SHADOW_PRODUCER_REQUIRED", "RENDER_SHADOW_CASCADE_SPLITS"],
            ["spec/cascaded-directional-shadow-v1.md", "spec/shadow-projection-values-v1.md", "spec/shadow-interpolation-v1.md"],
            "job.SetDirectionalShadowValues(s,s.Revision,next,frame);",
            "Value updates; filter/layout/direction candidates."),
        new("material.environment", "authoring", "implemented-limited",
            "IBL/Probe.",
            ["TextureCubeAsset", "Cube.Direction", "CubePayload.Encode/Decode", "EnvironmentLighting.Bake/FromBaked", "EnvironmentLightingBakeSession.Advance/Complete", "DynamicProbeUpdateJob.Advance/Inspect/Complete", "DynamicProbeFrameBudget", "DynamicGiSceneCapture.AcceptedDependencyKey/AcceptedChangeKey/CreateSource", "DynamicGiCaptureScheduler.ObserveSource/Advance/TryGetReady/AcceptReady/RejectReady/Completion", "DynamicGiCaptureGeneration.RequireCurrent", "DynamicProbeCaptureContext.Inspect/Completion/Dispose", "DevelopmentPipelinePackage.WithDeferredMemoryBudget", "DynamicGiSource.Create", "DynamicGiScope", "DynamicGiUpdatePolicy", "DynamicGiFreshness", "DynamicGiRuntimeController.ObserveSource/Advance/Inspect/Cancel/Retry/Completion", "RenderAuthoringJob.PrepareDynamicGiUpdate/TryCommitDynamicGiUpdate", "RenderAuthoringJob.TryApplyProbeUpdate/PrepareProbeUpdate/TryCommitProbeUpdate", "DynamicProbeUpdateQueue.Schedule/Advance/TakeCompleted", "DynamicProbeSchedulingPolicy", "DynamicProbeBackgroundUpdate.Inspect/Complete/Completion", "PipelineDevelopmentSession.PrepareOwned/TryCommitPrepared", "PreparedPipelineChange.Ready/Inspect/Completion", "RenderBackgroundOptions", "PreparedRendererSet.TakeCandidate/CommitRetire/RejectCandidate/Inspect/Completion", "ForwardRenderer.BeginFrameLatencyObservation/EndFrameLatencyObservation", "PipelineDevelopmentSession.TryApplyOwned", "RenderShaderBuilder.Cube", "ShaderGraphBuilder.SampleCube", "MaterialEnvironment.Radiance", "MaterialEnvironment.DiffuseRadiance", "StaticDiffuseProbeBakeJob.Bake/RequireCurrentSource", "StaticDiffuseProbeCaptureOptions", "MaterialDiffuseProbe.Radiance", "StaticProbeCoverage.Box/HalfSpace", "StaticProbeCoverageBuilder", "StaticProbeBakePlanning.Estimate/Bake/AssessUpdate", "StaticProbeBakeBudget", "StaticProbeAsset.Create/Save/Load/Inspect/RequireCurrentSource/Rebake", "StaticProbePipelineAsset.Create/WithProbe/Save/Load/Inspect", "StaticProbePipelineAsset.WithProbe(Probe,Visibility)", "StaticProbePipelineAsset.WithPipeline", "StaticProbeVisibility.Bind", "StaticProbeVisibilityBinding.Factor", "StaticProbePairBakePlanning.Estimate/Bake/AssessUpdate", "StaticProbePairBakeBudget", "StaticProbePairBakeResult.CaptureTeardown", "StaticProbeAuthoringJob.Inspect/Bake", "StaticProbePlacement.Inspect", "StaticProbeVisibilityAsset.Create/Save/Load/Inspect/RequireProbe/RequireCurrentSource", "StaticProbeVisibilityBakeJob.Estimate/Bake", "StaticProbeVisibilityBakeBudget"],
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
            ["VolumeFogAuthoring.Build", "VolumeFogShader.Ray/Integrate/Composite", "AtmosphereModel.SampleRay/DirectSunIrradiance", "AtmosphereSky.Create/BakeEnvironment", "AtmosphereSkyAuthoring.Build/SolarDisc", "AtmosphereSolarDiscSettings", "AtmosphereAuthoring.Build", "AtmosphereGpuAuthoring.Build", "AtmosphereLookupAuthoring.Build", "AtmosphereLookupAuthoring.BuildReusable", "AtmosphereTransportTable", "AtmosphereRuntimeController", "AtmosphereRuntimeAuthoring.TryApply", "VolumetricCloudAuthoring.Build", "AtmosphereLowResolutionAuthoring.Build", "VolumetricCloudLowResolutionAuthoring.Build", "VolumeTransportResolutionOptions", "VolumeTransportResolutionOptions.UseComputePair", "VolumeTransportAuthoring.Build/Composite", "VolumetricCloudLightingLutAuthoring.Build", "VolumetricCloudLightingLutShader.Generate/Transmittance", "VolumetricCloudLightingLutSettings", "VolumetricCloudShader.SolarTransmittance/Integrate(selfTransmission)", "VolumetricCloudShader.Integrate(compactDeclarations:true)", "AtmosphereRuntimeAuthoring.PrepareUpdate/TryCommitPrepared", "PreparedAtmosphereUpdate.Inspect/Completion", "CloudGroundShadowAuthoring.Build", "CloudGroundShadowComposition.WithSource", "DirectionalLightShader.Direct", "CloudTemporalAuthoring.Build", "CloudTemporalOptions", "AtmospherePipelineAsset.Create/Load/Save/ApplySun"],
            ["Depth/View; LinearColor; selected Sun/Surface", "Fog/atmosphere metres", "LUT XYZ:8/16/32; X*Z<=512; sun steps4/8/16", "Solar display diameter/limb/pixel edge/optional flare; same Sun HDR", "VolumetricCloudShader.Integrate(compactDeclarations:true,selfTransmission): three fewer Native; external cloud-only T required; false keeps old IR"],
            ["RGB S/T; ground visibility; cloud History", "linear HDR"], ["Compute", "Color", "G-buffer Lighting Compute"], ["depth2D", "storageBuffer", "colorBuffer", "textureCube"], ["numeric-compute-v1", "hdr-cube-sampling-v1"],
            [new("steps",VolumeFogShader.MaximumSteps,"8 or16"),new("maxDistance",1_000_000,"world units"),new("authorPasses",2,"Fog; plus Tone"),new("recordBytesPerPixel",16,"Fog bytes"),new("downsampleLevel",3,"0..3")],
            ["implicit Light/Shadow", "full angular MS; froxel; wind/weather reprojection", "nonfinite optical depth"],
            ["spec/volume-fog-v1.md", "spec/atmosphere-sky-v1.md", "spec/visible-sun-v1.md", "spec/atmosphere-transport-v1.md", "spec/atmosphere-volume-performance-v1.md", "spec/atmosphere-background-and-cloud-lighting-v1.md", "spec/development-atmosphere-and-cloud-v1.md", "spec/water-time-and-optics-v1.md"],
            "VolumetricCloudAuthoring.Build(c,view,\"c\",o,lightingLut:lut).Output;",
            "LUT128KiB; offscreen/strict; GPU retirement Completion; DPA1; static-world History; Sun shadow."),
        new("pipeline.color", "execution-plan", "implemented-limited",
            "Color/samples/values.",
            ["ColorPipelineBuilder", "ColorPipelinePlan", "ForwardRenderer.SetColorUniforms", "RenderShaderBuilder.Cube", "ColorSampleBinding.Cube", "ShaderGraphBuilder.SampleCube", "RenderShaderBuilder.RequireParameter"],
            ["SceneColor/Depth", "cooked Color Shader", "Uniforms", "ColorSampleBinding"], ["plan", "Pass/Resource edges"],
            ["Compute"], ["textureCube", "texture2D", "colorBuffer", "storageBuffer", "depth2D"], ["forward-v1"],
            [new("authorPasses",16,"standard entries; includes Compute/Copy"),new("extendedAuthorPasses",24,"explicit Extended entries"),new("histories",4,"entries"),new("planSchema",ColorPlanSchemaVersion,"version")],
            ["general Raster", "multiple Views", "subresource writes"],
            ["spec/render-composition-v1.md", "spec/render-view-inputs-v1.md", "spec/general-render-passes-v1.md"],
            "b.Build(b.ToneMap(\"tone\",c));",
            "One View."),
        new("pipeline.surface-data", "declaration", "implemented-limited",
            "Surface guides.",
            ["RenderForwardOutputs.Normal/Roughness", "RenderDeferredOutputs.Depth/Normal/Roughness/Motion", "RenderDeferredGuidesAuthoring.Definition", "ColorSampleBinding.Normal/Roughness", "RenderShaderBuilder.Normal/Roughness", "RenderShaderBuilder.NormalBuffer/RoughnessBuffer", "ShaderGraphBuilder.SampleNormal/SampleRoughness", "RenderDeferredOutputs.Attachment", "RenderGBufferLayout.StandardHalfWithSurfaceUv", "RenderGBufferChannel.SurfaceUvX/SurfaceUvY"],
            ["Normal/Roughness", "UV [0,1]", "same-UV Depth"],
            ["Float3/WorldNormal", "Float/None [0,1]", "RGBA32F; G-buffer16F"], ["Compute Color", "numerical Compute"], ["normal2D", "roughness2D", "normalBuffer", "roughnessBuffer"], ["surface-data-v1"],
            [new("viewCount",1,"views"),new("maximumLod",0,"LOD")],
            ["linear/repeat sampling", "mips", "tangent normals", "implicit Motion/reprojection", "Material feedback"],
            ["spec/render-surface-data-v1.md", "spec/deferred-pipeline-v1.md", "spec/ocean-rendering-priority-v1.md", "spec/ocean-reference-quality-foundation-v1.md"],
            "g.SampleNormal(s.Normal(\"n\",view.Normal),uv);",
            "Nearest/clamp/LOD0; top-left; Depth<1."),
        new("pipeline.numeric-buffer", "declaration", "implemented-limited",
            "Float buffers/Copy; authored water normal/foam and confidence refraction.",
            ["ColorPipelineBuilder.StorageBuffer/StorageBudget", "ColorPipelineBuilder.Compute", "RenderShaderBuilder.BuildComputePair", "RenderComputeOutputBinding", "ColorPipelineBuilder.ComputePair", "RenderAuthoringComposer.ComputePair", "RenderComputeUpdateMode", "ForwardRenderer.InspectComputeReuse/ResetComputeReuse", "ColorPipelineBuilder.Copy", "ColorSampleBinding.Buffer", "RenderBufferFormat", "ShaderGraphBuilder.LoadBufferTexel", "ColorPipelineBuilder.GeometryVertices", "ColorPipelinePlan.InspectGeometryInputs", "ForwardRenderer.InspectGeometryValidation", "OceanWaveAuthoring.Build", "OceanFftAuthoring.Build", "OceanFftAuthoring.BuildForHeightRms", "OceanFftDefinition.MeasureSpectrum", "OceanFftSettings.GridResolution", "WaterSurfaceAuthoring.Build", "WaterSurfaceAuthoring.BuildAuthored", "WaterSurfaceAppearance", "WaterSurfaceDiagnosticView", "WaterSurfaceAppearance.FallbackOpticalPath/FallbackRadiance", "WaterSurfaceAppearance.CompositeClearBackground", "WorldTerrainHeight.Create/Save/Load/SampleWithGradient", "WorldTerrainHeightAuthoring.Bind", "CoastalRunupAuthoring.SampleExpressions/Evaluate", "CoastalRunupOptions.ExpandBounds", "WaterFoamFlowSource", "WaterFoamAuthoring.Build/SlopeSource", "WaterFoamAuthoring.BuildCoast", "WaterCoastComposition.SampleWetness/SampleFlow", "WaterCoastOptions.ExportFlowField", "WaterFilmAuthoring.Surface/Coverage/Evaluate", "TemporalSurfaceHistoryAuthoring.Build(appearanceConfidence)", "TemporalAppearanceAuthoring.ColorConfidence/ReactiveConfidence", "WaterSceneReflectionAuthoring.Trace/BlendIncident", "WaterSurfaceAppearance.SurfaceCoverage/RefractedFallbackOpticalPath", "WaterCausticsAuthoring.SampleEnhancement/SampleHeightPatch/Evaluate", "FoamDetailTexture.Create", "WaterFoamDetailAuthoring.Bind/Evaluate", "WaterFoamDetailBinding.SampleCoverage", "WaterFoamDetailOptions", "OceanFftDefinition.ComposeFields/EvaluateChoppy/EvaluateHeight", "OceanFftFieldComposition.SampleSurface", "WaterFoamAuthoring.JacobianSource/WorldJacobianSource", "OceanCascadeAuthoring.Build", "OceanGeometryAuthoring.Build", "OceanEnvironmentReflectionAuthoring.Build", "WorldBathymetry.Create/Save/Load", "WorldBathymetryAuthoring.Bind/AttenuateSurface/ShoreFoamSource", "UnderwaterAuthoring.Build", "OceanInteractionAuthoring.Build"],
            ["render/level0..11/fixed1..512", "RenderBufferUsage", "finite Float4;first N", "pair:RGBA32;equal extent/lifetime;distinct"],
            ["RenderStorageBuffer", "Plan20..25 GPU vertices/Material fields/numeric Geometry History"], ["Compute", "Color", "GPU Copy", "Geometry"], ["storageBuffer"], ["numeric-compute-v1", "buffer-copy-v1"],
            [new("fixedAxis",512,"1..512 pixels"),new("buffers",16,"standard entries"),new("extendedBuffers",24,"explicit Extended entries"),new("resolvedBufferBytes",256*1024*1024,"opt-in;default64MiB;other VRAM excluded"),new("computeGroupAxis",8,"threads")],
            ["Material storageBuffer", "feedback/multiple writers", "atomics/Image stores", "custom dispatch/groups", "parallel Queue"],
            ["spec/render-packed-buffers-and-guide-v1.md", "spec/render-60fps-priority-v1.md", "spec/atmosphere-background-and-cloud-lighting-v1.md", "spec/compute-geometry-and-ocean-v1.md", "spec/water-surface-and-fft-v1.md", "spec/water-surface-appearance-v1.md", "spec/water-foam-and-large-fft-v1.md", "spec/ocean-rendering-priority-v1.md", "spec/ocean-reference-quality-foundation-v1.md", "spec/coastal-runup-v1.md", "spec/foam-detail-v1.md", "spec/water-time-and-optics-v1.md"],
            "b.Compute(\"c\",code,retained);",
            "Pair requires numeric-compute-pair-v1; Geometry requires compute-geometry-v1; numeric Geometry History additionally requires compute-geometry-history-v1/Plan25; FFT8..256/grid128. Height RMS is an ensemble statistic, not bounds. Signed terrain and bounded run-up are not SWE. Coast flow shares a pass/History; world-XZ foam uses owned Data mips, explicit footprint and two-phase inverse stretch. Water callbacks, diagnostics and clear background use the existing Color pass. Film coverage preserves opaque Depth. See contracts for same-View optics and temporal limits."),
        new("vfx.gpu-burst", "authoring", "implemented-limited",
            "Bounded presentation-only GPU mesh burst.",
            ["GpuParticleAuthoring.BuildBurst", "GpuParticleAuthoring.CreateMesh", "GpuParticleAuthoring.EmissiveMaterial", "GpuParticleBurstOptions", "GpuParticleBurstComposition.WithTime", "GpuParticleBurstComposition.Positions/Velocities/Vertices", "ColorPipelinePlan.UsesGeometryHistory", "ForwardMaterial.Blend", "ForwardMaterialBlend", "RenderAuthoringJob.SetParameters/SaveCurrent", "ForwardRenderer.InspectGeometryValidation/InspectColorHistory", "PipelineDevelopmentSession.ReadPipelineTensor"],
            ["power-of-two capacity/seed", "Origin/Speed/Gravity/lifetime/radius/Bounds", "absolute clock/gap", "alpha1 texture/HDR radiance"],
            ["position/age;velocity/clock", "fixed tetrahedra", "Additive HDR RGB"],
            ["Compute", "Geometry", "Forward Fragment"], ["storageBuffer", "numeric previous-frame colorBuffer"],
            ["forward-v1", "forward-additive-hdr-v1", "numeric-compute-v1", "numeric-compute-pair-v1", "compute-geometry-v1", "compute-geometry-history-v1", "history-v1"],
            [new("capacity",16384,"power-of-two slots;minimum8"),new("numericHistories",2,"per burst"),new("geometryPlanSchema",25,"version")],
            ["Deferred/GBuffer/probe Additive", "billboard", "rate/events/slot recycling", "alpha-transparency/smoke", "sort/compaction/indirect/atomic", "Forward GPU2", "GPU state checkpoint/Gameplay authority"],
            ["spec/vfx-gpu-particles-v1.md", "plans/vfx-gpu-particles-progress.md"],
            "GpuParticleAuthoring.BuildBurst(c,\"burst\",\"mesh\",options);",
            "Fixed tetrahedra; two NumericHistory; conditional JSON25. Forward HDR RGB One+One; alpha/Depth/ID/Surface preserved; CastShadow=false. Clock idempotent; rewind/gap reset. Save clock/declarations, load cold. Device HDR blend/independentBlend required; no normal particle readback."),
        new("vfx.gpu-emitter", "authoring", "implemented-limited",
            "Finite ring emitter; GPU presentation state.",
            ["GpuParticleEmitterAuthoring.BuildEmitter/CreateMesh", "GpuParticleEmitterOptions", "GpuParticleEmitterComposition.WithFrame", "GpuParticleEmitterController.Start/Stop/Burst/Move/Kill", "GpuParticleEmitterController.Pause/Resume/Step/Seek/Reset", "GpuParticleEmitterController.Save/Restore", "GpuParticleEmitterSnapshotJson.Write/Parse", "RenderShaderBuilder.NumericHistoryInputUniform", "ColorPipelineBuilder.NumericHistoryInput", "ColorPipelinePlan.UsesNumericHistoryInputs"],
            ["clock/epoch", "rate phase; 16 finite sections", "identified bursts/origins/kill cursors"],
            ["birth origin/time", "initial velocity/generation", "HDR tetrahedra"],
            ["Compute", "Geometry", "Forward Fragment"], ["storageBuffer", "NumericHistory"],
            ["forward-v1", "forward-additive-hdr-v1", "compute-geometry-history-v1", "numeric-history-input-v1"],
            [new("sections",16,"per epoch"),new("generation",16777215,"exact Float32 integer"),new("numericHistories",3,"per emitter")],
            ["alpha smoke/billboard", "atomic/compaction/indirect", "color History with input role", "GPU checkpoint/Gameplay feedback", "Forward GPU2"],
            ["spec/vfx-gpu-emitters-v1.md", "plans/vfx-gpu-emitters-progress.md"],
            "GpuParticleEmitterAuthoring.BuildEmitter(c,\"rain\",\"mesh\",options,controller.Frame());",
            "Clock holds packet bits; other same-clock input waits for advance; epoch resets. Burst ID replay is idempotent. Stop retains live births; Kill cursor is timed. Replace oldest at ordinal%capacity. Owned finite timeline reconstructs cold; no particle readback."),
        new("pipeline.history", "declaration", "implemented-limited",
            "History/TAA.",
            ["ColorPipelineBuilder.History/NumericHistory/StoreHistory", "RenderShaderBuilder.History/NumericHistory/Motion", "RenderShaderBuilder.HistoryClockUniform", "RenderMotionShader.Sample", "CameraJitter.Halton8/ApplyPixels", "TemporalAntiAliasing.Resolve/DepthRecord", "ForwardRenderer.ResetTemporalHistory/InspectRenderMotion/InspectColorHistory", "RenderPreviousViewShader.Project", "ColorPipelineBuilder.NumericHistory(id,extent,initial)", "GeometryDeformationMotionAuthoring.Build", "RenderMotionBufferShader.Sample", "TemporalScreenSpaceEffects.ReprojectMotion", "TemporalAntiAliasing.ResolveMotion/ResolveSurface", "PackedTemporalSurfaceHistory.Record/ReprojectMotion/Encode/Decode", "TemporalSurfaceHistoryAuthoring.Build", "TemporalSurfaceHistoryComposition.WithOptions", "TemporalAppearanceAuthoring.ColorConfidence/ReactiveConfidence"],
            ["rigid or fixed world grid", "Depth/ObjectId/SurfaceUV", "explicit Store", "linear HDR", "weight [0,.95]; depth threshold (0,1)"],
            ["previous UV/depth/valid", "depth-gated/clamped HDR"], ["Compute", "Color"], ["colorBuffer", "storageBuffer", "motion2D"], ["history-v1", "rigid-motion-v1"],
            [new("histories",4,"entries"),new("rigidObjects",4096,"entries")], ["GPU pixel checkpoint", "skin/transparent Motion", "multiple Views", "TAAU/TSR"],
            ["spec/temporal-rendering-v1.md", "spec/render-history-and-portable-plan-v1.md", "spec/development-atmosphere-and-cloud-v1.md", "spec/ocean-rendering-priority-v1.md", "spec/foam-motion-console-v1.md", "spec/water-time-and-optics-v1.md"],
            "b.StoreHistory(h,current);",
            "Exact ID; optional oct12x2 Normal with conservative .003 dot margin; packed Surface+HDR2; foam+vertices total4. Same View; cache cold on load."),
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
            ["PipelineDevelopmentSession.TryApply", "PipelineDevelopmentSession.TryApplyComposition", "PipelineDevelopmentSession.TryApplyPrograms", "DevelopmentPipelinePackage", "PreparedRendererSet.AcceptCandidate", "SharedGpuPresenter.PrepareConnection/CommitPreparedConnection/CancelPreparedConnection"],
            ["Revision", "Plan/Shader/Material", "matched Scene"], ["result", "Capture/Inspect", "DPV2..6"], [], [], ["forward-v1"],
            [new("savedPipelineBytes",512*1024,"bytes"),new("materialExpandedBytes",8*1024*1024,"bytes")],
            ["success warm History", "NativeAOT C# compilation", "watch/async"],
            ["spec/development-history-v1.md", "spec/material-program-bindings-v3.md", "spec/resident-probe-capture-v1.md"],
            "s.TryApplyComposition(revision,plan,settings,effects,frame,\"world\");",
            "Cold."),
        new("development.cook", "development", "implemented-limited",
            "Cook.",
            ["ShaderDevelopmentCooker", "ShaderDevelopmentCooker.Cook", "ShaderDevelopmentCooker.CookMaterial"],
            ["definition/Program", "pinned root/Slang/wrappers", "new output", "CancellationToken"],
            ["PostShaderPackage/MaterialShaderPackage", "dependency key", "CacheHit/CookCount/CacheHits"], ["Compute", "Vertex", "Fragment"], [], [],
            [new("cacheEntries",32,"Post+Material entries"),new("cacheBytes",64*1024*1024,"owned cached file bytes")],
            ["compiler in Shipping/restore", "distributed cache", "C# recompilation", "other Cook backend"],
            ["src/Engine.Rendering.Vulkan/ShaderDevelopmentCooker.cs"],
            "cooker.Cook(definition);",
            "Slang; compiler-free."),
        new("development.authoring-job", "development", "implemented-limited",
            "Lighting batch/Reload.",
            ["RenderAuthoringJob", "RenderAuthoringComposer", "RenderAuthoringJob.Build", "RenderAuthoringJob.TryApply", "RenderAuthoringJob.SetParameters", "RenderAuthoringJob.SetDeferredLightingBatch/ReloadDeferredLighting", "RenderAuthoringJob.SaveCurrent", "IStaticProbePipelineAuthor", "RenderAuthoringComposer.Deferred(outputs)", "RenderDeferredOutputs.Lighting", "ForwardRenderer.InspectDeferredOutput/ReadDeferredOutput", "RenderDeferredGuideStorage.GBufferImage", "RenderAuthoringComposer.Deferred(layers)", "RenderSceneSelection", "RenderDeferredOutputs.Layers", "ForwardRenderer.InspectDeferredLayer/ReadDeferredLayerGBuffer/ReadDeferredLayerLighting", "RenderGBufferLayout.StandardHalf", "RenderGBufferAttachmentFormat", "RenderGBufferAttachment.StorageFormat/BytesPerPixel"],
            ["Shader", "Scene/ID", "Revision", "Profile/Capability", "C#"],
            ["diagnostics", "ColorPipelinePlan/MaterialProgramLibrary", "DPV"], [],
            ["Pass/Resource", "Kind samples"], ["forward-v1"], [new("lightingOutputs",4,"per Deferred"),new("sameViewLayers",1,"per Deferred")],
            ["watch/async", "success warm History", "Compile != Runtime", "values != GPU proof", "atomic Scene/GPU"],
            ["src/Engine.Rendering.Vulkan/RenderAuthoringJob.cs", "plans/llm-rendering-authoring-roadmap.md", "spec/surface-lighting-authoring-v1.md", "spec/water-surface-and-fft-v1.md"],
            "job.SetDeferredLightingBatch(s,s.Revision,main,outputs);",
            "Reload:atomic/old hold; layers:same-view-deferred-layer-v1/fused Windows; half<=65504; raw normals quantized."),
    ];

    /// <summary>Each request owns its returned arrays; callers cannot mutate the registered contracts.</summary>
    public static RenderingAuthoringContract[] Entries => contracts.Select(Copy).ToArray();
    public static RenderingAuthoringContract Get(string id)
        => Copy(contracts.SingleOrDefault(entry => entry.Id == id)
            ?? throw new RenderContractException("AUTHORING_CATALOG_ENTRY_UNKNOWN: " + id));

    private static RenderingAuthoringContract Copy(RenderingAuthoringContract entry) => entry with
    {
        PublicApi = [.. entry.PublicApi], Inputs = [.. entry.Inputs], Outputs = [.. entry.Outputs], Stages = [.. entry.Stages],
        ResourceKinds = [.. entry.ResourceKinds], RequiredCapabilities = [.. entry.RequiredCapabilities], Limits = [.. entry.Limits],
        Unsupported = [.. entry.Unsupported], Documentation = [.. entry.Documentation]
    };

    /// <summary>NativeAOT-safe bounded catalog output. Select an ID/layer to acquire only the relevant context.</summary>
    public static string Write(string? id = null, string? layer = null, IEnumerable<RenderingAuthoringTargetState>? targets = null)
    {
        if (id is not null && layer is not null) throw new RenderContractException("AUTHORING_CATALOG_FILTER_CONFLICT");
        RenderingAuthoringContract[] selected = id is not null ? [Get(id)] : layer is not null ? contracts.Where(e => e.Layer == layer).ToArray() : contracts;
        if (selected.Length == 0) throw new RenderContractException("AUTHORING_CATALOG_LAYER_UNKNOWN: " + layer);
        using var stream = new MemoryStream(); using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", SchemaVersion); writer.WriteString("apiVersion", ApiVersion);
            bool complete = id is not null;
            writer.WriteString("scope", complete ? "Complete selected contract; GPU verification separate" : "Contract summaries; select --id for complete APIs; GPU verification separate");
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
        bool shortened = !complete && entry.PublicApi.Length > 4;
        Array(writer, "publicApi", shortened ? entry.PublicApi.Take(2).Concat(entry.PublicApi.TakeLast(2)) : entry.PublicApi);
        writer.WriteBoolean("publicApiComplete", !shortened); writer.WriteNumber("publicApiCount", entry.PublicApi.Length);
        if (shortened) writer.WriteString("apiDetailsCommand", "--shader catalog --id " + entry.Id);
        Array(writer, "inputs", entry.Inputs);
        Array(writer, "outputs", entry.Outputs); Array(writer, "stages", entry.Stages); Array(writer, "resourceKinds", entry.ResourceKinds);
        Array(writer, "requiredCapabilities", entry.RequiredCapabilities); writer.WriteStartArray("limits");
        foreach (var limit in entry.Limits) { writer.WriteStartObject(); writer.WriteString("name", limit.Name); writer.WriteNumber("value", limit.Value); writer.WriteString("unit", limit.Unit); writer.WriteEndObject(); }
        writer.WriteEndArray(); Array(writer, "unsupported", entry.Unsupported);
        bool documentationShortened=!complete&&entry.Documentation.Length>4;
        Array(writer, "documentation", documentationShortened?entry.Documentation.Take(2):entry.Documentation);
        if(documentationShortened)
        {
            writer.WriteBoolean("documentationComplete",false);writer.WriteNumber("documentationCount",entry.Documentation.Length);
            writer.WriteString("documentationDetailsCommand","--shader catalog --id "+entry.Id);
        }
        writer.WriteString("exampleCode", entry.ExampleCode); writer.WriteString("exampleScope", entry.ExampleScope); writer.WriteEndObject();
    }
    private static void Array(Utf8JsonWriter writer, string name, IEnumerable<string> items)
    { writer.WriteStartArray(name); foreach (string item in items) writer.WriteStringValue(item); writer.WriteEndArray(); }
}
