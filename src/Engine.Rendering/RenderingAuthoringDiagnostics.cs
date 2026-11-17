using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>A bounded repair context shared by authoring APIs. Null means the producer did not know the value.</summary>
public sealed record RenderingAuthoringDiagnostic(string Code, string Severity, string Message,
    string? Subject, int? NodeId, ShaderSourceSpan? Source, string? Expected, string? Actual,
    string? Hint, string[] ConnectionPath, long? Revision, string? Target)
{
    public int SchemaVersion => 1;
}

/// <summary>Adapts existing failures without inventing a source position, connection or device fact.</summary>
public static class RenderingAuthoringDiagnostics
{
    public const int MaximumPathEntries = 16;

    public static RenderingAuthoringDiagnostic Create(string code, string message, string? subject = null,
        string? expected = null, string? actual = null, string? hint = null, long? revision = null,
        string? target = null, IEnumerable<string>? connectionPath = null, ShaderSourceSpan? source = null,
        int? nodeId = null)
        => Make(code, "error", message, subject, nodeId, source, expected, actual, hint, connectionPath, revision, target);

    public static RenderingAuthoringDiagnostic FromShader(ShaderDiagnostic diagnostic, string? subject = null,
        long? revision = null, string? target = null, IEnumerable<string>? connectionPath = null)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        return Make(diagnostic.Code, diagnostic.Severity, diagnostic.Message, subject, diagnostic.NodeId,
            diagnostic.Source, diagnostic.Expected, diagnostic.Actual, diagnostic.Hint, connectionPath, revision, target);
    }

    public static RenderingAuthoringDiagnostic FromException(Exception error, string? subject = null,
        long? revision = null, string? target = null, IEnumerable<string>? connectionPath = null)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (error is RenderingAuthoringFailure failure)
        {
            var diagnostic = failure.Diagnostic;
            return Make(diagnostic.Code, diagnostic.Severity, diagnostic.Message, diagnostic.Subject ?? subject,
                diagnostic.NodeId, diagnostic.Source, diagnostic.Expected, diagnostic.Actual, diagnostic.Hint,
                diagnostic.ConnectionPath.Length != 0 ? diagnostic.ConnectionPath : connectionPath,
                revision ?? diagnostic.Revision, target ?? diagnostic.Target);
        }
        if (error is ShaderBuildException shader) return FromShader(shader.Diagnostic, subject, revision, target, connectionPath);
        if(error is RenderContractException {ShaderSource:not null} located)
            return Create(located.Code,located.Message,subject,revision:revision,target:target,connectionPath:connectionPath,
                source:located.ShaderSource,nodeId:located.ShaderNodeId);
        return Create(error is RenderContractException contract ? contract.Code : error.GetType().Name,
            error.Message, subject, revision: revision, target: target, connectionPath: connectionPath);
    }

    private static RenderingAuthoringDiagnostic Make(string code, string severity, string message, string? subject,
        int? nodeId, ShaderSourceSpan? source, string? expected, string? actual, string? hint,
        IEnumerable<string>? connectionPath, long? revision, string? target)
    {
        ArgumentNullException.ThrowIfNull(code); ArgumentNullException.ThrowIfNull(message);
        // Existing Code is the machine identity. It is kept verbatim; context and prose are bounded separately.
        return new(code, Clip(severity, 32)!, Clip(message, 4096)!, Clip(subject, 1024), nodeId,
            source is null ? null : new(Clip(source.File, 4096)!, source.Line, source.Column, Clip(source.Symbol, 1024)!),
            Clip(expected, 1024), Clip(actual, 1024), Clip(hint, 4096),
            connectionPath?.Take(MaximumPathEntries).Select(value => Clip(value, 1024)!).ToArray() ?? [], revision, Clip(target, 128));
    }

    private static string? Clip(string? value, int limit)
    {
        if (value is null || value.Length <= limit) return value;
        int length = limit;
        if (char.IsHighSurrogate(value[length - 1]) && char.IsLowSurrogate(value[length])) length--;
        return value[..length];
    }

    /// <summary>NativeAOT-safe JSON for one diagnostic. Unknown fields remain explicit nulls.</summary>
    public static string Write(RenderingAuthoringDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) WriteTo(writer, diagnostic);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static void WriteTo(Utf8JsonWriter writer, RenderingAuthoringDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(writer); ArgumentNullException.ThrowIfNull(diagnostic);
        writer.WriteStartObject(); writer.WriteNumber("schemaVersion", diagnostic.SchemaVersion);
        writer.WriteString("code", diagnostic.Code); writer.WriteString("severity", diagnostic.Severity);
        writer.WriteString("message", diagnostic.Message); writer.WriteString("subject", diagnostic.Subject);
        if (diagnostic.NodeId is int nodeId) writer.WriteNumber("nodeId", nodeId); else writer.WriteNull("nodeId");
        if (diagnostic.Source is { } source)
        {
            writer.WriteStartObject("source"); writer.WriteString("file", source.File); writer.WriteNumber("line", source.Line);
            writer.WriteNumber("column", source.Column); writer.WriteString("symbol", source.Symbol); writer.WriteEndObject();
        }
        else writer.WriteNull("source");
        writer.WriteString("expected", diagnostic.Expected); writer.WriteString("actual", diagnostic.Actual); writer.WriteString("hint", diagnostic.Hint);
        writer.WriteStartArray("connectionPath"); foreach (string item in diagnostic.ConnectionPath) writer.WriteStringValue(item); writer.WriteEndArray();
        if (diagnostic.Revision is long revision) writer.WriteNumber("revision", revision); else writer.WriteNull("revision");
        writer.WriteString("target", diagnostic.Target); writer.WriteEndObject();
    }
}
