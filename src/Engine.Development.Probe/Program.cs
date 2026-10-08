using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Development;

namespace Engine.Development.Probe;

// These fixtures exercise the host mechanism through public interfaces. FakeCode is deliberately
// not evidence of real IL updates, collectible contexts, native publishing, GPU capture or Console UI.
internal static partial class Program
{
    private static readonly List<string> Rows=[];
    private static int checks;
    private static string output="";
    private const string Source1="probe-add-one",Source2="probe-add-two";
    private static int Main(string[] args)
    {
        bool loggingOnly=args.Length>0&&args[0]=="--logging-only",historyOnly=args.Length>0&&args[0]=="--bounded-history-only",fixedStepOnly=args.Length>0&&args[0]=="--fixed-step-only";string[] parameters=loggingOnly||historyOnly||fixedStepOnly?args[1..]:args;
        output=parameters.Length==2&&parameters[0]=="--output"?Path.GetFullPath(parameters[1]):
            parameters.Length==0?Path.GetFullPath(Path.Combine("artifacts","development-probe","run-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+Environment.ProcessId.ToString(CultureInfo.InvariantCulture))):"";
        if(output.Length==0){Console.Error.WriteLine("Usage: Engine.Development.Probe [--logging-only|--bounded-history-only|--fixed-step-only] [--output <fresh-directory>]");return 2;}
        if(Directory.Exists(output)||File.Exists(output)){Console.Error.WriteLine("Output must be a fresh directory.");return 2;}
        Directory.CreateDirectory(output);var start=DateTime.UtcNow;string? failure=null;
        try { if(loggingOnly)LoggingChecks();else if(historyOnly)BoundedHistoryChecks();else if(fixedStepOnly)FixedStepChecks();else{OwnerChecks();ForkChecks();CachedReplayChecks();BoundedHistoryChecks();WireChecks();RunnerChecks();StagedCaptureChecks();LoggingChecks();FixedStepChecks();} }
        catch(Exception e){failure=e.ToString();Console.Error.WriteLine(failure);}
        string payload=string.Join('\n',Rows)+"\n";byte[] bytes=DevelopmentFormat.Utf8.GetBytes(payload);
        File.WriteAllBytes(Path.Combine(output,"payload.tsv"),bytes);
        var report=new ProbeReport(failure is null?"success":"failed",checks,Rows.Count,
            RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",Environment.ProcessId,
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),start.ToString("O",CultureInfo.InvariantCulture),
            (DateTime.UtcNow-start).TotalSeconds,DevelopmentFormat.Hash(bytes),failure,
            "Public Development boundary with deterministic fake game/code; no IL/GPU/Console acceptance.");
        File.WriteAllBytes(Path.Combine(output,"report.json"),JsonSerializer.SerializeToUtf8Bytes(report,ProbeJson.Default.ProbeReport));
        Console.WriteLine(report.Status+" checks="+checks.ToString(CultureInfo.InvariantCulture)+" payload="+report.PayloadSha256);
        return failure is null?0:1;
    }

    private static void Check(string name,bool condition)
    {if(!condition)throw new InvalidOperationException("PROBE_ASSERT: "+name);checks++;Rows.Add(name+"\tok");}
    private static void Equal(string name,byte[] actual,byte[] expected)=>Check(name,actual.AsSpan().SequenceEqual(expected));
    private static void Reject(string name,Action action,string code)
    {
        Exception? thrown=null;try{action();}catch(Exception e){thrown=e;}
        Check(name,thrown is not null&&thrown.Message.StartsWith(code,StringComparison.Ordinal));
    }
    private static void RejectType<T>(string name,Action action) where T:Exception
    {
        Exception? thrown=null;try{action();}catch(Exception e){thrown=e;}
        Check(name,thrown is T);
    }
    private static byte[] Encode(DevelopmentControl value)=>JsonSerializer.SerializeToUtf8Bytes(value,DevelopmentJson.Default.DevelopmentControl);
    private static DevelopmentOwner Initial(int padding=0)=>new(new FakeGame(padding),Source1);
    private static long Logic1(long state,long delta)=>checked(state+delta);
    private static long Logic2(long state,long delta)=>checked(state+2*delta);
    private static FakeGame Game(DevelopmentOwner owner)=>(FakeGame)owner.Game;
    private static byte[] Rehash(byte[] bytes)
    {SHA256.HashData(bytes.AsSpan(0,bytes.Length-32),bytes.AsSpan(bytes.Length-32));return bytes;}
    private static byte[] Checkpoint(byte[] metadata,byte[] saved)
    {
        var bytes=new byte[checked(metadata.Length+saved.Length+56)];"DEVHOST1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8),1);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12),metadata.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16),saved.Length);metadata.CopyTo(bytes,24);saved.CopyTo(bytes,24+metadata.Length);return Rehash(bytes);
    }
    private static void OwnerChecks()
    {
        var initial=new FakeGame();var owner=new DevelopmentOwner(initial,Source1);byte[] baseline=owner.Save();
        initial.Execute(new("set",["91"]),Logic1);Equal("owner.initial-owned",owner.Save(),baseline);
        Game(owner).Execute(new("set",["92"]),Logic1);Equal("owner.game-copy",owner.Save(),baseline);
        var exported=owner.Control;exported.Branches[0].InitialGame[0]^=1;exported.Branches[0]=exported.Branches[0] with{Source="changed"};
        Equal("owner.control-owned",owner.Save(),baseline);
        byte[] publicSave=owner.Save();publicSave[0]^=1;Equal("owner.save-owned",owner.Save(),baseline);
        string[] arguments=["7"];var queued=owner.Prepare(new("queue",arguments),Logic1);arguments[0]="900";
        Check("owner.pending-full",Game(queued).Pending==7&&queued.Control.Branches[0].Commands[0].Arguments[0]=="7");
        var queueCopy=queued.Control;queueCopy.Branches[0].Commands[0].Arguments[0]="701";
        Check("owner.command-copy",queued.Control.Branches[0].Commands[0].Arguments[0]=="7");
        Equal("owner.prepare-retains-old",owner.Save(),baseline);
        byte[] pending=queued.Save();Equal("owner.pending-replay-load",DevelopmentOwner.Load(pending,new FakeGame(),Logic1).Save(),pending);
        Equal("owner.pending-replay",queued.Prepare(new("replay",[]),Logic1).Save(),pending);
        var stepped=queued.Prepare(new("step",[]),Logic1);Check("owner.step-applies-pending",Game(stepped).Value==7&&Game(stepped).Pending is null&&Game(stepped).Tick==1);
        var play=stepped.Prepare(new("play",[]),Logic1);Check("owner.play-not-journaled",play.Control.RunMode=="playing"&&play.Control.Revision==3&&play.Control.Branches[0].Commands.Length==2);
        var pause=play.Prepare(new("pause",[]),Logic1);Check("owner.pause-not-journaled",pause.Control.RunMode=="paused"&&pause.Control.Revision==4&&pause.Control.Branches[0].Commands.Length==2);
        byte[] before=pause.Save();Reject("owner.late-failure",()=>pause.Prepare(new("fail",[]),Logic1),"FIXTURE_LATE_FAILURE");Equal("owner.late-failure-holds",pause.Save(),before);
        Reject("owner.invalid-command",()=>pause.Prepare(new("step",new string[33]),Logic1),"DEVELOPMENT_COMMAND");Equal("owner.invalid-command-holds",pause.Save(),before);
        var branch=queued.PrepareCode(Source2);Check("owner.branch-keeps-game",Game(branch).Pending==7&&branch.Control.SimEpoch==2&&branch.Control.RunMode=="paused");
        Equal("owner.branch-start-full",branch.Control.Branches[1].InitialGame,queued.Game.Save());
        Check("owner.old-branch-retained",branch.Control.Branches[0].Source==Source1&&branch.Control.Branches[0].Commands.Length==1);
        branch=branch.Prepare(new("step",[]),Logic2);Check("owner.current-branch-new-logic",Game(branch).Value==14&&Game(branch).Tick==1);
        Equal("owner.branch-replay",branch.Prepare(new("replay",[]),Logic2).Save(),branch.Save());
        Equal("owner.branch-load",DevelopmentOwner.Load(branch.Save(),new FakeGame(),Logic2).Save(),branch.Save());
        Reject("owner.wrong-logic-replay",()=>DevelopmentOwner.Load(branch.Save(),new FakeGame(),Logic1),"DEVELOPMENT_REPLAY");
        var control=branch.Control;var changed=control.Branches.ToArray();changed[^1]=changed[^1] with{Commands=[new("set",["99"])]};
        Reject("owner.rehashed-history",()=>DevelopmentOwner.Load(Checkpoint(Encode(control with{Branches=changed}),branch.Game.Save()),new FakeGame(),Logic2),"DEVELOPMENT_REPLAY");
        changed=control.Branches.ToArray();byte[] alias=changed[0].InitialGame.ToArray();BinaryPrimitives.WriteInt32LittleEndian(alias.AsSpan(44),1);Rehash(alias);
        changed[0]=changed[0] with{InitialGame=alias};
        Reject("owner.old-branch-canonical",()=>DevelopmentOwner.Load(Checkpoint(Encode(control with{Branches=changed}),branch.Game.Save()),new FakeGame(),Logic2),"DEVELOPMENT_BRANCH_GAME_CANONICAL");
        changed=control.Branches.ToArray();byte[] bad=changed[0].InitialGame.ToArray();bad[0]^=1;Rehash(bad);changed[0]=changed[0] with{InitialGame=bad};
        Reject("owner.old-branch-codec",()=>DevelopmentOwner.Load(Checkpoint(Encode(control with{Branches=changed}),branch.Game.Save()),new FakeGame(),Logic2),"FIXTURE_HEADER");
        byte[] gameAlias=branch.Game.Save();BinaryPrimitives.WriteInt32LittleEndian(gameAlias.AsSpan(44),1);Rehash(gameAlias);
        Reject("owner.current-game-canonical",()=>DevelopmentOwner.Load(Checkpoint(Encode(control),gameAlias),new FakeGame(),Logic2),"DEVELOPMENT_GAME_CANONICAL");
        CheckpointCorruption(branch);
        Rows.Add("owner.branch.save\t"+DevelopmentFormat.Hash(branch.Save()));
    }
    private static void CheckpointCorruption(DevelopmentOwner owner)
    {
        byte[] source=owner.Save();byte[] copy=source.ToArray();copy[^1]^=1;
        Reject("checkpoint.hash",()=>DevelopmentOwner.Load(copy,new FakeGame(),Logic2),"DEVELOPMENT_CHECKPOINT_HASH");
        copy=source.ToArray();BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(20),1);Rehash(copy);
        Reject("checkpoint.reserved",()=>DevelopmentOwner.Load(copy,new FakeGame(),Logic2),"DEVELOPMENT_CHECKPOINT_HEADER");
        copy=source.ToArray();BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(12),int.MaxValue);Rehash(copy);
        Reject("checkpoint.length-overflow",()=>DevelopmentOwner.Load(copy,new FakeGame(),Logic2),"DEVELOPMENT_CHECKPOINT_LENGTH");
        copy=source[..^1];Reject("checkpoint.truncated",()=>DevelopmentOwner.Load(copy,new FakeGame(),Logic2),"DEVELOPMENT_CHECKPOINT_LENGTH");
        Reject("checkpoint.short",()=>DevelopmentOwner.Load(new byte[55],new FakeGame(),Logic2),"DEVELOPMENT_CHECKPOINT_HEADER");
        var c=owner.Control;
        Reject("checkpoint.epoch-count",()=>DevelopmentOwner.Load(Checkpoint(Encode(c with{SimEpoch=c.SimEpoch+1}),owner.Game.Save()),new FakeGame(),Logic2),"DEVELOPMENT_CONTROL");
        Reject("checkpoint.profile",()=>DevelopmentOwner.Load(Checkpoint(Encode(c with{Profile="different"}),owner.Game.Save()),new FakeGame(),Logic2),"DEVELOPMENT_CONTROL");
        var branches=c.Branches.ToArray();branches[^1]=branches[^1] with{Commands=[new("capture",[])]};
        Reject("checkpoint.journal-control",()=>DevelopmentOwner.Load(Checkpoint(Encode(c with{Branches=branches}),owner.Game.Save()),new FakeGame(),Logic2),"DEVELOPMENT_JOURNAL_ACTION");
        string json=DevelopmentFormat.Utf8.GetString(Encode(c));byte[] unknown=DevelopmentFormat.Utf8.GetBytes("{\"unexpected\":0,"+json[1..]);
        RejectType<JsonException>("checkpoint.unknown-field",()=>DevelopmentOwner.Load(Checkpoint(unknown,owner.Game.Save()),new FakeGame(),Logic2));
        byte[] duplicate=DevelopmentFormat.Utf8.GetBytes("{\"version\":1,"+json[1..]);
        Reject("checkpoint.duplicate",()=>DevelopmentOwner.Load(Checkpoint(duplicate,owner.Game.Save()),new FakeGame(),Logic2),"DEVELOPMENT_DUPLICATE_JSON");
        Reject("checkpoint.utf8",()=>DevelopmentOwner.Load(Checkpoint([0x7b,0x22,0x78,0x22,0x3a,0x22,0xc0,0xaf,0x22,0x7d],owner.Game.Save()),new FakeGame(),Logic2),"DEVELOPMENT_UTF8");
        Equal("checkpoint.rejections-hold-source",owner.Save(),source);
    }

    private static void ForkChecks()
    {
        var metrics=new ForkMetrics();var initial=new ForkFixture(metrics);initial.Execute(new("queue",["7"]),Logic1);
        var owner=new DevelopmentOwner(initial,Source1);byte[] accepted=owner.Save();
        Check("fork.constructor-fast-path",metrics.Forks==2&&metrics.Loads==0);
        initial.Execute(new("set",["90"]),Logic1);Equal("fork.initial-owned",owner.Save(),accepted);
        var clone=owner.Game;Equal("fork.copy-full-save",clone.Save(),new FakeGame().Load(owner.Control.Branches[0].InitialGame).Save());
        clone.Execute(new("set",["91"]),Logic1);clone.Execute(new("queue",["92"]),Logic1);Equal("fork.clone-owned",owner.Save(),accepted);
        var stepped=owner.Prepare(new("step",[]),Logic1);
        Check("fork.prepare-fast-path",((ForkFixture)stepped.Game).Value==7&&metrics.Loads==0);Equal("fork.prepare-old-held",owner.Save(),accepted);
        int count=metrics.Forks;metrics.Mode=ForkMode.Self;
        var loaded=DevelopmentOwner.Load(accepted,initial,Logic1);
        Equal("fork.external-load-canonical",loaded.Save(),accepted);Check("fork.external-load-uses-codec",metrics.Loads==3&&metrics.Forks==count);
        metrics.RejectLoad=true;
        Reject("fork.external-codec-rejection",()=>DevelopmentOwner.Load(accepted,initial,Logic1),"fixture-fork-codec");Check("fork.external-codec-not-fork",metrics.Loads==4&&metrics.Forks==count);
        metrics.RejectLoad=false;
        Reject("fork.later-self-getter",()=>_ = owner.Game,"DEVELOPMENT_FORK_IDENTITY");
        Reject("fork.later-self-prepare",()=>owner.Prepare(new("step",[]),Logic1),"DEVELOPMENT_FORK_IDENTITY");
        Reject("fork.later-self-branch",()=>owner.PrepareCode(Source2),"DEVELOPMENT_FORK_IDENTITY");Equal("fork.invalid-later-held",owner.Save(),accepted);
        foreach(var mode in new[]{ForkMode.Self,ForkMode.State,ForkMode.Profile,ForkMode.Contract,ForkMode.TickHz})
        {
            var rejected=new ForkFixture(new(){Mode=mode});byte[] before=rejected.Save();
            Reject("fork.reject-"+mode,()=>new DevelopmentOwner(rejected,Source1),"DEVELOPMENT_FORK_IDENTITY");Equal("fork.reject-input-held-"+mode,rejected.Save(),before);
        }
    }

    private static void CachedReplayChecks()
    {
        var metrics=new ForkMetrics();var input=new ForkFixture(metrics);input.Execute(new("queue",["5"]),Logic1);
        var root=new DevelopmentOwner(input,Source1);byte[] rootBytes=root.Save();
        var left=root.Prepare(new("step",[]),Logic1);
        var right=root.Prepare(new("queue",["11"]),Logic1).Prepare(new("step",[]),Logic1);
        var leftPending=left.Prepare(new("queue",["3"]),Logic1);
        var leftLater=leftPending.Prepare(new("step",[]),Logic1);
        Check("cache.shared-owner-results",((ForkFixture)left.Game).Value==5&&((ForkFixture)right.Game).Value==11&&((ForkFixture)leftLater.Game).Value==8);
        DevelopmentOwner[] siblings=[right,leftLater,left,leftPending,root];
        for(int i=0;i<siblings.Length;i++)
        {
            var sibling=siblings[i];byte[] before=sibling.Save();
            Equal("cache.sibling-replay-"+i,sibling.Prepare(new("replay",[]),Logic1).Save(),before);
            Equal("cache.sibling-original-held-"+i,sibling.Save(),before);
        }
        Equal("cache.shared-root-held",root.Save(),rootBytes);
        var branch=leftPending.PrepareCode(Source2);byte[] branchBytes=branch.Save();
        Equal("cache.branch-start-full-pending",branch.Control.Branches[1].InitialGame,leftPending.Game.Save());
        var branchLeft=branch.Prepare(new("step",[]),Logic2);
        var branchRight=branch.Prepare(new("queue",["4"]),Logic2).Prepare(new("step",[]),Logic2);
        Check("cache.new-branch-results",((ForkFixture)branchLeft.Game).Value==11&&((ForkFixture)branchRight.Game).Value==13);
        Equal("cache.new-branch-left-replay",branchLeft.Prepare(new("replay",[]),Logic2).Save(),branchLeft.Save());
        Equal("cache.new-branch-right-replay",branchRight.Prepare(new("replay",[]),Logic2).Save(),branchRight.Save());
        Equal("cache.new-branch-initial-held",branch.Save(),branchBytes);
        Equal("cache.old-branch-after-new-replay",leftPending.Prepare(new("replay",[]),Logic1).Save(),leftPending.Save());
        Check("cache.internal-replay-no-codec",metrics.Loads==0);
        byte[] stable=branchLeft.Save();Reject("cache.wrong-logic-rejected",()=>branchLeft.Prepare(new("replay",[]),Logic1),"DEVELOPMENT_REPLAY");
        Equal("cache.failed-replay-current-held",branchLeft.Save(),stable);Equal("cache.failed-replay-start-held",branch.Save(),branchBytes);
        var exported=branchLeft.Control;exported.Branches[^1].InitialGame[0]^=1;Equal("cache.exported-start-owned",branchLeft.Save(),stable);
        int forks=metrics.Forks;var loaded=DevelopmentOwner.Load(stable,input,Logic2);
        Check("cache.external-all-start-codecs",metrics.Loads==4&&metrics.Forks==forks);Equal("cache.external-loaded-canonical",loaded.Save(),stable);
        Equal("cache.loaded-current-replay",loaded.Prepare(new("replay",[]),Logic2).Save(),stable);Check("cache.loaded-replay-no-new-codec",metrics.Loads==4);
    }

    private static byte[] PacketBytes(DevelopmentPacket packet)
    {using var stream=new MemoryStream();DevelopmentWire.Write(stream,packet);return stream.ToArray();}
    private static byte[] RawPacket(uint kind,byte[] metadata,byte[] state,byte[] image)
    {
        var result=new byte[metadata.Length+state.Length+image.Length+56];"DPDEV002"u8.CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8),kind);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12),metadata.Length);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(16),state.Length);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(20),image.Length);
        metadata.CopyTo(result,24);state.CopyTo(result,24+metadata.Length);image.CopyTo(result,24+metadata.Length+state.Length);return Rehash(result);
    }
    private static DevelopmentPacket Read(byte[] bytes,int fragment=3)=>DevelopmentWire.Read(new FragmentedStream(bytes,fragment))??throw new InvalidOperationException("FIXTURE_EOF");
    private static void WireChecks()
    {
        byte[] metadata=DevelopmentFormat.Utf8.GetBytes("{\"message\":\"日本語🙂\",\"nested\":[{\"value\":1}]}");
        byte[] saved=new byte[5*1024*1024+17];for(int i=0;i<saved.Length;i++)saved[i]=(byte)(i*31+7);
        byte[] image=new byte[DevelopmentWire.MaximumImageBytes];for(int i=0;i<image.Length;i++)image[i]=(byte)(i*13+5);
        var packet=new DevelopmentPacket(2,metadata,saved,image);byte[] bytes=PacketBytes(packet),independent=RawPacket(2,metadata,saved,image);
        Equal("wire.independent-layout-hash",bytes,independent);Check("wire.over-4mib",bytes.Length>4*1024*1024);
        foreach(int fragment in new[]{1,3,127,4093})
        {var parsed=Read(bytes,fragment);Equal("wire.fragment-"+fragment.ToString(CultureInfo.InvariantCulture)+"-meta",parsed.Metadata,metadata);Equal("wire.fragment-"+fragment.ToString(CultureInfo.InvariantCulture)+"-state",parsed.State,saved);Equal("wire.fragment-"+fragment.ToString(CultureInfo.InvariantCulture)+"-image",parsed.Image,image);}
        var first=Read(bytes);first.Metadata[0]^=1;first.State[0]^=1;first.Image[0]^=1;
        Equal("wire.read-own-state",Read(bytes).State,saved);Equal("wire.read-own-image",Read(bytes).Image,image);
        byte[] sourceHash=SHA256.HashData(bytes);metadata[0]^=1;saved[0]^=1;image[0]^=1;
        Equal("wire.write-own-bytes",SHA256.HashData(bytes),sourceHash);
        byte[] tiny=PacketBytes(new(1,"{}"u8.ToArray(),[],[]));using var multi=new FragmentedStream([..tiny,..tiny],2);
        Check("wire.multi-first",DevelopmentWire.Read(multi)?.Kind==1);Check("wire.multi-second",DevelopmentWire.Read(multi)?.Kind==1);Check("wire.clean-eof",DevelopmentWire.Read(multi) is null);
        foreach(int length in new[]{1,23,24,25,tiny.Length-1})RejectType<EndOfStreamException>("wire.truncated-"+length.ToString(CultureInfo.InvariantCulture),()=>Read(tiny[..length]));
        var corrupt=tiny.ToArray();corrupt[0]^=1;Reject("wire.magic",()=>Read(corrupt),"DEVELOPMENT_WIRE_MAGIC");
        corrupt=tiny.ToArray();corrupt[^1]^=1;Reject("wire.hash",()=>Read(corrupt),"DEVELOPMENT_WIRE_HASH");
        foreach(var mutation in new[]{(8,uint.MaxValue),(12,0u),(12,0x80000000u),(12,(uint)DevelopmentWire.MaximumMetadataBytes+1),(16,uint.MaxValue),(16,(uint)DevelopmentFormat.MaximumCheckpointBytes+1),(20,1u),(20,(uint)DevelopmentWire.MaximumImageBytes)})
        {
            var invalid=tiny[..24];BinaryPrimitives.WriteUInt32LittleEndian(invalid.AsSpan(mutation.Item1),mutation.Item2);
            Reject("wire.header-"+mutation.Item1.ToString(CultureInfo.InvariantCulture)+"-"+mutation.Item2.ToString(CultureInfo.InvariantCulture),()=>Read(invalid),"DEVELOPMENT_WIRE_SIZE");
        }
        Reject("wire.nested-duplicate",()=>Read(RawPacket(1,"{\"x\":[{\"a\":1,\"a\":2}]}"u8.ToArray(),[],[])),"DEVELOPMENT_DUPLICATE_JSON");
        Reject("wire.escaped-duplicate",()=>Read(RawPacket(1,"{\"a\":1,\"\\u0061\":2}"u8.ToArray(),[],[])),"DEVELOPMENT_DUPLICATE_JSON");
        Reject("wire.utf8-overlong",()=>Read(RawPacket(1,[0x7b,0x22,0x61,0x22,0x3a,0x22,0xc0,0xaf,0x22,0x7d],[],[])),"DEVELOPMENT_UTF8");
        Reject("wire.utf8-surrogate",()=>Read(RawPacket(1,[0x7b,0x22,0x61,0x22,0x3a,0x22,0xed,0xa0,0x80,0x22,0x7d],[],[])),"DEVELOPMENT_UTF8");
        Reject("wire.trailing-json",()=>Read(RawPacket(1,"{}{}"u8.ToArray(),[],[])),"DEVELOPMENT_JSON");
        using var untouched=new MemoryStream();Reject("wire.write-before-validation",()=>DevelopmentWire.Write(untouched,new(1,"{\"a\":0,\"a\":1}"u8.ToArray(),[],[])),"DEVELOPMENT_DUPLICATE_JSON");Check("wire.invalid-write-no-prefix",untouched.Length==0);
        byte[] hugeState=Initial(5*1024*1024).Save();Check("wire.full-owner-over-4mib",hugeState.Length>4*1024*1024&&hugeState.Length<=DevelopmentFormat.MaximumCheckpointBytes);
        var hugePacket=Read(PacketBytes(new(2,"{}"u8.ToArray(),hugeState,[])),127);
        Equal("wire.full-owner-bytes",hugePacket.State,hugeState);Equal("wire.full-owner-replay",DevelopmentOwner.Load(hugePacket.State,new FakeGame(),Logic1).Save(),hugeState);
        Rows.Add("wire.large-owner.sha256\t"+DevelopmentFormat.Hash(hugeState));Rows.Add("wire.large-state.sha256\t"+DevelopmentFormat.Hash(Read(bytes).State));
    }

    private static DevelopmentRunner Runner(string name,FakeCode code,Func<IDevelopmentGame,string,long,byte[]>? capture=null)
    {
        string path=Path.Combine(output,name);Directory.CreateDirectory(path);
        return new(Initial(),code,capture??((_,_,_)=>[]),path,"probe-build","probe-runtime");
    }
    private static byte[] Disk(string name)=>File.ReadAllBytes(Path.Combine(output,name,"last-checkpoint.devhost"));
    private static void RunnerChecks()
    {
        using var code=new FakeCode();byte[] captureImage=new byte[DevelopmentWire.MaximumImageBytes];captureImage[0]=17;captureImage[^1]=89;
        var runner=Runner("healthy",code,(_,_,_)=>captureImage);var ready=runner.Ready();var readyReply=DevelopmentRunner.ReadReply(ready);
        Check("runner.ready",readyReply.Sequence==0&&readyReply.Status=="ready"&&readyReply.Tick==0&&readyReply.SimEpoch==1);
        byte[] initial=Disk("healthy");Equal("runner.ready-checkpoint",ready.State,initial);
        byte[] imageAtReady=ready.Image.ToArray();captureImage[0]=91;ready.Image[0]=101;
        var rejected=runner.Execute(new(1,"unknown",[]));Check("runner.rejection",DevelopmentRunner.ReadReply(rejected).Status=="rejected");
        Equal("runner.capture-owned",rejected.Image,imageAtReady);Equal("runner.rejected-checkpoint-held",Disk("healthy"),initial);
        Reject("runner.sequence-conflict",()=>runner.Execute(new(3,"capture",[])),"DEVELOPMENT_SEQUENCE");
        var queued=runner.Execute(new(2,"queue",["7"]));Check("runner.sequence-recovers",DevelopmentRunner.ReadReply(queued).Sequence==2);
        Check("runner.pending-roundtrip",Game(DevelopmentOwner.Load(queued.State,new FakeGame(),code.Step)).Pending==7);
        Equal("runner.checkpoint-before-ack",Disk("healthy"),queued.State);
        Equal("runner.operation-full-packet",Read(File.ReadAllBytes(Path.Combine(output,"healthy","operations","000002.packet"))).State,queued.State);
        byte[] pending=queued.State.ToArray();var step=runner.Execute(new(3,"step",[]));Check("runner.step-value",Game(runner.Owner).Value==7&&DevelopmentRunner.ReadReply(step).Tick==1);
        var restored=runner.Execute(new(4,"restore",[]),pending);Equal("runner.restore-pending",restored.State,pending);
        var play=runner.Execute(new(5,"play",[]));Check("runner.play",DevelopmentRunner.ReadReply(play).RunMode=="playing");
        var method=runner.Execute(new(6,"method",[],Source2));var methodReply=DevelopmentRunner.ReadReply(method);
        Check("runner.method-boundary",methodReply.CodeResult?.Applied==true&&methodReply.CodeGeneration==1&&methodReply.SimEpoch==2&&methodReply.RunMode=="paused");
        Check("runner.method-pending",Game(runner.Owner).Pending==7);
        var stepped=runner.Execute(new(7,"step",[]));Check("runner.method-result",Game(runner.Owner).Value==14&&DevelopmentRunner.ReadReply(stepped).Tick==1);
        Equal("runner.current-branch-replay",runner.Execute(new(8,"replay",[])).State,stepped.State);
        var oldCode=runner.Execute(new(9,"restore",[]),pending);Check("runner.restore-source-rejection",DevelopmentRunner.ReadReply(oldCode).Code=="DEVELOPMENT_RESTORE_CODE");Equal("runner.restore-source-holds",Disk("healthy"),stepped.State);
        BindingChecks(stepped);
        using(var rejectedCode=new FakeCode{Mode=ApplyMode.Reject})
        {
            var r=Runner("compile-rejected",rejectedCode);_=r.Ready();byte[] saved=Disk("compile-rejected");var response=DevelopmentRunner.ReadReply(r.Execute(new(1,"method",[],Source2)));
            Check("runner.compile-rejected",response.Status=="rejected"&&response.Code=="fixture-compile-rejected"&&response.CodeResult?.Applied==false);
            Equal("runner.compile-holds",Disk("compile-rejected"),saved);Check("runner.compile-code-held",rejectedCode.Source==Source1&&rejectedCode.Generation==0);
            Check("runner.compile-can-continue",DevelopmentRunner.ReadReply(r.Execute(new(2,"step",[]))).Tick==1);
        }
        PreApplyChecks();PoisonChecks();RunStreamChecks();
    }
    private static void PreApplyChecks()
    {
        using(var code=new FakeCode())
        {
            var runner=Runner("preapply-source-limit",code);_=runner.Ready();byte[] held=Disk("preapply-source-limit");
            var reply=DevelopmentRunner.ReadReply(runner.Execute(new(1,"method",[],new string('x',65537))));
            Check("runner.preapply-source-rejected",reply.Status=="rejected"&&reply.Code=="DEVELOPMENT_BRANCH");
            Check("runner.preapply-code-held",code.Source==Source1&&code.Generation==0);Equal("runner.preapply-save-held",Disk("preapply-source-limit"),held);
            Check("runner.preapply-reusable",DevelopmentRunner.ReadReply(runner.Execute(new(2,"step",[]))).Tick==1);
        }
        using(var code=new FakeCode())
        {
            var owner=Initial();for(int i=1;i<64;i++)owner=owner.PrepareCode(Source1);
            string directory=Path.Combine(output,"preapply-branch-limit");Directory.CreateDirectory(directory);
            var runner=new DevelopmentRunner(owner,code,(_,_,_)=>[],directory,"probe-build","probe-runtime");_=runner.Ready();byte[] held=Disk("preapply-branch-limit");
            var reply=DevelopmentRunner.ReadReply(runner.Execute(new(1,"method",[],Source2)));
            Check("runner.preapply-branch-limit",reply.Status=="rejected"&&reply.Code=="DEVELOPMENT_CONTROL");
            Check("runner.preapply-branch-code-held",code.Source==Source1&&code.Generation==0);Equal("runner.preapply-branch-save-held",Disk("preapply-branch-limit"),held);
            Check("runner.preapply-branch-reusable",DevelopmentRunner.ReadReply(runner.Execute(new(2,"capture",[]))).Status=="ok");
        }
        using(var code=new FakeCode())
        {
            var runner=Runner("candidate-late-failure",code);_=runner.Ready();byte[] held=Disk("candidate-late-failure");
            var reply=DevelopmentRunner.ReadReply(runner.Execute(new(1,"fail",[])));
            Check("runner.candidate-late-failure-rejected",reply.Status=="rejected"&&reply.Code=="FIXTURE_LATE_FAILURE");
            Equal("runner.candidate-late-failure-held",Disk("candidate-late-failure"),held);
            var continued=runner.Execute(new(2,"step",[]));Check("runner.candidate-late-failure-reusable",Game(DevelopmentOwner.Load(continued.State,new FakeGame(),Logic1)).Value==1);
        }
    }
    private static void BindingChecks(DevelopmentPacket source)
    {
        var state=source.State.ToArray();state[0]^=1;Reject("reply.state-binding",()=>DevelopmentRunner.ReadReply(source with{State=state}),"DEVELOPMENT_REPLY_BINDING");
        var image=source.Image.ToArray();image[0]^=1;Reject("reply.image-binding",()=>DevelopmentRunner.ReadReply(source with{Image=image}),"DEVELOPMENT_REPLY_BINDING");
        var reply=DevelopmentRunner.ReadReply(source);var frame=JsonSerializer.Deserialize(reply.FrameCanonical,DevelopmentJson.Default.DevelopmentFrameCommitment)!;
        string canonical=JsonSerializer.Serialize(frame with{Tick=frame.Tick+1},DevelopmentJson.Default.DevelopmentFrameCommitment);
        var metadata=reply with{FrameCanonical=canonical,FrameStateSha256=DevelopmentFormat.Hash(canonical)};
        Reject("reply.rehashed-frame-identity",()=>DevelopmentRunner.ReadReply(source with{Metadata=JsonSerializer.SerializeToUtf8Bytes(metadata,DevelopmentJson.Default.DevelopmentReply)}),"DEVELOPMENT_FRAME_IDENTITY");
        Reject("reply.wrong-kind",()=>DevelopmentRunner.ReadReply(source with{Kind=1}),"DEVELOPMENT_REPLY_KIND");
        Equal("reply.source-state-held",source.State,Read(PacketBytes(source)).State);
    }
    private static void PoisonChecks()
    {
        foreach(var mode in new[]{ApplyMode.ThrowAfterApply,ApplyMode.OomAfterApply,ApplyMode.WrongIdentity})
        {
            string name="poison-"+mode;using var code=new FakeCode{Mode=mode};var runner=Runner(name,code);_=runner.Ready();byte[] saved=Disk(name);
            Reject("runner.uncertain-"+mode,()=>runner.Execute(new(1,"method",[],Source2)),mode==ApplyMode.OomAfterApply?"fixture-oom":"DEVELOPMENT_POISON_AFTER_METHOD");
            Check("runner.uncertain-code-mutated-"+mode,code.Generation==1);Equal("runner.uncertain-no-checkpoint-"+mode,Disk(name),saved);
            Reject("runner.uncertain-reuse-"+mode,()=>runner.Execute(new(2,"capture",[])),"DEVELOPMENT_RUNNER_POISONED");
            Reject("runner.uncertain-ready-"+mode,()=>runner.Ready(),"DEVELOPMENT_RUNNER_POISONED");
            Check("runner.uncertain-no-ack-"+mode,!File.Exists(Path.Combine(output,name,"operations","000001.packet")));
        }
        foreach(bool method in new[]{false,true})
        {
            string name=method?"capture-after-method":"capture-after-step";using var code=new FakeCode();
            var runner=Runner(name,code,(g,_,epoch)=>g.Tick>0||epoch>1?throw new InvalidOperationException("fixture-capture"):[]);
            _=runner.Ready();byte[] before=Disk(name);
            Reject("runner.capture-failure-"+name,()=>runner.Execute(method?new(1,"method",[],Source2):new(1,"step",[])),"fixture-capture");
            Equal("runner.capture-no-checkpoint-"+name,Disk(name),before);
            Reject("runner.capture-reuse-"+name,()=>runner.Execute(new(2,"capture",[])),"DEVELOPMENT_RUNNER_POISONED");
            Reject("runner.capture-ready-"+name,()=>runner.Ready(),"DEVELOPMENT_RUNNER_POISONED");
            Check("runner.capture-no-ack-"+name,!File.Exists(Path.Combine(output,name,"operations","000001.packet")));
        }
        using var imageCode=new FakeCode();var imageRunner=Runner("invalid-capture-image",imageCode,(_,_,epoch)=>epoch>1?[1]:[]);_=imageRunner.Ready();byte[] held=Disk("invalid-capture-image");
        Reject("runner.applied-invalid-image",()=>imageRunner.Execute(new(1,"method",[],Source2)),"DEVELOPMENT_IMAGE_LENGTH");
        Equal("runner.applied-invalid-image-holds",Disk("invalid-capture-image"),held);
        Reject("runner.applied-invalid-image-reuse",()=>imageRunner.Execute(new(2,"capture",[])),"DEVELOPMENT_RUNNER_POISONED");
    }
    private static void RunStreamChecks()
    {
        using var code=new FakeCode();var runner=Runner("stream",code);using var requests=new MemoryStream();
        DevelopmentRequest[] commands=[new(1,"queue",["11"]),new(2,"step",[]),new(3,"capture",[]),new(4,"exit",[])];
        foreach(var command in commands)DevelopmentWire.Write(requests,new(1,JsonSerializer.SerializeToUtf8Bytes(command,DevelopmentJson.Default.DevelopmentRequest),[],[]));
        using var input=new FragmentedStream(requests.ToArray(),1);using var replies=new MemoryStream();runner.Run(input,replies);
        using var read=new FragmentedStream(replies.ToArray(),7);for(int i=0;i<=commands.Length;i++)
        {
            var packet=DevelopmentWire.Read(read)??throw new InvalidOperationException("FIXTURE_REPLY_MISSING");var reply=DevelopmentRunner.ReadReply(packet);
            Check("stream.reply-sequence-"+i.ToString(CultureInfo.InvariantCulture),reply.Sequence==i&&reply.Status==(i==0?"ready":"ok"));
            if(i==1)Check("stream.pending-full",Game(DevelopmentOwner.Load(packet.State,new FakeGame(),Logic1)).Pending==11);
            if(i>=2)Check("stream.applied-value-"+i.ToString(CultureInfo.InvariantCulture),Game(DevelopmentOwner.Load(packet.State,new FakeGame(),Logic1)).Value==11&&reply.Tick==1);
        }
        Check("stream.reply-eof",DevelopmentWire.Read(read) is null);Check("stream.final-value",Game(runner.Owner).Value==11);
        Equal("stream.final-checkpoint",Disk("stream"),runner.Owner.Save());Rows.Add("stream.final.sha256\t"+DevelopmentFormat.Hash(Disk("stream")));
    }
}

internal enum ApplyMode { Success,Reject,ThrowAfterApply,OomAfterApply,WrongIdentity }
internal enum ForkMode { Good,Self,State,Profile,Contract,TickHz }
internal sealed class ForkMetrics
{
    public int Forks,Loads;
    public ForkMode Mode;
    public bool RejectLoad;
}
// Counters are instrumentation only: no mutable simulation state is shared by a valid Fork.
internal sealed class ForkFixture : IDevelopmentGameFork
{
    private readonly ForkMetrics metrics;
    private readonly FakeGame game;
    private readonly ForkMode identity;
    public ForkFixture(ForkMetrics metrics):this(metrics,new FakeGame(),ForkMode.Good) { }
    private ForkFixture(ForkMetrics metrics,FakeGame game,ForkMode identity){this.metrics=metrics;this.game=game;this.identity=identity;}
    public string Profile=>identity==ForkMode.Profile?"fixture-other-profile":game.Profile;
    public string Contract=>identity==ForkMode.Contract?"fixture-other-contract":game.Contract;
    public int TickHz=>identity==ForkMode.TickHz?60:game.TickHz;
    public long Tick=>game.Tick;
    public long Value=>game.Value;
    public byte[] Save()=>game.Save();
    public IDevelopmentGame Load(byte[] save)
    {
        metrics.Loads++;if(metrics.RejectLoad)throw new InvalidOperationException("fixture-fork-codec");
        return new ForkFixture(metrics,(FakeGame)game.Load(save),ForkMode.Good);
    }
    public IDevelopmentGame Fork()
    {
        metrics.Forks++;if(metrics.Mode==ForkMode.Self)return this;
        var copied=(FakeGame)game.Load(game.Save());if(metrics.Mode==ForkMode.State)copied.Execute(new("set",[(game.Value+1).ToString(CultureInfo.InvariantCulture)]),(value,delta)=>value+delta);
        return new ForkFixture(metrics,copied,metrics.Mode);
    }
    public void Execute(DevelopmentCommand command,Func<long,long,long> logic)=>game.Execute(command,logic);
    public DevelopmentEntity[] Inspect()=>game.Inspect();
}
internal sealed class FakeCode : IDevelopmentCode
{
    public string Source {get;private set;}="probe-add-one";
    public string ModuleVersionId=>"11111111-2222-3333-4444-555555555555";
    public int Generation {get;private set;}
    public bool MethodSupported=>true;
    public ApplyMode Mode {get;init;}
    public long Step(long state,long delta)=>checked(state+delta*(Source=="probe-add-two"?2:1));
    public DevelopmentCodeResult Apply(string source,string output)
    {
        _=output;
        if(Mode==ApplyMode.Reject)return new("fixture-compile-rejected",false,DevelopmentFormat.Hash(source),ModuleVersionId,Generation,["fixture compiler rejected"]);
        Source=Mode==ApplyMode.WrongIdentity?"fixture-wrong-identity":source;Generation++;
        if(Mode==ApplyMode.ThrowAfterApply)throw new InvalidOperationException("fixture-uncertain-apply");
        if(Mode==ApplyMode.OomAfterApply)throw new OutOfMemoryException("fixture-oom");
        return new("method-applied",true,DevelopmentFormat.Hash(source),ModuleVersionId,Generation,[]);
    }
    public void Dispose() { }
}

internal sealed class FakeGame(int padding=0) : IDevelopmentGame
{
    private readonly int padding=padding;
    public string Profile=>"development-probe-counter-v1";
    public string Contract=>"development-probe-game-q64-v1";
    public int TickHz=>64;
    public long Tick {get;private set;}
    public long Value {get;private set;}
    public long? Pending {get;private set;}
    public byte[] Save()
    {
        var bytes=new byte[checked(80+padding)];"DPRGAME1"u8.CopyTo(bytes);BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8),1);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(12),Tick);BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(20),Value);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(28),Pending.HasValue?1:0);BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(32),Pending??0);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40),padding);for(int i=0;i<padding;i++)bytes[48+i]=(byte)(i*17+3);
        SHA256.HashData(bytes.AsSpan(0,bytes.Length-32),bytes.AsSpan(bytes.Length-32));return bytes;
    }
    public IDevelopmentGame Load(byte[] save)
    {
        if(save.Length<80||!save.AsSpan(0,8).SequenceEqual("DPRGAME1"u8)||BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(8))!=1)throw new InvalidOperationException("FIXTURE_HEADER");
        int size=BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(40));if(size<0||(long)size+80!=save.Length)throw new InvalidOperationException("FIXTURE_LENGTH");
        if(!CryptographicOperations.FixedTimeEquals(SHA256.HashData(save.AsSpan(0,save.Length-32)),save.AsSpan(save.Length-32)))throw new InvalidOperationException("FIXTURE_HASH");
        // Legacy reserved=1 intentionally normalizes on Save, to verify the host's independent
        // canonical check applies even to inactive branch InitialGame payloads.
        if(BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(44)) is not(0 or 1))throw new InvalidOperationException("FIXTURE_RESERVED");
        int flag=BinaryPrimitives.ReadInt32LittleEndian(save.AsSpan(28));long pending=BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(32));
        if(flag is not(0 or 1)||flag==0&&pending!=0)throw new InvalidOperationException("FIXTURE_PENDING");
        for(int i=0;i<size;i++)if(save[48+i]!=(byte)(i*17+3))throw new InvalidOperationException("FIXTURE_PADDING");
        var game=new FakeGame(size){Tick=BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(12)),Value=BinaryPrimitives.ReadInt64LittleEndian(save.AsSpan(20)),Pending=flag==0?null:pending};
        if(game.Tick<0)throw new InvalidOperationException("FIXTURE_TICK");return game;
    }
    public void Execute(DevelopmentCommand command,Func<long,long,long> logic)
    {
        if(command.Action=="queue"&&command.Arguments.Length==1)Pending=long.Parse(command.Arguments[0],CultureInfo.InvariantCulture);
        else if(command.Action=="set"&&command.Arguments.Length==1)Value=long.Parse(command.Arguments[0],CultureInfo.InvariantCulture);
        else if(command.Action=="step"&&command.Arguments.Length==0){Value=logic(Value,Pending??1);Tick=checked(Tick+1);Pending=null;}
        else if(command.Action=="fail"&&command.Arguments.Length==0){Value=123456;Pending=99;throw new InvalidOperationException("FIXTURE_LATE_FAILURE");}
        else throw new InvalidOperationException("FIXTURE_COMMAND");
    }
    public DevelopmentEntity[] Inspect()=>[new("00000000-0000-0000-0000-000000000001",0,1,"Counter",
        [new("counter","value","Value","Int64",Value.ToString(CultureInfo.InvariantCulture),true),new("counter","pending","Pending","Int64",Pending?.ToString(CultureInfo.InvariantCulture)??"none",true)])];
}

internal sealed class FragmentedStream(byte[] bytes,int fragment) : Stream
{
    private int position;
    public override bool CanRead=>true;
    public override bool CanSeek=>false;
    public override bool CanWrite=>false;
    public override long Length=>bytes.Length;
    public override long Position {get=>position;set=>throw new NotSupportedException();}
    public override int Read(byte[] buffer,int offset,int count)=>Read(buffer.AsSpan(offset,count));
    public override int Read(Span<byte> buffer)
    {int count=Math.Min(Math.Min(buffer.Length,fragment),bytes.Length-position);bytes.AsSpan(position,count).CopyTo(buffer);position+=count;return count;}
    public override int ReadByte()=>position==bytes.Length?-1:bytes[position++];
    public override void Flush() { }
    public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
    public override void SetLength(long value)=>throw new NotSupportedException();
    public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
}

internal sealed record ProbeReport(string Status,int Checks,int Rows,string Runtime,int ProcessId,string Architecture,string StartedUtc,double ElapsedSeconds,string PayloadSha256,string? Failure,string Scope);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(ProbeReport))]
internal partial class ProbeJson : JsonSerializerContext;
