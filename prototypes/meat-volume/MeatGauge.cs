using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>
/// How far each thing over the fire is, and how many seconds it still needs. Meat: its middle runs behind its mean by a gap that grows with the square
/// of its thickness until both warm equally fast, so the time left follows from the speed of the mean, already while the middle is still cold.
/// </summary>
internal sealed class MeatGauge(MeatVolume volume, MeatSoft soft, MeatHeat heat)
{
#if WEB
    public static readonly float Rare = WebCooking.Limit(0), Ready = WebCooking.Limit(1),
        Late = WebCooking.Limit(2), Over = WebCooking.Limit(3);
    internal static readonly float Crust = WebCooking.Limit(4), Charred = WebCooking.Limit(5);
#else
    public const float Rare = 45, Ready = 54, Late = 59, Over = 67;
    internal const float Crust = .22f, Charred = 2.6f;
#endif
    // Matches CookFlag in web/cooking.ts. UI code only maps these results to text.
    internal readonly record struct State(int Bits)
    {
        internal bool Turn => (Bits & 1) != 0;
        internal bool Ready => (Bits & 2) != 0;
        internal bool Dark => (Bits & 4) != 0;
        internal bool Black => (Bits & 8) != 0;
        internal bool Rare => (Bits & 16) != 0;
        internal bool Late => (Bits & 32) != 0;
        internal bool Over => (Bits & 64) != 0;
        internal bool Scorched => (Bits & 128) != 0;
        internal bool Warming => (Bits & 256) != 0;
        internal bool PlatterSteam => (Bits & 512) != 0;
    }
    internal static State Read(float core, float up = 0, float down = 0, float darkest = 0,
        float black = 0, float brown = 0)
    {
#if WEB
        return new(WebCooking.Read(core, up, down, darkest, black, brown));
#else
        return new((down > .40f && up < .16f ? 1 : 0) | (core >= Ready ? 2 : 0) |
            (darkest >= 2.15f ? 4 : 0) | (black > .15f ? 8 : 0) | (core >= Rare ? 16 : 0) |
            (core >= Late ? 32 : 0) | (core >= Over ? 64 : 0) | (brown > .7f ? 128 : 0) |
            (core >= 40 ? 256 : 0) | (core >= Ready - 1 && core < Late + .5f ? 512 : 0));
#endif
    }

    /// <summary>Seconds of cooking by which the middle of a lump of one gram runs behind its mean. Fitted to the runs of the check.</summary>
    private const float Lag = 10.5f;
    /// <summary>What is heavier is longer and not thicker: a whole leg of 1.6 kg is done after 155 to 175 seconds, hardly later than half a kilogram.</summary>
    private const float Thick = 450;
    public sealed class Lump
    {
        public int Anchor, Piece; public float Core, Mean, Grams, Seconds, Rate, Up, Down, Left = -1, /* the share of its outside that is black, as the guest judges it */ Black; public Vector3 Top; internal int Seen; internal float Last, Goal; internal readonly List<(float At, float Left)> Said = [];
        internal int Marks; internal float Darkest;
        /// <summary>The side below has browned and the one above has not.</summary>
        internal State Reading => Read(Core, Up, Down, Darkest, Black);
        public bool Turn => Reading.Turn;
    }
    private readonly List<Lump> lumps = []; public IReadOnlyList<Lump> Lumps => lumps; private int beat; private readonly float gram = (float)(volume.H * volume.H * volume.H * 1.06e6);
    /// <summary>For the check: what was said about the time left, and how long it then took.</summary>
    public List<(float Said, float Took, float Grams)> Kept { get; } = [];
    public List<double> Took { get; } = [];
    private const int Every = 5, Beats = 15;
    /// <summary>These lumps are gone: their cards go at once.</summary>
    public void Forget(HashSet<int> pieces) => lumps.RemoveAll(l => pieces.Contains(l.Piece));
    public Lump? Of(int piece) => lumps.Find(l => l.Piece == piece);

    /// <summary>Call once every sixtieth of a second. Cooking: whether a lump with this middle is over the fire. Speed: seconds of cooking in one second.</summary>
    public void Step(Func<int, Vector3, bool> cooking, float speed, int ticks = 1)
    {
        foreach (var l in lumps) if (l.Left > 0) l.Left = Math.Max(0, l.Left - ticks / 60f);
        int previous = beat;
        beat += ticks;
        if (previous / Beats == beat / Beats) return;
        long begun = System.Diagnostics.Stopwatch.GetTimestamp();
        var own = new Dictionary<int, List<int>>();
        // The active grains are in lattice order. Take precisely the old
        // every-fifth sample without walking the unheated rest of the deer.
        foreach (int i in heat.Active)
        {
            if (i % Every != 0 || !volume.Inside[i] || volume.Ribs && volume.IsBone(i)) continue;
            int p = soft.PieceOf(i);
            if (p < 0 || !heat.IsHot(p)) continue;
            if (!own.TryGetValue(p, out var list)) own[p] = list = [];
            list.Add(i);
        }
        foreach (var (piece, grains) in own)
        {
            if (!MeatKitchen.Hunt && grains.Count * Every * gram < 4) continue; Vector3 middle = default; var at = new Vector3[grains.Count]; var peak = new float[grains.Count]; float mean = 0; for (int n = 0; n < at.Length; n++) { at[n] = soft.At(grains[n]); middle += at[n]; peak[n] = heat.Peak[grains[n]]; mean += peak[n]; }
            middle /= at.Length; mean /= at.Length; if (!cooking(piece, middle)) continue; Array.Sort(peak); int quarter = Math.Max(1, peak.Length / 4); float core = 0; for (int n = 0; n < quarter; n++) core += peak[n]; core /= quarter;
            var l = lumps.Find(q => soft.PieceOf(q.Anchor) == piece); if (l is null) lumps.Add(l = new() { Anchor = grains[grains.Count / 2], Last = mean }); float past = (l.Seen == 0 ? Beats : beat - l.Seen) / 60f, pace = speed * (heat.Tempo?.Invoke(piece) ?? 1);
            float low = at.Min(q => q.Y), high = at.Max(q => q.Y), up = 0, down = 0, ups = 0, downs = 0, skin = 0, black = 0; for (int n = 0; n < at.Length; n++) { float t = (at[n].Y - low) / Math.Max(1e-4f, high - low), b = heat.Brown[grains[n]]; if (b <= 0 && !Open(grains[n])) continue; skin++; if (b > Charred) black++; if (t > .8f) { up += b; ups++; } else if (t < .2f) { down += b; downs++; } }
            l.Rate = l.Seconds == 0 ? 0 : l.Seconds < 1 ? (mean - l.Last) / past : l.Rate + ((mean - l.Last) / past - l.Rate) * .12f;
            (l.Piece, l.Core, l.Mean, l.Grams, l.Seen, l.Last, l.Top, l.Up, l.Down) = (piece, core, mean, grains.Count * Every * gram, beat, mean, middle with { Y = high }, up / Math.Max(1, ups), down / Math.Max(1, downs)); l.Seconds += past; l.Black = black / Math.Max(1, skin);
            foreach (var v in heat.Vents) if (v.Piece == piece) { l.Darkest = v.Darkest; break; }
            if (l.Goal > 0 && core >= l.Goal) { foreach (var (when, said) in l.Said) Kept.Add((said, l.Seconds - when, l.Grams)); l.Said.Clear(); }
            var reading = l.Reading;
            float goal = !reading.Ready ? Ready : !reading.Late ? Late : 0; if (goal == 0 || l.Rate < .04f || l.Seconds < 1) { l.Left = -1; continue; }
            float left = (goal - core) / l.Rate + Math.Max(0, Lag * MathF.Pow(Math.Min(l.Grams, Thick), 2 / 3f) / pace - (mean - core) / l.Rate); bool jump = l.Left < 0 || l.Goal != goal; l.Goal = goal; l.Left = jump ? left : l.Left + (left - l.Left) * .15f; if (l.Seconds >= 3 && l.Said.Count < 400) l.Said.Add((l.Seconds, l.Left));
        }
        lumps.RemoveAll(l => beat - l.Seen > 60); Took.Add(System.Diagnostics.Stopwatch.GetElapsedTime(begun).TotalMilliseconds); if (Took.Count > 4000) Took.Clear();
        bool Open(int i) { for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis); if (!volume.Linked(i, axis) || !volume.Inside[i + s] || !volume.Linked(i - s, axis) || !volume.Inside[i - s]) return true; } return false; }
    }
}
