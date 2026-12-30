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
    internal static MeatVerdict Of(MeatVolume volume, MeatSoft soft, MeatHeat heat, int? checkPiece = null)
    {
        // The card says "ready" at 54; a degree is left for the coarser sample taken here.
        const float Ready = MeatGauge.Ready - 1;
        double gram = (double)volume.H * volume.H * volume.H * 1.06e6;
        var pieces = new Dictionary<int, List<float>>();
        const int Every = 7;
        long open = 0, brown = 0, black = 0;
        foreach (int i in volume.Some(Every))
        {
            int piece = soft.PieceOf(i);
            if (piece < 0 || (checkPiece.HasValue ? checkPiece.Value != piece : !soft.IsServed(piece)) || volume.IsBone(i) || volume.Kind is { } kind && kind[i] == MeatFlank.Gap) continue;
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
        bool isRaw = raw > .3 * grams;
        int stars = isRaw ? share > .5f ? 2 : 1
            : Math.Clamp(1 + (int)Math.Round(2.5 * good + 1.5 * Math.Min(1, share / .7)) - (burnt > .30f ? 2 : burnt > .12f ? 1 : 0), 1, 5);
        string inside = raw > .95 * grams ? "生" : isRaw ? "生の所が残っている" : over > .5 * grams ? "焼きすぎ" :
            core < Ready ? "レア　中は赤い" : core < 59.5 ? "ミディアムレア　食べごろ" : core < 67 ? "ミディアム" : "よく焼き";
        string outside = burnt > .30f ? "焦げている" : share < .06f ? "まだない" : share < .40f ? "一部だけ" : share < .70f ? "だいたい付いた" : "満遍なく、こんがり";
        string words = stars == 5 ? "外は香ばしく、中はしっとり。最高の一皿"
            : isRaw ? "中までじっくり焼くと、もっとおいしくなる"
            : burnt > .12f ? "焦げる前に、回すか裏返そう"
            : over > .5 * grams ? "少し早めに火から下ろすと、やわらかい"
            : share < .70f ? "回したり裏返したりすると、満遍なく焼ける"
            : core < Ready ? "もう少しだけ焼くと、食べごろ" : "香ばしくて、かみごたえがある";
        string weight = grams >= 1000 ? $"{grams / 1000:F1}kg" : $"{Math.Max(1, Math.Round(grams)):F0}g";
        return new(stars, pieces.Count == 1 && grams > 8000 ? $"鹿の丸焼き　{weight}" : pieces.Count > 1 ? $"鹿肉 {pieces.Count}切れ　{weight}" : $"鹿肉　{weight}", inside, outside, words, (float)core, share, burnt);
    }
}
