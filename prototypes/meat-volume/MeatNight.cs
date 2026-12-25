using System.Numerics;

namespace MeatVolumePrototype;

/// <summary>
/// One evening at the camp, from the cold wood to the last bite. It only watches the meat, the hide and the fire and says what could be done next;
/// nothing is locked, so a player may skin the leg before making the fire, or cut a slice through a small opening in the hide.
/// </summary>
internal sealed class MeatNight(MeatVolume volume, MeatSoft soft, MeatScene scene, MeatMeal meal)
{
    public enum Aim { Title, Fire, Hide, Meat, Grill, Eat, Plate }
    public static readonly string[] Steps = ["火", "皮", "肉", "焼く", "食べる"], Served = ["火", "皮", "肉", "焼く", "盛る", "食べる"];
    private readonly MeatDish? dish = scene.Dish;
    /// <summary>The meat lies on the wooden plate and is looked at there. Tasting: it is laid out as the player wanted and is being eaten.</summary>
    public bool Serving => dish is { Out: true } && !Near && !Board; public bool Tasting { get; private set; }
    /// <summary>Lumps on the plate; seconds since the meat came from the fire.</summary>
    public int OnDish { get; private set; } public float Rest { get; private set; } private bool divided;
    /// <summary>Salt on the meat of the plate, grams on 100 g.</summary>
    public float Salted { get; private set; }
    /// <summary>The plate as it was when the eating began.</summary>
    public Engine.Rendering.Texture2DAsset? Photo { get; set; }
    public void Serve() { if (dish is null) return; dish.Out = serving = true; Rest = 0; Board = Tasting = divided = false; looked = 0; }
    public void StartEating() { Tasting = true; looked = 0; }
    /// <summary>Grams: a smaller scrap does not count as a piece of meat for the fire.</summary>
    public const float Portion = 40;
    private const int Every = 7; private readonly float gram = (float)(volume.H * volume.H * volume.H * 1.06e6); private readonly int whole = scene.Skin?.Points ?? 0;
    private readonly HashSet<int> freed = []; private readonly List<(Taste Taste, string Name)> eaten = []; private int looked; private bool open;
    /// <summary>Points of the hide that the blade has doubled: how long the cut is.</summary>
    public int Slit => (scene.Skin?.Points ?? 0) - whole;
    /// <summary>A piece lies over the fire and is watched from close by. The player can stay at the board instead.</summary>
    public bool Near => frying && !Board && !serving; private bool serving; private MeatSpit? spit => scene.Spit;
    /// <summary>What the eye is on: 0 the fire, 1 the rock, 2 the plate.</summary>
    public void Look(int at) { Board = at == 1; serving = at == 2; }
    /// <summary>Meat on sticks at the fire, and the core of each stick's next mouthful, 0 without meat there.</summary>
    public int Roasting { get; private set; } public float[] Cores { get; } = new float[Math.Max(1, scene.Spits.Length)]; private int roasts, still; private HashSet<int> ready = []; private readonly bool[] called = new bool[Math.Max(1, scene.Spits.Length)];
    /// <summary>The meat on this stick is worth eating.</summary>
    public bool Ready(MeatSpit on) => called[Array.IndexOf(scene.Spits, on)] || ready.Any(on.Carries);
    public bool Frying => frying;
    /// <summary>The largest lump on the grate: one of its grains or -1, where it lies, its core, and its coldest and warmest mouthful.</summary>
    public int NetGrain { get; private set; } = -1; public Vector3 NetAt { get; private set; } public float NetCore { get; private set; } public (float Cold, float Warm) NetSpan { get; private set; } public bool NetReady { get; private set; }
    public bool Board { get; set; }
    private bool frying; private int lately; private Vector3 over;
    /// <summary>The blade is still on its way.</summary>
    public bool Cutting { get; set; }
    /// <summary>The hide was opened far enough to be drawn off.</summary>
    public bool Open => open;
    /// <summary>The knife is in the hand: every drag cuts, wherever it begins.</summary>
    public bool Armed { get; set; }
    /// <summary>Degrees in the coolest part of what is over the fire, or 0 without meat there. On the stick: of the mouthful that would be bitten now.</summary>
    /// <summary>A grain of a loose lump that lies in the fire or beside the rock, or -1; and whether it lies in the fire.</summary>
    public (int Grain, bool Fire) Astray { get; private set; } = (-1, false);
    public float Heart { get; private set; }
    /// <summary>Of the meat on each stick, or the largest over the fire: its coldest and its warmest mouthful. Neither changes when the meat is only turned.</summary>
    public (float Cold, float Warm)[] Spans { get; } = new (float, float)[Math.Max(1, scene.Spits.Length)]; public (float Cold, float Warm) Span { get; private set; }
    /// <summary>How much slower the last stretch goes. Meat passes from rare to grey in a few seconds of play; from here on the hands have time to act.</summary>
    public float Pace
    {
        get
        {
            if (spit is not { ByHand: true }) return spit is { Loaded: true } ? 1 - .62f * Math.Clamp((Heart - 46) / 6, 0, 1) : 1;
            float pace = 1; for (int n = 0; n < Cores.Length; n++) if (scene.Spits[n].Loaded) pace = Math.Min(pace, 1 - .62f * Math.Clamp((Cores[n] - 46) / 6, 0, 1) * (Cores[n] < 62 || Cores.Length == 1 ? 1 : 0) /* what is overdone holds nobody up */ * Math.Clamp((.16f - scene.Spits[n].Far) / .05f, 0, 1)); if (NetCore is > 46 and < 62) pace = Math.Min(pace, 1 - .62f * Math.Clamp((NetCore - 46) / 6, 0, 1)); return pace;
        }
    }
    /// <summary>A piece is cooked enough to be worth eating.</summary>
    public bool Cooked => Done[3];

    public Aim Now { get; private set; } = Aim.Title;
    /// <summary>Seconds since the first click, and since the present aim began.</summary>
    public float Time { get; private set; }
    public float Since { get; private set; }
    /// <summary>The player left the fire place for the leg before the fire burned.</summary>
    public bool Away { get; private set; }
    public bool Lit => scene.Kindle is not { Caught: false };
    public bool Lighting => !Lit && !Away && Now is not (Aim.Title or Aim.Plate);
    public bool Playing => Now is not (Aim.Title or Aim.Plate);
    public string Hint { get; private set; } = "";
    /// <summary>What came off the bone just now, to be said once.</summary>
    public string? News { get; set; }
    public bool[] Done { get; } = new bool[5];
    public float OffBone { get; private set; }
    public float Eaten => eaten.Sum(e => e.Taste.Grams);
    public int Bites => eaten.Count;

    public void Begin() { if (Now == Aim.Title) Go(Lit ? Aim.Hide : Aim.Fire); }
    /// <summary>Leaves the unfinished fire for the leg, or goes back to it. Not while an ember is alive in the hands.</summary>
    public bool Turn() { if (Lit || !Playing || !Away && scene.Kindle!.Now != MeatKindle.Step.Drill) return false; Away = !Away; if (Away) { scene.Kindle!.Hand = null; scene.Kindle.Blowing = false; } looked = 0; return true; }
    /// <summary>One stick stands at the fire, the other lies unused.</summary>
    private bool Spare => Roasting == 1 && scene.Spits.Any(s => s.Now == MeatSpit.Hold.Lying);
    private bool More(Dictionary<int, Lump> lumps) => lumps.Any(l => !scene.Spits.Any(s => s.Carries(l.Key)) && l.Value.Count * Every * gram <= MeatSpit.Heaviest && dish?.Over(l.Value.Middle, .03f) != true);
    private void Go(Aim next) { if (next == Now) return; Now = next; Since = 0; }

    /// <summary>A view that suits the aim. The fire place has its own.</summary>
    public (float Yaw, float Pitch, float Distance, Vector3 Target)? View => Now switch
    {
        // Low and close beside the fire: from above, the bars and the flames hide the juice that drips from the meat.
        Aim.Grill or Aim.Eat when Near && spit is { ByHand: true } && NetGrain >= 0 => Roasting > 0 ? (.30f, .34f, .66f, new(scene.Fire!.Middle.X, -.075f, -.020f)) : (.36f, .50f, .46f, new(scene.Fire!.Middle.X, -.050f, scene.Fire.NetMiddle.Y)),
        Aim.Grill or Aim.Eat when Near && spit is { ByHand: true } => spit.View(over),
        Aim.Grill or Aim.Eat when Serving => Tasting ? (-.30f, .50f, .46f, new(dish!.Middle.X, dish.Floor + .012f, dish.Middle.Y)) : (.10f, .86f, .52f, new(dish!.Middle.X + .025f, dish.Floor, dish.Middle.Y)),
        Aim.Grill or Aim.Eat when Near => spit is not null ? (.09f, .15f, .42f, new(over.X, -.045f, over.Z)) : (.42f, .17f, .40f, new(over.X, -.060f, over.Z)),
        Aim.Title => (.42f, .34f, 1.12f, new(.12f, .02f, 0)),
        Aim.Hide => (.10f, .85f, .66f, new(-.005f, -.01f, .01f)),
        Aim.Meat => (.05f, .95f, .80f, new(-.005f, -.01f, .015f)),
        Aim.Grill or Aim.Eat => (.20f, .75f, .95f, new(.19f, -.03f, -.03f)),
        _ => null,
    };

    /// <summary>What the piece in the hand is called.</summary>
    public string Name(int piece)
    {
        if (volume.Kind is not { } kind) return "肉"; var many = new int[MeatLeg.Names.Length]; for (int i = 0; i < volume.Inside.Length; i += Every) if (volume.Inside[i] && kind[i] is > 0 and <= MeatLeg.Muscles && soft.PieceOf(i) == piece) many[kind[i]]++;
        int best = Array.IndexOf(many, many.Max()); return best == 0 ? "肉" : MeatLeg.Names[best];
    }
    public void Ate(Taste taste, string name) { eaten.Add((taste, name)); Done[4] = true; looked = 0; }

    private sealed class Lump { public int Count, Low, High; public Vector3 Sum; public float Under, Over; public int Black, Skin; public List<float> Peak = []; public Dictionary<int, List<float>> Bites = []; public List<int> Own = []; public Vector3 Middle => Sum / Count; }

    /// <summary>Call between two steps of the meat, sixty times a second. Looks at the meat four times a second.</summary>
    public void Step(float dt)
    {
        Since += dt; if (!Playing || Near || Tasting || Lighting) Armed = false; if (!Playing) return; Time += dt; Rest += dt; scene.Heat.Rests = dish is { Out: true } ? piece => !scene.Spits.Any(s => s.Carries(piece)) : null; scene.Heat.Rested = dish is { Out: true } ? Math.Clamp(Rest / 20, 0, 1) : .35f; if (looked-- > 0) return; looked = 15;
        var lumps = new Dictionary<int, Lump>(); var heat = scene.Heat; var all = new int[MeatLeg.Muscles + 1]; var off = new int[MeatLeg.Muscles + 1]; var bony = new Dictionary<int, bool>();
        for (int i = 0; i < volume.Inside.Length; i += Every)
        {
            if (!volume.Inside[i] || volume.IsBone(i)) continue; int piece = soft.PieceOf(i); if (piece < 0) continue; if (!bony.TryGetValue(piece, out bool on)) bony[piece] = on = soft.HasBone(piece); int kind = volume.Kind?[i] ?? 0; if (kind is > 0 and <= MeatLeg.Muscles) { all[kind]++; if (!on) off[kind]++; }
            if (on) continue; if (!lumps.TryGetValue(piece, out var l)) lumps[piece] = l = new(); l.Count++; l.Own.Add(i); l.Sum += soft.At(i); l.Peak.Add(heat.Peak[i]); int patch = i % volume.Nx / 15 + 64 * (i / (volume.Nx * volume.Ny) / 15); if (!l.Bites.TryGetValue(patch, out var b)) l.Bites[patch] = b = []; b.Add(heat.Peak[i]);
        }
        Astray = (-1, false); if (spit is not null && scene.Fire is { } pit && !scene.Busy) foreach (var (p, l) in lumps) { if (l.Count * Every * gram < 4 || pit.OnNet(l.Middle) || scene.Spits.Any(s => s.Carries(p)) || dish is { Out: true } && dish.Over(l.Middle, .03f) && l.Middle.Y > dish.Base || scene.Skin?.Covers(p) == true) continue; bool deep = l.Middle.Y < scene.BoardTop - .012f || MathF.Abs(l.Middle.X) > soft.BoardHalf.X + .01f || MathF.Abs(l.Middle.Z) > soft.BoardHalf.Y + .01f; /* also one that bridges the rock and the stump */ if (deep || pit.Over(l.Middle) && l.Middle.Y < scene.BoardTop + .02f) { Astray = (l.Own[l.Own.Count / 2], pit.Over(l.Middle)); break; } }
        serving &= this.frying; OnDish = dish is { Out: true } ? lumps.Values.Count(l => dish.Over(l.Middle, .03f) && l.Count * Every * gram >= 3) : 0; divided |= OnDish > 1; Salted = OnDish > 0 ? dish!.OnMeat * MeatDish.Pinch * 100 / Math.Max(1, lumps.Values.Where(l => dish.Over(l.Middle, .03f)).Sum(l => l.Count * Every * gram)) : 0;
        ready = [.. lumps.Where(l => Coldest(l.Value) >= 48).Select(l => l.Key)];
        // When the stick in question is put away while meat roasts on the other, that one becomes the one in question.
        if (!scene.Busy && !meal.Active && spit is { ByHand: true, Roasting: false, Handled: false } && scene.Spits.FirstOrDefault(s => s.Roasting) is { } goes) scene.Spit = goes;
        OffBone = lumps.Values.Sum(l => l.Count) * Every * gram; foreach (int small in lumps.Where(l => l.Value.Count * Every * gram < Portion).Select(l => l.Key).ToArray()) lumps.Remove(small);
        for (int kind = 1; kind <= MeatLeg.Muscles; kind++) if (all[kind] > 0 && off[kind] > .7f * all[kind] && freed.Add(kind) && !Done[4]) News = $"{MeatLeg.Names[kind]}が取れた　{off[kind] * Every * gram:F0} g";
        // Meat with the hide still on it is not ready for the fire.
        foreach (int covered in lumps.Keys.Where(p => scene.Skin?.Covers(p) == true).ToArray()) lumps.Remove(covered);
        float bare = scene.Skin is { } skin ? skin.Free / (float)skin.Points : 1; Done[0] = Lit; Done[1] |= bare > .85f || lumps.Count > 0; Done[2] |= lumps.Count > 0; if (Slit >= 30 && !Cutting && !open) Armed = false; open |= Slit >= 30;
        // The largest piece over the fire: how far each side has browned.
        Lump? frying = null; int its = -1; if (scene.Fire is { } fire) foreach (var (p, l) in lumps) if ((spit is { ByHand: true } ? (spit.Roasting ? spit : scene.Spits.FirstOrDefault(s => s.Roasting))?.Carries(p) == true : fire.Over(l.Middle) && l.Middle.Y < fire.Top + .07f) && (frying is null || l.Count > frying.Count)) (frying, its) = (l, p);
        Lump? laid = null; int which = -1; if (scene.Fire is { Net: true } hearth && !scene.Busy) foreach (var (p, l) in lumps) if (hearth.OnNet(l.Middle) && !scene.Spits.Any(s => s.Carries(p)) && (laid is null || l.Count > laid.Count)) (laid, which) = (l, p);
        if (!scene.Busy && !meal.Active) { NetGrain = laid is null ? -1 : laid.Own[laid.Own.Count / 2]; NetCore = laid is null ? 0 : Whole(laid); NetSpan = laid is null ? default : (Coldest(laid), Warmest(laid)); if (laid is not null) NetAt = laid.Middle; NetReady = laid is not null && (NetReady || NetCore >= 54); Done[3] |= NetReady; }
        bool grid = false; if (frying is null && laid is not null) { (frying, its) = (laid, which); grid = true; }
        // For a moment without meat, as while it is turned or bitten, the eye stays.
        if (scene.Busy) { } else if (frying is not null && !meal.Active) { if (lately < 3) lately++; if (lately == 3 && !this.frying) { this.frying = true; Board = serving = false; over = frying.Middle; } } else if (frying is null && !meal.Active && lately > 0 && --lately == 0) { this.frying = false; Board = false; }
        if (spit is { ByHand: true } && !scene.Busy && !meal.Active)
        {
            // A second one was set beside the first, or one was taken away: the eye finds its place anew.
            int now = scene.Spits.Count(s => s.Roasting); still = now == roasts ? still + 1 : 0; roasts = now; if (still >= 2 && now != Roasting) { if (now > Roasting && Roasting > 0) Board = serving = false; Roasting = now; }
            if (now == 0 && laid is not null) over = laid.Middle; if (now > 0 && still >= 1) { Vector3 sum = default; foreach (var s in scene.Spits) if (s.Roasting) sum += s.At; over = sum / now; }
        }
        float core = 0; if (frying is not null)
        {
            float middle = frying.Middle.Y; for (int i = 0; i < volume.Inside.Length; i += Every) { if (!volume.Inside[i] || soft.PieceOf(i) != its) continue; bool skinned = false; for (int axis = 0; axis < 3; axis++) skinned |= !volume.Linked(i, axis) || !volume.Linked(i - volume.Step(axis), axis); if (!skinned) continue; frying.Skin++; if (heat.Brown[i] > 2.6f) frying.Black++; if (soft.At(i).Y < middle) { frying.Low++; frying.Under += heat.Brown[i]; } else { frying.High++; frying.Over += heat.Brown[i]; } }
            core = Whole(frying); // between the coldest mouthful and the usual one: the first alone called too late, and most of the slice was overdone
        }
        if (!meal.Active) { Heart = core; for (int n = 0; n < Cores.Length; n++) Cores[n] = scene.Spits.Length == 0 || !scene.Spits[n].Roasting ? 0 : scene.Spits[n].Carries(its) ? core : lumps.FirstOrDefault(l => scene.Spits[n].Carries(l.Key)).Value is { } far ? Whole(far) : 0;
            Span = frying is null ? default : (Coldest(frying), Warmest(frying)); for (int n = 0; n < Spans.Length; n++) Spans[n] = Cores[n] <= 0 ? default : lumps.FirstOrDefault(l => scene.Spits[n].Carries(l.Key)).Value is { } one ? (Coldest(one), Warmest(one)) : Span; }
        float best = lumps.Count == 0 ? 0 : lumps.Values.Max(Coldest); for (int n = 0; n < scene.Spits.Length; n++) if (scene.Spits[n].ByHand) { if (!scene.Spits[n].Loaded) called[n] = false; else if (Cores[n] >= 54) called[n] = Done[3] = true; /* the words call it ready, so it is */ } Done[3] |= best >= 48;
        if (!Lit && !Away) Go(Aim.Fire); else if (!Done[1]) Go(Aim.Hide); else if (lumps.Count == 0 && !Done[4]) Go(Aim.Meat); else if (!Lit) Go(Aim.Fire); else Go(Done[3] ? Aim.Eat : Aim.Grill);
        bool handled = spit?.Handled == true; float hottest = Math.Max(Cores.Max(), NetCore);
        if (this.frying && spit is { ByHand: true } && !Near && !handled && Now is Aim.Grill or Aim.Eat && hottest >= 52) { Hint = hottest < 58.5f ? "火の肉が食べごろ！　「火に寄る」で見に行く" : "火の肉が焼けすぎる！　「火に寄る」で見に行く"; return; }
        if (Serving && Now is Aim.Grill or Aim.Eat && Serving)
        {
            Hint = scene.Busy ? "" : OnDish == 0 ? Done[4] ? "次の肉を焼くか、「ごちそうさま」で終える" : "皿が空になった。「台を見る」で戻る" : Tasting ? "食べたい肉をクリックする" : !divided ? Rest < 20 ? "少し休ませると、切った時に肉汁が逃げにくい" : Armed ? "長い方を横切って、薄く切る" : "落ち着いた。手前の包丁を取って、薄く切る" : Salted > Taste.Salty ? "塩がかなり多い。このまま食べるなら「いただきます」" : Salted < .35f ? "肉をつまんで並べる。右の塩をつまんで振る" : "好きに盛れたら「いただきます」"; return;
        }
        Hint = Now switch
        {
            Aim.Fire when Away => "肉は用意できた。右上の「焚き火へ」で戻り、火を起こす",
            Aim.Fire => "",
            Aim.Hide when !open => Slit > 0 && !Cutting ? "切れ目が短い。脚の端から端まで、続けてなぞる" : "脚の外から、端から端まで長くなぞって切る",
            Aim.Hide when bare < .10f => "切れ目の端をつまんで、外へ引く",
            Aim.Hide => "引き続けると、包丁が付け根をはがしていく。反対側もめくる",
            Aim.Meat => "筋肉をつかんで引き離す。切る時は、岩の奥の包丁を取る",
            _ when lumps.Count == 0 => Done[4] ? "肉をもっと外すか、「ごちそうさま」で終える" : "",
            _ when spit is { ByHand: true, Now: MeatSpit.Hold.Hand } => spit.Refused ? "この肉は棒には大きすぎる。切り分けよう" : "棒の先を肉に当てて押し込む。端から縦に刺すと安定する",
            _ when spit is { ByHand: true, Now: MeatSpit.Hold.Press } => "ぐっと押し込む",
            _ when spit is { ByHand: true, Now: MeatSpit.Hold.Inside } => spit.Enough ? "刺さった。離すか、もっと奥まで通す" : "もっと奥まで押し込む",
            _ when handled && spit is { ByHand: true, Loaded: true } => spit.Now == MeatSpit.Hold.Carried ? "火のそばで離すと、棒が地面に立つ" : "刺した肉をつかんで、火のそばへ運ぶ",
            _ when frying is not null && Board && Spare => More(lumps) ? "もう 1 本の棒にも肉を刺すと、並べて焼ける" : "焼ける間に、次の肉を外して、もう 1 本の棒に刺せる",
            _ when frying is null && spit is { ByHand: true } && !Done[4] && best < 48 && lumps.Values.Any(l => l.Count * Every * gram <= MeatSpit.Heaviest) => scene.Fire is { Net: true } ? "肉をつかんで火の上の網へ運ぶか、手前の木の棒を刺す" : "手前の木の棒をつかみ、肉に刺す",
            _ when frying is null => Done[4] ? spit is { ByHand: true } ? scene.Fire is { Net: true } ? "次の肉を網か棒で焼くか、「ごちそうさま」で終える" : "次の肉を棒に刺すか、「ごちそうさま」で終える" : spit is not null ? "次の肉を焚き火へ運ぶか、「ごちそうさま」で終える" : "次の肉を網へ運ぶか、「ごちそうさま」で終える" : best >= 48 ? "肉をつかみ、手前へ引き寄せて食べる" : spit is not null && lumps.Values.All(l => l.Count * Every * gram > MeatSpit.Heaviest) ? spit.ByHand ? Armed ? "肉をなぞって切り分ける" : "棒には大きすぎる。岩の奥の包丁を取って、切り分ける" : "串には大きすぎる。肉の外からなぞって切り分ける" : spit is not null ? "肉をつかんで焚き火の上へ運ぶ。串に刺して焼く" : "肉をつかんで網へ運ぶ。外からなぞって薄く切ると早く焼ける",
            _ when frying.Black > .30f * frying.Skin => grid ? "焦げてきた！　つかんで、皿か岩へ下ろす" : spit is { ByHand: true } ? "焦げてきた！　棒をつかんで、火から離す" : "焦げてきた！　火から離そう",
            _ when frying.Low > 0 && frying.High > 0 && frying.Under / frying.Low > .28f && frying.Over / frying.High < .12f => spit is not null && !grid ? "下の面に焼き目がついた。串を回す" : "下の面に焼き目がついた。肉をクリックして裏返す",
            _ when grid => core < 45 ? "中はまだ冷たい。クリックで裏返しながら焼く" : !NetReady && Span.Cold < 45 && core >= 50 ? "まだ冷たい所がある。裏返して、もう少し焼く" : !NetReady ? "中はレア。もう少しで、いちばんうまい" : core < 60 ? "今が食べごろ！　「皿に盛る」か、手前へ引き寄せてかじる" : "よく火が通った。「皿に盛る」か、手前へ引き寄せてかじる",
            _ when spit is { ByHand: true } && core < 48 && Since < 14 => "肉を左右になぞって回す。棒の根元をつかむと、火のまわりを動かせる",
            _ when spit is not null && core < 48 && Since < 14 => "押したまま上下に動かして串を回す。回しながら焼く",
            _ when spit is { ByHand: true, Far: < .070f } && core < 50 => "火が近い。表面が先に焦げるので、まめに回す",
            _ when spit is { ByHand: true, Far: > .145f } && core < 50 => "遠火。時間はかかるが、中までむらなく焼ける",
            _ when core is > 28 and < 45 && Spare => "焼ける間に「台を見る」で、もう 1 本の棒にも肉を刺せる",
            _ when core < 45 => "中はまだ冷たい。じっくり焼く",
            _ when Span.Cold < 45 && core >= 50 => "まだ冷たい所がある。回しながら、もう少し焼く",
            _ when core < 54.5f => "中はレア。もう少しで、いちばんうまい",
            _ when core < (spit is not null ? 58.5f : 62) => spit is not null ? (spit.ByHand ? "今が食べごろ！　「皿に盛る」か、クリックでかじる" : "今が食べごろ！　肉をクリックしてかじる") : "今が食べごろ！　つかんで、手前へ引き寄せて食べる",
            _ => spit is not null ? (spit.ByHand ? "よく火が通った。「皿に盛る」か、クリックでかじる" : "よく火が通った。肉をクリックしてかじる") : "よく火が通った。つかんで、手前へ引き寄せて食べる",
        };
    }
    // A bite is judged by the coolest quarter of its own meat, so the piece is ready when its coldest mouthful is: patches of 3 cm, scraps left out.
    private static float Coldest(Lump l) { var full = l.Bites.Values.Where(b => b.Count >= 60).ToList(); if (full.Count == 0) full = [l.Peak]; return full.Min(Core); }
    private static float Warmest(Lump l) { var full = l.Bites.Values.Where(b => b.Count >= 60).ToList(); if (full.Count == 0) full = [l.Peak]; return full.Max(Core); }
    private static float Whole(Lump l) => (Coldest(l) + Usual(l)) / 2;
    private static float Usual(Lump l) { var full = l.Bites.Values.Where(b => b.Count >= 60).Select(Core).Order().ToList(); return full.Count == 0 ? Core(l.Peak) : full[full.Count / 2]; }
    private static float Core(List<float> peak) { peak.Sort(); return peak.Take(Math.Max(1, peak.Count / 4)).Average(); }

    /// <summary>What the evening came to. Only after something was eaten.</summary>
    public sealed record Summary(int Stars, string Dish, string Words, IReadOnlyList<(string Name, string Value)> Lines, Engine.Rendering.Texture2DAsset? Photo = null, string Why = "", MeatBook.Page? Page = null);
    private IEnumerable<(string, string)> Seasoned()
    {
        if (Photo is null) yield break; var all = eaten.Select(e => e.Taste).ToArray(); float Mean(Func<Taste, float> of) => all.Sum(t => of(t) * t.Grams) / Eaten; float fibre = Mean(t => t.Fibre), little = all.Where(t => t.Unsalted).Sum(t => t.Grams) / Eaten, much = all.Where(t => t.TooSalty).Sum(t => t.Grams) / Eaten;
        yield return ("塩加減", little > .75f ? "足りない" : much > .75f ? "多すぎる" : little + much > .25f ? "むらがある" : "ちょうどいい"); yield return ("切り方", fibre < Taste.Short ? "薄くてやわらかい" : fibre < Taste.Long ? "やや厚い" : "厚くてかみごたえがある");
    }
    // For the book. A muscle or a doneness counts from ten grams on, not for a crumb.
    private MeatBook.Page Written(int stars, string dish, float burnt)
    {
        string[] Counted(Func<(Taste Taste, string Name), string> of) => [.. eaten.GroupBy(of).Where(g => g.Sum(e => e.Taste.Grams) >= Math.Min(10, Eaten / 2)).OrderByDescending(g => g.Sum(e => e.Taste.Grams)).Select(g => g.Key)]; var salted = Photo is null ? [] : Seasoned().ToArray();
        return new(DateTime.Now, stars, dish, Counted(e => e.Name), Counted(e => e.Taste.Title), eaten.Sum(e => e.Taste.Core * e.Taste.Grams) / Eaten, Eaten, burnt, (int)Time, Photo is null ? null : eaten.Sum(e => e.Taste.Fibre * e.Taste.Grams) / Eaten < Taste.Short, salted.Length > 0 ? salted[0].Item2 : "");
    }
    public Summary? Result { get; private set; }
    public bool Finish()
    {
        if (!Playing || eaten.Count == 0 || meal.Active) return false; double burnt = 0; for (int i = 0; i < volume.Inside.Length; i++) if (volume.Inside[i] && !volume.IsBone(i) && scene.Heat.Brown[i] > 2.6f) burnt += gram; burnt += eaten.Sum(e => e.Taste.Burnt ? e.Taste.Grams : 0);
        // The dish is called after what most of it was, not after its best mouthful.
        var top = eaten.GroupBy(e => e.Taste.Title).MaxBy(g => g.Sum(e => e.Taste.Grams))!.MaxBy(e => e.Taste.Stars * 1000 + e.Taste.Juice); int stars = (int)MathF.Round(eaten.Sum(e => e.Taste.Stars * e.Taste.Grams) / Eaten); int minutes = (int)Time / 60, seconds = (int)Time % 60;
        string words = stars <= 1 ? "腹はふくれたが、次はもっとうまく焼きたい" : burnt > 60 ? "うまかった。でも、焦がした分がもったいない" : stars == 3 ? "言うことなし。火と肉に感謝して、眠ろう" : Eaten < 80 ? "うまい。もう少し食べてもよかった" : "いい夜だ。腹も心も温まった";
        Result = new(stars, $"{top.Taste.Title}の{top.Name}", words, [("食べた量", $"{Eaten:F0} g（{Bites} 口）"), ("外した肉", $"{OffBone + Eaten:F0} g"), ("焦がした量", $"{burnt:F0} g"), ("かかった時間", minutes > 0 ? $"{minutes} 分 {seconds} 秒" : $"{seconds} 秒"), .. Seasoned()], Photo, stars < 3 ? Taste.Why([.. eaten.Select(e => e.Taste)]) : "", Written(stars, $"{top.Taste.Title}の{top.Name}", (float)burnt)); Go(Aim.Plate); return true;
    }
}
