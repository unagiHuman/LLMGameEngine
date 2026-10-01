using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Reload;

public sealed class ReloadException(string code) : Exception(code) { public string Code { get; } = code; }
public sealed record ReloadField(int FieldId, string Name, string ValueType, string DefaultRaw);
public sealed record ReloadDescriptor(int SchemaVersion, string NumericContract, string EntityId, string ComponentId, ReloadField[] Fields);
public sealed record ReloadValue(int FieldId, string Raw);
public sealed record DataChange(int FieldId, string NewRaw);
public sealed record DataTransaction(string TxId, long ExpectedRevision, string Reason, DataChange[] Changes, string? UndoOf = null);
public sealed record AppliedChange(int FieldId, string OldRaw, string NewRaw);
public sealed record TransactionResult(string TxId, bool Applied, string? Code, string Reason, long AppliedTick, long BeforeRevision, long AfterRevision, AppliedChange[] Changes, string? UndoOf, DataChange[]? RequestedChanges = null);
public sealed record ReplayBranch(string Id, string? ParentId, long ChangeTick, string CodeHash, string Reason);
public sealed record ReloadState(int SchemaVersion, string ContractId, ReloadDescriptor Descriptor, ReloadValue[] Values, long Tick, long InputCursor, long Revision,
    long CodeEpoch, long SimEpoch, string CodeHash, string InputSha256, string BranchId, ReplayBranch[] Branches);
public sealed record ReloadSnapshot(int SchemaVersion, string ContractId, ReloadState State, DataTransaction[] Pending, TransactionResult[] Journal, string StateSha256, string ContentSha256);
public sealed record TickResult(bool Applied, string? Code, TransactionResult[] Transactions, string CanonicalState, string StateSha256, long Tick);
public sealed record MigrationResult(bool Applied, string? Code, int OldSchemaVersion, int NewSchemaVersion, ReloadValue[] RemovedFields, bool Reset, string CanonicalState, string StateSha256);
public sealed record ReloadCycleState(int Cycle, string CanonicalState, string StateSha256);
public sealed record ReloadCheck(string Name, bool Passed, string Detail);
public sealed record ReloadBuildFile(string Path, string Sha256, long Bytes);
public sealed record ReloadTiming(string Operation, double[] Milliseconds, double P50, double P95, double Maximum, double GoalP95, bool GoalMet, string Scope);

public static class ReloadFormat
{
    public const string ContractId = "w21-w28-limited-gameplay-host-v1";
    public const string NumericContract = "q32.32-nearest-even-checked-v1";
    public const long Scale = 4_294_967_296L;
    public static readonly UTF8Encoding Utf8 = new(false, true);
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static string Hash(string text) => Hash(Utf8.GetBytes(text));
    public static bool ValidHash(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    public static long Raw(string? text)
    {
        if (text is null || !long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long raw) ||
            raw.ToString(CultureInfo.InvariantCulture) != text) throw new ReloadException("RELOAD_RAW");
        return raw;
    }
    public static string Raw(long value) => value.ToString(CultureInfo.InvariantCulture);
    public static bool Uuid(string? text) => Guid.TryParseExact(text, "D", out Guid value) && value != Guid.Empty && value.ToString("D") == text;
    public static long Multiply(long left, long right)
    {
        // Delegate arithmetic to the W2 implementation and its existing frozen numeric vectors.
        return (Engine.Core.Numerics.Prototypes.Fix64.FromRaw(left) * Engine.Core.Numerics.Prototypes.Fix64.FromRaw(right)).Raw;
    }
    public static string Canonical(ReloadState state) => JsonSerializer.Serialize(state, ReloadJsonContext.Default.ReloadState);
    public static string SnapshotJson(ReloadSnapshot snapshot) => JsonSerializer.Serialize(snapshot, ReloadJsonContext.Default.ReloadSnapshot);
    public static string SnapshotHash(ReloadSnapshot snapshot) => Hash(SnapshotJson(snapshot with { ContentSha256 = "" }));
    public static void NewOutput(string path)
    {
        if (Directory.Exists(path) || File.Exists(path)) throw new ReloadException("RELOAD_OUTPUT_EXISTS");
        Directory.CreateDirectory(path);
    }
    public static ReloadSnapshot ReadSnapshot(string path)
    {
        byte[] bytes = File.ReadAllBytes(path); ValidateJson(bytes);
        return JsonSerializer.Deserialize(bytes, ReloadJsonContext.Default.ReloadSnapshot) ?? throw new ReloadException("SNAPSHOT_JSON");
    }
    public static JsonDocument Parse(byte[] bytes)
    {
        ValidateJson(bytes); return JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
    }
    public static void ValidateJson(byte[] bytes)
    {
        if (bytes.Length > 4 * 1024 * 1024) throw new ReloadException("RELOAD_JSON_SIZE");
        try
        {
            _ = Utf8.GetString(bytes);
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
            Walk(document.RootElement);
        }
        catch (JsonException) { throw new ReloadException("RELOAD_JSON"); }
        catch (DecoderFallbackException) { throw new ReloadException("RELOAD_UTF8"); }
    }
    private static void Walk(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new ReloadException("RELOAD_DUPLICATE_JSON");
                _ = Utf8.GetByteCount(property.Name); Walk(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array) foreach (var child in value.EnumerateArray()) Walk(child);
        else if (value.ValueKind == JsonValueKind.String) _ = Utf8.GetByteCount(value.GetString()!);
    }
    public static ReloadTiming Timing(string operation, List<double> samples, double goal, string scope)
    {
        double[] sorted = samples.Order().ToArray();
        double Percentile(double p) => sorted.Length == 0 ? 0 : sorted[Math.Max(0, (int)Math.Ceiling(sorted.Length * p) - 1)];
        return new(operation, samples.ToArray(), Percentile(.5), Percentile(.95), Percentile(1), goal, Percentile(.95) <= goal, scope);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ReloadState))]
[JsonSerializable(typeof(ReloadSnapshot))]
[JsonSerializable(typeof(DataTransaction))]
[JsonSerializable(typeof(ReloadCycleState[]))]
[JsonSerializable(typeof(ReloadCheck[]))]
[JsonSerializable(typeof(ReloadTiming[]))]
public partial class ReloadJsonContext : JsonSerializerContext;
