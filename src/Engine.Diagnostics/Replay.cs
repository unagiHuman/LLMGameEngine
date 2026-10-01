using System.Globalization;
using System.Text.Json;
using Engine.Course;

namespace Engine.Diagnostics;

public sealed record TraceState(int Tick,string CanonicalJson,string Sha256);
public sealed record ReplayTrace(int SchemaVersion,string ContractId,string BuildHash,string SourceBase64,string SourceSha256,string InputBase64,string InputSha256,bool Complete,TraceState[] States);
public sealed record GameplayPoint(string XRaw,string YRaw,string ZRaw,string Status,string? FailureCode,string? FailureEntityId,string? FailureTick);
public sealed record FieldDelta(string Field,string? Left,string? Right);
public sealed record ReplayDifference(int? FirstMetadataTick,int? FirstGameplayTick,FieldDelta[] Fields,int ComparedTicks,string LeftSourceSha256,string RightSourceSha256,string InputSha256,string BuildHash,string Scope);
public sealed record CourseCheckpoint(int SchemaVersion,string ContractId,string RestoreMethod,string BuildHash,string SourceSha256,string InputSha256,int Tick,
    GameplayPoint Gameplay,string CanonicalState,string StateSha256,string ContentSha256);

public static class ReplayDiagnostics
{
    public const string Contract="course-lossless-trace-v1";
    public static ReplayTrace Run(byte[] source,byte[] input,string buildHash)
    {
        if(!DiagnosticFiles.ValidHash(buildHash))throw new DiagnosticException("TRACE_BUILD");
        var scene=CourseCompiler.RequireScene(DiagnosticFiles.Utf8.GetString(source));var tape=CourseCompiler.CompileInput(DiagnosticFiles.Utf8.GetString(input));
        var states=CourseSession.Run(scene,tape);
        return new(1,Contract,buildHash,Convert.ToBase64String(source),DiagnosticFiles.Hash(source),Convert.ToBase64String(input),DiagnosticFiles.Hash(input),true,
            states.Select(state=>new TraceState(state.Tick,state.CanonicalJson,state.Sha256)).ToArray());
    }
    public static ReplayTrace Read(string path)
    {
        byte[] bytes=DiagnosticFiles.Read(path);using var document=DiagnosticFiles.Parse(bytes);
        var trace=JsonSerializer.Deserialize(bytes,DiagnosticJsonContext.Default.ReplayTrace)??throw new DiagnosticException("TRACE_SCHEMA");Validate(trace);return trace;
    }
    public static void Write(string path,ReplayTrace trace)
    {Validate(trace);File.WriteAllText(path,JsonSerializer.Serialize(trace,DiagnosticJsonContext.Default.ReplayTrace)+"\n",DiagnosticFiles.Utf8);}
    public static void Validate(ReplayTrace trace)
    {
        if(trace is null||trace.SchemaVersion!=1||trace.ContractId!=Contract||!DiagnosticFiles.ValidHash(trace.BuildHash)||trace.States is not {Length:>=1 and <=601}||!trace.Complete)throw new DiagnosticException("TRACE_SCHEMA");
        byte[] source=Decode(trace.SourceBase64,65536),input=Decode(trace.InputBase64,65536);
        if(DiagnosticFiles.Hash(source)!=trace.SourceSha256||DiagnosticFiles.Hash(input)!=trace.InputSha256)throw new DiagnosticException("TRACE_HASH");
        var expected=Run(source,input,trace.BuildHash);
        if(trace.States.Length!=expected.States.Length)throw new DiagnosticException("TRACE_GAP");
        for(int i=0;i<trace.States.Length;i++)
        {
            var actual=trace.States[i];if(actual is null||actual.Tick!=i)throw new DiagnosticException("TRACE_SEQUENCE");
            if(actual.CanonicalJson is null||actual.CanonicalJson.Length>8192||DiagnosticFiles.Hash(actual.CanonicalJson)!=actual.Sha256)throw new DiagnosticException("TRACE_STATE_HASH");
            if(actual.CanonicalJson!=expected.States[i].CanonicalJson||actual.Sha256!=expected.States[i].Sha256)throw new DiagnosticException("TRACE_RECONSTRUCTION");
        }
    }
    private static byte[] Decode(string text,int maximum)
    {
        if(text is null||text.Length>((maximum+2)/3)*4)throw new DiagnosticException("TRACE_SIZE");
        try {byte[] bytes=Convert.FromBase64String(text);if(bytes.Length>maximum||Convert.ToBase64String(bytes)!=text)throw new DiagnosticException("TRACE_ENCODING");return bytes;}
        catch(FormatException){throw new DiagnosticException("TRACE_ENCODING");}
    }
    public static GameplayPoint Gameplay(TraceState state)
    {
        using var document=DiagnosticFiles.Parse(DiagnosticFiles.Utf8.GetBytes(state.CanonicalJson),8192);var root=document.RootElement;var position=root.GetProperty("playerRaw");
        return new(position.GetProperty("x").GetString()!,position.GetProperty("y").GetString()!,position.GetProperty("z").GetString()!,root.GetProperty("status").GetString()!,
            root.GetProperty("failureCode").GetString(),root.GetProperty("failureEntityId").GetString(),root.GetProperty("failureTick").GetString());
    }
    public static ReplayDifference Compare(ReplayTrace left,ReplayTrace right)
    {
        Validate(left);Validate(right);
        if(left.InputSha256!=right.InputSha256)throw new DiagnosticException("TRACE_INPUT");if(left.BuildHash!=right.BuildHash)throw new DiagnosticException("TRACE_BUILD");
        int count=Math.Min(left.States.Length,right.States.Length);int? metadata=null;
        for(int i=0;i<count;i++)if(left.States[i].CanonicalJson!=right.States[i].CanonicalJson){metadata=i;break;}
        if(metadata is null&&left.States.Length!=right.States.Length)metadata=count;
        var pointsLeft=left.States.Select(Gameplay).ToArray();var pointsRight=right.States.Select(Gameplay).ToArray();int? gameplay=FirstGameplayDifference(pointsLeft,pointsRight);
        FieldDelta[] fields=gameplay.HasValue&&gameplay<count?Deltas(pointsLeft[gameplay.Value],pointsRight[gameplay.Value]):[];
        return new(metadata,gameplay,fields,count,left.SourceSha256,right.SourceSha256,left.InputSha256,left.BuildHash,"Linear complete trace scan; canonical metadata and gameplay compared separately; no monotonic-divergence assumption.");
    }
    public static int? FirstGameplayDifference(IReadOnlyList<GameplayPoint> left,IReadOnlyList<GameplayPoint> right)
    {
        if(left.Count>601||right.Count>601)throw new DiagnosticException("TRACE_SIZE");
        for(int i=0;i<Math.Min(left.Count,right.Count);i++)if(left[i]!=right[i])return i;
        return left.Count==right.Count?null:Math.Min(left.Count,right.Count);
    }
    private static FieldDelta[] Deltas(GameplayPoint left,GameplayPoint right)
    {
        var values=new[]{("player.x",left.XRaw,right.XRaw),("player.y",left.YRaw,right.YRaw),("player.z",left.ZRaw,right.ZRaw),("status",left.Status,right.Status),
            ("failureCode",left.FailureCode,right.FailureCode),("failureEntityId",left.FailureEntityId,right.FailureEntityId),("failureTick",left.FailureTick,right.FailureTick)};
        return values.Where(v=>v.Item2!=v.Item3).Select(v=>new FieldDelta(v.Item1,v.Item2,v.Item3)).ToArray();
    }
    public static CourseCheckpoint Checkpoint(ReplayTrace trace,int tick)
    {
        Validate(trace);if(tick<0||tick>=trace.States.Length)throw new DiagnosticException("CHECKPOINT_TICK");var state=trace.States[tick];
        var candidate=new CourseCheckpoint(1,"course-checkpoint-v1","prefix-reconstruction-exact-validation",trace.BuildHash,trace.SourceSha256,trace.InputSha256,tick,Gameplay(state),state.CanonicalJson,state.Sha256,"");
        return candidate with{ContentSha256=CheckpointHash(candidate)};
    }
    public static string CheckpointHash(CourseCheckpoint checkpoint)=>DiagnosticFiles.Hash(JsonSerializer.Serialize(checkpoint with{ContentSha256=""},DiagnosticJsonContext.Default.CourseCheckpoint));
}

/// <summary>Course-only prefix reconstruction. Failed candidates never replace the accepted CourseSession.</summary>
public sealed class PrefixCheckpointSession
{
    private readonly string scenePath,inputPath,buildHash;
    public PrefixCheckpointSession(string scenePath,string inputPath,string buildHash)
    {if(!DiagnosticFiles.ValidHash(buildHash))throw new DiagnosticException("CHECKPOINT_BUILD");this.scenePath=scenePath;this.inputPath=inputPath;this.buildHash=buildHash;Session=new(scenePath,inputPath);}
    public CourseSession Session {get;private set;}
    public void Restore(CourseCheckpoint checkpoint)
    {
        if(checkpoint is null||checkpoint.SchemaVersion!=1||checkpoint.ContractId!="course-checkpoint-v1"||checkpoint.RestoreMethod!="prefix-reconstruction-exact-validation"||checkpoint.Tick is <0 or >600||checkpoint.Gameplay is null||
            checkpoint.CanonicalState is not {Length:>=1 and <=8192}||!DiagnosticFiles.ValidHash(checkpoint.BuildHash)||!DiagnosticFiles.ValidHash(checkpoint.SourceSha256)||!DiagnosticFiles.ValidHash(checkpoint.InputSha256)||!DiagnosticFiles.ValidHash(checkpoint.StateSha256)||!DiagnosticFiles.ValidHash(checkpoint.ContentSha256))throw new DiagnosticException("CHECKPOINT_SCHEMA");
        if(checkpoint.BuildHash!=buildHash)throw new DiagnosticException("CHECKPOINT_BUILD");
        if(checkpoint.ContentSha256!=ReplayDiagnostics.CheckpointHash(checkpoint)||checkpoint.StateSha256!=DiagnosticFiles.Hash(checkpoint.CanonicalState))throw new DiagnosticException("CHECKPOINT_HASH");
        if(checkpoint.SourceSha256!=Session.Scene.SourceSha256||checkpoint.InputSha256!=Session.Input.Sha256)throw new DiagnosticException("CHECKPOINT_BINDING");
        CourseSession candidate;
        try {candidate=new CourseSession(scenePath,inputPath);}
        catch(CourseValidationException){throw new DiagnosticException("CHECKPOINT_CANDIDATE_INVALID");}
        catch(Exception error)when(error is IOException or UnauthorizedAccessException or ArgumentException or OverflowException){throw new DiagnosticException("CHECKPOINT_CANDIDATE_INVALID");}
        if(candidate.Scene.SourceSha256!=checkpoint.SourceSha256||candidate.Input.Sha256!=checkpoint.InputSha256)throw new DiagnosticException("CHECKPOINT_BINDING");
        while(candidate.State.Tick<checkpoint.Tick&&candidate.State.Status=="RUNNING")candidate.Step();
        var state=candidate.State;
        if(state.Tick!=checkpoint.Tick||state.CanonicalJson!=checkpoint.CanonicalState||state.Sha256!=checkpoint.StateSha256||ReplayDiagnostics.Gameplay(new(state.Tick,state.CanonicalJson,state.Sha256))!=checkpoint.Gameplay)throw new DiagnosticException("CHECKPOINT_RECONSTRUCTION");
        Session=candidate;
    }
}
