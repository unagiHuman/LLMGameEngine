using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Engine.Course;

namespace Engine.Diagnostics;

public sealed record LogAllocation(long LegacyRecordBytes,long TypedRecordBytes,int ReplayCount,int EventAttempts,string Scope);
public sealed record ReplyAllocation(long LegacyBytes,long DirectUtf8Bytes,int ReplyCount,string Scope);
public sealed class LogOutputReport
{
    public string Event {get;set;}="engine.diagnostics.log-output.suite";
    public string Status {get;set;}="failed";
    public string Mode {get;set;}=System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
    public List<DiagnosticCheck> Checks {get;set;}=[];
    public LogTiming? LogTiming {get;set;}
    public LogAllocation? Allocation {get;set;}
    public ReplyAllocation? ReplyAllocation {get;set;}
    public string? Failure {get;set;}
}
public static class LogOutputSuite
{
    public static LogOutputReport Run(string manifestPath,string output,bool measureTiming=true)
    {
        var report=new LogOutputReport();bool owns=false;
        void Check(string name,bool passed,string detail){report.Checks.Add(new(name,passed,detail));if(!passed)throw new DiagnosticException("LOG_CHECK_"+name);}
        bool Reject(Action action,string code){try{action();return false;}catch(DiagnosticException error){return error.Code==code;}}
        string build=DiagnosticFiles.Hash("diagnostics-fixed-build-binding-fixture-v1"),run="60000000-0000-4000-8000-000000000003";
        try
        {
            DiagnosticFiles.NewOutput(output);owns=true;using var manifest=DiagnosticFiles.Parse(DiagnosticFiles.Read(manifestPath,8192),8192);var root=manifest.RootElement;
            string fixtureRoot=Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
            string Resolve(string field)=>Path.GetFullPath(Path.Combine(fixtureRoot,DiagnosticFiles.Text(root,field,256)));
            byte[] source=DiagnosticFiles.Read(Resolve("course"),65536),input=DiagnosticFiles.Read(Resolve("input"),65536);
            string scenePath=Path.Combine(output,"corrected.jsonc");File.WriteAllBytes(scenePath,source);File.WriteAllBytes(Path.Combine(output,"input.json"),input);
            var patched=CourseCommands.Patch(scenePath,DiagnosticFiles.Utf8.GetString(DiagnosticFiles.Read(Resolve("patch"),16384)));
            Check("same-fixed-corrected-scene",patched.Success&&patched.Diff.Length==2,"Same shared W20 fixed scene/input and patch.");
            var scene=CourseCompiler.RequireScene(DiagnosticFiles.Utf8.GetString(File.ReadAllBytes(scenePath)));var tape=CourseCompiler.CompileInput(DiagnosticFiles.Utf8.GetString(input));var states=CourseSession.Run(scene,tape);
            var context=new CourseTelemetryContext(run,scene.Player.Id.ToString(),build);
            VerifyReplyWriter(report,context,states,File.ReadAllBytes(scenePath),input,Check);
            Check("existing-108-canonical-boundaries",DiagnosticSuite.TelemetryBoundaries(DiagnosticFiles.Read(Path.Combine(fixtureRoot,"telemetry-canonical-v1.json"),8192),build),"Existing frozen raw/GUID acceptance and rejected/dropped counters are unchanged.");
            Check("context-canonical-validation",Reject(()=>_=new CourseTelemetryContext("AAAAAAAA-0000-4000-8000-000000000003",context.EntityId,build),"TELEMETRY_CONTEXT")&&Reject(()=>_=new CourseTelemetryContext(run,"invalid",build),"TELEMETRY_CONTEXT")&&Reject(()=>_=new CourseTelemetryContext(run,context.EntityId,build.ToUpperInvariant()),"TELEMETRY_CONTEXT"),"Immutable run context uses the same canonical GUID/hash validators before recording.");
            var legacy=new TelemetryRecorder(4,2);var typed=new TelemetryRecorder(4,2);
            foreach(var state in states)for(int i=0;i<3;i++){_=legacy.Record(Event(context,state));_=typed.RecordCourseStep(context,state.Tick,state.Status,state.Player.X,state.Player.Y,state.Player.Z);}
            _=legacy.Record(Event(context,states[^1]) with{Tick=0});_=typed.RecordCourseStep(context,0,states[0].Status,states[0].Player.X,states[0].Player.Y,states[0].Player.Z);
            _=legacy.Record(Event(context,states[^1]) with{Observation=new("invalid")});_=typed.RecordCourseStep(context,states[^1].Tick,"invalid",0,0,0);
            string canonical=legacy.CanonicalPayload();Check("typed-ring-canonical-and-exact-counters",canonical==typed.CanonicalPayload(),"All fixed numeric values, repeated attempts, eviction, rate loss and rejection exactly match the public API.");
            var bytes=new ArrayBufferWriter<byte>(16384);using var writer=new Utf8JsonWriter(bytes);typed.WriteTo(writer);writer.Flush();
            Check("direct-utf8-canonical-equal",bytes.WrittenSpan.SequenceEqual(DiagnosticFiles.Utf8.GetBytes(canonical)),"Property order/null fields/number strings match existing source-generated JSON bytes.");
            var isolated=typed.Snapshot();isolated.Events[0]=isolated.Events[0] with{HumanMessage="external mutation"};Check("public-snapshot-copy-isolation",typed.CanonicalPayload()==canonical,"Changing a returned array/record does not mutate the private ring.");
            var numeric=new TelemetryRecorder();var extremes=new TelemetryRecorder();foreach(long value in new[]{long.MinValue,long.MaxValue,0L,-1L}){_=numeric.RecordCourseStep(context,1,"RUNNING",value,value,value);_=extremes.Record(new(1,"course.step",run,1,"CourseSession.Step",context.EntityId,"src/Engine.Course/CourseSession.cs:Step",build,"Course step completed.",new("RUNNING",value.ToString(CultureInfo.InvariantCulture),value.ToString(CultureInfo.InvariantCulture),value.ToString(CultureInfo.InvariantCulture))));}
            bytes.Clear();writer.Reset(bytes);numeric.WriteTo(writer);writer.Flush();Check("int64-extremes-direct-exact",DiagnosticFiles.Utf8.GetString(bytes.WrittenSpan)==extremes.CanonicalPayload(),"Includes -9223372036854775808, zero, negative and maximum values.");
            var mixed=new TelemetryRecorder();_=mixed.Record(new(1,"test.sample",run,1,"Diagnostics.Suite",null,"tests/diagnostics:telemetry",build,"Fixed telemetry sample.",new("RUNNING")));_=mixed.RecordCourseStep(context,1,"RUNNING",1,2,3);bytes.Clear();writer.Reset(bytes);mixed.WriteTo(writer);writer.Flush();
            Check("mixed-public-and-typed-direct-exact",DiagnosticFiles.Utf8.GetString(bytes.WrittenSpan)==mixed.CanonicalPayload(),"Existing public event API and new typed course events coexist.");
            var attempt=new CourseTelemetryAttempt(1,"RUNNING",long.MinValue,long.MaxValue,0);string attemptJson=JsonSerializer.Serialize(attempt,DiagnosticJsonContext.Default.CourseTelemetryAttempt);using(var attemptDocument=JsonDocument.Parse(attemptJson))
            {
                var attemptRoot=attemptDocument.RootElement;var legacyAttempt=JsonSerializer.Deserialize("{\"tick\":1,\"status\":\"RUNNING\",\"xRaw\":-9223372036854775808,\"yRaw\":9223372036854775807,\"zRaw\":0}",DiagnosticJsonContext.Default.CourseTelemetryAttempt);
                Check("journal-int64-raw-strings-compatible-read",attemptRoot.GetProperty("xRaw").GetString()=="-9223372036854775808"&&attemptRoot.GetProperty("yRaw").GetString()=="9223372036854775807"&&attemptRoot.GetProperty("zRaw").GetString()=="0"&&legacyAttempt==attempt,"Int64 Raw is emitted as decimal text for non-.NET consumers; earlier numeric journal rows remain readable.");
            }
            report.Allocation=MeasureAllocation(context,states);
            Check("typed-record-allocation-reduced",report.Allocation.TypedRecordBytes<report.Allocation.LegacyRecordBytes,"Equal attempts; context and ring setup plus Snapshot export are outside this component interval.");
            var reference=ReplayDiagnostics.Run(File.ReadAllBytes(scenePath),input,build);string journalDirectory=Path.Combine(output,"journal");Directory.CreateDirectory(journalDirectory);
            var initial=new LiveRunEvidence(1,run,build,reference.SourceSha256,reference.InputSha256,"observed-lossless-prefix",false,[reference.States[0]],LivePrefixJournal.Scope);
            using(var journal=new LivePrefixJournal(journalDirectory))
            {
                journal.Begin(initial);journal.Commit(0,false);journal.State(reference.States[1]);var point=ReplayDiagnostics.Gameplay(reference.States[1]);journal.Telemetry(1,point.Status,long.Parse(point.XRaw,CultureInfo.InvariantCulture),long.Parse(point.YRaw,CultureInfo.InvariantCulture),long.Parse(point.ZRaw,CultureInfo.InvariantCulture));journal.Commit(1,false);
                journal.State(reference.States[2]);
            }
            var recovered=LivePrefixJournal.Read(journalDirectory,reference,run);
            Check("journal-last-commit-no-uncommitted-state",recovered.Sequence==1&&recovered.IncompleteTail&&recovered.Evidence.States.SequenceEqual(reference.States.Take(2))&&recovered.Telemetry.Accepted==1,"Complete state line without commit is excluded and explicitly reported as unfinished suffix.");
            using(var append=new FileStream(Path.Combine(journalDirectory,LivePrefixJournal.FileName),FileMode.Append,FileAccess.Write))append.Write("{\"partial"u8);
            var partial=LivePrefixJournal.Read(journalDirectory,reference,run);Check("journal-partial-line-recovery",partial==recovered||partial.Sequence==recovered.Sequence&&partial.Evidence.States.SequenceEqual(recovered.Evidence.States)&&partial.IncompleteTail,"Interrupted final line cannot publish a new State.");
            var materialized=LivePrefixJournal.Materialize(journalDirectory,reference,run);Check("journal-materializes-compatible-full-files",File.ReadAllText(Path.Combine(journalDirectory,"live-prefix.json"),DiagnosticFiles.Utf8)==JsonSerializer.Serialize(materialized.Evidence,DiagnosticJsonContext.Default.LiveRunEvidence)+"\n"&&File.ReadAllText(Path.Combine(journalDirectory,"telemetry.json"),DiagnosticFiles.Utf8)==JsonSerializer.Serialize(materialized.Telemetry,DiagnosticJsonContext.Default.TelemetrySnapshot)+"\n","Existing complete JSON schema is preserved on explicit recovery.");
            Check("journal-run-binding-rejected",Reject(()=>_=LivePrefixJournal.Read(journalDirectory,reference,"60000000-0000-4000-8000-000000000004"),"LIVE_JOURNAL_BINDING"),"A different Run cannot adopt the committed live prefix.");
            string corrupted=Path.Combine(output,"journal-corrupt");Directory.CreateDirectory(corrupted);File.WriteAllText(Path.Combine(corrupted,LivePrefixJournal.FileName),File.ReadAllText(Path.Combine(journalDirectory,LivePrefixJournal.FileName)).Replace(reference.States[1].Sha256,new string('0',64),StringComparison.Ordinal),DiagnosticFiles.Utf8);
            Check("journal-hashed-state-corruption-rejected",Reject(()=>_=LivePrefixJournal.Read(corrupted,reference,run),"LIVE_JOURNAL_STATE"),"A corrupt complete record is rejected rather than silently treated as an interrupted tail.");
            string restored=Path.Combine(output,"journal-restore");Directory.CreateDirectory(restored);using(var journal=new LivePrefixJournal(restored))
            {journal.Begin(initial);journal.Commit(0,false);journal.Begin(initial with{Kind="verified-reconstructed-prefix-plus-observed-suffix",States=reference.States.Take(6).ToArray()});journal.Commit(1,false);journal.State(reference.States[6]);journal.Commit(2,false);}
            var restore=LivePrefixJournal.Read(restored,reference,run);Check("journal-restored-prefix-observed-suffix",restore.Sequence==2&&restore.Epoch==2&&!restore.IncompleteTail&&restore.Evidence.Kind=="verified-reconstructed-prefix-plus-observed-suffix"&&restore.Evidence.States.SequenceEqual(reference.States.Take(7)),"Reconstructed prefix remains explicitly classified and preserves every observed suffix State.");
            string mixedRun=Path.Combine(output,"journal-mixed-run");Directory.CreateDirectory(mixedRun);string restoredText=File.ReadAllText(Path.Combine(restored,LivePrefixJournal.FileName));int secondHeader=restoredText.IndexOf("\"action\":\"begin\",\"epoch\":2",StringComparison.Ordinal);if(secondHeader<0)throw new DiagnosticException("LOG_FIXTURE");string mixedText=restoredText[..secondHeader]+restoredText[secondHeader..].Replace(run,"60000000-0000-4000-8000-000000000004",StringComparison.Ordinal);File.WriteAllText(Path.Combine(mixedRun,LivePrefixJournal.FileName),mixedText,DiagnosticFiles.Utf8);
            Check("journal-cross-epoch-run-binding-rejected",Reject(()=>_=LivePrefixJournal.Read(mixedRun,reference),"LIVE_JOURNAL_BINDING"),"Even without a supplied Run ID, the first epoch fixes the journal Run ID.");
            string uncommitted=Path.Combine(output,"journal-uncommitted");Directory.CreateDirectory(uncommitted);using(var journal=new LivePrefixJournal(uncommitted))journal.Begin(initial);
            Check("journal-no-commit-cannot-publish",Reject(()=>_=LivePrefixJournal.Read(uncommitted,reference,run),"LIVE_JOURNAL_UNCOMMITTED"),"An interrupted initial epoch has no committed State to recover.");
            if(measureTiming)report.LogTiming=DiagnosticSuite.MeasureLogs(scene,tape,build);report.Status="passed";
        }
        catch(Exception error){report.Failure=error.GetType().Name+":"+error.Message;}
        if(owns)File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,DiagnosticJsonContext.Default.LogOutputReport)+"\n",DiagnosticFiles.Utf8);return report;
    }
    private static TelemetryEvent Event(CourseTelemetryContext context,CourseState state)=>new(1,"course.step",context.RunId,state.Tick,"CourseSession.Step",context.EntityId,"src/Engine.Course/CourseSession.cs:Step",context.BuildHash,"Course step completed.",new(state.Status,state.Player.X.ToString(CultureInfo.InvariantCulture),state.Player.Y.ToString(CultureInfo.InvariantCulture),state.Player.Z.ToString(CultureInfo.InvariantCulture)));
    private static void VerifyReplyWriter(LogOutputReport report,CourseTelemetryContext context,IReadOnlyList<CourseState> states,byte[] source,byte[] input,Action<string,bool,string> check)
    {
        var telemetry=new TelemetryRecorder();_=telemetry.RecordCourseStep(context,1,"RUNNING",long.MinValue,long.MaxValue,0);
        var identity=new DiagnosticReplyIdentity(context.RunId,context.BuildHash,report.Mode,"C:\\テスト\\run\"ner.exe",context.BuildHash,123,[new("Engine.\"診断\\Runner.dll",context.BuildHash)])
            {RuntimeVersion="10.0.12",Architecture="X64",RuntimeIdentifier="win-x64"};
        var value=new DiagnosticReplyValue(1,"ok",null,states[1].CanonicalJson,states[1].Sha256,null,null,"No GPU; CPU control.");
        RunnerReply PublicReply(DiagnosticReplyValue current)=>new(1,current.Sequence,identity.RunId,current.Status,current.ErrorCode,identity.BuildHash,identity.Mode,identity.RuntimeHostPath,identity.RuntimeHostSha256,identity.ProcessId,identity.BuildFiles,current.CanonicalState,current.StateSha256,current.Frame,current.Checkpoint,telemetry.Snapshot(),current.FrameUnavailableReason)
            {RuntimeVersion=identity.RuntimeVersion,Architecture=identity.Architecture,RuntimeIdentifier=identity.RuntimeIdentifier};
        byte[] Expected(DiagnosticReplyValue current)=>JsonSerializer.SerializeToUtf8Bytes(PublicReply(current),DiagnosticJsonContext.Default.RunnerReply);
        bool Exact(byte[] output,byte[] expected)=>output.Length==expected.Length+1&&output[^1]==10&&output.AsSpan(0,expected.Length).SequenceEqual(expected);
        using var writer=new DiagnosticReplyWriter(identity);using var destination=new MemoryStream();writer.Write(destination,value,telemetry);
        byte[] expected=Expected(value);
        check("reply-direct-cpu-canonical-exact",Exact(destination.ToArray(),expected),"Every existing RunnerReply field/property order/escaping/null and Int64 telemetry raw string matches source-generated UTF-8 bytes, plus one LF.");
        var parsed=DiagnosticIpc.ParseReply(DiagnosticFiles.Utf8.GetString(destination.GetBuffer().AsSpan(0,checked((int)destination.Length-1))));
        check("reply-direct-public-schema-roundtrip",parsed.Sequence==value.Sequence&&parsed.StateSha256==value.StateSha256&&parsed.Telemetry.Events[0].Observation.XRaw==long.MinValue.ToString(CultureInfo.InvariantCulture)&&parsed.Telemetry.Events[0].Observation.YRaw==long.MaxValue.ToString(CultureInfo.InvariantCulture),"The unchanged existing reply reader consumes direct output.");
        var reference=ReplayDiagnostics.Run(source,input,context.BuildHash);var checkpoint=ReplayDiagnostics.Checkpoint(reference,1);
        var frame=new DiagnosticFrame(1,context.RunId,2,1,1,context.BuildHash,reference.SourceSha256,reference.InputSha256,value.CanonicalState,value.StateSha256,context.BuildHash,context.BuildHash,context.BuildHash,"{\"unicode\":\"診断\"}","[]","{}","AQID",context.BuildHash,"AQIDBA==",context.BuildHash,"synthetic-writer-control","CPU bytes/fields only; no GPU rendering claimed.")
            {SourceCommit="0123456789abcdef",InterpolationAlpha=.125,GpuMilliseconds=1.25,XrPredictedTime=2.5,LiveTraceKind="verified-reconstructed-prefix-plus-observed-suffix",LiveTraceComplete=false,SourceRevision="12"};
        var nested=value with{Sequence=2,Frame=frame,Checkpoint=checkpoint,FrameUnavailableReason=null};destination.SetLength(0);writer.Write(destination,nested,telemetry);
        check("reply-direct-nested-frame-checkpoint-exact",Exact(destination.ToArray(),Expected(nested)),"All optional frame/checkpoint fields remain source-generated, including derived/null fields and canonical string data.");
        var rejected=value with{Sequence=3,Status="rejected",ErrorCode="CHECKPOINT_BUILD"};destination.SetLength(0);writer.Write(destination,rejected,telemetry);
        check("reply-direct-rejection-exact",Exact(destination.ToArray(),Expected(rejected)),"Rejected status/code and retained canonical State keep the previous wire schema.");
        destination.SetLength(0);writer.Write(destination,value,telemetry);writer.Write(destination,nested,telemetry);writer.Write(destination,rejected,telemetry);
        using(var reader=new StringReader(DiagnosticFiles.Utf8.GetString(destination.GetBuffer().AsSpan(0,checked((int)destination.Length)))))
        {
            var first=DiagnosticIpc.ParseReply(DiagnosticIpc.ReadLine(reader,DiagnosticIpc.ReplyBytes)!);var second=DiagnosticIpc.ParseReply(DiagnosticIpc.ReadLine(reader,DiagnosticIpc.ReplyBytes)!);var third=DiagnosticIpc.ParseReply(DiagnosticIpc.ReadLine(reader,DiagnosticIpc.ReplyBytes)!);
            check("reply-direct-consecutive-lf-reset",first.Sequence==1&&second.Sequence==2&&third.Sequence==3&&DiagnosticIpc.ReadLine(reader,DiagnosticIpc.ReplyBytes) is null,"Three continuous replies have one LF each and no bytes from a prior payload.");
        }
        using(var flushProbe=new FlushReplyStream())
        {writer.Write(flushProbe,value,telemetry);writer.Write(flushProbe,rejected,telemetry);check("reply-direct-immediate-flush-per-reply",flushProbe.FlushCalls==2,"Each complete reply plus its LF is immediately flushed before the Runner can acknowledge another request.");}
        var emptyReason=value with{FrameUnavailableReason=""};int emptyLength=Expected(emptyReason).Length;
        var exactLimit=emptyReason with{FrameUnavailableReason=new string('x',DiagnosticIpc.ReplyBytes-emptyLength)};destination.SetLength(0);writer.Write(destination,exactLimit,telemetry);
        check("reply-direct-exact-one-mib-accepted",destination.Length==DiagnosticIpc.ReplyBytes+1&&Exact(destination.ToArray(),Expected(exactLimit)),"The existing 1MiB JSON bound excludes the single LF delimiter; worst-case reservation does not reject valid exact-bound bytes.");
        var oversized=exactLimit with{FrameUnavailableReason=exactLimit.FrameUnavailableReason+"x"};destination.SetLength(0);bool sizeRejected=false;try{writer.Write(destination,oversized,telemetry);}catch(DiagnosticException error){sizeRejected=error.Code=="IPC_SIZE";}
        check("reply-direct-over-bound-no-partial-output",sizeRejected&&destination.Length==0&&writer.RetainedCapacity<=DiagnosticReplyWriter.MaximumRetainedBytes,"One byte over the original bound publishes neither JSON nor LF; separately bounded staging memory is retained for reuse.");
        destination.SetLength(0);writer.Write(destination,value,telemetry);check("reply-direct-reuse-after-bounds",Exact(destination.ToArray(),expected),"A rejected large reply does not contaminate the next valid serialization.");
        destination.SetLength(0);bool serializationRejected=false;try{writer.Write(destination,nested with{Frame=frame with{GpuMilliseconds=double.NaN}},telemetry);}catch(ArgumentException){serializationRejected=true;}
        bool noPartial=destination.Length==0;writer.Write(destination,value,telemetry);check("reply-direct-reuse-after-serialization-failure",serializationRejected&&noPartial&&Exact(destination.ToArray(),expected),"Nonfinite nested JSON fails before output publication and the same writer can serialize the next valid reply.");
        using(var failure=new FailingReplyStream())
        {
            bool failed=false;try{writer.Write(failure,value,telemetry);}catch(IOException){failed=true;}destination.SetLength(0);writer.Write(destination,value,telemetry);
            check("reply-direct-reuse-after-output-failure",failed&&Exact(destination.ToArray(),expected),"Stream write failure releases the writer span; a fresh output stream receives only the next payload.");
        }
        var ownedFiles=identity.BuildFiles.ToArray();identity.BuildFiles[0]=new("changed",new string('0',64));destination.SetLength(0);writer.Write(destination,value,telemetry);identity.BuildFiles[0]=ownedFiles[0];
        check("reply-direct-private-build-array",Exact(destination.ToArray(),expected),"Mutating the constructor's BuildFiles array cannot rewrite the private process identity.");
        for(int i=0;i<4;i++){_=JsonSerializer.Serialize(PublicReply(value),DiagnosticJsonContext.Default.RunnerReply);writer.Write(Stream.Null,value,telemetry);}
        long start=GC.GetAllocatedBytesForCurrentThread();int consumed=0;for(int i=0;i<64;i++)consumed+=JsonSerializer.Serialize(PublicReply(value),DiagnosticJsonContext.Default.RunnerReply).Length;long legacyBytes=GC.GetAllocatedBytesForCurrentThread()-start;
        start=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<64;i++)writer.Write(Stream.Null,value,telemetry);long directBytes=GC.GetAllocatedBytesForCurrentThread()-start;
        report.ReplyAllocation=new(legacyBytes,directBytes,64,"Steady CPU replies with identical typed telemetry and fields. Legacy includes public Snapshot export + JSON string; direct writes UTF-8/LF/Flush to Stream.Null. Context/identity/writer setup and GPU frame construction excluded; original W20 timing unchanged.");
        check("reply-direct-steady-allocation-reduced",consumed>0&&directBytes<legacyBytes,"64 warmed replies compare the old Snapshot/string path against direct private-ring UTF-8 output.");
        writer.Dispose();bool disposedRejected=false;try{writer.Write(destination,value,telemetry);}catch(ObjectDisposedException){disposedRejected=true;}
        check("reply-direct-dispose-releases-buffer",disposedRejected&&writer.RetainedCapacity==0,"Explicit Dispose drops private staging and rejects reuse.");
    }
    private sealed class FailingReplyStream:Stream
    {
        public override bool CanRead=>false;public override bool CanSeek=>false;public override bool CanWrite=>true;public override long Length=>0;public override long Position{get=>0;set=>throw new NotSupportedException();}
        public override void Flush(){}public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new IOException("controlled-output-failure");public override void Write(ReadOnlySpan<byte> buffer)=>throw new IOException("controlled-output-failure");
    }
    private sealed class FlushReplyStream:MemoryStream
    {internal int FlushCalls {get;private set;}public override void Flush(){FlushCalls++;base.Flush();}}
    private static LogAllocation MeasureAllocation(CourseTelemetryContext context,IReadOnlyList<CourseState> states)
    {
        void Work(TelemetryRecorder[] recorders,bool typed){foreach(var recorder in recorders)foreach(var state in states){if(typed)_=recorder.RecordCourseStep(context,state.Tick,state.Status,state.Player.X,state.Player.Y,state.Player.Z);else _=recorder.Record(Event(context,state));}}
        Work([new()],false);Work([new()],true);
        var legacy=Enumerable.Range(0,32).Select(_=>new TelemetryRecorder()).ToArray();var typed=Enumerable.Range(0,32).Select(_=>new TelemetryRecorder()).ToArray();
        long start=GC.GetAllocatedBytesForCurrentThread();Work(legacy,false);long old=GC.GetAllocatedBytesForCurrentThread()-start;start=GC.GetAllocatedBytesForCurrentThread();Work(typed,true);long current=GC.GetAllocatedBytesForCurrentThread()-start;
        return new(old,current,32,32*states.Count,"Course recording only; identical fixed states/validators/counters. Context/ring construction and independent public Snapshot export excluded; not whole-engine allocation.");
    }
}
