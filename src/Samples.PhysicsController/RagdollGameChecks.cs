using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Development;
using Engine.Physics.Session;

namespace Samples.PhysicsController;

internal static class RagdollGameChecks
{
    internal static int Run(string[] args)
    {
        string output=args.SkipWhile(a=>a!="--output").Skip(1).First();if(Path.Exists(output))throw new ArgumentException("Output must be new.");Directory.CreateDirectory(output);
        var checks=new List<string>();void Check(string name,bool ok){if(!ok)throw new DevelopmentException(name);checks.Add(name);}
        long Logic(long s,long d)=>checked(s+d);var game=new RagdollGame();var initial=game.Save();
        Check("game-initial-animation-map15",game.Mode==RagdollPoseMode.Animation&&game.Inspect().Length==16&&game.WorldBoneStates.Length==15);
        Check("game-complete-canonical-roundtrip",initial.AsSpan().SequenceEqual(RagdollGame.FromSave(initial).Save()));
        game.Execute(new("step",[]),Logic);game.Execute(new("ragdoll-physics",[]),Logic);game.Execute(new("step",["2"]),Logic);
        Check("game-clock-independent-generation-clock",game.Tick==3&&game.PhysicsTick==2&&game.SimulationGeneration==1&&game.Score==3);
        var checkpoint=game.Save();var next=RagdollGame.FromSave(checkpoint);game.Execute(new("step",[]),Logic);next.Execute(new("step",[]),Logic);
        Check("game-restored-warm-suffix-exact",game.Save().AsSpan().SequenceEqual(next.Save()));
        var clone=game.Bridge;clone.BeginRecovery();Check("game-bridge-read-independent",game.Mode==RagdollPoseMode.Physics);
        byte[] before=game.Save();try{game.Execute(new("ragdoll-animation",[]),Logic);throw new Exception("Expected rejection");}catch(Engine.Physics.RigidBodyException){}
        Check("game-mode-rejection-atomic",before.AsSpan().SequenceEqual(game.Save()));
        game.Execute(new("ragdoll-recovery",[]),Logic);game.Execute(new("ragdoll-blend",[(Fix64.Scale/2).ToString()]),Logic);
        var recovering=game.Save();Check("game-recovery-roundtrip-exact",recovering.AsSpan().SequenceEqual(RagdollGame.FromSave(recovering).Save()));
        game.Execute(new("ragdoll-blend",[Fix64.Scale.ToString()]),Logic);game.Execute(new("ragdoll-animation",[]),Logic);game.Execute(new("ragdoll-physics",[]),Logic);
        Check("game-reentry-generation2-keeps-game-clock",game.Tick==4&&game.PhysicsTick==0&&game.SimulationGeneration==2);
        var owner=new DevelopmentOwner(new RagdollGame(),"test source");
        for(int i=0;i<66;i++)owner=owner.Prepare(new("step",[]),Logic);
        Check("game-host-checkpoint-rebase64",owner.Control.Version==2&&owner.Control.Branches.Length==1&&owner.Control.Branches[0].Commands.Length==2&&owner.Game.Tick==66);
        Check("game-host-replay-and-load-exact",owner.Save().AsSpan().SequenceEqual(DevelopmentOwner.Load(owner.Save(),new RagdollGame(),Logic).Save()));
        var changed=owner.PrepareCode("changed source");Check("game-method-preserves-complete-game",owner.Game.Save().AsSpan().SequenceEqual(changed.Game.Save()));
        var frame=new RagdollGamePresentation().Frame(game,new string('a',64));Engine.Rendering.ForwardFrameValidation.Validate(frame);
        Check("game-oneway-skin-ownedstate-unchanged",game.Tick==4&&frame.Scene.Meshes[0].Vertices.Length==360);
        var corrupted=game.Save();corrupted[^1]^=1;bool rejected=false;try{_=RagdollGame.FromSave(corrupted);}catch(DevelopmentException){rejected=true;}Check("game-corrupt-save-rejects",rejected);
        var landing=new RagdollGame();landing.Execute(new("ragdoll-physics",[]),Logic);RagdollGame? resume=null;bool touchedFloor=false;
        for(int i=0;i<128;i++)
        {
            if(i==64){var midpoint=landing.Save();resume=RagdollGame.FromSave(midpoint);File.WriteAllBytes(Path.Combine(output,"landing-midpoint.game"),midpoint);}
            try{landing.Execute(new("step",[]),Logic);resume?.Execute(new("step",[]),Logic);}
            catch(Exception e)
            {
                File.WriteAllBytes(Path.Combine(output,"landing-first-failure.game"),landing.Save());
                using var failed=File.Create(Path.Combine(output,"report.json"));using var failedWriter=new Utf8JsonWriter(failed,new(){Indented=true});failedWriter.WriteStartObject();failedWriter.WriteString("status","failed");failedWriter.WriteNumber("count",checks.Count);failedWriter.WriteNumber("lastAcceptedPhysicsTick",landing.PhysicsTick);failedWriter.WriteString("failure",e.ToString());failedWriter.WriteEndObject();throw;
            }
            touchedFloor|=landing.Bridge.Physics.ContactCache.Any(c=>c.BodyB==10000&&c.NormalImpulseRaw>0);
        }
        Check("game-zero-velocity-floor128-current-controls",touchedFloor&&landing.Tick==128&&landing.PhysicsTick==128);
        Check("game-floor64-midpoint-restored-suffix-exact",resume is not null&&landing.Save().AsSpan().SequenceEqual(resume.Save()));
        File.WriteAllBytes(Path.Combine(output,"landing-final.game"),landing.Save());
        landing.Execute(new("ragdoll-recovery",[]),Logic);landing.Execute(new("ragdoll-blend",[Fix64.Scale.ToString()]),Logic);landing.Execute(new("ragdoll-animation",[]),Logic);
        landing.Execute(new("ragdoll-physics",[]),Logic);landing.Execute(new("step",["8"]),Logic);
        Check("game-landed-recovery-animation-generation2-eight-ticks",landing.Tick==136&&landing.PhysicsTick==8&&landing.SimulationGeneration==2);
        File.WriteAllBytes(Path.Combine(output,"midpoint.game"),checkpoint);File.WriteAllBytes(Path.Combine(output,"recovery.game"),recovering);File.WriteAllBytes(Path.Combine(output,"final.game"),game.Save());
        using var stream=File.Create(Path.Combine(output,"report.json"));using var writer=new Utf8JsonWriter(stream,new(){Indented=true});writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteString("contract",RagdollGame.ContractId);writer.WriteNumber("count",checks.Count);writer.WriteStartArray("checks");foreach(var c in checks)writer.WriteStringValue(c);writer.WriteEndArray();writer.WriteEndObject();return 0;
    }
}
