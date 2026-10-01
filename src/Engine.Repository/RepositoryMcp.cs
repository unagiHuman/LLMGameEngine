using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Engine.Repository;

/// <summary>
/// Bounded read-only MCP 2025-06-18 stdio adapter. Tools call the same RepositoryQuery methods as CLI.
/// Tool text contains the exact canonical packet; its budget includes packet metadata/cursor. The transport envelope has a separate 1 MiB cap.
/// Protocol: https://modelcontextprotocol.io/specification/2025-06-18/server/tools
/// </summary>
public sealed class RepositoryMcp(RepositoryQuery query)
{
    private bool initialized;
    private bool ready;
    private static readonly string[] Tools = ["repository_search", "repository_symbols", "repository_definition", "repository_references", "repository_hierarchy", "repository_calls", "repository_impact", "repository_context"];
    public string? Dispatch(string line)
    {
        JsonElement id = default; bool hasId = false;
        try
        {
            if (RepositoryFiles.StrictUtf8.GetByteCount(line) > 65536) throw new RepositoryException("MCP_REQUEST_SIZE");
            using var document = RepositoryFiles.StrictJson(RepositoryFiles.StrictUtf8.GetBytes(line)); var request = document.RootElement;
            if (request.ValueKind != JsonValueKind.Object || request.EnumerateObject().Any(p => p.Name is not ("jsonrpc" or "id" or "method" or "params")) || request.GetProperty("jsonrpc").GetString() != "2.0") throw new RepositoryException("MCP_REQUEST");
            hasId = request.TryGetProperty("id", out id);
            if (hasId && !(id.ValueKind == JsonValueKind.String && id.GetString()!.Length <= 128 || id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out _))) { id = default; throw new RepositoryException("MCP_ID"); }
            if (hasId) id = id.Clone();
            string method = request.GetProperty("method").GetString() ?? throw new RepositoryException("MCP_METHOD");
            if (method == "notifications/initialized" && !hasId) { if (!initialized) throw new RepositoryException("MCP_INITIALIZATION"); ready = true; return null; }
            if (!hasId) return null;
            if (method == "initialize")
            {
                if (initialized) throw new RepositoryException("MCP_INITIALIZATION");
                var parameters = request.GetProperty("params");
                if (parameters.ValueKind != JsonValueKind.Object || parameters.EnumerateObject().Any(p => p.Name is not ("protocolVersion" or "capabilities" or "clientInfo")) || !parameters.TryGetProperty("protocolVersion", out var version) || version.GetString() != "2025-06-18" || !parameters.TryGetProperty("capabilities", out var capabilities) || capabilities.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("clientInfo", out var client) || client.ValueKind != JsonValueKind.Object || !client.TryGetProperty("name", out var clientName) || clientName.GetString() is not { Length: >= 1 and <= 128 } || !client.TryGetProperty("version", out var clientVersion) || clientVersion.GetString() is not { Length: >= 1 and <= 128 }) throw new RepositoryException("MCP_INITIALIZATION");
                initialized = true;
                return Response(id, writer => { writer.WriteStartObject(); writer.WriteString("protocolVersion", "2025-06-18"); writer.WriteStartObject("capabilities"); writer.WriteStartObject("tools"); writer.WriteBoolean("listChanged", false); writer.WriteEndObject(); writer.WriteEndObject(); writer.WriteStartObject("serverInfo"); writer.WriteString("name", "engine-repository-readonly"); writer.WriteString("version", "1.0.0"); writer.WriteEndObject(); writer.WriteEndObject(); });
            }
            if (method == "ping") return Response(id, writer => { writer.WriteStartObject(); writer.WriteEndObject(); });
            if (!ready) throw new RepositoryException("MCP_INITIALIZATION");
            if (method == "tools/list")
            {
                if (request.TryGetProperty("params", out var listParams) && (listParams.ValueKind != JsonValueKind.Object || listParams.EnumerateObject().Any())) throw new RepositoryException("MCP_ARGUMENTS");
                return Response(id, WriteTools);
            }
            if (method != "tools/call") return Error(id, -32601, "Unknown method");
            var parametersCall = request.GetProperty("params");
            if (parametersCall.ValueKind != JsonValueKind.Object || parametersCall.EnumerateObject().Any(p => p.Name is not ("name" or "arguments"))) throw new RepositoryException("MCP_ARGUMENTS");
            string name = parametersCall.GetProperty("name").GetString()!;
            if (!Tools.Contains(name, StringComparer.Ordinal)) return Error(id, -32602, "Unknown read-only tool");
            var args = parametersCall.GetProperty("arguments"); if (args.ValueKind != JsonValueKind.Object) throw new RepositoryException("MCP_ARGUMENTS");
            string targetKey = name is "repository_search" or "repository_symbols" ? "query" : name is "repository_impact" or "repository_context" ? "id" : "symbol";
            string[] allowed = name == "repository_definition" ? [targetKey] : name == "repository_context" ? [targetKey, "maxBytes", "maxTokens", "cursor"] : name == "repository_search" ? [targetKey, "pageSize", "cursor", "includeGenerated"] : [targetKey, "pageSize", "cursor"];
            if (args.EnumerateObject().Any(p => !allowed.Contains(p.Name, StringComparer.Ordinal))) throw new RepositoryException("MCP_ARGUMENTS");
            string target = args.GetProperty(targetKey).GetString() ?? throw new RepositoryException("MCP_ARGUMENTS");
            int size = args.TryGetProperty("pageSize", out var pageSize) ? pageSize.GetInt32() : 32;
            string? cursor = args.TryGetProperty("cursor", out var cursorValue) ? cursorValue.GetString() : null;
            RepositoryReply reply;
            try
            {
                reply = name switch
                {
                    "repository_search" => query.Search(target, size, cursor, args.TryGetProperty("includeGenerated", out var include) && include.GetBoolean()),
                    "repository_symbols" => query.Symbols(target, size, cursor), "repository_definition" => query.Definition(target),
                    "repository_references" => query.References(target, size, cursor), "repository_hierarchy" => query.Hierarchy(target, size, cursor),
                    "repository_calls" => query.Calls(target, size, cursor), "repository_impact" => query.Impact(target, size, cursor),
                    "repository_context" => query.BuildContext(target, args.GetProperty("maxBytes").GetInt32(), args.GetProperty("maxTokens").GetInt32(), cursor),
                    _ => throw new RepositoryException("MCP_ARGUMENTS")
                };
            }
            catch (RepositoryException error) { return ToolResult(id, error.Code + ":" + error.Path, true); }
            return ToolResult(id, RepositoryFiles.StrictUtf8.GetString(RepositoryQuery.Serialize(reply)), false);
        }
        catch (Exception error) when (error is RepositoryException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        { return Error(hasId ? id : default, -32602, error is RepositoryException repository ? repository.Code : "Invalid request"); }
    }
    private static void WriteTools(Utf8JsonWriter writer)
    {
        writer.WriteStartObject(); writer.WriteStartArray("tools");
        foreach (string name in Tools)
        {
            string target = name is "repository_search" or "repository_symbols" ? "query" : name is "repository_impact" or "repository_context" ? "id" : "symbol";
            writer.WriteStartObject(); writer.WriteString("name", name); writer.WriteString("description", "Read-only verified repository " + name[11..]); writer.WriteStartObject("inputSchema"); writer.WriteString("type", "object"); writer.WriteBoolean("additionalProperties", false); writer.WriteStartObject("properties");
            Property(target, "string");
            if (name != "repository_definition") Property("cursor", "string");
            if (name == "repository_context") { Property("maxBytes", "integer"); Property("maxTokens", "integer"); }
            else if (name != "repository_definition") { Property("pageSize", "integer"); if (name == "repository_search") Property("includeGenerated", "boolean"); }
            writer.WriteEndObject(); writer.WriteStartArray("required"); writer.WriteStringValue(target); if (name == "repository_context") { writer.WriteStringValue("maxBytes"); writer.WriteStringValue("maxTokens"); } writer.WriteEndArray(); writer.WriteEndObject(); writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject();
        void Property(string name, string type) { writer.WriteStartObject(name); writer.WriteString("type", type); writer.WriteEndObject(); }
    }
    private static string ToolResult(JsonElement id, string text, bool failed) => Response(id, writer =>
    { writer.WriteStartObject(); writer.WriteStartArray("content"); writer.WriteStartObject(); writer.WriteString("type", "text"); writer.WriteString("text", text); writer.WriteEndObject(); writer.WriteEndArray(); writer.WriteBoolean("isError", failed); writer.WriteEndObject(); });
    private static string Response(JsonElement id, Action<Utf8JsonWriter> result)
    {
        using var output = new MemoryStream(); using (var writer = new Utf8JsonWriter(output))
        { writer.WriteStartObject(); writer.WriteString("jsonrpc", "2.0"); writer.WritePropertyName("id"); if (id.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) writer.WriteNullValue(); else id.WriteTo(writer); writer.WritePropertyName("result"); result(writer); writer.WriteEndObject(); }
        if (output.Length > RepositoryLimits.MaximumReplyBytes) throw new RepositoryException("MCP_REPLY_SIZE"); return Encoding.UTF8.GetString(output.ToArray());
    }
    private static string Error(JsonElement id, int code, string message)
    {
        using var output = new MemoryStream(); using (var writer = new Utf8JsonWriter(output))
        { writer.WriteStartObject(); writer.WriteString("jsonrpc", "2.0"); writer.WritePropertyName("id"); if (id.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) writer.WriteNullValue(); else id.WriteTo(writer); writer.WriteStartObject("error"); writer.WriteNumber("code", code); writer.WriteString("message", message); writer.WriteEndObject(); writer.WriteEndObject(); }
        return Encoding.UTF8.GetString(output.ToArray());
    }
    public static string? ReadBoundedLine(TextReader reader)
    {
        var builder = new StringBuilder(); int value;
        while ((value = reader.Read()) >= 0)
        {
            if (value == '\n') break; if (builder.Length >= 65536) throw new RepositoryException("MCP_REQUEST_SIZE"); builder.Append((char)value);
        }
        if (value < 0 && builder.Length == 0) return null; return builder.ToString().TrimEnd('\r');
    }
}
