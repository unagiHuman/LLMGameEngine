using System.Numerics;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    // The catalog groups public members as Owner.First/Second. Callers use nameof for actual APIs;
    // match an exact owner and member rather than requiring a particular grouping or a substring.
    private static bool CatalogDeclaresApi(RenderingAuthoringContract contract, string owner, params string[] members)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        string prefix = owner + ".";
        foreach (string api in contract.PublicApi)
        {
            if (!api.StartsWith(prefix, StringComparison.Ordinal)) continue;
            foreach (string member in api[prefix.Length..].Split('/'))
            {
                int arguments = member.IndexOf('(');
                declared.Add(arguments < 0 ? member : member[..arguments]);
            }
        }
        return members.All(declared.Contains);
    }

    internal static void AuthoringCatalogCpuChecks()
    {
        string missingShader=Path.Combine(Path.GetTempPath(),"sdk-missing-"+Guid.NewGuid().ToString("N")+".spv");
        try { _=SpirvAsset.Read(missingShader,5); throw new InvalidOperationException("Missing SPIR-V was accepted."); }
        catch(InvalidDataException error) { Check("catalog-missing-spirv-path",error.Message.StartsWith("SPIRV_SIZE:",StringComparison.Ordinal)
            &&error.Message.Contains(Path.GetFullPath(missingShader),StringComparison.Ordinal),"Missing fixed shader retains SPIRV_SIZE and reports its path."); }
        string json=ShaderCommands.AuthoringCatalogJson();using var all=JsonDocument.Parse(json);var root=all.RootElement;
        var entries=root.GetProperty("entries").EnumerateArray().ToArray();
        Check("catalog-version-bounded",root.GetProperty("schemaVersion").GetInt32()==1&&root.GetProperty("apiVersion").GetString()==RenderingAuthoringCatalog.ApiVersion&&Encoding.UTF8.GetByteCount(json)<32768,
            "The small contract registry is versioned and bounded; UTF8 bytes="+Encoding.UTF8.GetByteCount(json));
        Check("catalog-stable-unique-ids",entries.Select(e=>e.GetProperty("id").GetString()).Distinct(StringComparer.Ordinal).Count()==entries.Length&&entries.All(e=>e.GetProperty("documentation").GetArrayLength()>0&&e.GetProperty("exampleCode").GetString() is {Length:>0}),
            "Every registered contract has a stable unique ID, an example scope and local reference.");
        using var visual=JsonDocument.Parse(ShaderCommands.AuthoringCatalogJson(layer:"visual"));
        var visualEntries=visual.RootElement.GetProperty("entries").EnumerateArray().ToArray();
        string[] visualIds=["visual.ocean","visual.water","visual.sky","visual.cloud","visual.fog","visual.bloom","visual.taa"];
        Check("catalog-visual-layer-discovery",root.GetProperty("additionalLayerCommand").GetString()=="--shader catalog --layer visual"
            &&visualEntries.Select(e=>e.GetProperty("id").GetString()).SequenceEqual(visualIds)
            &&Encoding.UTF8.GetByteCount(visual.RootElement.GetRawText())<8192
            &&visualIds.All(id=>{using var detail=JsonDocument.Parse(ShaderCommands.AuthoringCatalogJson(id));var e=detail.RootElement.GetProperty("entries")[0];return e.GetProperty("exampleCode").GetString() is {Length:>0}&&e.GetProperty("unsupported").GetArrayLength()>0;}),
            "The bounded overview points to a focused layer; all visual entries retain full examples and diagnostics by ID.");
        using var selected=JsonDocument.Parse(ShaderCommands.AuthoringCatalogJson("pipeline.numeric-buffer"));
        Check("catalog-local-context",selected.RootElement.GetProperty("entryCount").GetInt32()==1&&selected.RootElement.GetProperty("entries")[0].GetProperty("id").GetString()=="pipeline.numeric-buffer"&&Encoding.UTF8.GetByteCount(selected.RootElement.GetRawText())<8192,
            "A caller obtains one relevant contract rather than the entire API description.");
        var completeBuffer=selected.RootElement.GetProperty("entries")[0];
        var numericContract=RenderingAuthoringCatalog.Get("pipeline.numeric-buffer");
        Check("catalog-ocean-surface-api",CatalogDeclaresApi(numericContract,nameof(OceanSurfaceRecipe),nameof(OceanSurfaceRecipe.SampleParameter))
            &&CatalogDeclaresApi(numericContract,nameof(OceanSurfaceAuthoring),nameof(OceanSurfaceAuthoring.BlendHorizontal),nameof(OceanSurfaceAuthoring.SetWorldHeight),nameof(OceanSurfaceAuthoring.AddWorldHeight),nameof(OceanSurfaceAuthoring.Normal),nameof(OceanSurfaceAuthoring.HorizontalJacobian))
            &&CatalogDeclaresApi(numericContract,nameof(OceanGeometrySurfaceSampling),nameof(OceanGeometrySurfaceSampling.SampleRenderedSurface),nameof(OceanGeometrySurfaceSampling.Interpolate)),
            "The current common recipe and explicit rendered-triangle sampler are discoverable in the numeric contract.");
        var summaryBuffer=entries.Single(e=>e.GetProperty("id").GetString()=="pipeline.numeric-buffer");
        Check("catalog-summary-complete-disclosure",!summaryBuffer.GetProperty("publicApiComplete").GetBoolean()
            &&summaryBuffer.GetProperty("publicApiCount").GetInt32()==RenderingAuthoringCatalog.Get("pipeline.numeric-buffer").PublicApi.Length
            &&summaryBuffer.GetProperty("apiDetailsCommand").GetString()=="--shader catalog --id pipeline.numeric-buffer"
            &&completeBuffer.GetProperty("publicApiComplete").GetBoolean()
            &&completeBuffer.GetProperty("publicApi").EnumerateArray().Select(v=>v.GetString()).SequenceEqual(RenderingAuthoringCatalog.Get("pipeline.numeric-buffer").PublicApi),
            "Overview explicitly discloses summarized APIs and preserves every registered method in the complete --id contract.");
        Check("catalog-summary-api-bound",entries.All(entry=>
        {
            var contract=RenderingAuthoringCatalog.Get(entry.GetProperty("id").GetString()!);
            var expected=contract.PublicApi.Length>2?contract.PublicApi.Take(1).Concat(contract.PublicApi.TakeLast(1)):contract.PublicApi;
            return entry.GetProperty("publicApi").GetArrayLength()<=2
                &&entry.GetProperty("publicApi").EnumerateArray().Select(value=>value.GetString()).SequenceEqual(expected)
                &&entry.GetProperty("publicApiComplete").GetBoolean()==(contract.PublicApi.Length<=2)
                &&entry.GetProperty("unsupported").EnumerateArray().Select(value=>value.GetString()).SequenceEqual(contract.Unsupported);
        }),"Overview keeps at most two API names, discloses omissions and retains every unsupported case.");
        Check("catalog-summary-scope-disclosure",entries.All(entry=>
        {
            var contract=RenderingAuthoringCatalog.Get(entry.GetProperty("id").GetString()!);bool shortScope=contract.ExampleScope.Length>128;
            return shortScope?entry.GetProperty("exampleScopeComplete").GetBoolean()==false&&entry.GetProperty("exampleScopeDetailsCommand").GetString()=="--shader catalog --id "+contract.Id
                :entry.GetProperty("exampleScope").GetString()==contract.ExampleScope;
        })&&completeBuffer.GetProperty("exampleScope").GetString()==RenderingAuthoringCatalog.Get("pipeline.numeric-buffer").ExampleScope,
            "Long example summaries disclose their complete local contract without deleting scope or limitations.");
        Check("catalog-summary-documentation-disclosure",entries.All(entry=>
        {
            var contract=RenderingAuthoringCatalog.Get(entry.GetProperty("id").GetString()!);bool shortened=contract.Documentation.Length>4;
            return entry.GetProperty("documentation").EnumerateArray().Select(value=>value.GetString()).SequenceEqual(shortened?contract.Documentation.Take(2):contract.Documentation)
                &&(shortened?entry.GetProperty("documentationComplete").GetBoolean()==false
                    &&entry.GetProperty("documentationCount").GetInt32()==contract.Documentation.Length
                    &&entry.GetProperty("documentationDetailsCommand").GetString()=="--shader catalog --id "+contract.Id
                    :!entry.TryGetProperty("documentationComplete",out _));
        })&&completeBuffer.GetProperty("documentation").EnumerateArray().Select(value=>value.GetString()).SequenceEqual(RenderingAuthoringCatalog.Get("pipeline.numeric-buffer").Documentation),
            "Long documentation summaries disclose their omitted references; full --id retains every registered reference.");
        using var selectedImage=JsonDocument.Parse(ShaderCommands.AuthoringCatalogJson("resource.image"));
        var imageContract=RenderingAuthoringCatalog.Get("resource.image");
        Check("catalog-image-resource-registration",selectedImage.RootElement.GetProperty("entryCount").GetInt32()==1&&Encoding.UTF8.GetByteCount(selectedImage.RootElement.GetRawText())<8192&&
            imageContract.PublicApi.Contains("ColorPipelineBuilder.Image")&&imageContract.PublicApi.Contains("ForwardRenderer.ReadPipelineImage")&&imageContract.RequiredCapabilities.Contains("sampled-image-v1")&&
            imageContract.Limits.Single(l=>l.Name=="images").Value==8&&imageContract.Limits.Single(l=>l.Name=="extended-passes").Value==24&&RenderingAuthoringCatalog.ColorPlanSchemaVersion==36,
            "The new Image producer, retained readback, Device capability and explicit capacity limits are available as bounded local context.");
        var buffer=RenderingAuthoringCatalog.Get("pipeline.numeric-buffer");var material=RenderingAuthoringCatalog.Get("material.program-binding");
        var vfx=RenderingAuthoringCatalog.Get("vfx.gpu-burst");
        using var selectedVfx=JsonDocument.Parse(ShaderCommands.AuthoringCatalogJson("vfx.gpu-burst"));
        var completeVfx=selectedVfx.RootElement.GetProperty("entries")[0];
        Check("catalog-vfx-burst-discovery",entries.Any(entry=>entry.GetProperty("id").GetString()=="vfx.gpu-burst")
            &&vfx.PublicApi.Contains("GpuParticleAuthoring.BuildBurst")&&vfx.PublicApi.Contains("GpuParticleAuthoring.CreateMesh")
            &&vfx.PublicApi.Contains("GpuParticleAuthoring.EmissiveMaterial")&&vfx.PublicApi.Contains("GpuParticleBurstComposition.WithTime")
            &&vfx.PublicApi.Contains("ForwardMaterial.Blend")&&vfx.PublicApi.Contains(nameof(ForwardMaterialBlend))
            &&vfx.RequiredCapabilities.Contains("compute-geometry-history-v1")&&vfx.RequiredCapabilities.Contains("forward-additive-hdr-v1")
            &&vfx.Limits.Single(limit=>limit.Name=="numericHistories").Value==2&&vfx.Limits.Single(limit=>limit.Name=="geometryPlanSchema").Value==25
            &&vfx.ExampleScope.Contains("Fixed tetrahedra",StringComparison.Ordinal)&&vfx.ExampleScope.Contains("load cold",StringComparison.Ordinal)
            &&vfx.Unsupported.Contains("Forward GPU2")&&vfx.Unsupported.Contains("billboard")&&vfx.Unsupported.Any(value=>value.Contains("indirect",StringComparison.Ordinal))
            &&completeVfx.GetProperty("publicApiComplete").GetBoolean()
            &&completeVfx.GetProperty("publicApi").EnumerateArray().Select(value=>value.GetString()).SequenceEqual(vfx.PublicApi)
            &&Encoding.UTF8.GetByteCount(selectedVfx.RootElement.GetRawText())<8192,
            "The bounded tetrahedral GPU burst, two numerical Histories, conditional JSON25, HDR Additive and cold save policy are discoverable; unsupported VFX routes remain explicit.");
        var packedContract=RenderingAuthoringCatalog.Get("pipeline.history");
        Check("catalog-packed-surface-history",packedContract.PublicApi.Contains("PackedTemporalSurfaceHistory.Record/ReprojectMotion/Encode/Decode")
            &&CatalogDeclaresApi(packedContract,nameof(TemporalSurfaceHistoryAuthoring),nameof(TemporalSurfaceHistoryAuthoring.Build))&&packedContract.PublicApi.Contains("TemporalSurfaceHistoryComposition.WithOptions")
            &&packedContract.Limits.Single(l=>l.Name=="histories").Value==4&&packedContract.Documentation.Contains("spec/foam-motion-console-v1.md"),
            "One packed Surface keeps exact32bit ID and explicit normal error; foam/vertices/Surface/HDR stay within four histories through public C#.");
        Check("catalog-ocean-priority-discovery",buffer.PublicApi.Contains("OceanCascadeAuthoring.Build")&&buffer.PublicApi.Contains("OceanGeometryAuthoring.Build")
            &&buffer.PublicApi.Contains("OceanEnvironmentReflectionAuthoring.Build")&&buffer.PublicApi.Contains("WorldBathymetryAuthoring.Bind/AttenuateSurface/ShoreFoamSource")
            &&buffer.PublicApi.Contains("UnderwaterAuthoring.Build")&&buffer.PublicApi.Contains("OceanInteractionAuthoring.Build")
            &&RenderingAuthoringCatalog.Get("pipeline.history").PublicApi.Contains("GeometryDeformationMotionAuthoring.Build")
            &&RenderingAuthoringCatalog.Get("pipeline.history").PublicApi.Contains("TemporalAntiAliasing.ResolveMotion/ResolveSurface")
            &&RenderingAuthoringCatalog.Get("pipeline.surface-data").PublicApi.Contains("RenderDeferredOutputs.Attachment"),
            "Ocean modifiers, reflection, coast, underwater, interactions and exact deformation Motion/Temporal are discoverable through the same bounded registry.");
        var billboard=RenderingAuthoringCatalog.Get("vfx.gpu-billboard");
        Check("catalog-fire-appearance-discovery",billboard.PublicApi.Contains("GpuBillboardShapeOptions")
            &&billboard.PublicApi.Contains("RenderScalarCurve4")&&billboard.PublicApi.Contains("GpuBillboardAppearanceOptions")
            &&billboard.PublicApi.Contains("GpuBillboardAppearanceAuthoring.Material")
            &&billboard.Documentation.Contains("spec/vfx-fire-appearance-v1.md"),
            "Explicit bounded lifetime shape, color, opacity and HDR radiance recipes are discoverable alongside the original sprite APIs.");
        Check("catalog-transparent-direct-discovery",billboard.PublicApi.Contains("TransparentTemporalHistoryAuthoring.Build/BuildFromImage")
            &&billboard.Documentation.Contains("spec/vfx-transparent-layer-direct-v1.md")
            &&packedContract.PublicApi.Contains("TemporalAntiAliasing.ResolveSurfaceSampled")
            &&packedContract.Limits.Single(l=>l.Name=="histories").Value==4&&RenderingAuthoringCatalog.ColorPlanSchemaVersion==36,
            "Explicit transparent-image resolve is discoverable alongside legacy import, with four histories and the existing Plan schema.");
        Check("catalog-world-foam-large-fft-clock",buffer.PublicApi.Contains("WaterFoamAuthoring.Build/SlopeSource/BuildCoast/JacobianSource/WorldJacobianSource")&&buffer.PublicApi.Any(api=>api is "OceanFftSettings.GridResolution" or "OceanFftSettings.GridResolution/ButterflyStagesPerPass")
            &&RenderingAuthoringCatalog.Get("pipeline.history").PublicApi.Contains("RenderShaderBuilder.HistoryClockUniform"),"World foam and Clock role are discoverable; fixed dispatch/pass/history budgets remain.");
        Check("catalog-compute-geometry-discovery",buffer.PublicApi.Contains("ColorPipelineBuilder.GeometryVertices")
            &&buffer.PublicApi.Contains("ColorPipelinePlan.InspectGeometryInputs")&&buffer.PublicApi.Contains("ForwardRenderer.InspectGeometryValidation")
            &&buffer.PublicApi.Contains("OceanWaveAuthoring.Build")&&buffer.Stages.Contains("Geometry")
            &&buffer.ExampleScope.Contains("Geometry:compute-geometry-v1",StringComparison.Ordinal)
            &&buffer.Documentation.Contains("spec/compute-geometry-and-ocean-v1.md"),
            "The generic vertex bridge, actual buffer/producer receipt and wave helper are discoverable with a conditional capability.");
        Check("catalog-numeric-texel-load",buffer.PublicApi.Contains("ShaderGraphBuilder.LoadBufferTexel")&&buffer.Stages.Contains("Color")
            &&buffer.Documentation.Contains("spec/atmosphere-background-and-cloud-lighting-v1.md"),
            "Raw integer-coordinate storage texel loads are discoverable for Color/Compute using the existing descriptor contract.");
        Check("catalog-buffer-material-boundary",buffer.ResourceKinds.Contains("storageBuffer")&&buffer.Stages.Contains("Compute")&&material.ResourceKinds.Contains("storageBuffer")
            &&material.PublicApi.Contains("MaterialProgramBinding.WithFields")&&material.RequiredCapabilities.Contains(MaterialShaderAuthoring.FieldCapability)
            &&material.Limits.Single(l=>l.Name=="fields").Value==4&&material.Unsupported.Any(s=>s.Contains("field Forward",StringComparison.Ordinal)),
            "Fixed retained numeric fields are discoverable for Material Fragment with explicit fused Deferred scope and limits; unsupported Forward paths remain explicit.");
        Check("catalog-material-stage",material.Stages.SequenceEqual(new[]{"Fragment"}),"User Material Uniform/Texture bindings are Fragment Surface inputs; Vertex uses the existing fixed position contract.");
        var shadowContract=RenderingAuthoringCatalog.Get("material.directional-shadow");
        Check("catalog-water-fft-layer-discovery",buffer.PublicApi.Contains("OceanFftAuthoring.Build/BuildForHeightRms")&&CatalogDeclaresApi(buffer,nameof(WaterSurfaceAuthoring),nameof(WaterSurfaceAuthoring.Build))
            &&buffer.Documentation.Contains("spec/water-surface-and-fft-v1.md")&&RenderingAuthoringCatalog.Get("development.authoring-job").PublicApi.Contains("RenderDeferredOutputs.Lighting/Layers")
            &&RenderingAuthoringCatalog.Get("development.authoring-job").Limits.Single(l=>l.Name=="sameViewLayers").Value==1,
            "FFT/optics and generic selected same-view colour/depth layer are discoverable with explicit limits.");
        var deferredAuthoring=RenderingAuthoringCatalog.Get("development.authoring-job");
        Check("catalog-gbuffer-half-discovery",deferredAuthoring.PublicApi.Contains("RenderGBufferLayout.StandardHalf")
            &&deferredAuthoring.PublicApi.Contains(nameof(RenderGBufferAttachmentFormat))
            &&deferredAuthoring.PublicApi.Contains("RenderGBufferAttachment.StorageFormat/BytesPerPixel")
            &&deferredAuthoring.ExampleScope.Contains("half<=65504",StringComparison.Ordinal)
            &&deferredAuthoring.ExampleScope.Contains("raw normals quantized",StringComparison.Ordinal)
            &&RenderingAuthoringCatalog.Get("pipeline.surface-data").Outputs.Contains("RGBA32F; G-buffer16F"),
            "Half attachment selection, actual byte size and raw quantized guide precision are discoverable without changing default storage.");
        var fullGBuffer=RenderGBufferLayout.Standard;var halfGBuffer=RenderGBufferLayout.StandardHalf;
        long fullWaterBytes=2*fullGBuffer.LogicalBytes(1920,1080)+3*1920L*1080*16;
        long halfWaterBytes=2*halfGBuffer.LogicalBytes(1920,1080)+3*1920L*1080*16;
        Check("catalog-gbuffer-half-known-memory",fullGBuffer.Version==1&&halfGBuffer.Version==2
            &&fullGBuffer.Attachments.All(a=>a.StorageFormat==RenderGBufferAttachmentFormat.Rgba32Float&&a.BytesPerPixel==16)
            &&halfGBuffer.Attachments.All(a=>a.StorageFormat==RenderGBufferAttachmentFormat.Rgba16Float&&a.BytesPerPixel==8)
            &&halfGBuffer.ObjectIdFormat==fullGBuffer.ObjectIdFormat&&halfGBuffer.DepthMeaning==fullGBuffer.DepthMeaning
            &&fullWaterBytes==331776000&&halfWaterBytes==232243200
            &&fullWaterBytes>RenderDeferredPipelineDefinition.MaximumMemoryBudget&&halfWaterBytes<RenderDeferredPipelineDefinition.MaximumMemoryBudget
            &&RenderDeferredPipelineDefinition.DefaultMemoryBudget==64L*1024*1024,
            "At 1080p, two Surface sets and three HDR planes use 316.40625 MiB in float32 versus 221.484375 MiB in half; existing budgets and ID/depth precision remain unchanged. Binding and diagnostic allocations are separate.");
        float halfDiagonal=(float)(Half)(1f/MathF.Sqrt(3f));float halfNormalSquared=3*halfDiagonal*halfDiagonal;
        Check("catalog-gbuffer-half-known-precision",MathF.Abs(halfNormalSquared-1)>.0005f&&MathF.Abs(halfNormalSquared-1)<.002f
            &&Half.IsFinite((Half)65504f)&&!Half.IsFinite((Half)70000f),
            "An independently rounded diagonal demonstrates half normal quantization beyond the float32 guard; 65504 remains finite while a finite float32 value of 70000 overflows half storage.");
        // Version/schema/size are checked independently by catalog-version-bounded above.
        // Directional Shadow remains valid when unrelated authoring APIs advance the catalog version.
        Check("catalog-directional-shadow-registration",
            shadowContract.ResourceKinds.SequenceEqual(new[]{RenderShadowSampling.Kind,RenderShadowSampling.CascadeKind,RenderShadowSampling.InterpolatedKind,RenderShadowSampling.InterpolatedCascadeKind})&&shadowContract.Stages.Contains("G-buffer Lighting Compute")&&
            shadowContract.RequiredCapabilities.Contains(RenderShadowSampling.CascadeCapability)&&shadowContract.PublicApi.Contains("RenderAuthoringComposer.DirectionalShadow/DirectionalCascades")&&
            shadowContract.PublicApi.Contains("ShaderGraphBuilder.ShadowVisibility")&&shadowContract.PublicApi.Contains("ColorSampleBinding.Shadow")&&shadowContract.Stages.Contains("Color")&&shadowContract.Stages.Contains("Compute")&&shadowContract.Unsupported.Contains("MATERIAL_SHADOW_LIGHT")&&
            shadowContract.Limits.Single(l=>l.Name=="cascades").Value==RenderDirectionalShadow.MaximumCascades&&
            shadowContract.Limits.Single(l=>l.Name=="maximumSize").Value==RenderDirectionalShadow.MaximumSize&&
            shadowContract.Limits.Single(l=>l.Name=="cascadeParameters").Value==RenderDirectionalShadow.CascadeParameterBytes,
            "The registered named producer, Fragment visibility, actual bounds and repair Codes match the public Directional Shadow contract.");
        using var selectedShadow=JsonDocument.Parse(ShaderCommands.AuthoringCatalogJson("material.directional-shadow"));
        Check("catalog-shadow-local-context",selectedShadow.RootElement.GetProperty("entryCount").GetInt32()==1&&Encoding.UTF8.GetByteCount(selectedShadow.RootElement.GetRawText())<8192,
            "Named Shadow creation and repair can be requested as bounded local context.");
        var fogContract=RenderingAuthoringCatalog.Get("volume.fog");var probeContract=RenderingAuthoringCatalog.Get("material.specular-probe");
        var historyContract=RenderingAuthoringCatalog.Get("pipeline.history");
        Check("catalog-cloud-followup-discovery", fogContract.PublicApi.Contains("CloudGroundShadowAuthoring.Build")
            &&fogContract.PublicApi.Contains("CloudGroundShadowComposition.WithSource")&&fogContract.PublicApi.Contains("CloudTemporalAuthoring.Build")
            &&fogContract.PublicApi.Contains("AtmospherePipelineAsset.Create/Load/Save/ApplySun")
            &&fogContract.Documentation.Contains("spec/development-atmosphere-and-cloud-v1.md")
            &&CatalogDeclaresApi(historyContract,nameof(RenderPreviousViewShader),nameof(RenderPreviousViewShader.Project))
            &&historyContract.PublicApi.Contains("ColorPipelineBuilder.NumericHistory(id,extent,initial)")
            &&historyContract.Limits.Single(l=>l.Name=="histories").Value==4,
            "Selected-Sun ground shadow, explicit static-world cloud History and complete Console atmosphere assets are discoverable without increasing profile limits.");
        Check("catalog-compute-pair-conditional-capability",buffer.PublicApi.Contains(nameof(RenderShaderBuilder)+"."+nameof(RenderShaderBuilder.BuildComputePair))
            &&buffer.PublicApi.Contains(nameof(RenderComputeOutputBinding))
            &&CatalogDeclaresApi(buffer,nameof(ColorPipelineBuilder),nameof(ColorPipelineBuilder.ComputePair))
            &&buffer.PublicApi.Contains(nameof(RenderAuthoringComposer)+"."+nameof(RenderAuthoringComposer.ComputePair))
            &&buffer.RequiredCapabilities.SequenceEqual(new[]{"numeric-compute-v1","buffer-copy-v1"})
            &&buffer.ExampleScope.Contains("Pair:"+ComputeShaderAuthoring.PairCapability,StringComparison.Ordinal)
            &&buffer.Documentation.Contains("spec/render-60fps-priority-v1.md"),
            "The two named output APIs are discoverable; paired capability is conditional and the single-output requirements stay unchanged.");
        Check("catalog-render-throughput-opt-in-discovery",fogContract.PublicApi.Contains(nameof(VolumeTransportResolutionOptions)+"."+nameof(VolumeTransportResolutionOptions.UseComputePair))
            &&RenderingAuthoringCatalog.Get("screen-space.effects").PublicApi.Contains(nameof(ScreenSpaceEffectsOptions)+"."+nameof(ScreenSpaceEffectsOptions.ReuseSpatialCenterFetches))
            &&RenderingAuthoringCatalog.Get("scene.forward").PublicApi.Contains(nameof(ForwardRenderer)+"."+nameof(ForwardRenderer.InspectCpuPreparation))
            &&!new VolumeTransportResolutionOptions().UseComputePair&&!new ScreenSpaceEffectsOptions(ColorPipelineBuilder.DefaultStorageBufferBudget).ReuseSpatialCenterFetches,
            "Paired volume evaluation, shared spatial center fetches and exact CPU preparation observations have public discovery paths; the shader recipe options remain opt-in.");
        var sceneContract=RenderingAuthoringCatalog.Get("scene.forward");var sceneValidation=new RenderSceneBuilder().InspectValidation();
        Check("catalog-scene-validated-shared-discovery",sceneContract.PublicApi.Contains(nameof(RenderSceneBuilder)+"."+nameof(RenderSceneBuilder.InspectValidation))
            &&sceneContract.PublicApi.Contains(nameof(ForwardRenderer)+"."+nameof(ForwardRenderer.DrawSharedGpuFrame))
            &&sceneContract.ExampleCode=="renderer.DrawSharedGpuFrame(scene.BuildFrame(binding,camera),sceneId,sequence);"
            &&sceneContract.Documentation.Contains("spec/render-60fps-priority-v1.md")
            &&sceneValidation is {VertexScans:0,VertexScanReuses:0,CachedInstances:0},
            "Builder validation observations and the typed immutable Scene shared-draw overload have public discovery; the example assumes configured GPU sharing and exact release.");
        Check("catalog-moving-camera-and-validation-discovery",sceneContract.PublicApi.Contains(nameof(RenderSceneFrame)+"."+nameof(RenderSceneFrame.Camera))
            &&sceneContract.PublicApi.Contains(nameof(RenderSceneBuilder)+"."+nameof(RenderSceneBuilder.BuildFrame)+"(directionalShadowSelectionCamera)")
            &&sceneContract.PublicApi.Contains(nameof(RenderSceneValidationObservation)+"."+nameof(RenderSceneValidationObservation.CameraHeadroomReuses)+"/"+nameof(RenderSceneValidationObservation.CameraHeadroomFallbacks))
            &&sceneValidation is {CameraHeadroomReuses:0,CameraHeadroomFallbacks:0}
            &&sceneContract.Limits.Single(l=>l.Name=="instanceCount").Value==4096,
            "The immutable raster Camera, explicit BuildFrame selection Camera and owner-local headroom proof/fallback counters are discoverable without weakening the instance limit or querying a GPU.");
        Check("catalog-deferred-submit-and-profiling-discovery",sceneContract.PublicApi.Contains(nameof(ForwardRenderer)+"."+nameof(ForwardRenderer.DeferredFrameSubmissionMode)+"/"+nameof(ForwardRenderer.IsGpuProfilingEnabled))
            &&sceneContract.Documentation.Contains("spec/render-60fps-priority-v1.md")
            &&!root.GetProperty("deviceQueried").GetBoolean(),
            "Current owner submission mode and construction-time GPU profiling enablement are discoverable APIs; catalog metadata itself does not certify their runtime values.");
        Check("catalog-volume-resolution-and-compute-reuse",fogContract.PublicApi.Contains("AtmosphereLowResolutionAuthoring.Build")&&
            fogContract.PublicApi.Contains("VolumetricCloudLowResolutionAuthoring.Build")&&fogContract.PublicApi.Contains("AtmosphereLookupAuthoring.Build/BuildReusable")&&
            fogContract.Documentation.Contains("spec/atmosphere-volume-performance-v1.md")&&buffer.PublicApi.Contains("RenderComputeUpdateMode")&&
            buffer.PublicApi.Contains("ForwardRenderer.InspectComputeReuse/ResetComputeReuse"),
            "Cached numerical generations and explicit depth-aware low-resolution transport are discoverable through the same public registry.");
        Check("catalog-atmosphere-transport-cloud",fogContract.PublicApi.Contains("AtmosphereGpuAuthoring.Build")&&
            fogContract.PublicApi.Contains("AtmosphereLookupAuthoring.Build/BuildReusable")&&fogContract.PublicApi.Contains("AtmosphereRuntimeAuthoring.TryApply/PrepareUpdate/TryCommitPrepared")&&
            fogContract.PublicApi.Contains("VolumetricCloudAuthoring.Build")&&fogContract.Documentation.Contains("spec/atmosphere-transport-v1.md")&&
            RenderingAuthoringCatalog.Get("pipeline.color").PublicApi.Contains("RenderShaderBuilder.RequireParameter"),
            "GPU transport, complete generation updates, bounded clouds and typed parameter reuse are discoverable in the bounded registry.");
        var cloudLightingSettings = new VolumetricCloudLightingLutSettings(); cloudLightingSettings.Validate();
        Check("catalog-cloud-lighting-lut-discovery",fogContract.PublicApi.Contains(nameof(VolumetricCloudLightingLutAuthoring)+"."+nameof(VolumetricCloudLightingLutAuthoring.Build))&&
            fogContract.PublicApi.Contains(nameof(VolumetricCloudLightingLutShader)+"."+nameof(VolumetricCloudLightingLutShader.Generate)+"/"+nameof(VolumetricCloudLightingLutShader.Transmittance))&&
            fogContract.PublicApi.Contains(nameof(VolumetricCloudLightingLutSettings))&&
            fogContract.PublicApi.Contains(nameof(VolumetricCloudShader)+"."+nameof(VolumetricCloudShader.SolarTransmittance)+"/"+nameof(VolumetricCloudShader.Integrate)+"(selfTransmission)")&&
            fogContract.Documentation.Contains("spec/atmosphere-background-and-cloud-lighting-v1.md")&&
            fogContract.ExampleCode.Contains("lightingLut:lut",StringComparison.Ordinal)&&
            cloudLightingSettings is {AtlasWidth:256,AtlasHeight:8,LogicalBytes:32768}&&VolumetricCloudLightingLutSettings.MaximumLogicalBytes==128*1024,
            "Packed XYZ generation, explicit cloud self-transmission, default 32KiB and maximum 128KiB settings have a public C# example; the existing capabilities and profile bounds remain required.");
        Check("catalog-atmosphere-background-update-discovery",fogContract.PublicApi.Contains(nameof(AtmosphereRuntimeAuthoring)+"."+nameof(AtmosphereRuntimeAuthoring.TryApply)+"/"+nameof(AtmosphereRuntimeAuthoring.PrepareUpdate)+"/"+nameof(AtmosphereRuntimeAuthoring.TryCommitPrepared))&&
            fogContract.PublicApi.Contains(nameof(PreparedAtmosphereUpdate)+"."+nameof(PreparedAtmosphereUpdate.Inspect)+"/"+nameof(PreparedAtmosphereUpdate.Completion))&&
            fogContract.ExampleScope.Contains("strict/offscreen",StringComparison.Ordinal)&&
            fogContract.ExampleScope.Contains("GPU retirement Completion",StringComparison.Ordinal)&&
            fogContract.RequiredCapabilities.SequenceEqual(new[]{"numeric-compute-v1","hdr-cube-sampling-v1"}),
            "The complete private atmosphere prepare/commit route and scalar Inspect/GPU retirement Completion are discoverable; metadata does not claim shared presentation, latest-lag acceptance or device verification.");
        Check("catalog-atmosphere-and-generic-cube",fogContract.PublicApi.Contains("AtmosphereSky.Create/BakeEnvironment")&&
            fogContract.PublicApi.Contains("AtmosphereAuthoring.Build")&&fogContract.Documentation.Contains("spec/atmosphere-sky-v1.md")&&
            RenderingAuthoringCatalog.Get("pipeline.color").PublicApi.Contains("RenderShaderBuilder.Cube")&&
            RenderingAuthoringCatalog.Get("pipeline.color").ResourceKinds.Contains("textureCube"),
            "Single-scattering atmosphere and owned HDR Cube Color/Compute sampling are discoverable within the existing catalog budget.");
        Check("catalog-fog-probe-registration",fogContract.PublicApi.Contains("VolumeFogAuthoring.Build")&&
            fogContract.ResourceKinds.Contains("storageBuffer")&&fogContract.Limits.Single(l=>l.Name=="steps").Value==VolumeFogShader.MaximumSteps&&
            probeContract.PublicApi.Contains("MaterialSpecularProbe.Radiance")&&probeContract.Stages.Contains("G-buffer Lighting Compute")&&
            probeContract.Limits.Single(l=>l.Name=="combinedTextures").Value==MaterialProgramBinding.MaximumTextures,
            "Fog numerical output and Forward/Deferred specular composition expose the actual public API and resource limits.");
        Check("catalog-probe-reflection-direction",probeContract.PublicApi.Contains("MaterialSpecularProbe.SampleDirection")&&
            probeContract.Documentation.Contains("spec/static-probe-reflection-quality-v1.md"),
            "The actual lookup direction is available to authored Shader inspection and explicit Cube recipes; Box parallax remains approximate.");
        foreach(string id in new[]{"material.environment","material.specular-probe"})
        {
            var assetContract=RenderingAuthoringCatalog.Get(id);
            Check("catalog-standalone-probe-"+id,assetContract.PublicApi.Contains("StaticProbeAsset.Create/Save/Load/Inspect/RequireCurrentSource/Rebake")&&
                assetContract.Limits.Single(l=>l.Name=="probeAssetBytes").Value==StaticProbeAsset.MaximumBytes&&
                assetContract.Documentation.Contains("spec/static-probe-asset-v1.md"),
                "Standalone SPB1 ownership, current-source checks and explicit rebake are discoverable in the existing bounded Probe contract.");
            Check("catalog-probe-pipeline-"+id,assetContract.PublicApi.Contains(id=="material.environment"?"StaticProbePipelineAsset.Create/WithProbe/WithPipeline/Save/Load/Inspect":"StaticProbePipelineAsset.Create/WithProbe/Save/Load/Inspect")&&
                assetContract.Limits.Single(l=>l.Name=="probePipelineBytes").Value==StaticProbePipelineAsset.MaximumBytes&&
                assetContract.Documentation.Contains("spec/development-probe-pipeline-v1.md"),
                "TPB1 owns explicit Cube bindings and SPB1 recipes within its independent 512KiB budget.");
            Check("catalog-probe-coverage-"+id,assetContract.PublicApi.Contains("StaticProbeCoverage.Box/HalfSpace")&&
                assetContract.PublicApi.Contains("StaticProbeCoverageBuilder")&&assetContract.Documentation.Contains("spec/static-probe-quality-budget-v1.md"),
                "Per-donor authored coverage is discoverable for both diffuse and specular composition.");
            Check("catalog-probe-visibility-"+id,assetContract.PublicApi.Contains("StaticProbeVisibility.Bind")&&
                assetContract.PublicApi.Contains("StaticProbeVisibilityBinding.Factor")&&assetContract.Documentation.Contains("spec/static-probe-visibility-v1.md")&&
                assetContract.Unsupported.Contains("TPB1 visibility receipt"),
                "Static first-hit Depth visibility is discoverable without claiming exact rays or TPB1 receipt support.");
            Check("catalog-probe-shared-capture-"+id,assetContract.PublicApi.Contains("StaticProbePairBakeResult.CaptureTeardown")&&
                assetContract.Documentation.Contains("spec/static-probe-shared-capture-v1.md"),
                "One shared six-face capture and one native teardown observation are discoverable with unchanged saved Probe contracts.");
            Check("catalog-probe-scene-tuning-"+id,assetContract.PublicApi.Contains("StaticProbePairBakePlanning.Estimate/Bake/AssessUpdate")&&
                assetContract.PublicApi.Contains("StaticProbePairBakeBudget")&&assetContract.PublicApi.Contains("StaticProbePlacement.Inspect")&&
                assetContract.Documentation.Contains("spec/static-probe-scene-tuning-v1.md"),
                "Combined SPB/SPV budgets, explicit measured Bake and CPU geometric clearance are discoverable without claiming optimal placement.");
            Check("catalog-probe-visibility-reload-"+id,assetContract.PublicApi.Contains("StaticProbePipelineAsset.WithProbe(Probe,Visibility)")&&
                assetContract.Documentation.Contains("spec/development-probe-visibility-v1.md"),
                "Atomic owned Probe/Visibility updates and Console Reload are available as local context; legacy TPB1 still has no SPV receipt.");
        }
        var environmentContract=RenderingAuthoringCatalog.Get("material.environment");
        Check("catalog-background-renderer-and-latency",environmentContract.PublicApi.Contains("RenderBackgroundOptions")&&
            environmentContract.PublicApi.Contains("PreparedRendererSet.TakeCandidate/CommitRetire/RejectCandidate/Inspect/Completion")&&
            environmentContract.PublicApi.Contains("ForwardRenderer.BeginFrameLatencyObservation/EndFrameLatencyObservation")&&
            environmentContract.Documentation.Contains("spec/development-probe-background-v1.md"),
            "Bounded worker candidates, shared retirement acknowledgments, cache/pacing options and opt-in host latency measurements are discoverable.");
        Check("catalog-dynamic-probe-update",environmentContract.PublicApi.Contains("DynamicProbeUpdateJob.Advance/Inspect/Complete")&&
            environmentContract.PublicApi.Contains("RenderAuthoringJob.PrepareDynamicGiUpdate/TryCommitDynamicGiUpdate/TryApplyProbeUpdate/PrepareProbeUpdate/TryCommitProbeUpdate")&&environmentContract.Documentation.Contains("spec/dynamic-probe-update-v1.md"),
            "Sliced updates, owned publication and soft deadline limits are discoverable in the bounded environment contract.");
        Check("catalog-probe-bake-planning",environmentContract.PublicApi.Contains("StaticProbeBakePlanning.Estimate/Bake/AssessUpdate")&&
            environmentContract.PublicApi.Contains("StaticProbeBakeBudget"),"GPU-free estimates, explicit update state and bounded Bake are discoverable through the public Probe contract.");
        Check("catalog-probe-visibility-budget",environmentContract.PublicApi.Contains("StaticProbeVisibilityBakeJob.Estimate/Bake")&&
            environmentContract.PublicApi.Contains("StaticProbeVisibilityBakeBudget"),"Separate static visibility capture costs and budgets are discoverable.");
        Check("catalog-each-entry-bounded",entries.All(e=>Encoding.UTF8.GetByteCount(ShaderCommands.AuthoringCatalogJson(e.GetProperty("id").GetString()!))<8192),
            "Every new and existing contract can be acquired independently within the local context budget.");
        Check("catalog-new-authoring-registration",RenderingAuthoringCatalog.Get("scene.change").PublicApi.Contains("RenderSceneBuilder.TryEdit")&&RenderingAuthoringCatalog.Get("shader.intent").PublicApi.Contains("RenderShaderBuilder.MaterialSurface/BuildSurface")&&
            RenderingAuthoringCatalog.Get("development.cook").Limits.Single(l=>l.Name=="cacheEntries").Value==ShaderDevelopmentCooker.MaximumEntries&&
            RenderingAuthoringCatalog.Get("development.cook").Limits.Single(l=>l.Name=="cacheBytes").Value==ShaderDevelopmentCooker.MaximumCacheBytes&&
            RenderingAuthoringCatalog.Get("development.authoring-job").PublicApi.Contains("RenderAuthoringJob.SaveCurrent"),
            "Natural edits, owned Shader intent, real development Cook bounds and accepted-state save are discoverable through registered contracts.");
        var copy=RenderingAuthoringCatalog.Entries.Single(e=>e.Id=="scene.forward");copy.PublicApi[0]="mutated";copy.Limits[0]=new("mutated",0,"unknown");
        Check("catalog-owned-array-isolation",RenderingAuthoringCatalog.Get("scene.forward").PublicApi[0]!="mutated"&&RenderingAuthoringCatalog.Get("scene.forward").Limits[0].Name!="mutated",
            "Public registry metadata cannot modify private registered contracts.");
        Reject("catalog-unknown-id",()=>RenderingAuthoringCatalog.Get("missing"));Reject("catalog-unknown-layer",()=>RenderingAuthoringCatalog.Write(layer:"missing"));Reject("catalog-filter-conflict",()=>RenderingAuthoringCatalog.Write("pipeline.color","authoring"));
        var targets=root.GetProperty("targetStates").EnumerateArray().ToArray();
        Check("catalog-target-source-consistency",targets.Length==RenderTargetCatalog.All.Length&&targets.All(target=>
        {
            var actual=RenderTargetCatalog.Get(target.GetProperty("target").GetString()!);
            return target.GetProperty("compilerImplemented").GetBoolean()==actual.CompilerImplemented&&target.GetProperty("runtimeImplemented").GetBoolean()==actual.RuntimeImplemented&&target.GetProperty("verificationStatus").GetString()==actual.VerificationStatus;
        }),"Target routes come from RenderTargetCatalog; offline compilation, runtime implementation and device certification are separate.");
        Check("catalog-does-not-query-device",!root.GetProperty("deviceQueried").GetBoolean()&&root.GetProperty("gpuStatus").GetString()=="unverified-by-catalog",
            "Reading the catalog cannot certify a GPU or turn caller declarations into queried device facts.");
        using var capabilities=JsonDocument.Parse(ShaderCommands.CapabilitiesJson());var caps=capabilities.RootElement;
        Check("capabilities-paired-compute-owned-schema",caps.GetProperty("pairedComputeIrSchemaVersion").GetInt32()==19
            &&caps.GetProperty("pairedComputeAbiSuffix").GetString()=="-pair-v1"
            &&caps.GetProperty("pairedComputeCapability").GetString()==ComputeShaderAuthoring.PairCapability
            &&caps.GetProperty("pairedComputeScope").GetString()!.Contains("Plan18",StringComparison.Ordinal)
            &&caps.GetProperty("colorPlanScope").GetString()!.Contains("schema18",StringComparison.Ordinal),
            "CLI discovery reports the explicit paired ABI and IR/Plan versions while retaining schema17 reuse metadata.");
        Check("capabilities-preserve-and-correct-scope",caps.GetProperty("schemaVersion").GetInt32()==1&&caps.GetProperty("materialProgramLimit").GetInt32()==MaterialProgramLibrary.MaximumPrograms&&caps.GetProperty("colorPlanSchemaVersion").GetInt32()==RenderingAuthoringCatalog.ColorPlanSchemaVersion&&
            caps.GetProperty("colorPlanScope").GetString()!.Contains("schema5",StringComparison.Ordinal)&&!caps.GetProperty("colorPlanScope").GetString()!.Contains("general Buffer/Image",StringComparison.Ordinal),
            "Legacy fields remain while ColorPlan exploration now describes owned schema5 numerical Compute/Copy resources.");
        var graph=new ShaderGraphBuilder();var color=graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);var gain=graph.Uniform<ShaderFloat>("gain");var program=graph.Build("grade",graph.Scale(color,gain));
        Check("catalog-color-example-real-generation",ColorShaderAuthoring.Generate(program).Success,"The registry's typed Color example uses the actual supported C# graph contract.");
        var numeric=new ShaderGraphBuilder();var compute=numeric.Build("constantData",numeric.Constant(new Vector4(1,2,3,4)));
        Check("catalog-compute-stage-real-generation",ComputeShaderAuthoring.Generate(compute).Success,"Float4/None numerical Compute is validated by its actual authoring ABI.");
        var pairIntent=new RenderShaderBuilder(RenderShaderKind.Compute);var pairGraph=pairIntent.Graph;var pairValue=pairGraph.Constant(new Vector4(1,2,3,4));
        var pairDefinition=pairIntent.BuildComputePair("catalogPair",new("first",pairValue),new("second",pairGraph.Scale(pairValue,pairGraph.Constant(2f))));
        var pairGenerated=ComputeShaderAuthoring.Generate(pairDefinition.Program);
        Check("catalog-compute-pair-real-generation",pairGenerated.Success&&pairDefinition.Program.IrSchemaVersion==19
            &&pairDefinition.Program.ComputePairOutputs is {First.Name:"first",Second.Name:"second"}
            &&pairGenerated.Manifest!.BindingAbi==ComputeShaderAuthoring.BindingAbi+"-pair-v1"
            &&pairGenerated.Manifest.Capabilities.Contains(ComputeShaderAuthoring.PairCapability),
            "The registered public paired builder produces two ordered Float4/None roots through the actual capability-bearing ABI; this is generation evidence, not GPU certification.");
        var intent=new RenderShaderBuilder(RenderShaderKind.Color);var intentColor=intent.Graph.Input<ShaderFloat4>("color",ShaderSemantic.LinearColor);var intentGain=intent.Uniform("gain",1f);
        var definition=intent.Build("grade",intent.Graph.Scale(intentColor,intentGain.Expression));var changed=definition.WithParameter(intentGain,.8f);
        Check("catalog-intent-example-unchanged-ir",changed.Program.IrSha256==definition.Program.IrSha256&&changed.Uniforms["gain"][0]==.8f&&definition.Uniforms["gain"][0]==1f&&ColorShaderAuthoring.Generate(changed.Program).Success,
            "The registered C# intent example changes owned values while retaining validated IR and the original definition.");
        var materialIntent=new RenderShaderBuilder(RenderShaderKind.Material);var emissionGain=materialIntent.Uniform("emissionGain",.2f);var surface=materialIntent.MaterialSurface();
        var glowing=materialIntent.BuildSurface("glowing",surface with{Emission=materialIntent.Graph.Scale(materialIntent.Graph.Rgb(surface.BaseColor),emissionGain.Expression)});
        Check("catalog-material-intent-example-real-binding",glowing.MaterialBinding("glowing").Uniforms["emissionGain"][0]==.2f&&MaterialShaderAuthoring.UserUniforms(glowing.Program).Length==1,
            "The Surface helper supplies fixed Scene inputs and generates matching custom Parameter binding through the existing Material ABI.");
        var catalogSun=RenderLight.Directional("sun",Vector3.UnitZ,Vector3.One,2f,castShadow:true);
        var catalogShadow=new RenderDirectionalShadow("sunmap","world",catalogSun,Matrix4x4.CreateScale(1,1,-1),64);
        var shadowIntent=new RenderShaderBuilder(RenderShaderKind.Material);shadowIntent.SetLighting(new RenderLighting([catalogSun]));
        var shadowMap=shadowIntent.Shadow("sunShadow",catalogShadow);var shadowSurface=shadowIntent.MaterialSurface();
        var shadowDefinition=shadowIntent.BuildSurface("catalogShadow",MaterialLighting.Lit(shadowIntent.Graph,shadowSurface,shadowMap));
        var shadowBinding=shadowDefinition.MaterialBinding("catalog_shadow");MaterialShaderAuthoring.ValidateBinding(shadowDefinition.Program,shadowBinding);
        Check("catalog-shadow-example-real-binding",ReferenceEquals(shadowBinding.Shadows["sunShadow"],catalogShadow)&&
            RenderShadowSampling.RequiresShadow(shadowDefinition.Program)&&MaterialShaderAuthoring.AbiFor(shadowDefinition.Program)==MaterialShaderAuthoring.ShadowSurfaceBindingAbi&&
            ShaderCompiler.Generate(shadowDefinition.Program,bindingAbi:MaterialShaderAuthoring.ShadowSurfaceBindingAbi).Success&&
            RenderDirectionalShadow.ParseJson(catalogShadow.ToJson()).ContentSha256==catalogShadow.ContentSha256,
            "The documented Material builder creates matching Light/Map inputs and a valid shadow ABI; owned declaration JSON preserves identity.");
        SurfaceReject("catalog-shadow-missing-map-diagnostic",()=>MaterialShaderAuthoring.ValidateBinding(shadowDefinition.Program,
            new MaterialProgramBinding("catalog_shadow",lighting:new RenderLighting([catalogSun]))),"MATERIAL_SHADOW_BINDING");
        var exampleScene=new RenderSceneBuilder();var exampleGeometry=exampleScene.CreateGeometry(ForwardGeometry.Quad("catalog-quad"));var exampleMaterial=exampleScene.CreateOpaqueMaterial("stone",new(.5f,.5f,.5f,1));
        var exampleInstance=exampleScene.CreateInstance("object",exampleGeometry,exampleMaterial,Matrix4x4.Identity,1);
        long sceneRevision=exampleScene.Revision;var edited=exampleScene.TryEdit(sceneRevision,edit=>{edit.SetMaterialColor(exampleMaterial,new(.8f,.5f,.2f,1));edit.SetTransform(exampleInstance,Matrix4x4.CreateTranslation(2,0,0));});
        Check("catalog-scene-edit-example-real-transaction",edited.Applied&&edited.Revision==sceneRevision+1&&edited.Change is{Impact:RenderSceneChangeImpact.Values,RequiresShaderCook:false}&&exampleScene.InspectAuthoring().Elements.Count(e=>e.Kind==RenderSceneElementKind.Instance)==1,
            "The registered typed Scene edit example is one accepted CPU transaction; its Revision is separate from GPU rendering.");
        var source=new ShaderSourceSpan("game/Effects.cs",42,7,"Grade");var original=new ShaderDiagnostic("SHADER_COLOR_SPACE","error","Expected linear color.",3,source,"LinearColor","None","Annotate the producer.");
        string[] path=["resource:scene", "pass:grade", "node:3"];
        var diagnostic=RenderingAuthoringDiagnostics.FromException(new ShaderBuildException(original),"pass:grade",9,"windows",path);path[0]="mutated";
        Check("diagnostic-shader-preservation",diagnostic.Code==original.Code&&diagnostic.NodeId==3&&diagnostic.Source==source&&diagnostic.Expected==original.Expected&&diagnostic.Actual==original.Actual&&diagnostic.Hint==original.Hint&&diagnostic.Revision==9&&diagnostic.ConnectionPath[0]=="resource:scene",
            "Existing Shader repair fields and supplied connection/revision context survive conversion with isolated arrays.");
        var unknown=RenderingAuthoringDiagnostics.FromException(new RenderContractException("SCENE_BUILDER_MATERIAL_MISSING"));using var failure=JsonDocument.Parse(RenderingAuthoringDiagnostics.Write(unknown));
        Check("diagnostic-no-invented-context",unknown.Code=="SCENE_BUILDER_MATERIAL_MISSING"&&failure.RootElement.GetProperty("source").ValueKind==JsonValueKind.Null&&failure.RootElement.GetProperty("expected").ValueKind==JsonValueKind.Null&&failure.RootElement.GetProperty("revision").ValueKind==JsonValueKind.Null&&unknown.ConnectionPath.Length==0,
            "A Code-only failure keeps unknown source/expected/revision null instead of inventing context.");
        var bounded=RenderingAuthoringDiagnostics.Create("TEST",new string('x',6000),hint:new string('h',6000),connectionPath:Enumerable.Range(0,40).Select(i=>new string('p',2000)));
        Check("diagnostic-bounded-repair-context",bounded.Message.Length==4096&&bounded.Hint!.Length==4096&&bounded.ConnectionPath.Length==RenderingAuthoringDiagnostics.MaximumPathEntries&&bounded.ConnectionPath.All(p=>p.Length==1024),
            "Context/prose are bounded separately while existing machine Code remains unchanged.");
    }
}
