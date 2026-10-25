# CPU Compose／Cookの待ち時間削減

2026-10-12。検査済みの不変Shader製品をcurrent job／Session snapshotで共有し、変更のない製品のbyteコピー・IR再parse・再emit・SPIR-V再decodeを省いた。依存keyの生成とIR／Source／ABI／layoutの照合、新候補の型検査とfresh診断は維持する。[契約・診断CLI](../spec/live-cpu-authoring-reuse-v1.md)。

固定した公開C#制作課題の反復8回では、Compose／CookのBuild中央値が **190.94→84.19ms（約56%削減）**、current threadの割当が **54.28→24.92MB（約54%削減）**。Snapshot準備・解放込みのReady中央値は191.56→84.76ms。初回Compileを含む全操作がこの時間になるとはしない。[記録の照合・全計測](../artifacts/live-cpu-authoring-20261012/completion.json)。

## 測ったものと変更

Windows CoreCLR Release。CPU fixtureではVulkanの能力を明示宣言し、実Deviceを作らず、以前のAureole LLM制作C／Dから公開式の係数だけ変えたEを使う。15作者Pass／History0、同Camera／clock1.6、default Surfaceは通常入口と同じ。作者LLMが新しい見た目課題を解いた評価ではない。

baseline／optimizedは同じ凍結C／D／E byteと、同じ初期Cook cacheの独立コピーから開始した。各製品でC prime、最初のD、初回新Cook E、D／Eの交互8変更を測定。primeと初回変更はwarm中央値から除外した。C# Compile・Module構築とBuild／Readyは別区間で、外部compiler／JIT／ファイルcacheの時間差は残る。

| warm 8変更の中央値 | baseline | optimized |
| --- | ---: | ---: |
| Compose／Cook Build | 190.937ms | 84.1856ms |
| Snapshot export・cleanup込みReady | 191.5608ms | 84.7604ms |
| current threadの累積割当 | 54,279,728bytes | 24,918,980bytes |
| 変更なし16製品の通常再読込 | 105.5996ms | 0ms／0件 |
| 変更なし16製品の検査済みreceipt照合 | なし | 0.0286ms |
| dependency生成17件 | 45.9535ms | 46.2583ms |
| EnvironmentLighting Bake | 12.8921ms | 13.5794ms |
| 製品file export | 0.5843ms | 0.5994ms |
| Snapshot export | 0.6067ms | 0.6399ms |

stageはCompose内の入れ子区間を含むため、足し合わせて総時間を作らない。Bakeはゲーム側既存hookから測定した。Buildの範囲はbaseline169.39～208.58ms、optimized67.71～108.25msで、固定小課題でもばらつきがある。

全warm変更で新Cook／Compiler startは0、16製品はsnapshotから再利用した。変更したD／Eの1製品は次のsnapshotに古い別keyを残さないためdisk hitになり、外部disk製品の通常検査は継続する。全11roundで同じPlan／Scene hash、ShaderのCost／Components／Bindings、file cache件数・bytesを確認した。Source hashは絶対pathも含むため、別出力directoryでは異なる。各roundのhashを同じ凍結作者byteとその絶対pathから再計算して照合した。

初回Eは両製品で新Cook1／Compiler1。Build702.62→368.84msだったが、外部Slang実行も385.14→231.10msと異なる。この全差をPackage再利用だけの改善率にしない。新Shaderの初回Compileは必要である。

## 再利用の所有と限定確認

post／material／gbuffer／gbuffer-lightingの4 familyに適用。通常のowned byte検査を通過したportable Packageだけを保持し、Coldの実PackagePathとhitのportable PackagePathを維持した。公開のManifest配列／ExportFilesは独立コピー。別ownerのsnapshotは不変dictionaryで、作者Module／callback／collectible TypeやGPU handleを保持しない。

current jobとsnapshotにはそれぞれ従来のfile32件／64MiBを保持し、receiptも独立した32件／64MiB論理payloadまでとした。超過時は通常のbyte検査へ戻る。論理payloadはowned file＋SPIR-V word＋canonical／reflection／layout本文で、node／CLR object overheadを含む実heap上限ではない。最終CPU E snapshotのreceiptは17件／7,577,072bytes。currentとsnapshotの共有instanceは重複計上があり得る。従来のfile容量と新しいreceipt容量を混ぜて「全体64MiB」としない。

[限定CPU14](../artifacts/live-cpu-authoring-20261012/cpu-reuse-checks/report.json)では4familyの初回memory validation／後続同instance reuse、portable path、独立export／Material metadata、違うkey／family／型、recipe拒否、BeginJob解放、別ownerの4receipt共有を確認した。fixtureは既存の検査済み製品をprivate cacheへseedし、compiler／GPUを使用しない。64MiB超過の実負荷試験は実行せず、容量fallback条件はコード監査と実jobの容量記録で確認した。一般Source行変更の診断全suiteは反復していない。

CPU benchmarkはbaseline／optimizedそれぞれ11collectible contextを退役し、残留0。最終focused BuildはVulkan28.35秒／Live7.95秒のwall time、警告0／error0。他のCore／Rendering／Rendering.Live製品は前工程の同hash DLLを明示再利用した。Build時間と実行中の作者編集の時間は別である。

## 実GPU・失敗旧版保持

GPU1／render thread、固定clock／Camera、driver pipeline cache明示off。1920×1080 producer／cold Capture、共有Game Viewの実Presentは1440×810へ縮小。C／D／Fをbaseline／optimizedの各engineで描画した。Fは新Cookが必要な別係数で、両cacheで新Cook1／Compiler1。実C／D／FのPNGが変更前・変更後でbyte単位で完全一致し、cold条件・Camera・History0も一致した。

| Reload観測各1回 | baseline Compose／Cook | optimized Compose／Cook | baseline最初の新Present | optimized最初の新Present |
| --- | ---: | ---: | ---: | ---: |
| 初回worker D、disk hit | 742.59ms | 799.51ms | 1052.51ms | 1176.19ms |
| 次のF、新Cook1 | 425.84ms | 342.86ms | 694.85ms | 598.65ms |

初回Dはworkerが初めてcompilerを確認する区間を含む。Slang版確認は641.56→741.73msで、最初の変更の総時間は短縮していない。FのGPU候補準備は9.67→8.79ms、検査8.96→9.97ms。単発の全待ち時間をCPU最適化だけの効果へ拡大しない。CPU反復中央値が今回の主な比較である。

optimizedでは同Uniformの分母を0にしたF候補を実GPUで`COLOR_SHADER_REPLACEMENT_NONFINITE: resource=user-color-cyan-response`として拒否した。拒否後Fと同Sourceへ戻したFは受理済みFのPNGと完全一致。復旧は既存のnumeric no-change、Compose34.88ms／最初の新Present120.80msだった。GPU交換の分類・検査範囲を緩めず、private scratch約166.1MiBと前段Motionは前工程の契約を維持する。

baseline19500／optimized10857の共有Present完了、通常画像readback／CPU転送0。各runを閉じ、producer561／561・603／603、consumer各25／25、discovery各76／76を回収した。NT export／consumer handle、process handleを閉じ、native live／allocation0、旧context3／5の残留0、背景worker／render thread閉鎖、failure／cleanupFailureなしを確認した。Captureは通常表示から分離して3／5回取得した。GPU速度や安定60FPSの評価は行っていない。

## 対象製品と途中失敗

baselineはbuild-baseline-v3のLiveと、build-baseline-v2と同hashのVulkanを使用。baseline-v3はCPU fixtureのbuildIdentityだけを64桁hashへ修正したLiveのfocused Build。optimizedはbuild-optimizedの両DLL。Source凍結、Build中・確認後のhash、再利用DLLと最終製品はcompletionから辿れる。

最初のinstrumentation Buildはnullable flowでCS8604が4件発生し、`restored!`を正しく照合した後で再Buildした。最初のCPU fixtureはbuildIdentityを64桁hash契約にしなかったためFRAME_BINDINGで停止し、exception stack中のcontext1が記録された。修正後11roundの残留0とは混ぜず、失敗原本を保存する。これはrendererの新しい正規入力での失敗や漏れの証拠とは扱わない。

## 次の優先

1. warmで約46ms残るGenerate／Wrap／hashの依存生成を、recipe・Stage／kind・packed policy・wrapper・ABIを明示keyにして再利用する。現在のC#行の失敗診断を古いIR cacheで上書きしない。
2. 最初のworkerのcompiler確認、Module構築とMain切替を分けて削減する。検査を無条件に外す形にしない。
3. 候補scratch容量、その後resource付きShader／Compute／Historyの制作課題と差分交換の範囲を広げる。

Environment Bakeは約13msで今回は手を付けなかった。Session永続復元、API探索と接続診断、一般LLM成功率・操作数／制作時間、全DebugConsole profile／SDK／NativeAOT／他Target、海の参考画質とGPU高速化／60FPSは残務として維持する。
