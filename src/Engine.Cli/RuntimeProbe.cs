using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Engine.Commands;
using Engine.Contracts;
using Engine.Simulation;

namespace Engine.Cli;

internal static class RuntimeProbe
{
    internal static RuntimeProbeReport Run(string fixturePath, string output)
    {
        var report = new RuntimeProbeReport { FixtureSha256 = RuntimeExperiment.Hash(File.ReadAllBytes(fixturePath)) };
        try
        {
            RuntimeFixture fixture = JsonSerializer.Deserialize(SceneCommands.ReadText(fixturePath, 65536), CliJsonContext.Default.RuntimeFixture)!;
            if (fixture.SchemaVersion != 1 || fixture.Cases.Length is < 1 or > 128 ||
                fixture.Cases.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != fixture.Cases.Length)
                throw new InvalidDataException("Invalid runtime fixture version/count/duplicate id.");
            string root = Path.GetDirectoryName(Path.GetFullPath(fixturePath))!;
            string sourcePath = Path.GetFullPath(Path.Combine(root, fixture.Scene));
            if (!sourcePath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Scene fixture path escapes its directory.");
            byte[] source = RuntimeExperiment.ReadBytes(sourcePath); SceneIr scene = RuntimeExperiment.Compile(source);
            foreach (RuntimeCase item in fixture.Cases)
            {
                if (item.Id.Length is < 1 or > 64 || item.Id.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
                    throw new InvalidDataException("Runtime case id requires a filesystem-safe ASCII name.");
                var session = new RuntimeSession(scene); EntityId first = scene.Entities[0].Id;
                session.Select(first);
                EntityHandle handle = session.SelectedRuntime!.Handle;
                var values = new RuntimeEditValues(item.Position, item.Velocity, item.Radius);
                bool extra = true;
                if (item.Kind == "stale-reset") session.Reset();
                if (item.Kind == "reset-roundtrip")
                {
                    extra = session.Edit(first.ToString(), "0", new("-2", "1.25", "0.25")).Success;
                    session.Play(); session.Reset();
                    BodyState restored = session.SelectedRuntime!; AuthoringEntityIr savedEntity = session.SelectedSaved!;
                    extra &= session.Tick == 0 && !session.IsPlaying && restored.PositionRaw == savedEntity.PositionRaw &&
                        restored.VelocityRaw == savedEntity.VelocityRaw && restored.RadiusRaw == savedEntity.RadiusRaw && restored.Handle != handle;
                }
                if (item.Kind.StartsWith("reload-", StringComparison.Ordinal)) session.Play();
                CanonicalWorldState before = session.CaptureState(); bool playing = session.IsPlaying; EntityId? selected = session.Selection;
                RuntimeEditResult result;
                switch (item.Kind)
                {
                    case "edit": result = session.Edit(item.Entity, item.ExpectedTick, values); break;
                    case "stale-reset":
                    case "reset-roundtrip": result = session.Edit(item.Entity, item.ExpectedTick, values, handle); break;
                    case "wrong-target-handle":
                        result = session.Edit(item.Entity, item.ExpectedTick, values, session.QueryCanonical()[1].Handle); break;
                    case "reload-invalid":
                    case "reload-null":
                    case "reload-unsupported":
                        try
                        {
                            SceneIr? replacement = item.Kind switch
                            {
                                "reload-null" => null,
                                "reload-unsupported" => new SceneIr(2, 8, scene.SceneId, scene.NumericContract, scene.Entities),
                                _ => new SceneIr(1, 8, scene.SceneId, scene.NumericContract,
                                    scene.Entities.Select(e => e.Id == first ? e with { RadiusRaw = 0, Name = "Invalid" } : e))
                            };
                            session.Reload(replacement!);
                            result = Direct(true, [], session.CaptureState());
                        }
                        catch (WorldValidationException e) { result = Direct(false, [new(e.Code, "", e.Code)], session.CaptureState()); }
                        catch (ArgumentNullException) { result = Direct(false, [new("ARGUMENT_NULL", "", "ARGUMENT_NULL")], session.CaptureState()); }
                        break;
                    case "world-readonly-guard":
                    case "world-pending-preserved":
                        var world = new DeterministicWorld(scene); world.TryGetHandle(first, out EntityHandle worldHandle);
                        if (item.Kind == "world-pending-preserved")
                            world.QueueCreate(new(EntityId.Parse("20000000-0000-4000-8000-000000000003"), "Pending", 0, 0, 4294967296, null));
                        before = world.CaptureState();
                        try
                        {
                            if (item.Kind == "world-readonly-guard")
                                world.ExecuteReadOnlySystem(w => w.EditRuntime(worldHandle, 0, new(PositionRaw: -8589934592)));
                            else world.EditRuntime(worldHandle, 0, new(PositionRaw: -8589934592));
                            result = Direct(true, [], world.CaptureState());
                        }
                        catch (WorldValidationException e) { result = Direct(false, [new(e.Code, "", e.Code)], world.CaptureState()); }
                        extra &= item.Kind != "world-pending-preserved" || world.PendingCount == 1 && world.Count == 2;
                        break;
                    default: throw new InvalidDataException("Unknown runtime case kind: " + item.Kind);
                }
                if (item.Kind.StartsWith("reload-", StringComparison.Ordinal)) result.Handler = "Engine.Commands.RuntimeSession.Reload";
                if (item.Kind.StartsWith("world-", StringComparison.Ordinal)) result.Handler = "Engine.Simulation.DeterministicWorld.EditRuntime";
                CanonicalWorldState after = result.State;
                using JsonDocument state = JsonDocument.Parse(after.CanonicalJson);
                JsonElement body = state.RootElement.GetProperty("slots").EnumerateArray().Single(e => e.GetProperty("alive").GetBoolean() && e.GetProperty("id").GetString() == first.ToString());
                string position = body.GetProperty("positionRaw").GetString()!, velocity = body.GetProperty("velocityRaw").GetString()!, radius = body.GetProperty("radiusRaw").GetString()!;
                bool preserved = before.CanonicalJson == after.CanonicalJson && before.Sha256 == after.Sha256;
                bool saved = ReferenceEquals(scene, session.SavedScene) && session.SavedScene.Revision == 7;
                bool controls = session.IsPlaying == playing && session.Selection == selected;
                bool sourcePreserved = source.AsSpan().SequenceEqual(RuntimeExperiment.ReadBytes(sourcePath));
                bool diagnostics = result.Diagnostics.Select(d => d.Code).SequenceEqual(item.ExpectedDiagnosticCodes, StringComparer.Ordinal);
                bool passed = result.Status == item.ExpectedStatus && result.Success == (item.ExpectedStatus == "applied") && diagnostics &&
                    preserved == item.StatePreserved && saved && controls && sourcePreserved && extra && position == item.ExpectedPositionRaw &&
                    velocity == item.ExpectedVelocityRaw && radius == item.ExpectedRadiusRaw && after.Tick == 0 && OnlyTargetMotionChanged(before, after, first);
                string caseOutput = Path.Combine(output, item.Id); Directory.CreateDirectory(caseOutput);
                File.WriteAllBytes(Path.Combine(caseOutput, "before-state.json"), Encoding.UTF8.GetBytes(before.CanonicalJson));
                File.WriteAllBytes(Path.Combine(caseOutput, "state.json"), Encoding.UTF8.GetBytes(after.CanonicalJson));
                File.WriteAllText(Path.Combine(caseOutput, "result.json"), JsonSerializer.Serialize(result, CliJsonContext.Default.RuntimeEditResult) + "\n");
                report.Observations.Add(new(item.Id, passed, result.Status, result.Diagnostics.Select(d => d.Code).ToArray(), preserved,
                    saved, controls, sourcePreserved, before.Sha256, after.Sha256, position, velocity, radius));
            }
            report.PassedCases = report.Observations.Count(o => o.Passed); report.FailedCases = report.Observations.Count - report.PassedCases;
            report.Status = report.FailedCases == 0 ? "passed" : "failed";
        }
        catch (Exception e) { report.Status = "failed"; report.Failure = e.GetType().Name + ": " + e.Message; }
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, CliJsonContext.Default.RuntimeProbeReport) + "\n");
        return report;
    }
    private static bool OnlyTargetMotionChanged(CanonicalWorldState before, CanonicalWorldState after, EntityId target)
    {
        using JsonDocument previous = JsonDocument.Parse(before.CanonicalJson), current = JsonDocument.Parse(after.CanonicalJson);
        foreach (JsonProperty property in previous.RootElement.EnumerateObject())
            if (property.Name != "slots" && property.Value.GetRawText() != current.RootElement.GetProperty(property.Name).GetRawText()) return false;
        JsonElement oldSlots = previous.RootElement.GetProperty("slots"), newSlots = current.RootElement.GetProperty("slots");
        if (oldSlots.GetArrayLength() != newSlots.GetArrayLength()) return false;
        for (int i = 0; i < oldSlots.GetArrayLength(); i++)
        {
            JsonElement oldSlot = oldSlots[i], newSlot = newSlots[i];
            bool edited = oldSlot.GetProperty("alive").GetBoolean() && oldSlot.GetProperty("id").GetString() == target.ToString();
            foreach (JsonProperty property in oldSlot.EnumerateObject())
            {
                if (edited && property.Name is "positionRaw" or "velocityRaw" or "radiusRaw") continue;
                if (property.Value.GetRawText() != newSlot.GetProperty(property.Name).GetRawText()) return false;
            }
        }
        return true;
    }
    private static RuntimeEditResult Direct(bool success, AuthoringDiagnostic[] diagnostics, CanonicalWorldState state) => new()
    { Success = success, Status = success ? "applied" : "rejected", State = state, CurrentTick = state.Tick.ToString(CultureInfo.InvariantCulture), SavedRevision = "7", Diagnostics = diagnostics };
}
internal sealed class RuntimeFixture
{
    public required int SchemaVersion { get; set; }
    public required string Scene { get; set; }
    public required RuntimeCase[] Cases { get; set; }
}
internal sealed class RuntimeCase
{
    public required string Id { get; set; }
    public required string Kind { get; set; }
    public required string Entity { get; set; }
    public required string ExpectedTick { get; set; }
    public required string? Position { get; set; }
    public required string? Velocity { get; set; }
    public required string? Radius { get; set; }
    public required string ExpectedStatus { get; set; }
    public required string[] ExpectedDiagnosticCodes { get; set; }
    public required bool StatePreserved { get; set; }
    public required string ExpectedPositionRaw { get; set; }
    public required string ExpectedVelocityRaw { get; set; }
    public required string ExpectedRadiusRaw { get; set; }
}
internal sealed record RuntimeObservation(string Id, bool Passed, string Status, string[] DiagnosticCodes, bool StatePreserved,
    bool SavedScenePreserved, bool SessionControlsPreserved, bool SourceBytesPreserved, string BeforeStateSha256, string StateSha256,
    string PositionRaw, string VelocityRaw, string RadiusRaw);
internal sealed class RuntimeProbeReport
{
    public string Event { get; set; } = "engine.runtime.probe";
    public string SuiteVersion { get; set; } = "w10-runtime-separation-probe-v1";
    public string Status { get; set; } = "failed";
    public string Mode { get; set; } = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    public string RuntimeVersion { get; set; } = Environment.Version.ToString();
    public string Architecture { get; set; } = RuntimeInformation.ProcessArchitecture.ToString();
    public string RuntimeIdentifier { get; set; } = RuntimeInformation.RuntimeIdentifier;
    public string FixtureSha256 { get; set; } = "";
    public int PassedCases { get; set; }
    public int FailedCases { get; set; }
    public List<RuntimeObservation> Observations { get; set; } = [];
    public string? Failure { get; set; }
}
