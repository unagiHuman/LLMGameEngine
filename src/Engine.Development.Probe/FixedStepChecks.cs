using System.Globalization;
using Engine.Development;

namespace Engine.Development.Probe;

internal static partial class Program
{
    // CPU host ownership checks. A synthetic Game isolates batch publication from
    // physics cost; the Samples.PhysicsController acceptance exercises real physics.
    private static void FixedStepChecks()
    {
        CoreFixedStepChecks();
        foreach(int count in new[]{1,8,32})using(var code=new FakeCode())
        {
            string name="fixed-step-exact-"+count.ToString(CultureInfo.InvariantCulture);
            string path=Path.Combine(output,name);Directory.CreateDirectory(path);
            var initial=Initial().Prepare(new("queue",["7"]),Logic1).Prepare(new("play",[]),Logic1);
            var manual=initial;for(int i=0;i<count;i++)manual=manual.Prepare(new("step",[]),Logic1);
            int captures=0;
            var runner=new DevelopmentRunner(initial,code,(_,_,_)=>{captures++;return [];},path,"probe-build","probe-runtime",DevelopmentLogLevel.Play);
            var ready=runner.Ready();var batch=runner.Execute(new(1,"fixed-step",[count.ToString(CultureInfo.InvariantCulture)]));
            var reply=DevelopmentRunner.ReadReply(batch);
            Check(name+".accepted",reply.Status=="ok"&&reply.Tick==count&&reply.RunMode=="playing");
            Equal(name+".manual-full-checkpoint-exact",batch.State,manual.Save());
            Equal(name+".strict-replay-load-exact",DevelopmentOwner.Load(batch.State,new FakeGame(),Logic1).Save(),batch.State);
            Equal(name+".published-checkpoint",Disk(name),batch.State);
            Check(name+".one-final-capture",captures==2);
            Check(name+".pending-applied-once",Game(runner.Owner).Value==count+6&&Game(runner.Owner).Pending is null);
            Equal(name+".ready-held",ready.State,initial.Save());
        }

        using(var code=new FakeCode())
        {
            const string name="fixed-step-refusal";string path=Path.Combine(output,name);Directory.CreateDirectory(path);
            int captures=0;
            var runner=new DevelopmentRunner(Initial(),code,(_,_,_)=>{captures++;return [];},path,"probe-build","probe-runtime",DevelopmentLogLevel.Play);
            var ready=runner.Ready();var paused=runner.Execute(new(1,"fixed-step",["1"]));
            Check(name+".paused-rejected",DevelopmentRunner.ReadReply(paused).Status=="rejected");
            Equal(name+".paused-save-held",paused.State,ready.State);
            var manual=runner.Execute(new(2,"step",[]));
            Check(name+".manual-paused-step-remains",DevelopmentRunner.ReadReply(manual).Tick==1&&DevelopmentRunner.ReadReply(manual).RunMode=="paused");
            var play=runner.Execute(new(3,"play",[]));int beforeCaptures=captures,sequence=3;
            string[][] invalid=[[],["0"],["33"],["-1"],["01"],["+1"],["1 "],["one"],["2147483648"],["1","2"]];
            for(int i=0;i<invalid.Length;i++)
            {
                var rejected=runner.Execute(new(++sequence,"fixed-step",invalid[i]));
                Check(name+".argument-rejected-"+i,DevelopmentRunner.ReadReply(rejected).Status=="rejected");
                Equal(name+".argument-save-held-"+i,rejected.State,play.State);
            }
            var source=runner.Execute(new(++sequence,"fixed-step",["1"],Source1));
            Check(name+".source-rejected",DevelopmentRunner.ReadReply(source).Status=="rejected");
            Equal(name+".source-save-held",source.State,play.State);
            var restored=runner.Execute(new(++sequence,"fixed-step",["1"]),play.State);
            Check(name+".restore-payload-rejected",DevelopmentRunner.ReadReply(restored).Status=="rejected");
            Equal(name+".restore-payload-save-held",restored.State,play.State);
            Check(name+".no-refused-capture",captures==beforeCaptures);
            Equal(name+".disk-held",Disk(name),play.State);
            Check(name+".reusable",DevelopmentRunner.ReadReply(runner.Execute(new(++sequence,"fixed-step",["1"]))).Tick==2);
        }

        using(var code=new FakeCode())
        {
            const string name="fixed-step-late-failure";string path=Path.Combine(output,name);Directory.CreateDirectory(path);
            var observations=new FixedStepObservations();var owner=new DevelopmentOwner(new FailingStepGame(observations),Source1).Prepare(new("play",[]),Logic1);
            int captures=0;
            var runner=new DevelopmentRunner(owner,code,(_,_,_)=>{captures++;return [];},path,"probe-build","probe-runtime",DevelopmentLogLevel.Play);
            var ready=runner.Ready();var rejected=runner.Execute(new(1,"fixed-step",["8"]));var reply=DevelopmentRunner.ReadReply(rejected);
            Check(name+".third-step-executed-before-refusal",observations.Attempts==3);
            Check(name+".refused",reply.Status=="rejected"&&reply.Code=="fixture-fixed-step-third-tick");
            Equal(name+".complete-owner-held",rejected.State,ready.State);
            Equal(name+".image-held",rejected.Image,ready.Image);
            Equal(name+".disk-held",Disk(name),ready.State);
            Check(name+".no-candidate-capture",captures==1);
            var accepted=runner.Execute(new(2,"fixed-step",["2"]));
            Check(name+".can-continue-from-old-tick",DevelopmentRunner.ReadReply(accepted).Tick==2&&observations.Attempts==5);
        }

        using(var code=new FakeCode())
        {
            const string name="fixed-step-isolated-capture-failure";string path=Path.Combine(output,name);Directory.CreateDirectory(path);
            var capture=new CaptureFixture();var owner=Initial().Prepare(new("play",[]),Logic1);
            var runner=new DevelopmentRunner(owner,code,capture,path,"probe-build","probe-runtime",DevelopmentLogLevel.Play);
            var ready=runner.Ready();capture.FailCapture=true;
            var rejected=runner.Execute(new(1,"fixed-step",["8"]));var reply=DevelopmentRunner.ReadReply(rejected);
            Check(name+".refused",reply.Status=="rejected"&&reply.Code=="fixture-isolated-capture");
            Equal(name+".complete-owner-held",rejected.State,ready.State);
            Equal(name+".image-held",rejected.Image,ready.Image);
            Equal(name+".disk-held",Disk(name),ready.State);
            Check(name+".candidate-aborted",capture.Aborts==1&&capture.AcceptedTick==0&&capture.Commits==1);
            capture.FailCapture=false;var accepted=runner.Execute(new(2,"fixed-step",["8"]));
            Check(name+".retry-from-old-tick",DevelopmentRunner.ReadReply(accepted).Tick==8&&capture.AcceptedTick==8&&capture.Commits==2);
            var manual=owner;for(int i=0;i<8;i++)manual=manual.Prepare(new("step",[]),Logic1);
            Equal(name+".retry-manual-checkpoint-exact",accepted.State,manual.Save());
        }
    }

    private sealed class FixedStepObservations { internal int Attempts; }
    private sealed class FailingStepGame(FixedStepObservations observations):IDevelopmentGame
    {
        private FakeGame game=new();
        public string Profile=>game.Profile;
        public string Contract=>game.Contract;
        public int TickHz=>game.TickHz;
        public long Tick=>game.Tick;
        public byte[] Save()=>game.Save();
        public IDevelopmentGame Load(byte[] bytes)=>new FailingStepGame(observations){game=(FakeGame)game.Load(bytes)};
        public void Execute(DevelopmentCommand command,Func<long,long,long> logic)
        {
            game.Execute(command,logic);
            if(command.Action=="step")
            {
                observations.Attempts++;
                if(game.Tick==3)throw new InvalidOperationException("fixture-fixed-step-third-tick");
            }
        }
        public DevelopmentEntity[] Inspect()=>game.Inspect();
    }
}
