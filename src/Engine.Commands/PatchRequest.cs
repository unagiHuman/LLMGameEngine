using System.Globalization;
using System.Text;
using System.Text.Json;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Commands;

internal sealed record PatchOperation(EntityId Entity, string Field, string? TextValue, long? RawValue);
internal sealed record PatchRequest(long ExpectedRevision, bool DryRun, HashSet<EntityId> Scope,
    int MaximumOperations, int MaximumChangedEntities, PatchOperation[] Operations);

public static class CommandLimits
{
    public const int MaximumPatchBytes = 16384;
    public const int MaximumOperations = 64;
    public const int MaximumChangedEntities = 16;
}

internal static class PatchParser
{
    internal static PatchRequest? Parse(string? json, List<AuthoringDiagnostic> errors)
    {
        int bytes = 0;
        try { if (json is not null) bytes = new UTF8Encoding(false, true).GetByteCount(json); }
        catch (EncoderFallbackException) { Error(errors, "PATCH_UNICODE", "", "Patch input contains invalid Unicode."); return null; }
        if (json is null || bytes > CommandLimits.MaximumPatchBytes)
        { Error(errors, "PATCH_INPUT_LIMIT", "", "Patch must be present and at most 16384 UTF-8 bytes."); return null; }
        JsonDocument document;
        try { document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 }); }
        catch (JsonException) { Error(errors, "PATCH_JSON_SYNTAX", "", "Patch requires strict JSON within the depth limit."); return null; }
        using (document)
        {
            try { ValidateUnicode(document.RootElement); }
            catch (InvalidOperationException) { Error(errors, "PATCH_UNICODE", "", "Patch contains an isolated escaped Unicode surrogate."); return null; }
            var root = Object(document.RootElement, "", ["schemaVersion", "expectedRevision", "dryRun", "scope", "limits", "operations"], errors);
            if (root is null) return null;
            if (root.TryGetValue("schemaVersion", out var version) && (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int v) || v != 1))
                Error(errors, "PATCH_SCHEMA_VERSION", "/schemaVersion", "Only patch schema v1 is supported.");
            string? revisionText = String(root, "expectedRevision", "", errors);
            long revision = 0;
            if (revisionText is not null && (!long.TryParse(revisionText, NumberStyles.None, CultureInfo.InvariantCulture, out revision) ||
                revision < 0 || revision.ToString(CultureInfo.InvariantCulture) != revisionText))
                Error(errors, "PATCH_REVISION_FORMAT", "/expectedRevision", "expectedRevision requires canonical nonnegative Int64 decimal text.");
            bool dryRun = false;
            if (root.TryGetValue("dryRun", out var dry))
            {
                if (dry.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) Error(errors, "PATCH_TYPE", "/dryRun", "dryRun requires a boolean.");
                else dryRun = dry.GetBoolean();
            }
            var scope = new HashSet<EntityId>();
            if (root.TryGetValue("scope", out var scopeArray))
            {
                if (scopeArray.ValueKind != JsonValueKind.Array || scopeArray.GetArrayLength() is < 1 or > SceneSchema.MaximumEntities)
                    Error(errors, "PATCH_SCOPE_LIMIT", "/scope", "scope requires 1..256 explicit entity UUIDs.");
                else
                {
                    int i = 0;
                    foreach (var id in scopeArray.EnumerateArray())
                    {
                        string path = "/scope/" + i++;
                        if (id.ValueKind != JsonValueKind.String || !EntityId.TryParse(id.GetString(), out var entity))
                            Error(errors, "PATCH_ID_FORMAT", path, "scope requires a lowercase nonempty UUID.");
                        else if (!scope.Add(entity)) Error(errors, "PATCH_SCOPE_DUPLICATE", path, "scope UUIDs must be unique.");
                    }
                }
            }
            int maximumOperations = 0, maximumChanged = 0;
            if (root.TryGetValue("limits", out var limitsElement))
            {
                var limits = Object(limitsElement, "/limits", ["maximumOperations", "maximumChangedEntities"], errors);
                if (limits is not null)
                {
                    maximumOperations = Limit(limits, "maximumOperations", CommandLimits.MaximumOperations, errors);
                    maximumChanged = Limit(limits, "maximumChangedEntities", CommandLimits.MaximumChangedEntities, errors);
                }
            }
            var operations = new List<PatchOperation>();
            var touched = new HashSet<(EntityId Entity, string Field)>();
            if (root.TryGetValue("operations", out var array))
            {
                if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() is < 1 or > CommandLimits.MaximumOperations)
                    Error(errors, "PATCH_OPERATION_LIMIT", "/operations", "operations requires 1..64 entries.");
                else
                {
                    if (array.GetArrayLength() > maximumOperations)
                        Error(errors, "PATCH_OPERATION_LIMIT", "/operations", "operations exceeds the declared limit.");
                    int i = 0;
                    foreach (var item in array.EnumerateArray())
                    {
                        string path = "/operations/" + i++;
                        var fields = Object(item, path, ["entityId", "field", "value"], errors);
                        if (fields is null) continue;
                        string? idText = String(fields, "entityId", path, errors), field = String(fields, "field", path, errors);
                        if (idText is null || !EntityId.TryParse(idText, out var entity))
                        { Error(errors, "PATCH_ID_FORMAT", path + "/entityId", "entityId requires a lowercase nonempty UUID."); continue; }
                        if (!scope.Contains(entity)) Error(errors, "PATCH_OUTSIDE_SCOPE", path + "/entityId", "Operation entity must be within explicit scope.");
                        if (field is null) continue;
                        if (!touched.Add((entity, field))) Error(errors, "PATCH_DUPLICATE_FIELD", path + "/field", "An entity field may occur only once per patch.");
                        if (!fields.TryGetValue("value", out var value)) continue;
                        if (field == "reference")
                        {
                            if (value.ValueKind == JsonValueKind.Null) operations.Add(new(entity, field, null, null));
                            else if (value.ValueKind == JsonValueKind.String && EntityId.TryParse(value.GetString(), out var reference))
                                operations.Add(new(entity, field, reference.ToString(), null));
                            else Error(errors, "PATCH_REFERENCE_TYPE", path + "/value", "reference requires a lowercase UUID or null.");
                        }
                        else if (field == "name")
                        {
                            if (value.ValueKind != JsonValueKind.String) Error(errors, "PATCH_VALUE_TYPE", path + "/value", "name requires a string.");
                            else operations.Add(new(entity, field, value.GetString(), null));
                        }
                        else if (field is "position" or "velocity" or "radius")
                        {
                            if (value.ValueKind != JsonValueKind.String) Error(errors, "PATCH_NUMERIC_STRING_REQUIRED", path + "/value", "Numeric fields require decimal strings.");
                            else
                            {
                                try { operations.Add(new(entity, field, null, Fix64.Parse(value.GetString()!).Raw)); }
                                catch (FormatException) { Error(errors, "PATCH_NUMERIC_FORMAT", path + "/value", "Numeric value violates the fixed decimal grammar."); }
                                catch (OverflowException) { Error(errors, "PATCH_NUMERIC_RANGE", path + "/value", "Numeric value exceeds the represented range."); }
                            }
                        }
                        else Error(errors, "PATCH_FIELD_UNSUPPORTED", path + "/field", "Only name, position, velocity, radius and reference can be patched.");
                    }
                }
            }
            return errors.Count == 0 ? new(revision, dryRun, scope, maximumOperations, maximumChanged, operations.ToArray()) : null;
        }
    }
    private static int Limit(Dictionary<string, JsonElement> fields, string name, int maximum, List<AuthoringDiagnostic> errors)
    {
        if (!fields.TryGetValue(name, out var value)) return 0;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int limit) || limit < 1 || limit > maximum)
        { Error(errors, "PATCH_DECLARED_LIMIT", "/limits/" + name, $"Declared limit requires an integer from 1 to {maximum}."); return 0; }
        return limit;
    }
    private static string? String(Dictionary<string, JsonElement> fields, string name, string path, List<AuthoringDiagnostic> errors)
    {
        if (!fields.TryGetValue(name, out var value)) return null;
        if (value.ValueKind != JsonValueKind.String) { Error(errors, "PATCH_TYPE", path + "/" + name, "This field requires a string."); return null; }
        return value.GetString();
    }
    private static Dictionary<string, JsonElement>? Object(JsonElement value, string path, string[] allowed, List<AuthoringDiagnostic> errors)
    {
        if (value.ValueKind != JsonValueKind.Object) { Error(errors, "PATCH_TYPE", path, "This value requires an object."); return null; }
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            string propertyPath = path + "/" + property.Name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
            if (!fields.TryAdd(property.Name, property.Value)) Error(errors, "PATCH_DUPLICATE_PROPERTY", propertyPath, "Duplicate JSON properties are forbidden.");
            if (!allowed.Contains(property.Name, StringComparer.Ordinal)) Error(errors, "PATCH_UNKNOWN_FIELD", propertyPath, "Patch schema does not define this field.");
        }
        foreach (string required in allowed)
            if (!fields.ContainsKey(required)) Error(errors, "PATCH_REQUIRED", path + "/" + required, "A required field is missing.");
        return fields;
    }
    private static void Error(List<AuthoringDiagnostic> errors, string code, string path, string message) => errors.Add(new(code, path, message));
    private static void ValidateUnicode(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String) { _ = value.GetString(); return; }
        if (value.ValueKind == JsonValueKind.Array)
            foreach (JsonElement child in value.EnumerateArray()) ValidateUnicode(child);
        if (value.ValueKind == JsonValueKind.Object)
            foreach (JsonProperty property in value.EnumerateObject()) { _ = property.Name; ValidateUnicode(property.Value); }
    }
}
