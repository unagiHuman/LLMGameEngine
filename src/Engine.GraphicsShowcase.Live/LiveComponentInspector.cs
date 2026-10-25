using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal sealed record LiveComponentSnapshot(long Revision, string SourceSha256, RenderAuthoredShaderInspection[] Shaders);
internal sealed record LiveComponentAttempt(long CandidateRevision, string SourceSha256, bool Applied,
    string? Failure, RenderingAuthoringDiagnostic[] Diagnostics, RenderAuthoredShaderInspection[] Shaders);
internal sealed record LiveComponentInspectorDocument(int SchemaVersion, string Scope,
    LiveComponentSnapshot? Active, LiveComponentAttempt LatestCandidate);

// Main authoring lane only. Snapshots contain engine DTOs, not candidate objects, Graphs or GPU owners.
internal sealed class LiveComponentInspector
{
    internal const int MaximumJsonBytes = 2 * 1024 * 1024;
    internal const int MaximumDisplayChars = 65536;
    private LiveComponentSnapshot? active;
    internal static string Serialize(LiveComponentInspectorDocument document)
    {
        string json = JsonSerializer.Serialize(document, LiveComponentJson.Default.LiveComponentInspectorDocument) + "\n";
        if (Encoding.UTF8.GetByteCount(json) > MaximumJsonBytes)
            throw new InvalidDataException("COMPONENT_INSPECTION_BYTES: inspection exceeds the independent 2MiB diagnostic bound.");
        return json;
    }
    internal LiveComponentInspectorDocument Observe(LiveReloadRecord record, long acceptedRevision)
    {
        if (record.Applied) active = new(acceptedRevision, record.SourceSha256, record.ShaderInspections);
        return new(1, "Fresh Composer Shader declarations captured before Cook; structural counts only. " +
            "Cold IR, direct cooked-package wiring and separate lighting bindings have no recovered author receipts.",
            active, new(record.Revision, record.SourceSha256, record.Applied, record.Failure,
                record.AuthoringDiagnostics, record.ShaderInspections));
    }
    internal static string Format(LiveComponentInspectorDocument document)
    {
        var text = new StringBuilder();
        text.AppendLine("Shader components | structural authoring inspection");
        text.AppendLine("Counts describe authored expressions; they are not GPU times. Nested counts overlap.");
        text.AppendLine("Full typed ports, sources and resource connections: component-inspection.json");
        text.AppendLine();
        if (document.Active is { } accepted)
            text.AppendLine($"ACTIVE revision {accepted.Revision} | source {accepted.SourceSha256}");
        else text.AppendLine("No accepted declaration.");
        var candidate = document.LatestCandidate;
        text.AppendLine($"LATEST candidate {candidate.CandidateRevision}: {(candidate.Applied ? "APPLIED" : "REJECTED; active retained")}");
        foreach (var diagnostic in candidate.Diagnostics)
        {
            text.AppendLine($"{diagnostic.Code}: {diagnostic.Message}");
            text.AppendLine($"  {diagnostic.Subject} | node {diagnostic.NodeId} | {diagnostic.Source?.File}:{diagnostic.Source?.Line}");
            text.AppendLine($"  expected {diagnostic.Expected}; actual {diagnostic.Actual}; {diagnostic.Hint}");
        }
        if (candidate.Failure is not null && candidate.Diagnostics.Length == 0) text.AppendLine(candidate.Failure);
        foreach (var shader in document.Active?.Shaders ?? [])
        {
            text.AppendLine();
            text.AppendLine($"{shader.Subject} | {shader.EntryPoint} | {shader.Stage} | IR {shader.IrSha256}");
            text.AppendLine($"  nodes {shader.Cost.AuthoredNodes}; output dependencies {shader.Cost.OutputDependencyNodes}; " +
                $"unreachable {shader.Cost.UnreachableNodes}; Native {shader.Cost.NativeCalls}; samples {shader.Cost.SampleCalls}");
            if (shader.NativeExpressions is {} native)
            {
                text.AppendLine($"  Native declarations {native.DeclaredFunctions}/{native.MaximumDeclaredFunctions}; remaining {native.RemainingFunctionSlots}");
                foreach (var function in native.Functions.Where(f => f.OpeningParentheses >= 48 || f.ExpressionCharacters >= 3072 || f.Parameters >= 12))
                    text.AppendLine($"    {function.Name}: chars {function.ExpressionCharacters}/{function.MaximumExpressionCharacters}; total opening parentheses {function.OpeningParentheses}/{function.MaximumOpeningParentheses}; arguments {function.Parameters}/{function.MaximumParameters} | {function.Source?.File}:{function.Source?.Line}");
            }
            text.AppendLine(shader.HasComponentAuthoringMetadata
                ? $"  fresh C# metadata: {shader.Components.Length} components"
                : "  component metadata unavailable: cold IR/package (not a reconstructed component graph)");
            foreach (var component in shader.Components)
            {
                var s = component.Structure;
                text.AppendLine($"  [{s.Invocation}] {s.ComponentId}: nodes {s.AuthoredNodes}, output {s.OutputDependencyNodes}, " +
                    $"unreachable {s.UnreachableNodes}, Native {s.NativeCalls}, samples {s.SampleCalls}");
                text.AppendLine($"    call {component.Source.File}:{component.Source.Line}; allowed Stage {string.Join('/', s.Stages)}");
                foreach (var port in component.Inputs) text.AppendLine($"    IN {port.Name}: {port.Type}/{port.Semantic} <- node {port.NodeId}");
                foreach (var port in component.Outputs) text.AppendLine($"    OUT {port.Name}: {port.Type}/{port.Semantic} -> node {port.NodeId}");
                foreach (var port in component.ResourcePorts)
                {
                    text.AppendLine($"    RESOURCE {port.PortName} <- {port.ResourceName}: {port.Kind}/{port.Type}/{port.Semantic}");
                    var binding = shader.Bindings.FirstOrDefault(b => b.BindingName == port.ResourceName);
                    text.AppendLine(binding is null ? "      producer details unavailable in ordinary Samples" :
                        $"      {binding.ResourceId}; {binding.Filter}/{binding.Address}");
                }
            }
            if (text.Length > MaximumDisplayChars) break;
        }
        string result = text.ToString();
        const string suffix = "\r\nDisplay preview capped; inspect component-inspection.json for the complete captured declaration.\r\n";
        if (result.Length <= MaximumDisplayChars) return result;
        int end = MaximumDisplayChars - suffix.Length;
        if (char.IsHighSurrogate(result[end - 1])) end--;
        return result[..end] + suffix;
    }
}

internal static partial class LiveShowcaseProgram
{
    private static void PublishComponentInspection(string output, LiveShowcaseReport report, LiveReloadRecord record)
    {
        try
        {
            report.ComponentInspector ??= new();
            var document = report.ComponentInspector.Observe(record, report.Revision);
            string json = LiveComponentInspector.Serialize(document);
            _ = LiveReportPublication.Publish(Path.Combine(output, "component-inspection.json"), json);
            string display = LiveComponentInspector.Format(document);
            _ = LiveReportPublication.Publish(Path.Combine(output, "component-inspector.txt"), display);
            report.ComponentInspectorPendingText = display;
            report.ComponentInspectionRevision = document.Active?.Revision;
            report.ComponentInspectionFailure = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            report.ComponentInspectionFailure = error.Message;
            report.ComponentInspectorPendingText = "Shader component inspection unavailable: " + error.Message;
        }
    }
    private static (string? Text, bool Show) TakeComponentInspectorUpdate(LiveShowcaseReport report)
    {
        string? text = report.ComponentInspectorPendingText; report.ComponentInspectorPendingText = null;
        bool show = report.ComponentInspectorShowPending; report.ComponentInspectorShowPending = false;
        return (text, show);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(LiveComponentInspectorDocument))]
internal sealed partial class LiveComponentJson : JsonSerializerContext;
