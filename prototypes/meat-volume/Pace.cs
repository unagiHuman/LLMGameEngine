using System.Diagnostics;
using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>Twelve cuts without a picture: how long the parts of the calculation take, and one number for where the meat ends up.</summary>
internal static class Pace
{
    public static bool Run(bool longer)
    {
        var (volume, surface) = MeatChecks.Make(MeatShapes.Size, .002, MeatShapes.Haunch); var soft = new MeatSoft(volume, surface); var scene = new MeatScene(volume, surface, soft); for (int n = 0; n < 20; n++) soft.Step();
        Vector3 half = new(0, 0, .13f), travel = Vector3.Normalize(new(.12f, -1, 0)), at = default; string[] names = ["contacts", "cells", "touching", "find edge", "sever", "regroup", "faces", "points"]; var trail = new System.Text.StringBuilder();
        var rows = new List<(int Stroke, double Step, double Cut, double Refresh, double Move)>(); var from = new long[8]; int strokes = longer ? 24 : 12;
        for (int frame = 0; frame < strokes * 75; frame++)
        {
            int phase = frame % 75, k = frame / 75; if (phase == 0) { at = new(.085f - k % 12 * .0056f - .0072f, scene.BoardTop + .115f, 0); soft.LiftBlade(); }
            if (k % 4 == 0 && phase == 0) Array.Copy(soft.Spent, from, 8);
            long a = Stopwatch.GetTimestamp(); if (phase < 41) { soft.Slice(at - half, at + half); soft.Knife = new(at - half, at + half, travel); at += travel * .003f; } else if (phase == 41) soft.LiftBlade();
            long b = Stopwatch.GetTimestamp(); if (phase < 41) scene.Refresh(); long c = Stopwatch.GetTimestamp(); scene.Move(); long d = Stopwatch.GetTimestamp(); soft.Step(); long e = Stopwatch.GetTimestamp();
            double Ms(long x) => x * 1000.0 / Stopwatch.Frequency; rows.Add((k, Ms(e - d), Ms(b - a), Ms(c - b), Ms(d - c))); if (phase == 74) trail.Append(soft.Fingerprint()).Append(' ');
            if (k % 4 != 3 || phase != 74) continue; var set = rows.Where(r => r.Stroke > k - 4).ToArray(); string Q(Func<(int Stroke, double Step, double Cut, double Refresh, double Move), double> f, bool cutting = false) { var v = set.Where((_, n) => !cutting || n % 75 < 41).Select(f).Order().ToArray(); return $"{v[v.Length / 2]:F2}/{v[v.Length * 95 / 100]:F2}/{v[^1]:F2}"; }
            Console.WriteLine($"to stroke {k + 1}, median/p95/worst ms: step {Q(r => r.Step)}, while cutting: cut {Q(r => r.Cut, true)}, gather faces {Q(r => r.Refresh, true)}, move points {Q(r => r.Move, true)}; {soft.CellCount} cells, {soft.SampleCount} points, {soft.PairCount} pairs, {scene.MeshCount} meshes, {scene.UploadedVertices} drawn");
            Console.WriteLine("  mean ms per step or per cutting step: " + string.Join(", ", names.Select((name, n) => $"{name} {Ms(soft.Spent[n] - from[n]) / (n < 3 ? 300 : 164):F2}")));
        }
        Console.WriteLine($"collections {GC.CollectionCount(0)} {GC.CollectionCount(1)} {GC.CollectionCount(2)}, pauses {GC.GetTotalPauseDuration().TotalMilliseconds:F0} ms, allocated {GC.GetTotalAllocatedBytes() >> 20} MB"); Console.WriteLine("end " + trail); return true;
    }
}
