using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>How long lumps of growing thickness need on the grate, in minutes of play. No GPU.</summary>
public static class ThickChecks
{
    /// <summary>Ten seconds of cooking pass in one of play, and on the grate six tenths of that.</summary>
    private const float Pace = 6;
    public static bool Run(string[] args)
    {
        bool old = args.Contains("--old"); double[] halves = [.010, .015, .020, .030, .040, .050]; var lines = new string[halves.Length * 2]; bool[] ok = new bool[lines.Length];
        Parallel.For(0, lines.Length, new() { MaxDegreeOfParallelism = 4 }, k =>
        {
            double half = halves[k / 2]; bool turns = k % 2 == 0;
            var (v, _, soft) = HeatChecks.Thick(half, half > .02 ? .004 : .002); var fire = new MeatFire(soft); soft.BoardHalf = new(-1, -1);
            var heat = new MeatHeat(v, soft) { Fire = fire, Even = !old }; for (int n = 0; n < 40; n++) soft.Step();
            int anchor = v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2); float rare = 0, ready = 0, late = 0, over = 0, blackAt = 0; string row = "";
            for (int s = 1; s <= 600; s++)
            {
                heat.Advance(Pace); soft.Step(); soft.Step(); if (turns && s % 40 == 0 && s <= 400) { HeatChecks.Turn(soft, anchor); for (int n = 0; n < 40; n++) soft.Step(); }
                if (s % 5 != 0) continue; var peak = new List<float>(); int skin = 0, black = 0, brown = 0; for (int i = 0; i < v.Inside.Length; i++) { if (!v.Inside[i]) continue; peak.Add(heat.Peak[i]); if (heat.IsOpen(i)) { skin++; if (heat.Brown[i] > 2.6f) black++; else if (heat.Brown[i] > .4f) brown++; } }
                peak.Sort(); float core = peak.Take(peak.Count / 4).Average(); if (rare == 0 && core >= MeatGauge.Rare) rare = s; if (ready == 0 && core >= MeatGauge.Ready) ready = s; if (late == 0 && core >= MeatGauge.Late) late = s; if (over == 0 && core >= MeatGauge.Over) over = s; if (blackAt == 0 && black > .3f * skin) blackAt = s;
                if (s is 60 or 120 or 180 or 300 or 600) row += $" | {s / 60} min {core:F0} C, brown {brown * 100 / skin} %, black {black * 100 / skin} %"; if (s >= 300 && over > 0) break;
            }
            lines[k] = $"{half * 200:F0} cm {(turns ? "turned" : "left  ")} rare {rare:F0} s, medium {ready:F0} s, late {late:F0} s, over {over:F0} s, a third black {blackAt:F0} s{row}"; ok[k] = !turns || ready is > 0 and <= 240 && (blackAt == 0 || blackAt > ready);
        });
        foreach (string s in lines) Console.WriteLine(s); bool all = old || ok.All(o => o); Console.WriteLine(all ? "ok   every thickness is done within four minutes and not black before" : "FAIL some thickness is not done within four minutes, or black before"); return all;
    }
}
