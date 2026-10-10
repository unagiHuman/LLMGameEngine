using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Engine.Development;

namespace Engine.DebugConsole;

// The measurement path uses only pre-existing Client APIs. The parent overlays
// this exact source on both products; caller-mutation checks run only on candidate.
internal static class PhysicsDevelopmentClientCostChecks
{
    internal static int Run(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--large-client-cost")continue;
            if(args[i] is not("--program" or "--dotnet" or "--output" or "--variant")||i+1==args.Length||!options.TryAdd(args[i],args[++i]))throw new ArgumentException("Use --large-client-cost --program DLL --dotnet EXE --output NEWDIR --variant baseline|candidate.");
        }
        if(options.Count!=4||options["--variant"] is not("baseline" or "candidate"))throw new ArgumentException("Client cost options are incomplete.");
        string output=Path.GetFullPath(options["--output"]),variant=options["--variant"];
        if(File.Exists(output)||Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new ArgumentException("Client cost output must be new or empty.");
        Directory.CreateDirectory(output);
        var checks=new List<string>();var latencies=new double[32];string? failure=null;
        long allocated=0,checksum=0;int gen0=0,gen1=0,gen2=0,checkpointBytes=0;
        double fixedMilliseconds=0,checkpointMilliseconds=0,restartMilliseconds=0;
        long fixedAllocated=0,checkpointAllocated=0,restartAllocated=0;
        string readyHash="",measuredHash="",checkpointHash="",suffixHash="",buildHash="",runtime="",module="";
        int processId=0,ownershipChecks=0,measuredOperations=0;
        void Check(bool passed,string name){if(!passed)throw new DevelopmentException(name);checks.Add(name);}
        PhysicsDevelopmentClient Start(string directory,string? saved=null)=>new(options["--dotnet"],options["--program"],directory,null,"CoreCLR",snapshot:saved,gameProfile:"large1000",logLevel:DevelopmentLogLevel.Play,largeInitialCount:saved is null?1000:null,largeRecipe:"Burst",largeWorkers:4);
        try
        {
            using var client=Start(Path.Combine(output,"runner"));
            var ready=client.Reply;processId=client.Process.Id;runtime=ready.Runtime;buildHash=ready.BuildHash;module=ready.ModuleVersionId;
            Check(ready.Status=="ready"&&ready.Tick==0&&ready.Profile=="physics-large-mutable-1000-v1","actual-large1000-ready");
            readyHash=DevelopmentFormat.Hash(client.Current.State);
            for(int i=0;i<8;i++)Check(client.Send("step").Status=="ok","warm-step-"+i);
            int g0=GC.CollectionCount(0),g1=GC.CollectionCount(1),g2=GC.CollectionCount(2);long before=GC.GetTotalAllocatedBytes(true);
            for(int i=0;i<latencies.Length;i++)
            {
                long begin=Stopwatch.GetTimestamp();
                var stepped=client.Send("step");if(stepped.Status!="ok")throw new DevelopmentException("client-measured-step-rejected");
                for(int read=0;read<16;read++)
                {
                    var reply=client.Reply;
                    checksum=unchecked(checksum+reply.Tick+reply.Revision+reply.SimEpoch+reply.Entities.Length);
                    foreach(var entity in reply.Entities)checksum=unchecked(checksum+entity.Index+entity.Fields.Length);
                    if(read==15)
                    {
                        // Same scalar/entity data consumed by the native Control HUD;
                        // no Window, GPU, public checkpoint getter or disk write here.
                        string hud=$"{reply.Runtime} PID {reply.ProcessId} Tick {reply.Tick} {reply.RunMode} epoch {reply.SimEpoch} {reply.Status} {reply.Code}";
                        checksum=unchecked(checksum+hud.Length);
                    }
                }
                latencies[i]=Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                measuredOperations++;
            }
            allocated=GC.GetTotalAllocatedBytes(true)-before;gen0=GC.CollectionCount(0)-g0;gen1=GC.CollectionCount(1)-g1;gen2=GC.CollectionCount(2)-g2;
            Check(client.Reply.Tick==40,"bounded-eight-warm-thirty-two-measured-ticks");measuredHash=DevelopmentFormat.Hash(client.Current.State);
            Check(client.Send("play").Status=="ok","play-before-fixed-eight");
            var fixedCost=Timed(()=>Check(client.Send("fixed-step",["8"]).Status=="ok","fixed-eight-accepted"));fixedMilliseconds=fixedCost.Milliseconds;fixedAllocated=fixedCost.Bytes;
            Check(client.Send("pause").Status=="ok"&&client.Reply.Tick==48,"fixed-eight-then-pause-tick48");
            string savedPath=Path.Combine(output,"accepted.devhost");byte[] checkpoint=[];
            var saveCost=Timed(()=>{checkpoint=client.Current.State;File.WriteAllBytes(savedPath,checkpoint);});checkpointMilliseconds=saveCost.Milliseconds;checkpointAllocated=saveCost.Bytes;
            checkpointBytes=checkpoint.Length;checkpointHash=DevelopmentFormat.Hash(checkpoint);
            PhysicsDevelopmentClient? resumed=null;
            try
            {
                var restartCost=Timed(()=>resumed=Start(Path.Combine(output,"restarted"),savedPath));restartMilliseconds=restartCost.Milliseconds;restartAllocated=restartCost.Bytes;
                Check(checkpoint.AsSpan().SequenceEqual(resumed!.Current.State),"restart-full-DEVHOST1-exact");
                Check(client.Send("step").Status=="ok"&&resumed.Send("step").Status=="ok","restart-one-step-suffix");
                byte[] suffix=client.Current.State;Check(suffix.AsSpan().SequenceEqual(resumed.Current.State),"restart-full-suffix-exact");suffixHash=DevelopmentFormat.Hash(suffix);
                resumed.Stop();
            }
            finally{resumed?.Dispose();}
            if(variant=="candidate")ownershipChecks=Ownership(client,Check);
            client.Stop();
        }
        catch(Exception error){failure=error.ToString();Console.Error.WriteLine(failure);}
        var sorted=latencies.Take(measuredOperations).Order().ToArray();double Percentile(double p)=>sorted.Length==0?0:sorted[Math.Clamp((int)Math.Ceiling(p*sorted.Length)-1,0,sorted.Length-1)];
        using(var stream=File.Create(Path.Combine(output,"report.json")))using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))
        {
            writer.WriteStartObject();writer.WriteString("status",failure is null?"passed":"failed");writer.WriteString("variant",variant);writer.WriteString("scope","Actual CPU Large1000 Burst owner, workers4; eight warm manual steps then32 client Send(step)+16 Reply getter/HUD reads. Wall latency includes child Game, host complete checkpoint/codec, wire and client receive validation; parent-process all-thread allocation excludes child allocations. No GPU/native window, 64Hz certification, old suite or method/source update. Candidate-only ownership checks run after common measurements.");
            writer.WriteNumber("clientProcessId",Environment.ProcessId);writer.WriteNumber("runnerProcessId",processId);writer.WriteString("runtime",runtime);writer.WriteString("buildHash",buildHash);writer.WriteString("moduleVersionId",module);writer.WriteNumber("warmTicks",8);writer.WriteNumber("measuredOperations",measuredOperations);writer.WriteNumber("replyGetterReadsPerOperation",16);writer.WriteNumber("p50Milliseconds",Percentile(.50));writer.WriteNumber("p95Milliseconds",Percentile(.95));writer.WriteNumber("p99Milliseconds",Percentile(.99));writer.WriteNumber("maxMilliseconds",sorted.Length==0?0:sorted[^1]);writer.WriteNumber("meanMilliseconds",sorted.Length==0?0:sorted.Average());writer.WriteNumber("operationsOver15_625Milliseconds",sorted.Count(t=>t>15.625));writer.WriteNumber("parentAllThreadAllocatedBytes",allocated);writer.WriteNumber("parentBytesPerOperation",measuredOperations==0?0:allocated/(double)measuredOperations);writer.WriteNumber("gen0Collections",gen0);writer.WriteNumber("gen1Collections",gen1);writer.WriteNumber("gen2Collections",gen2);writer.WriteNumber("checksum",checksum);
            writer.WriteStartObject("separateCosts");Cost(writer,"fixedStep8",fixedMilliseconds,fixedAllocated);Cost(writer,"acceptedCheckpointCopyAndWrite",checkpointMilliseconds,checkpointAllocated);Cost(writer,"fullRestartLoadAndReady",restartMilliseconds,restartAllocated);writer.WriteString("checkpointScope","One defensive accepted DEVHOST1 packet State copy and disk write, outside the step window; restart uses the actual runner's full Load/replay and ready receive validation.");writer.WriteEndObject();
            writer.WriteNumber("checkpointBytes",checkpointBytes);writer.WriteStartObject("commonHashes");writer.WriteString("ready",readyHash);writer.WriteString("measuredTick40",measuredHash);writer.WriteString("pausedTick48",checkpointHash);writer.WriteString("restartSuffixTick49",suffixHash);writer.WriteEndObject();writer.WriteNumber("candidateOwnershipChecks",ownershipChecks);writer.WriteStartArray("checks");foreach(string check in checks)writer.WriteStringValue(check);writer.WriteEndArray();if(failure is not null)writer.WriteString("failure",failure);writer.WriteEndObject();
        }
        return failure is null?0:1;
    }
    private static int Ownership(PhysicsDevelopmentClient client,Action<bool,string> check)
    {
        int count=0;void Check(bool passed,string name){check(passed,name);count++;}
        var packet=client.Current;var second=client.Current;string metadata=DevelopmentFormat.Hash(packet.Metadata),state=DevelopmentFormat.Hash(packet.State),image=DevelopmentFormat.Hash(packet.Image);
        Check(!ReferenceEquals(packet.Metadata,second.Metadata)&&!ReferenceEquals(packet.State,second.State)&&!ReferenceEquals(packet.Image,second.Image),"current-all-arrays-independent");
        packet.Metadata[0]^=1;packet.State[^1]^=1;if(packet.Image.Length!=0)packet.Image[0]^=1;
        var held=client.Current;Check(DevelopmentFormat.Hash(held.Metadata)==metadata&&DevelopmentFormat.Hash(held.State)==state&&DevelopmentFormat.Hash(held.Image)==image,"current-caller-mutation-held");
        var reply=client.Reply;string name=reply.Entities[0].Name,value=reply.Entities[0].Fields[0].Value;
        reply.Entities[0].Fields[0]=reply.Entities[0].Fields[0] with{Value="caller"};reply.Entities[0]=reply.Entities[0] with{Name="caller"};
        var retained=client.Reply;Check(retained.Entities[0].Name==name&&retained.Entities[0].Fields[0].Value==value,"reply-entity-fields-independent");
        var clone=typeof(PhysicsDevelopmentClient).GetMethod("CloneReply",BindingFlags.NonPublic|BindingFlags.Static)??throw new DevelopmentException("client-clone-entry-missing");
        var withUpdate=retained with{CodeResult=new("synthetic-copy-check",false,"",null,0,["held"])};
        var copied=(DevelopmentReply)clone.Invoke(null,[withUpdate])!;copied.CodeResult!.Diagnostics[0]="caller";Check(withUpdate.CodeResult!.Diagnostics[0]=="held","synthetic-CodeResult-diagnostics-independent");
        var validate=typeof(PhysicsDevelopmentClient).GetMethod("ValidateResponse",BindingFlags.NonPublic|BindingFlags.Static)??throw new DevelopmentException("client-validation-entry-missing");
        void Reject(DevelopmentPacket candidate,string expected,string label)
        {
            string? actual=null;try{_=validate.Invoke(null,[candidate,retained.Sequence,client.Process.Id,retained]);}catch(TargetInvocationException error)when(error.InnerException is DevelopmentException){actual=error.InnerException.Message;}
            Check(actual==expected&&DevelopmentFormat.Hash(client.Current.State)==state&&client.Reply.Sequence==retained.Sequence,label);
        }
        var badBinding=client.Current;badBinding.State[^1]^=1;Reject(badBinding,"DEVELOPMENT_REPLY_BINDING","received-binding-reject-held");
        var badSequence=client.Current with{Metadata=JsonSerializer.SerializeToUtf8Bytes(retained with{Sequence=retained.Sequence+1},DevelopmentJson.Default.DevelopmentReply)};
        Reject(badSequence,"DEVELOPMENT_RESPONSE_IDENTITY","received-sequence-reject-held");
        byte[] corrupt=client.Current.State;corrupt[^1]^=1;var rejected=client.Send("restore",state:corrupt);
        Check(rejected.Status=="rejected"&&DevelopmentFormat.Hash(client.Current.State)==state,"actual-corrupt-restore-full-state-held");
        string fieldValue=client.Reply.Entities[0].Fields[0].Value;rejected.Entities[0].Fields[0]=rejected.Entities[0].Fields[0] with{Value="caller"};Check(client.Reply.Entities[0].Fields[0].Value==fieldValue,"send-returned-reply-independent");
        return count;
    }
    private static (double Milliseconds,long Bytes) Timed(Action action)
    {long bytes=GC.GetTotalAllocatedBytes(true),begin=Stopwatch.GetTimestamp();action();return(Stopwatch.GetElapsedTime(begin).TotalMilliseconds,GC.GetTotalAllocatedBytes(true)-bytes);}
    private static void Cost(Utf8JsonWriter writer,string name,double milliseconds,long bytes)
    {writer.WriteStartObject(name);writer.WriteNumber("milliseconds",milliseconds);writer.WriteNumber("parentAllThreadAllocatedBytes",bytes);writer.WriteEndObject();}
}
