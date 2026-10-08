using System.Text.Json;
using Engine.Development;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

internal static partial class Program
{
    private static void VerifyProductionLogging(string output)
    {
        Check("production-log-level-parser",DevelopmentLogging.Parse("play")==DevelopmentLogLevel.Play&&DevelopmentLogging.Parse("test")==DevelopmentLogLevel.Test&&DevelopmentLogging.Parse("detailed")==DevelopmentLogLevel.Detailed,"The public lower-case options select all three diagnostic levels.");
        bool rejected=false;try{_=DevelopmentLogging.Parse("trace");}catch(DevelopmentException){rejected=true;}
        Check("production-log-level-invalid",rejected,"Unknown log levels are rejected explicitly.");
        var lab=new LabSession();lab.SelectProductionController(PhysicsControllerProfile.Dynamic16,false);
        byte[] checkpoint=lab.Save();lab.Pause(false);byte[] latest=lab.Save();
        foreach(var level in new[]{DevelopmentLogLevel.Play,DevelopmentLogLevel.Test,DevelopmentLogLevel.Detailed})
        {
            string directory=Path.Combine(output,level.ToString().ToLowerInvariant());Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory,"session.phylab"),checkpoint);
            var logging=new ProductionLabLogging(directory,level);
            string longFailure=new('x',2048);
            for(int i=0;i<300;i++)logging.Record(new(101,"step",i,i+1,i!=299,i==299?longFailure:null));
            int expected=level==DevelopmentLogLevel.Play?0:level==DevelopmentLogLevel.Test?256:300;
            Check("production-log-"+level+"-retention",logging.Events.Count==expected&&logging.TotalEvents==300&&logging.DiscardedEvents==300-expected,"Play stores no UI events; Test keeps a bounded tail; Detailed retains all diagnostic events.");
            if(level==DevelopmentLogLevel.Test)Check("production-log-test-tail",logging.Events[0].BeforeTick==44&&logging.Events[^1].AfterTick==300&&logging.Events[^1].Failure?.Length==512,"The exact newest 256 events and a bounded failure string are retained.");
            if(level==DevelopmentLogLevel.Detailed)Check("production-log-detailed-failure",logging.Events[^1].Failure==longFailure,"Explicit detailed diagnostics preserve the complete original failure.");
            logging.SaveLatest(checkpoint);logging.SaveLatest(latest);
            Check("production-log-"+level+"-latest",File.ReadAllBytes(Path.Combine(directory,"latest.phylab")).AsSpan().SequenceEqual(latest)&&logging.LatestCheckpointSha256==Hash(latest),"Latest checkpoint is overwritten with exact accepted Lab bytes.");
            Check("production-log-"+level+"-explicit-save",File.ReadAllBytes(Path.Combine(directory,"session.phylab")).AsSpan().SequenceEqual(checkpoint)&&Directory.GetFiles(directory).Length==2,"An explicit user Save survives latest checkpoint publication, with no per-action State/image files.");
            var summary=logging.Summary("closed","CoreCLR","Dynamic16",false,lab.Tick,0,longFailure);
            File.WriteAllText(Path.Combine(directory,"run-summary.json"),JsonSerializer.Serialize(summary,LabJson.Default.ProductionLabRunSummary)+"\n");
            Check("production-log-"+level+"-summary",summary.LogLevel==level.ToString().ToLowerInvariant()&&summary.Events.Length==expected&&summary.DiscardedUiEvents==300-expected&&summary.Failure?.Length==512,"The summary reports the selected level and omitted event count without claiming a complete replay trace.");
        }
        string blocked=Path.Combine(output,"checkpoint-failure");Directory.CreateDirectory(blocked);Directory.CreateDirectory(Path.Combine(blocked,"latest.phylab"));
        var failed=new ProductionLabLogging(blocked,DevelopmentLogLevel.Play);rejected=false;
        try{failed.SaveLatest(latest);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){rejected=true;}
        Check("production-log-checkpoint-failure",rejected&&failed.LatestCheckpointSha256 is null,"A failed checkpoint publication is reported as a failure and cannot claim a successful latest save.");
    }
}
