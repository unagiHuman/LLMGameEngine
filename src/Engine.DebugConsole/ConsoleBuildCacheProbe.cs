using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Development;

namespace Engine.DebugConsole;

internal sealed record ConsoleBuildMeasurement(string Name, double Milliseconds, bool? CacheHit, string Output, string Runner);
internal sealed record ConsoleBuildCheck(string Name, bool Passed);
internal sealed record ConsoleBuildProbeReport(string Status, string Runtime, string Project,
    ConsoleBuildMeasurement[] Measurements, ConsoleBuildCheck[] Checks, string? Failure);
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(ConsoleBuildProbeReport))]
internal partial class ConsoleBuildProbeJson : JsonSerializerContext;

/// <summary>CPU verification of the actual Console builders, independent of the window and GPU.</summary>
internal static class ConsoleBuildCacheProbe
{
    internal static int Run(string[] args)
    {
        string Value(string name) { int at = Array.IndexOf(args, name); return at >= 0 && at + 1 < args.Length ? args[at + 1] : throw new ArgumentException(name); }
        string root = Path.GetFullPath(Value("--root")), project = Path.GetFullPath(Value("--project")), output = Path.GetFullPath(Value("--output")), runtime = Value("--runtime");
        bool gravity = args.Contains("--gravity", StringComparer.Ordinal), integration = args.Contains("--integration", StringComparer.Ordinal), warmOnly = args.Contains("--warm-only", StringComparer.Ordinal);
        if (Directory.Exists(output) || File.Exists(output) || runtime is not ("CoreCLR" or "NativeAOT")) throw new ArgumentException("A new output and supported runtime are required.");
        Directory.CreateDirectory(output); var measurements = new List<ConsoleBuildMeasurement>(); var checks = new List<ConsoleBuildCheck>(); string? failure = null;
        void Check(string name, bool passed) { checks.Add(new(name, passed)); if (!passed) throw new InvalidOperationException(name); }
        try
        {
            string parent = Path.GetDirectoryName(project)!;
            string logic = gravity ? "GravityGateGoalRule.cs" : File.Exists(Path.Combine(parent, "PhysicsMutableControllerLogic.cs")) ? "PhysicsMutableControllerLogic.cs" : File.Exists(Path.Combine(parent, "PhysicsMutableLogic.cs")) ? "PhysicsMutableLogic.cs" : "PhysicsWalkLogic.cs";
            string source = File.ReadAllText(Path.Combine(parent, logic));
            string changed = gravity ? source.Replace("12884901888L", "17179869184L", StringComparison.Ordinal) : source.Replace("stateRaw + deltaRaw", "stateRaw + deltaRaw * 2", StringComparison.Ordinal);
            Check("fixture-has-real-code-change", changed != source);
#if ENABLE_GAME_DEVELOPMENT
            DevelopmentBuild? general = gravity ? new(new(root, Path.Combine(root, ".tools", "dotnet", "dotnet.exe"), project, runtime, "", "", "", output, new string('0', 40), true)) : null;
#else
            if (gravity) throw new InvalidOperationException("Gravity verification requires EnableGameDevelopment=true.");
#endif
            string Build(string name, string? candidate)
            {
                string directory = Path.Combine(output, name); var timer = Stopwatch.StartNew(); string runner; bool? hit = null;
#if ENABLE_GAME_DEVELOPMENT
                if (general is not null)
                {
                    var attempt = general.Build(candidate).GetAwaiter().GetResult(); directory = Path.GetDirectoryName(attempt.Project) is { } stage ? Path.GetDirectoryName(stage)! : directory;
                    if (attempt.Status != "passed") throw new DevelopmentException(attempt.Diagnostic ?? "Probe build failed."); runner = attempt.Runner; hit = attempt.CacheHit;
                }
                else
#endif
                    runner = PhysicsDevelopmentBuild.Build(root, project, runtime, directory, candidate);
                timer.Stop(); string receipt = Path.Combine(directory, "build-cache.json");
                if (hit is null && File.Exists(receipt)) hit = JsonSerializer.Deserialize(File.ReadAllBytes(receipt), ConsoleBuildCacheJson.Default.ConsoleBuildCacheResult)?.CacheHit;
                measurements.Add(new(name, timer.Elapsed.TotalMilliseconds, hit, directory, runner)); Check(name + "-runner-exists", File.Exists(runner)); return runner;
            }
            Build("initial", null);
            if (!warmOnly)
            {
                Build("same", null);
                if (gravity)
                {
                    bool emptyRejected = false; try { Build("empty", ""); } catch (DevelopmentException) { emptyRejected = true; }
                    Check("empty-override-does-not-reuse-default-source", emptyRejected);
                }
                Build("changed", changed);
                bool rejected = false; try { Build("invalid", "#error expected cache probe failure\n"); } catch (DevelopmentException) { rejected = true; }
                Check("invalid-source-rejected", rejected); Build("retry", changed);
                if (integration && !gravity)
                {
                    using var controller = new PhysicsDevelopmentController(root, project, runtime, Path.Combine(output, "controller"), null, controllerProfile: logic == "PhysicsMutableControllerLogic.cs");
                    int pid = controller.Client.Process.Id; byte[] before = PhysicsDevelopmentController.GameBytes(controller.Client.Current.State); long epoch = controller.Client.Reply.SimEpoch;
                    controller.Reload(changed);
                    Check("real-reload-changes-process-and-epoch", controller.Client.Process.Id != pid && controller.Client.Reply.SimEpoch == epoch + 1);
                    Check("real-reload-preserves-complete-game", before.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(controller.Client.Current.State)));
                    pid = controller.Client.Process.Id; before = PhysicsDevelopmentController.GameBytes(controller.Client.Current.State);
                    rejected = false; try { controller.Reload("#error expected controller build failure\n"); } catch (DevelopmentException) { rejected = true; }
                    Check("failed-reload-keeps-live-runner-and-game", rejected && controller.Client.Process.Id == pid && !controller.Client.Process.HasExited && before.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(controller.Client.Current.State)));
                    controller.Client.Send("step"); before = PhysicsDevelopmentController.GameBytes(controller.Client.Current.State); epoch = controller.Client.Reply.SimEpoch;
                    controller.Reload(changed);
                    Check("retry-adopts-new-process-with-complete-game", controller.Client.Process.Id != pid && controller.Client.Reply.SimEpoch == epoch + 1 && before.AsSpan().SequenceEqual(PhysicsDevelopmentController.GameBytes(controller.Client.Current.State)));
                    Check("retry-source-identity-exact", DevelopmentOwner.SourceOf(controller.Client.Current.State) == changed);
                    controller.Close();
                }
            }
        }
        catch (Exception error) { failure = error.ToString(); }
        var report = new ConsoleBuildProbeReport(failure is null ? "passed" : "failed", runtime, project, measurements.ToArray(), checks.ToArray(), failure);
        string json = JsonSerializer.Serialize(report, ConsoleBuildProbeJson.Default.ConsoleBuildProbeReport); File.WriteAllText(Path.Combine(output, "report.json"), json + "\n"); Console.WriteLine(json);
        return failure is null ? 0 : 1;
    }
}
