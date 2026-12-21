using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly List<PipelineCheck> Checks=[];
    private static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void Check(string name,bool passed,string detail){Checks.Add(new(name,passed,detail));if(!passed)throw new RenderContractException("VERIFY_"+name);}
    private static void Reject(string name,Action action){try{action();}catch(RenderContractException e){Check(name,true,e.Code);return;}throw new RenderContractException("VERIFY_REJECTION_"+name);}
    private static int Main(string[] args)
    {
        if (args is ["render-views", var viewShaders, var viewOutput]) return RenderViewsRun(viewShaders, viewOutput);
        if (args is ["retained-shadow-contract"]) return CoastalFocusedRun(RetainedShadowContractChecks);
        if (args is ["render-view-instance-streams", var streamShaders, var streamOutput, var streamCook])
            return RenderViewInstanceStreamsRun(streamShaders, streamOutput, streamCook);
        if (args is ["taa-views-shadow", var taaShaders, var taaOutput]) return TaaViewsShadowRun(taaShaders, taaOutput);
        if (args is ["forward-post-shadow-parity", var shadowShaders, var shadowOutput])
            return ForwardPostShadowParityRun(shadowShaders, shadowOutput);
        if (args is ["forward-post-shadow-parity", var streamCascadeShaders, var streamCascadeOutput, "--stream-cascades"])
            return ForwardPostShadowParityRun(streamCascadeShaders, streamCascadeOutput, streamCascades: true);
        if (args is ["taa-history", var historyShaders, var historyOutput]) return TaaHistoryRun(historyShaders, historyOutput);
        if (args is ["taa-history", var appearanceShaders, var appearanceOutput, "--appearance-only"])
            return TaaHistoryRun(appearanceShaders, appearanceOutput, appearanceOnly: true);
        if (args is ["render-view-samplers", var viewSampleShaders, var viewSampleOutput, var viewSampleCook])
            return RenderViewSamplersRun(viewSampleShaders, viewSampleOutput, viewSampleCook);
        if (args is ["render-view-room", var viewRoomShaders, var viewRoomOutput]) return RenderViewRoomRun(viewRoomShaders, viewRoomOutput);
        if (args is ["render-view-timing", var viewTimingShaders, var viewTimingOutput]) return RenderViewRoomRun(viewTimingShaders, viewTimingOutput, timing: true);
        if (args is ["render-planar-reflectors", var reflectorShaders, var reflectorOutput, var reflectorCook])
            return RenderPlanarReflectorsRun(reflectorShaders, reflectorOutput, reflectorCook);
        if (args is ["render-planar-timing", var mirrorTimingShaders, var mirrorTimingOutput, var mirrorTimingCook, var first])
            return RenderPlanarReflectorsRun(mirrorTimingShaders, mirrorTimingOutput, mirrorTimingCook, first);
        if (args is ["render-cube-views", var cubeShaders, var cubeOutput, var cubeCook])
            return RenderCubeViewsRun(cubeShaders, cubeOutput, cubeCook);
        if (args is ["render-cube-timing", var cubeTimingShaders, var cubeTimingOutput, var cubeTimingCook, var firstCube])
            return RenderCubeViewsRun(cubeTimingShaders, cubeTimingOutput, cubeTimingCook, firstCube);
        if (args is ["render-output-views", var outputShaders, var outputCapture])
            return RenderOutputViewsRun(outputShaders, outputCapture);
        if(args.Length==4&&args[0]=="glsl-runtime-host-probe")return GlslRuntimeHostRun(args[1..]);
        if(args.Length is 4 or 5&&args[0]=="glsl-images-probe")return GlslImagesRun(args[1..]);
        if(args.Length==4&&args[0]=="forward-default-fxaa")return ForwardDefaultFxaaRun(args[1],args[2],args[3]);
        if (args is ["direct-frame-probe", var displayShaders]) return DirectFrameRun(displayShaders);
        if (args is ["direct-scene-input-probe", var sceneRoot, var sceneShaders, var sceneOutput])
            return DirectSceneInputRun(sceneRoot, sceneShaders, sceneOutput);
        if (args.Length == 2 && args[0] == "gpu1-shared-preparation-probe") return Gpu1SharedPreparationRun(args[1]);
        if (args.Length == 2 && args[0] == "local-frames-in-flight-probe") return LocalFramesInFlightRun(args[1]);
        if (args.Length == 2 && args[0] == "retained-instance-gpu-probe") return RetainedInstanceGpuRun(args[1]);
        if(args.Length==4&&args[0]=="water-authoring-budget")return WaterAuthoringBudgetChecks.Run(args[1],args[2],args[3]);
        if(args.Length==3&&args[0]=="engine-limits-phase2b")return EngineLimitsPhase2BRun(args[1..]);
        if(args.Length==3&&args[0]=="engine-limits-phase2b-restore")return EngineLimitsPhase2BRestore(args[1..]);
        if(args.Length==3&&args[0]=="engine-limits-phase2a")return EngineLimitsPhase2ARun(args[1..]);
        if(args is ["engine-limits-phase1d-api"])return CoastalFocusedRun(EngineLimitsPhase1DApiChecks);
        if(args.Length==5&&args[0]=="engine-limits-phase1d-tpb")return EngineLimitsPhase1DProbeArchive(args[1],args[2],args[3],args[4]);
        if(args.Length==5&&args[0]=="engine-limits-phase1d-restore")return EngineLimitsPhase1DRestore(args[1],long.Parse(args[2],System.Globalization.CultureInfo.InvariantCulture),args[3],args[4]);
        if(args.Length>0&&args[0]=="water-optical-scope")return WaterOpticalScopeRun(args[1..]);
        if(args.Length>0&&args[0]=="engine-limits-phase1c-storage")return EngineLimitsPhase1CStorageRun(args[1..]);
        if(args.Length>0&&args[0]=="engine-limits-phase1c")return EngineLimitsPhase1CRun(args[1..]);
        if(args.Length>0&&args[0]=="pipeline-archive")return PipelineArchiveRun(args[1..]);
        if(args.Length>0&&args[0]=="engine-limits-phase1ab")return EngineLimitsRun(args[1..]);
        if(args.Length==1&&args[0]=="scene-retained-declaration")return CoastalFocusedRun(()=>{Checks.AddRange(RenderSceneAuthoringChecks.Run());Checks.AddRange(RenderSceneDeclarationChecks.Run());});
        if (args is ["retained-scene-edits"]) return CoastalFocusedRun(RetainedSceneEditChecks);
        if (args is ["three-sampling"]) return CoastalFocusedRun(CheckThreeSampling);
        if(args.Length==1&&args[0]=="ocean-surface-recipe-api")return CoastalFocusedRun(()=>Checks.AddRange(OceanSurfaceRecipeApiChecks.Run()));
        if(args.Length>0&&args[0]=="ocean-rendered-surface")return OceanRenderedSurfaceRun(args[1..]);
        if(args.Length==1&&args[0]=="immutable-sampler-metadata-api")return CoastalFocusedRun(ImmutableSamplerMetadataCpuChecks);
        if(args.Length>0&&args[0]=="cloud-ambient-probe")return CloudAmbientRun(args[1..]);
        if(args.Length>0&&args[0]=="vfx-particles")return VfxParticlesRun(args[1..]);
        if(args.Length>0&&args[0]=="vfx-emitters")return VfxEmittersRun(args[1..]);
        if(args.Length>0&&args[0]=="vfx-emitter-packed")return VfxEmitterPackedRun(args[1..]);
        if(args.Length>0&&args[0]=="vfx-billboards")return VfxBillboardRun(args[1..]);
        if(args.Length>0&&args[0]=="vfx-fire")return VfxFireRun(args[1..]);
        if(args.Length>0&&args[0]=="vfx-composite")return VfxCompositeRun(args[1..]);
        if(args.Length>0&&args[0]=="multi-scale-bloom")return MultiScaleBloomRun(args[1..]);
        if(args.Length>0&&args[0]=="vfx-campfire")return VfxCampfireRun(args[1..]);
        if(args.Length>0&&args[0]=="vfx-volume-flow")return VfxVolumeFlowRun(args[1..]);
        if(args.Length>0&&args[0]=="vfx-birth-path")return VfxBirthPathRun(args[1..]);
        if(args.Length>0&&args[0]=="vfx-trail-sample")return VfxTrailSampleRun(args[1..]);
        if(args.Length>0&&args[0]=="line-renderer")return RenderLineRun(args[1..]);
        if(args.Length>0&&args[0]=="lightning-sample")return LightningSampleRun(args[1..]);
        if(args.Length==1&&args[0]=="authoring-catalog-api")return CoastalFocusedRun(AuthoringCatalogCpuChecks);
        if(args.Length>0&&args[0]=="shadow-interpolation")return ShadowInterpolationRun(args[1..]);
        if(args.Length==1&&args[0]=="visible-sun-api")return CoastalFocusedRun(()=>{VisibleSunCpuChecks();AuthoringCatalogCpuChecks();});
        if(args.Length>0&&args[0]=="visible-sun-gpu")return VisibleSunGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="deferred-material-shadow")return DeferredMaterialShadowRun(args[1..]);
        if(args.Length==1&&args[0]=="water-time-quality-api")return CoastalFocusedRun(()=>{Checks.AddRange(WaterFilmApiChecks.Run());Checks.AddRange(TemporalAppearanceApiChecks.Run());});
        if(args.Length>0&&args[0]=="water-time-quality-gpu")return WaterTimeQualityGpuRun(args[1..]);
        if(args.Length==1&&args[0]=="water-caustics-api")return CoastalFocusedRun(()=>Checks.AddRange(WaterCausticsChecks.Run()));
        if(args.Length>0&&args[0]=="water-caustics-gpu")return WaterCausticsGpuRun(args[1..]);
        if(args.Length==1&&args[0]=="water-scene-optics-api")return CoastalFocusedRun(WaterSceneOpticsCpuChecks);
        if(args.Length>0&&args[0]=="water-scene-optics-gpu")return WaterSceneOpticsGpuRun(args[1..]);
        if(args.Length==1&&args[0]=="cloud-compact-api")return CoastalFocusedRun(CloudCompactCpuChecks);
        if(args.Length>0&&args[0]=="cloud-compact-gpu")return CloudCompactGpuRun(args[1..]);
        if(args.Length==1&&args[0]=="coast-flow-api")return CoastalFocusedRun(WaterCoastFlowCpuChecks);
        if(args.Length==1&&args[0]=="coastal-runup-api")return CoastalRunupApiRun();
        if(args.Length>0&&args[0]=="coastal-runup-gpu")return CoastalRunupGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="water-foam-detail-gpu")return FoamDetailGpuRun(args[1..]);
        if(args.Length==1&&args[0]=="world-terrain-height-api")return WorldTerrainHeightApiRun();
        if(args.Length==1&&args[0]=="world-obstacle-field-api")return WorldObstacleFieldApiRun();
        if(args.Length>0&&args[0]=="world-obstacle-field-gpu")return WorldObstacleFieldGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="ocean-far-field-gpu")return OceanFarFieldGpuRun(args[1..]);
        if(args.Length==1&&args[0]=="water-optical-diagnostic-api")return WaterOpticalDiagnosticRun();
        if(args.Length==1&&args[0]=="ocean-spectrum-api")return OceanSpectrumRun();
        if(args.Length==1&&args[0]=="water-foam-detail-api")return WaterFoamDetailApiRun();
        if(args.Length==1&&args[0]=="texture-footprint-api")return TextureFootprintRun();
        if(args.Length==1&&args[0]=="render-material-hash-api-probe")return RenderMaterialHashApiRun();
        if(args.Length==1&&args[0]=="render-uniform-preparation-api-probe")return RenderUniformPreparationApiRun();
        if(args.Length==1&&args[0]=="render-frame-allocation-api-probe")return RenderFrameAllocationApiRun();
        if(args.Length==2&&args[0]=="render-frame-allocation-gpu-probe")return RenderFrameAllocationApiRun(args[1]);
        if(args.Length==1&&args[0]=="render-host-publication-api-probe")return RenderHostPublicationApiRun();
        if(args.Length==1&&args[0]=="render-cpu-jobs-api-probe")return RenderCpuJobsApiRun();
        if(args.Length==1&&args[0]=="render-thread-api-probe")return RenderThreadApiRun();
        if(args.Length==1&&args[0]=="render-temporal-inflight-api-probe")return RenderTemporalInFlightApiRun();
        if(args.Length>0&&args[0]=="render-temporal-guard-probe")return RenderTemporalGuardRun(args[1..]);
        if(args.Length>0&&args[0]=="gpu2-forward-overlay-probe")return Gpu2ForwardOverlayRun(args[1..]);
        if(args.Length>0&&args[0]=="gpu2-view-layer-probe")return Gpu2ViewLayerRun(args[1..]);
        if(args.Length>0&&args[0]=="gpu-present-upscale-probe")return GpuPresentUpscaleRun(args[1..]);
        if(args.Length>0&&args[0]=="material-fields")return MaterialFieldRun(args[1..]);
        if(args.Length>0&&args[0]=="water-appearance")return WaterAppearanceRun(args[1..]);
        if(args.Length>0&&args[0]=="foam-motion")return FoamMotionRun(args[1..]);
        if(args.Length>0&&args[0]=="ocean-priority")return OceanPriorityRun(args[1..]);
        if(args.Length>0&&args[0]=="water-foam-fft")return WaterFoamFftRun(args[1..]);
        if(args.Length>0&&args[0]=="water-1080p")return Water1080Run(args[1..]);
        if(args.Length>0&&args[0]=="water-surface")return WaterSurfaceRun(args[1..]);
        if(args.Length>0&&args[0]=="water-lowres-probe")return WaterLowResolutionRun(args[1..]);
        if(args.Length==1&&args[0]=="water-api-probe")
        {
            var waterApiReport=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
            try{WaterSurfaceCpuChecks();OceanFftCpuChecks();AuthoringCatalogCpuChecks();waterApiReport.Status="passed";}
            catch(Exception error){waterApiReport.Status="failed";waterApiReport.Failure=error.ToString();}
            waterApiReport.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(waterApiReport,PipelineJson.Default.PipelineReport));return waterApiReport.Status=="passed"?0:1;
        }
        if(args.Length>0&&args[0]=="compute-ocean")return ComputeOceanRun(args[1..]);
        if(args.Length==1&&args[0]=="compute-ocean-api-probe")
        {
            var oceanApiReport=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
            try{ComputeOceanCpuChecks();AuthoringCatalogCpuChecks();oceanApiReport.Status="passed";}
            catch(Exception error){oceanApiReport.Status="failed";oceanApiReport.Failure=error.ToString();}
            oceanApiReport.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(oceanApiReport,PipelineJson.Default.PipelineReport));return oceanApiReport.Status=="passed"?0:1;
        }
        if(args.Length>0&&args[0]=="cloud-ground-shadow-probe")return CloudGroundShadowRun(args[1..]);
        if(args.Length>0&&args[0]=="cloud-temporal-gpu-probe")return CloudTemporalGpuRun(args[1..]);
        if(args.Length==1&&args[0]=="atmosphere-followup-api-probe")
        {
            var followup=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
            try{PreviousViewCpuChecks();CloudGroundShadowCpuChecks();CloudTemporalCpuChecks();CloudLightingLutCpuChecks();ComputePairCpuChecks();AuthoringCatalogCpuChecks();followup.Status="passed";}
            catch(Exception error){followup.Status="failed";followup.Failure=error.ToString();}
            followup.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(followup,PipelineJson.Default.PipelineReport));return followup.Status=="passed"?0:1;
        }
        if(args.Length>0&&args[0]=="cloud-lighting-lut-gpu-probe")return CloudLightingLutGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="atmosphere-background-gpu-probe")return AtmosphereBackgroundGpuRun(args[1..]);
        if(args.Length==1&&args[0]=="cloud-lighting-lut-api-probe")
        {
            var cloudLutApiReport=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
            try{CloudLightingLutCpuChecks();VolumetricCloudCpuChecks();ComputePairCpuChecks();AuthoringCatalogCpuChecks();cloudLutApiReport.Status="passed";}
            catch(Exception e){cloudLutApiReport.Status="failed";cloudLutApiReport.Failure=e.ToString();}
            cloudLutApiReport.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(cloudLutApiReport,PipelineJson.Default.PipelineReport));return cloudLutApiReport.Status=="passed"?0:1;
        }
        if(args.Length>0&&args[0]=="moving-camera-preparation-probe")return MovingCameraPreparationRun(args[1..]);
        if(args.Length>0&&args[0]=="deferred-frame-submission-probe")return DeferredFrameSubmissionRun(args[1..]);
        if(args.Length>0&&args[0]=="material-validation-reuse-probe")return MaterialValidationReuseRun(args[1..]);
        if(args.Length>0&&args[0]=="scene-frame-preparation-probe")return RenderSceneFramePreparationRun(args[1..]);
        if(args.Length>0&&args[0]=="screen-spatial-center-probe")return ScreenSpatialCenterRun(args[1..]);
        if(args.Length>0&&args[0]=="compute-pair-probe")return ComputePairRun(args[1..]);
        if(args.Length>0&&args[0]=="glsl-math-probe")return GlslMathRun(args[1..]);
        if(args.Length==4&&args[0]=="glsl-runtime-loop-probe")return GlslRuntimeLoopProbe(args[1],args[2],args[3]);
        if(args.Length==4&&args[0]=="glsl-control-flow-probe")return GlslRuntimeLoopProbe(args[1],args[2],args[3], compareConstantLoop: true);
        if(args.Length==4&&args[0]=="skeleton-post-image-probe")return SkeletonPostImageProbe(args[1],args[2],args[3]);
        if(args.Length==4&&args[0]=="glsl-steps-probe")return GlslStepsProbe(args[1],args[2],args[3]);
        if(args.Length==4&&args[0]=="glsl-fragment-depth-probe")return GlslFragmentDepthProbe(args[1],args[2],args[3]);
        if(args.Length==5&&args[0]=="glsl-fragment-depth-probe"&&args[4]=="--stats")return GlslFragmentDepthProbe(args[1],args[2],args[3],true);
        if(args.Length==6&&args[0]=="glsl-reference-views")return GlslReferenceViews(args[1],args[2],args[3],args[4],args[5]);
        if(args.Length==8&&args[0]=="glsl-reference-views"&&int.TryParse(args[6],out int fixtureWidth)&&int.TryParse(args[7],out int fixtureHeight))
            return GlslReferenceViews(args[1],args[2],args[3],args[4],args[5],fixtureWidth,fixtureHeight);
        if(args.Length==7&&args[0]=="glsl-resource-views"&&int.TryParse(args[5],out int resourceWidth)&&int.TryParse(args[6],out int resourceHeight))
            return GlslResourceViews(args[1],args[2],args[3],args[4],resourceWidth,resourceHeight);
        if(args.Length>0&&args[0]=="glsl-cpu-probe")return GlslCpuRun();
        if(args.Length==3&&args[0]=="glsl-vertex-cook-probe")return GlslVertexCookProbe(args[1],args[2]);
        if(args.Length==3&&args[0]=="three-clip-shadow-cook-probe")return ThreeClipShadowCookProbe(args[1],args[2]);
        if(args.Length==4&&args[0]=="glsl-vertex-gpu-probe")return GlslVertexGpuProbe(args[1],args[2],args[3]);
        if(args.Length==3&&args[0]=="glsl-vertex-compat-probe")return GlslVertexCompatProbe(args[1],args[2]);
        if(args.Length==4&&args[0]=="glsl-render-target-a3-probe")return GlslRenderTargetA3Probe(args[1],args[2],args[3]);
        if(args.Length==4&&args[0]=="glsl-named-materials-probe")return GlslNamedMaterialsProbe(args[1],args[2],args[3]);
        if(args.Length==4&&args[0]=="forward-material-presets")
        {
            try { return ForwardMaterialPresetsProbe(args[1], args[2], args[3]); }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if(args.Length==4&&args[0]=="forward-material-showcase")
        {
            try { return ForwardMaterialShowcaseProbe(args[1], args[2], args[3]); }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if(args.Length==4&&args[0]=="forward-fog-surfaces")
        {
            try { return ForwardFogSurfacesProbe(args[1], args[2], args[3]); }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if(args.Length==4&&args[0]=="glsl-post-view-probe")return GlslPostViewProbe(args[1],args[2],args[3]);
        if(args.Length==4&&args[0]=="glsl-render-target-probe")return GlslRenderTargetProbe(args[1],args[2],args[3]);
        if(args.Length==4&&args[0]=="glsl-data-texture-probe")return GlslDataTextureProbe(args[1],args[2],args[3]);
        if(args.Length==2&&args[0]=="glsl-noise-contracts")return RunNoiseProbe(()=>GlslNoiseContracts(args[1]));
        if(args.Length==4&&args[0]=="glsl-noise-gpu")return RunNoiseProbe(()=>GlslNoiseGpu(args[1],args[2],args[3]));
        if(args.Length==4&&args[0]=="glsl-numeric-textures")return GlslNumericTextureProbe(args[1],args[2],args[3]);
        if(args.Length==4&&args[0]=="glsl-numeric-textures-restore")return RestoreGlslNumericTextures(args[1],args[3]);
        if(args.Length==3&&args[0]=="glsl-data-texture-old-reader")return GlslDataTextureOldReader(args[1],args[2]);
        if(args.Length==4&&args[0]=="glsl-translucent-a2-probe")return GlslTranslucentA2Probe(args[1],args[2],args[3]);
        if(args.Length==4&&args[0]=="glsl-translucent-a1-probe")return GlslTranslucentA1Probe(args[1],args[2],args[3]);
        if(args.Length==4&&args[0]=="glsl-translucent-a1-compat-probe")return GlslTranslucentA1Probe(args[1],args[2],args[3],includeFrameReceipts:true);
        if(args.Length==4&&args[0]=="glsl-translucent-a1-compat")return GlslTranslucentCompatibility(args[1],args[2],args[3]);
        if(args.Length==3&&args[0]=="glsl-translucent-a1-old-reader")return GlslTranslucentOldReader(args[1],args[2]);
        if(args.Length==4&&args[0]=="glsl-vertex-a2-probe")return GlslVertexA2Probe(args[1],args[2],args[3]);
        if(args.Length==3&&args[0]=="forward-shadow-filters-probe")
        {
            try { return ForwardShadowFiltersProbe(args[1], args[2]); }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if(args.Length==3&&args[0]=="forward-indoor-shadows")
        {
            try { return ForwardIndoorShadowsProbe(args[1], args[2]); }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if(args.Length==4&&args[0]=="forward-cookie-materials")
        {
            try { return ForwardCookieMaterialsProbe(args[1], args[2], args[3]); }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if(args.Length==4&&args[0]=="forward-reflection-probe")
        {
            try { return ForwardReflectionProbe(args[1], args[2], args[3]); }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }
        if(args.Length==3&&args[0]=="glsl-vertex-a2-old-reader")return GlslVertexA2OldReader(args[1],args[2]);
        if(args.Length>0&&args[0]=="color-output-gpu-probe")return ColorOutputGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="color-output-legacy-gpu-probe")return ColorOutputLegacyGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="shared-copy-submission-probe")return SharedCopySubmissionRun(args[1..]);
        if(args.Length>0&&args[0]=="cpu-preparation-gpu-probe")return CpuPreparationGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="volume-resolution-gpu-probe")return VolumeResolutionGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="volume-precision-gpu-probe")return VolumeTransportPrecisionGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="atmosphere-low-gpu-probe")return AtmosphereLowResolutionGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="compute-reuse-probe")return ComputeReuseRun(args[1..]);
        if(args.Length==1&&args[0]=="atmosphere-low-api-probe")
        {
            var lowApiReport=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
            try{AtmosphereLowResolutionCpuChecks();AuthoringCatalogCpuChecks();lowApiReport.Status="passed";}
            catch(Exception e){lowApiReport.Status="failed";lowApiReport.Failure=e.ToString();}
            lowApiReport.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(lowApiReport,PipelineJson.Default.PipelineReport));return lowApiReport.Status=="passed"?0:1;
        }
        if(args.Length==1&&args[0]=="atmosphere-api-probe")
        {
            var atmosphereApiReport=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
            try{AtmosphereCpuChecks();AtmosphereMultipleScatteringCpuChecks();AtmosphereRuntimeCpuChecks();VolumetricCloudCpuChecks();AtmosphereCubeApiChecks();AuthoringCatalogCpuChecks();atmosphereApiReport.Status="passed";}
            catch(Exception e){atmosphereApiReport.Status="failed";atmosphereApiReport.Failure=e.ToString();}
            atmosphereApiReport.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(atmosphereApiReport,PipelineJson.Default.PipelineReport));return atmosphereApiReport.Status=="passed"?0:1;
        }
        if(args.Length>0&&args[0]=="atmosphere-gpu-probe")return AtmosphereGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="atmosphere-transport-gpu-probe")return AtmosphereTransportGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="atmosphere-lookup-gpu-probe")return AtmosphereLookupGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="cloud-gpu-probe")return VolumetricCloudGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="atmosphere-runtime-gpu-probe")return AtmosphereRuntimeGpuRun(args[1..]);
        if(args.Length==1&&args[0]=="dynamic-gi-runtime-api-probe")
        {
            var runtimeGiApiReport=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
            try{DynamicGiRuntimeCpu();AuthoringCatalogCpuChecks();runtimeGiApiReport.Status="passed";}
            catch(Exception e){runtimeGiApiReport.Status="failed";runtimeGiApiReport.Failure=e.ToString();}
            runtimeGiApiReport.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(runtimeGiApiReport,PipelineJson.Default.PipelineReport));return runtimeGiApiReport.Status=="passed"?0:1;
        }
        if(args.Length>0&&args[0]=="probe-dynamic-gi-runtime")return DynamicGiRuntimeRun(args[1..]);
        if(args.Length==1&&args[0]=="dynamic-probe-hitch-api-probe")
        {
            var hitchApiReport=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
            try{DynamicProbeHitchCpu();AuthoringCatalogCpuChecks();hitchApiReport.Status="passed";}
            catch(Exception e){hitchApiReport.Status="failed";hitchApiReport.Failure=e.ToString();}
            hitchApiReport.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(hitchApiReport,PipelineJson.Default.PipelineReport));return hitchApiReport.Status=="passed"?0:1;
        }
        if(args.Length>0&&args[0]=="probe-dynamic-gi-hitch")return DynamicProbeHitchRun(args[1..]);
        if(args.Length==1&&args[0]=="dynamic-probe-api-probe")
        {
            var dynamicApiReport=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
            try{DynamicProbeUpdateCpu();AuthoringCatalogCpuChecks();dynamicApiReport.Status="passed";}
            catch(Exception e){dynamicApiReport.Status="failed";dynamicApiReport.Failure=e.ToString();}
            dynamicApiReport.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(dynamicApiReport,PipelineJson.Default.PipelineReport));return dynamicApiReport.Status=="passed"?0:1;
        }
        if(args.Length>0&&args[0]=="probe-dynamic-gi")return DynamicProbeUpdateRun(args[1..]);
        if(args.Length==1&&args[0]=="ssr-temporal-api-probe")
        {
            var temporalApiReport=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
            try{ScreenReflectionTemporalCpu();AuthoringCatalogCpuChecks();temporalApiReport.Status="passed";}
            catch(Exception e){temporalApiReport.Status="failed";temporalApiReport.Failure=e.ToString();}
            temporalApiReport.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(temporalApiReport,PipelineJson.Default.PipelineReport));return temporalApiReport.Status=="passed"?0:1;
        }
        if(args.Length==1&&args[0]=="ssr-ggx-api-probe")
        {
            var ggxApiReport=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
            try{ScreenReflectionGgxCpu();AuthoringCatalogCpuChecks();ggxApiReport.Status="passed";}
            catch(Exception e){ggxApiReport.Status="failed";ggxApiReport.Failure=e.ToString();}
            ggxApiReport.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(ggxApiReport,PipelineJson.Default.PipelineReport));return ggxApiReport.Status=="passed"?0:1;
        }
        if(args.Length==1&&args[0]=="surface-lighting-api-probe")
        {
            SurfaceLightingAuthoringCpu();AuthoringCatalogCpuChecks();
            Console.WriteLine(JsonSerializer.Serialize(new PipelineReport{Status="passed",GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",Checks=Checks.ToArray()},PipelineJson.Default.PipelineReport));return 0;
        }
        if(args.Length>0&&args[0]=="probe-lighting-authoring")return SurfaceLightingAuthoringRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-lighting-residuals")return SurfaceLightingResidualRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-ssr-temporal")return ScreenReflectionTemporalRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-ssr-ggx")return ScreenReflectionGgxRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-ssr-quality")return ScreenProbeQualityRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-ssr-source-cost")return ReflectionSourcePerformanceRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-ssr-hybrid")return ScreenProbeHybridRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-depth-parallax")return ProbeDepthParallaxRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-reflection-placement")return StaticProbeReflectionPlacementRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-colour-decomposition")return StaticProbeColourDecompositionRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-reflection-quality")return StaticProbeReflectionQualityRun(args[1..]);
        if(args.Length>0&&args[0] is "probe-scene-tuning" or "probe-shared-capture")return StaticProbeSceneTuningRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-visibility-pipeline-probe")return StaticProbeVisibilityPipelineRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-visibility-probe")return StaticProbeVisibilityRun(args[1..]);
        if(args.Length>0&&args[0]=="probe-quality-probe")return StaticProbeQualityRun(args[1..]);
        if(args.Length>0&&args[0]=="static-probe-pipeline-probe")return StaticProbePipelineRun(args[1..]);
        if(args.Length>0&&args[0] is "static-probe-asset" or "probe-asset-inspect")return args[0]=="static-probe-asset"?StaticProbeAssetRun(args[1..]):StaticProbeAssetInspectRun(args[1..]);
        if(args.Length>0&&args[0]=="present-throughput-probe"){var fixture=new DeferredGuideFixture(Hash("present-ring-fixture"u8),true);int tick=0;return GpuSharingProbe.Run(args[1..],()=>fixture.Frame(++tick).ToForwardFrameInput());}
        if(args.Length>0&&args[0]=="frame-throughput-probe")return FrameThroughputRun(args[1..]);
        if(args.Length>0&&args[0]=="screen-fetch-probe")return ScreenFetchRun(args[1..]);
        if(args.Length>0&&args[0]=="deferred-throughput-probe")return DeferredThroughputRun(args[1..]);
        if(args.Length>0&&args[0]=="shader-cache-probe")return ShaderCacheRun(args[1..]);
        if(args.Length>0&&args[0]=="gpu-profile-output-probe")return GpuProfileOutputRun(args[1..]);
        if(args.Length>0&&args[0]=="transient-reuse-probe")return TransientReuseRun(args[1..]);
        if(args.Length>0&&args[0]=="guide-buffer-probe")return GuideBufferRun(args[1..]);
        if(args.Length>0&&args[0]=="packed-buffer-probe")return PackedBufferRun(args[1..]);
        if(args.Length>0&&args[0]=="shadow-fog")return ShadowFogRun(args[1..]);
        if(args.Length>0&&args[0]=="shadow-probe-capture")return ShadowProbeCaptureRun(args[1..]);
        if(args.Length>0&&args[0]=="shadow-projection-values")return ShadowProjectionRun(args[1..]);
        if(args.Length>0&&args[0]=="basic-gaps")return BasicGapsRun(args[1..]);
        if(args.Length>0&&args[0]=="basic-gaps-gpu")return BasicGapsGpuRun(args[1..]);
        if(args.Length>0&&args[0]=="directional-sun-values")return DirectionalSunRun(args[1..]);
        if(args.Length>0&&args[0]=="directional-sun-deferred")return DirectionalSunDeferredRun(args[1..]);
        if(args.Length>0&&args[0]=="shadow-projection-restore")return ShadowProjectionRestore(args[1..]);
        if(args.Length>0&&args[0]=="shadow-fog-restore")return ShadowFogRestore(args[1..]);
        if(args.Length>0&&args[0]=="graphics-showcase")return GraphicsShowcase.Run(args[1..]);
        if(args.Length>0&&args[0]=="cascade-shadow-probe")return CascadeRun(args[1..]);
        if(args.Length>0&&args[0]=="cascade-shadow-restore")return CascadeRestore(args[1..]);
        if(args.Length>0&&args[0]=="volume-fog-probe")return VolumeFogRun(args[1..]);
        if(args.Length>0&&args[0]=="volume-fog-restore")return VolumeFogRestore(args[1..]);
        if(args.Length>0&&args[0]=="static-specular-probe")return StaticSpecularRun(args[1..]);
        if(args.Length>0&&args[0]=="static-specular-probe-restore")return StaticSpecularRestore(args[1..]);
        if(args.Length>0&&args[0]=="deferred-memory-probe")return DeferredMemoryRun(args[1..]);
        if(args.Length>0&&args[0]=="vector-sampling-performance-probe")return VectorSamplingPerformanceRun(args[1..]);
        if(args.Length>0&&args[0] is "image-resource-probe" or "image-resource-restore")return args[0]=="image-resource-probe"?ImageResourceRun(args[1..]):ImageResourceRestore(args[1..]);
        if(args.Length>0&&args[0] is "combined-environment-probe" or "combined-environment-restore")return args[0]=="combined-environment-probe"?CombinedEnvironmentRun(args[1..]):CombinedEnvironmentRestore(args[1..]);
        if(args.Length>0&&args[0]=="deferred-float-evidence")return DeferredFloatEvidenceRun(args[1..]);
        if(args.Length>0&&args[0]=="deferred-guides-probe")return DeferredGuideRun(args[1..]);
        if(args.Length>0&&args[0]=="deferred-guides-restore")return DeferredGuideRestore(args[1..]);
        if(args.Length>0&&args[0]=="deferred-pipeline-probe")return DeferredPipelineRun(args[1..]);
        if(args.Length>0&&args[0]=="deferred-pipeline-restore")return DeferredPipelineRestore(args[1..]);
        if(args.Length>0&&args[0]=="deferred-lighting-probe")return DeferredRun(args[1..]);
        if(args.Length>0&&args[0]=="deferred-lighting-restore")return DeferredRestore(args[1..]);
        if(args.Length>0&&args[0]=="gbuffer-probe")return GBufferRun(args[1..]);
        if(args.Length>0&&args[0]=="gbuffer-restore")return GBufferRestore(args[1..]);
        if(args.Length>0&&args[0]=="directional-shadow-probe")return DirectionalShadowRun(args[1..]);
        if(args.Length>0&&args[0]=="directional-shadow-restore")return DirectionalShadowRestore(args[1..]);
        if(args.Length>0&&args[0]=="static-diffuse-probe")return StaticDiffuseProbeRun(args[1..]);
        if(args.Length>0&&args[0]=="static-diffuse-probe-restore")return StaticDiffuseProbeRestore(args[1..]);
        if(args.Length>0&&args[0]=="screen-integrated-probe")return ScreenIntegratedRun(args[1..]);
        if(args.Length>0&&args[0]=="screen-integrated-restore")return ScreenIntegratedRestore(args[1..]);
        if(args.Length>0&&args[0]=="screen-performance-probe")return ScreenPerformanceRun(args[1..]);
        if(args.Length>0&&args[0]=="screen-quality-probe")return ScreenQualityRun(args[1..]);
        if(args.Length>0&&args[0]=="screen-quality-restore")return ScreenQualityRestore(args[1..]);
        if(args.Length>0&&args[0]=="temporal-effects-probe")return TemporalEffectsRun(args[1..]);
        if(args.Length>0&&args[0]=="temporal-effects-restore")return TemporalEffectsRestore(args[1..]);
        if(args.Length>0&&args[0]=="temporal-probe")return TemporalRun(args[1..]);
        if(args.Length>0&&args[0]=="temporal-restore")return TemporalRestore(args[1..]);
        if(args.Length>0&&args[0]=="screen-effects-probe")return ScreenEffectsRun(args[1..]);
        if(args.Length>0&&args[0]=="screen-effects-restore")return ScreenEffectsRestore(args[1..]);
        if(args.Length>0&&args[0]=="material-lighting-probe")return MaterialLightingRun(args[1..]);
        if(args.Length>0&&args[0]=="material-lighting-restore")return MaterialLightingRestore(args[1..]);
        if(args.Length>0&&args[0]=="screen-data-probe")return ScreenDataRun(args[1..]);
        if(args.Length>0&&args[0]=="screen-restore")return ScreenRestore(args[1..]);
        if(args.Length>0&&args[0]=="authoring-probe")return AuthoringRun(args[1..]);
        if(args.Length>0&&args[0]=="authoring-restore")return AuthoringRestore(args[1..]);
        if(args.Length>0&&args[0]=="general-pass-probe")return GeneralPassRun(args[1..]);
        if(args.Length>0&&args[0]=="target-composition-probe")return TargetCompositionRun(args[1..]);
        if(args.Length>0&&args[0]=="material-program-probe")return MaterialProgramRun(args[1..]);
        if(args.Length>0&&args[0]=="surface-probe")return SurfaceRun(args[1..]);
        if(args.Length>0&&args[0]=="view-probe")return ViewRun(args[1..]);
        if(args.Length>0&&args[0]=="composition-probe")return CompositionRun(args[1..]);
        if(args.Length>0&&args[0]=="history-probe")return CompositionRun(args[1..].Concat(new[]{"--sampling","--history"}).ToArray());
        if(args.Length>0&&args[0]=="sampling-probe")return CompositionRun(args[1..].Concat(new[]{"--sampling"}).ToArray());
        if(args.Length>0&&args[0]=="pipeline-memory-probe")return PipelineMemoryProbe.Run(args[1..]);
        if(args.Length>0&&args[0]=="gpu-share-probe")return GpuSharingProbe.Run(args[1..]);
        if(args.Length>0&&args[0] is "--development-pipeline" or "development-pipeline")return DevelopmentPipelineCommands.Run(args[1..]);
        if(args.Length>0&&args[0]=="--shader")return ShaderCommands.Run(args[1..]);
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool gpu=false,verify=false,show=false,authoring=false,expansion=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}if(args[i]=="--verify"){verify=true;continue;}if(args[i]=="--verify-expansion"){verify=true;expansion=true;continue;}if(args[i]=="--verify-authoring"){verify=true;authoring=true;continue;}if(args[i]=="--show"){show=true;continue;}if(i+1>=args.Length||args[i] is not("--output" or "--shaders" or "--settings" or "--model" or "--oracle" or "--post" or "--warm-post" or "--material" or "--warm-material" or "--texture" or "--color-plan" or "--material-library")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(!options.ContainsKey("--output")||(gpu||show)&&!options.ContainsKey("--shaders")||show&&(verify||options.ContainsKey("--settings")))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        string host=Environment.ProcessPath!;var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostSha256=Hash(File.ReadAllBytes(host)),HostPath=host};
        report.BuildFiles=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(f=>Path.GetExtension(f) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal).Select(f=>new PipelineFile(Path.GetFileName(f),Hash(File.ReadAllBytes(f)))).ToArray();
        report.BuildHash=Hash(Encoding.UTF8.GetBytes(string.Join('\n',report.BuildFiles.Select(f=>f.Path+"="+f.Sha256))));
        try
        {
            if(verify)CpuChecks();
            if(authoring||expansion)ShaderCpuChecks();if(expansion)ExpansionCpuChecks();
            FsrcnnModel? model=null;
            if(options.TryGetValue("--model",out var package)){model=FsrcnnModel.Load(package);report.Model=new(model.ModelId,model.WeightSha256,model.OriginalSha256,model.PackageSha256,model.Scale,model.Layers);if(verify)ModelChecks(model,package,options.GetValueOrDefault("--oracle"),output);}
            if(gpu||show)
            {
                string shaders=Path.GetFullPath(options["--shaders"]);var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"),Path.Combine(shaders,"neural.comp.spv"));
                if(options.TryGetValue("--post",out var postPath))effects=effects with{AuthoredPost=PostShaderPackage.Load(postPath)};
                if(options.TryGetValue("--color-plan",out var colorPlan))effects=effects with{ColorPipeline=ColorPipelineJson.Load(colorPlan)};
                if(options.TryGetValue("--material",out var materialPath))paths=paths with{MaterialPackage=MaterialShaderPackage.Load(materialPath)};
                if(options.TryGetValue("--material-library",out var libraryPath))paths=paths with{MaterialPrograms=MaterialProgramLibraryJson.Load(libraryPath)};
                Texture2DAsset? texture=options.TryGetValue("--texture",out var texturePath)?ShaderCommands.ReadTexturePayload(texturePath):null;
                report.ShaderFiles=Directory.EnumerateFiles(shaders,"*.spv").Order(StringComparer.Ordinal).Select(f=>new PipelineFile(Path.GetFileName(f),Hash(File.ReadAllBytes(f)))).ToArray();
                if(show)
                {
                    using var demo=new PipelineDemoWindow(paths,effects,model,report.BuildHash,output,texture);
                    demo.Run();report.Device=demo.Device;report.Teardowns.AddRange(demo.Teardowns);
                    report.GpuStatus="demo-closed";report.Status="passed";
                    File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n",new UTF8Encoding(false));
                    Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),report.Model?.WeightSha256,null),PipelineJson.Default.PipelineCommandResult));return 0;
                }
                RenderPipelineSettings[] cases=options.TryGetValue("--settings",out var settingFile)?[JsonSerializer.Deserialize(File.ReadAllBytes(settingFile),PipelineJson.Default.RenderPipelineSettings)??throw new RenderContractException("PIPELINE_SETTINGS")]:verify?[new(32,24,64,48),new(32,24,64,48,true,1,.6f,1.2f,1.1f,.8f,true),new(16,17,31,33,false,1,0,1,1,0,true)]:[new(128,128,256,256,true,1,.3f,1,1,1,true)];
                for(int i=0;i<cases.Length;i++)RunGpu(paths,effects,cases[i],output,"case-"+i,report,verify,verify?null:model,texture);
                if(verify&&model is not null){RunGpu(paths,effects,cases[0],output,"neural",report,true,model);RunGpu(paths,effects,cases[1],output,"neural-effects",report,true,model);QualityComparison(paths,effects,model,output,report);}
                if(verify)LegacyGpu(shaders,report);
                if(authoring)ShaderGpuChecks(paths,effects,options.GetValueOrDefault("--warm-post"),output,report);
                if(expansion)ExpansionGpuChecks(paths,paths.MaterialPackage??throw new RenderContractException("MATERIAL_VERIFY_PACKAGE"),effects,options.GetValueOrDefault("--warm-material"),report,output);
                report.GpuStatus="passed";
            }
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.GetType().Name+": "+error.Message;}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n",new UTF8Encoding(false));Console.WriteLine(JsonSerializer.Serialize(new PipelineCommandResult(report.Status,output,Path.Combine(output,"report.json"),report.Model?.WeightSha256,report.Failure),PipelineJson.Default.PipelineCommandResult));return report.Status=="passed"?0:1;
    }
    private static void CpuChecks()
    {
        new RenderPipelineSettings(16,32,512,16).Validate();Check("independent-extents",true,"Render and output dimensions differ.");
        Reject("extent-zero",()=>new RenderPipelineSettings(0).Validate());Reject("extent-over-limit",()=>new RenderPipelineSettings(OutputWidth:513).Validate());Reject("nonfinite-setting",()=>new RenderPipelineSettings(Exposure:float.NaN).Validate());Reject("range-setting",()=>new RenderPipelineSettings(Saturation:5).Validate());
        float[] pixel=[2,2,2,1];var bloom=RenderPipelineReference.Bloom(pixel,1,1,new(Bloom:true));Check("hdr-bloom-constant",bloom.Take(3).All(v=>MathF.Abs(v-2.2f)<.00001f)&&pixel[0]==2,"Linear HDR bright contribution and source isolation.");
        var tone=RenderPipelineReference.ToneColor([1,1,1,1],1,1,new());Check("tone-known-value",MathF.Abs(tone[0]-.73535698f)<.00001f,"Reinhard(1)=0.5 then sRGB.");
        var gray=RenderPipelineReference.ToneColor([.2f,2,.6f,1],1,1,new(Saturation:0));Check("saturation-grayscale",gray[0]==gray[1]&&gray[1]==gray[2],"Independent grayscale invariant.");
        var fixedContrast=RenderPipelineReference.ToneColor([5,.1f,2,1],1,1,new(Contrast:0));Check("zero-contrast",fixedContrast[0]==fixedContrast[1]&&fixedContrast[1]==fixedContrast[2],"All channels mapped from fixed 0.18.");
        Check("bilinear-identity",RenderPipelineReference.Bilinear(pixel,1,1,1,1).SequenceEqual(pixel),"Same extent preserves pixel.");Check("fxaa-flat",RenderPipelineReference.Fxaa(pixel,1,1).SequenceEqual(pixel),"Flat image unchanged.");Check("round-byte-half",RenderPipelineReference.ToRgba8([.5f,0,1,1],1,1).SequenceEqual(new byte[]{128,0,255,255}),"Nearest byte rounding.");
        Reject("input-nonfinite",()=>RenderPipelineReference.Fxaa([float.NaN,0,0,1],1,1));Reject("input-shape",()=>RenderPipelineReference.Bilinear(pixel,2,1,1,1));
        var valid=RenderGraphCompiler.Compile(new([new("a","buffer","float32",false,null),new("b","buffer","float32",false,null)],[new("write","write",[new("a","compute-write")],[],"cpu",""),new("read","read",[new("a","compute-read"),new("b","compute-write")],[],"cpu","")]));Check("compute-barrier",valid.Barriers.Any(b=>b.ResourceId=="a"&&b.SourceMask=="shader-write"&&b.DestinationMask=="shader-read"),"Compute producer/consumer dependency declared.");
        Reject("graph-single-writer",()=>RenderGraphCompiler.Compile(new([new("a","buffer","float32",false,null)],[new("w1","w1",[new("a","compute-write")],[],"cpu",""),new("w2","w2",[new("a","compute-write")],[],"cpu","")])));
        Reject("graph-feedback",()=>RenderGraphCompiler.Compile(new([new("a","buffer","float32",false,null)],[new("w1","w1",[new("a","compute-read"),new("a","compute-write")],[],"cpu","")])));
    }
    private static ForwardFrameInput Input(string build,Texture2DAsset? texture=null)
    {
        string state="pipeline-state-v1";var binding=new ForwardBinding("pipeline",build,state,Hash(Encoding.UTF8.GetBytes(state)),new string('a',64),0,1,1);
        var material=new ForwardMaterial("bright",new(1,.35f,.08f,1),.1f,.6f,[255,255,255,255],texture?.ContentSha256??new string('b',64),"PipelineProbe.Input"){BaseTexture=texture};
        if(texture is not null)binding=binding with{AssetHash=texture.ContentSha256};
        var scene=new ForwardScene([ForwardGeometry.Quad()],[material],[new(1,0,0,Matrix4x4.CreateRotationZ(.17f),false,"quad")],ForwardCamera.Patch with{Ambient=4,LightIntensity=3});return new(binding,scene,"Desktop",false,true,[]);
    }
    private static void RunGpu(ForwardShaderPaths paths,RenderPipelineShaderPaths effects,RenderPipelineSettings settings,string output,string name,PipelineReport report,bool verify,FsrcnnModel? model=null,Texture2DAsset? texture=null)
    {
        ForwardRenderer? renderer=null;try
        {
            renderer=new(paths,settings,effects,model);report.Device=renderer.DeviceInfo;if(verify)Reject(name+"-before-frame",()=>renderer.ReadPipelineTensor("extracted"));var input=Input(report.BuildHash,texture);var frame=renderer.CapturePipeline(input);Check(name+"-dimensions",frame.ColorRgba.Length==settings.OutputWidth*settings.OutputHeight*4&&frame.RenderWidth==settings.RenderWidth&&frame.RenderHeight==settings.RenderHeight,"GPU output uses independent non-square extents.");
            Check(name+"-binding",frame.Binding==input.Binding,"Rendering leaves authoritative binding unchanged.");Check(name+"-barriers",frame.ExecutedBarriers.Length==frame.Graph.Barriers.Length&&frame.Resources.SubmittedSerial==frame.Resources.CompletedSerial,"All declared barriers executed before completed fence.");Check(name+"-pass-switch",frame.Graph.Passes.Any(p=>p.Id=="bloom-pass")==settings.Bloom&&frame.Graph.Passes.Any(p=>p.Id=="fxaa-pass")==settings.Fxaa,"Optional passes reflect explicit settings.");
            string stem=Path.Combine(output,name);File.WriteAllBytes(stem+".rgba",frame.ColorRgba);PngCapture.Write(stem+".png",frame.ColorRgba,settings.OutputWidth,settings.OutputHeight);report.Captures.Add(new(name,frame.RenderWidth,frame.RenderHeight,frame.OutputWidth,frame.OutputHeight,Hash(frame.ColorRgba),frame.Settings,frame.Binding,frame.Graph,frame.PassTimings,frame.ExecutedBarriers,frame.GpuTimestamps,frame.Resources){ModelHash=frame.ModelHash,History=renderer.InspectColorHistory(),MaterialPrograms=renderer.InspectMaterialPrograms()});
            if(verify)
            {
                var hdr=renderer.ReadPipelineTensor("extracted");Check(name+"-hdr",hdr.Where((_,i)=>i%4!=3).Max()>1&&hdr.All(float.IsFinite),"Actual shader produces unclipped linear HDR >1.");float[] cpu=hdr;
                if(settings.Bloom){cpu=RenderPipelineReference.Bloom(cpu,settings.RenderWidth,settings.RenderHeight,settings);Close(name+"-bloom",cpu,renderer.ReadPipelineTensor("bloom"));}
                cpu=RenderPipelineReference.ToneColor(cpu,settings.RenderWidth,settings.RenderHeight,settings);Close(name+"-tone",cpu,renderer.ReadPipelineTensor("tone"));
                if(settings.Fxaa){cpu=RenderPipelineReference.Fxaa(cpu,settings.RenderWidth,settings.RenderHeight);Close(name+"-fxaa",cpu,renderer.ReadPipelineTensor("fxaa"));}
                if(model is not null){foreach(var tensor in FsrcnnReference.Inspect(cpu,settings.RenderWidth,settings.RenderHeight,model))Close(name+"-"+tensor.Name,tensor.Values,renderer.ReadPipelineTensor("neural-"+tensor.Name));cpu=FsrcnnReference.Upscale(cpu,settings.RenderWidth,settings.RenderHeight,model);Check(name+"-trained-model-binding",frame.ModelHash==model.WeightSha256&&frame.Graph.Passes.Count(p=>p.Id.StartsWith("neural-conv",StringComparison.Ordinal))==5&&!frame.Graph.Passes.Any(p=>p.Id=="scale-pass"),"Pinned real weights / five GPU learned layers / separate conventional fallback.");}
                else cpu=RenderPipelineReference.Bilinear(cpu,settings.RenderWidth,settings.RenderHeight,settings.OutputWidth,settings.OutputHeight);
                Close(name+"-scale",cpu,renderer.ReadPipelineTensor("scaled"));var rgba=RenderPipelineReference.ToRgba8(cpu,settings.OutputWidth,settings.OutputHeight);Check(name+"-final",rgba.Zip(frame.ColorRgba,(a,b)=>Math.Abs(a-b)).Max()<=2,"Frozen channel tolerance2.");
                var second=renderer.CapturePipeline(input);Check(name+"-repeat",second.ColorRgba.SequenceEqual(frame.ColorRgba),"Repeated frame and buffer transitions preserve exact output.");second.Graph.Passes[0].Accesses[0]=new("invalid","compute-read");Array.Clear(second.Graph.Barriers);Array.Clear(second.Graph.Resources);var held=renderer.CapturePipeline(input);Check(name+"-public-copy-isolation",held.ColorRgba.SequenceEqual(frame.ColorRgba)&&held.Graph.Resources.All(r=>r is not null),"Returned nested Graph arrays cannot mutate private cached plan.");var uiInput=input with{Ui=[new(0,0,.25f,.25f,new(0,1,0,1))]};var ui=renderer.CapturePipeline(uiInput);Check(name+"-ui-final",ui.ColorRgba[0]==0&&ui.ColorRgba[1]==255&&ui.ColorRgba[2]==0,"UI composed after FXAA/scaling.");Reject(name+"-legacy-separate",()=>renderer.Capture(input));
            }
        }
        finally{if(renderer is not null){renderer.Dispose();var resources=renderer.Resources();Check(name+"-dispose",resources.Live==0&&resources.AllocationBytes==0,"Owned native resources returned after idle/fence.");report.Teardowns.Add(resources);}}
    }
    private static void Close(string name,float[] expected,float[] actual){float max=expected.Length==actual.Length?expected.Zip(actual,(a,b)=>MathF.Abs(a-b)).Max():float.PositiveInfinity;Check(name,actual.All(float.IsFinite)&&max<=.003f,"Frozen float abs tolerance0.003; max="+max.ToString("R",System.Globalization.CultureInfo.InvariantCulture));}
    private static void ModelChecks(FsrcnnModel model,string package,string? oracle,string output)
    {
        Check("model-real-weight-count",model.WeightData().Length==1622&&model.Layers.Length==5,"Pinned trained upstream frozen constants; not identity/fake inference.");
        var copy=model.WeightData();float original=copy[0];copy[0]=999;Check("model-private-weights",model.WeightData()[0]==original,"Public upload copies cannot mutate validated model.");var layers=model.Layers;layers[0]=layers[0] with{KernelSize=999};Check("model-private-layers",model.Layers[0].KernelSize==5,"Public metadata array isolation.");
        Reject("neural-overshape",()=>FsrcnnReference.Upscale(new float[4],257,1,model));Reject("neural-nonfinite",()=>FsrcnnReference.Upscale([float.NaN,0,0,1],1,1,model));
        if(oracle is null)throw new RenderContractException("NEURAL_ORACLE_REQUIRED");byte[] oracleBytes=File.ReadAllBytes(oracle);File.WriteAllBytes(Path.Combine(output,"oracle.json"),oracleBytes);using var doc=JsonDocument.Parse(oracleBytes);var root=doc.RootElement;Check("oracle-original-binding",root.GetProperty("originalSha256").GetString()==model.OriginalSha256&&root.GetProperty("weightSha256").GetString()==model.WeightSha256,"Original frozen GraphDef interpreter uses identical source weights.");
        int w=root.GetProperty("inputWidth").GetInt32(),h=root.GetProperty("inputHeight").GetInt32();float[] input=root.GetProperty("inputRgba").EnumerateArray().Select(v=>v.GetSingle()).ToArray();Close("oracle-learned-luminance",root.GetProperty("expectedLearnedY").EnumerateArray().Select(v=>v.GetSingle()).ToArray(),FsrcnnReference.InferLuminance(input,w,h,model));Close("oracle-rgb-adapter",root.GetProperty("expectedRgba").EnumerateArray().Select(v=>v.GetSingle()).ToArray(),FsrcnnReference.Upscale(input,w,h,model));
        var actual=FsrcnnReference.Inspect(input,w,h,model);int index=0;foreach(var tensor in root.GetProperty("layers").EnumerateArray()){Check("oracle-layer-name-"+index,actual[index].Name==tensor.GetProperty("name").GetString(),"Separate graph interpreter layer identity.");Close("oracle-layer-"+index,tensor.GetProperty("values").EnumerateArray().Select(v=>v.GetSingle()).ToArray(),actual[index].Values);index++;}
        string rejection=Path.Combine(output,"model-rejection");Directory.CreateDirectory(rejection);string source=Path.GetDirectoryName(Path.GetFullPath(package))!;foreach(string file in new[]{"original.pb","LICENSE","upstream-fsrcnn.py.txt","weights.f32"})File.Copy(Path.Combine(source,file),Path.Combine(rejection,file));string originalJson=File.ReadAllText(package);string rejectedPackage=Path.Combine(rejection,"package.json");
        var changed=System.Text.Json.Nodes.JsonNode.Parse(originalJson)!;changed["scale"]=3;File.WriteAllText(rejectedPackage,changed.ToJsonString());Reject("model-unsupported-scale",()=>FsrcnnModel.Load(rejectedPackage));
        changed=System.Text.Json.Nodes.JsonNode.Parse(originalJson)!;changed["conversion"]!["operations"]![0]="UnknownOp";File.WriteAllText(rejectedPackage,changed.ToJsonString());Reject("model-unsupported-op",()=>FsrcnnModel.Load(rejectedPackage));
        changed=System.Text.Json.Nodes.JsonNode.Parse(originalJson)!;changed["layers"]![0]!["outputChannels"]=100000;File.WriteAllText(rejectedPackage,changed.ToJsonString());Reject("model-overshape-package",()=>FsrcnnModel.Load(rejectedPackage));
        File.WriteAllText(rejectedPackage,originalJson);byte[] corrupt=File.ReadAllBytes(Path.Combine(rejection,"weights.f32"));corrupt[0]^=1;File.WriteAllBytes(Path.Combine(rejection,"weights.f32"),corrupt);Reject("model-corrupt-weight-hash",()=>FsrcnnModel.Load(rejectedPackage));
    }
    private static void QualityComparison(ForwardShaderPaths paths,RenderPipelineShaderPaths effects,FsrcnnModel model,string output,PipelineReport report)
    {
        var input=Input(report.BuildHash);byte[] reference;using(var high=new ForwardRenderer(paths,new(256,256,256,256),effects)){reference=high.CapturePipeline(input).ColorRgba;PngCapture.Write(Path.Combine(output,"quality-reference.png"),reference,256,256);high.Dispose();Check("quality-reference-dispose",high.Resources().Live==0,"Reference resources returned.");report.Teardowns.Add(high.Resources());}
        foreach(bool neural in new[]{false,true})
        {
            using var renderer=new ForwardRenderer(paths,new(128,128,256,256),effects,neural?model:null);for(int i=0;i<3;i++)renderer.CapturePipeline(input);var gpu=new List<double>();var whole=new List<double>();PipelineFrameCapture? frame=null;
            for(int i=0;i<10;i++){var clock=System.Diagnostics.Stopwatch.StartNew();frame=renderer.CapturePipeline(input);whole.Add(clock.Elapsed.TotalMilliseconds);if(frame.PassTimings.All(p=>p.GpuMilliseconds.HasValue))gpu.Add(frame.PassTimings.Sum(p=>p.GpuMilliseconds!.Value));}
            double squared=0;for(int i=0;i<reference.Length;i++)if(i%4!=3){double d=(frame!.ColorRgba[i]-reference[i])/255.0;squared+=d*d;}double mse=squared/(256*256*3);gpu.Sort();whole.Sort();string name=neural?"neural":"bilinear";PngCapture.Write(Path.Combine(output,"quality-"+name+".png"),frame!.ColorRgba,256,256);
            report.Quality.Add(new(name,mse,mse>0?10*Math.Log10(1/mse):null,gpu.Count==10?gpu[9]:null,whole[9],frame.Resources.PeakAllocationBytes,Hash(frame.ColorRgba),frame.ModelHash,"Single held-out engine quad image versus native256 render; not a natural-image dataset/quality guarantee. Three warmup+ten samples, p95 nearest-rank=sample10. GPU pass timestamps and whole API wall time separate; no files inside timed captures. Owned allocation includes host-visible GPU buffers, not driver memory."));renderer.Dispose();Check("quality-"+name+"-dispose",renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0,"Owned resources returned.");report.Teardowns.Add(renderer.Resources());
        }
        Check("conventional-fallback",report.Quality.Count==2&&report.Quality[0].ModelHash is null&&report.Quality[1].ModelHash==model.WeightSha256,"The same pipeline works without learned weights; Neural opt-in.");
    }
    private static void LegacyGpu(string shaders,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"forward.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));using var renderer=new ForwardRenderer(paths);var frame=renderer.Capture(Input(report.BuildHash));Check("legacy-full-capture",frame.Width==256&&frame.Height==256&&frame.ColorRgba.Length==262144&&frame.Depth.Length==65536&&frame.ObjectIds.Length==65536&&frame.Graph.Passes.Length==4,"Existing full-plane API retains 256ﾂｲ/four-pass contract.");renderer.Dispose();Check("legacy-dispose",renderer.Resources().Live==0,"Legacy owned resources returned.");report.Teardowns.Add(renderer.Resources());
    }
}
internal sealed record PipelineCheck(string Name,bool Passed,string Detail);
internal sealed record PipelineCommandResult(string Status,string OutputDirectory,string ReportPath,string? ModelHash,string? Failure);
internal sealed record PipelineFile(string Path,string Sha256);
internal sealed record PipelineCaptureSummary(string Name,int RenderWidth,int RenderHeight,int OutputWidth,int OutputHeight,string ColorSha256,RenderPipelineSettings Settings,ForwardBinding Binding,CompiledRenderGraph Graph,ForwardPassTiming[] Timings,ForwardBarrierExecution[] Barriers,ForwardGpuTimestamp[] Timestamps,ForwardNativeResources Resources){public string? ModelHash{get;init;} public ColorHistoryState[] History{get;init;}=[]; public RenderViewObservation? View{get;init;} public MaterialProgramObservation[] MaterialPrograms{get;init;}=[];}
internal sealed record PipelineModelIdentity(string ModelId,string WeightSha256,string OriginalSha256,string PackageSha256,int Scale,FsrcnnLayer[] Layers);
internal sealed record PipelineQuality(string Mode,double MeanSquaredError,double? PsnrDb,double? GpuP95Milliseconds,double WholeCaptureP95Milliseconds,long PeakOwnedAllocationBytes,string ColorSha256,string? ModelHash,string Scope);
internal sealed class PipelineReport
{
    public string Status{get;set;}="failed";public string? Failure{get;set;}public string GpuStatus{get;set;}="unverified";
    public string Runtime{get;set;}="";public int ProcessId{get;set;}public string HostPath{get;set;}="";public string HostSha256{get;set;}="";public string BuildHash{get;set;}="";
    public PipelineFile[] BuildFiles{get;set;}=[];public PipelineFile[] ShaderFiles{get;set;}=[];public VulkanDeviceInfo? Device{get;set;}
    public PipelineModelIdentity? Model{get;set;}public List<PipelineQuality> Quality{get;}=[];
    public PipelineCheck[] Checks{get;set;}=[];public List<PipelineCaptureSummary> Captures{get;}=[];public List<ForwardNativeResources> Teardowns{get;}=[];
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(PipelineReport))]
[JsonSerializable(typeof(RenderPipelineSettings))]
[JsonSerializable(typeof(PipelineCommandResult))]
[JsonSerializable(typeof(PipelineDemoState))]
internal sealed partial class PipelineJson:JsonSerializerContext;
