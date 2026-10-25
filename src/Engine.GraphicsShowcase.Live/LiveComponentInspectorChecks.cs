using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>New CPU inspector cases only. No Cook, Device, native window, Present or old suite replay.</summary>
internal static class LiveComponentInspectorChecks
{
    private readonly record struct DensityInput(ShaderExpr<ShaderFloat2> Uv, ShaderSampled2D Texture);
    private static readonly ShaderComponent<DensityInput, ShaderExpr<ShaderFloat4>> Density = new(
        new("InspectorFixtureDensity", [ShaderComponentPort.Value<ShaderFloat2>("Uv")],
            [ShaderComponentPort.Value<ShaderFloat4>("Density")],
            [new("Density", "texture2D", ShaderValueType.Float4, ShaderSemantic.None)], [ShaderStage.Compute]),
        input => new([ShaderComponentValue.From("Uv", input.Uv)], [ShaderComponentResource.From("Density", input.Texture)]),
        output => new([ShaderComponentValue.From("Density", output)]),
        (graph, input) => graph.Sample(input.Texture, input.Uv, graph.Constant(0f)));

    internal static int Run(string output)
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var checks = new List<string>();
        void Check(bool value, string name)
        { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
        try
        {
            var (initialShader, initialProgram) = Shader("FixtureRecipeInitial.cs");
            var (updatedShader, updatedProgram) = Shader("FixtureRecipeUpdated.cs");
            Check(initialShader.HasComponentAuthoringMetadata && initialShader.Components.Length == 2,
                "fresh fixture captures numeric and sampled-resource component declarations");
            Check(initialProgram.IrSha256 == updatedProgram.IrSha256
                && initialShader.Components[0].Source.File != updatedShader.Components[0].Source.File,
                "metadata-only callsite change retains the same Shader IR for the accepted Delta model");
            var inspector = new LiveComponentInspector();
            var initial = inspector.Observe(new LiveReloadRecord
            {
                Revision = 1, Applied = true, SourceSha256 = new string('a', 64), ShaderInspections = [initialShader]
            }, 1);
            Check(initial.Active is { Revision: 1 } && initial.Active.SourceSha256 == new string('a', 64)
                && initial.LatestCandidate.Applied, "accepted revision one installs its source and component metadata");
            string originalActive = ActiveJson(initial);

            var diagnostic = RenderingAuthoringDiagnostics.Create("SHADER_COMPONENT_PORT_TYPE", "Fixture Normal port mismatch.",
                subject: "pass:user-invalid", expected: "Float3/WorldNormal", actual: "Float3/WorldPosition",
                hint: "Component FixtureOptics/input/Normal", revision: 2, target: "Windows",
                connectionPath: ["pass:user-invalid", "component:FixtureOptics", "input:Normal"],
                source: new("FixtureCandidate.cs", 42, 9, "Normal"), nodeId: 7);
            var rejected = inspector.Observe(new LiveReloadRecord
            {
                Revision = 2, Applied = false, SourceSha256 = new string('b', 64),
                Failure = "Fixture candidate rejected after one Shader declaration.",
                AuthoringDiagnostics = [diagnostic], ShaderInspections = [updatedShader]
            }, 1);
            Check(ActiveJson(rejected) == originalActive,
                "failed revision two retains the complete accepted revision source and metadata");
            Check(rejected.LatestCandidate is { CandidateRevision: 2, Applied: false }
                && rejected.LatestCandidate.Shaders.Length == 1,
                "rejected candidate retains its partial authoring snapshot separately from active metadata");
            var keptDiagnostic = rejected.LatestCandidate.Diagnostics.Single();
            Check(keptDiagnostic.Code == diagnostic.Code && keptDiagnostic.Expected == diagnostic.Expected
                && keptDiagnostic.Actual == diagnostic.Actual && keptDiagnostic.Hint == diagnostic.Hint
                && keptDiagnostic.Source == diagnostic.Source && keptDiagnostic.NodeId == diagnostic.NodeId
                && keptDiagnostic.ConnectionPath.SequenceEqual(diagnostic.ConnectionPath),
                "candidate diagnostic preserves expected actual hint source node and connection context");
            string rejectedText = LiveComponentInspector.Format(rejected);
            Check(rejectedText.Contains("ACTIVE revision 1", StringComparison.Ordinal)
                && rejectedText.Contains("REJECTED; active retained", StringComparison.Ordinal)
                && rejectedText.Contains("expected Float3/WorldNormal; actual Float3/WorldPosition", StringComparison.Ordinal)
                && rejectedText.Contains(diagnostic.Hint!, StringComparison.Ordinal),
                "rejected inspector display exposes repair context beside the retained active revision");
            var decoded = JsonSerializer.Deserialize(LiveComponentInspector.Serialize(rejected),
                LiveComponentJson.Default.LiveComponentInspectorDocument)!;
            Check(ActiveJson(decoded) == originalActive
                && decoded.LatestCandidate.Diagnostics.Single().Expected == diagnostic.Expected
                && decoded.LatestCandidate.Diagnostics.Single().Actual == diagnostic.Actual
                && decoded.LatestCandidate.Diagnostics.Single().Hint == diagnostic.Hint
                && decoded.LatestCandidate.Diagnostics.Single().ConnectionPath.SequenceEqual(diagnostic.ConnectionPath),
                "generated LiveComponentJson roundtrip preserves active and rejected repair metadata");

            var delta = inspector.Observe(new LiveReloadRecord
            {
                Revision = 2, Applied = true, RendererReused = true, ChangeKind = "LIVE_DELTA_VALUES",
                SourceSha256 = new string('c', 64), ShaderInspections = [updatedShader]
            }, 2);
            Check(delta.Active is { Revision: 2 } && delta.Active.SourceSha256 == new string('c', 64)
                && delta.Active.Shaders.Single().Components[0].Source.File == "FixtureRecipeUpdated.cs",
                "accepted Delta installs the new source snapshot independently of renderer reuse");
            string freshText = LiveComponentInspector.Format(delta);
            Check(freshText.Contains("fresh C# metadata: 2 components", StringComparison.Ordinal)
                && freshText.Contains("IN Uv: Float2/None", StringComparison.Ordinal)
                && freshText.Contains("OUT Density: Float4/None", StringComparison.Ordinal)
                && freshText.Contains("RESOURCE Density <- foamDensity: texture2D/Float4/None", StringComparison.Ordinal)
                && freshText.Contains("fixture-density-resource; Linear/Repeat", StringComparison.Ordinal)
                && freshText.Contains("FixtureRecipeUpdated.cs:17; allowed Stage Compute", StringComparison.Ordinal),
                "fresh display includes typed ports actual resource connection source and allowed Stage");
            Check(freshText.Contains("not GPU times", StringComparison.Ordinal)
                && freshText.Contains("Nested counts overlap", StringComparison.Ordinal),
                "display distinguishes structural cost from GPU duration and overlapping nested counts");

            var coldProgram = ShaderProgram.ParseJson(initialProgram.CanonicalJson);
            var coldShader = initialShader with
            {
                HasComponentAuthoringMetadata = coldProgram.HasComponentAuthoringMetadata,
                Components = ShaderAuthoringInspection.InspectComponents(coldProgram),
                Cost = ShaderAuthoringInspection.InspectCost(coldProgram)
            };
            var cold = new LiveComponentInspectorDocument(1, delta.Scope,
                new(3, new string('d', 64), [coldShader]), new(3, new string('d', 64), true, null, [], [coldShader]));
            Check(!coldShader.HasComponentAuthoringMetadata && coldShader.Components.Length == 0
                && LiveComponentInspector.Format(cold).Contains("component metadata unavailable: cold IR/package", StringComparison.Ordinal),
                "cold parsed IR explicitly reports unavailable component receipts");
            Check(delta.Scope.Contains("Cold IR", StringComparison.Ordinal)
                && delta.Scope.Contains("direct cooked-package", StringComparison.Ordinal)
                && delta.Scope.Contains("separate lighting bindings", StringComparison.Ordinal),
                "inspection document states the authoring collection boundary");

            Check(LiveComponentInspector.MaximumDisplayChars == 65536
                && LiveComponentInspector.MaximumJsonBytes == 2 * 1024 * 1024,
                "display and JSON retain their independent 64K character and 2MiB byte limits");
            var large = delta with
            {
                LatestCandidate = delta.LatestCandidate with { Applied = false, Failure = new string('q', 1024 * 1024), Diagnostics = [] }
            };
            string largeJson = LiveComponentInspector.Serialize(large);
            string largeText = LiveComponentInspector.Format(large);
            Check(Encoding.UTF8.GetByteCount(largeJson) > LiveComponentInspector.MaximumDisplayChars
                && Encoding.UTF8.GetByteCount(largeJson) <= LiveComponentInspector.MaximumJsonBytes,
                "full JSON capture may exceed the display preview while remaining within the independent diagnostic byte budget");
            Check(largeText.Length <= LiveComponentInspector.MaximumDisplayChars
                && largeText.Contains("Display preview capped", StringComparison.Ordinal),
                "display cap includes its explanatory suffix");
            Check(JsonSerializer.Deserialize(largeJson, LiveComponentJson.Default.LiveComponentInspectorDocument)!
                .LatestCandidate.Failure!.Length == 1024 * 1024,
                "display truncation does not truncate the complete bounded JSON diagnostic");
            var overflow = large with
            {
                LatestCandidate = large.LatestCandidate with { Failure = new string('q', LiveComponentInspector.MaximumJsonBytes) }
            };
            bool rejectedOverflow = false;
            try { _ = LiveComponentInspector.Serialize(overflow); }
            catch (InvalidDataException error) when (error.Message.StartsWith("COMPONENT_INSPECTION_BYTES", StringComparison.Ordinal))
            { rejectedOverflow = true; }
            Check(rejectedOverflow, "production bounded serializer rejects a diagnostic beyond 2MiB");
            Check(ActiveJson(inspector.Observe(new LiveReloadRecord
            {
                Revision = 3, Applied = false, SourceSha256 = new string('e', 64), Failure = "Fixture later rejection."
            }, 2)) == ActiveJson(delta), "later rejected diagnostics retain the accepted Delta snapshot");

            Save(output, "passed", checks, null);
            Console.WriteLine("component inspector checks: " + checks.Count); return 0;
        }
        catch (Exception error)
        {
            Save(output, "failed", checks, error.ToString());
            Console.Error.WriteLine(error); return 1;
        }
    }

    private static (RenderAuthoredShaderInspection Inspection, ShaderProgram Program) Shader(string sourceFile)
    {
        var graph = new ShaderGraphBuilder();
        var uv = graph.Input<ShaderFloat2>("uv");
        var texture = graph.Texture2D("foamDensity", ShaderSemantic.None);
        var density = Density.Compose(graph, new(uv, texture), file: sourceFile, line: 17);
        var coverage = OceanShaderComponents.CreateCoverageCore(OceanFoamCoverageShape.Squared)
            .Compose(graph, graph.Uniform<ShaderFloat>("effectiveCoverage"), file: sourceFile, line: 21);
        var value = graph.Multiply(density, graph.Compose(graph.Broadcast(coverage.Value), graph.Constant(1f)));
        var program = graph.Build("inspectorFixture", value);
        return (new("pass:user-fixture", program.EntryPoint, program.Stage, program.IrSha256,
            program.HasComponentAuthoringMetadata, ShaderAuthoringInspection.InspectCost(program),
            ShaderAuthoringInspection.InspectComponents(program))
        {
            // Synthetic stable producer identity exercises DTO display; no renderer or texture asset is created.
            Bindings = [new("foamDensity", "texture2D", "fixture-density-resource", TextureFilter.Linear, TextureAddress.Repeat)]
        }, program);
    }

    private static string ActiveJson(LiveComponentInspectorDocument document)
    {
        using var json = JsonDocument.Parse(LiveComponentInspector.Serialize(document));
        return json.RootElement.GetProperty("active").GetRawText();
    }

    private static void Save(string output, string status, List<string> checks, string? failure)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject(); writer.WriteString("status", status); writer.WriteNumber("count", checks.Count);
            writer.WriteString("scope", "New CPU component-inspector checks only; no Cook, GPU, native UI or old-suite replay.");
            writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
            if (failure is null) writer.WriteNull("failure"); else writer.WriteString("failure", failure);
            writer.WriteEndObject(); writer.Flush();
        }
        File.WriteAllBytes(Path.Combine(output, "checks.json"), stream.ToArray());
    }
}
