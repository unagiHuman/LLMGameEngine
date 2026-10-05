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
    public const string ApiVersion = "render-authoring-v17";
    public const int ColorPlanSchemaVersion = 13;

    private static readonly RenderingAuthoringContract[] contracts =
    [
        new("resource.image", "authoring", "implemented-limited",
            "Sample same-frame float buffers as Images with explicit format/lifetime.",
            ["ColorPipelineBuilder.Image", "ColorSampleBinding.Image", "RenderImageFormat", "RenderResourceLifetime", "ColorPipelineBuilder.UseResourceProfile", "ColorPipelinePlan.InspectImages", "ForwardRenderer.ReadPipelineImage", "ForwardRenderer.InspectTransientBufferReuse"],
            ["same-builder produced float4 buffer", "R32Float/Rg32Float/Rgba32Float", "numeric or color semantic"],
            ["GPU sampled Texture2D", "retained original-channel diagnostic"], ["Compute", "Color"], ["storageBuffer", "texture2D"], ["sampled-image-v1"],
            [new("images",8,"per-plan"),new("extended-passes",24,"per-plan"),new("extended-graph-resources",96,"per-graph")],
            ["mip/3D/integer/half formats", "sRGB float Image semantic", "transient buffer readback", "implicit color conversion", "retained or overlapping memory reuse"],
            ["spec/render-image-resources-v1.md"],
            "var b=composer.Resources; b.UseResourceProfile(RenderResourceProfile.Extended); var d=b.StorageBuffer(\"data\",RenderBufferExtent.Render); b.Compute(\"fill\",shader,d); var i=b.Image(\"image\",d,RenderImageFormat.R32Float); var s=ColorSampleBinding.Image(i);",
            "Owned GPU conversion; explicit FrameTransient shares equal-size nonoverlapping slots with pre-overwrite finite scan."),
        new("screen-space.effects", "authoring", "implemented-limited",
            "Compose Forward/Deferred AO/SSR from Shader/Pass/Resource.",
            ["ScreenSpaceEffectsAuthoring.Build", "ScreenSpaceEffectsOptions", "RenderViewShader.Reconstruct/Project/TexelUv/IncidentDirection/DepthIsMonotonic", "ScreenSpaceAmbientOcclusion.Visibility/Apply", "ScreenSpaceReflection.Trace/Add", "TemporalScreenSpaceEffects", "RenderMotionShader.SurfaceIdentity", "ScreenDepthHierarchyAuthoring", "ScreenSpaceReflectionQuality.TraceRefined", "ScreenSpaceDenoise", "ShaderGraphBuilder.SampleWhen/SampleDepthWhen"],
            ["IRenderScreenOutputs: same-view Depth/Normal/Roughness/Motion", "linear HDR source", "world radius/bias/distance/thickness", "maxRoughness (0,1]"],
            ["AO visibility [0,1]", "reflection radiance/hit/UV/distance/confidence"], ["Compute", "Color"],
            ["depth2D", "normal2D", "roughness2D", "colorBuffer", "storageBuffer", "motion2D"], ["surface-data-v1"],
            [new("aoSamples",ScreenSpaceAmbientOcclusion.MaximumSamples,"8..32"),new("ssrSteps",ScreenSpaceReflection.MaximumSteps,"8..64"),new("viewUniform",RenderViewInputs.CoordinateUniformFloatCount,"floats"),new("identityIrSchema",11,"version")],
            ["offscreen hits", "hierarchical traversal/reflected-source Motion", "full BRDF from final color", "Material/Post View operations"],
            ["spec/spatiotemporal-screen-space-v1.md", "spec/screen-space-quality-v1.md", "spec/development-screen-pipeline-v1.md"],
            "var fx = ScreenSpaceEffectsAuthoring.Build(compose, view, \"screen\", new ScreenSpaceEffectsOptions(256L*1024*1024));\nreturn fx.Output;",
            "Single rigid Forward/Deferred View; 4 Histories; cold restore."),
        new("scene.forward", "authoring", "implemented-limited",
            "Build an owned single-View frame with reusable assets/handles.",
            ["Engine.Rendering.RenderSceneBuilder", "Engine.Rendering.RenderSceneFrame", "RenderGeometryHandle", "RenderMaterialHandle", "RenderInstanceHandle", "RenderCameraHandle"],
            ["ForwardMesh", "ForwardMaterial", "Texture2DAsset", "ForwardCamera", "RenderDirectionalLight", "ForwardBinding"],
            ["owned RenderSceneFrame", "ForwardFrameInput"], [], ["owned mesh", "opaque sRGB base texture"], ["forward-v1"],
            [new("meshCount",128,"entries"),new("materialCount",128,"entries"),new("instanceCount",4096,"entries")],
            ["hierarchy/prefab", "Scene Light handles", "transparent models"],
            ["spec/render-composition-v1.md", "src/Engine.Rendering/RenderSceneBuilder.Authoring.cs"],
            "var s=new RenderSceneBuilder();\nvar g=s.CreateGeometry(mesh);\nvar m=s.CreateOpaqueMaterial(\"stone\",new(.5f,.5f,.5f,1));\nvar v=s.CreateCamera(\"main\",camera);\nvar i=s.CreateInstance(\"object\",g,m,System.Numerics.Matrix4x4.Identity,1);\nvar f=s.BuildFrame(binding,v);",
            "Supply mesh/camera/Simulation binding. CPU handles are not GPU IDs. Lights: RenderLighting."),
        new("scene.change", "authoring", "implemented-limited",
            "Atomic CPU Scene edits at expected Revision; inspect impact.",
            ["RenderSceneBuilder.TryEdit", "RenderSceneBuilder.SetMaterialColor", "RenderSceneBuilder.SetInstanceMaterial", "RenderSceneBuilder.Remove", "RenderSceneBuilder.InspectAuthoring", "RenderSceneEditResult"],
            ["expected Scene Revision", "owner-bound typed handles or stable IDs", "standard C# edit callback"],
            ["atomic Scene edit result", "change impact/subjects", "bounded repair diagnostics"], [], [], [], [],
            ["automatic GPU upload", "impact proving GPU compatibility", "hierarchy/prefab", "removed handles after ID reuse"],
            ["src/Engine.Rendering/RenderSceneBuilder.Authoring.cs", "plans/llm-rendering-authoring-roadmap.md"],
            "var r = scene.TryEdit(scene.Revision, e => e.SetMaterialColor(material, new(.8f,.5f,.2f,1)));\nvar info = scene.InspectAuthoring();",
            "scene.forward owner/generation checks; failure keeps CPU state; GPU apply separate."),
        new("shader.typed-expression", "declaration", "implemented-limited",
            "Typed pure Shader expressions check value/color/coordinates.",
            ["Engine.Rendering.ShaderGraphBuilder", "Engine.Rendering.ShaderExpr<T>", "Engine.Rendering.ShaderProgram"],
            ["ShaderFloat/Float2/Float3/Float4/Bool", "ShaderSemantic", "ShaderSourceSpan"], ["owned canonical ShaderProgram"],
            ["Compute", "Vertex", "Fragment"], ["texture2D", "textureCube", "sceneLights", "directionalShadow2D", "directionalShadowCascades2D", "colorBuffer", "storageBuffer", "depth2D", "normal2D", "roughness2D"], [],
            [new("nodes",ShaderGraphBuilder.MaximumNodes,"nodes"),new("parameters",ShaderGraphBuilder.MaximumParameters,"entries"),
             new("nativeFunctions",ShaderGraphBuilder.MaximumNativeFunctions,"entries"),new("sampledResources",ShaderGraphBuilder.MaximumResources,"entries")],
            ["CLR body translation", "pure-function GPU side effects", "every Resource in every Stage ABI"],
            ["spec/shader-authoring-v1.md", "spec/shader-sampling-v1.md"],
            "var g = new ShaderGraphBuilder();\nvar c = g.Input<ShaderFloat4>(\"color\", ShaderSemantic.LinearColor);\nvar p = g.Build(\"grade\", g.Scale(c, g.Uniform<ShaderFloat>(\"gain\")));\nvar source = ColorShaderAuthoring.Generate(p);",
            "Color Compute IR; Cook/Reflection/GPU validation separate."),
        new("shader.intent", "authoring", "implemented-limited",
            "Own typed IR/values/connections; WithParameter retains Cook dependencies.",
            ["Engine.Rendering.Vulkan.RenderShaderBuilder", "RenderShaderParameter<T>", "RenderShaderDefinition", "RenderShaderDefinition.WithParameter", "RenderShaderBuilder.MaterialSurface", "RenderShaderBuilder.BuildSurface"],
            ["Color/Compute or opaque Surface", "finite Float..Float4 values", "Resource connections supported by selected ABI"],
            ["owned definition", "typed Parameter", "owned Uniform/sample bindings"], ["Compute", "Fragment Surface"],
            ["texture2D", "textureCube", "sceneLights", "directionalShadow2D", "directionalShadowCascades2D", "colorBuffer", "storageBuffer", "depth2D", "normal2D", "roughness2D", "previous-frame colorBuffer"], [],
            [new("nodes",ShaderGraphBuilder.MaximumNodes,"nodes"),new("sampledResources",ShaderGraphBuilder.MaximumResources,"entries before selected ABI limits")],
            ["Bool Parameters", "fixed Material inputs as custom values", "Material Color/Buffer/Depth/Normal/Roughness/History", "CLR bodies", "every Resource in every Kind"],
            ["src/Engine.Rendering.Vulkan/RenderShaderAuthoring.cs", "spec/material-program-bindings-v3.md"],
            "var b=new RenderShaderBuilder(RenderShaderKind.Color);\nvar c=b.Graph.Input<ShaderFloat4>(\"color\",ShaderSemantic.LinearColor);\nvar gain=b.Uniform(\"gain\",1f);\nvar d=b.Build(\"grade\",b.Graph.Scale(c,gain.Expression));\nvar next=d.WithParameter(gain,.8f);",
            "Kind checks Stage/resources. Apply WithParameter; Post uses Settings; CLI accepts legacy Post IR."),
        new("material.program-binding", "authoring", "implemented-limited",
            "Bind cooked Material with owned values/textures/lights/Shadow.",
            ["Engine.Rendering.MaterialProgramBinding", "Engine.Rendering.RenderSceneBuilder.BindMaterialProgram"],
            ["program ID in MaterialProgramLibrary", "Fragment Float..Float4 or Bool 0/1", "Texture2DAsset/TextureCubeAsset", "RenderLighting matching sceneLights"],
            ["owned Material Program binding"], ["Fragment"], ["texture2D", "textureCube", "sceneLights", "directionalShadow2D", "directionalShadowCascades2D"], ["forward-v1"],
            [new("numericUniforms",MaterialProgramBinding.MaximumUniforms,"entries"),new("textures",MaterialProgramBinding.MaximumTextures,"Texture2D + Cube combined entries"),
             new("uniformStorage",MaterialProgramBinding.UniformBytes,"bytes"),new("programLibrary",8,"entries")],
            ["storageBuffer/ColorBuffer/Depth binding to Material", "general RW Image", "transparent/BSDF closure models"],
            ["spec/material-program-bindings-v3.md", "spec/material-lighting-environment-v1.md"],
            "var b = new MaterialProgramBinding(\"paint\", new Dictionary<string,float[]> { [\"gain\"] = [1f] });\nscene.BindMaterialProgram(\"stone\", b);",
            "Registered stone/cooked paint; gain Float. WithUniforms updates matching values without re-Cook."),
        new("material.normal-mapping", "authoring", "implemented-limited",
            "Decode Data normal maps to typed World Normal without Native source.",
            ["MaterialNormalMapping.Decode", "MaterialNormalMapping.ToWorld"],
            ["Float4/None sampled Data", "Float/None strength", "owned Fragment tangent frame"],
            ["Float3/TangentNormal", "Float3/WorldNormal"], ["Fragment Surface"], ["texture2D"], ["float32", "forward-v1"], [],
            ["MikkTSpace vertex tangents", "degenerate UV derivatives", "implicit negative-Y conversion"],
            ["spec/material-lighting-environment-v1.md"],
            "var n = MaterialNormalMapping.Decode(shader.Graph, data, shader.Graph.Constant(1f));\nvar s = surface with { Normal = MaterialNormalMapping.ToWorld(shader.Graph, n, surface.Normal) };",
            "Surface/Data sample; +Y, rgb*2-1, xy strength, derivative TBN. Reject degenerate/nonfinite."),
        new("material.direct-lighting", "authoring", "implemented-limited",
            "Directional/Point/Spot GGX radiance with explicit Directional Shadow.",
            ["RenderLight", "RenderLighting.WithLight/WithoutLight", "RenderShaderBuilder.SetLighting", "RenderShaderDefinition.WithLighting", "MaterialLighting.Direct/Lit"],
            ["linear color", "Directional radiance; Point/Spot radiant intensity", "stable light IDs"],
            ["Float3/LinearColor radiance", "engine-opaque-surface-resources-v4"], ["Fragment Surface"], ["sceneLights"], ["forward-v1"],
            [new("lights",RenderLighting.MaximumLights,"entries"),new("lightUbo",RenderLighting.LightBufferBytes,"bytes")],
            ["Point/Spot CastShadow=true", "clustered lights"],
            ["spec/material-lighting-environment-v1.md"],
            "shader.SetLighting(new RenderLighting([RenderLight.Directional(\"sun\", new(0,0,1), new(1,1,1), 2f)]));\nvar s = shader.MaterialSurface();\nvar lit = shader.BuildSurface(\"lit\", MaterialLighting.Lit(shader.Graph, s));",
            "Replaces Camera lighting; adds Emission. Point/Spot: inverse-square/range cutoff. Shadow: material.directional-shadow."),
        new("material.directional-shadow", "authoring", "implemented-limited",
            "One Directional producer; 1..4 maps; typed WorldPosition visibility.",
            ["RenderAuthoringComposer.DirectionalShadow/DirectionalCascades", "RenderShadowCascadeFitting.Fit", "RenderDirectionalShadow.WithProjection/WithCascades/Refit/HasSameLayout", "RenderSceneFrame.WithDirectionalShadowValues", "RenderAuthoringJob.SetDirectionalShadowValues", "RenderShaderBuilder.Shadow", "ColorSampleBinding.Shadow", "ShaderGraphBuilder.ShadowVisibility", "MaterialLighting.Direct/Lit", "ForwardRenderer.InspectDirectionalShadows/ReadDirectionalShadow/InspectDeferredShadows/ReadDeferredShadow"],
            ["Directional castShadow=true", "same Scene; invertible orthographic light VP", "device-depth bias [0,1]; PCF0/1"],
            ["visibility [0,1]", "independent map; split/blend", "Inspect producer telemetry"], ["Fragment Surface", "G-buffer Lighting Compute", "Color", "Compute"], ["directionalShadow2D", "directionalShadowCascades2D"], [RenderShadowSampling.Capability, RenderShadowSampling.CascadeCapability, "depthAttachmentSampled"],
            [new("owners",RenderDirectionalShadow.MaximumMaps,"entries"),new("cascades",RenderDirectionalShadow.MaximumCascades,"maps"),new("maximumSize",RenderDirectionalShadow.MaximumSize,"pixels"),new("cascadeParameters",RenderDirectionalShadow.CascadeParameterBytes,"bytes")],
            ["Point/Spot; legacy Post; skin/transparent", "value-update layout/direction changes", "RENDER_SHADOW_VALUES_LAYOUT", "MATERIAL_SHADOW_LIGHT", "RENDER_SHADOW_OWNER", "COLOR_SHADOW_PRODUCER_REQUIRED", "RENDER_SHADOW_CASCADE_SPLITS"],
            ["spec/cascaded-directional-shadow-v1.md", "spec/shadow-projection-values-v1.md"],
            "var next=p.Refit(movedCamera,10);\nvar frame=movedFrame.WithDirectionalShadowValues(next);\njob.SetDirectionalShadowValues(session,session.Revision,next,frame);",
            "p/scene: current producer/frame. VP/View/splits/Bias/PCF/blend: no Cook/native allocation; update before Draw. Camera explicit. Layout/direction needs candidate. Shadow Probe needs rebake."),
        new("material.environment", "authoring", "implemented-limited",
            "Bake IBL/static diffuse probes; compose typed Cube radiance.",
            ["TextureCubeAsset", "Cube.Direction", "CubePayload.Encode/Decode", "EnvironmentLighting.Bake", "RenderShaderBuilder.Cube", "ShaderGraphBuilder.SampleCube", "MaterialEnvironment.Radiance", "StaticDiffuseProbeBakeJob.Bake/RequireCurrentSource", "StaticDiffuseProbeCaptureOptions", "MaterialDiffuseProbe.Radiance"],
            ["linear RGBA32F six faces; alpha1", "yaw radians", "IncludeDeclaredShadows opt-in; pinned Cascade Camera", "MATERIAL_CUBE_DEVICE_UNSUPPORTED"],
            ["diffuse irradiance/pi cube", "GGX specular mips", "composable LightingRadiance"], ["CPU Bake", "Fragment Surface", "G-buffer Lighting Compute"], ["textureCube"], ["forward-v1"],
            [new("cubeSize",TextureCubeAsset.MaximumSize,"pixels per face axis"),new("textures",MaterialProgramBinding.MaximumTextures,"Texture2D + Cube combined"),new("bakeSamples",EnvironmentLighting.MaximumSamples,"samples per output texel")],
            ["general Post/Compute Cube sampling", "BRDF LUT", "dynamic/visibility-aware/multibounce GI", "legacy unnamed Shadow; Deferred capture", "Probe provenance persistence in DPV"],
            ["spec/material-lighting-environment-v1.md", "spec/shadow-probe-capture-v1.md"],
            "var env = EnvironmentLighting.Bake(source);\nvar s = shader.MaterialSurface();\nvar ibl = MaterialEnvironment.Radiance(shader, s, env, intensity: 1f, worldToEnvironmentYaw: 0f);\nvar d = shader.BuildSurface(\"ibl\", s with { LightingRadiance = ibl });",
            "Forward capture: direct/emission, opt-in typed Shadow, stale check. Forward/Deferred donors; <=4 textures. DPV excludes provenance."),
        new("material.specular-probe", "authoring", "implemented-limited",
            "Bake static Scene reflection; compose Cube specular radiance.",
            ["StaticSpecularProbeBakeJob.Bake/RequireCurrentSource", "StaticSpecularProbeCaptureOptions", "StaticProbeParallaxBox", "MaterialSpecularProbe.Radiance", "MaterialEnvironment.SpecularRadiance", "RenderSceneFrame.WithDirectionalShadowSelectionCamera"],
            ["Forward direct/emission-only capture", "1..2 owned probes", "outsideRadiance: shaded LinearColor"],
            ["GGX-prefiltered Cube/full mips", "Float3/LinearColor"], ["Fragment Surface", "G-buffer Lighting Compute"], ["textureCube"], ["forward-v1"],
            [new("donors",2,"entries"),new("captureAxis",TextureCubeAsset.MaximumSize,"pixels; minimum16"),new("specularAxis",TextureCubeAsset.MaximumSize,"pixels; minimum1"),new("diffuseAxis",16,"pixels; minimum1"),new("bakeSamples",EnvironmentLighting.MaximumSamples,"samples; minimum1"),new("combinedTextures",MaterialProgramBinding.MaximumTextures,"Texture2D + Cube")],
            ["dynamic/multibounce GI; recursive Cube capture", "legacy unnamed Shadow; Deferred capture", "visibility/exact parallax", "DPV provenance"],
            ["spec/shadow-probe-capture-v1.md"],
            "var s = shader.MaterialSurface();\nvar r = MaterialSpecularProbe.Radiance(shader, s, [probe]);\nvar d = shader.BuildSurface(\"reflection\", s with { LightingRadiance = r });",
            "Static: IncludeDeclaredShadows opt-in, pinned Cascade view, explicit rebake, radius/box/full mips. DPV owns Cubes; provenance separate."),
        new("volume.fog", "authoring", "implemented-limited",
            "Depth-clipped Fog via Compute/Color passes.",
            ["VolumeFogAuthoring.Build", "VolumeFogOptions", "VolumeFogShader.Ray/Integrate/Composite", "VolumeFogShader.HeightExtinction/BoxExtinction", "VolumeFogMediumBuilder", "VolumeFogComposition"],
            ["same-composer IRenderScreenOutputs; LinearColor", "world MaxDistance; nonnegative medium", "optional medium factory"],
            ["Record float4(scattering RGB, transmittance)", "linear HDR Output; typed Parameters"], ["Compute", "Color"], ["depth2D", "storageBuffer", "colorBuffer"], ["numeric-compute-v1"],
            [new("steps",VolumeFogShader.MaximumSteps,"8 or16"),new("maxDistance",1_000_000,"world units"),new("authorPasses",2,"plus subsequent Tone"),new("recordBytesPerPixel",16,"bytes")],
            ["implicit Light/Shadow/Cube", "temporal/froxel/multiple scattering", "nonfinite optical depth"],
            ["spec/volume-fog-v1.md"],
            "var fog = VolumeFogAuthoring.Build(compose, view, \"fog\", new VolumeFogOptions { Steps = 8, MaxDistance = 32 });\nreturn fog.Output;",
            "Same Forward/Deferred View; Depth1=MaxDistance; bounded. Factory may declare Shader.Shadow and scale midpoint radiance by visibility; extinction unchanged. Record readback opt-in."),
        new("pipeline.color", "execution-plan", "implemented-limited",
            "Compose Color/samples/Uniforms/ToneMap/FXAA via public Passes.",
            ["Engine.Rendering.Vulkan.ColorPipelineBuilder", "Engine.Rendering.Vulkan.ColorPipelinePlan", "ForwardRenderer.SetColorUniforms"],
            ["SceneColor/SceneDepth", "cooked color Shader", "numeric Uniforms", "ColorSampleBinding"], ["owned ColorPipelinePlan", "declared Pass/Resource dependencies"],
            ["Compute"], ["texture2D", "colorBuffer", "storageBuffer", "depth2D"], ["forward-v1"],
            [new("authorPasses",16,"entries including general Compute/Copy"),new("histories",4,"entries"),new("planSchema",ColorPlanSchemaVersion,"version")],
            ["general Raster", "multiple Views", "arbitrary image/subresource writes"],
            ["spec/render-composition-v1.md", "spec/render-view-inputs-v1.md", "spec/general-render-passes-v1.md"],
            "var b=new ColorPipelineBuilder();\nvar c=b.Shader(\"grade\",b.SceneColor,cookedColor,new Dictionary<string,float[]>{[\"gain\"]=[1f]});\nvar p=b.Build(b.ToneMap(\"encode\",c));",
            "Cooked Color/gain Float; Vulkan namespace; single View."),
        new("pipeline.surface-data", "declaration", "implemented-limited",
            "Read same-frame Normal/roughness at UV; matching Depth validates.",
            ["RenderForwardOutputs.Normal/Roughness", "RenderDeferredOutputs.Depth/Normal/Roughness/Motion", "RenderDeferredGuidesAuthoring.Definition", "ColorSampleBinding.Normal/Roughness", "RenderShaderBuilder.Normal/Roughness", "RenderShaderBuilder.NormalBuffer/RoughnessBuffer", "ShaderGraphBuilder.SampleNormal/SampleRoughness"],
            ["owned Geometry Normal/Roughness", "normalized UV", "same-UV Depth validity"],
            ["Float3/WorldNormal", "Float/None roughness [0,1] before GGX floor", "RGBA32F Image or explicit Deferred guide Buffer"], ["Compute Color", "numerical Compute"], ["normal2D", "roughness2D", "normalBuffer", "roughnessBuffer"], ["surface-data-v1"],
            [new("viewCount",1,"views"),new("maximumLod",0,"LOD")],
            ["linear/repeat sampling", "mips", "tangent normals", "implicit Motion/reprojection", "Material feedback"],
            ["spec/render-surface-data-v1.md", "spec/deferred-pipeline-v1.md"],
            "var uv = shader.Graph.Input<ShaderFloat2>(\"uv\");\nvar n = shader.Graph.SampleNormal(shader.Normal(\"normal\", view.Normal), uv);\nvar d = shader.Graph.SampleDepth(shader.Depth(\"depth\", view.Depth), uv);",
            "Nearest/clamp/LOD0; top-left UV; Depth<1 valid. Deferred Job owns Guides; low-level needs package."),
        new("pipeline.numeric-buffer", "declaration", "implemented-limited",
            "Explicit R32/RG32/RGBA32 numeric buffers; equal-format Copy.",
            ["ColorPipelineBuilder.StorageBuffer/StorageBudget", "ColorPipelineBuilder.Compute", "ColorPipelineBuilder.Copy", "ColorSampleBinding.Buffer", "RenderBufferFormat"],
            ["RenderBufferExtent.Render/RenderLevel(0..11)/fixed(1..512)", "RenderBufferUsage", "Float4 intent; first N stored; all four finite"],
            ["RenderStorageBuffer", "numeric data", "owned Plan12 / DPV"], ["Compute", "GPU Copy"], ["storageBuffer"], ["numeric-compute-v1", "buffer-copy-v1"],
            [new("fixedAxis",512,"pixels; minimum 1"),new("buffers",16,"entries"),new("resolvedBufferBytes",256*1024*1024,"opt-in cap; default64MiB; not total VRAM"),new("computeGroupAxis",8,"threads")],
            ["Material storageBuffer binding", "feedback/multiple writers", "atomics/Image stores", "arbitrary dispatch/groups", "parallel Queue"],
            ["spec/render-packed-buffers-and-guide-v1.md"],
            "var b=new ColorPipelineBuilder();\nvar d=b.StorageBuffer(\"data\",new RenderBufferExtent(13,7));\nb.Compute(\"fill\",cookedCompute,d);\nvar s=ColorSampleBinding.Buffer(d);",
            "Packed missing channels zero. Packed Image/History source rejected. Default RGBA unchanged."),
        new("pipeline.history", "declaration", "implemented-limited",
            "History/rigid Motion/jitter/depth-checked TAA; cold restore.",
            ["ColorPipelineBuilder.History/NumericHistory/StoreHistory", "RenderShaderBuilder.History/NumericHistory/Motion", "RenderMotionShader.Sample", "CameraJitter.Halton8/ApplyPixels", "TemporalAntiAliasing.Resolve/DepthRecord", "ForwardRenderer.ResetTemporalHistory/InspectRenderMotion/InspectColorHistory"],
            ["stable rigid identity", "current Depth/ObjectId", "explicit Store", "linear HDR color", "weight [0,.95], device depth threshold (0,1)"],
            ["previous UV/depth/validity", "depth-checked/clamped HDR color"], ["Compute", "Color"], ["colorBuffer", "storageBuffer", "motion2D"], ["history-v1", "rigid-motion-v1"],
            [new("histories",4,"entries"),new("rigidObjects",4096,"entries")], ["GPU pixel checkpoint", "skin/transparent Motion", "multiple Views", "TAAU/TSR"],
            ["spec/temporal-rendering-v1.md", "spec/render-history-and-portable-plan-v1.md"],
            "var h=graph.History(\"accum\",initial:new(0,0,0,1));\nvar c=graph.Shader(\"blend\",graph.SceneColor,cookedBlend,samples:new Dictionary<string,ColorSampleBinding>{[\"previous\"]=ColorSampleBinding.History(h)});\ngraph.StoreHistory(h,c);",
            "graph/cookedBlend; Motion needs generation identity; temporal-rendering-v1.md."),
        new("pipeline.target", "execution-plan", "implemented-limited",
            "Compile Geometry/Material/user Passes for Profile/Capabilities.",
            ["RenderTargetCompositionBuilder", "RenderTargetProfile", "RenderTargetCatalog", "DevelopmentPipelinePackage.RecompileTarget"],
            ["required/optional effects", "allowed implementations", "Profile", "Device facts"], ["Forward/Deferred plan", "selection or rejection"],
            ["Compute", "Vertex", "Fragment"], [], ["forward-v1"], [],
            ["Compile as runtime verification", "silent custom Pass deletion", "implicit backend fallback", "Quest stereo/OpenXR"],
            ["spec/render-target-composition-v1.md", "spec/render-target-portability-v2.md"],
            "var b = new RenderTargetCompositionBuilder();\nvar g = b.Forward(\"geometry\", \"world\", \"view\");\nvar p = b.Compile(g.Color, RenderTargetProfile.WindowsLight, capabilities);",
            "Deferred: WindowsDeferred/Composer.Deferred; package RecompileTarget rejects it. Offline Compile differs from execution."),
        new("development.candidate", "development", "implemented-limited",
            "Revision-checked GPU candidates; failure keeps warm version; save owned products.",
            ["PipelineDevelopmentSession.TryApply", "PipelineDevelopmentSession.TryApplyComposition", "PipelineDevelopmentSession.TryApplyPrograms", "DevelopmentPipelinePackage"],
            ["expected Revision", "owned Plan/Shader/Material", "matching Scene"], ["apply result", "Capture/Inspect", "owned DPV2..5"], [], [], ["forward-v1"],
            [new("savedPipelineBytes",512*1024,"bytes"),new("materialExpandedBytes",8*1024*1024,"bytes")],
            ["success preserving History pixels", "NativeAOT runtime C# compilation", "automatic watch/asynchronous scheduling"],
            ["spec/development-history-v1.md", "spec/material-program-bindings-v3.md"],
            "var r = session.TryApplyComposition(expectedRevision, plan, settings, effects, sceneFrame, \"world\");",
            "Matching Scene/session/plan/settings/effects; success cold; Target/performance checks separate."),
        new("development.cook", "development", "implemented-limited",
            "Reflection-checked Cook; dependency-keyed owned cache.",
            ["Engine.Rendering.Vulkan.ShaderDevelopmentCooker", "ShaderDevelopmentCooker.Cook", "ShaderDevelopmentCooker.CookMaterial"],
            ["RenderShaderDefinition or ShaderProgram", "engineRoot with pinned Slang/toolchain and fixed wrappers", "new output directory", "CancellationToken"],
            ["owned PostShaderPackage or MaterialShaderPackage", "dependency key", "CacheHit/CookCount/CacheHits"], ["Compute", "Vertex", "Fragment"], [], [],
            [new("cacheEntries",32,"combined Post/Material entries"),new("cacheBytes",64*1024*1024,"owned cached file bytes")],
            ["Shipping/restore compiler dependency", "distributed cache", "automatic changed C# assembly compilation", "other backend Cook"],
            ["src/Engine.Rendering.Vulkan/ShaderDevelopmentCooker.cs"],
            "var c = new ShaderDevelopmentCooker(engineRoot, newCookOutputDirectory);\nvar initial = c.Cook(definition);\nvar values = c.Cook(definition.WithParameter(gain, .8f));",
            "Pinned Windows Slang development; compiler-free Catalog/owned restore."),
        new("development.authoring-job", "development", "implemented-limited",
            "Geometry/Color/Compute/Material composition; Cook/candidate validation/owned save.",
            ["RenderAuthoringJob", "RenderAuthoringComposer", "RenderAuthoringJob.Build", "RenderAuthoringJob.TryApply", "RenderAuthoringJob.SetParameters", "RenderAuthoringJob.SaveCurrent"],
            ["typed Shader definitions", "Scene frame/ID", "expected render Revision", "Target Profile and Capability facts", "public composition callback"],
            ["repair diagnostics", "ColorPipelinePlan/MaterialProgramLibrary", "owned DPV2..5"], [],
            ["public ColorPipelineBuilder Resource contracts", "sampled inputs supported by Shader Kind"], ["forward-v1"], [],
            ["watch/asynchronous scheduling", "successful candidate History retention", "Compile certifying Runtime", "value updates proving GPU results", "atomic Scene-edit/GPU transaction"],
            ["src/Engine.Rendering.Vulkan/RenderAuthoringJob.cs", "plans/llm-rendering-authoring-roadmap.md"],
            "var j=new RenderAuthoringJob(cooker);\nvar r=j.TryApply(session,session.Revision,sceneFrame,\"world\",settings,effects,c=>c.Forward(\"geometry\",\"world\",\"view\").Color,RenderTargetProfile.WindowsLight);\nvar saved=j.SaveCurrent(session);",
            "Scene/session/settings/effects; synchronous owner Job. Deferred cooks Surface/lighting/Guides; failure keeps state; compiler-free restore."),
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
            writer.WriteString("scope", "public contracts; limits are not design ceilings; GPU/device/target verification is separate");
            writer.WriteBoolean("deviceQueried", false); writer.WriteString("gpuStatus", "unverified-by-catalog");
            writer.WriteNumber("entryCount", selected.Length); writer.WriteNumber("totalEntryCount", contracts.Length);
            writer.WriteString("selectedId", id); writer.WriteString("selectedLayer", layer); writer.WriteStartArray("entries");
            foreach (var entry in selected) WriteEntry(writer, entry); writer.WriteEndArray();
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

    private static void WriteEntry(Utf8JsonWriter writer, RenderingAuthoringContract entry)
    {
        writer.WriteStartObject(); writer.WriteString("id", entry.Id); writer.WriteString("layer", entry.Layer); writer.WriteString("status", entry.Status);
        writer.WriteString("purpose", entry.Purpose); Array(writer, "publicApi", entry.PublicApi); Array(writer, "inputs", entry.Inputs);
        Array(writer, "outputs", entry.Outputs); Array(writer, "stages", entry.Stages); Array(writer, "resourceKinds", entry.ResourceKinds);
        Array(writer, "requiredCapabilities", entry.RequiredCapabilities); writer.WriteStartArray("limits");
        foreach (var limit in entry.Limits) { writer.WriteStartObject(); writer.WriteString("name", limit.Name); writer.WriteNumber("value", limit.Value); writer.WriteString("unit", limit.Unit); writer.WriteEndObject(); }
        writer.WriteEndArray(); Array(writer, "unsupported", entry.Unsupported); Array(writer, "documentation", entry.Documentation);
        writer.WriteString("exampleCode", entry.ExampleCode); writer.WriteString("exampleScope", entry.ExampleScope); writer.WriteEndObject();
    }
    private static void Array(Utf8JsonWriter writer, string name, IEnumerable<string> items)
    { writer.WriteStartArray(name); foreach (string item in items) writer.WriteStringValue(item); writer.WriteEndArray(); }
}
