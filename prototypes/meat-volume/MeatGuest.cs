namespace MeatVolumePrototype;

/// <summary>
/// Those who sit down at the wild restaurant, one after the other. Each says what they feel like; the cook is free to bring something else.
/// They are never seen: what they thought of it is read in their review.
/// </summary>
public sealed record MeatGuest(string Name, string Wish, Func<MeatGuest.Dish, bool> Likes)
{
    /// <summary>What was brought. Core: degrees in the middle of the meat. Salt: -1 too little, 0 right, 1 too much. Hard, Golden, Soft, Green: the name of a find that is like that, or empty.</summary>
    /// <param name="Fond">The stars for somebody who likes meat red.</param>
    public readonly record struct Dish(bool Pot, bool Venison, bool Mushroom, bool Herb, bool Sliced, float Core, float Grams, int Salt = 0, bool Raw = false, bool Charred = false, float Crust = 0, float Broth = 0, bool Juicy = false, string Hard = "", string Golden = "", string Soft = "", string Green = "", int Fond = 0, bool Miso = false, bool Sansho = false, bool Numb = false, string Fish = "", bool RawFish = false, bool Crisp = false, bool Bone = false, bool Hairy = false);

    /// <summary>What a guest may notice first. Up to Lone they are faults, the worst first.</summary>
    public enum Point { Raw, Hairy, RawFish, Charred, Hard, Salty, Numb, Dry, Pale, Weak, Bland, Lone, Thin, Red, Crisp, Flaky, Broth, Golden, Juicy, Tender, Crust, Bone, Soft, Green, Miso, Sansho }
    /// <summary>How the wish was met. Lack: the main thing is missing; Other: it is there, but not as wished.</summary>
    public enum Heart { Met3, Met2, Met1, Lack2, Lack1, Other2, Other1, Bad }

    /// <summary>Metres: a slice thinner than this counts as cut thin.</summary>
    public const float Thin = .018f;

    /// <summary>What this guest looks for before anything else.</summary>
    private Point[] Eyes { get; init; } = [];
    private bool LikesRed { get; init; }
    public Dictionary<Point, string[]> Notes { get; private init; } = [];
    public Dictionary<Heart, string[]> Hearts { get; private init; } = [];

    public static bool Has(Dish d, Point p) => p switch
    {
        Point.Raw => d.Raw, Point.Hairy => d.Hairy, Point.Bone => d is { Bone: true, Hairy: false }, Point.RawFish => d.RawFish, Point.Crisp => d is { Fish.Length: > 0, Crisp: true, RawFish: false, Pot: false }, Point.Flaky => d is { Fish.Length: > 0, Crisp: false, RawFish: false }, Point.Charred => d.Charred, Point.Hard => d.Hard.Length > 0, Point.Salty => d.Salt > 0, Point.Numb => d.Numb, Point.Miso => d.Miso, Point.Sansho => d.Sansho, Point.Dry => d is { Venison: true, Pot: false, Core: >= 67 }, Point.Pale => d is { Venison: true, Pot: false, Crust: <= .22f },
        Point.Weak => d is { Pot: true, Broth: < .3f }, Point.Bland => d.Salt < 0, Point.Lone => d is { Pot: false, Venison: false, Mushroom: false, Fish.Length: 0 },
        Point.Thin => d.Sliced && !d.Pot, Point.Red => d is { Venison: true, Pot: false, Core: >= 45 and < 59 }, Point.Broth => d is { Pot: true, Broth: >= .45f }, Point.Golden => d.Golden.Length > 0, Point.Juicy => d is { Venison: true, Pot: false, Juicy: true },
        Point.Tender => d is { Venison: true, Pot: true, Raw: false }, Point.Crust => d is { Venison: true, Pot: false, Crust: > .22f, Charred: false }, Point.Soft => d.Soft.Length > 0, _ => d.Green.Length > 0
    };

    /// <summary>Stars, and the review: first what stood out, then what became of the wish.</summary>
    /// <param name="last">What this guest wrote the time before; none of it is said again.</param>
    public (int Stars, bool Met, string Words) Judge(Dish dish, int quality, Random whim, string last = "")
    {
        bool met = Likes(dish); if (LikesRed && dish is { Pot: false, Core: >= 45 and < 54 }) quality = Math.Max(quality, dish.Fond); int stars = met ? quality : Math.Min(quality, 2);
        var faults = Enum.GetValues<Point>().Where(p => p <= Point.Lone && Has(dish, p)); // Miso and sansho are what is new about a dish: mostly they are told before the rest.
        Point[] taste = [.. new[] { Point.Miso, Point.Sansho }.Where(p => Has(dish, p))]; if (taste.Length == 2 && whim.Next(2) == 0) taste = [taste[1], taste[0]]; if (taste.Length > 0 && whim.Next(4) == 0) taste = [];
        var goods = taste.Concat(Eyes).Concat(Enum.GetValues<Point>().Where(p => p > Point.Lone)).Where(p => Has(dish, p));
        // The best dish is praised, a poor one is not; between them a fault is told if there is one. Greens alone are a fault only where the stars are few.
        Point[] told = quality == 3 ? [.. goods, .. faults] : [.. faults.Where(p => p != Point.Lone || stars < 2), .. goods, .. faults]; var heart = stars == 0 ? Heart.Bad : met ? stars switch { 3 => Heart.Met3, 2 => Heart.Met2, _ => Heart.Met1 } : Missing(dish) ? stars == 2 ? Heart.Lack2 : Heart.Lack1 : stars == 2 ? Heart.Other2 : Heart.Other1;
        string first = told.Length > 0 ? Pick(Notes[told[0]], told[0] switch { Point.Hard => dish.Hard, Point.Golden => dish.Golden, Point.Soft => dish.Soft, Point.Green => dish.Green, Point.RawFish or Point.Crisp or Point.Flaky => dish.Fish, _ => "" }) : ""; return (stars, met, first + (first.Length > 0 ? "\n" : "") + Pick(Hearts[heart], ""));
        string Pick(string[] of, string name) { var all = of.Select(t => t.Replace("{n}", name)).ToArray(); var fresh = all.Where(t => !last.Contains(t)).ToArray(); if (fresh.Length == 0) fresh = all; return fresh[whim.Next(fresh.Length)]; }
    }
    private Func<Dish, bool> Missing { get; init; } = d => !d.Venison;

    private static Dictionary<T, string[]> Read<T>(string text) where T : struct, Enum => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(l => l.Split('|', StringSplitOptions.TrimEntries)).ToDictionary(p => Enum.Parse<T>(p[0]), p => p[1..]);

    public static readonly MeatGuest[] All =
    [
        new("腹ぺこの猟師", "肉だ。腹にたまるやつを頼む", d => d.Venison && !d.Pot && d.Grams >= 60)
        {
            Eyes = [Point.Bone, Point.Crust, Point.Juicy, Point.Tender], Notes = Read<Point>("""
                Raw | 中が生だ。山でも、こうは食わん。 | おい、中はまだ生だぞ。
                RawFish | {n}の身が、まだ透きとおってたぞ。 | {n}が生だ。熊なら喜ぶがな。
                Crisp | {n}の皮がぱりぱりで、頭までいけた。 | 焼けた{n}、かじりつくのが一番だ。
                Flaky | {n}の身が、ほろっとほどけたぞ。 | ふっくらした{n}も、悪くないな。
                Charred | 焦げてるな。口の中が炭だ。 | 苦い。焦げた味しかしない。
                Hard | {n}が、まだかたい。 | {n}は、芯が残ってたな。
                Salty | しょっぱい。水筒が空になった。 | 塩がきつい。水をくれ。
                Numb | しびれて、舌の感覚がない。 | 山椒が多い。口が他人のものみたいだ。
                Dry | かたい。あごが疲れた。 | 中までぱさぱさだ。干し肉を思い出した。
                Pale | 焼き色が薄いな。香ばしさが足りん。 | 肉の色が白い。火が遠かったか。
                Weak | 汁が、ほとんど湯だ。 | 薄い。湯を飲んでるみたいだ。
                Bland | 味がぼんやりしてる。 | 塩気が、ほとんどしない。
                Hairy | 毛がついてる。手間をはぶいたな。 | 皮ごとか。毛が歯にはさまった。
                Bone | 骨を持って、かぶりついた。 | 骨のまわりが、いちばんうまい。
                Lone | 草だけか。鹿になった気分だ。 | 葉っぱだけでは、山は歩けん。
                Thin | 薄い肉だが、何枚でもいける。 | 薄切りか。するする入るな。
                Red | 中が赤い。血の気が戻る味だ。 | 赤いところが、うまい。
                Broth | 汁が濃い。骨身にしみる。 | いいだしだ。椀を離せなかった。
                Golden | 焼けた{n}が、香ばしい。 | {n}の焼き目が、いい。
                Juicy | 皿の肉汁まで、残さずすくった。 | 肉汁がたまってる。いい肉だ。
                Tender | 煮えた肉が、ほろりとほどけた。 | 鍋の肉が、やわらかい。
                Crust | 焼き目が香ばしい。これが焚き火の味だ。 | 外がこんがりだ。匂いで腹が鳴った。
                Soft | {n}の香りがいい。 | {n}が、いい味だ。
                Green | {n}で、口がさっぱりする。 | {n}の苦みが、悪くない。
                Miso | 味噌が香ばしい。飯がほしくなる。 | 味噌の匂いで、腹がまた減った。
                Sansho | 山椒がきいてる。もう一口いける。 | 山椒の香りで、鼻が起きた。
                """), Hearts = Read<Heart>("""
                Met3 | これだよ、これ。明日も山へ行ける。 | 文句なしだ。黙って食った。
                Met2 | だが、腹はふくれた。ごちそうさん。 | 腹にはたまった。また来る。
                Met1 | 肉を出してくれたのは、ありがたい。 | 量はよかった。惜しいな。
                Lack2 | 肉と言ったはずだ。……だが、うまい。 | 肉ではなかったが、皿は空にした。
                Lack1 | 肉と言ったはずだ。腹が鳴ってる。 | 頼んだのは肉だ。夢で食うことにする。
                Other2 | かぶりつく肉を頼んだんだが、これも悪くない。 | もっと腹にたまるのを思ってたが、うまかった。
                Other1 | かぶりつく肉を頼んだんだがな。 | これでは、腹の虫がおさまらん。
                Bad | 悪いが、残した。 | 腹は減ってるのに、手が止まった。
                """)
        },
        new("沢を登ってきた人", "体が冷えた。温かい汁がほしい", d => d.Pot)
        {
            Eyes = [Point.Broth, Point.Tender, Point.Soft], Missing = d => !d.Pot, Notes = Read<Point>("""
                Raw | 肉の中が、まだ生でした。 | かんだら、中が生の色をしていました。
                RawFish | {n}の骨のまわりが、まだ生でした。 | {n}は、もう少し火のそばに置きたかったです。
                Crisp | {n}の皮がぱりっと鳴って、うれしくなりました。 | 沢で見た{n}が、こんなに香ばしいなんて。
                Flaky | {n}の身がふっくらで、ほっとしました。 | やわらかい{n}で、力が抜けました。
                Charred | 焦げた苦みが、のどに残りました。 | 黒く焦げたところが、苦かったです。
                Hard | {n}が、まだこりこりとかたくて。 | {n}に、火が届いていませんでした。
                Salty | しょっぱくて、沢の水が恋しくなりました。 | 塩が強くて、のどが渇きました。
                Numb | 山椒が強くて、くちびるがしびれています。 | しびれて、味がわからなくなりました。
                Dry | 肉がかたくて、かむ音ばかり聞いていました。 | 肉は、中までしっかり焼けてぱさぱさでした。
                Pale | 肉の焼き色が薄くて、少しさびしい味でした。 | 焚き火の香りが、肉にあまり移っていなくて。
                Weak | 汁は、まだお湯に近い味でした。 | 透きとおった汁で、味も透きとおっていました。
                Bland | 味は、とても静かでした。 | 塩気が遠くて、少しさびしい味でした。
                Hairy | 毛が、口の中に残りました。 | 毛皮がついたままで、少し驚きました。
                Bone | 骨を持つと、手まで温まりました。 | 骨のそばの身が、しっとりしていました。
                Lone | 野草だけのお皿は、沢の朝みたいに涼しくて。 | 葉っぱの涼しさで、また沢に戻った気分です。
                Thin | 薄切りの肉が、かじかんだ手でも食べやすくて。 | 薄い肉が、すっと口に入りました。
                Red | 赤みの残った肉が、しっとりしていました。 | 肉の赤いところに、力をもらいました。
                Broth | だしの濃い汁が、おなかの底まで届きました。 | 湯気まで、いいだしの匂いでした。
                Golden | こんがりした{n}が、熱々でした。 | 焼けた{n}の香りに、ほっとしました。
                Juicy | お皿の肉汁が温かくて、最後まですくいました。 | 肉汁を、スープのようにいただきました。
                Tender | 煮えた肉が、ほろっとほどけました。 | やわらかい肉が、汁によくなじんでいました。
                Crust | 香ばしい焼き目に、焚き火のぬくもりがありました。 | こんがりした肉の匂いで、元気が出ました。
                Soft | {n}の香りに、ほっとしました。 | {n}が、いい香りでした。
                Green | {n}の緑が、目にもうれしかったです。 | {n}のほろ苦さで、目が覚めました。
                Miso | 味噌の味に、家を思い出しました。 | 味噌の香りが、体にしみました。
                Sansho | 山椒の香りが、沢の風みたいでした。 | 山椒で、体の奥がすっと軽くなりました。
                """), Hearts = Read<Heart>("""
                Met3 | 指先まで、すっかり戻ってきました。 | あったまりました。もう一度、沢を登れそうです。
                Met2 | 椀を持つ手が、やっと温まりました。 | それでも、体の芯はぽかぽかです。
                Met1 | 温かい汁を出してくれて、うれしかったです。 | 湯気には、ほっとしました。
                Lack2 | 汁ではなかったけれど、おいしかったです。 | 汁を待っていたのに、気づけば食べ終えていました。
                Lack1 | 温かい汁を、まだ夢に見ています。 | 汁ではなかったので、手は冷たいままです。
                Other2 | 思っていた汁とは違うけれど、おいしかったです。 | 思っていたものとは違うけれど、温まりました。
                Other1 | 思っていた汁とは、少し違いました。 | もう少し、火のそばにいさせてください。
                Bad | ごめんなさい、食べきれませんでした。 | 今夜は、焚き火だけであたたまります。
                """)
        },
        new("きのこ採りの名人", "きのこを食べさせてくれ", d => d.Mushroom)
        {
            Eyes = [Point.Golden, Point.Soft, Point.Broth], Missing = d => !d.Mushroom, Notes = Read<Point>("""
                Raw | 肉の中まで、火が通っとらん。 | 肉の中が生だ。山では命取りだよ。
                RawFish | {n}が生焼けだ。山では火を通すもんだよ。 | {n}の中が、まだ冷たかったね。
                Crisp | {n}の焼けた皮が、いい香りだったね。 | この{n}、皮から先に食べてしまったよ。
                Flaky | {n}の身が、箸でほろりとほぐれたね。 | 川の香りのする、やさしい{n}だった。
                Charred | 焦がしたな。香りが煙に負けとる。 | 黒焦げは、どんな山の幸も同じ味だ。
                Hard | {n}がまだかたい。香りも眠ったままだ。 | {n}に、まだ火が通っとらんよ。
                Salty | 塩が勝ちすぎて、山の香りが隠れた。 | しょっぱい。香りがどこかへ行ったよ。
                Numb | 山椒は、ひとつまみで足りるんだがね。 | 山椒をかけすぎだ。舌が動かん。
                Dry | 肉は焼けすぎて、縄みたいだ。 | 肉がかたい。わしの歯でもひと苦労だ。
                Pale | 肉に焼き目がなくて、香りが寂しい。 | 肉の焼き色が、まだ浅いね。
                Weak | 汁に、だしが出ておらん。 | 汁が若い。まだ湯の顔をしとる。
                Bland | 香りはあるが、塩が遠い。 | 塩気が、ほとんど感じられん。
                Hairy | 毛がついとるよ。獣道の味だ。 | 毛皮のほうは、食べられなかったよ。
                Bone | 骨のきわが、いい味だ。 | 骨つきとは、豪勢だねえ。
                Lone | 野草だけとは、また潔いね。 | 葉っぱばかりの皿も、春なら風流だが。
                Thin | 肉の薄さが、いい仕事だ。 | 薄く切った肉は、口の中でほどけるね。
                Red | 肉の中の赤みが、見事だ。 | 肉がしっとり赤い。火を見とったね。
                Broth | このだし、山がまるごと入っとる。 | 汁が濃い。いい香りが鼻に抜けた。
                Golden | {n}がこんがりして、香りが立っとる。 | この{n}の焼き目、ほれぼれするね。
                Juicy | 皿の肉汁が、またうまい。 | 肉汁まで、ぬぐって食べたよ。
                Tender | 鍋の肉が、とろりと煮えとる。 | 煮えた肉が、汁の味を吸っとるね。
                Crust | 肉の焼き目が、香ばしいね。 | 肉はこんがり、いい匂いだ。
                Soft | {n}の香りが生きとる。 | {n}に、ちょうどよく火が入っとる。
                Green | {n}の香りも、なかなかのものだ。 | {n}とは、いいところに目をつけた。
                Miso | 味噌は、山の幸によく合う。 | 味噌の使い方を、心得とるな。
                Sansho | 山椒か。林のふちの匂いがする。 | 山椒の香りが立っとる。いい仕上げだ。
                """), Hearts = Read<Heart>("""
                Met3 | うん、いい採り方で、いい火だ。弟子にしたい。 | こんなきのこは、久しぶりだよ。
                Met2 | きのこは、やっぱりいいもんだ。 | きのこに免じて、いい夜にしよう。
                Met1 | きのこを出してくれた心意気は、買うよ。 | きのこには、少し気の毒だったね。
                Lack2 | きのこは無かったが、これはこれでうまい。 | きのこを待っとったが、箸は止まらなんだ。
                Lack1 | きのこの話をした気がするんだがね。 | きのこは、明日また自分で採るとするか。
                Other2 | 思っていた皿とは違うが、うまいよ。 | これはこれで、いい味だ。
                Other1 | 思っていた皿とは、違ったね。 | ちょっと惜しい皿だ。
                Bad | すまんが、これは山に返すよ。 | 長く生きとるが、これは食べられん。
                """)
        },
        new("山小屋の主人", "肉は、中が赤いくらいが好きでね", d => d.Venison && !d.Pot && d.Core is >= 45 and < 59)
        {
            Eyes = [Point.Red, Point.Juicy, Point.Crust], LikesRed = true, Notes = Read<Point>("""
                Raw | 赤いのは好きだが、これは生だね。 | 中に、火がまったく届いていなかったよ。
                RawFish | {n}は、赤いままだと困るんだ。 | {n}の芯が生だったよ。惜しいね。
                Crisp | {n}の皮の焦げ目が、酒を呼ぶね。 | {n}は、皮がいちばんうまいんだよ。
                Flaky | {n}の身が、しっとりしていたよ。 | {n}に、ていねいに火が入っていたね。
                Charred | 外が炭になっていたよ。 | 焦げの苦みが、ずっと残ったね。
                Hard | {n}が、まだかたかったね。 | {n}は、火の通りが足りなかったよ。
                Salty | 塩が強くて、つい水差しを空けたよ。 | しょっぱかったね。汗をかいた日ならよかったが。
                Numb | 山椒が多くて、舌がしびれたよ。 | しびれたね。味見をしなかったのかい。
                Dry | 中まで、すっかり火が通っていたね。 | 肉がかたくて、ナイフが止まったよ。
                Pale | 肉の外側に、焼いた香りが少ないね。 | 肉の焼き目が、ずいぶん控えめだったよ。
                Weak | 汁は、まだお湯の味だったよ。 | だしが出る前の汁だったね。
                Bland | 塩気が控えめで、味が遠かったね。 | もう少しで味がする、というところだったよ。
                Hairy | 毛が残ってるね。もうひと手間だ。 | 毛皮は、敷物にしたかったな。
                Bone | 骨のきわが、ほんのり赤い。いいね。 | 骨つきは、手で食べるにかぎる。
                Lone | 野草だけの皿は、朝飯なら悪くない。 | 緑ばかりで、うちのヤギが喜びそうだ。
                Thin | 薄切りの肉が、きれいに並んでいたね。 | 薄く切ってあって、食べやすかったよ。
                Red | この赤さ。火の扱いをわかってるね。 | 切り口が、夕焼けみたいに赤かったよ。
                Broth | だしの濃い、いい汁だった。 | この汁、うちの小屋でも出したいね。
                Golden | {n}の焼き加減が、見事だったよ。 | こんがりした{n}が、酒を呼ぶね。
                Juicy | 皿に溜まった肉汁は、最後まですくったよ。 | 肉汁がじんわり出て、いい皿だったね。
                Tender | 鍋の肉は、やわらかく煮えていたね。 | 煮込んだ肉が、ほろりと崩れたよ。
                Crust | 外の焼き目が、香ばしかったよ。 | 焼いた肉の匂いが、小屋まで届きそうだ。
                Soft | {n}が、いい香りだったね。 | {n}の味が、しみじみうまかったよ。
                Green | {n}とは、気が利くね。 | {n}の苦みが、後をひいたよ。
                Miso | 味噌とは、いい手だね。うちでも出したいよ。 | 味噌の香ばしさで、酒がほしくなったよ。
                Sansho | 山椒の香りが、味をしめてるね。 | 山椒をひとふり。わかってるね。
                """), Hearts = Read<Heart>("""
                Met3 | 今夜は、小屋を閉めて来たかいがあった。 | 好みを覚えてくれる店は、貴重だよ。
                Met2 | 赤いところは、好みだったよ。 | 焼き加減は、頼んだとおりだったね。
                Met1 | 赤く仕上げてくれたのは、うれしいよ。 | 焼き加減は悪くない。惜しかったね。
                Lack2 | 肉ではなかったが、悪くない夜だ。 | 赤い肉の気分だったが、これもうまいね。
                Lack1 | 肉の話をしたつもりだったんだがね。 | 赤い肉は、また今度の楽しみにするよ。
                Other2 | 赤いのが好きだと言ったが、これもうまかったよ。 | 好みの赤さとは違うが、きれいに食べたよ。
                Other1 | 思っていた肉とは、違っていたね。 | 中の赤い肉を、楽しみにしていたんだが。
                Bad | 悪いね、ひと口でやめておいたよ。 | これは、客に出す前に味見がいるね。
                """)
        },
        new("山の写真家", "肉と緑、両方のった皿がいいな", d => d.Venison && d.Herb)
        {
            Eyes = [Point.Green, Point.Red, Point.Golden], Notes = Read<Point>("""
                Raw | 切り口が生のままで、カメラを置いた。 | 色は鮮やかだけど、肉の中は生だった。
                RawFish | {n}の身が、まだ半分透けてた。 | {n}が生で、シャッターを切る手が止まった。
                Crisp | {n}の皮のひびが、金色に光ってた。 | こんがりした{n}、まず一枚撮ったよ。
                Flaky | {n}の白い身が、湯気の中できれいだった。 | ふっくらした{n}に、ピントが合った。
                Charred | 真っ黒で、露出を間違えたかと思った。 | 焦げの黒が、画面の半分を占めてた。
                Hard | {n}が、見た目どおりかたかった。 | {n}は絵になるけど、まだかたい。
                Salty | 見た目はいいのに、塩で目が覚めた。 | しょっぱくて、ピントが合わない味だ。
                Numb | 山椒でしびれて、シャッターが押せなかった。 | 口がしびれて、しばらく笑えなかった。
                Dry | 肉の断面が灰色で、かたかった。 | 肉は、色も水気も飛んでた。
                Pale | 肉の焼き色が浅くて、影が足りない絵だ。 | 肉が白っぽくて、少し眠い写真になった。
                Weak | 汁が透きとおりすぎて、味まで透明だ。 | 汁の色が、まだお湯だった。
                Bland | 見た目より、味がおとなしい。 | 色はあるのに、塩気が写っていない。
                Hairy | 毛が写りこんでる。食べるには勇気がいる。 | 野性的すぎた。毛がそのままだ。
                Bone | 骨の曲がり方が、絵になる。 | 骨つきの一枚、まず撮ってから食べた。
                Lone | 緑一色。きれいだけど、おなかは鳴ってる。 | 葉っぱの接写なら、最高の被写体だ。
                Thin | 薄切りの重なりが、花びらみたいだ。 | 薄い肉に、焚き火が透けて見えた。
                Red | 切り口の赤が、焚き火によく映える。 | 肉の赤が、今日一番の色だった。
                Broth | 汁の色が深い。味も、そのまま深い。 | 湯気ごと撮りたい、濃い汁だ。
                Golden | {n}の焼き色が、金色に光ってた。 | こんがりした{n}、逆光で撮りたい。
                Juicy | 皿に光る肉汁を、夢中で撮った。 | 肉汁の照りが、たまらない。
                Tender | 鍋の肉が、やわらかい光みたいにほどけた。 | 煮えた肉は地味だけど、味は主役だ。
                Crust | 肉の焼き目の陰影が、いい。 | こんがりした肉は、それだけで絵になる。
                Soft | {n}の形が、いい味を出してる。 | {n}の丸みに、つい寄って撮った。
                Green | {n}の緑が、焚き火に映えてる。 | {n}の緑が入ると、絵が生き生きする。
                Miso | 味噌の照りが、焚き火の色とそっくりだ。 | 味噌の匂いまで、写せたらいいのに。
                Sansho | 山椒の緑の粒が、いいアクセントだ。 | 山椒の香りで、背筋が伸びた。
                """), Hearts = Read<Heart>("""
                Met3 | 肉と緑。食べる前に、十枚撮ったよ。 | 表紙に決まり。味も、文句なし。
                Met2 | 肉と緑の色合いは、ちゃんと残したよ。 | いい皿だ。写真も、おなかも満足。
                Met1 | 肉と緑の組み合わせは、うれしかった。 | 構図はよかった。味は、次の一枚に期待。
                Lack2 | 肉も写したかったけど、味はよかった。 | 肉はないけど、いい一枚になった。
                Lack1 | 肉と緑を、思い描いてたんだけどな。 | 肉の場所が、空いて見える。
                Other2 | 緑が見あたらないけど、味はよかった。 | 緑はなかったけど、おいしく食べた。
                Other1 | 緑を探して、しばらく眺めてしまった。 | 緑がないと、少しさびしい絵だ。
                Bad | 写真だけにして、フォークは置いた。 | これは、撮らないでおくよ。
                """)
        },
        new("歯の弱いおじいさん", "肉は薄く切ってもらえるかい", d => d.Venison && (d.Sliced || d.Pot))
        {
            Eyes = [Point.Thin, Point.Tender, Point.Broth], Notes = Read<Point>("""
                Raw | 肉の中が生でなあ。かみ切れんかった。 | 生の肉は、この歯には手ごわいよ。
                RawFish | {n}が生では、おなかがこわいのう。 | {n}は、もうちっと焼いておくれ。
                Crisp | {n}の皮が香ばしくて、昔を思い出したよ。 | こんがりの{n}、しっぽまで食べたよ。
                Flaky | {n}がやわらかくて、歯がなくても平気じゃ。 | ほろほろの{n}で、助かったよ。
                Charred | 焦げて、ばりばり音がしたよ。 | 焦げが苦くて、お茶がほしくなった。
                Hard | {n}がかたくて、歯が負けたよ。 | {n}は、まだかたかったなあ。
                Salty | 塩がきつくてなあ。医者に叱られそうだ。 | しょっぱくて、目がしょぼしょぼしたよ。
                Numb | しびれてなあ。入れ歯が浮いたかと思ったよ。 | 山椒がきつくて、口がまだびりびりするよ。
                Dry | 焼けた肉がかたくて、長い夜になったよ。 | よく焼けた肉で、あごがくたびれたなあ。
                Pale | 肉の焼き色が、わしの髪みたいに白いよ。 | 肉の香ばしさが、もの足りんかったなあ。
                Weak | 汁は、白湯みたいにやさしかったよ。 | 汁が薄くて、昔の山小屋を思い出したよ。
                Bland | 年寄りの舌には、味が薄かったなあ。 | 塩気が、どこかで道に迷っとるようだ。
                Hairy | 毛が入れ歯にからまってねえ。 | 毛皮は、わしにはかめんよ。
                Bone | 骨のまわりは、昔からの好物だよ。 | 骨をしゃぶるのは、何年ぶりかねえ。
                Lone | 葉っぱだけだと、口の中が忙しいなあ。 | 草の筋が、歯にはさまってしまったよ。
                Thin | 薄い肉は、ありがたいねえ。 | こんなに薄く切ってくれて、うれしいよ。
                Red | 肉がしっとりして、赤いところがうまいなあ。 | 赤みの残った肉は、味が濃いねえ。
                Broth | だしのきいた汁が、しみるねえ。 | 汁がうまくて、おかわりしたくなったよ。
                Golden | こんがりした{n}が、いい匂いだったよ。 | 焼けた{n}は、昔からの好物でなあ。
                Juicy | 肉汁だけでも、ごちそうだよ。 | 皿の肉汁を、ゆっくり味わったよ。
                Tender | よく煮えた肉は、歯がなくても食べられるねえ。 | 肉がほろほろで、助かったよ。
                Crust | 肉の焼けた匂いで、若いころを思い出したよ。 | 香ばしい肉だったなあ。
                Soft | {n}がやわらかくて、いい味だよ。 | {n}は、この歯にもやさしいねえ。
                Green | {n}は、体によさそうだねえ。 | {n}の苦みは、大人の味だよ。
                Miso | 味噌の味は、ほっとするねえ。 | 味噌の匂いで、おふくろを思い出したよ。
                Sansho | 山椒の香りは、久しぶりだねえ。 | 山椒がぴりっとして、目が開いたよ。
                """), Hearts = Read<Heart>("""
                Met3 | こんなに食べたのは、何年ぶりかねえ。 | ばあさんにも、食べさせたかったよ。
                Met2 | ゆっくり、全部いただいたよ。 | この歯でも、ちゃんと食べられたよ。
                Met1 | 食べやすくしてくれた気持ちは、うれしいよ。 | 歯のことを覚えていてくれて、ありがとうよ。
                Lack2 | 肉ではなかったが、よく食べたよ。 | 肉はまた今度だなあ。これもうまかったよ。
                Lack1 | 薄い肉を、楽しみにしとったんだがなあ。 | 肉は、どこかに隠れとるのかい。
                Other2 | 厚めの肉で、時間はかかったが、うまかったよ。 | かむのは大変だったが、いい味だったよ。
                Other1 | 厚い肉は、この歯では難しくてなあ。 | 薄い肉を頼んだつもりだったんだが。
                Bad | すまんなあ、ひと口で降参だよ。 | これは、若い人にまかせるよ。
                """)
        },
    ];

    /// <summary>Every guest before every kind of dish, written to a file to be read, and what can be told by rule.</summary>
    public static bool Check(string file)
    {
        var text = new System.Text.StringBuilder(); bool passed = true; void Say(string what, bool ok) { passed &= ok; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); }
        Say("two ways or more to say everything", All.All(g => Enum.GetValues<Point>().All(p => g.Notes[p].Distinct().Count() >= 2) && Enum.GetValues<Heart>().All(h => g.Hearts[h].Distinct().Count() >= 2)));
        var roast = new Dish(false, true, false, false, false, 56, 120, Crust: .5f, Juicy: true, Fond: 3); var pot = new Dish(true, true, true, false, false, 75, 90, Broth: .6f, Soft: "しいたけ");
        var fried = new Dish(false, false, false, false, false, 0, 0, Fish: "ヤマメ", Crisp: true);
        (string Name, Dish Of, int Quality)[] cases =
        [
            ("よく焼けた赤い肉", roast, 3), ("レアの肉", roast with { Core = 50, Juicy = false }, 2), ("薄切りの赤い肉", roast with { Sliced = true }, 3), ("赤い肉と野草", roast with { Herb = true, Green = "クレソン" }, 3), ("肉ときのこの鍋", pot, 3), ("焼ききのこ", new(false, false, true, false, false, 0, 0, Golden: "しいたけ", Soft: "しいたけ"), 3), ("野草だけ", new(false, false, false, true, false, 0, 0, Green: "のびる"), 1), ("野草、しんなり", new(false, false, false, true, false, 0, 0, Green: "のびる"), 2),
            ("中くらいに焼けた肉", roast with { Core = 62, Juicy = false, Fond = 2 }, 2), ("焼きすぎた肉", roast with { Core = 75, Juicy = false, Fond = 1 }, 1), ("焼き色の薄い肉", roast with { Crust = .1f, Fond = 2 }, 2), ("塩の薄い肉", roast with { Salt = -1, Fond = 2 }, 2), ("塩の多い肉", roast with { Salt = 1, Fond = 2 }, 2), ("焦げた肉", roast with { Charred = true, Fond = 0 }, 0), ("生の肉", roast with { Core = 30, Raw = true, Fond = 0 }, 0),
            ("ヤマメの塩焼き", fried, 3), ("ヤマメの塩焼きと野草", fried with { Herb = true, Green = "行者にんにく" }, 3), ("皮の焼けていないヤマメ", fried with { Crisp = false }, 2), ("生のヤマメ", fried with { Crisp = false, RawFish = true }, 1), ("塩の薄いヤマメ", fried with { Salt = -1 }, 2), ("焦げたヤマメ", fried with { Charred = true }, 0), ("ヤマメの味噌汁", new(true, false, false, false, false, 0, 0, Broth: .6f, Miso: true, Fish: "ヤマメ"), 2), ("鹿とヤマメの皿", roast with { Fish = "ヤマメ", Crisp = true }, 3),
            ("骨付きの肉", roast with { Bone = true }, 3), ("毛皮のついた肉", roast with { Hairy = true, Crust = .1f, Fond = 1 }, 1), ("味噌焼き", roast with { Miso = true }, 3), ("味噌焼きに山椒", roast with { Miso = true, Sansho = true }, 3), ("山椒の香る焼き色の薄い肉", roast with { Crust = .1f, Sansho = true, Fond = 2 }, 2), ("山椒の多い肉", roast with { Numb = true, Fond = 2 }, 2), ("きのこの味噌汁", new(true, false, true, false, false, 0, 0, Broth: .6f, Soft: "しいたけ", Miso: true), 2), ("山椒の香る鍋", pot with { Miso = true, Sansho = true }, 3),
            ("塩の薄い鍋", pot with { Salt = -1 }, 2), ("だしの薄い鍋", pot with { Broth = .1f }, 1), ("生の肉の鍋", pot with { Core = 40, Raw = true }, 1), ("塩の多い焼ききのこ", new(false, false, true, false, false, 0, 0, 1, Golden: "まいたけ", Soft: "まいたけ"), 2), ("生のきのこ", new(false, false, true, false, false, 0, 0, Hard: "しいたけ"), 1), ("焦げたきのこ", new(false, false, true, false, false, 0, 0, Charred: true), 0),
        ];
        var whim = new Random(1); int longest = 0; bool fresh = true, whole = true, told = true, fair = true;
        foreach (var g in All)
        {
            text.AppendLine($"■ {g.Name}　「{g.Wish}」");
            foreach (var (name, dish, quality) in cases)
            {
                string last = ""; for (int n = 0; n < 6; n++)
                {
                    var (stars, met, words) = g.Judge(dish, quality, whim, last); if (n < 2) text.AppendLine($"{name}　{new string('★', stars)}{new string('☆', 3 - stars)}{(met ? "　注文どおり" : "")}　{words.Replace("\n", "")}"); longest = Math.Max(longest, words.Length);
                    fresh &= last.Length == 0 || !words.Split(['。', '\n'], StringSplitOptions.RemoveEmptyEntries).Any(s => s.Length > 3 && last.Contains(s)); last = words; whole &= !words.Contains('{') && words.EndsWith('。');
                    // What is not in the dish is not praised: the wish may name it, the first part of the review may not.
                    string first = g.Notes.Values.SelectMany(v => v).Select(v => v.Replace("{n}", dish.Hard + (dish.Hard.Length > 0 ? "" : dish.Golden.Length > 0 && words.Contains(dish.Golden) ? dish.Golden : dish.Soft.Length > 0 && words.Contains(dish.Soft) ? dish.Soft : dish.Green.Length > 0 && words.Contains(dish.Green) ? dish.Green : dish.Fish))).FirstOrDefault(v => words.StartsWith(v)) ?? "";
                    told &= first.Length > 0 && (dish.Venison || !first.Contains('肉')) && (dish.Fish.Length > 0 || !first.Contains("ヤマメ") && !first.Contains('魚') && !first.Contains("{n}")) && (dish.Mushroom || !first.Contains("きのこ")) && (dish.Juicy || !first.Contains("肉汁")) && (dish.Pot || !first.Contains('汁') || dish.Juicy); fair &= stars <= quality || g.LikesRed && dish.Core is >= 45 and < 54; if (!(told && whole && fresh)) { Console.WriteLine($"     {g.Name}, {name}: {words}"); told = whole = fresh = true; passed = false; }
                }
            }
            text.AppendLine();
        }
        Say($"no review is longer than 70 letters: {longest}", longest <= 70); Say("stars never above the dish, but for who likes it red", fair); var host = All[3]; Say($"rare meat wins all the stars of who likes it red: {host.Judge(cases[1].Of, 2, whim).Stars}, but not of others: {All[0].Judge(cases[1].Of, 2, whim).Stars}", host.Judge(cases[1].Of, 2, whim).Stars == 3 && All[0].Judge(cases[1].Of, 2, whim).Stars == 2);
        File.WriteAllText(file, text.ToString()); return passed;
    }
}
