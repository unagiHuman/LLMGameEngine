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
    public enum Kind { Shiitake, Maitake, Nobiru, Cress }
    public static string Name(Kind k) => k switch { Kind.Shiitake => "しいたけ", Kind.Maitake => "まいたけ", Kind.Nobiru => "のびる", _ => "クレソン" };
    public static bool Mushroom(Kind k) => k is Kind.Shiitake or Kind.Maitake;

    public sealed class Thing(Kind what, int seed)
    {
        public readonly Kind What = what; public readonly int Seed = seed; public Vector3 At; public float Yaw = seed * 1.9f, Fall, Cooked, Brown, Salt, Below = float.NegativeInfinity; public bool Held, Over, Wet; /// <summary>The heat it feels now: glow on the grate, or the share of a full boil in the pot.</summary>
        public float Heat; public int Eaten = -1; internal float Roll;
        /// <summary>Metres: how far it reaches sideways, and how high it is.</summary>
        public float Wide => What switch { Kind.Shiitake => .025f, Kind.Maitake => .034f, Kind.Nobiru => .022f, _ => .030f }; public float High => What switch { Kind.Shiitake => .033f, Kind.Maitake => .040f, Kind.Nobiru => .016f, _ => .022f } * (Mushroom(What) ? 1 : 1 - .5f * Cooked);
        public bool Burnt => Brown > 1.5f; public bool Browned => Brown > .35f;
        /// <summary>What the eater says.</summary>
        public string Feel => Burnt ? "苦い。炭になってる" : What switch
        {
            Kind.Shiitake => Cooked < .5f ? "まだ生だ。かたい" : Wet ? "つるん。だしを吸ってる" : "じゅわっ。香りが強い", Kind.Maitake => Cooked < .5f ? "まだ生だ。ぼそぼそする" : Wet ? "しゃきしゃき。いいだしが出てる" : "カリッ。香ばしい",
            Kind.Nobiru => Cooked < .4f ? "ぴりっと辛い" : "甘い。とろっとする", _ => Cooked < .4f ? "しゃきっ。少し辛い" : "やわらかい。ほろ苦い"
        };
        internal ForwardMesh? Mesh, Bent; internal int Key = -1; internal (Vector3 At, float Yaw) BentAt; internal (ForwardMesh Mesh, Matrix4x4 World)? Drawn;
    }

    /// <summary>Metres: the inner radius of the pot, its wall, its height, its floor above what it stands on, and how high the water stands when it is full.</summary>
    public const float Inner = .084f, Wall = .003f, Tall = .074f, Bottom = .003f, Full = .050f;
    public Vector3 Pot; public bool PotHeld; private float potFall; public float Water = Full, Temperature = 15, Flavour, Salt, Boiled; public float Fizz => Water < .004f || !Hot ? 0 : Math.Clamp((Temperature - 82) / 16, 0, 1);
    public float Rim => Pot.Y + Tall; public float Surface => Pot.Y + Bottom + Water; public bool Hot { get; private set; }
    /// <summary>Grams of water, and of salt on 100 g of it.</summary>
    public float Grams => 520 * Water / Full; public float Seasoned => Water < .004f ? 0 : Salt / Grams * 100;
    public readonly List<Thing> Things = [];
    /// <summary>The height of the ground, the rock, the grate or the plate below a point.</summary>
    public Func<Vector3, float> Ground = _ => 0;
    /// <summary>Lumps of meat that are in the pot now, and their grams.</summary>
    public readonly HashSet<int> Potted = []; public float MeatGrams;
    public readonly Vector2 Leaves; private readonly float ground; private int beat; private float time, steam;

    public MeatLarder(MeatFire fire, MeatDish dish)
    {
        ground = fire.Ground; Leaves = new(-.345f, .335f); Pot = new(.300f, ground, .345f); int seed = 1;
        void Lay(Kind k, float x, float z, float yaw) => Things.Add(new(k, seed++) { At = new(Leaves.X + x, ground + .004f, Leaves.Y + z), Yaw = yaw });
        Lay(Kind.Shiitake, -.055f, -.045f, 0); Lay(Kind.Shiitake, .003f, -.060f, 1); Lay(Kind.Shiitake, -.030f, .008f, 2.2f); Lay(Kind.Maitake, .055f, -.010f, .4f); Lay(Kind.Nobiru, -.045f, .075f, .15f); Lay(Kind.Nobiru, -.012f, .108f, -.1f); Lay(Kind.Cress, .058f, .062f, .7f); Lay(Kind.Cress, .075f, .112f, 2.6f);
    }

    public bool InPot(Vector3 p, float room = 0) { float x = p.X - Pot.X, z = p.Z - Pot.Z, r = Inner + room; return x * x + z * z < r * r && p.Y > Pot.Y - .01f && p.Y < Rim + .05f; }
    public bool Inside(Thing t) => !t.Held && t.Eaten < 0 && InPot(t.At);
    /// <summary>How deep a point of a lump lies in the pot, and the way out. A lump in the pot is held by floor and wall; for all others the pot is a solid block.</summary>
    public (float Deep, Vector3 Way)? Under(Vector3 p, int piece)
    {
        if (p.Y >= Rim || p.Y < Pot.Y - .02f) return null; float x = p.X - Pot.X, z = p.Z - Pot.Z, r = MathF.Sqrt(x * x + z * z); if (r > Inner + .05f) return null; var way = r > 1e-5f ? new Vector3(x / r, 0, z / r) : Vector3.UnitX;
        if (Potted.Contains(piece)) { float low = Pot.Y + Bottom - p.Y, side = r - Inner; return low > 0 && low > side ? (low, Vector3.UnitY) : side > 0 ? (side, -way) : null; }
        float inside = Inner + Wall - r; if (inside <= 0) return null; float top = Rim - p.Y; return top < inside ? (top, Vector3.UnitY) : (inside, way);
    }

    /// <summary>One step in real time.</summary>
    public void Step(MeatFire fire, MeatSoft soft, MeatSmoke smoke, float dt)
    {
        time += dt; beat++; if (!PotHeld) { float low = PotFloor(); potFall += 9.81f * dt; float y = Math.Max(low, Pot.Y - potFall * dt); if (y <= low) potFall = 0; if (y != Pot.Y) Carry(soft, Pot with { Y = y }); }
        Hot = !PotHeld && fire.Strength > .2f && Vector2.Distance(new(Pot.X, Pot.Z), fire.NetMiddle) < .06f && Pot.Y > fire.Top - .01f;
        if (Hot) Temperature = Math.Min(100, Temperature + (130 - Temperature) * dt / 20 * fire.Strength * Math.Min(2, Full / Math.Max(.01f, Water))); else Temperature += (15 - Temperature) * dt / 240;
        float inside = MeatGrams / 200; foreach (var t in Things) if (Inside(t)) inside += Mushroom(t.What) ? .35f : .15f; if (Fizz > 0) { Flavour = Math.Min(1, Flavour + Fizz * inside * dt / 38); if (inside > 0) Boiled += Fizz * dt; Water = Math.Max(Full * .35f, Water - Fizz * dt * Full / 900); }
        for (steam += Math.Clamp((Temperature - 45) / 55, 0, 1) * (Hot ? 13 : 5) * dt * Math.Sign(Water); steam >= 1; steam--) { float a = Random.Shared.NextSingle() * MathF.Tau, r = Inner * .8f * MathF.Sqrt(Random.Shared.NextSingle()); smoke.Steam(new(Pot.X + MathF.Cos(a) * r, Surface + .004f, Pot.Z + MathF.Sin(a) * r), .13f + .15f * Fizz); }
        if (beat % 8 == 0) { foreach (var t in Things) t.Below = float.NegativeInfinity; float dug = soft.Holding ? .012f : .045f; /* what meat has come to lie on works its way out again */ soft.Below(ground, fire.Top + .16f, p => { foreach (var t in Things) if ((t.Held || p.Y < t.At.Y + dug) && MathF.Abs(p.X - t.At.X) < t.Wide * .6f && MathF.Abs(p.Z - t.At.Z) < t.Wide * .6f && !Inside(t)) t.Below = Math.Max(t.Below, p.Y); }); }
        for (int n = Things.Count - 1; n >= 0; n--)
        {
            var t = Things[n]; t.Roll += ((t.Over ? MathF.PI : 0) - t.Roll) * Math.Min(1, 9 * dt); if (t.Eaten >= 0) { if (++t.Eaten > 34) Things.RemoveAt(n); continue; } if (t.Held) continue;
            bool pot = InPot(t.At); float floor; t.Heat = 0;
            if (pot)
            {
                float x = t.At.X - Pot.X, z = t.At.Z - Pot.Z, r = MathF.Sqrt(x * x + z * z), most = Inner - t.Wide * .85f; if (r > most) { t.At.X = Pot.X + x / r * most; t.At.Z = Pot.Z + z / r * most; }
                floor = Math.Max(Pot.Y + Bottom, Surface - t.High * (.62f + .15f * t.Cooked)) + (Water > .01f ? .0012f * MathF.Sin(time * (2 + 5 * Fizz) + t.Seed * 2) * (1 + Fizz) : 0); if (Fizz > .1f) { t.At.X += MathF.Sin(time * 1.3f + t.Seed * 5) * .006f * Fizz * dt; t.At.Z += MathF.Cos(time * 1.1f + t.Seed * 3) * .006f * Fizz * dt; t.Yaw += MathF.Sin(time * .7f + t.Seed) * .25f * Fizz * dt; }
                if (t.At.Y < Surface + .01f && Water > .004f) { t.Wet = true; t.Heat = Math.Max(0, (Temperature - 60) / 40); if (Temperature > 65) t.Cooked = Math.Min(1, t.Cooked + (Temperature - 60) / 40 * dt / (Mushroom(t.What) ? 24 : 9)); }
            }
            else
            {
                floor = Math.Max(Ground(t.At), t.Below); float glow = t.At.Y - floor < .01f ? fire.At(t.At + new Vector3(0, .003f, 0), -Vector3.UnitY).Glow : 0;
                if (glow > .20f) { t.Heat = glow; t.Cooked = Math.Min(1, t.Cooked + glow * dt / (Mushroom(t.What) ? 11 : 6)); if (t.Cooked > .45f) t.Brown = Math.Min(2, t.Brown + glow * dt / (Mushroom(t.What) ? 25 : 16)); }
            }
            t.Fall += 9.81f * dt; t.At.Y -= t.Fall * dt; if (t.At.Y <= floor) { t.At.Y = pot || floor - t.At.Y < .004f ? floor : t.At.Y + Math.Min(floor - t.At.Y, .25f * dt); t.Fall = 0; }
            // Nothing lies in another thing.
            for (int m = 0; m < n; m++) { var o = Things[m]; if (o.Held || o.Eaten >= 0 || InPot(o.At) != pot || MathF.Abs(o.At.Y - t.At.Y) > .02f) continue; var d = new Vector2(t.At.X - o.At.X, t.At.Z - o.At.Z); float near = (t.Wide + o.Wide) * .86f, l = d.Length(); if (l >= near) continue; var push = (l > 1e-5f ? d / l : Vector2.UnitX) * Math.Min((near - l) / 2, .12f * dt); t.At += new Vector3(push.X, 0, push.Y); o.At -= new Vector3(push.X, 0, push.Y); }
            if (!pot && !PotHeld && new Vector2(t.At.X - Pot.X, t.At.Z - Pot.Z) is var side && side.Length() < Inner + t.Wide * .8f && t.At.Y < Rim) { var out2 = Vector2.Normalize(side + new Vector2(1e-5f, 0)) * (.2f * dt); t.At += new Vector3(out2.X, 0, out2.Y); }
        }
    }
    private float PotFloor() { float high = Ground(Pot); for (int n = 0; n < 8; n++) { var (s, c) = MathF.SinCos(n * MathF.PI / 4); high = Math.Max(high, Ground(Pot + new Vector3(c, 0, s) * (Inner * .85f))); } return high < ground + .004f ? ground + .007f /* over the litter */ : high; }
    public float PotFloorAt(Vector3 at) { var was = Pot; Pot = at; float y = PotFloor(); Pot = was; return y; }
    /// <summary>The pot goes somewhere, and all that is in it goes along.</summary>
    public void Carry(MeatSoft soft, Vector3 to) { var by = to - Pot; foreach (var t in Things) if (Inside(t)) t.At += by; foreach (int piece in Potted) soft.Shift(piece, by); Pot = to; }
    /// <summary>A spoon goes round once more: what floats turns about the middle.</summary>
    public void Stir(float by) { var (s, c) = MathF.SinCos(by); foreach (var t in Things) if (Inside(t)) { float x = t.At.X - Pot.X, z = t.At.Z - Pot.Z; t.At.X = Pot.X + c * x - s * z; t.At.Z = Pot.Z + s * x + c * z; t.Yaw -= by; } }
    /// <summary>Seconds until the water boils; less than 0 when it does not come to that. Strength: that of the fire.</summary>
    public float ToBoil(float strength) => !Hot || Water < .004f ? -1 : Temperature >= 98 ? 0 : 20 / Math.Max(.05f, strength * Math.Min(2, Full / Math.Max(.01f, Water))) * MathF.Log((130 - Temperature) / 32);
    /// <summary>Seconds a thing still needs to be good: soft in the pot, browned on the grate.</summary>
    public static float ToReady(Thing t, bool pot) { if (t.Heat < .05f) return -1; bool m = Mushroom(t.What); if (pot) return Math.Max(0, .9f - t.Cooked) * (m ? 24 : 9) / t.Heat; float soft = Math.Max(0, .9f - t.Cooked) * (m ? 11 : 6), brown = Math.Max(0, .45f - t.Cooked) * (m ? 11 : 6) + Math.Max(0, .35f - t.Brown) * (m ? 25 : 16); return Math.Max(soft, brown) / t.Heat; }
    /// <summary>Seconds until the broth is good.</summary>
    public float ToBroth() { float inside = MeatGrams / 200; foreach (var t in Things) if (Inside(t)) inside += Mushroom(t.What) ? .35f : .15f; return Flavour >= .56f ? 0 : inside <= 0 || Fizz <= .05f ? -1 : (.56f - Flavour) * 38 / (Fizz * inside); }
    public void Refill() { float was = Water / Full; Water = Full; Temperature = float.Lerp(15, Temperature, was); Flavour *= was; }

    /// <summary>The thing on a line of sight, and how far away it is.</summary>
    public (Thing Thing, float Far)? Pick(Vector3 eye, Vector3 way, float more = .006f)
    {
        (Thing, float)? best = null; float least = 9; foreach (var t in Things) { if (t.Held || t.Eaten >= 0) continue; var to = t.At + new Vector3(0, t.High * .45f, 0) - eye; float far = Vector3.Dot(to, way), off = (to - way * far).Length(); if (off < t.Wide * (t.What == Kind.Nobiru ? 1.7f : 1) + more && off / t.Wide < least) { least = off / t.Wide; best = (t, far); } } return best;
    }
    /// <summary>The thing a finger touches, by its drawn shape: a long leaf is as good a handle as the bulb. Off: metres beside it.</summary>
    public (Thing Thing, float Far, float Off)? Touch(Vector3 eye, Vector3 way, float finger = .012f)
    {
        (Thing, float, float)? best = null; float least = 9;
        foreach (var t in Things)
        {
            if (t.Held || t.Eaten >= 0 || t.Drawn is not { } drawn) continue; var to = t.At - eye; if ((to - way * Vector3.Dot(to, way)).Length() > .20f) continue; float off = 9, far = 0;
            foreach (var v in drawn.Mesh.Vertices) { to = Vector3.Transform(v.Position, drawn.World) - eye; float f = Vector3.Dot(to, way), o = (to - way * f).Length(); if (o < off - .003f || o < .005f && f < far) (off, far) = (o, f); }
            float cost = Math.Max(0, off - .005f) + far * .02f; if (off < finger && cost < least) { least = cost; best = (t, far, off); }
        }
        return best;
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
            for (int k = from; k < s.V.Count; k++) { int a = (k - from) % 11, b = (k - from) / 11; float vein = a == 5 ? 1 : b % 2 == 0 ? .55f : 0, old = MeatJuice.Patch(s.V[k].Position * 40 + new Vector3(seed), 1); s.C[k] = new(Vector3.Lerp(Vector3.Lerp(new(.085f, .120f, .030f), new(.23f, .150f, .055f), Math.Clamp(old * 1.6f - .3f + .15f * (n % 2), 0, 1)), new(.30f, .27f, .13f), .5f * vein), 1); }
        }
    }
    private ForwardMesh? pot, leaves; private uint[]? waterWay;
    private static Vector4 Tone(Vector3 a, Vector3 b, float t, float shade = 1) => new(Vector3.Max(Vector3.Lerp(a, b, Math.Clamp(t, 0, 1)) * shade, new(.004f)), 1);
    /// <summary>A round body turned from a profile that runs from below over the edge to the top.</summary>
    private static void Turned(CampShape s, int around, (float R, float Y)[] way, float kind, Func<float, float, float, Vector4> colour, Func<float, float>? oval = null, Vector3 at = default)
    {
        int from = s.V.Count; s.Smooth(around, way.Length - 1, (a, b) => { float turn = -a * MathF.Tau / around, r = Math.Max(way[b].R, .00001f) * (oval?.Invoke(turn) ?? 1); return at + new Vector3(MathF.Cos(turn) * r, way[b].Y, MathF.Sin(turn) * r); }, kind, Vector4.One, true);
        for (int n = from; n < s.V.Count; n++) { int a = (n - from) % (around + 1), b = (n - from) / (around + 1); s.C[n] = colour(b / (way.Length - 1f), a / (float)around, way[b].R); if (kind == 19) s.V[n] = s.V[n] with { Uv = new(19, way[b].Y) }; /* height above its own foot */ }
    }
    /// <summary>A thin blade that is seen from both sides.</summary>
    private static void Blade(CampShape s, int across, int down, Func<int, int, Vector3> at, float kind, Func<int, int, Vector4> colour)
    {
        for (int side = 0; side < 2; side++) { int from = s.V.Count, turned = side; s.Smooth(across, down, (a, b) => at(turned == 0 ? a : across - a, b) + new Vector3(0, turned * .0002f, 0), kind, Vector4.One, false); for (int n = from; n < s.V.Count; n++) { int a = (n - from) % (across + 1); s.C[n] = colour(turned == 0 ? a : across - a, (n - from) / (across + 1)); } }
    }
    private static ForwardMesh Shape(Thing t, string hash)
    {
        var s = new CampShape(); float done = t.Cooked, brown = Math.Clamp(t.Brown, 0, 1.2f), black = Math.Clamp(t.Brown - .9f, 0, 1), wet = t.Wet ? 1 : 0, shine = 18 + .5f * Math.Clamp(.72f - (t.What == Kind.Shiitake ? .14f : .28f) * done - .16f * wet + .3f * black, .16f, .9f); var r = new Random(t.Seed * 77); float R(float a, float b) => a + (b - a) * r.NextSingle();
        Vector4 Fry(Vector3 raw, Vector3 cooked, float where = 1, float shade = 1) { var c = Vector3.Lerp(raw, cooked, done); c = Vector3.Lerp(c, new(.150f, .055f, .016f), Math.Clamp(brown * .75f * where, 0, .85f)); c = Vector3.Lerp(c, new(.012f, .009f, .007f), Math.Clamp(black * where, 0, .95f)); return new(Vector3.Clamp(c * shade, new(.004f), Vector3.One), 1); }
        float Spot(Vector3 p) => MeatJuice.Patch(p + new Vector3(t.Seed * 3.1f), 1);
        // The star that a cook cuts into the cap: three strokes through the middle.
        static bool Star(float a, float r) { float turn = a * 6 - MathF.Round(a * 6); return MathF.Abs(turn) * MathF.Tau / 6 * r < .0017f; }
        if (t.What == Kind.Shiitake)
        {
            float k = 1 - .13f * done, wide = .0255f * k * (1 + .06f * MathF.Sin(t.Seed * 2.3f)), sag = .003f * done; float Oval(float a) => 1 + .035f * MathF.Sin(a * 2 + t.Seed) + .02f * MathF.Sin(a * 5 + t.Seed * 2);
            Turned(s, 14, [(.0001f, 0), (.0050f, .0006f), (.0056f, .004f), (.0046f, .012f), (.0052f, .021f)], shine + .1f, (b, a, _) => Fry(new(.58f, .47f, .32f), new(.42f, .28f, .14f), .5f, .75f + .35f * Spot(new(a * 9, b * 3, 0))), null, new(.001f, 0, -.001f));
            // Gills below, then over the rolled edge the brown skin, paler and flecked near the edge.
            Turned(s, 96, [(.0050f, .0205f), (wide * .55f, .0190f), (wide * .90f, .0172f - sag), (wide * .985f, .0168f - sag), (wide, .0188f - sag), (wide * .965f, .0225f - sag), (wide * .86f, .0265f - sag * .7f), (wide * .76f, .0285f - sag * .5f), (wide * .66f, .0300f - sag * .4f), (wide * .53f, .0312f), (wide * .40f, .0322f), (wide * .28f, .0327f), (wide * .18f, .0330f), (wide * .08f, .0332f), (.0001f, .0332f)], shine, (b, a, r) =>
            {
                if (b < .28f) return Fry(new(.66f, .56f, .40f), new(.44f, .30f, .15f), .8f, (int)MathF.Round(a * 96) % 2 == 0 ? .62f : 1); float edge = 1 - b, fleck = MathF.Max(0, Spot(new(MathF.Cos(a * MathF.Tau) * 26 * edge, MathF.Sin(a * MathF.Tau) * 26 * edge, 4)) - .60f) * 5;
                return Fry(r < wide * .74f && Star(a, r) ? new(.70f, .58f, .40f) : Vector3.Lerp(Vector3.Lerp(new(.330f, .175f, .085f), new(.210f, .104f, .048f), (b - .4f) * 1.7f), new(.55f, .42f, .27f), Math.Clamp(fleck * (edge > .12f ? .8f : .25f), 0, .8f)), r < wide * .74f && Star(a, r) ? new(.46f, .30f, .14f) : new(.185f, .088f, .036f), .7f, .85f + .3f * Spot(new(a * 30, b * 12, 1)));
            }, Oval);
        }
        else if (t.What == Kind.Maitake)
        {
            float k = 1 - .16f * done; s.Stone(new(0, .009f, 0), new Vector3(.013f, .010f, .012f) * k, t.Seed, 2, 12); for (int n = 0; n < s.V.Count; n++) { s.V[n] = s.V[n] with { Uv = new(shine, 0) }; s.C[n] = Fry(new(.62f, .54f, .43f), new(.40f, .27f, .15f), .6f); }
            // Fans that overlap like tiles: grey-brown, their thin edges pale.
            for (int n = 0; n < 24; n++)
            {
                float turn = n * 2.4f + R(-.2f, .2f), up = n / 24f, long1 = R(.018f, .024f) * k * (1.05f - .25f * up), rise = float.Lerp(.05f, 1.05f, up), open = R(.75f, 1.05f), wave = R(0, 6), tilt = R(-.25f, .25f); var o = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); var side = new Vector3(-o.Z, tilt, o.X); var foot = new Vector3(0, .006f + .012f * up, 0) + o * (.007f * (1 - up));
                float shade = R(.8f, 1.15f); Blade(s, 8, 5, (a, b) => { float f = b / 5f, w = (a / 4f - 1) * open; var way = Vector3.Normalize(o * MathF.Cos(w) + side * MathF.Sin(w)); float l = long1 * f * (1 + .07f * MathF.Sin(w * 7 + wave)); return foot + way * (l * MathF.Cos(rise * .8f)) + new Vector3(0, l * MathF.Sin(rise * .8f) + .0022f * f * MathF.Sin(w * 6 + wave) - .005f * f * f * (1 + done), 0); }, shine, (a, b) => Fry(Vector3.Lerp(Vector3.Lerp(new(.60f, .52f, .42f), new(.215f, .160f, .118f), Math.Clamp(b / 3f, 0, 1)), new(.52f, .43f, .33f), b == 5 ? .75f : 0), new(.150f, .085f, .042f), b >= 4 ? 1.25f : .6f, shade * (a % 2 == 0 ? .90f : 1.05f)));
            }
        }
        else if (t.What == Kind.Nobiru)
        {
            // Wild chives: small white bulbs with fine roots, long thin leaves in a loose bundle.
            for (int n = 0; n < 6; n++)
            {
                float z = (n - 2.5f) * .0085f + R(-.002f, .002f), x = -.062f + R(-.008f, .008f), size = R(.0052f, .0068f), y = size * .8f + (n % 2) * .0035f * (1 - .5f * done); int from = s.V.Count; s.Stone(new(x, y, z), new(size * 1.25f, size * .92f, size), t.Seed + n, 2, 14); for (int v = from; v < s.V.Count; v++) { float along = (s.V[v].Position.X - x) / size; s.V[v] = s.V[v] with { Uv = new(shine - .08f, 0) }; s.C[v] = Fry(Vector3.Lerp(new(.82f, .79f, .68f), new(.55f, .62f, .34f), along * .6f - .1f), new(.72f, .60f, .34f), .9f); }
                for (int m = 0; m < 4; m++) s.Rod(new(x - size, y, z), new(x - size - R(.006f, .012f), .001f + R(0, .003f), z + R(-.005f, .005f)), .00028f, 4, 18.4f, 0, 2, m, default, .5f, Fry(new(.42f, .34f, .22f), new(.25f, .15f, .08f)));
                for (int m = 0; m < 2; m++) { float l = R(.105f, .150f), bend = R(-.018f, .018f); s.Rod(new(x + size * .8f, y, z), new(x + l, .0025f + R(0, .010f) * (1 - done), z * .55f + bend), .00125f + .0004f * r.NextSingle(), 6, shine, .1f, 9, n * 3 + m, new(0, R(.002f, .012f) * (1 - .9f * done), bend * -.9f), .75f, Fry(Vector3.Lerp(new(.150f, .345f, .070f), new(.250f, .470f, .130f), r.NextSingle()), new(.150f, .270f, .045f), .8f)); }
            }
        }
        else
        {
            float down = 1 - .62f * done; for (int n = 0; n < 6; n++)
            {
                float turn = R(-.55f, .55f), l = R(.056f, .074f), y0 = .003f + n * .0022f * down; var o = new Vector3(MathF.Cos(turn), 0, MathF.Sin(turn)); var from = new Vector3(-.034f + R(-.006f, .006f), y0, R(-.010f, .010f)); var to = from + o * l + new Vector3(0, R(.004f, .013f) * down, 0); s.Rod(from, to, .0013f, 7, shine, .1f, 6, n, new(0, .004f * down, 0), .4f, Fry(new(.250f, .370f, .130f), new(.190f, .260f, .070f), .8f));
                for (int m = 0; m < 9; m++)
                {
                    float f = .22f + m * .098f, wide = (m == 8 ? .0100f : R(.0062f, .0088f)) * (1 - .15f * done), side = m == 8 ? 0 : (m % 2 * 2 - 1) * R(.8f, 1.3f); var way = Vector3.Normalize(Vector3.Transform(o, Quaternion.CreateFromAxisAngle(Vector3.UnitY, side)) + new Vector3(0, R(-.05f, .5f) * down, 0)); var across = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, way) + new Vector3(0, R(-.4f, .4f) * down, 0)); var foot = Vector3.Lerp(from, to, f) + new Vector3(0, .004f * down * 4 * f * (1 - f), 0) + way * .003f; float shade = R(.75f, 1.2f), cup = R(.1f, .4f);
                    Blade(s, 6, 6, (a, b) => { float g = b / 6f, w = (a / 3f - 1) * MathF.Sqrt(Math.Max(0, 1 - (2 * g - 1) * (2 * g - 1))); return foot + way * (wide * 2 * g) + across * (wide * w) + new Vector3(0, wide * cup * (w * w - .5f * g * g) * (1 + done), 0); }, shine - .05f, (a, b) => Fry(Vector3.Lerp(new(.105f, .290f, .050f), new(.260f, .460f, .130f), a == 3 ? .8f : .15f), new(.120f, .235f, .038f), .9f, shade));
                }
            }
        }
        return s.Mesh("find-" + t.Seed, hash);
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
            int key = (int)(t.Cooked * 12) + 16 * (int)(t.Brown * 10) + (t.Wet ? 1024 : 0); if (t.Mesh is null || key != t.Key) (t.Mesh, t.Key, t.Bent) = (Shape(t, hash), key, null); if (t.Eaten < 0 && !t.Held && !Mushroom(t.What) && InPot(t.At)) { var curled = Curl(t); t.Drawn = curled; yield return curled; continue; }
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
        var v = new ForwardVertex[(rings + 1) * (around + 1)]; float clock = 4 * ((int)(time * 60) & 2047) + 1.2f + (Fizz > 0 ? -.98f * Fizz : .9f * Math.Clamp((Temperature - 40) / 45, 0, 1)) /* warm, but not boiling yet */; for (int b = 0; b <= rings; b++) for (int a = 0; a <= around; a++) { var (s, c) = MathF.SinCos(-(a % around) * MathF.Tau / around); float r = Inner * b / rings; v[b * (around + 1) + a] = new(new(Pot.X + c * r, Surface, Pot.Z + s * r), Vector3.Normalize(new(c * r / Inner, 1, s * r / Inner)) /* the place in the pot */, new(10 + MathF.Round(Water * 1000) + .9f * Flavour, clock)); }
        return new("broth", v, waterWay, hash, "MeatLarder");
    }
}
