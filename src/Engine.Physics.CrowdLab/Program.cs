using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Core.Jobs;
using Engine.Rendering.Vulkan;

namespace Engine.Physics.Lab;

internal sealed record CrowdOptions(int Ragdolls, int Boxes, int Workers, int Substeps, string Output,
    string Shaders, double CaptureSeconds, bool ExitAfterCapture, bool Paused, int CheckTicks);
internal sealed record CrowdCapturedFrame(string File, long Tick, double WallSeconds, string RgbaSha256);
internal sealed record CrowdRunSummary(string Contract, string Runtime, int Ragdolls, int Boxes, int Bodies, int Joints,
    int Workers, int Substeps, int VelocityIterations, long Tick, double SimulationSeconds, double WallSeconds,
    double MeanStepMilliseconds, double MaximumStepMilliseconds, double DiscardedWallSeconds,
    int RenderedFrames, int Width, int Height, bool Visible, string? Failure, CrowdCapturedFrame[] Captures,
    int RecoveryTicks = 0, int RecoveryAttempts = 0, int MaximumEffectiveSubsteps = 0, int MaximumEffectiveIterations = 0);

[JsonSerializable(typeof(CrowdRunSummary))]
internal partial class CrowdJson : JsonSerializerContext { }

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Contains("--help", StringComparer.Ordinal))
            {
                Console.WriteLine("Crowd Lab: --shaders <directory> --output <new-directory> [--ragdolls 16] [--boxes 128] [--workers 4] [--substeps 1|2|4|8] [--capture-seconds 8] [--exit-after-capture] [--paused] [--check-ticks 512]\nSpace: pause/run | N: one Tick | R: reset | Left/Right: orbit | Up/Down: zoom | Esc: close");
                return 0;
            }
            string Read(string key, string fallback)
            {
                int index = Array.IndexOf(args, key);
                if (index < 0) return fallback;
                if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Missing value: " + key);
                return args[index + 1];
            }
            var allowed = new HashSet<string>(StringComparer.Ordinal) { "--shaders", "--output", "--ragdolls", "--boxes", "--workers", "--substeps", "--capture-seconds", "--exit-after-capture", "--paused", "--check-ticks" };
            for (int i = 0; i < args.Length; i++)
            {
                if (!allowed.Contains(args[i])) throw new ArgumentException("Unknown argument: " + args[i]);
                if (args[i] is not ("--exit-after-capture" or "--paused")) i++;
            }
            int Int(string key, int value) => int.Parse(Read(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture)), System.Globalization.CultureInfo.InvariantCulture);
            var options = new CrowdOptions(Int("--ragdolls", 16), Int("--boxes", 128), Int("--workers", 4), Int("--substeps", 1),
                Path.GetFullPath(Read("--output", Path.Combine("artifacts", "physics-crowd-lab", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")))),
                Path.GetFullPath(Read("--shaders", ".")),
                double.Parse(Read("--capture-seconds", "0"), System.Globalization.CultureInfo.InvariantCulture),
                args.Contains("--exit-after-capture", StringComparer.Ordinal), args.Contains("--paused", StringComparer.Ordinal), Int("--check-ticks", 0));
            if (options.Ragdolls is < 1 or > 128 || options.Boxes is < 0 or > 1024 || options.Ragdolls * 15 + options.Boxes + 144 > 4096
                || options.Workers is < 1 or > 32 || options.CaptureSeconds is < 0 or > 30 || !double.IsFinite(options.CaptureSeconds)
                || options.CheckTicks is < 0 or > 4096 || options.ExitAfterCapture && options.CaptureSeconds <= 0)
                throw new ArgumentException("CROWD_OPTIONS");
            if (Directory.Exists(options.Output) || File.Exists(options.Output)) throw new IOException("Use a new output directory: " + options.Output);
            var scene = new CrowdScene(options.Ragdolls, options.Boxes, options.Substeps);
            Directory.CreateDirectory(options.Output);
            using var jobs = new JobScheduler(options.Workers);
            if (options.CheckTicks > 0) return Check(scene, jobs, options);
            var paths = new ForwardShaderPaths(Path.Combine(options.Shaders, "forward.vert.spv"), Path.Combine(options.Shaders, "forward.frag.spv"),
                Path.Combine(options.Shaders, "shadow.vert.spv"), Path.Combine(options.Shaders, "ui.vert.spv"), Path.Combine(options.Shaders, "ui.frag.spv"), Path.Combine(options.Shaders, "forward.frag.spv.reflection.json"));
            string build = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Engine.Physics.CrowdLab.dll"))));
            using var window = new CrowdWindow(scene, jobs, paths, build, options);
            window.Run();
            return window.Failure is null ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static int Check(CrowdScene scene, JobScheduler jobs, CrowdOptions options)
    {
        var wall = Stopwatch.StartNew(); double total = 0, maximum = 0; string? failure = null;
        int recoveryTicks = 0, recoveryAttempts = 0, maximumSubsteps = 0, maximumIterations = 0;
        for (int i = 0; i < options.CheckTicks; i++)
        {
            long start = Stopwatch.GetTimestamp();
            try { scene.Step(jobs); }
            catch (Exception error) { failure = error.Message; break; }
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds; total += elapsed; maximum = Math.Max(maximum, elapsed);
            var actual = scene.World.LastStatistics;
            if (actual.RecoveryRetryCount > 0) recoveryTicks++;
            recoveryAttempts += actual.RecoveryRetryCount;
            maximumSubsteps = Math.Max(maximumSubsteps, actual.Substeps); maximumIterations = Math.Max(maximumIterations, actual.VelocityIterations);
        }
        var result = new CrowdRunSummary("physics-crowd-lab-v2", "CoreCLR", scene.RagdollCount, scene.BoxCount, scene.BodyCount, scene.JointCount,
            options.Workers, options.Substeps, scene.World.Settings.VelocityIterations, scene.World.Tick, scene.World.Tick / 64d, wall.Elapsed.TotalSeconds,
            scene.World.Tick == 0 ? 0 : total / scene.World.Tick, maximum, 0, 0, 0, 0, false, failure, [],
            recoveryTicks, recoveryAttempts, maximumSubsteps, maximumIterations);
        File.WriteAllText(Path.Combine(options.Output, "summary.json"), JsonSerializer.Serialize(result, CrowdJson.Default.CrowdRunSummary));
        Console.WriteLine($"Crowd: {result.Ragdolls} ragdolls + {result.Boxes} boxes / Tick {result.Tick} / {(failure ?? "accepted")}");
        return failure is null ? 0 : 1;
    }
}
