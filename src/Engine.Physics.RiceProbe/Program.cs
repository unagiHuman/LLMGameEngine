using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics;
using Engine.Physics.Grains;
using Engine.Core.Numerics.Prototypes;
using Engine.Core.Jobs;

internal sealed record RiceCostWindow(string Phase, int Ticks, double MeanMilliseconds, double P50Milliseconds,
    double P95Milliseconds, double MaximumMilliseconds, int OverBudgetTicks, double AllocatedBytesPerTick);
internal sealed record RiceProfileTick(long Tick, bool Toss, double StepMilliseconds, RiceGrainTimings Timings, RiceGrainStatistics Work);
internal sealed record RiceProfilePhase(string Phase, int Ticks, double TotalMilliseconds, double MeanMilliseconds,
    double P50Milliseconds, double P95Milliseconds, double MaximumMilliseconds);
internal sealed record RiceProbeResult(string Contract, int Grains, long Tick, long StartTick, int Warmup, string Solver, string Shape, string Packing, string? Failure, RiceCostWindow[] Windows,
    double MaximumPairPenetrationMillimetres, double MaximumBowlPenetrationMillimetres, int MaximumContacts,
    int MaximumPairs, int MaximumSubsteps, int MaximumPositionIterations, int RetryTicks,
    int MaximumAirborneGrains, int MaximumEscapedGrains, bool? ReplayExact, bool? LoadExact,
    double OracleMaximumPairMillimetres, double OracleMaximumBowlMillimetres, string SaveSha256, int SaveBytes,
    int ReplayTicks = 0, int LoadSuffixTicks = 0, bool? NegativeAndCopyChecks = null,
    int MaximumPairTests = 0, int MaximumVelocitySolves = 0, int MaximumGeometryChecks = 0, int MaximumRefinementPasses = 0,
    int MaximumManifoldRefreshes = 0, int MaximumWarmStartedContacts = 0, int MaximumReusedManifolds = 0, int MaximumPersistentContacts = 0,
    int Workers = 1, int MaximumLocalGroups = 0, int MaximumBodyIntegrations = 0, int MaximumPredictionRestarts = 0,
    int MaximumJobPhases = 0, int MaximumJobBatches = 0, int MaximumPositionRepairs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RiceProfileTick[]? ProfileTicks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RiceProfilePhase[]? ProfilePhases = null,
    int FixedTicksPerSecond = 64, double BudgetMilliseconds = 15.625, string BowlMotionProfile = "Continuous",
    string AdaptiveSolverProfile = "Compatible");
[JsonSerializable(typeof(RiceProbeResult))]
internal partial class RiceJson : JsonSerializerContext { }

internal static partial class Program
{
    private static double Float(long raw) => (double)raw / Fix64.Scale;
    private static Vector3 Vector(PhysicsVector3 v) => new((float)Float(v.XRaw), (float)Float(v.YRaw), (float)Float(v.ZRaw));
    private static int Main(string[] args)
    {
        string[] switches = ["--identity", "--static", "--profile", "--local-fixtures", "--sphere-fixtures", "--ccd-fixtures", "--adaptive-fixtures", "--preparation-fixtures", "--current-prediction-fixtures", "--support-tracking-fixtures", "--tangent-packing-fixtures", "--support-roster-fixtures", "--projection-fixtures", "--ccd-diagnostics", "--grid-simd-fixtures", "--support-union-fixtures", "--round-carry-fixtures", "--fixed50-fixtures", "--aligned50-fixtures", "--refined-fixtures"];
        var allowed = new HashSet<string>(["--grains", "--ticks", "--output", "--solver", "--shape", "--packing", "--workers", "--load", "--warmup", "--fixed-hz", "--bowl-motion", "--adaptive-profile", .. switches], StringComparer.Ordinal);
        var flags = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i], value = "true";
            if (!allowed.Contains(key)) throw new ArgumentException("Unknown argument: " + key);
            if (!switches.Contains(key, StringComparer.Ordinal))
            {
                if (++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Missing value: " + key);
                value = args[i];
            }
            if (!flags.TryAdd(key, value)) throw new ArgumentException("Duplicate argument: " + key);
        }
        string Read(string key, string fallback) => flags.GetValueOrDefault(key, fallback);
        int count = int.Parse(Read("--grains", "256"), CultureInfo.InvariantCulture), ticks = int.Parse(Read("--ticks", "384"), CultureInfo.InvariantCulture);
        int warmup = int.Parse(Read("--warmup", "0"), CultureInfo.InvariantCulture);
        RiceSolverMode solver = Read("--solver", "cached") switch
        { "legacy" => RiceSolverMode.Legacy, "cached" => RiceSolverMode.CachedContacts, "persistent" => RiceSolverMode.PersistentContacts,
            "local" => RiceSolverMode.LocalContacts, "sphere" => RiceSolverMode.SphereContacts,
            "ccd" => RiceSolverMode.SphereCcd, "adaptive" => RiceSolverMode.SphereAdaptive, _ => throw new ArgumentException("RICE_SOLVER_OPTION") };
        RiceCollisionShape shape = Read("--shape", "capsule") switch
        { "capsule" => RiceCollisionShape.Capsule, "sphere" => RiceCollisionShape.Sphere, _ => throw new ArgumentException("RICE_SHAPE_OPTION") };
        RiceAdaptiveSolverProfile adaptiveProfile = Read("--adaptive-profile", "compatible") switch
        { "compatible" => RiceAdaptiveSolverProfile.Compatible, "refined" => RiceAdaptiveSolverProfile.Refined,
            _ => throw new ArgumentException("RICE_ADAPTIVE_PROFILE_OPTION") };
        if (adaptiveProfile == RiceAdaptiveSolverProfile.Refined
            && flags.Keys.Any(k => k.EndsWith("-fixtures", StringComparison.Ordinal) && k != "--refined-fixtures"))
            throw new ArgumentException("RICE_ADAPTIVE_PROFILE_FIXTURE_OPTIONS");
        if ((solver is RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive) && (shape != RiceCollisionShape.Sphere || !flags.ContainsKey("--shape")))
            throw new ArgumentException("RICE_SPHERE_SOLVER_SHAPE_OPTION");
        string packing = Read("--packing", "original");
        if (packing is not ("original" or "matched") || packing == "matched" && flags.ContainsKey("--load")) throw new ArgumentException("RICE_PACKING_OPTION");
        int workers = int.Parse(Read("--workers", "1"), CultureInfo.InvariantCulture);
        if (workers is < 1 or > 8 || workers != 1 && solver != RiceSolverMode.LocalContacts) throw new ArgumentException("RICE_WORKERS_OPTION");
        using var scheduler = solver == RiceSolverMode.LocalContacts ? new JobScheduler(workers) : null;
        string output = Path.GetFullPath(Read("--output", "artifacts/physics-rice/probe-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
        if (Directory.Exists(output) || File.Exists(output) || ticks is < 1 or > 4096 || warmup is < 0 or > 256)
            throw new ArgumentException("New output, 1..4096 ticks and 0..256 warmup required.");
        bool identity = flags.ContainsKey("--identity"), moving = !flags.ContainsKey("--static"), profile = flags.ContainsKey("--profile");
        bool ccdDiagnostics = flags.ContainsKey("--ccd-diagnostics");
        if (ccdDiagnostics && solver != RiceSolverMode.SphereCcd) throw new ArgumentException("RICE_CCD_DIAGNOSTIC_OPTIONS");
        if (ccdDiagnostics && (flags.ContainsKey("--ccd-fixtures") || flags.ContainsKey("--sphere-fixtures") || flags.ContainsKey("--local-fixtures")))
            throw new ArgumentException("RICE_CCD_DIAGNOSTIC_OPTIONS");
        if (flags.ContainsKey("--refined-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || flags.Keys.Any(k => k.EndsWith("-fixtures", StringComparison.Ordinal) && k != "--refined-fixtures"))
                throw new ArgumentException("RICE_REFINED_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output); return RunRefinedFixtures(output);
        }
        if (flags.ContainsKey("--aligned50-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || flags.Keys.Any(k => k.EndsWith("-fixtures", StringComparison.Ordinal) && k != "--aligned50-fixtures"))
                throw new ArgumentException("RICE_ALIGNED50_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output); return RunAligned50Fixtures(output);
        }
        if (flags.ContainsKey("--fixed50-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || flags.Keys.Any(k => k.EndsWith("-fixtures", StringComparison.Ordinal) && k != "--fixed50-fixtures"))
                throw new ArgumentException("RICE_FIXED50_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output); return RunFixed50Fixtures(output);
        }
        if (flags.ContainsKey("--support-union-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || ccdDiagnostics || flags.Keys.Any(k => k.EndsWith("-fixtures", StringComparison.Ordinal) && k != "--support-union-fixtures"))
                throw new ArgumentException("RICE_SUPPORT_UNION_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output); return RunAdaptiveSupportUnionFixtures(output);
        }
        if (flags.ContainsKey("--round-carry-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || flags.Keys.Any(k => k.EndsWith("-fixtures", StringComparison.Ordinal) && k != "--round-carry-fixtures"))
                throw new ArgumentException("RICE_ROUND_CARRY_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output); return RunRoundCarryFixtures(output);
        }
        if (flags.ContainsKey("--grid-simd-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || flags.Keys.Any(k => k.EndsWith("-fixtures", StringComparison.Ordinal) && k != "--grid-simd-fixtures"))
                throw new ArgumentException("RICE_GRID_TARGET_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output); return RunGridSimdFixtures(output);
        }
        if (flags.ContainsKey("--projection-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || ccdDiagnostics || flags.ContainsKey("--local-fixtures") || flags.ContainsKey("--sphere-fixtures") || flags.ContainsKey("--ccd-fixtures") || flags.ContainsKey("--adaptive-fixtures") || flags.ContainsKey("--preparation-fixtures") || flags.ContainsKey("--current-prediction-fixtures") || flags.ContainsKey("--support-tracking-fixtures") || flags.ContainsKey("--tangent-packing-fixtures") || flags.ContainsKey("--support-roster-fixtures"))
                throw new ArgumentException("RICE_RANGE_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output);
            return RunAdaptiveProjectionFixtures(output);
        }
        if (flags.ContainsKey("--support-tracking-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || ccdDiagnostics || flags.ContainsKey("--local-fixtures") || flags.ContainsKey("--sphere-fixtures") || flags.ContainsKey("--ccd-fixtures") || flags.ContainsKey("--adaptive-fixtures") || flags.ContainsKey("--preparation-fixtures") || flags.ContainsKey("--current-prediction-fixtures") || flags.ContainsKey("--tangent-packing-fixtures") || flags.ContainsKey("--support-roster-fixtures"))
                throw new ArgumentException("RICE_RANGE_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output);
            return RunAdaptiveSupportTrackingFixtures(output);
        }
        if (flags.ContainsKey("--tangent-packing-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || ccdDiagnostics || flags.ContainsKey("--local-fixtures") || flags.ContainsKey("--sphere-fixtures") || flags.ContainsKey("--ccd-fixtures") || flags.ContainsKey("--adaptive-fixtures") || flags.ContainsKey("--preparation-fixtures") || flags.ContainsKey("--current-prediction-fixtures") || flags.ContainsKey("--support-tracking-fixtures") || flags.ContainsKey("--support-roster-fixtures"))
                throw new ArgumentException("RICE_RANGE_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output);
            return RunSphereTangentPackingFixtures(output);
        }
        if (flags.ContainsKey("--support-roster-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || ccdDiagnostics || flags.ContainsKey("--local-fixtures") || flags.ContainsKey("--sphere-fixtures") || flags.ContainsKey("--ccd-fixtures") || flags.ContainsKey("--adaptive-fixtures") || flags.ContainsKey("--preparation-fixtures") || flags.ContainsKey("--current-prediction-fixtures") || flags.ContainsKey("--support-tracking-fixtures") || flags.ContainsKey("--tangent-packing-fixtures"))
                throw new ArgumentException("RICE_RANGE_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output);
            return RunAdaptiveSupportRosterFixtures(output);
        }
        if (flags.ContainsKey("--current-prediction-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || ccdDiagnostics || flags.ContainsKey("--adaptive-fixtures") || flags.ContainsKey("--sphere-fixtures")
                || flags.ContainsKey("--local-fixtures") || flags.ContainsKey("--ccd-fixtures") || flags.ContainsKey("--preparation-fixtures"))
                throw new ArgumentException("RICE_CURRENT_PREDICTION_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output);
            return RunCurrentPredictionFixtures(output);
        }
        if (flags.ContainsKey("--preparation-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || ccdDiagnostics || flags.ContainsKey("--adaptive-fixtures") || flags.ContainsKey("--sphere-fixtures")
                || flags.ContainsKey("--local-fixtures") || flags.ContainsKey("--ccd-fixtures"))
                throw new ArgumentException("RICE_PREPARATION_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output);
            return RunAdaptivePreparationFixtures(output);
        }
        if (flags.ContainsKey("--adaptive-fixtures"))
        {
            if (solver != RiceSolverMode.SphereAdaptive || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || flags.ContainsKey("--sphere-fixtures") || flags.ContainsKey("--local-fixtures") || flags.ContainsKey("--ccd-fixtures"))
                throw new ArgumentException("RICE_ADAPTIVE_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output);
            return RunSphereCcdFixtures(output, true);
        }
        if (flags.ContainsKey("--ccd-fixtures"))
        {
            if (solver != RiceSolverMode.SphereCcd || shape != RiceCollisionShape.Sphere || flags.ContainsKey("--load")
                || flags.ContainsKey("--sphere-fixtures") || flags.ContainsKey("--local-fixtures")) throw new ArgumentException("RICE_CCD_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output);
            return RunSphereCcdFixtures(output);
        }
        if (flags.ContainsKey("--sphere-fixtures"))
        {
            if (solver is not (RiceSolverMode.PersistentContacts or RiceSolverMode.LocalContacts or RiceSolverMode.SphereContacts or RiceSolverMode.SphereCcd or RiceSolverMode.SphereAdaptive) || shape != RiceCollisionShape.Sphere
                || flags.ContainsKey("--load") || flags.ContainsKey("--local-fixtures")) throw new ArgumentException("RICE_SPHERE_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output);
            return RunSphereFixtures(output, solver);
        }
        if (flags.ContainsKey("--local-fixtures"))
        {
            if (solver != RiceSolverMode.LocalContacts || shape != RiceCollisionShape.Capsule || flags.ContainsKey("--load")) throw new ArgumentException("RICE_LOCAL_FIXTURE_OPTIONS");
            Directory.CreateDirectory(output);
            return RunLocalFixtures(output);
        }
        int fixedHz = int.Parse(Read("--fixed-hz", solver == RiceSolverMode.SphereAdaptive ? "50" : "64"), CultureInfo.InvariantCulture);
        if (fixedHz is not (50 or 64)) throw new ArgumentException("RICE_FIXED_RATE");
        RiceBowlMotionProfile motion = Read("--bowl-motion", fixedHz == 50 ? "aligned" : "continuous") switch
        { "aligned" => RiceBowlMotionProfile.TickAligned50, "continuous" => RiceBowlMotionProfile.Continuous,
            _ => throw new ArgumentException("RICE_BOWL_MOTION_OPTION") };
        RiceGrainWorld world;
        if (flags.TryGetValue("--load", out string? source))
        {
            string snapshot = Path.GetFullPath(source);
            if (new FileInfo(snapshot).Length > RiceGrainWorld.MaximumSnapshotBytes) throw new ArgumentException("RICE_SNAPSHOT_LENGTH");
            byte[] bytes = File.ReadAllBytes(snapshot);
            if (flags.ContainsKey("--solver"))
                world = flags.ContainsKey("--shape") ? RiceGrainWorld.Load(bytes, solver, shape) : RiceGrainWorld.Load(bytes, solver);
            else
            {
                world = RiceGrainWorld.Load(bytes);
                if (flags.ContainsKey("--shape") && world.CollisionShape != shape) world = RiceGrainWorld.Load(bytes, world.SolverMode, shape);
                solver = world.SolverMode; shape = world.CollisionShape;
            }
            if (world.Count != count) throw new ArgumentException("RICE_SNAPSHOT_GRAIN_COUNT");
            if (flags.ContainsKey("--fixed-hz") && world.FixedTicksPerSecond != fixedHz) throw new ArgumentException("RICE_SNAPSHOT_FIXED_RATE");
            if (flags.ContainsKey("--bowl-motion") && world.BowlMotionProfile != motion) throw new ArgumentException("RICE_SNAPSHOT_BOWL_MOTION");
            if (flags.ContainsKey("--adaptive-profile") && world.AdaptiveSolverProfile != adaptiveProfile) throw new ArgumentException("RICE_SNAPSHOT_ADAPTIVE_PROFILE");
        }
        else world = packing == "matched" ? MatchedPacking(count, solver, shape, fixedHz, motion, adaptiveProfile) : new RiceGrainWorld(count, solver, shape, fixedHz, motion, adaptiveProfile);
        long firstTossTick = 2L * world.FixedTicksPerSecond;
        bool AutoToss(RiceGrainWorld current) => current.Tick == firstTossTick || current.Tick == 2 * firstTossTick;
        Directory.CreateDirectory(output);
        string? failure = null; int warmed = 0;
        for (; warmed < warmup; warmed++)
        {
            try { Advance(world, moving && AutoToss(world), scheduler); }
            catch (Exception e) { failure = e.Message; if (profile) ReportReject(world.Tick, "warmup", e); break; }
        }
        long startTick = world.Tick;
        byte[] initial = world.Save();
        var replay = identity ? RiceGrainWorld.Load(initial) : null;
        long loadCheckpoint = startTick < firstTossTick && ticks > firstTossTick - startTick ? firstTossTick : startTick;
        RiceGrainWorld? loaded = identity && loadCheckpoint == startTick ? RiceGrainWorld.Load(initial) : null;
        bool replayExact = replay is null || replay.SolverMode == solver && replay.CollisionShape == world.CollisionShape;
        bool loadExact = loaded is null || loaded.SolverMode == solver && loaded.CollisionShape == world.CollisionShape;
        int replayTicks = 0, loadTicks = 0;
        if (startTick == firstTossTick) File.WriteAllBytes(Path.Combine(output, "before-toss.rice.bin"), initial);
        var timings = new List<double>(); var allocations = new List<long>();
        var profileTicks = profile ? new List<RiceProfileTick>() : null;
        var subdivisionTicks = ccdDiagnostics ? new List<RiceCcdSubdivisionDiagnostics>() : null;
        world.CollectTimings = profile;
        world.CollectCcdSubdivisionDiagnostics = ccdDiagnostics;
        long maxPair = 0, maxBowl = 0; int maxContacts = 0, maxPairs = 0, maxSteps = 0, maxIterations = 0, retries = 0, maxAirborne = 0, maxEscaped = 0;
        int maxPairTests = 0, maxVelocitySolves = 0, maxGeometryChecks = 0, maxRefinementPasses = 0;
        int maxManifoldRefreshes = 0, maxWarmStartedContacts = 0, maxReusedManifolds = 0, maxPersistentContacts = 0;
        int maxLocalGroups = 0, maxBodyIntegrations = 0, maxPredictionRestarts = 0, maxJobPhases = 0, maxJobBatches = 0, maxPositionRepairs = 0;
        double oraclePair = 0, oracleBowl = 0;
        for (int i = 0; failure is null && i < ticks; i++)
        {
            bool toss = moving && AutoToss(world);
            long allocated = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            try { Advance(world, toss, scheduler); }
            catch (Exception e) { failure = e.Message; if (profile) ReportReject(world.Tick, "measured", e); break; }
            double stepMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds; timings.Add(stepMilliseconds);
            allocations.Add(GC.GetAllocatedBytesForCurrentThread() - allocated);
            if (ccdDiagnostics) subdivisionTicks!.Add(world.LastCcdSubdivisionDiagnostics);
            var s = world.LastStatistics; maxPair = Math.Max(maxPair, s.MaximumPairPenetrationRaw); maxBowl = Math.Max(maxBowl, s.MaximumBowlPenetrationRaw);
            if (profile)
            {
                profileTicks!.Add(new(world.Tick, toss, stepMilliseconds, world.LastTimings, s));
                if (timings.Count % 32 == 0)
                    Console.Error.WriteLine(FormattableString.Invariant($"Rice profile: accepted {timings.Count}/{ticks}, Tick {world.Tick}, Step {stepMilliseconds:F3} ms, substeps {s.Substeps}, position iterations {s.PositionIterations}, pair tests {s.PairTests}"));
            }
            maxContacts = Math.Max(maxContacts, s.Contacts); maxPairs = Math.Max(maxPairs, s.CandidatePairs); maxSteps = Math.Max(maxSteps, s.Substeps);
            maxIterations = Math.Max(maxIterations, s.PositionIterations); if (s.RetryCount != 0) retries++;
            maxPairTests = Math.Max(maxPairTests, s.PairTests); maxVelocitySolves = Math.Max(maxVelocitySolves, s.VelocitySolves);
            maxGeometryChecks = Math.Max(maxGeometryChecks, s.GeometryChecks); maxRefinementPasses = Math.Max(maxRefinementPasses, s.RefinementPasses);
            maxManifoldRefreshes = Math.Max(maxManifoldRefreshes, s.ManifoldRefreshes); maxWarmStartedContacts = Math.Max(maxWarmStartedContacts, s.WarmStartedContacts);
            maxReusedManifolds = Math.Max(maxReusedManifolds, s.ReusedManifolds); maxPersistentContacts = Math.Max(maxPersistentContacts, s.PersistentContacts);
            maxLocalGroups = Math.Max(maxLocalGroups, s.LocalGroups); maxBodyIntegrations = Math.Max(maxBodyIntegrations, s.BodyIntegrations);
            maxPredictionRestarts = Math.Max(maxPredictionRestarts, s.PredictionRestarts); maxJobPhases = Math.Max(maxJobPhases, s.JobPhases);
            maxJobBatches = Math.Max(maxJobBatches, s.JobBatches); maxPositionRepairs = Math.Max(maxPositionRepairs, s.PositionRepairs);
            maxAirborne = Math.Max(maxAirborne, s.AirborneGrains); maxEscaped = Math.Max(maxEscaped, s.EscapedGrains);
            if (world.Tick == firstTossTick) File.WriteAllBytes(Path.Combine(output, "before-toss.rice.bin"), world.Save());
            if (identity)
            {
                // Local replay uses the same phase order without worker dispatch, checking worker-independent authority.
                if (i < 16) { replay!.Step(moving && AutoToss(replay!)); replayExact &= world.Save().AsSpan().SequenceEqual(replay.Save()); replayTicks++; }
                if (loaded is not null && loadTicks < 32)
                { Advance(loaded, moving && AutoToss(loaded), scheduler); loadExact &= world.Save().AsSpan().SequenceEqual(loaded.Save()); loadTicks++; }
                else if (loaded is null && world.Tick == loadCheckpoint)
                { loaded = RiceGrainWorld.Load(world.Save()); loadExact &= loaded.SolverMode == solver && loaded.CollisionShape == world.CollisionShape; }
            }
            // Independent exhaustive geometric read, outside timed Step. No production grid or closest helper.
            if (world.Tick % 32 == 0 || i == ticks - 1)
            {
                var oracle = Oracle(world); oraclePair = Math.Max(oraclePair, oracle.Pair); oracleBowl = Math.Max(oracleBowl, oracle.Bowl);
                if (oracle.Pair > .2501 || oracle.Bowl > .2501) { failure = "RICE_ORACLE_RESIDUAL"; break; }
            }
        }
        RiceCostWindow Window(string phase, long firstTick, long endTick)
        {
            int first = (int)Math.Clamp(firstTick - startTick, 0, timings.Count);
            int end = (int)Math.Clamp(endTick - startTick, 0, timings.Count), length = Math.Max(0, end - first);
            var values = timings.Skip(first).Take(length).Order().ToArray();
            return new(phase, length, values.Length == 0 ? 0 : values.Average(), values.Length == 0 ? 0 : values[(values.Length - 1) / 2],
                values.Length == 0 ? 0 : values[(int)((values.Length - 1) * .95)], values.Length == 0 ? 0 : values[^1],
                values.Count(t => t > 1000d / world.FixedTicksPerSecond), length == 0 ? 0 : allocations.Skip(first).Take(length).Average());
        }
        RiceProfilePhase ProfilePhase(string phase, Func<RiceGrainTimings, long> read)
        {
            var values = profileTicks!.Where(t => t.Timings.Frequency > 0)
                .Select(t => read(t.Timings) * 1000d / t.Timings.Frequency).Order().ToArray();
            return new(phase, values.Length, values.Sum(), values.Length == 0 ? 0 : values.Average(),
                values.Length == 0 ? 0 : values[(values.Length - 1) / 2],
                values.Length == 0 ? 0 : values[(int)((values.Length - 1) * .95)], values.Length == 0 ? 0 : values[^1]);
        }
        byte[] save = world.Save();
        if (ccdDiagnostics)
            File.WriteAllText(Path.Combine(output, "ccd-subdivisions.json"),
                JsonSerializer.Serialize(subdivisionTicks!.ToArray(), CcdDiagnosticJson.Default.RiceCcdSubdivisionDiagnosticsArray));
        File.WriteAllBytes(Path.Combine(output, "final.rice.bin"), save);
        var result = new RiceProbeResult(world.SimulationContract, count, world.Tick, startTick, warmed,
            world.SolverMode switch { RiceSolverMode.Legacy => "legacy", RiceSolverMode.CachedContacts => "cached",
                RiceSolverMode.PersistentContacts => "persistent", RiceSolverMode.SphereContacts => "sphere", RiceSolverMode.SphereCcd => "ccd",
                RiceSolverMode.SphereAdaptive => "adaptive", _ => "local" }, world.CollisionShape.ToString().ToLowerInvariant(),
            flags.ContainsKey("--load") ? "snapshot" : packing, failure,
            [Window("cold-drop", 0, world.FixedTicksPerSecond / 2), Window("pile", world.FixedTicksPerSecond / 2, firstTossTick), Window("toss-landing", firstTossTick, startTick + ticks)],
            Float(maxPair) * 10, Float(maxBowl) * 10, maxContacts, maxPairs, maxSteps, maxIterations, retries, maxAirborne, maxEscaped,
            identity ? replayExact : null, identity && loadTicks > 0 ? loadExact : null, oraclePair, oracleBowl,
            Convert.ToHexStringLower(SHA256.HashData(save)), save.Length, replayTicks, loadTicks, identity ? Sanity(solver, world.CollisionShape) : null,
            maxPairTests, maxVelocitySolves, maxGeometryChecks, maxRefinementPasses,
            maxManifoldRefreshes, maxWarmStartedContacts, maxReusedManifolds, maxPersistentContacts,
            workers, maxLocalGroups, maxBodyIntegrations, maxPredictionRestarts, maxJobPhases, maxJobBatches, maxPositionRepairs,
            profileTicks?.ToArray(), profile ? [ProfilePhase("Integration", t => t.Integration), ProfilePhase("Preparation", t => t.Preparation),
                ProfilePhase("CandidateCoverage", t => t.CandidateCoverage), ProfilePhase("ContactDiscovery", t => t.ContactDiscovery),
                ProfilePhase("ContactRows", t => t.ContactRows),
                ProfilePhase("CoverageBuild", t => t.CoverageBuild), ProfilePhase("CoverageUpdate", t => t.CoverageUpdate),
                ProfilePhase("CurrentDiscovery", t => t.CurrentDiscovery), ProfilePhase("FutureDiscovery", t => t.FutureDiscovery),
                ProfilePhase("MotionGuard", t => t.MotionGuard), ProfilePhase("FinalRepair", t => t.FinalRepair),
                ProfilePhase("CoverageTreeBuild", t => t.CoverageTreeBuild), ProfilePhase("CoverageTreeRefit", t => t.CoverageTreeRefit),
                ProfilePhase("CoverageTreeQuery", t => t.CoverageTreeQuery),
                ProfilePhase("PredictionIntegration", t => t.PredictionIntegration), ProfilePhase("AdvanceIntegration", t => t.AdvanceIntegration),
                ProfilePhase("Velocity", t => t.Velocity), ProfilePhase("Position", t => t.Position), ProfilePhase("Geometry", t => t.Geometry),
                ProfilePhase("Total", t => t.Total)] : null, world.FixedTicksPerSecond, 1000d / world.FixedTicksPerSecond, world.BowlMotionProfile.ToString(), world.AdaptiveSolverProfile.ToString());
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(result, RiceJson.Default.RiceProbeResult));
        Console.WriteLine(JsonSerializer.Serialize(result, RiceJson.Default.RiceProbeResult));
        return failure is null && (!identity || replayExact && loadExact && result.NegativeAndCopyChecks == true) ? 0 : 1;
    }

    private static void Advance(RiceGrainWorld world, bool toss, JobScheduler? scheduler)
    { if (scheduler is null) world.Step(toss); else world.StepJobs(scheduler, toss); }

    private static void ReportReject(long acceptedTick, string phase, Exception error)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject(); writer.WriteString("Profile", "rejected-step"); writer.WriteString("Phase", phase);
            writer.WriteNumber("AcceptedTick", acceptedTick); writer.WriteNumber("AttemptedTick", acceptedTick + 1);
            writer.WriteString("Failure", error.Message); writer.WriteStartObject("Data");
            foreach (System.Collections.DictionaryEntry entry in error.Data)
            {
                string key = Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? "unknown";
                switch (entry.Value)
                {
                    case long longValue: writer.WriteNumber(key, longValue); break;
                    case int intValue: writer.WriteNumber(key, intValue); break;
                    case double doubleValue when double.IsFinite(doubleValue): writer.WriteNumber(key, doubleValue); break;
                    case bool boolValue: writer.WriteBoolean(key, boolValue); break;
                    default: writer.WriteString(key, Convert.ToString(entry.Value, CultureInfo.InvariantCulture)); break;
                }
            }
            writer.WriteEndObject(); writer.WriteEndObject();
        }
        Console.Error.WriteLine(System.Text.Encoding.UTF8.GetString(buffer.ToArray()));
    }

    private static int SnapshotDataOffset(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes, false));
        return reader.ReadString() switch
        { "RICEW02" => 28, "RICEW03" => 32, "RICEW04" or "RICEW05" => 44, "RICEW06" or "RICEW07" or "RICEW08" or "RICEW09" => 48, "RICEW10" => 52, "RICEW11" => 56, "RICEW12" => 60, _ => throw new ArgumentException("RICE_SNAPSHOT_HEADER") };
    }
    private static bool Sanity(RiceSolverMode solver, RiceCollisionShape shape)
    {
        if (shape == RiceCollisionShape.Sphere) return SphereSnapshotChecks(solver);
        var w = new RiceGrainWorld(2, solver, RiceCollisionShape.Capsule, 64); byte[] before = w.Save(); int data = SnapshotDataOffset(before); var copy = w.Grains; copy[0] = default;
        var roundTrip = RiceGrainWorld.Load(before);
        bool success = w.Save().AsSpan().SequenceEqual(before) && roundTrip.SolverMode == solver && roundTrip.Save().AsSpan().SequenceEqual(before);
        byte[] invalidAxis = (byte[])before.Clone(); Array.Clear(invalidAxis, data + 24, 24);
        try { RiceGrainWorld.Load(invalidAxis); success = false; } catch (RigidBodyException) { }
        try { RiceGrainWorld.Load([..before, 0]); success = false; } catch (RigidBodyException) { }
        // Local CCD may accept this isolated speed; every refused route must retain authority.
        byte[] speed = (byte[])before.Clone(); BitConverter.GetBytes(399L * 65536).CopyTo(speed, data + 48);
        var refused = RiceGrainWorld.Load(speed); var state = refused.Save(); var stats = refused.LastStatistics;
        try
        {
            refused.Step(true);
            var oracle = Oracle(refused);
            success &= solver == RiceSolverMode.LocalContacts && refused.Tick == 1 && oracle.Pair <= .2501 && oracle.Bowl <= .2501;
        }
        catch (RigidBodyException e)
        {
            success &= (solver == RiceSolverMode.LocalContacts || e.Message == "RICE_SWEEP_SPEED")
                && refused.Save().AsSpan().SequenceEqual(state) && refused.LastStatistics == stats;
        }
        // Late candidate capacity refusal after integration, without publishing the proposed toss.
        byte[] overlap = new RiceGrainWorld(1000, solver, RiceCollisionShape.Capsule, 64).Save(); int overlapData = SnapshotDataOffset(overlap);
        for (int i = 0; i < 1000; i++) Array.Clear(overlap, overlapData + i * 96, 24);
        refused = RiceGrainWorld.Load(overlap); state = refused.Save();
        try { refused.Step(true); success = false; } catch (RigidBodyException e) { success &= e.Message == "RICE_PAIR_COUNT"; }
        return success && refused.Save().AsSpan().SequenceEqual(state) && refused.Tick == 0 && ContactBoundaryChecks(solver);
    }

    private static bool ContactBoundaryChecks(RiceSolverMode solver)
    {
        // Parallel/anti-parallel, a one-LSB tilt, crossed rods and an overlap
        // ending near a segment endpoint. These exercise both distance kernels
        // and the two-witness support route beyond the initial aligned pile.
        const long unit = 65536;
        (long X, long Z, long OffsetZ)[] cases = [(0, unit, 0), (0, -unit, 0), (1, unit, 0), (unit, 0, 0), (0, unit, 19 * unit / 64)];
        bool warmChecked = false;
        foreach (var test in cases)
        {
            var source = new RiceGrainWorld(2, solver, RiceCollisionShape.Capsule, 64).Save(); int data = SnapshotDataOffset(source);
            static void Put(byte[] bytes, int at, long x, long y, long z)
            { BitConverter.GetBytes(x).CopyTo(bytes, at); BitConverter.GetBytes(y).CopyTo(bytes, at + 8); BitConverter.GetBytes(z).CopyTo(bytes, at + 16); }
            Put(source, data, 0, unit, 0); Put(source, data + 24, 0, 0, unit);
            Put(source, data + 96, 19 * unit / 100, unit, test.OffsetZ); Put(source, data + 120, test.X, 0, test.Z);
            var first = RiceGrainWorld.Load(source); var second = RiceGrainWorld.Load(source);
            for (int i = 0; i < 16; i++)
            {
                first.Step(); second.Step();
                var oracle = Oracle(first);
                if (!first.Save().AsSpan().SequenceEqual(second.Save()) || oracle.Pair > .2501 || oracle.Bowl > .2501) return false;
            }
            if ((solver is RiceSolverMode.PersistentContacts or RiceSolverMode.LocalContacts) && !warmChecked)
            {
                if (!PersistentSnapshotChecks(first)) return false;
                warmChecked = true;
            }
        }
        return true;
    }

    private static bool PersistentSnapshotChecks(RiceGrainWorld source)
    {
        const long unit = 65536;
        byte[] warm = source.Save(); int data = SnapshotDataOffset(warm);
        bool local = source.SolverMode == RiceSolverMode.LocalContacts; int stride = local ? 180 : 172;
        int contacts = BitConverter.ToInt32(warm, 32), contactData = data + source.Count * 96;
        if (data != 44 || contacts <= 0) return false;
        bool hasImpulse = false;
        for (int i = 0; i < contacts; i++) hasImpulse |= BitConverter.ToInt64(warm, contactData + i * stride + 148) > 0;
        if (!hasImpulse) return false;
        var first = RiceGrainWorld.Load(warm); var second = RiceGrainWorld.Load(warm);
        if (!first.Save().AsSpan().SequenceEqual(warm) || first.SolverMode != source.SolverMode) return false;
        for (int i = 0; i < 4; i++)
        {
            first.Step(); second.Step();
            if (!first.Save().AsSpan().SequenceEqual(second.Save())) return false;
        }
        // Mode conversion drops warm state while retaining every body and the clock.
        foreach (var mode in new[] { RiceSolverMode.Legacy, RiceSolverMode.CachedContacts, RiceSolverMode.PersistentContacts, RiceSolverMode.LocalContacts })
        {
            if (mode == source.SolverMode) continue;
            var converted = RiceGrainWorld.Load(warm, mode); byte[] cold = converted.Save();
            if (converted.Tick != source.Tick || converted.SolverMode != mode
                || !cold.AsSpan(SnapshotDataOffset(cold), source.Count * 96).SequenceEqual(warm.AsSpan(data, source.Count * 96))) return false;
            byte[] fresh = RiceGrainWorld.Load(cold, source.SolverMode).Save();
            if (BitConverter.ToInt32(fresh, 32) != 0 || BitConverter.ToInt64(fresh, 36) != 0) return false;
        }
        static byte[] LongMutation(byte[] bytes, int offset, long value)
        { byte[] copy = (byte[])bytes.Clone(); BitConverter.GetBytes(value).CopyTo(copy, offset); return copy; }
        static byte[] IntMutation(byte[] bytes, int offset, int value)
        { byte[] copy = (byte[])bytes.Clone(); BitConverter.GetBytes(value).CopyTo(copy, offset); return copy; }
        var malformed = new List<byte[]>
        {
            IntMutation(warm, 32, -1), IntMutation(warm, 32, 32769), LongMutation(warm, 36, 0), LongMutation(warm, 36, 17),
            IntMutation(warm, contactData, source.Count), IntMutation(warm, contactData + 4, source.Count),
            IntMutation(warm, contactData + 8, 4), LongMutation(warm, contactData + 12, 3 * unit / 20 + 1),
            LongMutation(warm, contactData + 148, -1), LongMutation(warm, contactData + 148, 512 * unit + 1),
            LongMutation(warm, contactData + 156, long.MinValue), LongMutation(warm, contactData + 164, long.MaxValue),
            LongMutation(warm, contactData + 100, 64 * unit + 1), warm[..^1]
        };
        malformed.Add([..warm, 0]);
        if (local)
        {
            malformed.Add(LongMutation(warm, contactData + 172, 0));
            malformed.Add(LongMutation(warm, contactData + 172, 17));
        }
        byte[] zeroNormal = (byte[])warm.Clone(); Array.Clear(zeroNormal, contactData + 28, 24); malformed.Add(zeroNormal);
        byte[] zeroAxis = (byte[])warm.Clone(); Array.Clear(zeroAxis, contactData + 52, 24); malformed.Add(zeroAxis);
        if (contacts > 1)
        {
            byte[] duplicate = (byte[])warm.Clone(); Array.Copy(duplicate, contactData, duplicate, contactData + stride, stride); malformed.Add(duplicate);
        }
        foreach (byte[] invalid in malformed)
        foreach (var mode in new[] { RiceSolverMode.PersistentContacts, RiceSolverMode.LocalContacts, RiceSolverMode.Legacy, RiceSolverMode.CachedContacts })
        {
            try { RiceGrainWorld.Load(invalid, mode); return false; }
            catch (RigidBodyException) { }
        }
        // A refused Tick must retain warm impulses as well as poses, clock, toss and statistics.
        var refused = RiceGrainWorld.Load(LongMutation(warm, data + 48, 399 * unit));
        byte[] state = refused.Save(); var statistics = refused.LastStatistics;
        try
        {
            refused.Step(true); var oracle = Oracle(refused);
            return local && refused.Tick == source.Tick + 1 && oracle.Pair <= .2501 && oracle.Bowl <= .2501;
        }
        catch (RigidBodyException error)
        {
            return (local || error.Message == "RICE_SWEEP_SPEED") && refused.Save().AsSpan().SequenceEqual(state)
                && refused.LastStatistics == statistics;
        }
    }

    // Scalar double closest-segment oracle. millimetre outputs, rendering values never return to simulation.
    private static (double Pair, double Bowl) Oracle(RiceGrainWorld world)
    {
        var grains = world.Grains; double maximum = 0, wall = 0;
        float half = (float)Float(world.HalfSegmentRaw), radius = (float)Float(world.RadiusRaw);
        for (int i = 0; i < grains.Length; i++)
        {
            var p = Vector(grains[i].Position); var a = Vector(grains[i].Axis) * half;
            for (int j = i + 1; j < grains.Length; j++)
            {
                var q = Vector(grains[j].Position);
                if ((q - p).LengthSquared() > .26f) continue;
                var b = Vector(grains[j].Axis) * half;
                double distance = half == 0 ? (q - p).Length() : SegmentDistance(p - a, p + a, q - b, q + b);
                maximum = Math.Max(maximum, (2 * radius - distance) * 10);
            }
            var bowl = world.Bowl; var orientation = bowl.Orientation;
            var qinverse = Quaternion.Conjugate(new((float)Float(orientation.XRaw), (float)Float(orientation.YRaw), (float)Float(orientation.ZRaw), (float)Float(orientation.WRaw)));
            foreach (var end in new[] { p - a, p + a })
            {
                var local = Vector3.Transform(end - Vector(bowl.Position), qinverse);
                if (local.Y > Float(world.BowlDepthRaw)) continue;
                double distance = (local - new Vector3(0, (float)Float(world.BowlRadiusRaw), 0)).Length();
                if (distance > Float(world.BowlRadiusRaw) + 3 * radius) continue;
                wall = Math.Max(wall, (distance - Float(world.BowlRadiusRaw) + radius) * 10);
            }
            wall = Math.Max(wall, (-4 - (p.Y - Math.Abs(a.Y) - radius)) * 10);
        }
        return (maximum, wall);
    }
    private static double SegmentDistance(Vector3 p, Vector3 pe, Vector3 q, Vector3 qe)
    {
        var d = pe - p; var e = qe - q; var r = p - q;
        double dd = Dot(d, d), ee = Dot(e, e), de = Dot(d, e), dr = Dot(d, r), er = Dot(e, r), det = dd * ee - de * de;
        double s = det > 1e-14 ? Math.Clamp((de * er - dr * ee) / det, 0, 1) : 0;
        double t = (de * s + er) / ee;
        if (t < 0) { t = 0; s = Math.Clamp(-dr / dd, 0, 1); }
        else if (t > 1) { t = 1; s = Math.Clamp((de - dr) / dd, 0, 1); }
        double x = r.X + d.X * s - e.X * t, y = r.Y + d.Y * s - e.Y * t, z = r.Z + d.Z * s - e.Z * t;
        return Math.Sqrt(x * x + y * y + z * z);
    }
    private static double Dot(Vector3 a, Vector3 b) => (double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z;
}
