using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Course;

namespace Engine.Diagnostics;

public sealed record LiveRunEvidence(int SchemaVersion,string RunId,string BuildHash,string SourceSha256,string InputSha256,string Kind,bool Complete,TraceState[] States,string Scope);
public sealed record CourseTelemetryAttempt(int Tick,string Status,
    [property:JsonNumberHandling(JsonNumberHandling.WriteAsString|JsonNumberHandling.AllowReadingFromString)] long XRaw,
    [property:JsonNumberHandling(JsonNumberHandling.WriteAsString|JsonNumberHandling.AllowReadingFromString)] long YRaw,
    [property:JsonNumberHandling(JsonNumberHandling.WriteAsString|JsonNumberHandling.AllowReadingFromString)] long ZRaw);
public sealed record LiveJournalRecord(int SchemaVersion,string Action,int Epoch,int Sequence,LiveRunEvidence? Prefix=null,TraceState? State=null,CourseTelemetryAttempt? Telemetry=null,bool? Complete=null);
public sealed record LiveJournalRecovery(int Sequence,int Epoch,bool IncompleteTail,LiveRunEvidence Evidence,TelemetrySnapshot Telemetry);

/// <summary>Append-only observed State and telemetry attempts. A flushed commit precedes every Runner reply.
/// Recovery publishes the last complete commit and explicitly reports any unfinished suffix. Power-loss durability is outside this contract.</summary>
public sealed class LivePrefixJournal:IDisposable
{
    public const string FileName="live-prefix.ndjson";
    public const string Scope="Reference replay was precomputed separately. This file contains observed live State or an explicitly verified reconstructed prefix plus observed suffix; a killed RUNNING prefix remains incomplete.";
    private readonly FileStream stream;
    private readonly ArrayBufferWriter<byte> buffer=new(16384);
    private readonly Utf8JsonWriter writer;
    private int epoch;
    public LivePrefixJournal(string directory)
    {stream=new(Path.Combine(directory,FileName),FileMode.CreateNew,FileAccess.Write,FileShare.Read,16384);writer=new(buffer);}
    public void Begin(LiveRunEvidence prefix)
    {
        // Restored prefixes can contain 601 States; each State has its own existing 8192-character bound.
        // Keep the epoch header small and stream the full prefix as rows rather than adding a new aggregate cap.
        epoch++;Append(new(1,"begin",epoch,0,Prefix:prefix with{Complete=false,States=[]}));
        foreach(var state in prefix.States)State(state);
    }
    public void State(TraceState state)=>Append(new(1,"state",epoch,0,State:state));
    public void Telemetry(int tick,string status,long xRaw,long yRaw,long zRaw)=>Append(new(1,"telemetry",epoch,0,Telemetry:new(tick,status,xRaw,yRaw,zRaw)));
    public void Commit(int sequence,bool complete)
    {Append(new(1,"commit",epoch,sequence,Complete:complete));stream.Flush();}
    private void Append(LiveJournalRecord record)
    {
        buffer.Clear();writer.Reset(buffer);JsonSerializer.Serialize(writer,record,DiagnosticJsonContext.Default.LiveJournalRecord);writer.Flush();
        if(buffer.WrittenCount>1_048_576)throw new DiagnosticException("LIVE_JOURNAL_SIZE");
        stream.Write(buffer.WrittenSpan);stream.WriteByte((byte)'\n');
    }
    public void Dispose(){writer.Dispose();stream.Dispose();}

    public static LiveJournalRecovery Read(string directory,ReplayTrace reference,string? expectedRunId=null)
    {
        ReplayDiagnostics.Validate(reference);
        string entity=CourseCompiler.RequireScene(DiagnosticFiles.Utf8.GetString(Convert.FromBase64String(reference.SourceBase64))).Player.Id.ToString();
        using var stream=new FileStream(Path.Combine(directory,FileName),FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
        // A read can be concurrent with the writer. Only the byte range visible at open is considered.
        long length=stream.Length;
        long read=0;var bytes=new ArrayBufferWriter<byte>(16384);LiveRunEvidence? prefix=null;var states=new List<TraceState>();
        TelemetryRecorder? telemetry=null;CourseTelemetryContext? context=null;LiveJournalRecovery? accepted=null;int epoch=0;bool dirty=false;string? boundRunId=expectedRunId;
        while(read<length)
        {
            int next=stream.ReadByte();if(next<0)break;read++;
            if(next!='\n')
            {if(bytes.WrittenCount==1_048_576)throw new DiagnosticException("LIVE_JOURNAL_SIZE");bytes.GetSpan(1)[0]=(byte)next;bytes.Advance(1);continue;}
            byte[] line=bytes.WrittenSpan.ToArray();bytes.Clear();using var document=DiagnosticFiles.Parse(line);
            var record=JsonSerializer.Deserialize(line,DiagnosticJsonContext.Default.LiveJournalRecord)??throw new DiagnosticException("LIVE_JOURNAL_SCHEMA");
            if(record.SchemaVersion!=1||record.Epoch<1)throw new DiagnosticException("LIVE_JOURNAL_SCHEMA");
            switch(record.Action)
            {
                case "begin":
                    if(record.Epoch!=epoch+1||record.Sequence!=0||record.Prefix is null||record.State is not null||record.Telemetry is not null||record.Complete is not null)throw new DiagnosticException("LIVE_JOURNAL_SEQUENCE");
                    ValidateHeader(record.Prefix,reference,boundRunId);prefix=record.Prefix;boundRunId??=prefix.RunId;epoch=record.Epoch;states=[];telemetry=new();context=new(prefix.RunId,entity,prefix.BuildHash);break;
                case "state":
                    RequireEpoch(record,epoch,prefix);if(record.Sequence!=0||record.State is null||record.Prefix is not null||record.Telemetry is not null||record.Complete is not null)throw new DiagnosticException("LIVE_JOURNAL_SCHEMA");
                    ValidateState(record.State,states.Count,reference);states.Add(record.State);break;
                case "telemetry":
                    RequireEpoch(record,epoch,prefix);if(record.Sequence!=0||record.Telemetry is null||record.Prefix is not null||record.State is not null||record.Complete is not null)throw new DiagnosticException("LIVE_JOURNAL_SCHEMA");
                    if(states.Count==0)throw new DiagnosticException("LIVE_JOURNAL_SEQUENCE");var item=record.Telemetry;var observed=ReplayDiagnostics.Gameplay(states[^1]);
                    if(item.Tick!=states[^1].Tick||item.Status!=observed.Status||item.XRaw.ToString(System.Globalization.CultureInfo.InvariantCulture)!=observed.XRaw||item.YRaw.ToString(System.Globalization.CultureInfo.InvariantCulture)!=observed.YRaw||item.ZRaw.ToString(System.Globalization.CultureInfo.InvariantCulture)!=observed.ZRaw)throw new DiagnosticException("LIVE_JOURNAL_TELEMETRY");
                    _=telemetry!.RecordCourseStep(context!,item.Tick,item.Status,item.XRaw,item.YRaw,item.ZRaw);break;
                case "commit":
                    RequireEpoch(record,epoch,prefix);if(record.Sequence!=(accepted?.Sequence+1??0)||record.Complete is null||record.Prefix is not null||record.State is not null||record.Telemetry is not null)throw new DiagnosticException("LIVE_JOURNAL_SEQUENCE");
                    if(states.Count==0)throw new DiagnosticException("LIVE_JOURNAL_SEQUENCE");bool complete=states[^1].Tick==reference.States[^1].Tick;
                    if(record.Complete!=complete)throw new DiagnosticException("LIVE_JOURNAL_COMPLETE");
                    accepted=new(record.Sequence,epoch,false,prefix! with{Complete=complete,States=states.ToArray()},telemetry!.Snapshot());dirty=false;continue;
                default:throw new DiagnosticException("LIVE_JOURNAL_SCHEMA");
            }
            dirty=true;
        }
        if(accepted is null)throw new DiagnosticException("LIVE_JOURNAL_UNCOMMITTED");
        return accepted with{IncompleteTail=dirty||bytes.WrittenCount!=0};
    }
    private static void RequireEpoch(LiveJournalRecord record,int epoch,LiveRunEvidence? prefix)
    {if(prefix is null||record.Epoch!=epoch)throw new DiagnosticException("LIVE_JOURNAL_SEQUENCE");}
    private static void ValidateHeader(LiveRunEvidence value,ReplayTrace reference,string? expectedRunId)
    {
        if(value.SchemaVersion!=1||!TelemetryRecorder.CanonicalGuid(value.RunId)||(expectedRunId is not null&&value.RunId!=expectedRunId)||value.BuildHash!=reference.BuildHash||value.SourceSha256!=reference.SourceSha256||value.InputSha256!=reference.InputSha256||value.Kind is not("observed-lossless-prefix" or "verified-reconstructed-prefix-plus-observed-suffix")||value.Scope!=Scope||value.Complete||value.States is not {Length:0})throw new DiagnosticException("LIVE_JOURNAL_BINDING");
    }
    private static void ValidateState(TraceState value,int tick,ReplayTrace reference)
    {if(value is null||tick>=reference.States.Length||value.Tick!=tick||value!=reference.States[tick]||DiagnosticFiles.Hash(value.CanonicalJson)!=value.Sha256)throw new DiagnosticException("LIVE_JOURNAL_STATE");}
    public static LiveJournalRecovery Materialize(string directory,ReplayTrace reference,string? expectedRunId=null)
    {
        var recovery=Read(directory,reference,expectedRunId);WriteEvidence(directory,recovery.Evidence);
        WriteJson(Path.Combine(directory,"telemetry.json"),recovery.Telemetry,DiagnosticJsonContext.Default.TelemetrySnapshot);return recovery;
    }
    public static void SaveComplete(string directory,LiveRunEvidence evidence,TelemetryRecorder telemetry)
    {
        WriteEvidence(directory,evidence);using var stream=new FileStream(Path.Combine(directory,"telemetry.json"),FileMode.Create,FileAccess.Write,FileShare.Read);using var writer=new Utf8JsonWriter(stream);telemetry.WriteTo(writer);writer.Flush();stream.WriteByte((byte)'\n');
    }
    private static void WriteEvidence(string directory,LiveRunEvidence evidence)=>WriteJson(Path.Combine(directory,"live-prefix.json"),evidence,DiagnosticJsonContext.Default.LiveRunEvidence);
    private static void WriteJson<T>(string path,T value,System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
    {using var stream=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.Read);using var writer=new Utf8JsonWriter(stream);JsonSerializer.Serialize(writer,value,info);writer.Flush();stream.WriteByte((byte)'\n');}
}
