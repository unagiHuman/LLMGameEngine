using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Diagnostics;

[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(TelemetrySnapshot))]
[JsonSerializable(typeof(TelemetryEvent))]
[JsonSerializable(typeof(LiveRunEvidence))]
[JsonSerializable(typeof(LiveJournalRecord))]
[JsonSerializable(typeof(LiveJournalRecovery))]
[JsonSerializable(typeof(LogOutputReport))]
[JsonSerializable(typeof(CookedMesh))]
[JsonSerializable(typeof(AssetCook))]
[JsonSerializable(typeof(ReplayTrace))]
[JsonSerializable(typeof(ReplayDifference))]
[JsonSerializable(typeof(CourseCheckpoint))]
[JsonSerializable(typeof(DiagnosticFrame))]
[JsonSerializable(typeof(CameraSnapshot))]
[JsonSerializable(typeof(BoxSnapshot[]))]
[JsonSerializable(typeof(RunnerRequest))]
[JsonSerializable(typeof(RunnerReply))]
[JsonSerializable(typeof(BuildFile[]))]
[JsonSerializable(typeof(FailureArtifact))]
[JsonSerializable(typeof(DiagnosticSuiteReport))]
[JsonSerializable(typeof(DiagnosisReferences))]
[JsonSerializable(typeof(DiagnosisReport))]
public partial class DiagnosticJsonContext:JsonSerializerContext;
