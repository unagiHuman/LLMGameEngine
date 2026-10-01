using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Authoring;

public sealed class SceneCompilation
{
    internal SceneCompilation(SceneIr? scene, IEnumerable<AuthoringDiagnostic> diagnostics,
        string? canonicalJson, string? canonicalSha256)
    {
        Scene = scene;
        Diagnostics = Array.AsReadOnly(diagnostics.OrderBy(item => item.Path, StringComparer.Ordinal)
            .ThenBy(item => item.Code, StringComparer.Ordinal).ToArray());
        CanonicalJson = canonicalJson;
        CanonicalSha256 = canonicalSha256;
    }
    public bool Success => Scene is not null && Diagnostics.Count == 0;
    public SceneIr? Scene { get; }
    public ReadOnlyCollection<AuthoringDiagnostic> Diagnostics { get; }
    public string? CanonicalJson { get; }
    public string? CanonicalSha256 { get; }
}

/// <summary>Bounded JSONC → validation → readonly typed IR. No IO, GPU, reflection, or float conversion.</summary>
public static class SceneCompiler
{
    private static readonly string[] RootFields = ["schemaVersion", "revision", "sceneId", "numericContract", "entities"];
    private static readonly string[] EntityFields = ["id", "name", "position", "velocity", "radius", "reference"];
    private static readonly string[] RequiredEntityFields = ["id", "name", "position", "velocity", "radius"];
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static SceneCompilation Compile(string? jsonc)
    {
        var errors = new List<AuthoringDiagnostic>();
        if (jsonc is null)
        {
            Error(errors, "INPUT_NULL", string.Empty, "Scene input is required.");
            return Failure(errors);
        }
        if (Encoding.UTF8.GetByteCount(jsonc) > SceneSchema.MaximumInputBytes)
        {
            Error(errors, "INPUT_SIZE_LIMIT", string.Empty, "Scene input exceeds the UTF-8 byte limit.");
            return Failure(errors);
        }
        if (!ValidateUnicodeTokens(jsonc, errors))
        {
            return Failure(errors);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(jsonc, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 16
            });
        }
        catch (JsonException)
        {
            Error(errors, "INPUT_JSON_SYNTAX", string.Empty, "Scene input is invalid JSONC or exceeds the depth limit.");
            return Failure(errors);
        }

        using (document)
        {
            var root = Object(document.RootElement, string.Empty, RootFields, RootFields, errors);
            if (root is null)
            {
                return Failure(errors);
            }

            var schemaVersion = 0;
            if (root.TryGetValue("schemaVersion", out var version))
            {
                if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out schemaVersion))
                {
                    Error(errors, "SCHEMA_TYPE", "/schemaVersion", "schemaVersion requires an integer.");
                }
                else if (schemaVersion != SceneSchema.Version)
                {
                    Error(errors, "SCHEMA_VERSION_UNSUPPORTED", "/schemaVersion", "Only scene schema v1 is supported; migration is not implicit.");
                }
            }

            var revision = Revision(root, errors);
            var sceneId = Id(root, "sceneId", string.Empty, errors);
            var numericContract = String(root, "numericContract", string.Empty, errors);
            if (numericContract is not null && (numericContract != SceneSchema.NumericContract ||
                numericContract != Fix64.ContractId))
            {
                Error(errors, "NUMERIC_CONTRACT_UNSUPPORTED", "/numericContract", "Scene numeric contract is unsupported.");
            }

            var entities = new List<AuthoringEntityIr>();
            var ids = new HashSet<EntityId>();
            var references = new List<(EntityId Target, string Path)>();
            if (root.TryGetValue("entities", out var array))
            {
                if (array.ValueKind != JsonValueKind.Array)
                {
                    Error(errors, "SCHEMA_TYPE", "/entities", "entities requires an array.");
                }
                else if (array.GetArrayLength() > SceneSchema.MaximumEntities)
                {
                    Error(errors, "SCHEMA_ENTITY_LIMIT", "/entities", "Scene entity count exceeds the limit.");
                }
                else
                {
                    var index = 0;
                    foreach (var element in array.EnumerateArray())
                    {
                        var path = "/entities/" + index.ToString(Invariant);
                        index++;
                        var fields = Object(element, path, EntityFields, RequiredEntityFields, errors);
                        if (fields is null)
                        {
                            continue;
                        }
                        var id = Id(fields, "id", path, errors);
                        if (id.HasValue && !ids.Add(id.Value))
                        {
                            Error(errors, "ENTITY_ID_DUPLICATE", path + "/id", "Entity identity must be unique in the scene.");
                        }
                        var name = String(fields, "name", path, errors);
                        if (name is not null && (name.Length is 0 or > SceneSchema.MaximumNameLength || name.Any(char.IsControl)))
                        {
                            Error(errors, "NAME_FORMAT", path + "/name", "Entity name requires 1 to 128 characters without control characters.");
                        }
                        var position = Numeric(fields, "position", path, errors);
                        var velocity = Numeric(fields, "velocity", path, errors);
                        var radius = Numeric(fields, "radius", path, errors);
                        if (radius.HasValue && radius.Value <= 0)
                        {
                            Error(errors, "NUMERIC_RADIUS_RANGE", path + "/radius", "Represented sphere radius must be positive.");
                        }
                        EntityId? reference = null;
                        if (fields.TryGetValue("reference", out var referenceElement) &&
                            referenceElement.ValueKind != JsonValueKind.Null)
                        {
                            reference = Id(fields, "reference", path, errors);
                            if (reference.HasValue)
                            {
                                references.Add((reference.Value, path + "/reference"));
                            }
                        }
                        if (id.HasValue && name is not null && position.HasValue && velocity.HasValue && radius.HasValue)
                        {
                            entities.Add(new AuthoringEntityIr(id.Value, name, position.Value, velocity.Value, radius.Value, reference));
                        }
                    }
                }
            }
            foreach (var reference in references)
            {
                if (!ids.Contains(reference.Target))
                {
                    Error(errors, "REFERENCE_UNRESOLVED", reference.Path, "Entity reference does not resolve in this scene.");
                }
            }
            if (errors.Count > 0 || !sceneId.HasValue || numericContract is null || !revision.HasValue)
            {
                return Failure(errors);
            }

            var scene = new SceneIr(schemaVersion, revision.Value, sceneId.Value.ToString(), numericContract, entities);
            var canonical = Canonicalize(scene);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
            return new SceneCompilation(scene, errors, canonical, hash);
        }
    }

    private static bool ValidateUnicodeTokens(string jsonc, List<AuthoringDiagnostic> errors)
    {
        // UTF-8 replacement fallback would otherwise silently alter an unpaired literal
        // UTF-16 surrogate before parsing. Escaped surrogates are checked by token decoding.
        for (var index = 0; index < jsonc.Length; index++)
        {
            var value = jsonc[index];
            if (char.IsHighSurrogate(value))
            {
                if (index + 1 >= jsonc.Length || !char.IsLowSurrogate(jsonc[index + 1]))
                {
                    Error(errors, "INPUT_UNICODE", string.Empty, "Scene input contains an invalid Unicode scalar sequence.");
                    return false;
                }
                index++;
            }
            else if (char.IsLowSurrogate(value))
            {
                Error(errors, "INPUT_UNICODE", string.Empty, "Scene input contains an invalid Unicode scalar sequence.");
                return false;
            }
        }
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(jsonc), new JsonReaderOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 16
            });
            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName)
                {
                    try
                    {
                        _ = reader.GetString();
                    }
                    catch (InvalidOperationException)
                    {
                        // This catch covers the string decoder only, never compiler execution.
                        Error(errors, "INPUT_UNICODE", string.Empty, "Scene input contains an invalid Unicode scalar sequence.");
                        return false;
                    }
                }
            }
        }
        catch (JsonException)
        {
            Error(errors, "INPUT_JSON_SYNTAX", string.Empty, "Scene input is invalid JSONC or exceeds the depth limit.");
            return false;
        }
        return true;
    }

    private static Dictionary<string, JsonElement>? Object(JsonElement element, string path,
        string[] allowed, string[] required, List<AuthoringDiagnostic> errors)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            Error(errors, "SCHEMA_TYPE", path, "This value requires an object.");
            return null;
        }
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            var propertyPath = path + "/" + EscapePointer(property.Name);
            if (!fields.TryAdd(property.Name, property.Value))
            {
                Error(errors, "SCHEMA_DUPLICATE_PROPERTY", propertyPath, "Duplicate JSON properties are forbidden.");
            }
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
            {
                Error(errors, "SCHEMA_UNKNOWN_FIELD", propertyPath, "This schema does not define the field.");
            }
        }
        foreach (var field in required)
        {
            if (!fields.ContainsKey(field))
            {
                Error(errors, "SCHEMA_REQUIRED", path + "/" + field, "A required field is missing.");
            }
        }
        return fields;
    }

    private static string? String(Dictionary<string, JsonElement> fields, string field, string path,
        List<AuthoringDiagnostic> errors, string typeCode = "SCHEMA_TYPE")
    {
        if (!fields.TryGetValue(field, out var value))
        {
            return null;
        }
        if (value.ValueKind != JsonValueKind.String)
        {
            Error(errors, typeCode, path + "/" + field, "This field requires a JSON string.");
            return null;
        }
        return value.GetString();
    }

    private static EntityId? Id(Dictionary<string, JsonElement> fields, string field, string path,
        List<AuthoringDiagnostic> errors)
    {
        var text = String(fields, field, path, errors);
        if (text is null)
        {
            return null;
        }
        if (!EntityId.TryParse(text, out var id))
        {
            Error(errors, "ID_FORMAT", path + "/" + field, "Identity requires a nonempty lowercase UUID in D format.");
            return null;
        }
        return id;
    }

    private static long? Revision(Dictionary<string, JsonElement> fields, List<AuthoringDiagnostic> errors)
    {
        var text = String(fields, "revision", string.Empty, errors);
        if (text is null)
        {
            return null;
        }
        if (!long.TryParse(text, NumberStyles.AllowLeadingSign, Invariant, out var revision))
        {
            var canonicalDigits = text.Length > 0 && text.All(value => value is >= '0' and <= '9');
            Error(errors, canonicalDigits ? "REVISION_RANGE" : "REVISION_FORMAT", "/revision",
                "Revision requires a canonical nonnegative signed-64-bit decimal string.");
            return null;
        }
        if (revision < 0)
        {
            Error(errors, "REVISION_RANGE", "/revision", "Revision must be nonnegative.");
            return null;
        }
        if (revision.ToString(Invariant) != text)
        {
            Error(errors, "REVISION_FORMAT", "/revision", "Revision requires a canonical decimal string.");
            return null;
        }
        return revision;
    }

    private static long? Numeric(Dictionary<string, JsonElement> fields, string field, string path,
        List<AuthoringDiagnostic> errors)
    {
        var text = String(fields, field, path, errors, "NUMERIC_STRING_REQUIRED");
        if (text is null)
        {
            return null;
        }
        try
        {
            return Fix64.Parse(text).Raw;
        }
        catch (FormatException)
        {
            Error(errors, "NUMERIC_FORMAT", path + "/" + field, "Numeric input requires ASCII decimal grammar with at most 128 digits.");
        }
        catch (OverflowException)
        {
            Error(errors, "NUMERIC_RANGE", path + "/" + field, "Quantized numeric input lies outside the fixed-point raw range.");
        }
        return null;
    }

    private static string Canonicalize(SceneIr scene)
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", scene.SchemaVersion);
            writer.WriteString("revision", scene.Revision.ToString(Invariant));
            writer.WriteString("sceneId", scene.SceneId);
            writer.WriteString("numericContract", scene.NumericContract);
            writer.WriteStartArray("entities");
            foreach (var entity in scene.Entities)
            {
                writer.WriteStartObject();
                writer.WriteString("id", entity.Id.ToString());
                writer.WriteString("name", entity.Name);
                writer.WriteString("positionRaw", entity.PositionRaw.ToString(Invariant));
                writer.WriteString("velocityRaw", entity.VelocityRaw.ToString(Invariant));
                writer.WriteString("radiusRaw", entity.RadiusRaw.ToString(Invariant));
                if (entity.Reference.HasValue)
                {
                    writer.WriteString("reference", entity.Reference.Value.ToString());
                }
                else
                {
                    writer.WriteNull("reference");
                }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static string EscapePointer(string text) => text.Replace("~", "~0", StringComparison.Ordinal)
        .Replace("/", "~1", StringComparison.Ordinal);
    private static SceneCompilation Failure(List<AuthoringDiagnostic> errors) => new(null, errors, null, null);
    private static void Error(List<AuthoringDiagnostic> errors, string code, string path, string message) =>
        errors.Add(new AuthoringDiagnostic(code, path, message));
}
