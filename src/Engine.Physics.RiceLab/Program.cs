using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;
using Engine.Rendering.Vulkan;
using Engine.Core.Jobs;

namespace Engine.Physics.Lab;

internal sealed record RiceOptions(int Grains, string Output, string Shaders, double CaptureSeconds,
    bool ExitAfterCapture, bool Paused, bool AutoToss, int CheckTicks, string? Snapshot, RiceSolverMode Solver, int Workers,
    RiceCollisionShape Shape, bool ShapeExplicit, int? FixedHz, RiceBowlMotionProfile? Motion, RiceAdaptiveSolverProfile? AdaptiveProfile);
internal sealed record RiceCapturedFrame(string File, long Tick, double WallSeconds, string RgbaSha256);
internal sealed record RiceRunSummary(string Contract, string Runtime, int Grains, double UnitMetres, long Tick,
    double SimulationSeconds, double WallSeconds, double MeanStepMilliseconds, double MaximumStepMilliseconds,
    double DiscardedWallSeconds, int RenderedFrames, int Width, int Height, bool Visible, string? Failure,
    RiceCapturedFrame[] Captures, long[] TossInputTicks, int Substeps, int Contacts, int CandidatePairs,
    long MaximumPairPenetrationRaw, long MaximumBowlPenetrationRaw, int MaximumEscapedGrains, int PeakAirborneGrains,
    string Solver, string SimulationContract, string Shape, int Workers = 1, int LocalGroups = 0, int BodyIntegrations = 0,
    int PredictionRestarts = 0, int JobPhases = 0, int JobBatches = 0, int PositionRepairs = 0,
    int FixedTicksPerSecond = 64, double BudgetMilliseconds = 15.625, string BowlMotionProfile = "Continuous",
    string AdaptiveSolverProfile = "Compatible");

[JsonSerializable(typeof(RiceRunSummary))]
internal partial class RiceJson : JsonSerializerContext { }

internal static class Program
{
    internal static bool AutoToss(RiceGrainWorld world) => world.Tick == 2L * world.FixedTicksPerSecond || world.Tick == 4L * world.FixedTicksPerSecond;
    private static int Main(string[] args)
    {
        try
        {
            if (args.Contains("--help", StringComparer.Ordinal))
            {
                Console.WriteLine("Rice Lab: --shaders <directory> --output <new-directory> [--grains 256|512|1000] [--solver adaptive|ccd|sphere|local|persistent|cached|legacy] [--shape capsule|sphere (sphere/ccd/adaptive defaults to sphere)] [--workers 1..8 (local)] [--fixed-hz 50|64 (adaptive sphere; new default 50)] [--bowl-motion aligned|continuous (new 50 default aligned)] [--adaptive-profile compatible|refined (default compatible; refined requires adaptive sphere 50 aligned)] [--load <rice.bin>] [--auto-toss] [--capture-seconds 8] [--exit-after-capture] [--paused] [--check-ticks 512]\nSpace: pause/run | N: one Tick | R: reset | T: toss | Left/Right: orbit | Up/Down: zoom | Esc: close");
                return 0;
            }
            string[] switches = ["--exit-after-capture", "--paused", "--auto-toss"];
            var allowed = new HashSet<string>(["--shaders", "--output", "--grains", "--solver", "--shape", "--workers", "--load", "--capture-seconds", "--check-ticks", "--fixed-hz", "--bowl-motion", "--adaptive-profile", .. switches], StringComparer.Ordinal);
            var flags = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < args.Length; i++)
            {
                string key = args[i];
                if (!allowed.Contains(key)) throw new ArgumentException("Unknown argument: " + key);
                string value = "true";
                if (!switches.Contains(key, StringComparer.Ordinal))
                {
                    if (++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Missing value: " + key);
                    value = args[i];
                }
                if (!flags.TryAdd(key, value)) throw new ArgumentException("Duplicate argument: " + key);
            }
            string Read(string key, string fallback) => flags.GetValueOrDefault(key, fallback);
            string selectedSolver = Read("--solver", "adaptive");
            string selectedShape = Read("--shape", selectedSolver is "sphere" or "ccd" or "adaptive" ? "sphere" : "capsule");
            var options = new RiceOptions(int.Parse(Read("--grains", "1000"), CultureInfo.InvariantCulture),
                Path.GetFullPath(Read("--output", Path.Combine("artifacts", "physics-rice-lab", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)))),
                Path.GetFullPath(Read("--shaders", ".")), double.Parse(Read("--capture-seconds", "0"), CultureInfo.InvariantCulture),
                flags.ContainsKey("--exit-after-capture"), flags.ContainsKey("--paused"), flags.ContainsKey("--auto-toss"),
                int.Parse(Read("--check-ticks", "0"), CultureInfo.InvariantCulture),
                flags.TryGetValue("--load", out string? snapshot) ? Path.GetFullPath(snapshot) : null,
                selectedSolver switch { "cached" => RiceSolverMode.CachedContacts, "legacy" => RiceSolverMode.Legacy,
                    "persistent" => RiceSolverMode.PersistentContacts, "local" => RiceSolverMode.LocalContacts,
                    "sphere" => RiceSolverMode.SphereContacts, "ccd" => RiceSolverMode.SphereCcd,
                    "adaptive" => RiceSolverMode.SphereAdaptive, _ => throw new ArgumentException("RICE_SOLVER_OPTION") },
                int.Parse(Read("--workers", "1"), CultureInfo.InvariantCulture),
                selectedShape switch { "capsule" => RiceCollisionShape.Capsule, "sphere" => RiceCollisionShape.Sphere,
                    _ => throw new ArgumentException("RICE_SHAPE_OPTION") }, flags.ContainsKey("--shape"),
                flags.TryGetValue("--fixed-hz", out string? rate) ? int.Parse(rate, CultureInfo.InvariantCulture) : null,
                flags.TryGetValue("--bowl-motion", out string? motion) ? motion switch
                { "aligned" => RiceBowlMotionProfile.TickAligned50, "continuous" => RiceBowlMotionProfile.Continuous,
                    _ => throw new ArgumentException("RICE_BOWL_MOTION_OPTION") } : null,
                flags.TryGetValue("--adaptive-profile", out string? adaptiveProfile) ? adaptiveProfile switch
                { "compatible" => RiceAdaptiveSolverProfile.Compatible, "refined" => RiceAdaptiveSolverProfile.Refined,
                    _ => throw new ArgumentException("RICE_ADAPTIVE_PROFILE_OPTION") } : null);
            if (options.Grains is not (256 or 512 or 1000) || options.CaptureSeconds is < 0 or > 30 || !double.IsFinite(options.CaptureSeconds)
                || options.CheckTicks is < 0 or > 4096 || options.ExitAfterCapture && options.CaptureSeconds <= 0)
                throw new ArgumentException("RICE_OPTIONS");
            if ((options.Solver is RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive) && options.Shape != RiceCollisionShape.Sphere)
                throw new ArgumentException("RICE_SPHERE_SOLVER_SHAPE_OPTION");
            if (options.Workers is < 1 or > 8 || options.Workers != 1 && options.Solver != RiceSolverMode.LocalContacts)
                throw new ArgumentException("RICE_WORKERS_OPTION");
            using var scheduler = options.Solver == RiceSolverMode.LocalContacts ? new JobScheduler(options.Workers) : null;
            if (Directory.Exists(options.Output) || File.Exists(options.Output)) throw new IOException("Use a new output directory: " + options.Output);
            RiceGrainWorld world;
            if (options.Snapshot is not null)
            {
                if (new FileInfo(options.Snapshot).Length > RiceGrainWorld.MaximumSnapshotBytes) throw new ArgumentException("RICE_SNAPSHOT_LENGTH");
                byte[] bytes = File.ReadAllBytes(options.Snapshot);
                if (flags.ContainsKey("--solver"))
                    world = options.ShapeExplicit ? RiceGrainWorld.Load(bytes, options.Solver, options.Shape) : RiceGrainWorld.Load(bytes, options.Solver);
                else
                {
                    world = RiceGrainWorld.Load(bytes);
                    if (options.ShapeExplicit && world.CollisionShape != options.Shape) world = RiceGrainWorld.Load(bytes, world.SolverMode, options.Shape);
                    options = options with { Solver = world.SolverMode, Shape = world.CollisionShape };
                }
                if (world.Count != options.Grains) throw new ArgumentException("RICE_SNAPSHOT_GRAIN_COUNT");
            }
            else
            {
                int hz = options.FixedHz ?? (options.Solver == RiceSolverMode.SphereAdaptive ? 50 : 64);
                world = new RiceGrainWorld(options.Grains, options.Solver, options.Shape, hz,
                    options.Motion ?? (hz == 50 ? RiceBowlMotionProfile.TickAligned50 : RiceBowlMotionProfile.Continuous),
                    options.AdaptiveProfile ?? RiceAdaptiveSolverProfile.Compatible);
            }
            if (options.FixedHz is not null && world.FixedTicksPerSecond != options.FixedHz) throw new ArgumentException("RICE_SNAPSHOT_FIXED_RATE");
            if (options.Motion is not null && world.BowlMotionProfile != options.Motion) throw new ArgumentException("RICE_SNAPSHOT_BOWL_MOTION");
            if (options.AdaptiveProfile is not null && world.AdaptiveSolverProfile != options.AdaptiveProfile) throw new ArgumentException("RICE_SNAPSHOT_ADAPTIVE_PROFILE");
            Directory.CreateDirectory(options.Output);
            if (options.CheckTicks > 0) return Check(world, options, scheduler);
            var paths = new ForwardShaderPaths(Path.Combine(options.Shaders, "forward.vert.spv"), Path.Combine(options.Shaders, "forward.frag.spv"),
                Path.Combine(options.Shaders, "shadow.vert.spv"), Path.Combine(options.Shaders, "ui.vert.spv"), Path.Combine(options.Shaders, "ui.frag.spv"),
                Path.Combine(options.Shaders, "forward.frag.spv.reflection.json"));
            string build = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Engine.Physics.RiceLab.dll"))));
            using var window = new RiceWindow(world, paths, build, options, scheduler); window.Run();
            return window.Failure is null ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    internal static void Advance(RiceGrainWorld world, bool toss, JobScheduler? scheduler)
    { if (scheduler is null) world.Step(toss); else world.StepJobs(scheduler, toss); }

    private static int Check(RiceGrainWorld world, RiceOptions options, JobScheduler? scheduler)
    {
        var wall = Stopwatch.StartNew(); double total = 0, maximum = 0; long maxPair = 0, maxBowl = 0; int escaped = 0, airborne = 0;
        string? failure = null; var tosses = new List<long>(); int completed = 0;
        for (int i = 0; i < options.CheckTicks; i++)
        {
            bool toss = options.AutoToss && AutoToss(world); long start = Stopwatch.GetTimestamp(); long before = world.Tick;
            try { Advance(world, toss, scheduler); } catch (Exception error) { failure = error.Message; break; }
            completed++; if (toss) tosses.Add(before);
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds; total += elapsed; maximum = Math.Max(maximum, elapsed);
            var actual = world.LastStatistics; maxPair = Math.Max(maxPair, actual.MaximumPairPenetrationRaw);
            maxBowl = Math.Max(maxBowl, actual.MaximumBowlPenetrationRaw); escaped = Math.Max(escaped, actual.EscapedGrains); airborne = Math.Max(airborne, actual.AirborneGrains);
        }
        var stats = world.LastStatistics;
        var result = new RiceRunSummary("physics-rice-lab-v2", "CoreCLR", world.Count, .01, world.Tick, world.Tick / (double)world.FixedTicksPerSecond, wall.Elapsed.TotalSeconds,
            completed == 0 ? 0 : total / completed, maximum, 0, 0, 0, 0, false, failure, [], tosses.ToArray(), stats.Substeps, stats.Contacts,
            stats.CandidatePairs, maxPair, maxBowl, escaped, airborne, world.SolverMode.ToString(), world.SimulationContract, world.CollisionShape.ToString(),
            options.Workers, stats.LocalGroups, stats.BodyIntegrations, stats.PredictionRestarts, stats.JobPhases, stats.JobBatches, stats.PositionRepairs,
            world.FixedTicksPerSecond, 1000d / world.FixedTicksPerSecond, world.BowlMotionProfile.ToString(), world.AdaptiveSolverProfile.ToString());
        File.WriteAllText(Path.Combine(options.Output, "summary.json"), JsonSerializer.Serialize(result, RiceJson.Default.RiceRunSummary));
        Console.WriteLine($"Rice: {result.Grains} grains / Tick {result.Tick} / {(failure ?? "accepted")}");
        return failure is null ? 0 : 1;
    }
}
