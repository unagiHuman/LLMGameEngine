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

    internal static MeatVerdict Of(MeatVolume volume, MeatSoft soft, MeatHeat heat, int? checkPiece = null)
    {
        // The card says "ready" at 54; a degree is left for the coarser sample taken here.
        const float Ready = MeatGauge.Ready - 1;
        double gram = (double)volume.H * volume.H * volume.H * 1.06e6;
        var pieces = new Dictionary<int, List<float>>();
        const int Every = 7;
        long open = 0, brown = 0, black = 0, grilled = 0, toasted = 0, steamed = 0;
        double wrapped = 0, juice = 0;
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
            open += faces;
            if (crust > .22f) brown += faces;
            if (crust > 2.6f) black += faces;
            if (heat.SteamedAt(i) is > 0 and var mark)
            {
                double cover = (mark - 1) / 254.0;
                steamed++; wrapped += cover; juice += cover * heat.Water[i];
            }
            else
            {
                grilled += faces;
                if (crust > .22f) toasted += faces;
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
        double grams = 0, good = 0, core = 0, raw = 0, over = 0;
        foreach (var all in pieces.Values)
        {
            all.Sort();
            float middle = all.Take(Math.Max(1, all.Count / 4)).Average();
            double mass = all.Count * Every * gram;
            grams += mass; core += middle * mass;
            if (middle < 45) raw += mass;
            if (middle >= 67) over += mass;
            good += mass * (middle < 45 ? 0 : middle < Ready ? .45 + .35 * (middle - 45) / 8 : middle < 59.5 ? 1 : middle < 67 ? .8 : .45);
        }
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
        string inside = raw > .95 * grams ? "生" : raw > 0 ? "生の所が残っている" : over > .5 * grams ? "火が通りすぎ" :
            core < Ready ? "レア　中は赤い" : core < 59.5 ? "ミディアムレア" : core < 67 ? "ミディアム" : "よく焼き";
        string outside = steamed > 0 ? moist >= .75 ? "たっぷり残った" : moist >= .4 ? "しっとり" : "やや乾いている"
            : burnt > .30f ? "焦げている" : share < .06f ? "まだない" : share < .40f ? "一部だけ" : share < .70f ? "だいたい付いた" : "満遍なく、こんがり";
        string words = raw > 0 && !isRaw ? "生の一切れは、もう一度火にかけよう"
            : steamed > 0 ? isRaw || core < Ready ? "もう少し包んでおくと、芯まで温まる"
                : burnt > .12f ? "焼き目を付けるなら、火にかける時間を短めに"
                : over > .5 * grams ? "少し早めに葉を開くと、やわらかい"
                : moist < .75 ? "葉の端までしっかり包むと、汁が残る"
                : stars == 5 ? "葉を開くと肉汁があふれる。最高の一皿" : "肉汁を閉じ込めて、しっとり蒸し上がった"
            : stars == 5 ? "外は香ばしく、中はしっとり。最高の一皿"
            : isRaw ? "中までじっくり焼くと、もっとおいしくなる"
            : burnt > .12f ? "焦げる前に、回すか裏返そう"
            : over > .5 * grams ? "少し早めに火から下ろすと、やわらかい"
            : share < .70f ? "回したり裏返したりすると、満遍なく焼ける"
            : core < Ready ? "もう少し焼くと、芯まで温まる" : "香ばしくて、かみごたえがある";
        string weight = grams >= 1000 ? $"{grams / 1000:F1}kg" : $"{Math.Max(1, Math.Round(grams)):F0}g";
        return new(stars, pieces.Count == 1 && grams > 8000 ? $"鹿の丸焼き　{weight}" : pieces.Count > 1 ? $"鹿肉 {pieces.Count}切れ　{weight}" : $"鹿肉　{weight}", inside, outside, words, (float)core, share, burnt) { Steamed = steamed > 0 };
    }
}
