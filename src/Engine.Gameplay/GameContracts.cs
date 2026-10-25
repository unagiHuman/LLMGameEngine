using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Engine.Gameplay;

public sealed class GameException : Exception
{
    public string Code { get; }
    public GameException(string code) : this(code, null) { }
    public GameException(string code, string? detail) : base(detail is null ? code : code + ": " + detail) { Code = code; }
}
public readonly record struct RawVector(
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)] long XRaw,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)] long YRaw,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)] long ZRaw);
public readonly record struct SphereBody(RawVector Position, RawVector Velocity,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)] long RadiusRaw,
    bool Grounded, string? LastContactId);
public sealed record StaticBox(string Id, RawVector Center, RawVector Half, bool Enabled);
public sealed record GameScene(int SchemaVersion, string Id, string PrefabId, string NumericContract, string PhysicsContract,
    SphereBody InitialBody, StaticBox[] Boxes, string AssetManifestSha256, string SceneSha256);
public sealed record GameSettings(int MasterGainPermille, string QualityProfile, bool Muted, int MoveKey = 39);
public sealed record GameState(int SchemaVersion, string GameId, string LogicId, string PhysicsContract, string SceneId, string SceneSha256,
    string AssetManifestSha256, string BindingSha256, string InputTapeSha256, long Tick, long InputCursor, long InputSequence,
    long UiSequence, string Phase, string ReturnPhase, SphereBody Body, bool GateOpen,
    [property: JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)] long HeldDriveRaw,
    GameSettings Settings);
public sealed record ContactObservation(string ColliderId, RawVector Normal, RawVector BeforePosition, RawVector AfterPosition,
    RawVector BeforeVelocity, RawVector AfterVelocity, string DistanceSquaredRaw, string DistanceRaw, int CorrectionSteps);
public sealed record PhysicsStep(SphereBody Body, ContactObservation[] Contacts);
public sealed record UiElement(int Id, string Kind, string Label, string Action, int Value = 0);
public sealed record UiAction(long Sequence, string Action, int Value = 0);
public sealed record GameSave(int SchemaVersion, GameState State, InputTape InputTape, bool LiveInput, InputFrame[] Pending, string StateSha256, string ContentSha256);
public sealed record SaveV1(int SchemaVersion, GameState State, InputTape InputTape, bool LiveInput, InputFrame[] Pending, string StateSha256, string ContentSha256);
public sealed record GameResult(bool Applied, string? Code, string CanonicalState, string StateSha256);
public interface IGameModule
{
    string GameId { get; }
    string LogicId { get; }
    GameScene CreateScene();
    StaticBox[] Colliders(GameScene scene, GameState state);
    bool IsGoal(in SphereBody body);
    UiElement[] DescribeUi(GameState state);
    JsonTypeInfo<GameState> StateJson { get; }
}
public sealed record GameRegistration(string Id, string Version, Func<IGameModule> Factory, JsonTypeInfo<GameState> StateJson);
public static class GameFormat
{
    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    public static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));
    public static string Canonical(GameState state) => JsonSerializer.Serialize(state, GameJson.Default.GameState);
    public static string SaveHash(GameSave save) => Hash(JsonSerializer.Serialize(save with { ContentSha256 = "" }, GameJson.Default.GameSave));
    public static bool IsHash(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    public static long Raw(string value) => long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long raw) && raw.ToString(CultureInfo.InvariantCulture) == value ? raw : throw new GameException("GAME_RAW_FORMAT");
    public static void NewDirectory(string path) { if (File.Exists(path) || Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any()) throw new GameException("OUTPUT_EXISTS"); Directory.CreateDirectory(path); }
    public static JsonDocument ParseStrict(ReadOnlyMemory<byte> bytes, int maximum = 1_048_576)
    {
        if (bytes.Length > maximum) throw new GameException("JSON_BOUNDS");
        try { var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 }); try { Unique(document.RootElement); return document; } catch { document.Dispose(); throw; } }
        catch (JsonException) { throw new GameException("JSON_INVALID"); }
    }
    private static void Unique(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object) { var names = new HashSet<string>(StringComparer.Ordinal); foreach (var property in value.EnumerateObject()) { if (!names.Add(property.Name)) throw new GameException("JSON_DUPLICATE_PROPERTY"); Unique(property.Value); } }
        else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) Unique(item);
    }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, WriteIndented = false)]
[JsonSerializable(typeof(GameState))]
[JsonSerializable(typeof(GameScene))]
[JsonSerializable(typeof(GameSave))]
[JsonSerializable(typeof(SaveV1))]
[JsonSerializable(typeof(SphereBody))]
[JsonSerializable(typeof(InputFrame[]))]
[JsonSerializable(typeof(InputTape))]
[JsonSerializable(typeof(BindingProfile))]
[JsonSerializable(typeof(RawInputPacket[]))]
[JsonSerializable(typeof(ContactObservation[]))]
[JsonSerializable(typeof(UiElement[]))]
[JsonSerializable(typeof(GamePrefab))]
[JsonSerializable(typeof(PrefabOverride[]))]
[JsonSerializable(typeof(AssetCacheManifest))]
[JsonSerializable(typeof(CacheRecipe))]
public partial class GameJson : JsonSerializerContext;
