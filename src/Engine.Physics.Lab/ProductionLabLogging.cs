using Engine.Development;

namespace Engine.Physics.Lab;

internal sealed record ProductionLabRunSummary(string Status,string Runtime,int ProcessId,string LogLevel,
    string ControllerProfile,bool Stabilized,long Tick,int Frames,long UiEvents,long DiscardedUiEvents,
    LabUiEvent[] Events,string? Failure,string? LatestCheckpointSha256,
    string Scope="UI events are diagnostics, not replay input. Latest preserves the complete current Lab owner; PHYLAB21/22/23/24/25/26 retains numeric checkpoints and authoritative replay input according to its saved history policy.");

/// <summary>Ordinary production Lab diagnostics; explicit saves and verification evidence are separate.</summary>
internal sealed class ProductionLabLogging
{
    internal const int MaximumTestEvents=256;
    private readonly string output;
    internal DevelopmentLogLevel Level {get;}
    internal List<LabUiEvent> Events {get;}=[];
    internal long TotalEvents {get;private set;}
    internal long DiscardedEvents=>TotalEvents-Events.Count;
    internal string? LatestCheckpointSha256 {get;private set;}
    internal ProductionLabLogging(string output,DevelopmentLogLevel level)
    {
        if(level is not(DevelopmentLogLevel.Play or DevelopmentLogLevel.Test or DevelopmentLogLevel.Detailed))
            throw new ArgumentException("Unknown Lab log level.");
        this.output=output;Level=level;
    }
    internal void Record(LabUiEvent entry)
    {
        TotalEvents=checked(TotalEvents+1);
        if(Level==DevelopmentLogLevel.Play)return;
        if(Level==DevelopmentLogLevel.Test)
        {
            // Diagnostic retention is independent of the Game checkpoint and replay window.
            if(Events.Count==MaximumTestEvents)Events.RemoveAt(0);
            entry=entry with{Failure=Limit(entry.Failure)};
        }
        Events.Add(entry);
    }
    internal void SaveLatest(ReadOnlySpan<byte> checkpoint)
    {
        if(checkpoint.Length is <49 or >ProductionControllerLabOwner.MaximumSaveBytes||!checkpoint[..6].SequenceEqual("PHYLAB"u8))
            throw new InvalidDataException("LAB_PRODUCTION_LOG_CHECKPOINT");
        string latest=Path.Combine(output,"latest.phylab"),pending=latest+".pending";
        File.WriteAllBytes(pending,checkpoint.ToArray());File.Move(pending,latest,true);
        LatestCheckpointSha256=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(checkpoint));
    }
    internal ProductionLabRunSummary Summary(string status,string runtime,string profile,bool stabilized,long tick,int frames,string? failure)
        =>new(status,runtime,Environment.ProcessId,Level.ToString().ToLowerInvariant(),profile,stabilized,tick,frames,
            TotalEvents,DiscardedEvents,Events.ToArray(),Limit(failure),LatestCheckpointSha256);
    private static string? Limit(string? value)=>value is null||value.Length<=512?value:value[..512];
}
