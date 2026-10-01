using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Engine.Diagnostics;

public sealed record DiagnosisReferences(int SchemaVersion,DiagnosticReference[] References);
public sealed record DiagnosisSnapshot(string Kind,string SourcePath,string SavedPath,string Sha256);
public sealed record DiagnosisReport(int SchemaVersion,string Event,string Status,string Mode,string RuntimeVersion,string Architecture,string RuntimeIdentifier,
    int ProcessId,string RuntimeHostPath,string RuntimeHostSha256,BuildFile[] BuildFiles,string BuildHash,string ReferencesSha256,
    string ContextSha256,string ContextIndexRevision,string ContextScopeHash,string? ContextSourceRevision,string? ContextSourceRevisionReason,
    string FailureArtifactPath,string FailureArtifactSha256,string LeftSourceSha256,string RightSourceSha256,string InputSha256,
    int FirstMetadataTick,int FirstGameplayTick,string CanonicalStatesSha256,string FrameStatus,string? FrameSha256,string FrameReason,DiagnosisSnapshot[] Snapshots);

/// <summary>Frozen DOOR36 diagnosis, bound to actual compiled Runner files and externally supplied, byte-verified repository/frame evidence.</summary>
public static class Diagnosis
{
    public static DiagnosisReport Save(string repositoryRoot,string leftPath,string rightPath,string inputPath,string referencesPath,string output,
        string buildDirectory,bool coreClr,string? framePath=null,string? vertexPath=null,string? fragmentPath=null)
    {
        if((framePath is null)!=(vertexPath is null)||(framePath is null)!=(fragmentPath is null))throw new DiagnosticException("DIAGNOSIS_SHADER_ARGUMENTS");
        string root=Path.GetFullPath(repositoryRoot);CheckAncestors(root);
        byte[] referencesBytes=DiagnosticFiles.Read(referencesPath,16384);using var referencesDocument=DiagnosticFiles.Parse(referencesBytes,16384);
        var manifest=JsonSerializer.Deserialize(referencesBytes,DiagnosticJsonContext.Default.DiagnosisReferences)??throw new DiagnosticException("DIAGNOSIS_REFERENCES");
        if(manifest.SchemaVersion!=1||manifest.References is not {Length:>=4 and <=8}||manifest.References.Any(reference=>reference is null||reference.Kind is not("source" or "test" or "context" or "frame")||
            string.IsNullOrEmpty(reference.Path)||reference.Path.Length>256||string.IsNullOrEmpty(reference.Reason)||reference.Reason.Length>256)||
            manifest.References.Select(reference=>reference.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=manifest.References.Length||
            !manifest.References.Any(reference=>reference.Kind=="source")||!manifest.References.Any(reference=>reference.Kind=="test")||
            manifest.References.Count(reference=>reference.Kind=="context")!=1||manifest.References.Count(reference=>reference.Kind=="frame")!=1)throw new DiagnosticException("DIAGNOSIS_REFERENCES");
        var snapshots=new List<(DiagnosticReference Reference,byte[] Bytes)>();
        foreach(var reference in manifest.References)
        {
            if(reference.Kind=="frame"&&framePath is null)
            {if(reference.Sha256 is not null)throw new DiagnosticException("DIAGNOSIS_FRAME_MISSING");continue;}
            if(!DiagnosticFiles.ValidHash(reference.Sha256))throw new DiagnosticException("DIAGNOSIS_REFERENCE_HASH");
            byte[] bytes=DiagnosticFiles.Read(ReferencePath(root,reference.Path));
            if(DiagnosticFiles.Hash(bytes)!=reference.Sha256)throw new DiagnosticException("DIAGNOSIS_REFERENCE_HASH");snapshots.Add((reference,bytes));
        }
        var context=snapshots.Single(snapshot=>snapshot.Reference.Kind=="context");
        using var contextDocument=DiagnosticFiles.Parse(context.Bytes,65536);JsonElement packet=contextDocument.RootElement;
        if(packet.GetProperty("schemaVersion").GetInt32()!=1||packet.GetProperty("status").GetString()!="passed"||packet.GetProperty("operation").GetString()!="context"||
            !DiagnosticFiles.ValidHash(packet.GetProperty("indexRevision").GetString())||!DiagnosticFiles.ValidHash(packet.GetProperty("scopeHash").GetString())||
            !packet.GetProperty("maximumBytes").TryGetInt32(out int maxBytes)||maxBytes is <1 or >65536||context.Bytes.Length>maxBytes)throw new DiagnosticException("DIAGNOSIS_CONTEXT");
        byte[] leftSource=DiagnosticFiles.Read(leftPath,65536),rightSource=DiagnosticFiles.Read(rightPath,65536),input=DiagnosticFiles.Read(inputPath,65536);
        BuildFile[] files=DiagnosticBuild.Files(buildDirectory,coreClr);string build=DiagnosticBuild.Hash(files);
        var left=ReplayDiagnostics.Run(leftSource,input,build);var right=ReplayDiagnostics.Run(rightSource,input,build);
        // Shared full source/input/cause validation must complete before the outer output or references are created.
        _=FailureArtifacts.RequireFrozenPair(left,right,manifest.References);
        string? frameHash=null;
        if(framePath is not null)
        {
            var frameReference=snapshots.Single(snapshot=>snapshot.Reference.Kind=="frame");
            if(!string.Equals(Path.GetFullPath(framePath),ReferencePath(root,frameReference.Reference.Path),StringComparison.OrdinalIgnoreCase))throw new DiagnosticException("DIAGNOSIS_FRAME_PATH");
            byte[] frameBytes=DiagnosticFiles.Read(framePath);if(!frameBytes.AsSpan().SequenceEqual(frameReference.Bytes))throw new DiagnosticException("DIAGNOSIS_REFERENCE_HASH");
            using var frameDocument=DiagnosticFiles.Parse(frameBytes);var frame=JsonSerializer.Deserialize(frameBytes,DiagnosticJsonContext.Default.DiagnosticFrame)??throw new DiagnosticException("DIAGNOSIS_FRAME");
            if(!Guid.TryParseExact(frame.RunId,"D",out Guid run)||run.ToString("D")!=frame.RunId||frame.Tick!=36||!frame.LiveTraceComplete||frame.CanonicalState!=left.States[36].CanonicalJson)throw new DiagnosticException("DIAGNOSIS_FRAME");
            FrameBinding.Validate(frame,left,build,frame.RunId,0,expectedVertexSha256:DiagnosticFiles.Hash(DiagnosticFiles.Read(vertexPath!)),expectedFragmentSha256:DiagnosticFiles.Hash(DiagnosticFiles.Read(fragmentPath!)));
            frameHash=DiagnosticFiles.Hash(frameBytes);
        }
        // All inputs/refs are read-only. Reject stale evidence before creating a new diagnostic artifact.
        foreach(var snapshot in snapshots)if(DiagnosticFiles.Hash(DiagnosticFiles.Read(ReferencePath(root,snapshot.Reference.Path)))!=snapshot.Reference.Sha256)throw new DiagnosticException("DIAGNOSIS_REFERENCE_HASH");
        DiagnosticFiles.NewOutput(output);Directory.CreateDirectory(Path.Combine(output,"references"));
        var saved=new List<DiagnosisSnapshot>();for(int i=0;i<snapshots.Count;i++)
        {var snapshot=snapshots[i];string path="references/"+i.ToString("D4",System.Globalization.CultureInfo.InvariantCulture)+".bin";File.WriteAllBytes(Path.Combine(output,path),snapshot.Bytes);saved.Add(new(snapshot.Reference.Kind,snapshot.Reference.Path,path,snapshot.Reference.Sha256!));}
        File.WriteAllBytes(Path.Combine(output,"references.json"),referencesBytes);
        FailureArtifacts.Save(Path.Combine(output,"failure-artifact"),left,right,manifest.References);
        string states=string.Join("\n",left.States.Select(state=>state.CanonicalJson))+"\n"+string.Join("\n",right.States.Select(state=>state.CanonicalJson))+"\n";
        string host=Environment.ProcessPath??throw new DiagnosticException("RUNTIME_HOST");
        var report=new DiagnosisReport(1,"engine.diagnostics.diagnosis","passed",coreClr?"CoreCLR":"NativeAOT",Environment.Version.ToString(),RuntimeInformation.ProcessArchitecture.ToString(),RuntimeInformation.RuntimeIdentifier,
            Environment.ProcessId,host,DiagnosticFiles.Hash(DiagnosticFiles.Read(host,64*1024*1024)),files,build,DiagnosticFiles.Hash(referencesBytes),context.Reference.Sha256!,packet.GetProperty("indexRevision").GetString()!,packet.GetProperty("scopeHash").GetString()!,
            packet.GetProperty("sourceRevision").GetString(),packet.GetProperty("sourceRevisionReason").GetString(),"failure-artifact/artifact.json",DiagnosticFiles.Hash(DiagnosticFiles.Read(Path.Combine(output,"failure-artifact/artifact.json"))),left.SourceSha256,right.SourceSha256,left.InputSha256,
            0,36,DiagnosticFiles.Hash(states),frameHash is null?"unverified":"real-gpu-bound",frameHash,frameHash is null?"GPU probe was not run; no frame is claimed.":"Actual separate Runner GPU DOOR36 readback, same compiled Build/source/input/State/shader identity; complete live failure frame.",saved.ToArray());
        File.WriteAllText(Path.Combine(output,"diagnosis-report.json"),JsonSerializer.Serialize(report,DiagnosticJsonContext.Default.DiagnosisReport)+"\n",DiagnosticFiles.Utf8);return report;
    }
    private static string ReferencePath(string root,string relative)
    {
        if(Path.IsPathRooted(relative)||relative.Contains('\\')||relative.Contains(':')||relative.Split('/').Any(segment=>segment is "" or "." or ".."))throw new DiagnosticException("DIAGNOSIS_REFERENCE_PATH");
        string full=Path.GetFullPath(Path.Combine(root,relative));if(!full.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new DiagnosticException("DIAGNOSIS_REFERENCE_PATH");
        CheckAncestors(full);return full;
    }
    private static void CheckAncestors(string path)
    {for(string? current=path;current is not null;current=Path.GetDirectoryName(current))if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new DiagnosticException("DIAGNOSIS_REFERENCE_PATH");}
}
