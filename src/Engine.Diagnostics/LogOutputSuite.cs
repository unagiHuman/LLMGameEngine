using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Engine.Course;

namespace Engine.Diagnostics;

public sealed record LogAllocation(long LegacyRecordBytes,long TypedRecordBytes,int ReplayCount,int EventAttempts,string Scope);
public sealed class LogOutputReport
{
    public string Event {get;set;}="engine.diagnostics.log-output.suite";
    public string Status {get;set;}="failed";
    public string Mode {get;set;}=System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
    public List<DiagnosticCheck> Checks {get;set;}=[];
    public LogTiming? LogTiming {get;set;}
    public LogAllocation? Allocation {get;set;}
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
    private static LogAllocation MeasureAllocation(CourseTelemetryContext context,IReadOnlyList<CourseState> states)
    {
        void Work(TelemetryRecorder[] recorders,bool typed){foreach(var recorder in recorders)foreach(var state in states){if(typed)_=recorder.RecordCourseStep(context,state.Tick,state.Status,state.Player.X,state.Player.Y,state.Player.Z);else _=recorder.Record(Event(context,state));}}
        Work([new()],false);Work([new()],true);
        var legacy=Enumerable.Range(0,32).Select(_=>new TelemetryRecorder()).ToArray();var typed=Enumerable.Range(0,32).Select(_=>new TelemetryRecorder()).ToArray();
        long start=GC.GetAllocatedBytesForCurrentThread();Work(legacy,false);long old=GC.GetAllocatedBytesForCurrentThread()-start;start=GC.GetAllocatedBytesForCurrentThread();Work(typed,true);long current=GC.GetAllocatedBytesForCurrentThread()-start;
        return new(old,current,32,32*states.Count,"Course recording only; identical fixed states/validators/counters. Context/ring construction and independent public Snapshot export excluded; not whole-engine allocation.");
    }
}
