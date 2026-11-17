using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class ShaderCommands
{
    internal static int Run(string[] args)
        =>RunCore(args,false);
    private static int RunCore(string[] args,bool color,bool compute=false)
    {
        if(args.Length>0&&args[0]=="color")return RunCore(args[1..],true);
        if(args.Length>0&&args[0]=="compute")return RunCore(args[1..],false,true);
        if(args.Length>0&&args[0]=="catalog")return RunCatalog(args[1..]);
        if(args.Length>0&&args[0]=="frame")return RenderInspection.Run(args[1..]);
        if(args.Length>0&&args[0]=="material")return RunMaterial(args[1..]);
        if(args.Length>0&&args[0]=="gbuffer")return RunGBuffer(args[1..]);
        if(args.Length>0&&args[0]=="gbuffer-lighting")return RunGBufferLighting(args[1..]);
        if(args.Length>0&&args[0]=="texture")return RunTexture(args[1..]);
        string command=args.Length>0?args[0]:"";var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=1;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--output" or "--preset" or "--graph" or "--package" or "--engine-root" or "--node")||!options.TryAdd(args[i],args[++i]))return 2;
        if(command is not("build" or "inspect" or "capabilities"))return 2;
        if(command=="capabilities"){if(options.Count!=0)return 2;Capabilities();return 0;}
        if(command=="build"&&(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||options.ContainsKey("--package")))return 2;
        if(command!="inspect"&&options.ContainsKey("--node"))return 2;
        if(options.Keys.Count(k=>k is "--preset" or "--graph" or "--package")>1)return 2;
        if(compute&&(options.ContainsKey("--preset")||command!="capabilities"&&!options.ContainsKey("--graph")&&!options.ContainsKey("--package")))return 2;
        string? output=null;
        try
        {
            if(options.TryGetValue("--output",out var directory)){output=Path.GetFullPath(directory);if(Directory.Exists(output)||File.Exists(output))throw new RenderContractException("SHADER_OUTPUT_EXISTS");Directory.CreateDirectory(output);}
            if(options.TryGetValue("--package",out var packagePath))
            {
                var package=PostShaderPackage.Load(packagePath);var cooked=package.Program;
                if(compute&&package.Manifest.BindingAbi!=ComputeShaderAuthoring.AbiFor(package.Program))throw new RenderContractException("COMPUTE_SHADER_PACKAGE_ABI");
                Write(new("passed","inspect",output,package.PackagePath,package.Manifest.IrSha256,package.Manifest.CacheKey,null,[],Inspect(cooked,options,package.PackagePath)));return 0;
            }
            ShaderProgram program=options.TryGetValue("--graph",out var graph)?ShaderProgram.ParseJson(ReadGraph(graph)):color?ColorShaderAuthoring.Preset(options.GetValueOrDefault("--preset","tint")):PostShaderAuthoring.Preset(options.GetValueOrDefault("--preset","tone"));
            var result=compute?ComputeShaderAuthoring.Generate(program):color?ColorShaderAuthoring.Generate(program):PostShaderAuthoring.Generate(program);
            if(output is not null)
            {
                File.WriteAllText(Path.Combine(output,"program.ir.json"),program.CanonicalJson,new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(output,"function.slang"),result.GeneratedSource,new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(output,"source-map.json"),result.SourceMapJson,new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(output,"ir-manifest.json"),result.ManifestJson,new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(output,"diagnostics.json"),result.DiagnosticsJson,new UTF8Encoding(false));
            }
            if(!result.Success){Write(new("failed",command,output,null,program.IrSha256,null,"SHADER_IR_INVALID",result.Diagnostics));return 1;}
            if(command=="inspect"){Write(new("passed",command,output,null,program.IrSha256,result.Manifest!.CacheKey,null,result.Diagnostics,Inspect(program,options,options.GetValueOrDefault("--graph","preset:"+options.GetValueOrDefault("--preset","tone")))));return 0;}
            var product=ShaderDevelopmentCooker.CookPostToDirectory(program,compute?RenderShaderKind.Compute:color?RenderShaderKind.Color:RenderShaderKind.Post,options["--engine-root"],output!);
            Write(new("passed",command,output,product.PackagePath,program.IrSha256,product.Manifest.CacheKey,null,result.Diagnostics));return 0;
        }
        catch(Exception error)when(error is ShaderBuildException or RenderContractException or IOException or InvalidDataException or JsonException or InvalidOperationException)
        {
            var diagnostics=error is ShaderBuildException shader?new[]{shader.Diagnostic}:new[]{new ShaderDiagnostic(error is RenderContractException contractError?contractError.Code:error.GetType().Name,"error",error.Message.Length>4096?error.Message[..4096]:error.Message)};
            Write(new("failed",command,output,null,null,null,error is RenderContractException contract?contract.Code:error is ShaderBuildException failed?failed.Diagnostic.Code:error.GetType().Name,diagnostics));return 1;
        }
    }
    private static void Write(ShaderCommandResult result)
    {
        result=result with{AuthoringDiagnostics=result.Diagnostics.Select(d=>RenderingAuthoringDiagnostics.FromShader(d,
            subject:result.Inspection is {} inspection?"shader:"+inspection.EntryPoint:null)).ToArray()};
        Console.WriteLine(JsonSerializer.Serialize(result,ShaderCommandJson.Default.ShaderCommandResult));
    }

    internal static string AuthoringCatalogJson(string? id=null,string? layer=null)
        =>RenderingAuthoringCatalog.Write(id,layer,RenderTargetCatalog.All.Select(target=>new RenderingAuthoringTargetState(
            target.Target,target.Backend,target.CompilerImplemented,target.RuntimeImplemented,target.RequiresPlatformSdk,
            target.IntegrationRoute,target.VerificationStatus)));

    private static int RunCatalog(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<args.Length;i++)
            if(i+1>=args.Length||args[i] is not("--id" or "--layer")||args[i+1].Length>128||!options.TryAdd(args[i],args[++i]))return 2;
        try { Console.WriteLine(AuthoringCatalogJson(options.GetValueOrDefault("--id"),options.GetValueOrDefault("--layer")));return 0; }
        catch(RenderContractException error)
        {
            using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();writer.WriteNumber("schemaVersion",1);writer.WriteString("status","failed");writer.WriteString("command","catalog");
                writer.WriteStartArray("diagnostics");RenderingAuthoringDiagnostics.WriteTo(writer,RenderingAuthoringDiagnostics.FromException(error,
                    subject:options.GetValueOrDefault("--id")??options.GetValueOrDefault("--layer")));writer.WriteEndArray();writer.WriteEndObject();
            }
            Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));return 1;
        }
    }
    private static ShaderInspection Inspect(ShaderProgram program,Dictionary<string,string> options,string source)
    {
        var nodes=program.Nodes;ShaderNodeInspection[] selected;
        if(options.TryGetValue("--node",out var value))
        {
            if(!int.TryParse(value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int id)||id<0||id>=nodes.Length)throw new RenderContractException("SHADER_NODE_ID");
            var node=nodes[id];selected=node.Arguments.Select(index=>nodes[index]).Append(node).DistinctBy(n=>n.Id).ToArray();
        }
        else selected=nodes.Take(16).ToArray();
        return new(source,program.EntryPoint,program.Stage.ToString(),program.OutputSemantic.ToString(),program.TotalNodeCount,program.OutputNodeId,program.Parameters,selected,program.TotalNodeCount-selected.Length){Resources=program.Resources,SurfaceOutputs=program.SurfaceOutputs};
    }
    private static string ReadGraph(string path)
    {
        byte[] bytes=ShaderProductLimits.Read(path,ShaderProductLimits.MaximumIrBytes);string json=Encoding.UTF8.GetString(bytes);
        ShaderProductLimits.Check(bytes.Length,ShaderProgram.ParseJson(json));return json;
    }
    private static string HashFile(string path)=>PostShaderPackage.Hash(File.ReadAllBytes(path));
    private static void Capabilities()=>Console.WriteLine(CapabilitiesJson());
    internal static string CapabilitiesJson()
    {
        using var memory=new MemoryStream();using(var writer=new Utf8JsonWriter(memory))
        {
            writer.WriteStartObject();writer.WriteNumber("schemaVersion",1);writer.WriteString("scope","Windows-first rendering authoring; capability presence is separate from device verification.");writer.WriteStartArray("features");
            foreach(var item in new[]{("scene.id-builder","implemented-limited"),("pipeline.color-dag","implemented-limited"),("shader.color-depth-uniforms","implemented-limited"),("shader.view-screen-inputs","implemented-limited"),("effect.programmable-distance-fog","implemented-limited"),("shader.sampled-color-resources","implemented-limited"),("shader.typed-post","implemented"),("shader.compute-cook","implemented"),("pipeline.numeric-compute-buffer","implemented-limited"),("pipeline.buffer-copy","implemented-limited"),("target.offline-compile","implemented-limited"),("shader.vertex-fragment-cook","implemented-limited"),("shader.source-map","implemented"),("material.opaque-color-expression","implemented-limited"),("material.opaque-surface","implemented-limited"),("material.named-programs","implemented-limited"),("material.uniform-texture-bindings","implemented-limited"),("pipeline.console-material-programs","implemented-limited"),("material.emission","implemented-limited"),("material.world-normal","implemented-limited"),("texture.rgba8-mips-sampling","implemented-limited"),("pipeline.candidate-session","implemented"),("render.forward-hdr","implemented"),("effect.bloom-fxaa","implemented"),("neural.fsrcnn-x2","implemented-limited"),("material.closures","unimplemented"),("lighting.scene-gi","unimplemented"),("reflection.scene","unimplemented"),("volume.fog","implemented-limited"),("render.temporal-history","implemented-limited"),("pipeline.console-color-plan","implemented-limited"),("pipeline.console-history","implemented-limited"),("render.temporal-reprojection","implemented-limited"),("render.clustered-deferred","unimplemented"),("present.swapchain","implemented-windows-limited"),("backend.metal-mobile-xr","unverified")})
            {writer.WriteStartObject();writer.WriteString("id",item.Item1);writer.WriteString("status",item.Item2);writer.WriteEndObject();}
            foreach(var id in new[]{"shader.view-coordinate-operations","shader.surface-normal-roughness","effect.screen-space-ao","reflection.screen-space","reflection.static-environment-ibl","material.normal-mapping","lighting.directional-point-spot","texture.hdr-cube","shader.rigid-motion-sampling","pipeline.numeric-history","effect.taa-resolve","camera.pixel-jitter","shader.exact-surface-identity","effect.temporal-ao","reflection.temporal-screen-space","shader.conditional-sampling","pipeline.depth-hierarchy","reflection.screen-refinement","effect.spatial-surface-filter"})
            {writer.WriteStartObject();writer.WriteString("id",id);writer.WriteString("status","implemented-limited");writer.WriteEndObject();}
            writer.WriteEndArray();
            writer.WriteString("reflectionSceneScope","The legacy reflection.scene entry denotes general scene-wide reflection. Static environment IBL and current-frame screen-space reflection have separate implemented-limited entries; dynamic probes/rays remain unsupported.");
            writer.WriteNumber("conditionalSamplingIrSchemaVersion",12);writer.WriteString("screenQualityScope","Explicit min/max numeric hierarchy, chosen-level View-depth front culling with monotonic no-pole proof, same-texel first-bracket SSR refinement, same-surface 3x3 AO/SSR filter. Not hierarchical traversal or broad quality/performance certification.");writer.WriteNumber("surfaceIdentityIrSchemaVersion",11);writer.WriteNumber("motionIrSchemaVersion",10);writer.WriteString("temporalScope","Single-view rigid affine objects with stable MotionIdentity; previous UV/device depth/validity, pixel jitter and color/numeric History. Cut/branch/rewind cold reset; TAA uses donor depth and 3x3 HDR clamp. Temporal AO/SSR also check donor normal/exact ID; four signal/guide histories, current reflection miss drops old hits. Fixed identity-World indexed grids add prior successful GPU vertices, full-precision SurfaceUV, typed Motion and depth/normal/exact-ID HDR resolve. General skin/transparent Motion, TAAU/TSR and broad video-quality certification remain separate.");writer.WriteNumber("viewCoordinateIrSchemaVersion",9);writer.WriteNumber("viewCoordinateUniformFloats",RenderViewInputs.CoordinateUniformFloatCount);
            writer.WriteString("coordinateColorAbi",ColorShaderAuthoring.CoordinateBindingAbi);writer.WriteString("coordinateSampledColorAbi",ColorShaderAuthoring.CoordinateSampledBindingAbi);writer.WriteString("surfaceCoordinateColorAbi",ColorShaderAuthoring.SurfaceCoordinateBindingAbi);
            writer.WriteString("coordinateStorageComputeAbi",ComputeShaderAuthoring.ViewBindingAbi);writer.WriteString("surfaceCoordinateStorageComputeAbi",ComputeShaderAuthoring.SurfaceViewBindingAbi);
            writer.WriteStartObject("authoringCatalog");writer.WriteNumber("schemaVersion",RenderingAuthoringCatalog.SchemaVersion);writer.WriteString("apiVersion",RenderingAuthoringCatalog.ApiVersion);writer.WriteNumber("entryCount",RenderingAuthoringCatalog.Entries.Length);writer.WriteString("command","--shader catalog [--id <contract-id> | --layer <layer>]");writer.WriteBoolean("deviceQueried",false);writer.WriteEndObject();
            writer.WriteString("materialAbi",MaterialShaderAuthoring.BindingAbi);writer.WriteString("materialSurfaceAbi",MaterialShaderAuthoring.SurfaceBindingAbi);writer.WriteNumber("materialSurfaceIrSchemaVersion",4);writer.WriteBoolean("materialSurfaceRequiresHdr",true);writer.WriteString("materialBoundSurfaceAbi",MaterialShaderAuthoring.BoundSurfaceBindingAbi);writer.WriteNumber("materialProgramLimit",8);writer.WriteNumber("materialUniformLimit",16);writer.WriteNumber("materialTextureLimit",4);writer.WriteNumber("materialUniformBytes",320);writer.WriteNumber("portableMaterialProgramVersion",3);writer.WriteNumber("portableMaterialProgramExpandedLimitBytes",DevelopmentPipelinePackage.MaximumExpandedBytes);
            writer.WriteString("storageComputeAbi",ComputeShaderAuthoring.BindingAbi);
            writer.WriteString("surfaceStorageComputeAbi",ComputeShaderAuthoring.SurfaceBindingAbi);
            writer.WriteString("surfaceSampledColorAbi",ColorShaderAuthoring.SurfaceSampledBindingAbi);
            writer.WriteString("surfaceViewSampledColorAbi",ColorShaderAuthoring.SurfaceViewSampledBindingAbi);
            writer.WriteNumber("surfaceSamplingIrSchemaVersion",6);
            writer.WriteStartObject("surfaceData");writer.WriteString("resource","surface-data");writer.WriteString("format","RGBA32_SFLOAT");writer.WriteString("normal","xyz: final unit World Normal, Float3/WorldNormal");writer.WriteString("roughness","w: authored [0,1] before GGX lighting floor, Float/None");writer.WriteString("validity","Explicit Depth sample at the same UV: depth<1. Background channels are zero; zero roughness is also valid geometry.");writer.WriteString("sampling","nearest/clamp/LOD0; normalized top-left UV; one current View");writer.WriteString("requiredImplementation","surface-data-v1");writer.WriteEndObject();
            writer.WriteString("storageComputeOutputType","Float4");writer.WriteString("storageComputeOutputMeaning","None");
            writer.WriteString("packedTemporalSurfaceScope","Opt-in PackedTemporalSurfaceHistory/TemporalSurfaceHistoryAuthoring: exact float32 Depth, finite oct12x2 Normal with conservative .003 dot margin, exact low16/high16 ObjectId; one nearest donor. Foam+vertices+Surface+HDR fit History4. Same View; cache cold on load; standard Plan23.");
            writer.WriteNumber("pairedComputeIrSchemaVersion",19);writer.WriteString("pairedComputeAbiSuffix","-pair-v1");writer.WriteString("pairedComputeCapability",ComputeShaderAuthoring.PairCapability);
            writer.WriteString("pairedComputeScope","Opt-in BuildComputePair/ComputePair: two ordered named Float4/None RGBA32Float destinations, equal extent/lifetime, no alias, storage slots2/4, sampled slots5+. One dispatch and one cache generation; Plan18 owns both outputs. Pair capability is required only when selected.");
            writer.WriteStartArray("storageComputeResourceKinds");foreach(string kind in new[]{"texture2D","colorBuffer","storageBuffer","depth2D","normal2D","roughness2D","motion2D"})writer.WriteStringValue(kind);writer.WriteEndArray();
            writer.WriteString("storageBufferBindingStages","Color/Compute sampled resources; explicit retained Material fields in fused Deferred or Forward GPU1 with forward-material-field-v1. Same owner, at most four fields, raster prepass dependency.");writer.WriteNumber("colorPlanSchemaVersion",RenderingAuthoringCatalog.ColorPlanSchemaVersion);
            writer.WriteNumber("transparentTemporalIrSchemaVersion",26);writer.WriteString("transparentTemporalCapability",MaterialShaderAuthoring.TransparentTemporalCapability);
            writer.WriteString("transparentTemporalScope","Opt-in Forward GPU1, one identity-World premultiplied Instance, seven color attachments; previous point/exact birth identity/reactive, representative Motion and overlap rejection. Raw View HDR only; independent transparent layer History preserves current background attenuation. Plan27 has two Shared particle and two View histories; View cut preserves state, binding/epoch changes reset all. General multi-layer reconstruction/GPU2 remain separate.");
            writer.WriteString("storageComputeScope","Cooked numerical float4 2D compute, numeric Uniforms, normalized UV and explicit resource sampling. Fixed 8x8x1 group and 64-byte push ABI. Automatic color/depth/View inputs, arbitrary writes, atomics, image stores and arbitrary group sizes are unsupported.");
            writer.WriteStartArray("materialSurfaceOutputs");
            foreach(var field in new[]{("baseColor","Float4","LinearColor","finite RGB>=0, alpha=1"),("metallic","Float","None","finite [0,1]"),("roughness","Float","None","finite [0,1], GGX floor 0.045"),("emission","Float3","LinearColor","finite components>=0; added before exposure"),("normal","Float3","WorldNormal","finite lengthSquared>=1e-8, normalized after validation")})
            {writer.WriteStartObject();writer.WriteString("name",field.Item1);writer.WriteString("type",field.Item2);writer.WriteString("semantic",field.Item3);writer.WriteString("constraint",field.Item4);writer.WriteEndObject();}writer.WriteEndArray();
            writer.WriteStartArray("materialSurfacePresets");foreach(string preset in new[]{"surface-default","surface-glow","surface-invalid"})writer.WriteStringValue(preset);writer.WriteEndArray();
            writer.WriteStartArray("materialSurfaceInputs");
            foreach(var input in new[]{("sampled","input","Float4","LinearColor","base color texture"),("factor","uniform","Float4","LinearColor","ForwardMaterial.BaseColorLinear"),("uv","input","Float2","None","mesh UV"),("metallic","uniform","Float","None","ForwardMaterial.Metallic"),("roughness","uniform","Float","None","ForwardMaterial.Roughness"),("worldNormal","input","Float3","WorldNormal","normalized geometric normal"),("worldPosition","input","Float3","WorldPosition","interpolated world position")})
            {writer.WriteStartObject();writer.WriteString("name",input.Item1);writer.WriteString("kind",input.Item2);writer.WriteString("type",input.Item3);writer.WriteString("semantic",input.Item4);writer.WriteString("binding",input.Item5);writer.WriteEndObject();}writer.WriteEndArray();
            writer.WriteString("materialSurfaceScope","Opaque Fragment Surface shared by HDR Forward and declared Deferred G-buffer. Surface v2/schema4 and Bound Surface v3/schema5 retain their legacy contracts. Resource Surface v4 adds typed derivative-TBN normal maps, explicit Directional/Point/Spot resources and HDR Cube IBL through composable LightingRadiance (schema7/8). Up to four combined Texture2D/Cube slots and owned current DPV3. General Buffer/Image, authored vertex tangents/MikkTSpace, transparency and BSDF closures remain unsupported. A named Directional Shadow owns one map or 1..4 Cascade maps with explicit View/split/blend, IR15 and dedicated ABI; Point/Spot shadows remain unsupported.");
            writer.WriteString("coordinateViewScope","Explicit schema9 camera operations are available to Color/numerical Compute; schema7 ColorPlan owns those declarations and products. Runtime VP/depth extent/orthographic flag come from the current owned Frame. Legacy pixel View inputs/24-float ABIs are preserved. Camera operations are unsupported for Material/Post.");
            writer.WriteStartArray("postPresets");foreach(string preset in new[]{"tone","warm","monochrome"})writer.WriteStringValue(preset);writer.WriteEndArray();writer.WriteString("postAbi",PostShaderPackage.Abi);writer.WriteString("colorAbi",ColorShaderAuthoring.BindingAbi);writer.WriteString("sampledColorAbi",ColorShaderAuthoring.SampledBindingAbi);writer.WriteString("cubeSampledAbiSuffix","-cube-v1");writer.WriteString("cubeSampleCapability",RenderCubeSampling.Capability);writer.WriteString("viewColorAbi",ColorShaderAuthoring.ViewBindingAbi);writer.WriteString("viewSampledColorAbi",ColorShaderAuthoring.ViewSampledBindingAbi);writer.WriteStartArray("viewInputs");foreach(var input in new[]{("worldPosition","Float3","WorldPosition","world units"),("viewDepth","Float","None","signed forward world units"),("cameraDistance","Float","None","Euclidean world units"),("surfaceValid","Bool","None","depth in [0,1), finite reconstruction")}){writer.WriteStartObject();writer.WriteString("name",input.Item1);writer.WriteString("type",input.Item2);writer.WriteString("semantic",input.Item3);writer.WriteString("meaning",input.Item4);writer.WriteEndObject();}writer.WriteEndArray();writer.WriteString("viewBackground","Depth=1: surfaceValid=false; derived numeric inputs=0. Single current View, Vulkan NDC depth 0..1, top-left UV.");writer.WriteNumber("sampleResourceLimit",8);writer.WriteNumber("sampleTextureLimit",14);writer.WriteNumber("colorPassLimit",16);writer.WriteNumber("extendedColorPassLimit",24);writer.WriteNumber("imageProducerLimit",8);writer.WriteString("imageProducerFormats","R32Float/Rg32Float/Rgba32Float; numerical None or LinearColor; same-frame 1-mip Compute/Color sampling");writer.WriteBoolean("transientMemoryAliasing",false);writer.WriteNumber("colorHistoryLimit",4);writer.WriteNumber("portableColorPlanLimitBytes",DevelopmentPipelinePackage.MaximumBytes);writer.WriteBoolean("consoleColorHistory",true);writer.WriteBoolean("historySnapshotPixels",false);writer.WriteString("colorPlanScope","Render-extent color DAG with named HDR Cube/Texture2D/ColorBuffer/Depth and numerical Float4/None StorageBuffer sampling, explicit UV/LOD/mips/filter/address, numeric Uniforms and a single current View. Single queue; previous-frame color cache with explicit StoreHistory/Reset/Inspect. Plan schema5 owns independent-extent numerical Compute/Copy buffers; schema6 adds explicit Normal/Roughness sampling from the declared geometry Surface guide image alongside color/History declarations in DPV2/DPV3. Each new Renderer starts History cold from initial RGBA. GPU History pixel checkpoints, arbitrary Image layouts/atomic access, Material storageBuffer binding, multi-view history and general deformer/transparent Motion remain unsupported. Schema8 adds numeric History and rigid Motion sampling with an explicit depth-checked/neighborhood-clamped TAA resolve; saved temporal state starts cold. Schema10 adds authored Deferred HDR and owned same-G-buffer Depth/Normal/Roughness/exact ID/rigid Motion guides in DPV5; Console Deferred diagnostics copy retained G-buffer depth/IDs; legacy shadow is clear-one. Owned DPV5 uses the shared candidate/Reload route. Schema11 adds explicit Image producers, buffer retention and opt-in Extended resources. New Color-only closures use lossless DPV6 within 512KiB physical / 8MiB expanded limits; GPU images are recreated cold. Schema16 owns immutable CUB1 samples for generic Color/Compute with an explicit -cube-v1 ABI, within existing save and asset budgets. Schema17 opts retained Compute into exact-input reuse; schema18 owns named paired outputs and retains schema17 reuse metadata. Schema22 saves explicit History Clock; schema23 saves borrowed named G-buffer attachments and fixed WorldGrid correspondence. Layout3 adds optional RG32 SurfaceUV; successful Fence/guard commits previous vertices and Camera. Existing limits remain unchanged.");writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(memory.ToArray());
    }
}
internal sealed record ShaderCommandResult(string Status,string Command,string? OutputDirectory,string? PackagePath,string? IrSha256,string? CacheKey,string? Failure,ShaderDiagnostic[] Diagnostics,ShaderInspection? Inspection=null)
{public RenderingAuthoringDiagnostic[] AuthoringDiagnostics {get;init;}=[];}
internal sealed record ShaderInspection(string Source,string EntryPoint,string Stage,string OutputSemantic,int NodeCount,int OutputNodeId,ShaderParameter[] Parameters,ShaderNodeInspection[] Nodes,int OmittedNodes)
{public ShaderResourceBinding[] Resources {get;init;}=[];[JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]public ShaderSurfaceOutputs? SurfaceOutputs {get;init;}}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=false,UseStringEnumConverter=true)]
[JsonSerializable(typeof(ShaderCommandResult))]
internal sealed partial class ShaderCommandJson:JsonSerializerContext;

