namespace MeatVolumePrototype;

/// <summary>
/// Those who sit down at the wild restaurant, one after the other. Each says what they feel like; the cook is free to bring something else.
/// </summary>
public sealed record MeatGuest(string Name, string Wish, string Glad, Func<MeatGuest.Dish, bool> Likes)
{
    /// <summary>What was brought. Core: degrees in the middle of the meat.</summary>
    public readonly record struct Dish(bool Pot, bool Venison, bool Mushroom, bool Herb, bool Sliced, float Core, float Grams);

    /// <summary>Metres: a slice thinner than this counts as cut thin.</summary>
    public const float Thin = .018f;

    public static readonly MeatGuest[] All =
    [
        new("腹ぺこの猟師", "肉だ。腹にたまるやつを頼む", "これだよ、これ。かぶりつけるのがいい", d => d.Venison && !d.Pot && d.Grams >= 60),
        new("沢を登ってきた人", "体が冷えた。温かい汁がほしい", "あったまる……。指先まで戻ってきた", d => d.Pot),
        new("きのこ採りの名人", "きのこを食べさせてくれ", "うん、香りが生きてる。いい採り方だ", d => d.Mushroom),
        new("山小屋の主人", "肉は、中が赤いくらいが好きでね", "この赤さ。火の扱いをわかってるね", d => d.Venison && !d.Pot && d.Core is >= 45 and < 59),
        new("山の写真家", "肉と緑、両方のった皿がいいな", "きれいだ。食べる前に一枚撮らせて", d => d.Venison && d.Herb),
        new("歯の弱いおじいさん", "肉は薄く切ってもらえるかい", "やわらかい。これなら食べられるよ", d => d.Venison && (d.Sliced || d.Pot)),
    ];

    /// <summary>Stars, and what the guest says of the dish.</summary>
    public (int Stars, bool Met, string Words) Judge(Dish dish, int quality)
    {
        bool met = Likes(dish); int stars = met ? quality : Math.Min(quality, 2);
        return (stars, met, stars == 0 ? "これは……ちょっと食べられないな" : !met ? stars == 2 ? "頼んだものとは違うが、うまいよ" : "うーん、頼んだものと違うな" : stars switch { 1 => "気持ちはうれしい。でも、惜しいな", 2 => "うまい。ごちそうさま", _ => Glad });
    }
}
