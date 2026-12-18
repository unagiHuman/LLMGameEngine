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
                "deep" => Debug.Deep(args),
                "trace" => Trace.Run(args),
                "fast" => Fast.Run(args),
                "body" => BodyTrace.Run(args),
                "origin" => Origin.Run(args),
                "energy" => Energy.Run(args),
                "spheres" => Spheres.Run(),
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

internal static class Debug
{
    // soft-probe deep <scene> <tick>: run to the tick and print the deepest contacts and their bodies.
    internal static int Deep(string[] args)
    {
        var scene = Scene.Create(args[1]);
        int until = int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
        var world = scene.CreateWorld();
        for (int t = 1; t <= until; t++) { scene.Births(world, t); world.Step(); }
        var pts = world.ContactDiagnostics().OrderBy(p => p.Separation).Take(int.Parse(Program.Option(args, "--top") ?? "8", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        foreach (var p in pts)
        {
            Console.WriteLine($"pair {p.BodyA}/{p.BodyB} feature 0x{p.Feature:x8} sep {p.Separation:F4} n ({p.Normal.X:F3},{p.Normal.Y:F3},{p.Normal.Z:F3}) λ {p.NormalImpulse:F4} spec0 {p.Speculative}");
            foreach (uint id in new[] { p.BodyA, p.BodyB })
            {
                if (!world.Contains(id)) continue;
                var pose = world.GetPose(id); var vel = world.GetVelocity(id);
                Console.WriteLine($"   body {id} p ({pose.Position.X:F3},{pose.Position.Y:F3},{pose.Position.Z:F3}) q ({pose.Rotation.X:F3},{pose.Rotation.Y:F3},{pose.Rotation.Z:F3},{pose.Rotation.W:F3}) v ({vel.Linear.X:F3},{vel.Linear.Y:F3},{vel.Linear.Z:F3}) w ({vel.Angular.X:F3},{vel.Angular.Y:F3},{vel.Angular.Z:F3})");
            }
        }
        return 0;
    }
}

internal static class Trace
{
    // soft-probe trace <scene> <from> <to> <idA> <idB>: every point of one pair per tick.
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int from = int.Parse(args[2], c), to = int.Parse(args[3], c);
        uint a = uint.Parse(args[4], c), b = uint.Parse(args[5], c);
        var world = scene.CreateWorld();
        for (int t = 1; t <= to; t++)
        {
            scene.Births(world, t);
            world.Step();
            if (t < from) continue;
            var pts = world.ContactDiagnostics().Where(p => p.BodyA == a && p.BodyB == b).ToArray();
            ulong key = ((ulong)a << 32) | b;
            var pair = world.PairsForDiagnostics().Where(x => x.Key == key).ToArray();
            var fa = world.FatBoxForDiagnostics(a); var fb = world.FatBoxForDiagnostics(b);
            var sa = world.GetVelocity(a);
            Console.WriteLine($"    pair {(pair.Length > 0 ? "yes " + pair[0].Points : "no")} fatA y {fa.Min.Y:F3}..{fa.Max.Y:F3} fatB y {fb.Min.Y:F3}..{fb.Max.Y:F3} vA ({sa.Linear.X:F2},{sa.Linear.Y:F2},{sa.Linear.Z:F2}) wA ({sa.Angular.X:F2},{sa.Angular.Y:F2},{sa.Angular.Z:F2})");
            var pa = world.GetPose(a); var pb = world.GetPose(b); var wb = world.GetVelocity(b);
            Console.WriteLine($"t{t} A y {pa.Position.Y:F3} B ({pb.Position.X:F3},{pb.Position.Y:F3},{pb.Position.Z:F3}) vB ({wb.Linear.X:F2},{wb.Linear.Y:F2},{wb.Linear.Z:F2}) wB ({wb.Angular.X:F2},{wb.Angular.Y:F2},{wb.Angular.Z:F2}) points {pts.Length}");
            foreach (var p in pts)
                Console.WriteLine($"    0x{p.Feature:x8} sep {p.Separation:F4} n ({p.Normal.X:F3},{p.Normal.Y:F3},{p.Normal.Z:F3}) λ {p.NormalImpulse:F4} spec0 {p.Speculative}");
        }
        return 0;
    }
}

internal static class Fast
{
    // soft-probe fast <scene> <tick> [--top n]: the bodies with the largest |vy| and their contacts.
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int until = int.Parse(args[2], c);
        int top = int.Parse(Program.Option(args, "--top") ?? "3", c);
        var world = scene.CreateWorld();
        for (int t = 1; t <= until; t++) { scene.Births(world, t); world.Step(); }
        var ids = world.BodyIds().OrderByDescending(id => MathF.Abs(world.GetVelocity(id).Linear.Y)).Take(top).ToArray();
        var all = world.ContactDiagnostics();
        foreach (uint id in ids)
        {
            var pose = world.GetPose(id); var vel = world.GetVelocity(id);
            Console.WriteLine($"body {id} p ({pose.Position.X:F3},{pose.Position.Y:F3},{pose.Position.Z:F3}) q ({pose.Rotation.X:F3},{pose.Rotation.Y:F3},{pose.Rotation.Z:F3},{pose.Rotation.W:F3}) v ({vel.Linear.X:F3},{vel.Linear.Y:F3},{vel.Linear.Z:F3}) w ({vel.Angular.X:F3},{vel.Angular.Y:F3},{vel.Angular.Z:F3})");
            foreach (var p in all.Where(p => p.BodyA == id || p.BodyB == id))
                Console.WriteLine($"   pair {p.BodyA}/{p.BodyB} f 0x{p.Feature:x8} sep {p.Separation:F4} n ({p.Normal.X:F3},{p.Normal.Y:F3},{p.Normal.Z:F3}) λ {p.NormalImpulse:F4}");
        }
        return 0;
    }
}

internal static class BodyTrace
{
    // soft-probe body <scene> <from> <to> <id>: one body per tick with its contacts.
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int from = int.Parse(args[2], c), to = int.Parse(args[3], c);
        uint id = uint.Parse(args[4], c);
        bool points = Program.Option(args, "--points") is not null;
        var world = scene.CreateWorld();
        for (int t = 1; t <= to; t++)
        {
            scene.Births(world, t);
            world.Step();
            if (t < from || !world.Contains(id)) continue;
            var pose = world.GetPose(id); var vel = world.GetVelocity(id);
            var cs = world.ContactDiagnostics().Where(p => p.BodyA == id || p.BodyB == id).ToArray();
            float ke = 0.5f * (vel.Linear.X * vel.Linear.X + vel.Linear.Y * vel.Linear.Y + vel.Linear.Z * vel.Linear.Z);
            Console.WriteLine($"t{t} p ({pose.Position.X:F3},{pose.Position.Y:F3},{pose.Position.Z:F3}) v ({vel.Linear.X:F3},{vel.Linear.Y:F3},{vel.Linear.Z:F3}) w ({vel.Angular.X:F2},{vel.Angular.Y:F2},{vel.Angular.Z:F2}) ke {ke:F3} pts {cs.Length} minSep {(cs.Length > 0 ? cs.Min(p => p.Separation) : 0f):F4} sumλ {cs.Sum(p => p.NormalImpulse):F4}");
            if (points)
                foreach (var p in cs)
                    Console.WriteLine($"   pair {p.BodyA}/{p.BodyB} f 0x{p.Feature:x8} sep {p.Separation:F4} n ({p.Normal.X:F3},{p.Normal.Y:F3},{p.Normal.Z:F3}) λ {p.NormalImpulse:F4}");
        }
        return 0;
    }
}

internal static class Origin
{
    // soft-probe origin <scene> [--ticks n]: splits the Q4 maximum by where the depth came
    // from. A pair "born overlapping" had a point deeper than 2 slop in the first tick it
    // had points (the bodies were created overlapping); every other pair got its depth
    // from the motion and the solver. Diagnostic only: the Q4 verdict uses all pairs.
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int ticks = int.Parse(Program.Option(args, "--ticks") ?? "600", c);
        var world = scene.CreateWorld();
        var born = new SortedDictionary<ulong, bool>();
        float bornMax = 0f, motionMax = 0f; int bornTick = 0, motionTick = 0; ulong bornKey = 0, motionKey = 0;
        for (int t = 1; t <= ticks; t++)
        {
            scene.Births(world, t);
            world.Step();
            foreach (var g in world.ContactDiagnostics().GroupBy(p => ((ulong)p.BodyA << 32) | p.BodyB))
            {
                float deepest = g.Min(p => p.Separation);
                if (!born.TryGetValue(g.Key, out bool overlapped))
                {
                    overlapped = deepest < -0.01f && g.Key >> 32 != 2; // the floor plane is id 2
                    born[g.Key] = overlapped;
                }
                if (overlapped) { if (-deepest > bornMax) { bornMax = -deepest; bornTick = t; bornKey = g.Key; } }
                else if (-deepest > motionMax) { motionMax = -deepest; motionTick = t; motionKey = g.Key; }
            }
        }
        int bornPairs = born.Values.Count(v => v);
        Console.WriteLine($"{{\"scene\":\"{args[1]}\",\"pairsSeen\":{born.Count},\"bornOverlappingPairs\":{bornPairs},\"bornOverlappingMax\":{bornMax.ToString("R", c)},\"bornTick\":{bornTick},\"bornPair\":\"{bornKey >> 32}/{bornKey & 0xFFFFFFFF}\",\"otherMax\":{motionMax.ToString("R", c)},\"otherTick\":{motionTick},\"otherPair\":\"{motionKey >> 32}/{motionKey & 0xFFFFFFFF}\"}}");
        return 0;
    }
}

internal static class Energy
{
    // soft-probe energy <scene> [--every n]: total mechanical energy (linear + rotational
    // kinetic + potential above the floor) after the last birth. With restitution 0 it can
    // only fall unless the solver adds energy (push-out). Cubes of half 0.2, mass 1 only.
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int every = int.Parse(Program.Option(args, "--every") ?? "25", c);
        var world = scene.CreateWorld();
        const float inertia = 1f / 12f * (0.16f + 0.16f);
        double previous = double.NaN, rises = 0;
        for (int t = 1; t <= 600; t++)
        {
            scene.Births(world, t);
            world.Step();
            if (t <= scene.LastBirth) continue;
            double kl = 0, kr = 0, pe = 0;
            foreach (uint id in world.BodyIds())
            {
                var v = world.GetVelocity(id); var p = world.GetPose(id);
                kl += 0.5 * (v.Linear.X * v.Linear.X + v.Linear.Y * v.Linear.Y + v.Linear.Z * v.Linear.Z);
                kr += 0.5 * inertia * (v.Angular.X * v.Angular.X + v.Angular.Y * v.Angular.Y + v.Angular.Z * v.Angular.Z);
                pe += 5.0 * (p.Position.Y - scene.FloorY);
            }
            double e = kl + kr + pe;
            if (!double.IsNaN(previous) && e > previous) rises += e - previous;
            previous = e;
            if (t % every == 0) Console.WriteLine($"t{t} E {e:F3} kinLin {kl:F3} kinRot {kr:F3} pot {pe:F3} sumOfRises {rises:F3}");
        }
        return 0;
    }
}

internal static class Spheres
{
    // soft-probe spheres: the shapes the J11 scenes do not use. Sphere on the floor, on a
    // static box, a sphere stack, a box on a sphere-free floor next to a sphere, a sphere
    // rolling off a tilted static box onto the floor. 600 ticks at 64 Hz, friction 0.6.
    // Prints the last 60 ticks' |vy| max and the deepest point of any tick (spec §7 Q3/Q4/Q5 style).
    internal static int Run()
    {
        var m = SoftMaterial.Default;
        var world = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -9.81f, 0f) }, [new SoftPlane(1, SoftVector3.UnitY, 0f, m)]);
        world.AddBody(SoftBodyDefinition.Sphere(10, 0.25f, 1f, m), new SoftBodyState(new(0f, 2f, 0f), SoftQuaternion.Identity, new(0f, -3f, 0f), default));
        world.AddBody(SoftBodyDefinition.StaticBox(11, new(0.5f, 0.25f, 0.5f), m), SoftBodyState.At(new(3f, 0.25f, 0f)));
        world.AddBody(SoftBodyDefinition.Sphere(12, 0.3f, 2f, m), SoftBodyState.At(new(3.1f, 1.5f, 0.05f)));
        for (uint k = 0; k < 4; k++)
            world.AddBody(SoftBodyDefinition.Sphere(20 + k, 0.2f, 1f, m), SoftBodyState.At(new(-3f + 0.002f * k, 0.5f + 0.5f * k, 0f)));
        world.AddBody(SoftBodyDefinition.Box(30, new(0.2f, 0.2f, 0.2f), 1f, m), SoftBodyState.At(new(0f, 1f, 3f)));
        world.AddBody(SoftBodyDefinition.Sphere(31, 0.2f, 1f, m), new SoftBodyState(new(0.3f, 3f, 3f), SoftQuaternion.Identity, new(0f, -2f, 0f), default));
        world.AddBody(SoftBodyDefinition.StaticBox(40, new(1f, 0.05f, 0.5f), m), new SoftBodyState(new(-3f, 1f, 4f), SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), 0.3f)));
        world.AddBody(SoftBodyDefinition.Sphere(41, 0.2f, 1f, m), SoftBodyState.At(new(-2.6f, 2f, 4f)));
        float deepest = 0f, vy60 = 0f;
        for (int t = 1; t <= 600; t++)
        {
            var st = world.Step();
            deepest = MathF.Max(deepest, st.MaxPenetration);
            if (t > 540) foreach (uint id in world.BodyIds()) vy60 = MathF.Max(vy60, MathF.Abs(world.GetVelocity(id).Linear.Y));
        }
        foreach (uint id in world.BodyIds())
        {
            var p = world.GetPose(id).Position;
            Console.WriteLine($"body {id} at ({p.X:F3},{p.Y:F3},{p.Z:F3})");
        }
        Console.WriteLine($"spheres: maxPenetrationAnyTick {deepest:F4} last60MaxAbsVy {vy60:G3}");
        return 0;
    }
}
