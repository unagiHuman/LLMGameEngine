using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Engine.Contracts;

public sealed class ComponentDataException(string code, string path) : Exception(code + ":" + path)
{
    public string Code { get; } = code;
    public string Path { get; } = path;
}

/// <summary>Primitive validation shared by generated typed codecs; no reflection or floating point.</summary>
public static class ComponentCodec
{
    public static JsonDocument ReadObject(string json, string[] allowed, string[] required)
    {
        if (json is null) throw new ComponentDataException("COMPONENT_REQUIRED", string.Empty);
        if (Encoding.UTF8.GetByteCount(json) > 65536) throw new ComponentDataException("COMPONENT_SIZE", string.Empty);
        if (!ValidUnicode(json)) throw new ComponentDataException("COMPONENT_UNICODE", string.Empty);
        JsonDocument document;
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json), new JsonReaderOptions { MaxDepth = 8 });
            while (reader.Read())
                if (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName)
                    try { _ = reader.GetString(); }
                    catch (InvalidOperationException) { throw new ComponentDataException("COMPONENT_UNICODE", string.Empty); }
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        }
        catch (JsonException) { throw new ComponentDataException("COMPONENT_JSON", string.Empty); }
        try
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ComponentDataException("COMPONENT_TYPE", string.Empty);
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!fields.Add(property.Name)) throw new ComponentDataException("COMPONENT_DUPLICATE", "/" + EscapePointer(property.Name));
                if (!allowed.Contains(property.Name, StringComparer.Ordinal)) throw new ComponentDataException("COMPONENT_UNKNOWN", "/" + EscapePointer(property.Name));
            }
            foreach (var name in required)
                if (!fields.Contains(name)) throw new ComponentDataException("COMPONENT_REQUIRED", "/" + EscapePointer(name));
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }
    public static long ReadRaw(JsonElement value, string path)
    {
        if (value.ValueKind != JsonValueKind.String) throw new ComponentDataException("COMPONENT_TYPE", path);
        var text = value.GetString();
        var digitStart = text?.StartsWith('-') == true ? 1 : 0;
        if (string.IsNullOrEmpty(text) || text.Length == digitStart ||
            text.Skip(digitStart).Any(character => character is < '0' or > '9'))
            throw new ComponentDataException("COMPONENT_RAW_FORMAT", path);
        if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var raw))
            throw new ComponentDataException("COMPONENT_RAW_RANGE", path);
        if (raw.ToString(CultureInfo.InvariantCulture) != text) throw new ComponentDataException("COMPONENT_RAW_FORMAT", path);
        return raw;
    }
    public static string ReadName(JsonElement value, string path, int maximumLength)
    {
        if (value.ValueKind != JsonValueKind.String) throw new ComponentDataException("COMPONENT_TYPE", path);
        var name = value.GetString()!;
        ValidateName(name, path, maximumLength);
        return name;
    }
    public static EntityId? ReadReference(JsonElement value, string path)
    {
        if (value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind != JsonValueKind.String) throw new ComponentDataException("COMPONENT_TYPE", path);
        if (!EntityId.TryParse(value.GetString(), out var id)) throw new ComponentDataException("COMPONENT_ID_FORMAT", path);
        return id;
    }
    public static void ValidateName(string? name, string path, int maximumLength)
    {
        if (string.IsNullOrEmpty(name) || name.Length > maximumLength || name.Any(char.IsControl))
            throw new ComponentDataException("COMPONENT_NAME", path);
        if (!ValidUnicode(name)) throw new ComponentDataException("COMPONENT_UNICODE", path);
    }
    private static bool ValidUnicode(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]))
            {
                if (index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1])) return false;
                index++;
            }
            else if (char.IsLowSurrogate(text[index])) return false;
        }
        return true;
    }
    private static string EscapePointer(string text) => text.Replace("~", "~0", StringComparison.Ordinal)
        .Replace("/", "~1", StringComparison.Ordinal);
}
