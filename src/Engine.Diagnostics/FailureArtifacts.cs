using System.Text.Json;

namespace Engine.Diagnostics;

public sealed record DiagnosticReference(string Kind,string Path,string? Sha256,string Reason);
public sealed record FailureArtifact(int SchemaVersion,string CaseId,string FailureCode,ReplayDifference Difference,string LeftTraceSha256,string RightTraceSha256,
    string LeftSourceSha256,string RightSourceSha256,string InputSha256,string BuildHash,DiagnosticReference[] References,string Scope);
public static class FailureArtifacts
{
    public static ReplayDifference RequireFrozenPair(ReplayTrace left,ReplayTrace right,DiagnosticReference[] references)
    {
        var difference=ReplayDiagnostics.Compare(left,right);if(difference.FirstGameplayTick is null)throw new DiagnosticException("FAILURE_NO_DIFFERENCE");
        var leftScene=Engine.Course.CourseCompiler.RequireScene(DiagnosticFiles.Utf8.GetString(Convert.FromBase64String(left.SourceBase64)));
        var rightScene=Engine.Course.CourseCompiler.RequireScene(DiagnosticFiles.Utf8.GetString(Convert.FromBase64String(right.SourceBase64)));
        var tape=Engine.Course.CourseCompiler.CompileInput(DiagnosticFiles.Utf8.GetString(Convert.FromBase64String(left.InputBase64)));
        bool sameExceptDoor=leftScene.SceneId==rightScene.SceneId&&leftScene.Player==rightScene.Player&&leftScene.Boxes.Count==rightScene.Boxes.Count&&leftScene.Boxes.Zip(rightScene.Boxes).All(pair=>
            pair.First.Id.ToString()==Engine.Course.CourseSchema.DoorIdText?!pair.First.Open&&pair.Second.Open&&(pair.First with{Open=true})==pair.Second:pair.First==pair.Second);
        if(difference.FirstMetadataTick!=0||difference.FirstGameplayTick!=36||left.States.Length!=37||right.States.Length!=56||ReplayDiagnostics.Gameplay(left.States[^1]).Status!="DOOR"||
            ReplayDiagnostics.Gameplay(left.States[^1]).FailureEntityId!=Engine.Course.CourseSchema.DoorIdText||ReplayDiagnostics.Gameplay(right.States[^1]).Status!="SUCCESS"||!sameExceptDoor||
            tape.Steps.Count!=64||!tape.Steps.Select((step,index)=>step.DeltaX==1073741824L&&step.DeltaZ==(index<4?1073741824L:0)).All(ok=>ok))throw new DiagnosticException("FAILURE_CASE_SCOPE");
        if(references.Length>16||references.Any(reference=>reference is null||reference.Path.Length>256||reference.Reason.Length>256||reference.Sha256 is not null&&!DiagnosticFiles.ValidHash(reference.Sha256)))throw new DiagnosticException("FAILURE_REFERENCE");
        return difference;
    }
    public static FailureArtifact Save(string output,ReplayTrace left,ReplayTrace right,DiagnosticReference[] references)
    {
        var difference=RequireFrozenPair(left,right,references);
        DiagnosticFiles.NewOutput(output);ReplayDiagnostics.Write(Path.Combine(output,"left-trace.json"),left);ReplayDiagnostics.Write(Path.Combine(output,"right-trace.json"),right);
        File.WriteAllBytes(Path.Combine(output,"left-source.jsonc"),Convert.FromBase64String(left.SourceBase64));File.WriteAllBytes(Path.Combine(output,"right-source.jsonc"),Convert.FromBase64String(right.SourceBase64));File.WriteAllBytes(Path.Combine(output,"input.json"),Convert.FromBase64String(left.InputBase64));
        var artifact=new FailureArtifact(1,"bridge-only-closed-door","DOOR",difference,DiagnosticFiles.Hash(DiagnosticFiles.Read(Path.Combine(output,"left-trace.json"))),DiagnosticFiles.Hash(DiagnosticFiles.Read(Path.Combine(output,"right-trace.json"))),left.SourceSha256,right.SourceSha256,left.InputSha256,left.BuildHash,references,
            "Frozen Scene-setting bug, DOOR36 vs SUCCESS55 with same fixed input. Related frames/context are explicit references; imported glTF is not rendered. Not a hidden code-bug benchmark.");
        File.WriteAllText(Path.Combine(output,"artifact.json"),JsonSerializer.Serialize(artifact,DiagnosticJsonContext.Default.FailureArtifact)+"\n",DiagnosticFiles.Utf8);return artifact;
    }
}
