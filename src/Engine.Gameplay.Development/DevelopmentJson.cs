using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Engine.Gameplay.Development;

public static class DevelopmentFormat
{
    public const int MaximumBytes = 4 * 1024 * 1024;
    public const string ContractId = "p6-gravity-gate-development-v1";
    public const string GoalAbi = "p6-goal-x-static-int64-int64-to-int64-v1";
    public static readonly UTF8Encoding Utf8 = new(false, true);
    public static string Canonical(DevRuntimeState state) => JsonSerializer.Serialize(state, DevelopmentJson.Default.DevRuntimeState);
    public static string PreviewCanonical(DevPreviewState view) => JsonSerializer.Serialize(view, DevelopmentJson.Default.DevPreviewState);
    public static string PreviewHash(DevPreviewState view) => GameFormat.Hash("p6-preview-state-v1\n" + PreviewCanonical(view));
    public static string SnapshotJson(DevSnapshot snapshot) => JsonSerializer.Serialize(snapshot, DevelopmentJson.Default.DevSnapshot);
    public static DevSnapshot Seal(DevRuntimeState state)
    {
        string canonical = Canonical(state); var snapshot = new DevSnapshot(1, state, GameFormat.Hash(canonical), "");
        return snapshot with { ContentSha256 = GameFormat.Hash(SnapshotJson(snapshot)) };
    }
    public static string VisualHash(DevVisualContract visual) => GameFormat.Hash(JsonSerializer.Serialize(visual with { ManifestSha256 = "" }, DevelopmentJson.Default.DevVisualContract));
    public static DevVisualContract SealVisual(DevVisualAsset[] assets)
    {
        var visual = new DevVisualContract(1, "", assets.OrderBy(x => x.Kind, StringComparer.Ordinal).ThenBy(x => x.StableId, StringComparer.Ordinal).ToArray());
        return visual with { ManifestSha256 = VisualHash(visual) };
    }
    public static T Parse<T>(byte[] bytes, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
        => Parse((ReadOnlyMemory<byte>)bytes, type);
    public static T Parse<T>(ReadOnlyMemory<byte> bytes, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        try { _ = Utf8.GetCharCount(bytes.Span); using var document = GameFormat.ParseStrict(bytes, MaximumBytes); return JsonSerializer.Deserialize(bytes.Span, type) ?? throw new GameException("DEV_JSON_NULL"); }
        catch (JsonException) { throw new GameException("DEV_JSON_SCHEMA"); }
        catch (DecoderFallbackException) { throw new GameException("DEV_JSON_UTF8"); }
    }
    public static DevSnapshot ReadSnapshot(string path) => Parse(File.ReadAllBytes(path), DevelopmentJson.Default.DevSnapshot);
    public static void WriteSnapshot(string path, DevSnapshot snapshot) => File.WriteAllText(path, SnapshotJson(snapshot) + "\n", Utf8);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(DevRequest))]
[JsonSerializable(typeof(DevGpuReply))]
[JsonSerializable(typeof(DevReply))]
[JsonSerializable(typeof(DevRuntimeState))]
[JsonSerializable(typeof(DevSnapshot))]
[JsonSerializable(typeof(DevVisualContract))]
[JsonSerializable(typeof(DevFrameBundle))]
[JsonSerializable(typeof(DevCodeResult))]
[JsonSerializable(typeof(DevAssetResult))]
[JsonSerializable(typeof(DevDataResult[]))]
[JsonSerializable(typeof(DevAssetApply))]
[JsonSerializable(typeof(InputFrame[]))]
[JsonSerializable(typeof(DevDataTransaction[]))]
[JsonSerializable(typeof(DevOperationObservation[]))]
[JsonSerializable(typeof(DevOperationIndex[]))]
[JsonSerializable(typeof(DevAdvanceObservation))]
[JsonSerializable(typeof(DevPreviewState))]
[JsonSerializable(typeof(DevPreviewReply))]
[JsonSerializable(typeof(DevPreviewFrame))]
[JsonSerializable(typeof(DevPreviewObservation))]
public partial class DevelopmentJson : JsonSerializerContext;
