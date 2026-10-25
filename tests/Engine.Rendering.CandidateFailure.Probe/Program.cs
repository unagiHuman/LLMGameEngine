using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length != 1) return 2;
var checks = new List<CandidateFailureCase>();
void Check(string name, bool passed) => checks.Add(new(name, passed));
try
{
    // Exercise the same bounded copy/result adapters used by synchronous and background rejection,
    // without constructing a renderer, native resources, worker thread, or GPU submission.
    var helper = typeof(PreparedPipelineChange).Assembly.GetType("Engine.Rendering.Vulkan.PipelineCandidateFailure", true)!;
    var snapshotMethod = helper.GetMethod("Snapshot", BindingFlags.Static | BindingFlags.NonPublic)!;
    var resultMethod = helper.GetMethod("Result", BindingFlags.Static | BindingFlags.NonPublic)!;
    RenderGeometryFailureDiagnostic? Snapshot(Exception error) => (RenderGeometryFailureDiagnostic?)snapshotMethod.Invoke(null, [error]);
    PipelineApplyResult Result(RenderGeometryFailureDiagnostic? failure) => (PipelineApplyResult)resultMethod.Invoke(null, [7L, "original-failure-code", null, failure])!;
    Check("no-geometry-payload", Snapshot(new InvalidOperationException()) is null);
    var wrongPayload = new InvalidOperationException();
    wrongPayload.Data[nameof(RenderGeometryFailureDiagnostic)] = "unrelated";
    Check("untyped-payload-ignored", Snapshot(wrongPayload) is null);

    int[] roots = [17, 29];
    ShaderSourceSpan[] sources = [new("author.cs", 12, 3, "SampleState")];
    var raw = new RenderGeometryFailureDiagnostic("mesh", "world", "producer", new string('a', 64), 52, 49627,
        RenderGeometryFailureReason.NonFiniteVertex | RenderGeometryFailureReason.InvalidNormal, true, roots, sources);
    var error = new RenderContractException("RENDER_GEOMETRY_GPU_INVALID");
    error.Data[nameof(RenderGeometryFailureDiagnostic)] = raw;
    var copy = Snapshot(error)!;
    Check("snapshot-is-independent-record", !ReferenceEquals(copy, raw));
    Check("snapshot-provenance-preserved", copy.MeshId == "mesh" && copy.ResourceId == "world" && copy.ProducerPassId == "producer"
        && copy.ProducerShaderSha256 == raw.ProducerShaderSha256 && copy.CompletedSubmission == 52 && copy.FirstInvalidVertex == 49627
        && copy.StreamReasons == raw.StreamReasons && copy.HasReasonDetails);
    roots[0] = -1; sources[0] = new("mutated.cs");
    Check("snapshot-isolates-producer-arrays", copy.ProducerOutputNodeIds.SequenceEqual([17, 29]) && copy.ProducerSources[0].File == "author.cs");
    Check("snapshot-arrays-read-only", copy.ProducerOutputNodeIds is IList<int> ri && ri.IsReadOnly
        && copy.ProducerSources is IList<ShaderSourceSpan> rs && rs.IsReadOnly);

    var oversized = raw with
    {
        MeshId = new string('m', 5000), ResourceId = new string('r', 5000), ProducerPassId = new string('p', 5000),
        ProducerShaderSha256 = new string('h', 5000), ProducerOutputNodeIds = Enumerable.Range(0, 10).ToArray(),
        ProducerSources = Enumerable.Range(0, 80).Select(i => new ShaderSourceSpan(new string('f', 5000), i, i, new string('s', 5000))).ToArray()
    };
    error.Data[nameof(RenderGeometryFailureDiagnostic)] = oversized;
    var bounded = Snapshot(error)!;
    Check("snapshot-count-bounds", bounded.ProducerOutputNodeIds.Count == 2 && bounded.ProducerSources.Count == 64);
    Check("snapshot-string-bounds", bounded.MeshId.Length == 4096 && bounded.ResourceId.Length == 4096 && bounded.ProducerPassId.Length == 4096
        && bounded.ProducerShaderSha256.Length == 64 && bounded.ProducerSources.All(s => s.File.Length == 4096 && s.Symbol.Length == 4096));

    var result = Result(copy);
    Check("failed-result-retains-candidate-snapshot", !result.Applied && result.Revision == 7 && result.Code == "original-failure-code"
        && result.Frame is null && result.PreviousTeardown is null && ReferenceEquals(result.GeometryFailure, copy));
    var diagnostic = result.AuthoringDiagnostics.Single();
    Check("failed-result-uses-authoring-adapter", diagnostic.Code == "RENDER_GEOMETRY_GPU_INVALID" && diagnostic.Revision == 7
        && diagnostic.Subject == "pass:producer" && diagnostic.Actual == copy.StreamReasons.ToString()
        && diagnostic.ConnectionPath.SequenceEqual(["pass:producer", "resource:world", "mesh:mesh", "vertex:49627"]));
    Check("stream-reasons-are-not-first-vertex-claim", diagnostic.Hint!.Contains("union-of-invalid-vertices-in-stream", StringComparison.Ordinal)
        && diagnostic.Hint.Contains("unresolved", StringComparison.Ordinal));
    var empty = Result(null);
    Check("unrelated-failure-does-not-invent-geometry", empty.GeometryFailure is null && empty.AuthoringDiagnostics.Length == 0);
    var legacy = Result(copy with { StreamReasons = RenderGeometryFailureReason.None, HasReasonDetails = false });
    Check("legacy-unspecified-detail-preserved", legacy.AuthoringDiagnostics.Single().Actual == "legacy-guard-unspecified");
    var observation = new PreparedPipelineChangeObservation(PreparedPipelineChangeStage.Failed, 7, false, "original-failure-code", 1, 0, null, null)
        { GeometryFailure = copy };
    var finished = observation with { Finished = true, TeardownMilliseconds = 2 };
    Check("completed-ticket-retains-receipt", ReferenceEquals(finished.GeometryFailure, copy) && finished.ExpectedRevision == 7 && finished.Finished);
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    Check("unexpected-exception", false);
}
var report = new CandidateFailureReport("candidate-geometry-failure-focused-cpu", checks.All(c => c.Passed), checks,
    "CPU DTO copy and result propagation only; does not certify worker ownership, GPU failure predicates, teardown, or candidate publication.");
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);
File.WriteAllText(args[0], JsonSerializer.Serialize(report, CandidateFailureJsonContext.Default.CandidateFailureReport));
Console.WriteLine($"candidate-geometry-failure-focused-cpu: {checks.Count(c => c.Passed)}/{checks.Count}; passed={report.Passed}");
return report.Passed ? 0 : 1;

internal sealed record CandidateFailureCase(string Name, bool Passed);
internal sealed record CandidateFailureReport(string Probe, bool Passed, List<CandidateFailureCase> Checks, string Scope);
[JsonSerializable(typeof(CandidateFailureReport))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal partial class CandidateFailureJsonContext : JsonSerializerContext { }
