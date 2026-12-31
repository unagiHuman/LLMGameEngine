using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>The stages that can be chosen when the game starts: the restaurant itself, then what was built on the way to it. Start: the words the program is run with.</summary>
internal sealed record MeatStage(string Start, string Name, string About)
{
    public static readonly MeatStage[] All =
    [
        new("camp", "ワイルドレストラン", "鹿肉・きのこ・野草を好きに料理して、お客に出す"),
        new("hunt", "鹿をさばく", "鹿一頭から切り出して、焼いて、盛り付ける"),
        new(Home, "森で火を起こす", "鹿をさばき、石や枝を集めて自分の火で焼く"),
        new("night", "キャンプの夜", "火起こしから一皿まで、案内付き"),
        new("play --leg --hide --fire", "鹿の脚をさばく", "毛皮をはぎ、骨から肉を外して焼く"),
        new("play --fire", "焚き火の網", "塊の肉を切り、網で焼く"),
        new("play", "鉄板焼き", "塊の肉を切り、鉄板で両面を焼く"),
        new("play --skin", "膜をはがす", "肉をおおう薄い膜を切って、はがす"),
        new("play --kindle", "火起こし", "弓ぎりで火種を作り、炎にする"),
    ];
    /// <summary>What a player gets: the deer, straight away. The others are what was tried on the way; "menu" still lists them, for whoever builds the game.</summary>
    internal const string Hunt = "hunt --anywhere 55 --hip";
    public const string Home = Hunt + " --wild";
    /// <summary>So many of them stand large at the top.</summary>
    public const int Main = 3;
    public string[] Words => Start.Split(' ');
    public static UiBounds Place(int n) => n < Main ? new(260 + n * 480, 220, 460, 200) : new(260 + (n - Main) % 3 * 480, 520 + (n - Main) / 3 * 220, 440, 190);
    /// <summary>Compiled materials differ with what is drawn; an iPhone carries one set for each.</summary>
    public static string Materials(bool fire, bool leg) => leg ? "leg" : fire ? "fire" : "iron";
}

/// <summary>For a check that walks through all stages: where its pictures go, the stage it is at, and what it found.</summary>
internal sealed class MeatTour(string folder)
{
    public readonly string Folder = folder; public int At, End = MeatStage.All.Length; public bool Ok = true; public readonly List<string> Lines = [];
    public void Say(string what, bool ok) { Ok &= ok; string line = $"{(ok ? "ok  " : "FAIL")} {what}"; Lines.Add(line); Console.WriteLine(line); File.WriteAllLines(Path.Combine(Folder, "report.txt"), Lines); }
}
