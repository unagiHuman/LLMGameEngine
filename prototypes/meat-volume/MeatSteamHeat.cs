using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>One buried packet. Centre is the bottom of the meat; stones use world XZ. Cold or absent stones supply zero heat.</summary>
internal readonly record struct MeatSteamHeat(int Grain, Vector3 Centre, bool LongLeaf, bool SmallStones,
    Vector2 First, float HeatA, Vector2 Second, float HeatB)
{
    internal static float Cool(float heat, float dt, bool small) => Math.Max(0, heat - dt / (small ? 115 : 150));

    // The steam cue and the serving suggestion must agree even for a cut with a cool edge.
    internal static float Core(List<float> peaks)
    {
        peaks.Sort();
        int low = Math.Max(1, peaks.Count / 4);
        double sum = 0;
        for (int i = 0; i < low; i++) sum += peaks[i];
        return (float)(sum / low);
    }

    internal float Cover(Vector3 p)
    {
        float x = (p.X - Centre.X) / (LongLeaf ? .10f : .07f);
        float z = (p.Z - Centre.Z) / (LongLeaf ? .04f : .07f);
        // The folded seam leaks a little before the edge of the leaf.
        return Math.Clamp((1 - x * x - z * z) / .30f, 0, 1);
    }

    internal float Warmth(Vector3 p)
    {
        float radius = SmallStones ? .033f : .046f;
        float rise = Math.Max(0, p.Y - Centre.Y) * 1.2f;
        float From(Vector2 stone, float heat)
        {
            float x = p.X - stone.X, z = p.Z - stone.Y;
            float distance = (x * x + z * z + rise * rise) / (radius * radius);
            // A freshly heated stone sustains saturated steam as it cools from full to 80%.
            // Half spreads through the packet. Direct heat falls away from each stone.
            return Math.Clamp(heat * 1.25f, 0, 1) * (.5f + .5f / (1 + distance));
        }
        float a = From(First, HeatA);
        if (!SmallStones) return a;
        float b = From(Second, HeatB);
        return Math.Min(1, Math.Max(a, b) + .19f * Math.Min(a, b));
    }

#if !IOS
    /// <summary>Compare the same footprint and elapsed time through the actual grain solver, without drawing a frame.</summary>
    internal static bool Check()
    {
        static (float Core, float Water, float Rim, float Juice, bool History) Cook(double half, Vector2 stone, bool openEdge, float heat)
        {
            var (v, _, soft) = HeatChecks.Thick(half, .004);
            int anchor = v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2);
            var h = new MeatHeat(v, soft) { Even = true };
            // Leave the same small sear on one face before every transfer.
            int sear = v.Some(1).First(i => !v.Inside[i + v.Step(1)]);
            h.Brown[sear] = .6f;
            var centre = new Vector3(0, soft.PlateTop, openEdge ? .033f : 0);
            h.Steam = new(anchor, centre, openEdge, false, stone, heat, default, 0);
            h.Advance(1);
            bool first = h.SteamedAt(anchor) == 0;
            for (int n = 1; n < 240; n++) h.Advance(1);
            float rim = v.Some(1).Where(i => soft.At(i).Z < -.017f).Average(i => h.Water[i]);
            bool kept = first && (h.SteamedAt(anchor) > 0) == (heat > 0) &&
                h.Brown[sear] == .6f && v.Some(1).All(i => i == sear || h.Brown[i] == 0);
            float peak = h.Peak[anchor], water = h.Water[anchor];
            float core = h.SteamCore, mean = h.SteamWater, juice = h.SteamJuice;
            var packet = h.Steam;
            h.Steam = null;
            h.Steam = packet;
            kept &= h.SteamJuice == juice && h.SteamCore == h.Room && h.SteamWater == 1;
            h.Steam = null;
            h.Advance(.1f);
            return (core, mean, rim, juice,
                kept && h.Peak[anchor] >= peak && h.Water[anchor] <= water && h.Brown[sear] >= .6f);
        }
        var thin = Cook(.008, default, false, 1);
        var thick = Cook(.020, default, false, 1);
        var far = Cook(.008, new(.080f, .040f), false, 1);
        var edge = Cook(.008, default, true, 1);
        var cold = Cook(.008, default, false, 0);
        bool ok = thin.Core > thick.Core + 4 && thin.Core > far.Core + 4 && thin.Core > edge.Core + 2
            && thin.Rim > edge.Rim + .02f && thin.Juice > 0 && cold.Core == 20 && cold.Water == 1
            && thin.History && thick.History && far.History && edge.History && cold.History;
        Console.WriteLine($"earth heat 24 s: core 16/40 mm {thin.Core:F2}/{thick.Core:F2}, offset {far.Core:F2}, edge {edge.Core:F2}, cold {cold.Core:F2}; rim water covered/open {thin.Rim:F3}/{edge.Rim:F3}, juice {thin.Juice:F2} g, retained sear and heat {thin.History && thick.History && far.History && edge.History && cold.History}: {(ok ? "OK" : "FAIL")}");
        // 110 g medallions at normal speed. Allow five seconds off the coals to wrap and cover.
        static (float Ready, float Core) Time(MeatWildSite site, double thickness)
        {
            // The thick chunk has the same footprint as the 40 mm one, with 50% more meat.
            double radius = Math.Sqrt(.110 / (1060 * Math.PI * Math.Min(.04, thickness)));
            var (v, s) = MeatChecks.Make(new(.10, thickness + .02, .10), .002,
                p => Math.Max(Math.Sqrt(p.X * p.X + p.Z * p.Z) - radius, Math.Abs(p.Y) - thickness / 2));
            var soft = HeatChecks.OnPlate(new MeatSoft(v, s));
            var h = new MeatHeat(v, soft) { Even = true };
            int anchor = v.Index(v.Nx / 2, v.Ny / 2, v.Nz / 2);
            float x = site.SmallStones ? .032f : 0;
            float ready = 0, core = 0;
            for (int n = 1; n <= 600 && (ready == 0 || n <= 270); n++)
            {
                float heat = Cool(1, 5 + .1f * n, site.SmallStones);
                h.Steam = new(anchor, new(0, soft.PlateTop, 0), site.LongLeaf, site.SmallStones, new(-x, 0), heat, new(x, 0), heat);
                h.Advance(1);
                if (n == 270) core = h.SteamCore;
                if (ready == 0 && h.SteamCore >= MeatGauge.Ready) ready = n * .1f;
            }
            return (ready, core);
        }
        for (int i = 1; i <= 4; i++)
        {
            var a = Time(new(i), .030);
            var b = Time(new(i), .040);
            var c = Time(new(i), .060);
            bool timed = a.Ready >= 20 && a.Ready < b.Ready && b.Ready <= 35 && c.Ready > 35
                && a.Core >= MeatGauge.Ready && b.Core >= MeatGauge.Ready && c.Core < MeatGauge.Ready;
            Console.WriteLine($"earth woods {i}, 110/110/165 g 30/40/60 mm ready {a.Ready:F1}/{b.Ready:F1}/{c.Ready:F1} s, 27 s core {a.Core:F2}/{b.Core:F2}/{c.Core:F2} C: {(timed ? "OK" : "FAIL")}");
            ok &= timed;
        }
        return ok;
    }
#endif
}

public sealed partial class MeatHeat
{
    private MeatSteamHeat? pendingSteam;
    private bool freshPacket;
    private float exposure;
    private int openedGrain = -1;
    private double openedAt;
    internal MeatSteamHeat? Steam
    {
        get => pendingSteam;
        set
        {
            if (value is { } nextPacket && pendingSteam?.Grain != nextPacket.Grain)
            {
                // A new card must never read the previous dinner's core, even before the first solver step.
                freshPacket = true;
                SteamCore = Room;
                SteamWater = 1;
                exposure = 0;
                // On an immediate re-fold the same juices are still on the leaf (15 s at normal speed).
                if (openedGrain != nextPacket.Grain || Seconds - openedAt > 150) SteamJuice = 0;
                openedGrain = -1;
            }
            else if (value is null && pendingSteam is { } last)
            {
                openedGrain = last.Grain;
                openedAt = Seconds;
            }
            pendingSteam = value;
        }
    }
    internal float SteamCore { get; private set; } = 20;
    internal float SteamWater { get; private set; } = 1;
    internal float SteamJuice { get; private set; }

    // A pass can span several frames. Use one snapshot for all its workers.
    private MeatSteamHeat packet;
    private int steamPiece = -1;
    private const float InLeaf = -2; // Face.Glow is -1 in the pot, nonnegative over a fire.
    private float[] leafCover = [];
    private readonly List<int> steamSamples = [];
    private readonly List<float> steamPeaks = [];
    private Paged<byte>? steamed;
    // Stays with the meat through later cuts. Zero means never steamed; 1..255 records the extent of cover.
    internal int SteamedAt(int i) => steamed is null ? 0 : steamed[i];

    private bool ChooseSteam()
    {
        var nextPacket = Steam.GetValueOrDefault();
        int nextPiece = Steam.HasValue ? soft.PieceOf(nextPacket.Grain) : -1;
        bool changed = freshPacket || steamPiece != nextPiece || nextPiece >= 0 &&
            (packet.Grain != nextPacket.Grain || packet.LongLeaf != nextPacket.LongLeaf || !packet.Centre.Equals(nextPacket.Centre));
        freshPacket = false;
        packet = nextPacket;
        steamPiece = nextPiece;
        return changed;
    }

    // Only rebuild when cuts or the active list change. A closed packet cannot move.
    private void IndexSteam()
    {
        steamSamples.Clear();
        if (steamPiece < 0) return;
        if (leafCover.Length < active.Length) leafCover = new float[active.Length];
        void Sample(int i)
        {
            if (!volume.IsBone(i) && volume.Kind?[i] != MeatFlank.Gap) steamSamples.Add(i);
        }
        for (int n = 0; n < active.Length; n++)
        {
            int i = active[n];
            if (soft.PieceOf(i) != steamPiece) { leafCover[n] = 0; continue; }
            leafCover[n] = packet.Cover(soft.At(i));
            // Same indices as volume.Some(5) in NeedsHeat, without scanning the rest of the deer.
            if (i % 5 == 0) Sample(i);
        }
        if (steamSamples.Count == 0) foreach (var (id, i) in soft.LiveCells()) if (id == steamPiece) Sample(i);
    }

    private void ReadSteam(float dose)
    {
        // Merely putting a grilled cut in the pit must not replace its crust score.
        // Count one second of full steam (longer if the stones are cooler or further away).
        const float threshold = 10;
        if (exposure < threshold && (exposure += dose) >= threshold)
        {
            steamed ??= new(Temperature.Length);
            for (int n = 0; n < active.Length; n++)
            {
                int i = active[n];
                if (soft.PieceOf(i) == steamPiece) steamed[i] = (byte)(1 + MathF.Round(254 * leafCover[n]));
            }
        }
        steamPeaks.Clear();
        float water = 0;
        foreach (int i in steamSamples) { steamPeaks.Add(PeakAt(i)); water += Water[i]; }
        SteamWater = steamSamples.Count == 0 ? 1 : water / steamSamples.Count;
        SteamCore = steamSamples.Count == 0 ? Room : MeatSteamHeat.Core(steamPeaks);
    }

    private float SteamSkin(ref Face face, float dt, float inner, float h, float t)
    {
        float cover = face.Height, heat = face.Gap;
        float target = Room + (99 - Room) * heat * (.70f + .30f * cover);
        float hide = Worn is null ? 0 : Worn[face.Grain];
        float contact = (AirContact + (95 + 405 * cover) * heat) * (1 - .55f * hide);
        face.Press = 0;
        face.Dry = Math.Max(0, face.Dry - dt * cover * heat * .02f);
        // The leaf catches condensation. Ends sticking out lose liquid to the soil.
        if (Evaporates && heat > 0)
        {
            float lost = (.00006f + .0031f * (1 - cover)) * heat * dt;
            int i = face.Grain;
            Water[i] = Math.Max(.1f, Water[i] - lost * face.Share / (h * WaterPerVolume * filled[i]));
        }
        return (contact * target + inner * t) / (contact + inner);
    }
}
