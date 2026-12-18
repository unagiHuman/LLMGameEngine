using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Simulation.Fast;
using Samples.FastBoids;

namespace Engine.Simulation.Fast.Probe;

// fast-probe boids --count N --ticks T --out FILE.json [--threads K] [--chunk ROWS] [--hash] [--resume-at R] [--warm 16]
//     the J12 flock on the fast path: per-tick Step time and its parts, allocation, GC, CPU use, motion metrics at
//     ticks 64/300/600/664; --hash writes FILE.hashes.txt (tick, SHA-256 of Save) for every tick; --resume-at R saves at
//     tick R, makes a new world, loads and continues (Load then Save must give the same bytes).
// fast-probe selftest --out DIR      diagnostics, conversions, discarded ticks, Save/Load, structural changes, threads, allocation
// fast-probe example                 the minimal public example (spec/ecs-fast-path-v1.md section 8)
internal static class Program
{
    internal static readonly CultureInfo C = CultureInfo.InvariantCulture;

    private static int Main(string[] args)
    {
        try
        {
            return args.Length == 0 ? Usage() : args[0] switch
            {
                "boids" => Boids(args),
                "selftest" => SelfTests.Run(Option(args, "--out") ?? throw new ArgumentException("--out")),
                "example" => Example.Run(args.Contains("--describe")),
                _ => Usage(),
            };
        }
        catch (FastWorldException e)
        {
            Console.Error.WriteLine(e.Message);
            return 3;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("fast-probe boids --count N --ticks T --out FILE [--threads K] [--chunk ROWS] [--hash] [--resume-at R] | selftest --out DIR | example");
        return 1;
    }

    internal static string? Option(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
        return null;
    }

    internal static string Runtime() => RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";
    internal static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    private static int Boids(string[] args)
    {
        int count = int.Parse(Option(args, "--count") ?? "10000", C), ticks = int.Parse(Option(args, "--ticks") ?? "600", C);
        int threads = int.Parse(Option(args, "--threads") ?? "1", C), chunk = int.Parse(Option(args, "--chunk") ?? "1024", C);
        int resumeAt = int.Parse(Option(args, "--resume-at") ?? "-1", C), warm = int.Parse(Option(args, "--warm") ?? "16", C);
        bool hash = args.Contains("--hash");
        string output = Option(args, "--out") ?? throw new ArgumentException("--out");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);

        long c0 = Stopwatch.GetTimestamp();
        var flock = new Flock(count, threads, chunk);
        double createMs = Ms(Stopwatch.GetTimestamp() - c0);
        var step = new List<double>(); var prepare = new List<double>(); var run = new List<double>(); var finish = new List<double>(); var commit = new List<double>();
        var alloc = new List<double>(); var allocTicks = new List<object>(); var hashes = new List<string>(); var metrics = new List<Dictionary<string, object>>();
        int gc0 = 0, gc1 = 0, gc2 = 0; TimeSpan pause0 = TimeSpan.Zero; double cpu0 = 0; long wall0 = 0;
        var proc = Process.GetCurrentProcess();
        string? resume = null;
        for (int t = 1; t <= ticks; t++)
        {
            if (t == warm + 1)
            {
                gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2); pause0 = GC.GetTotalPauseDuration();
                proc.Refresh(); cpu0 = proc.TotalProcessorTime.TotalMilliseconds; wall0 = Stopwatch.GetTimestamp();
            }
            long a0 = GC.GetTotalAllocatedBytes(true), ta0 = GC.GetAllocatedBytesForCurrentThread();
            long s0 = Stopwatch.GetTimestamp();
            flock.Step();
            long s1 = Stopwatch.GetTimestamp();
            long a1 = GC.GetTotalAllocatedBytes(true), ta1 = GC.GetAllocatedBytesForCurrentThread();
            if (t > warm)
            {
                var st = flock.World.LastStatistics;
                step.Add(Ms(s1 - s0)); prepare.Add(Ms(st.PrepareTicks)); run.Add(Ms(st.RunTicks)); finish.Add(Ms(st.FinishTicks)); commit.Add(Ms(st.CommitTicks));
                alloc.Add(a1 - a0);
                if (a1 != a0 && allocTicks.Count < 32) allocTicks.Add(new Dictionary<string, object> { ["tick"] = t, ["allThreads"] = a1 - a0, ["stepThread"] = ta1 - ta0 });
            }
            if (t is 64 or 300 or 600 or 664) metrics.Add(Metrics(flock));
            if (hash) hashes.Add(t.ToString(C) + " " + Convert.ToHexStringLower(SHA256.HashData(flock.World.Save())));
            if (t == resumeAt)
            {
                var saved = flock.World.Save();
                flock.Dispose();
                flock = new Flock(count, threads, chunk);
                flock.World.Load(saved);
                bool same = flock.World.Save().AsSpan().SequenceEqual(saved);
                resume = $"saved at tick {t} ({saved.Length} bytes), loaded into a new world: Save after Load {(same ? "equal" : "DIFFERENT")}";
                if (!same) { Console.Error.WriteLine(resume); return 5; }
            }
        }
        double wall = Ms(Stopwatch.GetTimestamp() - wall0);
        proc.Refresh(); double cpuMs = proc.TotalProcessorTime.TotalMilliseconds - cpu0;
        double pause = (GC.GetTotalPauseDuration() - pause0).TotalMilliseconds;
        int measured = Math.Max(1, ticks - warm);
        var r = new Dictionary<string, object>
        {
            ["runtime"] = Runtime(), ["framework"] = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            ["contract"] = FastWorld.ContractId, ["count"] = count, ["threads"] = threads, ["chunkRows"] = chunk, ["ticks"] = ticks, ["warmTicks"] = warm,
            ["side"] = (double)flock.Side, ["grid"] = flock.G, ["createMs"] = createMs,
            ["serverGc"] = GCSettings.IsServerGC, ["logicalProcessors"] = Environment.ProcessorCount,
            ["msPerTick"] = new Dictionary<string, object>
            {
                ["step"] = Stats(step), ["prepare (grid, 1 thread)"] = Stats(prepare), ["run (chunks, all threads)"] = Stats(run),
                ["finish"] = Stats(finish), ["commit (swap, structural changes)"] = Stats(commit),
            },
            ["allocBytesPerTick"] = Stats(alloc),
            ["allocTicks (process total, all threads; first 32)"] = allocTicks,
            ["dotnetGc"] = new Dictionary<string, object> { ["gen0"] = GC.CollectionCount(0) - gc0, ["gen1"] = GC.CollectionCount(1) - gc1, ["gen2"] = GC.CollectionCount(2) - gc2, ["pauseMsTotal"] = pause, ["pauseMsPerTick"] = pause / measured },
            ["cpu"] = new Dictionary<string, object> { ["processCpuMs"] = cpuMs, ["wallMs"] = wall, ["coresBusy"] = cpuMs / wall },
            ["ticksPerSecondPossible"] = 1000 / Stats(step)["median"],
            ["motion"] = metrics,
            ["saveBytes"] = flock.World.Save().Length,
        };
        if (resume is not null) r["resume"] = resume;
        if (hash)
        {
            File.WriteAllLines(Path.ChangeExtension(output, ".hashes.txt"), hashes);
            r["hashesSha256"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', hashes))));
            r["finalHash"] = hashes[^1];
        }
        File.WriteAllText(output, Json.Write(r));
        Console.WriteLine($"{Runtime()} count {count} threads {threads} step median {Stats(step)["median"]:F2} ms p95 {Stats(step)["p95"]:F2} alloc median {Stats(alloc)["median"]} B" + (hash ? " hashes " + r["hashesSha256"] : ""));
        flock.Dispose();
        return 0;
    }

    /// <summary>Motion character (the J12 numbers): mean speed, polarisation, mean neighbours found in the last tick,
    /// share inside the cube, rms distance from the centre over the side.</summary>
    internal static Dictionary<string, object> Metrics(Flock f)
    {
        var px = f.World.Current(f.Px); var py = f.World.Current(f.Py); var pz = f.World.Current(f.Pz);
        var vx = f.World.Current(f.Vx); var vy = f.World.Current(f.Vy); var vz = f.World.Current(f.Vz);
        double speed = 0, ux = 0, uy = 0, uz = 0, rms = 0, h = f.Side / 2.0; int inside = 0, n = px.Length;
        for (int i = 0; i < n; i++)
        {
            double x = px[i], y = py[i], z = pz[i], a = vx[i], b = vy[i], c = vz[i];
            double sp = Math.Sqrt(a * a + b * b + c * c); speed += sp; if (sp > 0) { ux += a / sp; uy += b / sp; uz += c / sp; }
            rms += x * x + y * y + z * z; if (Math.Abs(x) <= h && Math.Abs(y) <= h && Math.Abs(z) <= h) inside++;
        }
        return new()
        {
            ["tick"] = f.World.Tick, ["meanSpeed"] = speed / n, ["polarisation"] = Math.Sqrt(ux * ux + uy * uy + uz * uz) / n,
            ["meanNeighbours"] = f.LastNeighbours / (double)n, ["insideCube"] = inside / (double)n, ["rmsRadiusOverSide"] = Math.Sqrt(rms / n) / f.Side,
        };
    }

    internal static Dictionary<string, double> Stats(List<double> v)
    {
        if (v.Count == 0) return new() { ["median"] = 0, ["p95"] = 0, ["max"] = 0, ["mean"] = 0 };
        var s = v.ToArray(); Array.Sort(s);
        return new() { ["median"] = s[s.Length / 2], ["p95"] = s[(int)Math.Min(s.Length - 1, Math.Ceiling(s.Length * 0.95) - 1)], ["max"] = s[^1], ["mean"] = v.Average() };
    }
}

/// <summary>A small JSON writer without reflection (NativeAOT): dictionaries, lists, strings, numbers, booleans.</summary>
internal static class Json
{
    public static string Write(object? value) { var s = new StringBuilder(); W(s, value, 0); return s.Append('\n').ToString(); }

    private static void W(StringBuilder s, object? v, int depth)
    {
        var c = Program.C;
        switch (v)
        {
            case null: s.Append("null"); break;
            case string x: s.Append('"').Append(x.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"'); break;
            case bool b: s.Append(b ? "true" : "false"); break;
            case double d: s.Append(double.IsFinite(d) ? d.ToString("R", c) : "null"); break;
            case float f: s.Append(float.IsFinite(f) ? f.ToString("R", c) : "null"); break;
            case int i: s.Append(i.ToString(c)); break;
            case long l: s.Append(l.ToString(c)); break;
            case Dictionary<string, double> dd: W(s, dd.ToDictionary(k => k.Key, k => (object)k.Value), depth); break;
            case Dictionary<string, object> o:
                {
                    s.Append('{'); bool first = true;
                    foreach (var (k, x) in o) { if (!first) s.Append(','); first = false; s.Append('\n').Append(' ', 2 * depth + 2).Append('"').Append(k).Append("\": "); W(s, x, depth + 1); }
                    s.Append('\n').Append(' ', 2 * depth).Append('}');
                    break;
                }
            case System.Collections.IEnumerable e:
                {
                    s.Append('['); bool first = true;
                    foreach (var x in e) { if (!first) s.Append(", "); first = false; W(s, x, depth + 1); }
                    s.Append(']');
                    break;
                }
            default: s.Append('"').Append(v.ToString()).Append('"'); break;
        }
    }
}
