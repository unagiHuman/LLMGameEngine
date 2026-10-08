using Engine.Gameplay;
using Engine.Reload;
using System.Text.Json.Serialization;

namespace Engine.Gameplay.Development;

public sealed record DevGoalIdentity(string AbiId, string CompiledSourceSha256,
    string ActiveSourceSha256, string ActiveCodeSha256, string SourceUtf8Base64,
    string GoalThresholdRaw, int Generation);

// Renderer-private handles are never persisted here. Payloads are immutable opaque visual bytes.
public sealed record DevVisualAsset(string Kind, string StableId, int EncodingVersion,
    string SourceSha256, string CookedSha256, long LogicalBytes,
    string SourceDescriptor, string PayloadBase64);
public sealed record DevVisualContract(int SchemaVersion, string ManifestSha256,
    DevVisualAsset[] Assets);

// Current subset: gate UUID / FieldId 4 / valueType "bool" only; RawValue must be null.
public sealed record DevFieldChange(string TargetId, int FieldId, string ValueType,
    bool? BoolValue = null, string? RawValue = null);
public sealed record DevDataTransaction(string TxId, long ExpectedRevision, string Reason,
    DevFieldChange[] Changes, string? UndoOf = null);
public sealed record DevAppliedField(string TargetId, int FieldId, string ValueType,
    bool OldBoolValue, bool NewBoolValue);
public sealed record DevDataResult(string TxId, bool Applied, string? Code, string Reason,
    long AppliedTick, long BeforeRevision, long AfterRevision, DevAppliedField[] Changes,
    string? UndoOf);

// GameSave embeds the complete recorded raw/action input, input cursor/held/pending, and settings.
// Build/PID/request identity belongs to observations and the capture key, not persisted live state.
public sealed record DevCommandRecord(long Ordinal, string Action, string Reason,
    long AppliedTick, string BeforeGameStateSha256, string AfterGameStateSha256, string DetailsJson);
public sealed record DevRuntimeState(int SchemaVersion, string ContractId,
    GameSave Game, GameScene EditedScene, GameScene RuntimeScene,
    string RunMode, long DataRevision, long CodeEpoch, long SimEpoch, long RenderEpoch,
    string BranchId, ReplayBranch[] Branches, DevDataTransaction[] PendingData,
    DevDataResult[] DataJournal, DevGoalIdentity Goal, DevVisualContract Visual,
    DevCommandRecord[] CommandJournal);
public sealed record DevSnapshot(int SchemaVersion, DevRuntimeState State,
    string StateSha256, string ContentSha256);

public sealed record DevMethodCandidate(string SourceUtf8Base64, string SourceSha256,
    long ExpectedCodeEpoch, string Reason);
public sealed record DevAssetCandidate(string TxId, string Kind, string StableId,
    int EncodingVersion, string SourceSha256, string CookedSha256, long LogicalBytes,
    string SourceDescriptor, string PayloadBase64, long ExpectedRenderEpoch, string Reason);
public sealed record DevCompilerDiagnostic(string Code, string Severity, string Message);
public sealed record DevCodeResult(string Classification, bool Applied, string? Code,
    string BeforeCodeSha256, string CandidateSourceSha256, string AfterCodeSha256,
    string? ModuleVersionId, int Generation, double CompileMilliseconds,
    double ApplyMilliseconds, DevCompilerDiagnostic[] Diagnostics, string NextAction);
public sealed record DevAssetResult(bool Applied, string? Code, string TxId,
    DevVisualContract Visual, long RenderEpoch, string RetirementObservationJson);
public sealed record DevTiming(string Operation, double Milliseconds, string Scope,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ActualAdvancedTicks = null);
public sealed record DevCapabilities(bool DataTransactions, bool MethodUpdate,
    bool ActualGpuFrame, bool AssetReload, bool SeparateProcessRestore, string[] Limitations,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? LightweightPreview = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? BinaryPreview = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CompactFullReply = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] bool? SharedGpuPresentation = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] bool? StagedAssetReload = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] bool? AutomaticAssetReload = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] bool? GpuConnectionReplacement = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] int? AsyncGpuFrameCapacity = null);

public sealed record DevSourceIdentity(string SourceRevision, string SourceScopeSha256,
    string GoalCompiledSourceSha256, string[] GoalSourceFiles);
public sealed record DevFrameKey(string RunId, int RunnerGeneration, int ProcessId,
    int RequestSequence, long FrameSequence, long Tick,
    string FullStateSha256, string GameStateSha256, string BuildHash,
    string ActiveCodeSha256, long CodeEpoch, long SimEpoch, long RenderEpoch,
    string VisualManifestSha256, string ColorSha256, string DepthSha256,
    string ObjectIdsSha256);
public sealed record DevFrameObject(uint ObjectId, string EntityId, string Name,
    string MeshId, string MaterialId, string SourceSymbol, string SourcePath,
    int SourceLine, string SourceSha256, string SourceSnippet, string FieldProvenanceJson);
public sealed record DevFramePass(string PassId, double CpuRecordMilliseconds,
    double? GpuMilliseconds, string? GpuUnavailableReason);
public sealed record DevFrameBundle(DevFrameKey Key, int Width, int Height,
    string CanonicalFullState, string CanonicalGameState,
    string ColorRgbaBase64, string DepthFloat32LittleEndianBase64,
    string ObjectIdsUInt32LittleEndianBase64,
    DevFrameObject[] Objects, DevFramePass[] Passes, string RendererObservationJson);

// Renderer/OS-adapter callback sees a readonly DTO snapshot; it cannot feed float values to Physics.
public sealed record DevCaptureContext(string RunId, int RunnerGeneration, int ProcessId,
    int RequestSequence, long FrameSequence, GameBuildIdentity Build,
    DevSourceIdentity Source)
{
    // Process-local reply envelope for pre-publication budget checks. Never part of saved State or wire JSON.
    [JsonIgnore] public bool ReplyCompactWire {get;init;}
    [JsonIgnore] public DevCapabilities? ReplyCapabilities {get;init;}
    [JsonIgnore] public DevDataResult[] ReplyTransactions {get;init;}=[];
    [JsonIgnore] public DevCodeResult? ReplyCodeUpdate {get;init;}
    [JsonIgnore] public DevTiming[] ReplyTimings {get;init;}=[];
}
public delegate DevFrameBundle DevFrameProvider(DevCaptureContext context, DevSnapshot snapshot);

// Preview has a distinct hash/key domain; it never claims to be a complete persisted snapshot.
public sealed record DevPreviewState(GameState Game, string GameStateSha256, string RunMode,
    long DataRevision, long CodeEpoch, long SimEpoch, long RenderEpoch, string BranchId,
    string ActiveCodeSha256, string GoalThresholdRaw, string VisualManifestSha256);
public sealed record DevPreviewKey(string RunId, int RunnerGeneration, int ProcessId,
    int RequestSequence, long PreviewFrameSequence, long Tick, string PreviewStateSha256,
    string GameStateSha256, string BuildHash, string SourceScopeSha256, string ActiveCodeSha256,
    long CodeEpoch, long SimEpoch, long RenderEpoch, string VisualManifestSha256, string ColorSha256);
public sealed record DevPreviewFrame(DevPreviewKey Key, int Width, int Height,
    string ColorRgbaBase64, DevFramePass[] Passes)
{
    // Local owned bytes, excluded from metadata JSON. The framed wire format carries them separately.
    [JsonIgnore] public byte[]? ColorRgbaBytes { get; init; }
}
public sealed record DevPreviewCaptureContext(string RunId, int RunnerGeneration, int ProcessId,
    int RequestSequence, long PreviewFrameSequence, string BuildHash, string SourceScopeSha256);
public sealed record DevPreviewReply(int SchemaVersion, int Sequence, string RunId,
    int RunnerGeneration, string Status, string? Code, int ProcessId, string BuildHash,
    string SourceRevision, string SourceScopeSha256, string BeforeGameStateSha256,
    DevPreviewState View, DevPreviewFrame? Frame, DevTiming[] Timings)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public DevProcessMemory? Memory {get;init;}
}
public sealed record DevProcessMemory(long AllocatedBytes,long ManagedBytes,int Gen0,int Gen1,int Gen2);

public static class DevelopmentPreviewWire
{
    public static ReadOnlySpan<byte> Magic=>"P6PVB001"u8;
    public const int HeaderBytes=16,MaximumMetadataBytes=65536,MaximumColorBytes=512*512*4;
}

// root Console and renderer adapter must use this exact camelCase schema, source-generated only.
public sealed record DevRequest(int SchemaVersion, int Sequence, string RunId,
    int RunnerGeneration, string Action,
    DevDataTransaction? Transaction = null, string? UndoTxId = null,
    DevMethodCandidate? MethodCandidate = null, DevAssetCandidate? AssetCandidate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TickCount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? CompactReply = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] DevGpuConnect? GpuConnect = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? GpuToken = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? GpuReleaseJson = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? GpuRetiredConnectionId = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] long? GpuFrameTicket = null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] bool? GpuWaitForCompletion = null);
public sealed record DevReply(int SchemaVersion, int Sequence, string RunId,
    int RunnerGeneration, string Status, string? Code, int ProcessId,
    GameBuildIdentity BuildIdentity, DevSourceIdentity SourceIdentity,
    DevCapabilities Capabilities, DevSnapshot Snapshot,
    string CanonicalState, string StateSha256,
    DevDataResult[] Transactions, DevCodeResult? CodeUpdate,
    DevAssetResult? AssetUpdate, DevFrameBundle? Frame, DevTiming[] Timings);
