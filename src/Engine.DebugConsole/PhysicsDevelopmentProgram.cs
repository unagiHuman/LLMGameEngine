using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed record PhysicsConsoleCheck(string Name,bool Passed);
internal sealed record PhysicsConsoleReport(string Status,int ProcessId,string Runtime,int Controls,PhysicsConsoleCheck[] Checks,string? Failure);
internal sealed record PhysicsConsoleReady(int SchemaVersion,string Status,int ProcessId,int RunnerProcessId,string Runtime,string Output,long WindowHandle);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(PhysicsConsoleReport))]
[JsonSerializable(typeof(PhysicsConsoleReady))]
internal partial class PhysicsConsoleJson:JsonSerializerContext;
internal static partial class PhysicsDevelopmentProgram
{
    internal static int Run(string[] args)
    {
        try{return RunCore(args);}
        catch(Exception e)when(e is ArgumentException or DevelopmentException)
        {Console.Error.WriteLine(e.Message);return 1;}
    }
    private static int RunCore(string[] args)
    {
        string? root=null,project=null,output=null,shaders=null,program=null,snapshot=null,ready=null,legacySnapshot=null,gameProfile=null,measureLoad=null,history=null,profile=null;string runtime="CoreCLR";bool verify=false,verifyFixedLoop=false,verifyMixedTrial=false,largeSmoke=false;int? largeInitialCount=null,largeWorkers=null;string? largeRecipe=null;bool? stabilized=null,sceneEditing=null;int loadIterations=3,maximumCatchUpSteps=8;DevelopmentLogLevel? logLevel=null;
        for(int i=0;i<args.Length;i++)switch(args[i]){case "--physics-development":break;case "--root":root=args[++i];break;case "--project":project=args[++i];break;case "--profile":profile=args[++i];break;case "--game-profile":gameProfile=args[++i];break;case "--stabilized":stabilized=args[++i] switch{"true"=>true,"false"=>false,_=>throw new ArgumentException("Use --stabilized true|false.")};break;case "--scene-editing":sceneEditing=args[++i] switch{"true"=>true,"false"=>false,_=>throw new ArgumentException("Use --scene-editing true|false.")};break;case "--log-level":logLevel=DevelopmentLogging.Parse(args[++i]);break;case "--history":history=args[++i];break;case "--output":output=args[++i];break;case "--shaders":shaders=args[++i];break;case "--program":program=args[++i];break;case "--snapshot":snapshot=args[++i];break;case "--ready-file":ready=args[++i];break;case "--legacy-snapshot":legacySnapshot=args[++i];break;case "--runtime":runtime=args[++i];break;case "--verify":verify=true;break;case "--large-smoke":largeSmoke=true;break;case "--large-initial-count":largeInitialCount=int.Parse(args[++i],System.Globalization.CultureInfo.InvariantCulture);break;case "--large-recipe":largeRecipe=args[++i];break;case "--workers":largeWorkers=int.Parse(args[++i],System.Globalization.CultureInfo.InvariantCulture);break;case "--verify-fixed-loop":verifyFixedLoop=true;break;case "--verify-mixed-trial":verifyMixedTrial=true;break;case "--max-catch-up-steps":maximumCatchUpSteps=int.Parse(args[++i],System.Globalization.CultureInfo.InvariantCulture);break;case "--measure-controller-load":measureLoad=args[++i];break;case "--measure-controller-load-iterations":loadIterations=int.Parse(args[++i],System.Globalization.CultureInfo.InvariantCulture);break;default:throw new ArgumentException("Unknown Physics Console option.");}
        if(root is null||project is null||output is null||Directory.Exists(output)||runtime is not("CoreCLR" or "NativeAOT"))throw new ArgumentException("Physics Console requires --root --project --output <new>.");
        if(snapshot is not null)
        {
            if(new FileInfo(snapshot).Length>DevelopmentFormat.MaximumCheckpointBytes)throw new DevelopmentException("DEVELOPMENT_CHECKPOINT_LENGTH");
            string savedProfile=ConsoleProfile(DevelopmentOwner.ControlOf(File.ReadAllBytes(snapshot)).Profile);
            if(profile is not null&&profile!=savedProfile)throw new DevelopmentException("CONTROLLER_GAME_LAUNCH_PROFILE");
            profile??=savedProfile;
        }
        bool largeSdk=false;
        string largeManifest=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(project))!,"game-sdk-manifest.json");
        if(File.Exists(largeManifest))
        {
            using var json=JsonDocument.Parse(File.ReadAllBytes(largeManifest));var declared=json.RootElement;
            if(declared.TryGetProperty("schemaVersion",out var schema)&&schema.GetInt32()==10)
            {
                largeSdk=declared.GetProperty("templateId").GetString()=="physics-large-mutable-development-v1"
                    &&declared.GetProperty("serializer").GetString()=="DEVHOST1/LMUTGM01/RIGSES37"
                    &&declared.GetProperty("saveMigration").GetString()=="current-only-version1-strict-no-profile-or-layout-migration"
                    &&declared.GetProperty("factory").GetString()=="Generated."+declared.GetProperty("gameName").GetString()+".PhysicsLargeMutableGame";
                if(!largeSdk)throw new ArgumentException("Invalid SDK10 large Game factory contract.");
            }
        }
        if(profile is null)
        {
            string manifest=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(project))!,"game-sdk-manifest.json");
            bool controllerProject=Path.GetFullPath(project).Equals(Path.Combine(Path.GetFullPath(root),"src","Samples.PhysicsController","Samples.PhysicsController.csproj"),StringComparison.OrdinalIgnoreCase);
            if(File.Exists(manifest)){using var json=JsonDocument.Parse(File.ReadAllBytes(manifest));controllerProject|=json.RootElement.TryGetProperty("schemaVersion",out var schema)&&schema.GetInt32()==9&&json.RootElement.TryGetProperty("templateId",out var id)&&id.GetString()=="physics-controller-development-v1";}
            profile=largeSdk?gameProfile??"large1000":controllerProject?"dynamic16":"walk";
        }
        bool large=profile is "large1000" or "large4000";
        if(largeSdk&&!large||large&&File.Exists(largeManifest)&&!largeSdk)throw new ArgumentException("Large aliases require SDK10 or the actual Large Sample; old SDK7 is unchanged.");
        if(large){if(gameProfile is not null&&gameProfile!=profile)throw new ArgumentException("Large Console game profile must match its alias.");gameProfile=profile;}
        bool ragdoll=profile is "ragdoll" or "ragdoll-mixed" or "ragdoll-mixed-converged" or "ragdoll-mixed-coupled";
        bool production=profile is "dynamic16" or "joint18" or "yaw17" or "locomotion23" or "integrated24" or "route25" or "coupled26" or "material27" or "joint28";
        if(!production&&!ragdoll&&!large&&profile is not("walk" or "mutable" or "controller"))throw new ArgumentException("Unsupported Physics Console profile.");
        if(stabilized is not null&&!production||(profile is "yaw17" or "locomotion23" or "integrated24" or "route25" or "coupled26" or "material27" or "joint28")&&stabilized==true)throw new ArgumentException("Stabilization requires Dynamic16 or Joint18.");
        if(sceneEditing is not null&&!production||profile=="yaw17"&&sceneEditing==true||(profile is "locomotion23" or "integrated24" or "route25" or "coupled26" or "material27" or "joint28")&&sceneEditing==false)throw new ArgumentException("--scene-editing requires PHYCGM22/23/24/25/26/27/28; editable Yaw17 is unsupported and Locomotion23/Integrated24/Route25/Coupled26/Material27/Joint28 require true.");
        if(logLevel is not null&&!production&&!ragdoll&&!large)throw new ArgumentException("--log-level requires production Console.");
        if(history is not null&&(!production||history is not("1s" or "5s" or "10s" or "full")))throw new ArgumentException("--history requires PHYCGM21 production Console and exact 1s|5s|10s|full.");
        if(history is not null||sceneEditing is not null||profile is "locomotion23" or "integrated24" or "route25" or "coupled26" or "material27" or "joint28")
        {
            string manifest=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(project))!,"game-sdk-manifest.json");
            if(File.Exists(manifest))
            {
                using var json=JsonDocument.Parse(File.ReadAllBytes(manifest));
                if(history is not null&&json.RootElement.TryGetProperty("serializer",out var serializer)&&serializer.GetString()=="DEVHOST1/PHYCGM20")throw new ArgumentException("--history requires PHYCGM21; existing SDK9 PHYCGM20 does not support retention selection.");
                bool identity=json.RootElement.TryGetProperty("schemaVersion",out var schema)&&schema.GetInt32()==9&&json.RootElement.TryGetProperty("templateId",out var template)&&template.GetString()=="physics-controller-development-v1";
                string? codecs=json.RootElement.TryGetProperty("serializer",out var declared)?declared.GetString():null,migration=json.RootElement.TryGetProperty("saveMigration",out var declaredMigration)?declaredMigration.GetString():null;
                bool jointTypes=identity&&(codecs,migration)==("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28","version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-version27-material-version28-jointtypes-strict-no-profile-or-layout-migration");
                bool materials=jointTypes||identity&&(codecs,migration)==("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27","version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-version27-material-strict-no-profile-or-layout-migration");
                bool coupled=materials||identity&&(codecs,migration)==("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26","version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-strict-no-profile-or-layout-migration");
                bool route=coupled||identity&&(codecs,migration)==("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25","version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-strict-no-profile-or-layout-migration");
                bool integrated=route||identity&&(codecs,migration)==("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24","version21-fixed-version22-editable-version23-locomotion-version24-integrated-strict-no-profile-or-layout-migration");
                bool locomotion=integrated||identity&&(codecs,migration)==("DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23","version21-fixed-version22-editable-version23-locomotion-strict-no-profile-or-layout-migration");
                bool editable=locomotion||identity&&(codecs,migration)==("DEVHOST1/PHYCGM21+PHYCGM22","version21-fixed-version22-editable-strict-no-profile-or-layout-migration");
                if(sceneEditing is not null&&!editable)throw new ArgumentException("--scene-editing requires PHYCGM22/23-capable SDK9; this SDK does not support scene editing selection.");
                if(profile=="locomotion23"&&!locomotion)throw new ArgumentException("Locomotion23 requires PHYCGM23-capable SDK9 or Samples.PhysicsController.");
                if(profile=="integrated24"&&!integrated)throw new ArgumentException("Integrated24 requires PHYCGM24-capable SDK9 or Samples.PhysicsController.");
                if(profile=="route25"&&!route)throw new ArgumentException("Route25 requires PHYCGM25-capable SDK9 or Samples.PhysicsController.");
                if(profile=="material27"&&!materials)throw new ArgumentException("Material27 requires PHYCGM27-capable SDK9 or Samples.PhysicsController.");
                if(profile=="joint28"&&!jointTypes)throw new ArgumentException("Joint28 requires PHYCGM28-capable SDK9 or Samples.PhysicsController.");
                if(profile=="coupled26"&&!coupled)throw new ArgumentException("Coupled26 requires PHYCGM26-capable SDK9 or Samples.PhysicsController.");
            }
        }
        if(production||ragdoll||large)logLevel??=DevelopmentLogLevel.Test;
        if(legacySnapshot is not null&&(!verify||profile!="mutable"))throw new ArgumentException("--legacy-snapshot requires mutable Console verification.");
        if(measureLoad is not null&&(verify||profile!="controller"||snapshot is not null||loadIterations is <1 or >10)||measureLoad is null&&loadIterations!=3)throw new ArgumentException("--measure-controller-load requires controller without verify/startup snapshot; iterations 1..10.");
        if(gameProfile is not null&&!large&&(profile!="mutable"||gameProfile is not("bodies" or "joints" or "authoring")))throw new ArgumentException("--game-profile requires mutable bodies|joints|authoring.");
        if(largeSmoke){largeInitialCount??=4;largeRecipe??="Burst";if(runtime!="CoreCLR"||snapshot is not null||largeInitialCount!=4||largeRecipe!="Burst")throw new ArgumentException("--large-smoke requires a fresh CoreCLR Burst scene with initial count 4.");}
        if(maximumCatchUpSteps is <1 or >32||verifyFixedLoop&&(verify||measureLoad is not null))throw new ArgumentException("Use --max-catch-up-steps 1..32; --verify-fixed-loop is a separate focused check.");
        if(verifyMixedTrial&&(verify||verifyFixedLoop||measureLoad is not null||profile is not("ragdoll-mixed-converged" or "ragdoll-mixed-coupled")))throw new ArgumentException("--verify-mixed-trial requires the converged or coupled mixed profile and no other verification mode.");
        if((largeInitialCount is not null||largeRecipe is not null||largeWorkers is not null)&&!large||largeInitialCount is <1||largeInitialCount>(profile=="large1000"?1024:4000)||largeRecipe is not null&&largeRecipe is not("Burst" or "NaturalSleep")||largeWorkers is <1 or >32)throw new ArgumentException("Large options require a large alias, a legal initial count, Burst|NaturalSleep and workers 1..32.");
        if(largeSmoke&&(!large||verify||verifyFixedLoop||verifyMixedTrial||measureLoad is not null)||large&&verify)throw new ArgumentException("Use --large-smoke as the separate focused large Console check.");
        Directory.CreateDirectory(output);var checks=new List<PhysicsConsoleCheck>();string? failure=null;int controls=0;
        void Check(string name,bool passed){checks.Add(new(name,passed));if(!passed)throw new DevelopmentException(name);}
        try
        {
            using var controller=new PhysicsDevelopmentController(root,project,runtime,output,shaders,program,snapshot,production||ragdoll?profile:gameProfile,profile=="controller"||production||ragdoll,production?stabilized:null,logLevel,history,sceneEditing,largeInitialCount,largeRecipe,largeWorkers);
            if(large?controller.Client.Reply.Profile!="physics-large-mutable-"+(profile=="large1000"?"1000":"4000")+"-v1":ragdoll?controller.Client.Reply.Profile!="physics-"+profile+"-v1":production ? controller.Client.Reply.Profile!="physics-controller-"+profile+"-v1" : profile=="controller" ? controller.Client.Reply.Profile!="physics-mutable-controller-v1" : profile=="mutable" ? controller.Client.Reply.Profile is not("physics-mutable-ecs-v1" or "physics-mutable-ecs-joints-v2" or "physics-mutable-ecs-authoring-v3") : controller.Client.Reply.Profile!="physics-walk-ecs-v1")throw new DevelopmentException("DEVELOPMENT_CONSOLE_PROFILE");
            File.WriteAllText(Path.Combine(output,"phase.txt"),"controller-ready");
            using var window=new PhysicsDevelopmentWindow(controller,output,maximumCatchUpSteps);
            File.WriteAllText(Path.Combine(output,"phase.txt"),"window-ready");
            if(ready is not null){File.WriteAllText(ready+".pending",JsonSerializer.Serialize(new PhysicsConsoleReady(1,"started",Environment.ProcessId,controller.Client.Process.Id,runtime,output,(long)window.Handle),PhysicsConsoleJson.Default.PhysicsConsoleReady));File.Move(ready+".pending",ready,true);}
            if(largeSmoke)LargeMutableSmoke(controller,window,output,Check);
            else if(measureLoad is not null)MeasureControllerLoad(controller,window,output,measureLoad,loadIterations,Check);
            else if(verifyMixedTrial){MixedRagdollSmoke(controller,window,output,Check);window.Click(3);FixedLoopSmoke(controller,window,output,maximumCatchUpSteps,Check);bool coupled=profile=="ragdoll-mixed-coupled";Check(coupled?"mixed-trial-coupled-mode-kept":"mixed-trial-converged-mode-kept",controller.Client.Reply.Profile=="physics-"+profile+"-v1"&&RagdollField(controller.Client.Reply,coupled?"Mixed.coupledJointPosition64":"Mixed.convergedJointPosition64")=="true");}
            else if(verifyFixedLoop)FixedLoopSmoke(controller,window,output,maximumCatchUpSteps,Check);
            else if(verify){if(profile is "ragdoll-mixed" or "ragdoll-mixed-converged" or "ragdoll-mixed-coupled")MixedRagdollSmoke(controller,window,output,Check);else if(ragdoll)RagdollSmoke(controller,window,output,Check);else if(production)ProductionControllerSmoke(controller,window,output,stabilized??ProductionState(controller.Client.Reply).GetProperty("stabilized").GetBoolean(),Check);else if(profile=="controller")ControllerSmoke(controller,window,output,Check);else if(controller.Client.Reply.Profile=="physics-mutable-ecs-authoring-v3")AuthoringSmoke(controller,window,output,Check,legacySnapshot);else if(profile=="mutable")MutableSmoke(controller,window,output,Check,legacySnapshot);else Smoke(controller,window,output,Check);}else window.Run();
            File.WriteAllText(Path.Combine(output,"phase.txt"),"window-complete");controls=window.Actions;controller.Close();File.WriteAllText(Path.Combine(output,"phase.txt"),"controller-complete");
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(failure);}
        File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(new PhysicsConsoleReport(failure is null?"passed":"failed",Environment.ProcessId,runtime,controls,checks.ToArray(),failure),PhysicsConsoleJson.Default.PhysicsConsoleReport));return failure is null?0:1;
    }
    private static string ConsoleProfile(string savedProfile)=>savedProfile switch
    {
        "physics-controller-dynamic16-v1"=>"dynamic16","physics-controller-joint18-v1"=>"joint18","physics-controller-yaw17-v1"=>"yaw17","physics-controller-locomotion23-v1"=>"locomotion23","physics-controller-integrated24-v1"=>"integrated24","physics-controller-route25-v1"=>"route25","physics-controller-coupled26-v1"=>"coupled26","physics-controller-material27-v1"=>"material27","physics-controller-joint28-v1"=>"joint28",
        "physics-large-mutable-1000-v1"=>"large1000","physics-large-mutable-4000-v1"=>"large4000",
        "physics-ragdoll-v1"=>"ragdoll","physics-ragdoll-mixed-v1"=>"ragdoll-mixed","physics-ragdoll-mixed-converged-v1"=>"ragdoll-mixed-converged","physics-ragdoll-mixed-coupled-v1"=>"ragdoll-mixed-coupled","physics-mutable-controller-v1"=>"controller","physics-mutable-ecs-v1" or "physics-mutable-ecs-joints-v2" or "physics-mutable-ecs-authoring-v3"=>"mutable","physics-walk-ecs-v1"=>"walk",_=>throw new DevelopmentException("DEVELOPMENT_CONSOLE_PROFILE")
    };
    private static void Smoke(PhysicsDevelopmentController c,PhysicsDevelopmentWindow w,string output,Action<string,bool> check)
    {
        var first=c.Client.Current.State.ToArray();check("ready-six-entity-inspector",c.Client.Reply.Entities.Length==6);w.Click(3);w.Click(4);w.Click(17);w.NextSpawn("53000000-0000-4000-8000-000000000003");w.Click(13);w.Click(5);var pending=c.Client.Current.State.ToArray();check("pending-full-checkpoint-changed",!pending.AsSpan().SequenceEqual(first));
        w.Click(1);check("flush-spawn-and-score",c.Client.Reply.Entities.Length==7&&c.Client.Reply.Tick==1);w.Click(6);check("load-pending-exact",c.Client.Current.State.AsSpan().SequenceEqual(pending));w.Click(1);w.Click(7);check("replay-current-branch-exact",c.Client.Reply.Tick==1);
        string id="53000000-0000-4000-8000-000000000001";c.Client.Send("spawn",[id,"test"]);c.Client.Send("step");w.SelectField(id,"WalkLabel.name","updated");w.Click(12);w.SelectField(id,"WalkLabel.enabled","false");w.Click(12);w.Click(17);w.Click(1);check("two-pending-field-edits-both-applied",c.Client.Reply.Entities.Single(e=>e.Id==id).Fields.Single(f=>f.Name=="WalkLabel.name").Value=="updated"&&c.Client.Reply.Entities.Single(e=>e.Id==id).Fields.Single(f=>f.Name=="WalkLabel.enabled").Value=="false");
        w.SelectField(id,"WalkLabel.name","updated");w.Click(16);w.Click(1);check("remove-component-control",c.Client.Reply.Entities.Single(e=>e.Id==id).Fields.All(f=>f.Name!="WalkLabel.name"));w.Click(15);w.Click(1);check("add-component-control",c.Client.Reply.Entities.Single(e=>e.Id==id).Fields.Any(f=>f.Name=="WalkLabel.name"));w.SelectField(id,"WalkLabel.name","pickup");w.Click(14);w.Click(1);check("destroy-nonphysics-control",c.Client.Reply.Entities.All(e=>e.Id!=id));
        var before=c.Client.Current.State.ToArray();var rejection=c.Client.Send("destroy",[c.Client.Reply.Entities.First(e=>e.Fields.Any(f=>!f.Writable)).Id]);check("pinned-physics-rejection-retains-full-state",rejection.Status=="rejected"&&before.AsSpan().SequenceEqual(c.Client.Current.State));
        w.Click(19);w.Click(4);c.Client.Send("spawn",["53000000-0000-4000-8000-000000000002","pending-restart"]);w.Click(9);check("separate-pid-pending-restart",c.Client.Reply.Status=="ready");
        string source=DevelopmentOwner.SourceOf(c.Client.Current.State);string changed=source.Replace("stateRaw + deltaRaw","stateRaw + deltaRaw * 2",StringComparison.Ordinal);int pid=c.Client.Process.Id;string mvid=c.Client.Reply.ModuleVersionId;long oldScore=Score(c.Client.Reply);var oldGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State);
        // Build pauses before switching. Give Method the same recorded pause/code-change inputs.
        w.SetSource(changed);if(c.Client.Reply.MethodSupported){c.Client.Send("pause");w.Click(11);}else w.Click(18);
        check("reload-game-state-preserved",oldGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State)));
        check("reload-process-semantics",c.Client.Reply.MethodSupported?c.Client.Process.Id==pid&&c.Client.Reply.ModuleVersionId==mvid:c.Client.Process.Id!=pid);
        w.Click(1);check("actual-new-code-score",Score(c.Client.Reply)==oldScore+2);w.Click(7);check("new-branch-replay",Score(c.Client.Reply)==oldScore+2);
        var accepted=c.Client.Current.State.ToArray();int acceptedPid=c.Client.Process.Id;var invalid=c.Client.Send("method",source:"invalid C#");check("method-compile-or-runtime-rejection-keeps-state",invalid.Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State));
        byte[] corrupt=accepted.ToArray();corrupt[^1]^=1;var restore=c.Client.Send("restore",state:corrupt);check("restore-failure-retains-complete-state",restore.Status=="rejected"&&accepted.AsSpan().SequenceEqual(c.Client.Current.State));
        try{c.Reload("invalid C#");check("invalid-build-must-reject",false);}catch(DevelopmentException){check("failed-build-retains-paused-runner",c.Client.Process.Id==acceptedPid&&!c.Client.Process.HasExited&&PhysicsDevelopmentController.GameBytes(accepted).AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State)));}
        c.Client.Send("step");check("accepted-code-continues-after-failure",Score(c.Client.Reply)==oldScore+4);
        var retryGame=PhysicsDevelopmentController.GameBytes(c.Client.Current.State).ToArray();var retryImage=c.Client.Current.Image.ToArray();long retryEpoch=c.Client.Reply.SimEpoch;int retryPid=c.Client.Process.Id;
        w.SetSource(changed);w.Click(18);
        check("corrected-build-retry-adopts-fresh-runner",c.Client.Process.Id!=retryPid&&c.Client.Reply.SimEpoch==retryEpoch+1&&DevelopmentOwner.SourceOf(c.Client.Current.State)==changed);
        check("corrected-build-retry-retains-game-and-image",retryGame.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(c.Client.Current.State))&&retryImage.AsSpan().SequenceEqual(c.Client.Current.Image));
        w.Click(1);check("corrected-build-retry-executes-accepted-code",Score(c.Client.Reply)==oldScore+6);w.Click(5);if(c.Client.Current.Image.Length>0)PngCapture.Write(Path.Combine(output,"console-game.png"),c.Client.Current.Image,256,256);
    }
    private static long Score(DevelopmentReply reply)=>long.Parse(reply.Entities.SelectMany(e=>e.Fields).First(f=>f.Name is "WalkScore.value" or "MutableScore.value" or "ControllerScore.value").Value,System.Globalization.CultureInfo.InvariantCulture);
}
