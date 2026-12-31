using System.Numerics;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// What the forest gives beside the meat, mushrooms and herbs, and a steel pot with water to cook them in.
/// These things are stiff: they are carried, fall, push each other aside, lie on what is below them, and in the pot they float.
/// The pot is a wall and a floor for the meat too; what lies in it goes where the pot goes.
/// </summary>
public sealed class MeatLarder
{
    public enum Kind { Shiitake, Maitake, Nobiru, Cress, Yamame, Onion }
    public static string Name(Kind k) => k switch { Kind.Shiitake => "しいたけ", Kind.Maitake => "まいたけ", Kind.Nobiru => "のびる", Kind.Yamame => "ヤマメ", Kind.Onion => "行者にんにく", _ => "クレソン" };
    public static bool Herb(Kind k) => k is Kind.Nobiru or Kind.Cress or Kind.Onion;
    public static bool Mushroom(Kind k) => k is Kind.Shiitake or Kind.Maitake;

    public sealed class Thing(Kind what, int seed)
    {
        public readonly Kind What = what; public readonly int Seed = seed; public Vector3 At; public float Yaw = seed * 1.9f, Fall, Cooked, Brown, Salt, Miso, Sansho, Below = float.NegativeInfinity; public bool Held, Over, Wet; /// <summary>The heat it feels now: glow on the grate, or the share of a full boil in the pot.</summary>
        public float Heat; /// <summary>How much sooner it browns with miso on it.</summary>
        public float Rush => 1 + 1.0f * Math.Min(1, Miso / 1.2f); /// <summary>Grams of salt, that in the miso included.</summary>
        public float Salted => Salt + Miso * MeatPantry.MisoSalt; public int Eaten = -1; internal float Roll;
        /// <summary>Metres: how far it reaches sideways, and how high it is.</summary>
        public float Wide => Cuts.Count > 0 ? Reach : What switch { Kind.Shiitake => .025f, Kind.Maitake => .034f, Kind.Nobiru => .022f, Kind.Yamame => .023f, Kind.Onion => .027f, _ => .030f }; public float High => What switch { Kind.Shiitake => .032f, Kind.Maitake => .036f, Kind.Nobiru => .016f, Kind.Yamame => .0245f, Kind.Onion => .024f, _ => .022f } * (!Herb(What) ? 1 : 1 - .5f * Cooked);
        /// <summary>A long thing reaches so far to both ends of its middle, beyond its breadth. Way: along it, over the ground.</summary>
        public float Long => Cuts.Count > 0 ? 0 : What switch { Kind.Yamame => .080f, Kind.Onion => .052f, _ => 0 }; public Vector3 Way => Spit is { } on ? on.Along : new(MathF.Cos(Yaw), 0, -MathF.Sin(Yaw));
        /// <summary>The point of its middle line that is nearest to a place, and half of the room it takes along x and z.</summary>
        public Vector3 Near(Vector3 p) => Long == 0 ? At : At + Way * Math.Clamp(Vector3.Dot((p - At) with { Y = 0 }, Way), -Long, Long); public Vector2 Room(float part = 1) => new Vector2(MathF.Abs(Way.X), MathF.Abs(Way.Z)) * Long + new Vector2(Wide * part);
        /// <summary>The two flanks of a fish, that below first while it was not turned over: how far each is done, 0 to 1 together, and how brown.</summary>
        public float Done0, Done1, Brown0, Brown1; internal void Flank(bool first, float done, float brown) { if (first) { Done0 = Math.Min(.62f, Done0 + done); if (Done0 > .22f) Brown0 = Math.Min(2, Brown0 + brown * Rush); } else { Done1 = Math.Min(.62f, Done1 + done); if (Done1 > .22f) Brown1 = Math.Min(2, Brown1 + brown * Rush); } Cooked = Math.Min(1, Done0 + Done1); float low = Math.Min(Brown0, Brown1), high = Math.Max(Brown0, Brown1); Brown = high > 1.1f ? high : .5f * (low + high); }
        /// <summary>The flank that looks at the heat has had enough, the other has not.</summary>
        public bool Turn { get { if (What != Kind.Yamame || Burnt) return false; bool first = Spit is null ? !Over : Faces; float a = first ? Done0 : Done1, b = first ? Done1 : Done0, c = first ? Brown0 : Brown1, d = first ? Brown1 : Brown0; return a >= .55f && c >= .35f && (b < .38f || d < .30f); } }
        /// <summary>The stick it is on, and which flank looks at the fire there.</summary>
        public MeatSpit? Spit; internal bool Faces;
        public bool Burnt => Brown > 1.5f; public bool Browned => Brown > .35f;
        /// <summary>0 to 3: how good it is on a plate of its own. Mushrooms want to be browned; herbs are fine raw, and better wilted.</summary>
        public float Good => Burnt ? .4f : What == Kind.Yamame ? Cooked < .75f ? .5f : Wet ? 2.2f : Math.Min(Brown0, Brown1) > .25f || Cuts.Count > 0 && Browned ? 2.8f : 2.1f : Mushroom(What) ? Cooked < .5f ? .6f : Browned ? 2.7f : 2.1f : Cooked < .4f ? 1.3f : 1.9f;
        /// <summary>What the eater says.</summary>
        public string Feel => Burnt ? "苦い。炭になってる" : What switch
        {
            Kind.Yamame => Cooked < .75f ? "中がまだ生だ" : Wet ? "ほろっとほぐれる" : Browned ? "皮がぱりっ。身はふっくら" : "ふっくら。やさしい味", Kind.Onion => Cooked < .4f ? "つんと辛い" : "甘くて、いい香り",
            Kind.Shiitake => Cooked < .5f ? "まだ生だ。かたい" : Wet ? "つるん。だしを吸ってる" : "じゅわっ。香りが強い", Kind.Maitake => Cooked < .5f ? "まだ生だ。ぼそぼそする" : Wet ? "しゃきしゃき。いいだしが出てる" : "カリッ。香ばしい",
            Kind.Nobiru => Cooked < .4f ? "ぴりっと辛い" : "甘い。とろっとする", _ => Cooked < .4f ? "しゃきっ。少し辛い" : "やわらかい。ほろ苦い"
        };
        /// <summary>A name of its own, also for each half of what was one. What is left of the whole lies on the far side of these planes; Off: the middle of what is left.</summary>
        internal readonly int Id = Interlocked.Increment(ref ids); private static int ids; internal List<(Vector3 Way, float From)> Cuts = []; internal Vector3 Off; internal float Reach; /// <summary>It lies on the plate that somebody carries: no pot catches it. Slot: its place among the drawn things, used again when it is gone.</summary>
        public bool Borne; internal int Slot = -1;
        internal float Due = .5f; internal ForwardMesh? Mesh, Bent; internal CampShape? Raw; internal Vector3[]? Own; internal int Key = -1; internal (Vector3 At, float Yaw) BentAt; internal (ForwardMesh Mesh, Matrix4x4 World)? Drawn;
    }

    /// <summary>Metres: the inner radius of the pot, its wall, its height, its floor above what it stands on, and how high the water stands when it is full.</summary>
    public const float Inner = .084f, Wall = .003f, Tall = .074f, Bottom = .003f, Full = .050f;
    /// <summary>Nothing cooks while this is set; steam and bubbles go on.</summary>
    public bool Waits;
    public Vector3 Pot; public bool PotHeld; private float potFall; public float Water = Full, Temperature = 15, Flavour, Salt, Miso, Sansho, Boiled; public float Fizz => Water < .004f || !Hot ? 0 : Math.Clamp((Temperature - 82) / 16, 0, 1);
    public float Tallest => Tall; public float Rim => Pot.Y + Tall; public float Surface => Pot.Y + Bottom + Water; public bool Hot { get; private set; }
    /// <summary>Grams of water, and of salt on 100 g of it.</summary>
    public float Grams => 520 * Water / Full; public float Seasoned => Water < .004f ? 0 : (Salt + Miso * MeatPantry.MisoSalt) / Grams * 100; public float Per(float grams) => Water < .004f ? 0 : grams / Grams * 100;
    /// <summary>Something is stirred into the water.</summary>
    public void Take(Season s, float grams) { if (s == Season.Miso) Miso += grams; else if (s == Season.Sansho) Sansho += grams; else Salt += grams; }
    public readonly List<Thing> Things = [];
    /// <summary>The height of the ground, the rock, the grate or the plate below a point.</summary>
    public Func<Vector3, float> Ground = _ => 0;
    /// <summary>Lumps of meat that are in the pot now, and their grams.</summary>
    public readonly HashSet<int> Potted = []; public float MeatGrams;
    public readonly Vector2 Leaves; private readonly float ground; private int beat, seeds = 1; private float time, steam; private readonly List<(Kind What, float X, float Z, float Yaw)> store = [];

    private readonly Vector3 stood;
    internal Vector2 Home => new(stood.X, stood.Z);
    private readonly HashSet<Thing> aboard = [];
    // Only the ingredients in the pot when it is picked up go along.
    internal void LiftPot()
    {
        aboard.Clear();
        foreach (var t in Things) if (Inside(t)) aboard.Add(t);
        PotHeld = true;
    }
    public MeatLarder(MeatFire fire, MeatDish dish)
    {
        hearth = fire; ground = fire.Ground; Leaves = new(-.345f, .335f); Pot = stood = new(.300f, ground, .345f);
        void Lay(Kind k, float x, float z, float yaw) => store.Add((k, x, z, yaw));
        Lay(Kind.Shiitake, -.055f, -.045f, 0); Lay(Kind.Shiitake, .003f, -.060f, 1); Lay(Kind.Shiitake, -.030f, .008f, 2.2f); Lay(Kind.Maitake, .055f, -.010f, .4f); Lay(Kind.Nobiru, -.045f, .075f, .15f); Lay(Kind.Nobiru, -.012f, .108f, -.1f); Lay(Kind.Cress, .058f, .062f, .7f); Lay(Kind.Cress, .075f, .112f, 2.6f); Restock(); Things[2].Over = true; Things[2].Roll = MathF.PI; /* one shows its gills */ if (MeatKitchen.On) Deliver();
    }

    /// <summary>Emptied, wiped, filled with fresh water and put back beside the fire.</summary>
    public void Rinse() { Water = Full; Temperature = 15; Flavour = Salt = Miso = Sansho = Boiled = 0; MeatGrams = 0; PotHeld = false; Pot = stood; }
    /// <summary>Whatever was used up lies fresh on the leaves again.</summary>
    public void Restock() { foreach (var (k, x, z, yaw) in store) if (Things.Count(t => t.What == k) < store.Count(q => q.What == k)) { var at = new Vector3(Leaves.X + x, ground + .004f, Leaves.Y + z); if (Things.All(t => t.Held || Vector2.Distance(new(t.At.X, t.At.Z), new(at.X, at.Z)) > .02f)) Things.Add(new(k, seeds++) { At = at, Yaw = yaw }); } }

    /// <summary>What a box brings beside the ribs: always a fish and greens, and never quite the same.</summary>
    public void Deliver()
    {
        float y = ground + .006f + MeatKitchen.StrawHigh; void In(Kind k, float x, float z, float yaw) { if (Things.Count < Most - 6) Things.Add(new(k, seeds++) { At = new(MeatKitchen.StrawAt.X + x, y, MeatKitchen.StrawAt.Y + z), Yaw = yaw }); }
        // Whatever was left in the box stays there; only what is missing comes.
        int Left(Kind k) => Things.Count(t => t.What == k && InCrate(t)); int fish = MeatKitchen.Boxes % 4 == 1 ? 2 : 1; for (int n = Left(Kind.Yamame); n < fish; n++) In(Kind.Yamame, 0, n == 0 ? -.086f : -.036f, n == 0 ? .05f : -.04f); if (Left(Kind.Onion) == 0) In(Kind.Onion, .004f, .020f, .10f);
        if (MeatKitchen.Boxes % 4 == 2 && Left(Kind.Maitake) == 0) In(Kind.Maitake, .045f, .080f, 1); if (MeatKitchen.Boxes % 4 == 3) for (int n = Left(Kind.Shiitake); n < 2; n++) In(Kind.Shiitake, -.030f + .058f * n, .084f, n); if (MeatKitchen.Boxes % 4 == 0 && Left(Kind.Nobiru) == 0 && MeatKitchen.Boxes > 0) In(Kind.Nobiru, 0, .090f, .1f);
    }
    /// <summary>It lies in the box; with the lid on, nobody can see or take it.</summary>
    public bool InCrate(Thing t) => MeatKitchen.On && !t.Held && !t.Borne && t.Spit is null && MeatKitchen.InBox(new(t.At.X, t.At.Z), .02f) && t.At.Y < ground + MeatKitchen.High; public bool Shut(Thing t) => !MeatKitchen.Opened && InCrate(t);

    public bool InPot(Vector3 p, float room = 0) { float x = p.X - Pot.X, z = p.Z - Pot.Z, r = Inner + room; return x * x + z * z < r * r && p.Y > Pot.Y - .01f && p.Y < Rim + .05f; }
    public bool Inside(Thing t) => !t.Held && !t.Borne && t.Spit is null && t.Eaten < 0 && (PotHeld ? aboard.Contains(t) : InPot(t.At));
    /// <summary>How deep a point of a lump lies in the pot, and the way out. A lump in the pot is held by floor and wall; for all others the pot is a solid block.</summary>
    public (float Deep, Vector3 Way)? Under(Vector3 p, int piece)
    {
        if (MeatKitchen.OverBox(new(p.X, p.Z)) && ground + .006f + MeatKitchen.StrawHigh * .8f - p.Y is > 0 and < .05f and var straw) return (straw, Vector3.UnitY);
        if (p.Y >= Rim || p.Y < Pot.Y - .02f) return null; float x = p.X - Pot.X, z = p.Z - Pot.Z, r = MathF.Sqrt(x * x + z * z); if (r > Inner + .05f) return null; var way = r > 1e-5f ? new Vector3(x / r, 0, z / r) : Vector3.UnitX;
        if (Potted.Contains(piece)) { float low = Pot.Y + Bottom - p.Y, side = r - Inner; return low > 0 && low > side ? (low, Vector3.UnitY) : side > 0 ? (side, -way) : null; }
        float inside = Inner + Wall - r; if (inside <= 0) return null; float top = Rim - p.Y; return top < inside ? (top, Vector3.UnitY) : (inside, way);
    }

    /// <summary>One step in real time.</summary>
    /// <summary>How loudly the fish and whatever lies on the stone fry, as water that boils away.</summary>
    public float Sizzle { get { float sum = 0; foreach (var t in Things) if (t.Eaten < 0 && !t.Held && !t.Wet && t.Heat > .2f && !t.Burnt) sum += t.What == Kind.Yamame ? .05f * t.Heat : hearth.OnSlab(t.At) ? .02f * t.Heat : 0; return sum; } }
    /// <summary>Fat of a fish that has become hot falls into the embers, or runs onto the stone.</summary>
    private void Drip(Thing t, MeatFire fire, float dt)
    {
        if (t.Heat < .2f || t.Cooked < .22f || t.Burnt || (t.Due -= dt * t.Heat) > 0) return; t.Due = .7f + 1.1f * MathF.Abs(MathF.Sin(t.Seed * 7 + t.Brown * 90)); var at = t.At + (t.Spit is null ? t.Way * (t.Long * MathF.Sin(t.Brown * 311)) : t.Way * .07f);
        if (fire.OnSlab(at)) fire.Hiss(at, .012f); else if (fire.Over(at)) fire.Drop(at, .010f);
    }
    public void Step(MeatFire fire, MeatSoft soft, MeatSmoke smoke, float dt)
    {
        float heat = Waits ? 0 : dt; time += dt; beat++; if (!PotHeld) { float low = PotFloor(); potFall += 9.81f * dt; float y = Math.Max(low, Pot.Y - potFall * dt); if (y <= low) potFall = 0; if (y != Pot.Y) Carry(soft, Pot with { Y = y }); }
        Hot = !PotHeld && fire.Strength > .2f && (Vector2.Distance(new(Pot.X, Pot.Z), fire.NetMiddle) < .06f && Pot.Y > fire.Top - .01f || AtHearth(Pot) || OnStone);
        if (Hot) Temperature = Math.Min(100, Temperature + (130 - Temperature) * heat / 20 * fire.Strength * Math.Min(2, Full / Math.Max(.01f, Water))); else Temperature += (15 - Temperature) * heat / 240;
        float inside = MeatGrams / 200; foreach (var t in Things) if (Inside(t)) inside += Gives(t); if (Fizz > 0) { Sansho *= 1 - Math.Min(1, Fizz * heat / 60); Flavour = Math.Min(1, Flavour + Fizz * inside * heat / 38); if (inside > 0) Boiled += Fizz * heat; Water = Math.Max(Full * .35f, Water - Fizz * heat * Full / 900); }
        for (steam += Math.Clamp((Temperature - 45) / 55, 0, 1) * (Hot ? 13 : 5) * dt * Math.Sign(Water); steam >= 1; steam--) { float a = Random.Shared.NextSingle() * MathF.Tau, r = Inner * .8f * MathF.Sqrt(Random.Shared.NextSingle()); smoke.Steam(new(Pot.X + MathF.Cos(a) * r, Surface + .004f, Pot.Z + MathF.Sin(a) * r), .13f + .15f * Fizz); }
        if (beat % 8 == 0) { foreach (var t in Things) t.Below = float.NegativeInfinity; float dug = soft.Holding ? .012f : .045f; /* what meat has come to lie on works its way out again */ soft.Below(ground, fire.Top + .16f, p => { foreach (var t in Things) if ((t.Held || p.Y < t.At.Y + dug) && MathF.Abs(p.X - t.At.X) < t.Wide * .6f && MathF.Abs(p.Z - t.At.Z) < t.Wide * .6f && !Inside(t)) t.Below = Math.Max(t.Below, p.Y); }); }
        for (int n = Things.Count - 1; n >= 0; n--)
        {
            var t = Things[n]; t.Roll += ((t.Over ? MathF.PI : 0) - t.Roll) * Math.Min(1, 9 * dt); if (t.Eaten >= 0) { if (++t.Eaten > 34) Things.RemoveAt(n); continue; } if (t.Held) continue;
            if (t.Borne) { t.Heat = t.Fall = 0; continue; } // it goes where the plate goes
            if (t.Spit is { } spit)
            {
                // On the stick each flank feels the fire for itself.
                t.At = spit.At - new Vector3(0, t.High / 2, 0); var out2 = spit.Flank; t.Heat = 0; if (!spit.Roasting) continue; float a = 0, b = 0; for (int k = -1; k <= 1; k++) { var at = spit.At + spit.Along * (.05f * k); a += fire.At(at - out2 * .012f, -out2).Glow / 3; b += fire.At(at + out2 * .012f, out2).Glow / 3; }
                t.Faces = a > b; t.Heat = Math.Max(a, b); if (t.Heat > .05f) { t.Sansho *= 1 - Math.Min(1, t.Heat * heat / 35); t.Flank(true, a * heat / FishDone, a * heat / FishBrown); t.Flank(false, b * heat / FishDone, b * heat / FishBrown); Drip(t, fire, dt); } continue;
            }
            bool pot = Inside(t); float floor; t.Heat = 0;
            if (pot)
            {
                float x = t.At.X - Pot.X, z = t.At.Z - Pot.Z, r = MathF.Sqrt(x * x + z * z), most = Math.Max(0, Inner - t.Wide * .85f - t.Long); if (r > most) { t.At.X = Pot.X + x / r * most; t.At.Z = Pot.Z + z / r * most; }
                floor = Math.Max(Pot.Y + Bottom, Surface - t.High * (.62f + .15f * t.Cooked)) + (Water > .01f ? .0012f * MathF.Sin(time * (2 + 5 * Fizz) + t.Seed * 2) * (1 + Fizz) : 0); if (Fizz > .1f) { t.At.X += MathF.Sin(time * 1.3f + t.Seed * 5) * .006f * Fizz * dt; t.At.Z += MathF.Cos(time * 1.1f + t.Seed * 3) * .006f * Fizz * dt; t.Yaw += MathF.Sin(time * .7f + t.Seed) * .25f * Fizz * dt; }
                if (t.At.Y < Surface + .01f && Water > .004f) { t.Wet = true; if (t.Miso > 0 || t.Sansho > 0) { Miso += t.Miso; Sansho += t.Sansho; t.Miso = t.Sansho = 0; } t.Heat = Math.Max(0, (Temperature - 60) / 40); if (Temperature > 65) { float warm = (Temperature - 60) / 40 * heat; if (t.What == Kind.Yamame) { t.Flank(true, warm / 48, 0); t.Flank(false, warm / 48, 0); } else t.Cooked = Math.Min(1, t.Cooked + warm / (Mushroom(t.What) ? 24 : 9)); } }
            }
            else
            {
                floor = Math.Max(Ground(t.At), t.Below); if (t.Long > 0) for (int k = -2; k <= 2; k++) if (k != 0) floor = Math.Max(floor, Math.Min(Ground(t.At + t.Way * (t.Long * k / 2)), floor + .05f)); float glow = 0; bool stone = fire.OnSlab(t.At); if (t.At.Y - floor < .01f) for (int k = 0; k < 4; k++) glow += fire.At(t.At + t.Way * (t.Long * (k - 1.5f) / 2) + new Vector3((k - 1.5f) * MeatFire.Pitch / 4, stone ? .001f : .003f, 0), -Vector3.UnitY).Glow / 4; /* it lies across several bars: their shade counts by its share, wherever its middle is */
                if (glow > .20f && t.What == Kind.Yamame) { t.Heat = glow; t.Sansho *= 1 - Math.Min(1, glow * heat / 35); t.Flank(!t.Over, glow * heat / FishDone, glow * heat / FishBrown); Drip(t, fire, dt); }
                else if (glow > .20f) { t.Heat = glow; t.Sansho *= 1 - Math.Min(1, glow * heat / 35); t.Cooked = Math.Min(1, t.Cooked + glow * heat / (Mushroom(t.What) ? 11 : 6)); if (t.Cooked > .45f) t.Brown = Math.Min(2, t.Brown + t.Rush * glow * heat / (Mushroom(t.What) ? 25 : 16)); }
            }
            t.Fall += 9.81f * dt; t.At.Y -= t.Fall * dt; if (t.At.Y <= floor) { t.At.Y = pot || floor - t.At.Y < .004f ? floor : t.At.Y + Math.Min(floor - t.At.Y, .25f * dt); t.Fall = 0; }
            // Nothing lies in another thing.
            for (int m = 0; m < n; m++) { var o = Things[m]; if (o.Held || o.Eaten >= 0 || t.Borne || o.Borne || o.Spit is not null || Inside(o) != pot || MathF.Abs(o.At.Y - t.At.Y) > .02f) continue; var mine = t.At; var theirs = o.At; if (t.Long + o.Long > 0) for (int k = 0; k < 3; k++) { theirs = o.Near(mine); mine = t.Near(theirs); } var d = new Vector2(mine.X - theirs.X, mine.Z - theirs.Z); float near = (t.Wide + o.Wide) * .86f, l = d.Length(); if (l >= near) continue; var push = (l > 1e-5f ? d / l : Vector2.UnitX) * Math.Min((near - l) / 2, .12f * dt); t.At += new Vector3(push.X, 0, push.Y); o.At -= new Vector3(push.X, 0, push.Y); }
            // On the stone and in the box it stays inside the edge.
            if (!pot && t.At.Y > ground + .02f) { if (stoned(t)) t.At = Within(t, MeatKitchen.Hearth, MeatKitchen.Slab); else if (InCrate(t)) t.At = Within(t, MeatKitchen.StrawAt, MeatKitchen.StrawHalf); }
            if (!pot && !PotHeld && !t.Borne && t.Near(Pot) is var by && new Vector2(by.X - Pot.X, by.Z - Pot.Z) is var side && side.Length() < Inner + t.Wide * .8f && t.At.Y < Rim) { var out2 = Vector2.Normalize(side + new Vector2(1e-5f, 0)) * (.2f * dt); t.At += new Vector3(out2.X, 0, out2.Y); }
        }
    }
    private static float Gives(Thing t) => t.What == Kind.Yamame ? .75f * MathF.Pow(.5f, t.Cuts.Count) : Mushroom(t.What) ? .35f : .15f;
    /// <summary>Whether the pot stands on the flat stone of the wide kitchen.</summary>
    public bool OnStone => !PotHeld && MeatKitchen.OnSlab(new(Pot.X, Pot.Z)) && MathF.Abs(Pot.Y - hearth.SlabTop) < .01f;
    private readonly MeatFire hearth;
    /// <summary>Whether a pot there stands on the stones beside the grate.</summary>
    public bool AtHearth(Vector3 at) => Vector2.Distance(new(at.X, at.Z), hearth.Hearth) < .02f;
    private float PotFloor() { if (AtHearth(Pot)) return hearth.HearthTop; float high = Ground(Pot); for (int n = 0; n < 8; n++) { var (s, c) = MathF.SinCos(n * MathF.PI / 4); high = Math.Max(high, Ground(Pot + new Vector3(c, 0, s) * (Inner * .85f))); } return high < ground + .004f ? ground + .007f /* over the litter */ : high; }
    public float PotFloorAt(Vector3 at) { var was = Pot; Pot = at; float y = PotFloor(); Pot = was; return y; }
    /// <summary>The pot goes somewhere, and all that is in it goes along.</summary>
    public void Carry(MeatSoft soft, Vector3 to) { var by = to - Pot; foreach (var t in Things) if (Inside(t)) t.At += by; foreach (int piece in Potted) soft.Shift(piece, by); Pot = to; }
    /// <summary>A spoon goes round once more: what floats turns about the middle.</summary>
    public void Stir(float by) { var (s, c) = MathF.SinCos(by); foreach (var t in Things) if (Inside(t)) { float x = t.At.X - Pot.X, z = t.At.Z - Pot.Z; t.At.X = Pot.X + c * x - s * z; t.At.Z = Pot.Z + s * x + c * z; t.Yaw -= by; } }
    /// <summary>Seconds until the water boils; less than 0 when it does not come to that. Strength: that of the fire.</summary>
    public float ToBoil(float strength) => !Hot || Water < .004f ? -1 : Temperature >= 98 ? 0 : 20 / Math.Max(.05f, strength * Math.Min(2, Full / Math.Max(.01f, Water))) * MathF.Log((130 - Temperature) / 32);
    /// <summary>Seconds a thing still needs to be good: soft in the pot, browned on the grate.</summary>
    public static float ToReady(Thing t, bool pot) { if (t.Heat < .05f) return -1; bool m = Mushroom(t.What); if (t.What == Kind.Yamame)
    {
        if (pot) return Math.Max(0, .9f - t.Cooked) * 24 / t.Heat; bool first = t.Spit is null ? !t.Over : t.Faces; float done = first ? t.Done0 : t.Done1, tan = first ? t.Brown0 : t.Brown1, other = first ? t.Done1 : t.Done0; /* this flank; the other comes after it */ float want = Math.Max(.36f, Math.Min(.58f, .92f - other)); return Math.Max(Math.Max(0, want - done) * FishDone, (Math.Max(0, .22f - done) * FishDone + Math.Max(0, .37f - tan) * FishBrown / t.Rush)) / t.Heat;
    }
    if (pot) return Math.Max(0, .9f - t.Cooked) * (m ? 24 : 9) / t.Heat; float soft = Math.Max(0, .9f - t.Cooked) * (m ? 11 : 6), brown = Math.Max(0, .45f - t.Cooked) * (m ? 11 : 6) + Math.Max(0, .35f - t.Brown) * (m ? 25 : 16) / t.Rush; return Math.Max(soft, brown) / t.Heat; }
    /// <summary>Seconds until the broth is good.</summary>
    public float ToBroth() { float inside = MeatGrams / 200; foreach (var t in Things) if (Inside(t)) inside += Gives(t); return Flavour >= .56f ? 0 : inside <= 0 || Fizz <= .05f ? -1 : (.56f - Flavour) * 38 / (Fizz * inside); }
    public void Refill() { float was = Water / Full; Water = Full; Temperature = float.Lerp(15, Temperature, was); Flavour *= was; }

    /// <summary>Seconds of full heat until one flank of a fish is done through its half, and until it is brown.</summary>
    private const float FishDone = 27, FishBrown = 31;
    private bool stoned(Thing t) => hearth.OnSlab(t.At, .03f) && t.At.Y < hearth.SlabTop + .03f;
    private static Vector3 Within(Thing t, Vector2 middle, Vector2 half) { var room = Vector2.Max(Vector2.Zero, half - t.Room(.6f)); return t.At with { X = middle.X + Math.Clamp(t.At.X - middle.X, -room.X, room.X), Z = middle.Y + Math.Clamp(t.At.Z - middle.Y, -room.Y, room.Y) }; }
    /// <summary>Grams that salt is reckoned on: a fish is salted on its skin.</summary>
    public static float Base(Thing t) => t.What == Kind.Yamame ? 45 * MathF.Pow(.5f, t.Cuts.Count) : 25;
    /// <summary>The thing on a line of sight, and how far away it is.</summary>
    public (Thing Thing, float Far)? Pick(Vector3 eye, Vector3 way, float more = .006f)
    {
        (Thing, float)? best = null; float least = 9; foreach (var t in Things) { if (t.Held || t.Eaten >= 0 || Shut(t)) continue; float far = 0, off = 9; for (int k = t.Long > 0 ? -3 : 0; k <= (t.Long > 0 ? 3 : 0); k++) { var to = t.At + t.Way * (t.Long * k / 3) + new Vector3(0, t.High * .45f, 0) - eye; float f = Vector3.Dot(to, way), o = (to - way * f).Length(); if (o < off) (off, far) = (o, f); } if (off < t.Wide * (t.What == Kind.Nobiru ? 1.7f : 1) + more && off / t.Wide < least) { least = off / t.Wide; best = (t, far); } } return best;
    }
    /// <summary>The thing a finger touches, by its drawn shape: a long leaf is as good a handle as the bulb. Off: metres beside it.</summary>
    public (Thing Thing, float Far, float Off)? Touch(Vector3 eye, Vector3 way, float finger = .012f, bool includeHeld = false)
    {
        (Thing, float, float)? best = null; float least = 9;
        foreach (var t in Things)
        {
            if (t.Held && !includeHeld || t.Eaten >= 0 || Shut(t) || t.Drawn is not { } drawn) continue; var to = t.At - eye; if ((to - way * Vector3.Dot(to, way)).Length() > .20f) continue; float off = 9, far = 0;
            foreach (var v in drawn.Mesh.Vertices) { to = Vector3.Transform(v.Position, drawn.World) - eye; float f = Vector3.Dot(to, way), o = (to - way * f).Length(); if (o < off - .003f || o < .005f && f < far) (off, far) = (o, f); }
            float cost = Math.Max(0, off - .005f) + far * .02f; if (off < finger && cost < least) { least = cost; best = (t, far, off); }
        }
        return best;
    }
    /// <summary>For every find how far its picture is from a place, and how far its middle is, in heights of the picture.</summary>
    public IEnumerable<(Thing Thing, float Far, float Middle)> Beside(Matrix4x4 view, Vector2 at, float aspect)
    {
        foreach (var t in Things)
        {
            if (t.Held || t.Eaten >= 0 || Shut(t) || t.Drawn is not { } drawn) continue; var all = drawn.World * view; float far = float.MaxValue; Vector2 low = new(9), high = new(-9);
            foreach (var v in drawn.Mesh.Vertices) { var c = Vector4.Transform(new Vector4(v.Position, 1), all); if (c.W <= 0) continue; var p = (new Vector2(c.X / c.W * .5f + .5f, c.Y / c.W * .5f + .5f) - at) * new Vector2(aspect, 1); far = Math.Min(far, p.Length()); low = Vector2.Min(low, p); high = Vector2.Max(high, p); }
            if (far < 9) yield return (t, far, ((low + high) / 2).Length());
        }
    }
    /// <summary>The pot on a line of sight. Open: the line goes in between its rims.</summary>
    public (float Far, bool Open)? PickPot(Vector3 eye, Vector3 way)
    {
        if (way.Y < -.02f) { float s = (Rim - eye.Y) / way.Y; var p = eye + way * s; if (s > 0 && Vector2.Distance(new(p.X, p.Z), new(Pot.X, Pot.Z)) < Inner) return (s, true); }
        var o = new Vector2(eye.X - Pot.X, eye.Z - Pot.Z); var d = new Vector2(way.X, way.Z); float a = d.LengthSquared(), b = Vector2.Dot(o, d), c = o.LengthSquared() - (Inner + .012f) * (Inner + .012f), q = b * b - a * c; if (a < 1e-6f || q < 0) return null; float t = (-b - MathF.Sqrt(q)) / a, y = eye.Y + way.Y * t; return t > 0 && y > Pot.Y - .01f && y < Rim + .012f ? (t, false) : null;
    }

    // ---- drawing ------------------------------------------------------------------------------------------------------
    /// <summary>Large leaves on the ground, on which the finds lie.</summary>
    private void Still(CampShape s)
    {
        for (int n = 0; n < 5; n++)
        {
            float turn = n * 1.257f + .3f, l = .155f + .012f * (n % 3); var u = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); var w = new Vector3(-u.Z, 0, u.X); var foot = new Vector3(Leaves.X, ground + .0012f + n * .0006f, Leaves.Y + .025f) - u * .035f; float seed = n * 7.3f; int from = s.V.Count;
            s.Smooth(10, 18, (a, b) => { float t = b / 18f, side = a / 5f - 1, wide = .058f * MathF.Pow(Math.Max(0, MathF.Sin(MathF.PI * MathF.Pow(t, .8f))), .7f) * (1 + .10f * MathF.Sin(t * 21 + seed)); return foot + u * (l * t) + w * (side * wide) + new Vector3(0, .006f * side * side * (.4f + MathF.Abs(MathF.Sin(t * 9 + seed))) + .0016f * MathF.Abs(MathF.Sin(t * 40)) + .010f * t * t * t, 0); }, 18.42f, Vector4.One, false);
            for (int k = from; k < s.V.Count; k++) { int a = (k - from) % 11, b = (k - from) / 11; float vein = a == 5 ? 1 : b % 2 == 0 ? .55f : 0, old = MeatJuice.Patch(s.V[k].Position * 40 + new Vector3(seed), 1); s.C[k] = new(Vector3.Lerp(Vector3.Lerp(new(.125f, .185f, .050f), new(.28f, .190f, .075f), Math.Clamp(old * 1.6f - .3f + .15f * (n % 2), 0, 1)), new(.30f, .27f, .13f), .5f * vein), 1); }
        }
    }
    private ForwardMesh? pot, leaves; private uint[]? waterWay;
    private static Vector4 Tone(Vector3 a, Vector3 b, float t, float shade = 1) => new(Vector3.Max(Vector3.Lerp(a, b, Math.Clamp(t, 0, 1)) * shade, new(.004f)), 1);
    /// <summary>A round body turned from a profile that runs from below over the edge to the top.</summary>
    internal static void Turned(CampShape s, int around, (float R, float Y)[] way, float kind, Func<float, float, float, Vector4> colour, Func<float, float>? oval = null, Vector3 at = default)
    {
        int from = s.V.Count; s.Smooth(around, way.Length - 1, (a, b) => { float turn = -a * MathF.Tau / around, r = Math.Max(way[b].R, .00001f) * (oval?.Invoke(turn) ?? 1); return at + new Vector3(MathF.Cos(turn) * r, way[b].Y, MathF.Sin(turn) * r); }, kind, Vector4.One, true);
        for (int n = from; n < s.V.Count; n++) { int a = (n - from) % (around + 1), b = (n - from) / (around + 1); s.C[n] = colour(b / (way.Length - 1f), a / (float)around, way[b].R); if (kind == 19) s.V[n] = s.V[n] with { Uv = new(19, way[b].Y) }; /* height above its own foot */ }
    }
    /// <summary>A thin blade that is seen from both sides.</summary>
    private static void Blade(CampShape s, int across, int down, Func<int, int, Vector3> at, float kind, Func<int, int, Vector4> colour)
    {
        for (int side = 0; side < 2; side++) { int from = s.V.Count, turned = side; s.Smooth(across, down, (a, b) => at(turned == 0 ? a : across - a, b), kind, Vector4.One, false); for (int n = from; n < s.V.Count; n++) { s.V[n] = s.V[n] with { Position = s.V[n].Position + s.V[n].Normal * .00016f }; /* the two sides stand apart, however steep the blade */ int a = (n - from) % (across + 1); s.C[n] = colour(turned == 0 ? a : across - a, (n - from) / (across + 1)); } }
    }
    private static float Ease(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }
    private static ForwardMesh Shape(Thing t, string hash)
    {
        if (t.What == Kind.Yamame) return Fish(t, hash); var s = new CampShape(); float done = t.Cooked, brown = Math.Clamp(t.Brown, 0, 1.2f), black = Math.Clamp(t.Brown - .9f, 0, 1), wet = t.Wet ? 1 : 0, shine = 18 + .5f * Math.Clamp(.72f - (t.What == Kind.Shiitake ? .14f : .28f) * done - .16f * wet + .3f * black, .16f, .9f); var r = new Random(t.Seed * 77); float R(float a, float b) => a + (b - a) * r.NextSingle();
        Vector4 Fry(Vector3 raw, Vector3 cooked, float where = 1, float shade = 1) { var c = Vector3.Lerp(raw, cooked, done); c = Vector3.Lerp(c, new(.150f, .055f, .016f), Math.Clamp(brown * .75f * where, 0, .85f)); c = Vector3.Lerp(c, new(.012f, .009f, .007f), Math.Clamp(black * where, 0, .95f)); return new(Vector3.Clamp(c * shade, new(.004f), Vector3.One), 1); }
        float Spot(Vector3 p) => MeatJuice.Patch(p + new Vector3(t.Seed * 3.1f), 1);
        if (t.What == Kind.Shiitake)
        {
            // A domed cap whose edge rolls in under itself, wool on the rim, cream gills, a stout bent stem. It lies as it was put down: leaning on its rim.
            float k = 1 - .12f * done, wide = .0262f * k * (1 + .07f * MathF.Sin(t.Seed * 2.3f)), tall = (.0168f - .0034f * done) * (1 + .10f * MathF.Cos(t.Seed * 1.7f)), foot = .0125f, lean = .30f + .10f * MathF.Sin(t.Seed * 3.3f), way = t.Seed * 2.1f;
            float Round(float a) => 1 + .045f * MathF.Sin(a * 2 + t.Seed) + .025f * MathF.Sin(a * 3 + t.Seed * 2) + .010f * MathF.Sin(a * 7 + t.Seed * 5);
            int stem = s.V.Count; s.Smooth(16, 10, (a, b) => { float f = b / 10f, turn = -a * MathF.Tau / 16, r = (b == 0 ? .0001f : .0050f + .0016f * MathF.Pow(1 - f, 3) + .0022f * MathF.Pow(f, 6)) * k * (1 + .08f * MathF.Sin(turn * 3 + f * 5 + t.Seed)); float bend = .0070f * (1 - f) * (1 - f); return new(MathF.Cos(turn) * r + bend, b == 0 ? .0002f : f * (foot + .0015f), MathF.Sin(turn) * r); }, shine + .15f, Vector4.One, true);
            for (int n = stem; n < s.V.Count; n++) { int a = (n - stem) % 17, b = (n - stem) / 17; float f = b / 10f; s.C[n] = Fry(Vector3.Lerp(new(.40f, .29f, .17f), new(.74f, .65f, .50f), Math.Clamp(f * 2.2f + .3f * Spot(new(a, b * 2, 3)), 0, 1)), new(.50f, .36f, .19f), .6f, .80f + .30f * Spot(new(a * 5, b, 0))); }
            (float R, float Y)[] cap = [(.0050f, foot), (wide * .30f, foot + .0004f), (wide * .60f, foot - .0002f), (wide * .80f, foot - .0014f), (wide * .885f, foot - .0030f), (wide * .915f, foot - .0046f), (wide * .950f, foot - .0052f), (wide * .985f, foot - .0040f), .. Enumerable.Range(0, 25).Select(q => { var (up, in1) = MathF.SinCos(q / 24f * MathF.PI / 2); return (Math.Max(.0001f, wide * MathF.Pow(Math.Max(0, in1), .80f)), foot - .0016f + (tall + .0016f) * MathF.Pow(up, .92f)); })];
            int from = s.V.Count; Turned(s, 120, cap, shine, (b, a, r) =>
            {
                int ring = (int)MathF.Round(b * (cap.Length - 1)); float turn = a * MathF.Tau; var at = new Vector3(MathF.Cos(turn) * r, cap[ring].Y, MathF.Sin(turn) * r) * 1000;
                if (ring <= 4) return Fry(new(.80f, .70f, .52f), new(.55f, .40f, .21f), .7f, ((int)MathF.Round(a * 120) % 2 == 0 ? .66f : 1.02f) * (ring == 4 ? .85f : 1)); // the gills
                float rim = Math.Clamp((r / wide - .60f) / .38f, 0, 1), wool = ring is >= 5 and <= 8 ? .65f : Math.Clamp((Spot(at * .30f) - .62f) * 5, 0, 1) * rim * .50f, tone = Spot(at * .16f + new Vector3(9)); var skin = Vector3.Lerp(Vector3.Lerp(new(.170f, .086f, .040f), new(.270f, .150f, .075f), tone), new(.350f, .215f, .115f), rim * .60f);
                return Fry(Vector3.Lerp(skin, new(.70f, .59f, .43f), wool * (1 - .5f * done)), new(.215f, .105f, .045f), .8f, .90f + .20f * Spot(at * .25f));
            }, Round);
            // Dents, and the lean.
            for (int n = from; n < s.V.Count; n++) { var p = s.V[n].Position; float up = Math.Clamp((p.Y - foot) / tall, 0, 1); p.Y += up * .0024f * (Spot(new(p.X * 70, 5, p.Z * 70)) - .5f) + .0011f * (1 - up) * MathF.Sin(MathF.Atan2(p.Z, p.X) * 3 + t.Seed); s.V[n] = s.V[n] with { Position = p }; }
            var tip = Quaternion.CreateFromAxisAngle(new(MathF.Cos(way), 0, MathF.Sin(way)), lean); float low = float.MaxValue; for (int n = 0; n < s.V.Count; n++) { var p = Vector3.Transform(s.V[n].Position - new Vector3(0, foot, 0), tip); low = Math.Min(low, p.Y); s.V[n] = s.V[n] with { Position = p, Normal = Vector3.Transform(s.V[n].Normal, tip) }; }
            for (int n = 0; n < s.V.Count; n++) s.V[n] = s.V[n] with { Position = s.V[n].Position - new Vector3(0, low, 0) };
        }
        else if (t.What == Kind.Maitake)
        {
            // White stalks part from one foot and each ends in a broad thin fan; the fans lie over each other like tiles, grey-brown with fine rays and a pale edge.
            float k = 1 - .15f * done; s.Stone(new(0, .008f, 0), new Vector3(.013f, .009f, .012f) * k, t.Seed, 2, 14); for (int n = 0; n < s.V.Count; n++) { s.V[n] = s.V[n] with { Uv = new(shine + .1f, 0) }; s.C[n] = Fry(new(.74f, .68f, .56f), new(.50f, .37f, .21f), .5f); }
            for (int n = 0; n < 27; n++)
            {
                int tier = n < 11 ? 0 : n < 20 ? 1 : 2; int many = tier == 0 ? 11 : tier == 1 ? 9 : 7, one = n - (tier == 0 ? 0 : tier == 1 ? 11 : 20); float turn = (one + .5f * tier + R(-.38f, .38f)) * MathF.Tau / many, length = R(.025f, .038f) * k * (tier == 0 ? 1 : tier == 1 ? .84f : .62f), rise = tier == 0 ? R(.15f, .40f) : tier == 1 ? R(.45f, .72f) : R(.72f, 1.05f), wide = R(.0110f, .0185f) * k * (tier == 2 ? .85f : 1), wave = R(0, 6), roll = R(-.35f, .35f), droop = R(.9f, 1.7f), shade = R(.82f, 1.18f);
                var o = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); var side = new Vector3(-o.Z, roll, o.X); var foot = new Vector3(0, .004f + .005f * tier, 0) + o * (.004f * (2 - tier));
                Blade(s, 12, 10, (a, b) =>
                {
                    float f = b / 10f, w = a / 6f - 1, open = .24f + .76f * Ease((f - .22f) / .42f), end = f < .74f ? 1 : MathF.Sqrt(Math.Max(0, 1 - MathF.Pow((f - .74f) / .26f, 2) * .62f)); float across = w * wide * open * end, l = length * f * (1 + .13f * MathF.Sin(w * 6 + wave) * f);
                    return foot + o * (l * MathF.Cos(rise * (1 - .35f * f))) + side * across + new Vector3(0, l * MathF.Sin(rise * (1 - .35f * f)) - .0085f * droop * f * f * f * (1 + .5f * done) - .0030f * f * w * w + .0030f * f * f * MathF.Sin(w * 6 + wave), 0);
                }, shine + .05f, (a, b) =>
                {
                    float f = b / 10f, ray = a % 2 == 0 ? .88f : 1.08f; var top = Vector3.Lerp(new(.172f, .128f, .090f), new(.318f, .250f, .180f), Spot(new(n * 3, a * .7f, b * .5f))); var c = Vector3.Lerp(new(.78f, .71f, .58f), top, Math.Clamp((f - .25f) / .30f, 0, 1)); c = Vector3.Lerp(c, new(.56f, .47f, .36f), b == 10 || a is 0 or 12 && f > .5f ? .55f : 0); return Fry(c, new(.260f, .150f, .070f), f > .7f ? 1.2f : .6f, shade * ray);
                });
            }
        }
        else if (t.What == Kind.Onion)
        {
            // The leaves wilt: they sink, darken and shine, then their edges brown.
            MeatKitchen.Onions(s, Matrix4x4.CreateScale(.80f) * Matrix4x4.CreateTranslation(-.014f, 0, 0), new(t.Seed * 31), 14);
            for (int n = 0; n < s.V.Count; n++) { var p = s.V[n].Position; float leaf = Math.Clamp((p.X + .015f) / .03f, 0, 1); s.V[n] = s.V[n] with { Position = p with { Y = p.Y * (1 - .62f * done * leaf) + .0012f }, Uv = s.V[n].Uv.X < 18 ? s.V[n].Uv : new(shine - .06f, 0) }; var c = s.C[n]; var raw = new Vector3(c.X, c.Y, c.Z); s.C[n] = Fry(raw, Vector3.Lerp(raw, new(.105f, .215f, .030f), .7f * leaf) * (1 - .25f * leaf), .35f + .9f * leaf * Spot(p * 60)); }
        }
        else if (t.What == Kind.Nobiru)
        {
            // Wild chives: small white bulbs with fine roots, long thin leaves in a loose bundle.
            for (int n = 0; n < 6; n++)
            {
                float z = (n - 2.5f) * .0085f + R(-.002f, .002f), x = -.062f + R(-.008f, .008f), size = R(.0052f, .0068f), y = size * .8f + (n % 2) * .0035f * (1 - .5f * done); int from = s.V.Count; s.Stone(new(x, y, z), new(size * 1.25f, size * .92f, size), t.Seed + n, 2, 14); for (int v = from; v < s.V.Count; v++) { float along = (s.V[v].Position.X - x) / size; s.V[v] = s.V[v] with { Uv = new(shine - .08f, 0) }; s.C[v] = Fry(Vector3.Lerp(new(.82f, .79f, .68f), new(.55f, .62f, .34f), along * .6f - .1f), new(.72f, .60f, .34f), .9f); }
                for (int m = 0; m < 4; m++) s.Rod(new(x - size, y, z), new(x - size - R(.006f, .012f), .001f + R(0, .003f), z + R(-.005f, .005f)), .00028f, 4, 18.4f, 0, 2, m, default, .5f, Fry(new(.42f, .34f, .22f), new(.25f, .15f, .08f)));
                for (int m = 0; m < 2; m++) { float l = R(.105f, .150f), bend = R(-.018f, .018f); s.Rod(new(x + size * .8f, y, z), new(x + l, .0025f + R(0, .010f) * (1 - done), z * .55f + bend), .00125f + .0004f * r.NextSingle(), 6, shine, .1f, 9, n * 3 + m, new(0, R(.002f, .012f) * (1 - .9f * done), bend * -.9f), .75f, Fry(Vector3.Lerp(new(.120f, .335f, .050f), new(.225f, .465f, .100f), r.NextSingle()), new(.210f, .360f, .070f), .8f)); }
            }
        }
        else
        {
            float down = 1 - .62f * done; for (int n = 0; n < 6; n++)
            {
                float turn = R(-.55f, .55f), l = R(.056f, .074f), y0 = .003f + n * .0022f * down; var o = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); var from = new Vector3(-.034f + R(-.006f, .006f), y0, R(-.010f, .010f)); var to = from + o * l + new Vector3(0, R(.004f, .013f) * down, 0); s.Rod(from, to, .0013f, 7, shine, .1f, 6, n, new(0, .004f * down, 0), .4f, Fry(new(.330f, .480f, .180f), new(.260f, .360f, .110f), .8f));
                for (int m = 0; m < 9; m++)
                {
                    float f = .22f + m * .098f, wide = (m == 8 ? .0100f : R(.0062f, .0088f)) * (1 - .15f * done), side = m == 8 ? 0 : (m % 2 * 2 - 1) * R(.8f, 1.3f); var way = Vector3.Normalize(Vector3.Transform(o, Quaternion.CreateFromAxisAngle(Vector3.UnitY, side)) + new Vector3(0, R(-.05f, .5f) * down, 0)); var across = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, way) + new Vector3(0, R(-.4f, .4f) * down, 0)); var foot = Vector3.Lerp(from, to, f) + new Vector3(0, .004f * down * 4 * f * (1 - f), 0) + way * .003f; float shade = R(.75f, 1.2f), cup = R(.1f, .4f);
                    Blade(s, 6, 6, (a, b) => { float g = b / 6f, w = (a / 3f - 1) * MathF.Sqrt(Math.Max(0, 1 - (2 * g - 1) * (2 * g - 1))); return foot + way * (wide * 2 * g) + across * (wide * w) + new Vector3(0, wide * cup * (w * w - .5f * g * g) * (1 + done), 0); }, shine - .05f, (a, b) => Fry(Vector3.Lerp(new(.080f, .270f, .032f), new(.230f, .450f, .100f), a == 3 ? .8f : .15f), new(.180f, .345f, .058f), .9f, shade));
                }
            }
        }
        foreach (var (cut, from) in t.Cuts) s.Part(cut, from, t.What is Kind.Cress or Kind.Onion ? null : t.What == Kind.Nobiru ? Fry(new(.62f, .70f, .42f), new(.55f, .55f, .28f), .3f) : Fry(new(.80f, .73f, .58f), new(.60f, .46f, .27f), .15f), shine, t.What == Kind.Shiitake); if (t.Cuts.Count > 0) for (int n = 0; n < s.V.Count; n++) s.V[n] = s.V[n] with { Position = s.V[n].Position - t.Off };
        return s.Mesh("find-" + t.Slot, hash);
    }
    /// <summary>A yamame on its side. Heat takes the shine off its skin, browns the flank that saw it in patches, chars the fins first and splits the skin over the white flesh.</summary>
    private static ForwardMesh Fish(Thing t, string hash)
    {
        // The body is made once; only its colours follow the fire.
        if (t.Raw is null)
        {
            t.Raw = new(); MeatKitchen.Fish(t.Raw, Matrix4x4.CreateScale(.86f + .05f * MathF.Sin(t.Seed * 2.1f)), .008f + .004f * MathF.Sin(t.Seed), 48, 120); foreach (var (cut, from) in t.Cuts) t.Raw.Part(cut, from, new(.70f, .50f, .40f, 1), 18.2f, false);
            t.Own = [.. t.Raw.V.Select(v => v.Position)];
        }
        var s = new CampShape(); s.V.AddRange(t.Raw.V); s.C.AddRange(t.Raw.C); s.I.AddRange(t.Raw.I); var lay = Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateTranslation(new Vector3(0, .01225f, 0) - t.Off); var seed = new Vector3(t.Seed * 3.1f);
        for (int n = 0; n < s.V.Count; n++)
        {
            // Local: the first flank looks to -z, the back is up.
            var p = t.Own![n]; var v = s.V[n]; float side = Math.Clamp(v.Normal.Z * 1.6f, -1, 1) * .5f + .5f, done = Math.Clamp(1.6f * float.Lerp(t.Done0, t.Done1, side), 0, 1), brown = float.Lerp(t.Brown0, t.Brown1, side), spot = MeatJuice.Patch(p * 62 + seed, 1), fine = MeatJuice.Patch(p * 210 + seed, 1); bool fin = MathF.Abs(p.Y) > .0212f || p.X > .092f; var raw = new Vector3(s.C[n].X, s.C[n].Y, s.C[n].Z);
            var c = Vector3.Lerp(raw, raw * .72f + new Vector3(.115f, .088f, .046f), done); if (t.Wet) c = Vector3.Lerp(c, new(.46f, .43f, .36f), .45f * done); float tan = Math.Clamp(brown * (fin ? 2.1f : 1) * (t.Wet ? .3f : 1), 0, 2.4f);
            // Seen on salt-grilled river fish: the skin stays pale silver and only yellows, and where it swelled towards the heat it has sharp scorched patches, red-brown at the edge and black in the middle.
            float light = Math.Clamp((raw.X + raw.Y + raw.Z) / 3 / .55f, .22f, 1.15f), swell = MeatJuice.Patch(p * new Vector3(34, 52, 34) + seed, 1) + .16f * (fine - .5f) - .16f * Math.Clamp(MathF.Abs(p.Y) / .02f, 0, 1), scorch = fin ? tan * (.6f + .7f * spot) : Math.Clamp((swell - (.72f - .60f * tan)) * 5.5f, 0, 2);
            c = Vector3.Lerp(c, new Vector3(.560f, .400f, .190f) * (.30f + .70f * light) * (.85f + .3f * fine), Math.Clamp(tan * 1.5f, 0, .62f)); c = Vector3.Lerp(c, new(.330f, .125f, .028f), Math.Clamp(scorch * 2.2f, 0, .88f)); c = Vector3.Lerp(c, new(.095f, .032f, .012f), Math.Clamp((scorch - .34f) * 2.2f, 0, .90f)); c = Vector3.Lerp(c, new(.014f, .010f, .008f), Math.Clamp((scorch - .75f) * 2, 0, .92f)); c = Vector3.Lerp(c, new(.010f, .008f, .007f), Math.Clamp((tan - 1.05f) * 1.6f, 0, .95f));
            // Three places on each flank where the skin bursts.
            if (!fin && brown > .22f && p.X is > -.052f and < .066f) { float x = MathF.IEEERemainder(p.X - .30f * p.Y - .010f, .036f), open = .0026f * Math.Clamp((brown - .22f) * 3.2f, 0, 1) * Math.Clamp(1.15f - MathF.Abs(p.Y - .002f) / .0125f, 0, 1); if (open > 0) c = Vector3.Lerp(c, new Vector3(.74f, .60f, .42f) * (1 - .35f * Math.Clamp(brown - .5f, 0, 1)), Math.Clamp((open - MathF.Abs(x)) * 520 + .5f, 0, 1)); }
            s.C[n] = new(Vector3.Clamp(c, new(.004f), new(.94f)), 1); s.V[n] = v with { Position = Vector3.Transform(p, lay), Normal = Vector3.TransformNormal(v.Normal, lay), Uv = v.Uv.X is >= 18 and < 19 ? new(18 + .5f * Math.Clamp((v.Uv.X - 18) * 2 + (t.Wet ? -.05f : .22f * done) + .10f * Math.Clamp(brown, 0, 1) * spot, .13f, .94f), v.Uv.Y) : v.Uv };
        }
        return s.Mesh("find-" + t.Slot, hash);
    }
    /// <summary>So many things at most: each has its own place on the graphics card.</summary>
    public const int Most = 44;
    /// <summary>Grams, for the words beside the line of the knife.</summary>
    public static float Weigh(Thing t) { float whole = t.What switch { Kind.Shiitake => 22, Kind.Maitake => 40, Kind.Nobiru => 24, Kind.Yamame => 90, Kind.Onion => 30, _ => 18 }; return whole * MathF.Pow(.5f, t.Cuts.Count); }
    /// <summary>The knife goes plumb through a thing along a line on the ground: two take its place, to the left and to the right.</summary>
    public (Thing Left, Thing Right)? Part(Thing t, Vector3 at, Vector3 side, string hash)
    {
        if (Things.Count >= Most || t.Spit is not null || t.Drawn is not { } drawn || !Matrix4x4.Invert(drawn.World, out var back)) return null; var way = Vector3.Normalize(Vector3.TransformNormal(side, back)); float from = Vector3.Dot(way, Vector3.Transform(at, back) + t.Off); Thing? Half(int sign)
        {
            var h = new Thing(t.What, t.Seed) { At = t.At, Yaw = t.Yaw, Cooked = t.Cooked, Brown = t.Brown, Salt = t.Salt / 2, Miso = t.Miso / 2, Sansho = t.Sansho / 2, Over = t.Over, Wet = t.Wet, Roll = t.Roll, Below = t.Below, Off = t.Off, Reach = .01f, Done0 = t.Done0, Done1 = t.Done1, Brown0 = t.Brown0, Brown1 = t.Brown1, Cuts = [.. t.Cuts, (way * sign, from * sign)] };
            var all = Shape(h, hash).Vertices; if (all.Length < 3) return null; Vector3 low = new(9), high = new(-9); foreach (var v in all) { low = Vector3.Min(low, v.Position); high = Vector3.Max(high, v.Position); } var move = ((low + high) / 2) with { Y = 0 }; h.Off += move; h.At += Vector3.TransformNormal(move, drawn.World) with { Y = 0 }; h.Reach = Math.Clamp((high.X - low.X + high.Z - low.Z) / 4, .006f, t.What is Kind.Yamame or Kind.Onion ? .046f : .034f); return h;
        }
        if (Half(1) is not { } left || Half(-1) is not { } right) return null; Things.Remove(t); Things.Add(left); Things.Add(right); return (left, right);
    }
    private static ForwardMesh Steel(string hash)
    {
        var s = new CampShape(); const float o = Inner + Wall;
        Turned(s, 96, [(.0001f, .0004f), (o * .55f, .0004f), (o * .93f, .0004f), (o * .985f, .0022f), (o, .007f), (o, .024f), (o, .040f), (o, .0530f), (o + .0011f, .0545f), (o + .0011f, .0560f), (o, .0575f), (o, .0610f), (o + .0009f, .0622f), (o, .0634f), (o, .0690f), (o + .0014f, .0697f), (o + .0022f, .0712f), (o + .0020f, .0728f), (o + .0008f, .0738f), (o - .0010f, Tall), (Inner, .0730f), (Inner, .0634f), (Inner + .0009f, .0622f), (Inner, .0610f), (Inner, .0575f), (Inner + .0011f, .0560f), (Inner + .0011f, .0545f), (Inner, .0530f), (Inner, .035f), (Inner, .016f), (Inner * .985f, .0060f), (Inner * .95f, Bottom), (Inner * .5f, Bottom), (.0001f, Bottom)], 19, (b, a, _) => { bool inside = b > .60f; return new(inside ? 1 : .5f, .06f, 1, 1); }, turn => 1 + .006f * MathF.Sin(turn * 2 + .7f) + .003f * MathF.Sin(turn * 5) /* it has been knocked about */);
        // Two ears, and the wire handle that lies folded down against the rim.
        foreach (int side in new[] { -1, 1 }) s.Chunk(new(side * (o + .003f), .061f, 0), new(.0022f, .008f, .009f), Quaternion.Identity, new(3), 19, new(.5f, .15f, 1, 1), .08f);
        Vector3 Wire(float t) { float a = MathF.PI * t; return new(MathF.Cos(a) * (o + .0065f), .061f - .020f * MathF.Sin(a), MathF.Sin(a) * (o + .0075f)); } int wire = s.V.Count;
        s.Smooth(10, 44, (a, b) => { float t = b / 44f; var way = Vector3.Normalize(Wire(t + .01f) - Wire(t - .01f)); var x = Vector3.Normalize(Vector3.Cross(way, Vector3.UnitY)); var y = Vector3.Cross(way, x); var (si, co) = MathF.SinCos(a * MathF.Tau / 10); return Wire(t) + (x * co + y * si) * .0017f; }, 19, new(.5f, .12f, 1, 1), true); for (int n = wire; n < s.V.Count; n++) s.V[n] = s.V[n] with { Uv = new(19, .072f) }; return s.Mesh("pot", hash);
    }
    internal IEnumerable<(ForwardMesh Mesh, Matrix4x4 World)> Draw(string hash, Vector3 eye)
    {
        if (leaves is null) { var s = new CampShape(); Still(s); leaves = s.Mesh("leaves", hash); } yield return (leaves, Matrix4x4.Identity);
        yield return (pot ??= Steel(hash), Matrix4x4.CreateTranslation(Pot));
        foreach (var t in Things.ToArray())
        {
            if (t.Slot < 0) { int free = 0; while (Things.Any(o => o.Slot == free)) free++; t.Slot = free; } if (Shut(t)) continue; int key = t.What == Kind.Yamame ? (int)(t.Done0 * 12) + 8 * (int)(t.Done1 * 12) + 64 * (int)(t.Brown0 * 12) + 2048 * (int)(t.Brown1 * 12) + (t.Wet ? 1 << 20 : 0) : (int)(t.Cooked * 12) + 16 * (int)(t.Brown * 10) + (t.Wet ? 1024 : 0); if (t.Mesh is null || key != t.Key) (t.Mesh, t.Key, t.Bent) = (Shape(t, hash), key, null); if (t.Spit is { } spit) { var hung = Matrix4x4.CreateTranslation(0, -t.High / 2, 0) * spit.Posed; t.Drawn = (t.Mesh, hung); yield return (t.Mesh, hung); continue; }
            // Too long for the pot, a whole fish leans in it with its tail over the rim.
            if (t.What == Kind.Yamame && t.Long > 0 && t.Eaten < 0 && Inside(t)) { var leans = Matrix4x4.CreateTranslation(0, -t.High / 2, 0) * Matrix4x4.CreateRotationX(t.Roll) * Matrix4x4.CreateRotationZ(.42f) * Matrix4x4.CreateRotationY(t.Yaw) * Matrix4x4.CreateTranslation(Pot + new Vector3(0, Bottom + .043f, 0) + t.Way * .012f + new Vector3(0, .3f * (t.At.Y - Surface + t.High * .7f), 0)); t.Drawn = (t.Mesh, leans); yield return (t.Mesh, leans); continue; }
            if (t.Eaten < 0 && !t.Held && Herb(t.What) && Inside(t)) { var curled = Curl(t); t.Drawn = curled; yield return curled; continue; }
            var at = t.At; float size = 1; if (t.Eaten >= 0) { float f = Math.Clamp(t.Eaten / 30f, 0, 1); f = f * f * (3 - 2 * f); at = Vector3.Lerp(at, eye - new Vector3(0, .05f, 0), f * .9f); size = 1 - .5f * f; if (t.Eaten > 30) continue; }
            float mid = t.High / 2; var world = Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(0, -mid, 0) * Matrix4x4.CreateRotationX(t.Roll) * Matrix4x4.CreateRotationY(t.Yaw) * Matrix4x4.CreateTranslation(at + new Vector3(0, mid, 0)); t.Drawn = (t.Mesh, world); yield return (t.Mesh, world);
        }
    }
    /// <summary>Long leaves do not go through the wall of the pot: where they meet it they run on along it.</summary>
    private (ForwardMesh, Matrix4x4) Curl(Thing t)
    {
        var off = t.At - Pot; float mid = t.High / 2;
        if (t.Bent is null || Vector3.DistanceSquared(off, t.BentAt.At) > .002f * .002f || MathF.Abs(t.Yaw - t.BentAt.Yaw) > .03f)
        {
            var turn = Matrix4x4.CreateTranslation(0, -mid, 0) * Matrix4x4.CreateRotationX(t.Roll) * Matrix4x4.CreateRotationY(t.Yaw); var v = t.Mesh!.Vertices.ToArray(); const float most = Inner - .0025f;
            for (int i = 0; i < v.Length; i++)
            {
                var p = Vector3.Transform(v[i].Position, turn) + off; var n = Vector3.TransformNormal(v[i].Normal, turn); float r = MathF.Sqrt(p.X * p.X + p.Z * p.Z);
                if (r > most) { float on = MathF.Atan2(p.Z, p.X) + (r - most) / most; var (s, c) = MathF.SinCos(on); p = new(c * most, p.Y, s * most); }
                v[i] = v[i] with { Position = p - off, Normal = n };
            }
            t.Bent = t.Mesh with { Vertices = v }; t.BentAt = (off, t.Yaw);
        }
        return (t.Bent, Matrix4x4.CreateTranslation(t.At + new Vector3(0, mid, 0)));
    }
    /// <summary>The top of the broth. First coordinate: 10 + how strong it is; second: as for the pools of juice, time and boiling.</summary>
    internal ForwardMesh? Broth(string hash)
    {
        if (Water < .004f) return null; const int around = 48, rings = 12; waterWay ??= [.. Enumerable.Range(0, rings).SelectMany(b => Enumerable.Range(0, around).SelectMany(a => { uint i = (uint)(b * (around + 1) + a), j = i + around + 1; return new[] { i, j, j + 1, i, j + 1, i + 1 }; }))];
        var v = new ForwardVertex[(rings + 1) * (around + 1)]; float clock = 4 * ((int)(time * 60) & 2047) + 1.2f + (Fizz > 0 ? -.98f * Fizz : .9f * Math.Clamp((Temperature - 40) / 45, 0, 1)) /* warm, but not boiling yet */; float cloudy = MathF.Ceiling(20 * Math.Clamp(Per(Miso) / 7, 0, 1)) /* miso, in twentieths */; for (int b = 0; b <= rings; b++) for (int a = 0; a <= around; a++) { var (s, c) = MathF.SinCos(-(a % around) * MathF.Tau / around); float r = Inner * b / rings; v[b * (around + 1) + a] = new(new(Pot.X + c * r, Surface, Pot.Z + s * r), Vector3.Normalize(new(c * r / Inner, 1, s * r / Inner)) /* the place in the pot */, new(10 + MathF.Round(Water * 1000) + .9f * Flavour + 100 * cloudy, clock)); }
        return new("broth", v, waterWay, hash, "MeatLarder");
    }
}
