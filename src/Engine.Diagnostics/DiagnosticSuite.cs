using System.Diagnostics;
using System.Text.Json;
using Engine.Course;

namespace Engine.Diagnostics;

public sealed record DiagnosticCheck(string Name,bool Passed,string Detail);
public sealed record LogTiming(double[] OffMilliseconds,double[] OnMilliseconds,double MedianOffMilliseconds,double MedianOnMilliseconds,double OverheadPercent,bool TargetMet,string Method,string Scope);
public sealed class DiagnosticSuiteReport
{
    public string Event {get;set;}="engine.diagnostics.suite";
    public string SuiteVersion {get;set;}="w17-w20-diagnostics-v1";
    public string Status {get;set;}="failed";
    public string Mode {get;set;}=System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT";
    public string RuntimeVersion {get;set;}=Environment.Version.ToString();
    public string Architecture {get;set;}=System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString();
    public string RawPayload {get;set;}="";
    public string RawFingerprint {get;set;}="";
    public List<DiagnosticCheck> Checks {get;set;}=[];
    public LogTiming? LogTiming {get;set;}
    public string PerformanceStatus {get;set;}="unmeasured";
    public string? Failure {get;set;}
    public double? ActualLlmTokens {get;set;}
    public string ActualLlmTokensReason {get;set;}="API does not expose actual model-token consumption to this runtime; context byte budgets are not token measurements.";
    public double? HumanInterventionSeconds {get;set;}
    public string HumanInterventionReason {get;set;}="Human intervention was not timed.";
    public string[] Limitations {get;set;}=["CPU functional suite does not certify GPU, Win32 UI, ARM64 or mobile.","Checkpoint reconstructs and verifies a course input prefix; not direct restoration of arbitrary ECS buffers.","Timing is measured on this process/host; overhead >5% remains unmet and is not normalized away.","Test build binding is a frozen synthetic identity fixture; real Runner/Console artifacts carry actual compiled-file hashes."];
}
public static class DiagnosticSuite
{
    public static DiagnosticSuiteReport Run(string manifestPath,string output)
    {
        var report=new DiagnosticSuiteReport();bool owns=false;
        void Check(string name,bool passed,string detail)=>report.Checks.Add(new(name,passed,detail));
        bool Reject(Action action,string code){try{action();return false;}catch(DiagnosticException error){return error.Code==code;}}
        string build=DiagnosticFiles.Hash("diagnostics-fixed-build-binding-fixture-v1");
        try
        {
            DiagnosticFiles.NewOutput(output);owns=true;using var manifest=DiagnosticFiles.Parse(DiagnosticFiles.Read(manifestPath,8192),8192);var root=manifest.RootElement;
            DiagnosticFiles.Object(root,"schemaVersion","suiteVersion","course","input","patch","bridgePatch","asset");
            if(DiagnosticFiles.Integer(root,"schemaVersion",1,1)!=1||DiagnosticFiles.Text(root,"suiteVersion")!="w17-w20-diagnostics-v1")throw new DiagnosticException("FIXTURE_VERSION");
            string fixtureRoot=Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
            string Resolve(string field)=>Path.GetFullPath(Path.Combine(fixtureRoot,DiagnosticFiles.Text(root,field,256)));
            byte[] original=DiagnosticFiles.Read(Resolve("course"),65536),input=DiagnosticFiles.Read(Resolve("input"),65536);
            string correctedPath=Path.Combine(output,"corrected.jsonc"),brokenPath=Path.Combine(output,"broken.jsonc");File.WriteAllBytes(correctedPath,original);File.WriteAllBytes(brokenPath,original);
            var corrected=CourseCommands.Patch(correctedPath,DiagnosticFiles.Utf8.GetString(DiagnosticFiles.Read(Resolve("patch"),16384)));
            var broken=CourseCommands.Patch(brokenPath,DiagnosticFiles.Utf8.GetString(DiagnosticFiles.Read(Resolve("bridgePatch"),16384)));
            Check("frozen-scenes-created-by-shared-handler",corrected.Success&&broken.Success&&corrected.Diff.Length==2&&broken.Diff.Length==1,"Same W11 legal source transactions; course geometry/input unchanged.");
            var scene=CourseCompiler.RequireScene(CourseCommands.ReadText(correctedPath,65536));var tape=CourseCompiler.CompileInput(DiagnosticFiles.Utf8.GetString(input));
            var recorder=new TelemetryRecorder(4,2);for(int tick=0;tick<4;tick++)for(int i=0;i<3;i++)recorder.Record(Sample(tick,build));var log=recorder.Snapshot();
            Check("bounded-ring-rate-exact-counters",log.Accepted==8&&log.Dropped==4&&log.Evicted==4&&log.Rejected==0&&log.Events.Length==4&&log.Events.Select(e=>e.Tick).SequenceEqual(new[]{2,2,3,3}),"12 attempts:8 accepted/4 rate-dropped/4 evicted/final4 chronological events.");
            bool secret=recorder.Record(Sample(4,build) with{HumanMessage="secret-not-an-approved-message"});var rejectedLog=recorder.Snapshot();
            string boundaryPath=Path.Combine(fixtureRoot,"telemetry-canonical-v1.json");byte[] boundaryBytes=DiagnosticFiles.Read(boundaryPath,8192);
            File.WriteAllBytes(Path.Combine(output,"telemetry-canonical-v1.json"),boundaryBytes);
            Check("telemetry-allowlist-rejects-arbitrary-content",!secret&&rejectedLog.Dropped==5&&rejectedLog.Rejected==1&&TelemetryBoundaries(boundaryBytes,build),"Unknown human message does not enter ring; original rejected/dropped accounting remains exact; all 108 frozen raw/UUID boundary observations preserve canonical acceptance and counters.");
            string payload=recorder.CanonicalPayload();File.WriteAllText(Path.Combine(output,"telemetry.json"),payload,DiagnosticFiles.Utf8);
            var second=new TelemetryRecorder(4,2);for(int tick=0;tick<4;tick++)for(int i=0;i<3;i++)second.Record(Sample(tick,build));second.Record(Sample(4,build) with{HumanMessage="secret-not-an-approved-message"});
            Check("telemetry-repeat-canonical-equal",payload==second.CanonicalPayload(),"Deterministic event payload excludes wall-clock/performance; typed observation/derived/hypothesis fields are separate.");
            var cook=GltfImporter.Cook(Resolve("asset"));var cookAgain=GltfImporter.Cook(Resolve("asset"));
            Check("gltf-two-cooks-exact",JsonSerializer.Serialize(cook,DiagnosticJsonContext.Default.AssetCook)==JsonSerializer.Serialize(cookAgain,DiagnosticJsonContext.Default.AssetCook),"Source/dependency/importer/settings identity and all typed mesh bytes repeat.");
            using(var mesh=JsonDocument.Parse(cook.MeshJson))Check("gltf-positive-independent-fixed-values",mesh.RootElement.GetProperty("positions").EnumerateArray().Select(e=>e.GetSingle()).SequenceEqual(new float[]{0,0,0,1,0,0,0,1,0})&&
                mesh.RootElement.GetProperty("indices").EnumerateArray().Select(e=>e.GetUInt32()).SequenceEqual(new uint[]{0,1,2})&&mesh.RootElement.GetProperty("baseColor").EnumerateArray().Select(e=>e.GetSingle()).SequenceEqual(new float[]{.2f,.4f,.8f,1}),"Independent frozen triangle vertices/indices/baseColor; no imported-mesh rendering claimed.");
            File.WriteAllText(Path.Combine(output,"asset-cook.json"),JsonSerializer.Serialize(cook,DiagnosticJsonContext.Default.AssetCook)+"\n",DiagnosticFiles.Utf8);
            File.Copy(Resolve("asset"),Path.Combine(output,"asset-source.gltf"),false);File.Copy(Path.Combine(Path.GetDirectoryName(Resolve("asset"))!,"triangle.bin"),Path.Combine(output,"triangle.bin"),false);
            AssetNegativeControls(Resolve("asset"),output,Check,Reject);
            byte[] fixedSource=DiagnosticFiles.Read(correctedPath,65536);var left=ReplayDiagnostics.Run(DiagnosticFiles.Read(brokenPath,65536),input,build);var right=ReplayDiagnostics.Run(fixedSource,input,build);
            ReplayDiagnostics.Write(Path.Combine(output,"left-trace.json"),left);ReplayDiagnostics.Write(Path.Combine(output,"right-trace.json"),right);File.WriteAllBytes(Path.Combine(output,"input.json"),input);
            Check("lossless-full-traces-and-independent-outcomes",left.States.Length==37&&right.States.Length==56&&ReplayDiagnostics.Gameplay(left.States[^1]).Status=="DOOR"&&ReplayDiagnostics.Gameplay(right.States[^1]).Status=="SUCCESS","DOOR36 versus SUCCESS55; all canonical State persisted separately from lossy telemetry.");
            var difference=ReplayDiagnostics.Compare(left,right);
            Check("first-metadata-zero-gameplay-thirtysix",difference.FirstMetadataTick==0&&difference.FirstGameplayTick==36&&difference.Fields.Select(d=>d.Field).SequenceEqual(new[]{"status","failureCode","failureEntityId","failureTick"}),"Linear scan distinguishes canonical source metadata from first gameplay failure.");
            var p=ReplayDiagnostics.Gameplay(right.States[0]);var different=p with{Status="FALL"};
            Check("reconvergence-first-difference-linear-control",ReplayDiagnostics.FirstGameplayDifference([p,different,p],[p,p,p])==1,"Synthetic comparison algorithm control diverges Tick1 and reconverges Tick2; not presented as a valid reconstructed course replay.");
            Check("trace-gap-rejected",Reject(()=>ReplayDiagnostics.Validate(right with{States=right.States.Where(s=>s.Tick!=10).ToArray()}),"TRACE_GAP"),"Missing mandatory lossless State is not a complete replay.");
            var duplicate=right.States.ToArray();duplicate[10]=duplicate[9];Check("trace-duplicate-tick-rejected",Reject(()=>ReplayDiagnostics.Validate(right with{States=duplicate}),"TRACE_SEQUENCE"),"Repeated Tick rejected before diff.");
            var corrupt=right.States.ToArray();corrupt[10]=corrupt[10] with{Sha256=new string('0',64)};Check("trace-state-hash-rejected",Reject(()=>ReplayDiagnostics.Validate(right with{States=corrupt}),"TRACE_STATE_HASH"),"Corrupt canonical hash rejected.");
            Check("trace-terminal-suffix-rejected",Reject(()=>ReplayDiagnostics.Validate(right with{States=[..right.States,right.States[^1] with{Tick=56}]}),"TRACE_GAP"),"State appended after terminal is invalid, not a continued successful replay.");
            Check("trace-input-binding-rejected",Reject(()=>ReplayDiagnostics.Compare(left,right with{InputSha256=new string('0',64)}),"TRACE_HASH"),"Changing declared input identity without bytes cannot pass diff.");
            byte[] differentInput=DiagnosticFiles.Read(Path.Combine(Path.GetDirectoryName(Resolve("input"))!,"input-nosteer.json"),65536);
            var otherInput=ReplayDiagnostics.Run(fixedSource,differentInput,build);
            Check("trace-other-valid-input-rejected",otherInput.InputSha256!=right.InputSha256&&Reject(()=>ReplayDiagnostics.Compare(left,otherInput),"TRACE_INPUT"),"A separately valid lossless tape is still outside the frozen same-input diff contract.");
            Check("trace-incomplete-rejected",Reject(()=>ReplayDiagnostics.Validate(right with{Complete=false}),"TRACE_SCHEMA"),"Telemetry loss cannot be reclassified as complete replay.");
            Check("trace-mixed-build-rejected",Reject(()=>ReplayDiagnostics.Compare(left,right with{BuildHash=DiagnosticFiles.Hash("other-build")}),"TRACE_BUILD"),"Separate build cannot be silently mixed into same-build comparison.");
            string inputPath=Path.Combine(output,"input.json");var session=new PrefixCheckpointSession(correctedPath,inputPath,build);session.Session.Step();var accepted=session.Session;
            var checkpoint=ReplayDiagnostics.Checkpoint(right,24);session.Restore(checkpoint);
            Check("checkpoint-prefix-exact-state",session.Session.State.Tick==24&&session.Session.State.CanonicalJson==right.States[24].CanonicalJson&&!ReferenceEquals(session.Session,accepted),"Fresh prefix reconstruction verified against complete canonical State before accepted session exchange.");
            var suffix=new List<string>{session.Session.State.CanonicalJson};while(session.Session.State.Status=="RUNNING")suffix.Add(session.Session.Step().CanonicalJson);
            Check("checkpoint-suffix-all-states-equal",suffix.SequenceEqual(right.States.Skip(24).Select(s=>s.CanonicalJson)),"Every remaining Tick24..55 exactly equals fresh replay, not just final hash.");
            var held=session.Session;var invalid=checkpoint with{BuildHash=DiagnosticFiles.Hash("invalid")};
            Check("checkpoint-invalid-build-state-held",Reject(()=>session.Restore(invalid),"CHECKPOINT_BUILD")&&ReferenceEquals(session.Session,held),"Rejected checkpoint preserves accepted terminal session.");
            invalid=checkpoint with{StateSha256=new string('0',64)};Check("checkpoint-invalid-state-state-held",Reject(()=>session.Restore(invalid),"CHECKPOINT_HASH")&&ReferenceEquals(session.Session,held),"Corrupt State/hash refuses partial restore.");
            invalid=checkpoint with{SourceSha256=new string('0',64)};invalid=invalid with{ContentSha256=ReplayDiagnostics.CheckpointHash(invalid)};
            Check("checkpoint-other-source-state-held",Reject(()=>session.Restore(invalid),"CHECKPOINT_BINDING")&&ReferenceEquals(session.Session,held),"Even internally hashed checkpoint from another source is rejected.");
            invalid=checkpoint with{InputSha256=DiagnosticFiles.Hash("other-input")};invalid=invalid with{ContentSha256=ReplayDiagnostics.CheckpointHash(invalid)};
            Check("checkpoint-other-input-state-held",Reject(()=>session.Restore(invalid),"CHECKPOINT_BINDING")&&ReferenceEquals(session.Session,held),"Lossless input binding required before prefix reconstruction.");
            invalid=checkpoint with{ContractId="unsupported-rule"};Check("checkpoint-rule-state-held",Reject(()=>session.Restore(invalid),"CHECKPOINT_SCHEMA")&&ReferenceEquals(session.Session,held),"Different contract/rule is not an accepted restore format.");
            invalid=checkpoint with{CanonicalState="",StateSha256=DiagnosticFiles.Hash("")};invalid=invalid with{ContentSha256=ReplayDiagnostics.CheckpointHash(invalid)};
            Check("checkpoint-missing-state-state-held",Reject(()=>session.Restore(invalid),"CHECKPOINT_SCHEMA")&&ReferenceEquals(session.Session,held),"A self-consistent envelope without complete canonical State is rejected before hashing/restoration.");
            invalid=checkpoint with{CanonicalState=null!};invalid=invalid with{ContentSha256=ReplayDiagnostics.CheckpointHash(invalid)};
            Check("checkpoint-null-state-state-held",Reject(()=>session.Restore(invalid),"CHECKPOINT_SCHEMA")&&ReferenceEquals(session.Session,held),"Self-hashed null State cannot terminate the Runner or replace its accepted session.");
            invalid=checkpoint with{Gameplay=checkpoint.Gameplay with{XRaw="1"}};invalid=invalid with{ContentSha256=ReplayDiagnostics.CheckpointHash(invalid)};
            Check("checkpoint-forged-position-state-held",Reject(()=>session.Restore(invalid),"CHECKPOINT_RECONSTRUCTION")&&ReferenceEquals(session.Session,held),"Position/terminal payload must equal the reconstructed canonical State.");
            byte[] malformed=DiagnosticFiles.Utf8.GetBytes("{");
            try {File.WriteAllBytes(correctedPath,malformed);Check("checkpoint-external-invalid-source-state-held",Reject(()=>session.Restore(checkpoint),"CHECKPOINT_CANDIDATE_INVALID")&&ReferenceEquals(session.Session,held)&&DiagnosticFiles.Read(correctedPath).AsSpan().SequenceEqual(malformed),"Invalid external source candidate is rejected without session exchange or file rewrite.");}
            finally {File.WriteAllBytes(correctedPath,fixedSource);}
            try {File.WriteAllBytes(inputPath,malformed);Check("checkpoint-external-invalid-input-state-held",Reject(()=>session.Restore(checkpoint),"CHECKPOINT_CANDIDATE_INVALID")&&ReferenceEquals(session.Session,held)&&DiagnosticFiles.Read(inputPath).AsSpan().SequenceEqual(malformed),"Invalid external tape candidate is rejected without session exchange or file rewrite.");}
            finally {File.WriteAllBytes(inputPath,input);}
            File.WriteAllText(Path.Combine(output,"checkpoint.json"),JsonSerializer.Serialize(checkpoint,DiagnosticJsonContext.Default.CourseCheckpoint)+"\n",DiagnosticFiles.Utf8);
            FrameControls(right,build,Check,Reject);
            string repository=Path.GetFullPath(Path.Combine(fixtureRoot,"../.."));
            var refs=new[]{new DiagnosticReference("source","src/Engine.Course/CourseSession.cs",DiagnosticFiles.Hash(DiagnosticFiles.Read(Path.Combine(repository,"src/Engine.Course/CourseSession.cs"))),"Actual shared course rule; exact source bytes bound."),new DiagnosticReference("test","tests/course/vectors-course-v1.json",DiagnosticFiles.Hash(DiagnosticFiles.Read(Path.Combine(repository,"tests/course/vectors-course-v1.json"))),"W11 fixed outcomes and geometry; exact fixture bytes bound."),new DiagnosticReference("test","tests/diagnostics/manifest.json",DiagnosticFiles.Hash(DiagnosticFiles.Read(manifestPath)),"Diagnostic negative controls and closed-door case."),new DiagnosticReference("frame","diagnostic-console/last-frame",null,"Real GPU frame reference created by separate native UI probe; absent in CPU suite."),new DiagnosticReference("context","context-request.json",null,"Read-only repository Context Pack integration follows this field/source diagnostic, not a repository dump.")};
            var failure=FailureArtifacts.Save(Path.Combine(output,"failure-artifact"),left,right,refs);
            Check("failure-artifact-trace-source-input-linked",failure.Difference.FirstGameplayTick==36&&failure.LeftSourceSha256==left.SourceSha256&&failure.RightSourceSha256==right.SourceSha256&&failure.InputSha256==right.InputSha256,"Explicit left/right source/input/build/trace and related source/test/frame/context references.");
            var otherFailure=ReplayDiagnostics.Run(original,input,build);string refusedFailure=Path.Combine(output,"wrong-failure-artifact");
            Check("failure-artifact-other-cause-rejected",Reject(()=>FailureArtifacts.Save(refusedFailure,otherFailure,right,refs),"FAILURE_CASE_SCOPE")&&!Directory.Exists(refusedFailure),"FALL17 cannot be mislabeled as the frozen DOOR36 artifact; no output created before rejection.");
            report.LogTiming=MeasureLogs(scene,tape,build);report.PerformanceStatus=report.LogTiming.TargetMet?"target-met":"unmet";
            report.RawPayload=payload+"\n"+JsonSerializer.Serialize(cook,DiagnosticJsonContext.Default.AssetCook)+"\n"+JsonSerializer.Serialize(difference,DiagnosticJsonContext.Default.ReplayDifference)+"\n"+string.Join("\n",right.States.Select(s=>s.CanonicalJson))+"\n";
            report.RawFingerprint=DiagnosticFiles.Hash(report.RawPayload);report.Status=report.Checks.All(check=>check.Passed)?"passed":"failed";
        }
        catch(Exception error){report.Failure=error.GetType().Name+":"+error.Message;report.Status="failed";}
        if(owns)File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,DiagnosticJsonContext.Default.DiagnosticSuiteReport)+"\n",DiagnosticFiles.Utf8);return report;
    }
    private static TelemetryEvent Sample(int tick,string build)=>new(1,"test.sample","60000000-0000-4000-8000-000000000001",tick,"Diagnostics.Suite",null,"tests/diagnostics:telemetry",build,"Fixed telemetry sample.",new("RUNNING"));
    private static bool TelemetryBoundaries(byte[] fixture,string build)
    {
        if(DiagnosticFiles.Hash(fixture)!="257fceb88c7f27184823ea7c22c81ceb0c5a5a1737fde8060bd8700db41d48fd")throw new DiagnosticException("FIXTURE_VERSION");
        using var document=DiagnosticFiles.Parse(fixture,8192);var root=document.RootElement;DiagnosticFiles.Object(root,"schemaVersion","suiteVersion","rawCases","uuidCases","nullRunAccepted","nullEntityAccepted");
        if(root.GetProperty("schemaVersion").GetInt32()!=1||root.GetProperty("suiteVersion").GetString()!="telemetry-canonical-v1"||root.GetProperty("rawCases").GetArrayLength()!=21||root.GetProperty("uuidCases").GetArrayLength()!=11)throw new DiagnosticException("FIXTURE_VERSION");
        bool Case(TelemetryEvent value,bool expected)
        {
            var recorder=new TelemetryRecorder(4,2);bool actual=recorder.Record(value);var snapshot=recorder.Snapshot();
            return actual==expected&&snapshot.Accepted==(expected?1:0)&&snapshot.Dropped==(expected?0:1)&&snapshot.Rejected==(expected?0:1)&&snapshot.Evicted==0&&snapshot.Events.Length==(expected?1:0)&&(!expected||snapshot.Events[0]==value);
        }
        foreach(var vector in root.GetProperty("rawCases").EnumerateArray())
        {
            DiagnosticFiles.Object(vector,"value","accepted");string? raw=vector.GetProperty("value").GetString();bool expected=vector.GetProperty("accepted").GetBoolean();var sample=Sample(0,build);
            if(!Case(sample with{Observation=sample.Observation with{XRaw=raw}},expected)||!Case(sample with{Observation=sample.Observation with{YRaw=raw}},expected)||
               !Case(sample with{Observation=sample.Observation with{ZRaw=raw}},expected)||!Case(sample with{DerivedDisplacementRaw=raw},expected))return false;
        }
        foreach(var vector in root.GetProperty("uuidCases").EnumerateArray())
        {
            DiagnosticFiles.Object(vector,"value","accepted");string value=vector.GetProperty("value").GetString()!;bool expected=vector.GetProperty("accepted").GetBoolean();
            if(!Case(Sample(0,build) with{RunId=value},expected)||!Case(Sample(0,build) with{EntityId=value},expected))return false;
        }
        return Case(Sample(0,build) with{RunId=null!},root.GetProperty("nullRunAccepted").GetBoolean())&&Case(Sample(0,build) with{EntityId=null},root.GetProperty("nullEntityAccepted").GetBoolean());
    }
    private static void AssetNegativeControls(string sourcePath,string output,Action<string,bool,string> check,Func<Action,string,bool> reject)
    {
        string folder=Path.Combine(output,"asset-negative");Directory.CreateDirectory(folder);string json=DiagnosticFiles.Utf8.GetString(DiagnosticFiles.Read(sourcePath));byte[] binary=DiagnosticFiles.Read(Path.Combine(Path.GetDirectoryName(sourcePath)!,"triangle.bin"));
        File.WriteAllBytes(Path.Combine(folder,"triangle.bin"),binary);string path=Path.Combine(folder,"fixture.gltf");
        void Negative(string name,string candidate,string code){File.WriteAllText(path,candidate,DiagnosticFiles.Utf8);check(name,reject(()=>GltfImporter.Cook(path),code),code);File.WriteAllText(Path.Combine(folder,name+".gltf"),candidate,DiagnosticFiles.Utf8);}
        Negative("gltf-duplicate-property",json.Replace("\"version\":\"2.0\"","\"version\":\"2.0\",\"version\":\"2.0\"",StringComparison.Ordinal),"JSON_DUPLICATE");
        Negative("gltf-uri-escape",json.Replace("triangle.bin","../triangle.bin",StringComparison.Ordinal),"GLTF_URI");
        Negative("gltf-network-uri",json.Replace("triangle.bin","https://example.invalid/triangle.bin",StringComparison.Ordinal),"GLTF_URI");
        Negative("gltf-unsupported-texture",json.Replace("\"asset\":","\"textures\":[],\"asset\":",StringComparison.Ordinal),"GLTF_UNSUPPORTED");
        Negative("gltf-accessor-bounds",json.Replace("\"componentType\":5126,\"count\":3","\"componentType\":5126,\"count\":4096",StringComparison.Ordinal),"GLTF_BOUNDS");
        Negative("gltf-alignment",json.Replace("\"byteOffset\":0","\"byteOffset\":1",StringComparison.Ordinal),"GLTF_ALIGNMENT");
        File.WriteAllText(path,json,DiagnosticFiles.Utf8);byte[] invalid=binary.ToArray();invalid[36]=3;File.WriteAllBytes(Path.Combine(folder,"triangle.bin"),invalid);
        check("gltf-index-range",reject(()=>GltfImporter.Cook(path),"GLTF_INDEX_RANGE"),"Unsigned index >=vertexCount rejected.");
        File.WriteAllBytes(Path.Combine(folder,"gltf-index-range.bin"),invalid);
        invalid=binary.ToArray();System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(invalid,BitConverter.SingleToInt32Bits(float.NaN));File.WriteAllBytes(Path.Combine(folder,"triangle.bin"),invalid);
        check("gltf-binary-nonfinite",reject(()=>GltfImporter.Cook(path),"GLTF_NONFINITE"),"Binary NaN position rejected before saving cooked product.");
        File.WriteAllBytes(Path.Combine(folder,"gltf-binary-nonfinite.bin"),invalid);
        File.WriteAllBytes(Path.Combine(folder,"triangle.bin"),binary[..^1]);check("gltf-buffer-truncated",reject(()=>GltfImporter.Cook(path),"GLTF_BUFFER_LENGTH"),"Exact declared byte length checked.");
        File.WriteAllBytes(Path.Combine(folder,"gltf-buffer-truncated.bin"),binary[..^1]);
    }
    private static void FrameControls(ReplayTrace trace,string build,Action<string,bool,string> check,Func<Action,string,bool> reject)
    {
        // Synthetic RGBA tests only codec/binding rejection. Real GPU completion requires the separate Runner/Win32 probe.
        byte[] rgba=new byte[262144];byte[] png=FramePng.Encode(rgba);var state=trace.States[24];string run="60000000-0000-4000-8000-000000000002";
        var frame=new DiagnosticFrame(1,run,1,1,24,build,trace.SourceSha256,trace.InputSha256,state.CanonicalJson,state.Sha256,"",build,build,DiagnosticPresentation.CameraJson,DiagnosticPresentation.BoxesJson(trace,24),"{}",Convert.ToBase64String(rgba),DiagnosticFiles.Hash(rgba),Convert.ToBase64String(png),DiagnosticFiles.Hash(png),"synthetic-codec-test","CPU unit control, no GPU rendering claimed."){SourceRevision="8"};frame=frame with{AssetHash=FrameBinding.AssetHash(frame)};
        check("frame-codec-synthetic-roundtrip",FrameBinding.Validate(frame,trace,build,run,0,"synthetic-codec-test",expectedVertexSha256:build,expectedFragmentSha256:build).AsSpan().SequenceEqual(rgba),"Explicit synthetic codec control validates full RGBA and PNG decode/CRC; not GPU evidence.");
        check("frame-stale-sequence-rejected",reject(()=>FrameBinding.Validate(frame,trace,build,run,1,"synthetic-codec-test",expectedVertexSha256:build,expectedFragmentSha256:build),"FRAME_SEQUENCE"),"Accepted frame sequence cannot be replayed.");
        check("frame-stale-frame-number-rejected",reject(()=>FrameBinding.Validate(frame with{Sequence=2},trace,build,run,1,"synthetic-codec-test",afterFrameNumber:1,expectedVertexSha256:build,expectedFragmentSha256:build),"FRAME_SEQUENCE"),"A new protocol sequence cannot reuse an already accepted frame number.");
        check("frame-running-prefix-cannot-claim-complete",reject(()=>FrameBinding.Validate(frame with{LiveTraceComplete=true},trace,build,run,0,"synthetic-codec-test",expectedVertexSha256:build,expectedFragmentSha256:build),"FRAME_HEADER"),"Complete reference replay does not make a live RUNNING prefix complete.");
        check("frame-source-commit-claim-rejected",reject(()=>FrameBinding.Validate(frame with{SourceCommit=new string('0',40)},trace,build,run,0,"synthetic-codec-test",expectedVertexSha256:build,expectedFragmentSha256:build),"FRAME_HEADER"),"Runtime has no independently supplied commit; nonnull claim is rejected while null reason is retained.");
        check("frame-mixed-build-rejected",reject(()=>FrameBinding.Validate(frame with{BuildHash=DiagnosticFiles.Hash("other")},trace,build,run,0,"synthetic-codec-test",expectedVertexSha256:build,expectedFragmentSha256:build),"FRAME_BUILD"),"Separate Build binding rejected.");
        var shaderMixed=frame with{VertexShaderSha256=DiagnosticFiles.Hash("other-shader")};shaderMixed=shaderMixed with{AssetHash=FrameBinding.AssetHash(shaderMixed)};
        check("frame-rehashed-other-shader-rejected",reject(()=>FrameBinding.Validate(shaderMixed,trace,build,run,0,"synthetic-codec-test",expectedVertexSha256:build,expectedFragmentSha256:build),"FRAME_SHADER"),"Outer asset hash cannot substitute another valid shader identity; expected hashes are independently supplied.");
        check("frame-mixed-state-rejected",reject(()=>FrameBinding.Validate(frame with{CanonicalState=trace.States[23].CanonicalJson},trace,build,run,0,"synthetic-codec-test",expectedVertexSha256:build,expectedFragmentSha256:build),"FRAME_STATE"),"Image metadata from another Tick refuses acceptance.");
        var cameraMixed=frame with{CameraJson="{}"};cameraMixed=cameraMixed with{AssetHash=FrameBinding.AssetHash(cameraMixed)};
        check("frame-mixed-camera-rejected",reject(()=>FrameBinding.Validate(cameraMixed,trace,build,run,0,"synthetic-codec-test",expectedVertexSha256:build,expectedFragmentSha256:build),"FRAME_PRESENTATION"),"Recomputed asset envelope cannot conceal a camera inconsistent with the frozen scene image contract.");
        byte[] corrupt=png.ToArray();corrupt[29]^=1;check("frame-png-crc-rejected",reject(()=>FrameBinding.Validate(frame with{PngBase64=Convert.ToBase64String(corrupt),PngSha256=DiagnosticFiles.Hash(corrupt)},trace,build,run,0,"synthetic-codec-test",expectedVertexSha256:build,expectedFragmentSha256:build),"PNG_CRC"),"PNG chunk CRC is checked even if outer hash is recomputed.");
        check("frame-short-rgba-rejected",reject(()=>FrameBinding.Validate(frame with{RgbaBase64=Convert.ToBase64String(rgba[..^4]),RgbaSha256=DiagnosticFiles.Hash(rgba[..^4])},trace,build,run,0,"synthetic-codec-test",expectedVertexSha256:build,expectedFragmentSha256:build),"FRAME_HASH"),"256x256 RGBA exact length required.");
        byte[] mixed=rgba.ToArray();mixed[100]=1;
        check("frame-png-raw-mismatch-rejected",reject(()=>FrameBinding.Validate(frame with{RgbaBase64=Convert.ToBase64String(mixed),RgbaSha256=DiagnosticFiles.Hash(mixed)},trace,build,run,0,"synthetic-codec-test",expectedVertexSha256:build,expectedFragmentSha256:build),"FRAME_PNG_MISMATCH"),"Valid but different RGBA and PNG bytes cannot be mixed into one frame.");
    }
    private static LogTiming MeasureLogs(CourseScene scene,CourseInputTape tape,string build)
    {
        void Work(bool enabled)
        {
            var states=CourseSession.Run(scene,tape);if(!enabled)return;var recorder=new TelemetryRecorder();foreach(var state in states)recorder.Record(new(1,"course.step","60000000-0000-4000-8000-000000000003",state.Tick,"CourseSession.Step",scene.Player.Id.ToString(),"src/Engine.Course/CourseSession.cs:Step",build,"Course step completed.",new(state.Status,state.Player.X.ToString(System.Globalization.CultureInfo.InvariantCulture),state.Player.Y.ToString(System.Globalization.CultureInfo.InvariantCulture),state.Player.Z.ToString(System.Globalization.CultureInfo.InvariantCulture))));_ = recorder.Snapshot();
        }
        for(int i=0;i<3;i++){Work(false);Work(true);}double[] off=new double[7],on=new double[7];
        double Measure(bool enabled){var watch=Stopwatch.StartNew();for(int i=0;i<20;i++)Work(enabled);return watch.Elapsed.TotalMilliseconds;}
        for(int i=0;i<7;i++){if(i%2==0){off[i]=Measure(false);on[i]=Measure(true);}else{on[i]=Measure(true);off[i]=Measure(false);}}
        double Median(double[] values)=>values.Order().ElementAt(3);double baseline=Median(off),logged=Median(on),overhead=(logged-baseline)/baseline*100;
        return new(off,on,baseline,logged,overhead,overhead<=5,"3 warmup pairs;7 alternating ON/OFF samples;20 complete fixed course replays per sample;median ratio;wall-clock Stopwatch.","Measured total traversal plus bounded event recording/snapshot overhead. Timing noise is preserved; this does not time LLM work.");
    }
}
