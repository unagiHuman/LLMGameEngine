using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

namespace Samples.PhysicsWalk;

internal static partial class Program
{
    private const long S=Fix64.Scale;
    private static void Record(string label,PhysicsWalkGame game)
    {
        var result=game.LastStep;
        States.Add(label+"\t"+game.Tick+"\t"+Convert.ToBase64String(game.Save())+"\t"+Convert.ToBase64String(game.StateBytes)+"\t"+
            string.Join(';',(result?.TriggerEvents??[]).Select(e=>$"{e.Tick},{e.EntityA},{e.EntityB},{e.ColliderA},{e.ColliderB},{(uint)e.Kind}"))+"\t"+
            string.Join(';',(result?.Controller.Hits??[]).Select(h=>h.ToString())));
    }
    private static void RejectHeld(string name,PhysicsWalkGame game,Action action)
    {
        var before=game.Save();bool rejected=false;try{action();}catch(Exception e)when(e is InvalidDataException or RigidBodyException or OverflowException){rejected=true;}
        Check(name,rejected&&before.AsSpan().SequenceEqual(game.Save()),"Invalid candidate retains complete game State, pending and applied tape.");
    }
    private static void PrepareDirect(PhysicsSession s,CapsuleControllerInput input)
    {
        if(s.PendingInput is null)s.SetInput(s.ControllerEntity,input);
        if(s.PendingKinematicTargets.Length==0){var floor=s.GetPose(PhysicsWalkScene.FloorEntity);s.SetKinematicTargets([new(floor.EntityId,floor.Position+new PhysicsVector3(s.Tick<32?S/128:0,0,0),floor.Orientation)]);}
    }
    private static void Verify(string build,string output)
    {
        var game=new PhysicsWalkGame();var direct=PhysicsWalkScene.CreateSession();
        game.QueueInput(PhysicsWalkScene.ScriptedInput(0));game.QueueJump();game.QueueFloor();
        Check("real-pending",game.PendingCount==2&&game.TapeCount==0&&game.Session.PendingInput?.Input.Jump==true,"Accepted game actions remain nested pending until Step.");
        var pending=game.Save();var loaded=PhysicsWalkGame.Load(pending);
        Check("pending-load-replay",pending.AsSpan().SequenceEqual(loaded.Save())&&loaded.Replay()&&pending.AsSpan().SequenceEqual(loaded.Save()),"Full pending survives Load and Replay.");
        var clone=game.Session;clone.SetInput(clone.ControllerEntity,new(default));Check("session-isolation",pending.AsSpan().SequenceEqual(game.Save()),"Public Session is an independent owned copy.");
        RejectHeld("invalid-input-held",game,()=>game.QueueInput(new(new(0,1,0))));
        game=new();bool enter=false,exit=false,stepped=false;long carry=0;Record("initial",game);
        for(int i=0;i<80;i++)
        {
            var input=PhysicsWalkScene.ScriptedInput(game.Tick);game.QueueInput(input);PrepareDirect(direct,input);var expected=direct.Step();var actual=game.Step();
            Check("direct-api-"+i,game.StateBytes.AsSpan().SequenceEqual(direct.Save())&&actual.Poses.SequenceEqual(expected.Poses)&&actual.TriggerEvents.SequenceEqual(expected.TriggerEvents)&&actual.Controller.Hits.SequenceEqual(expected.Controller.Hits),"Direct public API and game ownership produce identical raw State/pose/events/Hit.");
            Check("applied-records-"+i,game.TapeCount==2*(i+1)&&game.PendingCount==0,"Only successful Tick commits both Input/Target records.");
            enter|=actual.TriggerEvents.Any(e=>e.ColliderA==1&&e.ColliderB==150&&e.Kind==TriggerEventKind.Enter);exit|=actual.TriggerEvents.Any(e=>e.ColliderA==1&&e.ColliderB==150&&e.Kind==TriggerEventKind.Exit);stepped|=actual.Controller.State.Stepped;carry+=actual.Controller.State.Carry.XRaw;Record("walk",game);
        }
        Check("carry-step-trigger-goal",enter&&exit&&stepped&&carry==S/4&&game.GoalReached&&game.Session.GroundEntity==PhysicsWalkScene.StepEntity,"Capsule receives exact 25cm carry, crosses trigger and climbs 6.25cm step.");
        var presentation=new PhysicsWalkPresentation(build);var save=game.Save();var frame=presentation.Frame(game);frame.Scene.Validate();
        foreach(uint id in new uint[]{1,100,101,102})
        {var pose=game.Session.GetPose(PhysicsWalkScene.Entity(id));var instance=frame.Scene.Instances.Single(i=>i.SourceEntityId==PhysicsWalkPresentation.Source(id));var p=instance.World.Translation;Check("owned-pose-render-"+id,Math.Abs(p.X-(double)pose.Position.XRaw/S)<1e-6&&Math.Abs(p.Y-(double)pose.Position.YRaw/S)<1e-6&&Math.Abs(p.Z-(double)pose.Position.ZRaw/S)<1e-6,"Game-authored public Scene is derived from Entity pose with UUID provenance.");}
        frame.Scene.Instances[0]=frame.Scene.Instances[0] with{World=System.Numerics.Matrix4x4.Identity};Check("render-one-way",save.AsSpan().SequenceEqual(game.Save()),"Rendering copies cannot mutate authoritative physics.");
        game.QueueInput(new(new(S/64,0,0)));game.QueueJump();game.QueueFloor();save=game.Save();
        var corrupt=(byte[])save.Clone();corrupt[24]^=1;RejectHeld("hash-held",game,()=>game.Restore(corrupt));
        foreach(int offset in new[]{8,12,16,20})
        {var bad=(byte[])save.Clone();BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(offset),uint.MaxValue);Rehash(bad);RejectHeld("rehashed-header-"+offset,game,()=>game.Restore(bad));}
        int initial=BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(16)),current=BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(20)),tape=24+initial+current;
        foreach(int offset in new[]{tape,tape+8,tape+16,tape+20,tape+56})
        {var bad=(byte[])save.Clone();bad[offset]^=64;Rehash(bad);RejectHeld("rehashed-tape-"+(offset-tape),game,()=>game.Restore(bad));}
        var terminal=(byte[])save.Clone();int nested=24+initial;int bindings=BinaryPrimitives.ReadInt32LittleEndian(terminal.AsSpan(nested+44));int controller=nested+52+40*bindings;int controllerLength=BinaryPrimitives.ReadInt32LittleEndian(terminal.AsSpan(nested+48));
        BinaryPrimitives.WriteInt64LittleEndian(terminal.AsSpan(controller+199),1);SHA256.HashData(terminal.AsSpan(controller,controllerLength-32)).CopyTo(terminal.AsSpan(controller+controllerLength-32));SHA256.HashData(terminal.AsSpan(nested,current-32)).CopyTo(terminal.AsSpan(nested+current-32));Rehash(terminal);RejectHeld("rehashed-nested-input-y",game,()=>game.Restore(terminal));
        var last=game.LastStep!.Value;last.Poses[0]=default;Check("last-result-isolation",save.AsSpan().SequenceEqual(game.Save())&&game.LastStep!.Value.Poses[0].EntityId.IsValid,"Returned result arrays are isolated.");
        var equivalent=new PhysicsWalkGame();equivalent.QueueJump();equivalent.Step();equivalent.Step();var alternate=equivalent.Save();
        int alternateTape=24+BinaryPrimitives.ReadInt32LittleEndian(alternate.AsSpan(16))+BinaryPrimitives.ReadInt32LittleEndian(alternate.AsSpan(20));alternate[alternateTape+193+80]=1;Rehash(alternate);
        Check("legal-equivalent-history",PhysicsWalkGame.Load(alternate).StateBytes.AsSpan().SequenceEqual(equivalent.StateBytes),"A legal ineffective airborne Jump history is consistent; save is not a signed history.");
        // A failed controller step after a legal pending displacement must retain that pending command and the journal.
        var failureGame=new PhysicsWalkGame();failureGame.QueueFloorTarget(new(S/8,S/8,0));failureGame.QueueInput(new(new(S/64,0,0)));RejectHeld("step-late-failure",failureGame,()=>failureGame.Step());
        var jumper=PhysicsWalkGame.Load(save);jumper.Step();Check("jump-flight",jumper.Session.Controller.State.VerticalSpeedRaw>0&&!jumper.Session.Controller.State.Grounded,"Jump command reaches controller.");
        for(int i=0;i<96;i++){jumper.Step();Record("jump",jumper);}Check("jump-land",jumper.Session.Controller.State.Grounded,"Jump returns to terrain.");
        ResumeCase(output,false);ResumeCase(output,true);
    }
    private static void Rehash(byte[] bytes)=>SHA256.HashData(bytes.AsSpan(0,bytes.Length-32)).CopyTo(bytes.AsSpan(bytes.Length-32));
    private static PhysicsWalkGame ResumeFixture(bool stage)
    {
        var game=new PhysicsWalkGame();
        if(stage){for(int i=0;i<320&&game.Session.Controller.State.StepProgress is null;i++){game.QueueInput(new(new(S/256,0,0)));game.Step();}Check("stage-entered",game.Session.Controller.State.StepProgress is not null,"Slow walk enters certified step path.");game.QueueInput(new(new(S/256,0,0)));game.QueueFloor(false);}
        else{for(int i=0;i<8;i++){game.QueueInput(PhysicsWalkScene.ScriptedInput(game.Tick));game.Step();}game.QueueInput(PhysicsWalkScene.ScriptedInput(game.Tick));game.QueueJump();game.QueueFloor();}
        return game;
    }
    private static void Advance(PhysicsWalkGame game,bool stage)
    {if(game.Session.PendingInput is null)game.QueueInput(stage?new(new(S/256,0,0)):PhysicsWalkScene.ScriptedInput(game.Tick));game.Step();Record("resume",game);}
    private static void ResumeCase(string output,bool stage)
    {
        var game=ResumeFixture(stage);var saved=game.Save();string name=stage?"stage":"normal";File.WriteAllBytes(Path.Combine(output,name+"-resume.phywalk"),saved);
        var resumed=PhysicsWalkGame.Load(saved);Check(name+"-pending-two",resumed.PendingCount==2&&saved.AsSpan().SequenceEqual(resumed.Save()),"Snapshot contains real input and floor pending.");int start=States.Count;
        for(int i=0;i<128;i++){Advance(game,stage);if(resumed.Session.PendingInput is null)resumed.QueueInput(stage?new(new(S/256,0,0)):PhysicsWalkScene.ScriptedInput(resumed.Tick));resumed.Step();Check(name+"-resume-"+i,game.Save().AsSpan().SequenceEqual(resumed.Save())&&game.LastStep!.Value.TriggerEvents.SequenceEqual(resumed.LastStep!.Value.TriggerEvents),"All game State/journal and mapped events remain identical.");}
        if(stage)Check("stage-completed",game.Session.Controller.State.StepProgress is null&&game.Session.GroundEntity==PhysicsWalkScene.StepEntity,"Slow step path completes after continuation.");
        File.WriteAllLines(Path.Combine(output,name+"-expected.tsv"),States.Skip(start));File.WriteAllBytes(Path.Combine(output,name+"-final.phywalk"),game.Save());
        var final=game.Save();game.Replay();Check(name+"-replay",final.AsSpan().SequenceEqual(game.Save()),"Applied journal replays complete State.");
    }
    private static void Resume(string path,string domain,string output)
    {var info=new FileInfo(path);if(!info.Exists||info.Length>PhysicsWalkGame.MaximumSaveBytes)throw new InvalidDataException("WALK_SAVE_SIZE");var game=PhysicsWalkGame.Load(File.ReadAllBytes(path));for(int i=0;i<128;i++)Advance(game,domain=="stage");File.WriteAllBytes(Path.Combine(output,"final.phywalk"),game.Save());Check("separate-pid-128",States.Count==128,"128 complete game snapshots and mapped event rows.");}
}
