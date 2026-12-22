using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Engine.Rendering;

public static class ShaderCompiler
{
    // Shared by emission and the compile-free Target preflight. Preserve this order:
    // it is part of the existing generated manifest/cache identity.
    internal static string[] DefaultCapabilities(ShaderProgram program)
    {
        ArgumentNullException.ThrowIfNull(program);
        string stage=program.Stage.ToString().ToLowerInvariant();
        string[] capabilities=program.ResourceData.Length!=0?[stage,"float32","sampled2d-explicit-lod"]:[stage,"float32"];
        if(RenderCubeSampling.IsGeneric(program))capabilities=[..capabilities,RenderCubeSampling.Capability];
        if(RenderShadowSampling.RequiresShadow(program))capabilities=[..capabilities,RenderShadowSampling.Capability];
        if(RenderShadowSampling.RequiresCascades(program))capabilities=[..capabilities,RenderShadowSampling.CascadeCapability];
        if(RenderShadowSampling.RequiresInterpolated(program))capabilities=[..capabilities,RenderShadowSampling.InterpolatedCapability];
        if(RenderGBufferSampling.RequiresGBuffer(program))capabilities=[..capabilities,RenderGBufferSampling.Capability];
        if(program.ComputePairOutputs is not null)capabilities=[..capabilities,ComputeShaderAuthoring.PairCapability];
        if(program.UsesConditionalRegions||program.UsesFunctionConditionalRegions)capabilities=[..capabilities,ShaderGraphBuilder.ConditionalRegionCapability];
        if(RenderViewShader.RequiresDepthBounds(program))capabilities=[..capabilities,RenderViewShader.DepthBoundsCapability];
        if(RenderViewShader.RequiresProjectedViewDepth(program))capabilities=[..capabilities,RenderViewShader.ProjectedViewDepthCapability];
        if(program.UsesNumericComponents||program.UsesFunctionNumericComponents)capabilities=[..capabilities,ShaderGraphBuilder.NumericComponentsCapability];
        if(program.UsesExtendedNumericExpressions||program.UsesFunctionExtendedNumericExpressions)capabilities=[..capabilities,ShaderGraphBuilder.NumericExpressionsCapability];
        if(program.UsesOutlinedComputeNativeFunctions)capabilities=[..capabilities,ShaderGraphBuilder.ComputeNativeFunctionsCapability];
        if(program.UsesFoldRanges||program.UsesFunctionFoldRanges)capabilities=[..capabilities,ShaderGraphBuilder.FoldRangeCapability];
        if(RenderPreviousViewShader.RequiresIncidentDirection(program))capabilities=[..capabilities,RenderPreviousViewShader.IncidentDirectionCapability];
        if(RenderIdentitySampling.RequiresIdentity(program))capabilities=[..capabilities,RenderIdentitySampling.Capability];
        if(program.SurfaceOutputs is not null&&MaterialShaderAuthoring.FieldResources(program).Length>0)capabilities=[..capabilities,MaterialShaderAuthoring.FieldCapability];
        return capabilities;
    }
    public static ShaderBuildResult Generate(ShaderProgram program, ShaderTargetProfile? profile = null, string bindingAbi = "engine-shader-function-v1")
        =>GenerateCore(program,profile,bindingAbi,null);

    internal static ShaderBuildResult GenerateMaterialFragment(ShaderProgram fragment,ShaderProgram vertex,string bindingAbi)
        =>GenerateCore(fragment,null,bindingAbi,null,vertex.UsesGlslVertexFields);

    internal static ShaderBuildResult GenerateMaskedShadowFragment(ShaderProgram fragment, ShaderProgram vertex,
        string bindingAbi, int shadowAlpha)
        => GenerateCore(fragment, null, bindingAbi, null, vertex.UsesGlslVertexFields, shadowAlpha);

    internal static ShaderBuildResult GenerateMaterialVertex(ShaderProgram fragment,ShaderProgram vertex,string bindingAbi)
    {
        var used = vertex.HasGlslVertex ? fragment.GlslVaryings.Select(v => v.Name).ToHashSet(StringComparer.Ordinal) : null;
        if (ThreeVertexInputs.ClipOutputIndex(vertex) >= 0) used!.Add(ShaderGlslCompiler.ThreeClipOutput);
        return GenerateCore(vertex, null, bindingAbi, used);
    }

    private static ShaderBuildResult GenerateCore(ShaderProgram program,ShaderTargetProfile? profile,string bindingAbi,HashSet<string>? usedVaryings,bool linkedVertexFields=false,
        int? shadowAlpha = null)
    {
        ArgumentNullException.ThrowIfNull(program); profile ??= new();
        try
        {
            ShaderValidation.Program(program);
            if (!program.UsesThreeGpuMath && (program.UsesGlslTypedNumeric || program.UsesGlslRuntimeControl) &&
                (ContainsThreeFloat(program.NodeData) || program.GraphFunctionData.Any(function => ContainsThreeFloat(function.NodeData))))
                throw ShaderErrors.Fail("SHADER_GLSL_TYPED_NUMERIC_SIGNATURE", "Visual GLSL intrinsics require the Three GPU math policy.");
            if (program.UsesGlslRuntimeControl && profile.Backend != "spirv")
                throw ShaderErrors.Fail(ShaderGlslControl.WebGpuDiagnostic, "Runtime GLSL loops require Windows Vulkan.", hint: "Select Windows or use a bounded constant for loop.");
            if (profile.Backend != "spirv" && PostImageSampling.Names(program).Length != 0)
                throw ShaderErrors.Fail(PostImageSampling.TargetDiagnostic, "PostTexture2D requires Windows Vulkan image samplers.");
            if (profile.Backend != "spirv" && program.SurfaceOutputs?.Raster is not null)
                throw ShaderErrors.Fail("MATERIAL_RASTER_MRT_WEBGPU", "Use Windows Vulkan Forward for raster MRT.");
            if (program.UsesGlslTypedNumeric && profile.Backend != "spirv")
                throw ShaderErrors.Fail(ShaderGlslTypedNumeric.WebGpuDiagnostic, "Typed GLSL numerical operations require Windows Vulkan.", hint: "Select the Windows target.");
            if(program.UsesOutlinedComputeValidation&&(profile.CompilerId!="slang-2026.19"||profile.Backend!="spirv"||profile.Profile!="spirv_1_3"))
                throw ShaderErrors.Fail("SHADER_TARGET_UNSUPPORTED","Outlined Compute validation is verified only for slang-2026.19/spirv/spirv_1_3.",expected:"slang-2026.19/spirv/spirv_1_3",actual:profile.CompilerId+"/"+profile.Backend+"/"+profile.Profile);
            if(program.UsesOutlinedComputeNativeFunctions&&(profile.CompilerId!="slang-2026.19"||profile.Backend!="spirv"||profile.Profile!="spirv_1_3"))
                throw ShaderErrors.Fail("SHADER_TARGET_UNSUPPORTED","Outlined Native functions are verified only for slang-2026.19/spirv/spirv_1_3.",expected:"slang-2026.19/spirv/spirv_1_3",actual:profile.CompilerId+"/"+profile.Backend+"/"+profile.Profile);
            if((program.UsesFoldRanges||program.UsesFunctionFoldRanges)&&(profile.CompilerId!="slang-2026.19"||profile.Backend!="spirv"||profile.Profile!="spirv_1_3"))
                throw ShaderErrors.Fail("SHADER_TARGET_UNSUPPORTED","Fold is verified only for slang-2026.19/spirv/spirv_1_3.",expected:"slang-2026.19/spirv/spirv_1_3",actual:profile.CompilerId+"/"+profile.Backend+"/"+profile.Profile);
            if(RenderPreviousViewShader.RequiresIncidentDirection(program)&&(profile.CompilerId!="slang-2026.19"||profile.Backend!="spirv"||profile.Profile!="spirv_1_3"))
                throw ShaderErrors.Fail("SHADER_TARGET_UNSUPPORTED","Previous View rays are verified only for slang-2026.19/spirv/spirv_1_3.",expected:"slang-2026.19/spirv/spirv_1_3",actual:profile.CompilerId+"/"+profile.Backend+"/"+profile.Profile);
            string requestedBindingAbi=bindingAbi;
            bindingAbi=ComputeShaderAuthoring.WithoutPackedBuffers(bindingAbi);
            bool paired = program.ComputePairOutputs is not null;
            bool finalOnly = program.NumericChecks != ShaderNumericChecks.PerNode;
            bool structuredControl = program.UsesConditionalRegions || program.UsesFoldRanges;
            bool glslVertex=program.HasGlslVertex;
            bool glslTranslucent=program.HasGlslTranslucentMaterial;
            string? checkedFunction = program.DevelopmentCheckedFunction;
            bool glslRaster=!program.UsesThreeGpuMath && (glslVertex||glslTranslucent||checkedFunction is not null);
            string faultPrefix=glslVertex?"_engineVertex":"_engineTranslucent";
            var discarded=glslVertex&&!structuredControl?ShaderGlslVertexChecks.DiscardedNodes(program,usedVaryings):[];
            bool UsedVarying(ShaderGlslVarying varying)=>varying.NodeId is not null&&(usedVaryings is null||usedVaryings.Contains(varying.Name));
            var vertexVaryings=glslVertex?program.GlslVaryings:[];
            // Explicit outlined Compute validation is already structured to keep
            // compiler and GPU costs bounded; preserve its established source unless
            // authored control flow introduces the separate large-body problem.
            bool outlineLarge = !finalOnly && program.NodeData.Length>ShaderGraphBuilder.MaximumNodes && (!program.UsesOutlinedComputeValidation || structuredControl);
            if (paired != ComputeShaderAuthoring.UsesPairOutputs(bindingAbi)
                || paired && bindingAbi != ComputeShaderAuthoring.AbiFor(program))
                throw ShaderErrors.Fail("SHADER_COMPUTE_PAIR_ABI", "Paired Compute roots require their exact explicit paired ABI.", actual: bindingAbi);
            bool bufferTexel = program.NodeData.ToArray().Any(n=>n.Operation==ShaderOperation.SampleBufferTexel);
            bool sampled = program.ResourceData.Length != 0;
            bool gbuffer = RenderGBufferSampling.RequiresGBuffer(program);
            bool genericCube=RenderCubeSampling.IsGeneric(program);
            if(genericCube&&bindingAbi!=ColorShaderAuthoring.AbiFor(program)&&bindingAbi!=ComputeShaderAuthoring.AbiFor(program))throw ShaderErrors.Fail("SHADER_CUBE_ABI","Generic Cube sampling requires its explicit Color or numerical Compute ABI.",actual:bindingAbi);
            bindingAbi=ComputeShaderAuthoring.WithoutPairOutputs(bindingAbi);
            if(!genericCube&&RenderCubeSampling.UsesCubeAbi(bindingAbi))throw ShaderErrors.Fail("SHADER_CUBE_ABI","The generic Cube ABI requires a Cube resource in an ordinary Color or numerical Compute program.",actual:bindingAbi);
            bindingAbi=RenderCubeSampling.WithoutCubeAbi(bindingAbi);
            bool shadow=RenderShadowSampling.RequiresShadow(program);bool cascades=RenderShadowSampling.RequiresCascades(program);
            bool storageCompute = ComputeShaderAuthoring.IsBindingAbi(bindingAbi) || gbuffer;
            if(RenderSurfaceSampling.RequiresBuffer(program)&&bindingAbi!=RenderCubeSampling.WithoutCubeAbi(ColorShaderAuthoring.AbiFor(program))&&bindingAbi!=RenderCubeSampling.WithoutCubeAbi(ComputeShaderAuthoring.WithoutPairOutputs(ComputeShaderAuthoring.AbiFor(program))))throw ShaderErrors.Fail("SHADER_SURFACE_BUFFER_ABI","Buffer Surface guides require their explicit Color or Compute ABI.",actual:bindingAbi);
            if(gbuffer&&bindingAbi!=GBufferLightingShaderAuthoring.AbiFor(program))throw ShaderErrors.Fail("SHADER_GBUFFER_ABI","G-buffer Surface inputs require the dedicated Compute lighting ABI.",actual:bindingAbi);
            if (RenderSurfaceSampling.RequiresSurface(program) && bindingAbi is not (ColorShaderAuthoring.SurfaceSampledBindingAbi or ColorShaderAuthoring.SurfaceViewSampledBindingAbi or ColorShaderAuthoring.SurfaceCoordinateBindingAbi or ColorShaderAuthoring.MotionBindingAbi or ComputeShaderAuthoring.MotionBindingAbi or ComputeShaderAuthoring.SurfaceBindingAbi or ComputeShaderAuthoring.SurfaceViewBindingAbi or ColorShaderAuthoring.SurfaceBufferBindingAbi or ComputeShaderAuthoring.SurfaceBufferBindingAbi or RenderShadowSampling.ColorBindingAbi or RenderShadowSampling.ComputeBindingAbi))
                throw ShaderErrors.Fail("SHADER_SURFACE_SAMPLE_ABI", "Forward surface resources require an explicit surface-data sampling ABI.", actual: bindingAbi);
            bool viewDivision = !sampled && bindingAbi is ColorShaderAuthoring.ViewBindingAbi or ColorShaderAuthoring.CoordinateBindingAbi;
            if(RenderViewShader.RequiresCoordinates(program)&&bindingAbi!=RenderCubeSampling.WithoutCubeAbi(ColorShaderAuthoring.AbiFor(program))&&bindingAbi!=RenderCubeSampling.WithoutCubeAbi(ComputeShaderAuthoring.WithoutPairOutputs(ComputeShaderAuthoring.AbiFor(program))))throw ShaderErrors.Fail("SHADER_VIEW_COORDINATE_ABI","Coordinate View operations require an explicit current-view Color or Compute ABI.");
            if(RenderMotionSampling.RequiresMotion(program)&&bindingAbi!=RenderCubeSampling.WithoutCubeAbi(ColorShaderAuthoring.AbiFor(program))&&bindingAbi!=RenderCubeSampling.WithoutCubeAbi(ComputeShaderAuthoring.WithoutPairOutputs(ComputeShaderAuthoring.AbiFor(program))))throw ShaderErrors.Fail("SHADER_MOTION_ABI","Motion sampling requires the explicit previous-frame Color or Compute ABI.");
            bool surface=program.SurfaceOutputs is not null;if(MaterialShaderAuthoring.UsesDeviceAbi(program)&&bindingAbi!=MaterialShaderAuthoring.DeviceBindingAbi)throw ShaderErrors.Fail("SHADER_MATERIAL_DEVICE_ABI","DeviceBudget Materialには新ABIが必要です。",actual:bindingAbi);
            if(bindingAbi!=MaterialShaderAuthoring.DeviceBindingAbi&&program.Stage!=ShaderStage.Vertex&&MaterialShaderAuthoring.IsStraightAlpha(program)!=(bindingAbi==MaterialShaderAuthoring.StraightAlphaSurfaceBindingAbi))throw ShaderErrors.Fail("SHADER_STRAIGHT_ALPHA_ABI","Straight alpha Surface requires its explicit entry marker and exact ABI.",actual:bindingAbi);
            bool materialFields=surface&&MaterialShaderAuthoring.FieldResources(program).Length>0;
            if(shadow&&bindingAbi!=MaterialShaderAuthoring.AbiFor(program)&&!(gbuffer&&bindingAbi==GBufferLightingShaderAuthoring.AbiFor(program))&&!(RenderShadowSampling.IsGeneric(program)&&(bindingAbi==RenderShadowSampling.ColorBindingAbi||bindingAbi==RenderShadowSampling.ComputeBindingAbi)))throw ShaderErrors.Fail("SHADER_SHADOW_ABI","Directional shadow sampling requires the explicit shadow surface ABI or G-buffer lighting ABI.",actual:bindingAbi);
            if(bindingAbi==MaterialShaderAuthoring.DeviceBindingAbi&&!MaterialShaderAuthoring.UsesDeviceAbi(program)&&program.Stage!=ShaderStage.Vertex)throw ShaderErrors.Fail("SHADER_MATERIAL_DEVICE_ABI","新Material ABIにはDeviceBudgetのSurfaceが必要です。");
            if(surface&&bindingAbi is not(MaterialShaderAuthoring.DeviceBindingAbi or MaterialShaderAuthoring.StraightAlphaSurfaceBindingAbi or MaterialShaderAuthoring.SurfaceBindingAbi or MaterialShaderAuthoring.BoundSurfaceBindingAbi or MaterialShaderAuthoring.ResourceSurfaceBindingAbi or MaterialShaderAuthoring.ShadowSurfaceBindingAbi or MaterialShaderAuthoring.CascadeShadowSurfaceBindingAbi or MaterialShaderAuthoring.FieldSurfaceBindingAbi or MaterialShaderAuthoring.MaskedSurfaceBindingAbi or MaterialShaderAuthoring.PremultipliedSurfaceBindingAbi or MaterialShaderAuthoring.PremultipliedTemporalBindingAbi))throw ShaderErrors.Fail("SHADER_SURFACE_ABI","Surface output requires the explicit material-surface ABI.");
            if(bindingAbi!=MaterialShaderAuthoring.DeviceBindingAbi&&program.Stage!=ShaderStage.Vertex&&MaterialShaderAuthoring.IsMasked(program)!=(bindingAbi==MaterialShaderAuthoring.MaskedSurfaceBindingAbi))throw ShaderErrors.Fail("SHADER_MASKED_ABI","Masked Surface requires its explicit entry marker and exact ABI.",actual:bindingAbi);
            if(bindingAbi!=MaterialShaderAuthoring.DeviceBindingAbi&&(surface&&MaterialShaderAuthoring.IsPremultiplied(program)!=(bindingAbi is MaterialShaderAuthoring.PremultipliedSurfaceBindingAbi or MaterialShaderAuthoring.PremultipliedTemporalBindingAbi)||surface&&MaterialShaderAuthoring.IsTemporal(program)!=(bindingAbi==MaterialShaderAuthoring.PremultipliedTemporalBindingAbi)))throw ShaderErrors.Fail("SHADER_PREMULTIPLIED_ABI","Premultiplied Surface output requires its explicit entry marker and exact ABI.",actual:bindingAbi);
            if(bindingAbi!=MaterialShaderAuthoring.DeviceBindingAbi&&(materialFields&&bindingAbi!=MaterialShaderAuthoring.FieldSurfaceBindingAbi&&bindingAbi!=MaterialShaderAuthoring.MaskedSurfaceBindingAbi&&bindingAbi!=MaterialShaderAuthoring.PremultipliedSurfaceBindingAbi&&bindingAbi!=MaterialShaderAuthoring.PremultipliedTemporalBindingAbi||!materialFields&&program.Stage!=ShaderStage.Vertex&&bindingAbi==MaterialShaderAuthoring.FieldSurfaceBindingAbi&& !linkedVertexFields))throw ShaderErrors.Fail("SHADER_MATERIAL_FIELD_ABI","Material numeric fields require their explicit field Surface ABI.",actual:bindingAbi);
            string? divideHelper = finalOnly || glslTranslucent || checkedFunction is not null || program.UsesGlslVertexFields ? null : surface ? "_engineSurfaceDivide" : sampled || storageCompute ? "_engineSampleDivide" : viewDivision ? "_engineViewDivide" : null;
            if (sampled && bindingAbi != MaterialShaderAuthoring.DeviceBindingAbi && bindingAbi != ShaderGraphBuilder.SampledBindingAbi && bindingAbi != ColorShaderAuthoring.ViewSampledBindingAbi && bindingAbi != ColorShaderAuthoring.SurfaceSampledBindingAbi && bindingAbi != ColorShaderAuthoring.SurfaceViewSampledBindingAbi && bindingAbi != ColorShaderAuthoring.CoordinateSampledBindingAbi && bindingAbi != ColorShaderAuthoring.SurfaceCoordinateBindingAbi && bindingAbi != ColorShaderAuthoring.MotionBindingAbi && bindingAbi != ColorShaderAuthoring.SurfaceBufferBindingAbi && bindingAbi != RenderShadowSampling.ColorBindingAbi && bindingAbi != MaterialShaderAuthoring.StraightAlphaSurfaceBindingAbi && bindingAbi != MaterialShaderAuthoring.BoundSurfaceBindingAbi && bindingAbi != MaterialShaderAuthoring.ResourceSurfaceBindingAbi && bindingAbi != MaterialShaderAuthoring.ShadowSurfaceBindingAbi && bindingAbi != MaterialShaderAuthoring.CascadeShadowSurfaceBindingAbi && bindingAbi != MaterialShaderAuthoring.FieldSurfaceBindingAbi && bindingAbi != MaterialShaderAuthoring.MaskedSurfaceBindingAbi && bindingAbi != MaterialShaderAuthoring.PremultipliedSurfaceBindingAbi && bindingAbi != MaterialShaderAuthoring.PremultipliedTemporalBindingAbi && !storageCompute)
                throw ShaderErrors.Fail("SHADER_SAMPLE_ABI", "Sampled resources require the explicit sampled-color binding ABI.", expected: ShaderGraphBuilder.SampledBindingAbi, actual: bindingAbi);
            if (profile.Backend != "spirv" || profile.Profile != "spirv_1_3") throw ShaderErrors.Fail("SHADER_TARGET_UNSUPPORTED", "Only Slang SPIR-V 1.3 function generation is implemented.", expected: "spirv/spirv_1_3", actual: profile.Backend + "/" + profile.Profile);
            if (!ShaderTypes.Capability(profile.CompilerId) || !ShaderTypes.Capability(bindingAbi)) throw ShaderErrors.Fail("SHADER_PACKAGE_IDENTITY", "Compiler and binding ABI identities are required.");
            string stage=program.Stage.ToString().ToLowerInvariant();
            string[] capabilities = profile.Capabilities is null ? DefaultCapabilities(program) : [.. profile.Capabilities];
            if (capabilities.Length > 64 || capabilities.Any(value => !ShaderTypes.Capability(value)) || capabilities.Distinct(StringComparer.Ordinal).Count() != capabilities.Length)
                throw ShaderErrors.Fail("SHADER_CAPABILITY_DECLARATION", "Capabilities must be unique bounded identifiers.");
            if (!capabilities.Contains(stage, StringComparer.Ordinal) || !capabilities.Contains("float32", StringComparer.Ordinal))
                throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED", "The target must support Compute and float32.");
            if (sampled && !capabilities.Contains("sampled2d-explicit-lod", StringComparer.Ordinal))
                throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED", "The target must support explicit-LOD sampled 2D resources.", expected: "sampled2d-explicit-lod");
            if(genericCube&&!capabilities.Contains(RenderCubeSampling.Capability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support explicit-LOD HDR Cube sampling.",expected:RenderCubeSampling.Capability);
            if(shadow&&!capabilities.Contains(RenderShadowSampling.Capability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support explicit directional shadow resources.",expected:RenderShadowSampling.Capability);
            if(cascades&&!capabilities.Contains(RenderShadowSampling.CascadeCapability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support directional cascade selection and independent depth maps.",expected:RenderShadowSampling.CascadeCapability);
            if(RenderShadowSampling.RequiresInterpolated(program)&&!capabilities.Contains(RenderShadowSampling.InterpolatedCapability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support interpolated directional shadow comparisons.",expected:RenderShadowSampling.InterpolatedCapability);
            if(gbuffer&&!capabilities.Contains(RenderGBufferSampling.Capability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support explicit G-buffer lighting.",expected:RenderGBufferSampling.Capability);
            if(paired&&!capabilities.Contains(ComputeShaderAuthoring.PairCapability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support explicit paired numerical Compute outputs.",expected:ComputeShaderAuthoring.PairCapability);
            if((program.UsesConditionalRegions||program.UsesFunctionConditionalRegions)&&!capabilities.Contains(ShaderGraphBuilder.ConditionalRegionCapability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support scoped Compute conditional execution.",expected:ShaderGraphBuilder.ConditionalRegionCapability);
            if(RenderViewShader.RequiresProjectedViewDepth(program)&&!capabilities.Contains(RenderViewShader.ProjectedViewDepthCapability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support current-view world projection with linear View depth.",expected:RenderViewShader.ProjectedViewDepthCapability);
            if((program.UsesNumericComponents||program.UsesFunctionNumericComponents)&&!capabilities.Contains(ShaderGraphBuilder.NumericComponentsCapability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support explicit numerical Float4 component selection.",expected:ShaderGraphBuilder.NumericComponentsCapability);
            if((program.UsesExtendedNumericExpressions||program.UsesFunctionExtendedNumericExpressions)&&!capabilities.Contains(ShaderGraphBuilder.NumericExpressionsCapability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support typed numerical expressions in Compute or Fragment.",expected:ShaderGraphBuilder.NumericExpressionsCapability);
            if(program.UsesOutlinedComputeNativeFunctions&&!capabilities.Contains(ShaderGraphBuilder.ComputeNativeFunctionsCapability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must explicitly support selected Compute Native function calls.",expected:ShaderGraphBuilder.ComputeNativeFunctionsCapability);
            if((program.UsesFoldRanges||program.UsesFunctionFoldRanges)&&!capabilities.Contains(ShaderGraphBuilder.FoldRangeCapability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must explicitly support bounded Fold execution.",expected:ShaderGraphBuilder.FoldRangeCapability);
            if(RenderPreviousViewShader.RequiresIncidentDirection(program)&&!capabilities.Contains(RenderPreviousViewShader.IncidentDirectionCapability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support the previous completed View incident ray.",expected:RenderPreviousViewShader.IncidentDirectionCapability);
            if(RenderIdentitySampling.RequiresIdentity(program)&&!capabilities.Contains(RenderIdentitySampling.Capability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support same-view device Depth and exact uint identity pairs.",expected:RenderIdentitySampling.Capability);
            if(materialFields&&!capabilities.Contains(MaterialShaderAuthoring.FieldCapability,StringComparer.Ordinal))throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED","The target must support same-owner pre-raster numeric Material fields.",expected:MaterialShaderAuthoring.FieldCapability);
            foreach (ShaderNativeFunction function in program.NativeData)
            {
                if (!function.Stages.Contains(program.Stage)) throw ShaderErrors.Fail("SHADER_STAGE_UNSUPPORTED", "A native function does not permit the selected stage.", actual: function.Name);
                foreach (string requirement in function.RequiredCapabilities)
                    if (!capabilities.Contains(requirement, StringComparer.Ordinal)) throw ShaderErrors.Fail("SHADER_CAPABILITY_REQUIRED", "The native function requires an unavailable capability.", expected: requirement, actual: function.Name);
            }
            bool colorMathGuard=(program.UsesTranscendentalExpressions || program.RequiresGraphFunctionChecks) && !surface && !storageCompute && (bindingAbi==PostShaderAuthoring.BindingAbi || ComputeShaderAuthoring.WithoutPackedBuffers(bindingAbi)==ColorShaderAuthoring.AbiFor(program));
            var lines = new List<string>(); var map = new List<ShaderSourceMapEntry>();
            bool coordinates=RenderViewShader.RequiresCoordinates(program);
            lines.Add(glslTranslucent?"// Generated Shader IR schema 42. Forward GLSL translucent surface.":program.HasMaterialVertexInterface?"// Generated Shader IR schema 40. Forward material vertex interface.":program.UsesTranscendentalExpressions?"// Generated Shader IR schema 36. Typed transcendental operations retain finite validation.":program.IrSchemaVersion==32?"// Generated Shader IR schema 32. Typed numerical vectors, math and booleans support Compute and Fragment without semantic conversion.":program.IrSchemaVersion==31?"// Generated Shader IR schema 31. Explicit same-view device Depth and exact uint ObjectId share one declared resource; no Motion table.":program.IrSchemaVersion==30?"// Generated Shader IR schema 30. Explicit previous completed View rays reuse Motion camera metadata; cold, cuts and off-view are invalid.":program.IrSchemaVersion==29?"// Generated Shader IR schema 29. Bounded numerical Compute Fold bodies retain loops and lexical accumulator scope.":program.IrSchemaVersion==28?"// Generated Shader IR schema 28. Selected pure Compute Native functions retain explicit calls on the verified compiler target.":program.IrSchemaVersion==27?"// Generated Shader IR schema 27. Explicit numerical Float4 component selection for Compute.":program.IrSchemaVersion==25?"// Generated Shader IR schema 25. Current-view world projection exposes signed linear View depth without inverse reconstruction.":program.IrSchemaVersion==24?"// Generated Shader IR schema 24. Explicit scoped Compute conditionals and finite literal proof policy.":program.UsesOutlinedComputeValidation?"// Generated Shader IR schema 23. Built-in Compute validation helpers use explicit function calls on the verified compiler target.":RenderShadowSampling.RequiresInterpolated(program)?"// Generated Shader IR schema 22. Directional shadow comparisons use explicit texel-center bilinear PCF; legacy shadow resources keep nearest behavior.":RenderPreviousViewShader.RequiresPreviousView(program)?"// Generated Shader IR schema 21. Explicit world points project through the previous completed camera; cold, cuts and off-view points are invalid.":bufferTexel?"// Generated Shader IR schema 20. Raw base-level numerical buffer texels use finite integer coordinates and strict extent checks.":paired?"// Generated Shader IR schema 19. Two named numerical Compute roots share one invocation and one guarded output generation.":genericCube?"// Generated Shader IR schema 18. General Color and numerical Compute HDR Cube sampling; the owning Pass supplies exact Cube mips and explicit resources.":RenderShadowSampling.IsGeneric(program)?"// Generated Shader IR schema 17. General Compute shadow visibility; the owning Pass supplies exact Scene depth maps and row-vector metadata.":cascades?"// Generated Shader IR schema 15. Explicit directional cascades; the owning Pass supplies independent depth maps, captured ViewDepth splits and blend metadata.":gbuffer?"// Generated Shader IR schema 14. Same-pixel G-buffer Surface lighting; the owning Compute Pass supplies the exact layout and captured View.":shadow?"// Generated Shader IR schema 13. Explicit directional shadow visibility; the owning opaque Fragment Pass supplies named device-depth and row-vector projection metadata.":program.IrSchemaVersion==12?"// Generated Shader IR schema 12. Explicit conditional resource fetch; upstream expressions remain eager.":RenderMotionSampling.RequiresSurfaceIdentity(program)?"// Generated Shader IR schema 11. Current Surface identity and rigid Motion; the owning Pass supplies integer attachments and completed-frame metadata.":RenderMotionSampling.RequiresMotion(program)?"// Generated Shader IR schema 10. Rigid Motion function; the owning Pass supplies current attachments and previous completed-frame metadata.":coordinates ? "// Generated Shader IR schema 9. Current View coordinate function; the owning Pass supplies explicit resources and runtime camera parameters." : RenderSurfaceSampling.RequiresSurface(program) ? "// Generated Shader IR schema 6. Compute function; the owning Pass supplies current Forward surface resources and parameters." : surface ? "// Generated Shader IR schema 4. Opaque Fragment surface; the owning Pass supplies bindings and lighting." : sampled ? "// Generated Shader IR schema 3. Compute function; the owning Pass supplies explicit sampled resources and parameters."
                : "// Generated Shader IR schema 1. Pure Compute function; the owning Pass supplies resources and parameters.");
            if (divideHelper is not null)
            {
                foreach (ShaderValueType type in new[] { ShaderValueType.Float, ShaderValueType.Float2, ShaderValueType.Float3, ShaderValueType.Float4 })
                {
                    string valueType = ShaderTypes.Slang(type);
                    lines.Add($"{valueType} {divideHelper}({valueType} a, {valueType} b);");
                    ShaderNode? divide = program.NodeData.ToArray().FirstOrDefault(node => node.Operation == ShaderOperation.Divide && node.Type == type);
                    map.Add(new(lines.Count, lines.Count, divide?.Id, divide?.Source ?? new(surface ? "<surface-divide>" : sampled ? "<sampled-divide>" : "<view-divide>", Symbol: divideHelper)));
                }
            }
            if((program.UsesTranscendentalExpressions || program.RequiresGraphFunctionChecks) && (surface || colorMathGuard))
                foreach (ShaderValueType type in new[] { ShaderValueType.Float, ShaderValueType.Float2, ShaderValueType.Float3, ShaderValueType.Float4 })
                {string name=surface?"_engineSurfaceCheck":"_engineComputeCheck";lines.Add($"{ShaderTypes.Slang(type)} {name}({ShaderTypes.Slang(type)} v);");}
            if(program.UsesTranscendentalExpressions && (surface || colorMathGuard || storageCompute))
                foreach (ShaderValueType type in new[] { ShaderValueType.Float, ShaderValueType.Float2, ShaderValueType.Float3, ShaderValueType.Float4 })
                {string name=surface?"_engineSurface":"_engineCompute";lines.Add($"{ShaderTypes.Slang(type)} {name}Sqrt({ShaderTypes.Slang(type)} v);");lines.Add($"{ShaderTypes.Slang(type)} {name}Log({ShaderTypes.Slang(type)} v);");}
            if (storageCompute)
                foreach (ShaderValueType type in new[] { ShaderValueType.Float, ShaderValueType.Float2, ShaderValueType.Float3, ShaderValueType.Float4 })
                {lines.Add($"{ShaderTypes.Slang(type)} _engineComputeCheck({ShaderTypes.Slang(type)} v);");lines.Add($"{ShaderTypes.Slang(type)} _engineComputeExp({ShaderTypes.Slang(type)} v);");}
            if(program.SemanticSchemaVersion==12||program.SemanticSchemaVersion is 16 or 17 or 18 or 19 or 20 or 21 or 22 or 23 or 24 or 25 or 27 or 28 or 29 or 31 or 32 or 33 or 36&&program.NodeData.ToArray().Any(n=>n.Operation is ShaderOperation.Sample2DWhen or ShaderOperation.ViewDepthMonotonic))
            {
                lines.Add("void _engineConditionalCoordinates(float2 uv,float lod);");lines.Add("void _engineConditionalFallback(float v); void _engineConditionalFallback(float4 v);");
                foreach(var type in program.NodeData.ToArray().Where(n=>n.Operation==ShaderOperation.Sample2DWhen&&n.Type is ShaderValueType.Float2 or ShaderValueType.Float3).Select(n=>n.Type).Distinct())
                    lines.Add("void _engineConditionalFallback("+(type==ShaderValueType.Float2?"float2":"float3")+" v);");
            }
            foreach (var resource in program.ResourceData)
            {
                if(resource.Kind==RenderGBufferSampling.Kind)continue;
                if(RenderShadowSampling.IsShadow(resource.Kind))
                {
                    lines.Add($"float _engineShadowVisibility_{resource.Name}(float3 position);");
                    if(RenderShadowSampling.RequiresReceiverPlane(program))lines.Add($"float _engineShadowVisibility_{resource.Name}(float3 position,float3 receiverNormal);");
                    ShaderNode? origin=program.NodeData.ToArray().FirstOrDefault(n=>n.Name==resource.Name&&n.Operation is ShaderOperation.ShadowVisibility or ShaderOperation.DirectLightingShadowed);
                    map.Add(new(lines.Count,lines.Count,origin?.Id,origin?.Source??new("<shadow-resource>",Symbol:resource.Name)));
                    if(program.NodeData.ToArray().Any(n=>n.Name==resource.Name&&n.Operation==ShaderOperation.DirectLightingShadowed))
                    {lines.Add($"float3 _engineDirectLightingShadowed_{resource.Name}(float4 color,float metallic,float roughness,float3 normal,float3 position,float3 viewDirection);");map.Add(new(lines.Count,lines.Count,origin?.Id,origin?.Source??new("<shadow-resource>",Symbol:resource.Name)));}
                    if(program.NodeData.ToArray().Any(n=>n.Name==resource.Name&&n.Operation==ShaderOperation.DirectLightingShadowed&&n.Arguments.Length==7))lines.Add($"float3 _engineDirectLightingShadowed_{resource.Name}(float4 color,float metallic,float roughness,float3 normal,float3 position,float3 viewDirection,float3 receiverNormal);");
                    continue;
                }
                lines.Add(resource.Kind=="sceneLights"?"float3 _engineDirectLighting(float4 color,float metallic,float roughness,float3 normal,float3 position,float3 viewDirection);":$"{ShaderTypes.Slang(resource.Type)} _engineSample_{resource.Name}({(resource.Kind=="textureCube"?"float3 direction":"float2 uv")}, float lod);");
                ShaderNode? sample = program.NodeData.ToArray().FirstOrDefault(node => node.Operation is ShaderOperation.Sample2D or ShaderOperation.Sample2DWhen && node.Name == resource.Name);
                map.Add(new(lines.Count, lines.Count, sample?.Id, sample?.Source ?? new("<sampled-resource>", Symbol: resource.Name)));
                if (ThreeDepthCompareSampling.Uses(program, resource.Name))
                    lines.Add($"float {ThreeDepthCompareSampling.Function(resource.Name)}(float2 uv, float reference);");
                if(program.NodeData.ToArray().Any(n=>n.Operation==ShaderOperation.BufferExtent&&n.Name==resource.Name))
                    lines.Add($"float2 _engineBufferExtent_{resource.Name}({(resource.HasTexelLevel ? "float lod" : "")});");
                var implicitImage = program.NodeData.ToArray().FirstOrDefault(node => node.Operation == ShaderOperation.SampleImageImplicit && node.Name == resource.Name);
                if (implicitImage is not null)
                {
                    if (program.NodeData.ToArray().Any(node => node.Operation == ShaderOperation.SampleImageImplicit &&
                        node.Name == resource.Name && node.Arguments.Length == 1))
                        lines.Add($"float4 _engineSampleImage_{resource.Name}(float2 uv);");
                    if (program.NodeData.ToArray().Any(node => node.Operation == ShaderOperation.SampleImageImplicit &&
                        node.Name == resource.Name && node.Arguments.Length == 3))
                        lines.Add($"float4 _engineSampleImage_{resource.Name}(float2 uv, float2 dx, float2 dy);");
                    map.Add(new(lines.Count, lines.Count, implicitImage.Id, implicitImage.Source));
                }
                var implicitCube = program.NodeData.ToArray().FirstOrDefault(node => node.Operation == ShaderOperation.SampleCube
                    && node.Name == resource.Name && node.Values is [1f]);
                if (implicitCube is not null)
                {
                    if (program.NodeData.ToArray().Any(node => node.Operation == ShaderOperation.SampleCube &&
                        node.Name == resource.Name && node.Arguments.Length == 1))
                        lines.Add($"float4 _engineSampleCubeImplicit_{resource.Name}(float3 direction);");
                    if (program.NodeData.ToArray().Any(node => node.Operation == ShaderOperation.SampleCube &&
                        node.Name == resource.Name && node.Arguments.Length == 3))
                        lines.Add($"float4 _engineSampleCubeImplicit_{resource.Name}(float3 direction, float3 dx, float3 dy);");
                    map.Add(new(lines.Count, lines.Count, implicitCube.Id, implicitCube.Source));
                }
                var texel=program.NodeData.ToArray().FirstOrDefault(node=>node.Operation==ShaderOperation.SampleBufferTexel&&node.Name==resource.Name);
                if(texel is not null)
                {lines.Add($"float4 _engineLoadBufferTexel_{resource.Name}(float2 texel{(resource.HasTexelLevel ? ", float lod" : "")});");map.Add(new(lines.Count,lines.Count,texel.Id,texel.Source));}
                var identity=program.NodeData.ToArray().FirstOrDefault(node=>node.Operation==ShaderOperation.SampleSurfaceIdentity&&node.Name==resource.Name);
                if(identity is not null)
                {lines.Add($"float4 _engineSurfaceIdentity_{resource.Name}(float2 uv);");map.Add(new(lines.Count,lines.Count,identity.Id,identity.Source));}
            }
            if(RenderPreviousViewShader.RequiresPreviousView(program)){lines.Add("float4 _enginePreviousViewProject(float3 worldPosition);");var previousPoint=program.NodeData.ToArray().First(n=>RenderPreviousViewShader.IsOperation(n.Operation));map.Add(new(lines.Count,lines.Count,previousPoint.Id,previousPoint.Source));}
            if(RenderPreviousViewShader.RequiresIncidentDirection(program)){lines.Add("float4 _enginePreviousViewRay(float2 uv);");var ray=program.NodeData.ToArray().First(n=>n.Operation is ShaderOperation.PreviousViewIncidentDirection or ShaderOperation.PreviousViewIncidentValid);map.Add(new(lines.Count,lines.Count,ray.Id,ray.Source));}
            if(coordinates)
            {
                foreach(var node in program.NodeData.ToArray().Where(n=>RenderViewShader.IsOperation(n.Operation)).GroupBy(n=>n.Operation).Select(g=>g.First()))
                {
                    if(ReconstructOperation(node.Operation)||ProjectOperation(node.Operation))continue;
                    string arguments=node.Operation==ShaderOperation.ViewDepthBounds?"float2 lo,float2 hi,float minimum,float maximum":node.Operation is ShaderOperation.ViewWorldPosition or ShaderOperation.ViewDepth or ShaderOperation.ViewDistance or ShaderOperation.ViewValid?"float2 uv,float depth":node.Operation is ShaderOperation.ViewEye or ShaderOperation.ViewTexelSize?"":node.Operation is ShaderOperation.ViewTexelUv or ShaderOperation.ViewDepthMonotonic?"float2 uv":"float3 worldPosition";
                    if (node.Operation == ShaderOperation.ViewMatrixColumn) arguments = "float column";
                    lines.Add($"{ShaderTypes.Slang(node.Type)} _engine{node.Operation}({arguments});");map.Add(new(lines.Count,lines.Count,node.Id,node.Source));
                }
                var reconstruct=program.NodeData.ToArray().FirstOrDefault(n=>ReconstructOperation(n.Operation));
                if(reconstruct is not null){lines.Add("void _engineViewReconstruct(float2 uv,float deviceDepth,out float3 worldPosition,out float viewDepth,out float cameraDistance,out bool surfaceValid);");map.Add(new(lines.Count,lines.Count,reconstruct.Id,reconstruct.Source));}
                var project=program.NodeData.ToArray().FirstOrDefault(n=>ProjectOperation(n.Operation));
                if(project is not null){lines.Add("void _engineViewProject(float3 position,out float2 uv,out float depth,out bool valid);");map.Add(new(lines.Count,lines.Count,project.Id,project.Source));}
                var projectDepth=program.NodeData.ToArray().FirstOrDefault(n=>n.Operation==ShaderOperation.ViewProjectedViewDepth);
                if(projectDepth is not null){lines.Add("void _engineViewProjectWithDepth(float3 position,out float2 uv,out float depth,out float viewDepth,out bool valid);");map.Add(new(lines.Count,lines.Count,projectDepth.Id,projectDepth.Source));}
            }
            lines.Add("float3 _engineEncodeSrgb(float3 c) { return float3(c.x<=0.0031308?c.x*12.92:1.055*pow(c.x,1.0/2.4)-0.055,c.y<=0.0031308?c.y*12.92:1.055*pow(c.y,1.0/2.4)-0.055,c.z<=0.0031308?c.z*12.92:1.055*pow(c.z,1.0/2.4)-0.055); }");
            foreach (ShaderNativeFunction function in program.NativeData)
            {
                lines.Add($"{(program.OutlinedComputeNativeFunctions.Contains(function.Name,StringComparer.Ordinal)?"[noinline] ":"")}{ShaderTypes.Slang(function.ReturnType)} {function.Name}({string.Join(", ", function.Parameters.Select(parameter => ShaderTypes.Slang(parameter.Type) + " " + parameter.Name))}) {{ return ({function.Expression}); }}");
                ShaderNode? call = program.NodeData.ToArray().FirstOrDefault(node => node.Operation == ShaderOperation.Native && node.Name == function.Name);
                map.Add(new(lines.Count, lines.Count, call?.Id, function.Source ?? call?.Source ?? new("<native-expression>", Symbol: function.Name)));
            }
            bool graphLocalCheck = program.RequiresGraphFunctionChecks && !storageCompute && !surface && !colorMathGuard;
            if(glslVertex&&!program.UsesThreeGpuMath)ShaderGlslVertexChecks.EmitHelpers(lines,program);
            if(!program.UsesThreeGpuMath && (glslTranslucent || checkedFunction is not null && !glslVertex))ShaderGlslTranslucentChecks.EmitHelpers(lines,program);
            if (graphLocalCheck&&!glslVertex)
            {
                lines.Add("static bool _engineGraphInvalid;");
                foreach (var type in new[] { ShaderValueType.Float, ShaderValueType.Float2, ShaderValueType.Float3, ShaderValueType.Float4 })
                {
                    string t = ShaderTypes.Slang(type);
                    lines.Add($"{t} _engineGraphCheck({t} v) {{ if(!all((asuint(v)&2139095040)!=2139095040)) {{ _engineGraphInvalid=true; return {t}(0); }} return v; }}");
                }
            }
            if (program.UsesGlslRuntimeControl)
                lines.Add($"static bool {ShaderGlslControl.LimitReached}; static uint {ShaderGlslControl.InvocationIterations};");
            int functionSiteOffset=program.NodeData.Length;
            foreach (var function in program.GraphFunctionData)
            {
                bool checkBody = !finalOnly && (checkedFunction is null || checkedFunction == function.Name);
                // Keep shared SDK noise bodies from expanding again in Slang, including nested fBm calls.
                string attribute = checkedFunction is null ? (function.IsGlslNoiseLibrary ? "[noinline] " : "")
                    : checkBody ? "" : "[noinline] ";
                lines.Add($"{attribute}{ShaderTypes.Slang(function.ReturnType)} {function.Name}({string.Join(", ", function.Parameters.Select(p => ShaderTypes.Slang(p.Type) + " " + p.Name))})");
                lines.Add("{");
                var functionNodes = function.NodeData.ToArray();
                var functionScope = function.ScopeProgram();
                string CheckedGraph(string expression, ShaderValueType type,int? nodeId=null)
                {
                    if (!checkBody || !ShaderTypes.Numeric(type)) return expression;
                    if(glslRaster)
                    {
                        int site=functionSiteOffset+(nodeId??function.OutputNodeId)+1;
                        return FormattableString.Invariant($"{faultPrefix}Checked({expression},{site}u)");
                    }
                    string check = surface ? "_engineSurfaceCheck" : graphLocalCheck ? "_engineGraphCheck" : "_engineComputeCheck";
                    return check + "(" + expression + ")";
                }
                void EmitGraphNode(ShaderNode node)
                {
                    int start = lines.Count + 1;
                    if (ShaderGlslControl.IsOperation(node))
                    {
                        ShaderGlslControl.Emit(node, lines, functionNodes);
                        map.Add(new(start, lines.Count, node.Id, node.Source));
                        return;
                    }
                    string expression = Expression(node,divideHelper);
                    expression=glslRaster&&checkBody&&ShaderTypes.Numeric(node.Type)?
                        ShaderGlslVertexChecks.CheckedExpression(node,expression,functionSiteOffset+node.Id+1,faultPrefix, checkedFunction is not null):CheckedGraph(expression,node.Type,node.Id);
                    lines.Add($"    {(!program.UsesThreeGpuMath && (finalOnly||glslRaster) && ShaderTypes.Numeric(node.Type) ? "precise " : "")}{ShaderTypes.Slang(node.Type)} _engineN{node.Id} = {expression};");
                    map.Add(new(start, lines.Count, node.Id, node.Source));
                }
                if (!functionScope.UsesFoldRanges && !functionScope.UsesConditionalRegions)
                {
                    foreach (var node in functionNodes) EmitGraphNode(node);
                }
                else
                {
                    var regions = functionScope.UsesFoldRanges ? ShaderFoldRanges.Validate(functionScope) :
                        ShaderConditionalRegions.Validate(functionScope).ToDictionary(p => p.Key, p => new ShaderFoldRanges.Region(p.Value.Start, p.Value.Result, false));
                    foreach (var node in functionNodes.Where(n => n.Operation == ShaderOperation.Input)) EmitGraphNode(node);
                    void EmitGraphRange(int begin, int end)
                    {
                        for (int i = begin; i < end; i++)
                        {
                            var region = regions.Values.Where(r => r.Start == i && r.Result.Id < end).OrderByDescending(r => r.Result.Id).FirstOrDefault();
                            if (region is not null)
                            {
                                var node = region.Result; int start = lines.Count + 1; string type = ShaderTypes.Slang(node.Type);
                                string Ref(int id) => "_engineN" + id.ToString(CultureInfo.InvariantCulture);
                                if (region.Fold)
                                {
                                    lines.Add($"    {type} {Ref(node.Id)} = {CheckedGraph(Ref(node.Arguments[0]), node.Type)};");
                                    lines.Add($"    [loop] for (uint _engineFoldIteration{node.Id}=0; _engineFoldIteration{node.Id}<{(int)node.Values[0]}u; ++_engineFoldIteration{node.Id}) {{");
                                    lines.Add($"        float {Ref(node.Arguments[1])} = float(_engineFoldIteration{node.Id});");
                                    lines.Add($"        {type} {Ref(node.Arguments[2])} = {CheckedGraph(Ref(node.Id), node.Type)};");
                                    EmitGraphRange(region.Start + 2, node.Id);
                                    lines.Add($"        {Ref(node.Id)} = {CheckedGraph(Ref(node.Arguments[3]), node.Type)};"); lines.Add("    }");
                                }
                                else
                                {
                                    lines.Add($"    {type} {Ref(node.Id)} = {CheckedGraph(Ref(node.Arguments[1]), node.Type)};");
                                    lines.Add($"    [branch] if ({Ref(node.Arguments[0])}) {{");
                                    EmitGraphRange(region.Start, node.Id);
                                    lines.Add($"        {Ref(node.Id)} = {CheckedGraph(Ref(node.Arguments[2]), node.Type)};"); lines.Add("    }");
                                }
                                map.Add(new(start, lines.Count, node.Id, node.Source)); i = node.Id; continue;
                            }
                            if (functionNodes[i].Operation != ShaderOperation.Input) EmitGraphNode(functionNodes[i]);
                        }
                    }
                    EmitGraphRange(0, functionNodes.Length);
                }
                lines.Add($"    return _engineN{function.OutputNodeId};"); lines.Add("}");
                functionSiteOffset+=functionNodes.Length;
            }
            if(program.UsesConditionalRegions||program.UsesFoldRanges)
            {
                lines.Add("static bool _engineWhenInvalid;");
                foreach(var type in new[] { ShaderValueType.Float,ShaderValueType.Float2,ShaderValueType.Float3,ShaderValueType.Float4 })
                {
                    string valueType=ShaderTypes.Slang(type);
                    lines.Add($"{(outlineLarge?"[noinline] ":"")}{valueType} _engineWhenCheck({valueType} v) {{ if(!all((asuint(v)&2139095040)!=2139095040)) {{ _engineWhenInvalid=true; return {valueType}(0); }} return v; }}");
                }
            }
            if(program.VertexNormalNodeId is not null)
                lines.Add("struct _engineVertexResult { float4 position; float3 normal; "+(glslVertex?"uint fault; "+
                    string.Concat(vertexVaryings.Select((v,i)=>UsedVarying(v)?FormattableString.Invariant($"{ShaderTypes.Slang(v.Type)} varying{i}; "):"")):"")+"};");
            var raster = program.SurfaceOutputs?.Raster?.Additional().ToArray();
            int? threeColor = MaterialShaderAuthoring.IsThreeBlendCutout(program) ||
                MaterialShaderAuthoring.IsGlslDiscard(program) && MaterialShaderAuthoring.WritesThreeRgba(program)
                ? MaterialShaderAuthoring.ThreeCutoutColor(program) : null;
            if(surface)lines.Add("struct _engineSurface { float4 baseColor; "+(threeColor.HasValue ? "float threeAlpha; " : "")+"float metallic; float roughness; float3 emission; float3 normal; "+(program.SurfaceOutputs!.LightingRadiance is not null?"float3 lightingRadiance; ":"")+(program.SurfaceOutputs.Temporal is not null?"float3 previousWorldPosition; bool temporalValid; float temporalIdentity; float temporalReactive; ":"")+(program.SurfaceOutputs.FragmentDepth is not null?"float deviceDepth; ":"")+
                (program.SurfaceOutputs.ThreePbrFactors is not null ? "float2 threePbrFactors; " : "") + (program.SurfaceOutputs.Physical is not null ? "float4 coatAnisotropy; float3 coatNormal; float4 film; float4 specular; float ior; float4 sheen; " : "")+
                (raster is null ? "" : string.Concat(raster.Select((_, index) => $"float4 raster{index}; ")))+"};");
            if(paired)
            {
                var multiple = program.ComputePairOutputs!;
                lines.Add("struct _engineComputePair { float4 first; float4 second;" +
                    (multiple.Third is null ? "" : " float4 third;") + (multiple.Fourth is null ? "" : " float4 fourth;") + " };");
            }
            if (program.UsesUniformIndex)
                foreach (var read in program.NodeData)
                    if (read.Operation == ShaderOperation.UniformIndex)
                        lines.Add(UniformIndexSource.Signature(program, read) + ";");
            int entryLine=lines.Count;
            lines.Add($"{(surface?"_engineSurface":paired?"_engineComputePair":program.VertexNormalNodeId is not null?"_engineVertexResult":"float4")} {program.EntryPoint}({string.Join(", ", program.Parameters.Select(parameter => ShaderTypes.Slang(parameter.Type) + " " + parameter.Name))})");
            lines.Add("{");
            if (program.UsesGlslRuntimeControl)
                lines.Add($"    {ShaderGlslControl.LimitReached} = false; {ShaderGlslControl.InvocationIterations} = 0u;");
            if(glslRaster)lines.Add($"    {faultPrefix}Fault=0u;");
            else if (graphLocalCheck) lines.Add("    _engineGraphInvalid=false;");
            var projectedDepthArguments=program.NodeData.ToArray().Where(n=>n.Operation==ShaderOperation.ViewProjectedViewDepth).Select(n=>n.Arguments[0]).ToHashSet();
            // Multi-result camera operations share one guarded call for identical node inputs.
            // The helper's invalid flag is monotonic, so reusing outputs preserves candidate rejection.
            void EmitOne(ShaderNode node, Dictionary<string,int> coordinateGroups)
            {
                if(discarded.Contains(node.Id))return;
                int lineStart=lines.Count+1;
                if (ShaderGlslControl.IsOperation(node))
                {
                    if (node.Name == "discard-coverage")
                    {
                        string valid = finalOnly ? "" : "!_engineSurfaceInvalid && ";
                        lines.Add($"    [branch] if ({valid}_engineN{node.Arguments[0]}) discard;");
                    }
                    else ShaderGlslControl.Emit(node, lines, program.NodeData);
                    map.Add(new(lineStart, lines.Count, node.Id, node.Source));
                    return;
                }
                string expression = node.Operation == ShaderOperation.UniformIndex
                    ? UniformIndexSource.Call(program, node) : Expression(node, divideHelper);
                if(coordinates&&(ReconstructOperation(node.Operation)||ProjectOperation(node.Operation)))
                {
                    bool reconstruct=ReconstructOperation(node.Operation);
                    string key=(reconstruct?"reconstruct:":"project:")+string.Join(",",node.Arguments);
                    if(!coordinateGroups.TryGetValue(key,out int group))
                    {
                        group=node.Id;coordinateGroups.Add(key,group);
                        string prefix="_engineViewGroup"+group.ToString(CultureInfo.InvariantCulture);
                        if(reconstruct)
                        {
                            lines.Add($"    float3 {prefix}Position; float {prefix}Depth, {prefix}Distance; bool {prefix}Valid;");
                            lines.Add($"    _engineViewReconstruct(_engineN{node.Arguments[0]}, _engineN{node.Arguments[1]}, {prefix}Position, {prefix}Depth, {prefix}Distance, {prefix}Valid);");
                        }
                        else
                        {
                            if(projectedDepthArguments.Contains(node.Arguments[0]))
                            {
                                lines.Add($"    float2 {prefix}Uv; float {prefix}Depth, {prefix}ViewDepth; bool {prefix}Valid;");
                                lines.Add($"    _engineViewProjectWithDepth(_engineN{node.Arguments[0]}, {prefix}Uv, {prefix}Depth, {prefix}ViewDepth, {prefix}Valid);");
                            }
                            else
                            {
                                lines.Add($"    float2 {prefix}Uv; float {prefix}Depth; bool {prefix}Valid;");
                                lines.Add($"    _engineViewProject(_engineN{node.Arguments[0]}, {prefix}Uv, {prefix}Depth, {prefix}Valid);");
                            }
                        }
                    }
                    string field=node.Operation switch{ShaderOperation.ViewWorldPosition=>"Position",ShaderOperation.ViewDepth or ShaderOperation.ViewProjectedDepth=>"Depth",ShaderOperation.ViewProjectedViewDepth=>"ViewDepth",ShaderOperation.ViewDistance=>"Distance",ShaderOperation.ViewProjectedUv=>"Uv",_=>"Valid"};
                    expression="_engineViewGroup"+group.ToString(CultureInfo.InvariantCulture)+field;
                }
                if(node.Operation==ShaderOperation.Sample2DWhen)
                {
                    string conditionalSample=$"_engineSample_{node.Name}(_engineN{node.Arguments[0]}, _engineN{node.Arguments[1]})";
                    if(!finalOnly)lines.Add($"    _engineConditionalCoordinates(_engineN{node.Arguments[0]}, _engineN{node.Arguments[1]});");
                    if(!finalOnly)lines.Add($"    _engineConditionalFallback(_engineN{node.Arguments[3]});");
                    lines.Add($"    {ShaderTypes.Slang(node.Type)} _engineN{node.Id} = _engineN{node.Arguments[3]};");
                    lines.Add($"    [branch] if (_engineN{node.Arguments[2]}) {{ _engineN{node.Id} = {conditionalSample}; }}");
                    if(storageCompute&&!finalOnly)lines.Add($"    _engineN{node.Id} = _engineComputeCheck(_engineN{node.Id});");
                    map.Add(new(lineStart,lines.Count,node.Id,node.Source));return;
                }
                if(!finalOnly && !glslTranslucent && checkedFunction is null && program.UsesTranscendentalExpressions && (surface || colorMathGuard || storageCompute) && node.Operation is ShaderOperation.Sqrt or ShaderOperation.Log)
                    expression=(surface?"_engineSurface":"_engineCompute")+(node.Operation==ShaderOperation.Sqrt?"Sqrt(":"Log(")+"_engineN"+node.Arguments[0].ToString(CultureInfo.InvariantCulture)+")";
                if(!finalOnly&&storageCompute&&node.Operation==ShaderOperation.Exp)expression="_engineComputeExp(_engineN"+node.Arguments[0].ToString(CultureInfo.InvariantCulture)+")";
                if(!finalOnly && storageCompute && ShaderTypes.Numeric(node.Type) && !ShaderComputeConstantProofs.ReusesFiniteConstant(program,node)) expression = "_engineComputeCheck(" + expression + ")";
                else if(!finalOnly && !glslTranslucent && checkedFunction is null && (surface||colorMathGuard) && node.Operation is ShaderOperation.Sin or ShaderOperation.Cos or ShaderOperation.Sqrt or ShaderOperation.Log or ShaderOperation.Atan2) expression=(surface?"_engineSurfaceCheck(":"_engineComputeCheck(")+expression+")";
                if(!finalOnly&&program.UsesFoldRanges&&!storageCompute&&ShaderTypes.Numeric(node.Type)&&node.Operation is not(ShaderOperation.Input or ShaderOperation.Uniform))expression="_engineWhenCheck("+expression+")";
                if(!finalOnly&&structuredControl&&(node.Operation is ShaderOperation.Input or ShaderOperation.Uniform)&&ShaderTypes.Numeric(node.Type))expression="_engineWhenCheck("+expression+")";
                if(glslRaster&&!finalOnly&&ShaderTypes.Numeric(node.Type)&&node.Operation is not ShaderOperation.Constant)
                    expression=ShaderGlslVertexChecks.CheckedExpression(node,expression,node.Id+1,faultPrefix, checkedFunction is not null);
                string precision=!program.UsesThreeGpuMath && (finalOnly||glslRaster)&&ShaderTypes.Numeric(node.Type)?"precise ":"";
                lines.Add($"    {precision}{ShaderTypes.Slang(node.Type)} _engineN{node.Id} = {expression};");
                map.Add(new(lineStart, lines.Count, node.Id, node.Source));
            }
            var coordinateGroups=new Dictionary<string,int>(StringComparer.Ordinal);
            if (shadowAlpha is { } alpha)
            {
                var nodes = program.NodeData;
                var coverage = new bool[nodes.Length];
                coverage[alpha] = true;
                for (int id = alpha; id >= 0; id--)
                    if (coverage[id])
                        foreach (int argument in nodes[id].Arguments) coverage[argument] = true;

                foreach (var node in nodes)
                    if (coverage[node.Id]) EmitOne(node, coordinateGroups);
                lines.Add($"    [branch] if (_engineN{alpha} < 0.5) discard;");
                foreach (var node in nodes)
                    if (!coverage[node.Id]) EmitOne(node, coordinateGroups);
            }
            else if(program.UsesFoldRanges)
            {
                var shaderNodes=program.NodeData.ToArray();var regions=ShaderFoldRanges.Validate(program);
                lines.Add("    _engineWhenInvalid=false;");
                foreach(var node in shaderNodes.Where(n=>n.Operation is ShaderOperation.Input or ShaderOperation.Uniform))EmitOne(node,coordinateGroups);
                string Checked(int id)=>finalOnly?"_engineN"+id.ToString(CultureInfo.InvariantCulture):"_engineWhenCheck(_engineN"+id.ToString(CultureInfo.InvariantCulture)+")";
                void EmitRange(int begin,int end,Dictionary<string,int> groups)
                {
                    for(int i=begin;i<end;i++)
                    {
                        var region=regions.Values.Where(r=>r.Start==i&&r.Result.Id<end).OrderByDescending(r=>r.Result.Id).FirstOrDefault();
                        if(region is not null)
                        {
                            var node=region.Result;int lineStart=lines.Count+1;string type=ShaderTypes.Slang(node.Type);
                            if(region.Fold)
                            {
                                lines.Add($"    {type} _engineN{node.Id} = {Checked(node.Arguments[0])};");
                                lines.Add($"    [loop] for (uint _engineFoldIteration{node.Id}=0; _engineFoldIteration{node.Id}<{(int)node.Values[0]}u; ++_engineFoldIteration{node.Id}) {{");
                                int index=node.Arguments[1],accumulator=node.Arguments[2];int placeholderStart=lines.Count+1;
                                lines.Add($"        float _engineN{index} = float(_engineFoldIteration{node.Id});");
                                map.Add(new(placeholderStart,lines.Count,index,shaderNodes[index].Source));placeholderStart=lines.Count+1;
                                lines.Add($"        {type} _engineN{accumulator} = {Checked(node.Id)};");
                                map.Add(new(placeholderStart,lines.Count,accumulator,shaderNodes[accumulator].Source));
                                EmitRange(region.Start+2,node.Id,new(groups,StringComparer.Ordinal));
                                lines.Add($"        _engineN{node.Id} = {Checked(node.Arguments[3])};");lines.Add("    }");
                            }
                            else
                            {
                                string fallback="_engineN"+node.Arguments[1].ToString(CultureInfo.InvariantCulture);
                                if(ShaderTypes.Numeric(node.Type))fallback=Checked(node.Arguments[1]);
                                lines.Add($"    {type} _engineN{node.Id} = {fallback};");lines.Add($"    [branch] if (_engineN{node.Arguments[0]}) {{");
                                EmitRange(region.Start,node.Id,new(groups,StringComparer.Ordinal));
                                string result="_engineN"+node.Arguments[2].ToString(CultureInfo.InvariantCulture);
                                if(ShaderTypes.Numeric(node.Type))result=Checked(node.Arguments[2]);
                                lines.Add($"        _engineN{node.Id} = {result};");lines.Add("    }");
                            }
                            map.Add(new(lineStart,lines.Count,node.Id,node.Source));i=node.Id;continue;
                        }
                        if(shaderNodes[i].Operation is ShaderOperation.Input or ShaderOperation.Uniform)continue;
                        EmitOne(shaderNodes[i],groups);
                    }
                }
                EmitRange(0,shaderNodes.Length,coordinateGroups);
            }
            else if(!program.UsesConditionalRegions)
            {
                if (program.UsesGlslRuntimeControl)
                    foreach (var node in program.NodeData)
                        if (node.Operation is ShaderOperation.Input or ShaderOperation.Uniform) EmitOne(node, coordinateGroups);
                foreach(var node in program.NodeData)
                    if (!program.UsesGlslRuntimeControl || node.Operation is not (ShaderOperation.Input or ShaderOperation.Uniform)) EmitOne(node,coordinateGroups);
            }
            else
            {
                var shaderNodes=program.NodeData.ToArray();
                var regions=ShaderConditionalRegions.Validate(program);
                lines.Add("    _engineWhenInvalid=false;");
                // Parameters are global dependencies even when declared inside an authored body.
                foreach(var node in shaderNodes.Where(n=>n.Operation is ShaderOperation.Input or ShaderOperation.Uniform))EmitOne(node,coordinateGroups);
                void EmitRange(int begin,int end,Dictionary<string,int> groups)
                {
                    for(int i=begin;i<end;i++)
                    {
                        var region=regions.Values.Where(r=>r.Start==i&&r.Result.Id<end).OrderByDescending(r=>r.Result.Id).FirstOrDefault();
                        if(region is not null)
                        {
                            var node=region.Result;int lineStart=lines.Count+1;
                            string fallback="_engineN"+node.Arguments[1].ToString(CultureInfo.InvariantCulture);
                            if(!finalOnly&&ShaderTypes.Numeric(node.Type))fallback="_engineWhenCheck("+fallback+")";
                            lines.Add($"    {ShaderTypes.Slang(node.Type)} _engineN{node.Id} = {fallback};");
                            lines.Add($"    [branch] if (_engineN{node.Arguments[0]}) {{");
                            EmitRange(region.Start,node.Id,new(groups,StringComparer.Ordinal));
                            string result="_engineN"+node.Arguments[2].ToString(CultureInfo.InvariantCulture);
                            if(!finalOnly&&ShaderTypes.Numeric(node.Type))result="_engineWhenCheck("+result+")";
                            lines.Add($"        _engineN{node.Id} = {result};");lines.Add("    }");
                            map.Add(new(lineStart,lines.Count,node.Id,node.Source));i=node.Id;continue;
                        }
                        if(shaderNodes[i].Operation is ShaderOperation.Input or ShaderOperation.Uniform)continue;
                        EmitOne(shaderNodes[i],groups);
                    }
                }
                EmitRange(0,shaderNodes.Length,coordinateGroups);
            }
            if(program.SurfaceOutputs is {} outputs){string resultName=MaterialShaderAuthoring.IsBound(program)||bindingAbi is MaterialShaderAuthoring.BoundSurfaceBindingAbi or MaterialShaderAuthoring.ResourceSurfaceBindingAbi or MaterialShaderAuthoring.ShadowSurfaceBindingAbi or MaterialShaderAuthoring.CascadeShadowSurfaceBindingAbi or MaterialShaderAuthoring.FieldSurfaceBindingAbi or MaterialShaderAuthoring.MaskedSurfaceBindingAbi or MaterialShaderAuthoring.PremultipliedSurfaceBindingAbi or MaterialShaderAuthoring.PremultipliedTemporalBindingAbi?"_engineSurfaceResult":"result";lines.Add($"    _engineSurface {resultName}; {resultName}.baseColor=_engineN{outputs.BaseColor};{resultName}.metallic=_engineN{outputs.Metallic};{resultName}.roughness=_engineN{outputs.Roughness};{resultName}.emission=_engineN{outputs.Emission};{resultName}.normal=_engineN{outputs.Normal};"+(outputs.LightingRadiance is {} light?$"{resultName}.lightingRadiance=_engineN{light};":"")+(outputs.Temporal is {} t?$"{resultName}.previousWorldPosition=_engineN{t.PreviousWorldPosition};{resultName}.temporalValid=_engineN{t.Valid};{resultName}.temporalIdentity=_engineN{t.Identity};{resultName}.temporalReactive=_engineN{t.Reactive};":"")+(outputs.FragmentDepth is {} depth?$"{resultName}.deviceDepth=_engineN{depth};":"")
                +(threeColor is { } rgbaNode ? $"{resultName}.threeAlpha=_engineN{rgbaNode}.w;" : "")
                +(outputs.ThreePbrFactors is { } factors ? $"{resultName}.threePbrFactors=_engineN{factors};" : "")
                +(outputs.Physical is {} p
                    ? $"{resultName}.coatAnisotropy=_engineN{p.CoatAnisotropy};{resultName}.coatNormal=_engineN{p.CoatNormal};"
                        + $"{resultName}.film=_engineN{p.Film};{resultName}.specular=_engineN{p.Specular};{resultName}.ior=_engineN{p.Ior};{resultName}.sheen=_engineN{p.Sheen};"
                    : "")+(raster is null ? "" : string.Concat(raster.Select((output, index) =>
                        $"{resultName}.raster{index}=_engineN{output.NodeId};")))+$"return {resultName};");}
            else if(program.VertexNormalNodeId is {} vertexNormal)
            {
                if(!glslVertex)lines.Add($"    _engineVertexResult _engineVertexOutput; _engineVertexOutput.position=_engineN{program.OutputNodeId};_engineVertexOutput.normal=_engineN{vertexNormal};return _engineVertexOutput;");
                else
                {
                    string CheckedRoot(int id)=>program.UsesThreeGpuMath ? $"_engineN{id}" : FormattableString.Invariant($"_engineVertexChecked(_engineN{id},{id+1}u)");
                    lines.Add($"    _engineVertexResult _engineVertexOutput; _engineVertexOutput.position={CheckedRoot(program.OutputNodeId)};_engineVertexOutput.normal={CheckedRoot(vertexNormal)};");
                    for(int i=0;i<vertexVaryings.Length;i++)
                        if(UsedVarying(vertexVaryings[i]))
                            lines.Add(FormattableString.Invariant($"    _engineVertexOutput.varying{i}={CheckedRoot(vertexVaryings[i].NodeId!.Value)};"));
                    lines.Add("    _engineVertexOutput.fault="+(program.UsesThreeGpuMath ? "0u" : "_engineVertexFault")+";return _engineVertexOutput;");
                }
            }
            else if(program.ComputePairOutputs is {} pair)
            {
                string[] fields = ["first", "second", "third", "fourth"];
                var assignments = pair.Ordered().Select((output, index) => "_engineComputePairResult." + fields[index] + "=" +
                    (structuredControl ? $"(_engineWhenInvalid?float4(asfloat(2143289344)):_engineN{output.NodeId})" : $"_engineN{output.NodeId}") + ";");
                lines.Add("    _engineComputePair _engineComputePairResult; " + string.Concat(assignments) + "return _engineComputePairResult;");
            }
            else if(finalOnly && !program.UsesThreeGpuMath)lines.Add($"    return all((asuint(_engineN{program.OutputNodeId})&2139095040)!=2139095040)?_engineN{program.OutputNodeId}:float4(asfloat(2143289344));");
            else lines.Add(structuredControl?$"    return {(graphLocalCheck ? "(_engineWhenInvalid||_engineGraphInvalid)" : "_engineWhenInvalid")}?float4(asfloat(2143289344)):_engineN{program.OutputNodeId};":graphLocalCheck?$"    return _engineGraphInvalid?float4(asfloat(2143289344)):_engineN{program.OutputNodeId};":$"    return _engineN{program.OutputNodeId};");
            lines.Add("}");
            if(outlineLarge && !program.UsesGlslRuntimeControl)
                ShaderLargeProgramEmission.Split(lines,map,program,entryLine);
            string source = string.Join("\n", lines) + "\n";
            long sourceBytes = Encoding.UTF8.GetByteCount(source);
            long sourceLimit = program.Capacity == ShaderCapacity.DeviceBudget ? program.InputBudgetBytes : 1048576;
            if (sourceBytes > sourceLimit)
            {
                if (program.Capacity == ShaderCapacity.DeviceBudget)
                    throw ShaderErrors.Fail("SHADER_SOURCE_BOUNDS", "生成Sourceが選択した入力予算を超えています。",
                        expected: sourceLimit.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        actual: sourceBytes.ToString(System.Globalization.CultureInfo.InvariantCulture), hint: "ShaderProgram.InputBudgetBytes");
                throw ShaderErrors.Fail("SHADER_SOURCE_BOUNDS", "生成Sourceが選択した入力予算を超えています。");
            }
            string sourceHash = ShaderTypes.Hash(source);
            string[] sortedCapabilities = capabilities.Order(StringComparer.Ordinal).ToArray();
            bindingAbi=requestedBindingAbi;
            string cacheKey = ShaderTypes.Hash(string.Join("\n", "engine-shader-function-v1", program.IrSha256, sourceHash, profile.CompilerId, profile.Backend, profile.Profile, bindingAbi, string.Join(",", sortedCapabilities)));
            var manifest = new ShaderPackageManifest(1, program.IrSha256, sourceHash, cacheKey, profile.CompilerId, profile.Backend, profile.Profile,
                bindingAbi, program.EntryPoint, stage, program.OutputSemantic, program.Parameters, sortedCapabilities){SurfaceOutputs=program.SurfaceOutputs,ComputePairOutputs=program.ComputePairOutputs};
            return new(source, map.ToArray(), program.AuthoringWarnings, manifest);
        }
        catch (ShaderBuildException error) { return new("", [], [error.Diagnostic], null); }
    }

    private static bool ReconstructOperation(ShaderOperation operation)=>operation is ShaderOperation.ViewWorldPosition or ShaderOperation.ViewDepth or ShaderOperation.ViewDistance or ShaderOperation.ViewValid;
    private static bool ProjectOperation(ShaderOperation operation)=>operation is ShaderOperation.ViewProjectedUv or ShaderOperation.ViewProjectedDepth or ShaderOperation.ViewProjectedValid or ShaderOperation.ViewProjectedViewDepth;

    private static bool ContainsThreeFloat(ReadOnlySpan<ShaderNode> nodes)
    {
        foreach (var node in nodes)
            if (ShaderGlslTypedNumeric.IsOperation(node) && ShaderGlslTypedNumeric.IsVisualFloat(node.Name) || ShaderGlslControl.IsFixedLoop(node)) return true;
        return false;
    }

    private static string Expression(ShaderNode node, string? divideHelper)
    {
        string A(int index) => "_engineN" + node.Arguments[index].ToString(CultureInfo.InvariantCulture);
        string F(float value)
        {
            // Keep signed zero and force a float literal, avoiding integer inference at an expression boundary.
            if (BitConverter.SingleToInt32Bits(value) == int.MinValue) return "-0.0";
            string text = value.ToString("R", CultureInfo.InvariantCulture);
            return text.Contains('.') || text.Contains('E') || text.Contains('e') ? text : text + ".0";
        }
        return node.Operation switch
        {
            ShaderOperation.GlslTypedNumeric => ShaderGlslTypedNumeric.Emit(node, A),
            ShaderOperation.Input or ShaderOperation.Uniform => node.Name!,
            ShaderOperation.Constant when node.Type == ShaderValueType.Bool => node.Values[0] == 0 ? "false" : "true",
            ShaderOperation.Constant when node.Type == ShaderValueType.Float => F(node.Values[0]),
            ShaderOperation.Constant => ShaderTypes.Slang(node.Type) + "(" + string.Join(",", node.Values.Select(F)) + ")",
            ShaderOperation.Add => $"({A(0)} + {A(1)})", ShaderOperation.Subtract => $"({A(0)} - {A(1)})",
            ShaderOperation.Multiply or ShaderOperation.Scale => $"({A(0)} * {A(1)})",
            ShaderOperation.Divide => divideHelper is not null ? $"{divideHelper}({A(0)}, {A(1)})" : $"({A(0)} / {A(1)})",
            ShaderOperation.Components => A(0) + "." + new string(node.Values.Select(index => "xyzw"[(int)index]).ToArray()),
            ShaderOperation.NumericConstruct => ShaderTypes.Slang(node.Type) + "(" + string.Join(",", node.Arguments.Select((_, index) => A(index))) + ")",
            ShaderOperation.Abs => $"abs({A(0)})", ShaderOperation.Floor => $"floor({A(0)})", ShaderOperation.Frac => $"frac({A(0)})",
            ShaderOperation.Equal => $"({A(0)} == {A(1)})", ShaderOperation.Not => $"(!{A(0)})",
            ShaderOperation.And => $"({A(0)} && {A(1)})", ShaderOperation.Or => $"({A(0)} || {A(1)})",
            ShaderOperation.Broadcast => $"float3({A(0)})", ShaderOperation.Rgb => $"{A(0)}.rgb", ShaderOperation.Compose => $"float4({A(0)}, {A(1)})",
            ShaderOperation.Max => $"max({A(0)}, {A(1)})", ShaderOperation.Min => $"min({A(0)}, {A(1)})", ShaderOperation.Dot => $"dot({A(0)}, {A(1)})",
            ShaderOperation.Lerp => $"lerp({A(0)}, {A(1)}, {A(2)})", ShaderOperation.Saturate => $"saturate({A(0)})", ShaderOperation.Exp => $"exp({A(0)})",
            ShaderOperation.Sin => $"sin({A(0)})", ShaderOperation.Cos => $"cos({A(0)})", ShaderOperation.Sqrt => $"sqrt({A(0)})", ShaderOperation.Log => $"log({A(0)})", ShaderOperation.Atan2 => $"atan2({A(0)}, {A(1)})",
            ShaderOperation.Pow => $"pow({A(0)}, {A(1)})", ShaderOperation.Less => $"({A(0)} < {A(1)})",
            ShaderOperation.Select => $"({A(0)} ? {A(1)} : {A(2)})", ShaderOperation.LinearToSrgb => $"_engineEncodeSrgb({A(0)})",
            ShaderOperation.Native or ShaderOperation.Call => node.Name + "(" + string.Join(",", node.Arguments.Select(id => "_engineN" + id.ToString(CultureInfo.InvariantCulture))) + ")",
            ShaderOperation.BufferExtent => $"_engineBufferExtent_{node.Name}({(node.Arguments.Length == 1 ? A(0) : "")})",
            ShaderOperation.SampleBufferTexel => $"_engineLoadBufferTexel_{node.Name}({A(0)}{(node.Arguments.Length == 2 ? ", " + A(1) : "")})",
            ShaderOperation.FragmentDerivativeX or ShaderOperation.GlslDerivativeX => $"ddx({A(0)})",
            ShaderOperation.FragmentDerivativeY or ShaderOperation.GlslDerivativeY => $"ddy({A(0)})",
            ShaderOperation.GlslGradientLod when node.Arguments.Length == 0 => "0.0",
            ShaderOperation.TextureFootprintLod or ShaderOperation.GlslGradientLod => $"(0.5 * log2(max(1.0, max(dot({A(0)}, {A(0)}), dot({A(1)}, {A(1)})))))",
            ShaderOperation.SampleImageImplicit when node.Arguments.Length == 3 => $"_engineSampleImage_{node.Name}({A(0)}, {A(1)}, {A(2)})",
            ShaderOperation.SampleImageImplicit => $"_engineSampleImage_{node.Name}({A(0)})",
            ShaderOperation.Sample2D => $"_engineSample_{node.Name}({A(0)}, {A(1)})",
            ShaderOperation.ThreeDepthCompare => $"{ThreeDepthCompareSampling.Function(node.Name!)}({A(0)}, {A(1)})",
            ShaderOperation.Sample2DWhen => $"_engineN{node.Arguments[3]}",
            ShaderOperation.SampleSurfaceIdentity => $"_engineSurfaceIdentity_{node.Name}({A(0)})",
            ShaderOperation.DirectLighting => "_engineDirectLighting("+string.Join(",",node.Arguments.Select(id=>"_engineN"+id.ToString(CultureInfo.InvariantCulture)))+")",
            ShaderOperation.DirectLightingShadowed=>"_engineDirectLightingShadowed_"+node.Name+"("+string.Join(",",node.Arguments.Select(id=>"_engineN"+id.ToString(CultureInfo.InvariantCulture)))+")",
            ShaderOperation.ShadowVisibility=>"_engineShadowVisibility_"+node.Name+"("+string.Join(",",node.Arguments.Select(id=>"_engineN"+id.ToString(CultureInfo.InvariantCulture)))+")",
            ShaderOperation.SampleCube when node.Arguments.Length == 3 => $"_engineSampleCubeImplicit_{node.Name}({A(0)}, {A(1)}, {A(2)})",
            ShaderOperation.SampleCube when node.Values.Length != 0 => $"_engineSampleCubeImplicit_{node.Name}({A(0)})",
            ShaderOperation.SampleCube => $"_engineSample_{node.Name}({A(0)}, {A(1)})",
            ShaderOperation.PreviousViewProjectedUv => $"_enginePreviousViewProject({A(0)}).xy",
            ShaderOperation.PreviousViewProjectedDepth => $"_enginePreviousViewProject({A(0)}).z",
            ShaderOperation.PreviousViewProjectedValid => $"(_enginePreviousViewProject({A(0)}).w==1.0)",
            ShaderOperation.PreviousViewIncidentDirection => $"_enginePreviousViewRay({A(0)}).xyz",
            ShaderOperation.PreviousViewIncidentValid => $"(_enginePreviousViewRay({A(0)}).w==1.0)",
            _ when RenderViewShader.IsOperation(node.Operation)=>"_engine"+node.Operation+"("+string.Join(",",node.Arguments.Select(id=>"_engineN"+id.ToString(CultureInfo.InvariantCulture)))+")",
            _ => throw ShaderErrors.Fail("SHADER_OPERATION_UNSUPPORTED", "The operation has no Slang lowering.", node)
        };
    }
}

internal static class ShaderValidation
{
    internal static void Program(ShaderProgram program,bool vertexFieldEnvelope=false,bool threeRasterEnvelope=false)
    {
        if(program.UsesOutlinedComputeValidation&&program.Stage!=ShaderStage.Compute)throw ShaderErrors.Fail("SHADER_COMPUTE_VALIDATION_STAGE","Outlined Compute validation requires the Compute stage.",actual:program.Stage.ToString());
        if((program.UsesNumericComponents||program.UsesExtendedNumericExpressions||program.UsesFunctionNumericComponents||program.UsesFunctionExtendedNumericExpressions||program.UsesTranscendentalExpressions)&&program.Stage is not(ShaderStage.Compute or ShaderStage.Fragment or ShaderStage.Vertex))throw ShaderErrors.Fail("SHADER_NUMERIC_STAGE","Typed numerical expressions require Compute, Fragment or Vertex.",actual:program.Stage.ToString());
        if((program.UsesFoldRanges||program.UsesFunctionFoldRanges)&&program.Stage!=ShaderStage.Compute)throw ShaderErrors.Fail("SHADER_FOLD_STAGE","Fold requires Compute.",actual:program.Stage.ToString());
        if(program.UsesFunctionConditionalRegions&&program.Stage!=ShaderStage.Compute)throw ShaderErrors.Fail("SHADER_CONDITIONAL_STAGE","Scoped conditionals require Compute.",actual:program.Stage.ToString());
        bool gbuffer=RenderGBufferSampling.RequiresGBuffer(program);
        if(gbuffer&&(program.Stage!=ShaderStage.Compute||program.SurfaceOutputs is not null||program.Resources.Count(r=>r.Kind==RenderGBufferSampling.Kind)!=1))throw ShaderErrors.Fail("SHADER_GBUFFER_STAGE","G-buffer Surface inputs require one dedicated Compute lighting resource.",actual:program.Stage.ToString());
        if(RenderShadowSampling.RequiresShadow(program)&&!gbuffer&&!RenderShadowSampling.IsGeneric(program)&&(program.Stage!=ShaderStage.Fragment||program.SurfaceOutputs is null))throw ShaderErrors.Fail("SHADER_SHADOW_STAGE","Directional shadow visibility requires an opaque Fragment Surface or dedicated G-buffer Compute lighting.",actual:program.Stage.ToString());
        if(program.Resources.Count(r=>RenderShadowSampling.IsShadow(r.Kind))>RenderDirectionalShadow.MaximumMaps)throw ShaderErrors.Fail("SHADER_SHADOW_CAPACITY","This profile supports one explicit directional shadow map.");
        if(RenderIdentitySampling.RequiresIdentity(program)&&(program.Stage!=ShaderStage.Compute||program.SurfaceOutputs is not null))throw ShaderErrors.Fail("SHADER_IDENTITY_STAGE","Identity/Depth pairs require Color or numerical Compute programs.");
        if(RenderMotionSampling.RequiresMotion(program)&&(program.Stage!=ShaderStage.Compute||program.SurfaceOutputs is not null))throw ShaderErrors.Fail("SHADER_MOTION_STAGE","Motion sampling requires Color or numerical Compute programs.");
        if(RenderPreviousViewShader.RequiresIncidentDirection(program)&&(program.Stage!=ShaderStage.Compute||program.SurfaceOutputs is not null))throw ShaderErrors.Fail("SHADER_PREVIOUS_VIEW_STAGE","Previous completed View rays require Color or numerical Compute programs.");
        if(RenderViewShader.RequiresCoordinates(program)&&(program.Stage!=ShaderStage.Compute||program.SurfaceOutputs is not null))throw ShaderErrors.Fail("SHADER_VIEW_STAGE","Coordinate View operations require Color or numerical Compute programs.");
        if(MaterialLighting.RequiresLights(program)&&!gbuffer&&(program.Stage!=ShaderStage.Fragment||program.SurfaceOutputs is null))throw ShaderErrors.Fail("SHADER_LIGHTING_STAGE","Scene lighting requires an opaque Fragment Surface or dedicated G-buffer Compute lighting.");
        if(program.Resources.Any(r=>r.Kind=="textureCube")&&!gbuffer&&!(program.Stage==ShaderStage.Fragment&&program.SurfaceOutputs is not null)&&!(program.Stage==ShaderStage.Compute&&program.SurfaceOutputs is null))throw ShaderErrors.Fail("SHADER_CUBE_STAGE","Cube sampling requires an opaque Fragment Surface, Color or numerical Compute, or dedicated G-buffer Compute lighting.");
        if (!ShaderTypes.Identifier(program.EntryPoint) || (program.NodeData.Length < 1 || program.Capacity!=ShaderCapacity.DeviceBudget&&program.TotalNodeCount > ShaderGraphBuilder.MaximumNodes))
            throw ShaderErrors.Fail("SHADER_PROGRAM_BOUNDS", "The program entry or node count is invalid.");
        var functions = new Dictionary<string, ShaderNativeFunction>(StringComparer.Ordinal);
        var resources = new Dictionary<string, ShaderResourceBinding>(StringComparer.Ordinal);
        var symbols = new HashSet<string>(StringComparer.Ordinal) { program.EntryPoint };
        if (program.Capacity!=ShaderCapacity.DeviceBudget&&program.ResourceData.Length > ShaderGraphBuilder.MaximumResources) throw ShaderErrors.Fail("SHADER_RESOURCE_BOUNDS", "Too many sampled resources.");
        bool vertexFields=(program.UsesGlslVertexFields||vertexFieldEnvelope)&&program.Stage==ShaderStage.Vertex;
        if(vertexFields&&program.Resources.Any(r=>r.Kind!="storageBuffer"||r.Type!=ShaderValueType.Float4||r.Semantic!=ShaderSemantic.None))
            throw ShaderErrors.Fail("SHADER_GLSL_VERTEX_RESOURCE",ShaderGlslCompiler.VertexResourceHint,source:program.GlslVertexSource);
        if (program.ResourceData.Length != 0 && !vertexFields && program.Stage != ShaderStage.Compute && !(program.Stage==ShaderStage.Fragment&&program.SurfaceOutputs is not null))
            throw ShaderErrors.Fail("SHADER_SAMPLE_STAGE", "Explicit resource sampling is currently available only for Compute programs.");
        if (MaterialSceneSampling.UsesScene(program) &&
            (!MaterialShaderAuthoring.IsPremultiplied(program) || MaterialShaderAuthoring.IsTemporal(program)))
            throw ShaderErrors.Fail(MaterialSceneSampling.TranslucentRequired, MaterialSceneSampling.ForwardSupport);
        foreach (var resource in program.ResourceData)
        {
            Resource(resource);
            if (RenderSurfaceSampling.IsSurfaceResource(resource.Kind) && program.Stage != ShaderStage.Compute)
                throw ShaderErrors.Fail("SHADER_SURFACE_RESOURCE_STAGE", "Forward surface data sampling is available to Color and numerical Compute programs.", actual: program.Stage.ToString());
            if (!resources.TryAdd(resource.Name, resource) || !symbols.Add(resource.Name))
                throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Shader resource, parameter, function and entry symbols must be unique.");
        }
        if (program.Capacity!=ShaderCapacity.DeviceBudget&&program.NativeData.Length > ShaderGraphBuilder.MaximumNativeFunctions) throw ShaderErrors.Fail("SHADER_NATIVE_BOUNDS", "Too many native functions.");
        foreach (ShaderNativeFunction function in program.NativeData)
        {
            Native(function);
            if (UsesFragmentDerivatives(function.Expression) && program.Stage != ShaderStage.Fragment)
                throw ShaderErrors.Fail("SHADER_DERIVATIVE_STAGE", "Texture derivatives require a Fragment program.", actual: program.Stage.ToString());
            if (!functions.TryAdd(function.Name, function) || !symbols.Add(function.Name)) throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Shader symbols must be unique.");
        }
        if (!program.FullscreenFragment && program.UsesGlslFragmentDerivatives && (program.Stage != ShaderStage.Fragment || program.SurfaceOutputs is null))
            throw ShaderErrors.Fail("SHADER_GLSL_DERIVATIVE_STAGE", "GLSL derivatives and textureGrad require a rasterized material fragment.");

        var graphFunctions = new Dictionary<string, ShaderGraphFunction>(StringComparer.Ordinal);
        foreach (var function in program.GraphFunctionData)
        {
            GraphFunction(function, graphFunctions, functions);
            if (!graphFunctions.TryAdd(function.Name, function) || !symbols.Add(function.Name))
                throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Shader symbols must be unique.");
        }
        var previous = new List<ShaderNode>(); int parameters = 0;
        var postImages = program.Stage == ShaderStage.Compute && program.UsesBufferExtent
            ? PostImageSampling.Names(program) : [];
        foreach (ShaderNode node in program.NodeData)
        {
            if (PostImageSampling.IsNative(node) && (program.Stage != ShaderStage.Compute || RenderGBufferSampling.RequiresGBuffer(program)))
                throw ShaderErrors.Fail("SHADER_POST_TEXTURE2D_STAGE", "PostTexture2D requires a Color or ordinary Compute pass.", node);
            if (node.Operation == ShaderOperation.ThreeDepthCompare &&
                !(program.Stage == ShaderStage.Fragment && program.SurfaceOutputs is not null ||
                  program.Stage == ShaderStage.Compute && !RenderGBufferSampling.RequiresGBuffer(program)))
                throw ShaderErrors.Fail("SHADER_GLSL_DEPTH_COMPARE_SAMPLE", "Use linear depth comparison in a Three material fragment or fullscreen pass.", node);
            if (!program.FullscreenFragment && node.Operation == ShaderOperation.SampleImageImplicit && (program.Stage != ShaderStage.Fragment || program.SurfaceOutputs is null) &&
                !(node.Arguments.Length == 3 && program.Stage is ShaderStage.Compute or ShaderStage.Vertex && node.Name is { } imageName &&
                  resources.GetValueOrDefault(imageName)?.ThreeSampler is not null))
                throw ShaderErrors.Fail("SHADER_FRAGMENT_DERIVATIVE_STAGE", "Implicit image sampling requires a rasterized material fragment.", node);
            if (node.Operation == ShaderOperation.SampleCube && node.Values is [1f]
                && (program.Stage != ShaderStage.Fragment || program.SurfaceOutputs is null))
                throw ShaderErrors.Fail("SHADER_GLSL_CUBE_STAGE", "Implicit cube sampling requires a material fragment.", node);
            if (node.Operation is ShaderOperation.FragmentDerivativeX or ShaderOperation.FragmentDerivativeY or ShaderOperation.TextureFootprintLod
                && !program.FullscreenFragment && (program.Stage != ShaderStage.Fragment || program.SurfaceOutputs is null))
                throw ShaderErrors.Fail("SHADER_FRAGMENT_DERIVATIVE_STAGE", "Screen-space derivatives require a rasterized material fragment.", node);
            if((node.Operation==ShaderOperation.BufferExtent||node.Operation==ShaderOperation.SampleBufferTexel)&&program.Stage!=ShaderStage.Compute && !vertexFields
                &&(program.Stage!=ShaderStage.Fragment||program.SurfaceOutputs is null||!program.UsesBufferExtent))
                throw ShaderErrors.Fail("SHADER_BUFFER_TEXEL_STAGE","Buffer texel access requires Color, numerical Compute, or a Material field.",node);
            if(node.Operation==ShaderOperation.Sample2DWhen&&program.Stage!=ShaderStage.Compute)
                throw ShaderErrors.Fail("SHADER_CONDITIONAL_SAMPLE_STAGE","Conditional sampling is available to Color and numerical Compute programs.",node);
            if (node.Id != previous.Count) throw ShaderErrors.Fail("SHADER_NODE_ORDER", "Nodes must use contiguous IDs in dependency order.", node);
            Node(node, previous, functions, resources, graphFunctions,
                program.FullscreenFragment || (program.UsesThreeGpuMath || threeRasterEnvelope) && program.Stage == ShaderStage.Fragment && program.SurfaceOutputs is not null,
                postImageExtent: node.Operation == ShaderOperation.BufferExtent && postImages.Contains(node.Name));
            // The physical and Three PBR envelopes are restored after the inner scene-read IR.
            // ValidateSurface additionally requires both the volume marker and PBR factors for this input.
            if (node.Operation == ShaderOperation.Sample2D && node.Name == MaterialSceneSampling.Color &&
                previous[node.Arguments[1]].Operation == ShaderOperation.Native && MaterialSceneSampling.ReadsColor(program) &&
                !(program.EntryPoint.Contains(MaterialShaderAuthoring.ThreeTransmissionMarker, StringComparison.Ordinal) &&
                  program.Parameters.Any(p => p.Kind == "input" && p.Name == MaterialSceneSampling.VolumeScale)))
                throw ShaderErrors.Fail("MATERIAL_SCENE_READ_LOD", "Only thick Three transmission accepts a relative blur.", node);
            if (node.Operation is ShaderOperation.Input or ShaderOperation.Uniform)
            { if (!symbols.Add(node.Name!)) throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Shader symbols must be unique.", node); parameters++; }
            previous.Add(node);
        }
        if(program.UsesComputeConstantProofs&&program.Stage!=ShaderStage.Compute)throw ShaderErrors.Fail("SHADER_COMPUTE_PROOF_STAGE","Finite literal proof reuse requires Compute.");
        if (program.Capacity!=ShaderCapacity.DeviceBudget && parameters > ShaderGraphBuilder.MaximumParameters) throw ShaderErrors.Fail("SHADER_PARAMETER_BOUNDS", "Too many parameters.");
        if (program.OutputNodeId < 0 || program.OutputNodeId >= previous.Count || previous[program.OutputNodeId].Type != ShaderValueType.Float4)
            throw ShaderErrors.Fail("SHADER_OUTPUT_TYPE", "A Compute post program requires a float4 output.");
        if (program.ComputePairOutputs is {} pair)
        {
            if (program.Stage != ShaderStage.Compute || program.SurfaceOutputs is not null || RenderGBufferSampling.RequiresGBuffer(program))
                throw ShaderErrors.Fail("SHADER_COMPUTE_PAIR_STAGE", "Paired numeric outputs require an ordinary Compute program.");
            var outputs = pair.Ordered();
            if (outputs.Any(output => output is null || !ShaderTypes.Identifier(output.Name))
                || outputs.Select(output => output.Name).Distinct(StringComparer.Ordinal).Count() != outputs.Length)
                throw ShaderErrors.Fail("SHADER_COMPUTE_PAIR_NAME", "Distinct bounded ASCII output names are required.");
            if (program.OutputNodeId != pair.First.NodeId)
                throw ShaderErrors.Fail("SHADER_COMPUTE_PAIR_PRIMARY", "The first paired root must equal the primary output node.");
            foreach (var output in outputs)
                if (output.NodeId < 0 || output.NodeId >= previous.Count || previous[output.NodeId].Type != ShaderValueType.Float4
                    || previous[output.NodeId].Semantic != ShaderSemantic.None)
                    throw ShaderErrors.Fail("SHADER_COMPUTE_PAIR_OUTPUT", "Paired roots require existing Float4/None nodes.", actual: output.Name);
        }
        if(program.VertexNormalNodeId is {} normal && (program.Stage!=ShaderStage.Vertex || normal<0 || normal>=previous.Count || previous[normal].Type!=ShaderValueType.Float3 || previous[normal].Semantic!=ShaderSemantic.None))throw ShaderErrors.Fail("SHADER_VERTEX_NORMAL_OUTPUT","Vertex normal requires a local Float3/None node.");
        if(program.HasGlslVertex&&(program.Stage!=ShaderStage.Vertex||program.VertexNormalNodeId is null||program.EntryPoint!="engineVertex"))
            throw ShaderErrors.Fail("SHADER_GLSL_VERTEX_CONTRACT","GLSL vertex requires an engineVertex position and local normal.");
        if(program.MarksVertexUniforms&&(program.Stage!=ShaderStage.Vertex||!previous.Any(n=>n.Operation==ShaderOperation.Uniform)))
            throw ShaderErrors.Fail("SHADER_GLSL_VERTEX_CONTRACT","The vertex uniform schema requires vertex uniforms.");
        var varyingNames=new HashSet<string>(StringComparer.Ordinal);
        var varyingInputs=new HashSet<int>();
        foreach(var varying in program.GlslVaryingData)
        {
            bool vertexProgram=program.HasGlslVertex;
            if (varying.Name == ShaderGlslCompiler.ThreeClipOutput &&
                (!vertexProgram || !program.UsesThreeNumericPolicy || program.DisplacementBound.HasValue ||
                    varying.Flat || varying.Centroid || varying.Type != ShaderValueType.Float4 || varying.NodeId is null))
                throw ShaderErrors.Fail("SHADER_GLSL_VARYING_INTERFACE", "Invalid Three clip-space output.", source: varying.Source);
            if(varying.Centroid && (varying.Flat || !program.UsesThreeNumericPolicy))
                throw ShaderErrors.Fail("SHADER_GLSL_VARYING_QUALIFIER", "Centroid requires a smooth Three varying.", source:varying.Source);
            if(!ShaderTypes.Identifier(varying.Name)||
               ShaderGlslVaryings.BoundName(varying.Name)&&!(ThreeVertexInputs.IsThreeProgram(program)&&ThreeVertexInputs.OrdinaryVarying(varying.Name))||
               !varyingNames.Add(varying.Name)||
               !Enum.IsDefined(varying.Type)||!ShaderTypes.Numeric(varying.Type)||
               !vertexProgram&&program.Stage!=ShaderStage.Fragment||
               varying.NodeId is null&&!vertexProgram||
               varying.NodeId is {} id&&(id<0||id>=previous.Count||previous[id].Type!=varying.Type||previous[id].Semantic!=ShaderSemantic.None||
                   !vertexProgram&&(previous[id].Operation!=ShaderOperation.Input||!varyingInputs.Add(id))))
                throw ShaderErrors.Fail("SHADER_GLSL_VARYING_INTERFACE","Invalid GLSL varying declaration or node.",source:varying.Source,actual:varying.Name);
        }
        if(program.Stage==ShaderStage.Fragment&&program.GlslVaryingData.Length>0)
            ShaderGlslVaryings.CheckCapacity(program.GlslVaryingData.Length,program.GlslVaryingData[^1].Source,program.Capacity);
        if(program.SurfaceOutputs is {} s)
        {
            if(program.Stage!=ShaderStage.Fragment||program.OutputNodeId!=s.BaseColor)throw ShaderErrors.Fail("SHADER_SURFACE_STAGE","Opaque Surface outputs require Fragment, no sampled resources, and BaseColor as the primary node.");
            void Output(int id,ShaderValueType type,ShaderSemantic semantic,string name)
            {if(id<0||id>=previous.Count||previous[id].Type!=type||previous[id].Semantic!=semantic)throw ShaderErrors.Fail("SHADER_SURFACE_OUTPUT","Surface field has invalid node, type or semantic.",expected:name+":"+type+":"+semantic,actual:id.ToString(CultureInfo.InvariantCulture));}
            Output(s.BaseColor,ShaderValueType.Float4,ShaderSemantic.LinearColor,"BaseColor");Output(s.Metallic,ShaderValueType.Float,ShaderSemantic.None,"Metallic");Output(s.Roughness,ShaderValueType.Float,ShaderSemantic.None,"Roughness");Output(s.Emission,ShaderValueType.Float3,ShaderSemantic.LinearColor,"Emission");Output(s.Normal,ShaderValueType.Float3,ShaderSemantic.WorldNormal,"Normal");
            if (s.Raster is { } raster)
            {
                if (raster.First is null || raster.Third is not null && raster.Second is null ||
                    s.Temporal is not null || program.HasGlslTranslucentMaterial)
                    throw ShaderErrors.Fail("SHADER_GLSL_RASTER_MRT_ENTRY", "Use consecutive raster outputs on an opaque Forward surface.");
                var names = new HashSet<string>(StringComparer.Ordinal);
                void Name(string name)
                {
                    if (name is null || !ShaderTypes.Identifier(name) || !names.Add(name))
                        throw ShaderErrors.Fail("SHADER_GLSL_RASTER_MRT_NAME", "Use distinct GLSL identifiers for raster outputs.");
                }
                Name(raster.Color);
                foreach (var output in raster.Additional())
                {
                    Name(output.Name);
                    if (output.NodeId < 0 || output.NodeId >= previous.Count || previous[output.NodeId].Type != ShaderValueType.Float4)
                        throw ShaderErrors.Fail("SHADER_GLSL_RASTER_MRT_TYPE", "Raster outputs require vec4 nodes.");
                }
            }
            if(s.LightingRadiance is {} light)Output(light,ShaderValueType.Float3,ShaderSemantic.LinearColor,"LightingRadiance");
            if (s.ThreePbrFactors is { } factors)
            {
                if (!MaterialShaderAuthoring.IsGlslLit(program) || MaterialShaderAuthoring.ClassicLightingModel(program) is not null)
                    throw ShaderErrors.Fail("SHADER_THREE_PBR_FACTORS", "Three PBR factors require Forward PBR lighting.");
                Output(factors, ShaderValueType.Float2, ShaderSemantic.None, "ThreePbrFactors");
            }
            if (s.Physical is { } physical)
            {
                if (!MaterialShaderAuthoring.IsGlslLit(program) || MaterialShaderAuthoring.ClassicLightingModel(program) is not null ||
                    s.LightingRadiance is not null || s.FragmentDepth is not null || s.Temporal is not null)
                    throw ShaderErrors.Fail("SHADER_GLSL_PHYSICAL_ENTRY", "Physical outputs require lit GLSL Forward without authored depth or classic lighting.");
                Output(physical.CoatAnisotropy, ShaderValueType.Float4, ShaderSemantic.None, "CoatAnisotropy");
                Output(physical.CoatNormal, ShaderValueType.Float3, ShaderSemantic.WorldNormal, "CoatNormal");
                Output(physical.Film, ShaderValueType.Float4, ShaderSemantic.None, "Film");
                Output(physical.Specular, ShaderValueType.Float4, ShaderSemantic.None, "Specular");
                Output(physical.Ior, ShaderValueType.Float, ShaderSemantic.None, "Ior");
                Output(physical.Sheen, ShaderValueType.Float4, ShaderSemantic.None, "Sheen");
            }
            if (s.FragmentDepth is { } depth)
            {
                if (program.Stage != ShaderStage.Fragment || MaterialShaderAuthoring.IsPremultiplied(program) || MaterialShaderAuthoring.IsStraightAlpha(program) || MaterialShaderAuthoring.IsMasked(program) || s.Temporal is not null)
                    throw ShaderErrors.Fail("SHADER_GLSL_FRAG_DEPTH_ENTRY", "Authored depth requires an opaque non-masked Forward fragment Surface.");
                Output(depth, ShaderValueType.Float, ShaderSemantic.None, "FragmentDepth");
            }
            if(MaterialShaderAuthoring.IsMasked(program)&&s.Temporal is not null)throw ShaderErrors.Fail("SHADER_MASKED_TEMPORAL_UNSUPPORTED","Masked Surface does not support authored Temporal fields.");
            if(s.Temporal is {} temporal)
            {if(!MaterialShaderAuthoring.IsTemporal(program))throw ShaderErrors.Fail("SHADER_TEMPORAL_SURFACE_ABI","Temporal fields require the explicit premultiplied temporal entry.");
            Output(temporal.PreviousWorldPosition,ShaderValueType.Float3,ShaderSemantic.WorldPosition,"PreviousWorldPosition");Output(temporal.Valid,ShaderValueType.Bool,ShaderSemantic.None,"TemporalValid");Output(temporal.Identity,ShaderValueType.Float,ShaderSemantic.None,"TemporalIdentity");Output(temporal.Reactive,ShaderValueType.Float,ShaderSemantic.None,"TemporalReactive");}
        }
        _=ShaderConditionalRegions.Validate(program);
        _=ShaderFoldRanges.Validate(program);
        ShaderGlslControl.Validate(program);
    }

    internal static void GraphFunction(ShaderGraphFunction function, IReadOnlyDictionary<string, ShaderGraphFunction> dependencies, IReadOnlyDictionary<string, ShaderNativeFunction> native)
    {
        if (!ShaderTypes.Identifier(function.Name)) throw ShaderErrors.Fail("SHADER_IDENTIFIER", "Invalid graph function name.");
        var nodes = function.NodeData.ToArray();
        var parameters = function.Parameters;
        if (nodes.Length == 0 || function.OutputNodeId < 0 || function.OutputNodeId >= nodes.Length || parameters.Length > 16)
            throw ShaderErrors.Fail("SHADER_GRAPH_FUNCTION_SIGNATURE", "Invalid graph function body or signature.");
        var inputs = nodes.Where(n => n.Operation == ShaderOperation.Input).ToArray();
        if (inputs.Length != parameters.Length || inputs.Select(n => n.Name).Distinct(StringComparer.Ordinal).Count() != inputs.Length ||
            inputs.Any(n => n.Name == function.Name || n.Name is not null && (dependencies.ContainsKey(n.Name) || native.ContainsKey(n.Name))) ||
            inputs.Where((n, i) => n.Name != parameters[i].Name || n.Type != parameters[i].Type || n.Semantic != parameters[i].Semantic).Any() ||
            nodes[function.OutputNodeId].Type != function.ReturnType || nodes[function.OutputNodeId].Semantic != function.ReturnSemantic)
            throw ShaderErrors.Fail("SHADER_GRAPH_FUNCTION_SIGNATURE", "Function inputs or return do not match the body.");
        var previous = new List<ShaderNode>();
        foreach (var node in nodes)
        {
            if (node.Id != previous.Count) throw ShaderErrors.Fail("SHADER_NODE_ORDER", "Function nodes must be in dependency order.", node);
            if (node.Operation == ShaderOperation.Uniform ||
                ShaderGlslControl.IsFixedLoop(node) ||
                node.Operation is >= ShaderOperation.Sample2D and <= ShaderOperation.PreviousViewProjectedValid ||
                node.Operation is ShaderOperation.PreviousViewIncidentDirection or ShaderOperation.PreviousViewIncidentValid or ShaderOperation.ViewDepthBounds
                    or ShaderOperation.FragmentDerivativeX or ShaderOperation.FragmentDerivativeY or ShaderOperation.TextureFootprintLod or ShaderOperation.GlslGradientLod)
                throw ShaderErrors.Fail("SHADER_GRAPH_FUNCTION_RESOURCE", "Function body must be a pure eager graph.", node);
            Node(node, previous, native, null, dependencies);
            previous.Add(node);
        }
        var scope = function.ScopeProgram();
        _ = ShaderConditionalRegions.Validate(scope);
        _ = ShaderFoldRanges.Validate(scope);
        ShaderGlslControl.Validate(scope);
    }

    internal static void Node(ShaderNode node, IReadOnlyList<ShaderNode> previous, IReadOnlyDictionary<string, ShaderNativeFunction> functions,
        IReadOnlyDictionary<string, ShaderResourceBinding>? resources = null, IReadOnlyDictionary<string, ShaderGraphFunction>? graphFunctions = null,
        bool threeRaster = false, bool postImageExtent = false)
    {
        if (!Enum.IsDefined(node.Operation) || !Enum.IsDefined(node.Type) || !Enum.IsDefined(node.Semantic)) throw ShaderErrors.Fail("SHADER_ENUM", "A node contains an unknown operation, type or semantic.", node);
        if (node.Source is null || node.Source.File is not { Length: > 0 and <= 4096 } || node.Source.Symbol is not { Length: <= 4096 } || node.Source.Line < 0 || node.Source.Column < 0)
            throw ShaderErrors.Fail("SHADER_SOURCE_IDENTITY", "Source locations must be bounded and valid.", node);
        Semantic(node.Type, node.Semantic, node);
        if (node.Arguments.Any(id => id < 0 || id >= previous.Count)) throw ShaderErrors.Fail("SHADER_NODE_REFERENCE", "A node refers to a missing or later node.", node);
        if (node.Values.Any(value => !float.IsFinite(value))) throw ShaderErrors.Fail("SHADER_CONSTANT_NONFINITE", "Constants must be finite float32 values.", node);
        if (ShaderGlslControl.IsOperation(node))
        {
            ShaderGlslControl.ValidateNode(node, previous);
            return;
        }
        if (ShaderGlslTypedNumeric.IsOperation(node))
        {
            ShaderGlslTypedNumeric.Validate(node, previous);
            return;
        }
        if (ShaderGlslTypedNumeric.Extended(node.Type))
            throw ShaderErrors.Fail("SHADER_GLSL_TYPED_NUMERIC_SIGNATURE", "This value type requires a typed GLSL operation. Cast to float before binding through the existing ABI.", node);
        void Require(bool valid, string code = "SHADER_TYPE_MISMATCH") { if (!valid) throw ShaderErrors.Fail(code, "The operation does not match its explicit operands and result.", node); }
        void RequireDerivative(bool valid, string hint)
        {
            if (!valid) throw ShaderErrors.Fail("SHADER_FRAGMENT_DERIVATIVE_TYPE", "The screen derivative operands or result do not match this operation.", node, hint: hint);
        }
        ShaderNode A(int index) => previous[node.Arguments[index]];
        void Count(int count) => Require(node.Arguments.Length == count && node.Values.Length == 0, "SHADER_OPERATION_SHAPE");
        void Arithmetic(ShaderNode value) => Require(value.Semantic != ShaderSemantic.SrgbColor, "SHADER_COLOR_SPACE");
        void Merge(int left, int right) => Require(node.Semantic == ShaderGraphBuilder.Merge(A(left), A(right)), "SHADER_SEMANTIC_MISMATCH");
        if (node.Operation is not (ShaderOperation.Input or ShaderOperation.Uniform or ShaderOperation.Native or ShaderOperation.Call or ShaderOperation.Sample2D or ShaderOperation.ThreeDepthCompare or ShaderOperation.SampleImageImplicit or ShaderOperation.Sample2DWhen or ShaderOperation.SampleBufferTexel or ShaderOperation.BufferExtent or ShaderOperation.SampleSurfaceIdentity or ShaderOperation.DirectLighting or ShaderOperation.SampleCube or ShaderOperation.ShadowVisibility or ShaderOperation.DirectLightingShadowed or ShaderOperation.PreviousViewProjectedUv or ShaderOperation.PreviousViewProjectedDepth or ShaderOperation.PreviousViewProjectedValid or ShaderOperation.PreviousViewIncidentDirection or ShaderOperation.PreviousViewIncidentValid)) Require(node.Name is null, "SHADER_OPERATION_SHAPE");
        switch (node.Operation)
        {
            case ShaderOperation.UniformIndex:
                Require(node.Arguments.Length == 3 && node.Values is [1f or 4f] &&
                    A(0).Type is ShaderValueType.Int or ShaderValueType.UInt &&
                    node.Semantic == ShaderSemantic.None && ShaderTypes.Numeric(node.Type));
                int stride = (int)node.Values[0];
                Require(A(1).Id < A(2).Id && (A(2).Id - A(1).Id) % stride == 0);
                for (int slot = A(1).Id; slot <= A(2).Id; slot += stride)
                    Require(previous[slot].Operation == ShaderOperation.Uniform && previous[slot].Type == node.Type &&
                        previous[slot].Semantic == node.Semantic);
                break;
            case ShaderOperation.Call:
                if (node.Name is null || graphFunctions is null || !graphFunctions.TryGetValue(node.Name, out var graphFunction))
                    throw ShaderErrors.Fail("SHADER_GRAPH_FUNCTION_UNDEFINED", "Graph call refers to an undeclared or recursive function.", node, actual: node.Name);
                var graphParameters = graphFunction.Parameters;
                Count(graphParameters.Length);
                Require(node.Type == graphFunction.ReturnType && node.Semantic == graphFunction.ReturnSemantic, "SHADER_GRAPH_FUNCTION_SIGNATURE");
                for (int i = 0; i < graphParameters.Length; i++) Require(A(i).Type == graphParameters[i].Type && A(i).Semantic == graphParameters[i].Semantic, "SHADER_GRAPH_FUNCTION_SIGNATURE");
                break;
            case ShaderOperation.Input: case ShaderOperation.Uniform:
                Count(0); Require(ShaderTypes.Identifier(node.Name), "SHADER_IDENTIFIER"); break;
            case ShaderOperation.Constant:
                Require(node.Arguments.Length == 0 && node.Values.Length == ShaderTypes.Components(node.Type), "SHADER_OPERATION_SHAPE");
                Require(node.Type != ShaderValueType.Bool || node.Values[0] is 0 or 1); break;
            case ShaderOperation.Add: case ShaderOperation.Subtract: case ShaderOperation.Multiply: case ShaderOperation.Divide: case ShaderOperation.Max: case ShaderOperation.Min: case ShaderOperation.Atan2:
                Count(2); Require(ShaderTypes.Numeric(node.Type) && A(0).Type == node.Type && A(1).Type == node.Type); Arithmetic(A(0)); Arithmetic(A(1)); Merge(0, 1); break;
            case ShaderOperation.Scale:
                Count(2); Require(ShaderTypes.Numeric(node.Type) && A(0).Type == node.Type && A(1).Type == ShaderValueType.Float); Arithmetic(A(0)); Merge(0, 1); break;
            case ShaderOperation.Broadcast:
                Count(1); Require(node.Type == ShaderValueType.Float3 && A(0).Type == ShaderValueType.Float && node.Semantic == ShaderSemantic.None); break;
            case ShaderOperation.Rgb:
                Count(1); Require(node.Type == ShaderValueType.Float3 && A(0).Type == ShaderValueType.Float4 && node.Semantic == A(0).Semantic); break;
            case ShaderOperation.Components:
                Require(node.Arguments.Length == 1 && ShaderTypes.Numeric(node.Type) && node.Values.Length == ShaderTypes.Components(node.Type), "SHADER_COMPONENTS_INDICES");
                Require(A(0).Type is ShaderValueType.Float2 or ShaderValueType.Float3 or ShaderValueType.Float4 && A(0).Semantic == ShaderSemantic.None && node.Semantic == ShaderSemantic.None, "SHADER_COMPONENTS_SEMANTIC");
                Require(node.Values.All(index => index >= 0 && index < ShaderTypes.Components(A(0).Type) && index == MathF.Floor(index)), "SHADER_COMPONENTS_INDICES"); break;
            case ShaderOperation.NumericConstruct:
                Count(ShaderTypes.Components(node.Type)); Require(node.Type is ShaderValueType.Float2 or ShaderValueType.Float3 or ShaderValueType.Float4
                    && node.Semantic == ShaderSemantic.None && node.Arguments.All(id => previous[id].Type == ShaderValueType.Float && previous[id].Semantic == ShaderSemantic.None), "SHADER_NUMERIC_SEMANTIC"); break;
            case ShaderOperation.Abs: case ShaderOperation.Floor: case ShaderOperation.Frac:
                Count(1); Require(ShaderTypes.Numeric(node.Type) && A(0).Type == node.Type && A(0).Semantic == ShaderSemantic.None && node.Semantic == ShaderSemantic.None, "SHADER_NUMERIC_SEMANTIC"); break;
            case ShaderOperation.Equal:
                Count(2); Require(node.Type == ShaderValueType.Bool && A(0).Type == A(1).Type && A(0).Type is ShaderValueType.Float or ShaderValueType.Bool
                    && A(0).Semantic == ShaderSemantic.None && A(1).Semantic == ShaderSemantic.None && node.Semantic == ShaderSemantic.None, "SHADER_NUMERIC_SEMANTIC"); break;
            case ShaderOperation.Not:
                Count(1); Require(node.Type == ShaderValueType.Bool && A(0).Type == ShaderValueType.Bool && node.Semantic == ShaderSemantic.None); break;
            case ShaderOperation.And: case ShaderOperation.Or:
                Count(2); Require(node.Type == ShaderValueType.Bool && A(0).Type == ShaderValueType.Bool && A(1).Type == ShaderValueType.Bool && node.Semantic == ShaderSemantic.None); break;
            case ShaderOperation.Compose:
                Count(2); Require(node.Type == ShaderValueType.Float4 && A(0).Type == ShaderValueType.Float3 && A(1).Type == ShaderValueType.Float && node.Semantic == A(0).Semantic); break;
            case ShaderOperation.Dot:
                Count(2); Require(node.Type == ShaderValueType.Float && A(0).Type == ShaderValueType.Float3 && A(1).Type == ShaderValueType.Float3 && node.Semantic == ShaderSemantic.None);
                Arithmetic(A(0)); Arithmetic(A(1)); _ = ShaderGraphBuilder.Merge(A(0), A(1)); break;
            case ShaderOperation.Lerp:
                Count(3); Require(ShaderTypes.Numeric(node.Type) && A(0).Type == node.Type && A(1).Type == node.Type && A(2).Type == ShaderValueType.Float); Arithmetic(A(0)); Arithmetic(A(1)); Merge(0, 1); break;
            case ShaderOperation.Saturate: case ShaderOperation.Exp: case ShaderOperation.Sin: case ShaderOperation.Cos: case ShaderOperation.Sqrt: case ShaderOperation.Log:
                Count(1); Require(ShaderTypes.Numeric(node.Type) && A(0).Type == node.Type && node.Semantic == A(0).Semantic); if (node.Operation != ShaderOperation.Saturate) Arithmetic(A(0)); break;
            case ShaderOperation.Pow:
                Count(2); Require(ShaderTypes.Numeric(node.Type) && A(0).Type == node.Type && A(1).Type == ShaderValueType.Float && node.Semantic == A(0).Semantic); Arithmetic(A(0)); break;
            case ShaderOperation.Less:
                Count(2); Require(node.Type == ShaderValueType.Bool && A(0).Type == ShaderValueType.Float && A(1).Type == ShaderValueType.Float && node.Semantic == ShaderSemantic.None); break;
            case ShaderOperation.When:
                Require(node.Arguments.Length==3&&node.Values.Length==1&&node.Name is null,"SHADER_CONDITIONAL_REGION");
                Require(node.Values[0]>=0&&node.Values[0]<=node.Id&&node.Values[0]==MathF.Floor(node.Values[0]),"SHADER_CONDITIONAL_REGION");
                Require(A(0).Type==ShaderValueType.Bool&&A(0).Semantic==ShaderSemantic.None&&A(1).Type==node.Type&&A(2).Type==node.Type&&A(1).Semantic==node.Semantic&&A(2).Semantic==node.Semantic,"SHADER_CONDITIONAL_TYPE");
                Require(node.Arguments[0]<node.Values[0]&&node.Arguments[1]<node.Values[0],"SHADER_CONDITIONAL_REGION");break;
            case ShaderOperation.FoldIndex:
                Count(0);Require(node.Type==ShaderValueType.Float&&node.Semantic==ShaderSemantic.None,"SHADER_FOLD_TYPE");break;
            case ShaderOperation.FoldAccumulator:
                Count(1);Require(ShaderTypes.Numeric(node.Type)&&node.Semantic==ShaderSemantic.None&&A(0).Type==node.Type&&A(0).Semantic==ShaderSemantic.None,"SHADER_FOLD_TYPE");break;
            case ShaderOperation.FoldRange:
                Require(node.Arguments.Length==4&&node.Values.Length==2,"SHADER_FOLD_REGION");
                Require(node.Values[0]>=1&&node.Values[0]<=ShaderGraphBuilder.MaximumFoldCount&&node.Values[0]==MathF.Floor(node.Values[0]),"SHADER_FOLD_COUNT");
                Require(node.Values[1]>=0&&node.Values[1]<=node.Id-2&&node.Values[1]==MathF.Floor(node.Values[1])&&node.Arguments[0]<node.Values[1],"SHADER_FOLD_REGION");
                Require(ShaderTypes.Numeric(node.Type)&&node.Semantic==ShaderSemantic.None&&A(0).Type==node.Type&&A(0).Semantic==ShaderSemantic.None&&A(1).Operation==ShaderOperation.FoldIndex&&A(2).Operation==ShaderOperation.FoldAccumulator&&A(2).Type==node.Type&&A(3).Type==node.Type&&A(3).Semantic==ShaderSemantic.None,"SHADER_FOLD_TYPE");break;
            case ShaderOperation.Select:
                Count(3); Require(A(0).Type == ShaderValueType.Bool && A(1).Type == node.Type && A(2).Type == node.Type); Merge(1, 2); break;
            case ShaderOperation.LinearToSrgb:
                Count(1); Require(node.Type == ShaderValueType.Float3 && A(0).Type == ShaderValueType.Float3 && A(0).Semantic == ShaderSemantic.LinearColor && node.Semantic == ShaderSemantic.SrgbColor, "SHADER_COLOR_SPACE"); break;
            case ShaderOperation.Native:
                Require(node.Values.Length == 0 && node.Name is not null && functions.ContainsKey(node.Name), "SHADER_NATIVE_UNDEFINED");
                ShaderNativeFunction function = functions[node.Name!];
                Require(node.Type == function.ReturnType && node.Semantic == function.ReturnSemantic && node.Arguments.Length == function.Parameters.Length, "SHADER_NATIVE_SIGNATURE");
                for (int i = 0; i < node.Arguments.Length; i++) Require(A(i).Type == function.Parameters[i].Type && A(i).Semantic == function.Parameters[i].Semantic, "SHADER_NATIVE_SIGNATURE"); break;
            case ShaderOperation.BufferExtent:
                Require(node.Name is not null&&resources is not null&&resources.TryGetValue(node.Name,out var extentResource)
                    &&(extentResource.Kind=="storageBuffer" || extentResource.ThreeSampler is { IsTarget: true } || (threeRaster || postImageExtent) && extentResource.Kind=="texture2D" || threeRaster && extentResource.Kind=="depth2D")
                    &&node.Type==ShaderValueType.Float2&&node.Semantic==ShaderSemantic.None,"SHADER_BUFFER_TEXEL_RESOURCE");
                Count(resources![node.Name!].HasTexelLevel ? 1 : 0);
                if (node.Arguments.Length == 1)
                    Require(A(0).Type == ShaderValueType.Float && A(0).Semantic == ShaderSemantic.None, "SHADER_BUFFER_TEXEL_LOD");
                break;
            case ShaderOperation.GlslDerivativeX:
            case ShaderOperation.GlslDerivativeY:
                Count(1);
                // A GLSL float vector can retain the engine semantic of its varying or uniform.
                // A screen-space difference has no engine semantic, regardless of its operand.
                RequireDerivative(ShaderTypes.Numeric(node.Type) && A(0).Type == node.Type && node.Semantic == ShaderSemantic.None,
                    "Use a float or vec2–vec4 in dFdx, dFdy or fwidth in the material fragment. Convert integer operands to floating point first.");
                break;
            case ShaderOperation.FragmentDerivativeX:
            case ShaderOperation.FragmentDerivativeY:
                Count(1);
                RequireDerivative(ShaderTypes.Numeric(node.Type) && A(0).Type == node.Type && node.Semantic == ShaderSemantic.None
                    && A(0).Semantic == ShaderSemantic.None, "Pass an untagged float or float vector to the typed graph derivative. Extract numerical components from tagged positions, normals or colors before taking their difference.");
                break;
            case ShaderOperation.GlslGradientLod when node.Arguments.Length == 0:
                RequireDerivative(node.Type == ShaderValueType.Float && node.Semantic == ShaderSemantic.None,
                    "A texture mip level is an untagged scalar. Rebuild an explicit-LOD read with textureLod or regenerate the cooked shader from source.");
                break;
            case ShaderOperation.GlslGradientLod:
            case ShaderOperation.TextureFootprintLod:
                Count(2);
                RequireDerivative(node.Type == ShaderValueType.Float && node.Semantic == ShaderSemantic.None
                    && A(0).Type == ShaderValueType.Float2 && A(1).Type == ShaderValueType.Float2
                    && A(0).Semantic == ShaderSemantic.None && A(1).Semantic == ShaderSemantic.None,
                    "Use untagged vec2 UV coordinates and vec2 gradients for textureGrad. Prepare those gradients before divergent control flow, or use textureLod with an explicit scalar level.");
                break;
            case ShaderOperation.SampleBufferTexel:
                if(node.Name is null||resources is null||!resources.TryGetValue(node.Name,out var texelResource))
                    throw ShaderErrors.Fail("SHADER_RESOURCE_UNDEFINED","A raw texel load refers to an undeclared resource.",node,actual:node.Name);
                Count(texelResource.HasTexelLevel ? 2 : 1);
                if (node.Arguments.Length == 2)
                    Require(A(1).Type == ShaderValueType.Float && A(1).Semantic == ShaderSemantic.None, "SHADER_BUFFER_TEXEL_LOD");
                Require((threeRaster && texelResource.Kind=="depth2D" || (texelResource.Kind=="storageBuffer" && texelResource.Semantic==ShaderSemantic.None ||
                    texelResource.ThreeSampler is { IsTarget: true } ||
                    threeRaster && texelResource.Kind=="texture2D") && texelResource.Type==ShaderValueType.Float4) &&
                    node.Type==ShaderValueType.Float4&&node.Semantic==ShaderSemantic.None,"SHADER_BUFFER_TEXEL_RESOURCE");
                Require(A(0).Type==ShaderValueType.Float2&&A(0).Semantic==ShaderSemantic.None,"SHADER_BUFFER_TEXEL_COORDINATE");break;
            case ShaderOperation.SampleImageImplicit:
                bool imageFootprint = node.Arguments.Length == 3;
                Count(imageFootprint ? 3 : 1);
                Require(node.Name is not null && resources is not null && resources.TryGetValue(node.Name, out var image)
                    && (image.Kind == "texture2D" || image.ThreeSampler is not null) && node.Type == image.Type && node.Semantic == image.Semantic, "SHADER_RESOURCE_TYPE");
                Require(A(0).Type == ShaderValueType.Float2 && A(0).Semantic == ShaderSemantic.None);
                if (imageFootprint) Require(A(1).Type == ShaderValueType.Float2 && A(2).Type == ShaderValueType.Float2 &&
                    A(1).Semantic == ShaderSemantic.None && A(2).Semantic == ShaderSemantic.None);
                break;
            case ShaderOperation.ThreeDepthCompare:
                Count(2);
                Require(node.Name is { } depthName && resources?.GetValueOrDefault(depthName) is
                        { Kind: "texture2D", Semantic: ShaderSemantic.None } &&
                    A(0).Type == ShaderValueType.Float2 && A(0).Semantic == ShaderSemantic.None &&
                    A(1).Type == ShaderValueType.Float && A(1).Semantic == ShaderSemantic.None &&
                    node.Type == ShaderValueType.Float && node.Semantic == ShaderSemantic.None,
                    "SHADER_GLSL_DEPTH_COMPARE_SAMPLE");
                break;
            case ShaderOperation.Sample2D:
            case ShaderOperation.Sample2DWhen:
                bool postImage = PostImageSampling.IsNative(node);
                if (postImage) Require(node.Arguments.Length == 2, "SHADER_OPERATION_SHAPE");
                else Count(node.Operation==ShaderOperation.Sample2DWhen?4:2);
                if(node.Operation==ShaderOperation.Sample2DWhen)
                    Require(A(2).Type==ShaderValueType.Bool&&A(2).Semantic==ShaderSemantic.None&&A(3).Type==node.Type&&A(3).Semantic==node.Semantic,"SHADER_CONDITIONAL_SAMPLE_TYPE");
                if (node.Name is null || resources is null || !resources.TryGetValue(node.Name, out var resource))
                    throw ShaderErrors.Fail("SHADER_RESOURCE_UNDEFINED", "A sample refers to an undeclared resource.", node, actual: node.Name);
                if (postImage) Require(resource.Kind == "texture2D", "SHADER_POST_TEXTURE2D_STAGE");
                Require(resource.Kind is not("sceneLights" or "textureCube")&&!RenderShadowSampling.IsShadow(resource.Kind)&&node.Type == resource.Type && node.Semantic == resource.Semantic, "SHADER_RESOURCE_TYPE");
                if(node.Operation==ShaderOperation.Sample2DWhen)
                    Require(resource.Kind is "texture2D" or "colorBuffer" or "storageBuffer" or "depth2D" or RenderIdentitySampling.Kind||RenderSurfaceSampling.IsBufferResource(resource.Kind),"SHADER_CONDITIONAL_SAMPLE_RESOURCE");
                Require(A(0).Type == ShaderValueType.Float2 && A(0).Semantic == ShaderSemantic.None &&
                    A(1).Type == ShaderValueType.Float && A(1).Semantic == ShaderSemantic.None);
                if (MaterialSceneSampling.IsResource(resource.Kind))
                    Require(A(1) is { Operation: ShaderOperation.Constant, Values: [0f] }
                        or { Operation: ShaderOperation.GlslGradientLod, Arguments.Length: 0 } ||
                        resource.Kind == MaterialSceneSampling.Color && A(1) is
                            { Operation: ShaderOperation.Native, Name: MaterialSceneSampling.VolumeBlur, Arguments.Length: 3 } &&
                        functions[MaterialSceneSampling.VolumeBlur].Expression == MaterialSceneSampling.VolumeBlurExpression,
                        "MATERIAL_SCENE_READ_LOD");
                if (resource.Kind == "depth2D" || resource.Kind==RenderIdentitySampling.Kind || resource.Kind==RenderMotionSampling.Kind || RenderSurfaceSampling.IsSurfaceResource(resource.Kind))
                    Require(A(1).Operation == ShaderOperation.Constant && A(1).Values.Length == 1 && A(1).Values[0] == 0, resource.Kind == "depth2D" ? "SHADER_DEPTH_LOD" : "SHADER_SURFACE_LOD");
                break;
            case ShaderOperation.SampleSurfaceIdentity:
                Count(1);
                if(node.Name is null||resources is null||!resources.TryGetValue(node.Name,out var identityResource))throw ShaderErrors.Fail("SHADER_RESOURCE_UNDEFINED","A Surface identity sample refers to an undeclared resource.",node,actual:node.Name);
                Require(identityResource.Kind is (RenderMotionSampling.Kind or RenderIdentitySampling.Kind)&&node.Type==ShaderValueType.Float4&&node.Semantic==ShaderSemantic.None,"SHADER_RESOURCE_TYPE");
                Require(A(0).Type==ShaderValueType.Float2&&A(0).Semantic==ShaderSemantic.None);
                break;
            case ShaderOperation.DirectLighting:
            case ShaderOperation.DirectLightingShadowed:
                Count(node.Operation==ShaderOperation.DirectLightingShadowed&&node.Arguments.Length==7?7:6);Require(resources is not null&&resources.TryGetValue("sceneLights",out var lights)&&lights.Kind=="sceneLights"&&node.Type==ShaderValueType.Float3&&node.Semantic==ShaderSemantic.LinearColor);
                if(node.Arguments.Length==7)Require(node.Name is not null&&resources!.TryGetValue(node.Name,out var receiverResource)&&RenderShadowSampling.IsInterpolated(receiverResource.Kind)&&A(6).Type==ShaderValueType.Float3&&A(6).Semantic==ShaderSemantic.WorldNormal,"SHADER_SHADOW_RECEIVER_NORMAL");
                if(node.Operation==ShaderOperation.DirectLighting)Require(node.Name=="sceneLights");
                else Require(node.Name is not null&&resources!.TryGetValue(node.Name,out var directShadow)&&RenderShadowSampling.IsShadow(directShadow.Kind),"SHADER_SHADOW_RESOURCE");
                Require(A(0).Type==ShaderValueType.Float4&&A(0).Semantic==ShaderSemantic.LinearColor&&A(1).Type==ShaderValueType.Float&&A(1).Semantic==ShaderSemantic.None&&A(2).Type==ShaderValueType.Float&&A(2).Semantic==ShaderSemantic.None&&A(3).Type==ShaderValueType.Float3&&A(3).Semantic==ShaderSemantic.WorldNormal&&A(4).Type==ShaderValueType.Float3&&A(4).Semantic==ShaderSemantic.WorldPosition&&A(5).Type==ShaderValueType.Float3&&A(5).Semantic==ShaderSemantic.WorldDirection);break;
            case ShaderOperation.ShadowVisibility:
                Count(node.Arguments.Length==2?2:1);Require(node.Name is not null&&resources is not null&&resources.TryGetValue(node.Name,out var shadowResource)&&RenderShadowSampling.IsShadow(shadowResource.Kind)&&node.Type==ShaderValueType.Float&&node.Semantic==ShaderSemantic.None,"SHADER_SHADOW_RESOURCE");
                if(node.Arguments.Length==2)Require(RenderShadowSampling.IsInterpolated(resources![node.Name!].Kind)&&A(1).Type==ShaderValueType.Float3&&A(1).Semantic==ShaderSemantic.WorldNormal,"SHADER_SHADOW_RECEIVER_NORMAL");
                Require(A(0).Type==ShaderValueType.Float3&&A(0).Semantic==ShaderSemantic.WorldPosition,"SHADER_SHADOW_POSITION");break;
            case ShaderOperation.SampleCube:
                bool implicitCube = node.Values is [1f];
                if (implicitCube)
                {
                    Require(node.Arguments.Length is 1 or 3);
                    if (node.Arguments.Length == 3) Require(A(1).Type == ShaderValueType.Float3 && A(2).Type == ShaderValueType.Float3 &&
                        A(1).Semantic == ShaderSemantic.None && A(2).Semantic == ShaderSemantic.None);
                }
                else Count(2);
                Require(node.Name is not null&&resources is not null&&resources.TryGetValue(node.Name,out var cube)&&cube.Kind=="textureCube"&&node.Type==ShaderValueType.Float4&&node.Semantic==ShaderSemantic.LinearColor);
                Require(A(0).Type==ShaderValueType.Float3&&A(0).Semantic is ShaderSemantic.WorldDirection or ShaderSemantic.WorldNormal
                    &&(implicitCube||(A(1).Type==ShaderValueType.Float&&A(1).Semantic==ShaderSemantic.None)));break;
            case ShaderOperation.ViewWorldPosition: case ShaderOperation.ViewDepth: case ShaderOperation.ViewDistance: case ShaderOperation.ViewValid:
                Count(2);Require(A(0).Type==ShaderValueType.Float2&&A(0).Semantic==ShaderSemantic.None&&A(1).Type==ShaderValueType.Float&&A(1).Semantic==ShaderSemantic.None);
                Require(node.Type==(node.Operation==ShaderOperation.ViewWorldPosition?ShaderValueType.Float3:node.Operation==ShaderOperation.ViewValid?ShaderValueType.Bool:ShaderValueType.Float)&&node.Semantic==(node.Operation==ShaderOperation.ViewWorldPosition?ShaderSemantic.WorldPosition:ShaderSemantic.None));break;
            case ShaderOperation.ViewProjectedUv: case ShaderOperation.ViewProjectedDepth: case ShaderOperation.ViewProjectedValid: case ShaderOperation.ViewProjectedViewDepth:
                Count(1);Require(A(0).Type==ShaderValueType.Float3&&A(0).Semantic==ShaderSemantic.WorldPosition);
                Require(node.Type==(node.Operation==ShaderOperation.ViewProjectedUv?ShaderValueType.Float2:node.Operation==ShaderOperation.ViewProjectedValid?ShaderValueType.Bool:ShaderValueType.Float)&&node.Semantic==ShaderSemantic.None);break;
            case ShaderOperation.PreviousViewProjectedUv: case ShaderOperation.PreviousViewProjectedDepth: case ShaderOperation.PreviousViewProjectedValid:
                Count(1);Require(node.Name is not null&&resources is not null&&resources.TryGetValue(node.Name,out var previousContext)&&previousContext.Kind==RenderMotionSampling.Kind,"SHADER_PREVIOUS_VIEW_RESOURCE");
                Require(A(0).Type==ShaderValueType.Float3&&A(0).Semantic==ShaderSemantic.WorldPosition,"SHADER_PREVIOUS_VIEW_POSITION");
                Require(node.Type==(node.Operation==ShaderOperation.PreviousViewProjectedUv?ShaderValueType.Float2:node.Operation==ShaderOperation.PreviousViewProjectedValid?ShaderValueType.Bool:ShaderValueType.Float)&&node.Semantic==ShaderSemantic.None);break;
            case ShaderOperation.PreviousViewIncidentDirection: case ShaderOperation.PreviousViewIncidentValid:
                Count(1);Require(node.Name is not null&&resources is not null&&resources.TryGetValue(node.Name,out var rayResource)&&rayResource.Kind==RenderMotionSampling.Kind,"SHADER_PREVIOUS_VIEW_RESOURCE");
                Require(A(0).Type==ShaderValueType.Float2&&A(0).Semantic==ShaderSemantic.None,"SHADER_PREVIOUS_VIEW_UV");
                Require(node.Type==(node.Operation==ShaderOperation.PreviousViewIncidentDirection?ShaderValueType.Float3:ShaderValueType.Bool)&&node.Semantic==(node.Operation==ShaderOperation.PreviousViewIncidentDirection?ShaderSemantic.WorldDirection:ShaderSemantic.None));break;
            case ShaderOperation.ViewEye:
                Count(0);Require(node.Type==ShaderValueType.Float3&&node.Semantic==ShaderSemantic.WorldPosition);break;
            case ShaderOperation.ViewTexelUv:
                Count(1);Require(A(0).Type==ShaderValueType.Float2&&A(0).Semantic==ShaderSemantic.None&&node.Type==ShaderValueType.Float2&&node.Semantic==ShaderSemantic.None);break;
            case ShaderOperation.ViewDepthBounds:
                Count(4);Require(A(0).Type==ShaderValueType.Float2&&A(1).Type==ShaderValueType.Float2&&A(2).Type==ShaderValueType.Float&&A(3).Type==ShaderValueType.Float&&node.Type==ShaderValueType.Float4&&node.Semantic==ShaderSemantic.None&&A(0).Semantic==ShaderSemantic.None&&A(1).Semantic==ShaderSemantic.None&&A(2).Semantic==ShaderSemantic.None&&A(3).Semantic==ShaderSemantic.None);break;
            case ShaderOperation.ViewDepthMonotonic:
                Count(1);Require(A(0).Type==ShaderValueType.Float2&&A(0).Semantic==ShaderSemantic.None&&node.Type==ShaderValueType.Bool&&node.Semantic==ShaderSemantic.None);break;
            case ShaderOperation.ViewTexelSize:
                Count(0);Require(node.Type==ShaderValueType.Float2&&node.Semantic==ShaderSemantic.None);break;
            case ShaderOperation.ViewMatrixColumn:
                Count(1);
                Require(node.Type == ShaderValueType.Float4 && node.Semantic == ShaderSemantic.None &&
                    A(0) is { Operation: ShaderOperation.Constant, Type: ShaderValueType.Float, Semantic: ShaderSemantic.None, Values: [var column] } &&
                    column is >= 0 and <= 7 && column == MathF.Floor(column), "COLOR_VIEW_MATRIX_COLUMN");
                break;
            case ShaderOperation.ViewIncidentDirection:
                Count(1);Require(A(0).Type==ShaderValueType.Float3&&A(0).Semantic==ShaderSemantic.WorldPosition&&node.Type==ShaderValueType.Float3&&node.Semantic==ShaderSemantic.WorldDirection);break;
            default: throw ShaderErrors.Fail("SHADER_OPERATION_UNSUPPORTED", "The operation is not implemented.", node);
        }
    }
    internal static void Resource(ShaderResourceBinding resource)
    {
        if (resource is null || !ShaderTypes.Identifier(resource.Name))
            throw ShaderErrors.Fail("SHADER_RESOURCE_DECLARATION", "A sampled resource needs a bounded nonreserved identifier.");
        bool valid = resource.Kind switch
        {
            "texture2D" => resource.Type == ShaderValueType.Float4 && resource.Semantic is ShaderSemantic.LinearColor or ShaderSemantic.None,
            "sceneLights"=>resource.Name=="sceneLights"&&resource.Type==ShaderValueType.Float3&&resource.Semantic==ShaderSemantic.LinearColor,
            "textureCube"=>resource.Type==ShaderValueType.Float4&&resource.Semantic==ShaderSemantic.LinearColor,
            MaterialSceneSampling.Color => resource.Name == resource.Kind && resource.Type == ShaderValueType.Float4 && resource.Semantic == ShaderSemantic.LinearColor,
            MaterialSceneSampling.Depth => resource.Name == resource.Kind && resource.Type == ShaderValueType.Float4 && resource.Semantic == ShaderSemantic.None,
            "colorBuffer" => resource.Type == ShaderValueType.Float4 && resource.Semantic is ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor,
            "storageBuffer" => resource.Type == ShaderValueType.Float4 && resource.Semantic == ShaderSemantic.None,
            RenderGBufferSampling.Kind=>resource.Type==ShaderValueType.Float4&&resource.Semantic==ShaderSemantic.None,
            RenderIdentitySampling.Kind => resource.Type == ShaderValueType.Float && resource.Semantic == ShaderSemantic.None,
            RenderMotionSampling.Kind => resource.Type == ShaderValueType.Float4 && resource.Semantic == ShaderSemantic.None,
            "depth2D" => resource.Type == ShaderValueType.Float && resource.Semantic == ShaderSemantic.None,
            RenderShadowSampling.Kind or RenderShadowSampling.CascadeKind or RenderShadowSampling.InterpolatedKind or RenderShadowSampling.InterpolatedCascadeKind=>resource.Type==ShaderValueType.Float&&resource.Semantic==ShaderSemantic.None,
            RenderSurfaceSampling.NormalKind or RenderSurfaceSampling.NormalBufferKind => resource.Type == ShaderValueType.Float3 && resource.Semantic == ShaderSemantic.WorldNormal,
            RenderSurfaceSampling.RoughnessKind or RenderSurfaceSampling.RoughnessBufferKind or RenderLayerSampling.DepthBufferKind => resource.Type == ShaderValueType.Float && resource.Semantic == ShaderSemantic.None,
            RenderSurfaceSampling.SurfaceUvBufferKind => resource.Type == ShaderValueType.Float2 && resource.Semantic == ShaderSemantic.None,
            _ => false
        };
        if (!valid) throw ShaderErrors.Fail("SHADER_RESOURCE_DECLARATION", "The resource kind, sample type and meaning do not agree.", actual: resource.Kind + "/" + resource.Type + "/" + resource.Semantic);
        if (resource.ThreeSampler is { } sampler)
        {
            sampler.Sampler.Validate();
            if (sampler.Storage == ThreeImageStorage.ColorTarget)
            {
                if (resource.Kind != "colorBuffer" || resource.NumericTexture.IsExtended || sampler.FlipRows)
                    throw ShaderErrors.Fail("SHADER_RESOURCE_DECLARATION", "A resolved color sampler requires a color buffer.", actual: resource.Name);
                return;
            }
            if (resource.Kind != "storageBuffer" || !Enum.IsDefined(sampler.Storage) || (sampler.IsTarget && sampler.FlipRows) ||
                (sampler.Storage is ThreeImageStorage.R16Float or ThreeImageStorage.TargetHalf) != resource.NumericTexture.HalfFloat ||
                !sampler.IsTarget && sampler.Sampler.MipFilter != TextureMipFilter.None && resource.NumericTexture.MipFilter == TextureMipFilter.None)
                throw ShaderErrors.Fail("SHADER_RESOURCE_DECLARATION", "The Three image sampler must match its uploaded numerical storage layout.", actual: resource.Name);
        }
    }
    internal static void Native(ShaderNativeFunction function)
    {
        ShaderBuildException Error(string code, string message, string? expected = null, string? actual = null)
            => new(ShaderErrors.Diagnostic(code, message, source: function.Source ?? new("<native-expression>", Symbol: function.Name), expected: expected, actual: actual,
                hint: code is "SHADER_NATIVE_EXPRESSION" or "SHADER_NATIVE_DECLARATION" or "SHADER_NATIVE_BOUNDS" ? "Candidate: split supported calculations into typed graph nodes or use ShaderExpressionCompiler; inspect ShaderAuthoringInspection.InspectNative and examples/shader-expression/README.md. Unsupported operations and native bounds remain unchanged; discard the failed candidate." : null));
        string expression = function.Expression ?? "";
        int characters = expression.Length;
        if (characters is < 1 or > ShaderAuthoringInspection.MaximumNativeExpressionCharacters)
            throw Error("SHADER_NATIVE_DECLARATION", $"Native expression character count {characters} must be 1..{ShaderAuthoringInspection.MaximumNativeExpressionCharacters}.", $"1..{ShaderAuthoringInspection.MaximumNativeExpressionCharacters} characters", characters.ToString(CultureInfo.InvariantCulture));
        var cost = ShaderAuthoringInspection.InspectNative(function);
        if (function.Parameters is null || cost.Parameters > ShaderAuthoringInspection.MaximumNativeParameters)
            throw Error("SHADER_NATIVE_DECLARATION", $"Native parameter count {cost.Parameters} exceeds the signature limit {cost.MaximumParameters}.", $"0..{cost.MaximumParameters} parameters", cost.Parameters.ToString(CultureInfo.InvariantCulture));
        if (cost.OpeningParentheses > cost.MaximumOpeningParentheses)
            throw Error("SHADER_NATIVE_BOUNDS", $"Native expression has {cost.OpeningParentheses} opening parentheses; the total-count limit is {cost.MaximumOpeningParentheses}, not nesting depth.", $"<= {cost.MaximumOpeningParentheses} opening parentheses", cost.OpeningParentheses.ToString(CultureInfo.InvariantCulture));
        if (!ShaderTypes.Identifier(function.Name)
            || function.Stages is not { Length: > 0 and <= 3 } || function.RequiredCapabilities is not { Length: <= 32 }
            || function.Stages.Any(stage => !Enum.IsDefined(stage)) || function.Stages.Distinct().Count() != function.Stages.Length
            || function.RequiredCapabilities.Any(value => !ShaderTypes.Capability(value)) || function.RequiredCapabilities.Distinct(StringComparer.Ordinal).Count() != function.RequiredCapabilities.Length)
            throw Error("SHADER_NATIVE_DECLARATION", "The native declaration exceeds its signature or capability bounds.");
        if (function.Source is not null && (function.Source.File is not { Length: > 0 and <= 4096 } || function.Source.Symbol is not { Length: <= 4096 } || function.Source.Line < 0 || function.Source.Column < 0))
            throw Error("SHADER_SOURCE_IDENTITY", "Native source locations must be bounded and valid.");
        Semantic(function.ReturnType, function.ReturnSemantic, null);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (ShaderNativeParameter parameter in function.Parameters)
        { if (parameter is null || !ShaderTypes.Identifier(parameter.Name) || !names.Add(parameter.Name)) throw Error("SHADER_NATIVE_SIGNATURE", "Native parameter names must be valid and unique."); Semantic(parameter.Type, parameter.Semantic, null); }
        // Deliberately a pure expression subset. General modules/custom resource access belong to a later Pass ABI.
        if (expression.IndexOfAny([';', '{', '}', '#', '\n', '\r', '\\', '"', '\'']) >= 0 || expression.Contains("//", StringComparison.Ordinal) || expression.Contains("/*", StringComparison.Ordinal))
            throw Error("SHADER_NATIVE_EXPRESSION", "Only a single pure native expression is allowed; statements, directives, comments and resources are unsupported.");
        string scrubbed = NativeNumericLiterals.Replace(expression, "0");
        foreach (Match token in NativeIdentifiers.Matches(scrubbed))
        {
            string value = token.Value;
            if (!names.Contains(value) && !NativeSymbols.Contains(value) && !(token.Index > 0 && scrubbed[token.Index - 1] == '.' && value.All(character => "xyzwrgba".Contains(character))))
                throw Error("SHADER_NATIVE_EXPRESSION", "An undeclared or unsupported symbol appears in the native expression.", actual: value);
        }
        if (UsesFragmentDerivatives(expression) && (function.Stages.Length != 1 || function.Stages[0] != ShaderStage.Fragment))
            throw Error("SHADER_DERIVATIVE_STAGE", "Native ddx/ddy expressions must declare Fragment as their only supported stage.", actual: function.Name);
    }
    internal static bool UsesFragmentDerivatives(string expression) => NativeFragmentDerivatives.IsMatch(expression);
    // Native() rejects expressions beyond 4096 characters before any regex runs.
    // All three unchanged patterns use the linear-time NonBacktracking engine. The
    // infinite wall-clock timeout is safe only with both that engine and the input
    // bound: scheduling pauses must not terminate an already accepted render owner.
    private const RegexOptions NativeLexicalOptions = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly Regex NativeNumericLiterals = new(@"\b(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?[fF]?\b", NativeLexicalOptions, Regex.InfiniteMatchTimeout);
    private static readonly Regex NativeIdentifiers = new(@"[A-Za-z_][A-Za-z0-9_]*", NativeLexicalOptions, Regex.InfiniteMatchTimeout);
    private static readonly Regex NativeFragmentDerivatives = new(@"\b(?:ddx|ddy)\s*\(", NativeLexicalOptions, Regex.InfiniteMatchTimeout);
    private static readonly HashSet<string> NativeSymbols = ["float", "float2", "float3", "float4", "uint3", "asuint", "asfloat", "all", "bool", "true", "false", "abs", "min", "max", "clamp", "saturate", "sqrt", "rsqrt", "exp", "exp2", "log", "log2", "pow", "sin", "cos", "tan", "asin", "acos", "atan", "atan2", "floor", "ceil", "frac", "round", "trunc", "dot", "length", "normalize", "cross", "lerp", "step", "smoothstep", "sign", "ddx", "ddy"];
    private static void Semantic(ShaderValueType type, ShaderSemantic semantic, ShaderNode? node)
    {
        if (!Enum.IsDefined(type) || !Enum.IsDefined(semantic) || (semantic is ShaderSemantic.LinearColor or ShaderSemantic.SrgbColor ? type is not (ShaderValueType.Float3 or ShaderValueType.Float4)
            : semantic != ShaderSemantic.None && type != ShaderValueType.Float3))
            throw ShaderErrors.Fail("SHADER_SEMANTIC_TYPE", "The semantic requires a compatible vector type.", node);
    }
}
