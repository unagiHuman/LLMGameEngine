using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Engine.Core.Jobs;

namespace Samples.PhysicsController;

internal sealed record DevelopmentExit(string Status,int ProcessId,string Runtime,string BuildHash,string? Failure,
    ForwardNativeResources? Resources,PhysicsControllerCaptureObservation[]? Captures);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(DevelopmentExit))]
internal partial class DevelopmentReportJson:JsonSerializerContext;
internal static class DevelopmentProgram
{
    internal static PhysicsControllerProfile ParseProfile(string value)=>value switch
    { "dynamic16"=>PhysicsControllerProfile.Dynamic16,"joint18"=>PhysicsControllerProfile.Joint18,"yaw17"=>PhysicsControllerProfile.Yaw17,"locomotion23"=>PhysicsControllerProfile.Locomotion23,"integrated24"=>PhysicsControllerProfile.Integrated24,"route25"=>PhysicsControllerProfile.Route25,"coupled26"=>PhysicsControllerProfile.Coupled26,"joint28"=>PhysicsControllerProfile.Joint28,"material27"=>PhysicsControllerProfile.Material27,_=>throw new DevelopmentException("CONTROLLER_GAME_PROFILE") };
    internal static bool ParseMode(string value)=>value switch
    { "true"=>true,"false"=>false,_=>throw new DevelopmentException("CONTROLLER_GAME_MODE") };
    internal static int Run(string[] args)
    {
        string? output=null,shaders=null,snapshot=null; bool cpu=false,ragdoll=false,mixed=false,converged=false,coupled=false; bool? stabilized=null,sceneEditing=null; string mode="exact"; PhysicsControllerProfile? profile=null; var logLevel=DevelopmentLogLevel.Test; ControllerReplayHistory? history=null;
        for(int i=0;i<args.Length;i++) switch(args[i])
        {
            case "--development-runner":break; case "--output":output=args[++i];break; case "--shaders":shaders=args[++i];break;
            case "--snapshot":snapshot=args[++i];break; case "--restore-mode":mode=args[++i];break; case "--cpu":cpu=true;break;
            case "--game-profile":string requestedProfile=args[++i];if(requestedProfile is "ragdoll" or "ragdoll-mixed" or "ragdoll-mixed-converged" or "ragdoll-mixed-coupled"){ragdoll=true;mixed=requestedProfile!="ragdoll";coupled=requestedProfile=="ragdoll-mixed-coupled";converged=coupled||requestedProfile=="ragdoll-mixed-converged";}else profile=ParseProfile(requestedProfile);break; case "--stabilized":stabilized=ParseMode(args[++i]);break;
            case "--log-level":logLevel=DevelopmentLogging.Parse(args[++i]);break;
            case "--history":history=PhysicsControllerHistory.Parse(args[++i]);break;
            case "--scene-editing":sceneEditing=ParseMode(args[++i]);break;
            default:throw new ArgumentException("Unknown development option "+args[i]);
        }
        if(output is null || mode is not("exact" or "code-change") || !cpu && shaders is null) throw new ArgumentException("Use --development-runner --output <new> [--game-profile dynamic16|joint18|yaw17|locomotion23|integrated24|route25|coupled26|material27|joint28|ragdoll|ragdoll-mixed|ragdoll-mixed-converged|ragdoll-mixed-coupled] [--stabilized true|false (Dynamic16/Joint18)] [--scene-editing true|false (Locomotion23/Integrated24/Route25/Coupled26/Material27/Joint28 require true)] [--log-level play|test|detailed] [--history 1s|5s|10s|full] --shaders <directory> (or --cpu). Omitted profile defaults to Dynamic16 or inherits the snapshot profile.");
        if(ragdoll&&(profile is not null||stabilized is not null||sceneEditing is not null||history is not null))throw new DevelopmentException("RAGDOLL_GAME_LAUNCH_OPTIONS");
        if(sceneEditing==true&&profile==PhysicsControllerProfile.Yaw17)throw new DevelopmentException("CONTROLLER_GAME_YAW_SCENE_EDIT_UNSUPPORTED");
        if(profile==PhysicsControllerProfile.Locomotion23&&stabilized==true)throw new DevelopmentException("CONTROLLER_GAME_LOCOMOTION_STABILIZATION_UNSUPPORTED");
        if(profile==PhysicsControllerProfile.Locomotion23&&sceneEditing==false)throw new DevelopmentException("CONTROLLER_GAME_LOCOMOTION_SCENE_EDIT_REQUIRED");
        if(profile==PhysicsControllerProfile.Integrated24&&stabilized==true)throw new DevelopmentException("CONTROLLER_GAME_INTEGRATED_STABILIZATION_UNSUPPORTED");
        if(profile==PhysicsControllerProfile.Integrated24&&sceneEditing==false)throw new DevelopmentException("CONTROLLER_GAME_INTEGRATED_SCENE_EDIT_REQUIRED");
        if(profile==PhysicsControllerProfile.Route25&&stabilized==true)throw new DevelopmentException("CONTROLLER_GAME_ROUTE_STABILIZATION_UNSUPPORTED");
        if(profile==PhysicsControllerProfile.Route25&&sceneEditing==false)throw new DevelopmentException("CONTROLLER_GAME_ROUTE_SCENE_EDIT_REQUIRED");
        if(profile==PhysicsControllerProfile.Coupled26&&stabilized==true)throw new DevelopmentException("CONTROLLER_GAME_COUPLED_STABILIZATION_UNSUPPORTED");
        if(profile==PhysicsControllerProfile.Coupled26&&sceneEditing==false)throw new DevelopmentException("CONTROLLER_GAME_COUPLED_SCENE_EDIT_REQUIRED");
        if(profile==PhysicsControllerProfile.Joint28&&stabilized==true)throw new DevelopmentException("CONTROLLER_GAME_JOINT_TYPES_STABILIZATION_UNSUPPORTED");
        if(profile==PhysicsControllerProfile.Joint28&&sceneEditing==false)throw new DevelopmentException("CONTROLLER_GAME_JOINT_TYPES_SCENE_EDIT_REQUIRED");
        if(profile==PhysicsControllerProfile.Material27&&stabilized==true)throw new DevelopmentException("CONTROLLER_GAME_MATERIAL_STABILIZATION_UNSUPPORTED");
        if(profile==PhysicsControllerProfile.Material27&&sceneEditing==false)throw new DevelopmentException("CONTROLLER_GAME_MATERIAL_SCENE_EDIT_REQUIRED");
        output=Path.GetFullPath(output); if(Path.Exists(output)) throw new ArgumentException("Output must be new."); Directory.CreateDirectory(output);
        PhysicsControllerCapture? capture=null; IDevelopmentCode? code=null; JobScheduler? jobs=null; string? failure=null; string runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
        string build=DevelopmentFormat.Hash(string.Join('\n',Directory.GetFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal).Select(p=>Path.GetFileName(p)+":"+DevelopmentFormat.Hash(File.ReadAllBytes(p)))));
        try
        {
            string source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Content","PhysicsControllerLogic.cs"),DevelopmentFormat.Utf8);
            if(DevelopmentFormat.Hash(source)!=DevelopmentCompiledIdentity.LogicSha256) throw new DevelopmentException("CONTROLLER_GAME_COMPILED_LOGIC_IDENTITY");
            byte[]? saved=snapshot is null?null:File.ReadAllBytes(snapshot);
            IDevelopmentGame factory;
            if(saved is not null)
            {
                _=DevelopmentOwner.ControlOf(saved);
                int metadataLength=BinaryPrimitives.ReadInt32LittleEndian(saved.AsSpan(12)), gameLength=BinaryPrimitives.ReadInt32LittleEndian(saved.AsSpan(16));
                string savedProfile=DevelopmentOwner.ControlOf(saved).Profile;bool savedRagdoll=savedProfile is "physics-ragdoll-v1" or "physics-ragdoll-mixed-v1" or "physics-ragdoll-mixed-converged-v1" or "physics-ragdoll-mixed-coupled-v1";
                if(ragdoll&&!savedRagdoll)throw new DevelopmentException("RAGDOLL_GAME_LAUNCH_PROFILE");
                if(ragdoll&&(mixed!=(savedProfile!="physics-ragdoll-v1")||converged!=(savedProfile is "physics-ragdoll-mixed-converged-v1" or "physics-ragdoll-mixed-coupled-v1")||coupled!=(savedProfile=="physics-ragdoll-mixed-coupled-v1")))throw new DevelopmentException("RAGDOLL_GAME_LAUNCH_PROFILE");
                if(savedRagdoll)
                {
                    if(profile is not null||stabilized is not null||sceneEditing is not null||history is not null)throw new DevelopmentException("RAGDOLL_GAME_LAUNCH_OPTIONS");
                    factory=RagdollGame.FromSave(saved.AsSpan(24+metadataLength,gameLength));
                }
                else
                {
                var controller=PhysicsControllerGame.FromSave(saved.AsSpan(24+metadataLength,gameLength));factory=controller;
                if(profile is not null&&controller.ControllerProfile!=profile || stabilized is not null&&controller.Stabilized!=stabilized) throw new DevelopmentException("CONTROLLER_GAME_LAUNCH_PROFILE");
                if(history is not null&&controller.History!=history)throw new DevelopmentException("CONTROLLER_GAME_LAUNCH_HISTORY");
                if(sceneEditing is not null&&controller.SceneEditing!=sceneEditing)throw new DevelopmentException("CONTROLLER_GAME_LAUNCH_SCENE_EDITING");
                }
            }
            else factory=ragdoll?new RagdollGame(mixed,converged,coupled):new PhysicsControllerGame(profile??PhysicsControllerProfile.Dynamic16,stabilized??false,history??ControllerReplayHistory.Recent1Second,sceneEditing??false);
            if(factory is RagdollGame {Mixed:true} mixedGame){jobs=new JobScheduler(4);mixedGame.UseJobs(jobs);}
#if NATIVE_AOT_PHYSICS_DEVELOPMENT
            if(saved is not null && mode=="exact" && DevelopmentOwner.SourceOf(saved)!=source) throw new DevelopmentException("CONTROLLER_GAME_NATIVE_RESTORE_CODE");
            code=new DevelopmentNativeCode(source);
#else
            if(saved is not null && mode=="exact") source=DevelopmentOwner.SourceOf(saved); code=new DevelopmentCoreCode(source,output);
#endif
            var owner=saved is null?new DevelopmentOwner(factory,source):DevelopmentOwner.Load(saved,factory,code.Step,mode=="exact");
            if(saved is not null && mode=="code-change") owner=owner.PrepareCode(source);
            DevelopmentRunner runner;
            if(!cpu) { capture=new(ShaderPaths(shaders!),build); runner=new(owner,code,capture,output,build,runtime,logLevel:logLevel); }
            else runner=new(owner,code,(_,_,_)=>[],output,build,runtime,logLevel:logLevel);
            runner.Run(Console.OpenStandardInput(),Console.OpenStandardOutput());
        }
        catch(Exception e) { failure=e.ToString(); Console.Error.WriteLine(failure); }
        finally
        {
            try { capture?.Dispose(); } catch(Exception e) { failure??=e.ToString(); Console.Error.WriteLine(e); }
            try { code?.Dispose(); } catch(Exception e) { failure??=e.ToString(); Console.Error.WriteLine(e); }
            try { jobs?.Dispose(); } catch(Exception e) { failure??=e.ToString(); Console.Error.WriteLine(e); }
            File.WriteAllBytes(Path.Combine(output,"exit.json"),JsonSerializer.SerializeToUtf8Bytes(new DevelopmentExit(failure is null?"passed":"failed",Environment.ProcessId,runtime,build,failure,capture?.Resources(),capture?.Observations),DevelopmentReportJson.Default.DevelopmentExit));
        }
        return failure is null?0:1;
    }
    internal static ForwardShaderPaths ShaderPaths(string directory)=>new(Path.Combine(directory,"forward.vert.spv"),Path.Combine(directory,"forward.frag.spv"),Path.Combine(directory,"shadow.vert.spv"),Path.Combine(directory,"ui.vert.spv"),Path.Combine(directory,"ui.frag.spv"),Path.Combine(directory,"forward.frag.spv.reflection.json"));
}
