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
                "scene" => SceneRunner.Run(args),
                "selftest" => SelfTests.Run(Option(args, "--out") ?? throw new ArgumentException("--out")),
                "isa" => Isa.Run(Option(args, "--out") ?? throw new ArgumentException("--out")),
                "example" => Example.Run(),
                "deep" => Debug.Deep(args),
                "trace" => Trace.Run(args),
                "fast" => Fast.Run(args),
                "body" => BodyTrace.Run(args),
                "origin" => Origin.Run(args),
                "energy" => Energy.Run(args),
                "drift" => Drift.Run(args),
                "warm" => WarmLoss.Run(args),
                "lean" => Lean.Run(args),
                "erise" => EnergyRise.Run(args),
                "roll" => Roll.Run(args),
                "contacts" => ContactStats.Run(args),
                "tilt" => Tilt.Run(args),
                "column" => Column.Run(args),
                "gain" => Gain.Run(args),
                "pile" => Pile.Run(args),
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

    /// <summary>State hash from public queries only (independent of the Save layout and contract): per body in id
    /// order the id and the bits of position, rotation, linear and angular velocity, then the remembered point count.
    /// Used to compare builds whose Save formats differ (S3 with sleep off against S2).</summary>
    internal static string StateHash(SoftWorld world)
    {
        var ids = world.BodyIds();
        Array.Sort(ids);
        var buffer = new byte[ids.Length * 56 + 4];
        int o = 0;
        foreach (uint id in ids)
        {
            var p = world.GetPose(id); var v = world.GetVelocity(id);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(o), id); o += 4;
            foreach (float x in (ReadOnlySpan<float>)[p.Position.X, p.Position.Y, p.Position.Z, p.Rotation.X, p.Rotation.Y, p.Rotation.Z, p.Rotation.W,
                v.Linear.X, v.Linear.Y, v.Linear.Z, v.Angular.X, v.Angular.Y, v.Angular.Z])
            { System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(o), x); o += 4; }
        }
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(o), world.RememberedContactPoints);
        return Hash(buffer);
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

internal static class Drift
{
    // soft-probe drift <scene> [--every n]: largest sideways shift, drop and tilt of the
    // bodies over time (stacks: is the drift a creep or a start transient?).
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int every = int.Parse(Program.Option(args, "--every") ?? "50", c);
        var world = scene.CreateWorld();
        for (int t = 1; t <= 600; t++)
        {
            scene.Births(world, t);
            world.Step();
            if (t % every != 0 && t > 10) continue;
            double shift = 0, drop = 0, tilt = 0; uint worst = 0;
            foreach (uint id in world.BodyIds())
            {
                var b = scene.Bodies[id];
                if (b.Static) continue;
                var p = world.GetPose(id);
                double s = Math.Max(Math.Abs(p.Position.X - b.Start.X), Math.Abs(p.Position.Z - b.Start.Z));
                if (s > shift) { shift = s; worst = id; }
                drop = Math.Max(drop, b.Start.Y - p.Position.Y);
                var r = SoftMatrix3.FromRotation(p.Rotation);
                double up = Math.Max(Math.Abs(r.M10), Math.Max(Math.Abs(r.M11), Math.Abs(r.M12)));
                tilt = Math.Max(tilt, Math.Acos(Math.Min(1.0, up)) * 180.0 / Math.PI);
            }
            var wp = world.GetPose(worst).Position; var wv = world.GetVelocity(worst);
            Console.WriteLine($"t{t} maxShift {shift:F5} (body {worst} level {scene.Bodies[worst].Level} x {wp.X:F4} vx {wv.Linear.X:F5}) maxDrop {drop:F5} maxTilt {tilt:F3} pen {world.LastStatistics.MaxPenetration:F4}");
        }
        return 0;
    }
}

internal static class WarmLoss
{
    // soft-probe warm <scene> <from> <to>: pairs whose feature ids change between ticks
    // (their points lose the warm start).
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int from = int.Parse(args[2], c), to = int.Parse(args[3], c);
        var world = scene.CreateWorld();
        Dictionary<ulong, SoftContactPoint[]>? prev = null;
        var counts = new Dictionary<string, int>();
        for (int t = 1; t <= to; t++)
        {
            scene.Births(world, t);
            world.Step();
            var now = world.ContactDiagnostics().GroupBy(p => ((ulong)p.BodyA << 32) | p.BodyB).ToDictionary(g => g.Key, g => g.ToArray());
            if (t > from && prev is not null)
                foreach (var (key, pts) in now)
                {
                    if (!prev.TryGetValue(key, out var old)) continue;
                    var a = string.Join(' ', old.Select(p => p.Feature.ToString("x8")));
                    var b = string.Join(' ', pts.Select(p => p.Feature.ToString("x8")));
                    if (a == b) continue;
                    string kind = $"{old.Length}->{pts.Length} refB {(old[0].Feature >> 31)}->{(pts[0].Feature >> 31)} edge {((old[0].Feature >> 30) & 1)}->{((pts[0].Feature >> 30) & 1)}";
                    counts[kind] = counts.GetValueOrDefault(kind) + 1;
                    if (t <= from + 3)
                        Console.WriteLine($"t{t} {key >> 32}/{key & 0xFFFFFFFF} [{a}] -> [{b}] n ({pts[0].Normal.X:F3},{pts[0].Normal.Y:F3},{pts[0].Normal.Z:F3}) sep {string.Join(' ', pts.Select(p => p.Separation.ToString("F4", c)))}");
                }
            prev = now;
        }
        foreach (var (k, v) in counts.OrderByDescending(x => x.Value)) Console.WriteLine($"{v,6} {k}");
        return 0;
    }
}

internal static class Lean
{
    // soft-probe lean <scene> [--ticks n]: at the end, the boxes leaning over 20 degrees by
    // what holds them (floor only / other boxes), and the moving bodies.
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int ticks = int.Parse(Program.Option(args, "--ticks") ?? "600", c);
        var world = scene.CreateWorld();
        for (int t = 1; t <= ticks; t++) { scene.Births(world, t); world.Step(); }
        var contacts = world.ContactDiagnostics().Where(p => p.Separation <= 0.01f).ToArray();
        var touch = new Dictionary<uint, HashSet<uint>>();
        foreach (var p in contacts)
        {
            (touch.TryGetValue(p.BodyA, out var sa) ? sa : touch[p.BodyA] = new()).Add(p.BodyB);
            (touch.TryGetValue(p.BodyB, out var sb) ? sb : touch[p.BodyB] = new()).Add(p.BodyA);
        }
        int floorOnly = 0, withBoxes = 0, none = 0, moving = 0, movingLean = 0;
        var heights = new int[6];
        var lines = new List<string>();
        foreach (uint id in world.BodyIds())
        {
            var pose = world.GetPose(id); var v = world.GetVelocity(id);
            var r = SoftMatrix3.FromRotation(pose.Rotation);
            double up = Math.Max(Math.Abs(r.M10), Math.Max(Math.Abs(r.M11), Math.Abs(r.M12)));
            double deg = Math.Acos(Math.Min(1.0, up)) * 180.0 / Math.PI;
            double speed = Math.Sqrt(v.Linear.X * v.Linear.X + v.Linear.Y * v.Linear.Y + v.Linear.Z * v.Linear.Z);
            double spin = Math.Sqrt(v.Angular.X * v.Angular.X + v.Angular.Y * v.Angular.Y + v.Angular.Z * v.Angular.Z);
            bool isMoving = speed > 0.05 || spin > 0.25;
            if (isMoving) { moving++; if (lines.Count < 12) lines.Add($"  moving id {id} tilt {deg:F1} y {pose.Position.Y - scene.FloorY:F3} v ({v.Linear.X:F3},{v.Linear.Y:F3},{v.Linear.Z:F3}) w {spin:F2} touching [{string.Join(',', touch.GetValueOrDefault(id) ?? new HashSet<uint>())}]"); }
            if (deg <= 20) continue;
            if (isMoving) movingLean++;
            var set = touch.GetValueOrDefault(id) ?? new HashSet<uint>();
            bool floor = set.Contains(2u) || set.Contains(1u);
            int boxes = set.Count(x => x > 2);
            if (boxes > 0) withBoxes++; else if (floor) floorOnly++; else none++;
            int level = (int)Math.Clamp((pose.Position.Y - scene.FloorY) / 0.4, 0, 5);
            heights[level]++;
            if (boxes == 0 && lines.Count < 12)
                lines.Add($"  id {id} tilt {deg:F1} y {pose.Position.Y - scene.FloorY:F3} v {speed:F3} w {spin:F2} touching [{string.Join(',', set)}]");
        }
        Console.WriteLine($"lean>20: held by boxes {withBoxes}, floor only {floorOnly}, no contact {none}; moving bodies {moving} (leaning {movingLean}); lean by centre height /0.4 m: {string.Join(' ', heights)}");
        foreach (var l in lines) Console.WriteLine(l);
        return 0;
    }
}

internal static class EnergyRise
{
    // soft-probe erise <scene> <tick>: per-body energy change in that tick (largest gains)
    // with the body's contacts after the tick.
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int at = int.Parse(args[2], c);
        var world = scene.CreateWorld();
        float g = -scene.Gravity;
        Dictionary<uint, (double E, SoftVector3 V, SoftVector3 W, float Y)> Snap()
        {
            var d = new Dictionary<uint, (double, SoftVector3, SoftVector3, float)>();
            foreach (uint id in world.BodyIds())
            {
                var b = scene.Bodies[id];
                if (b.Static) continue;
                var p = world.GetPose(id); var v = world.GetVelocity(id);
                double e = 0.5 * b.Mass * ((double)v.Linear.X * v.Linear.X + (double)v.Linear.Y * v.Linear.Y + (double)v.Linear.Z * v.Linear.Z)
                    + 0.5 * b.Inertia * ((double)v.Angular.X * v.Angular.X + (double)v.Angular.Y * v.Angular.Y + (double)v.Angular.Z * v.Angular.Z)
                    + b.Mass * g * ((double)p.Position.Y - scene.FloorY);
                d[id] = (e, v.Linear, v.Angular, p.Position.Y);
            }
            return d;
        }
        for (int t = 1; t < at; t++) { scene.Births(world, t); world.Step(); }
        scene.Births(world, at);
        var before = Snap();
        var st = world.Step();
        var after = Snap();
        double total = after.Sum(x => x.Value.E) - before.Sum(x => x.Value.E);
        Console.WriteLine($"tick {at}: total change {total:F5} J, refreshed pairs {st.RefreshedPairCount}, points {st.PointCount}");
        var cs = world.ContactDiagnostics();
        foreach (var (id, a) in after.OrderByDescending(x => x.Value.E - before[x.Key].E).Take(4))
        {
            var b = before[id];
            Console.WriteLine($" body {id} dE {a.E - b.E:F5} v ({b.V.X:F3},{b.V.Y:F3},{b.V.Z:F3})->({a.V.X:F3},{a.V.Y:F3},{a.V.Z:F3}) w ({b.W.X:F2},{b.W.Y:F2},{b.W.Z:F2})->({a.W.X:F2},{a.W.Y:F2},{a.W.Z:F2}) y {b.Y:F4}->{a.Y:F4}");
            foreach (var p in cs.Where(p => p.BodyA == id || p.BodyB == id))
                Console.WriteLine($"    pair {p.BodyA}/{p.BodyB} f {p.Feature:x8} sep {p.Separation:F4} s0 {p.InitialSeparation:F4} n ({p.Normal.X:F3},{p.Normal.Y:F3},{p.Normal.Z:F3}) λ {p.NormalImpulse:F4}");
        }
        return 0;
    }
}

internal static class Roll
{
    // soft-probe roll <resistance>: a sphere (r 0.2, m 1) rolling at 2 m/s on the floor
    // (friction 0.6, g 9.81). Prints speed and travel; theory for a solid sphere:
    // a = resistance g / 1.4 (stops after v / a, travel v^2 / 2a).
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        float mu = float.Parse(args[1], c);
        var m = new SoftMaterial(0.6f, 0f, mu);
        var world = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -9.81f, 0f) }, [new SoftPlane(1, SoftVector3.UnitY, 0f, new SoftMaterial(0.6f, 0f))]);
        world.AddBody(SoftBodyDefinition.Sphere(10, 0.2f, 1f, m), new SoftBodyState(new(0f, 0.2f, 0f), SoftQuaternion.Identity, new(2f, 0f, 0f), new(0f, 0f, -10f)));
        double a = mu * 9.81 / 1.4;
        Console.WriteLine(mu > 0 ? $"theory: stop after {2.0 / a:F2} s, travel {4.0 / (2 * a):F3} m" : "theory: rolls on at 2 m/s");
        int stop = 0;
        for (int t = 1; t <= 640; t++)
        {
            world.Step();
            var v = world.GetVelocity(10); var p = world.GetPose(10);
            if (stop == 0 && Math.Abs(v.Linear.X) < 0.001f) stop = t;
            if (t % 64 == 0) Console.WriteLine($"t {t / 64.0:F2} s x {p.Position.X:F3} vx {v.Linear.X:F4} wz {v.Angular.Z:F3} y {p.Position.Y:F4}");
        }
        var e = world.GetPose(10);
        Console.WriteLine($"stopped at {(stop > 0 ? (stop / 64.0).ToString("F2", c) + " s" : "-")}, x {e.Position.X:F3}");
        return 0;
    }
}

internal static class ContactStats
{
    // soft-probe contacts <scene> <tick> [--threads n]: S6 diagnostic. The contact points at the end of the tick by
    // initial separation band and whether they carry a normal impulse; pairs with and without points.
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int until = int.Parse(args[2], c);
        var world = scene.CreateWorld();
        int threads = int.Parse(Program.Option(args, "--threads") ?? "1", c);
        using var jobs = threads > 1 ? new Engine.Core.Jobs.JobScheduler(threads) : null;
        if (jobs is not null) world.Scheduler = jobs;
        if (Environment.GetEnvironmentVariable("ENGINE_SOFTSTEP_SIMD") == "0") world.SimdMode = SoftSimdMode.Scalar;
        for (int t = 1; t <= until; t++) { scene.Births(world, t); world.Step(); }
        Array.Clear(world.PassTicks); Array.Clear(world.StageTicks);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int t = until + 1; t <= until + 20; t++) { scene.Births(world, t); world.Step(); }
        double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency / 20;
        Console.WriteLine($"20 ticks: step {sw.Elapsed.TotalMilliseconds / 20:F2} ms/tick; passes warm {world.PassTicks[0] * f:F2} bias {world.PassTicks[1] * f:F2} relax {world.PassTicks[2] * f:F2} restitution {world.PassTicks[3] * f:F2}; split {world.StageTicks[0] * f:F2} merge {world.StageTicks[1] * f:F2} finish {world.StageTicks[2] * f:F2}");
        var pts = world.ContactDiagnostics();
        float[] bands = [-0.01f, -0.005f, 0f, 0.001f, 0.005f, 0.01f, 0.02f, 0.05f, 0.1f, 1e9f];
        Console.WriteLine($"tick {until} points {pts.Length} pairs {world.PairsForDiagnostics().Length} withPoints {world.PairsForDiagnostics().Count(p => p.Points > 0)}");
        float lo = float.NegativeInfinity;
        foreach (float hi in bands)
        {
            var sel = pts.Where(p => p.InitialSeparation > lo && p.InitialSeparation <= hi).ToArray();
            Console.WriteLine($"  s0 in ({lo},{hi}]: {sel.Length} loaded {sel.Count(p => p.NormalImpulse > 0f)} endSep<=0 {sel.Count(p => p.Separation <= 0f)}");
            lo = hi;
        }
        var byPair = pts.GroupBy(p => ((ulong)p.BodyA << 32) | p.BodyB).ToArray();
        Console.WriteLine($"  pairs with points {byPair.Length}: none loaded {byPair.Count(g => g.All(p => p.NormalImpulse == 0f))}, all s0>0 {byPair.Count(g => g.All(p => p.InitialSeparation > 0f))}, all s0>0 none loaded {byPair.Count(g => g.All(p => p.InitialSeparation > 0f && p.NormalImpulse == 0f))}");
        var st = world.LastStatistics;
        Console.WriteLine($"  stats manifolds {st.ManifoldCount} points {st.PointCount} speculative {st.SpeculativePointCount}");
        return 0;
    }
}

internal static class Tilt
{
    // soft-probe tilt <scene> <ticks> [--every n] [--threads n]: S6 diagnostic for Q6. Every n ticks: boxes within 5°,
    // tilted boxes by height layer, and of the tilted ones how many turn (|ω| > 0.05) and their mean |ω|.
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int ticks = int.Parse(args[2], c), every = int.Parse(Program.Option(args, "--every") ?? "50", c);
        int threads = int.Parse(Program.Option(args, "--threads") ?? "1", c);
        var world = scene.CreateWorld();
        using var jobs = threads > 1 ? new Engine.Core.Jobs.JobScheduler(threads) : null;
        if (jobs is not null) world.Scheduler = jobs;
        for (int t = 1; t <= ticks; t++)
        {
            scene.Births(world, t); world.Step();
            if (t % every != 0) continue;
            int flat = 0, total = 0, turning = 0; double wsum = 0, tiltSum = 0;
            var layers = new int[8];
            var ids = new List<string>();
            foreach (uint id in world.BodyIds())
            {
                var pose = world.GetPose(id); var v = world.GetVelocity(id);
                var r = SoftMatrix3.FromRotation(pose.Rotation);
                double up = Math.Max(Math.Abs(r.M10), Math.Max(Math.Abs(r.M11), Math.Abs(r.M12)));
                double deg = Math.Acos(Math.Min(1.0, up)) * 180.0 / Math.PI;
                total++;
                if (deg <= 5) { flat++; continue; }
                double w = Math.Sqrt(v.Angular.X * v.Angular.X + v.Angular.Y * v.Angular.Y + v.Angular.Z * v.Angular.Z);
                if (w > 0.05) turning++;
                wsum += w; tiltSum += deg;
                layers[(int)Math.Clamp((pose.Position.Y - scene.FloorY) / 0.4, 0, 7)]++;
                if (ids.Count < 6) ids.Add($"{id}:{deg:F1}@({pose.Position.X:F2},{pose.Position.Y:F2},{pose.Position.Z:F2})w({v.Angular.X:F2},{v.Angular.Y:F2},{v.Angular.Z:F2})");
            }
            int tilted = total - flat;
            Console.WriteLine($"tick {t} boxes {total} flat {flat} tilted {tilted} turning {turning} mean|w| {(tilted > 0 ? wsum / tilted : 0):F3} meanTilt {(tilted > 0 ? tiltSum / tilted : 0):F1} layers [{string.Join(',', layers)}] {string.Join(' ', ids)}");
        }
        return 0;
    }
}

internal static class Column
{
    // soft-probe column <x> <z> <resting> [--ticks n]: S6 diagnostic. A column of resting 0.4 m boxes (frictionless,
    // gravity -5, as P1flat) at (x, z) and one more dropped from y 5 at -3 m/s at tick 1; per tick the angular velocity
    // and x, z velocity of each box (printed while any box turns or slides).
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        float x = float.Parse(args[1], c), z = float.Parse(args[2], c);
        int resting = int.Parse(args[3], c), ticks = int.Parse(Program.Option(args, "--ticks") ?? "120", c);
        var none = new SoftMaterial(0f, 0f);
        var world = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -5f, 0f) }, [new SoftPlane(2u, SoftVector3.UnitY, 0f, none)]);
        int drops = int.Parse(Program.Option(args, "--drops") ?? "0", c), gap = int.Parse(Program.Option(args, "--gap") ?? "64", c);
        for (int k = 0; k < resting; k++)
            world.AddBody(SoftBodyDefinition.Box((uint)(10 + k), new(0.2f, 0.2f, 0.2f), 1f, none), SoftBodyState.At(new(x, 0.2f + 0.4f * k, z)));
        for (int k = 0; k < drops; k++)
        {
            world.AddBody(SoftBodyDefinition.Box((uint)(50 + k), new(0.2f, 0.2f, 0.2f), 1f, none), new SoftBodyState(new(x, 5f, z), SoftQuaternion.Identity, new(0f, -3f, 0f), default));
            for (int t = 1; t <= gap; t++) world.Step();
        }
        for (int t = 1; t <= 60; t++) world.Step();
        if (Program.Option(args, "--drop") != "0")
            world.AddBody(SoftBodyDefinition.Box(99u, new(0.2f, 0.2f, 0.2f), 1f, none), new SoftBodyState(new(x, 5f, z), SoftQuaternion.Identity, new(0f, -3f, 0f), default));
        for (int t = 1; t <= ticks; t++)
        {
            world.Step();
            double energy = 0;
            foreach (uint id in world.BodyIds())
            {
                var ve = world.GetVelocity(id); var pe = world.GetPose(id);
                energy += 0.5 * ((double)ve.Linear.X * ve.Linear.X + (double)ve.Linear.Y * ve.Linear.Y + (double)ve.Linear.Z * ve.Linear.Z)
                    + 0.5 * (0.32 / 12.0) * ((double)ve.Angular.X * ve.Angular.X + (double)ve.Angular.Y * ve.Angular.Y + (double)ve.Angular.Z * ve.Angular.Z) + 5.0 * pe.Position.Y;
            }
            var line = new System.Text.StringBuilder(FormattableString.Invariant($"t{t} E {energy:F4}"));
            bool any = false;
            foreach (uint id in world.BodyIds())
            {
                var v = world.GetVelocity(id); var p = world.GetPose(id);
                if (MathF.Abs(v.Angular.X) + MathF.Abs(v.Angular.Y) + MathF.Abs(v.Angular.Z) + MathF.Abs(v.Linear.X) + MathF.Abs(v.Linear.Z) > 1e-6f) any = true;
                var rr = SoftMatrix3.FromRotation(p.Rotation);
                double tilt = Math.Acos(Math.Min(1.0, Math.Max(Math.Abs(rr.M10), Math.Max(Math.Abs(rr.M11), Math.Abs(rr.M12))))) * 180.0 / Math.PI;
                line.Append(c, $" | {id} tilt {tilt:F3} x {p.Position.X:F4} y {p.Position.Y:F3} vy {v.Linear.Y:F3} vxz ({v.Linear.X:E1},{v.Linear.Z:E1}) w ({v.Angular.X:E1},{v.Angular.Y:E1},{v.Angular.Z:E1})");
            }
            if (any || t % 20 == 0) Console.WriteLine(line);
        }
        return 0;
    }
}

internal static class Gain
{
    // soft-probe gain <scene> <from> <to>: S6 diagnostic for Q5′. Per tick in [from, to]: the five boxes whose energy
    // (box of mass 1, I = 0.0267, gravity of the scene) rose most, with velocity and height.
    internal static int Run(string[] args)
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        var scene = Scene.Create(args[1]);
        int from = int.Parse(args[2], c), to = int.Parse(args[3], c);
        var world = scene.CreateWorld();
        var before = new System.Collections.Generic.Dictionary<uint, double>();
        double g = -scene.Gravity;
        double E(uint id)
        {
            var v = world.GetVelocity(id); var p = world.GetPose(id);
            double lin = v.Linear.X * (double)v.Linear.X + v.Linear.Y * (double)v.Linear.Y + v.Linear.Z * (double)v.Linear.Z;
            double ang = v.Angular.X * (double)v.Angular.X + v.Angular.Y * (double)v.Angular.Y + v.Angular.Z * (double)v.Angular.Z;
            return 0.5 * lin + 0.5 * (1.0 / 12.0 * 0.32) * ang + g * p.Position.Y;
        }
        for (int t = 1; t <= to; t++)
        {
            if (t >= from) { before.Clear(); foreach (uint id in world.BodyIds()) before[id] = E(id); }
            scene.Births(world, t); world.Step();
            if (t < from) continue;
            var list = new System.Collections.Generic.List<(double d, uint id)>();
            double sum = 0;
            foreach (uint id in world.BodyIds()) if (before.TryGetValue(id, out double e0)) { double d = E(id) - e0; sum += d; list.Add((d, id)); }
            list.Sort((x, y) => y.d.CompareTo(x.d));
            if (Program.Option(args, "--at") is { } at)
            {
                float ax = float.Parse(at.Split(',')[0], c), az = float.Parse(at.Split(',')[1], c);
                var cl = new System.Text.StringBuilder($"t{t} total {sum:F4}");
                foreach (uint id in world.BodyIds())
                {
                    var p = world.GetPose(id); var v = world.GetVelocity(id);
                    if (MathF.Abs(p.Position.X - ax) > 0.3f || MathF.Abs(p.Position.Z - az) > 0.3f) continue;
                    cl.Append(c, $" | {id} y {p.Position.Y:F4} vy {v.Linear.Y:F3}");
                }
                Console.WriteLine(cl);
                continue;
            }
            var line = new System.Text.StringBuilder($"t{t} total {sum:F4}");
            for (int i = 0; i < Math.Min(5, list.Count); i++)
            {
                var (d, id) = list[i];
                var v = world.GetVelocity(id); var p = world.GetPose(id);
                line.Append(c, $" | {id} dE {d:F4} y {p.Position.Y:F3} v ({v.Linear.X:F2},{v.Linear.Y:F2},{v.Linear.Z:F2}) w ({v.Angular.X:F2},{v.Angular.Y:F2},{v.Angular.Z:F2})");
            }
            Console.WriteLine(line);
        }
        return 0;
    }
}
