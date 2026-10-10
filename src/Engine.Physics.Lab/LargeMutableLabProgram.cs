using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Jobs;
using Engine.Development;
using Engine.Rendering.Vulkan;
using Samples.PhysicsMutable;

namespace Engine.Physics.Lab;

internal sealed record LargeMutableLabReport(string Status, string Runtime, int ProcessId, string BuildHash, string Profile, string Recipe,
    int Workers, string LogLevel, long Tick, long PhysicsTick, int Bodies, int Backlog, long UiEvents, long DiscardedUiEvents,
    LabUiEvent[] Events, LabCheck[] Checks, LargeMutableLabWindowObservation? Window, string? Failure, string Scope);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(LargeMutableLabReport))]
[JsonSerializable(typeof(DevelopmentEntity[]))]
internal partial class LargeMutableLabJson : JsonSerializerContext;

internal static class LargeMutableLabProgram
{
    internal static bool Handles(string[] args) => args.Any(a => a is "--large-mutable-show" or "--large-mutable-gpu-smoke" or "--large-mutable-verify"
        or "LargeMutable1000" or "LargeMutable4000");
    internal static int Run(string[] args)
    {
        string? output = null, shaders = null, snapshot = null;
        bool show = false, smoke = false, verify = false, profileExplicit = false;
        var profile = PhysicsLargeMutableProfile.Large1000;
        PhysicsLargeMutableRecipe? recipe = null; int? initial = null; int workers = 4;
        var logLevel = DevelopmentLogLevel.Test;
        try
        {
            for (int i = 0; i < args.Length; i++) switch (args[i])
            {
                case "--large-mutable-show": case "--show": show = true; break;
                case "--large-mutable-gpu-smoke": smoke = true; break;
                case "--large-mutable-verify": verify = true; break;
                case "--output": output = Value(args, ref i); break;
                case "--shaders": shaders = Value(args, ref i); break;
                case "--snapshot": snapshot = Value(args, ref i); break;
                case "--scenario": profileExplicit = true; profile = Value(args, ref i) switch { "LargeMutable1000" => PhysicsLargeMutableProfile.Large1000, "LargeMutable4000" => PhysicsLargeMutableProfile.Large4000, _ => throw new ArgumentException("Unknown large scenario.") }; break;
                case "--large-profile": profileExplicit = true; profile = Value(args, ref i) switch { "large1000" => PhysicsLargeMutableProfile.Large1000, "large4000" => PhysicsLargeMutableProfile.Large4000, _ => throw new ArgumentException("Unknown large profile.") }; break;
                case "--large-recipe": recipe = Value(args, ref i) switch { "Burst" => PhysicsLargeMutableRecipe.Burst, "NaturalSleep" => PhysicsLargeMutableRecipe.NaturalSleep, _ => throw new ArgumentException("Unknown large recipe.") }; break;
                case "--large-initial-count": initial = int.Parse(Value(args, ref i), CultureInfo.InvariantCulture); break;
                case "--workers": workers = int.Parse(Value(args, ref i), CultureInfo.InvariantCulture); break;
                case "--log-level": logLevel = DevelopmentLogging.Parse(Value(args, ref i)); break;
                default: throw new ArgumentException("Unknown large Lab option: " + args[i]);
            }
            if (output is null || (show ? 1 : 0) + (smoke ? 1 : 0) + (verify ? 1 : 0) != 1 || !verify && shaders is null || workers is <1 or >32)
                throw new ArgumentException("Large Lab requires one --large-mutable-show|--large-mutable-gpu-smoke|--large-mutable-verify, --output, and GPU shaders. Workers 1..32.");
            output = Path.GetFullPath(output);
            if (Directory.Exists(output)) throw new ArgumentException("Output must be new."); Directory.CreateDirectory(output);
        }
        catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
        string runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
        string build = DevelopmentFormat.Hash(string.Join('\n', Directory.EnumerateFiles(AppContext.BaseDirectory)
            .Where(p => Path.GetExtension(p) is ".dll" or ".exe" or ".json").Order(StringComparer.Ordinal)
            .Select(p => Path.GetFileName(p) + ":" + DevelopmentFormat.Hash(File.ReadAllBytes(p)))));
        string? failure = null; LargeMutableLabWindowObservation? observation = null; var checks = new List<LabCheck>();
        var logging = new ProductionLabLogging(output!, logLevel);
        using var jobs = new JobScheduler(workers);
        LargeMutableLabSession? session = null;
        try
        {
            PhysicsLargeMutableGame game;
            if (snapshot is not null)
            {
                var info = new FileInfo(Path.GetFullPath(snapshot));
                if (info.Length is <228 or >PhysicsLargeMutableGame.MaximumSaveBytes) throw new InvalidDataException("LARGE_MUTABLE_LAB_SAVE_SIZE");
                game = PhysicsLargeMutableGame.FromSave(File.ReadAllBytes(info.FullName));
                if (profileExplicit && game.SelectedProfile != profile || recipe is { } specified && game.Recipe != specified) throw new DevelopmentException("LARGE_MUTABLE_GAME_RESTORE_PROFILE");
                profile = game.SelectedProfile;
            }
            else game = new(profile, recipe ?? PhysicsLargeMutableRecipe.Burst, initial ?? (verify ? 4 : null));
            session = new(game); session.UseJobs(jobs);
            if (verify)
            {
                var copy = session.Fork(); session.Execute("step"); copy.Execute("step");
                Check(checks, "large-lab-fork-fixed-step", session.Save().AsSpan().SequenceEqual(copy.Save()), "Caller-owned Jobs and complete Game authority agree after one manual fixed Step.");
                var loaded = PhysicsLargeMutableGame.FromSave(session.Save());
                Check(checks, "large-lab-current-load", loaded.Save().AsSpan().SequenceEqual(session.Save()) && loaded.DisplayPredecessorToken is null,
                    "LMUTGM01 preserves current authority; loaded presentation starts without a delta predecessor.");
                VerifyCaptureTransaction(checks, session, build);
                var view = new PhysicsLargeMutablePresentation(build);
                using var frame = view.Prepare(session.Game, session.Commitment(build), checked((long)session.Game.SceneEpoch));
                Check(checks, "large-lab-render-budget", frame.Frame.Scene.Instances.Length == session.Game.BodyCount + 1 && frame.Frame.Scene.Instances.Length <= 4096,
                    "One instance per Body plus the Plane fits the existing renderer budget."); frame.Commit();
                var loop = new DevelopmentFixedStepLoop(64, 64, 8); loop.Reset(0); var offered = loop.Advance(64);
                Check(checks, "large-lab-bounded-clock", offered.StepCount == 8 && offered.DiscardedElapsedSeconds > 0, "A long wall-time gap offers at most eight fixed Steps.");
                File.WriteAllBytes(Path.Combine(output!, "latest.lmutgame"), session.Save()); WriteInspect(Path.Combine(output!, "inspect.json"), session.Game);
            }
            else
            {
                var paths = Paths(shaders!);
                using var window = new LargeMutableLabWindow(paths, session, build, output!, logging);
                if (show) { window.Run(); window.SaveLatest(); window.Dispose(); observation = window.Observation(); }
                else
                {
                    observation = window.Smoke();
                    Check(checks, "large-lab-visible-vulkan", observation.WasVisible && observation.WindowHandle != 0 && observation.PaintCalls > 0 && observation.GpuRgbaSha256.Length == 64,
                        "Visible Win32 controls paint actual Vulkan readback.");
                }
                Check(checks, "large-lab-release", observation.Resources.Live == 0 && observation.Resources.AllocationBytes == 0 && observation.Resources.Created == observation.Resources.Destroyed,
                    "Normal Close releases all staged renderer owners.");
            }
        }
        catch (Exception error) { failure = error.ToString(); Console.Error.WriteLine(failure); }
        var report = new LargeMutableLabReport(failure is null ? "passed" : "failed", runtime, Environment.ProcessId, build,
            session?.Game.Profile ?? profile.ToString(), session?.Game.Recipe.ToString() ?? recipe?.ToString() ?? "Burst", workers, logLevel.ToString().ToLowerInvariant(),
            session?.Game.Tick ?? 0, session?.Game.PhysicsTick ?? 0, session?.Game.BodyCount ?? 0, session?.Game.BacklogCount ?? 0, logging.TotalEvents, logging.DiscardedEvents,
            logging.Events.ToArray(), checks.ToArray(), observation, failure,
            "Explicit Large World/ECS/Mutable Game; independent LMUTGM01 current saves. Fixed 64Hz bounded catchup/manual Step, full-lifetime commands, opaque derived projection proof, staged Commit. Win32/GDI presents Vulkan readback, not direct GPU Present. CPU/GPU focused coverage does not certify 64Hz throughput or all targets.");
        File.WriteAllText(Path.Combine(output!, show ? "run-summary.json" : "report.json"), JsonSerializer.Serialize(report, LargeMutableLabJson.Default.LargeMutableLabReport) + "\n");
        return failure is null ? 0 : 1;
    }
    internal static void WriteInspect(string path, PhysicsLargeMutableGame game) => File.WriteAllText(path,
        JsonSerializer.Serialize(game.Inspect(), LargeMutableLabJson.Default.DevelopmentEntityArray) + "\n");
    private static string Value(string[] args, ref int index) => ++index < args.Length ? args[index] : throw new ArgumentException("Missing option value.");
    private static void Check(List<LabCheck> checks, string name, bool accepted, string detail)
    { checks.Add(new(name, accepted, detail)); if (!accepted) throw new InvalidOperationException(name); }
    private static ForwardShaderPaths Paths(string directory) => new(Path.Combine(directory, "forward.vert.spv"), Path.Combine(directory, "forward.frag.spv"),
        Path.Combine(directory, "shadow.vert.spv"), Path.Combine(directory, "ui.vert.spv"), Path.Combine(directory, "ui.frag.spv"), Path.Combine(directory, "forward.frag.spv.reflection.json"));
    private static void VerifyCaptureTransaction(List<LabCheck> checks, LargeMutableLabSession owner, string build)
    {
        byte[] held = owner.Save(); var token = owner.Game.DisplayToken; bool paused = owner.Paused;
        var isolated = new FixtureCapture(true, true); bool refused = false;
        try { LargeMutableLabCapture.Apply(owner, candidate => { candidate.Pause(!paused); candidate.Execute("step"); }, build, (_, _, _) => isolated); }
        catch (LabCaptureExchangeException error) { refused = !error.Uncertain; }
        Check(checks, "large-lab-isolated-failure-held", refused && isolated.Disposed && held.AsSpan().SequenceEqual(owner.Save())
            && ReferenceEquals(token, owner.Game.DisplayToken) && paused == owner.Paused,
            "An isolated failed capture disposes the candidate and keeps complete Game bytes, display token and pause.");
        var shared = new FixtureCapture(false, true); bool uncertain = false;
        try { LargeMutableLabCapture.Apply(owner, candidate => candidate.Execute("step"), build, (_, _, _) => shared); }
        catch (LabCaptureExchangeException error) { uncertain = error.Uncertain; }
        Check(checks, "large-lab-shared-failure-uncertain", uncertain && shared.Disposed && held.AsSpan().SequenceEqual(owner.Save())
            && ReferenceEquals(token, owner.Game.DisplayToken), "A touched shared capture keeps authority and reports the restart boundary.");
        var reference = owner.Fork(); reference.Execute("step"); bool oldAtCommit = false;
        var success = new FixtureCapture(true, false) { OnCommit = () => oldAtCommit = held.AsSpan().SequenceEqual(owner.Save()) && ReferenceEquals(token, owner.Game.DisplayToken) };
        LargeMutableLabCapture.Apply(owner, candidate => candidate.Execute("step"), build, (_, _, _) => success);
        Check(checks, "large-lab-commit-before-adoption", oldAtCommit && success.Disposed && reference.Save().AsSpan().SequenceEqual(owner.Save())
            && !ReferenceEquals(token, owner.Game.DisplayToken), "Capture Commit runs while the old Game is held; only afterward does the complete successful candidate publish.");
    }
    private sealed class FixtureCapture(bool isolated, bool fail) : IDevelopmentCaptureCandidate
    {
        public bool Isolated => isolated;
        public bool Disposed { get; private set; }
        internal Action? OnCommit { get; init; }
        public byte[] Capture() => fail ? throw new InvalidDataException("fixture-capture-failure") : new byte[256 * 256 * 4];
        public void Commit() => OnCommit?.Invoke();
        public void Dispose() => Disposed = true;
    }
}
