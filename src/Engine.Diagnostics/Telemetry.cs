using System.Text.Json;

namespace Engine.Diagnostics;

public sealed record TelemetryObservation(string Status,string? XRaw=null,string? YRaw=null,string? ZRaw=null);
public sealed record TelemetryEvent(int SchemaVersion,string EventId,string RunId,int Tick,string SystemId,string? EntityId,
    string CodeLocation,string BuildHash,string HumanMessage,TelemetryObservation Observation,string? DerivedDisplacementRaw=null,string? Hypothesis=null);
public sealed record TelemetrySnapshot(long Accepted,long Dropped,long Evicted,long Rejected,TelemetryEvent[] Events);

/// <summary>Lossy allowlisted telemetry only. Lossless input and canonical State use ReplayTrace, independently.</summary>
public sealed class TelemetryRecorder
{
    private readonly int capacity,maximumPerTick;private readonly Queue<TelemetryEvent> events;
    private int lastTick=-1,countAtTick;private long accepted,dropped,evicted,rejected;
    public TelemetryRecorder(int capacity=64,int maximumPerTick=4)
    {if(capacity is <1 or >256||maximumPerTick is <1 or >32)throw new ArgumentOutOfRangeException(nameof(capacity));this.capacity=capacity;this.maximumPerTick=maximumPerTick;events=new(capacity);}
    public bool Record(TelemetryEvent value)
    {
        if(!Valid(value)||value.Tick<lastTick){rejected++;dropped++;return false;}
        if(value.Tick!=lastTick){lastTick=value.Tick;countAtTick=0;}
        if(countAtTick++>=maximumPerTick){dropped++;return false;}
        accepted++;if(events.Count==capacity){events.Dequeue();evicted++;}events.Enqueue(value);return true;
    }
    public TelemetrySnapshot Snapshot()=>new(accepted,dropped,evicted,rejected,events.ToArray());
    public string CanonicalPayload()=>JsonSerializer.Serialize(Snapshot(),DiagnosticJsonContext.Default.TelemetrySnapshot);
    private static bool Raw(string? value)
    {
        if(value is null)return true;if(value.Length is <1 or >20)return false;
        ReadOnlySpan<char> text=value;int first=text[0]=='-'?1:0;if(first==text.Length)return false;
        if(text[first]=='0'&&(first!=0||text.Length!=1))return false;
        for(int i=first;i<text.Length;i++)if(text[i] is <'0' or >'9')return false;
        return long.TryParse(text,System.Globalization.NumberStyles.AllowLeadingSign,System.Globalization.CultureInfo.InvariantCulture,out _);
    }
    private static bool CanonicalGuid(string? value)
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
        e.Observation is not null&&e.Observation.Status is "RUNNING" or "FALL" or "DOOR" or "OBSTACLE" or "SUCCESS" or "TIMEOUT"&&
        Raw(e.Observation.XRaw)&&Raw(e.Observation.YRaw)&&Raw(e.Observation.ZRaw)&&Raw(e.DerivedDisplacementRaw)&&
        (e.Hypothesis is null or "Configured door may block fixed input.");
}
