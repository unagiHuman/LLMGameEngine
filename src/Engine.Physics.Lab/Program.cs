using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;
using Engine.Development;
using Engine.Rendering.Vulkan;
using Samples.PhysicsMutable;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal sealed record LabCheck(string Name,bool Passed,string Detail);
internal sealed record LabBuildFile(string Path,string Sha256);
internal sealed record LabReport(string Status,string Runtime,int ProcessId,string BuildHash,LabBuildFile[] BuildFiles,
    LabCheck[] Checks,string GpuStatus,LabWindowObservation? Window,string? Failure,string Scope,string LogLevel,long DiscardedUiEvents);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(LabReport))]
[JsonSerializable(typeof(LabUiEvent[]))]
[JsonSerializable(typeof(ProductionLabRunSummary))]
internal partial class LabJson : JsonSerializerContext;

internal static partial class Program
{
    private static readonly List<LabCheck> Checks=[];
    private static readonly List<string> States=[];
    private static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void Check(string name,bool condition,string detail)
    {Checks.Add(new(name,condition,detail));if(!condition)throw new InvalidOperationException(name);}
    private static void Reject(string name,Action action)
    {bool rejected=false;try{action();}catch(Exception e)when(e is InvalidDataException or RigidBodyException or OverflowException){rejected=true;}Check(name,rejected,"Malformed input rejected before Session exchange.");}
    public static int Main(string[] args)
    {
        if(LargeMutableLabProgram.Handles(args))return LargeMutableLabProgram.Run(args);
        if(RagdollLabProgram.Handles(args))return RagdollLabProgram.Run(args);
        string? output=null,shaders=null,resumeEntity=null,resumeMutable=null,resumeController=null,resumeProduction=null;bool hullControllerOnly=false,hullControllerGpu=false;bool verify=false,gpu=false,show=false,smokeOnly=false,mutableOnly=false,mutableGpu=false,authoringOnly=false,authoringGpu=false,controllerOnly=false,controllerGpu=false,productionOnly=false,productionGpu=false,controllerOptions=false,stabilized=false,loggingOnly=false,loggingOptions=false,historyOnly=false,historyOptions=false,sceneEditing=false,sceneOptions=false;
        DevelopmentLogLevel logLevel=DevelopmentLogLevel.Test;
        PhysicsControllerProfile controllerProfile=PhysicsControllerProfile.Dynamic16;
        ControllerReplayHistory history=ControllerReplayHistory.Recent1Second;
        var scenario=LabScenario.Ragdoll;
        try
        {
            for(int i=0;i<args.Length;i++)switch(args[i])
            {
                case "--verify":verify=true;break;case "--gpu":gpu=true;break;case "--show":show=true;gpu=true;break;
                case "--gpu-smoke":smokeOnly=true;gpu=true;break;
                case "--hull-controller-only":hullControllerOnly=true;verify=true;scenario=LabScenario.ControllerProduction;controllerProfile=PhysicsControllerProfile.Coupled26;sceneEditing=true;break;
                case "--hull-controller-gpu-smoke":hullControllerGpu=true;gpu=true;smokeOnly=true;scenario=LabScenario.ControllerProduction;controllerProfile=PhysicsControllerProfile.Coupled26;sceneEditing=true;break;
                case "--convex-only":verify=true;scenario=LabScenario.ConvexHull;break;
                case "--mutable-only":verify=true;mutableOnly=true;scenario=LabScenario.MutableBodies;break;
                case "--mutable-gpu-smoke":smokeOnly=true;gpu=true;mutableGpu=true;scenario=LabScenario.MutableBodies;break;
                case "--authoring-only":verify=true;authoringOnly=true;scenario=LabScenario.MutableBodies;break;
                case "--authoring-gpu-smoke":smokeOnly=true;gpu=true;authoringGpu=true;scenario=LabScenario.MutableBodies;break;
                case "--controller-only":verify=true;controllerOnly=true;scenario=LabScenario.MutableController;break;
                case "--controller-gpu-smoke":smokeOnly=true;gpu=true;controllerGpu=true;scenario=LabScenario.MutableController;break;
                case "--resume-controller":resumeController=Value(args,ref i);break;
                case "--production-controller-only":verify=true;productionOnly=true;scenario=LabScenario.ControllerProduction;break;
                case "--production-controller-gpu-smoke":smokeOnly=true;gpu=true;productionGpu=true;scenario=LabScenario.ControllerProduction;break;
                case "--production-logging-only":verify=true;loggingOnly=true;scenario=LabScenario.ControllerProduction;break;
                case "--production-history-only":verify=true;historyOnly=true;scenario=LabScenario.ControllerProduction;break;
                case "--resume-production-controller":resumeProduction=Value(args,ref i);break;
                case "--log-level":loggingOptions=true;logLevel=DevelopmentLogging.Parse(Value(args,ref i));break;
                case "--scene-editing":sceneOptions=true;sceneEditing=Value(args,ref i) switch{"true"=>true,"false"=>false,_=>throw new ArgumentException("--scene-editing requires true|false.")};break;
                case "--history":historyOptions=true;history=PhysicsControllerHistory.Parse(Value(args,ref i));break;
                case "--controller-profile":controllerOptions=true;if(!Enum.TryParse(Value(args,ref i),true,out controllerProfile)||!Enum.IsDefined(controllerProfile))throw new ArgumentException("Unknown Controller profile.");break;
                case "--stabilized":controllerOptions=true;if(!bool.TryParse(Value(args,ref i),out stabilized))throw new ArgumentException("--stabilized requires true or false.");break;
                case "--output":output=Value(args,ref i);break;case "--shaders":shaders=Value(args,ref i);break;
                case "--resume-entity":resumeEntity=Value(args,ref i);break;
                case "--resume-mutable":resumeMutable=Value(args,ref i);break;
                case "--scenario":if(!Enum.TryParse(Value(args,ref i),true,out scenario)||!Enum.IsDefined(scenario))throw new ArgumentException("Unknown scenario.");break;
                default:throw new ArgumentException("Unknown option: "+args[i]);
            }
            int resumes=(resumeEntity is null?0:1)+(resumeMutable is null?0:1)+(resumeController is null?0:1)+(resumeProduction is null?0:1);
            if(args.Contains("--convex-only",StringComparer.Ordinal)&&(scenario!=LabScenario.ConvexHull||gpu||show||resumes!=0
                ||mutableOnly||authoringOnly||controllerOnly||productionOnly||loggingOnly||historyOnly))throw new ArgumentException("--convex-only requires the ConvexHull CPU scenario without other modes.");
            if((hullControllerOnly||hullControllerGpu)&&(hullControllerOnly&&hullControllerGpu||show||resumes!=0||controllerProfile!=PhysicsControllerProfile.Coupled26))throw new ArgumentException("Use one targeted Hull Controller mode with Coupled26.");
            if(scenario==LabScenario.ControllerProduction){productionOnly|=verify&&!loggingOnly&&!historyOnly;productionGpu|=gpu&&!show;}
            if(output is null||resumes>1||resumes>0&&(verify||show||gpu)||resumes==0&&!verify&&!show&&!smokeOnly||smokeOnly&&(verify||show)||(mutableOnly?1:0)+(authoringOnly?1:0)+(controllerOnly?1:0)+(productionOnly?1:0)>1||(mutableGpu?1:0)+(authoringGpu?1:0)+(controllerGpu?1:0)+(productionGpu?1:0)>1)throw new ArgumentException("Use one verification/show/resume mode and a new --output directory.");
            if(controllerOptions&&(scenario!=LabScenario.ControllerProduction||resumes!=0))throw new ArgumentException("Controller options require the ControllerProduction scenario; resume restores its saved profile and mode.");
            if(historyOptions&&(scenario!=LabScenario.ControllerProduction||resumes!=0))throw new ArgumentException("--history requires ControllerProduction; resume restores its saved history policy.");
            if(loggingOptions&&scenario!=LabScenario.ControllerProduction&&resumeProduction is null)throw new ArgumentException("--log-level requires ControllerProduction.");
            if(loggingOnly&&(scenario!=LabScenario.ControllerProduction||gpu||show||productionOnly||controllerOnly||mutableOnly||authoringOnly||historyOnly||resumes!=0))throw new ArgumentException("Use --production-logging-only without other modes.");
            if(historyOnly&&(scenario!=LabScenario.ControllerProduction||gpu||show||productionOnly||controllerOnly||mutableOnly||authoringOnly||loggingOnly||resumes!=0||history!=ControllerReplayHistory.Recent1Second))throw new ArgumentException("Use --production-history-only with the default 1s history and no other modes.");
            if(sceneOptions&&(scenario!=LabScenario.ControllerProduction||resumes!=0||historyOnly||loggingOnly))throw new ArgumentException("--scene-editing requires ControllerProduction; resume restores saved Scene ownership.");
            if(controllerProfile is PhysicsControllerProfile.Locomotion23 or PhysicsControllerProfile.Integrated24 or PhysicsControllerProfile.Route25 or PhysicsControllerProfile.Coupled26 or PhysicsControllerProfile.Material27 or PhysicsControllerProfile.Joint28){if(sceneOptions&&!sceneEditing)throw new ArgumentException(controllerProfile+" requires Scene editing.");sceneEditing=true;}
            if(stabilized&&(controllerProfile is PhysicsControllerProfile.Locomotion23 or PhysicsControllerProfile.Integrated24 or PhysicsControllerProfile.Route25 or PhysicsControllerProfile.Coupled26 or PhysicsControllerProfile.Material27 or PhysicsControllerProfile.Joint28))throw new ArgumentException(controllerProfile+" does not support Stabilization19.");
            if(sceneEditing&&controllerProfile==PhysicsControllerProfile.Yaw17)throw new ArgumentException("Yaw17 does not support Scene editing.");
            if(stabilized&&controllerProfile==PhysicsControllerProfile.Yaw17)throw new ArgumentException("Yaw17 does not support Stabilization19.");
            output=Path.GetFullPath(output);if(Directory.Exists(output)||File.Exists(output))throw new ArgumentException("Output must be a new directory.");Directory.CreateDirectory(output);
        }
        catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
        string runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
        var buildFiles=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>p.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
            .OrderBy(p=>Path.GetFileName(p),StringComparer.Ordinal).Select(p=>new LabBuildFile(Path.GetFileName(p),Hash(File.ReadAllBytes(p)))).ToArray();
        string build=LabView.Hash(string.Join('\n',buildFiles.Select(f=>f.Path+":"+f.Sha256)));
        string? failure=null;string gpuStatus=gpu?"failed":"unverified";LabWindowObservation? observation=null;
        ProductionLabLogging? logging=show&&scenario==LabScenario.ControllerProduction?new(output!,logLevel):null;
        LabSession? ordinaryLab=null;
        try
        {
            if(loggingOnly)VerifyProductionLogging(output!);
            else if(historyOnly)VerifyProductionHistory(build,output!,controllerProfile,stabilized);
            else if(resumeProduction is not null)ResumeProductionControllerLab(resumeProduction,output!);
            else if(hullControllerOnly)VerifyHullControllerLab(build);
            else if(productionOnly)VerifyProductionControllerLab(build,output!,controllerProfile,stabilized,history,sceneEditing);
            else if(resumeController is not null)ResumeControllerLab(resumeController,output!);
            else if(controllerOnly)VerifyControllerLab(build,output!);
            else if(resumeEntity is not null)ResumeEntityLab(resumeEntity,output!);
            else if(resumeMutable is not null)ResumeMutableLab(resumeMutable,output!);
            else if(mutableOnly)VerifyMutableLab(build,output!);
            else if(authoringOnly)VerifyAuthoringLab(build,output!);
            else if(verify && args.Contains("--convex-only",StringComparer.Ordinal))VerifyConvexLab(build);
            else if(verify)Verify(build,output!);
            if(gpu)
            {
                if(!OperatingSystem.IsWindows()||shaders is null)throw new ArgumentException("Visible Vulkan verification requires Windows and --shaders.");
                shaders=Path.GetFullPath(shaders);var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"forward.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
                var lab=new LabSession(scenario,mutableGpu?PhysicsMutableProfile.Joints:PhysicsMutableProfile.Authoring);
                if(scenario==LabScenario.ControllerProduction)lab.SelectProductionController(controllerProfile,stabilized,history,sceneEditing);
                if(logging is not null)ordinaryLab=lab;
                using var window=new LabWindow(paths,lab,build,output!,logging);
                if(show){window.Run();if(logging is not null)logging.SaveLatest(lab.Save());window.Dispose();observation=window.Observation();gpuStatus="closed";}
                else
                {
                    observation=hullControllerGpu?window.SmokeHullController():scenario==LabScenario.ConvexHull?window.SmokeConvexHull():productionGpu?window.SmokeProductionController():controllerGpu?window.SmokeController():authoringGpu?window.SmokeAuthoring():mutableGpu?window.SmokeMutable():window.Smoke();Check("gpu-visible-window",observation.WasVisible&&observation.WindowHandle!=0,"Actual Win32 HWND reported visible.");
                    int minimumFrames=productionGpu||scenario==LabScenario.ConvexHull?8:100;
                    Check("gpu-multiple-ticks-controls",observation.Events.Count(e=>e.Applied&&e.Action=="step")>=minimumFrames&&observation.Frames>=minimumFrames&&observation.PaintCalls>0,"Scripted WM_COMMAND uses actual controls, including pending Save/Load and raw Replay.");
                    Check("gpu-image-evidence",observation.GpuRgbaSha256.Length==64&&observation.ScreenshotSha256.Length==64&&File.Exists(Path.Combine(output!,"gpu-final.png")),"Actual Vulkan Color and native window capture saved as PNG.");
                    Check("gpu-normal-close-resource-zero",observation.Resources.Live==0&&observation.Resources.AllocationBytes==0,"Normal WM_CLOSE and completed-fence Dispose return all Vulkan resources.");gpuStatus="passed";
                }
            }
        }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(failure);}
        finally
        {
            if(logging is not null&&logLevel!=DevelopmentLogLevel.Detailed)
            {
                string profile=ordinaryLab?.ProductionControllerEditing==true?ordinaryLab.ProductionControllerOwner.Game.ControllerProfile.ToString():ordinaryLab?.Scenario.ToString()??controllerProfile.ToString();
                bool mode=ordinaryLab is null?stabilized:ordinaryLab.ProductionControllerEditing&&ordinaryLab.ProductionControllerOwner.Game.Stabilized;
                var summary=logging.Summary(failure is null?"closed":"failed",runtime,profile,mode,ordinaryLab?.Tick??0,observation?.Frames??0,failure??observation?.Failure);
                File.WriteAllText(Path.Combine(output!,"run-summary.json"),JsonSerializer.Serialize(summary,LabJson.Default.ProductionLabRunSummary)+"\n");
            }
            else
            {
            var report=new LabReport(failure is null?"passed":"failed",runtime,Environment.ProcessId,build,buildFiles,Checks.ToArray(),gpuStatus,observation,failure,
                (controllerProfile==PhysicsControllerProfile.Route25?"Route25 PHYLAB25 saved floor routes. ":"")+
                (controllerProfile==PhysicsControllerProfile.Coupled26?"Coupled26 PHYLAB26 selected Actor, 3D floor rates and Dynamic support impulse. ":"")+
                (loggingOnly?"Production logging output policy only; no GPU or physics fixture suite. ":"")+(historyOnly?"Production rolling replay integration only; no GPU or legacy physics fixture suite. ":"")+(productionOnly||productionGpu||historyOnly||resumeProduction is not null?"Explicit ControllerProduction PHYLAB21 fixed mirrors / PHYLAB22 editable full handles / PHYLAB23 locomotion / PHYLAB24 integrated, checkpoint and saved replay retention policy. ":"")+(controllerOnly||controllerGpu||resumeController is not null?"Controller PHYLAB15 profile only. ":"")+(smokeOnly?"GPU-only smoke; CPU fixture suite and separate-PID resume are not rerun. ":"")+(authoringOnly||authoringGpu?"Authoring v14 profile only; legacy Lab fixtures are not rerun. ":mutableOnly||mutableGpu||resumeMutable is not null?"Mutable Body profile only; previous eleven Lab fixtures are not rerun. ":"")+"Windows x64 Physics Lab: fixed raw commands and complete Session Replay; Vulkan Color readback displayed by Win32/GDI. No direct GPU Present, frame-rate/G5 certification, other CPUs/Targets, fresh clone or CI acceptance.",
                logging?.Level.ToString().ToLowerInvariant()??"detailed",logging?.DiscardedEvents??0);
            File.WriteAllText(Path.Combine(output!,"report.json"),JsonSerializer.Serialize(report,LabJson.Default.LabReport)+"\n");
            File.WriteAllLines(Path.Combine(output!,"states.tsv"),States);
            }
        }
        return failure is null?0:1;
    }
    private static string Value(string[] a,ref int i){if(++i>=a.Length)throw new ArgumentException("Missing option value.");return a[i];}
    private static void Record(string label,LabSession session)
    {var bytes=session.StateBytes;States.Add(label+"\t"+session.Tick+"\t"+Hash(bytes)+"\t"+Convert.ToBase64String(bytes));}
    private static void Verify(string build,string output)
    {
        foreach(var scenario in Enum.GetValues<LabScenario>().Where(s=>s is not(LabScenario.MutableBodies or LabScenario.MutableController or LabScenario.ControllerProduction)))
        {
            if(scenario==LabScenario.EntitySession)Check("old-lab-286-raw-prefix",States.Count==286&&Hash(Encoding.UTF8.GetBytes(string.Join(Environment.NewLine,States)+Environment.NewLine))=="ac8fa1974337cc3d1e40955b9897bf6de25d734d8d8088625b70399347fa0004","All previous ten scenario State bytes retain their fixed baseline.");
            var s=new LabSession(scenario);Record(scenario+"-initial",s);s.QueueImpulse();var saved=s.Save();
            var restored=new LabSession();restored.Load(saved);Check(scenario+"-pending-save",saved.AsSpan().SequenceEqual(restored.Save())&&restored.PendingCount==1,"All initial/current State, pending input, sequence and tape metadata survive.");
            int ticks=scenario==LabScenario.Ragdoll?16:scenario==LabScenario.RestingIslands?80:scenario==LabScenario.Terrain?96:12;
            int impacts=0;bool triggerEnter=false;
            for(int i=0;i<ticks;i++){s.Step();restored.Step();impacts+=s.LastStep.ContinuousImpactCount;triggerEnter|=s.LastStep.TriggerEvents.Any(e=>e.Kind==TriggerEventKind.Enter);Check(scenario+"-raw-step-"+i,s.StateBytes.AsSpan().SequenceEqual(restored.StateBytes)&&s.LastStep.TriggerEvents.SequenceEqual(restored.LastStep.TriggerEvents),"Restored State and command tape produce identical complete raw bytes and Trigger events.");Record(scenario+"-step",s);}
            if(scenario==LabScenario.QueryTriggers)
            {
                var queryBefore=s.StateBytes;var hits=LabQueries.Observe(s.World);
                Check("query-all-three-apis",hits.Ray.Select(h=>h.TargetId).SequenceEqual(new uint[]{100,200})&&hits.Overlap.Any(h=>h.TargetId==100)&&hits.Cast.Any(h=>h.TargetId==200),"Ray, overlap and bounded cast return actual target IDs; source body is excluded.");
                Check("query-state-immutable",queryBefore.AsSpan().SequenceEqual(s.StateBytes),"Presentation queries leave all authoritative state bytes unchanged.");
                Check("trigger-observation-visible",triggerEnter&&s.World.TriggerPairs.Contains(new(1,100)),"The moving capsule enters the non-solid box; active pairs and events feed the HUD.");
            }
            if(scenario==LabScenario.JointCcd)Check("joint-ccd-profile-and-impact",s.World.JointCcdProfile&&s.World.ContinuousBodies.SequenceEqual(new uint[]{1})&&impacts>0&&s.World.Bodies.Where(b=>!b.IsStatic).All(b=>b.State.Velocity.XRaw<0),"One authorized capsule propagates an impact through its Ball Socket; both linked bodies rebound.");
            if(scenario==LabScenario.MeshCcd)Check("mesh-ccd-profile-and-impact",s.World.MeshCcdProfile&&s.World.JointCcdProfile&&s.World.Meshes.Length==1&&s.World.Planes.Length==0&&impacts>0&&s.World.Bodies.All(b=>b.State.Velocity.XRaw<0),"Finite cooked wall accepts CCD and propagates rebound through the linked capsules.");
            if(scenario==LabScenario.Terrain)Check("terrain-actual-mesh-contact",s.World.Meshes.Length==1&&s.World.Planes.Length==0&&s.World.Contacts.Where(c=>c.BodyB==100).Select(c=>c.BodyA).Distinct().Order().SequenceEqual(new uint[]{1,2,3,4})&&s.World.Contacts.All(c=>c.PenetrationRaw<=LabFixtures.S/2048),"Four primitive roots contact finite cooked triangles with the existing residual budget.");
            var before=s.StateBytes;Check(scenario+"-replay",s.Replay()&&before.AsSpan().SequenceEqual(s.StateBytes),"Re-execute applied commands from the saved initial world.");
            byte[] current=s.Save();s.Load(current);Check(scenario+"-load-current",current.AsSpan().SequenceEqual(s.Save()),"Strict current Save validates its replay prefix before exchange.");
            if(scenario==LabScenario.RestingIslands)Check("island-status-visible",s.World.Islands.Length>=2&&s.World.SleepStates.Length==s.World.Bodies.Length&&s.World.SleepStates.Any(b=>b.IsSleeping),"Independent islands and actual 64Tick sleeping state feed the HUD without modifying physics.");
            if(scenario is LabScenario.CapsuleCcd or LabScenario.CompoundCcd)Check(scenario+"-impact",s.World.Bodies.Single(b=>b.State.Definition.Id==1).State.Velocity.XRaw<0,"Rotating supported shape actually reflects at the static wall.");
            File.WriteAllBytes(Path.Combine(output,scenario+".phylab"),current);
            var view=new LabView(build,"physics-lab");var frame=view.Initial(s);frame.Scene.Validate();Check(scenario+"-render-input",frame.Scene.Instances.Length>=s.World.Bodies.Length,"All body/child transforms are finite and accepted by existing Renderer contract.");
            if(s.World.Joints.Length>0||s.World.Contacts.Length>0)Check(scenario+"-diagnostic-overlay",frame.Ui.Length is >0 and <=512&&frame.Ui.All(q=>q.X>=0&&q.Y>=0&&q.Width>0&&q.Height>0&&q.X+q.Width<=1&&q.Y+q.Height<=1),"Contact normals and joints remain visible through geometry in a bounded final UI pass.");
            if(scenario==LabScenario.QueryTriggers)Check("query-range-hit-normal-overlay",frame.Ui.Length is >0 and <=512,"Fixed raw ray/cast ranges, hit points and outward normals feed the final UI pass.");
            if(scenario==LabScenario.KinematicPlatforms)Check("kinematic-prescribed-motion",s.World.KinematicBodies.SequenceEqual(new uint[]{100,101})&&s.World.Bodies.Single(b=>b.State.Definition.Id==100).State.Position.XRaw==s.World.Tick*LabFixtures.S/128&&s.World.JointDiagnostics.All(j=>j.AnchorErrorRaw<=LabFixtures.S/1024),"Integer target schedule drives a friction platform and infinite-mass joint anchor; all targets reach the fixed Tick endpoint.");
            if(scenario==LabScenario.CapsuleController)Check("controller-input-state-save",s.Controller is not null&&s.Controller.Tick==ticks&&s.StateBytes.AsSpan(0,8).SequenceEqual("PHYCTL09"u8)&&s.World.KinematicBodies.SequenceEqual(new uint[]{1,100}),"Independent controller owner saves vertical/ground state and input beside the complete kinematic terrain world.");
            if(scenario==LabScenario.EntitySession)Check("entity-input-state-save",s.EntitySession is not null&&s.EntitySession.Tick==ticks&&s.StateBytes.AsSpan(0,8).SequenceEqual("PHYSES10"u8)&&s.CommandCount==ticks*2,"Entity Session owns the authoritative state and applied-only UUID tape.");
            s.Reset();Check(scenario+"-reset",s.World.Tick==0&&s.PendingCount==0&&s.CommandCount==0&&s.Paused,"Reset starts a new recording with exact fixed fixture state.");
        }
        var subject=new LabSession();subject.QueueImpulse();subject.Step();var original=subject.Save();
        var corrupt=(byte[])original.Clone();corrupt[0]^=1;Reject("save-hash-corrupt",()=>subject.Load(corrupt));Check("failed-load-keeps-session",subject.Save().AsSpan().SequenceEqual(original),"Rejected input retains full State and tape.");
        var badFlag=(byte[])original.Clone();badFlag[16]=2;Rehash(badFlag);Reject("save-rehashed-bool",()=>subject.Load(badFlag));
        var badCursor=(byte[])original.Clone();System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(badCursor.AsSpan(25),0);Rehash(badCursor);Reject("save-rehashed-cursor",()=>subject.Load(badCursor));
        var oversized=(byte[])original.Clone();System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(oversized.AsSpan(33),uint.MaxValue);Rehash(oversized);Reject("save-rehashed-length",()=>subject.Load(oversized));
        var wrongScenario=(byte[])original.Clone();System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(wrongScenario.AsSpan(12),(uint)LabScenario.RestingIslands);Rehash(wrongScenario);Reject("save-rehashed-topology",()=>subject.Load(wrongScenario));
        var wrongTape=(byte[])original.Clone();int inputOffset=wrongTape.Length-32-68+20;System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(wrongTape.AsSpan(inputOffset),LabFixtures.S);Rehash(wrongTape);Reject("save-rehashed-applied-tape",()=>subject.Load(wrongTape));
        var extra=original.AsSpan(0,original.Length-32).ToArray().Concat(new byte[33]).ToArray();Rehash(extra);Reject("save-rehashed-extra-byte",()=>subject.Load(extra));
        Check("all-failed-load-keeps-session",subject.Save().AsSpan().SequenceEqual(original),"Malformed canonical metadata never exchanges an authoritative Session.");
        subject.Pause(false);var held=subject.StateBytes;subject.Pause(true);Check("pause-holds-state",held.AsSpan().SequenceEqual(subject.StateBytes),"Pause only changes scheduling metadata; it does not advance or alter the world.");
        var q=LabFixtures.RootQ;var source=new PhysicsVector3(LabFixtures.S/4,LabFixtures.S/2,-LabFixtures.S/8);var expected=LabView.V(q.Rotate(source));var actual=System.Numerics.Vector3.Transform(LabView.V(source),LabView.Q(q));
        Check("fixed-to-float-orientation",System.Numerics.Vector3.Distance(expected,actual)<1e-6f,"Right-handed world-from-local fixed quaternion maps to System.Numerics row-vector presentation correctly.");
        VerifyEntityLab(build,output);
        VerifyMutableLab(build,output);
    }
    private static void Rehash(byte[] bytes)=>SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).CopyTo(bytes,bytes.Length-32);
}
