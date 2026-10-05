using Engine.Development;

namespace Engine.Development.Probe;

internal static partial class Program
{
    private static void StagedCaptureChecks()
    {
        using(var code=new FakeCode())
        {
            var capture=new CaptureFixture();string path=Path.Combine(output,"metadata-before-capture");Directory.CreateDirectory(path);
            var runner=new DevelopmentRunner(new(new MetadataGame(),Source1),code,capture,path,"probe-build","probe-runtime");
            var ready=runner.Ready();byte[] held=Disk("metadata-before-capture");int prepared=capture.Prepares;
            var rejected=runner.Execute(new(1,"set",["91"]));
            Check("staged.metadata-actual-serialization-rejected",DevelopmentRunner.ReadReply(rejected).Code=="DEVELOPMENT_REPLY_SIZE");
            Check("staged.metadata-no-prepare-or-capture",capture.Prepares==prepared&&capture.Captures==1);
            Equal("staged.metadata-full-save-held",rejected.State,held);Equal("staged.metadata-full-image-held",rejected.Image,ready.Image);
            Check("staged.metadata-reusable",DevelopmentRunner.ReadReply(runner.Execute(new(2,"step",[]))).Tick==1);
        }
        foreach(bool invalidImage in new[]{false,true})using(var code=new FakeCode())
        {
            string name=invalidImage?"staged-image-rejected":"staged-capture-rejected";
            var capture=new CaptureFixture();string path=Path.Combine(output,name);Directory.CreateDirectory(path);
            var runner=new DevelopmentRunner(Initial(),code,capture,path,"probe-build","probe-runtime");var ready=runner.Ready();
            capture.FailCapture=!invalidImage;capture.InvalidImage=invalidImage;
            var rejected=runner.Execute(new(1,"step",[]));
            Check(name+".rejected",DevelopmentRunner.ReadReply(rejected).Status=="rejected"
                &&DevelopmentRunner.ReadReply(rejected).Code==(invalidImage?"DEVELOPMENT_IMAGE_LENGTH":"fixture-isolated-capture"));
            Equal(name+".whole-owner-held",rejected.State,ready.State);Equal(name+".image-held",rejected.Image,ready.Image);
            Equal(name+".checkpoint-held",Disk(name),ready.State);
            Check(name+".candidate-aborted-and-generation-held",capture.Aborts==1&&capture.AcceptedTick==0&&capture.Commits==1);
            capture.FailCapture=false;capture.InvalidImage=false;
            var accepted=runner.Execute(new(2,"step",[]));Check(name+".continued-real-candidate",DevelopmentRunner.ReadReply(accepted).Tick==1&&capture.AcceptedTick==1&&capture.Commits==2);
            Equal(name+".new-checkpoint",Disk(name),accepted.State);
        }
        foreach(string failure in new[]{"shared","commit","method","cleanup"})using(var code=new FakeCode())
        {
            string name="staged-poison-"+failure;var capture=new CaptureFixture();string path=Path.Combine(output,name);Directory.CreateDirectory(path);
            var runner=new DevelopmentRunner(Initial(),code,capture,path,"probe-build","probe-runtime");var ready=runner.Ready();
            capture.Isolated=failure!="shared";capture.FailCapture=failure is "shared" or "method" or "cleanup";
            capture.FailCommit=failure=="commit";capture.FailAbort=failure=="cleanup";
            Reject(name+".uncertain-failure",()=>runner.Execute(failure=="method"?new(1,"method",[],Source2):new(1,"step",[])),
                failure=="commit"?"fixture-commit":failure=="cleanup"?"fixture-abort":"fixture-isolated-capture");
            Equal(name+".old-checkpoint",Disk(name),ready.State);
            Reject(name+".poison-reuse",()=>runner.Execute(new(2,"capture",[])),"DEVELOPMENT_RUNNER_POISONED");
            Check(name+".no-ack",!File.Exists(Path.Combine(path,"operations","000001.packet")));
            if(failure=="method")Check(name+".applied-code-not-rolled-back",code.Source==Source2&&code.Generation==1);
            if(failure=="commit")Check(name+".uncertain-native-swap-observed",capture.AcceptedTick==1);
        }
    }
    private sealed class CaptureFixture:IDevelopmentCapture
    {
        internal bool Isolated=true,FailCapture,InvalidImage,FailCommit,FailAbort;
        internal int Prepares,Captures,Commits,Aborts;internal long AcceptedTick=-1;
        public IDevelopmentCaptureCandidate Prepare(IDevelopmentGame game,string canonical,long epoch)
        {Prepares++;return new Lease(this,game.Tick);}
        private sealed class Lease(CaptureFixture owner,long tick):IDevelopmentCaptureCandidate
        {
            private bool committed,disposed;
            public bool Isolated=>owner.Isolated;
            public byte[] Capture()
            {
                owner.Captures++;if(!Isolated)owner.AcceptedTick=tick;
                if(owner.FailCapture)throw new InvalidOperationException("fixture-isolated-capture");
                if(owner.InvalidImage)return[1];var image=new byte[DevelopmentWire.MaximumImageBytes];image[0]=checked((byte)tick);return image;
            }
            public void Commit()
            {owner.AcceptedTick=tick;if(owner.FailCommit)throw new InvalidOperationException("fixture-commit");owner.Commits++;committed=true;}
            public void Dispose()
            {if(disposed)return;disposed=true;if(!committed){owner.Aborts++;if(owner.FailAbort)throw new InvalidOperationException("fixture-abort");}}
        }
    }
    private sealed class MetadataGame:IDevelopmentGame
    {
        private FakeGame game=new();
        public string Profile=>game.Profile;
        public string Contract=>game.Contract;
        public int TickHz=>game.TickHz;
        public long Tick=>game.Tick;
        public byte[] Save()=>game.Save();
        public IDevelopmentGame Load(byte[] bytes)=>new MetadataGame{game=(FakeGame)game.Load(bytes)};
        public void Execute(DevelopmentCommand command,Func<long,long,long> logic)=>game.Execute(command,logic);
        public DevelopmentEntity[] Inspect()=>game.Value==91
            ?[new("00000000-0000-0000-0000-000000000001",0,1,"ActualEscapedMetadata",[new("counter","large","large","String",new string('"',100000),false)])]
            :game.Inspect();
    }
}
