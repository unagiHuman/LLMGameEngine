using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

// soft-probe scene <name> --ticks N --out <dir> [--scalar] [--hash] [--resume-at T] [--png T]
// soft-probe selftest --out <dir>
// soft-probe isa --out <dir>
// soft-probe example
// The SIMD path can also be switched with ENGINE_SOFTSTEP_SIMD=0 (scalar) / 1 (Vector128).
internal static class Program
{
    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    private static int Main(string[] args)
    {
        try
        {
            return args.Length == 0 ? Usage() : args[0] switch
            {
                "scene" => RunScene(args),
                "selftest" => SelfTests.Run(Option(args, "--out") ?? throw new ArgumentException("--out")),
                "isa" => Isa.Run(Option(args, "--out") ?? throw new ArgumentException("--out")),
                "example" => Example.Run(),
                _ => Usage(),
            };
        }
        catch (SoftPhysicsException e)
        {
            Console.Error.WriteLine(e.Message);
            return 3;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("soft-probe scene <" + string.Join('|', Scene.Names) + "> --ticks N --out DIR [--scalar] [--hash] [--resume-at T] [--png T] | selftest --out DIR | isa --out DIR | example");
        return 1;
    }

    internal static string? Option(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
        return null;
    }

    internal static string Runtime() => RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT";

    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static int RunScene(string[] args)
    {
        string name = args.Length > 1 ? args[1] : throw new ArgumentException("scene name");
        int ticks = int.Parse(Option(args, "--ticks") ?? "600", C);
        string output = Option(args, "--out") ?? throw new ArgumentException("--out");
        bool hash = args.Contains("--hash");
        int resumeAt = int.Parse(Option(args, "--resume-at") ?? "0", C);
        int pngAt = int.Parse(Option(args, "--png") ?? "0", C);
        string? env = Environment.GetEnvironmentVariable("ENGINE_SOFTSTEP_SIMD");
        bool scalar = args.Contains("--scalar") || env == "0";
        Directory.CreateDirectory(output);

        var scene = Scene.Create(name);
        var world = scene.CreateWorld();
        world.SimdMode = scalar ? SoftSimdMode.Scalar : SoftSimdMode.Vector128;
        double f = 1000.0 / Stopwatch.Frequency;
        var csv = new StringBuilder();
        csv.AppendLine("tick,count,stepMs,broadMs,narrowMs,prepareMs,solveMs,integrateMs,pairs,newPairs,removedPairs,refits,manifolds,points,speculative,warm,linearClamps,angularClamps,positionClamps,carry,maxPenetration,maxAbsVy,minBottom,below,deep,hash");
        var steps = new List<double>();
        var totals = new double[6];
        float last60Vy = 0f, last60Pen = 0f, allPen = 0f, minBottomAll = float.MaxValue;
        long clampsL = 0, clampsA = 0, clampsP = 0, carryAll = 0, carryLast60 = 0;
        int belowEver = 0, deepEver = 0;
        string? stopped = null;
        int lastTick = 0;
        var pos = new SoftVector3[4096];
        var rot = new SoftQuaternion[4096];
        var lin = new SoftVector3[4096];
        var ang = new SoftVector3[4096];
        for (int tick = 1; tick <= ticks; tick++)
        {
            scene.Births(world, tick);
            long start = Stopwatch.GetTimestamp();
            SoftStepStatistics st;
            try { st = world.Step(); }
            catch (SoftPhysicsException e)
            {
                stopped = $"tick {tick}: {e.Message}";
                break;
            }
            double ms = (Stopwatch.GetTimestamp() - start) * f;
            lastTick = tick;
            if (world.BodyCount != scene.ExpectedCount(tick)) throw new InvalidOperationException("body count");
            string h = "";
            if (hash || resumeAt == tick)
            {
                byte[] save = world.Save();
                h = Hash(save);
                if (resumeAt == tick)
                {
                    var loaded = SoftWorld.Load(save);
                    loaded.SimdMode = world.SimdMode;
                    if (!loaded.Save().AsSpan().SequenceEqual(save)) throw new InvalidOperationException("Load changed bytes");
                    world = loaded;
                }
            }
            // Measurements from the accepted state (outside the timed step).
            int n = world.BodyCount;
            if (pos.Length < n) { pos = new SoftVector3[n * 2]; rot = new SoftQuaternion[n * 2]; lin = new SoftVector3[n * 2]; ang = new SoftVector3[n * 2]; }
            world.CopyPoses(pos, rot);
            world.CopyVelocities(lin, ang);
            float maxVy = 0f, minBottom = float.MaxValue;
            int below = 0, deep = 0;
            for (int i = 0; i < n; i++)
            {
                maxVy = Math.Max(maxVy, Math.Abs(lin[i].Y));
                float bottom = Bottom(pos[i], rot[i], 0.2f) - scene.FloorY;
                minBottom = Math.Min(minBottom, bottom);
                if (pos[i].Y < scene.FloorY) below++;
                if (bottom < -0.05f) deep++;
            }
            belowEver = Math.Max(belowEver, below);
            deepEver = Math.Max(deepEver, deep);
            minBottomAll = Math.Min(minBottomAll, minBottom);
            allPen = Math.Max(allPen, st.MaxPenetration);
            clampsL += st.LinearClampCount; clampsA += st.AngularClampCount; clampsP += st.PositionClampCount; carryAll += st.PenetrationCarryCount;
            if (tick > ticks - 60)
            {
                last60Vy = Math.Max(last60Vy, maxVy);
                last60Pen = Math.Max(last60Pen, st.MaxPenetration);
                carryLast60 += st.PenetrationCarryCount;
            }
            steps.Add(ms);
            totals[0] += st.BroadTicks * f; totals[1] += st.NarrowTicks * f; totals[2] += st.PrepareTicks * f; totals[3] += st.SolveTicks * f; totals[4] += st.IntegrateTicks * f; totals[5] += ms;
            csv.Append(C, $"{tick},{n},{ms:F4},{st.BroadTicks * f:F4},{st.NarrowTicks * f:F4},{st.PrepareTicks * f:F4},{st.SolveTicks * f:F4},{st.IntegrateTicks * f:F4},");
            csv.Append(C, $"{st.PairCount},{st.NewPairCount},{st.RemovedPairCount},{st.RefitCount},{st.ManifoldCount},{st.PointCount},{st.SpeculativePointCount},{st.WarmStartedPointCount},");
            csv.Append(C, $"{st.LinearClampCount},{st.AngularClampCount},{st.PositionClampCount},{st.PenetrationCarryCount},{st.MaxPenetration:R},{maxVy:R},{minBottom:R},{below},{deep},{h}\n");
            if (tick == pngAt) Render.Boxes(Path.Combine(output, $"t{tick}.png"), pos.AsSpan(0, n), rot.AsSpan(0, n), 0.2f, scene.FloorY, scene.Floor3000);
        }
        File.WriteAllText(Path.Combine(output, "ticks.csv"), csv.ToString());

        // Final tilt distribution: angle between the box axis closest to up and world up.
        int finalCount = world.BodyCount;
        world.CopyPoses(pos, rot);
        int[] tiltBins = new int[5];   // <=0.5°, <=1°, <=5°, <=20°, >20°
        double maxTilt = 0;
        for (int i = 0; i < finalCount; i++)
        {
            var r = SoftMatrix3.FromRotation(rot[i]);
            double up = Math.Max(Math.Abs(r.M10), Math.Max(Math.Abs(r.M11), Math.Abs(r.M12)));
            double deg = Math.Acos(Math.Min(1.0, up)) * 180.0 / Math.PI;
            maxTilt = Math.Max(maxTilt, deg);
            tiltBins[deg <= 0.5 ? 0 : deg <= 1 ? 1 : deg <= 5 ? 2 : deg <= 20 ? 3 : 4]++;
        }
        var sorted = steps.ToArray();
        Array.Sort(sorted);
        double Pct(double p) => sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(p * sorted.Length) - 1)];
        // Steady-state timing: the ticks after the last birth (all bodies present).
        var tail = steps.Skip(Math.Min(steps.Count, scene.LastBirth)).ToArray();
        Array.Sort(tail);
        double TailPct(double p) => tail.Length == 0 ? 0 : tail[Math.Min(tail.Length - 1, (int)Math.Ceiling(p * tail.Length) - 1)];
        var json = new StringBuilder();
        json.Append('{');
        json.Append(C, $"\"scene\":\"{name}\",\"runtime\":\"{Runtime()}\",\"simd\":\"{world.SimdMode}\",\"ticks\":{ticks},\"completedTicks\":{lastTick},\"stopped\":{(stopped is null ? "null" : "\"" + stopped.Replace("\"", "'") + "\"")},");
        json.Append(C, $"\"bodies\":{finalCount},\"last60MaxAbsVy\":{last60Vy:R},\"last60MaxPenetration\":{last60Pen:R},\"maxPenetrationAnyTick\":{allPen:R},\"minBottomAnyTick\":{minBottomAll:R},");
        json.Append(C, $"\"maxBelowFloorCentres\":{belowEver},\"maxDeepBottoms\":{deepEver},\"linearClamps\":{clampsL},\"angularClamps\":{clampsA},\"positionClamps\":{clampsP},\"penetrationCarry\":{carryAll},\"penetrationCarryLast60\":{carryLast60},");
        json.Append(C, $"\"tilt\":{{\"le0_5\":{tiltBins[0]},\"le1\":{tiltBins[1]},\"le5\":{tiltBins[2]},\"le20\":{tiltBins[3]},\"gt20\":{tiltBins[4]},\"max\":{maxTilt:F3}}},");
        json.Append(C, $"\"stepMs\":{{\"median\":{Pct(0.5):F4},\"p95\":{Pct(0.95):F4},\"max\":{Pct(1):F4},\"afterSpawnMedian\":{TailPct(0.5):F4},\"afterSpawnP95\":{TailPct(0.95):F4}}},");
        json.Append(C, $"\"phaseMsTotal\":{{\"broad\":{totals[0]:F3},\"narrow\":{totals[1]:F3},\"prepare\":{totals[2]:F3},\"solve\":{totals[3]:F3},\"integrate\":{totals[4]:F3},\"step\":{totals[5]:F3}}},");
        json.Append(C, $"\"finalHash\":\"{Hash(world.Save())}\"");
        json.Append('}');
        File.WriteAllText(Path.Combine(output, "summary.json"), json.ToString());
        Console.WriteLine(json.ToString());
        return stopped is null ? 0 : 2;
    }

    // Lowest point of a box (half extent e on every axis) along world y.
    private static float Bottom(SoftVector3 p, SoftQuaternion q, float e)
    {
        var r = SoftMatrix3.FromRotation(q);
        return p.Y - e * (Math.Abs(r.M10) + Math.Abs(r.M11) + Math.Abs(r.M12));
    }
}
