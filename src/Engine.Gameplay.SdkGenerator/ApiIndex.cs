using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace Engine.Gameplay.SdkGenerator;

/// <summary>Reads distributed metadata without loading game assemblies or executing their code.</summary>
internal static class ApiIndex
{
    private sealed record Entry(string Assembly, string Namespace, string Type, string Kind, string Signature, string DocId, string Summary);
    private sealed record Guide(string[] Types, string[] Codes, string Example, string Note);
    private static readonly Guide[] Guides = [
        new(["Engine.Rendering.RenderViewMaterialInput", "Engine.Rendering.RenderViews"], ["RENDER_VIEW_MATERIAL_INPUT"], "docs/render-diagnostics.md#render_view_material_input",
            "A material input list contains a null entry."),
        new(["Engine.Rendering.RenderViewPostInput", "Engine.Rendering.RenderViews"], ["RENDER_VIEW_POST_INPUT"], "docs/render-diagnostics.md#render_view_post_input",
            "A post input list contains a null entry."),
        new(["Engine.Rendering.RenderView2D", "Engine.Rendering.ShaderGlslCompiler"],
            ["DepthTexture", "sampler2DShadow", "hardware PCF", "THREE_DEPTH_SAMPLER", "THREE_DEPTH_TARGET", "THREE_DEPTH_COMPARE_SOURCE", "THREE_DEPTH_COMPARE_DEVICE"],
            "docs/threejs-differences.md#render-targets-and-light-depth",
            "For comparison filtering, draw an offscreen scene to a DepthTexture with LessEqualCompare and matching LinearFilter. Read it as sampler2DShadow."),
        new(["Engine.Rendering.RenderDirectionalShadow", "Engine.Rendering.RenderShadowCascadeFitting"], ["RENDER_SHADOW_CASCADE_SPLITS"], "docs/render-diagnostics.md#render_shadow_cascade_splits",
            "Custom cascade depth ranges are invalid, or cascade fitting received a map size out of range. G1's 3072 map was rejected here."),
        new(["Engine.Rendering.ShaderGlslCompiler"], ["SHADER_GLSL_DISCARD_SHADOW"], "docs/render-diagnostics.md#shader_glsl_discard_shadow",
            "Use mesh UVs, linked varyings, and a bound DataTexture or Texture2DAsset in the shared cutout. View inputs follow the light in shadows."),
        new(["Engine.Rendering.Vulkan.SkeletonPostSettings", "Engine.Rendering.Vulkan.RenderTargetProfile", "Engine.Rendering.Vulkan.ForwardTemporalAntialiasingSettings", "Engine.Rendering.Vulkan.ForwardTaaAppearancePolicy", "Engine.Rendering.RenderViews"],
            ["FORWARD_TAA_ADDITIONAL_VIEW_JITTER", "FORWARD_TAA_PROFILE_CONFLICT", "FORWARD_TAA_APPEARANCE_HISTORY"], "examples/taa-render-views/README.md",
            "Windows HDR Forward GPU1 TAA supports main layers and unjittered additional views with MSAA disabled. Select PreserveOnValueChange to animate material uniforms and post time with TAA history."),
        new(["Engine.Rendering.ShaderGlslCompiler", "Engine.Rendering.MaterialProgramBinding", "Engine.Rendering.Vulkan.RenderShaderBuilder"],
            ["SHADER_GLSL_SHADOW_SAMPLER", "SHADER_GLSL_SHADOW_STAGE", "COLOR_FORWARD_DIRECTIONAL_SHADOW_STAGE"], "examples/glsl-shadow-visibility/README.md",
            "A custom Forward host can use BindShadow in opaque or translucent GLSL and supply the matching MaterialProgramBinding.Shadows entry. In a skeleton, enable automatic scene shadows for lit opaque materials or use ForwardDirectionalShadow in PostModule for explicit visibility reads."),
        new(["Engine.Rendering.MaterialProgramBinding", "Engine.Rendering.ShaderGlslCompiler"], ["MATERIAL_SHADOW_BINDING"], "docs/render-diagnostics.md#material_shadow_binding",
            "Explicit material shadow samplers need a matching RenderDirectionalShadow binding in a custom Forward host. A skeleton can read the scene sun explicitly through a Color pass."),
        new(["Engine.Rendering.Vulkan.ColorSampleBinding", "Engine.Rendering.ShaderGraphBuilder"], ["COLOR_SAMPLE_KIND"], "docs/render-diagnostics.md#color_sample_kind",
            "Match the binding name and resource kind. Bind a DataTexture through graph.StorageBuffer or the texture's Sampler helper, and supply ColorSampleBinding.DataTexture under the same sampler name."),
        new(["Engine.Rendering.MaterialProgramBinding", "Engine.Rendering.ShaderGraphBuilder", "Engine.Rendering.ShaderGlslCompiler"], ["MATERIAL_TEXTURE_BINDING"], "docs/render-diagnostics.md#material_texture_binding",
            "The material program's named image inputs must match the shader by name and sampler kind. An absent or extra entry, a cube supplied for a 2D slot, or an invalid identifier can stop binding."),
        new(["Engine.Rendering.ForwardMaterial", "Engine.Rendering.ForwardTexturePayload", "Engine.Rendering.MaterialProgramBinding"], ["MATERIAL_TEXTURE_COLOR"], "docs/render-diagnostics.md#material_texture_color",
            "BaseTexture is a color input. Numeric Data images are rejected. An image with alpha requires mask or blend on the scene material, and a base-image reload also requires opacity."),
        new(["Engine.Rendering.Vulkan.ForwardRenderer", "Engine.Rendering.RenderMaterialFieldBinding", "Engine.Rendering.MaterialProgramBinding"], ["MATERIAL_FIELD_FORWARD_GPU1_REQUIRED"], "docs/render-diagnostics.md#material_field_forward_gpu1_required",
            "Windows Forward material fields use resources owned by the single-frame GPU path. Selecting GPU2 while a material samples a DataTexture or GlslTarget field triggers this rejection."),
        new(["Engine.Rendering.RenderViewInstanceLayers", "Engine.Rendering.RenderViews"], ["RENDER_VIEW_INSTANCE_LAYERS"], "docs/render-diagnostics.md#render_view_instance_layers",
            "A RenderViewInstanceLayers list has object ID zero or repeats an object ID."),
        new(["Engine.Rendering.ForwardMaterial", "Engine.Rendering.ForwardInstance", "Engine.Rendering.RenderViews"], ["MATERIAL_PREMULTIPLIED_CAST_SHADOW_UNSUPPORTED"], "docs/render-diagnostics.md#material_premultiplied_cast_shadow_unsupported",
            "A draw with a premultiplied material requests shadow casting, often because its mesh helper defaults castShadow to true."),
        new(["Engine.Rendering.ForwardMaterial", "Engine.Rendering.RenderSceneBuilder", "Engine.Rendering.MaterialProgramBinding"],
            ["MATERIAL_PREMULTIPLIED_AUTHOR_ORDERED_NAMED_REQUIRED"], "docs/render-diagnostics.md#material_premultiplied_author_ordered_named_required",
            "Set Blend to Premultiplied and bind the cooked named material program before declaring instances."),
        new(["Engine.Rendering.ForwardInstance", "Engine.Rendering.RenderSceneBuilder"],
            ["MATERIAL_PREMULTIPLIED_IDENTITY_WORLD_REQUIRED", "MATERIAL_PREMULTIPLIED_AFFINE_WORLD_REQUIRED"], "docs/render-diagnostics.md#material_premultiplied_affine_world_required",
            "The old identity-only restriction was lifted. An instance world matrix can translate, rotate and scale; put projection on the camera."),
        new(["Engine.Rendering.ForwardMaterial", "Engine.Rendering.RenderSceneBuilder"],
            ["MATERIAL_PREMULTIPLIED_SORTED_ALPHA_UNSUPPORTED"], "docs/render-diagnostics.md#material_premultiplied_sorted_alpha_unsupported",
            "Choose author-ordered premultiplied or depth-sorted straight alpha for the scene's transparent draws."),
        new(["Engine.Rendering.MaterialProgramBinding", "Engine.Rendering.Texture2DAsset"], ["MATERIAL_TEXTURE_COLOR_SPACE"], "docs/render-diagnostics.md#material_texture_color_space",
            "A named 2D image's color space disagrees with the shader resource semantic."),
        new(["Engine.Rendering.RenderViewExtent", "Engine.Rendering.RenderView2D"], ["RENDER_VIEW_EXTENT"], "docs/render-diagnostics.md#render_view_extent",
            "An additional view has a zero, negative, nonfinite or overflowing extent. A default-constructed extent also fails validation."),
        new(["Engine.Rendering.RenderViews", "Engine.Rendering.RenderView2D"], ["RENDER_VIEW_DECLARATION"], "docs/render-diagnostics.md#render_view_declaration",
            "An additional view entry or its camera is null."),
        new(["Engine.Rendering.ShaderGlslCompiler", "Engine.Rendering.ShaderCompiler"], ["SHADER_SCHEMA_UNSUPPORTED"], "docs/render-diagnostics.md#shader_schema_unsupported",
            "The shader document uses an unsupported schema or wraps a feature under an incompatible outer schema. This also occurs when a producer and a reader use different SDK generations."),
        new(["Engine.Rendering.ForwardRasterState", "Engine.Rendering.ForwardMaterial", "Engine.Rendering.Live.SkeletonMaterialProgram"], ["MATERIAL_RASTER_FACING_PRODUCT_REQUIRED"], "docs/render-diagnostics.md#material_raster_facing_product_required",
            "A skeleton's lit GLSL material uses Back or Double raster facing without a matching cooked material variant."),
        new(["Engine.Rendering.ForwardGeometry"], ["MESH_MERGE_ATTRIBUTE_MISMATCH"], "docs/render-diagnostics.md#mesh_merge_attribute_mismatch",
            "Static merge inputs disagree on tangent or color presence or on the names or types of custom vertex attributes."),
        new(["Engine.Rendering.ShaderGraphBuilder", "Engine.Rendering.RenderDirectionalShadow"], ["SHADER_SHADOW_POSITION"], "docs/render-diagnostics.md#shader_shadow_position",
            "An authored shadow visibility lookup receives a value without the required float3 WorldPosition semantic."),
        new(["Engine.Rendering.ShaderGraphBuilder", "Engine.Rendering.ShaderGlslCompiler"], ["SHADER_SYMBOL_DUPLICATE"], "docs/render-diagnostics.md#shader_symbol_duplicate",
            "Two bindings, parameters, resources, functions or entry symbols share a shader name."),
        new(["Engine.Rendering.Vulkan.AuthorShaderComposition"], ["GAME_SHADER_AUTHOR_COOK_FAILED"], "docs/render-diagnostics.md#game_shader_author_cook_failed",
            "The SDK build failed while cooking an AuthorShaders module. The preceding diagnostic identifies the original failure."),
        new(["Engine.Rendering.ShaderGraphBuilder", "Engine.Rendering.ShaderGlslCompiler"], ["SHADER_IDENTIFIER"], "docs/render-diagnostics.md#shader_identifier",
            "A shader symbol has an invalid or reserved identifier. A hyphen in a sampler name is a common cause."),
        new(["Engine.Rendering.ForwardLightShadow"], ["FORWARD_DIRECTIONAL_CASCADE_MAP_SIZE"], "docs/render-diagnostics.md#forward_directional_cascade_map_size",
            "A directional cascade map size is outside 16 to 2048. Every integer in that interval is supported, including 1536."),
        new(["Engine.Rendering.ShaderGraphBuilder", "Engine.Rendering.ShaderGlslCompiler"], ["SHADER_FRAGMENT_DERIVATIVE_TYPE"], "docs/render-diagnostics.md#shader_fragment_derivative_type",
            "Use float or vec2–vec4 with GLSL derivatives, untagged numerical values with typed graph derivatives, and untagged vec2 gradients with textureGrad."),
        new(["Engine.Rendering.ShaderGlslCompiler"], ["SHADER_GLSL_UNSUPPORTED"], "docs/render-diagnostics.md#shader_glsl_unsupported",
            "A GLSL construct is outside the supported subset for the current stage. The source span identifies the restriction that applies."),
        new(["Engine.Gameplay.GameHost"], ["GAME_DEV_SESSION_STOPPED"], "docs/render-diagnostics.md#game_dev_session_stopped",
            "The recorded development host has exited. Commands from an old session cannot update the abandoned host."),
        new(["Engine.Gameplay.GameHost", "Engine.Rendering.Vulkan.AuthorShaderComposition"], ["GAME_DEV_RENDER_PLAN_FORMAT"], "docs/render-diagnostics.md#game_dev_render_plan_format",
            "The skeleton build or development host found an external render plan or shader declarations outside its supported module slots."),
        new(["Engine.Rendering.RenderPipelineSettings", "Engine.Rendering.Vulkan.ForwardRenderer"], ["GPU_PRESENT_EXTENT"], "docs/render-diagnostics.md#gpu_present_extent",
            "The regular windowed Forward path was given explicit render or output extents other than 1920×1080."),
        new(["Engine.Rendering.ForwardReloadPayload", "Engine.Rendering.ForwardTexturePayload"], ["RELOAD_SIZE"], "docs/render-diagnostics.md#reload_size",
            "A reload payload exceeds its byte envelope. RGBA8 reload images include a header and four bytes per pixel, so checking only the pixel count can miss the limit."),
        new(["Engine.Gameplay.GameHost"], ["SKELETON_INSPECT_DUPLICATE"], "docs/render-diagnostics.md#skeleton_inspect_duplicate",
            "The skeleton Inspect callback wrote the same JSON key twice. This includes a collision with an existing host field such as tick."),
        new(["Engine.Rendering.RenderingAuthoringCatalog"], ["API_FIND_EMPTY"], "docs/render-diagnostics.md#api_find_empty",
            "The requested API or exact diagnostic has no results for the chosen lookup mode."),
        new(["Engine.Rendering.Vulkan.ForwardWindowPresenter"], ["scene-capture","GAME_DEV_CAPTURE_BATCH","GAME_DEV_CAPTURE_BATCH_UNSUPPORTED","SKELETON_CAPTURE_BATCH","SKELETON_CAPTURE_BATCH_LIMIT","SKELETON_CAPTURE_EXISTS","SKELETON_CAPTURE_GPU","SKELETON_CAPTURE_TICKS","SKELETON_CAPTURE_VIEWS","GAME_DEV_SHEET","GAME_DEV_CROP","CAPTURE_IMAGE_SHEET","CAPTURE_IMAGE_SHEET_VIEW","CAPTURE_IMAGE_SHEET_OPTIONS","CAPTURE_IMAGE_TILE"], "docs/fast-edit-and-delivery.md#capture-scene-views-and-frames",
            "Choose cameras with SceneDraw.CaptureView. Send dev-game.ps1 update -Views '1..9' -Capture <new-directory> or start the product with --capture-views. Add -CaptureTicks or --capture-ticks for several times. Add -Sheet for one downscaled grid PNG of all views (with a diff against the previous sheet) and -Crop <view>:<x>,<y>,<w>,<h> for a native crop."),
        new(["Engine.Rendering.Vulkan.ForwardRenderer", "Engine.Rendering.Vulkan.ForwardWindowPresenter"],
            ["--view", "--stats", "--capture", "--width", "--height", "GAME_STATS", "GPU completion interval", "GPU frame time", "gpuIntervalMeanMs", "gpuIntervalP95Ms", "gpuMeanMs", "gpuP95Ms", "GAME_VIEW_UNKNOWN", "GAME_CAPTURE_OUT", "GAME_CAPTURE_CLOCK", "GAME_CAPTURE_FRAMES", "GAME_CAPTURE_PIXELS", "GAME_PRODUCT_ARGUMENT", "GAME_STATS_INCOMPLETE", "GAME_WINDOW_EXTENT", "GPU_PRESENT_WINDOW_EXTENT", "GPU_PRESENT_WINDOW_SCALE"],
            "docs/fast-edit-and-delivery.md#evaluation-and-distribution-launch-options",
            "Declare product cameras with ISkeletonProductOptions. The Windows skeleton accepts named views, fixed-tick PNG/PPM capture and warmed-up frame statistics. Set window size (setSize) and rendering resolution with --width and --height."),
        new(["Engine.Rendering.Vulkan.ColorPipelineBuilder"], ["COLOR_HISTORY_CLOCK_UNIFORM","COLOR_HISTORY_CLOCK_DUPLICATE"], "docs/threejs-map.md",
            "Declare each clock once on the inspected user- pass ID. The clock must name an existing scalar float uniform with semantic None. Bind uDt with graph.Uniform<ShaderFloat>(\"uDt\") and declare targets.HistoryClock(\"user-foam\", \"uDt\"); unpack time from vec4 before binding."),
        new(["Engine.Rendering.Vulkan.ForwardRenderer","Engine.Rendering.Vulkan.ColorPipelineBuilder"], ["appearance-change"], "docs/threejs-map.md",
            "InspectAppearanceReset reports changed inputs and whether Forward TAA history was kept. Use PreserveOnValueChange for TAA, and HistoryClock, NumericHistoryInputUniform, View or PreserveAppearance for applicable authored History."),
        new(["Engine.Gameplay.GameHost"], ["GAME_DEV_SESSION_NOT_FOUND","GAME_DEV_SESSION_STOPPED","GAME_DEV_SESSION_NOT_READY","GAME_DEV_SESSION_EXITED","GAME_DEV_SESSION_EXISTS","GAME_DEV_SESSION_RUNNING","GAME_DEV_START_FAILED","GAME_DEV_START_TIMEOUT","GAME_DEV_COMMAND_TIMEOUT","GAME_DEV_CAPTURE_REQUIRED","GAME_DEV_NOTICE_REGISTRY","GAME_DEV_VIEW_INVALID","GAME_DEV_VIEW_UNSUPPORTED","GAME_DEV_IGNORED_INPUTS","SDK_DEV_POLICY_INVALID","SHADER_DEV_BUSY"], "docs/fast-edit-and-delivery.md",
            "Inspect the session state and log; use a new session directory and a new capture path. Start, update, status and stop use the same running session."),
        new(["Engine.Rendering.Vulkan.RenderAuthoringComposer"], ["COLOR_SHADER_REPLACEMENT_COPY_LAYOUT_UNSUPPORTED","COLOR_SHADER_REPLACEMENT_EFFECT_REQUIRED","COLOR_SHADER_REPLACEMENT_HISTORY_UNSUPPORTED","COLOR_SHADER_REPLACEMENT_MOTION_UNSUPPORTED","COLOR_SHADER_REPLACEMENT_ONE_SHADER_REQUIRED","COLOR_SHADER_REPLACEMENT_OUTPUT_LAYOUT_UNSUPPORTED","COLOR_SHADER_REPLACEMENT_PASS_STRUCTURE_CHANGED","COLOR_SHADER_REPLACEMENT_TRANSIENT_UNSUPPORTED","COLOR_SHADER_REPLACEMENT_UNIFORM_VALUES_CHANGED"], "examples/shader-development/README.md",
            "Inspect the rejected shader pass, resource layout, uniform values and plan. Use the supported declarations and retain the accepted renderer when the candidate is incompatible."),
        new(["Engine.Rendering.Vulkan.RenderAuthoringComposer"], ["COLOR_SHADER_REPLACEMENT_COLOR_PASS_REQUIRED","COLOR_SHADER_REPLACEMENT_EXPECTED_CANDIDATE_MISMATCH","COLOR_SHADER_REPLACEMENT_FINITE_LAYOUT_UNSUPPORTED","COLOR_SHADER_REPLACEMENT_FINITE_VALIDATOR_CHANGED","COLOR_SHADER_REPLACEMENT_FINITE_VALIDATOR_REQUIRED","COLOR_SHADER_REPLACEMENT_FRAME_REQUIRED","COLOR_SHADER_REPLACEMENT_GPU1_REQUIRED","COLOR_SHADER_REPLACEMENT_PLAN_REQUIRED","COLOR_SHADER_REPLACEMENT_SCRATCH_BUDGET","COLOR_SHADER_SHAPE_COMMIT_STRUCTURE","COLOR_SHADER_SHAPE_EXTENT","COLOR_SHADER_SHAPE_HISTORY_INITIALIZATION","COLOR_SHADER_SHAPE_UNCHANGED","SHADER_DEV_COMPILER_STATE","SHADER_DEV_FORWARD_HDR_UNAVAILABLE","SHADER_DEV_MATERIAL_GPU1_REQUIRED","SHADER_DEV_MATERIAL_INPUT_MISMATCH","SHADER_DEV_MATERIAL_REQUIRED","SHADER_DEV_PIPELINE_OWNER","SHADER_DEV_PIPELINE_PENDING","SHADER_DEV_PROGRAM_REQUIRED","SHADER_DEV_SUBMISSION_LEDGER_CAPACITY","SHADER_DEV_SUBMISSION_SNAPSHOT_CHANGED"], "examples/shader-development/README.md",
            "Inspect the specific shader candidate, resource declaration, owner and frame in the diagnostic. Retain the accepted pipeline on failure; use the supported plan and budget or a full candidate for unsupported changes."),
        new(["Engine.Gameplay.GameHost"], ["GAME_DEV_PACKAGE_ALREADY_DECLARED","GAME_DEV_PACKAGE_ARCHIVE_BOUNDS","GAME_DEV_PACKAGE_ARCHIVE_CHANGED","GAME_DEV_PACKAGE_ARCHIVE_CONFLICT","GAME_DEV_PACKAGE_ARCHIVE_COPY","GAME_DEV_PACKAGE_ARCHIVE_HASH","GAME_DEV_PACKAGE_ARCHIVE_PATH","GAME_DEV_PACKAGE_ARCHIVE_SIZE","GAME_DEV_PACKAGE_ARCHIVES","GAME_DEV_PACKAGE_COMMAND","GAME_DEV_PACKAGE_COMPILE_RUNTIME","GAME_DEV_PACKAGE_CONCURRENT_LOCK","GAME_DEV_PACKAGE_CONCURRENT_PROJECT","GAME_DEV_PACKAGE_CONTENT","GAME_DEV_PACKAGE_DECLARATION","GAME_DEV_PACKAGE_DEPENDENCIES","GAME_DEV_PACKAGE_DEPS_INVALID","GAME_DEV_PACKAGE_DEPS_MISSING","GAME_DEV_PACKAGE_DUPLICATE","GAME_DEV_PACKAGE_DUPLICATE_ARCHIVE","GAME_DEV_PACKAGE_DUPLICATE_ASSET","GAME_DEV_PACKAGE_EXISTING_LOCK_CHANGED","GAME_DEV_PACKAGE_FOLDERS","GAME_DEV_PACKAGE_GRAPH","GAME_DEV_PACKAGE_HASH","GAME_DEV_PACKAGE_HOST_UNSUPPORTED","GAME_DEV_PACKAGE_IDENTITY","GAME_DEV_PACKAGE_INPUT_CHANGED","GAME_DEV_PACKAGE_INPUT_SIZE","GAME_DEV_PACKAGE_INVENTORY_CHANGED","GAME_DEV_PACKAGE_LOCAL_BOUNDS","GAME_DEV_PACKAGE_LOCAL_NOT_LOCKED","GAME_DEV_PACKAGE_LOCAL_PATH","GAME_DEV_PACKAGE_LOCK","GAME_DEV_PACKAGE_LOCK_PATH","GAME_DEV_PACKAGE_LOCK_STALE","GAME_DEV_PACKAGE_LOCK_TEMP_CHANGED","GAME_DEV_PACKAGE_LOCKED_RESTORE","GAME_DEV_PACKAGE_MARKER","GAME_DEV_PACKAGE_MIXED_CHANGE","GAME_DEV_PACKAGE_NATIVE_IMPORT","GAME_DEV_PACKAGE_NATIVE_LOCK","GAME_DEV_PACKAGE_NATIVE_LOCK_CHANGED","GAME_DEV_PACKAGE_NATIVE_LOCK_VERSION","GAME_DEV_PACKAGE_NATIVE_LOCKED_RESTORE","GAME_DEV_PACKAGE_NOT_IN_FEEDS","GAME_DEV_PACKAGE_NOT_LOCKED","GAME_DEV_PACKAGE_NOT_MANAGED","GAME_DEV_PACKAGE_NUSPEC","GAME_DEV_PACKAGE_OLD_LOCK_MISSING","GAME_DEV_PACKAGE_PATH","GAME_DEV_PACKAGE_PROJECT_FORMAT","GAME_DEV_PACKAGE_PROJECT_MANIFEST","GAME_DEV_PACKAGE_PROJECT_PATH","GAME_DEV_PACKAGE_PROJECT_PROOF","GAME_DEV_PACKAGE_PROJECT_SIZE","GAME_DEV_PACKAGE_PROJECT_TEMP_CHANGED","GAME_DEV_PACKAGE_PROOF_TOOL","GAME_DEV_PACKAGE_REMOVAL_UNSUPPORTED","GAME_DEV_PACKAGE_RESTORE","GAME_DEV_PACKAGE_RESTORE_OUTPUT","GAME_DEV_PACKAGE_RID","GAME_DEV_PACKAGE_RID_MISSING","GAME_DEV_PACKAGE_SHARED_VERSION","GAME_DEV_PACKAGE_SIZE","GAME_DEV_PACKAGE_TRANSACTION_MISSING","GAME_DEV_PACKAGE_UNSUPPORTED_ASSET","GAME_DEV_PACKAGE_VERSION","GAME_DEV_PACKAGE_VERSION_CONFLICT"], "docs/fast-edit-and-delivery.md",
            "The development package transaction verifies the project, fixed feeds, managed dependency closure, archive and lock. Inspect the reported path or dependency and correct the candidate without replacing the accepted session or weakening verification."),
        new(["Engine.Gameplay.GameHost"], ["GAME_DEV_RESTORE_INPUT_CHANGED","GAME_DEV_RESTORE_PROOF_BOUNDS","GAME_DEV_RESTORE_PROOF_CHANGED","GAME_DEV_RESTORE_PROOF_LINK","GAME_DEV_RESTORE_PROOF_OUTPUT","GAME_DEV_RESTORE_PROOF_PACKAGE_PATH","GAME_DEV_RESTORE_PROOF_PACKAGES","GAME_DEV_RESTORE_PROOF_READY","GAME_DEV_RESTORE_PROOF_SDK","GAME_DEV_RESTORE_PROOF_TOOL","GAME_DEV_RESTORE_PROOF_UNAVAILABLE","GAME_DEV_RESTORE_PROOF_VERIFY","GAME_DEV_RESTORE_REUSE_MISS","GAME_DEV_RESTORE_REUSED"], "docs/fast-edit-and-delivery.md",
            "Restore reuse requires matching verified inputs, package inventory and SDK evidence. Inspect the reported input or proof and run a verified restore when reuse is unavailable."),
        new(["Engine.Gameplay.GameHost"], ["GAME_DEV_BUILD_SDK","GAME_DEV_BUILD_SERVER_EOF","GAME_DEV_BUILD_SERVER_EXITED","GAME_DEV_BUILD_SERVER_ID","GAME_DEV_BUILD_SERVER_STARTED","GAME_DEV_BUILD_SERVER_TIMEOUT","GAME_DEV_CANDIDATE_EMPTY","GAME_DEV_CANDIDATE_OWNER","GAME_DEV_CAPTURE_PATH","GAME_DEV_CAPTURE_WINDOW_SIZE","GAME_DEV_CAPTURE_WINDOW_UNAVAILABLE","GAME_DEV_COLLECT_UNAVAILABLE","GAME_DEV_DELTA_QUARANTINED","GAME_DEV_DELTA_STALE","GAME_DEV_DISPLAY_UNAVAILABLE","GAME_DEV_EVENT","GAME_DEV_FOCUS_RELAY","GAME_DEV_FOCUS_RELAY_OWNERSHIP","GAME_DEV_FORCE_PACKAGE_UNSUPPORTED","GAME_DEV_FORCE_PROCESS","GAME_DEV_GENERATION_QUARANTINED","GAME_DEV_HANDOFF_POSITION","GAME_DEV_HANDOFF_UNAVAILABLE","GAME_DEV_HANDOFF_WINDOW","GAME_DEV_HOST_POLICY_MARKER","GAME_DEV_HOST_POLICY_PAIR","GAME_DEV_HOST_POLICY_SYNTAX","GAME_DEV_INPUT_QUEUE_FULL","GAME_DEV_INPUT_TRANSFER_HASH","GAME_DEV_INPUT_TRANSFER_NOT_EMPTY","GAME_DEV_INPUT_TRANSFER_NOT_PAUSED","GAME_DEV_INPUT_TRANSFER_SIZE","GAME_DEV_INPUT_TRANSFER_STATE","GAME_DEV_INPUT_TRANSFER_UNAVAILABLE","GAME_DEV_METHOD_NODE","GAME_DEV_NO_CHECKPOINT","GAME_DEV_OVERRIDE_CHECKOUT_REQUIRED","GAME_DEV_OVERRIDE_TEMPLATE","GAME_DEV_OVERRIDE_TOOLS","GAME_DEV_PREPARE_UNAVAILABLE","GAME_DEV_PRESENT_INSPECT_UNAVAILABLE","GAME_DEV_PRESENT_MODE","GAME_DEV_PRESENT_MODE_STATE","GAME_DEV_PREVIEW_UNAVAILABLE","GAME_DEV_PREWARM_REQUIRES_HOT_HOST","GAME_DEV_RENDER_RESOLUTION","GAME_DEV_RENDER_RESOLUTION_UNAVAILABLE","GAME_DEV_RENDERER_OWNER","GAME_DEV_RENDERER_RETAINED","GAME_DEV_RESIDENT_BUILD_MS","GAME_DEV_RESPONSE_PENDING","GAME_DEV_RULES_CONTRACT","GAME_DEV_RULES_FACTORY_MISSING","GAME_DEV_SHARED_CONTEXT","GAME_DEV_SHARED_DUPLICATE","GAME_DEV_SOURCE_HASH","GAME_DEV_SOURCE_SET","GAME_DEV_STALE_CHECKPOINT","GAME_DEV_STATE_HASH","GAME_DEV_STATE_SIZE","GAME_DEV_STEP_UNAVAILABLE","GAME_DEV_TEST_GATE_PATH","GAME_DEV_TEST_GATE_TIMEOUT","GAME_DEV_TIER3_REQUIRED","GAME_DEV_TIMING","GAME_DEV_TRANSACTION_FINISHED","GAME_DEV_WINDOW_CALLBACK_CONTRACT","GAME_DEV_WINDOW_SIZE","SKELETON_LOCKED_REQUEST_ACCEPTED","SKELETON_LOCKED_RESPONSE_ACCEPTED","SKELETON_QUEUED_INPUT_LOST","SKELETON_QUEUED_INPUT_REPLAYED","SKELETON_REQUEST_RETRY_FAILED","SKELETON_RESPONSE_RETRY_FAILED"], "docs/fast-edit-and-delivery.md",
            "Inspect the specific development session, candidate, checkpoint, input transfer or build server diagnostic and retain the accepted process and state on failure. Unsupported host or display changes require the documented restart path."),
        new(["Engine.Rendering.Vulkan.ForwardWindowPresenter"], ["GPU_PRESENT_MODE_COMPATIBILITY_COUNT","GPU_PRESENT_MODE_COMPATIBILITY_INITIAL","GPU_PRESENT_MODE_DYNAMIC_DISABLED","GPU_SHARED_RECONNECT_SAME_RENDERER"], "docs/window-input.md",
            "Inspect the current device, presentation mode and renderer ownership. Use a supported mode or reconnect with a distinct valid renderer; do not discard the accepted presentation on failure."),
        new(["Engine.Rendering.Vulkan.RenderAuthoringComposer"], ["LIVE_SOURCE_COUNT","LIVE_SOURCE_SIZE"], "examples/shader-development/README.md",
            "Inspect the saved Live module source count and size, and use the supported bounded input. Retain the accepted renderer on failure."),
        new(["Engine.Gameplay.GameHost"], ["STORAGE_LOW"], "docs/fast-edit-and-delivery.md",
            "Check available storage before starting a new build; preserve existing SDKs and build outputs."),
        new(["Engine.Rendering.Live.ShaderDevelopmentReload","Engine.Rendering.Live.IShaderDevelopmentModule","Engine.Rendering.Vulkan.RenderAuthoringComposer","Engine.Rendering.Vulkan.ColorShaderReplacement","Engine.Rendering.Vulkan.BackgroundColorShaderCandidate","Engine.Rendering.Vulkan.BackgroundMaterialShaderCandidate","Engine.Rendering.Vulkan.BackgroundBoundMaterialShaderCandidate"],
            ["SHADER_DEV_SOURCE_CHANGED","SHADER_DEV_CSHARP_FAILED","SHADER_DEV_PREPARE_FAILED","SHADER_DEV_NATIVE_NONFINITE_LITERAL","SHADER_DEV_MATERIAL_CONTRACT_CHANGED","SHADER_DEV_MATERIAL_LIBRARY_REQUIRED","SHADER_DEV_MATERIAL_PROGRAM_REQUIRED","SHADER_DEV_MATERIAL_BOUND_OPAQUE_REQUIRED","SHADER_DEV_MATERIAL_TARGET_CHANGED","SHADER_DEV_MATERIAL_UNSUPPORTED","SHADER_DEV_MATERIAL_PROOF_RETAINED","SHADER_DEV_MATERIAL_PROOF_TEARDOWN","SHADER_DEV_PIPELINE_BUSY","SHADER_DEV_WORKER_BYTES","SHADER_DEV_WORKER_HEADER","AUTHORING_COOK_TIMEOUT","COLOR_SHADER_REPLACEMENT_DECLARATION_CHANGED","COLOR_SHADER_REPLACEMENT_PARAMETER_CONTRACT_CHANGED","COLOR_SHADER_REPLACEMENT_RESOURCE_OR_VIEW_UNSUPPORTED","COLOR_SHADER_REPLACEMENT_STATEFUL_PLAN_UNSUPPORTED","COLOR_SHADER_REPLACEMENT_DOWNSTREAM_UNSUPPORTED","COLOR_SHADER_REPLACEMENT_SAMPLE_ALIAS_UNSUPPORTED","COLOR_SHADER_REPLACEMENT_SPATIAL_UPSCALE_UNSUPPORTED","COLOR_SHADER_SHAPE_STAGING_UNSUPPORTED","COLOR_SHADER_SHAPE_RESOURCE_UNSUPPORTED","COLOR_SHADER_SHAPE_REPLAY_UNSUPPORTED","COLOR_SHADER_SHAPE_SHARED_UNIFORM_UNSUPPORTED"],
            "examples/shader-development/README.md", "CoreCLR development bundle only. Prepare the saved source, validate the matching candidate, and preserve the accepted renderer on failure. Iteration shaders are not releasable."),
        new(["Engine.Rendering.RenderDirectionalSunValues", "Engine.Rendering.Vulkan.RenderDirectionalSunUpdateResult", "Engine.Rendering.Vulkan.RenderDirectionalSunDeferredValues", "Engine.Rendering.Vulkan.RenderAuthoringJob", "Engine.Rendering.Vulkan.PipelineDevelopmentSession"], ["RENDER_SUN_DIRECTION_MISMATCH", "RENDER_SUN_OWNER", "RENDER_SUN_UNBOUND_LIGHT", "RENDER_SUN_LIGHT_VALUES_UNSUPPORTED", "RENDER_SUN_FRAME_RECORDING", "RENDER_SUN_DEFERRED_BINDING_REQUIRED", "RENDER_SUN_STANDALONE_UNSUPPORTED", "RENDER_SUN_OWNER_UNSUPPORTED", "RENDER_SUN_CAMERA_DIRECTION", "RENDER_SUN_LIGHT_NOT_ACTIVE", "RENDER_SUN_UNIFORM_DUPLICATE", "RENDER_SUN_DEPENDENCIES_UNVERIFIED"], "examples/moving-named-sun/README.md",
            "Use the original or accepted owner and a matching light, Shadow and frame. Deferred requires complete affected lighting definitions, including explicit cloud values; review independently authored Sun dependencies and use a complete candidate for unsupported owners or changed layout."),
        new(["Engine.Rendering.Vulkan.RenderDirectionalSunDeferredValues", "Engine.Rendering.Vulkan.CloudGroundShadowComposition", "Engine.Rendering.Vulkan.RenderAuthoringJob"], ["RENDER_SUN_DEFERRED_BINDING_REQUIRED", "RENDER_SUN_CLOUD_BINDING_REQUIRED"], "examples/moving-outdoor-sun/README.md",
            "Supply every affected Deferred lighting definition and use CloudGroundShadowComposition.WithSource to validate the cloud medium, Sun and geometry shadow together."),
        new(["Engine.Gameplay.Scene.FreeCameraController", "Engine.Gameplay.Scene.CameraRigController", "Engine.Gameplay.SceneGraph"], [], "templates/scene-camera/README.md",
            "The scene-camera template connects keyboard and pointer input to free or target-following cameras and moves an avatar through SceneGraph. Presentation transforms do not become physics state."),
        new(["Engine.Rendering.Vulkan.AtmosphereSkyAuthoring", "Engine.Rendering.Vulkan.VolumeFogAuthoring", "Engine.Rendering.Vulkan.RenderAuthoringComposer"], [], "examples/outdoor-sky-fog/README.md",
            "Compose sky and bounded fog before an explicitly selected tone map and exposure. The starter is a Windows Forward example, not a photorealistic or cross-target guarantee."),
        new(["Engine.Gameplay.GameSmokeSession", "Engine.Gameplay.InputActionBinding"], ["GAME_RUN_KEYS"], "docs/window-input.md",
            "The run wrapper rejected the smoke-key schedule: -Keys requires -Smoke and unique in-range frame/control entries. Use supported control names and a new smoke output; inspect the original error for the rejected entry."),
        new(["Engine.Gameplay.GameHost", "Engine.Gameplay.GameFormat"], ["HOST_LAB_SAVE", "BAD_RESTORE_ACCEPTED", "FAILED_RESTORE_MUTATED"], "examples/state-checkpoint/README.md",
            "The scene-host example rejected malformed checkpoint bytes, accepted a deliberately bad restore, or changed state after a rejected restore. Check format and hash, and retain the accepted state; the latter two indicate a failed self-test, not a successful restore."),
        new(["Engine.Gameplay.GameFormat", "Engine.Gameplay.GameHost"], ["GAME_RUN_DOTNET", "GAME_RUN_BINDING", "GAME_RUN_PROFILE", "GAME_RUN_PRODUCT", "GAME_RUN_OUTPUT", "GAME_RUN_NAME"], "docs/getting-started.md",
            "The SDK run wrapper rejected its host version, pinned SDK, template profile, product, output path or game name. Use the fixed SDK host and game binding, choose the supported template entry and a new nonoverlapping output, and rebuild when the product is missing or stale."),
        new(["Engine.Gameplay.GameHost"], ["HOST_GAME_TICK", "HOST_GAME_CLOCKS"], "examples/state-checkpoint/README.md",
            "The scene-host example observed an unexpected fixed-step tick or a display frame inconsistent with its game tick. Inspect the host's Step and display ordering instead of accepting mismatched state."),
        new(["Engine.Platform.Windows.GameWindow"], ["MOUSE_LOOK_DID_NOT_ROTATE", "F10_EXIT_NOT_BOUND"], "docs/window-input.md",
            "A template self-test did not observe the expected mouse-look or exit action. Inspect focus, pointer events and the relevant input binding; keep the failed test result."),
        new(["Engine.Rendering.Vulkan.ForwardRenderer", "Engine.Rendering.Vulkan.ForwardWindowPresenter"], ["ORDINARY_IMAGE_TRANSFER", "OFFSCREEN_RESOURCES_RETAINED", "RESOURCE_RETAINED", "STATE_EXAMPLE_RESOURCES_RETAINED"], "examples/offscreen-capture/README.md",
            "An example detected unexpected ordinary image transfer or retained renderer/presenter resources after disposal. Inspect its frame and native resource observations and dispose owned objects; do not ignore the failed check."),
        new(["Engine.Gameplay.GameFormat"], ["OUTPUT_EXISTS"], "examples/offscreen-capture/README.md",
            "The requested output path already exists or is not an empty output location. Choose a new output path and retain the accepted output."),
        new(["Engine.Gameplay.SceneGraph", "Engine.Gameplay.GameFormat"], ["SCENE_GAME_CHECK"], "examples/state-checkpoint/README.md",
            "The scene-game example's own state or scene self-check failed. Inspect the failing operation and preserve the previous state; this code alone does not identify a specific field."),
        new(["Engine.Rendering.RenderSceneBuilder"], ["SCENE_BUILDER_OBJECT_ID"], "docs/api-authoring.md",
            "An instance object ID is zero or already used. Assign a nonzero unique ID or use the typed primitive scene binding's assigned IDs, then validate the candidate."),
        new(["Engine.Rendering.ForwardScene"], ["INSTANCE_INVALID"], "docs/api-authoring.md",
            "A scene instance has an invalid identity, mesh/material reference or transform. Inspect the diagnostic's instance and reason, then correct the candidate without replacing the accepted scene."),
        new(["Engine.Rendering.ForwardMaterial", "Engine.Rendering.RenderSceneBuilder", "Engine.Rendering.ForwardClippingPlanes"],
            ["MATERIAL_CLIPPING_PLANES", "MATERIAL_CLIPPING_SHADOW", "SCENE_CLIPPING_SHADOW", "MATERIAL_CLIPPING_DEFORMATION", "MATERIAL_CLIPPING_VERTEX_PROGRAM", "MATERIAL_CLIPPING_CAPACITY", "MATERIAL_CLIPPING_BUILDER_REQUIRED"],
            "examples/skeleton-basic-gaps/README.md",
            "Clipping planes (Three.js material.clippingPlanes, clipIntersection, clipShadows, renderer.clippingPlanes) cut the declared mesh on the CPU when RenderSceneBuilder builds the frame, so the shadow is cut too: set ClipShadows = true on a shadow-casting material, or clipShadows: true on SetClippingPlanes. Use at most 8 finite planes with nonzero normals. Meshes moved on the GPU cannot be cut: for a GLSL vertex program, discard in the fragment with if (dot(vWorldPosition, plane.xyz) + plane.w < 0.0) discard;."),
        new(["Engine.Rendering.ForwardRasterState", "Engine.Rendering.RenderPipelineSettings"],
            ["MATERIAL_STENCIL_STATE", "MATERIAL_STENCIL_BUFFER_REQUIRED", "MATERIAL_STENCIL_VIEW_UNSUPPORTED", "MATERIAL_STENCIL_TRANSPARENT_WRITE",
             "FORWARD_STENCIL_MSAA_UNSUPPORTED", "FORWARD_STENCIL_DEFERRED_UNSUPPORTED", "FORWARD_STENCIL_FORMAT_UNSUPPORTED"],
            "examples/skeleton-basic-gaps/README.md",
            "Stencil (Three.js stencilWrite, stencilFunc, stencilRef, stencilZPass, colorWrite) needs a renderer with a stencil buffer: RenderPipelineSettings.Stencil = true, in a game skeleton hdr-forward stencil in skeleton-render-profile.txt (Three.js new WebGLRenderer({ stencil: true })). Set StencilWrite = true to run the test and operations. The buffer belongs to the main Windows Forward view: not with additional render views, MSAA or Deferred. Write the stencil with an opaque material, and order draws with renderOrder."),
        new(["Engine.Rendering.ForwardMaterial", "Engine.Rendering.ForwardPbrMaps"],
            ["MATERIAL_SHADOW_ONLY_MAPS", "MATERIAL_SHADOW_ONLY_BLEND", "TARGET_WEBGPU_SHADOW_MATERIAL_UNSUPPORTED"],
            "examples/skeleton-basic-gaps/README.md",
            "ForwardMaterial.Shadow (Three.js ShadowMaterial) draws only received shadows: the color with alpha = opacity * (1 - shadow). It is an AlphaBlend standard PBR surface that uses only the base color, the base color map's alpha and the opacity, needs the Windows HDR Forward renderer (in a skeleton: hdr-forward in skeleton-render-profile.txt, author shaders or MSAA) and is drawn with castShadow: false."),
        new(["Engine.Rendering.ForwardGeometry"], ["DECAL_GEOMETRY"], "examples/skeleton-basic-gaps/README.md",
            "ForwardGeometry.Decal (Three.js DecalGeometry) needs an id, a finite position, a nonzero orientation, a positive size, an invertible target world matrix and a CPU mesh without GPU skinning or morph targets. It returns null when the box misses the mesh."),
        new(["Engine.Rendering.RenderingAuthoringCatalog"], ["API_FIND_EMPTY"], "docs/examples-by-purpose.md",
            "The SDK lookup returned no matching type, member, category or indexed code. Narrow or correct the query and inspect actual suggestions; the authoring catalog is one discoverable starting point."),
        new(["Engine.Rendering.RenderGrassPopulation", "Engine.Rendering.RenderGrassWind"],
            ["GPU grass", "InstancedMesh grass", "SKELETON_GRASS_POPULATION_COUNT", "SKELETON_GRASS_PIPELINE", "SKELETON_GRASS_VIEWS", "SKELETON_GRASS_PROGRAM"],
            "examples/skeleton-gpu-grass/README.md", "Declare one GPU grass population in SceneDraw.GpuGrass using Deferred StandardHalf and a single directional shadow map."),
        new(["Engine.Rendering.Vulkan.StaticDiffuseProbeBakeJob"],
            ["LightProbe", "SKELETON_PROBE_COUNT", "SKELETON_PROBE_RECEIVER", "SKELETON_PROBE_VIEWS", "SKELETON_PROBE_CAPTURE_SHADOW", "SKELETON_PROBE_STATIC_RECIPE", "SKELETON_PROBE_CAPTURE_SCENE", "SKELETON_PROBE_CAPTURE_RETAINED"],
            "examples/skeleton-static-probe/README.md", "Bake a static direct-light capture and bind the diffuse cube to a named HDR Forward receiver."),
        new(["Engine.Rendering.Vulkan.AtmosphereAuthoring", "Engine.Rendering.Vulkan.AtmosphereSkyAuthoring", "Engine.Rendering.Vulkan.VolumetricCloudAuthoring", "Engine.Rendering.Vulkan.CloudGroundShadowAuthoring"],
            ["Sky", "volumetric clouds", "SKELETON_CLOUD_GROUND_SHADOW_FORWARD", "SKELETON_SCENE_COMPOSITION_VIEW", "SKELETON_SCENE_COMPOSITION_MATERIAL", "SKELETON_DEFERRED_FORWARD_EFFECT"],
            "examples/skeleton-atmosphere-clouds/README.md", "Compose sky, air and clouds in HDR with the same source depth and sun. Use Deferred lighting for cloud transmittance on ground receivers."),
        new(["Engine.Rendering.Vulkan.WorldTerrainHeightAuthoring", "Engine.Rendering.Vulkan.ColorPipelineBuilder"],
            ["skeleton terrain height", "WORLD_TERRAIN_HEIGHT_STAGE", "WORLD_TERRAIN_HEIGHT_MEANING"],
            "examples/skeleton-terrain-height/README.md", "Use the typed terrain lookup in material or post and bind its Data texture in ConfigurePost."),
        new(["Engine.Rendering.Vulkan.GpuParticleEmitterAuthoring"], ["Points", "skeleton GPU particles", "GPU_EMITTER_FRAME"],
            "examples/skeleton-gpu-particles/README.md", "Use an emitter in ConfigureScene and send its clock with SceneDraw.SetShaderValue."),
        new(["Engine.Rendering.ForwardCamera"], ["CAMERA_LIGHT_INVALID", "CAMERA_JITTER_INPUT"], "examples/moving-forward-shadow/README.md",
            "Camera matrices, directions and lighting must be finite and valid; jitter is limited to one pixel in each axis. Rebuild the candidate with nonzero directions and values in the documented ranges, then validate it before use."),
        new(["Engine.Rendering.Vulkan.ColorSampleBinding"], ["COLOR_FORWARD_DIRECTIONAL_SHADOW_LIGHT", "COLOR_FORWARD_DIRECTIONAL_SHADOW_STAGE", "COLOR_FORWARD_DIRECTIONAL_SHADOW_TARGET"], "examples/skeleton-stream-techniques/README.md",
            "Use ForwardDirectionalShadow with the SceneDraw sun's ID, a ShadowCascades2D resource with matching filter, and ShadowVisibility in a Windows Forward authored color post pass."),
        new(["Engine.Rendering.Vulkan.ColorPipelineBuilder", "Engine.Rendering.GlslInputs"],
            ["GlslScreenTarget", "ScreenPass", "GLSL_SCREEN_TARGET_UNSUPPORTED", "GLSL_SCREEN_TARGET_SAMPLE", "GLSL_SCREEN_TARGET_STAGE"],
            "examples/skeleton-halfres-shafts/README.md", "Declare a screen target after main Forward raster. Bind depth and the named sun in ScreenPass, then sample the target by name in the final Post."),
        new(["Engine.Rendering.ForwardMaterial", "Engine.Rendering.ForwardInstance", "Engine.Rendering.ShaderGlslCompiler", "Engine.Rendering.Vulkan.ColorSampleBinding"],
            ["boundingSphere", "frustumCulled", "shadow culling", "wind bounds", "shadow in post", "MATERIAL_VERTEX_CULL_DECLARATION", "SHADER_GLSL_VERTEX_DISPLACEMENT_EXCEEDED"],
            "examples/skeleton-shadow-cost/README.md",
            "Use CullWithVertexDisplacement with a finite nonnegative CompileVertex bound in local mesh units. Read the scene sun in post with ForwardDirectionalShadow and shadowVisibility. The grass example compares a shadow read with an ordinary texture and reports per-map culled instances."),
        new(["Engine.Rendering.ForwardLightShadow"], ["FORWARD_DIRECTIONAL_CASCADE_COUNT", "FORWARD_DIRECTIONAL_CASCADE_LIGHT_TYPE", "FORWARD_DIRECTIONAL_CASCADE_MAP_SIZE", "FORWARD_DIRECTIONAL_CASCADE_SPLITS", "FORWARD_DIRECTIONAL_CASCADE_SETTINGS", "FORWARD_DIRECTIONAL_CASCADE_PROJECTION"], "examples/skeleton-stream-techniques/README.md",
            "Use SceneDraw.DirectionalLight with ForwardLightShadow.DirectionalCascades and one to four increasing main-camera far depths; pcfRadius is 0 to 4 texels (Three.js PCFSoftShadowMap or LightShadow.radius). Use ProjectedDirectionalCascades with a RenderDirectionalShadow for independent sizes and projections. Use a regular ForwardLightShadow for point and spot lights."),
        new(["Engine.Rendering.ShadowDepthMode", "Engine.Rendering.Vulkan.ShaderDevelopmentCooker", "Engine.Rendering.ForwardFrameInput"],
            ["MATERIAL_SHADOW_DEPTH_LEGACY", "MATERIAL_SHADOW_DEPTH_MODE", "MATERIAL_SHADOW_VERTEX_INTERFACE", "shadow cutout mip", "shadow depth variant"],
            "examples/shadow-proxy-lod/README.md",
            "Cook a cutout with ShadowDepthMode.Coverage or CoverageProjectedMip. New binary game skeletons select CoverageProjectedMip in skeleton-shadow-depth.txt. Use GroupShadowDraws to override depth-pass draw grouping."),
        new(["Engine.Rendering.ForwardFrameInput", "Engine.Rendering.RenderSceneFrame", "Engine.Rendering.Vulkan.ForwardRenderer"],
            ["ENGINE_GPU_PROFILE_SHADOW_STATISTICS", "shadow pipeline statistics", "shadow draw merge", "device local shadow geometry"],
            "docs/render-performance.md#shadow-pipeline-statistics",
            "Set ENGINE_GPU_PROFILE_DIRECTORY and ENGINE_GPU_PROFILE_SHADOW_STATISTICS=1 for Forward per-map shader invocation counts. WithDeviceLocalShadowGeometry allows a shadow copy only when the main static mesh buffers remain host-side."),
        new(["Engine.Rendering.Vulkan.GpuProfileColorStatistics", "Engine.Rendering.Vulkan.ForwardRenderer", "Engine.Rendering.ForwardInstance"],
            ["ENGINE_GPU_PROFILE_COLOR_STATISTICS", "ENGINE_GPU_PROFILE_COLOR_EXPERIMENT", "color pipeline statistics", "sortObjects", "front-to-back", "fragment invocations"],
            "docs/render-performance.md#color-view-pipeline-statistics",
            "Use GPU1 Forward with a profile directory for opaque color view counters. Use separate runs for normal timing and tiny, half, constant, no-shadows, no-discard, front-to-back and empty-view comparisons."),
        new(["Engine.Rendering.RenderViewExtent", "Engine.Rendering.RenderPlanarReflector"],
            ["Reflector.textureWidth", "Reflector.textureHeight", "reflection resolution"],
            "docs/render-performance.md#color-view-pipeline-statistics",
            "Pass RenderViewExtent.Fixed(width, height) or RelativeToOutput(scale) to RenderPlanarReflector.View to choose the planar reflection texture extent."),
        new(["Engine.Rendering.RenderSceneFrame", "Engine.Rendering.ForwardFrameInput"],
            ["WithColorShadowPcfRadiusLimit", "ColorShadowPcfRadiusLimit", "RENDER_COLOR_SHADOW_PCF_LIMIT", "color cascade shadow sampling limit"],
            "docs/render-performance.md#color-shadow-sampling-limit",
            "Set a radius from 0 to 4 to limit cascaded shadow samples in Windows Forward color views, including reflections. Null restores authored sampling."),
        new(["Engine.Rendering.ColorShadowReceiver", "Engine.Rendering.Vulkan.ShaderDevelopmentCooker", "Engine.Rendering.ForwardMaterial"],
            ["SelectedCascade", "skeleton-color-shadow-receiver.txt", "MATERIAL_COLOR_SHADOW_RECEIVER", "foliage shadow lookup"],
            "docs/render-performance.md#color-shadow-receiver",
            "Cook the SelectedCascade wrapper and set ForwardMaterial.ShadowPcfRadius to 0 for a single lookup per sampled cascade. Use Legacy to reproduce the original Cook."),
        new(["Engine.Rendering.RenderSceneFrame", "Engine.Rendering.ForwardFrameInput", "Engine.Rendering.Vulkan.ShaderDevelopmentCooker"],
            ["WithDepthPrepass", "CookColorDepthCoverage", "depth prepass", "skeleton-depth-prepass.txt", "SKELETON_DEPTH_PREPASS", "FORWARD_DEPTH_PREPASS_FALLBACK"],
            "docs/render-performance.md#main-view-depth-prepass",
            "New game-skeleton and game-three projects select Off in skeleton-depth-prepass.txt. Select Main to cook coverage and enable the depth prepass. Existing skeletons without the file use Off. Custom hosts can use WithDepthPrepass and cook the coverage fragment for authored cutouts."),
        new(["Engine.Rendering.ForwardMesh", "Engine.Rendering.Vulkan.ForwardRenderer", "Engine.Rendering.Vulkan.GpuProfileMemory"],
            ["PipelineMemoryObservation", "static mesh memory placement", "device local geometry", "vertex index VRAM", "geometry host fallback"],
            "docs/render-performance.md#static-mesh-memory",
            "Call ForwardRenderer.PipelineMemoryObservation and inspect mesh/<id>/vertices, indices and tangents. Properties, Heap and AllocationBytes show actual device-local or host fallback placement for each allocation. Shadow-only copies use shadow-mesh/."),
        new(["Engine.Rendering.RenderDirectionalShadow"], ["RENDER_SHADOW_LIGHT", "RENDER_SHADOW_SIZE", "RENDER_SHADOW_SAMPLING", "RENDER_SHADOW_FILTER"], "examples/moving-forward-shadow/README.md",
            "A named shadow requires a shadow-casting directional light, a supported map size, bias and filter. PcfRadius is 0 or 1 for a single map and 0 to 4 for cascaded maps. Inspect the declaration's limits and correct the candidate rather than disabling validation."),
        new(["Engine.Rendering.RenderDirectionalShadow"], ["RENDER_SHADOW_DIRECTION", "RENDER_SHADOW_PROJECTION", "RENDER_SHADOW_PROJECTION_DIRECTION"], "examples/moving-forward-shadow/README.md",
            "Shadow direction must be normalized and the invertible projection's depth direction must match it. Recompute the light and projection together; retain the previous candidate if validation fails."),
        new(["Engine.Rendering.RenderDirectionalShadow", "Engine.Rendering.RenderAuthoringPlan", "Engine.Rendering.RenderSceneFrame"], ["RENDER_SHADOW_VALUES_MODE", "RENDER_SHADOW_VALUES_LAYOUT", "RENDER_SHADOW_VALUES_BINDINGS"], "examples/moving-forward-shadow/README.md",
            "Ordinary Shadow value updates require the existing mode, layout, direction and consistent bindings. For supported Forward material owners use the explicit Sun transaction; unsupported configurations require a complete validated candidate."),
        new(["Engine.Assets.WindowsTextRasterizer", "Engine.Assets.TextCookOptions"], ["TEXT_STRING", "TEXT_FONT_FAMILY_NOT_FOUND", "TEXT_LINE_LIMIT"], "examples/small-text/README.md",
            "Text must satisfy the input and line limits, and the chosen font family must exist on the Windows host. Check the text and installed family, then measure and cook a valid candidate."),
        new(["Engine.Rendering.MaterialShaderAuthoring", "Engine.Rendering.MaterialProgramBinding"], ["MATERIAL_UNIFORM_TYPE", "MATERIAL_UNIFORM_CAPACITY", "MATERIAL_RESOURCE_UNSUPPORTED", "MATERIAL_TEXTURE_COLOR_SPACE"], "docs/api-authoring.md",
            "The declared material uniform or resource does not match the binding, supported kind, capacity or color space. Compare declarations and typed bindings, correct the candidate, and preserve the accepted material."),
        new(["Engine.Gameplay.SceneGraph"], ["SCENE_NODE_DUPLICATE", "SCENE_NODE_MISSING", "SCENE_PARENT_SINGULAR"], "examples/state-checkpoint/README.md",
            "Scene node IDs must be unique and present; reparenting also requires an invertible parent transform. Inspect the candidate IDs and transform before applying a scene change."),
        new(["Engine.Rendering.ToneMapOperator", "Engine.Rendering.RenderToneMapping", "Engine.Rendering.RenderAuthoringBuilder", "Engine.Rendering.Vulkan.RenderAuthoringComposer", "Engine.Rendering.Vulkan.RenderTargetCompositionBuilder"], ["TONEMAP_OPERATOR_UNSUPPORTED", "TONEMAP_EXPOSURE_RANGE", "TONEMAP_PROFILE_DECLARATION"],
            "examples/tonemap/README.md", "Select Reinhard, ACES filmic or None. None clamps exposed linear color before sRGB encoding; the default remains Reinhard. Exposure must be finite and within the profile's range."),
        new(["Engine.Rendering.RenderCubeCapture", "Engine.Rendering.RenderCubeMaterialInput", "Engine.Rendering.RenderViews"], ["CaptureIfMissing", "scene cube capture with opaque scene sampling", "RENDER_CUBE_UPDATE_REQUIRED", "TARGET_RENDER_CUBE_TRANSPARENT"],
            "examples/render-views/README.md#gpu-cube", "Use RenderViews.ForCube to bind a captured cube to a named GLSL samplerCube. Use Update: false and CaptureIfMissing to capture once per renderer. When the main view uses opaque snapshots, limit cube Layers to opaque geometry."),
        new(["Engine.Rendering.ShaderGlslCompiler", "Engine.Rendering.ShaderCapacity", "Engine.Rendering.ShaderNumericChecks", "Engine.Rendering.ShaderGlslCost", "Engine.Rendering.GlslInputs", "Engine.Rendering.GlslOutputs", "Engine.Rendering.ColorOutputEncoding"], ["FinalOutput", "numeric checks", "NaN", "slow shader", "nonfinite", "SHADER_NUMERIC_CHECKS_SCOPE", "SHADER_NODE_BOUNDS", "node limit", "shader too large", "ShaderCapacity", "raymarch", "loop unrolled", "SHADER_GLSL_COST", "DEVICE_BUDGET_INPUT", "SHADER_GLSL_SYNTAX", "SHADER_GLSL_SYMBOL", "SHADER_GLSL_TYPE", "SHADER_GLSL_UNSUPPORTED", "SHADER_GLSL_LOOP_BOUND", "SHADER_GLSL_LOOP_FOLD", "SHADER_GLSL_LOOP_UNROLLED", "SHADER_GLSL_SAMPLE_LOD0", "GLSL_POST_DOUBLE_SRGB", "COLOR_OUTPUT_DISPLAY_MUST_BE_FINAL", "COLOR_OUTPUT_DISPLAY_MATERIAL_UNSUPPORTED", "COLOR_OUTPUT_DISPLAY_EXTENT_UNSUPPORTED", "COLOR_OUTPUT_DISPLAY_TARGET_UNSUPPORTED"],
            "examples/glsl-shader/README.md", "GLSL subset diagnostics carry module and location. The skeleton MaterialModule and PostModule use new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput). To locate intermediate NaN, use new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.PerNode). DisplaySrgb marks final already-encoded Color. Material stays linear. SceneLinear remains the default."),
        new(["Engine.Rendering.ShaderGlslCompiler", "Engine.Rendering.GlslInputs"], ["uint", "floatBitsToUint", "floatBitsToInt", "intBitsToFloat", "uintBitsToFloat", "TARGET_WEBGPU_GLSL_TYPED_NUMERIC_UNSUPPORTED"],
            "examples/glsl-shader/README.md", "Use 32-bit GLSL integers and bit operations in typed nodes for Windows Vulkan. Convert the existing float host inputs in GLSL."),
        new(["Engine.Rendering.ShaderGlslCompiler", "Engine.Rendering.ShaderGlslCost"], ["while", "do while", "dynamic for", "RuntimeLoopIterationLimit", "engineLoopLimitReached", "SHADER_GLSL_LOOP_RUNTIME", "TARGET_WEBGPU_GLSL_RUNTIME_LOOP_UNVERIFIED"],
            "examples/glsl-shader/README.md", "Author bounded runtime GLSL control flow on Windows Vulkan. Use engineLoopLimitReached to visualize iterations cut short by the cap."),
        new(["Engine.Rendering.ShaderGlslCompiler"], ["struct", "array", "BindArray", "BindMatrix", "mat4", "inverse", "SHADER_GLSL_INDEX_BOUND", "SHADER_GLSL_ARRAY_BOUND", "SHADER_GLSL_STRUCT_FIELD"],
            "examples/glsl-shader/README.md", "Declare fixed arrays and value structs in GLSL. Bind array elements and matrix columns using owned graph values. Fixed out-of-range indices reject; dynamic ones clamp."),
        new(["Engine.Rendering.ShaderGlslCompiler", "Engine.Rendering.GlslInputs", "Engine.Rendering.GlslVertexOutputs", "Engine.Rendering.Vulkan.PipelineDevelopmentSession"], ["SHADER_GLSL_VERTEX_DISPLACEMENT_BOUND", "SHADER_GLSL_VERTEX_POSITION_FORM", "SHADER_GLSL_VERTEX_CLIP_BOUND", "SHADER_GLSL_VARYING_MISMATCH"],
            "examples/glsl-vertex-water/README.md", "CompileVertex declares a local displacement bound. Link smooth varyings in CompileMaterial and swap the complete Forward material through the development session."),
        new(["Engine.Rendering.ShaderExpressionCompiler","Engine.Rendering.ShaderAuthoringInspection"], ["SHADER_NATIVE_EXPRESSION", "SHADER_NATIVE_DECLARATION", "SHADER_NATIVE_BOUNDS", "SHADER_EXPRESSION_SYNTAX", "SHADER_EXPRESSION_SYMBOL", "SHADER_EXPRESSION_TYPE"],
            "examples/shader-expression/README.md", "Candidate: split supported calculations into typed graph nodes or use ShaderExpressionCompiler; ShaderAuthoringInspection.InspectNative reports existing native costs and limits. Discard a failed candidate; unsupported operations and limits remain unchanged."),
        new(["Engine.Rendering.ShaderBuildResult"], ["GAME_BUILD_API_HINT"], "examples/shader-expression/README.md",
            "Compiler member candidates come from the SDK API index; confirm the receiver and required semantics. ShaderBuildResult.GeneratedSource is generated text; Success and Diagnostics report generation, not compiler, Reflection or GPU success."),
        new(["Engine.Rendering.Vulkan.RenderAuthoringJob","Engine.Rendering.Vulkan.RenderAuthoringComposer"], ["GAME_EXPORTER_DEPENDENCY_HINT"], "docs/fast-edit-and-delivery.md",
            "The standard exporter compiles SurfaceRecipe.cs and SceneDemo.cs. Candidate: use compatible game-owned plan/scene authoring with cook-game.ps1 -AuthoringDirectory, then build-game.ps1 -CookedDirectory; the host must consume that generation."),
        new(["Engine.Rendering.MaterialShaderAuthoring","Engine.Rendering.MaterialProgramBinding"], ["MATERIAL_FIELD_BINDING"], "docs/api-authoring.md",
            "Candidate: compare MaterialShaderAuthoring.FieldResources(program) with MaterialProgramBinding.Fields and bind every declared field by its exact name. Preserve the accepted material when validation fails."),
        new(["Engine.Rendering.RenderMaterialFieldBinding"], ["MATERIAL_FIELD_EXTENT","MATERIAL_FIELD_LAYERED_ROWS"], "docs/api-authoring.md",
            "Material fields are 1..512 per axis; a taller field uses LayerRows 2..4 slices of at most 512 with total Height at most 1024. The message names the field and the requested extent; reduce the resolution, the limit is fixed."),
        new(["Engine.Rendering.Vulkan.ColorPipelineBuilder","Engine.Rendering.Vulkan.AuthorShaderComposition","Engine.Rendering.Vulkan.SkeletonPostPass","Engine.Rendering.GlslInputs"], ["COLOR_PLAN_UNIFORMS","COLOR_PLAN_UNIFORM_VALUE"], "docs/api-authoring.md",
            "Each declared pass uniform needs one finite initial value of its component count; the message lists missing and unexpected names. In the game-skeleton final post, the host supplies glslTime and glslResolution; Bind other uniforms with the same GLSL name and type, give initial values in SkeletonPostPass.Uniforms and update them each frame with SceneDraw.SetPostShaderValue (Three.js ShaderPass.uniforms). For computed images, use a ColorPipelineBuilder.Compute pass set with SceneDraw.SetShaderValue and sample its target."),
        new(["Engine.Assets.GameAssetCollection", "Engine.Assets.GltfSceneAsset", "Engine.Rendering.ForwardEnvironment",
            "Engine.Rendering.ForwardEnvironmentBackground", "Engine.Rendering.Vulkan.RenderShaderBuilder"],
            ["hot reload texture", "asset reload", "environment skeleton", "GAME_DEV_ASSET_INPUT_CHANGED", "GAME_DEV_ASSET_MIXED_TIER3",
             "GAME_DEV_RENDER_PROFILE_TIER3", "GAME_ASSET_MISSING", "GlslMaterialWithSceneEnvironment"],
            "examples/skeleton-asset-reload/README.md",
            "Put PNG/JPEG, glTF/GLB and HDR in assets/. In GameRules.Describe use draw.Assets.Image, draw.Gltf, draw.Assets.Hdr and draw.Environment. Set hdr-forward in skeleton-render-profile.txt for HDR without author modules. Asset-only updates use the same process."),
        new(["Engine.Rendering.RenderSceneBuilder"], ["SCENE_BUILDER_CAPACITY"], "docs/api-authoring.md",
            "The compatible scene registration count reached its current limit. Candidate: register one mesh and material, then use AddInstance for each object; or explicitly construct RenderSceneBuilder(new RenderBudgetPolicy(...)) and a compatible DeviceBudget pipeline after checking actual device and input budgets. Keep the previous scene on rejection. In a game-skeleton, implement ISkeletonRenderBudget in PostModule (examples/skeleton-render-budget)."),
        new(["Engine.Rendering.ForwardMesh","Engine.Rendering.RenderSceneBuilder"], ["MESH_SHAPE"], "docs/api-authoring.md",
            "Supply an id and indexed triangles. Split meshes above the fixed 65,536 vertex or 196,608 index limit, or use scene and DeviceBudget pipeline budgets. Scene documents pack eight values per vertex. In a game-skeleton, implement ISkeletonRenderBudget in PostModule (examples/skeleton-render-budget)."),
        new(["Engine.Rendering.ForwardMaterial","Engine.Rendering.RenderBudgetPolicy","Engine.Rendering.Vulkan.ForwardRenderer"], ["MATERIAL_PROGRAM_TEXTURE_BUDGET"], "docs/api-authoring.md",
            "Material texture uploads are counted per material. Reduce texture bytes or use sufficient scene and DeviceBudget pipeline input budgets. The fixed limit is 64 MiB. In a game-skeleton, implement ISkeletonRenderBudget in PostModule (examples/skeleton-render-budget)."),
        new(["Engine.Rendering.ForwardRasterState", "Engine.Rendering.ShaderGraphBuilder", "Engine.Rendering.RenderPipelineSettings"],
            ["MATERIAL_ALPHA_TO_COVERAGE_BLEND", "MATERIAL_ALPHA_TO_COVERAGE_PROGRAM", "MATERIAL_ALPHA_TO_COVERAGE_SURFACE", "MATERIAL_ALPHA_TO_COVERAGE_MSAA", "MATERIAL_ALPHA_TO_COVERAGE_REFLECTION"],
            "examples/forward-msaa/README.md",
            "For Three.js Material.alphaToCoverage, use Opaque blend, set RasterState.AlphaToCoverage and build the shader with BuildAlphaToCoverageSurface. Select MSAA on the main Forward view. The 1x offscreen views and shadows use alphaTest 0.5."),
        new(["Engine.Rendering.RenderPipelineSettings", "Engine.Rendering.RenderViews"],
            ["TARGET_RENDER_VIEWPORT_MSAA", "TARGET_RENDER_VIEW_DEVICE_FORMAT", "FORWARD_MSAA_DEVICE_SAMPLE_COUNT",
             "THREE_TARGET_SAMPLES", "TARGET_RENDER_VIEW_DEPTH_RESOLVE", "TARGET_RENDER_VIEW_MSAA_VERSION"],
            "examples/forward-msaa/README.md",
            "Use RenderPipelineSettings.Msaa for the main window. In Engine.Three select samples = 2, 4 or 8 on each WebGLRenderTarget drawn with render(scene, camera). Intermediate views resolve color and depthTexture independently on Vulkan 1.2. Output viewports share the main attachments."),
        new(["Engine.Rendering.ForwardScene","Engine.Rendering.RenderSceneBuilder"], ["SCENE_BOUNDS"], "docs/api-authoring.md",
            "Supply at least one mesh, material and instance. Fixed limits are 128 meshes, 128 materials and 4096 instances. Reduce counts or configure compatible scene and pipeline budgets. In a game-skeleton, implement ISkeletonRenderBudget in PostModule (examples/skeleton-render-budget)."),
        new(["Engine.Rendering.ForwardFrameInput","Engine.Rendering.RenderSceneBuilder","Engine.Rendering.UiCanvas"], ["FRAME_PROFILE"], "docs/api-authoring.md",
            "Select Desktop or MobilePreview. Reduce color UI to 512 quads for fixed-capacity rendering or use compatible scene and pipeline budgets. In a game-skeleton, implement ISkeletonRenderBudget in PostModule (examples/skeleton-render-budget)."),
        new(["Engine.Rendering.Live.ISkeletonRenderBudget","Engine.Rendering.RenderBudgetPipelineDiagnostics","Engine.Rendering.RenderBudgetPolicy"], ["SCENE_DEVICE_BUDGET_PIPELINE_REQUIRED","MATERIAL_DEVICE_BUDGET_PIPELINE_REQUIRED","UI_DEVICE_BUDGET_PIPELINE_REQUIRED","SKELETON_RENDER_BUDGET_MODULE","SKELETON_RENDER_BUDGET_REQUIRED","GAME_FIRST_FRAME_REJECTED","GAME_FIRST_FRAME_ARGUMENT","SKELETON_FIRST_FRAME_GPU_RETAINED"], "examples/skeleton-render-budget/README.md",
            "A budgeted scene, material or UI needs a DeviceBudget pipeline with the same policy. In a game-skeleton, implement ISkeletonRenderBudget in AuthorShaders/PostModule.cs.txt: one policy sets SceneDraw.Builder, the author pipeline and SceneDraw.RenderBudget. check-game runs the first frame through these checks; add -Gpu for the renderer part."),
        new(["Engine.Rendering.RenderTargetSupport"], ["TARGET_COMMON_LAYER_BACKEND_UNIMPLEMENTED"], "docs/api-authoring.md",
            "The selected common Layer is not implemented by that backend adapter. Keep the existing Windows Deferred Layer entry until the common adapter is implemented; do not silently replace an unsupported target."),
        new(["Engine.Rendering.RenderBudgetPolicy","Engine.Rendering.Vulkan.RenderBudgetSupport","Engine.Rendering.Vulkan.RenderPipelineArchive"],
            ["DEVICE_BUDGET_INPUT","DEVICE_BUDGET_MEMORY","DEV_PIPELINE_BUDGET_REQUIRED","WEBGPU_DEVICE_BUDGET_UNSUPPORTED"],
            "examples/device-budget/README.md", "明示DeviceBudgetで128資源超を実行・DPV7保存・別process復元する。旧constは互換presetの値を維持。実deviceとnative所有量はRenderBudgetSupport.Queryで取得。WebGPU未対応。"),
        new(["Engine.Rendering.Vulkan.WaterSurfaceAuthoring","Engine.Rendering.Vulkan.WaterSceneReflectionAuthoring"],
            ["WATER_BACKGROUND_EXCLUSION_REQUIRED","WATER_REFLECTION_SAME_VIEW_LAYER_REQUIRED"], "examples/coastal-water/README.md",
            "The water donor must exclude water and a same-view reflection donor must use the declared same-view layer. Correct the donor declaration and rebuild the candidate; retain the accepted graph."),
        new(["Engine.Rendering.Vulkan.WaterFoamAuthoring", "Engine.Rendering.Vulkan.WaterCoastComposition", "Engine.Rendering.Vulkan.WaterCoastOptions", "Engine.Rendering.Vulkan.WaterFoamDetailAuthoring", "Engine.Rendering.Vulkan.WaterFilmAuthoring", "Engine.Rendering.Vulkan.CoastalGeometryComposition", "Engine.Rendering.Vulkan.CoastalWaterPreset"],
            ["WATER_FOAM_OPTIONS", "WATER_COAST_FLOW_SOURCE_REQUIRED", "WATER_COAST_FLOW_NOT_EXPORTED", "WATER_FOAM_DETAIL_INPUT", "COASTAL_CONTACT_RECIPE_REQUIRED"], "examples/coastal-shoreline/README.md",
            "BuildCoast is declared on WaterFoamAuthoring; SampleContact reads the geometry recipe at corresponding source UV and world position. Share its contact, flow and wetness with water and sand. Preserve the accepted graph on rejection."),
        new(["Engine.Rendering.Vulkan.OceanFftAuthoring"], ["OCEAN_FFT_RESOLUTION"], "examples/coastal-water/README.md",
            "The FFT resolution must use a supported power-of-two size. Check OceanFftSettings and build a new candidate."),
        new(["Engine.Rendering.Vulkan.RenderWindowPresentationOptions"], ["GPU_PRESENT_MODE_UNSUPPORTED","GPU_PRESENT_MODE_INVALID"], "docs/gpu2-local-window.md",
            "The requested present mode is not supported by this surface/device or is not a valid enum. Choose an explicitly supported FIFO, Mailbox or Immediate mode; no silent fallback is made."),
        new(["Engine.Platform.Windows.WindowFramePacer"], ["GAME_PRESENT_ARGUMENT","GAME_FPS_CAP_ARGUMENT","GAME_WINDOW_ARGUMENT","FRAME_PACER_WINDOW","FRAME_PACER_RATE","FRAME_PACER_REFRESH_UNAVAILABLE","FRAME_PACER_TIMER_FALLBACK","FRAME_PACER_TIMER_CREATE","FRAME_PACER_TIMER_SET","FRAME_PACER_TIMER_WAIT"], "docs/gpu2-local-window.md",
            "Choose a supported present mode and representable cap. Display refresh falls back to 60 Hz with a diagnostic, and an unavailable high-resolution timer falls back to an ordinary waitable timer with a diagnostic."),
        new(["Engine.Rendering.Vulkan.RenderWindowPresentationOptions"], ["GPU_FRAMES_FUSED_DEFERRED_REQUIRED","GPU_FRAMES_PROFILE_UNSUPPORTED","GPU_FRAMES_LEGACY_UNSUPPORTED","SCOPED_HISTORY_FORWARD_GPU1_REQUIRED"], "docs/gpu2-local-window.md",
            "GPU2 requires a supported presenter/profile; scoped Forward History needs GPU1. Select a documented supported configuration and recreate the candidate."),
        new(["Engine.Rendering.Vulkan.ShaderDevelopmentCooker"], ["GAME_COOK_REUSE_MISS","GAME_COOK_REUSE_KEY","GAME_COOK_REUSED"], "docs/fast-edit-and-delivery.md",
            "A Cook reuse miss means the previous generation, input, SDK, tool or device did not match; a safe new Cook runs. The key diagnostic reports component hashes; GAME_COOK_REUSED confirms a validated reuse."),
        new(["Engine.Rendering.Vulkan.ShaderDevelopmentCooker","Engine.Rendering.Vulkan.ShaderCookCacheBudget"], ["GAME_SHADER_CACHE_EXPLICIT_BUDGET","AUTHORING_CACHE_BUDGET_POLICY","AUTHORING_PERSISTENT_CACHE_FILE_LIMIT"], "docs/fast-edit-and-delivery.md",
            "An oversize file is cooked but not cached; the existing once-per-process warning appears in RenderAuthoringBuildResult.Diagnostics and reports the file, actual size and selected budget. Direct cooker calls use stderr. Without an explicit budget, legacy products use 1 MiB and DeviceBudget products use their input budget capped at 32 MiB and the entry limit. Candidate: explicitly choose -ShaderCacheFileBytes only if the game accepts that budget and existing total limits; an explicit C# ShaderCookCacheBudget takes precedence. Invalid combinations are rejected."),
        new(["Engine.Rendering.Vulkan.ShaderDevelopmentCooker"], ["GAME_SHADER_ITERATION_NOT_RELEASABLE","GAME_SHADER_ITERATION_ACTIVE"], "docs/fast-edit-and-delivery.md",
            "Iteration Shader products are local trials, not release products. Rebuild and Cook without ShaderIteration before NativeAOT, full verification or packaging."),
        new(["Engine.Rendering.RetainedInstanceSet", "Engine.Rendering.RetainedInstanceBounds", "Engine.Rendering.RenderSceneBuilder"],
            ["RETAINED_INSTANCE_BOUNDS", "RETAINED_INSTANCE_REFERENCE", "RETAINED_INSTANCE_MATERIAL"], "examples/retained-instances/README.md",
            "Declare static instance sets per cluster and LOD. Keep the immutable snapshot while its payload stays fixed and submit a new one to change it."),
        new(["Engine.Rendering.RenderSceneBuilder", "Engine.Rendering.RenderSceneFrame"],
            ["retained-scene", "scene-dependencies", "SCENE_BUILDER_REVISION_CONFLICT"], "docs/retained-scene.md#dependencies",
            "Use SetupScene to register, UpdateScene to edit, and BuildRetainedFrame to borrow a validated immutable scene. See the dependencies table for instance, material, mesh, view and Live changes."),
        new(["Engine.Rendering.Vulkan.GpuProfileFramePreparation", "Engine.Rendering.Vulkan.GpuProducerFrameProfile"],
            ["ENGINE_GPU_PROFILE_FRAME_PREPARATION"], "docs/render-performance.md",
            "GPU1 frame preparation timings, unchanged scene inputs, selection and binding reuse. Inspect framePreparation in the producer profile."),
        new(["Engine.Rendering.RenderSceneBuilder"], ["ENGINE_GPU_PROFILE_FULL_VALIDATION"], "docs/render-diagnostics.md#engine_gpu_profile_full_validation",
            "Repository test oracle for comparing retained edits and preparation receipts against full validation."),
        new(["Engine.Rendering.Vulkan.AuthorShaderComposition"], ["GAME_SHADER_AUTHOR_PACKAGE","PIPELINE_NONFINITE_RESULT","GAME_SHADER_AUTHOR_NONFINITE","GAME_SHADER_AUTHOR_COOK_FAILED","AUTHOR_SHADER_PROFILE","AUTHOR_SHADER_OUTPUT_EXISTS"], "docs/fast-edit-and-delivery.md",
            "Rebuild the author modules, verify the package identity and first-frame finite output, and regenerate old hosts with the current SDK. For non-finite GLSL output, use new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.PerNode) in the MaterialModule or PostModule to locate intermediate NaN."),
        new(["Engine.Gameplay.GameHost"], ["GAME_DEV_REBUILD_REQUIRED","GAME_DEV_PROFILE","GAME_DEV_HOST_UNSUPPORTED","GAME_DEV_LIVE_OWNED_SCENE","GAME_DEV_RENDER_PLAN_FORMAT","GAME_SHADER_RELEASE_COOK_REQUIRED","SHADER_DEV_MODULE_PAIR_REQUIRED","SHADER_DEV_HOST_UNSUPPORTED","SHADER_DEV_RENDER_RESOLUTION_REQUIRES_RESTART","SHADER_DEV_UNAVAILABLE","SHADER_DEV_KIND","SHADER_DEV_MULTIPLE_SHADER_CHANGES"], "docs/fast-edit-and-delivery.md",
            "The dev host supports browser-surface and a narrow set of live changes. Unsupported code or live-owned camera/LOD changes require a game rebuild and restart; custom hosts need an adapter."),
        new(["Engine.Rendering.Vulkan.ShaderDevelopmentCooker"], ["GAME_COOK_MODE","GAME_COOK_OUTPUT_EXISTS","SHADER_OUTPUT_EXISTS"], "docs/fast-edit-and-delivery.md",
            "Choose one Cook input mode and a new output generation. Never overwrite the accepted Cook; keep it on failure."),
        new(["Engine.Gameplay.GameFormat"], ["DISTRIBUTION_RECEIPT_REQUIRED","DISTRIBUTION_RECEIPT_INVALID","DISTRIBUTION_RECEIPT_PRODUCT","DISTRIBUTION_STAGE","DISTRIBUTION_FULL_CHECK_REQUIRED","DISTRIBUTION_FULL_CHECK_REUSED","DISTRIBUTION_FULL_CHECK_NOT_REUSED","DISTRIBUTION_FULL_CHECK_FAILED","DISTRIBUTION_PACKAGE_CHECK_FAILED","DISTRIBUTION_ARCHIVE_MISSING","DISTRIBUTION_OUTPUT_EXISTS","DISTRIBUTION_PRODUCT_REQUIRED","DISTRIBUTION_PRODUCT_LINK","DISTRIBUTION_PRODUCT_PATH","DISTRIBUTION_DECLARATION","DISTRIBUTION_STATS_ARGUMENT","DISTRIBUTION_STATS_INCOMPLETE","DISTRIBUTION_STARTUP_TIMEOUT","DISTRIBUTION_RUN_TIMEOUT","DISTRIBUTION_RUN_FAILED","DISTRIBUTION_LOG_FAILURE","DISTRIBUTION_RESOURCE_CHECK","DISTRIBUTION_CAPTURE_FAILED","DISTRIBUTION_STATS_FAILED","DISTRIBUTION_HOOK_FAILED","DISTRIBUTION_INPUT_FAILED","DISTRIBUTION_ARCHIVE_MISMATCH","DISTRIBUTION_BUILD_FAILED","DISTRIBUTION_DOTNET_INVALID"], "docs/distribution-checklist.md",
            "Standard release validates declared views, short statistics, Forward owner release, logs and archive; inspect the exact failed check. For DISTRIBUTION_DOTNET_INVALID pass a working .NET SDK 10.0.403 host to -Dotnet. Existing game-owned adapters remain supported. Daily receipts do not qualify."),
        new(["Engine.Rendering.RenderPipelineSettings"], ["PIPELINE_SETTINGS","PIPELINE_SETTINGS_RANGE","PIPELINE_SETTINGS_NONFINITE"], "docs/render-performance.md",
            "Pipeline settings must be finite and within the declared supported range. Inspect the relevant setting and validate a new candidate before replacing the renderer."),
        new(["Engine.Physics.PhysicsPreview","Engine.Physics.PhysicsPreviewResult","Engine.Physics.PhysicsPreviewBody"], [],
            "examples/physics-preview/README.md", "Run the production Step on a saved clone before assembling the game. Per-body phase observations, first failure tick/code/message, and last accepted snapshot; original World retained."),
        new(["Engine.Physics.RigidDynamicsWorld"], ["JOINT_CCD_CONTACT_COUNT","DYNAMICS_BOUNDS","RIGID_BOUNDS"],
            "docs/physics-adjustment-guide.md", "Keep tick/substep, contact count/body ids, actual values and active profile. Review mass ratio, damping, friction, restitution and shape/profile support; never raise limits."),
        new(["Engine.Rendering.RenderPipelineSettings","Engine.Rendering.RenderExtentLimits","Engine.Rendering.PipelineFrameCapture","Engine.Rendering.Vulkan.ForwardRenderer"],
            ["PIPELINE_EXTENT","PIPELINE_CAPTURE_REQUIRED","PIPELINE_ARGUMENTS","GPU_PRESENT_EXTENT"], "docs/getting-started.md#capture-extents-and-return-values",
            "QueryExtentLimits on the actual device/profile. CreateDefault + Capture; CreatePipeline + CapturePipeline. Offscreen axes 16..512; default 256x256, GPU presentation fixed 1920x1080."),
        new(["Engine.Platform.Windows.GameWindow"], ["GAME_SCRIPT_INSPECT_REQUIRED","GAME_SCRIPT_WINDOW_TIMEOUT","GAME_SCRIPT_INCOMPLETE"],
            "docs/window-input.md", "Real-window semantic key/pointer events with timestamps; register InspectState for owner-thread state after the final input plus the requested pump frames."),
        new(["Engine.Gameplay.GameSmokeSession","Engine.Platform.Windows.GameWindow","Engine.Gameplay.InputActionBinding"],
            ["GAME_RUN_TIMEOUT","GAME_RUN_SURFACE_LOST","GAME_RUN_PRODUCT_STALE","GAME_RUN_CHILD_FAILED","GAME_RUN_LAUNCHER","GAME_SMOKE_KEYS","GAME_SMOKE_RECEIPT_DIRECTORY"], "docs/getting-started.md#smoke-keys-and-failures",
            "Smoke keys a..z, 0..9, space/enter/escape/left/up/right/down; GameWindow adds shift/control/alt/tab. Match InputActionBinding.Control; key-* and f1..f24 unsupported by smoke."),
        new(["Engine.Physics.RigidGeometry","Engine.Physics.RigidDynamicsWorld","Engine.Gameplay.Scene.PrimitivePhysics"],
            ["SHAPE_DIMENSIONS","RIGID_ANGULAR_SPEED","BODY_STATE_WORLD_PROFILE_UNSUPPORTED"], "docs/getting-started.md#shape-creation-preflight-order",
            "ValidatePrimitiveDimensions before shape/mesh; ValidateBodyDimensions before Primitive CreateBody; ValidateBody after body creation; ValidateConfiguration before World adoption."),
        new(["Engine.Assets.TextCookOptions","Engine.Assets.WindowsTextRasterizer","Engine.Assets.TextFitAdvice","Engine.Gameplay.Scene.UiDocument"],
            ["TEXT_OPTIONS","TEXT_LAYOUT_OVERFLOW"], "docs/text-input-preflight.md",
            "Canvas at most 1024x1024. Validate, Measure, explicit FitWithCanvasAdvice, then Cook. On minimum-font failure inspect RequiredCanvasWidth/Height; adopt SuggestedCanvasOptions only after viewport checks. Example: examples/small-text/README.md. UiDocument uses AddImage/AddButton and Layout, with text as a texture."),
        new(["Engine.Rendering.UiCanvas","Engine.Rendering.UiLayer","Engine.Gameplay.Scene.UiDocument"], ["UI_CANVAS_CAPACITY"], "docs/text-input-preflight.md",
            "UiCanvas allows 512 quads and 32 distinct textures with fixed capacity. Reduce quads, reuse identical text textures, or use the renderer's RenderBudgetPolicy."),
        new(["Engine.Gameplay.InputActionMap","Engine.Gameplay.InputActionState"],
            ["ACTION_BINDINGS_LIMIT","ACTION_BINDING_INVALID"], "docs/text-input-preflight.md",
            "ValidateBindingCount before construction; MaximumBindings=256; BindingCount/RemainingBindingCapacity inspect capacity. Active is the held state. TakeSnapshot clears edges, retains held values."),
        new(["Engine.Gameplay.GameSession","Engine.Gameplay.GameHost","Engine.Gameplay.GameFormat"], [],
            "examples/state-checkpoint/README.md", "One accepted state: Step -> display -> Inspect -> Save/Load. Save phase and previous input; reject invalid Load candidates without replacing state."),
        new(["Engine.Rendering.ForwardFrameCapture"], [], "examples/offscreen-capture/README.md",
            "Capture the same accepted game state without constructing GameWindow or InputActionMap.")
    ];
    internal static void Write(string sdk, string profiles)
    {
        var entries = new List<Entry>();
        using var document = JsonDocument.Parse(File.ReadAllBytes(profiles));
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var profile in document.RootElement.EnumerateArray())
            foreach (string runtime in new[] { "binariesPathCoreClr", "binariesPathNativeAot", "binariesPathWasm" })
                if (profile.TryGetProperty(runtime, out var directory))
                    foreach (var assembly in profile.GetProperty("publicAssemblies").EnumerateArray())
                        paths.Add(directory.GetString() + "/" + assembly.GetString() + ".dll");
        // Development metadata is indexed separately; it is never a game profile reference.
        foreach (string dev in new[]{"tools/shader-dev/Engine.Rendering.Live.dll","tools/shader-dev/Engine.Rendering.Vulkan.dll"})
            if (File.Exists(Path.Combine(sdk,dev))) paths.Add(dev);
        foreach (string path in paths) Read(Path.Combine(sdk, path), path, entries);
        string templateRoot = Path.Combine(sdk, "templates");
        string[] templatePaths = Directory.Exists(templateRoot) ? Directory.GetFiles(templateRoot, "*", SearchOption.AllDirectories)
            .Select(p=>Path.GetRelativePath(sdk,p).Replace('\\','/')).Order(StringComparer.Ordinal).ToArray() : [];
        string output = Path.Combine(sdk, "docs"); Directory.CreateDirectory(output);
        using (var stream = File.Create(Path.Combine(output, "api-index.json")))
        using (var json = new Utf8JsonWriter(stream, new() { Indented = true }))
        {
            json.WriteStartObject(); json.WriteNumber("schemaVersion", 1);
            json.WriteString("scope", "Declared public metadata; inherited members are on their declaring type. Empty summary means undocumented.");
            json.WriteStartArray("entries");
            foreach (var e in entries)
            {
                json.WriteStartObject();
                json.WriteString("assembly", e.Assembly); json.WriteString("namespace", e.Namespace); json.WriteString("type", e.Type);
                json.WriteString("category", Category(e.Type)); json.WriteString("kind", e.Kind); json.WriteString("signature", e.Signature);
                json.WriteString("docId", e.DocId); json.WriteString("summary", e.Summary); json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartArray("guides");
            foreach(var guide in Guides)
            {
                json.WriteStartObject(); json.WriteStartArray("types"); foreach(var type in guide.Types)json.WriteStringValue(type); json.WriteEndArray();
                json.WriteStartArray("codes"); foreach(var code in guide.Codes)json.WriteStringValue(code); json.WriteEndArray();
                json.WriteString("example",guide.Example); json.WriteString("note",guide.Note); json.WriteEndObject();
            }
            json.WriteEndArray(); json.WriteStartArray("templatePaths"); foreach(var path in templatePaths)json.WriteStringValue(path); json.WriteEndArray();
            json.WriteEndObject();
        }
        WriteSearchIndex(output, entries, templatePaths);
        var md = new StringBuilder("# Public API index\n\n[Start here](getting-started.md). Search a type, member or diagnostic code. Exact assembly paths identify runtime variants; profiles.json maps templates to these assemblies. Inherited members are listed on their declaring type. Empty summaries mean no XML comment exists.\n");
        md.AppendLine("\n## Authoring examples and diagnostics\n\n- [Same Step → display / Inspect / Save / Load](../examples/state-checkpoint/README.md)\n- Existing templates: scene-spawn-wave (Spawn / Wave), scene-physics2d and physics-walk (Character), scene-camera (Camera). Exact profiles: [profiles.json](profiles.json).\n- [Capture extents, factory and PipelineFrameCapture members](getting-started.md#capture-extents-and-return-values)\n- [Smoke key list, InputActionBinding mapping and window-free capture](getting-started.md#smoke-keys-and-failures)\n- [Text / input diagnostics, physics profile limits, renderer construction and scene ids](getting-started.md). Search Held → InputActionState.Active; there is no Held member.\n");
        foreach (var category in entries.GroupBy(e => Category(e.Type)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            md.Append("\n## ").AppendLine(category.Key);
            foreach (var type in category.GroupBy(e => e.Type).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                md.Append("\n### ").AppendLine(type.Key);
                foreach(var guide in Guides.Where(g=>g.Types.Contains(type.Key)))
                    md.Append("\n").Append(guide.Note).Append(" [Example](../").Append(guide.Example).Append("). Diagnostics: ").AppendLine(string.Join(", ",guide.Codes));
                foreach (var entry in type.DistinctBy(e => (e.Signature, e.Summary)))
                    md.Append("- ").Append('\u0060').Append(entry.Signature.Replace("|", "\\|")).Append('\u0060').Append(" — ").AppendLine(entry.Summary);
            }
        }
        string templateList = "# Exact template paths\n\nThese are actual distributed paths, including .cs.template / .csproj.template names.\n\n" +
            string.Join("\n",templatePaths.Select(p=>"- `"+p+"`")) + "\n";
        md.AppendLine("\n[Exact template paths](template-paths.md)");
        File.WriteAllText(Path.Combine(output, "api-index.md"), md.ToString());
        File.WriteAllText(Path.Combine(output, "template-paths.md"), templateList);
    }
    // The complete v1 index remains authoritative for existing consumers. Search shards
    // are generated from exactly the same entries, preserving every row and type-local order.
    private static void WriteSearchIndex(string output, List<Entry> entries, string[] templatePaths)
    {
        const int count=256;
        static int Shard(string type)=>SHA256.HashData(Encoding.UTF8.GetBytes(type))[0];
        string directory=Path.Combine(output,"api-search");Directory.CreateDirectory(directory);
        var buckets=Enumerable.Range(0,count).Select(_=>new List<Entry>()).ToArray();
        var shards=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var e in entries)
        {
            if(!shards.TryGetValue(e.Type,out int shard)) shards.Add(e.Type,shard=Shard(e.Type));
            buckets[shard].Add(e);
        }
        for(int shard=0;shard<count;shard++)
        {
            using var stream=File.Create(Path.Combine(directory,$"entries-{shard:D3}.json"));
            using var json=new Utf8JsonWriter(stream);json.WriteStartArray();
            foreach(var e in buckets[shard])
            {
                json.WriteStartObject();json.WriteString("assembly",e.Assembly);json.WriteString("namespace",e.Namespace);
                json.WriteString("type",e.Type);json.WriteString("category",Category(e.Type));json.WriteString("kind",e.Kind);
                json.WriteString("signature",e.Signature);json.WriteString("docId",e.DocId);json.WriteString("summary",e.Summary);json.WriteEndObject();
            }
            json.WriteEndArray();
        }
        using var lookupStream=File.Create(Path.Combine(directory,"lookup.json"));
        using var lookup=new Utf8JsonWriter(lookupStream);lookup.WriteStartObject();lookup.WriteNumber("schemaVersion",1);lookup.WriteNumber("shardCount",count);
        lookup.WriteStartArray("types");foreach(string type in entries.Select(e=>e.Type).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {lookup.WriteStartObject();lookup.WriteString("type",type);lookup.WriteString("category",Category(type));lookup.WriteNumber("shard",Shard(type));lookup.WriteEndObject();}lookup.WriteEndArray();
        lookup.WriteStartArray("guides");foreach(var guide in Guides)
        {lookup.WriteStartObject();lookup.WriteStartArray("types");foreach(var type in guide.Types)lookup.WriteStringValue(type);lookup.WriteEndArray();lookup.WriteStartArray("codes");foreach(var code in guide.Codes)lookup.WriteStringValue(code);lookup.WriteEndArray();lookup.WriteString("example",guide.Example);lookup.WriteString("note",guide.Note);lookup.WriteEndObject();}lookup.WriteEndArray();
        lookup.WriteStartArray("templatePaths");foreach(var path in templatePaths)lookup.WriteStringValue(path);lookup.WriteEndArray();lookup.WriteEndObject();
        using var memberStream=File.Create(Path.Combine(directory,"members.json"));
        using var members=new Utf8JsonWriter(memberStream);members.WriteStartArray();
        foreach(var group in entries.GroupBy(e=>e.Type,StringComparer.Ordinal).OrderBy(g=>g.Key,StringComparer.Ordinal))
        {members.WriteStartObject();members.WriteString("type",group.Key);members.WriteStartArray("signatures");foreach(string signature in group.Select(e=>e.Signature).Distinct(StringComparer.Ordinal))members.WriteStringValue(signature);members.WriteEndArray();members.WriteEndObject();}
        members.WriteEndArray();
    }
    private static string Category(string type) =>
        type.Contains("Input", StringComparison.Ordinal) ? "Input" :
        type.Contains("Camera", StringComparison.Ordinal) ? "Camera" :
        type.Contains("Text", StringComparison.Ordinal) || type.Contains(".Ui", StringComparison.Ordinal) ? "UI / Text" :
        type.Contains("Physics", StringComparison.Ordinal) ? "Physics" :
        new[] { "Save", "Inspect", "Snapshot", "Checkpoint" }.Any(v => type.Contains(v, StringComparison.Ordinal)) ? "Save / Inspect" :
        type.Contains("Render", StringComparison.Ordinal) || type.Contains("Capture", StringComparison.Ordinal) ? "Capture / Renderer" : "Scene";
    private static void Read(string file, string relative, List<Entry> entries)
    {
        using var stream = File.OpenRead(file); using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader(); var names = new Names(reader);
        string xmlPath = Path.ChangeExtension(file, ".xml");
        var docs = File.Exists(xmlPath) ? XDocument.Load(xmlPath).Descendants("member").ToDictionary(
            e => (string)e.Attribute("name")!, e => string.Join(" ", (e.Element("summary")?.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), StringComparer.Ordinal) : [];
        bool Visible(TypeDefinitionHandle handle)
        {
            var type = reader.GetTypeDefinition(handle); var access = type.Attributes & TypeAttributes.VisibilityMask;
            return access == TypeAttributes.Public || access == TypeAttributes.NestedPublic && Visible(type.GetDeclaringType());
        }
        foreach (var handle in reader.TypeDefinitions)
        {
            if (!Visible(handle)) continue;
            var type = reader.GetTypeDefinition(handle);
            string full = names.GetTypeFromDefinition(reader, handle, 0);
            var outer = type;
            while (outer.IsNested) outer = reader.GetTypeDefinition(outer.GetDeclaringType());
            string ns = reader.GetString(outer.Namespace);
            void Add(string kind, string signature, string id) => entries.Add(new(relative, ns, full, kind, signature, id, docs.GetValueOrDefault(id, "")));
            string baseName = type.BaseType.IsNil ? "" : names.Entity(type.BaseType);
            Add("type", "public " + ((type.Attributes & TypeAttributes.Interface) != 0 ? "interface " : "type ") + full + (baseName.Length == 0 ? "" : " : " + baseName), "T:" + full);
            foreach (var methodHandle in type.GetMethods())
            {
                var method = reader.GetMethodDefinition(methodHandle);
                if ((method.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Public) continue;
                string name = reader.GetString(method.Name);
                var signature = method.DecodeSignature(names, (object?)null);
                var parameters = method.GetParameters().Select(reader.GetParameter).Where(p => p.SequenceNumber > 0).ToArray();
                string args = string.Join(", ", signature.ParameterTypes.Select((t, i) => t + " " + (i < parameters.Length ? reader.GetString(parameters[i].Name) + ((parameters[i].Attributes & ParameterAttributes.Optional) != 0 ? " = " + DefaultValue(reader, parameters[i].GetDefaultValue()) : "") : "arg" + i)));
                int arity = method.GetGenericParameters().Count;
                string id = "M:" + full + "." + name.Replace('.', '#') + (arity == 0 ? "" : "\u0060\u0060" + arity);
                if (signature.ParameterTypes.Length > 0) id += "(" + string.Join(",", signature.ParameterTypes) + ")";
                if (name is "op_Implicit" or "op_Explicit") id += "~" + signature.ReturnType;
                Add("method", "public " + ((method.Attributes & MethodAttributes.Static) != 0 ? "static " : "") + signature.ReturnType + " " + name + (arity == 0 ? "" : "<" + string.Join(",", method.GetGenericParameters().Select(p => reader.GetString(reader.GetGenericParameter(p).Name))) + ">") + "(" + args + ")", id);
            }
            bool Public(MethodDefinitionHandle h) => !h.IsNil && (reader.GetMethodDefinition(h).Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public;
            foreach (var h in type.GetProperties())
            {
                var property = reader.GetPropertyDefinition(h); var access = property.GetAccessors();
                if (!Public(access.Getter) && !Public(access.Setter)) continue;
                var signature = property.DecodeSignature(names, (object?)null); string name = reader.GetString(property.Name);
                string args = signature.ParameterTypes.Length == 0 ? "" : "(" + string.Join(",", signature.ParameterTypes) + ")";
                Add("property", "public " + signature.ReturnType + " " + name + args + " { " + (Public(access.Getter) ? "get; " : "") + (Public(access.Setter) ? "set; " : "") + "}", "P:" + full + "." + name + args);
            }
            foreach (var h in type.GetFields())
            {
                var field = reader.GetFieldDefinition(h);
                if ((field.Attributes & FieldAttributes.FieldAccessMask) != FieldAttributes.Public) continue;
                string name = reader.GetString(field.Name);
                Add("field", "public " + ((field.Attributes & FieldAttributes.Literal) != 0 ? "const " : (field.Attributes & FieldAttributes.Static) != 0 ? "static " : "") + field.DecodeSignature(names, (object?)null) + " " + name + (field.GetDefaultValue().IsNil ? "" : " = " + DefaultValue(reader, field.GetDefaultValue())), "F:" + full + "." + name);
            }
            foreach (var h in type.GetEvents())
            {
                var e = reader.GetEventDefinition(h); var access = e.GetAccessors();
                if (!Public(access.Adder) && !Public(access.Remover)) continue;
                string name = reader.GetString(e.Name);
                Add("event", "public event " + names.Entity(e.Type) + " " + name, "E:" + full + "." + name);
            }
        }
    }
    private static string DefaultValue(MetadataReader reader, ConstantHandle handle)
    {
        if (handle.IsNil) return "default";
        var constant=reader.GetConstant(handle); var blob=reader.GetBlobReader(constant.Value);
        object? value=blob.ReadConstant(constant.TypeCode);
        return value switch { null => "default", bool b => b ? "true" : "false",
            string s => '"' + JsonEncodedText.Encode(s).ToString() + '"', char c => "'" + c + "'",
            IFormattable v => v.ToString(null, System.Globalization.CultureInfo.InvariantCulture), _ => "default" };
    }
    private sealed class Names(MetadataReader metadata) : ISignatureTypeProvider<string, object?>
    {
        public string Entity(EntityHandle h) => h.Kind switch {
            HandleKind.TypeDefinition => GetTypeFromDefinition(metadata, (TypeDefinitionHandle)h, 0),
            HandleKind.TypeReference => GetTypeFromReference(metadata, (TypeReferenceHandle)h, 0),
            HandleKind.TypeSpecification => GetTypeFromSpecification(metadata, null, (TypeSpecificationHandle)h, 0), _ => h.Kind.ToString() };
        public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte kind)
        {
            var t = r.GetTypeDefinition(h); string n = r.GetString(t.Name);
            return t.IsNested ? GetTypeFromDefinition(r, t.GetDeclaringType(), kind) + "." + n : Prefix(r.GetString(t.Namespace), n);
        }
        public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte kind)
        {
            var t = r.GetTypeReference(h); string n = r.GetString(t.Name);
            return t.ResolutionScope.Kind == HandleKind.TypeReference ? GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, kind) + "." + n : Prefix(r.GetString(t.Namespace), n);
        }
        private static string Prefix(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;
        public string GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte kind) => r.GetTypeSpecification(h).DecodeSignature(this, c);
        public string GetArrayType(string t, ArrayShape s) => t + "[" + string.Join(",", Enumerable.Repeat("0:", s.Rank)) + "]";
        public string GetSZArrayType(string t) => t + "[]";
        public string GetByReferenceType(string t) => t + "@";
        public string GetPointerType(string t) => t + "*";
        public string GetGenericInstantiation(string t, ImmutableArray<string> args) => System.Text.RegularExpressions.Regex.Replace(t, @"\x60\d+", "") + "{" + string.Join(",", args) + "}";
        public string GetGenericMethodParameter(object? c, int index) => "\u0060\u0060" + index;
        public string GetGenericTypeParameter(object? c, int index) => "\u0060" + index;
        public string GetModifiedType(string modifier, string t, bool required) => t;
        public string GetPinnedType(string t) => t;
        public string GetFunctionPointerType(MethodSignature<string> s) => "delegate*(" + string.Join(",", s.ParameterTypes.Append(s.ReturnType)) + ")";
        public string GetPrimitiveType(PrimitiveTypeCode code) => "System." + code;
    }
}
