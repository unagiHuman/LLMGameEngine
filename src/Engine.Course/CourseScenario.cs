using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;

namespace Engine.Course;

public sealed record CourseCheck(string Id, bool Passed, string Actual, string Expected);
public sealed record CourseRunCase(string Id, string Status, string Tick, string FinalStateSha256, bool ReplayEqual, CourseStateView[] States);
public sealed record CourseArtifactMetadata(string Name, string Sha256);
public sealed class CourseRunReport
{
    public string Event { get; set; } = "engine.course.run";
    public string ContractId { get; set; } = CourseSchema.Rule;
    public bool Success { get; set; }
    public string Status { get; set; } = "rejected";
    public string Mode { get; set; } = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    public string Architecture { get; set; } = RuntimeInformation.ProcessArchitecture.ToString();
    public string RuntimeIdentifier { get; set; } = RuntimeInformation.RuntimeIdentifier;
    public string RuntimeVersion { get; set; } = Environment.Version.ToString();
    public string? SceneRevision { get; set; }
    public string? SourceSha256 { get; set; }
    public string? CanonicalSceneSha256 { get; set; }
    public string? InputSha256 { get; set; }
    public string? RuleInputSha256 { get; set; }
    public CourseStateView[] States { get; set; } = [];
    public CourseArtifactMetadata[] ArtifactMetadata { get; set; } = [];
    public AuthoringDiagnostic[] Diagnostics { get; set; } = [];
}
public sealed class CourseScenarioReport
{
    public int SchemaVersion { get; set; } = 1;
    public string Event { get; set; } = "engine.course.scenario";
    public string SuiteVersion { get; set; } = "w11-course-scenario-v1";
    public string Status { get; set; } = "failed";
    public string Mode { get; set; } = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    public string Architecture { get; set; } = RuntimeInformation.ProcessArchitecture.ToString();
    public string RuntimeIdentifier { get; set; } = RuntimeInformation.RuntimeIdentifier;
    public string RuntimeVersion { get; set; } = Environment.Version.ToString();
    public string NumericContract { get; set; } = Fix64.ContractId;
    public string RuleContract { get; set; } = CourseSchema.Rule;
    public string ManifestSha256 { get; set; } = "";
    public string SourceSha256 { get; set; } = "";
    public string InputSha256 { get; set; } = "";
    public int PassedCases { get; set; }
    public int FailedCases { get; set; }
    public string RawPayload { get; set; } = "";
    public string RawFingerprint { get; set; } = "";
    public string? Failure { get; set; }
    public CourseCheck[] Checks { get; set; } = [];
    public CourseRunCase[] Runs { get; set; } = [];
    public CourseArtifactMetadata[] ArtifactMetadata { get; set; } = [];
    public string[] Limitations { get; set; } =
    ["W11 bounded kinematic boxes and point-foot support; no general rigid-body solver, jump, friction, slope or mid-snapshot resume.",
     "The new Course contracts are handwritten; W9 generation covers the prior one-axis Motion component only.",
     "Headless evidence does not certify GPU, UI, human usability, other platforms or ARM64.",
     "Atomic saved-source replacement covers one existing file and cooperating sidecar-lock writers; no multi-file/crash-durability guarantee."];
}

public static class CourseScenario
{
    private const string Suite = "w11-course-scenario-v1";
    private static readonly string[] CaseIds = ["before", "bridge-only", "patched", "restored", "nosteer", "support-boundary", "door-y-clear", "door-y-touch", "door-z-clear", "door-z-touch", "thin-sweep", "id-tie", "timeout"];
    public static CourseRunReport Run(string scenePath, string inputPath, string outputDirectory)
    {
        var report = new CourseRunReport(); var ownsOutput = false;
        try
        {
            NewDirectory(outputDirectory);
            ownsOutput = true;
            var sceneBytes = CourseCommands.ReadBytes(scenePath, CourseSchema.MaximumSourceBytes);
            var inputBytes = CourseCommands.ReadBytes(inputPath, CourseSchema.MaximumInputBytes);
            var scene = CourseCompiler.RequireScene(CourseWriting.StrictUtf8.GetString(sceneBytes));
            var input = CourseCompiler.CompileInput(CourseWriting.StrictUtf8.GetString(inputBytes));
            var states = CourseSession.Run(scene, input);
            SaveRun(outputDirectory, sceneBytes, inputBytes, states);
            report.Success = true; report.Status = states[^1].Status; report.SceneRevision = scene.Revision.ToString(CourseWriting.Invariant);
            report.SourceSha256 = scene.SourceSha256; report.CanonicalSceneSha256 = scene.Sha256;
            report.InputSha256 = input.Sha256; report.RuleInputSha256 = input.RuleInputSha256; report.States = Views(states);
            report.ArtifactMetadata = BuildArtifacts();
        }
        catch (CourseValidationException error) { report.Diagnostics = [new(error.Code, error.Path, error.Code)]; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
        { report.Diagnostics = [new("COURSE_RUN_FAILED", "", error.GetType().Name)]; }
        if (ownsOutput)
            File.WriteAllText(Path.Combine(outputDirectory, "result.json"), JsonSerializer.Serialize(report, CourseReportJsonContext.Default.CourseRunReport) + "\n", CourseWriting.StrictUtf8);
        return report;
    }
    public static CourseScenarioReport Test(string manifestPath, string outputDirectory)
    {
        var report = new CourseScenarioReport(); var checks = new List<CourseCheck>(); var runs = new List<CourseRunCase>(); var ownsOutput = false;
        void Check(string id, bool passed, string actual, string expected = "true") => checks.Add(new(id, passed, actual, expected));
        try
        {
            NewDirectory(outputDirectory);
            ownsOutput = true;
            var manifestBytes = CourseCommands.ReadBytes(manifestPath, 65536); report.ManifestSha256 = CourseWriting.Hash(manifestBytes);
            using (var document = CourseJson.Parse(CourseWriting.StrictUtf8.GetString(manifestBytes), 65536))
                _ = CourseJson.Object(document.RootElement, "", ["schemaVersion", "suiteVersion", "scene", "input", "patch", "bridgePatch", "cases"]);
            var manifest = JsonSerializer.Deserialize(manifestBytes, CourseReportJsonContext.Default.CourseScenarioManifest)
                ?? throw new CourseValidationException("COURSE_FIXTURE");
            if (manifest.SchemaVersion != 1 || manifest.SuiteVersion != Suite || manifest.Scene != "course.jsonc" || manifest.Input != "input.json" ||
                manifest.Patch != "fix.json" || manifest.BridgePatch != "bridge-only.json" || manifest.Cases is not { Length: 13 } ||
                !manifest.Cases.Select(item => item.Id).SequenceEqual(CaseIds) ||
                manifest.Cases.Any(item => item is null || item.ExpectedTick is < 1 or > 600 || item.ExpectedPositionRaw is null || item.Input is not ("input.json" or "input-nosteer.json")))
                throw new CourseValidationException("COURSE_FIXTURE");
            var fixtureRoot = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
            var original = CourseCommands.ReadBytes(Path.Combine(fixtureRoot, manifest.Scene), CourseSchema.MaximumSourceBytes);
            var inputOriginal = CourseCommands.ReadBytes(Path.Combine(fixtureRoot, manifest.Input), CourseSchema.MaximumInputBytes);
            var patch = CourseCommands.ReadText(Path.Combine(fixtureRoot, manifest.Patch), CourseSchema.MaximumPatchBytes);
            var bridgePatch = CourseCommands.ReadText(Path.Combine(fixtureRoot, manifest.BridgePatch), CourseSchema.MaximumPatchBytes);
            var originalScene = CourseCompiler.RequireScene(CourseWriting.StrictUtf8.GetString(original));
            report.SourceSha256 = CourseWriting.Hash(original); report.InputSha256 = CourseWriting.Hash(inputOriginal);
            File.WriteAllBytes(Path.Combine(outputDirectory, "original-source.jsonc"), original);
            File.WriteAllBytes(Path.Combine(outputDirectory, "input.json"), inputOriginal);
            File.WriteAllText(Path.Combine(outputDirectory, "fix.json"), patch, CourseWriting.StrictUtf8);
            var controlled = Path.Combine(outputDirectory, "controlled-course.jsonc"); File.WriteAllBytes(controlled, original);
            var bridgeFile = Path.Combine(outputDirectory, "bridge-only-course.jsonc"); File.WriteAllBytes(bridgeFile, original);
            var bridgeResult = CourseCommands.Patch(bridgeFile, bridgePatch);
            var patchResult = CourseCommands.Patch(controlled, patch);
            WriteCommand(outputDirectory, "patch-result.json", patchResult); WriteCommand(outputDirectory, "bridge-result.json", bridgeResult);
            Check("legal-two-field-patch", patchResult.Success && patchResult.Status == "applied" && patchResult.CurrentRevision == "8" && patchResult.Diff.Length == 2,
                patchResult.Status + ":" + patchResult.CurrentRevision + ":" + patchResult.Diff.Length, "applied:8:2");
            Check("legal-bridge-only-patch", bridgeResult.Success && bridgeResult.Diff.Length == 1 && bridgeResult.CurrentRevision == "8", bridgeResult.Status, "applied");
            if (!patchResult.Success || !bridgeResult.Success) throw new CourseValidationException("COURSE_FIXTURE_PATCH");
            var patched = CourseCommands.ReadBytes(controlled, CourseSchema.MaximumSourceBytes);
            var bridgeOnly = CourseCommands.ReadBytes(bridgeFile, CourseSchema.MaximumSourceBytes);
            var patchedScene = CourseCompiler.RequireScene(CourseWriting.StrictUtf8.GetString(patched));
            var bridgeScene = CourseCompiler.RequireScene(CourseWriting.StrictUtf8.GetString(bridgeOnly));
            var restoreResult = CourseCommands.Restore(controlled, original, "8", CourseWriting.Hash(patched));
            WriteCommand(outputDirectory, "restore-result.json", restoreResult);
            var restored = CourseCommands.ReadBytes(controlled, CourseSchema.MaximumSourceBytes);
            Check("restore-exact-source-bytes", restoreResult.Success && restored.AsSpan().SequenceEqual(original), restoreResult.Status, "restored");
            foreach (var test in manifest.Cases)
            {
                byte[] source = test.Variant switch
                {
                    "original" => original, "bridge-only" => bridgeOnly, "patched" => patched, "restored" => restored,
                    _ => GeometrySource(test.Variant, originalScene, bridgeScene, patchedScene)
                };
                var inputBytes = CourseCommands.ReadBytes(Path.Combine(fixtureRoot, test.Input), CourseSchema.MaximumInputBytes);
                if (test.Variant == "timeout") inputBytes = InputSource(CourseCompiler.CompileInput(CourseWriting.StrictUtf8.GetString(inputBytes)).Steps.Take(4));
                var scene = CourseCompiler.RequireScene(CourseWriting.StrictUtf8.GetString(source));
                var input = CourseCompiler.CompileInput(CourseWriting.StrictUtf8.GetString(inputBytes));
                var a = CourseSession.Run(scene, input); var b = CourseSession.Run(scene, input); var last = a[^1];
                var equal = Equal(a, b);
                SaveRun(Path.Combine(outputDirectory, "runs", test.Id, "a"), source, inputBytes, a);
                SaveRun(Path.Combine(outputDirectory, "runs", test.Id, "b"), source, inputBytes, b);
                runs.Add(new(test.Id, last.Status, last.Tick.ToString(CourseWriting.Invariant), last.Sha256, equal, Views(a)));
                var expectedPosition = ParseRaw(test.ExpectedPositionRaw);
                Check("outcome-" + test.Id, last.Status == test.ExpectedStatus && last.Tick == test.ExpectedTick && last.Player == expectedPosition && last.FailureEntityId == test.ExpectedFailureEntityId,
                    last.Status + ":" + last.Tick + ":" + last.Player + ":" + last.FailureEntityId,
                    test.ExpectedStatus + ":" + test.ExpectedTick + ":" + expectedPosition + ":" + test.ExpectedFailureEntityId);
                Check("fresh-replay-" + test.Id, equal, equal.ToString());
                var session = new CourseSession(scene, input); while (session.State.Status == "RUNNING") session.Step();
                var terminal = session.State; session.Play(); session.Step(); session.Step();
                Check("terminal-inert-" + test.Id, ReferenceEquals(session.State, terminal) && !session.IsPlaying && !session.Advance(), session.State.Sha256, terminal.Sha256);
                session.Reset(); Check("reset-initial-" + test.Id, session.State.CanonicalJson == a[0].CanonicalJson, session.State.Sha256, a[0].Sha256);
                Check("integer-endpoint-oracle-" + test.Id, Endpoints(a, input, scene.Player.Initial), a.Count.ToString(CourseWriting.Invariant), (test.ExpectedTick + 1).ToString(CourseWriting.Invariant));
            }
            var before = runs.Single(item => item.Id == "before"); var afterRestore = runs.Single(item => item.Id == "restored");
            Check("restore-fresh-full-state-equality", before.States.SequenceEqual(afterRestore.States), afterRestore.FinalStateSha256, before.FinalStateSha256);
            RejectionChecks(outputDirectory, original, inputOriginal, patch, checks);
            report.ArtifactMetadata = BuildArtifacts();
        }
        catch (Exception error) when (error is CourseValidationException or IOException or UnauthorizedAccessException or ArgumentException or JsonException or OverflowException)
        { report.Failure = error.GetType().Name + ":" + error.Message; Check("suite-completed", false, report.Failure, "completed"); }
        report.Checks = checks.ToArray(); report.Runs = runs.ToArray(); report.FailedCases = checks.Count(item => !item.Passed);
        report.PassedCases = checks.Count - report.FailedCases; report.Status = report.Failure is null && report.FailedCases == 0 ? "passed" : "failed";
        var payload = new StringBuilder("suiteVersion=" + Suite + "\nnumericContract=" + Fix64.ContractId + "\nruleContract=" + CourseSchema.Rule +
            "\nmanifestSha256=" + report.ManifestSha256 + "\nsourceSha256=" + report.SourceSha256 + "\ninputSha256=" + report.InputSha256 + "\n");
        foreach (var check in checks) payload.Append(JsonSerializer.Serialize(check, CourseReportJsonContext.Default.CourseCheck)).Append('\n');
        foreach (var run in runs)
        {
            payload.Append("run=").Append(run.Id).Append('\n');
            foreach (var state in run.States) payload.Append(state.CanonicalJson).Append('\n');
        }
        report.RawPayload = payload.ToString(); report.RawFingerprint = CourseWriting.Hash(report.RawPayload);
        if (ownsOutput) File.WriteAllText(Path.Combine(outputDirectory, "report.json"), JsonSerializer.Serialize(report, CourseReportJsonContext.Default.CourseScenarioReport) + "\n", CourseWriting.StrictUtf8);
        return report;
    }
    private static byte[] GeometrySource(string variant, CourseScene original, CourseScene bridge, CourseScene patched)
    {
        var basis = variant.StartsWith("door-", StringComparison.Ordinal) || variant == "id-tie" ? bridge : variant == "timeout" ? original : patched;
        var player = basis.Player; var boxes = basis.Boxes.ToList();
        var doorIndex = boxes.FindIndex(box => box.Kind == "door"); var bridgeIndex = boxes.FindIndex(box => box.Kind == "bridge");
        var obstacleIndex = boxes.FindIndex(box => box.Kind == "obstacle");
        switch (variant)
        {
            case "support-boundary": boxes[bridgeIndex] = boxes[bridgeIndex] with { HalfExtents = boxes[bridgeIndex].HalfExtents with { Z = Fix64.Scale } }; break;
            case "door-y-clear": boxes[doorIndex] = boxes[doorIndex] with { Center = boxes[doorIndex].Center with { Y = 3 * Fix64.Scale } }; break;
            case "door-y-touch": boxes[doorIndex] = boxes[doorIndex] with { Center = boxes[doorIndex].Center with { Y = 2 * Fix64.Scale } }; break;
            case "door-z-clear": boxes[doorIndex] = boxes[doorIndex] with { Center = boxes[doorIndex].Center with { Z = 13 * (Fix64.Scale / 4) } }; break;
            case "door-z-touch": boxes[doorIndex] = boxes[doorIndex] with { Center = boxes[doorIndex].Center with { Z = 3 * Fix64.Scale } }; break;
            case "thin-sweep":
                player = player with { Half = player.Half with { X = Fix64.Scale / 64 } };
                boxes[obstacleIndex] = boxes[obstacleIndex] with { Center = boxes[obstacleIndex].Center with { X = 33 * (Fix64.Scale / 8) }, HalfExtents = boxes[obstacleIndex].HalfExtents with { X = Fix64.Scale / 32 } }; break;
            case "id-tie": boxes.Add(boxes[doorIndex] with { Id = EntityId.Parse("10000000-0000-4000-8000-000000000010"), Kind = "obstacle", Name = "Earliest ID tie" }); break;
            case "timeout": break;
            default: throw new CourseValidationException("COURSE_FIXTURE_VARIANT");
        }
        return CourseWriting.StrictUtf8.GetBytes(CourseWriting.Source(new CourseScene(basis.Revision, basis.SceneId, player, boxes, "")));
    }
    private static byte[] InputSource(IEnumerable<CourseInput> steps) => CourseWriting.StrictUtf8.GetBytes(CourseWriting.Json(writer =>
    {
        writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 1); writer.WriteString("rule", CourseSchema.Rule);
        writer.WriteString("numericContract", Fix64.ContractId); writer.WriteString("tickDeltaRaw", CourseSchema.TickDeltaRaw.ToString(CourseWriting.Invariant));
        writer.WriteStartArray("steps"); foreach (var input in steps)
        { writer.WriteStartObject(); writer.WriteString("deltaX", Fix64.FromRaw(input.DeltaX).ToString()); writer.WriteString("deltaZ", Fix64.FromRaw(input.DeltaZ).ToString()); writer.WriteEndObject(); }
        writer.WriteEndArray(); writer.WriteEndObject();
    }) + "\n");
    private static bool Endpoints(IReadOnlyList<CourseState> states, CourseInputTape input, Vec3Raw initial)
    {
        // Independent integer sum of the represented inputs; no Fix64 arithmetic or simulation helper.
        Int128 x = initial.X; Int128 z = initial.Z;
        for (var index = 1; index < states.Count; index++)
        {
            x += input.Steps[index - 1].DeltaX; z += input.Steps[index - 1].DeltaZ;
            var state = states[index]; var y = (Int128)initial.Y - (state.Status == "FALL" ? Fix64.Scale : 0);
            if (state.Tick != index || state.Player.X != x || state.Player.Y != y || state.Player.Z != z ||
                (index < states.Count - 1 && state.Status != "RUNNING")) return false;
        }
        return true;
    }
    private static Vec3Raw ParseRaw(CourseRawPosition position)
    {
        long Parse(string text) => long.TryParse(text, NumberStyles.AllowLeadingSign, CourseWriting.Invariant, out var value) && value.ToString(CourseWriting.Invariant) == text
            ? value : throw new CourseValidationException("COURSE_FIXTURE_RAW");
        return new(Parse(position.X), Parse(position.Y), Parse(position.Z));
    }
    private static bool Equal(IReadOnlyList<CourseState> a, IReadOnlyList<CourseState> b) => a.Count == b.Count && a.Zip(b).All(pair => pair.First.CanonicalJson == pair.Second.CanonicalJson && pair.First.Sha256 == pair.Second.Sha256);
    private static CourseStateView[] Views(IEnumerable<CourseState> states) => states.Select(state => new CourseStateView(state.Tick.ToString(CourseWriting.Invariant), state.CanonicalJson, state.Sha256)).ToArray();
    private static void SaveRun(string path, byte[] source, byte[] input, IReadOnlyList<CourseState> states)
    {
        Directory.CreateDirectory(Path.Combine(path, "states")); File.WriteAllBytes(Path.Combine(path, "source.jsonc"), source); File.WriteAllBytes(Path.Combine(path, "input.json"), input);
        foreach (var state in states) File.WriteAllText(Path.Combine(path, "states", state.Tick.ToString("D4", CourseWriting.Invariant) + ".json"), state.CanonicalJson, CourseWriting.StrictUtf8);
        File.WriteAllText(Path.Combine(path, "canonical-ir.json"), CourseCompiler.RequireScene(CourseWriting.StrictUtf8.GetString(source)).CanonicalJson, CourseWriting.StrictUtf8);
        var result = new CourseRunReport { Success = true, Status = states[^1].Status, SourceSha256 = CourseWriting.Hash(source),
            InputSha256 = CourseWriting.Hash(input), States = Views(states) };
        File.WriteAllText(Path.Combine(path, "result.json"), JsonSerializer.Serialize(result, CourseReportJsonContext.Default.CourseRunReport) + "\n", CourseWriting.StrictUtf8);
    }
    private static void WriteCommand(string directory, string name, CourseCommandResult result) => File.WriteAllText(Path.Combine(directory, name), JsonSerializer.Serialize(result, CourseReportJsonContext.Default.CourseCommandResult) + "\n", CourseWriting.StrictUtf8);
    public static void NewDirectory(string directory)
    { if (File.Exists(directory) || Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any()) throw new IOException("Course output must be new or empty."); Directory.CreateDirectory(directory); }
    private static CourseArtifactMetadata[] BuildArtifacts()
    {
        var artifacts = new List<CourseArtifactMetadata>();
        foreach (var name in new[] { "Engine.Cli.dll", "Engine.Course.dll", "Engine.Core.dll", "Engine.Contracts.dll", "Engine.Cli.exe" })
        { var path = Path.Combine(AppContext.BaseDirectory, name); if (File.Exists(path)) artifacts.Add(new(name, CourseWriting.Hash(File.ReadAllBytes(path)))); }
        return artifacts.ToArray();
    }
    private static void RejectionChecks(string output, byte[] original, byte[] inputOriginal, string patch, List<CourseCheck> checks)
    {
        var scene = CourseWriting.StrictUtf8.GetString(original); var input = CourseWriting.StrictUtf8.GetString(inputOriginal);
        void RejectScene(string id, string value, string code)
        {
            var compiled = CourseCompiler.Compile(value); var actual = compiled.Diagnostics.FirstOrDefault()?.Code ?? "accepted";
            checks.Add(new(id, !compiled.Success && actual == code, actual, code));
        }
        void RejectInput(string id, string value, string code)
        {
            var actual = "accepted"; try { _ = CourseCompiler.CompileInput(value); } catch (CourseValidationException error) { actual = error.Code; }
            checks.Add(new(id, actual == code, actual, code));
        }
        RejectScene("reject-schema", scene.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2", StringComparison.Ordinal), "COURSE_VERSION");
        RejectScene("reject-format", scene.Replace("course-3d-v1", "course-3d-v2", StringComparison.Ordinal), "COURSE_CONTRACT");
        RejectScene("reject-unknown", scene.Replace("\"format\":", "\"a/b~\":0,\"format\":", StringComparison.Ordinal), "COURSE_UNKNOWN");
        RejectScene("reject-duplicate-property", scene.Replace("\"revision\": \"7\"", "\"revision\":\"7\",\"revision\":\"7\"", StringComparison.Ordinal), "COURSE_DUPLICATE");
        RejectScene("reject-duplicate-id", scene.Replace("10000000-0000-4000-8000-000000000012", "10000000-0000-4000-8000-000000000011", StringComparison.Ordinal), "COURSE_ID_DUPLICATE");
        RejectScene("reject-noncanonical-id", scene.Replace("10000000-0000-4000-8000-000000000011", "10000000-0000-4000-8000-00000000001A", StringComparison.Ordinal), "COURSE_ID");
        RejectScene("reject-unicode-high", scene.Replace("\"Player\"", "\"\\uD800\"", StringComparison.Ordinal), "COURSE_UNICODE");
        RejectScene("reject-unicode-low", scene.Replace("\"Player\"", "\"\\uDC00\"", StringComparison.Ordinal), "COURSE_UNICODE");
        RejectScene("reject-unicode-property", scene.Replace("\"format\":", "\"\\uD800\":0,\"format\":", StringComparison.Ordinal), "COURSE_UNICODE");
        RejectScene("reject-raw64-number", scene.Replace("\"revision\": \"7\"", "\"revision\":7", StringComparison.Ordinal), "COURSE_TYPE");
        RejectScene("reject-float-number", scene.Replace("\"x\": \"-6\"", "\"x\":-6.0", StringComparison.Ordinal), "COURSE_TYPE");
        RejectScene("reject-decimal-exponent", scene.Replace("\"x\": \"-6\"", "\"x\":\"-6e0\"", StringComparison.Ordinal), "COURSE_DECIMAL");
        RejectScene("reject-missing", scene.Replace("\"format\": \"course-3d-v1\",", "", StringComparison.Ordinal), "COURSE_REQUIRED");
        RejectScene("reject-half-range", scene.Replace("\"z\": \"0.375\"", "\"z\":\"0\"", StringComparison.Ordinal), "COURSE_HALF_RANGE");
        RejectScene("reject-reference-unknown", scene.Replace("\"format\":", "\"reference\":\"10000000-0000-4000-8000-000000000099\",\"format\":", StringComparison.Ordinal), "COURSE_UNKNOWN");
        RejectScene("reject-size", new string(' ', CourseSchema.MaximumSourceBytes + 1), "COURSE_SIZE");
        var liftScene = CourseCompiler.RequireScene(scene);
        var liftBoxes = liftScene.Boxes.Select(box => box.Kind == "door" ? box with { Center = box.Center with { Y = Fix64.FromInt64(2147483646).Raw } } : box).ToArray();
        var closedLiftSource = CourseWriting.Source(new CourseScene(liftScene.Revision, liftScene.SceneId, liftScene.Player, liftBoxes, ""));
        checks.Add(new("closed-door-large-y-valid", CourseCompiler.Compile(closedLiftSource).Success, CourseCompiler.Compile(closedLiftSource).Success.ToString(), "True"));
        var openLiftSource = CourseWriting.Source(new CourseScene(liftScene.Revision, liftScene.SceneId, liftScene.Player,
            liftBoxes.Select(box => box.Kind == "door" ? box with { Open = true } : box), ""));
        RejectScene("reject-open-door-display-overflow", openLiftSource, "COURSE_GEOMETRY_RANGE");
        var liftFile = Path.Combine(output, "negative-door-lift.jsonc"); File.WriteAllText(liftFile, closedLiftSource, CourseWriting.StrictUtf8);
        var liftOriginal = File.ReadAllBytes(liftFile); var liftPatch = CourseCommands.Patch(liftFile, patch);
        checks.Add(new("patch-display-overflow-all-bytes-held", !liftPatch.Success && liftPatch.Diagnostics.FirstOrDefault()?.Code == "COURSE_GEOMETRY_RANGE" &&
            liftOriginal.AsSpan().SequenceEqual(File.ReadAllBytes(liftFile)), liftPatch.Diagnostics.FirstOrDefault()?.Code ?? liftPatch.Status, "COURSE_GEOMETRY_RANGE"));
        RejectInput("reject-input-float", input.Replace("\"deltaX\": \"0.25\"", "\"deltaX\":0.25", StringComparison.Ordinal), "COURSE_TYPE");
        RejectInput("reject-input-range", input.Replace("\"deltaX\": \"0.25\"", "\"deltaX\":\"0.5\"", StringComparison.Ordinal), "COURSE_INPUT_RANGE");
        RejectInput("reject-input-nonfinite", input.Replace("\"deltaX\": \"0.25\"", "\"deltaX\":\"NaN\"", StringComparison.Ordinal), "COURSE_DECIMAL");
        RejectInput("reject-input-y", input.Replace("\"deltaX\":", "\"deltaY\":\"0\",\"deltaX\":", StringComparison.Ordinal), "COURSE_UNKNOWN");
        RejectInput("reject-input-rule", input.Replace("kinematic-course-v1", "kinematic-course-v2", StringComparison.Ordinal), "COURSE_CONTRACT");
        RejectInput("reject-input-dt", input.Replace("71582788", "71582789", StringComparison.Ordinal), "COURSE_RULE");
        RejectInput("reject-input-count-max", CourseWriting.StrictUtf8.GetString(InputSource(Enumerable.Repeat(new CourseInput(0, 0), 601))), "COURSE_COUNT");
        RejectInput("reject-input-count-zero", CourseWriting.StrictUtf8.GetString(InputSource([])), "COURSE_COUNT");
        var locale = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var invariant = CourseCompiler.RequireScene(scene);
            checks.Add(new("locale-independent-course", invariant.CanonicalJson == liftScene.CanonicalJson, invariant.Sha256, liftScene.Sha256));
        }
        finally { CultureInfo.CurrentCulture = locale; }
        var validUnicode = CourseCompiler.Compile(scene.Replace("\"Player\"", "\"Player \\uD83D\\uDE00\"", StringComparison.Ordinal));
        checks.Add(new("valid-unicode-pair", validUnicode.Success, validUnicode.Success.ToString(), "True"));
        var file = Path.Combine(output, "negative-course.jsonc"); File.WriteAllBytes(file, original);
        void RejectPatch(string id, string candidate, string code)
        {
            var before = File.ReadAllBytes(file); var result = CourseCommands.Patch(file, candidate);
            var actual = result.Diagnostics.FirstOrDefault()?.Code ?? result.Status;
            checks.Add(new(id, !result.Success && actual == code && before.AsSpan().SequenceEqual(File.ReadAllBytes(file)), actual, code));
        }
        RejectPatch("patch-conflict", patch.Replace("\"expectedRevision\": \"7\"", "\"expectedRevision\":\"6\"", StringComparison.Ordinal), "COURSE_REVISION_CONFLICT");
        RejectPatch("patch-scope", patch.Replace(CourseSchema.BridgeIdText, "10000000-0000-4000-8000-000000000099", StringComparison.Ordinal), "COURSE_PATCH_SCOPE");
        RejectPatch("patch-partial-invalid", patch.Replace("\"value\": true", "\"value\":\"true\"", StringComparison.Ordinal), "COURSE_TYPE");
        RejectPatch("patch-half-range", patch.Replace("\"value\": \"1.5\"", "\"value\":\"2.5\"", StringComparison.Ordinal), "COURSE_BRIDGE_RANGE");
        RejectPatch("patch-changed-limit", patch.Replace("\"maximumChangedEntities\": 2", "\"maximumChangedEntities\":1", StringComparison.Ordinal), "COURSE_PATCH_CHANGED_LIMIT");
        var dry = CourseCommands.Patch(file, patch.Replace("\"dryRun\": false", "\"dryRun\":true", StringComparison.Ordinal));
        checks.Add(new("patch-dry-run-byte-held", dry.Success && dry.Status == "dry-run" && original.AsSpan().SequenceEqual(File.ReadAllBytes(file)), dry.Status, "dry-run"));
        var noOp = CourseCommands.Patch(file, patch.Replace("\"value\": \"1.5\"", "\"value\":\"0.375\"", StringComparison.Ordinal).Replace("\"value\": true", "\"value\":false", StringComparison.Ordinal));
        checks.Add(new("patch-no-op-byte-held", noOp.Success && noOp.Status == "unchanged" && noOp.CurrentRevision == "7" && original.AsSpan().SequenceEqual(File.ReadAllBytes(file)), noOp.Status, "unchanged"));
        using (var ownership = new FileStream(file + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) RejectPatch("patch-writer-lock", patch, "COURSE_WRITER_LOCK");
        if (OperatingSystem.IsWindows())
        {
            var attributes = File.GetAttributes(file); try { File.SetAttributes(file, attributes | FileAttributes.ReadOnly); RejectPatch("patch-save-failure", patch, "COURSE_SAVE_FAILED"); }
            finally { File.SetAttributes(file, attributes); }
        }
        var applied = CourseCommands.Patch(file, patch); var candidateBytes = File.ReadAllBytes(file);
        var conflict = CourseCommands.Restore(file, original, "8", new string('0', 64));
        checks.Add(new("restore-hash-conflict-held", !conflict.Success && conflict.Diagnostics.FirstOrDefault()?.Code == "COURSE_SOURCE_CONFLICT" && candidateBytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)), conflict.Status, "rejected"));
        var revConflict = CourseCommands.Restore(file, original, "7", CourseWriting.Hash(candidateBytes));
        checks.Add(new("restore-revision-conflict-held", !revConflict.Success && revConflict.Diagnostics.FirstOrDefault()?.Code == "COURSE_REVISION_CONFLICT" && candidateBytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)), revConflict.Status, "rejected"));
        var badBackup = CourseCommands.Restore(file, Encoding.UTF8.GetBytes("{}"), "8", CourseWriting.Hash(candidateBytes));
        checks.Add(new("restore-invalid-original-held", !badBackup.Success && candidateBytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)), badBackup.Status, "rejected"));
        var nullHash = CourseCommands.Restore(file, original, "8", null);
        checks.Add(new("restore-null-hash-held", !nullHash.Success && nullHash.Diagnostics.FirstOrDefault()?.Code == "COURSE_HASH" && candidateBytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)), nullHash.Status, "rejected"));
        var inputFile = Path.Combine(output, "negative-input.json"); File.WriteAllBytes(inputFile, inputOriginal);
        var session = new CourseSession(file, inputFile); session.Play(); session.Step(); var prior = session.State; var priorScene = session.Scene;
        File.WriteAllText(inputFile, "{}", CourseWriting.StrictUtf8); var rejected = false;
        try { session.Reload(); } catch (CourseValidationException) { rejected = true; }
        checks.Add(new("reload-invalid-input-held", rejected && ReferenceEquals(session.State, prior) && ReferenceEquals(session.Scene, priorScene) && session.IsPlaying, rejected.ToString(), "True"));
        File.WriteAllBytes(inputFile, inputOriginal); session.Pause(); var paused = session.State;
        checks.Add(new("pause-advance-inert", !session.Advance() && ReferenceEquals(paused, session.State), session.State.Sha256, paused.Sha256));
        checks.Add(new("negative-preconditions-applied", applied.Success, applied.Status, "applied"));
        void OverflowHeld(string id, CoursePlayer player)
        {
            var overflowFile = Path.Combine(output, id + ".jsonc");
            var overflowSource = CourseWriting.StrictUtf8.GetBytes(CourseWriting.Source(new CourseScene(liftScene.Revision, liftScene.SceneId, player, liftScene.Boxes, "")));
            File.WriteAllBytes(overflowFile, overflowSource);
            var overflowSession = new CourseSession(overflowFile, inputFile); overflowSession.Play();
            var stateBefore = overflowSession.State; var sceneBefore = overflowSession.Scene; var overflow = false;
            try { overflowSession.Step(); } catch (OverflowException) { overflow = true; }
            checks.Add(new(id, overflow && ReferenceEquals(overflowSession.State, stateBefore) && ReferenceEquals(overflowSession.Scene, sceneBefore) &&
                overflowSession.State.Tick == 0 && overflowSession.IsPlaying && overflowSource.AsSpan().SequenceEqual(File.ReadAllBytes(overflowFile)), overflow.ToString(), "True"));
        }
        OverflowHeld("step-x-overflow-held", liftScene.Player with { Initial = liftScene.Player.Initial with { X = long.MaxValue - Fix64.Scale / 4 + 1 }, Half = liftScene.Player.Half with { X = Fix64.Scale / 8 } });
        OverflowHeld("step-fall-y-overflow-held", liftScene.Player with { Initial = liftScene.Player.Initial with { Y = long.MinValue + Fix64.Scale / 4 }, Half = liftScene.Player.Half with { Y = Fix64.Scale / 8 } });
    }
}

public sealed record CourseScenarioManifest(int SchemaVersion, string SuiteVersion, string Scene, string Input, string Patch, string BridgePatch, CourseCaseFixture[] Cases);
public sealed record CourseCaseFixture(string Id, string Variant, string Input, string ExpectedStatus, int ExpectedTick, CourseRawPosition ExpectedPositionRaw, string? ExpectedFailureEntityId);
public sealed record CourseRawPosition(string X, string Y, string Z);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 32)]
[JsonSerializable(typeof(CourseCommandResult))]
[JsonSerializable(typeof(CourseRunReport))]
[JsonSerializable(typeof(CourseScenarioReport))]
[JsonSerializable(typeof(CourseScenarioManifest))]
[JsonSerializable(typeof(CourseCheck))]
public partial class CourseReportJsonContext : JsonSerializerContext;
