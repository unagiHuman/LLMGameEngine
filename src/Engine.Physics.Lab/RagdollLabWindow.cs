using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics.Session;
using Engine.Rendering.Vulkan;
using Samples.PhysicsMutable;

namespace Engine.Physics.Lab;

/// <summary>Visible controls use the same complete Game candidate and capture boundary as human edits.</summary>
internal sealed unsafe class RagdollLabWindow : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint WindowProcedure(nint h,uint m,nuint w,nint l);
    private static readonly Dictionary<nint,RagdollLabWindow> Views=[];
    private readonly WindowProcedure procedure=Route;
    private readonly string className="EngineRagdollLab-"+Guid.NewGuid().ToString("N");
    private readonly nint instance=NativeLab.Module(null);
    private readonly RagdollLabSession session;
    private readonly PhysicsMutableCapture capture;
    private readonly ProductionLabLogging logging;
    private readonly string output,build;
    private readonly Dictionary<int,nint> controls=[];
    private readonly Stopwatch clock=Stopwatch.StartNew();
    private nint window,hud,status;
    private byte[] rgba=[],bgra=[];
    private int frames,paintCalls;
    private bool registered,disposed,closed,visible,suspended,uncertain;
    private long handle;
    private string? failure;
    private string screenshotHash="";
    private double scheduled;
    private const int PauseId=200,StepId=201,ResetId=202,PhysicsId=203,RecoveryId=204,BlendId=205,AnimationId=206,SaveId=207,LoadId=208,InspectId=209,BoneId=210,ShiftId=211,RagdollHitId=212,BoxHitId=213,Step32Id=214;
    internal RagdollLabWindow(ForwardShaderPaths paths,RagdollLabSession session,string build,string output,ProductionLabLogging logging)
    {
        this.session=session;this.build=build;this.output=output;this.logging=logging;capture=new(paths,build);
        try
        {
            Render(static _=>{});
            NativeLab.Dpi(-4);nint name=Marshal.StringToHGlobalUni(className);
            try { var wc=new NativeLab.WindowClass{Procedure=Marshal.GetFunctionPointerForDelegate(procedure),Instance=instance,Background=6,ClassName=name};
                if(NativeLab.Register(ref wc)==0)throw new InvalidOperationException("LAB_RAGDOLL_REGISTER");registered=true; }
            finally { Marshal.FreeHGlobal(name); }
            window=NativeLab.Create(0,className,session.Game.Mixed?"LLM Game Engine | Mixed Ragdoll / ECS / Island Jobs":"LLM Game Engine | Ragdoll Game Lab",0x00ca0000,80,60,1050,780,0,0,instance,0);
            if(window==0)throw new InvalidOperationException("LAB_RAGDOLL_WINDOW");Views.Add(window,this);handle=window.ToInt64();
            Child("STATIC",session.Game.Mixed?"MIXED RAGDOLL LAB — shared rigid World / ECS / Island Jobs / Vulkan":"RAGDOLL GAME LAB — fixed bones / complete Game state / Vulkan",12,10,session.Game.Mixed?824:1008,25,0);
            if(session.Game.Mixed)controls[Step32Id]=Child("BUTTON","Step x32",852,7,160,32,Step32Id);
            string[] names=["Pause / Run","Step","Reset","Physics","Recovery","Blend +1/4","Animation","Save","Load","Inspect JSON","Bone Next","Pose +X"];
            if(session.Game.Mixed)names=[..names,"Hit ragdoll","Launch box"];
            int columns=session.Game.Mixed?7:6,spacing=session.Game.Mixed?144:168,width=session.Game.Mixed?136:160;
            for(int i=0;i<names.Length;i++)controls[200+i]=Child("BUTTON",names[i],12+(i%columns)*spacing,42+(i/columns)*40,width,32,200+i);
            hud=Child("STATIC","",552,136,460,408,0);status=Child("STATIC","",552,552,460,116,0);
            Child("STATIC","Space: pause/run | N: step | R: reset | P: physics | B: recovery | A: animation\r\nS/L: full Save/Load | D: Inspect | Tab: bone selection | Esc: close",12,674,1008,48,0);
            if(NativeLab.ClientRect(window,out var rect)==0||rect.Right<1024||rect.Bottom<730)throw new InvalidOperationException("LAB_RAGDOLL_LAYOUT");
            Refresh();NativeLab.Show(window,5);NativeLab.Update(window);NativeLab.Foreground(window);
            visible=NativeLab.Visible(window)!=0;if(!visible)throw new InvalidOperationException("LAB_RAGDOLL_NOT_VISIBLE");
        }
        catch { Dispose();throw; }
    }
    private nint Child(string type,string text,int x,int y,int width,int height,int id)
    { nint result=NativeLab.Create(0,type,text,0x50010000,x,y,width,height,window,id,instance,0);if(result==0)throw new InvalidOperationException("LAB_RAGDOLL_CONTROL");return result; }
    private static nint Route(nint h,uint m,nuint w,nint l)=>Views.TryGetValue(h,out var target)?target.Message(h,m,w,l):NativeLab.Default(h,m,w,l);
    private nint Message(nint h,uint m,nuint w,nint l)
    {
        if(m==0x111){Action((int)(w&0xffff));return 0;}
        if(m==0xf){nint dc=NativeLab.BeginPaint(h,out var paint);try{Paint(dc);}finally{NativeLab.EndPaint(h,ref paint);}return 0;}
        if(m==0x318){Paint((nint)w);return 0;}
        if(m==0x10){NativeLab.Destroy(h);return 0;}
        if(m==2){Views.Remove(h);closed=true;window=0;return 0;}
        return NativeLab.Default(h,m,w,l);
    }
    private static string Raw(long value)=>value.ToString(CultureInfo.InvariantCulture);
    private void Apply(RagdollLabSession target,int id)
    {
        switch(id)
        {
            case PauseId:target.Pause(!target.Paused);break;
            case StepId:target.Pause(true);target.Execute("step","1");break;
            case Step32Id:target.Pause(true);target.Execute("step","32");break;
            case ResetId:target.Reset();break;
            case PhysicsId:target.Execute("ragdoll-physics");target.Pause(true);break;
            case RecoveryId:target.Execute("ragdoll-recovery");target.Pause(true);break;
            case BlendId:
                target.Execute("ragdoll-blend",Raw(Math.Min(Fix64.Scale,checked(target.Game.RecoveryWeight.Raw+Fix64.Scale/4))));break;
            case AnimationId:target.Execute("ragdoll-animation");target.Pause(true);break;
            case LoadId:target.Load(ReadSave());break;
            case BoneId:target.SelectNextBone();break;
            case ShiftId:target.Execute("ragdoll-animation-shift",Raw(Fix64.Scale/4),"0","0");break;
            case RagdollHitId:target.Execute("ragdoll-hit");break;
            case BoxHitId:target.Execute("box-hit");break;
            default:throw new InvalidDataException("LAB_RAGDOLL_ACTION");
        }
    }
    private void Action(int id)
    {
        long before=session.Game.Tick;string name=id switch{PauseId=>"pause/run",StepId=>"step",Step32Id=>"step32",ResetId=>"reset",PhysicsId=>"physics",RecoveryId=>"recovery",BlendId=>"blend",AnimationId=>"animation",SaveId=>"save",LoadId=>"load",InspectId=>"inspect",BoneId=>"bone-next",ShiftId=>"animation-shift",RagdollHitId=>"ragdoll-hit",BoxHitId=>"box-hit",_=>"unknown"};
        if(name=="unknown")return;
        try
        {
            if(uncertain&&id is not(SaveId or InspectId))throw new InvalidOperationException("LAB_RAGDOLL_CAPTURE_UNCERTAIN_RESTART");
            if(id==SaveId)WriteAtomic("session.phylab",session.Save());
            else if(id==InspectId)WriteInspect();
            else Render(target=>Apply(target,id));
            scheduled=clock.Elapsed.TotalSeconds;suspended=uncertain;failure=null;
            logging.Record(new(id,name,before,session.Game.Tick,true,null));Refresh();NativeLab.Invalidate(window,0,0);NativeLab.Update(window);
        }
        catch(Exception error)
        { suspended=true;scheduled=clock.Elapsed.TotalSeconds;failure=error.Message;logging.Record(new(id,name,before,session.Game.Tick,false,error.Message));Refresh(); }
    }
    private void Render(Action<RagdollLabSession> action)
    {
        try { var pixels=RagdollLabCapture.Apply(session,action,build,capture.PrepareFrame);rgba=pixels.Rgba;bgra=pixels.Bgra;frames++; }
        catch(LabCaptureExchangeException error){uncertain|=error.Uncertain;throw;}
    }
    private void Refresh()
    {
        var game=session.Game;var selected=game.WorldBoneStates.Single(b=>b.BoneId==session.SelectedBoneId);
        var binding=game.BoneBindings.Single(b=>b.BoneId==session.SelectedBoneId);var world=game.Physics;var joints=world.JointDiagnostics;
        string vector(PhysicsVector3 v)=>$"{v.XRaw}, {v.YRaw}, {v.ZRaw}";
        var fields=game.Mixed?game.Inspect().SelectMany(entity=>entity.Fields).ToArray():[];
        string mixedField(string name)=>fields.Single(field=>field.Name==name).Value;
        string mixed=game.Mixed?$"\r\nECS Tick {mixedField("Mixed.ecsTick")} | workers {mixedField("Mixed.workerCount")}\r\nBox contacts {mixedField("Mixed.boxContacts")} | pending hits {mixedField("Mixed.pendingImpulses")}":"";
        NativeLab.Text(hud,$"Game Tick {game.Tick} | numeric Tick {game.PhysicsTick}\r\nMode {game.Mode} | {(session.Paused?"PAUSED":"RUNNING")}\r\nGeneration {game.SimulationGeneration} | {(game.Coupled?"coupled tree position64":"discrete position64")}\r\nBones {game.BoneBindings.Length} / bodies {world.Bodies.Length} / joints {joints.Length}\r\nRecovery weight raw {game.RecoveryWeight.Raw}\r\nSelected bone {selected.BoneId} / parent {binding.ParentBoneId} / Body {binding.BodyId}\r\nBone world position raw\r\n{vector(selected.WorldPose.Position)}\r\nBone origin velocity raw\r\n{vector(selected.WorldLinearVelocity)}\r\nJoint maximum anchor error raw {(joints.Length==0?0:joints.Max(j=>j.AnchorErrorRaw))}\r\n{session.SaveMagic} contains complete Game + pause + selection{mixed}\r\nLog {logging.Level.ToString().ToLowerInvariant()} / retained {logging.Events.Count}\r\nNumeric fixed poses feed the test skin in one direction.");
        foreach(var pair in controls)NativeLab.Enable(pair.Value,uncertain&&pair.Key is not(SaveId or InspectId)?0:1);
        NativeLab.Enable(controls[PhysicsId],!uncertain&&game.Mode==RagdollPoseMode.Animation?1:0);
        NativeLab.Enable(controls[RecoveryId],!uncertain&&game.Mode==RagdollPoseMode.Physics?1:0);
        NativeLab.Enable(controls[BlendId],!uncertain&&game.Mode==RagdollPoseMode.Recovery&&game.RecoveryWeight.Raw<Fix64.Scale?1:0);
        NativeLab.Enable(controls[AnimationId],!uncertain&&game.Mode==RagdollPoseMode.Recovery&&game.RecoveryWeight==Fix64.One?1:0);
        NativeLab.Enable(controls[ShiftId],!uncertain&&game.Mode==RagdollPoseMode.Animation?1:0);
        if(game.Mixed){NativeLab.Enable(controls[RagdollHitId],!uncertain&&game.Mode==RagdollPoseMode.Physics?1:0);NativeLab.Enable(controls[BoxHitId],!uncertain&&game.Mode==RagdollPoseMode.Physics?1:0);}
        string guidance=game.Mixed?"Physics: map animation pose into the shared World.\r\nHit controls queue impulses for the next Step.\r\nRecovery blends bones while boxes and ECS keep moving.\r\nSave/Load preserves the complete shared owner.":"Physics: transfer fixed animation pose and velocity.\r\nRecovery: freeze physics, then Blend +1/4 and Animation.\r\nSave/Load includes mid-recovery state and selection.\r\nInspect JSON writes raw bones, COMs and joint diagnostics.";
        NativeLab.Text(status,failure is null?guidance:(uncertain?"Capture uncertain; restart required. Save/Inspect remain available.\r\n":"Operation rejected; complete committed Game retained.\r\n")+failure);
    }
    private void WriteAtomic(string name,byte[] bytes)
    { string path=Path.Combine(output,name),pending=path+".pending";File.WriteAllBytes(pending,bytes);File.Move(pending,path,true); }
    internal void SaveLatest()=>WriteAtomic("latest.phylab",session.Save());
    private byte[] ReadSave()
    { string path=Path.Combine(output,"session.phylab");var info=new FileInfo(path);if(info.Length is <53 or >RagdollLabSession.MaximumSaveBytes)throw new InvalidDataException("LAB_RAGDOLL_SAVE_SIZE");return File.ReadAllBytes(path); }
    private void WriteInspect()=>RagdollLabProgram.WriteInspect(Path.Combine(output,"inspect.json"),session);
    private void Paint(nint dc)
    {
        if(bgra.Length==0)return;paintCalls++;var info=new NativeLab.BitmapInfo{Size=40,Width=256,Height=-256,Planes=1,Bits=32,ImageBytes=256*256*4};NativeLab.StretchMode(dc,3);
        fixed(byte* bytes=bgra)NativeLab.Stretch(dc,12,136,512,512,0,0,256,256,bytes,ref info,0,0x00cc0020);
    }
    private void Pump()
    {
        while(NativeLab.Peek(out var message,0,0,0,1)!=0)
        {
            if(message.Id==0x100)
            {
                int key=(int)message.WParam;int id=key switch{32=>PauseId,78=>StepId,82=>ResetId,80=>PhysicsId,66=>RecoveryId,65=>AnimationId,83=>SaveId,76=>LoadId,68=>InspectId,9=>BoneId,_=>0};
                if(key==27){NativeLab.Send(window,0x10,0,0);continue;}if(id!=0){Action(id);continue;}
            }
            NativeLab.Translate(ref message);NativeLab.Dispatch(ref message);
        }
    }
    internal void Run()
    {
        scheduled=clock.Elapsed.TotalSeconds;
        while(!closed)
        {
            Pump();double now=clock.Elapsed.TotalSeconds;
            if(session.Paused||suspended||uncertain)scheduled=now;
            else if(now-scheduled>=1d/64)
            {
                try { Render(target=>target.Execute("step","1"));logging.Record(new(StepId,"step",session.Game.Tick-1,session.Game.Tick,true,null));Refresh();NativeLab.Invalidate(window,0,0);NativeLab.Update(window);scheduled=clock.Elapsed.TotalSeconds; }
                catch(Exception error){suspended=true;failure=error.Message;Refresh();}
            }
            Thread.Sleep(1);
        }
    }
    internal LabWindowObservation Smoke()
    {
        if(session.Game.Mixed)return MixedSmoke();
        Pump();Click(ShiftId);Click(BoneId);Click(PhysicsId);Click(SaveId);byte[] entering=session.Save();Click(StepId);Click(LoadId);
        if(!entering.AsSpan().SequenceEqual(session.Save()))throw new InvalidDataException("LAB_RAGDOLL_PHYSICS_LOAD");
        for(int i=0;i<8;i++)Click(StepId);Capture("ragdoll-physics-window.png");
        Click(RecoveryId);Click(BlendId);Click(SaveId);byte[] mid=session.Save();Click(BlendId);Click(LoadId);
        if(!mid.AsSpan().SequenceEqual(session.Save())||session.Game.Mode!=RagdollPoseMode.Recovery||session.Game.RecoveryWeight.Raw!=Fix64.Scale/4)throw new InvalidDataException("LAB_RAGDOLL_RECOVERY_LOAD");
        Click(InspectId);Click(BlendId);Click(BlendId);Click(BlendId);Click(AnimationId);Capture("ragdoll-animation-window.png");
        if(session.Game.Mode!=RagdollPoseMode.Animation||logging.Events.Any(e=>!e.Applied))throw new InvalidDataException("LAB_RAGDOLL_SMOKE_ACTION");
        SaveLatest();PngCapture.Write(Path.Combine(output,"gpu-final.png"),rgba,256,256);
        NativeLab.Send(window,0x10,0,0);Pump();if(!closed)throw new InvalidOperationException("LAB_RAGDOLL_CLOSE");Dispose();return Observation();
    }
    private LabWindowObservation MixedSmoke()
    {
        bool converged=session.Game.Converged,coupled=session.Game.Coupled;
        Pump();Click(BoneId);Click(PhysicsId);Click(BoxHitId);Click(RagdollHitId);Click(SaveId);byte[] pending=session.Save();
        Click(StepId);Click(LoadId);if(!pending.AsSpan().SequenceEqual(session.Save())||session.Game.Converged!=converged||session.Game.Coupled!=coupled)throw new InvalidDataException("LAB_MIXED_RAGDOLL_PENDING_LOAD");
        Click(Step32Id);Click(Step32Id);Capture("ragdoll-mixed-physics-window.png");
        var fields=session.Game.Inspect().SelectMany(entity=>entity.Fields).ToArray();
        if(long.Parse(fields.Single(field=>field.Name=="Mixed.boxContacts").Value,CultureInfo.InvariantCulture)<=0)throw new InvalidDataException("LAB_MIXED_RAGDOLL_CONTACTS");
        Click(RecoveryId);Click(BlendId);Click(SaveId);byte[] mid=session.Save();long physical=session.Game.PhysicsTick;
        Click(StepId);if(session.Game.PhysicsTick!=physical+1)throw new InvalidDataException("LAB_MIXED_RAGDOLL_RECOVERY_TICK");
        Click(LoadId);if(!mid.AsSpan().SequenceEqual(session.Save())||session.Game.Converged!=converged||session.Game.Coupled!=coupled)throw new InvalidDataException("LAB_MIXED_RAGDOLL_RECOVERY_LOAD");
        Click(InspectId);Click(BlendId);Click(BlendId);Click(BlendId);Click(AnimationId);physical=session.Game.PhysicsTick;Click(StepId);
        if(session.Game.Mode!=RagdollPoseMode.Animation||session.Game.Converged!=converged||session.Game.Coupled!=coupled||session.Game.PhysicsTick!=physical+1||logging.Events.Any(e=>!e.Applied))throw new InvalidDataException("LAB_MIXED_RAGDOLL_SMOKE_ACTION");
        Capture("ragdoll-animation-window.png");SaveLatest();PngCapture.Write(Path.Combine(output,"gpu-final.png"),rgba,256,256);
        NativeLab.Send(window,0x10,0,0);Pump();if(!closed)throw new InvalidOperationException("LAB_RAGDOLL_CLOSE");Dispose();return Observation();
    }
    private void Click(int id)
    {
        long count=logging.TotalEvents;NativeLab.Send(window,0x111,(nuint)id,controls[id]);Pump();
        if(logging.TotalEvents!=count+1||failure is not null)throw new InvalidOperationException($"LAB_RAGDOLL_ACTION_FAILED: {id}, {failure}");
    }
    private void Capture(string name)
    {
        if(NativeLab.WindowRect(window,out var rect)==0)throw new InvalidOperationException("LAB_RAGDOLL_CAPTURE_RECT");
        int width=checked(rect.Right-rect.Left),height=checked(rect.Bottom-rect.Top);if(width is <1 or >2048||height is <1 or >2048)throw new InvalidOperationException("LAB_RAGDOLL_CAPTURE_SIZE");
        var info=new NativeLab.BitmapInfo{Size=40,Width=width,Height=-height,Planes=1,Bits=32,ImageBytes=checked((uint)(width*height*4))};
        nint dc=NativeLab.CreateDc(0),bitmap=0,old=0;
        try
        {
            if(dc==0)throw new InvalidOperationException("LAB_RAGDOLL_CAPTURE_DC");bitmap=NativeLab.CreateBitmap(dc,ref info,0,out nint bits,0,0);if(bitmap==0||bits==0)throw new InvalidOperationException("LAB_RAGDOLL_CAPTURE_BITMAP");old=NativeLab.SelectObject(dc,bitmap);
            NativeLab.Send(window,0x317,(nuint)dc,0x1e);NativeLab.Flush();byte[] pixels=new byte[width*height*4];Marshal.Copy(bits,pixels,0,pixels.Length);
            for(int i=0;i<pixels.Length;i+=4){(pixels[i],pixels[i+2])=(pixels[i+2],pixels[i]);pixels[i+3]=255;}
            PngCapture.Write(Path.Combine(output,name),pixels,width,height);screenshotHash=Convert.ToHexStringLower(SHA256.HashData(pixels));
        }
        finally { if(old!=0)NativeLab.SelectObject(dc,old);if(bitmap!=0)NativeLab.DeleteObject(bitmap);if(dc!=0)NativeLab.DeleteDc(dc); }
    }
    internal LabWindowObservation Observation()=>new(Environment.ProcessId,handle,visible,frames,paintCalls,screenshotHash,Convert.ToHexStringLower(SHA256.HashData(rgba)),logging.Events.ToArray(),capture.Resources(),capture.DeviceInfo,failure,capture.Observations);
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        try { if(window!=0)NativeLab.Destroy(window); }
        finally
        {
            try { capture.Dispose();if(capture.Resources().Live!=0||capture.Resources().AllocationBytes!=0)throw new InvalidOperationException("LAB_RAGDOLL_NATIVE_LIVE"); }
            finally { if(registered){NativeLab.Unregister(className,instance);registered=false;}GC.KeepAlive(procedure); }
        }
    }
}
