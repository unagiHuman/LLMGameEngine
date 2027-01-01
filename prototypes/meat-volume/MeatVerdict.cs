namespace MeatVolumePrototype;

public sealed partial class MeatHeat
{
    /// <summary>What a grain went through, over the grate or on the shaft.</summary>
    internal (float Peak, float Brown) Lived(int grain) { var r = Saved(grain); return (Math.Max(Peak[grain], r.Peak), Math.Max(Brown[grain], r.Brown)); }
}

/// <summary>
/// How the dish called done has turned out: one to five stars, how far it is cooked, how evenly it browned, and a word on it.
/// It is worked out once, when the plate is called done. Nothing in the game depends on it.
/// </summary>
internal sealed record MeatVerdict(int Stars, string Dish, string Inside, string Outside, string Words, float Core, float Browned, float Black)
{
    internal bool Steamed { get; init; }
    /// <summary>How unevenly a whole deer browned: mean crust between its four sides, and along its length.</summary>
    internal (double Around, double Along) Uneven { get; init; }

    private enum InsideLabel { None, Raw, Partial, Over, Rare, MediumRare, Medium, Well }
    private enum OutsideLabel { None, Juicy, Moist, Dry, Burnt, Pale, Patchy, Almost, Golden, Bare, OneSide }
    private enum Advice
    {
        Bone, Reheat, SteamLonger, SteamLessFire, Unwrap, Seal, SteamBest, SteamGood,
        Golden, CookThrough, TurnSoon, RemoveSoon, TurnEvenly, WarmCore, Good, WholeLight, WholeSpin
    }
    private enum DishLabel { Bone, Whole, Slices, Cut }
    private static readonly string[] Interiors = ["肉がない", "生", "生の所が残っている", "火が通りすぎ",
        "レア　中は赤い", "ミディアムレア", "ミディアム", "よく焼き"];
    private static readonly string[] Exteriors = ["", "たっぷり残った", "しっとり", "やや乾いている",
        "焦げている", "ごく薄い", "一部だけ", "だいたい付いた", "満遍なく、こんがり", "まだない", "片側だけ、こんがり"];
    /// <summary>So much more crust on one side of a whole deer than on another: it hung still over the fire. Turned all the time it differs by a twentieth.</summary>
    private const double Lopsided = .30;
    private static readonly string[] Comments = [
        "次は、肉も一緒にのせよう", "生の一切れは、もう一度火にかけよう",
        "もう少し包んでおくと、芯まで温まる", "焼き目を付けるなら、火にかける時間を短めに",
        "少し早めに葉を開くと、やわらかい", "葉の端までしっかり包むと、汁が残る",
        "葉を開くと肉汁があふれる。最高の一皿", "肉汁を閉じ込めて、しっとり蒸し上がった",
        "外は香ばしく、中はしっとり。最高の一皿", "中までじっくり焼くと、もっとおいしくなる",
        "焦げる前に、回すか裏返そう", "少し早めに火から下ろすと、やわらかい",
        "回したり裏返したりすると、満遍なく焼ける", "もう少し焼くと、芯まで温まる",
        "香ばしくて、かみごたえがある", "芯まで火が通った。表面の焼き目は薄め",
        "竿を止めずに回すと、満遍なく焼ける"
    ];

#if WEB
    [System.Runtime.InteropServices.DllImport("__Internal", EntryPoint = "web_verdict")]
    private static extern unsafe void Score(double* data, int length, double* result);
#endif

    internal static MeatVerdict Of(MeatVolume volume, MeatSoft soft, MeatHeat heat, int? checkPiece = null)
    {
        double gram = (double)volume.H * volume.H * volume.H * 1.06e6;
        var pieces = new Dictionary<int, List<float>>();
        const int Every = 7;
        long open = 0, brown = 0, black = 0, grilled = 0, toasted = 0, steamed = 0;
        double wrapped = 0, juice = 0;
        // Use undeformed torso coordinates so rolling onto the platter does
        // not rotate the measurement. Compare mean browning per exposed face.
        double[] toast = new double[7];
        int[] area = new int[7];
        bool roast = soft.PoleHeat != null && MeatFlank.Head;
        void Measure(int grain, int faces, float crust)
        {
            int row = grain / volume.Nx;
            var p = volume.Position(grain % volume.Nx, row % volume.Ny, row / volume.Ny);
            if (p.X < -.33 || p.X > .27) return;
            var section = MeatFlank.Half(p.X);
            double y = p.Y - MeatFlank.Core, z = p.Z - section.Off;
            int side = Math.Abs(y) > Math.Abs(z) ? (y < 0 ? 0 : 1) : (z < 0 ? 2 : 3);
            int band = p.X < -.13 ? 4 : p.X < .07 ? 5 : 6;
            area[side] += faces; area[band] += faces;
            toast[side] += faces * crust; toast[band] += faces * crust;
        }
        double Spread(int start, int end)
        {
            double low = double.PositiveInfinity, high = 0;
            for (int i = start; i < end; i++)
            {
                if (area[i] == 0) continue;
                double mean = toast[i] / area[i];
                low = Math.Min(low, mean); high = Math.Max(high, mean);
            }
            return Math.Max(0, high - low);
        }
        bool Selected(int piece) => piece >= 0 && (checkPiece.HasValue ? checkPiece.Value == piece : soft.IsServed(piece));
        bool Flesh(int i) => !volume.IsBone(i) && volume.Kind?[i] != MeatFlank.Gap;
        void Sample(int piece, int i)
        {
            if (!Flesh(i)) return;
            var (peak, crust) = heat.Lived(i);
            if (!pieces.TryGetValue(piece, out var all)) pieces[piece] = all = [];
            all.Add(peak);
            int faces = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                int s = volume.Step(axis);
                if (!volume.Inside[i + s]) faces++;
                if (!volume.Inside[i - s]) faces++;
            }
            if (roast && faces > 0) Measure(i, faces, crust);
            open += faces;
            if (crust > MeatGauge.Crust) brown += faces;
            if (crust > MeatGauge.Charred) black += faces;
            if (heat.SteamedAt(i) is > 0 and var mark)
            {
                double cover = (mark - 1) / 254.0;
                steamed++; wrapped += cover; juice += cover * heat.Water[i];
            }
            else
            {
                grilled += faces;
                if (crust > MeatGauge.Crust) toasted += faces;
            }
        }
        foreach (int i in volume.Some(Every))
        {
            int piece = soft.PieceOf(i);
            if (Selected(piece)) Sample(piece, i);
        }
        // A very small slice may fall between all seven-grain samples. It still counts on a mixed plate.
        if (checkPiece is null && pieces.Count < soft.ServedCount)
            foreach (var (piece, i) in soft.LiveCells())
            {
                if (pieces.ContainsKey(piece) || !Selected(piece)) continue;
                // The representative of a mixed cell may be bone. Search only this cell, never the whole deer.
                int meat = Flesh(i) ? i : InCell(i);
                if (meat >= 0) Sample(piece, meat);
            }
        int InCell(int first)
        {
            const int side = MeatSoft.Side;
            int cell = soft.CellOf(first), x0 = first % volume.Nx / side * side;
            int y0 = first / volume.Nx % volume.Ny / side * side, z0 = first / (volume.Nx * volume.Ny) / side * side;
            for (int z = z0; z < Math.Min(z0 + side, volume.Nz); z++)
            for (int y = y0; y < Math.Min(y0 + side, volume.Ny); y++)
            for (int x = x0; x < Math.Min(x0 + side, volume.Nx); x++)
            {
                int i = volume.Index(x, y, z);
                if (soft.CellOf(i) == cell && Flesh(i)) return i;
            }
            return -1;
        }
        double around = Spread(0, 4), along = Spread(4, 7);
        double grams = 0;
#if WEB
        // One compact batch. The browser never walks the volume or sorts the grains.
        double[] data = new double[12 + pieces.Count * 2];
        data[0] = gram; data[1] = Every; data[2] = open; data[3] = brown; data[4] = black;
        data[5] = grilled; data[6] = toasted; data[7] = steamed; data[8] = wrapped; data[9] = juice;
        data[10] = around; data[11] = along;
        int next = 12;
#else
        const float Ready = MeatGauge.Ready - 1;
        double good = 0, core = 0, raw = 0, over = 0;
#endif
        foreach (var all in pieces.Values)
        {
            all.Sort();
            float middle = all.Take(Math.Max(1, all.Count / 4)).Average();
            double mass = all.Count * Every * gram;
            grams += mass;
#if WEB
            data[next++] = middle;
            data[next++] = mass;
#else
            core += middle * mass;
            if (middle < 45) raw += mass;
            if (middle >= 67) over += mass;
            good += mass * (middle < 45 ? 0 : middle < Ready ? .45 + .35 * (middle - 45) / 8 : middle < 59.5 ? 1 : middle < 67 ? .8 : .45);
#endif
        }
#if WEB
        Span<double> result = stackalloc double[8];
        unsafe
        {
            fixed (double* input = data, output = result) Score(input, data.Length, output);
        }
        int stars = (int)result[0];
        float core = (float)result[1], share = (float)result[2], burnt = (float)result[3];
        var inside = (InsideLabel)(int)result[4];
        var outside = (OutsideLabel)(int)result[5];
        var advice = (Advice)(int)result[6];
        var dish = (DishLabel)(int)result[7];
#else
        if (grams < 1) return new(1, "骨の一皿", "肉がない", "", "次は、肉も一緒にのせよう", 0, 0, 0);
        core /= grams; good /= grams;
        // Slices cut after cooking show pale faces. They count as the one lump they came from.
        double lump = 8 * Math.Pow(grams / gram, 2 / 3.0) / Every;
        float share = (float)Math.Min(1, brown / Math.Max(1, Math.Min(open, lump)));
        float burnt = brown > 0 ? (float)black / brown : 0;
        // A plate can hold both preparations. Judge the grilled part by its crust alone;
        // the buried part retains the marks of the leaf even after being sliced.
        double fraction = Math.Min(1, steamed * Every * gram / grams);
        double water = wrapped > 0 ? juice / wrapped : 0;
        double moist = steamed > 0 ? Math.Clamp((water - .55) / .35, 0, 1) * Math.Min(1, wrapped / (.80 * steamed)) : 0;
        double grill = steamed == 0 ? share : toasted / Math.Max(1, Math.Min(grilled, lump * Math.Pow(1 - fraction, 2 / 3.0)));
        double finish = fraction * moist + (1 - fraction) * Math.Min(1, grill / .7);
        bool isRaw = raw > .3 * grams;
        double rawFinish = steamed == 0 ? share : finish;
        int stars = isRaw ? rawFinish > .5 ? 2 : 1
            : Math.Clamp(1 + (int)Math.Round(2.5 * good + 1.5 * finish) - (burnt > .30f ? 2 : burnt > .12f ? 1 : 0), 1, raw > 0 ? 4 : 5);
        var dish = pieces.Count == 1 && grams > 8000 ? DishLabel.Whole : pieces.Count > 1 ? DishLabel.Slices : DishLabel.Cut;
        var inside = raw > .95 * grams ? InsideLabel.Raw : raw > 0 ? InsideLabel.Partial : over > .5 * grams ? InsideLabel.Over :
            core < Ready ? InsideLabel.Rare : core < 59.5 ? InsideLabel.MediumRare : core < 67 ? InsideLabel.Medium : InsideLabel.Well;
        var outside = steamed > 0 ? moist >= .75 ? OutsideLabel.Juicy : moist >= .4 ? OutsideLabel.Moist : OutsideLabel.Dry
            : burnt > .30f ? OutsideLabel.Burnt : brown == 0 ? OutsideLabel.Bare : share < .06f ? OutsideLabel.Pale : share < .40f ? OutsideLabel.Patchy :
                share < .70f ? OutsideLabel.Almost : OutsideLabel.Golden;
        var advice = raw > 0 && !isRaw ? Advice.Reheat
            : steamed > 0 ? isRaw || core < Ready ? Advice.SteamLonger : burnt > .12f ? Advice.SteamLessFire :
                over > .5 * grams ? Advice.Unwrap : moist < .75 ? Advice.Seal : stars == 5 ? Advice.SteamBest : Advice.SteamGood
            : stars == 5 ? Advice.Golden : isRaw ? Advice.CookThrough : burnt > .12f ? Advice.TurnSoon :
                over > .5 * grams ? Advice.RemoveSoon :
                dish == DishLabel.Whole && core >= Ready && outside is (OutsideLabel.Pale or OutsideLabel.Bare) ? Advice.WholeLight :
                share < .70f ? Advice.TurnEvenly : core < Ready ? Advice.WarmCore : Advice.Good;
        if (dish == DishLabel.Whole && advice is (Advice.TurnEvenly or Advice.TurnSoon) && around > along)
            advice = Advice.WholeSpin;
        // The browned share of a deer is counted against a lump of its weight, so one side alone can fill it.
        if (dish == DishLabel.Whole && steamed == 0 && around > along && around > Lopsided)
        {
            advice = Advice.WholeSpin;
            if (outside is OutsideLabel.Almost or OutsideLabel.Golden) outside = OutsideLabel.OneSide;
        }
#endif
        string weight = grams >= 1000 ? $"{grams / 1000:F1}kg" : $"{Math.Max(1, Math.Round(grams)):F0}g";
        string name = dish switch
        {
            DishLabel.Bone => "骨の一皿", DishLabel.Whole => $"鹿の丸焼き　{weight}",
            DishLabel.Slices => $"鹿肉 {pieces.Count}切れ　{weight}", _ => $"鹿肉　{weight}"
        };
        string words = (dish, advice) switch
        {
            (DishLabel.Whole, Advice.TurnEvenly) => "両端まで火が届くように、竿の下に枯れ枝を並べよう",
            (DishLabel.Whole, Advice.TurnSoon) => "表面が焦げる前に、少し早めに火から下ろそう",
            _ => Comments[(int)advice]
        };
        return new(stars, name, Interiors[(int)inside], Exteriors[(int)outside], words,
            (float)core, share, burnt) { Steamed = steamed > 0 && dish != DishLabel.Bone, Uneven = (around, along) };
    }
}
