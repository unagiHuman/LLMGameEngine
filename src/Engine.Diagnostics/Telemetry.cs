using System.Text.Json;
using System.Globalization;

namespace Engine.Diagnostics;

public sealed record TelemetryObservation(string Status,string? XRaw=null,string? YRaw=null,string? ZRaw=null);
public sealed record TelemetryEvent(int SchemaVersion,string EventId,string RunId,int Tick,string SystemId,string? EntityId,
    string CodeLocation,string BuildHash,string HumanMessage,TelemetryObservation Observation,string? DerivedDisplacementRaw=null,string? Hypothesis=null);
public sealed record TelemetrySnapshot(long Accepted,long Dropped,long Evicted,long Rejected,TelemetryEvent[] Events);

/// <summary>Validated immutable fields shared by all course observations in one run.</summary>
public sealed class CourseTelemetryContext
{
    public string RunId {get;}
    public string EntityId {get;}
    public string BuildHash {get;}
    public CourseTelemetryContext(string runId,string entityId,string buildHash)
    {
        if(!TelemetryRecorder.CanonicalGuid(runId)||!TelemetryRecorder.CanonicalGuid(entityId)||!DiagnosticFiles.ValidHash(buildHash))throw new DiagnosticException("TELEMETRY_CONTEXT");
        RunId=runId;EntityId=entityId;BuildHash=buildHash;
    }
}

/// <summary>Lossy allowlisted telemetry only. Lossless input and canonical State use ReplayTrace, independently.</summary>
public sealed class TelemetryRecorder
{
    private readonly int capacity,maximumPerTick;private readonly StoredEvent[] events;
    private int head,count;
    private int lastTick=-1,countAtTick;private long accepted,dropped,evicted,rejected;
    public TelemetryRecorder(int capacity=64,int maximumPerTick=4)
    {if(capacity is <1 or >256||maximumPerTick is <1 or >32)throw new ArgumentOutOfRangeException(nameof(capacity));this.capacity=capacity;this.maximumPerTick=maximumPerTick;events=new StoredEvent[capacity];}
    public bool Record(TelemetryEvent value)
    {
        if(!Valid(value))return Reject();
        return Accept(new(value,null,value.Tick,null,0,0,0));
    }
    public bool RecordCourseStep(CourseTelemetryContext context,int tick,string status,long xRaw,long yRaw,long zRaw)
    {
        // Context fields passed the same canonical validators once and cannot be mutated.
        // Variable fields are checked on every attempt, before the unchanged rate accounting.
        if(context is null||tick is <0 or >600||!ValidStatus(status))return Reject();
        return Accept(new(null,context,tick,status,xRaw,yRaw,zRaw));
    }
    private bool Reject(){rejected++;dropped++;return false;}
    private bool Accept(StoredEvent value)
    {
        if(value.Tick<lastTick)return Reject();
        if(value.Tick!=lastTick){lastTick=value.Tick;countAtTick=0;}
        if(countAtTick++>=maximumPerTick){dropped++;return false;}
        accepted++;if(count==capacity){events[head]=value;head=(head+1)%capacity;evicted++;}else{events[(head+count)%capacity]=value;count++;}return true;
    }
    public TelemetrySnapshot Snapshot()
    {var exported=new TelemetryEvent[count];for(int i=0;i<count;i++)exported[i]=events[(head+i)%capacity].Export();return new(accepted,dropped,evicted,rejected,exported);}
    public string CanonicalPayload()=>JsonSerializer.Serialize(Snapshot(),DiagnosticJsonContext.Default.TelemetrySnapshot);
    /// <summary>Writes the identical canonical payload without constructing a Snapshot, event objects or JSON string.</summary>
    public void WriteTo(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();writer.WriteNumber("accepted",accepted);writer.WriteNumber("dropped",dropped);writer.WriteNumber("evicted",evicted);writer.WriteNumber("rejected",rejected);writer.WriteStartArray("events");
        for(int i=0;i<count;i++)events[(head+i)%capacity].WriteTo(writer);
        writer.WriteEndArray();writer.WriteEndObject();
    }
    private readonly record struct StoredEvent(TelemetryEvent? Public,CourseTelemetryContext? Context,int Tick,string? Status,long XRaw,long YRaw,long ZRaw)
    {
        internal TelemetryEvent Export()=>Public??new(1,"course.step",Context!.RunId,Tick,"CourseSession.Step",Context.EntityId,"src/Engine.Course/CourseSession.cs:Step",Context.BuildHash,"Course step completed.",
            new(Status!,XRaw.ToString(CultureInfo.InvariantCulture),YRaw.ToString(CultureInfo.InvariantCulture),ZRaw.ToString(CultureInfo.InvariantCulture)));
        internal void WriteTo(Utf8JsonWriter writer)
        {
            if(Public is not null){JsonSerializer.Serialize(writer,Public,DiagnosticJsonContext.Default.TelemetryEvent);return;}
            writer.WriteStartObject();writer.WriteNumber("schemaVersion",1);writer.WriteString("eventId","course.step");writer.WriteString("runId",Context!.RunId);writer.WriteNumber("tick",Tick);
            writer.WriteString("systemId","CourseSession.Step");writer.WriteString("entityId",Context.EntityId);writer.WriteString("codeLocation","src/Engine.Course/CourseSession.cs:Step");writer.WriteString("buildHash",Context.BuildHash);writer.WriteString("humanMessage","Course step completed.");
            writer.WriteStartObject("observation");writer.WriteString("status",Status);NumberString(writer,"xRaw",XRaw);NumberString(writer,"yRaw",YRaw);NumberString(writer,"zRaw",ZRaw);writer.WriteEndObject();writer.WriteNull("derivedDisplacementRaw");writer.WriteNull("hypothesis");writer.WriteEndObject();
        }
    }
    private static void NumberString(Utf8JsonWriter writer,string name,long value)
    {Span<char> text=stackalloc char[20];if(!value.TryFormat(text,out int length,provider:CultureInfo.InvariantCulture))throw new InvalidOperationException();writer.WriteString(name,text[..length]);}
    private static bool Raw(string? value)
    {
        if(value is null)return true;if(value.Length is <1 or >20)return false;
        ReadOnlySpan<char> text=value;int first=text[0]=='-'?1:0;if(first==text.Length)return false;
        if(text[first]=='0'&&(first!=0||text.Length!=1))return false;
        for(int i=first;i<text.Length;i++)if(text[i] is <'0' or >'9')return false;
        return long.TryParse(text,System.Globalization.NumberStyles.AllowLeadingSign,System.Globalization.CultureInfo.InvariantCulture,out _);
    }
    internal static bool CanonicalGuid(string? value)
    {
        if(value is not {Length:36})return false;
        for(int i=0;i<value.Length;i++)
        {
            if(i is 8 or 13 or 18 or 23){if(value[i]!='-')return false;}
            else if(value[i] is not(>='0' and <='9' or >='a' and <='f'))return false;
        }
        return Guid.TryParseExact(value,"D",out _);
    }
    private static bool Valid(TelemetryEvent? e)=>e is not null&&e.SchemaVersion==1&&e.EventId is "course.step" or "runner.lifecycle" or "test.sample"&&
        CanonicalGuid(e.RunId)&&e.Tick is >=0 and <=600&&
        e.SystemId is "CourseSession.Step" or "DiagnosticRunner" or "Diagnostics.Suite"&&
        (e.EntityId is null||CanonicalGuid(e.EntityId))&&
        e.CodeLocation is "src/Engine.Course/CourseSession.cs:Step" or "src/Engine.Diagnostics.Runner/Program.cs:Serve" or "tests/diagnostics:telemetry"&&
        DiagnosticFiles.ValidHash(e.BuildHash)&&e.HumanMessage is "Course step completed." or "Runner lifecycle observed." or "Fixed telemetry sample."&&
        e.Observation is not null&&ValidStatus(e.Observation.Status)&&
        Raw(e.Observation.XRaw)&&Raw(e.Observation.YRaw)&&Raw(e.Observation.ZRaw)&&Raw(e.DerivedDisplacementRaw)&&
        (e.Hypothesis is null or "Configured door may block fixed input.");
    private static bool ValidStatus(string? value)=>value is "RUNNING" or "FALL" or "DOOR" or "OBSTACLE" or "SUCCESS" or "TIMEOUT";
}
