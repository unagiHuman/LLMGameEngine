namespace MeatVolumePrototype;

/// <summary>What the people write who watch. They answer to what has happened and to nothing else, blame nobody, and leave pauses; two lines at most are to be seen.</summary>
internal sealed class MeatChat(Random random)
{
    /// <summary>What can have happened. The later ones matter more: when several wait, the last of them speaks.</summary>
    public enum About { Begin, Idle, Look, Knife, Peeling, Slice, Fire, Bone, Nearer, Browned, Turned, Bare, Loose, Dished, RawPlate, Burnt, Close, Whole, Roll, RoastReady, Dig, Wrap, Steam, Open, Stack, Roof, Smoky, End }
    /// <summary>What can be said of it: where one cuts anywhere, nobody names the cut.</summary>
    private static string[] Of(About what) => MeatFlank.On ? [.. words[what].Where(w => !w.Contains("リブロース") && !w.Contains("骨付き"))] : words[what];
    private static readonly Dictionary<About, string[]> words = new()
    {
        [About.Begin] = ["鹿、まるごと一頭だ", "毛並みがきれい", "今日はさばくところから？"],
        [About.Idle] = ["焚き火の音、落ち着く", "森、静かだね", "ゆっくりで大丈夫", "この時間が好き"],
        [About.Look] = ["近くで見ると迫力ある", "おお、寄った", "毛の一本一本まで見える"],
        [About.Knife] = ["ナイフ、よく切れそう", "お、ナイフ持った", "どこから切るんだろう"],
        [About.Peeling] = ["皮、そうやってはぐのか", "きれいにはがれてく", "べりべりいってる", "この音、くせになる"],
        [About.Slice] = ["切り口がきれい", "すっと入った", "厚めがいいな", "骨付きだ"],
        [About.Fire] = ["焼き始めた！", "じゅーって聞こえる", "いい音してきた"],
        [About.Nearer] = ["もっと近くで見たい！", "焼けるところ、近くで見せて"],
        [About.Bone] = ["今の、骨の音だ", "骨のところは固いんだね", "骨と骨の間なら入りそう"],
        [About.Browned] = ["焼き色ついてきた", "おなか空いてきた", "いい感じに焼けてる"],
        [About.Turned] = ["裏返した", "反対側も見えた", "お、返した"],
        [About.Bare] = ["中はこんな色なんだ", "毛皮が取れた", "赤身がきれい"],
        [About.Loose] = ["外れた！", "おお、リブロースだ", "大きい塊が取れた"],
        [About.RawPlate] = ["まだ中が赤いね", "ここから焼くのかな", "火の通りが気になる"],
        [About.Dished] = ["盛り付けだ", "お皿にのると急にごちそう", "おいしそう……", "最高の一皿"],
        [About.Burnt] = ["焦げもまた香ばしい", "ちょっと黒くなってきたかも", "煙がすごい"],
        [About.Close] = ["うわ、近くで見るとすごい", "厚みまで分かるね", "ずっと見ていられる"],
        [About.Whole] = ["一頭まるごと焼くんだ！", "足までしっかり縛ったね", "この竿、鹿より長い！"],
        [About.Roll] = ["ゆっくり回ってる", "向こう側も見えた！", "回すたびに肉汁が落ちるね"],
        [About.RoastReady] = ["芯まで焼けた！", "切り口が見たいな", "そろそろ食べごろだね"],
        [About.Dig] = ["土、やわらかそう", "ざくざく掘れるね", "穴ができた！"],
        [About.Wrap] = ["葉でくるむんだ", "葉っぱの包みだ！", "中、どうなるかな"],
        [About.Steam] = ["湯気が出てきた", "ほわっと上がった！", "葉っぱの香りがしそう"],
        [About.Open] = ["お、開いた！", "中が見えてきた", "葉っぱがほどけてく"],
        [About.Stack] = ["石、積み始めた", "二段になった！"],
        [About.Roof] = ["それ、釜じゃない？", "屋根ができたね"],
        [About.Smoky] = ["煙がこもってきた", "隙間から煙が出てる"],
        [About.End] = ["おつかれさま！", "いいもの見た", "次も楽しみ", "また見に来るね"],
    };
    private const int Pause = 60 * 4, Shown = 60 * 8, Again = 60 * 25;
    private readonly Dictionary<About, int> told = []; private readonly Dictionary<About, List<string>> left = []; private readonly List<(string Text, int At, About What)> lines = []; private readonly List<(About What, int At)> waiting = []; private int last = -10000, happened;
    /// <summary>For checks: everything that was written, with what it answered to.</summary>
    public readonly List<(int At, About What, string Text)> Log = [];
    // The wrap can be opened again in a moment. Keep sound and reaction at the event.
    internal void Earth(About what, int tick, MeatSound? sound)
    {
        switch (what)
        {
            case About.Dig: sound?.Dig(); break;
            case About.Wrap: sound?.PickGreens(); break;
            case About.Steam: sound?.Steam(); break;
            case About.Open: sound?.TurnPage(); sound?.Peel(.25f); break;
        }
        happened = tick;
        if (!told.TryGetValue(what, out int was) || tick - was >= Shown) Write(what, tick);
    }
    // A second serving can change the answer before a queued remark is shown.
    public void Plate(bool raw, int tick)
    {
        var stale = raw ? About.Dished : About.RawPlate;
        waiting.RemoveAll(q => q.What == stale || raw && q.What == About.RoastReady);
        lines.RemoveAll(q => q.What == stale || raw && q.What == About.RoastReady);
        Tell(raw ? About.RawPlate : About.Dished, tick);
    }
    public void Tell(About what, int tick)
    {
        happened = tick; if (waiting.Any(w => w.What == what)) return; if (what != About.End && told.TryGetValue(what, out int was) && tick - was < Again) return; waiting.Add((what, tick));
    }
    public void Step(int tick)
    {
        lines.RemoveAll(l => tick - l.At > Shown); waiting.RemoveAll(w => tick - w.At > 60 * 5); // an answer that comes late no longer fits
        if (tick - last < (waiting.Any(w => w.What == About.End) ? 60 : Pause)) return;
        if (waiting.Count == 0) { if (tick - Math.Max(happened, last) > 60 * 22) Write(About.Idle, tick); return; }
        var next = waiting.MaxBy(w => w.What).What; waiting.RemoveAll(w => w.What == next); Write(next, tick);
    }
    /// <summary>Several at once, for the beginning and the end.</summary>
    public void Write(About what, int tick)
    {
        if (!left.TryGetValue(what, out var own) || own.Count == 0) left[what] = own = [.. Of(what)]; int n = random.Next(own.Count); string text = own[n]; own.RemoveAt(n); lines.Add((text, tick, what)); if (lines.Count > 2) lines.RemoveAt(0); told[what] = last = tick; Log.Add((tick, what, text));
    }
    public string[] Lines => [.. lines.Select(l => l.Text)];
}
