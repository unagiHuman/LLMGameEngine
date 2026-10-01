using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Course;

/// <summary>W11 Q32.32 raw coordinates; presentation conversion belongs to the renderer.</summary>
public readonly record struct Vec3Raw(long X, long Y, long Z);
public sealed record CoursePlayer(EntityId Id, string Name, Vec3Raw Initial, Vec3Raw Half);
public sealed record CourseBox(EntityId Id, string Name, string Kind, Vec3Raw Center, Vec3Raw HalfExtents, bool Open);

/// <summary>Separate W11 course format. These handwritten contracts are not W9-generated components.</summary>
public static class CourseSchema
{
    public const string Format = "course-3d-v1";
    public const string Rule = "kinematic-course-v1";
    public const long TickDeltaRaw = 71582788;
    public const int MaximumSourceBytes = 65536;
    public const int MaximumInputBytes = 65536;
    public const int MaximumPatchBytes = 16384;
    public const int MaximumTicks = 600;
    public const int MaximumBoxes = 32;
    public const long MaximumDeltaRaw = Fix64.Scale / 4;
    public const string BridgeIdText = "10000000-0000-4000-8000-000000000014";
    public const string DoorIdText = "10000000-0000-4000-8000-000000000015";
}

public sealed class CourseScene
{
    internal CourseScene(long revision, EntityId sceneId, CoursePlayer player, IEnumerable<CourseBox> boxes, string sourceSha256)
    {
        Revision = revision; SceneId = sceneId; Player = player;
        Boxes = Array.AsReadOnly(boxes.OrderBy(box => box.Id).ToArray());
        SourceSha256 = sourceSha256;
        CanonicalJson = CourseWriting.Scene(this, raw: true);
        Sha256 = CourseWriting.Hash(CanonicalJson);
    }
    public int SchemaVersion => 1;
    public string Format => CourseSchema.Format;
    public string NumericContract => Fix64.ContractId;
    public long Revision { get; }
    public EntityId SceneId { get; }
    public CoursePlayer Player { get; }
    public ReadOnlyCollection<CourseBox> Boxes { get; }
    public string CanonicalJson { get; }
    public string Sha256 { get; }
    public string SourceSha256 { get; }
}

public readonly record struct CourseInput(long DeltaX, long DeltaZ);
public sealed class CourseInputTape
{
    internal CourseInputTape(IEnumerable<CourseInput> steps, string sha256)
    {
        Steps = Array.AsReadOnly(steps.ToArray()); Sha256 = sha256;
        RuleInputSha256 = CourseWriting.Hash(CourseSchema.Rule + "\n" + CourseSchema.TickDeltaRaw.ToString(CultureInfo.InvariantCulture) + "\n" + sha256 + "\n");
    }
    public ReadOnlyCollection<CourseInput> Steps { get; }
    public string Sha256 { get; }
    public string RuleInputSha256 { get; }
    public string Rule => CourseSchema.Rule;
    public long TickDeltaRaw => CourseSchema.TickDeltaRaw;
}

/// <summary>Session-owned immutable snapshot. Public callers cannot construct or rewrite its canonical metadata.</summary>
public sealed class CourseState
{
    internal CourseState(int tick, Vec3Raw player, string status, string? failureCode, string? failureEntityId,
        int? failureTick, string canonicalJson, string sha256)
    { Tick = tick; Player = player; Status = status; FailureCode = failureCode; FailureEntityId = failureEntityId; FailureTick = failureTick; CanonicalJson = canonicalJson; Sha256 = sha256; }
    public int Tick { get; }
    public Vec3Raw Player { get; }
    public string Status { get; }
    public string? FailureCode { get; }
    public string? FailureEntityId { get; }
    public int? FailureTick { get; }
    public string CanonicalJson { get; }
    public string Sha256 { get; }
}
public sealed record CourseStateView(string Tick, string CanonicalJson, string Sha256);
public sealed class CourseCompilation
{
    internal CourseCompilation(CourseScene? scene, IEnumerable<AuthoringDiagnostic> diagnostics)
    { Scene = scene; Diagnostics = Array.AsReadOnly(diagnostics.OrderBy(item => item.Path, StringComparer.Ordinal).ThenBy(item => item.Code, StringComparer.Ordinal).ToArray()); }
    public CourseScene? Scene { get; }
    public ReadOnlyCollection<AuthoringDiagnostic> Diagnostics { get; }
    public bool Success => Scene is not null && Diagnostics.Count == 0;
    public string? CanonicalJson => Scene?.CanonicalJson;
    public string? CanonicalSha256 => Scene?.Sha256;
}
public sealed class CourseValidationException(string code, string path = "") : Exception(code + ":" + path)
{
    public string Code { get; } = code;
    public string Path { get; } = path;
}

internal static class CourseWriting
{
    internal static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    internal static readonly UTF8Encoding StrictUtf8 = new(false, true);
    internal static string Hash(string text) => Hash(StrictUtf8.GetBytes(text));
    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static string Json(Action<Utf8JsonWriter> write)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output)) write(writer);
        return Encoding.UTF8.GetString(output.ToArray());
    }
    internal static string Scene(CourseScene scene, bool raw) => Json(writer =>
    {
        writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("format", CourseSchema.Format);
        writer.WriteString("revision", scene.Revision.ToString(Invariant)); writer.WriteString("sceneId", scene.SceneId.ToString());
        writer.WriteString("numericContract", Fix64.ContractId);
        writer.WriteStartObject("player"); writer.WriteString("id", scene.Player.Id.ToString()); writer.WriteString("name", scene.Player.Name);
        Vector(writer, raw ? "positionRaw" : "position", scene.Player.Initial, raw);
        Vector(writer, raw ? "halfExtentsRaw" : "halfExtents", scene.Player.Half, raw); writer.WriteEndObject();
        writer.WriteStartArray("boxes");
        foreach (var box in scene.Boxes)
        {
            writer.WriteStartObject(); writer.WriteString("id", box.Id.ToString()); writer.WriteString("name", box.Name); writer.WriteString("kind", box.Kind);
            Vector(writer, raw ? "centerRaw" : "center", box.Center, raw); Vector(writer, raw ? "halfExtentsRaw" : "halfExtents", box.HalfExtents, raw);
            writer.WriteBoolean("open", box.Open); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject();
    });
    internal static void Vector(Utf8JsonWriter writer, string name, Vec3Raw vector, bool raw = true)
    {
        writer.WriteStartObject(name);
        writer.WriteString("x", Number(vector.X)); writer.WriteString("y", Number(vector.Y)); writer.WriteString("z", Number(vector.Z));
        writer.WriteEndObject();
        string Number(long value) => raw ? value.ToString(Invariant) : Fix64.FromRaw(value).ToString();
    }
    internal static string Source(CourseScene scene) => Scene(scene, raw: false) + "\n";
}
