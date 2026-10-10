using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Core.Jobs;
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Simulation;

namespace Samples.PhysicsMutable;

internal static class LargeMutableTrialChecks
{
    private static readonly string[] JitOverrides=["DOTNET_TieredCompilation","COMPlus_TieredCompilation","DOTNET_TieredPGO","COMPlus_TieredPGO","DOTNET_TC_QuickJit","COMPlus_TC_QuickJit","DOTNET_TC_QuickJitForLoops","COMPlus_TC_QuickJitForLoops"];
    private static readonly DevelopmentCommand Step=new("step",[]);
    private static readonly Func<long,long,long> Logic=static (value,delta)=>checked(value+delta);
    private static void Require(bool value,string name){if(!value)throw new DevelopmentException(name);}
    private static void Execute(PhysicsLargeMutableGame game,string action,params string[] args)=>game.Execute(new(action,args),Logic);
    private static string Hash(byte[] value)=>Convert.ToHexStringLower(SHA256.HashData(value));
    private static string Json(Action<Utf8JsonWriter> action)
    {using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream)){action(writer);writer.Flush();}return Encoding.UTF8.GetString(stream.GetBuffer(),0,checked((int)stream.Length));}
    private static void WriteJson(string path,Action<Utf8JsonWriter> action)=>File.WriteAllText(path,Json(action),new UTF8Encoding(false));
    private static void Equal(byte[] a,byte[] b,string name)=>Require(a.AsSpan().SequenceEqual(b),name);
    private static (double Milliseconds,long Bytes) Timed(Action action)
    {long bytes=GC.GetTotalAllocatedBytes(true),start=Stopwatch.GetTimestamp();action();long end=Stopwatch.GetTimestamp();return((end-start)*1000.0/Stopwatch.Frequency,GC.GetTotalAllocatedBytes(true)-bytes);}
    private static void Measurement(Utf8JsonWriter writer,string name,(double Milliseconds,long Bytes) row)
    {writer.WriteStartObject(name);writer.WriteNumber("milliseconds",row.Milliseconds);writer.WriteNumber("allThreadAllocatedBytes",row.Bytes);writer.WriteEndObject();}
    private static string Delta(MutableRigidStepChangesResult result)
    {
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream,Encoding.UTF8,true);
        void Vector(PhysicsVector3 v){writer.Write(v.XRaw);writer.Write(v.YRaw);writer.Write(v.ZRaw);}
        void Handle(EcsEntityHandle h){writer.Write(h.Index);writer.Write(h.Generation);}
        void Component(EcsComponent c){writer.Write(c.ComponentId.ToString());writer.Write(c.Fields.Length);foreach(var f in c.Fields){writer.Write(f.FieldId.ToString());writer.Write((uint)f.Value.Kind);writer.Write(f.Value.Raw);writer.Write(f.Value.Text is not null);if(f.Value.Text is{} text)writer.Write(text);writer.Write(f.Value.Reference is not null);if(f.Value.Reference is{} id)writer.Write(id.ToString());}}
        void Trigger(TriggerEvent e){writer.Write(e.Tick);writer.Write(e.Pair.ColliderA);writer.Write(e.Pair.ColliderB);writer.Write((uint)e.Kind);}
        var d=result.Dynamics;writer.Write(d.WarmContactCount);writer.Write(d.ContinuousImpactCount);writer.Write(d.DiscardedJointWarmStartCount);writer.Write(d.DiscardedContactWarmStartCount);writer.Write(d.Events.Length);
        foreach(var e in d.Events){writer.Write(e.Substep);var c=e.Contact;writer.Write(c.BodyA);writer.Write(c.BodyB);writer.Write(c.ChildA);writer.Write(c.ChildB);writer.Write(c.FeatureId);Vector(c.Point);Vector(c.Normal);writer.Write(c.PenetrationRaw);writer.Write(e.NormalImpulseRaw);Vector(e.TangentImpulse);writer.Write(e.Continuous);writer.Write(e.ProximityBand);}
        writer.Write(d.TriggerEvents.Length);foreach(var e in d.TriggerEvents)Trigger(e);writer.Write(result.TopologyEvents.Length);foreach(var e in result.TopologyEvents){Trigger(e.Physics);writer.Write(e.EntityA.ToString());Handle(e.HandleA);writer.Write(e.EntityB.ToString());Handle(e.HandleB);}
        var ecs=result.Ecs;writer.Write(ecs.Tick);writer.Write(ecs.CreatedEntities.Length);foreach(var e in ecs.CreatedEntities){writer.Write(e.Id.ToString());writer.Write(e.Name);Handle(e.Handle);writer.Write(e.Components.Length);foreach(var c in e.Components)Component(c);}
        writer.Write(ecs.DestroyedEntities.Length);foreach(var e in ecs.DestroyedEntities){writer.Write(e.EntityId.ToString());Handle(e.Handle);}
        writer.Write(ecs.ComponentChanges.Length);foreach(var c in ecs.ComponentChanges){writer.Write(c.EntityId.ToString());Handle(c.Handle);writer.Write(c.ComponentId.ToString());writer.Write(c.Component is not null);if(c.Component is{} component)Component(component);}
        writer.Flush();return Hash(stream.ToArray());
    }
    private static void CacheChecks(string output)
    {
        var checks=new List<string>();void Check(bool condition,string name){Require(condition,name);checks.Add(name);}
        var game=new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large1000,initialCount:4);
        byte[] first=game.Save(),canonical=first.ToArray();Check(game.SaveCacheBuildCount==1&&game.SaveCacheByteCount==first.Length,"cache-first-full-save-built");
        byte[] hit=game.Save();Check(!ReferenceEquals(first,hit)&&game.SaveCacheHitCount==1,"cache-hit-return-array-independent");first[^1]^=1;hit[0]^=1;Equal(canonical,game.Save(),"cache-caller-arrays-cannot-edit-owner");checks.Add("cache-caller-arrays-cannot-edit-owner");
        var fork=(PhysicsLargeMutableGame)game.Fork();long parentHits=game.SaveCacheHitCount;Equal(canonical,fork.Save(),"cache-fork-inherits-exact-accepted-bytes");Check(fork.SaveCacheBuildCount==game.SaveCacheBuildCount&&game.SaveCacheHitCount==parentHits,"cache-fork-derived-counters-independent");
        using var jobs=new JobScheduler(4);game.UseJobs(jobs);long builds=game.SaveCacheBuildCount;game.Save();Check(game.SaveCacheBuildCount==builds,"cache-usejobs-keeps-authority-stamp");
        void Command(DevelopmentCommand command)
        {game.Execute(command,Logic);Check(game.SaveCacheByteCount==0,"cache-command-invalidates-"+command.Action);long count=game.SaveCacheBuildCount;byte[] bytes=game.Save();Check(game.SaveCacheBuildCount==count+1&&game.MeasureSnapshotLength()==bytes.Length,"cache-command-full-rebuild-"+command.Action);}
        var bodies=game.CurrentBodies;var a=bodies.Single(b=>b.Slot==1);var b=bodies.Single(b=>b.Slot==2);
        Command(PhysicsLargeMutableGame.LifetimeCommand("select",a));Command(new("select",[]));Command(new("select-next",[]));Command(new("rng",[]));
        Command(PhysicsLargeMutableGame.ImpulseCommand(a,new(LargeMutableScene.S/128,0,0)));Command(PhysicsLargeMutableGame.LifetimeCommand("destroy",b));
        Command(new("spawn-batch",["128"]));Command(new("spawn-split",["128"]));Command(Step);Command(new("destroy-batch",["128",game.SceneEpoch.ToString(CultureInfo.InvariantCulture)]));Command(Step);Command(new("reset",["3"]));
        Equal(canonical,fork.Save(),"cache-fork-parent-edits-retain-old-bytes");checks.Add("cache-fork-parent-edits-retain-old-bytes");Execute(fork,"rng");Check(fork.SaveCacheByteCount==0&&game.SaveCacheByteCount>0,"cache-fork-command-reset-is-owner-local");
        byte[] saved=game.Save(),caller=saved.ToArray();var loaded=PhysicsLargeMutableGame.FromSave(caller);caller[44]^=1;Equal(saved,loaded.Save(),"cache-full-load-does-not-retain-caller-array");Check(loaded.SaveCacheBuildCount>0,"cache-load-established-by-full-writer");
        Execute(game,"rng");Execute(game,"spawn-batch","128");byte[] pending=game.Save();long oldBuild=game.SaveCacheBuildCount,oldHit=game.SaveCacheHitCount;int oldBytes=game.SaveCacheByteCount;
        string error="";try{game.Execute(Step,static (_,_)=>throw new DevelopmentException("trial-late-logic"));}catch(DevelopmentException e){error=e.Message;}
        Check(error=="trial-late-logic"&&game.SaveCacheBuildCount==oldBuild&&game.SaveCacheHitCount==oldHit&&game.SaveCacheByteCount==oldBytes,"cache-failed-postphysics-logic-retains-accepted-memo");Equal(pending,game.Save(),"cache-failed-postphysics-full-state-fifo-rng-held");checks.Add("cache-failed-postphysics-full-state-fifo-rng-held");
        var retry=PhysicsLargeMutableGame.FromSave(pending);retry.UseJobs(jobs);game.Execute(Step,Logic);retry.Execute(Step,Logic);Equal(game.Save(),retry.Save(),"cache-failure-retry-full-load-suffix");Check(Delta(game.LastStepChanges!)==Delta(retry.LastStepChanges!),"cache-failure-retry-compact-delta-events");
        WriteJson(Path.Combine(output,"report.json"),writer=>{writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteString("mode","large-mutable-save-cache");writer.WriteStartArray("checks");foreach(string name in checks)writer.WriteStringValue(name);writer.WriteEndArray();writer.WriteString("finalSha256",Hash(game.Save()));writer.WriteString("scope","Small public accepted owner only: full Save cache ownership, every supported command action invalidation, Fork independence, full Load caller ownership, late logic failure FIFO/RNG retention and one retry. No former suites, forged receipts or timing claim.");writer.WriteEndObject();});
    }
    private static void BurstMeasurements(Utf8JsonWriter writer)
    {
        using var jobs=new JobScheduler(4);var sync=new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large1000,initialCount:1);sync.UseJobs(jobs);
        var accepted=Timed(()=>Execute(sync,"spawn-batch","1000"));Require(sync.BodyCount==1&&sync.ReservedBodyCount==1000,"trial-sync-accept-whole-reservation");
        var flush=Timed(()=>sync.Execute(Step,Logic));Require(sync.BodyCount==1001&&sync.ReservedBodyCount==0&&sync.LastStepChanges!.Ecs.CreatedEntities.Length==1000,"trial-sync-full-next-tick-no-silent-split");
        var split=new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large1000,initialCount:1);split.UseJobs(jobs);var queue=Timed(()=>Execute(split,"spawn-split","1000"));
        var rows=new List<(double Milliseconds,long Bytes,int Bodies,int Backlog,int Created)>();for(int i=0;i<4;i++){var row=Timed(()=>split.Execute(Step,Logic));int expected=Math.Min((i+1)*256,1000);Require(split.BodyCount==1+expected&&split.BacklogCount==1000-expected,"trial-split-explicit-four-ticks");rows.Add((row.Milliseconds,row.Bytes,split.BodyCount,split.BacklogCount,split.LastStepChanges!.Ecs.CreatedEntities.Length));}
        writer.WriteStartObject("burst");Measurement(writer,"sync1000Acceptance",accepted);Measurement(writer,"sync1000FullNextTick",flush);Measurement(writer,"split1000Acceptance",queue);writer.WriteStartArray("splitTicks");foreach(var row in rows){writer.WriteStartObject();writer.WriteNumber("milliseconds",row.Milliseconds);writer.WriteNumber("allThreadAllocatedBytes",row.Bytes);writer.WriteNumber("bodies",row.Bodies);writer.WriteNumber("backlog",row.Backlog);writer.WriteNumber("created",row.Created);writer.WriteEndObject();}writer.WriteEndArray();writer.WriteString("scope","Separate fresh sentinel1 owners; synchronous next Tick creates all1000, explicit split creates256/256/256/232 across four Ticks. Execute acceptance and internal counting included; no explicit Save, host checkpoint, renderer or AB comparison.");writer.WriteEndObject();
    }
    private static void Window(string name,string output)
    {
        bool sleep=name=="sleep4000";int count=sleep?4000:1000,warm=sleep?64:16;
        using var jobs=new JobScheduler(4);var game=new PhysicsLargeMutableGame(sleep?PhysicsLargeMutableProfile.Large4000:PhysicsLargeMutableProfile.Large1000,sleep?PhysicsLargeMutableRecipe.NaturalSleep:PhysicsLargeMutableRecipe.Burst);game.UseJobs(jobs);
        for(int i=0;i<warm;i++)game.Execute(Step,Logic);
        Require(game.BodyCount==count&&game.SleepingBodyCount==(sleep?3999:0),"trial-public-normal-warm-count-and-sleep");
        // Storage and delegates are ready before both wall time and allocations begin.
        var latency=new double[1_000_000];int n=0;long initialTick=game.Tick;
        WriteJson(Path.Combine(output,"window-active.json"),writer=>{writer.WriteStartObject();writer.WriteNumber("processId",Environment.ProcessId);writer.WriteString("case",name);writer.WriteEndObject();});
        int gen0=GC.CollectionCount(0),gen1=GC.CollectionCount(1),gen2=GC.CollectionCount(2);long allocated=GC.GetTotalAllocatedBytes(true),start=Stopwatch.GetTimestamp(),deadline=checked(start+30*Stopwatch.Frequency);
        long now=start;
        while(now<deadline)
        {
            Require(n<latency.Length,"trial-latency-buffer-capacity");long before=Stopwatch.GetTimestamp();game.Execute(Step,Logic);now=Stopwatch.GetTimestamp();latency[n++]=(now-before)*1000.0/Stopwatch.Frequency;
        }
        long bytes=GC.GetTotalAllocatedBytes(true)-allocated;int g0=GC.CollectionCount(0)-gen0,g1=GC.CollectionCount(1)-gen1,g2=GC.CollectionCount(2)-gen2;
        double wall=(now-start)/(double)Stopwatch.Frequency;long finalTick=game.Tick;Require(finalTick-initialTick==n&&game.PhysicsTick==finalTick,"trial-measured-ticks-complete");
        int actualBodies=game.BodyCount,actualSleeping=game.SleepingBodyCount,actualActive=actualBodies-1-actualSleeping;var solver=game.LastSolverJobStatistics;
        Require(actualBodies==count&&actualSleeping==(sleep?3999:0),"trial-ended-scene-mode-retained");
        using var process=Process.GetCurrentProcess();process.Refresh();long peakWorking=process.PeakWorkingSet64,privateEnd=process.PrivateMemorySize64,workingEnd=process.WorkingSet64;
        WriteJson(Path.Combine(output,"window-complete.json"),writer=>{writer.WriteStartObject();writer.WriteNumber("processId",Environment.ProcessId);writer.WriteNumber("wallSeconds",wall);writer.WriteEndObject();});
        var sorted=latency.AsSpan(0,n).ToArray();Array.Sort(sorted);double Percentile(double p)=>sorted[Math.Clamp((int)Math.Ceiling(n*p)-1,0,n-1)];int exceeded=0;double sum=0;for(int i=0;i<n;i++){sum+=latency[i];if(latency[i]>15.625)exceeded++;}
        byte[]? saved=null,hit=null;var coldSave=Timed(()=>saved=game.Save());var cachedSave=Timed(()=>hit=game.Save());Equal(saved!,hit!,"trial-cold-and-hit-full-array-equal");
        PhysicsLargeMutableGame? loaded=null;var fullLoad=Timed(()=>loaded=PhysicsLargeMutableGame.FromSave(saved!));Equal(saved!,loaded!.Save(),"trial-ended-full-load-canonical");
        var target=game.CurrentBodies.Single(body=>body.Slot==1);game.Execute(PhysicsLargeMutableGame.ImpulseCommand(target,new(LargeMutableScene.S/128,0,0)),Logic);Execute(game,"rng");byte[] pending=game.Save();var resumed=PhysicsLargeMutableGame.FromSave(pending);resumed.UseJobs(jobs);Equal(pending,resumed.Save(),"trial-two-pending-operations-load-canonical");
        game.Execute(Step,Logic);resumed.Execute(Step,Logic);Equal(game.Save(),resumed.Save(),"trial-ended-pending-one-step-resume-fullbytes");string delta=Delta(game.LastStepChanges!);Require(delta==Delta(resumed.LastStepChanges!),"trial-ended-pending-one-step-resume-full-delta-events");
        WriteJson(Path.Combine(output,"report.json"),writer=>
        {
            writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteString("case",name);writer.WriteString("checkpoint","see-product-source-inventory");writer.WriteString("runtime","CoreCLR");writer.WriteNumber("processId",Environment.ProcessId);writer.WriteNumber("logicalProcessors",Environment.ProcessorCount);writer.WriteNumber("workers",4);writer.WriteNumber("bodies",actualBodies);writer.WriteNumber("staticBodies",1);writer.WriteNumber("dynamicBodies",actualBodies-1);writer.WriteNumber("planes",1);writer.WriteNumber("warmNormalTicks",warm);writer.WriteNumber("sleepingDynamicBodies",actualSleeping);writer.WriteNumber("activeDynamicBodies",actualActive);writer.WriteNumber("lastVelocityIslandJobs",solver.VelocityIslandJobs);writer.WriteNumber("lastPositionIslandJobs",solver.PositionIslandJobs);writer.WriteNumber("lastVelocityJobRanges",solver.VelocityJobRanges);writer.WriteNumber("lastPositionJobRanges",solver.PositionJobRanges);writer.WriteNumber("measuredTicks",n);writer.WriteNumber("startTick",initialTick);writer.WriteNumber("endTick",finalTick);writer.WriteNumber("wallSeconds",wall);writer.WriteNumber("latencyBufferBytes",latency.Length*sizeof(double));writer.WriteNumber("p50Milliseconds",Percentile(.50));writer.WriteNumber("p95Milliseconds",Percentile(.95));writer.WriteNumber("p99Milliseconds",Percentile(.99));writer.WriteNumber("maxMilliseconds",sorted[^1]);writer.WriteNumber("meanMilliseconds",sum/n);writer.WriteNumber("ticksOver15_625Milliseconds",exceeded);writer.WriteNumber("allThreadAllocatedBytes",bytes);writer.WriteNumber("gen0Collections",g0);writer.WriteNumber("gen1Collections",g1);writer.WriteNumber("gen2Collections",g2);writer.WriteBoolean("serverGC",GCSettings.IsServerGC);writer.WriteString("gcLatencyMode",GCSettings.LatencyMode.ToString());writer.WriteNumber("processLifetimePeakWorkingSetBytesAtWindowEnd",peakWorking);writer.WriteNumber("privateMemoryBytesAtWindowEnd",privateEnd);writer.WriteNumber("workingSetBytesAtWindowEnd",workingEnd);
            Measurement(writer,"explicitColdSave",coldSave);Measurement(writer,"explicitCacheHitSave",cachedSave);Measurement(writer,"fullLoad",fullLoad);writer.WriteNumber("gameSnapshotBytes",saved!.Length);writer.WriteString("endedSha256",Hash(saved!));writer.WriteString("pendingSha256",Hash(pending));writer.WriteString("resumeSha256",Hash(game.Save()));writer.WriteString("resumeDeltaEventsSha256",delta);
            if(!sleep)BurstMeasurements(writer);
            writer.WriteString("scope","One normal-tiered-JIT, natural-GC 30s wall window of actual Game.Execute(Step) only, including its trusted candidate Fork/compact physics+ECS/internal size count. No host checkpoint/Save/Load/Inspect/public owner-copy getters/renderer in measured window, no forced GC or perTick serialization. Preallocated latency buffer. Child all-thread allocation includes actual execution and scalar instrumentation; parent sampled private-memory peak is reported separately. Peak working set is process lifetime through window end including constructor/warm. Explicit cold Save, cache-hit Save, full external Load and two pending operations + one resumed suffix Step are outside window. Contact-free mixed raw Sphere/Box, zero gravity and no CCD/joints; not general dense-contact/Controller/GPU certification.");writer.WriteEndObject();
        });
    }
    private static byte[] GameBytes(byte[] owner)
    {int meta=BinaryPrimitives.ReadInt32LittleEndian(owner.AsSpan(12)),length=BinaryPrimitives.ReadInt32LittleEndian(owner.AsSpan(16));return owner.AsSpan(24+meta,length).ToArray();}
    private static void Startup(string program,string sourcePath,string dotnet,string output)
    {
        string source=File.ReadAllText(sourcePath,DevelopmentFormat.Utf8);const ulong seed=0x739f123456abcdef;
        var initial=new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large1000,PhysicsLargeMutableRecipe.NaturalSleep,initialCount:3,seed:seed);var owner=new DevelopmentOwner(initial,source);byte[] saved=owner.Save();string snapshot=Path.Combine(output,"startup.devhost");File.WriteAllBytes(snapshot,saved);
        string runnerOutput=Path.Combine(output,"runner");var start=new ProcessStartInfo(dotnet){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string arg in new[]{program,"--development-runner","--cpu","--output",runnerOutput,"--game-profile","large1000","--snapshot",snapshot,"--restore-mode","exact","--workers","2","--log-level","play"})start.ArgumentList.Add(arg);
        foreach(string key in JitOverrides)start.Environment.Remove(key);
        start.Environment["DOTNET_MODIFIABLE_ASSEMBLIES"]="debug";
        using var child=Process.Start(start)??throw new DevelopmentException("trial-startup-process");var stderr=child.StandardError.ReadToEndAsync();int sequence=0;
        try
        {
            DevelopmentPacket Read()=>Task.Run(()=>DevelopmentWire.Read(child.StandardOutput.BaseStream)??throw new DevelopmentException("trial-startup-eof")).WaitAsync(TimeSpan.FromSeconds(90)).GetAwaiter().GetResult();
            DevelopmentPacket Send(string action,string[]? args=null){var request=new DevelopmentRequest(++sequence,action,args??[]);DevelopmentWire.Write(child.StandardInput.BaseStream,new(1,JsonSerializer.SerializeToUtf8Bytes(request,DevelopmentJson.Default.DevelopmentRequest),[],[]));var packet=Read();var reply=DevelopmentRunner.ReadReply(packet);Require(reply.Sequence==sequence&&reply.ProcessId==child.Id&&reply.Status=="ok"&&packet.Image.Length==0,"trial-startup-"+action+"-cpu-wire");return packet;}
            var ready=Read();var reply=DevelopmentRunner.ReadReply(ready);Require(reply.Sequence==0&&reply.Status=="ready"&&reply.ProcessId==child.Id&&ready.Image.Length==0,"trial-startup-ready-cpu");Equal(saved,ready.State,"trial-startup-saved-factory-full-owner-exact");
            var decoded=PhysicsLargeMutableGame.FromSave(GameBytes(ready.State));Require(decoded.Recipe==PhysicsLargeMutableRecipe.NaturalSleep&&decoded.InitialCount==3&&decoded.Seed==seed&&reply.Entities.Length==2&&reply.Entities.Single(e=>e.Name=="large/aggregate").Fields.Single(f=>f.Name=="workerCount").Value=="2","trial-startup-inherit-custom-seed-recipe-count-workers");
            var play=Send("play");Require(DevelopmentRunner.ReadReply(play).RunMode=="playing","trial-startup-play");var stepped=Send("fixed-step",["8"]);var paused=Send("pause");Require(DevelopmentRunner.ReadReply(paused).RunMode=="paused"&&DevelopmentRunner.ReadReply(paused).Tick==8,"trial-startup-fixed-eight-and-pause");
            decoded=PhysicsLargeMutableGame.FromSave(GameBytes(stepped.State));Require(decoded.Seed==seed&&decoded.Recipe==PhysicsLargeMutableRecipe.NaturalSleep&&decoded.PhysicsTick==8&&decoded.BodyCount==3,"trial-startup-fixed-eight-game-authority");Equal(GameBytes(stepped.State),GameBytes(paused.State),"trial-startup-pause-game-exact");
            using var manualJobs=new JobScheduler(2);var manual=new PhysicsLargeMutableGame(PhysicsLargeMutableProfile.Large1000,PhysicsLargeMutableRecipe.NaturalSleep,initialCount:3,seed:seed);manual.UseJobs(manualJobs);
            for(int i=0;i<8;i++)manual.Execute(Step,Logic);
            Equal(manual.Save(),GameBytes(stepped.State),"trial-startup-fixed-eight-complete-public-manual-reference");
            var exited=Send("exit");Equal(paused.State,exited.State,"trial-startup-exit-owner-exact");Require(child.WaitForExit(15000)&&child.ExitCode==0,"trial-startup-normal-exit");File.WriteAllText(Path.Combine(output,"stderr.txt"),stderr.GetAwaiter().GetResult());
            Require(!Directory.GetFiles(runnerOutput,"*.packet",SearchOption.AllDirectories).Any()&&!Directory.GetFiles(runnerOutput,"*.ndjson",SearchOption.AllDirectories).Any(),"trial-startup-play-no-operation-logs");
            WriteJson(Path.Combine(output,"report.json"),writer=>{writer.WriteStartObject();writer.WriteString("status","passed");writer.WriteString("mode","generic-large-runner-startup");writer.WriteString("programSha256",Hash(File.ReadAllBytes(program)));writer.WriteString("sourceSha256",DevelopmentFormat.Hash(source));writer.WriteString("runnerBuildHash",reply.BuildHash);writer.WriteString("runnerModuleVersionId",reply.ModuleVersionId);writer.WriteNumber("runnerProcessId",child.Id);writer.WriteString("savedSha256",Hash(saved));writer.WriteString("fixedEightOwnerSha256",Hash(paused.State));writer.WriteString("manualEightGameSha256",Hash(manual.Save()));writer.WriteString("recipe","NaturalSleep");writer.WriteNumber("seed",seed);writer.WriteNumber("initialCount",3);writer.WriteNumber("workers",2);string exit=Path.Combine(runnerOutput,"exit.json");if(File.Exists(exit)){Require(new FileInfo(exit).Length<=256*1024,"trial-startup-exit-report-bounded");using var json=JsonDocument.Parse(File.ReadAllBytes(exit));Require(json.RootElement.GetProperty("status").GetString()=="passed","trial-startup-exit-report-passed");writer.WritePropertyName("runnerExit");json.RootElement.WriteTo(writer);}writer.WriteString("scope","One actual CPU DPDEV002 runner child, public DEVHOST1 saved startup factory inherits NaturalSleep/custom seed/count. Play → fixed-step8 → Pause → Exit, complete LMUTGM01 bytes match a separate public manual eight-Step owner under workers2 and default unchanged logic. No operation logs under Play. Generic wire/primitive metadata only; no private generated SDK Types, UI/GPU, Method or old suites.");writer.WriteEndObject();});
        }
        finally
        {
            if(!child.HasExited){child.Kill(true);child.WaitForExit(10000);}
            try{File.WriteAllText(Path.Combine(output,"stderr.txt"),stderr.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());}
            catch(Exception error){File.WriteAllText(Path.Combine(output,"stderr.txt"),"Nested runner stderr could not be collected: "+error.Message);}
        }
    }
    internal static int Run(string[] args)
    {
        string? output=null,name=null,program=null,source=null,dotnet=null;
        try
        {
            for(int i=0;i<args.Length;i++)switch(args[i]){case "--large-mutable-trial":break;case "--case":name=args[++i];break;case "--output":output=args[++i];break;case "--startup-program":program=args[++i];break;case "--startup-source":source=args[++i];break;case "--dotnet":dotnet=args[++i];break;default:throw new ArgumentException("Unknown trial option "+args[i]);}
            if(!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported||JitOverrides.Any(key=>Environment.GetEnvironmentVariable(key) is not null))throw new ArgumentException("Use normal CoreCLR without tiered/JIT override environment variables.");
            if(output is null||!Path.IsPathFullyQualified(output)||Path.Exists(output)||name is not("verify" or "receipt" or "cost" or "host" or "burst1000" or "sleep4000" or "startup"))throw new ArgumentException("Use a trial case and a new absolute output directory.");
            Directory.CreateDirectory(output);
            if(name=="verify")CacheChecks(output);else if(name=="receipt")LargeMutableBodyReceiptChecks.Verify(output);else if(name=="cost")LargeMutableCostChecks.Verify(output);else if(name=="host")LargeMutableHostCostChecks.Verify(output);else if(name=="startup")Startup(program??throw new ArgumentException("startup program"),source??throw new ArgumentException("startup source"),dotnet??throw new ArgumentException("dotnet"),output);else Window(name,output);
            Console.WriteLine("passed large mutable trial "+name);return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);if(output is not null&&Directory.Exists(output))WriteJson(Path.Combine(output,"failure.json"),writer=>{writer.WriteStartObject();writer.WriteString("status","failed");writer.WriteString("case",name);writer.WriteString("error",error.ToString());writer.WriteEndObject();});return 1;}
    }
}
