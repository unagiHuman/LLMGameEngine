using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>
/// Heat inside the meat, one temperature per grain. It flows only through links that hold, so a cut stops it.
/// From the temperature follow colour, firmness and crust; none of them goes back when the meat cools.
/// Units are metres, seconds, watts and degrees Celsius. Heat does not pass between lumps that lie on each other.
/// </summary>
public sealed partial class MeatHeat
{
    public const float Conductivity = .48f, HeatPerVolume = 3.7e6f, BoilHeat = 2.26e6f, WaterPerVolume = 780;
    public float Room { get; init; } = 20;
    /// <summary>Watts per square metre and degree between a hot plate and meat pressed on it.</summary>
    public float PlateContact { get; init; } = 700;
    public float AirContact { get; init; } = 12;
    public bool Evaporates { get; init; } = true;
    /// <summary>For checks: every surface is held against a bath of this temperature instead of plate and air.</summary>
    public float? Bath { get; init; }
    public float PlateTemperature = 210;
    /// <summary>Set: the meat lies on an open grate over embers instead of on a plate.</summary>
    public MeatFire? Fire;
    /// <summary>W/m2K from steam and fat to the sides just above the plate. Chosen by eye against films of griddled steak, not measured.</summary>
    private const float Wrap = 220;

    public readonly Paged<float> Temperature, Cooked, Firm, Water, Brown;
    /// <summary>The highest temperature a grain ever had. Doneness follows it.</summary>
    public readonly Paged<float> Peak;
    /// <summary>Share of a grain's cube that is meat: the blade may pass close to a grain or far from it.</summary>
    private readonly Paged<float> filled;
    private readonly Paged<float> next; private readonly Paged<bool> exposed; private readonly MeatVolume volume; private readonly MeatSoft soft;
    internal struct Face { public int Grain, Upper, Lower; public float Between; public sbyte Axis, Way; public float Depth, Share, Part, Dry, Skin, Gap, Height, Press, Steam, Smoke, Glow; }
    private Face[] faces = []; private int[] active = []; private byte[] near = []; private int seenVersion = -1; private HashSet<int> hot = [];
    /// <summary>Changes whenever the look of the meat may have changed.</summary>
    public int Version { get; private set; }
    public double Seconds { get; private set; }
    internal bool IsOpen(int grain) => exposed[grain];
    /// <summary>Thick lumps let heat through faster than real meat, so that they are done in minutes of play.</summary>
    public bool Even;
    /// <summary>Half the thickness, as volume over surface, up to which meat behaves as measured; and by how much heat may be sped up beyond.</summary>
    private const float Thin = .0065f, Quickest = 14; private Paged<float>? eased; private float easiest = 1;
    /// <summary>How much faster heat goes through this lump than through real meat.</summary>
    internal float Eased(int grain) => eased is null ? 1 : eased[grain];
    private void Ease(float side)
    {
#if WEB
        heatGraph = 0;
#endif
        easiest = 1; if (!Even) return; eased ??= new(Temperature.Length, 1); var many = new Dictionary<int, (int Grains, float Open)>();
        foreach (int i in active) { int piece = soft.PieceOf(i); var m = many.GetValueOrDefault(piece); many[piece] = (m.Grains + 1, m.Open); }
        foreach (var f in faces) { int piece = soft.PieceOf(f.Grain); var m = many[piece]; many[piece] = (m.Grains, m.Open + f.Share); }
        var by = many.ToDictionary(m => m.Key, m =>
        {
            float deep = m.Value.Grains * side / Math.Max(1, m.Value.Open) / Thin;
            // Coarser grains have more thermal resistance at the surface. Compensate for
            // grid spacing in steam, without speeding up bigger cuts to match thin ones.
            if (makePiece >= 0 && m.Key == makePiece)
            {
                // Scale uptake and diffusion together by volume / exposed area.
                // Surface drying and colour still follow the time over the fire.
                makePace = Math.Clamp(.57f + deep * 1.10f, 1.25f, 2);
                return makePace * Math.Clamp(side * 1500, 3, 6);
            }
            return steamPiece >= 0 && m.Key == steamPiece ? Math.Clamp(side * 2000, 4, 7) : Math.Clamp(deep * deep, 1, Quickest);
        });
        easiest = by.Count == 0 ? 1 : by.Values.Max();
        foreach (int i in active) eased[i] = by[soft.PieceOf(i)];
    }
    public int ActiveGrains => active.Length;
    internal int ActiveRevision { get; private set; }
    internal ReadOnlySpan<int> Active => active;
    public bool IsHot(int piece) => hot.Contains(piece);
    private readonly Dictionary<(int, int), float> dryness = [];

    /// <summary>What leaves one warm lump, per second of cooking: grams of water boiling at the plate, grams rising from its other faces, and smoke (square metres of dry meat browning as fast as at 160 degrees).</summary>
    public sealed class Vent { public int Piece; public float Contact, Boiling, Steaming, Smoke; internal readonly List<int> Rim = [], Open = [];
        /// <summary>Grams of juice pressed out since the last call that did not boil below the lump: through the warm skin, and from faces just cut.</summary>
        public float Juice, Bleeding; internal float Darkest; internal readonly List<Site> Wounds = []; }
    /// <summary>A place on an open face, in the uncut shape.</summary>
    internal readonly record struct Site(int Grain, int Axis, int Way, float Depth);
    public IReadOnlyList<Vent> Vents { get; private set; } = [];
    /// <summary>0..1: how long the meat has lain away from the fire. Juice thickens meanwhile, and less of it runs out of a cut.</summary>
    public float Rested = .35f;
    private readonly Paged<float> boiled, oozed; private readonly Paged<bool> watched; private readonly List<(Site Site, float Grams)> wounds = [];

    /// <summary>Where juice comes out: anywhere on the lump, but sooner where the meat below the skin is cooked.</summary>
    internal Site? Pore(int piece, Random random)
    {
        if (!byPiece.TryGetValue(piece, out var own) || own.Count == 0) return null; Site at = default;
        for (int n = 0; n < 8; n++) { ref readonly var f = ref faces[own[random.Next(own.Count)]]; at = new(f.Grain, f.Axis, f.Way, f.Depth); if (f.Press < .1f && random.NextSingle() < .03f + Cooked[f.Lower]) break; }
        return at;
    }
    private readonly Dictionary<int, List<int>> byPiece = [];

    /// <summary>A place where steam leaves a lump: beside the plate, or anywhere on its warm skin.</summary>
    public (Vector3 Point, Vector3 Way)? Mouth(Vent vent, bool atPlate, Random random)
    {
        var from = atPlate ? vent.Rim : vent.Open; if (from.Count == 0) return null; var f = faces[from[random.Next(from.Count)]]; return soft.FaceAt(f.Grain, f.Axis, f.Way * f.Depth);
    }

    public MeatHeat(MeatVolume volume, MeatSoft soft)
    {
        (this.volume, this.soft) = (volume, soft); int n = volume.Inside.Length; (boiled, oozed, watched, exposed, Temperature, next, Peak) = (new(n), new(n), new(n), new(n), new(n, Room), new(n, Room), new(n, Room));
        (Cooked, Firm, Water, Brown, filled) = (new(n), new(n), new(n, 1), new(n), new(n, 1));
    }

    /// <summary>Lets the given cooking time pass. Call it after the meat moved.</summary>
    public void Advance(float seconds) { while (Busy) Go(); Team.During(() => { foreach (bool _ in Pass(seconds)) { } }); }
    private IEnumerator<bool>? going;
    /// <summary>A step begun with <see cref="Begin"/> is not finished yet.</summary>
    public bool Busy => going is not null;
    /// <summary>The same step as <see cref="Advance"/>, but in five parts, so that a large lump on the fire does not hold up one picture. Each call of <see cref="Go"/> does one part.</summary>
    public void Begin(float seconds) { while (Busy) Go(); going = Pass(seconds, true).GetEnumerator(); }
    public void Go() => Team.During(() => { if (going is { } g && !g.MoveNext()) going = null; });
    private IEnumerable<bool> Pass(float seconds, bool sliced = false)
    {
        if (seconds <= 0) yield break;
        Seconds += seconds;
        Watch();
        if (active.Length == 0) { Vents = []; yield break; }
        yield return true;
        Measure();
        Mark();
        float calm = .8f * HeatPerVolume * (float)(volume.H * volume.H) / (6 * Conductivity * easiest * 2);
        int steps = (int)MathF.Ceiling(seconds);
        float dt = seconds / steps;
        int fine = (int)MathF.Ceiling(dt / Math.Clamp(calm, .1f, 1f));
        // The worker owns only a snapshot. Surface flux, evaporation, pigment
        // and the actual publication of temperatures stay ordered on this side.
        for (int n = 0; n < steps; n++)
        {
#if WEB
            int job = sliced ? StartDiffusion(dt / fine, fine) : 0;
#endif
            yield return true;
#if WEB
            // Fast-forward can consume multiple slices in one call to the
            // game. Use up to four spare slices of the 12-tick budget before
            // falling back. A forced flush still completes synchronously.
            if (job != 0)
                for (int left = Math.Min(3, 4 / steps); left > 0 && Ready() == 0; --left)
                    yield return true;
            if (!sliced || !FinishDiffusion(job, fine))
#endif
                Inside(dt, fine);
            yield return true;
            Skins(dt);
        }
        yield return true;
        Tell(); Count(seconds); Version++;
#if WEB
        if (sliced) { HeatBatches++; HeatSeconds += seconds; }
#endif
    }

    /// <summary>Lumps that only rest. Cooking time runs fast; at that speed the heat of the crust would overcook them.</summary>
    public Func<int, bool>? Rests; internal const float Resting = .15f; private Paged<float>? rests; /// <summary>How fast time passes for a lump, in place of the above.</summary>
    public Func<int, float>? Tempo; private bool anyRests;
    private float Slow(int grain) => anyRests ? rests![grain] : 1;
    private void Mark()
    {
        anyRests = false; if (Rests is null && Tempo is null) return; rests ??= new(Temperature.Length, 1); int last = int.MinValue; float now = 1; foreach (int i in active) { int piece = soft.PieceOf(i); if (piece != last) { last = piece; now = piece < 0 || piece == steamPiece || piece == makePiece ? 1 : Tempo is { } tempo ? tempo(piece) : Rests!(piece) ? Resting : 1; anyRests |= now != 1; } rests[i] = now; }
    }
    private bool[] foot = []; private Gather[] sums = [];

    /// <summary>Adds up what every lump gave off since the last call.</summary>
    private void Count(float seconds)
    {
        float steamPower = 0;
        var vents = new Dictionary<int, Vent>(); float side = (float)(volume.H * volume.H); Vent? last = null; Vent Of(int grain) { int piece = soft.PieceOf(grain); if (last?.Piece == piece) return last; if (!vents.TryGetValue(piece, out last)) vents[piece] = last = new() { Piece = piece }; return last; }
        for (int n = 0; n < faces.Length; n++)
        {
            ref var f = ref faces[n]; var v = Of(f.Grain); float past = seconds * Slow(f.Grain), grams = f.Steam * f.Share * side * 1000 / past;
            float contact = VentContact(n, f);
            v.Darkest = Math.Max(v.Darkest, Brown[f.Grain]); v.Contact += contact * f.Share * side; v.Smoke += f.Smoke * f.Share * side / past;
            if (f.Glow == InLeaf) steamPower = Math.Max(steamPower, f.Gap);
            if (contact > .1f) v.Boiling += grams; else { v.Steaming += grams; if (f.Skin > Room + 25) v.Open.Add(n); }
            f.Steam = f.Smoke = 0;
        }
        foreach (int i in active) { if (boiled[i] != 0) { Of(i).Boiling += boiled[i] * 1000 / (seconds * Slow(i)); boiled[i] = 0; } if (oozed[i] != 0) { Of(i).Juice += oozed[i] * 1000; oozed[i] = 0; } }
        foreach (var (site, grams) in wounds) { var v = Of(site.Grain); v.Wounds.Add(site); v.Bleeding += grams; } wounds.Clear();
        // Steam made under a lump comes out around its foot.
        foreach (var v in vents.Values)
        {
            if (v.Contact <= 0 || !byPiece.TryGetValue(v.Piece, out var own)) continue; if (foot.Length < own.Count) foot = new bool[own.Count * 5 / 4];
            Team.Each((own.Count + 511) / 512, part =>
            {
                for (int k = part * 512; k < Math.Min(own.Count, part * 512 + 512); k++)
                {
                    ref var f = ref faces[own[k]];
                    foot[k] = f.Glow == InMake ? VentContact(own[k], f) > .1f && connections[own[k]].Up < -.6f :
                        (Fire is not null ? f.Glow > .05f : f.Press <= .1f) && soft.FaceAt(f.Grain, f.Axis, f.Way * f.Depth) is { } at && at.Point.Y < soft.PlateTop + .006f && at.Way.Y < .6f;
                }
            });
            for (int k = 0; k < own.Count; k++) if (foot[k]) v.Rim.Add(own[k]);
        }
        if (steamPiece >= 0)
        {
            // Juice stays inside the packet. The earth view releases the vapour when it opens.
            if (vents.Remove(steamPiece, out var trapped)) SteamJuice += trapped.Juice + trapped.Bleeding;
            ReadSteam(seconds * steamPower);
        }
        if (makePiece >= 0)
        {
            ReadMake();
            if (makeWet > .8f) vents.Remove(makePiece);
        }
        Vents = [.. vents.Values];
    }

    /// <summary>How much hide lies on a grain, 0 to 1, and how far its hair is burnt. Hide keeps heat out and nothing browns below it.</summary>
    internal Paged<float>? Worn, Singed;
    private Paged<float>? glazed;
    internal float Glazed(int grain) => glazed is null ? 0 : glazed[grain];
    /// <summary>Miso was dabbed on there. Its sugar browns, and burns, sooner than bare meat.</summary>
    internal void Spread(int grain)
    {
        glazed ??= new(Brown.Length); int nx = volume.Nx, ny = volume.Ny, nz = volume.Nz, x = grain % nx, y = grain / nx % ny, z = grain / (nx * ny); for (int c = -2; c <= 2; c++) for (int b = -2; b <= 2; b++) for (int a = -2; a <= 2; a++) if (x + a is >= 0 and var i && i < nx && y + b is >= 0 and var j && j < ny && z + c is >= 0 and var k && k < nz) { int n = i + nx * (j + ny * k); glazed[n] = Math.Min(1, glazed[n] + .45f); }
    }
    private Paged<float>? wept;
    /// <summary>Cooked meat that rests lets go of a few hundredths of its water. Returns the grams that seep out of a lump in some seconds of cooking.</summary>
    internal float Weep(int piece, float seconds)
    {
        wept ??= new(Water.Length); float sum = 0, part = Math.Min(1, seconds / 110); foreach (int i in active) { if (Cooked[i] < .04f || Water[i] < .4f || soft.PieceOf(i) != piece) continue; float q = (.12f * MathF.Sqrt(Cooked[i]) - wept[i]) * part; if (q <= 0) continue; wept[i] += q; Water[i] -= q; sum += q; }
        return sum * WaterPerVolume * 1000 * (float)(volume.H * volume.H * volume.H);
    }

    /// <summary>The next new faces were made by teeth: they press more juice out than a blade, and it runs from a few places.</summary>
    public bool Bitten; private int mouths;

    /// <summary>Lists the grains and open faces of every lump that is warm or lies on the plate.</summary>
    private void Watch()
    {
        bool changedPacket = ChooseSteam();
        bool changedMake = ChooseMake();
        // A whole roast already has its own coarse cells. Flush old grate work once.
        if (soft.Pole is { Occupied: true } rack && rack.Loads.Count == soft.Pieces.Count && hot.Count == 0) return;
        var wanted = Bath is null ? soft.LumpsOnPlate(Fire is null ? .003f : MeatFire.Reach * .8f) : [.. Enumerable.Range(0, volume.Inside.Length).Where(i => volume.Inside[i]).Select(soft.PieceOf).Distinct()];
        if (steamPiece >= 0) wanted.Add(steamPiece);
        if (makePiece >= 0) wanted.Add(makePiece);
        if (Fire is { Stake: true }) foreach (var stake in soft.OnSticks) foreach (var pin in stake.Pins) if (soft.PieceOf(pin.Grain) is >= 0 and var on) wanted.Add(on);
        if (Fire is { Open: true } && MeatKitchen.On) soft.Below(Fire.SlabTop - .006f, Fire.SlabTop + .012f, (p, piece) => { if (Fire.OnSlab(p, .01f)) wanted.Add(piece); });
        bool cut = seenVersion != soft.Version;
        if (cut) { for (int i = 0; i < Temperature.Length; i++) { if (Temperature.Skip(i) is var last && last >= i) { i = last; continue; } if (volume.Inside[i] && Temperature[i] > Room + 2) wanted.Add(soft.PieceOf(i)); } }
        else { int last = int.MinValue; foreach (int i in active) if (Temperature[i] > Room + 2 && soft.PieceOf(i) is var piece && piece != last) wanted.Add(last = piece); }
        if (soft.Pole is { Occupied: true } pole)
            foreach (var load in pole.Loads) wanted.Remove(soft.PieceOf(load.Grain));
        if (!cut && wanted.SetEquals(hot))
        {
            if (changedPacket) { IndexSteam(); Ease((float)volume.H); }
            if (changedMake) { IndexMake(); Ease((float)volume.H); }
            return;
        }
        foreach (var f in faces) dryness[(f.Grain, f.Axis * 2 + (f.Way > 0 ? 1 : 0))] = f.Dry;
        hot = wanted; seenVersion = soft.Version; var grains = new List<int>(); var links = new List<byte>(); var open = new List<Face>();
#if WEB
        if (hip != null && hip.Version != soft.Version) hip = null;
        if (hip is { } leg && hot.Count == 1 && hot.Contains(leg.Piece))
        {
            grains.AddRange(leg.Grains); links.AddRange(leg.Links); open.AddRange(leg.Faces);
            for (int n = 0; n < leg.Grains.Length; n++) filled[leg.Grains[n]] = leg.Fill[n];
        }
        else
#endif
        if (hot.Count > 0) for (int i = 0; i < volume.Inside.Length; i++)
        {
            if (!volume.Inside[i] || !hot.Contains(soft.PieceOf(i))) continue;
            byte held = GrainShape(volume, i, open, out float fraction);
            filled[i] = fraction;
            grains.Add(i); links.Add(held);
        }
        // Bind topology to current heat, moisture and searing history.
        foreach (int i in grains)
        {
            if (Saved(i) is { Peak: > 20 } saved && Peak[i] < saved.Peak)
            {
                // A second sear on the grate starts with the same gradient as a fresh slice.
                var field = AtGrain(i);
                Temperature[i] = saved.T; Peak[i] = saved.Peak; Cooked[i] = Math.Max(Cooked[i], field.X);
                Brown[i] = Math.Max(Brown[i], Math.Min(4, field.Y / Math.Max(.05f, field.W) * Ease(.06f, .85f, field.W)));
                Firm[i] = saved.Firm; Water[i] = saved.Water;
            }
            exposed[i] = false;
        }
        for (int n = 0; n < open.Count; n++)
        {
            var f = open[n];
            exposed[f.Grain] = true;
            f.Skin = Temperature[f.Grain];
            f.Dry = dryness.GetValueOrDefault((f.Grain, f.Axis * 2 + (f.Way > 0 ? 1 : 0)));
            open[n] = f;
        }
        // Cutting warm meat opens its cells: a face that was not there before, on a grain that was already warm, bleeds for a while.
        foreach (var f in open)
        {
            if (!cut || !watched[f.Grain] || Temperature[f.Grain] < 34 || Cooked[f.Grain] < .03f || Water[f.Grain] < .45f || dryness.ContainsKey((f.Grain, f.Axis * 2 + (f.Way > 0 ? 1 : 0)))) continue;
            float loose = (Bitten ? .85f : .50f) * MathF.Sqrt(Cooked[f.Grain]) * f.Part * (Water[f.Grain] - .4f) / .6f * (Bitten ? 1 : 1.3f - .85f * Rested); Water[f.Grain] -= loose; float grams = loose * WaterPerVolume * 1000 * (float)(volume.H * volume.H * volume.H); if (Bitten) for (int k = 0, i = f.Grain; k < 4; k++)
            {
                // Teeth squeeze the meat some millimetres deep.
                int next = Inward(volume, i, f.Axis, f.Way); if (next == i) break; i = next; if (Cooked[i] < .03f || Water[i] < .45f) continue; float more = .55f * MathF.Sqrt(Cooked[i]) * f.Part * (Water[i] - .4f) / .6f; Water[i] -= more; grams += more * WaterPerVolume * 1000 * (float)(volume.H * volume.H * volume.H);
            }
            if (Bitten && wounds.Count > 0 && mouths++ % 11 != 0) wounds[^1] = (wounds[^1].Site, wounds[^1].Grams + grams); else wounds.Add((new(f.Grain, f.Axis, f.Way, f.Depth), grams));
        }
        if (cut) Bitten = false; watched.Clear(); foreach (int i in grains) watched[i] = true; byPiece.Clear();
        // The previous vents contain indices into the previous array. A transfer
        // between grate and shaft can shrink it before the next pass finishes.
        if (soft.Pole != null) Vents = [];
        ActiveRevision++;
        shapeVersion = -1;
        active = [.. grains]; near = [.. links]; faces = [.. open]; for (int n = 0; n < faces.Length; n++) { int piece = soft.PieceOf(faces[n].Grain); if (!byPiece.TryGetValue(piece, out var own)) byPiece[piece] = own = []; own.Add(n); } Ease((float)volume.H); Version++;
        if (changedPacket || steamPiece >= 0) IndexSteam();
        if (changedMake || makePiece >= 0) IndexMake();
    }

    private static byte GrainShape(MeatVolume volume, int i, List<Face> open, out float fraction)
    {
        byte held = 0;
        for (int axis = 0; axis < 3; axis++) for (int way = -1; way <= 1; way += 2)
        {
            int other = i + way * volume.Step(axis), low = Math.Min(i, other); if (volume.Linked(low, axis) && volume.Inside[other]) { held |= (byte)(1 << axis * 2 + (way > 0 ? 1 : 0)); continue; }
            float depth = .5f, share = 1; if (volume.Crossed(low, axis)) { ref readonly var c = ref volume.SeenFrom(low, axis, way < 0); depth = way > 0 ? c.T : 1 - c.T; share = MathF.Abs(axis == 0 ? c.Nx : axis == 1 ? c.Ny : c.Nz); }
            // Two grains further in, between which the point 3 mm below the face lies.
            float at = Math.Clamp(depth, .2f, 1); int upper = i; if (at < .5f) { upper = Inward(volume, i, axis, way); at++; } int lower = Inward(volume, upper, axis, way); float between = Math.Clamp(1.5f - at, 0, 1);
            open.Add(new() { Grain = i, Axis = (sbyte)axis, Way = (sbyte)way, Depth = Math.Clamp(depth, .2f, 1), Upper = upper, Lower = lower, Between = between, Share = share });
        }
        // A slanted face opens two or three sides of one grain. They brown it together, not each in full.
        float whole = 0; int first = open.Count; while (first > 0 && open[first - 1].Grain == i) whole += open[--first].Share; float meat = 1; for (int k = first; k < open.Count; k++) { var f = open[k]; f.Part = f.Share / Math.Max(whole, .01f); open[k] = f; meat += f.Share * (f.Depth - .5f); } fraction = Math.Clamp(meat, .5f, 1.8f);
        if (volume.Ribs) { bool beside = volume.IsBone(i); for (int k = 0; k < 6 && !beside; k++) if ((held & 1 << k) != 0) beside = volume.IsBone(i + ((k & 1) != 0 ? 1 : -1) * volume.Step(k / 2)); if (beside) held |= 64; }
        return held;
    }
    private static int Inward(MeatVolume volume, int grain, int axis, int way) { int next = grain - way * volume.Step(axis); return volume.Linked(Math.Min(grain, next), axis) && volume.Inside[next] ? next : grain; }

    /// <summary>How far each open face is from the plate. Infinite when it does not look at it.</summary>
    private void Measure() => Team.Each((faces.Length + 1023) / 1024, part =>
    {
        for (int n = part * 1024; n < Math.Min(faces.Length, part * 1024 + 1024); n++)
        {
            ref var f = ref faces[n];
            if (makePiece >= 0 && soft.PieceOf(f.Grain) == makePiece)
            {
                MeasureMake(n, ref f);
                continue;
            }
            if (steamPiece >= 0 && soft.PieceOf(f.Grain) == steamPiece)
            {
                var p = soft.FaceAt(f.Grain, f.Axis, f.Way * f.Depth)?.Point ?? soft.At(f.Grain);
                f.Glow = InLeaf; f.Height = packet.Cover(p); f.Gap = packet.Warmth(p);
                continue;
            }
            if (Fire is not null) { (f.Glow, f.Gap) = soft.FaceAt(f.Grain, f.Axis, f.Way * f.Depth) is { } at ? soft.Larder is { } pot && pot.InPot(at.Point, .01f) && at.Point.Y < pot.Rim ? at.Point.Y < pot.Surface ? (-1, pot.Temperature) : default : Fire.At(at.Point, at.Way) : default; f.Height = 0; continue; }
            f.Glow = 0; f.Height = float.PositiveInfinity; f.Gap = Bath is null ? soft.PlateGap(f.Grain, f.Axis, f.Way * f.Depth, out f.Height) : 0;
        }
    });

    private float FireSkin(ref Face f, float dt, float inner, float t, float below, float worn,
        float room, out float crust, out float mist)
    {
        float dryBefore = f.Dry;
        float bare = 1 - .8f * worn, bar = 420 * f.Gap * bare, gas = (f.Glow > .02f ? MeatFire.GasContact : AirContact) * bare, around = f.Glow > .02f ? Fire!.Stake ? Room + (MeatFire.Gas - Room) * Math.Min(1, 1.6f * f.Glow) : MeatFire.Gas : Room, wet = 1 - f.Dry, sum = bar + gas + inner, shine = MeatFire.Radiance * f.Glow * (1 - f.Gap) * bare, drive = bar * MeatFire.BarTemperature + gas * around + shine + inner * t;
        float skin = f.Skin; float steam = AirContact * 8.8e-4f * BoilHeat * wet;
        for (int k = 0; k < 3; k++)
        {
            float v = Vapour(skin), slope = skin < 100 ? v * Cool * Shift / ((skin + Shift) * (skin + Shift)) : 0;
            float before = skin;
            skin -= (sum * skin - drive + steam * (v - room)) / (sum + steam * slope);
            if (skin == before) break; // Subsequent Newton iterations would repeat the same floats.
        }
        const float deep = Conductivity / .003f; float even = bar + gas + deep, heatIn = bar * MeatFire.BarTemperature + gas * around + shine + deep * below; crust = heatIn / even;
        // The hotter a crust, the more it shines back and the more steam pushes through it: it settles near 180 degrees. Only a flare drives it further.
        if (crust > 150) { float more = 30 + 45 * Math.Max(0, f.Glow - 1); crust = 150 + more * (1 - MathF.Exp((150 - crust) / more)); }
        if (skin > 100 && wet > 0) { f.Dry = Math.Min(1, f.Dry + Math.Max(0, heatIn - even * 100) * dt / (.25f * BoilHeat)); skin = 100 + (skin - 100) * f.Dry * f.Dry; }
        mist = Math.Max(0, Vapour(skin) - room) * AirContact * 8.8e-4f * wet; f.Press = f.Gap; f.Steam += mist * dt + (f.Dry - dryBefore) * .25f; if (crust > 115) f.Smoke += f.Dry * Math.Min(1, f.Glow + f.Gap) * dt * MathF.Pow(2, (crust - 160) / 11);
        return skin;
    }
    private static float Crust(float part, float dry, float dt, float crust) =>
        part * dry * dt / 420 * MathF.Pow(2, (crust - 160) / 11);
    private static (float Cook, float Firm, float Quick) Pigment(float t, float dt)
    {
        float quick = 1 - MathF.Exp(-dt / 12);
        return (Ease(52, 74, t), Ease(58, 84, t), quick);
    }

    private const float Cool = 17.27f, Shift = 237.3f;
    /// <summary>Kilograms of vapour per cubic metre in air that is full of it.</summary>
    private static readonly float boilingVapour = VapourBelowBoiling(100);
    private static float VapourBelowBoiling(float t) => 1.323f * MathF.Exp(Cool * t / (t + Shift)) / (t + 273);
    private static float Vapour(float t) => t >= 100 ? boilingVapour : VapourBelowBoiling(t);
    private static float Ease(float low, float high, float t) { t = Math.Clamp((t - low) / (high - low), 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>Heat on its way through the meat. What it comes to waits in the second list until the skin is done.</summary>
    private void Inside(float whole, int fine = 1)
    {
        float h = (float)volume.H, spread = Conductivity / HeatPerVolume / (h * h); int sy = volume.Step(1), sz = volume.Step(2); Paged<float> now = Temperature, then = next;
        for (int pass = 0; pass < fine; pass++)
        {
        if (pass > 0) Keep();
        Team.Each((active.Length + 2047) / 2048, part =>
        {
            for (int n = part * 2048; n < Math.Min(active.Length, part * 2048 + 2048); n++)
            {
                int i = active[n], held = near[n]; float dt = whole / fine * Slow(i); float t = now[i], sum = 0;
                if ((held & 64) != 0)
                {
                    // Bone passes heat on at half the speed of wet meat: what lies along it stays behind.
                    float own = volume.IsBone(i) ? .5f : 1; for (int k = 0; k < 6; k++) if ((held & 1 << k) != 0) { int other = i + ((k & 1) != 0 ? 1 : -1) * (k < 2 ? 1 : k < 4 ? sy : sz); sum += (now[other] - t) * (volume.IsBone(other) ? .5f : own); } then[i] = t + spread * Eased(i) * dt * sum / filled[i]; continue;
                }
                if ((held & 1) != 0) sum += now[i - 1] - t; if ((held & 2) != 0) sum += now[i + 1] - t; if ((held & 4) != 0) sum += now[i - sy] - t; if ((held & 8) != 0) sum += now[i + sy] - t; if ((held & 16) != 0) sum += now[i - sz] - t; if ((held & 32) != 0) sum += now[i + sz] - t;
                then[i] = t + spread * Eased(i) * dt * sum / filled[i];
            }
        });
        }
    }

    private void Keep() { var (now, then) = (Temperature, next); Team.Each((active.Length + 4095) / 4096, part => { for (int n = part * 4096; n < Math.Min(active.Length, part * 4096 + 4096); n++) now[active[n]] = then[active[n]]; }); }

    /// <summary>What passes through the skin, and what the heat does to every grain.</summary>
    private void Skins(float whole)
    {
        float h = (float)volume.H; Paged<float> now = Temperature, then = next;
        // Faces of one grain lie next to each other in the list, so a part may start only at a new grain.
        int parts = Math.Max(1, faces.Length / 1024); Team.Each(parts, part =>
        {
            int start = Edge(part), stop = Edge(part + 1); float room = .5f * Vapour(Room);
            for (int n = start; n < stop; n++)
            {
                ref var f = ref faces[n]; int i = f.Grain; float dt = whole * Slow(i), inner = Conductivity / (f.Depth * h), t = now[i], skin, crust = 0, dryBefore = f.Dry;
                if (Bath is { } bath) { skin = (PlateContact * bath + inner * t) / (PlateContact + inner); }
                else if (f.Glow == InLeaf) skin = SteamSkin(ref f, dt, inner, h, t);
                else if (f.Glow == InMake) skin = MakeSkin(ref f, dt, inner, h, t, out crust);
                else if (Fire is not null && f.Glow < 0) { skin = (700 * f.Gap + inner * t) / (700 + inner); f.Dry = Math.Max(0, f.Dry - dt * .02f); f.Press = 0; } // in water: as hot as that, always wet, and never brown
                else if (Fire is not null)
                {
                    // Bars press on a few strips; everywhere else the embers shine on the meat and hot gas streams past it. Gap holds the pressure of the bar.
                    float worn = Worn is null ? 0 : Worn[i];
                    float below = now[f.Upper] + (now[f.Lower] - now[f.Upper]) * f.Between;
                    skin = FireSkin(ref f, dt, inner, t, below, worn, room, out crust, out float mist);
                    if (worn > 0) { float near1 = f.Glow + f.Gap; crust = 0; if (Singed![i] < 1 && near1 > .1f) { Singed[i] = Math.Min(1, Singed[i] + near1 * f.Part * dt / 22); f.Smoke += worn * Math.Min(1, near1) * dt * 1.5f; } } // hair burns off with smoke; the leather keeps the meat pale
                    Water[i] = Math.Max(.1f, Water[i] - mist * f.Share * dt / (h * WaterPerVolume * filled[i]));
                }
                else
                {
                    float plate = PlateContact * MathF.Exp(-Math.Max(0, f.Gap - .0006f) / .0011f), air = AirContact * (1 - plate / PlateContact), wet = Evaporates ? 1 - f.Dry : 0;
                    // Steam and spitting fat wrap the foot of the lump, so its sides turn pale from below, as on a real griddle.
                    float wrap = PlateTemperature > 110 ? Wrap * MathF.Exp(-Math.Max(0, f.Height) / .022f) * (1 - plate / PlateContact) : 0, sum = plate + air + wrap + inner, drive = plate * PlateTemperature + air * Room + wrap * 104 + inner * t;
                    // Water leaving the skin takes heat along. Found by a few steps of Newton's method.
                    skin = f.Skin; float open = 1 - wrap / Wrap, steam = air * 8.8e-4f * BoilHeat * wet * open; /* Inside a cloud of steam nothing dries, so nothing cools the side. */ for (int k = 0; k < 3; k++) { float v = Vapour(skin), slope = skin < 100 ? v * Cool * Shift / ((skin + Shift) * (skin + Shift)) : 0; skin -= (sum * skin - drive + steam * (v - room)) / (sum + steam * slope); }
                    // The crust is thinner than a grain. It is judged from the temperature 3 mm down, which does not depend on where the blade passed between two grains.
                    const float deep = Conductivity / .003f; float below = now[f.Upper] + (now[f.Lower] - now[f.Upper]) * f.Between, even = plate + air + wrap + deep, heatIn = plate * PlateTemperature + air * Room + wrap * 104 + deep * below; crust = heatIn / even;
                    if (skin > 100 && wet > 0)
                    {
                        // The skin stays near boiling until its own water is gone: about 0.25 mm of it.
                        float spare = heatIn - even * 100; f.Dry = Math.Min(1, f.Dry + Math.Max(0, spare) * dt / (.25f * BoilHeat)); skin = 100 + (skin - 100) * f.Dry * f.Dry;
                    }
                    float mist = Math.Max(0, Vapour(skin) - room) * air * 8.8e-4f * wet * open; f.Press = plate / PlateContact; f.Steam += mist * dt + (f.Dry - dryBefore) * .25f;
                    if (crust > 115) f.Smoke += f.Dry * f.Press * dt * MathF.Pow(2, (crust - 160) / 11);
                    if (steam > 0) Water[i] = Math.Max(.1f, Water[i] - mist * f.Share * dt / (h * WaterPerVolume * filled[i]));
                }
                f.Skin = skin; then[i] += (skin - t) * inner * f.Share * dt * (f.Glow == InMake ? makePace : 1) / (HeatPerVolume * h * filled[i]);
                if (crust > 115) Brown[i] = Math.Min(4, Brown[i] + (glazed is null ? 1 : 1 + 1.2f * glazed[i]) * Crust(f.Part, f.Dry, dt, crust));
            }
        });
        // All face reads have finished. Each grain can publish its own temperature
        // in this pass. Most grains share the same pigment time constant.
        float normalQuick = 1 - MathF.Exp(-whole / 12);
        Team.Each((active.Length + 2047) / 2048, part =>
        {
            for (int n = part * 2048; n < Math.Min(active.Length, part * 2048 + 2048); n++)
            {
                int i = active[n]; float t = then[i];
                if (Evaporates && t > 100 && Water[i] > .15f) { Water[i] -= HeatPerVolume * (t - 100) / (WaterPerVolume * BoilHeat); boiled[i] += HeatPerVolume * (t - 100) / BoilHeat * h * h * h; then[i] = t = 100; }
                now[i] = t;
                if (t > Peak[i]) Peak[i] = t;
                // The red pigment turns between about 52 and 74 degrees, the fibres tighten and lose juice a little later.
                if (t <= 52) continue;
                float dt = whole * Slow(i);
                float quick = dt == whole ? normalQuick : 1 - MathF.Exp(-dt / 12);
                float c = Ease(52, 74, t), s = Ease(58, 84, t);
                if (c > Cooked[i]) Cooked[i] += (c - Cooked[i]) * quick;
                if (s > Firm[i])
                {
                    float more = (s - Firm[i]) * quick; Firm[i] += more;
                    float loss = .33f;
                    if (steamPiece >= 0) loss -= .17f * leafCover[n];
                    if (makePiece >= 0 && soft.PieceOf(i) == makePiece) loss -= .18f * makeWet + .06f * makeEnclosed;
                    Water[i] = Math.Max(.1f, Water[i] - loss * more);
                    float drop = .5f * loss * more * WaterPerVolume * h * h * h; boiled[i] += drop; oozed[i] += drop;
                }
            }
        });
        int Edge(int part) { if (part >= parts) return faces.Length; int n = (int)((long)faces.Length * part / parts); while (n > 0 && n < faces.Length && faces[n].Grain == faces[n - 1].Grain) n++; return n; }
    }

    // The cell's centre and spread depend on the cut and active grains, never on
    // temperature. Rebuild on either change, including cuts during a split pass.
    private int shapeVersion = -1;
    private readonly List<int> shapeCells = [];
    private void IndexShape()
    {
        int cells = 0; foreach (int i in active) cells = Math.Max(cells, soft.CellOf(i) + 1);
        if (sums.Length < cells) sums = new Gather[cells * 5 / 4];
        else foreach (int cell in shapeCells) sums[cell] = default;
        shapeCells.Clear();
        foreach (int i in active)
        {
            int cell = soft.CellOf(i); if (cell < 0) continue; ref var g = ref sums[cell];
            if (g.Count++ == 0) shapeCells.Add(cell);
            var u = GrainOffset(i);
            g.Place += u; g.Square += u * u;
        }
        shapeCells.Sort(); // Preserve the order of soft.Shape notifications.
        shapeVersion = soft.Version;
    }
    private Vector3 GrainOffset(int i)
    {
        const int S = MeatSoft.Side;
        return (new Vector3(i % volume.Nx % S, i / volume.Nx % volume.Ny % S, i / (volume.Nx * volume.Ny) % S) - new Vector3((S - 1) / 2f)) * (2f / S);
    }

    /// <summary>Tells every warm cell how firm it became and how far it should shrink, on its hot side more than on its cool side.</summary>
    private void Tell()
    {
        if (shapeVersion != soft.Version) IndexShape();
        foreach (int i in active)
        {
            float cooked = Cooked[i], firm = Firm[i];
            if (cooked == 0 && firm == 0) continue; // Already included in the geometric moments.
            int cell = soft.CellOf(i); if (cell < 0) continue; ref var g = ref sums[cell];
            var u = GrainOffset(i);
            // Fibres run along x. They first grow thinner, then shorter.
            float across = .05f * cooked + .05f * firm, along = .14f * firm;
            g.Across += across; g.Along += along; g.AcrossAt += u * across; g.AlongAt += u * along; g.Firm += firm; g.Cooked += cooked;
        }
        foreach (int cell in shapeCells)
        {
            ref var g = ref sums[cell];
            float n = g.Count; Vector3 mid = g.Place / n, wide = g.Square / n - mid * mid + new Vector3(.08f); float across = g.Across / n, along = g.Along / n;
            Vector3 a = Vector3.Clamp((g.AcrossAt / n - mid * across) / wide, new(-.08f), new(.08f)), l = Vector3.Clamp((g.AlongAt / n - mid * along) / wide, new(-.08f), new(.08f));
            across -= Vector3.Dot(a, mid); along -= Vector3.Dot(l, mid); soft.Shape(cell, new(1 - Math.Clamp(along, 0, .2f), 1 - Math.Clamp(across, 0, .15f), 1 - Math.Clamp(across, 0, .15f)), a, l, 1 + .8f * g.Cooked / n + 2.6f * g.Firm / n);
            g.Across = g.Along = g.Firm = g.Cooked = 0;
            g.AcrossAt = g.AlongAt = default;
        }
        soft.ShapesChanged();
    }
    private struct Gather { public int Count; public Vector3 Place, Square, AcrossAt, AlongAt; public float Across, Along, Firm, Cooked; }

    // The support of a surface sample is fixed in material space until a
    // cut. One table per drawing job keeps all writes local to that job.
    internal sealed class SampleTable(int size)
    {
        internal int Version = -1;
        internal readonly (int Start, int Count)[] Ranges = new (int, int)[size];
        internal readonly List<(int Grain, float Weight)> Samples = new(size * 8);
    }

    /// <summary>How cooked and how brown a drawn point is: the mean of the grains of the same lump around it.</summary>
    public (float Cooked, float Brown) Look(in SurfaceVertex c, int piece) => Look(c, piece, null, 0);
    internal (float Cooked, float Brown) Look(in SurfaceVertex c, int piece, SampleTable? table, int index)
    {
        if (FromRoast(c.Anchor, c.Position, out var roast, c.IsCut)) return roast;
        if (table != null)
        {
            if (table.Version != soft.Version)
            {
                table.Samples.Clear(); Array.Clear(table.Ranges); table.Version = soft.Version;
            }
            var range = table.Ranges[index];
            if (range.Count > 0)
            {
                var entries = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(table.Samples).Slice(range.Start, range.Count);
                float sum = 0, crust = 0, weight = 0, faceWeight = 0;
                foreach (var (i, w) in entries)
                {
                    weight += w; sum += w * Cooked[i];
                    if (exposed[i]) { faceWeight += w; crust += w * Brown[i]; }
                }
                return (sum / weight, faceWeight > 0 ? crust / faceWeight : Brown[c.Anchor]);
            }
        }
        int start = table?.Samples.Count ?? 0;
        var o = volume.Origin; float h = (float)volume.H, gx = (c.Position.X - (float)o.X) / h, gy = (c.Position.Y - (float)o.Y) / h, gz = (c.Position.Z - (float)o.Z) / h;
        int x = Math.Clamp((int)gx, 1, volume.Nx - 3), y = Math.Clamp((int)gy, 1, volume.Ny - 3), z = Math.Clamp((int)gz, 1, volume.Nz - 3); float cooked = 0, brown = 0, all = 0, skin = 0;
        for (int dz = -1; dz <= 2; dz++) for (int dy = -1; dy <= 2; dy++)
        {
            // Most of the 64 grains are too far away to count: the distance is asked first, the grain only then.
            float fy = gy - y - dy, fz = gz - z - dz; if (fy * fy + fz * fz >= 3.2f) continue; int row = volume.Index(x, y + dy, z + dz); for (int dx = -1; dx <= 2; dx++)
            {
            float fx = gx - x - dx, w = 1 - (fx * fx + fy * fy + fz * fz) / 3.2f; if (w <= 0) continue; int i = row + dx; if (!volume.Inside[i] || soft.PieceOf(i) != piece) continue; w *= w;
            table?.Samples.Add((i, w));
            all += w; cooked += w * Cooked[i]; if (exposed[i]) { skin += w; brown += w * Brown[i]; }
            }
        }
        if (table != null) table.Ranges[index] = (start, table.Samples.Count - start);
        return (all > 0 ? cooked / all : Cooked[c.Anchor], skin > 0 ? brown / skin : Brown[c.Anchor]);
    }

    /// <summary>For checks: total heat above the room, joules.</summary>
    public double Heat() { double sum = 0; for (int i = 0; i < Temperature.Length; i++) if (volume.Inside[i]) sum += (Temperature[i] - Room) * filled[i]; return sum * HeatPerVolume * volume.H * volume.H * volume.H; }
}
