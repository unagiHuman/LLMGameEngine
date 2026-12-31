using System.Numerics;

namespace MeatVolumePrototype;

public enum Doneness { Raw, Rare, MediumRare, Medium, WellDone }

/// <summary>
/// What one mouthful was like. Core: the highest temperature its coolest quarter ever reached, which is what doneness means to a cook.
/// Crust: how brown its outside is, in the units of <see cref="MeatHeat.Brown"/>. Charred: the share of the outside that is black.
/// Salt: grams on 100 g, or null where no salt is at hand; only then do salt and the cut count. Fibre: millimetres that the usual fibre runs on inside the mouthful;
/// a slice cut thin across the grain has short ones, and short fibres fall apart between the teeth.
/// </summary>
public readonly record struct Taste(float Grams, float Core, float Crust, float Charred, float Juice, float? Salt = null, float Fibre = 0, float Miso = 0, float Sansho = 0)
{
    public const float Bland = .25f, Salty = 1.6f, Short = 15, Long = 30;
    public bool Unsalted => Salt < Bland; public bool TooSalty => Salt > Salty; public bool Tender => Salt is not null && Fibre < Short;
    public string Seasoning => Salt is null ? "" : Unsalted ? "塩が足りない" : TooSalty ? "塩が多すぎる" : "塩はちょうどいい";
    // Between the temperatures that steak charts give: rare about 50, medium rare 55 to 57, medium 60 to 63, well done from 71.
    public Doneness Doneness => Core < 45 ? Doneness.Raw : Core < 54 ? Doneness.Rare : Core < 59 ? Doneness.MediumRare : Core < 67 ? Doneness.Medium : Doneness.WellDone;
    public bool Burnt => Charred > .35f;
    public bool Browned => Crust > .22f;
    /// <summary>0 to 3. Lean venison is best a little red inside, with a browned outside.</summary>
    public int Stars => Burnt || Doneness == Doneness.Raw ? 0 : Math.Max(1, Math.Min(Unsalted ? 2 : 3, (Doneness switch { Doneness.MediumRare => 3, Doneness.WellDone => 1, _ => 2 }) - (Browned ? 0 : 1) + (Tender ? 1 : 0)) - (TooSalty ? 1 : 0));
    /// <summary>What the eater says, without marks and without advice.</summary>
    public string Feel => TooSalty ? "しょっぱい！" : (Burnt ? "苦っ……。炭の味がする" : Doneness switch
    {
        Doneness.Raw => Browned ? "外はカリッ。中はひんやり" : "ぐにぐにする。生の味だ", _ when !Browned => "やわらかい。やさしい味",
        Doneness.Rare => "しっとり。赤身の味が濃い", Doneness.MediumRare => "うまい！　肉汁があふれる", Doneness.Medium => "香ばしい。かむほど味が出る", _ => "かたい。あごが疲れる"
    }) + (Salt >= Bland ? "　塩がきいてる" : "");
    public string Title => Burnt ? "黒こげ" : Doneness switch { Doneness.Raw => "生焼け", Doneness.Rare => "レア", Doneness.MediumRare => "ミディアムレア", Doneness.Medium => "ミディアム", _ => "ウェルダン" };
    public string Words => Salt is null || Burnt || Doneness == Doneness.Raw || !Browned && !TooSalty ? Plain : TooSalty ? "しょっぱい……。塩をかけすぎた" : Unsalted ? Tender ? "やわらかい。塩があれば、もっとうまい" : "塩があれば、もっとうまい"
        : Doneness == Doneness.WellDone ? Tender ? "焼きすぎたが、薄く切ったので食べやすい" : "塩はちょうどいい。焼きすぎて、少しかたい" : Tender ? "うまい！　肉がほどけて、塩が甘みを引き出す" : Stars == 3 ? "うまい！　塩が肉の味を引き立てる" : "塩はちょうどいい。薄く切れば、もっとやわらかい";
    private string Plain => Burnt ? "苦い……。火に当てすぎた" : Doneness switch
    {
        Doneness.Raw => Browned ? "外は香ばしいのに、中が冷たい" : "まだ冷たい。もっと焼こう", _ when !Browned => "やわらかい。焼き目がつけば、もっとうまい",
        Doneness.Rare => "しっとり。赤身の味が濃い", Doneness.MediumRare => "うまい！　肉汁があふれる", Doneness.Medium => "香ばしくて、かみごたえがある", _ => "かたい。少し焼きすぎた"
    };

    /// <summary>What cost these mouthfuls the most stars, and what to do about it; empty when nothing did.</summary>
    public static string Why(IReadOnlyList<Taste> all)
    {
        all = [.. all.Where(t => t.Stars < 3)]; if (all.Count == 0) return ""; // a mouthful that lost nothing is not blamed
        var best = new Taste(10, 56, .5f, 0, 1, .8f, 20);
        var faults = new (Func<Taste, bool> Has, Func<Taste, Taste> Mended, Func<Taste, Taste> Alone, string Name, string Advice)[]
        {
            (t => t.Burnt, t => t with { Charred = 0 }, t => best with { Charred = t.Charred }, "黒こげ", "火から離して焼こう"),
            (t => t.Doneness == Doneness.Raw, t => t with { Core = 56 }, t => best with { Core = t.Core }, "生焼け", "中まで温めよう"),
            (t => t.TooSalty, t => t with { Salt = .8f }, t => best with { Salt = t.Salt }, "塩のかけすぎ", "塩は少しずつ振ろう"),
            (t => t.Unsalted, t => t with { Salt = .8f }, t => best with { Salt = t.Salt }, "塩不足", "全体に振ろう"),
            (t => !t.Browned, t => t with { Crust = .5f }, t => best with { Crust = t.Crust }, "焼き目不足", "火に近づけて回そう"),
            (t => t.Doneness == Doneness.WellDone, t => t with { Core = 56 }, t => best with { Core = t.Core }, "焼きすぎ", "早めに火から離そう"),
            (t => t.Salt is not null && t.Doneness == Doneness.Medium && !t.Tender, t => t with { Fibre = 10 }, t => best with { Core = t.Core }, "厚くてかため", "薄く切ろう"),
            (t => t.Doneness == Doneness.Medium, t => t with { Core = 56 }, t => best with { Core = t.Core }, "少し焼きすぎ", "早めに火から離そう"),
            (t => t.Doneness == Doneness.Rare, t => t with { Core = 56 }, t => best with { Core = t.Core }, "レア", "もう少し焼こう"),
        };
        // Stars won back if only this were mended; where two faults hide each other, what this one costs alone decides.
        var (fault, cost) = faults.Select(f => (f, all.Where(f.Has).Sum(t => t.Grams * (f.Mended(t).Stars - t.Stars + .1f * (3 - f.Alone(t).Stars))))).MaxBy(x => x.Item2);
        return cost <= 0 ? "" : $"★が減った理由：{all.Where(fault.Has).Sum(t => t.Grams):F0} g が{fault.Name}。{fault.Advice}";
    }

    /// <summary>Call before the grains are taken out.</summary>
    internal static Taste Of(IReadOnlyList<int> grains, MeatVolume volume, MeatHeat heat, MeatDish? dish = null)
    {
        if (volume.Ribs) grains = [.. grains.Where(i => !volume.IsBone(i))]; if (grains.Count == 0) return default; var peak = grains.Select(i => heat.Peak[i]).Order().Take(Math.Max(1, grains.Count / 4)).Average(); double brown = 0, black = 0, water = 0; int skin = 0;
        foreach (int i in grains)
        {
            water += heat.Water[i]; bool open = false; for (int axis = 0; axis < 3; axis++) { int s = volume.Step(axis); open |= !volume.Linked(i, axis) || !volume.Linked(i - s, axis); }
            if (open) { skin++; brown += Math.Min(heat.Brown[i], 3); if (heat.Brown[i] > 2.6f) black++; /* where the drawn crust is half way to black */ }
        }
        double side = volume.H; float weight = (float)(grains.Count * side * side * side * 1.06e6); var mouth = grains.ToHashSet(); double run = 0; int step = volume.Step(0);
        foreach (int i in grains) { if (mouth.Contains(i - step) && volume.Linked(i - step, 0)) continue; int n = 1; for (int j = i; volume.Linked(j, 0) && mouth.Contains(j + step); j += step) n++; run += (double)n * n; } // fibres run along x
        return new((float)(grains.Count * side * side * side * 1.06e6), peak, skin > 0 ? (float)(brown / skin) : 0, skin > 0 ? (float)(black / skin) : 0, (float)(water / grains.Count), dish is null ? null : dish.SaltOn(mouth) / weight * 100, (float)(run / grains.Count * side * 1000), (dish?.On(mouth, Season.Miso) ?? 0) / weight * 100, (dish?.On(mouth, Season.Sansho) ?? 0) / weight * 100);
    }
}

/// <summary>
/// Eating with the hands. The lump comes up to the mouth, just below the eyes; the teeth close, the mouthful is torn off, and what is left moves back
/// so that the bitten edge can be seen. The camera never moves. <see cref="Step"/> belongs to the meat's own steps. <see cref="Bite"/> changes the
/// meat's structure, so, like a cut, it runs between them.
/// </summary>
public sealed class MeatMeal(MeatVolume volume, MeatSoft soft, MeatHeat heat)
{
    /// <summary>Meat on this stick is lifted by the stick.</summary>
    public MeatSpit[] Spits = []; private MeatSpit? Spit;
    /// <summary>Where salt is at hand.</summary>
    public MeatDish? Dish; private bool stick; private Quaternion raised = Quaternion.Identity, stickTurn = Quaternion.Identity;
    private Vector3 Grip => stick ? Spit!.At : soft.Hand; private Quaternion GripTurn => stick ? stickTurn : soft.HandTurn;
    private void Move(Vector3 to, Quaternion turn) { if (stick) { Spit!.At = to; stickTurn = turn; Spit.Lift = turn * raised; } else { soft.MoveHand(to); soft.TurnHand(turn); } }
    private void Free() { if (stick) { Spit!.Held = false; stick = false; } else soft.Release(); }

    /// <summary>Half the width and the depth of a hearty bite, and half of how far the mouth opens. Metres.</summary>
    public const float Wide = .029f, Deep = .030f, Open = .021f;
    /// <summary>Kilograms: more than this is not lifted to the mouth. Grams: less than this goes in whole.</summary>
    public const float Heaviest = .65f, Morsel = 34;
    public const int Closing = 9, Tearing = 10, Settling = 34, Seen = 150, Lowering = 50; private const float Lean = .42f, Shown = .10f; // how far the near edge is raised: at the teeth, and afterwards so that the bite's curve shows

    private const int Raising = 44; private const float Clear = .018f; private static float Smooth(float x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); } // steps; metres above the straight way
    private enum Phase { None, Lift, Close, Due, Tear, Settle, Show, Lower }
    private Phase phase; private int tick, length, hold; private Vector3 fromHand, toHand, home, eye, forward, up, towards, side; private Quaternion fromTurn, toTurn; private float leaning, now; private bool again; // the lean when the grip was taken, and the present one
    public bool Active => phase != Phase.None;
    /// <summary>The teeth have closed: call <see cref="Bite"/> before the next step.</summary>
    public bool Due => phase == Phase.Due;
    public Taste? Last { get; private set; }
    public int Bites { get; private set; }
    /// <summary>Steps since the last bite, for the words and the sound of chewing.</summary>
    public int Since { get; private set; } = int.MaxValue / 2;
    public bool Finished { get; private set; }

    public enum Answer { Yes, Nothing, TooBig }

    /// <summary>Brings the lump of this grain to the mouth, or takes the next bite of the one in the hand. Moved: how far it was carried already, so that it goes back to where it lay.</summary>
    public Answer Begin(int grain, Vector3 eye, Vector3 target, Vector3 moved = default)
    {
        if (Active) { if (phase is Phase.Show or Phase.Lower) Next(); else again = true; return Answer.Yes; }
        int piece = soft.PieceOf(grain); if (piece < 0) return Answer.Nothing; var own = Own(piece); if (Kilograms(own.Count) > Heaviest) return Answer.TooBig;
        (this.eye, forward) = (eye, Vector3.Normalize(target - eye)); side = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY)); up = Vector3.Cross(side, forward); towards = Vector3.Normalize(-(forward with { Y = 0 })); leaning = now = 0;
        Finished = false; if (!Hold(own)) return Answer.Nothing; home = Grip - moved; ToMouth(own, Raising); return Answer.Yes;
    }

    /// <summary>Lets go of the lump where it is.</summary>
    public void Stop() { if (Active) Free(); phase = Phase.None; again = false; }

    private static float Kilograms(int grains, double h) => (float)(grains * h * h * h * 1060); private float Kilograms(int grains) => Kilograms(grains, volume.H);
    private List<int> Own(int piece) { var own = new List<int>(); for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && soft.PieceOf(i) == piece) own.Add(i); return own; }

    /// <summary>A wide grip behind the middle, away from the teeth.</summary>
    private bool Hold(List<int> own)
    {
        Vector3 mean = default; foreach (int i in own) mean += soft.At(i); mean /= own.Count; float back = own.Max(i => Vector3.Dot(mean - soft.At(i), towards)); var want = mean - towards * back * .35f;
        if (Spits.FirstOrDefault(s => s.Carries(soft.PieceOf(own[0]))) is { } on) Spit = on; else if (!stick) Spit = null;
        if (Spit?.Carries(soft.PieceOf(own[0])) == true) { hold = Spit.Near(soft.PieceOf(own[0]), want); stick = Spit.Held = true; raised = Spit.Lift; stickTurn = Quaternion.Identity; return true; } if (stick) Free(); hold = own.MinBy(i => Vector3.DistanceSquared(soft.At(i), want)); return soft.Grab(soft.At(hold), hold, .045f);
    }

    /// <summary>Where the teeth meet the lump: the edge nearest to the eater, rather in the middle than at the side.</summary>
    private Vector3 Edge(List<int> own)
    {
        Vector3 mean = default; foreach (int i in own) mean += soft.At(i); mean /= own.Count; var best = own.MaxBy(i => { var p = soft.At(i) - mean; return Vector3.Dot(p, towards) - .3f * MathF.Abs(Vector3.Dot(p, side)); }); var tip = soft.At(best);
        // Halfway between the upper and the lower side there.
        float low = float.MaxValue, high = float.MinValue; foreach (int i in own) { var p = soft.At(i) - tip; if (MathF.Abs(Vector3.Dot(p, side)) > .008f || Vector3.Dot(p, towards) < -.014f) continue; low = Math.Min(low, p.Y); high = Math.Max(high, p.Y); } return tip + new Vector3(0, (low + high) / 2, 0);
    }

    private void Go(Phase next, int steps, Vector3 hand, float lean, float twist = 0)
    {
        (phase, tick, length, fromHand, fromTurn) = (next, 0, steps, Grip, GripTurn); toHand = hand; toTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, twist) * Quaternion.CreateFromAxisAngle(Vector3.Cross(towards, Vector3.UnitY), lean - leaning);
    }
    private void ToMouth(List<int> own, int steps) { Go(Phase.Lift, steps, Place(own, eye + forward * .225f - up * .040f, Lean, now), Lean); now = Lean; }
    /// <summary>The hand's place that brings the biting edge to a point while the lump leans.</summary>
    private Vector3 Place(List<int> own, Vector3 point, float lean, float now) { var arm = Edge(own) - Grip; return point - Vector3.Transform(arm, Quaternion.CreateFromAxisAngle(Vector3.Cross(towards, Vector3.UnitY), lean - now)); }

    /// <summary>One step of the hand. Call before the meat's own step.</summary>
    public void Step()
    {
        if (Since < int.MaxValue / 2) Since++; if (phase is Phase.None or Phase.Due) return; if (stick ? !Spit!.Loaded : !soft.Holding) { Free(); phase = Phase.None; again = false; return; }
        tick++; float t = Math.Clamp(tick / (float)length, 0, 1), s = phase == Phase.Tear ? 1 - (1 - t) * (1 - t) : t * t * (3 - 2 * t); var hand = Vector3.Lerp(fromHand, toHand, s);
        // Off the plate first and only then to the eater, and back the same way: drawn straight along, it swept the piece before it off the plate.
        if (!stick && (phase == Phase.Lift && length == Raising || phase == Phase.Lower))
        {
            float way = phase == Phase.Lift ? t : 1 - t, high = Smooth(way / .5f), far = Smooth((way - .28f) / .72f); if (phase == Phase.Lower) (high, far) = (1 - high, 1 - far);
            hand = Vector3.Lerp(fromHand, toHand, far) with { Y = float.Lerp(fromHand.Y, toHand.Y, high) + Clear * MathF.Sin(MathF.PI * Smooth(way)) };
        }
        Move(hand, Quaternion.Slerp(fromTurn, toTurn, s)); if (tick < length) return;
        switch (phase)
        {
            case Phase.Lift: Go(Phase.Close, Closing, toHand - forward * .012f, Lean); toTurn = fromTurn; break;
            case Phase.Close: phase = Phase.Due; break;
            case Phase.Tear: Go(Phase.Settle, Settling, afterwards, Shown); now = Shown; break;
            case Phase.Settle: Go(Phase.Show, Seen, toHand, Shown); toTurn = fromTurn; break;
            case Phase.Show: Down(); break;
            case Phase.Lower: Free(); phase = Phase.None; again = false; break;
        }
        if (phase == Phase.Show && again) Next();
    }
    private Vector3 afterwards;
    private void Next() { again = false; ToMouth(Own(soft.PieceOf(hold)), 20); }
    private void Down() { var to = stick ? home : home + new Vector3(0, .012f, 0); Go(Phase.Lower, Lowering, to, 0); }

    /// <summary>Closes the teeth. Returns what the mouthful was like, or null when nothing was between them.</summary>
    public Taste? Bite()
    {
        if (!Due) return null; int piece = soft.PieceOf(hold); if (piece < 0) { Stop(); return null; } var own = Own(piece); var field = new float[volume.Inside.Length]; Array.Fill(field, float.NaN);
        var lean = Quaternion.CreateFromAxisAngle(Vector3.Cross(towards, Vector3.UnitY), Lean); Vector3 inward = -Vector3.Transform(towards, lean), over = Vector3.Transform(Vector3.UnitY, lean), tip = Edge(own);
        float half = .004f; foreach (int i in own) { var p = soft.At(i) - tip; if (MathF.Abs(Vector3.Dot(p, side)) < Wide && Vector3.Dot(p, inward) < Deep) half = Math.Max(half, MathF.Abs(Vector3.Dot(p, over))); } float open = stick ? .032f : Open; /* a roast on a stick is bitten right down to the wood */ half = Math.Min(half, open);
        Parallel.For(0, (own.Count + 1023) / 1024, part => { for (int n = part * 1024; n < Math.Min(own.Count, part * 1024 + 1024); n++) field[own[n]] = Mouth(own[n], soft.At(own[n]) - tip); });
        var taken = own.Where(i => field[i] < 0).ToList(); bool all = (own.Count - taken.Count) * (Kilograms(1) * 1000) < Morsel; if (all) { taken = own; foreach (int i in own) field[i] = -1; }
        if (taken.Count == 0) { Stop(); return null; }
        var taste = Taste.Of(taken, volume, heat, Dish); soft.Bite(own, field); heat.Bitten = true; Last = taste; Bites++; Since = 0; Finished = all; again = false; if (all) { if (stick) Free(); phase = Phase.None; return taste; }
        // What hangs together with the grip stays in the hand; a scrap torn loose falls.
        if (soft.PieceOf(hold) < 0) hold = own.FirstOrDefault(i => volume.Inside[i], -1); if (hold < 0) { if (stick) Free(); phase = Phase.None; return taste; } var rest = Own(soft.PieceOf(hold)); if (!Hold(rest)) { phase = Phase.None; return taste; } leaning = Lean;
        // The head pulls one way and the hand the other, with a twist.
        var grip = Grip; Vector3 middle = default; foreach (int i in rest) middle += soft.At(i); middle /= rest.Count; // the lump, not its nearest corner, comes to the middle of the picture
        afterwards = Place(rest, eye + forward * .235f + up * .002f, Shown, Lean) + side * Vector3.Dot(Edge(rest) - middle, side); Go(Phase.Tear, Tearing, grip + forward * .050f - up * .012f, Lean, Bites % 2 == 0 ? .16f : -.16f); return taste;

        // Negative inside the mouthful. Metres, roughly.
        float Mouth(int grain, Vector3 p)
        {
            float across = Vector3.Dot(p, side), into = Math.Max(0, Vector3.Dot(p, inward)), high = Vector3.Dot(p, over), x = across / Wide, y = into / Deep, f = (MathF.Sqrt(x * x + y * y) - 1) * Deep;
            // The front teeth leave a row of shallow hollows at both sides; between them the meat does not part cleanly but tears, and fibres stay behind.
            float near = Math.Clamp(MathF.Abs(high) / half, 0, 1); near *= near; float along = MathF.Atan2(x, Math.Max(y, 1e-3f)) * .028f; f -= .0013f * near * (MathF.Abs(MathF.Cos(MathF.PI * along / .0085f)) - .4f);
            float tuft = Fray(volume.Position(grain % volume.Nx, grain / volume.Nx % volume.Ny, grain / (volume.Nx * volume.Ny)).ToVector3()); f += (1 - near) * (.0022f + .0030f * tuft) + near * .0008f * tuft;
            return Math.Max(f, MathF.Abs(high) - open);
        }
    }

    /// <summary>-1 to 1: bundles of fibres, about 4 mm thick, that part at different places. Fibres run along x.</summary>
    private static float Fray(Vector3 p)
    {
        float Layer(float across, float along, int seed)
        {
            float x = p.X / along, y = p.Y / across, z = p.Z / across; int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y), k = (int)MathF.Floor(z); x -= i; y -= j; z -= k; x = x * x * (3 - 2 * x); y = y * y * (3 - 2 * y); z = z * z * (3 - 2 * z); float sum = 0;
            for (int n = 0; n < 8; n++) sum += Chance(i + (n & 1), j + (n >> 1 & 1), k + (n >> 2), seed) * ((n & 1) == 1 ? x : 1 - x) * ((n >> 1 & 1) == 1 ? y : 1 - y) * (n >> 2 == 1 ? z : 1 - z); return sum;
        }
        return .65f * Layer(.0062f, .030f, 1) + .45f * Layer(.0036f, .020f, 2);
    }
    private static float Chance(int a, int b, int c, int d) { uint h = (uint)(a * 374761393 + b * 668265263 + c * 1274126177 + d * 1103515245); h = (h ^ h >> 13) * 1274126177; return ((h ^ h >> 16) & 0xffff) / 32767.5f - 1; }
}
