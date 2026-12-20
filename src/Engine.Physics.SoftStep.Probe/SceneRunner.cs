using System.Diagnostics;
using System.Globalization;
using System.Text;
using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

/// <summary>
/// soft-probe scene &lt;name&gt; --ticks N --out DIR [--scalar] [--hash] [--resume-at T] [--png T] [--speed]
/// Runs one scene and writes ticks.csv and summary.json with the measures of spec §7 / §7.1.
/// --speed skips the per-tick contact and energy measures (only the timed Step and Q1/Q2).
/// </summary>
internal static class SceneRunner
{
    private static readonly CultureInfo C = CultureInfo.InvariantCulture;
    private const float Slop2 = 0.010f;

    internal static int Run(string[] args)
    {
        string name = args.Length > 1 ? args[1] : throw new ArgumentException("scene name");
        int ticks = int.Parse(Program.Option(args, "--ticks") ?? "600", C);
        string output = Program.Option(args, "--out") ?? throw new ArgumentException("--out");
        bool hash = args.Contains("--hash");
        bool speedOnly = args.Contains("--speed");
        int resumeAt = int.Parse(Program.Option(args, "--resume-at") ?? "0", C);
        int pngAt = int.Parse(Program.Option(args, "--png") ?? "0", C);
        string? env = Environment.GetEnvironmentVariable("ENGINE_SOFTSTEP_SIMD");
        bool scalar = args.Contains("--scalar") || env == "0";
        Directory.CreateDirectory(output);

        var scene = Scene.Create(name);
        var world = scene.CreateWorld();
        world.SimdMode = scalar ? SoftSimdMode.Scalar : SoftSimdMode.Vector128;
        // S4: --threads N runs Step on N workers of an engine JobScheduler (1: the calling thread).
        int threads = int.Parse(Program.Option(args, "--threads") ?? "1", C);
        using var scheduler = threads > 1 ? new Engine.Core.Jobs.JobScheduler(threads) : null;
        world.Scheduler = scheduler;
        float g = -scene.Gravity;
        double f = 1000.0 / Stopwatch.Frequency;
        var csv = new StringBuilder();
        csv.AppendLine("tick,count,stepMs,broadMs,narrowMs,refreshMs,prepareMs,solveMs,integrateMs,pairs,newPairs,removedPairs,refits,refreshedPairs,manifolds,points,speculative,warm,linearClamps,angularClamps,positionClamps,carry,maxPenetration,q4Penetration,q4bPenetration,energy,energyRise,maxAbsVy,minBottom,below,deep,hash,stateHash,awake,woken,slept,maxV,maxWr,allocBytes,colors,overflow,colorMs,orderMs,sweepMs,finishMs,beginMs,endMs,sleepMs");
        var steps = new List<double>();
        var totals = new double[7];
        float last60Vy = 0f, last60Pen = 0f, allPen = 0f, minBottomAll = float.MaxValue, q4 = 0f, q4b = 0f;
        long clampsL = 0, clampsA = 0, clampsP = 0, carryAll = 0, carryLast60 = 0, refreshedAll = 0;
        int belowEver = 0, deepEver = 0, bornPairs = 0, q4Tick = 0;
        string q4Pair = "";
        // Q5′: energy rises beyond the rounding allowance; Q5′b: the same in ticks with a deep born overlap.
        double energyPrev = double.NaN, q5pMaxRise = double.NegativeInfinity, q5pbMaxRise = double.NegativeInfinity;
        int q5pViolations = 0, q5pFirstTick = 0, q5pbTicks = 0;
        // Q10: the first rebound apex of body 100.
        int bouncePhase = 0; float bounceApex = 0f, lastBottom100 = float.NaN;
        var born = new Dictionary<ulong, bool>();   // pairs with points last tick → born overlapping?
        string? stopped = null;
        int lastTick = 0;
        var ids = Array.Empty<uint>();
        var infos = Array.Empty<BodyInfo>();
        var pos = new SoftVector3[16]; var rot = new SoftQuaternion[16]; var lin = new SoftVector3[16]; var ang = new SoftVector3[16];

        for (int tick = 1; tick <= ticks; tick++)
        {
            scene.Births(world, tick);
            if (ids.Length != world.BodyCount)
            {
                ids = world.BodyIds();
                infos = ids.Select(id => scene.Bodies[id]).ToArray();
                int cap = ids.Length + 1;
                pos = new SoftVector3[cap]; rot = new SoftQuaternion[cap]; lin = new SoftVector3[cap]; ang = new SoftVector3[cap];
            }
            double energyBefore = speedOnly ? 0 : Energy(world, infos, pos, rot, lin, ang, g, scene.FloorY);
            if (double.IsNaN(energyPrev)) energyPrev = energyBefore;

            // All threads (the workers too); read outside the timed Step.
            long allocBefore = GC.GetTotalAllocatedBytes(true);
            long start = Stopwatch.GetTimestamp(), elapsed;
            SoftStepStatistics st;
            long allocBytes;
            try { st = world.Step(); elapsed = Stopwatch.GetTimestamp() - start; allocBytes = GC.GetTotalAllocatedBytes(true) - allocBefore; }
            catch (SoftPhysicsException e)
            {
                stopped = $"tick {tick}: {e.Message}";
                break;
            }
            double ms = elapsed * f;
            lastTick = tick;
            if (world.BodyCount != scene.ExpectedCount(tick)) throw new InvalidOperationException("body count");
            string h = ",";
            if (hash || resumeAt == tick)
            {
                byte[] save = world.Save();
                h = Program.Hash(save) + "," + Program.StateHash(world);
                if (resumeAt == tick)
                {
                    var loaded = SoftWorld.Load(save);
                    loaded.SimdMode = world.SimdMode;
                    loaded.Scheduler = world.Scheduler;
                    if (!loaded.Save().AsSpan().SequenceEqual(save)) throw new InvalidOperationException("Load changed bytes");
                    world = loaded;
                }
            }

            // Measures from the accepted state (outside the timed step).
            int n = world.BodyCount;
            world.CopyPoses(pos, rot);
            world.CopyVelocities(lin, ang);
            float maxVy = 0f, minBottom = float.MaxValue, maxV = 0f, maxWr = 0f;
            int below = 0, deep = 0;
            for (int i = 0; i < n; i++)
            {
                if (infos[i].Static) continue;
                maxVy = Math.Max(maxVy, Math.Abs(lin[i].Y));
                maxV = Math.Max(maxV, MathF.Sqrt(lin[i].LengthSquared()));
                maxWr = Math.Max(maxWr, MathF.Sqrt(ang[i].LengthSquared()) * (infos[i].Shape == SoftShapeKind.Sphere ? infos[i].Extent : infos[i].Extent * 1.7320508f));
                float bottom = Bottom(infos[i], pos[i], rot[i]) - scene.FloorY;
                minBottom = Math.Min(minBottom, bottom);
                if (pos[i].Y < scene.FloorY) below++;
                if (bottom < -0.05f) deep++;
                if (infos[i].Id == 100 && scene.IsBounce) TrackBounce(bottom, lin[i].Y, ref bouncePhase, ref bounceApex, ref lastBottom100);
            }
            belowEver = Math.Max(belowEver, below);
            deepEver = Math.Max(deepEver, deep);
            minBottomAll = Math.Min(minBottomAll, minBottom);
            allPen = Math.Max(allPen, st.MaxPenetration);
            clampsL += st.LinearClampCount; clampsA += st.AngularClampCount; clampsP += st.PositionClampCount; carryAll += st.PenetrationCarryCount;
            refreshedAll += st.RefreshedPairCount;

            float tickQ4 = 0f, tickQ4b = 0f;
            double energy = 0, rise = 0;
            if (!speedOnly)
            {
                // Q4 / Q4b: deepest point per pair; pairs born overlapping are kept apart (spec §7.1).
                var nowBorn = new Dictionary<ulong, bool>();
                bool deepBorn = false;
                foreach (var grp in world.ContactDiagnostics().GroupBy(p => ((ulong)p.BodyA << 32) | p.BodyB))
                {
                    float sep = grp.Min(p => p.Separation);
                    if (!born.TryGetValue(grp.Key, out bool overlapped))
                    {
                        int youngest = Math.Max(BirthTick(scene, grp.First().BodyA), BirthTick(scene, grp.First().BodyB));
                        overlapped = youngest == tick && grp.Min(p => p.InitialSeparation) < -Slop2;
                        if (overlapped) bornPairs++;
                    }
                    nowBorn[grp.Key] = overlapped;
                    if (overlapped) { tickQ4b = Math.Max(tickQ4b, -sep); if (-sep > Slop2) deepBorn = true; }
                    else if (-sep > tickQ4) { tickQ4 = -sep; if (tickQ4 > q4) { q4Pair = $"{grp.Key >> 32}/{grp.Key & 0xFFFFFFFF}"; q4Tick = tick; } }
                }
                born = nowBorn;
                q4 = Math.Max(q4, tickQ4);
                q4b = Math.Max(q4b, tickQ4b);

                // Q5′: the energy added by the step (births already counted in energyBefore).
                energy = Energy(world, infos, pos, rot, lin, ang, g, scene.FloorY);
                rise = energy - energyBefore;
                double allowance = 1e-5 * Math.Abs(energyPrev) + 1e-3;
                if (deepBorn) { q5pbMaxRise = Math.Max(q5pbMaxRise, rise); if (rise > allowance) q5pbTicks++; }
                else
                {
                    q5pMaxRise = Math.Max(q5pMaxRise, rise);
                    if (rise > allowance) { q5pViolations++; if (q5pFirstTick == 0) q5pFirstTick = tick; }
                }
                energyPrev = energy;
            }
            if (tick > ticks - 60)
            {
                last60Vy = Math.Max(last60Vy, maxVy);
                last60Pen = Math.Max(last60Pen, st.MaxPenetration);
                carryLast60 += st.PenetrationCarryCount;
            }
            steps.Add(ms);
            double refreshMs = st.RefreshTicks * f;
            totals[0] += st.BroadTicks * f; totals[1] += st.NarrowTicks * f - refreshMs; totals[2] += refreshMs; totals[3] += st.PrepareTicks * f;
            totals[4] += st.SolveTicks * f; totals[5] += st.IntegrateTicks * f; totals[6] += ms;
            csv.Append(C, $"{tick},{n},{ms:F4},{st.BroadTicks * f:F4},{st.NarrowTicks * f - refreshMs:F4},{refreshMs:F4},{st.PrepareTicks * f:F4},{st.SolveTicks * f:F4},{st.IntegrateTicks * f:F4},");
            csv.Append(C, $"{st.PairCount},{st.NewPairCount},{st.RemovedPairCount},{st.RefitCount},{st.RefreshedPairCount},{st.ManifoldCount},{st.PointCount},{st.SpeculativePointCount},{st.WarmStartedPointCount},");
            csv.Append(C, $"{st.LinearClampCount},{st.AngularClampCount},{st.PositionClampCount},{st.PenetrationCarryCount},{st.MaxPenetration:R},{tickQ4:R},{tickQ4b:R},{energy:F4},{rise:R},{maxVy:R},{minBottom:R},{below},{deep},{h},{st.AwakeBodyCount},{st.WokenIslandCount},{st.SleptIslandCount},{maxV:R},{maxWr:R},{allocBytes},{st.ColorCount},{st.OverflowPairCount},{st.ColorTicks * f:F4},{st.BroadOrderTicks * f:F4},{st.BroadSweepTicks * f:F4},{st.BroadFinishTicks * f:F4},{st.BeginTicks * f:F4},{st.EndTicks * f:F4},{st.SleepTicks * f:F4}\n");
            if (tick == pngAt)
            {
                var boxPos = new List<SoftVector3>(); var boxRot = new List<SoftQuaternion>();
                for (int i = 0; i < n; i++) if (infos[i].Shape == SoftShapeKind.Box && !infos[i].Static) { boxPos.Add(pos[i]); boxRot.Add(rot[i]); }
                Render.Boxes(Path.Combine(output, $"t{tick}.png"), boxPos.ToArray(), boxRot.ToArray(), 0.2f, scene.FloorY, scene.Floor3000, scene.Side > 24);
            }
        }
        File.WriteAllText(Path.Combine(output, "ticks.csv"), csv.ToString());

        // Final tilt (boxes only) and stack measures (Q9).
        int count = world.BodyCount;
        world.CopyPoses(pos, rot);
        int[] tiltBins = new int[5];   // <=0.5°, <=1°, <=5°, <=20°, >20°
        // Q6′ (spec §7.2): boxes tilted over 5° must touch another box (tick-end separation ≤ 2 slop).
        var touchesBox = new HashSet<uint>();
        foreach (var p in world.ContactDiagnostics())
        {
            if (p.Separation > Slop2) continue;
            bool aBox = scene.Bodies.TryGetValue(p.BodyA, out var ia) && !ia.Static && ia.Shape == SoftShapeKind.Box;
            bool bBox = scene.Bodies.TryGetValue(p.BodyB, out var ib) && !ib.Static && ib.Shape == SoftShapeKind.Box;
            if (aBox && bBox) { touchesBox.Add(p.BodyA); touchesBox.Add(p.BodyB); }
        }
        int tiltedFloorOrNone = 0, tiltedHeld = 0;
        int boxes = 0;
        double maxTilt = 0, maxShift = 0, maxDropRatio = 0;
        int stackViolations = 0;
        for (int i = 0; i < count; i++)
        {
            var info = infos[i];
            if (info.Static || info.Shape != SoftShapeKind.Box) continue;
            boxes++;
            var r = SoftMatrix3.FromRotation(rot[i]);
            double up = Math.Max(Math.Abs(r.M10), Math.Max(Math.Abs(r.M11), Math.Abs(r.M12)));
            double deg = Math.Acos(Math.Min(1.0, up)) * 180.0 / Math.PI;
            maxTilt = Math.Max(maxTilt, deg);
            tiltBins[deg <= 0.5 ? 0 : deg <= 1 ? 1 : deg <= 5 ? 2 : deg <= 20 ? 3 : 4]++;
            if (deg > 5) { if (touchesBox.Contains(info.Id)) tiltedHeld++; else tiltedFloorOrNone++; }
            if (scene.IsStack)
            {
                double shift = Math.Max(Math.Abs(pos[i].X - info.Start.X), Math.Abs(pos[i].Z - info.Start.Z));
                double drop = info.Start.Y - pos[i].Y, allowed = 0.01 * (info.Level + 1);
                maxShift = Math.Max(maxShift, shift);
                maxDropRatio = Math.Max(maxDropRatio, drop / allowed);
                if (shift > 0.01 || drop > allowed) stackViolations++;
            }
        }
        var sorted = steps.ToArray();
        Array.Sort(sorted);
        double Pct(double[] a, double p) => a.Length == 0 ? 0 : a[Math.Min(a.Length - 1, (int)Math.Ceiling(p * a.Length) - 1)];
        var tail = steps.Skip(Math.Min(steps.Count, scene.LastBirth)).ToArray();
        Array.Sort(tail);

        // Verdicts (spec §7 / §7.1). "n/a" where the criterion does not apply.
        var (allDeg, pctDeg) = scene.TiltRule;
        string Verdict(bool ok) => ok ? "pass" : "fail";
        string q1 = Verdict(stopped is null && lastTick == ticks);
        string q2 = Verdict(belowEver == 0 && deepEver == 0);
        string q3 = Verdict(last60Pen <= Slop2);
        string q4v = speedOnly ? "n/a" : Verdict(q4 <= 0.05f);
        string q5 = scene.Frictionless ? "n/a (Q5′)"
            : scene.IsPile ? (ticks >= 1200 ? Verdict(last60Vy <= 0.05f) : "n/a (Q5″ needs 1200 ticks)")
            : Verdict(last60Vy <= 0.05f);
        string q5p = speedOnly ? "n/a" : scene.Frictionless ? Verdict(q5pViolations == 0) : "n/a";
        string q6 = scene.IsPile ? (ticks >= 1200 ? Verdict(tiltedFloorOrNone == 0) : "n/a (Q6′ needs 1200 ticks)")
            : !double.IsNaN(allDeg) ? Verdict(maxTilt <= allDeg)
            : !double.IsNaN(pctDeg) ? Verdict(tiltBins[0] + tiltBins[1] + tiltBins[2] >= 0.95 * boxes) : "n/a";
        string q9 = scene.IsStack ? Verdict(stackViolations == 0) : "n/a";
        string q10 = scene.IsBounce ? Verdict(bounceApex >= 0.225f && bounceApex <= 0.275f) : "n/a";

        var json = new StringBuilder();
        json.Append('{');
        json.Append(C, $"\"scene\":\"{name}\",\"runtime\":\"{Program.Runtime()}\",\"simd\":\"{world.SimdMode}\",\"threads\":{threads},\"ticks\":{ticks},\"completedTicks\":{lastTick},\"stopped\":{(stopped is null ? "null" : "\"" + stopped.Replace("\"", "'") + "\"")},");
        json.Append(C, $"\"bodies\":{count},\"boxes\":{boxes},\"frictionless\":{(scene.Frictionless ? "true" : "false")},");
        json.Append(C, $"\"verdict\":{{\"Q1\":\"{q1}\",\"Q2\":\"{q2}\",\"Q3\":\"{q3}\",\"Q4\":\"{q4v}\",\"Q5\":\"{q5}\",\"Q5Rule\":\"{(scene.IsPile ? "Q5″" : "Q5")}\",\"Q6Rule\":\"{(scene.IsPile ? "Q6′" : "Q6")}\",\"Q5p\":\"{q5p}\",\"Q6\":\"{q6}\",\"Q9\":\"{q9}\",\"Q10\":\"{q10}\"}},");
        json.Append(C, $"\"last60MaxAbsVy\":{last60Vy:R},\"last60MaxPenetration\":{last60Pen:R},\"maxPenetrationAnyTick\":{allPen:R},");
        json.Append(C, $"\"q4\":{q4:R},\"q4Tick\":{q4Tick},\"q4Pair\":\"{q4Pair}\",\"q4b\":{q4b:R},\"bornOverlappingPairs\":{bornPairs},");
        json.Append(C, $"\"q5p\":{{\"violations\":{q5pViolations},\"firstTick\":{q5pFirstTick},\"maxRise\":{Num(q5pMaxRise)},\"bTicksOverAllowance\":{q5pbTicks},\"bMaxRise\":{Num(q5pbMaxRise)},\"finalEnergy\":{energyPrev:F3}}},");
        json.Append(C, $"\"minBottomAnyTick\":{minBottomAll:R},\"maxBelowFloorCentres\":{belowEver},\"maxDeepBottoms\":{deepEver},");
        json.Append(C, $"\"linearClamps\":{clampsL},\"angularClamps\":{clampsA},\"positionClamps\":{clampsP},\"penetrationCarry\":{carryAll},\"penetrationCarryLast60\":{carryLast60},\"refreshedPairs\":{refreshedAll},");
        json.Append(C, $"\"tilt\":{{\"le0_5\":{tiltBins[0]},\"le1\":{tiltBins[1]},\"le5\":{tiltBins[2]},\"le20\":{tiltBins[3]},\"gt20\":{tiltBins[4]},\"gt5HeldByBox\":{tiltedHeld},\"gt5FloorOrNone\":{tiltedFloorOrNone},\"max\":{maxTilt:F3}}},");
        json.Append(C, $"\"stack\":{{\"maxShift\":{maxShift:F5},\"maxDropRatio\":{maxDropRatio:F3},\"violations\":{stackViolations}}},\"bounceApex\":{bounceApex:R},");
        json.Append(C, $"\"stepMs\":{{\"median\":{Pct(sorted, 0.5):F4},\"p95\":{Pct(sorted, 0.95):F4},\"max\":{Pct(sorted, 1):F4},\"afterSpawnMedian\":{Pct(tail, 0.5):F4},\"afterSpawnP95\":{Pct(tail, 0.95):F4}}},");
        json.Append(C, $"\"phaseMsTotal\":{{\"broad\":{totals[0]:F3},\"narrow\":{totals[1]:F3},\"refresh\":{totals[2]:F3},\"prepare\":{totals[3]:F3},\"solve\":{totals[4]:F3},\"integrate\":{totals[5]:F3},\"step\":{totals[6]:F3}}},");
        json.Append(C, $"\"finalHash\":\"{Program.Hash(world.Save())}\"");
        json.Append('}');
        File.WriteAllText(Path.Combine(output, "summary.json"), json.ToString());
        Console.WriteLine(json.ToString());
        return stopped is null ? 0 : 2;
    }

    private static string Num(double x) => double.IsInfinity(x) ? "null" : x.ToString("R", CultureInfo.InvariantCulture);

    private static int BirthTick(Scene scene, uint id) => scene.Bodies.TryGetValue(id, out var b) ? b.BirthTick : 0;   // planes: 0

    // Total mechanical energy of the dynamic bodies (isotropic inertia: cubes and spheres).
    private static double Energy(SoftWorld world, BodyInfo[] infos, SoftVector3[] pos, SoftQuaternion[] rot, SoftVector3[] lin, SoftVector3[] ang, float g, float floorY)
    {
        int n = world.BodyCount;
        if (infos.Length != n) return double.NaN;
        world.CopyPoses(pos, rot);
        world.CopyVelocities(lin, ang);
        double e = 0;
        for (int i = 0; i < n; i++)
        {
            var b = infos[i];
            if (b.Static) continue;
            double v2 = (double)lin[i].X * lin[i].X + (double)lin[i].Y * lin[i].Y + (double)lin[i].Z * lin[i].Z;
            double w2 = (double)ang[i].X * ang[i].X + (double)ang[i].Y * ang[i].Y + (double)ang[i].Z * ang[i].Z;
            e += 0.5 * b.Mass * v2 + 0.5 * b.Inertia * w2 + b.Mass * g * ((double)pos[i].Y - floorY);
        }
        return e;
    }

    // Q10: phase 0 falling, 1 first contact seen (moving up or resting), 2 apex done.
    private static void TrackBounce(float bottom, float vy, ref int phase, ref float apex, ref float last)
    {
        if (phase == 0 && bottom < 0.02f && vy >= 0f) { phase = 1; apex = bottom; }
        else if (phase == 1)
        {
            apex = Math.Max(apex, bottom);
            if (vy < 0f && bottom < 0.02f) phase = 2;
        }
        last = bottom;
    }

    // Lowest point along world y: box (half extent e on every axis) or sphere.
    private static float Bottom(BodyInfo b, SoftVector3 p, SoftQuaternion q)
    {
        if (b.Shape == SoftShapeKind.Sphere) return p.Y - b.Extent;
        var r = SoftMatrix3.FromRotation(q);
        return p.Y - b.Extent * (Math.Abs(r.M10) + Math.Abs(r.M11) + Math.Abs(r.M12));
    }
}
