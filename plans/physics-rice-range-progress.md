# 球形米の処理範囲と接線scratchの縮小

2026-10-12の続工程は[投影kernelとJIT境界](physics-rice-kernel-progress.md)。範囲限定Int64・端点投影と6methodのcompile policyを採用、R2R／接線zero算術は見送った。最終Default平均は12.65%／10.69%減だが新45/64Tickが予算超過で64Hz未達。以下は本工程の凍結製品・条件を維持した記録。

2026-10-12。[契約](../spec/physics-rice-range-v1.md)。明示SphereAdaptiveの支持を変更Body集合へ絞り、Orderから直後の支持へrank／seedを共有した。SphereCcd／SphereAdaptiveの接線scratchは144→112bytesへ縮める。現在探索の位置cacheと木SIMD二案は通常採用を見送り、[独立patch](../prototypes/physics-rice-range-candidates/README.md)と測定原本を保存した。個別候補と最終組合せの数値を分けて記録する。

## 固定条件と一致範囲

基準commitは`819dc7f2b22be5bae25457faf49a8b890e3c7591`、凍結製品は`/tmp/llmge-rice-range-baseline/product`。SDK10.0.401／CoreCLR10.0.12／Release managed Linux x64／Intel Xeon Platinum 8573C／worker1／profile=true。非trace比較は同processの独立ALC、旧新交互先行順、dry warm32後に元W09入力を再Loadし、各窓32Tickをあおりから測る。PGO／GC／affinityを変更しない。窓／laneを跨ぐ時間の大小を速度比較へ転用しない。Save・統計・oracle・work・reflection binding・自己検証はStep時計外。phaseは重なる内訳なのでTotalへ足し込まない。

- 初回：W09 Tick128／warm5,363／dt1024raw、input SHA `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`。
- 二回目：W09 Tick256／warm5,412／dt1024raw、input SHA `cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。

完了済み5lane×2窓の全warm32／measured32で全Save byte・整数29統計が旧新一致。measured32の既存Adaptive36／Coverage17／Geometry7項も全項一致し、各製品のReplay32／途中Load16suffixは追加workを含む全公開項が一致した。normal実初回準備数はprivate cache診断で、同じcold入力からのReplayでは照合し、Loadではcold化するため一致対象へ含めない。前工程の公開work／SaveのLoad検査は維持する。

独立double oracleは各測定窓で15,984,000pairを検査。初回の最大米間0.246759895mm／鍋0.230203144mm、二回目0.246422311mm／0.208592738mm、床0、escape0。最終Saveは初回`a2197b36943c82338d923a4ebd17cc0d9715500d71d82f60f78764194275f874`、二回目`1dc6a69c97fddef86acfcbc3997405d013389790b73c490d42a82741b9f8e41e`で全lane旧新一致。旧CCD・fresh160と最終組合せの確認は末尾の別製品・別runに記す。

## 個別採否と観測

### 支持touched：処理範囲削減を採用

成功したproduction支持callの後から次のlocal支持callまで、normal／frictionの成功済み線形速度書込のBodyをbitsetへ記録する。昇順Bodyの実速度と保存速度の比較を残し、同Bodyへの複数書込・相殺をchecked世代増分へ誤変換しない。bulk integration／restore・全行準備・cold／dt変更では元の全Body経路へ戻す。solveのcanonical順と部分失敗の書込順を維持する。追加payloadは1,000粒でbitset16word＝128bytes（配列object header別）。

focused18callは相殺1、lifecycle7、overflow1、部分書込4を含み成功。fixtureの全Body比較1,820→tracked273、copy2,340→926。既存16graph／96call full-scan参照とcutoff6,920（fallback1,750／overflow362）も一致。measured32の新診断は初回Body比較255／copy67,207／tracked31call、二回目218／75,844／26call。既存logical workは全項一致する。これを支持の全処理や全Tickの削減率とはしない。

初回max59.203230→63.465587msが悪化。二回目mean31.846863→32.003002ms、median31.760194→32.016317ms、超過26→27/32も悪化した。採用根拠は実訪問量と書込範囲の削減・厳密一致であり、全Step速度利益は未確定。

### tangent112B：固定scratch縮小を採用

SphereCcd／SphereAdaptive専用接線行を旧generic144bytesから112bytesへ縮める。Direction／JacobianA・B／ResponseA／inverse mass／Impulseを保持し、準備後不要なdenominatorと対称Applyで不要なResponseBを常設しない。省略したB応答のchecked否定自体はfactoryの元の位置で実行し、t0→t1のpartial assignment／warm復元とPrepared公開順、丸め・solve・Apply順を維持する。2列×32,768slotで固定payload2,097,152bytes（2MiB）を減らす。他modeへ同じlayoutを押し付けない。

初回packing BuildはProbeのtarget-typed `new(int,int,int) * ...`でCS8310、警告0／error1となり未測定。`packing-source-manifest.json`／`packing-build.log`を失敗原本として保持し、explicit型を付けたpacking-v2を別凍結source／製品へBuildした。packing-v2は警告0／error0、allocation7／factory66／refusal33／prepare6／apply18とauthority、SphereRows apply227／filter137（eligible76）、幾何58＋overflow4＋bowl11、checked順4caseを通過。

両窓meanは小幅に低下したが、初回max63.181426→90.649395ms、二回目max53.002848→55.443874msが悪化。二回目超過23→24/32。平均Tick割当も292→296.75bytes／284→288.75bytesと各4.75bytes増えた。全測定GCは0だが、固定scratch縮小をTick割当0や安定速度向上とはしない。2MiB削減と厳密一致を採用根拠とする。packing-only製品は速度書込の追跡hookと128bytesのbitsetを含むが、productionでは旧支持入口のままで追跡receiptを有効にしない。支持touchedと混ぜた時間とは解釈しない。

### GeoCurrent：見送り

同位置epochのaxis／distance squareと、contact witness versionに対応したdriftを共有する候補。12bytes×65,536pair＋2列int witness×32,768slotでpayload1,048,576bytes（1MiB）。focused51case（Current17／Drift4／Differential8／Future4／Invalidation14／Overflow6、分類は重複あり）は成功した。保存・旧workも一致した。

初回pair再利用83,538／実評価455,656、drift43,920／193,139、二回目pair114,773／497,327、drift66,291／217,338。管理費込みCurrentDiscoveryは両窓で悪化4.965335→5.087307ms／4.235904→4.254365ms。初回p9557.684507→65.438058ms、二回目mean23.186724→23.776633ms／max51.637273→61.913331msも悪化。1MiBと世代・warm rollback管理を加える利益が測定から確認できず、通常採用を見送る。測定v1には旧private CCD fixtureがtrial-warm helperを直接呼んだ際の新witness hookの互換不備があり、保存patchではAdaptive限定guardを加えた。正常なproduction CCDへこの新cacheは接続しない。修正後patchはapply検査済みだが、未測定の修正版時間やfixture結果を凍結v1へ付け替えない。

### Tree SIMD v1／v2：見送り

v1はdomain／nodeをquery中にvectorへpackし、signed整数のinclusive AABB判定をAVX2で実行する。追加配列はない。predicate6,448、collector1,410、refusal36、refit18、update4、reset4、旧CCDscalarを通過し、DFS順・容量拒否・旧workは一致。新TreeBoundsSimdTestsは初回2,923,033／二回目2,675,657、scalar0。query平均は両窓で悪化2.106128→2.379920ms／1.269145→1.491163ms。全Stepmean低下は他の未変更phaseにも出ており、query kernelの採用根拠にしない。

v2は成功Build／実Refit後のnode vectorを常設する。64byte重複payload×(2N−1)、1,000Bodyで127,936bytesを追加し、node128bytes。非AVX2 CPUでもこのpayloadが存在する。上記fixtureとvector lifecycle6を通過した。新prepared nodeは初回108,200／二回目103,377。初回queryは1.908328→1.631327msと下がったが、全Stepmean27.169813→30.914161ms、p9562.101142→117.366422ms、max76.333148→140.868269msが悪化。二回目query1.129844→1.278695ms／tree build.235996→.338596ms／p9541.936660→43.106145msも悪化。vector化・常設管理の明確な全体利益を確認できず、v1/v2とも通常採用を見送る。未採用source／製品／fixture原本を保持する。

## 個別全Step原本

| 候補／窓 | mean ms 旧→新 | median ms 旧→新 | p95 ms 旧→新 | max ms 旧→新 | 15.625ms超過 旧→新 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 支持touched／first | 19.438068→18.777817 | 15.421868→14.498689 | 56.136245→37.330248 | 59.203230→63.465587 | 15→13/32 |
| 支持touched／second | 31.846863→32.003002 | 31.760194→32.016317 | 58.918381→56.713629 | 114.395294→85.660725 | 26→27/32 |
| tangent112B／first | 20.984675→20.470242 | 17.449193→16.962156 | 57.429293→39.203435 | 63.181426→90.649395 | 19→18/32 |
| tangent112B／second | 23.422549→22.996024 | 20.405690→20.107728 | 42.092994→39.398598 | 53.002848→55.443874 | 23→24/32 |
| GeoCurrent／first | 25.665861→24.552609 | 17.325393→15.242695 | 57.684507→65.438058 | 96.951072→71.856179 | 20→15/32 |
| GeoCurrent／second | 23.186724→23.776633 | 19.129582→20.401270 | 44.120762→41.545238 | 51.637273→61.913331 | 23→20/32 |
| Tree SIMD v1／first | 36.030315→34.144141 | 29.532604→28.240282 | 91.177084→67.809148 | 112.293155→97.036497 | 28→29/32 |
| Tree SIMD v1／second | 30.284735→27.920632 | 27.649220→25.357475 | 51.722075→48.686891 | 53.456686→49.191825 | 29→29/32 |
| Tree SIMD v2／first | 27.169813→30.914161 | 22.302422→21.636868 | 62.101142→117.366422 | 76.333148→140.868269 | 25→24/32 |
| Tree SIMD v2／second | 25.078287→24.475036 | 21.850266→22.674978 | 41.936660→43.106145 | 76.458636→43.438584 | 24→24/32 |

各laneは基準819と個別比較し、全窓同一trajectoryだがホスト時系列／JIT状態は同じとは限らない。これらの時間を足して合成版の利益としない。全窓GC0。SDK／Windows描画／GPU／NativeAOT実行／他CPU・worker／長期host64Hzは未認証。旧工程の同一DLL短窓ばらつきも保持し、64Hz合格を主張しない。

| 対象phase平均ms | CurrentDiscovery | CoverageTreeQuery | CoverageTreeBuild | CoverageUpdate |
| --- | ---: | ---: | ---: | ---: |
| geometry／first | 4.965335→5.087307 | 1.268190→1.673894 | 0.239909→0.235510 | 1.390831→1.878980 |
| geometry／second | 4.235904→4.254365 | 1.142041→1.121861 | 0.252043→0.233867 | 1.255446→1.232219 |
| tree／first | 6.497089→6.565217 | 2.106128→2.379920 | 0.453227→0.378419 | 2.132730→2.852309 |
| tree／second | 5.507344→4.779703 | 1.269145→1.491163 | 0.239633→0.224436 | 1.619506→1.544668 |
| tree-v2／first | 4.750401→6.608846 | 1.908328→1.631327 | 0.344743→0.349232 | 2.034177→1.767400 |
| tree-v2／second | 4.289972→4.340754 | 1.129844→1.278695 | 0.235996→0.338596 | 1.286298→1.491670 |

phaseは計測付き通常Stepの内訳であり、単独kernelの費用ではない。

## 同DLL trace v2：尾の診断だけ

最初の`baseline-trace/collect.log`はprofile `cpu-sampling`がdotnet-trace collectで非対応となり失敗した。成功captureは`baseline-trace-v2/`、profileは`dotnet-sampled-thread-time`。traceも基準819の同Physics DLLを独立ALCへ読み、markerと収集を有効にした診断で、通常非trace比較へ混ぜない。

marker224start／224stop・valid=true・eventsLost0。JIT-start→MethodLoad対応5,136組、GC7組、unmatched0。measured64窓（旧32＋新32）でJIT相関interval overlap14窓（旧6／新8）、GC overlap0。全captureでGCが無かったという意味ではなく、測定外のcandidate load-suffix relative16／sequence209には1区間12.446965msが重なる。

candidate measured relative5／sequence75はPredictionIntegration37.051337ms、Step wall64.045885ms／threadCPU58.798788ms／marker65.700354ms。同threadのStepPersistent JIT相関区間は36.680539ms重なる。しかしphaseはdurationだけで絶対開始／終了時刻がなく、JITとPredictionIntegrationが完全に同じ区間かは確定できない。JIT intervalは排他的compiler CPUではなく、GC intervalもpauseやCPU時間とは限らない。sample件数はCPU millisecondsではない。両durationを引いて物理時間を計算せず、主因の断定にも使わない。

同DLL ALCのmean wall33.69132578125／38.780774375ms（差15.1061%）、mean CPU27.48429221875／30.52794725msも診断値。markerはRun bookkeepingを含みStep時計の外、収集負荷・tiering・JIT等の変動が残る。`baseline-trace-v2/summary.json`／`analysis/report.json`／`comparison/report.json`／`.nettrace`／speedscopeを結び、通常最適化の数値を置き換えない。

## 凍結製品・hash

以下は完了済み個別laneの製品。CoreのDLL SHA差だけからCore数値source変更を推定しない。最終合成版への付替えは禁止。

| 製品 | Physics SHA-256 | Core SHA-256 | RiceProbe SHA-256 |
| --- | --- | --- | --- |
| 基準819 | `e16cede927dc9b52e8efc7deef3fd56549d4cf48125815a306dec075ba328af8` | `103c51a026a3ab95691124a37dee1921e597a620430f3dfaf8b142b34283ad66` | `a6234569190ce97bd73174200f210da2556164d0e75e30fa97bfedd2c57c486e` |
| support | `130b7c66b2628586006f6a3b989cd5bea5522602f40eb62d9c8a46747cfe20f4` | `4001c9051b29be21e360d49e36a42b8132a43dc9b0c511873d5844fdcbaf1908` | `676788bbc807fba67f3b1d5c1cc9fa43cbea7fe5e7fe26da94abc4695a99a4e0` |
| packing-v2 | `e653020366c9fdb2157ee15cff63e20daa2e423362db77c32623e3bc7128e4bc` | `ca62d490342e1caf1963ffdcb553cdec75e2ffe05046dd1c9b98110bc5ce2b5a` | `60a612e0894e324f142eeaff9e8d8906267f349c24232263700174c23d53a0a0` |
| geometry | `8fdbec7d1f89ba4aae675e878d0df6962c3f0cabb13b8c6a6e876e0cce47fc94` | `10737dd40982b6f39ba4b4f691998bee209ac7b725d9f357852678141d18b2fe` | `a5eef15f133ef8d9d56eda1e03a44d690f5eeb9609cb976e001b3481c05fbe04` |
| tree | `e9ebd0462d465a4072f4ca38c83c5fe8455d236b64b86d93609664c0e0a6b589` | `edf62309667189ddd4c2d442e16e33ff1c7f680cc0a85f427d3f7772bafe1af1` | `3f020008e61a4ff916b37835bd6994bfd0fa28bf385f7bb2441c7a6b46b0f206` |
| tree-v2 | `c84814b2797f49c3e68d780b5f7665816446060072d091596d4ae3073b951587` | `835b1f32b270844011b111f5b726c7a1ae185d651e71ce4dea2c93431f68bbe0` | `53f643350f0cf96a62aeedbb3e918c2360c8f52dd52dda5b29ec5e91a78e56b2` |

比較Probeは`/tmp/llmge-rice-preparation-harness/product/Engine.Physics.RiceComparison.Probe.dll`、SHA `f209f3c88412b350483c0732c18493169de23172cb96c8c6499c6524731d57cc`。初回／二回目input hashは前記のとおり。trace SHAは`da26798004330979ee6c25b2dc3388ef41d2029bbd1f4dd893a968c65370ce2a`。

| source manifest | unique C# | configs | manifest SHA-256 |
| --- | ---: | ---: | --- |
| `baseline-source-manifest.json` | 207 | 6 | `a0bb12397c5235ac2e6fb229cd34f28eb90a1bf70297d148912fe0b8fe3680bc` |
| `support-source-manifest.json` | 209 | 7 | `12c17eb78899f6f6ce0fc22b1b877b740fd7f48cea898f493b8f657eefe8a82c` |
| `geometry-source-manifest.json` | 209 | 7 | `495eac9c3fdc572734beb4f15efe91553119f0dae019f82a00fa46577c10c4d2` |
| `packing-source-manifest.json` | 210 | 7 | `46a5a4839b4cd3b1586abe7e277bf8eb5a186231921dae51146db3b657f4ef34` |
| `packing-v2-source-manifest.json` | 210 | 7 | `c115727714e72839cc465d0237330847f9f396a536a78fd6def0a854f79eec12` |
| `tree-source-manifest.json` | 209 | 7 | `518e3267659d04b4d8e9fa750e9737f275fdea3b8051aac51e74fe7c60a2ea24` |
| `tree-v2-source-manifest.json` | 209 | 7 | `5e2b8b2370901f57d537d4b67d9639e606b3e436f8d90599d39d2e0dedab468f` |

原本root：`artifacts/physics-rice-range-cloud-20261012/`。各laneは独立の凍結source／製品を使い、最終組合せのhash・確認は末尾に分ける。

## 再現入口

完了済みrunの正確なrestore／Build／focused／比較引数は`stage1-command.sh`（support／geometry）、`packing-command.sh`（失敗）、`packing-v2-command.sh`、`tree-command.sh`、`tree-v2-command.sh`へ保存済み。private source／artifacts-path／lock overrideを使い、tracked lockを変更しない。同じoutput directoryへ再実行せず新しいabsolute directoryを使う。

```sh
/workspace/.tools/dotnet-10.0.401/dotnet /tmp/llmge-rice-preparation-harness/product/Engine.Physics.RiceComparison.Probe.dll   --baseline /tmp/llmge-rice-range-baseline/product   --candidate /tmp/llmge-rice-range-support/product   --input /workspace/LLMGameEngine/artifacts/physics-rice-scan-cloud-20261011/baseline-before-first/final.rice.bin   --output <new-absolute-directory> --warm 32 --ticks 32 --profile true --toss-at 0   --baseline-source 819dc7f2b22be5bae25457faf49a8b890e3c7591   --candidate-source /workspace/LLMGameEngine/artifacts/physics-rice-range-cloud-20261012/support-source-manifest.json
```

二回目inputは`/workspace/LLMGameEngine/artifacts/physics-rice-scan-cloud-20261011/baseline-before-second/final.rice.bin`へ、candidateはそれぞれ`/tmp/llmge-rice-range-geometry/product`／`/tmp/llmge-rice-range-packing-v2/product`／`/tmp/llmge-rice-range-tree/product`／`/tmp/llmge-rice-range-tree-v2/product`と対応するmanifestへ置き換える。異なるproductを既存reportのSource labelだけで置き換えない。

focusedは対応candidateのRiceProbeへ`--solver adaptive --shape sphere --ticks 1`と`--support-tracking-fixtures`／`--current-geometry-fixtures`／`--tangent-packing-fixtures`／`--coverage-tree-simd-fixtures`を指定し、各新absolute outputへ保存する。これは局所参照の確認で、whole-World品質・performance認証ではない。

## 支持Order→Support共有の個別確認


既存canonical Orderのactive roster書込loopでbase seedと変更rankの最小位置を捕捉し、直後のlocal Supportでold prefixのrank代入と全Graphの再走査を省略した。新edgeを元のcanonical順で登録する。old／new／active件数、dt、支持・topology世代、速度追跡の状態を消費時に照合し、cold・rank0挿入・不整合は元のfull registrationへ戻す。準備／solve拒否はfinallyで失効、次call／Tick／Loadへ持ち越さない。元のlogical Graph／Seeds／Topology countersとchecked部分更新順を維持した。bitmapの追加payloadは4,096bytes。

roster-only製品は支持touchedの凍結209sourceから作り、新2sourceを加えた211source／7設定。接線112Bや位置cache／木SIMDは含めず、支持touched製品を基準に比較した。focused22caseはreuse5／fallback12／invalidation13／overflow1（分類重複あり）が成功。旧Order＋full Graph tracked twinで中間・完了・checked overflow後の旧scratch／世代／counterを比較する。caseのReusedRows798／RankPrefix588はfixture内の記録範囲で、production測定量とは分ける。Future本体のprepare／friction拒否後finallyはsourceレビューで確認し、直接失敗注入のfixture結果へ拡張しない。

二窓の全Save／29統計、支持touched3項を含む既存公開workと品質が一致。各自Replay32／Load16suffixでは新3項も一致した。初回3call／15,688row、二回目3call／14,640rowで再走査を共有し、GraphRows158,633／132,760の9.89%／11.03%に相当する。rank prefixは5,464／6,243を再代入せず、旧GraphRows／Seeds等は元と同量を計上する。実処理量の削減と小さいscratchを採用根拠とし、全Step速度利益は確定しない。

| 窓 | mean ms 旧→新 | median ms 旧→新 | p95 ms 旧→新 | max ms 旧→新 | 15.625ms超過 旧→新 |
| --- | --- | --- | --- | --- | --- |
| first | 21.229005→20.317524 | 14.793748→14.994071 | 43.525704→60.224797 | 108.668816→79.997443 | 12→13/32 |
| second | 29.527821→26.646677 | 23.687514→20.926034 | 57.388074→60.771665 | 110.525556→81.206547 | 26→27/32 |

平均は両窓で下がったが、p95と予算超過は両窓で悪化した。Velocity平均は4.656840→4.399311ms／6.064089→6.150285ms、FutureDiscoveryは0.952146→0.970531ms／1.197578→1.303099msで一貫した対象phase改善ではない。全測定GC0、roster-onlyの平均割当は292→359.5bytes／284→386.75bytes（67.5／102.75bytes増）。最終組合せの割当値とは分ける。4KiBの追加scratchと捕捉の費用を含む。source・製品はroster-source-manifest／roster-product-manifestとroster-command.shへ結ぶ。

## 最終組合せ



採用3変更の最終managed BuildはAOT互換解析を有効のまま警告0／error0。Support tracking18call＋元支持16graph／96call／cutoff6,920、Support roster22case、接線packing7allocation／66factory／33refusal／6prepare／18applyと元SphereRows227apply／137filter、既存幾何58／overflow4／bowl11／checked順4caseを通過した。以前の別World・root・GPU suiteを反復していない。

W09二窓・元W08の旧CCD一窓は各warm32→元入力へ再Load→measured32で全Save byte・29統計と品質が一致。measured32の既存Adaptive36／Coverage17／Geometry7項も全一致。各自Replay32／途中Load16suffixは新支持6項を含むAdaptive42fieldと全公開workが一致した。private normal実初回準備数は従来どおりcold自己Replayだけ照合し、途中Loadの公開work比較は維持する。旧CCDの新支持6項は全0。

初回・二回目の支持比較は旧全Body31,000／26,000に対し255／218で、99.18%／99.16%を省略。支持snapshot copyは85,000→67,207／90,000→75,844（20.93%／15.73%省略）。基準のfull copy数は同窓のCurrentPredictionReuseCallsとLocalUpdatesの合計×1,000に対応する。Graph共有15,688／14,640行、rank prefix5,464／6,243はroster-onlyと同量で、旧logical Graph／Seeds等を減らした値ではない。候補・支持solve・反復・既存workの論理量は同じ。

接線の固定payloadは2,097,152bytes減、速度touched bitset128bytesとroster bitmap4,096bytesを追加し、合わせて2,092,928bytes（約1.996MiB）削減。object headerと個別metadataはこのpayload算術へ含めない。SphereCcdも専用接線を使い、他の5solverのgeneric配列は維持する。

| 窓 | mean ms 旧→新 | median ms 旧→新 | p95 ms 旧→新 | max ms 旧→新 | 15.625ms超過 旧→新 |
| --- | --- | --- | --- | --- | --- |
| W09初回 | 37.901291→36.299025 | 31.326375→28.396273 | 122.263423→90.962618 | 156.443806→134.688708 | 26→28/32 |
| W09二回目 | 24.988965→26.149528 | 21.836807→22.578810 | 45.488863→47.194576 | 55.302333→63.986739 | 22→24/32 |
| 旧CCD初回 | 38.480760→39.780583 | 33.184653→34.992170 | 81.653338→77.513297 | 81.700423→81.912807 | 32→32/32 |

初回平均は4.23%下がったが、二回目は4.64%、旧CCDは3.38%悪化。新W09は52/64Tickが15.625ms超過で、旧48/64から増えている。64Hz未達で全Step速度利益は未確定。以前の非trace同DLL対照約15.8%差と、本工程のtrace同DLL約15.1%差を保持する。個別laneの有利な時間を最終版へ転用せず、良い数字を探す再測定はしない。基準自体も窓／run間で大きく変動したので、以前の別runと比較して今回の変更の改善率・悪化率を決めない。

| phase平均ms | W09初回 旧→新 | W09二回目 旧→新 |
| --- | --- | --- |
| CurrentDiscovery | 8.456918→7.209275 | 4.441252→4.622043 |
| FutureDiscovery | 1.347455→1.658738 | 0.979371→1.040340 |
| Velocity | 8.051992→7.752344 | 5.597807→6.081658 |
| CandidateCoverage | 7.458434→6.525977 | 4.277732→4.372718 |
| CoverageTreeQuery | 2.849115→1.630303 | 1.194806→1.117446 |
| PredictionIntegration | 2.229433→1.134749 | 0.921705→0.676113 |
| Position | 0.563558→0.759558 | 2.138142→2.447578 |
| FinalRepair | 0.772201→0.956704 | 2.684728→3.112014 |

呼出thread CPU平均msは37.864188→36.200528／24.988486→26.149459／38.485177→39.786506（W09初回／二回目／旧CCD）。平均割当は292／284／6,090bytesで旧新同量、全測定GC0。phaseは重なりがあるので合算しない。

旧CCD input SHA `3510f73bd4ee1316ed294a10ffe494749704f6489df0fdb52c28f2f77412f115`をsolver変換せず使い、独立全pair oracle最大米間0.247919288mm／鍋0.155982284mm／床0／escape0。W09品質は前記の二窓と同じで、全pair oracleの0.2501mm診断閾値を変更していない。productionのQ16侵入予算0.25mmも維持する。旧CCD最終Saveは`894b3a3a358b997dcc311718eb2130a1eae0688db173812e732ca1e1dd5ecd19`。

fresh1,000粒→160TickはReplay16／Load32suffix／negative・copy・拒否保持を通過。最終Saveは前工程と同じa2197、統計の最大米間0.247345mm／鍋0.240479mm／escape0。32Tickごとと末尾の独立oracle最大米間0.239407mm／鍋0.165138mmを、全160Tickの独立double確認へ拡張しない。

最終製品は`/tmp/llmge-rice-range-final/product`。213 unique C#（Core7／Physics186／RiceProbe19／比較1）と7設定をfinal-source-manifest.jsonで固定。Core7の数値source、Snapshot、Velocity、AdaptiveCoverage／Geometry、比較Probeは基準とbyte同一。NuGet.Configは本工程から設定manifestへ加えたが変更しない。tracked lockとglobal.jsonも変更しない。

最終組合せ：Core SHA `5ab072fffbdfeee5ac3ef6676f39c306e2fb706c062326f0b8af31dfaa68d248`／Physics.RiceProbe SHA `e6bdf0e9b38b06178dad74b005e5b248f7c849c5b334d3973b0cb4d1455929cc`／Physics SHA `e6505727b8bc1e45ed02959209b7d3d992a0c93b8805665a238f04e0b5f00033`。

roster-only：Core SHA `bc685e3ab35d5beb55aec1fb27ec003e497ce54af7bc82c00556c757aa3a05d9`／Physics.RiceProbe SHA `7cc95cb26004d3b6ecae860cf235d33f4224cf9645963a4deae214f54c8ea1b0`／Physics SHA `3d9b87abe221c57209d2a4e1c18b9306b7b249d0a6108d817b60539f37108f25`。

原本はignoredの`artifacts/physics-rice-range-cloud-20261012/`。final-command.sh／final-source-manifest.json／final-product-manifest.json、finalの3focused／W09二窓／CCD／fresh160、final-summary.json、post-measurement-verification.jsonへ実測を結ぶ。source／製品／入力／harnessは測定後も不変。commit後の全213source／7設定一致はcommitted-source-verification.jsonで確認する。SDK・cache・DLL・原本はpushせず、ソース・Probe・仕様・進捗・未採用patchだけを既存PRへ送る。Actionsはユーザー指示に従いskipする。

次の優先は、JITが大きな尾へ重なる条件を物理演算と分離し、代表的な接触・分割幅・Load経路を十分に通すwarmup／ReadyToRun／NativeAOTの候補を別製品で比較すること。JIT0でも長いwallとCPUの差がある窓が残るので、JIT対策だけで64Hz達成とはしない。恒常負荷はCurrentDiscovery、Velocity、Coverageに残り、位置cacheや木SIMDを再投入するなら管理量とlayoutの変更根拠を先に用意する。候補・証明・品質予算を緩めず、保存結果と侵入量の一致を各小変更で維持する。
