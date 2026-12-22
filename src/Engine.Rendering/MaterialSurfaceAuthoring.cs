using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace Engine.Rendering;

public static partial class MaterialShaderAuthoring
{
    internal const string FrontFacingInput = "materialFrontFacing";
    internal const string FlatNormalInput = "materialFlatNormal";
    internal const string ViewDepthInput = "materialViewDepth";
    internal const string ViewNormalInput = "materialViewNormal";
    internal const string FlatViewNormalInput = "materialFlatViewNormal";
    internal const string ViewDirectionInput = "materialViewDirection";
    internal const string DeviceDepthInput = "materialDeviceDepth";
    internal static readonly string[] CameraProjectionColumns =
        ["materialCameraViewProjection0", "materialCameraViewProjection1", "materialCameraViewProjection2", "materialCameraViewProjection3"];
    internal static bool ReadsForwardGeometry(ShaderProgram fragment) =>
        HasOutputFog(fragment) || fragment.Parameters.Any(p => p.Kind == "input" &&
            (p.Name is FlatNormalInput or ViewDepthInput or ViewNormalInput or FlatViewNormalInput or ViewDirectionInput or DeviceDepthInput
                || CameraProjectionColumns.Contains(p.Name)));
    internal static bool ReadsFrontFacing(ShaderProgram fragment) => fragment.Parameters.Any(p => p.Name == FrontFacingInput && p.Kind == "input");
    internal static bool ReadsThreeVolume(ShaderProgram fragment) =>
        fragment.SurfaceOutputs?.ThreePbrFactors is not null && fragment.EntryPoint.Contains(ThreeTransmissionMarker, StringComparison.Ordinal)
        && MaterialSceneSampling.ReadsColor(fragment);

    /// <summary>Opaque unlit texture and base color, with neutral geometry data for other passes.</summary>
    public static ShaderProgram UnlitSurface(string entry = "engineUnlitMaterial")
    {
        var graph = new ShaderGraphBuilder();
        var sampled = graph.Input<ShaderFloat4>("sampled", ShaderSemantic.LinearColor);
        var factor = graph.Uniform<ShaderFloat4>("factor", ShaderSemantic.LinearColor);
        var color = graph.Rgb(graph.Multiply(sampled, factor));
        var zero = graph.Constant(Vector3.Zero, ShaderSemantic.LinearColor);
        return graph.BuildSurface(entry, new ShaderMaterialSurface(graph.Compose(zero, graph.Constant(1f)),
            graph.Constant(0f), graph.Constant(1f), color,
            graph.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal))
        { LightingRadiance = zero });
    }

    /// <summary>Opaque surface presets built through the same public multi-output API used by game-side authoring.</summary>
    public static ShaderProgram SurfaceFragment(string preset="surface-default")
    {
        if(preset is not("surface-default" or "surface-glow" or "surface-invalid"))throw new RenderContractException("MATERIAL_PRESET");
        var b=new ShaderGraphBuilder();
        var color=b.Multiply(b.Input<ShaderFloat4>("sampled",ShaderSemantic.LinearColor),b.Uniform<ShaderFloat4>("factor",ShaderSemantic.LinearColor));
        var metallic=b.Uniform<ShaderFloat>("metallic");var roughness=b.Uniform<ShaderFloat>("roughness");
        var emission=b.Constant(Vector3.Zero,ShaderSemantic.LinearColor);var normal=b.Input<ShaderFloat3>("worldNormal",ShaderSemantic.WorldNormal);
        if(preset=="surface-glow")
        {
            metallic=b.Saturate(b.Add(metallic,b.Constant(.25f)));
            roughness=b.Max(b.Multiply(roughness,b.Constant(.5f)),b.Constant(.1f));
            emission=b.Scale(b.Rgb(color),b.Constant(1.5f));
        }
        if(preset=="surface-invalid")metallic=b.Saturate(b.Divide(metallic,b.Constant(0f)));
        return b.BuildSurface("engineSurfaceMaterial",new ShaderMaterialSurface(color,metallic,roughness,emission,normal));
    }

    private static void ValidateSurface(ShaderProgram fragment,ShaderProgram vertex,bool checkLink=true)
    {
        if(checkLink)ValidateGlslVertexMaterial(fragment,vertex);
        if (CastsMaskedShadow(fragment))
        {
            if (IsGlslDiscard(fragment) || IsAlphaToCoverage(fragment) || IsThreeAlphaTest(fragment)) ValidateMaskedShadowInputs(fragment);
            else if (fragment.Parameters.Any(p => p.Kind == "input" && p.Name is FlatNormalInput or FlatViewNormalInput))
                throw new RenderContractException("MATERIAL_MASKED_FORWARD_GEOMETRY", "Derivative-based normals cannot run during the cutout shadow pass.");
        }
        if(IsStraightAlpha(fragment)&&(fragment.SurfaceOutputs!.Temporal is not null||fragment.Resources.Any(r=>r.Kind is not("texture2D" or "sceneLights")&&!RenderShadowSampling.IsShadow(r.Kind))))throw new RenderContractException("MATERIAL_STRAIGHT_ALPHA_DEFAULT_INPUTS_REQUIRED");
        if(IsStraightAlpha(fragment)&&vertex.IrSha256!=Vertex().IrSha256)throw new RenderContractException("MATERIAL_STRAIGHT_ALPHA_IDENTITY_VERTEX_REQUIRED");
        if(vertex.UsesGlslVertexFields&&!UsesDeviceAbi(fragment)&&FieldResources(fragment,vertex).Length>MaterialProgramBinding.MaximumFields)
            throw new RenderContractException("MATERIAL_FIELD_CAPACITY","Standard supports 4 field sampler names across vertex and fragment combined. Pack values into RGBA channels or use the supported DeviceBudget material ABI.");
        if(vertex.Resources.Length!=0&&!vertex.UsesGlslVertexFields||!UsesDeviceAbi(fragment)&&(TextureResources(fragment).Length>MaterialProgramBinding.MaximumTextures||FieldResources(fragment).Length>MaterialProgramBinding.MaximumFields)||ShadowResources(fragment).Length>RenderDirectionalShadow.MaximumMaps||fragment.Resources.Any(r=>r.Kind!="sceneLights"&&!RenderShadowSampling.IsShadow(r.Kind)&&!MaterialSceneSampling.IsResource(r.Kind)&&(r.Kind=="storageBuffer"?r.Type!=ShaderValueType.Float4||r.Semantic!=ShaderSemantic.None:r.Kind is not("texture2D" or "textureCube")||r.Type!=ShaderValueType.Float4||r.Semantic is not(ShaderSemantic.LinearColor or ShaderSemantic.None))))throw new RenderContractException("MATERIAL_RESOURCE_UNSUPPORTED");
        if(!UsesDeviceAbi(fragment)&&UserUniforms(fragment,vertex).Length>MaterialProgramBinding.MaximumUniforms)throw new RenderContractException("MATERIAL_UNIFORM_CAPACITY");
        if(fragment.Stage!=ShaderStage.Fragment||fragment.SurfaceOutputs is null||fragment.OutputSemantic!=ShaderSemantic.LinearColor||
            vertex.Stage!=ShaderStage.Vertex||vertex.EntryPoint!="engineVertex"||vertex.OutputSemantic!=ShaderSemantic.None||vertex.SurfaceOutputs is not null)
            throw new RenderContractException("MATERIAL_SHADER_CONTRACT");
        if(IsMasked(fragment)&&fragment.SurfaceOutputs.Temporal is not null)throw new RenderContractException("MATERIAL_MASKED_TEMPORAL_UNSUPPORTED");
        if((fragment.SurfaceOutputs.Temporal is not null)!=IsTemporal(fragment))throw new RenderContractException("MATERIAL_TEMPORAL_SURFACE_ENTRY");
        bool Reserved(string name)=>SurfaceReserved.Contains(name)||name.StartsWith("_engine",StringComparison.Ordinal);
        if(Reserved(fragment.EntryPoint)||fragment.NativeFunctions.Any(f=>Reserved(f.Name)))throw new RenderContractException("MATERIAL_SHADER_RESERVED_SYMBOL");
        foreach(var p in fragment.Parameters)
        {
            bool valid=p.Name switch
            {
                "sampled"=>p.Kind=="input"&&p.Type==ShaderValueType.Float4&&p.Semantic==ShaderSemantic.LinearColor,
                "factor"=>p.Kind=="uniform"&&p.Type==ShaderValueType.Float4&&p.Semantic==ShaderSemantic.LinearColor,
                "uv"=>p.Kind=="input"&&p.Type==ShaderValueType.Float2&&p.Semantic==ShaderSemantic.None,
                "metallic" or "roughness"=>p.Kind=="uniform"&&p.Type==ShaderValueType.Float&&p.Semantic==ShaderSemantic.None,
                "worldNormal"=>p.Kind=="input"&&p.Type==ShaderValueType.Float3&&p.Semantic==ShaderSemantic.WorldNormal,
                MaterialSceneSampling.VolumeScale when p.Kind == "input" => ReadsThreeVolume(fragment) &&
                    p.Type == ShaderValueType.Float3 && p.Semantic == ShaderSemantic.None,
                FlatNormalInput=>p.Kind=="input"&&p.Type==ShaderValueType.Float3&&p.Semantic==ShaderSemantic.WorldNormal,
                ViewDepthInput or DeviceDepthInput=>p.Kind=="input"&&p.Type==ShaderValueType.Float&&p.Semantic==ShaderSemantic.None,
                ViewNormalInput or FlatViewNormalInput or ViewDirectionInput=>p.Kind=="input"&&p.Type==ShaderValueType.Float3&&p.Semantic==ShaderSemantic.None,
                _ when p.Kind == "input" && CameraProjectionColumns.Contains(p.Name) => p.Type == ShaderValueType.Float4 && p.Semantic == ShaderSemantic.None,
                FrontFacingInput=>p.Kind=="input"&&p.Type==ShaderValueType.Bool&&p.Semantic==ShaderSemantic.None,
                "worldPosition"=>p.Kind=="input"&&p.Type==ShaderValueType.Float3&&p.Semantic==ShaderSemantic.WorldPosition,
                "surfaceObserver"=>CastsMaskedShadow(fragment)&&p.Kind=="input"&&p.Type==ShaderValueType.Float3&&p.Semantic==ShaderSemantic.WorldPosition,
                "worldTangent" or "worldBitangent"=>p.Kind=="input"&&p.Type==ShaderValueType.Float3&&p.Semantic==ShaderSemantic.WorldDirection,
                "materialPreviousCameraRight" or "materialPreviousCameraUp"=>IsTemporal(fragment)&&p.Kind=="input"&&p.Type==ShaderValueType.Float3&&p.Semantic==ShaderSemantic.WorldDirection,
                "materialPreviousCameraValid"=>IsTemporal(fragment)&&p.Kind=="input"&&p.Type==ShaderValueType.Bool&&p.Semantic==ShaderSemantic.None,
                "worldViewDirection"=>p.Kind=="input"&&p.Type==ShaderValueType.Float3&&p.Semantic==ShaderSemantic.WorldDirection,
                RenderViewInput=>p.Kind=="input"&&p.Type==ShaderValueType.Float4&&p.Semantic==ShaderSemantic.None,
                MaterialAttributeInputs.FragmentColor => MaterialAttributeInputs.ColorParameter(p, MaterialAttributeInputs.FragmentColor),
                MaterialSceneSampling.ScreenUv when p.Kind=="input"=>p.Type==ShaderValueType.Float2&&p.Semantic==ShaderSemantic.None,
                MaterialSceneSampling.FragmentDepth when p.Kind=="input"=>p.Type==ShaderValueType.Float&&p.Semantic==ShaderSemantic.None,
                "fragmentDeviceDepth" when fragment.SurfaceOutputs.FragmentDepth is not null=>p.Kind=="input"&&p.Type==ShaderValueType.Float&&p.Semantic==ShaderSemantic.None,
                "opaqueDeviceDepth" or "fragmentDeviceDepth" or "opaqueRayDistanceGap"=>IsPremultiplied(fragment)&&p.Kind=="input"&&p.Type==ShaderValueType.Float&&p.Semantic==ShaderSemantic.None,
                ThreeFragCoord => fragment.UsesThreeNumericPolicy && p.Kind == "input" && p.Type == ShaderValueType.Float4 && p.Semantic == ShaderSemantic.None,
                _=>ThreeVertexInputs.CameraArgument(p) is not null || IsGlslVaryingInput(fragment,p)||p.Kind=="uniform"&&!Reserved(p.Name)&&!FixedMaterialInputs.Contains(p.Name)
            };
            if(!valid)throw new RenderContractException("MATERIAL_SHADER_PARAMETER",
                $"Material {p.Kind} '{p.Name}' ({p.Type}) is not accepted by this surface"+(p.Kind=="uniform"&&(Reserved(p.Name)||FixedMaterialInputs.Contains(p.Name))?": the name is reserved by the material wrapper; rename the uniform.":"."));
        }
        ValidateVertexParameters(fragment,vertex);
    }
    /// <summary>Input name for the four render view values (RenderView2D.MaterialValues; zero in the main view).
    /// GLSL materials read it as uniform vec4 uRenderView.</summary>
    public const string RenderViewInput="materialRenderView";
    internal static bool ReadsRenderView(ShaderProgram fragment)=>fragment.Parameters.Any(p=>p.Kind=="input"&&p.Name==RenderViewInput);
    // A Three uniform keeps its GLSL name; only its bound parameter name avoids these wrapper names.
    internal static bool IsSurfaceWrapperName(string name)=>SurfaceReserved.Contains(name)&&!FixedMaterialInputs.Contains(name)&&name!="sampled";
    private static readonly HashSet<string> SurfaceReserved=new(StringComparer.Ordinal)
    {
        "FrameParameters","frame","shadowMap","shadowSampler","baseMap","baseSampler","VertexInput","VertexOutput","FragmentOutput",
        "transformRows","normalizedOr","decodeSrgb","encodeSrgb","visibility","vertexMain","shadowMain","fragmentMain","fragmentHdrMain",
        "engineVertex","engineMaterial","engineAddressTexel","engineSampleLevel","engineSampleMaterial",
        "sampled","factor","uv","metallic","roughness","worldNormal","worldPosition","worldTangent","worldBitangent","geometricNormal",
        "i","o","invalid","base","rough","n","v","l","h","nv","nl","nh","vh","alpha","a2","denom","d","k","g",
        "f0","one","f","diffuse","specular","linear","mapped","local","world"
    };

    // Three ShaderMaterial writes RGBA even with blending disabled. Keep the exact
    // legacy shader source for a literal alpha of one, including existing packages.
    internal static bool WritesThreeRgba(ShaderProgram program)
    {
        if (!program.UsesThreeGpuMath || program.SurfaceOutputs is not { Raster: null } surface ||
            !IsGlslOpaqueEntry(program.EntryPoint) || IsGlslLit(program) || IsAlphaToCoverage(program))
            return false;
        int baseColor = IsGlslDiscard(program) ? ThreeCutoutColor(program) : surface.BaseColor;
        var nodes = program.NodeData;
        // GlslOutputs.Material tags vec4(0,0,0,rgba.w) by adding a linear zero.
        var color = nodes[baseColor];
        if (color.Operation == ShaderOperation.Add &&
            nodes[color.Arguments[1]] is { Operation: ShaderOperation.Constant, Values: [_, _, _, 0f] })
            color = nodes[color.Arguments[0]];
        // Peel only the base color, the optional cutout copy and the author's vec4.
        for (int i = 0; i < 3; i++)
        {
            // A discard followed by an unconditional assignment is lowered as
            // select(test || !test, assigned, initial). No other branch is assumed.
            if (color.Operation == ShaderOperation.Select)
            {
                var condition = nodes[color.Arguments[0]];
                if (condition.Operation != ShaderOperation.Or ||
                    nodes[condition.Arguments[1]] is not { Operation: ShaderOperation.Not } complement ||
                    complement.Arguments[0] != condition.Arguments[0]) break;
                color = nodes[color.Arguments[1]];
            }
            if (color is { Operation: ShaderOperation.Constant, Values: [_, _, _, 1f] }) return false;
            if (color.Operation is not (ShaderOperation.NumericConstruct or ShaderOperation.Compose)) break;
            var alpha = nodes[color.Arguments[^1]];
            if (alpha is { Operation: ShaderOperation.Constant, Values: [1f] }) return false;
            if (alpha is not { Operation: ShaderOperation.Components, Values: [3f] }) break;
            color = nodes[alpha.Arguments[0]];
        }
        return true;
    }

    // BuildSurface stores coverage in Compose(Rgb(baseColor), coverage).
    // Use the original input for the HDR alpha without changing the shadow test.
    internal static int ThreeCutoutColor(ShaderProgram program)
    {
        var color = program.NodeData[program.SurfaceOutputs!.BaseColor];
        if (color.Operation != ShaderOperation.Compose ||
            program.NodeData[color.Arguments[0]].Operation != ShaderOperation.Rgb)
            throw ShaderErrors.Fail("SHADER_THREE_CUTOUT_ALPHA", "Rebuild the Three cutout with GlslOutputs.Material to retain its RGBA output.", color);
        return program.NodeData[color.Arguments[0]].Arguments[0];
    }

    private static string SurfaceHelpers(bool radiance=false,bool unitAlpha=false,bool transcendental=false,bool threeGpu=false)
    {
        if (threeGpu)
            return """
                static bool _engineSurfaceInvalid;
                bool _engineSurfaceFinite(float v){return true;}
                bool _engineSurfaceFinite(float2 v){return true;}
                bool _engineSurfaceFinite(float3 v){return true;}
                bool _engineSurfaceFinite(float4 v){return true;}
                bool _engineSurfaceValid(_engineSurface s){return true;}
                """ + "\n";
        var text=new StringBuilder("""
        static bool _engineSurfaceInvalid;
        bool _engineSurfaceFinite(float v){return (asuint(v)&0x7f800000u)!=0x7f800000u;}
        bool _engineSurfaceFinite(float2 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);}
        bool _engineSurfaceFinite(float3 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);}
        bool _engineSurfaceFinite(float4 v){return all((asuint(v)&0x7f800000u)!=0x7f800000u);}
        """+"\n");
        for(int components=1;components<=4;components++)
        {
            string type=components==1?"float":"float"+components;
            string zero=components==1?"((asuint(b)&0x7fffffffu)==0)":"any((asuint(b)&0x7fffffffu)==0)";
            if(transcendental)
            {
                text.AppendLine($"{type} _engineSurfaceCheck({type} v){{if(!_engineSurfaceFinite(v)){{_engineSurfaceInvalid=true;return {type}(0);}}return v;}}");
                string negative=components==1?"v<0":"any(v<0)",nonpositive=components==1?"v<=0":"any(v<=0)";
                text.AppendLine($"{type} _engineSurfaceSqrt({type} v){{if(!_engineSurfaceFinite(v)||{negative}){{_engineSurfaceInvalid=true;return {type}(0);}}return _engineSurfaceCheck(sqrt(v));}}");
                text.AppendLine($"{type} _engineSurfaceLog({type} v){{if(!_engineSurfaceFinite(v)||{nonpositive}){{_engineSurfaceInvalid=true;return {type}(0);}}return _engineSurfaceCheck(log(v));}}");
            }
            text.AppendLine($"{type} _engineSurfaceDivide({type} a,{type} b){{if(!_engineSurfaceFinite(a)||!_engineSurfaceFinite(b)||{zero}){{_engineSurfaceInvalid=true;return {type}(0);}}{type} q=a/b;if(!_engineSurfaceFinite(q)){{_engineSurfaceInvalid=true;return {type}(0);}}return q;}}");
        }
        text.AppendLine("""
        bool _engineSurfaceValid(_engineSurface s)
        {
            if(_engineSurfaceInvalid||!_engineSurfaceFinite(s.baseColor)||!_engineSurfaceFinite(s.metallic)||!_engineSurfaceFinite(s.roughness)||!_engineSurfaceFinite(s.emission)||!_engineSurfaceFinite(s.normal))return false;
            if(s.baseColor.w!=1||any(s.baseColor.rgb<0)||s.metallic<0||s.metallic>1||s.roughness<0||s.roughness>1||any(s.emission<0))return false;
            float normSquared=dot(s.normal,s.normal);return _engineSurfaceFinite(normSquared)&&normSquared>=1e-8;
        }
        """);
        string helpers=radiance?text.ToString().Replace("float normSquared=dot(s.normal,s.normal);","if(!_engineSurfaceFinite(s.lightingRadiance)||any(s.lightingRadiance<0))return false;float normSquared=dot(s.normal,s.normal);",StringComparison.Ordinal):text.ToString();
        return unitAlpha?helpers.Replace("s.baseColor.w!=1","(s.baseColor.w<0||s.baseColor.w>1)",StringComparison.Ordinal):helpers;
    }
    private const string SurfaceSampling="""
        int2 engineAddressTexel(int2 p,int2 size,bool repeat)
        { return repeat ? int2(p.x<0?p.x+size.x:(p.x>=size.x?p.x-size.x:p.x),p.y<0?p.y+size.y:(p.y>=size.y?p.y-size.y:p.y)) : clamp(p,int2(0),size-1); }
        float4 engineSampleLevel(float2 uv,int level,bool linear,bool repeat)
        {
            uint w,h,count;baseMap.GetDimensions(level,w,h,count);int2 size=int2(w,h);
            uv=repeat?frac(uv):saturate(uv);
            if(!linear)return baseMap.Load(int3(engineAddressTexel(int2(floor(uv*float2(size))),size,repeat),level));
            float2 p=uv*float2(size)-.5;int2 low=int2(floor(p));float2 f=frac(p);
            float4 a=baseMap.Load(int3(engineAddressTexel(low,size,repeat),level));
            float4 b=baseMap.Load(int3(engineAddressTexel(low+int2(1,0),size,repeat),level));
            float4 c=baseMap.Load(int3(engineAddressTexel(low+int2(0,1),size,repeat),level));
            float4 d=baseMap.Load(int3(engineAddressTexel(low+int2(1,1),size,repeat),level));
            return lerp(lerp(a,b,f.x),lerp(c,d,f.x),f.y);
        }
        float4 engineSampleMaterial(float2 uv,float filter,float address)
        {
            uint w,h,count;baseMap.GetDimensions(0,w,h,count);
            float2 dx=ddx(uv*float2(w,h)),dy=ddy(uv*float2(w,h));
            float lod=clamp(log2(max(max(length(dx),length(dy)),1e-20)),0,float(count-1));
            bool linear=filter>0,repeat=address>0;
            if(!linear)return engineSampleLevel(uv,int(floor(lod+.5)),false,repeat);
            int low=int(floor(lod));return lerp(engineSampleLevel(uv,low,true,repeat),engineSampleLevel(uv,min(low+1,int(count-1)),true,repeat),frac(lod));
        }
        """;

    internal static string WrapFacingSurface(ShaderProgram fragment, ShaderProgram vertex, string fixedForwardSource, string fixedHdrSource)
        => WrapSurface(fragment, vertex, fixedForwardSource, fixedHdrSource, orientFaces: true);

    // Use the HDR entry's inputs, validity check, discard and alpha. The compiler
    // removes shading that cannot influence coverage.
    internal static string WrapColorDepthCoverage(string source, ShaderProgram fragment)
    {
        int entry = source.IndexOf("FragmentOutput fragmentHdrMain(", StringComparison.Ordinal);
        int start = entry < 0 ? -1 : source.IndexOf('{', entry);
        int end = start < 0 ? -1 : source.IndexOf("float3 base=_engineAuthoredSurface.baseColor", start, StringComparison.Ordinal);
        if (end < 0) throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        string output = IsAlphaToCoverage(fragment) ? AlphaToCoverageOutput.Replace("max(linear,0)", "float3(0)", StringComparison.Ordinal)
            : " if(_engineAuthoredSurface.baseColor.w<.5)discard; FragmentOutput o;o.color=float4(0,0,0,1);";
        if (fragment.SurfaceOutputs?.Raster is { } raster)
            output += string.Concat(raster.Additional().Select((_, index) => $"o.raster{index}=0;"));
        return source + "\n[shader(\"fragment\")] "
            + source[entry..start].Replace("fragmentHdrMain", "colorDepthCoverageMain", StringComparison.Ordinal)
            + source[start..end] + output + "o.objectId=i.objectId;return o;}\n";
    }

    private const string AlphaToCoverageOutput = " if(!_engineMultisampleCoverage&&_engineAuthoredSurface.baseColor.w<.5)discard;\n"
        + " float a=_engineAuthoredSurface.baseColor.w;"
        + "float coverage=1;if(_engineMultisampleCoverage)coverage=saturate((a-.5)/max(abs(ddx(a))+abs(ddy(a)),.0001)+.5);"
        + "FragmentOutput o;o.color=float4(max(linear,0),coverage);";

    internal static bool CanCookColorDepthCoverage(ShaderProgram fragment) =>
        IsMasked(fragment) && fragment.SurfaceOutputs is { FragmentDepth: null } &&
        !MaterialSceneSampling.UsesScene(fragment) && !RequiresOpaqueDepth(fragment);

    internal static string WrapLitSceneLights(ShaderProgram fragment, ShaderProgram vertex, string forward, string hdr,
        bool facing, bool localShadows, bool rectArea = true, bool shadowGather = true, bool shadowCompare = true,
        ColorShadowReceiver receiver = ColorShadowReceiver.Legacy)
    {
        if (!IsGlslLit(fragment)) throw new RenderContractException("MATERIAL_GLSL_LIT_FORWARD_REQUIRED");
        return ApplyLitSceneLights(fragment, WrapSurface(fragment, vertex, forward, hdr, facing),
            localShadows, rectArea, shadowGather, shadowCompare, receiver);
    }

    internal static string ApplyLitSceneLights(ShaderProgram fragment, string surface, bool localShadows,
        bool rectArea = true, bool shadowGather = true, bool shadowCompare = true,
        ColorShadowReceiver receiver = ColorShadowReceiver.Legacy)
    {
        string sceneLights = (rectArea, localShadows) switch
        {
            (true, true) when receiver == ColorShadowReceiver.SelectedCascade => GlslLitSelectedCascadeSource.Value,
            (true, true) when !shadowGather => GlslLitPreGatherLocalShadowsSource.Value,
            (true, true) when !shadowCompare => GlslLitPreCompareLocalShadowsSource.Value,
            (true, true) => GlslLitLocalShadowsSource.Value,
            (true, false) => GlslLitSceneLightsSource.Value,
            (false, true) => GlslLitLegacyLocalShadowsSource.Value,
            _ => GlslLitLegacySceneLightsSource.Value
        };
        // Keep the exact source of pre-rectangle packages, including Gather and comparison variants.
        bool rectangular = UsesRectangularShadow(fragment) && HasOutputFog(fragment);
        if (localShadows && !rectangular) sceneLights = SquareShadowSource(sceneLights);
        bool physical = fragment.SurfaceOutputs!.Physical is not null;
        if (localShadows && UsesThreeSoftSpot(fragment) && HasOutputFog(fragment))
            (surface, sceneLights) = ApplyThreeSoftSpot(surface, sceneLights, rectangular);
        if (UsesThreePhysicalLighting(fragment))
            sceneLights = ThreePhysicalLights(sceneLights, rectArea, UsesThreeLambert(fragment));
        else if (UsesThreeLambert(fragment))
            sceneLights = ThreeStandardLights(sceneLights);
        if (physical || ClassicLightingModel(fragment) is not null) sceneLights = "#define ENGINE_FORWARD_SCENE_LIGHTS 1\n" + sceneLights;
        string plainEnvironment = LitEnvironmentSource(GlslLitEnvironmentSource.Value, physical, fragment);
        surface = surface.Replace(plainEnvironment, LitEnvironmentSource(sceneLights, physical, fragment), StringComparison.Ordinal);
        return CascadeParameter(fragment) is null ? surface : ThreeCascadeLights(surface, localShadows,
            UsesThreeSoftSpot(fragment), rectangular,
            fragment.EntryPoint.Contains(IndexedSunMarker, StringComparison.Ordinal));
    }

    private static string WrapSurface(ShaderProgram fragment,ShaderProgram vertex,string fixedForwardSource,string? fixedHdrSource,bool orientFaces=false)
    {
        ValidateSurface(fragment,vertex);
        var fs=ShaderCompiler.GenerateMaterialFragment(fragment,vertex,AbiFor(fragment,vertex));var vs=ShaderCompiler.GenerateMaterialVertex(fragment,vertex,AbiFor(fragment,vertex));
        if(!fs.Success||!vs.Success)throw new RenderContractException("MATERIAL_SHADER_GENERATION");
        string Once(string source,string original,string replacement)
        {
            if(source.Split(original).Length!=2)throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
            return source.Replace(original,replacement);
        }
        string args=string.Join(",",fragment.Parameters.Select(p=>p.Name switch
        {
            "sampled"=>"engineSampleMaterial(i.uv,i.material.z,i.material.w)","factor"=>"i.color","uv"=>"i.uv",
            "metallic"=>"i.material.x","roughness"=>"i.material.y","worldNormal"=>"geometricNormal","worldPosition"=>"i.world",
            FlatNormalInput=>"_engineFlatNormal",
            ViewDepthInput=>MaterialViewDepthArgument,
            ViewNormalInput=>MaterialViewNormalArgument,
            FlatViewNormalInput=>"_engineMaterialToView(_engineFlatNormal)",
            ViewDirectionInput=>MaterialViewDirectionArgument,
            DeviceDepthInput=>"i.position.z",
            _ when p.Kind == "input" && Array.IndexOf(CameraProjectionColumns, p.Name) is var column && column >= 0
                => $"frame.viewRows[{column}]",
            "surfaceObserver"=>"frame.eyeExposure.xyz",
            MaterialSceneSampling.VolumeScale when p.Kind == "input" => "i.volumeScale",
            FrontFacingInput=>"_engineFrontFacing",
            MaterialAttributeInputs.FragmentColor => "i.engineVertexColor",
            "worldTangent"=>"_engineTangent","worldBitangent"=>"_engineBitangent",
            "opaqueDeviceDepth"=>"_engineOpaqueDepth.Load(int3(int2(i.position.xy),0))","fragmentDeviceDepth"=>"i.position.z",
            ThreeFragCoord => ThreeFragCoordArgument,
            "opaqueRayDistanceGap"=>"_engineOpaqueRayDistanceGap(i.world,i.position)",
            MaterialSceneSampling.ScreenUv when p.Kind=="input"=>"(i.position.xy*_engineSceneFrame.inverseExtent.xy)",
            MaterialSceneSampling.FragmentDepth when p.Kind=="input"=>"_engineFragmentViewDepth(i.world-frame.eyeExposure.xyz)",
            "materialPreviousCameraRight"=>"_enginePreviousFrame.values[4].xyz","materialPreviousCameraUp"=>"_enginePreviousFrame.values[5].xyz","materialPreviousCameraValid"=>"(_enginePreviousFrame.values[6].x==1.0)",
            RenderViewInput=>"frame.viewParameters",
            "worldViewDirection"=>MaterialWorldViewDirectionArgument,
            _=>ThreeVertexInputs.CameraArgument(p)??GlslVaryingArgument(fragment,p)??BoundArgument(fragment,p,vertex)
        }));
        const string defaultInvalid="FragmentOutput invalid;invalid.color=asfloat(uint4(0x7fc00000u));invalid.objectId=i.objectId;return invalid;";
        bool taggedFault = !fragment.UsesThreeGpuMath && (fragment.HasGlslTranslucentMaterial || fragment.DevelopmentCheckedFunction is not null);
        string invalid=taggedFault
            ?defaultInvalid.Replace("asfloat(uint4(0x7fc00000u))",ShaderGlslTranslucentChecks.FragmentColor(fragment),StringComparison.Ordinal)
            :defaultInvalid;
        string vertexInvalid=GlslVertexInvalidFragment(vertex);
        bool alphaToCoverage = IsAlphaToCoverage(fragment);
        bool threeCoverage = UsesThreeCoverageCutoff(fragment);
        if (alphaToCoverage)
        {
            // Preserve the invalid RGB marker even if the coverage pipeline would mask an invalid alpha.
            invalid = invalid.Replace("invalid.objectId", "invalid.color.a=1;invalid.objectId", StringComparison.Ordinal);
            vertexInvalid = vertexInvalid.Replace("invalid.objectId", "invalid.color.a=1;invalid.objectId", StringComparison.Ordinal);
        }
        bool writesDepth = fragment.SurfaceOutputs!.FragmentDepth is not null;
        if (writesDepth)
        {
            invalid = invalid.Replace("return invalid;", "invalid.depth=i.position.z;return invalid;", StringComparison.Ordinal);
            vertexInvalid = vertexInvalid.Replace("return invalid;", "invalid.depth=i.position.z;return invalid;", StringComparison.Ordinal);
        }
        if(fragment.HasGlslTranslucentMaterial&&vertex.HasGlslVertex)
            vertexInvalid=vertexInvalid.Replace("_engineVertexInvalidColor(i._engineVertexStatus)",ShaderGlslTranslucentChecks.VertexColor(vertex),StringComparison.Ordinal);
        var raster = fragment.SurfaceOutputs?.Raster?.Additional().ToArray();
        if (raster is not null)
        {
            string clear = string.Concat(raster.Select((_, index) => $"invalid.raster{index}=0;"));
            invalid = invalid.Replace("return invalid;", clear + "return invalid;", StringComparison.Ordinal);
            vertexInvalid = vertexInvalid.Replace("return invalid;", clear + "return invalid;", StringComparison.Ordinal);
        }
        string invalidSurface=fragment.HasGlslTranslucentMaterial&&!fragment.UsesThreeGpuMath?"_engineTranslucentFault!=0u||":writesDepth
            ? (fragment.UsesThreeGpuMath ? "" : "!isfinite(_engineAuthoredSurface.deviceDepth)||") +
              "_engineAuthoredSurface.deviceDepth<0||_engineAuthoredSurface.deviceDepth>1||" : "";
        if(taggedFault&&!fragment.HasGlslTranslucentMaterial)invalidSurface="_engineTranslucentFault!=0u||"+invalidSurface;
        if (raster is not null && !fragment.UsesThreeGpuMath)
            invalidSurface += string.Concat(raster.Select((_, index) => $"!_engineSurfaceFinite(_engineAuthoredSurface.raster{index})||"));
        const string prefix="float3 base=decodeSrgb(baseMap.Sample(baseSampler,i.uv).rgb)*i.color.rgb;float metallic=i.material.x,rough=max(i.material.y,.045);float3 n=normalizedOr(i.normal,float3(0,0,1)),v=";
        bool tangents=fragment.Parameters.Any(p=>p.Name is "worldTangent" or "worldBitangent");
        bool lit = IsGlslLit(fragment);
        bool physical = fragment.SurfaceOutputs!.Physical is not null;
        var classic = ClassicLightingModel(fragment);
        bool threePbr = fragment.SurfaceOutputs.ThreePbrFactors is not null;
        bool threeTransmission = threePbr && fragment.EntryPoint.Contains(ThreeTransmissionMarker, StringComparison.Ordinal);
        string? classicHelpers = classic is { } model ? ClassicLightingSource(fragment, model) : null;
        var displayFog = HasOutputFog(fragment) ? ThreeForwardFog.Read(fragment.EntryPoint) : null;
        string normal = lit ? "normalizedOr(_engineAuthoredSurface.normal,geometricNormal)"
            : "_engineAuthoredSurface.normal*rsqrt(dot(_engineAuthoredSurface.normal,_engineAuthoredSurface.normal))";
        string face = orientFaces ? "float _engineFaceSign=_engineFrontFacing?1:-1;geometricNormal*=_engineFaceSign;" : "";
        string flat = fragment.Parameters.Any(p => p.Kind == "input" && p.Name is FlatNormalInput or FlatViewNormalInput)
            ? "float3 _engineFlatNormal=normalizedOr(cross(ddy(i.world),ddx(i.world)),geometricNormal);"
              + "if(dot(_engineFlatNormal,geometricNormal)<0)_engineFlatNormal=-_engineFlatNormal;"
            : "";
        string basis = tangents ? TangentBasis + (orientFaces ? "_engineTangent*=_engineFaceSign;_engineBitangent*=_engineFaceSign;" : "") : "";
        string geometry = "_engineSurfaceInvalid=false;float3 geometricNormal=normalizedOr(i.normal,float3(0,0,1));"+face+flat;
        var cascadeGroup = CascadeParameter(fragment);
        if (cascadeGroup is not null)
            geometry += "_engineSunNormal=i.normal;_engineSunGroup=" + BoundArgument(fragment, cascadeGroup, vertex) + ";";
        string authored=(flat.Length == 0 ? vertexInvalid + geometry : geometry + vertexInvalid)
            +basis+"_engineSurface _engineAuthoredSurface="+fragment.EntryPoint+"("+args+");\n if("+invalidSurface+"!_engineSurfaceValid(_engineAuthoredSurface)){"+invalid+"}\n float3 base=_engineAuthoredSurface.baseColor.rgb;float metallic=_engineAuthoredSurface.metallic,rough=max(_engineAuthoredSurface.roughness,.045);float3 n="+normal+",v=";
        string Body(string source,bool hdr)
        {
            if (orientFaces || ReadsFrontFacing(fragment))
            {
                string entry = hdr ? "fragmentHdrMain" : "fragmentMain";
                source = Once(source, entry + "(VertexOutput i)", entry + "(VertexOutput i,bool _engineFrontFacing:SV_IsFrontFace)");
            }
            source=Once(source,prefix,authored);
            source=Once(source,"+base*frame.lightColorAmbient.w)*frame.eyeExposure.w;","+base*frame.lightColorAmbient.w+_engineAuthoredSurface.emission)*frame.eyeExposure.w;");
            if (hdr && lit)
            {
                int start = source.IndexOf(",v=frame.viewDirectionOrtho", StringComparison.Ordinal);
                if (start < 0) throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
                int end = source.IndexOf(")*frame.eyeExposure.w;", start, StringComparison.Ordinal);
                if (end < 0) throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
                string forwardLight = physical
                    ? GlslPhysicalFragment.Replace("INVALID_PHYSICAL_FRAGMENT", invalid, StringComparison.Ordinal)
                    : classic is { } classicModel
                        ? ClassicLightingExpression(fragment, vertex, classicModel)
                        : ";\n float3 linear=(forwardEnvironmentSurface(base,metallic,rough,n,i.world,engineHdrPlane)+_engineAuthoredSurface.emission";
                // Film.w carries the strength before texture modulation on the Three anisotropic variant.
                if (UsesThreeAnisotropy(fragment))
                    forwardLight = Once(forwardLight, "i.uv, anisoDirection,", "i.uv, film.w > 0 ? anisoDirection : float2(0),");
                if (threePbr)
                    forwardLight = physical
                        ? forwardLight.Replace("engineHdrPlane, 1, f0,", "engineHdrPlane, _engineAuthoredSurface.threePbrFactors.x, f0,", StringComparison.Ordinal)
                        : forwardLight.Replace("i.world,engineHdrPlane)", "i.world,engineHdrPlane,_engineAuthoredSurface.threePbrFactors.x)", StringComparison.Ordinal);
                if (threeTransmission)
                    forwardLight = forwardLight.Replace("specular.w, coat, 1, sheen", "specular.w, coat, 1 - _engineAuthoredSurface.threePbrFactors.y, sheen", StringComparison.Ordinal);
                if (UsesThreePhysicalLighting(fragment))
                    forwardLight = Once(forwardLight, "_engineAuthoredSurface.emission * coatTransmission(coat, view)",
                        "_engineAuthoredSurface.emission * coatTransmission(coat, view) * (" +
                        (UsesThreeLambert(fragment) ? "" : "sceneEnvironment.lighting.x != 0 ? 1 : ") + "1 - .157 * max(sheen.r, max(sheen.g, sheen.b)))");
                source = source[..start] + forwardLight + source[end..];
            }
            if(fragment.SurfaceOutputs!.LightingRadiance is not null)source=Once(source,"float3 linear=((diffuse+specular)*frame.lightColorAmbient.rgb*frame.lightDirectionIntensity.w*nl*visibility(i.world)+base*frame.lightColorAmbient.w+_engineAuthoredSurface.emission)*frame.eyeExposure.w;","float3 linear=(_engineAuthoredSurface.lightingRadiance+_engineAuthoredSurface.emission)*frame.eyeExposure.w;");
            string tail=hdr?" FragmentOutput o;o.color=float4(max(linear,0),1);":" linear=max(linear,0);";
            string output=hdr&&(IsStraightAlpha(fragment)||HasUnmultipliedForwardOutput(fragment))?" FragmentOutput o;o.color=float4(max(linear,0),_engineAuthoredSurface.baseColor.w);":hdr&&IsPremultiplied(fragment)?" FragmentOutput o;o.color=float4(max(linear,0)*_engineAuthoredSurface.baseColor.w,_engineAuthoredSurface.baseColor.w);":tail;
            string cutout = IsMasked(fragment) || IsThreeAlphaTest(fragment) ? " if(_engineAuthoredSurface.baseColor.w<" + MaskedCutoff(fragment, vertex) + ")discard;\n" : "";
            // Thick glass already includes refracted opaque radiance. Only thin transmission
            // lets the destination color through at the original screen position.
            if (hdr && threeTransmission && !ReadsThreeVolume(fragment))
                output = " float alpha=_engineAuthoredSurface.baseColor.w; float fresnel=lerp(max(f0.x,max(f0.y,f0.z)),1,pow(1-saturate(dot(n,view)),5));" +
                    " FragmentOutput o;o.color=float4(max(linear,0)*alpha,alpha*(1-_engineAuthoredSurface.threePbrFactors.y*(1-metallic)*(1-fresnel)));";
            if (hdr && alphaToCoverage) { cutout = ""; output = AlphaToCoverageOutput; }
            if (hdr && WritesThreeRgba(fragment))
            {
                string alpha = IsGlslDiscard(fragment) ? "threeAlpha" : "baseColor.w";
                output = $" FragmentOutput o;o.color=float4(linear,_engineAuthoredSurface.{alpha});";
            }
            if (IsThreeBlendCutout(fragment))
                cutout = " if(_engineAuthoredSurface.baseColor.w<.5)discard; _engineAuthoredSurface.baseColor.w=_engineAuthoredSurface.threeAlpha;\n";
            if (hdr && threeCoverage)
            {
                bool billboard = !IsThreeAlphaTest(fragment);
                string threshold = billboard
                    ? BoundArgument(fragment, fragment.Parameters.Single(p => p.Name == "billboardCutoff"), vertex)
                    : MaskedCutoff(fragment, vertex);
                // Keep the original single-sample test, including the sprite blend path.
                if (billboard) cutout = IsPremultiplied(fragment)
                    ? $" _engineAuthoredSurface.baseColor.w *= step({threshold}, _engineAuthoredSurface.baseColor.w);"
                    : $" if(_engineAuthoredSurface.baseColor.w < {threshold}) discard;";
                cutout = " if(_engineMultisampleCoverage){float a=_engineAuthoredSurface.baseColor.w;" +
                    $"float t={threshold};float width=abs(ddx(a))+abs(ddy(a));" +
                    "_engineAuthoredSurface.baseColor.w=width>0?smoothstep(t,t+width,a):step(t,a);" +
                    "if(_engineAuthoredSurface.baseColor.w<=0)discard;}else{" + cutout + "}\n";
                if (output == tail) output += "if(_engineMultisampleCoverage)o.color.a=_engineAuthoredSurface.baseColor.w;";
            }
            if (hdr && fragment.UsesThreeGpuMath) output = output.Replace("max(linear,0)", "linear", StringComparison.Ordinal);
            if (writesDepth)
            {
                if (hdr) output += "o.depth=_engineAuthoredSurface.deviceDepth;";
                else
                {
                    source = Once(source, "uint objectId:SV_Target1;", "uint objectId:SV_Target1;float depth:SV_Depth;");
                    source = Once(source, "o.color=float4(encodeSrgb(mapped),1);", "o.color=float4(encodeSrgb(mapped),1);o.depth=_engineAuthoredSurface.deviceDepth;");
                }
            }
            if (raster is not null)
            {
                string writes = string.Concat(raster.Select((_, index) => $"o.raster{index}=_engineAuthoredSurface.raster{index};"));
                string entry = hdr ? "FragmentOutput fragmentHdrMain(" : "FragmentOutput fragmentMain(";
                int signature = source.IndexOf(entry, StringComparison.Ordinal);
                int result = signature < 0 ? -1 : source.IndexOf("o.objectId=i.objectId;return o;", signature, StringComparison.Ordinal);
                if (result < 0) throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
                source = source.Insert(result, writes);
            }
            return Once(source,tail,OutputFogExpression(fragment, vertex, hdr && displayFog is not null)+" if(!_engineSurfaceFinite(linear)){"+invalid+"}\n"+cutout+output);
        }
        const string vertexExpression="float4 world=i.position.x*i.m0+i.position.y*i.m1+i.position.z*i.m2+i.m3;";
        string forward=fixedForwardSource.Replace("\r\n","\n");
        // Only materials that read the render view values declare the 224-byte frame; the others keep the exact source.
        if(ReadsRenderView(fragment) || UsesThreeRasterFrame(fragment, vertex) ||
            fragment.Parameters.Concat(vertex.Parameters).Any(p => ThreeVertexInputs.CameraArgument(p) is not null))
            forward=Once(forward,"float4 shadowParameters; };","float4 shadowParameters; float4 viewParameters; };");
        // These are per-instance bindings. Smooth interpolation can change an exact opaque alpha of one.
        forward=Once(forward,"[[vk::location(3)]] float4 color:COLOR0;","[[vk::location(3)]] nointerpolation float4 color:COLOR0;");
        forward=Once(forward,"[[vk::location(4)]] float4 material:TEXCOORD3;","[[vk::location(4)]] nointerpolation float4 material:TEXCOORD3;");
        if(forward.Split(vertexExpression).Length!=3)throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        string vertexArgs=string.Join(",",vertex.Parameters.Select(p=>VertexArgument(fragment,vertex,p)));
        string vertexCall=vertex.VertexNormalNodeId is null?"float4 local=engineVertex("+vertexArgs+");":"_engineVertexResult _engineVertex=engineVertex("+vertexArgs+");float4 local=_engineVertex.position;";
        forward=forward.Replace(vertexExpression,GlslVertexLocal(vertex,vertexCall)+"float4 world=local.x*i.m0+local.y*i.m1+local.z*i.m2+local.w*i.m3;");
        if(vertex.VertexNormalNodeId is not null)forward=Once(forward,"i.normal.x*i.n0.xyz+i.normal.y*i.n1.xyz+i.normal.z*i.n2.xyz","_engineVertex.normal.x*i.n0.xyz+_engineVertex.normal.y*i.n1.xyz+_engineVertex.normal.z*i.n2.xyz");
        forward=GlslVertexForwardSource(forward,fragment,vertex);
        forward=MaterialAttributeInputs.VertexSource(forward, vertex, fragment);
        if (MaterialSceneSampling.UsesVolumeMips(fragment))
        {
            int location = ShaderGlslVaryings.FirstLocation + fragment.GlslVaryingData.Length + 1;
            forward = Once(forward, "struct VertexOutput {", $"struct VertexOutput {{ [[vk::location({location})]] nointerpolation float3 volumeScale:TEXCOORD18;");
            forward = Once(forward, "o.material=i.material;", "o.material=i.material;o.volumeScale=float3(length(i.m0.xyz),length(i.m1.xyz),length(i.m2.xyz));");
        }
        forward=ThreeRasterSource(forward,fragment,vertex);
        forward=Body(forward,false);
        if (raster is not null)
            forward = Once(forward, "float4 color:SV_Target0;uint objectId:SV_Target1;",
                "[[vk::location(0)]] float4 color:SV_Target0;[[vk::location(1)]] uint objectId:SV_Target1;" +
                string.Concat(raster.Select((_, index) =>
                {
                    int location = ShaderRasterOutputs.VulkanLocationBase + index;
                    return $"[[vk::location({location})]] float4 raster{index}:SV_Target{location};";
                })));
        const string insertion="[shader(\"fragment\")]\nFragmentOutput fragmentMain";
        string view = UsesThreeBackdrop(fragment) || fragment.Parameters.Any(p => p.Kind == "input" && p.Name is ViewNormalInput or FlatViewNormalInput or ViewDirectionInput)
            ? MaterialViewHelpers + "\n" : "";
        if (HasOutputFog(fragment)) view += (HasSrgbOutputFog(fragment) ? OutputSrgbFogSource : OutputFogSource) + "\n";
        if (displayFog is { } fog) view += fog.BuildSource() + "\n";
        string bound=IsBound(fragment,vertex)?BoundHelpers(fragment,vertex):"";
        if(vertex.UsesGlslVertexFields||vertex.Parameters.Any(p=>p.Kind=="uniform"&&p.Name is not("factor" or "metallic" or "roughness")))
        {
            string declaration="struct _engineMaterialParameterBlock {float4 values["+(UniformByteCount(fragment,vertex)/16)+"];};\n[[vk::binding(0,2)]] ConstantBuffer<_engineMaterialParameterBlock> _engineMaterialParameters;\n";
            bound=Once(bound,declaration,"");
            forward=Once(forward,"[shader(\"vertex\")]\nVertexOutput vertexMain",declaration+"[shader(\"vertex\")]\nVertexOutput vertexMain");
        }
        forward=Once(forward,insertion,SurfaceSampling+"\n"+bound
            +(fragment.Parameters.Any(p=>p.Kind=="input"&&p.Name=="opaqueRayDistanceGap")?OpaqueRayDistanceHelper+"\n":"")+SceneReadHelpers(fragment)+view+insertion);
        string result=ScopeSurfaceFunctions(fs.GeneratedSource,fragment,"Fragment")+ScopeGlslVertexFunctions(ScopeSurfaceFunctions(vs.GeneratedSource,vertex,"Vertex"),vertex,fs.GeneratedSource)+SurfaceHelpers(fragment.SurfaceOutputs!.LightingRadiance is not null,lit||IsPremultiplied(fragment)||IsMasked(fragment)||IsStraightAlpha(fragment),fragment.UsesTranscendentalExpressions||fragment.RequiresGraphFunctionChecks,fragment.UsesThreeGpuMath)+forward;
        if (alphaToCoverage || threeCoverage) result = "[[vk::constant_id(0)]] const bool _engineMultisampleCoverage = false;\n" + result;
        if(fixedHdrSource is not null)
        {
            string hdr=Once(fixedHdrSource.Replace("\r\n","\n"),"#include \"../w66-forward/forward.slang\"","");
            if (lit) hdr = Once(hdr, "#define visibility(position)",
                LitEnvironmentSource(GlslLitEnvironmentSource.Value, physical, fragment) + "\n" + (classicHelpers is null ? "" : classicHelpers + "\n") + "#define visibility(position)");
            result+=Body(hdr,true);
        }
        if(RenderGrassWind.IsMaterial(fragment))result=RenderGrassWind.WrapVertex(result,RenderGrassPopulationShader.IsQualityWind(fragment));
        if (fragment.UsesUniformIndex || vertex.UsesUniformIndex)
        {
            var slots = UserUniforms(fragment, vertex);
            result += UniformIndexSource.Helpers(fragment, slots) + UniformIndexSource.Helpers(vertex, slots);
        }
        result=WrapTemporalSurface(result,fragment);
        if (cascadeGroup is not null) result = "static float3 _engineSunNormal; static float _engineSunGroup;\n" + result;
        return RequiresOpaqueDepth(fragment)||MaterialSceneSampling.ReadsDepth(fragment)?"[[vk::binding(3,0)]] Texture2D<float> _engineOpaqueDepth;\n"+result:result;
    }

    private static string ScopeSurfaceFunctions(string source, ShaderProgram program, string prefix)
    {
        source = source.Replace("_engineEncodeSrgb", "_engine" + prefix + "EncodeSrgb");
        foreach (var function in program.NativeFunctions)
            source = Regex.Replace(source, "\\b" + Regex.Escape(function.Name) + "\\b", "_engine" + prefix + "Native_" + function.Name);
        return source;
    }
    private const string GlslPhysicalFragment = """
        ;
        float4 coatAnisotropy = _engineAuthoredSurface.coatAnisotropy;
        float3 coatNormal = _engineAuthoredSurface.coatNormal;
        float4 film = _engineAuthoredSurface.film;
        float4 specular = _engineAuthoredSurface.specular;
        float4 sheen = _engineAuthoredSurface.sheen;
        float ior = _engineAuthoredSurface.ior;
        if (!_engineSurfaceFinite(coatAnisotropy) || !_engineSurfaceFinite(coatNormal) ||
            !_engineSurfaceFinite(film) || !_engineSurfaceFinite(specular) ||
            !_engineSurfaceFinite(ior) || !_engineSurfaceFinite(sheen) ||
            any(coatAnisotropy.xyz < 0) || any(coatAnisotropy.xyz > 1) ||
            (coatAnisotropy.x > 0 && (!_engineSurfaceFinite(dot(coatNormal, coatNormal)) || dot(coatNormal, coatNormal) < 1e-8)) ||
            film.x < 0 || film.x > 1 || film.y < 1 || film.z < 0 || ior < 1 ||
            any(specular < 0) || any(specular > 1) || any(sheen < 0) || any(sheen > 1))
        { INVALID_PHYSICAL_FRAGMENT }
        float3 view = frame.viewDirectionOrtho.w > 0 ? normalizedOr(frame.viewDirectionOrtho.xyz, n)
            : normalizedOr(frame.eyeExposure.xyz - i.world, n);
        float3 gradient = max(abs(ddx(geometricNormal)), abs(ddy(geometricNormal)));
        ForwardCoat coat = { coatAnisotropy.x, min(1, max(.045, coatAnisotropy.y) + max(gradient.x, max(gradient.y, gradient.z))),
            normalizedOr(coatNormal, geometricNormal) };
        float2 anisoDirection = float2(cos(coatAnisotropy.w), sin(coatAnisotropy.w));
        ForwardPhysicalExtras physical = anisotropyFrame(geometricNormal, float4(0), i.world, i.uv, anisoDirection, coatAnisotropy.z);
        float ratio = (ior - 1) / (ior + 1);
        float3 f0 = specular.rgb * (ratio * ratio * specular.w);
        prepareThinFilm(physical, film.x, film.y, film.z, saturate(dot(n, view)), f0, base);
        sheen.w = max(sheen.w, .0001);
        float3 linear = (forwardDielectricSurface(base, metallic, rough, n, i.world, engineHdrPlane, 1, f0,
            specular.w, coat, 1, sheen, physical) + _engineAuthoredSurface.emission * coatTransmission(coat, view)
        """;

    private static string LitEnvironmentSource(string source, bool physical, ShaderProgram fragment)
    {
        if (UsesThreeBackdrop(fragment)) source = ThreeBackdropLighting(source);
        if (!physical) return source;
        string extras = MaterialEnvironmentShader.LoadEnvironmentBrdf("forward-physical-extras.slang");
        if (UsesThreeAnisotropy(fragment)) (source, extras) = ThreeAnisotropicLighting(source, extras);
        return "#define ENGINE_STANDARD_PHYSICAL 1\n#define ENGINE_STANDARD_EXTRAS 1\n#define ENGINE_STANDARD_SHEEN 1\n"
            + source.Replace("#include \"forward-physical-extras.slang\"", extras, StringComparison.Ordinal);
    }

    private static readonly Lazy<string> GlslLitEnvironmentSource = new(() =>
        "#define ENGINE_SCENE_ENVIRONMENT_SET 3\n#define ENGINE_GLSL_LIT_SURFACE 1\n" +
        MaterialEnvironmentShader.LoadEnvironmentBrdf("scene-environment-bindings.slang")
            .Replace("#include \"environment-multiscatter.slang\"",
                MaterialEnvironmentShader.LoadEnvironmentBrdf("environment-multiscatter.slang"), StringComparison.Ordinal)
        + "\n" + MaterialEnvironmentShader.LoadEnvironmentBrdf("scene-environment-surface.slang"));
    private static readonly Lazy<string> GlslLitSceneLightsSource = new(() => MakeLitSceneLightSource(false));
    private static readonly Lazy<string> GlslLitLocalShadowsSource = new(() => MakeLitSceneLightSource(true));
    private static readonly Lazy<string> GlslLitSelectedCascadeSource = new(() =>
    {
        string legacy = MakeLitSceneLightSource(true);
        int start = legacy.IndexOf("float forwardCascadeVisibility(", StringComparison.Ordinal);
        int end = legacy.IndexOf("float forwardLocalShadow(", StringComparison.Ordinal);
        if (start < 0 || end < start) throw new RenderContractException("MATERIAL_WRAPPER_SOURCE");
        string selected = MaterialEnvironmentShader.LoadEnvironmentBrdf("forward-selected-cascade.slang");
        return "float forwardCascadeSingleComparison(int2 pixel, uint layer, float receiver);\n"
            + (legacy[..start] + selected + "\n" + legacy[end..]).Replace(
                "int end = radius + (interpolate ? 1 : 0);",
                "if (radius == 0 && !interpolate) return forwardCascadeSingleComparison(center, layer, projected.z - settings.y);\n"
                + "    int end = radius + (interpolate ? 1 : 0);", StringComparison.Ordinal);
    });
    // Local-shadow products cooked before shadow maps were read with Gather.
    private static readonly Lazy<string> GlslLitPreGatherLocalShadowsSource = new(() => MakeLitSceneLightSource(true, shadowGather: false, shadowCompare: false));
    // Local-shadow products cooked with Gather but before the comparison sampler.
    private static readonly Lazy<string> GlslLitPreCompareLocalShadowsSource = new(() => MakeLitSceneLightSource(true, shadowCompare: false));
    private static readonly Lazy<string> GlslLitLegacySceneLightsSource = new(() => MakeLitSceneLightSource(false, false));
    private static readonly Lazy<string> GlslLitLegacyLocalShadowsSource = new(() => MakeLitSceneLightSource(true, false));
    private static string MakeLitSceneLightSource(bool localShadows, bool rectArea = true, bool shadowGather = true, bool shadowCompare = true) =>
        GlslLitEnvironmentSource.Value.Replace("forwardEnvironmentSurface", "legacyEnvironmentSurface", StringComparison.Ordinal)
        + "\n" + MaterialEnvironmentShader.LoadEnvironmentBrdf("scene-environment-lights-surface.slang")
            .Replace("#define forwardEnvironmentSurface legacyEnvironmentSurface", "", StringComparison.Ordinal)
            .Replace("#undef forwardEnvironmentSurface", "", StringComparison.Ordinal)
            .Replace("#include \"scene-environment-surface.slang\"", "", StringComparison.Ordinal)
            .Replace("#include \"forward-scene-lights.slang\"", EmbeddedForwardLightSource(localShadows, rectArea, shadowGather && rectArea, shadowCompare && shadowGather && rectArea), StringComparison.Ordinal);

    private static string EmbeddedForwardLightSource(bool localShadows, bool rectArea, bool shadowGather, bool shadowCompare)
    {
        string source = MaterialEnvironmentShader.LoadEnvironmentBrdf("forward-scene-lights.slang");
        if (rectArea)
            source = source.Replace("#include \"forward-rect-area-ltc.slang\"",
                MaterialEnvironmentShader.LoadEnvironmentBrdf("forward-rect-area-ltc.slang"), StringComparison.Ordinal);
        else
            source = Regex.Replace(source, @"(?m)^// BEGIN RECT AREA\r?\n[\s\S]*?^// END RECT AREA\r?\n", "");
        const string include = "#include \"forward-local-shadows.slang\"";
        if (localShadows)
        {
            string shadows = MaterialEnvironmentShader.LoadEnvironmentBrdf("forward-local-shadows.slang");
            // Products cooked before Gather embed the shadow source without the marked Gather blocks.
            if (!shadowCompare) shadows = Regex.Replace(shadows, @"(?m)^// BEGIN SHADOW COMPARE\r?\n[\s\S]*?^// END SHADOW COMPARE\r?\n", "");
            if (!shadowGather) shadows = Regex.Replace(shadows, @"(?m)^// BEGIN SHADOW GATHER\r?\n[\s\S]*?^// END SHADOW GATHER\r?\n", "");
            return "#define ENGINE_FORWARD_LOCAL_SHADOWS 1\n" + source.Replace(include, shadows, StringComparison.Ordinal);
        }
        // Retain the exact wrapper used by the scene-light products that predate local shadows.
        return Regex.Replace(source, @"(?m)^#ifdef ENGINE_FORWARD_LOCAL_SHADOWS\r?\n[\s\S]*?^#endif\r?\n(\r?\n)?", "");
    }
    private const string TangentBasis="""
        float3 _engineDx=ddx(i.world),_engineDy=ddy(i.world);float2 _engineUvDx=ddx(i.uv),_engineUvDy=ddy(i.uv);
        float _engineDet=_engineUvDx.x*_engineUvDy.y-_engineUvDx.y*_engineUvDy.x;
        float3 _engineRawT=_engineSurfaceDivide(_engineDx*_engineUvDy.y-_engineDy*_engineUvDx.y,float3(_engineDet));
        float3 _engineRawB=_engineSurfaceDivide(_engineDy*_engineUvDx.x-_engineDx*_engineUvDy.x,float3(_engineDet));
        float3 _engineProjectedT=_engineRawT-geometricNormal*dot(geometricNormal,_engineRawT);
        float _engineTNorm=dot(_engineProjectedT,_engineProjectedT),_engineHand=dot(cross(geometricNormal,_engineProjectedT),_engineRawB);
        if(!_engineSurfaceFinite(_engineTNorm)||!_engineSurfaceFinite(_engineHand)||_engineTNorm<1e-12||abs(_engineHand)<1e-12)_engineSurfaceInvalid=true;
        float3 _engineTangent=_engineProjectedT*rsqrt(max(_engineTNorm,1e-12));
        float3 _engineBitangent=cross(geometricNormal,_engineTangent)*sign(_engineHand);
        """;
    private const string MaterialViewDepthArgument = "max(dot(frame.eyeExposure.xyz-i.world,normalize(frame.viewDirectionOrtho.xyz)),0)";
    private const string MaterialViewNormalArgument = "_engineMaterialToView(geometricNormal)";
    private const string MaterialViewDirectionArgument = "_engineMaterialToView(normalizedOr(frame.eyeExposure.xyz-i.world,frame.viewDirectionOrtho.xyz))";
    private const string MaterialWorldViewDirectionArgument = "(frame.viewDirectionOrtho.w>0?normalizedOr(frame.viewDirectionOrtho.xyz,geometricNormal):normalizedOr(frame.eyeExposure.xyz-i.world,geometricNormal))";

    private const string MaterialViewHelpers = """
        float3 _engineMaterialToView(float3 direction)
        {
            float3 back = normalize(frame.viewDirectionOrtho.xyz);
            float3 right = normalize(float3(frame.viewRows[0].x,frame.viewRows[1].x,frame.viewRows[2].x));
            float3 up = normalize(cross(back,right));
            return float3(dot(direction,right),dot(direction,up),dot(direction,back));
        }
        """;
}
