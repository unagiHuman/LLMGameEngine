using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Repository;

/// <summary>W13–W16 bounded, rebuildable repository index. It is never an authoring database.</summary>
public static class RepositoryLimits
{
    public const string Contract = "repository-index-v1";
    public const int MaximumFiles = 4096;
    public const int MaximumFileBytes = 1048576;
    public const int MaximumSourceBytes = 67108864;
    public const int MaximumIndexBytes = 67108864;
    public const int MaximumSymbols = 200000;
    public const int MaximumRelations = 500000;
    public const int MaximumQueryCharacters = 512;
    public const int MaximumMatches = 50000;
    public const int MaximumPageSize = 128;
    public const int MaximumReplyBytes = 1048576;
    public static readonly string[] ExcludedNames = [".git", ".cache", ".tools", "artifacts", "bin", "obj", ".agents", ".codex", ".vscode"];
}

public sealed class RepositoryException(string code, string path = "") : Exception(code + ":" + path)
{
    public string Code { get; } = code;
    public string Path { get; } = path;
}

public sealed class RepositoryProfile
{
    public int SchemaVersion { get; set; }
    public string[] Roots { get; set; } = [];
    public string[] Extensions { get; set; } = [];
    public string[] RootFiles { get; set; } = [];
    public RepositoryProject[] Projects { get; set; } = [];
    public string[] SourceMaps { get; set; } = [];
    public string[] SceneRoots { get; set; } = [];
    public string[] ScenarioManifests { get; set; } = [];
    public RepositoryDomainBinding[] DomainBindings { get; set; } = [];
}
public sealed class RepositoryProject
{
    public string Id { get; set; } = "";
    public string AssemblyName { get; set; } = "";
    public string[] SourceDirectories { get; set; } = [];
    public string[] SourceFiles { get; set; } = [];
    public string[] ProjectReferences { get; set; } = [];
    public string[] ImplicitUsings { get; set; } = [];
    public string[] Defines { get; set; } = [];
    public bool AllowUnsafe { get; set; }
}
/// <summary>Explicit typed domain declaration; semantic symbol must resolve uniquely. No text-guessed edge.</summary>
public sealed record RepositoryDomainBinding(string Kind, string DomainId, string ProjectId, string QualifiedSymbol);
/// <summary>Start/Length and columns use UTF-16 code units. Lines/columns are one based; end is exclusive.</summary>
public sealed record RepositoryLocation(string File, string FileHash, int Start, int Length,
    int StartLine, int StartColumn, int EndLine, int EndColumn);
public sealed record RepositoryFile(string Path, string Sha256, int ByteLength, string Text, string Classification);
public sealed record RepositoryTrigram(string Key, int[] Files);
public sealed record RepositoryReferenceFile(string Name, string Sha256);
public sealed record RepositoryCompilerDiagnostic(string ProjectId, string Code, string Severity,
    string Message, RepositoryLocation? Location);
public sealed record RepositoryCoverage(string ProjectId, string AssemblyName, string Status,
    string LanguageVersion, string[] CompileFiles, string[] ImplicitUsings, string[] Defines,
    string[] ProjectReferences, RepositoryReferenceFile[] References, int UnresolvedCount);
public sealed record RepositorySymbol(string Id, string ProjectId, string AssemblyName, string Name,
    string QualifiedName, string Signature, string Kind, RepositoryLocation Location);
public sealed record RepositoryRelation(string Kind, string From, string To, RepositoryLocation Location,
    string Resolution);
public sealed record RepositoryUnresolved(string Kind, string Id, string Reason, RepositoryLocation? Location);
public sealed record RepositoryGraphNode(string Id, string Kind, string Name, RepositoryLocation? Location);
public sealed record RepositoryGraphEdge(string From, string To, string Kind, string Provenance,
    RepositoryLocation? Location);

public sealed class RepositoryIndex
{
    public int SchemaVersion { get; set; } = 1;
    public string ContractId { get; set; } = RepositoryLimits.Contract;
    public string? SourceRevision { get; set; }
    public string? SourceRevisionReason { get; set; }
    public string RevisionOrigin { get; set; } = "build-host supplied revision; file hashes are authoritative";
    public string? CallerDeclaredRevision { get; set; }
    public string WorktreeStatus { get; set; } = "not compared to Git blobs";
    public RepositoryReferenceFile[] CommittedFileHashes { get; set; } = [];
    public string IndexRevision { get; set; } = "";
    public string ScopeHash { get; set; } = "";
    public string ProfilePath { get; set; } = "";
    public string ProfileHash { get; set; } = "";
    public RepositoryProfile Profile { get; set; } = new();
    public string SdkVersion { get; set; } = "10.0.403";
    public string RoslynVersion { get; set; } = "5.9.0.0";
    public RepositoryFile[] Files { get; set; } = [];
    public RepositoryTrigram[] Trigrams { get; set; } = [];
    public RepositoryCoverage[] Coverage { get; set; } = [];
    public RepositoryCompilerDiagnostic[] CompilerDiagnostics { get; set; } = [];
    public RepositorySymbol[] Symbols { get; set; } = [];
    public RepositoryRelation[] Relations { get; set; } = [];
    public RepositoryGraphNode[] Nodes { get; set; } = [];
    public RepositoryGraphEdge[] Edges { get; set; } = [];
    public RepositoryUnresolved[] Unresolved { get; set; } = [];
}
public sealed record RepositoryHit(string Kind, string Id, string Text, RepositoryLocation? Location,
    string? RelatedId = null);
public sealed record RepositoryOmission(string Id, string Reason);
public sealed class RepositoryReply
{
    public int SchemaVersion { get; set; } = 1;
    public string Event { get; set; } = "engine.repository.query";
    public string Status { get; set; } = "passed";
    public string? SourceRevision { get; set; }
    public string? SourceRevisionReason { get; set; }
    public string RevisionOrigin { get; set; } = "";
    public string WorktreeStatus { get; set; } = "";
    public string IndexRevision { get; set; } = "";
    public string ScopeHash { get; set; } = "";
    public string Operation { get; set; } = "";
    public string Query { get; set; } = "";
    public RepositoryHit[] Results { get; set; } = [];
    public int TotalResults { get; set; }
    public string? Cursor { get; set; }
    public RepositoryOmission[] Omitted { get; set; } = [];
    public RepositoryUnresolved[] Unresolved { get; set; } = [];
    public string Coverage { get; set; } = "partial; see index coverage and unresolved entries";
    public string BudgetPolicy { get; set; } = "UTF-8 response bytes; 1 byte = 1 conservative budget unit, not actual model tokens";
    public int? MaximumBytes { get; set; }
    public int? MaximumTokens { get; set; }
}
public sealed record RepositoryCursor(int Version, string IndexRevision, string QueryHash, int Offset, string Checksum);
public sealed record RepositoryCheck(string Id, bool Passed, string Actual, string Expected);
public sealed class RepositoryTestReport
{
    public int SchemaVersion { get; set; } = 1;
    public string Event { get; set; } = "engine.repository.test";
    public string SuiteVersion { get; set; } = "w13-w16-repository-v1";
    public string Status { get; set; } = "failed";
    public int PassedCases { get; set; }
    public int FailedCases { get; set; }
    public string RawPayload { get; set; } = "";
    public string RawFingerprint { get; set; } = "";
    public string FixtureSha256 { get; set; } = "";
    public string IndexRevision { get; set; } = "";
    public string ScopeHash { get; set; } = "";
    public RepositoryCheck[] Checks { get; set; } = [];
    public string[] Limitations { get; set; } = ["Roslyn cooking is CoreCLR-only and uses explicit project compile sets, not a general MSBuild loader.",
        "Static call targets do not prove dynamic dispatch or runtime causality.", "Prefab and unimplemented domain relationships are unresolved.",
        "Token budget is a conservative UTF-8 byte bound, not measured LLM consumption.", "ARM64/mobile remain unverified."];
}
public sealed class RepositoryFixture
{
    public int SchemaVersion { get; set; }
    public string SuiteVersion { get; set; } = "";
    public string Workspace { get; set; } = "";
    public string Profile { get; set; } = "";
    public string[] ExpectedSymbolIds { get; set; } = [];
    public string[] ExpectedCallPairs { get; set; } = [];
    public string[] ExpectedHierarchyPairs { get; set; } = [];
    public string[] RequiredSourceFiles { get; set; } = [];
}
public sealed record RepositoryCookReport(string Event, string Status, string? IndexRevision,
    string? ScopeHash, int Files, int Symbols, int Relations, int Unresolved, string? Error, string? Path);
public sealed record RepositoryBenchmarkReport(string Event, string Status, string PerformanceStatus,
    string IndexRevision, string ScopeHash, string Query, int Warmup, int Iterations, int SourceFiles,
    int SourceLines, long SourceBytes, double P50Milliseconds, double P95Milliseconds,
    double[] SamplesMilliseconds, string PacketSha256, string TimingClassification);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(RepositoryProfile))]
[JsonSerializable(typeof(RepositoryIndex))]
[JsonSerializable(typeof(RepositoryReply))]
[JsonSerializable(typeof(RepositoryCursor))]
[JsonSerializable(typeof(RepositoryFixture))]
[JsonSerializable(typeof(RepositoryTestReport))]
[JsonSerializable(typeof(RepositoryCookReport))]
[JsonSerializable(typeof(RepositoryBenchmarkReport))]
public partial class RepositoryJsonContext : JsonSerializerContext;
