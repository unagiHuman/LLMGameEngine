using System.Text.Json;
using Engine.Development;

namespace Engine.Development.Probe;

internal static partial class Program
{
    private static void LoggingChecks()
    {
        foreach(var level in new[]{DevelopmentLogLevel.Play,DevelopmentLogLevel.Test,DevelopmentLogLevel.Detailed})
            Check("logging.parse-"+level,DevelopmentLogging.Parse(level.ToString().ToLowerInvariant())==level);
        foreach(string? invalid in new[]{"Play"," test","test ","none","",null})
            Reject("logging.strict-parse-"+(invalid??"null"),()=>DevelopmentLogging.Parse(invalid!),"DEVELOPMENT_LOG_LEVEL");
        using(var code=new FakeCode())
        {
            string invalidPath=Path.Combine(output,"logging-invalid-enum");var capture=new CaptureFixture();
            Reject("logging.invalid-staged-enum",()=>new DevelopmentRunner(Initial(),code,capture,invalidPath,"probe-build","probe-runtime",(DevelopmentLogLevel)99),"DEVELOPMENT_LOG_LEVEL");
            Reject("logging.invalid-function-enum",()=>new DevelopmentRunner(Initial(),code,(_,_,_)=>[],invalidPath,"probe-build","probe-runtime",(DevelopmentLogLevel)(-1)),"DEVELOPMENT_LOG_LEVEL");
            Check("logging.invalid-no-side-effects",!Directory.Exists(invalidPath)&&capture.Prepares==0&&capture.Commits==0);
        }
        DevelopmentPacket[]? baseline=null;
        foreach(var level in new[]{DevelopmentLogLevel.Play,DevelopmentLogLevel.Test,DevelopmentLogLevel.Detailed})using(var code=new FakeCode())
        {
            string name="logging-"+level;string path=Path.Combine(output,name);Directory.CreateDirectory(path);var capture=new CaptureFixture();
            var runner=new DevelopmentRunner(Initial(),code,capture,path,"probe-build","probe-runtime",level);
            var ready=runner.Ready();var queue=runner.Execute(new(1,"queue",["7"]));var step=runner.Execute(new(2,"step",[]));
            var rejected=runner.Execute(new(3,"fail",[]));var recapture=runner.Execute(new(4,"capture",[]));
            DevelopmentPacket[] packets=[ready,queue,step,rejected,recapture];
            if(baseline is null)baseline=packets;
            else for(int i=0;i<packets.Length;i++)Equal("logging.wire-equal-"+level+"-"+i,PacketBytes(packets[i]),PacketBytes(baseline[i]));
            Equal("logging.checkpoint-"+level,Disk(name),step.State);
            Equal("logging.reject-state-held-"+level,rejected.State,step.State);
            Equal("logging.reject-image-held-"+level,rejected.Image,step.Image);
            Check("logging.reject-and-reuse-"+level,DevelopmentRunner.ReadReply(rejected).Status=="rejected"&&DevelopmentRunner.ReadReply(recapture).Status=="ok"&&capture.AcceptedTick==1);
            Check("logging.selection-"+level,runner.LogLevel==level);
            if(level==DevelopmentLogLevel.Play)Check("logging.play-no-operation-files",!Directory.Exists(Path.Combine(path,"operations")));
            else if(level==DevelopmentLogLevel.Detailed)
            {
                Check("logging.detailed-count",Directory.GetFiles(Path.Combine(path,"operations")).Length==4);
                for(int i=1;i<packets.Length;i++)Equal("logging.detailed-exact-packet-"+i,
                    File.ReadAllBytes(Path.Combine(path,"operations",i.ToString("D6",System.Globalization.CultureInfo.InvariantCulture)+".packet")),PacketBytes(packets[i]));
            }
            else
            {
                string[] lines=File.ReadAllLines(Path.Combine(path,"operations","test.ndjson"));Check("logging.test-four-records",lines.Length==4);
                using var line=JsonDocument.Parse(lines[2]);var value=line.RootElement;
                Check("logging.test-rejected-record",value.GetProperty("sequence").GetInt32()==3&&value.GetProperty("action").GetString()=="fail"
                    &&value.GetProperty("status").GetString()=="rejected"&&value.GetProperty("tick").GetInt64()==1&&value.GetProperty("error").GetString()=="FIXTURE_LATE_FAILURE");
                Check("logging.test-diagnostic-fields-only",value.EnumerateObject().Select(p=>p.Name).Order(StringComparer.Ordinal).SequenceEqual(
                    new[]{"version","sequence","action","actionTruncated","status","tick","error","errorTruncated","saveSha256","rgbaSha256","discardedOperations"}.Order(StringComparer.Ordinal)));
                Check("logging.test-no-packets",Directory.GetFiles(Path.Combine(path,"operations")).Length==1
                    &&new FileInfo(Path.Combine(path,"operations","test.ndjson")).Length<=DevelopmentLogging.MaximumTestFileBytes);
            }
        }
        using(var code=new FakeCode())
        {
            string path=Path.Combine(output,"logging-default");Directory.CreateDirectory(path);
            var runner=new DevelopmentRunner(Initial(),code,(_,_,_)=>[],path,"probe-build","probe-runtime");_=runner.Ready();_=runner.Execute(new(1,"capture",[]));
            Check("logging.default-detailed-compatible",runner.LogLevel==DevelopmentLogLevel.Detailed&&File.Exists(Path.Combine(path,"operations","000001.packet")));
        }
        LoggingRotationChecks();LoggingFailureChecks();
    }
    private static void LoggingRotationChecks()
    {
        string path=Path.Combine(output,"logging-rotation");Directory.CreateDirectory(path);using var code=new FakeCode();
        var runner=new DevelopmentRunner(Initial(),code,(_,_,_)=>[],path,"probe-build","probe-runtime",DevelopmentLogLevel.Test);_=runner.Ready();_=runner.Execute(new(1,"capture",[]));
        string current=Path.Combine(path,"operations","test.ndjson"),previous=Path.Combine(path,"operations","test.previous.ndjson");
        byte[] line=File.ReadAllBytes(current);int retained=DevelopmentLogging.MaximumTestFileBytes/line.Length;
        // Seed bounded, valid diagnostic chunks to exercise both rotations without thousands of gameplay operations.
        WriteCopies(current,line,retained);WriteCopies(previous,line,7);
        var first=runner.Execute(new(2,"capture",[]));
        Check("logging.rotation-first-bounded",new FileInfo(current).Length<=DevelopmentLogging.MaximumTestFileBytes&&new FileInfo(previous).Length<=DevelopmentLogging.MaximumTestFileBytes);
        Check("logging.rotation-first-discarded",Discarded(current)==7&&File.ReadAllLines(previous).Length==retained);
        line=File.ReadAllBytes(current);int nextRetained=DevelopmentLogging.MaximumTestFileBytes/line.Length;WriteCopies(current,line,nextRetained);
        var second=runner.Execute(new(3,"capture",[]));
        Check("logging.rotation-two-files",Directory.GetFiles(Path.Combine(path,"operations")).Length==2
            &&new FileInfo(current).Length<=DevelopmentLogging.MaximumTestFileBytes&&new FileInfo(previous).Length<=DevelopmentLogging.MaximumTestFileBytes);
        Check("logging.rotation-cumulative-discarded",Discarded(current)==7+retained&&File.ReadAllLines(previous).Length==nextRetained);
        Equal("logging.rotation-wire-state-held",first.State,second.State);Equal("logging.rotation-checkpoint-held",Disk("logging-rotation"),second.State);
        // A new runner sharing the diagnostics directory reads the retained dropped count.
        var restarted=new DevelopmentRunner(Initial(),code,(_,_,_)=>[],path,"probe-build","probe-runtime",DevelopmentLogLevel.Test);_=restarted.Ready();_=restarted.Execute(new(1,"capture",[]));
        Check("logging.rotation-count-survives-restart",Discarded(current)==7+retained);
    }
    private static long Discarded(string path)
    {using var line=JsonDocument.Parse(File.ReadAllLines(path)[^1]);return line.RootElement.GetProperty("discardedOperations").GetInt64();}
    private static void WriteCopies(string path,byte[] line,int count)
    {using var stream=File.Create(path);for(int i=0;i<count;i++)stream.Write(line);}
    private static void LoggingFailureChecks()
    {
        using(var code=new FakeCode())
        {
            string name="logging-disk-failure",path=Path.Combine(output,name);Directory.CreateDirectory(path);var capture=new CaptureFixture();
            var runner=new DevelopmentRunner(Initial(),code,capture,path,"probe-build","probe-runtime",DevelopmentLogLevel.Test);var ready=runner.Ready();
            File.WriteAllText(Path.Combine(path,"operations"),"fixture blocks operation directory");
            RejectType<System.IO.IOException>("logging.prepare-io-failure",()=>runner.Execute(new(1,"step",[])));
            Equal("logging.prepare-failure-owner-held",runner.Owner.Save(),ready.State);Equal("logging.prepare-failure-checkpoint-held",Disk(name),ready.State);
            Check("logging.prepare-failure-isolated-abort",capture.AcceptedTick==0&&capture.Commits==1&&capture.Aborts==1);
            Reject("logging.failed-audit-poisons-reuse",()=>runner.Execute(new(2,"capture",[])),"DEVELOPMENT_RUNNER_POISONED");
        }
        using(var code=new FakeCode())
        {
            string path=Path.Combine(output,"logging-bounded-error");Directory.CreateDirectory(path);
            var runner=new DevelopmentRunner(new(new LongErrorGame(),Source1),code,(_,_,_)=>[],path,"probe-build","probe-runtime",DevelopmentLogLevel.Test);_=runner.Ready();
            var rejected=runner.Execute(new(1,"long-error",[]));_=runner.Execute(new(2,new string('a',4096),[]));
            string[] lines=File.ReadAllLines(Path.Combine(path,"operations","test.ndjson"));using var error=JsonDocument.Parse(lines[0]);using var action=JsonDocument.Parse(lines[1]);
            Check("logging.error-bounded-and-marked",DevelopmentRunner.ReadReply(rejected).Code!.Length==8192
                &&error.RootElement.GetProperty("error").GetString()!.Length==256&&error.RootElement.GetProperty("errorTruncated").GetBoolean());
            Check("logging.action-bounded-and-marked",action.RootElement.GetProperty("action").GetString()!.Length==64&&action.RootElement.GetProperty("actionTruncated").GetBoolean());
        }
    }
    private sealed class LongErrorGame:IDevelopmentGame
    {
        private FakeGame game=new();
        public string Profile=>game.Profile;public string Contract=>game.Contract;public int TickHz=>game.TickHz;public long Tick=>game.Tick;
        public byte[] Save()=>game.Save();public IDevelopmentGame Load(byte[] bytes)=>new LongErrorGame{game=(FakeGame)game.Load(bytes)};
        public void Execute(DevelopmentCommand command,Func<long,long,long> logic)
        {if(command.Action=="long-error")throw new DevelopmentException(new string('x',8192));game.Execute(command,logic);}
        public DevelopmentEntity[] Inspect()=>game.Inspect();
    }
}
