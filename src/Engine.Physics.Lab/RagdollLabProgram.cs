using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Numerics.Prototypes;
using Engine.Core.Jobs;
using Engine.Development;
using Engine.Physics.Session;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Physics.Lab;

internal sealed record RagdollLabReport(string Status,string Runtime,int ProcessId,string BuildHash,LabBuildFile[] BuildFiles,
    LabCheck[] Checks,string GpuStatus,LabWindowObservation? Window,string LogLevel,long UiEvents,long DiscardedUiEvents,
    LabUiEvent[] Events,long Tick,string Mode,ulong Generation,string? LatestCheckpointSha256,string? Failure,string Scope);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(RagdollLabReport))]
internal partial class RagdollLabJson : JsonSerializerContext;

internal static class RagdollLabProgram
{
    internal static bool Handles(string[] args)=>args.Any(a=>a is "--ragdoll-only" or "--ragdoll-gpu-smoke" or "--ragdoll-show" or "--ragdoll-mixed-only" or "--ragdoll-mixed-gpu-smoke" or "--ragdoll-mixed-show" or "--ragdoll-mixed-converged-only" or "--ragdoll-mixed-converged-gpu-smoke" or "--show-ragdoll-mixed-converged" or "--ragdoll-mixed-coupled-only" or "--show-ragdoll-mixed-coupled");
    internal static int Run(string[] args)
    {
        string? output=null,shaders=null,input=null;bool verify=false,smoke=false,show=false,mixed=false,converged=false,coupled=false;int launchModes=0;DevelopmentLogLevel level=DevelopmentLogLevel.Test;
        try
        {
            for(int i=0;i<args.Length;i++)switch(args[i])
            {
                case "--ragdoll-only":verify=true;launchModes++;break;case "--ragdoll-gpu-smoke":smoke=true;launchModes++;break;case "--ragdoll-show":show=true;launchModes++;break;
                case "--ragdoll-mixed-only":verify=true;mixed=true;launchModes++;break;case "--ragdoll-mixed-gpu-smoke":smoke=true;mixed=true;launchModes++;break;case "--ragdoll-mixed-show":show=true;mixed=true;launchModes++;break;
                case "--ragdoll-mixed-converged-only":verify=true;mixed=true;converged=true;launchModes++;break;
                case "--ragdoll-mixed-converged-gpu-smoke":smoke=true;mixed=true;converged=true;launchModes++;break;
                case "--show-ragdoll-mixed-converged":show=true;mixed=true;converged=true;launchModes++;break;
                case "--ragdoll-mixed-coupled-only":verify=true;mixed=true;converged=true;coupled=true;launchModes++;break;
                case "--show-ragdoll-mixed-coupled":show=true;mixed=true;converged=true;coupled=true;launchModes++;break;
                case "--output":output=Value(args,ref i);break;case "--shaders":shaders=Value(args,ref i);break;
                case "--ragdoll-load":input=Value(args,ref i);break;case "--log-level":level=DevelopmentLogging.Parse(Value(args,ref i));break;
                default:throw new ArgumentException("Unknown ragdoll Lab option: "+args[i]);
            }
            if(launchModes!=1||output is null||verify&&input is not null||smoke&&input is not null)
                throw new ArgumentException("Use one --ragdoll[-mixed]-only|--ragdoll[-mixed]-gpu-smoke|--ragdoll[-mixed]-show|--ragdoll-mixed-converged-only|--ragdoll-mixed-converged-gpu-smoke|--show-ragdoll-mixed-converged|--ragdoll-mixed-coupled-only|--show-ragdoll-mixed-coupled and a new --output. --ragdoll-load is for the matching show mode.");
            if(!verify&&(!OperatingSystem.IsWindows()||shaders is null))throw new ArgumentException("Visible ragdoll Lab requires Windows and --shaders.");
            output=Path.GetFullPath(output);if(Directory.Exists(output)||File.Exists(output))throw new ArgumentException("Output must be a new directory.");Directory.CreateDirectory(output);
        }
        catch(Exception error){Console.Error.WriteLine(error.Message);return 1;}
        var checks=new List<LabCheck>();string runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
        var buildFiles=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>p.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
            .OrderBy(p=>Path.GetFileName(p),StringComparer.Ordinal).Select(p=>new LabBuildFile(Path.GetFileName(p),Hash(File.ReadAllBytes(p)))).ToArray();
        string build=DevelopmentFormat.Hash(string.Join('\n',buildFiles.Select(f=>f.Path+":"+f.Sha256)));
        string? failure=null;LabWindowObservation? observation=null;string gpuStatus=verify?"unverified":"failed";
        var logging=new ProductionLabLogging(output!,level);using var jobs=mixed?new JobScheduler(4):null;var session=new RagdollLabSession(mixed,converged,coupled);session.UseJobs(jobs);
        try
        {
            if(input is not null)
            { var info=new FileInfo(Path.GetFullPath(input));if(info.Length is <53 or >RagdollLabSession.MaximumSaveBytes)throw new InvalidDataException("LAB_RAGDOLL_SAVE_SIZE");session.Load(File.ReadAllBytes(info.FullName));session.Pause(true); }
            if(verify)Verify(checks,build,output!,session);
            else
            {
                shaders=Path.GetFullPath(shaders!);var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"forward.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
                using var window=new RagdollLabWindow(paths,session,build,output!,logging);
                if(show){window.Run();window.SaveLatest();window.Dispose();observation=window.Observation();gpuStatus="closed";}
                else
                {
                    observation=window.Smoke();Check(checks,"ragdoll-lab-visible-window",observation.WasVisible&&observation.WindowHandle!=0&&observation.PaintCalls>0,"The Win32 HWND is visible and the actual Vulkan readback is painted.");
                    Check(checks,"ragdoll-lab-real-controls",logging.TotalEvents>=(mixed?20:24)&&observation.Frames>=(mixed?18:20)&&observation.Failure is null,"Actual WM_COMMAND controls transfer pose, step, Save/Load physics and recovery, blend to Animation and Inspect; mixed uses two batched Step x32 controls.");
                    Check(checks,"ragdoll-lab-window-images",observation.ScreenshotSha256.Length==64&&observation.GpuRgbaSha256.Length==64&&File.Exists(Path.Combine(output!,"ragdoll-animation-window.png")),"Lossless native-window and Vulkan PNG evidence exists.");
                    Check(checks,"ragdoll-lab-normal-release",observation.Resources.Live==0&&observation.Resources.AllocationBytes==0&&observation.Resources.Created==observation.Resources.Destroyed,"Normal Close releases all renderer generations after fences.");gpuStatus="passed";
                }
            }
        }
        catch(Exception error){failure=error.ToString();Console.Error.WriteLine(failure);}
        string latest=Path.Combine(output!,"latest.phylab");
        var report=new RagdollLabReport(failure is null?"passed":"failed",runtime,Environment.ProcessId,build,show&&level!=DevelopmentLogLevel.Detailed?[]:buildFiles,
            checks.ToArray(),gpuStatus,show&&level!=DevelopmentLogLevel.Detailed?null:observation,level.ToString().ToLowerInvariant(),logging.TotalEvents,logging.DiscardedEvents,
            logging.Events.ToArray(),session.Game.Tick,session.Game.Mode.ToString(),session.Game.SimulationGeneration,
            File.Exists(latest)?Hash(File.ReadAllBytes(latest)):null,failure,
            mixed?(coupled?"Explicit coupled tree Joint/contact position64 solver; full residual certification and nested World mode preservation. ":converged?"Explicit converged Joint position64 solver; full residual certification and nested World mode preservation. ":"")+"Shared rigid World and ECS + PHYLABR2 pause and bone selection. Partial ragdoll map, live boxes in all modes, pending impulses and caller-owned4 worker pool; atomic candidate capture and one current checkpoint. Visible Win32/GDI presents Vulkan Color readback. Test fixture skin and explicit controls; no imported rig, direct GPU Present, full solver parallelization or 64Hz skin performance certification.":"Standalone complete ragdoll Game + PHYLABR1 pause and bone selection. Fixed Animation/Physics/Recovery, atomic candidate capture, one current checkpoint; Play retains no UI events, Test retains at most256, Detailed explicit diagnostics. Visible Win32/GDI presents Vulkan Color readback; test skin recreates renderer on asset changes. No shared Game world subset mapping, imported rig, direct GPU Present or 64Hz skin performance certification.");
        File.WriteAllText(Path.Combine(output!,show&&level!=DevelopmentLogLevel.Detailed?"run-summary.json":"report.json"),JsonSerializer.Serialize(report,RagdollLabJson.Default.RagdollLabReport)+"\n");
        return failure is null?0:1;
    }
    private static void Verify(List<LabCheck> checks,string build,string output,RagdollLabSession owner)
    {
        owner.SelectNextBone();owner.Pause(false);owner.Execute("ragdoll-physics");
        if(owner.Game.Mixed)
        {
            owner.Execute("box-hit");owner.Execute("ragdoll-hit");byte[] pending=owner.Save();var pendingCopy=RagdollLabSession.FromSave(pending);
            Check(checks,"mixed-ragdoll-lab-pending-load",pending.AsSpan().SequenceEqual(pendingCopy.Save())&&pendingCopy.Game.Mixed&&pendingCopy.Game.Converged==owner.Game.Converged&&pendingCopy.Game.Coupled==owner.Game.Coupled,"The mixed envelope preserves queued next-tick impulses, the solver mode and the shared owner.");
        }
        owner.Execute("step","8");owner.Execute("ragdoll-recovery");owner.Execute("ragdoll-blend",(Fix64.Scale/4).ToString(System.Globalization.CultureInfo.InvariantCulture));
        byte[] mid=owner.Save();var restored=RagdollLabSession.FromSave(mid);
        Check(checks,"ragdoll-lab-complete-recovery-load",mid.AsSpan().SequenceEqual(restored.Save())&&!restored.Paused&&restored.SelectedBoneId==2&&restored.Game.RecoveryWeight.Raw==Fix64.Scale/4,"The independent envelope retains complete Game, pause, selected bone and middle recovery state.");
        if(owner.Game.Mixed)
        {
            long physical=owner.Game.PhysicsTick;owner.Execute("step","1");restored.Execute("step","1");
            Check(checks,"mixed-ragdoll-lab-live-recovery-world",owner.Game.PhysicsTick==physical+1&&owner.Game.Mode==RagdollPoseMode.Recovery&&owner.Save().AsSpan().SequenceEqual(restored.Save()),"Recovery presentation remains separate while the shared numeric World and ECS continue stepping; the restored serial suffix matches workers.");
            var fields=owner.Game.Inspect().SelectMany(entity=>entity.Fields).ToArray();
            Check(checks,"mixed-ragdoll-lab-shared-world-ecs-jobs",owner.Game.Physics.Bodies.Length>owner.Game.BoneBindings.Length&&fields.Single(field=>field.Name=="Mixed.ecsTick").Value==owner.Game.PhysicsTick.ToString(System.Globalization.CultureInfo.InvariantCulture)&&fields.Single(field=>field.Name=="Mixed.workerCount").Value=="4","The visible owner includes unmapped boxes, mirrored ECS and a caller-owned four-worker pool.");
        }
        owner.Execute("ragdoll-blend",Fix64.Scale.ToString(System.Globalization.CultureInfo.InvariantCulture));restored.Execute("ragdoll-blend",Fix64.Scale.ToString(System.Globalization.CultureInfo.InvariantCulture));owner.Execute("ragdoll-animation");restored.Execute("ragdoll-animation");
        Check(checks,"ragdoll-lab-exact-recovery-suffix",owner.Save().AsSpan().SequenceEqual(restored.Save())&&owner.Game.Mode==RagdollPoseMode.Animation,"Full suffix after restore agrees, including fixed pose, Game clock, score and command checkpoint.");
        byte[] held=owner.Save();var corrupt=held.ToArray();corrupt[^1]^=1;bool rejected=false;
        try{owner.Load(corrupt);}catch(InvalidDataException){rejected=true;}
        Check(checks,"ragdoll-lab-malformed-owner-held",rejected&&held.AsSpan().SequenceEqual(owner.Save()),"Malformed external Load cannot replace committed Game or Lab metadata.");
        var wrongSelection=held.ToArray();System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(wrongSelection.AsSpan(13),100);
        SHA256.HashData(wrongSelection.AsSpan(0,wrongSelection.Length-32),wrongSelection.AsSpan(wrongSelection.Length-32));rejected=false;
        try{owner.Load(wrongSelection);}catch(InvalidDataException){rejected=true;}
        Check(checks,"ragdoll-lab-authenticated-selection-held",rejected&&held.AsSpan().SequenceEqual(owner.Save()),"A rehashed envelope cannot publish a selected bone outside the owned mapping.");
        bool captureRejected=false;try{RagdollLabCapture.Apply(owner,s=>s.Execute("step","1"),build,_=>throw new InvalidDataException("fixture-capture-failure"));}
        catch(LabCaptureExchangeException error){captureRejected=!error.Uncertain;}
        Check(checks,"ragdoll-lab-capture-before-publication",captureRejected&&held.AsSpan().SequenceEqual(owner.Save()),"Native prepare failure retains complete old owner and is classified as isolated before commit.");
        var lease=new FixtureCapture();bool oldAtCommit=false;lease.OnCommit=()=>oldAtCommit=held.AsSpan().SequenceEqual(owner.Save());
        var pixels=RagdollLabCapture.Apply(owner,s=>s.Execute("step","1"),build,_=>lease);
        Check(checks,"ragdoll-lab-capture-commit-order",oldAtCommit&&lease.Disposed&&owner.Game.Tick==restored.Game.Tick+1&&pixels.Rgba.Length==256*256*4,"Successful capture and commit precede complete Game publication, and lease disposal completes.");
        held=owner.Save();var frame=owner.Frame(build);ForwardFrameValidation.Validate(frame);
        Check(checks,"ragdoll-lab-frame-complete-binding",held.AsSpan().SequenceEqual(owner.Save())&&frame.Binding.CanonicalState==owner.SaveMagic+"/"+Hash(held)&&frame.Binding.Tick==owner.Game.Tick,"Public skin binding commits to the whole Lab owner and presentation cannot advance physics.");
        WriteInspect(Path.Combine(output,"inspect.json"),owner);File.WriteAllBytes(Path.Combine(output,"ragdoll-final.phylab"),owner.Save());
    }
    internal static void WriteInspect(string path,RagdollLabSession session)
    {
        var game=session.Game;var physics=game.Physics;var bindings=game.BoneBindings;
        using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))
        {
            writer.WriteStartObject();writer.WriteString("contract",game.Contract);writer.WriteString("saveMagic",session.SaveMagic);writer.WriteString("saveSha256",Hash(session.Save()));writer.WriteBoolean("mixed",game.Mixed);writer.WriteBoolean("convergedJointPosition64",game.Converged);writer.WriteBoolean("coupledJointPosition64",game.Coupled);writer.WriteNumber("runtimeWorkerCount",game.WorkerCount);writer.WriteBoolean("paused",session.Paused);writer.WriteNumber("selectedBoneId",session.SelectedBoneId);writer.WriteNumber("gameTick",game.Tick);writer.WriteNumber("physicsTick",game.PhysicsTick);writer.WriteString("mode",game.Mode.ToString());writer.WriteNumber("generation",game.SimulationGeneration);writer.WriteNumber("recoveryWeightRaw",game.RecoveryWeight.Raw);
            writer.WriteStartArray("presentationBones");foreach(var bone in game.WorldBoneStates){var binding=bindings.Single(b=>b.BoneId==bone.BoneId);writer.WriteStartObject();writer.WriteNumber("boneId",bone.BoneId);writer.WriteNumber("parentBoneId",binding.ParentBoneId);writer.WriteNumber("bodyId",binding.BodyId);Vector(writer,"positionRaw",bone.WorldPose.Position);Quaternion(writer,"orientationRaw",bone.WorldPose.Orientation);Vector(writer,"boneOriginVelocityRaw",bone.WorldLinearVelocity);Vector(writer,"angularVelocityRaw",bone.WorldAngularVelocity);writer.WriteEndObject();}writer.WriteEndArray();
            writer.WriteStartArray("physicsBodies");foreach(var body in physics.Bodies){writer.WriteStartObject();writer.WriteNumber("bodyId",body.State.Definition.Id);Vector(writer,"comPositionRaw",body.State.Position);Quaternion(writer,"orientationRaw",body.State.Orientation);Vector(writer,"comVelocityRaw",body.State.Velocity);Vector(writer,"worldAngularMomentumRaw",body.State.AngularMomentum);writer.WriteEndObject();}writer.WriteEndArray();
            writer.WriteStartArray("joints");foreach(var joint in physics.JointDiagnostics){writer.WriteStartObject();writer.WriteNumber("jointId",joint.JointId);writer.WriteNumber("anchorErrorRaw",joint.AnchorErrorRaw);writer.WriteNumber("axisErrorRaw",joint.AxisErrorRaw);writer.WriteNumber("angleRaw",joint.AngleRaw);writer.WriteEndObject();}writer.WriteEndArray();
            if(game.Mixed){writer.WriteStartArray("entities");foreach(var entity in game.Inspect()){writer.WriteStartObject();writer.WriteString("id",entity.Id);writer.WriteNumber("index",entity.Index);writer.WriteNumber("generation",entity.Generation);writer.WriteString("name",entity.Name);writer.WriteStartArray("fields");foreach(var field in entity.Fields){writer.WriteStartObject();writer.WriteString("name",field.Name);writer.WriteString("kind",field.Kind);writer.WriteString("value",field.Value);writer.WriteBoolean("writable",field.Writable);writer.WriteEndObject();}writer.WriteEndArray();writer.WriteEndObject();}writer.WriteEndArray();}writer.WriteEndObject();
        }
        File.WriteAllBytes(path,stream.ToArray());
    }
    private static void Vector(Utf8JsonWriter writer,string name,PhysicsVector3 value){writer.WriteStartArray(name);writer.WriteNumberValue(value.XRaw);writer.WriteNumberValue(value.YRaw);writer.WriteNumberValue(value.ZRaw);writer.WriteEndArray();}
    private static void Quaternion(Utf8JsonWriter writer,string name,PhysicsQuaternion value){writer.WriteStartArray(name);writer.WriteNumberValue(value.XRaw);writer.WriteNumberValue(value.YRaw);writer.WriteNumberValue(value.ZRaw);writer.WriteNumberValue(value.WRaw);writer.WriteEndArray();}
    private static string Value(string[] args,ref int index){if(++index>=args.Length)throw new ArgumentException("Missing option value.");return args[index];}
    private static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void Check(List<LabCheck> checks,string name,bool passed,string detail){checks.Add(new(name,passed,detail));if(!passed)throw new InvalidOperationException(name);}
    private sealed class FixtureCapture : IDevelopmentCaptureCandidate
    {
        public bool Isolated=>true;internal bool Disposed;internal Action? OnCommit;
        public byte[] Capture()=>new byte[256*256*4];public void Commit()=>OnCommit?.Invoke();public void Dispose()=>Disposed=true;
    }
}
