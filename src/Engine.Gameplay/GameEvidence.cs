using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Gameplay;

public sealed record GameCheck(string Name, bool Passed, string Detail);
public sealed record GameStateRow(string Case, long ObservationTick, long SimulationTick, string CanonicalState, string StateSha256);
public sealed record PhysicsCanonicalState(string Case,long Tick,SphereBody Body,bool GateOpen,bool Goal);
public sealed record PhysicsRow(string Case, long Tick, SphereBody Body, bool GateOpen, bool Goal, ContactObservation[] Contacts)
{
    public string CanonicalState {get;init;}="";
    public string StateSha256 {get;init;}="";
    public static PhysicsRow Create(string name,long tick,SphereBody body,bool gate,bool goal,ContactObservation[] contacts)
    {string canonical=JsonSerializer.Serialize(new PhysicsCanonicalState(name,tick,body,gate,goal),EvidenceJson.Default.PhysicsCanonicalState);return new(name,tick,body,gate,goal,contacts){CanonicalState=canonical,StateSha256=GameFormat.Hash(canonical)};}
}
public sealed record GameFailure(string Name, string Code, string BeforeSnapshot, string AfterSnapshot, bool Held);
public sealed record LivePendingObservation(string CandidateSnapshot,string BeforeRestoreSnapshot,string RestoreReadySnapshot,string OriginalSuffixSnapshot,string RestoredSuffixSnapshot);
public sealed record BuildFile(string Path, string Sha256, long Bytes);
public sealed record GameBuildIdentity(string Runtime, string Architecture, string Framework, int ProcessId, string? HostPath, string? HostSha256, BuildFile[] ApplicationFiles, string BuildHash);
public sealed record GameReport(string Status, string Scope, int ProcessId, GameBuildIdentity BuildIdentity, GameCheck[] Checks, string FinalCanonicalState, string? RestoreReadyCanonicalState, string FixtureSha256, string DetailsSha256, string[] Unverified);
public static class GameEvidence
{
    public static GameBuildIdentity Identity()
    {
        string? host = Environment.ProcessPath; string? hash = host is not null && File.Exists(host) ? GameFormat.Hash(File.ReadAllBytes(host)) : null;
        var files = Directory.EnumerateFiles(AppContext.BaseDirectory).Where(x => new[] { ".exe", ".dll", ".json" }.Contains(Path.GetExtension(x), StringComparer.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).Select(x => new BuildFile(Path.GetFileName(x), GameFormat.Hash(File.ReadAllBytes(x)), new FileInfo(x).Length)).ToArray();
        string canonical = string.Join("\n", files.Select(x => x.Path + "=" + x.Sha256));
        return new(System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT", RuntimeInformation.ProcessArchitecture.ToString(), RuntimeInformation.FrameworkDescription, Environment.ProcessId, host, hash, files, GameFormat.Hash(canonical));
    }
    public static void Write<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) => File.WriteAllText(path, JsonSerializer.Serialize(value, type) + "\n", new System.Text.UTF8Encoding(false));
    public static string SnapshotCanonical(GameSession session) => JsonSerializer.Serialize(session.Snapshot(), GameJson.Default.GameSave);
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(GameReport))]
[JsonSerializable(typeof(GameStateRow[]))]
[JsonSerializable(typeof(PhysicsRow[]))]
[JsonSerializable(typeof(PhysicsCanonicalState))]
[JsonSerializable(typeof(GameFailure[]))]
[JsonSerializable(typeof(LivePendingObservation))]
[JsonSerializable(typeof(AssetCacheManifest[]))]
public partial class EvidenceJson : JsonSerializerContext;
