using System.Globalization;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Course;

/// <summary>Bounded JSONC course/input parsing. No numeric JSON value enters simulation through floating point.</summary>
public static class CourseCompiler
{
    public static CourseCompilation Compile(string? source)
    {
        try { return new(RequireScene(source), []); }
        catch (CourseValidationException error) { return new(null, [new(error.Code, error.Path, error.Code)]); }
    }
    public static CourseScene RequireScene(string? source)
    {
        using var document = CourseJson.Parse(source, CourseSchema.MaximumSourceBytes);
        var fields = CourseJson.Object(document.RootElement, "", ["schemaVersion", "format", "revision", "sceneId", "numericContract", "player", "boxes"]);
        CourseJson.Version(fields, "schemaVersion", 1, ""); CourseJson.Exact(fields, "format", CourseSchema.Format, "");
        CourseJson.Exact(fields, "numericContract", Fix64.ContractId, "");
        var revision = CourseJson.Integer(fields, "revision", "");
        var sceneId = CourseJson.Id(fields, "sceneId", "");
        var playerFields = CourseJson.Object(fields["player"], "/player", ["id", "name", "position", "halfExtents"]);
        var player = new CoursePlayer(CourseJson.Id(playerFields, "id", "/player"), CourseJson.Name(playerFields, "/player"),
            CourseJson.Vector(playerFields["position"], "/player/position"), CourseJson.Vector(playerFields["halfExtents"], "/player/halfExtents"));
        ValidateHalf(player.Initial, player.Half, "/player");
        var array = fields["boxes"];
        if (array.ValueKind != JsonValueKind.Array) throw new CourseValidationException("COURSE_TYPE", "/boxes");
        if (array.GetArrayLength() is < 1 or > CourseSchema.MaximumBoxes) throw new CourseValidationException("COURSE_COUNT", "/boxes");
        var boxes = new List<CourseBox>(); var ids = new HashSet<EntityId> { sceneId, player.Id };
        if (sceneId == player.Id) throw new CourseValidationException("COURSE_ID_DUPLICATE", "/player/id");
        var index = 0;
        foreach (var item in array.EnumerateArray())
        {
            var path = "/boxes/" + (index++).ToString(CultureInfo.InvariantCulture);
            var boxFields = CourseJson.Object(item, path, ["id", "name", "kind", "center", "halfExtents", "open"]);
            var id = CourseJson.Id(boxFields, "id", path);
            if (!ids.Add(id)) throw new CourseValidationException("COURSE_ID_DUPLICATE", path + "/id");
            var kind = CourseJson.String(boxFields, "kind", path);
            if (kind is not ("support" or "bridge" or "door" or "obstacle" or "goal")) throw new CourseValidationException("COURSE_KIND", path + "/kind");
            var box = new CourseBox(id, CourseJson.Name(boxFields, path), kind,
                CourseJson.Vector(boxFields["center"], path + "/center"), CourseJson.Vector(boxFields["halfExtents"], path + "/halfExtents"),
                CourseJson.Boolean(boxFields["open"], path + "/open"));
            ValidateHalf(box.Center, box.HalfExtents, path);
            if (box.Open && kind != "door") throw new CourseValidationException("COURSE_OPEN_KIND", path + "/open");
            if (kind == "door" && box.Open)
            {
                try { ValidateHalf(box.Center with { Y = checked(box.Center.Y + 3 * Fix64.Scale) }, box.HalfExtents, path); }
                catch (OverflowException) { throw new CourseValidationException("COURSE_GEOMETRY_RANGE", path); }
            }
            if (kind == "bridge" && (box.HalfExtents.Z < Fix64.Scale / 4 || box.HalfExtents.Z > 2 * Fix64.Scale))
                throw new CourseValidationException("COURSE_BRIDGE_RANGE", path + "/halfExtents/z");
            if (kind is "door" or "obstacle")
            {
                try
                {
                    var expanded = new Vec3Raw(checked(box.HalfExtents.X + player.Half.X), checked(box.HalfExtents.Y + player.Half.Y), checked(box.HalfExtents.Z + player.Half.Z));
                    ValidateHalf(box.Center, expanded, path);
                }
                catch (OverflowException) { throw new CourseValidationException("COURSE_GEOMETRY_RANGE", path); }
            }
            boxes.Add(box);
        }
        if (boxes.Count(box => box.Kind == "bridge") != 1 || boxes.Count(box => box.Kind == "door") != 1 ||
            boxes.Count(box => box.Kind == "goal") != 1 || !boxes.Any(box => box.Kind == "support") || !boxes.Any(box => box.Kind == "obstacle"))
            throw new CourseValidationException("COURSE_ROLE_COUNT", "/boxes");
        return new CourseScene(revision, sceneId, player, boxes, CourseWriting.Hash(source!));
    }
    public static CourseInputTape CompileInput(string? source)
    {
        using var document = CourseJson.Parse(source, CourseSchema.MaximumInputBytes);
        var fields = CourseJson.Object(document.RootElement, "", ["schemaVersion", "rule", "numericContract", "tickDeltaRaw", "steps"]);
        CourseJson.Version(fields, "schemaVersion", 1, ""); CourseJson.Exact(fields, "rule", CourseSchema.Rule, "");
        CourseJson.Exact(fields, "numericContract", Fix64.ContractId, "");
        if (CourseJson.Integer(fields, "tickDeltaRaw", "") != CourseSchema.TickDeltaRaw) throw new CourseValidationException("COURSE_RULE", "/tickDeltaRaw");
        if (fields["steps"].ValueKind != JsonValueKind.Array) throw new CourseValidationException("COURSE_TYPE", "/steps");
        if (fields["steps"].GetArrayLength() is < 1 or > CourseSchema.MaximumTicks) throw new CourseValidationException("COURSE_COUNT", "/steps");
        var steps = new List<CourseInput>(); var index = 0;
        foreach (var item in fields["steps"].EnumerateArray())
        {
            var path = "/steps/" + (index++).ToString(CultureInfo.InvariantCulture);
            var input = CourseJson.Object(item, path, ["deltaX", "deltaZ"]);
            var x = CourseJson.Decimal(input, "deltaX", path); var z = CourseJson.Decimal(input, "deltaZ", path);
            if (x < -CourseSchema.MaximumDeltaRaw || x > CourseSchema.MaximumDeltaRaw || z < -CourseSchema.MaximumDeltaRaw || z > CourseSchema.MaximumDeltaRaw)
                throw new CourseValidationException("COURSE_INPUT_RANGE", path);
            steps.Add(new(x, z));
        }
        return new(steps, CourseWriting.Hash(source!));
    }
    private static void ValidateHalf(Vec3Raw center, Vec3Raw half, string path)
    {
        if (half.X <= 0 || half.Y <= 0 || half.Z <= 0) throw new CourseValidationException("COURSE_HALF_RANGE", path + "/halfExtents");
        try
        {
            _ = checked(center.X - half.X); _ = checked(center.X + half.X);
            _ = checked(center.Y - half.Y); _ = checked(center.Y + half.Y);
            _ = checked(center.Z - half.Z); _ = checked(center.Z + half.Z);
        }
        catch (OverflowException) { throw new CourseValidationException("COURSE_GEOMETRY_RANGE", path); }
    }
}

internal static class CourseJson
{
    internal static JsonDocument Parse(string? source, int maximumBytes)
    {
        if (source is null) throw new CourseValidationException("COURSE_INPUT_NULL");
        if (!ValidUnicode(source)) throw new CourseValidationException("COURSE_UNICODE");
        if (Encoding.UTF8.GetByteCount(source) > maximumBytes) throw new CourseValidationException("COURSE_SIZE");
        var text = source.StartsWith('\uFEFF') ? source[1..] : source;
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), new JsonReaderOptions
            { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 16 });
            while (reader.Read())
                if (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName)
                    try { _ = reader.GetString(); }
                    catch (InvalidOperationException) { throw new CourseValidationException("COURSE_UNICODE"); }
            return JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 16 });
        }
        catch (JsonException) { throw new CourseValidationException("COURSE_JSON"); }
    }
    internal static Dictionary<string, JsonElement> Object(JsonElement element, string path, string[] allowed, string[]? required = null)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new CourseValidationException("COURSE_TYPE", path);
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            var pointer = path + "/" + Escape(property.Name);
            if (!fields.TryAdd(property.Name, property.Value)) throw new CourseValidationException("COURSE_DUPLICATE", pointer);
            if (!allowed.Contains(property.Name, StringComparer.Ordinal)) throw new CourseValidationException("COURSE_UNKNOWN", pointer);
        }
        foreach (var field in required ?? allowed)
            if (!fields.ContainsKey(field)) throw new CourseValidationException("COURSE_REQUIRED", path + "/" + Escape(field));
        return fields;
    }
    internal static string String(Dictionary<string, JsonElement> fields, string field, string path)
    {
        if (fields[field].ValueKind != JsonValueKind.String) throw new CourseValidationException("COURSE_TYPE", path + "/" + field);
        return fields[field].GetString()!;
    }
    internal static string Name(Dictionary<string, JsonElement> fields, string path)
    {
        var name = String(fields, "name", path);
        if (name.Length is 0 or > 128 || name.Any(char.IsControl)) throw new CourseValidationException("COURSE_NAME", path + "/name");
        return name;
    }
    internal static EntityId Id(Dictionary<string, JsonElement> fields, string field, string path) =>
        EntityId.TryParse(String(fields, field, path), out var id) ? id : throw new CourseValidationException("COURSE_ID", path + "/" + field);
    internal static long Integer(Dictionary<string, JsonElement> fields, string field, string path)
    {
        var text = String(fields, field, path);
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 0 || number.ToString(CultureInfo.InvariantCulture) != text)
            throw new CourseValidationException("COURSE_INTEGER", path + "/" + field);
        return number;
    }
    internal static void Version(Dictionary<string, JsonElement> fields, string field, int expected, string path)
    {
        var value = fields[field];
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var actual) || actual != expected)
            throw new CourseValidationException("COURSE_VERSION", path + "/" + field);
    }
    internal static void Exact(Dictionary<string, JsonElement> fields, string field, string expected, string path)
    {
        if (String(fields, field, path) != expected) throw new CourseValidationException("COURSE_CONTRACT", path + "/" + field);
    }
    internal static bool Boolean(JsonElement value, string path) => value.ValueKind switch
    { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw new CourseValidationException("COURSE_TYPE", path) };
    internal static long Decimal(Dictionary<string, JsonElement> fields, string field, string path)
    {
        var text = String(fields, field, path);
        try { return Fix64.Parse(text).Raw; }
        catch (Exception error) when (error is FormatException or OverflowException) { throw new CourseValidationException("COURSE_DECIMAL", path + "/" + field); }
    }
    internal static Vec3Raw Vector(JsonElement value, string path)
    {
        var fields = Object(value, path, ["x", "y", "z"]);
        return new(Decimal(fields, "x", path), Decimal(fields, "y", path), Decimal(fields, "z", path));
    }
    internal static bool ValidUnicode(string text)
    {
        for (var index = 0; index < text.Length; index++)
            if (char.IsHighSurrogate(text[index]))
            { if (index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1])) return false; index++; }
            else if (char.IsLowSurrogate(text[index])) return false;
        return true;
    }
    private static string Escape(string text) => text.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
}
