using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class DevelopmentPipelineCommands
{
    internal static int Run(string[] args)
    {
        if(args.Length>0&&args[0]=="archive")return Program.PipelineArchiveRun(args[1..]);
        if(args.Length>0&&args[0]=="inspect-deferred")return InspectDeferredPipeline(args);
        if(args.Length>0&&args[0]=="target")return RunTarget(args[1..]);
        if(args.Length==0||args[0] is not("build" or "verify" or "inspect"))return 2;bool gpu=false;
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=1;i<args.Length;i++){if(args[i]=="--gpu"){if(gpu)return 2;gpu=true;continue;}if(i+1>=args.Length||args[i] is not("--material" or "--post" or "--color-plan" or "--effects" or "--shader-directory" or "--width" or "--height" or "--exposure" or "--bloom" or "--fxaa" or "--settings" or "--output" or "--payload" or "--material-library" or "--material-program" or "--node" or "--target-profile" or "--target-profile-json" or "--capabilities")||!options.TryAdd(args[i],args[++i]))return 2;}
        if(args[0]=="build"&&(!new[]{"--material","--effects","--shader-directory","--output"}.All(options.ContainsKey)||gpu||options.ContainsKey("--payload")))return 2;
        if(args[0]=="verify"&&(options.Count!=2||!options.ContainsKey("--payload")||!options.ContainsKey("--output")))return 2;
        if(options.ContainsKey("--settings")&&new[]{"--width","--height","--exposure","--bloom","--fxaa"}.Any(options.ContainsKey))return 2;
        if(options.ContainsKey("--color-plan")&&options.ContainsKey("--post"))return 2;
        if(options.ContainsKey("--target-profile")&&options.ContainsKey("--target-profile-json")||options.ContainsKey("--capabilities")&&!options.ContainsKey("--target-profile-json")||options.ContainsKey("--target-profile-json")&&!options.ContainsKey("--capabilities"))return 2;
        if(args[0]=="inspect")return InspectOwnedPrograms(options);
        string? output=null;
        try
        {
            if(args[0]=="verify")
            {
                var info=new FileInfo(options["--payload"]);if(!info.Exists||info.Length is <=0 or >DevelopmentPipelinePackage.MaximumBytes)throw new RenderContractException("DEV_PIPELINE_SIZE");byte[] payload=File.ReadAllBytes(info.FullName);var package=DevelopmentPipelinePackage.Load(payload);
                output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))throw new RenderContractException("SHADER_OUTPUT_EXISTS");Directory.CreateDirectory(output);
                int checks=package.MaterialPrograms is not null?DevelopmentMaterialProgramPackageChecks.Verify(payload):DevelopmentPipelinePackageChecks.Verify(payload)+(package.ColorPipeline is null?0:DevelopmentColorPipelinePackageChecks.Verify(payload));
                int gpuChecks=gpu?(package.MaterialPrograms is not null?DevelopmentMaterialProgramPackageChecks.VerifyGpu(payload):package.ColorPipeline is null?DevelopmentPipelinePackageChecks.VerifyGpu(payload):DevelopmentColorPipelinePackageChecks.VerifyGpu(payload)):0;
                var report=new DevelopmentPipelineVerification("passed",Environment.ProcessId,System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",checks,gpuChecks,gpu?"passed":"unverified",package.PayloadSha256,package.MaterialCacheKey,package.PostCacheKey,package.Settings){PayloadVersion=package.PayloadVersion,ColorPassCount=package.ColorPipeline?.Inspect().Length??0};
                string json=JsonSerializer.Serialize(report,DevelopmentPipelineCommandJson.Default.DevelopmentPipelineVerification);File.WriteAllText(Path.Combine(output,"report.json"),json+"\n");Console.WriteLine(json);return 0;
            }
            int Number(string name,int fallback)=>options.TryGetValue(name,out var raw)&&int.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out var value)?value:options.ContainsKey(name)?throw new RenderContractException("DEVELOPMENT_PIPELINE_ARGUMENT"):fallback;
            bool Flag(string name)=>options.GetValueOrDefault(name,"false") switch{"true"=>true,"false"=>false,_=>throw new RenderContractException("DEVELOPMENT_PIPELINE_ARGUMENT")};
            float exposure=options.TryGetValue("--exposure",out var exp)?float.Parse(exp,CultureInfo.InvariantCulture):1;
            int w=Number("--width",256),h=Number("--height",256);var settings=new RenderPipelineSettings(w,h,w,h,Bloom:Flag("--bloom"),Exposure:exposure,Fxaa:Flag("--fxaa"));
            if(options.TryGetValue("--settings",out var settingsPath))
            {
                var info=new FileInfo(settingsPath);if(!info.Exists||info.Length is <=0 or >4096)throw new RenderContractException("DEV_PIPELINE_SETTINGS_SIZE");byte[] configuration=File.ReadAllBytes(info.FullName);
                using var document=JsonDocument.Parse(configuration);if(document.RootElement.ValueKind!=JsonValueKind.Object||document.RootElement.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=document.RootElement.EnumerateObject().Count())throw new RenderContractException("DEV_PIPELINE_SETTINGS_SCHEMA");
                settings=JsonSerializer.Deserialize(configuration,DevelopmentPipelineCommandJson.Default.RenderPipelineSettings)??throw new RenderContractException("DEV_PIPELINE_SETTINGS_SCHEMA");w=settings.RenderWidth;h=settings.RenderHeight;exposure=settings.Exposure;
            }
            string shaders=Path.GetFullPath(options["--shader-directory"]);
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"forward.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var colorPlan=options.TryGetValue("--color-plan",out var color)?ColorPipelineJson.Load(color):null;
            var material=MaterialShaderPackage.Load(options["--material"]);
            if(options.TryGetValue("--target-profile",out var targetProfile))
            {
                if(colorPlan?.Composition is null)throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
                var profile=targetProfile switch{"windows-standard"=>RenderTargetProfile.WindowsStandard,"windows-light"=>RenderTargetProfile.WindowsLight,_=>throw new RenderContractException("TARGET_PROFILE_UNSUPPORTED")};
                using var device=new ForwardRenderer(paths with{MaterialPackage=material},settings,new(options["--effects"]));colorPlan=RenderTargetCompositionBuilder.Recompile(colorPlan,profile,device.Capabilities);
            }
            if(options.TryGetValue("--target-profile-json",out var profilePath))
            {
                if(colorPlan?.Composition is null)throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
                colorPlan=RenderTargetCompositionBuilder.Recompile(colorPlan,RenderTargetProfileJson.Load(profilePath),RenderTargetCompositionJson.LoadCapabilities(options["--capabilities"]));
            }
            byte[] bytes=DevelopmentPipelinePackage.Create(material,options.TryGetValue("--post",out var post)?PostShaderPackage.Load(post):null,settings,paths,options["--effects"],colorPlan,options.TryGetValue("--material-library",out var library)?MaterialProgramLibraryJson.Load(library):null);
            _=DevelopmentPipelinePackage.Load(bytes);output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))throw new RenderContractException("SHADER_OUTPUT_EXISTS");Directory.CreateDirectory(output);
            string path=Path.Combine(output,options.ContainsKey("--material-library")?"pipeline.dpv3":colorPlan is null?"pipeline.dpv1":"pipeline.dpv2");File.WriteAllBytes(path,bytes);
            Write(new("passed",path,PostShaderPackage.Hash(bytes),bytes.Length,w,h,exposure,null));return 0;
        }
        catch(Exception error)when(error is RenderContractException or ShaderBuildException or IOException or InvalidDataException or JsonException or FormatException or OverflowException)
        {Write(new("failed",null,null,0,0,0,0,error is RenderContractException contract?contract.Code:error.GetType().Name));return 1;}
    }
    // Compiler-only target commands never instantiate a renderer or probe a native device.
    private static int RunTarget(string[] args)
    {
        if(args.Length==1&&args[0]=="catalog")
        {Console.WriteLine(RenderTargetCatalog.Write());return 0;}
        if(args.Length>0&&args[0]=="composition-inspect")
        {
            var fields=new Dictionary<string,string>(StringComparer.Ordinal);
            for(int i=1;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--payload" or "--color-plan" or "--input-budget" or "--mode" or "--kind" or "--id")||!fields.TryAdd(args[i],args[++i]))return 2;
            if(fields.ContainsKey("--payload")==fields.ContainsKey("--color-plan")||!fields.TryGetValue("--mode",out var mode)||mode is not("full" or "summary" or "detail")||
                (mode=="detail" ? !fields.ContainsKey("--kind")||!fields.ContainsKey("--id") : fields.ContainsKey("--kind")||fields.ContainsKey("--id"))||
                fields.ContainsKey("--input-budget")&&!fields.ContainsKey("--payload"))return 2;
            try
            {
                ColorPipelinePlan? plan;
                if(fields.TryGetValue("--color-plan",out var path))plan=ColorPipelineJson.Load(path);
                else
                {
                    PipelineArchiveBudget? budget=null;
                    if(fields.TryGetValue("--input-budget",out var raw))
                    {if(!long.TryParse(raw,NumberStyles.None,CultureInfo.InvariantCulture,out var bytes))throw new RenderContractException("DEV_PIPELINE_BUDGET_POLICY");budget=PipelineArchiveBudget.FromInputBytes(bytes);}
                    plan=DevelopmentPipelinePackage.ReadFile(fields["--payload"],budget).ColorPipeline;
                }
                var composition=plan?.Composition??throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
                Console.WriteLine(mode switch {"full"=>RenderTargetCompositionJson.Write(composition),"summary"=>RenderTargetCompositionJson.WriteSummary(composition),_=>RenderTargetCompositionJson.WriteDetail(composition,fields["--kind"],fields["--id"])});return 0;
            }
            catch(Exception error)when(error is RenderContractException or IOException or InvalidDataException or JsonException or OverflowException)
            {Console.Error.WriteLine(error.Message);return 1;}
        }
        if(args.Length==0||args[0] is not("compile" or "inspect"))return 2;
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=1;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--payload" or "--target-profile-json" or "--capabilities" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        if(args[0]=="compile"&&(options.Count!=4||!new[]{"--payload","--target-profile-json","--capabilities","--output"}.All(options.ContainsKey)))return 2;
        if(args[0]=="inspect"&&(!options.ContainsKey("--target-profile-json")||options.Keys.Any(k=>k is not("--target-profile-json" or "--capabilities"))))return 2;
        try
        {
            var profile=RenderTargetProfileJson.Load(options["--target-profile-json"]);var route=RenderTargetCatalog.Get(profile.Target);
            RenderDeviceCapabilities? capabilities=options.TryGetValue("--capabilities",out var capabilityPath)?RenderTargetCompositionJson.LoadCapabilities(capabilityPath):null;
            if(args[0]=="inspect")
            {
                string? diagnostic=null;if(capabilities is not null)try{RenderTargetCatalog.ValidateCompilation(profile,capabilities);}catch(RenderContractException error){diagnostic=error.Code;}
                using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
                {
                    w.WriteStartObject();w.WriteString("status","passed");w.WriteString("scope","authored-profile-and-supplied-capability-inspection; no-device-query-or-runtime-execution");w.WritePropertyName("profile");w.WriteRawValue(RenderTargetProfileJson.Write(profile));
                    w.WriteBoolean("compilerImplemented",route.CompilerImplemented);w.WriteBoolean("runtimeImplemented",route.RuntimeImplemented);w.WriteString("integrationRoute",route.IntegrationRoute);w.WriteString("verificationStatus",route.VerificationStatus);
                    if(capabilities is not null){w.WritePropertyName("suppliedCapabilities");w.WriteRawValue(RenderTargetCompositionJson.WriteCapabilities(capabilities));w.WriteBoolean("compileCompatible",diagnostic is null);w.WriteString("compileDiagnostic",diagnostic);}w.WriteEndObject();
                }
                Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));return 0;
            }
            var file=new FileInfo(options["--payload"]);if(!file.Exists||file.Length is <=0 or >DevelopmentPipelinePackage.MaximumBytes)throw new RenderContractException("DEV_PIPELINE_SIZE");
            var package=DevelopmentPipelinePackage.Load(File.ReadAllBytes(file.FullName));if(package.ColorPipeline?.Composition is null)throw new RenderContractException("TARGET_DECLARATION_REQUIRED");
            // Public owned export carries Cook products and textures forward; no synthetic source path fallback.
            byte[] payload=package.RecompileTarget(profile,capabilities!);var compiled=DevelopmentPipelinePackage.Load(payload);var declaration=compiled.ColorPipeline!.Composition!;
            string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))throw new RenderContractException("SHADER_OUTPUT_EXISTS");Directory.CreateDirectory(output);
            string payloadPath=Path.Combine(output,compiled.PayloadVersion==3?"pipeline.dpv3":"pipeline.dpv2");File.WriteAllBytes(payloadPath,payload);
            File.WriteAllText(Path.Combine(output,"profile.json"),RenderTargetProfileJson.Write(profile)+"\n",new UTF8Encoding(false));File.WriteAllText(Path.Combine(output,"capabilities.json"),RenderTargetCompositionJson.WriteCapabilities(capabilities!)+"\n",new UTF8Encoding(false));File.WriteAllText(Path.Combine(output,"composition.json"),RenderTargetCompositionJson.Write(declaration)+"\n",new UTF8Encoding(false));
            using var report=new MemoryStream();using(var w=new Utf8JsonWriter(report))
            {
                w.WriteStartObject();w.WriteString("status","passed");w.WriteString("command","target-compile");w.WriteString("scope","offline-recompile-of-owned-plan; supplied-facts-are-not-a-live-device-query; no-runtime-or-platform-certification");
                w.WriteBoolean("deviceQueried",false);w.WriteString("gpuStatus","unverified");w.WriteString("inputPayloadSha256",package.PayloadSha256);w.WriteString("payloadPath",payloadPath);w.WriteString("payloadSha256",compiled.PayloadSha256);w.WriteNumber("payloadVersion",compiled.PayloadVersion);w.WriteNumber("bytes",payload.Length);
                w.WriteString("target",profile.Target);w.WriteString("backend",profile.Backend);w.WriteString("profileId",profile.Id);w.WriteString("compositionIdentity",declaration.Identity);w.WriteBoolean("runtimeImplemented",route.RuntimeImplemented);w.WriteString("verificationStatus",route.VerificationStatus);w.WriteNumber("colorPassCount",compiled.ColorPipeline.Inspect().Length);w.WriteEndObject();
            }
            string json=Encoding.UTF8.GetString(report.ToArray());File.WriteAllText(Path.Combine(output,"report.json"),json+"\n",new UTF8Encoding(false));Console.WriteLine(json);return 0;
        }
        catch(Exception error)when(error is RenderContractException or ShaderBuildException or IOException or InvalidDataException or JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream)){w.WriteStartObject();w.WriteString("status","failed");w.WriteString("code",error is RenderContractException contract?contract.Code:error.GetType().Name);w.WriteEndObject();}Console.WriteLine(Encoding.UTF8.GetString(stream.ToArray()));return 1;
        }
    }
    private static void Write(DevelopmentPipelineCommandResult result)=>Console.WriteLine(JsonSerializer.Serialize(result,DevelopmentPipelineCommandJson.Default.DevelopmentPipelineCommandResult));
}
internal sealed record DevelopmentPipelineCommandResult(string Status,string? PayloadPath,string? Sha256,int Bytes,int Width,int Height,float Exposure,string? Failure);
internal sealed record DevelopmentPipelineVerification(string Status,int ProcessId,string Runtime,int Checks,int GpuChecks,string GpuStatus,string PayloadSha256,string MaterialCacheKey,string? PostCacheKey,RenderPipelineSettings Settings)
{public int PayloadVersion{get;init;}public int ColorPassCount{get;init;}}
[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[System.Text.Json.Serialization.JsonSerializable(typeof(DevelopmentPipelineCommandResult))]
[System.Text.Json.Serialization.JsonSerializable(typeof(DevelopmentPipelineVerification))]
[System.Text.Json.Serialization.JsonSerializable(typeof(RenderPipelineSettings))]
internal partial class DevelopmentPipelineCommandJson:System.Text.Json.Serialization.JsonSerializerContext;
