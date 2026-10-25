# N2 草のChrome GPU負荷の切り分けと削減

2026-10-25。[性能作業指示書](nature-grass-performance-workorder.md)、元指示書とv2〜v4、AGENTS.mdに従って実装・通常確認を完了した。最終採用はPopulation v6の影削減と可視bit再利用のcompaction。固定した同一process A/BではChrome近11.076／遠8.847msで約15ms以下に到達した。通常検証直後の高い値とCoreCLRの遅いrunも保持し、全frame60FPS・写実品質の受理とは分ける。

証拠rootは`artifacts/instant-game-nature-grass-performance-20261025/`。最終SDKは`sdk-final3/`、Source-free製品は`consumer-final3/runtime-report.json`。commit・push・branch切替・既存未コミット変更のrevertは行っていない。

## 1. 変更と契約

- [Population v6契約](../spec/nature-grass-quality-v1.md#草の性能工程population-v62026-10-25)と`indirect_quality_wind_perf`を追加。旧v1〜v5のcanonical JSON・root・5種類の生成Compute、Scene9／Web13／package2を保持した。v6と旧材質の混用はVulkan／Webで拒否する。
- root・区域・palette・色用の密度／Mesh・LOD・材質・風はv5を保持。世界固定2window／18432候補、近32刃、遠12＋8→12刃。**旧資料の遠24刃という値に対し、v4保存製品の実Meshは12＋8刃だった。** 今回は実Meshを変えず、profileの記載を20→12刃へ訂正した。
- 草の影は近景baseの先頭192index＝8刃だけ。主observerから12〜18mで根元固定の幅・丈をsmoothstepで縮小し、18m以遠、近景detail、遠景2batchの影instanceを除く。木の影・根元の暗さ・地表色は保持する。色と影に同一coverageを使う旧契約の変更を、明示v6へ分離した。
- compactionは64laneへ連続区間を割り当て、区間件数を一度prefix scanして元順にscatterする。最大144候補／laneの可視bitを5個のprivate uintへ保存し、2回目の距離／視錐台判定を省く。8リストの安定順序、独立camera／light、端数lane、0件引数とindex範囲を保持する。追加buffer／pass／通常readbackは0。
- GBufferの刃数・detail距離は削らない。品質工程で回復した被覆を優先し、影・同期の費用から着手した。lightingの式・PCF samplingは変更しない。v4と最終版のactive lighting WGSLは同byte（`lighting-shader-equality.json`）。

公開Sampleは`assets/showcase/nature-grass-performance/`、生成は`new-nature-grass-performance-game.ps1`、通常確認は`eng/verify-nature-grass-performance-sdk.ps1`／`eng/verify-nature-grass-performance-browser.ps1`。

## 2. A：固定した計測方法と条件差

`eng/measure-nature-grass-performance.ps1`／`.cjs`を追加。同じChromeプロセスで保存済みv2→v4→影削減のみ→今回を順に実行する。Intel gen-12lp・fallback false、880×424、同じ近遠cameraとVP、Tick0／風0秒、同じ照明・露出・色処理、Historyなし。各製品の初期化終了から10秒を固定待機し、近遠各warmup4／12sampleを測る。`-SettleMilliseconds 10000`が既定。診断siteは製品のcopyで、変更は`main.mjs`のTick0固定・待機・計測入口だけ。engine・game・WASM・WGSLが製品と同byteであることを照合する。`paired-final3/provenance.json`と`timing.json`へ全sample・pass中央値／p95・終了GPU0／audio closedを保存した。

初回の待機なしA/B（`baseline-b`）では、同じv4が近15.466／遠12.190ms、Scene CPU検証直後19.005／17.302ms、10秒後12.976／12.321msへ変化した。Shaderと状態は同じで、影・GBuffer・lighting等が同時に変化した。CPU負荷と経過時間の影響を確認したが、Intelの物理clock・温度・電力は取得しておらず原因は確定していない。初期化後の待機を全版で揃えた後も変動は残る。低いrunへの置換や平均化はしない。

最終版でも、同一processのCPU検証直後は近14.942／遠11.665ms、追加10秒後は12.386／10.027ms。通常検証直後の別runは18.481／21.365ms（p95 22.151／22.413）。v4の旧通常29.426／31.588msも履歴へ保持する。条件の異なる通常値をA/Bの速度比へ混ぜない。

## 3. 段階の効果と採否

影削減は全比較でshadow passを大きく削減し、近景の足元・木の影を画像で確認して採用した。`_sperf`は同じv6影と旧scanを使う段階比較用で、通常Sampleは`_perf`。

最初の並列試作はcount／scatterで可視判定を2回計算した。`sdk-final2`／`consumer-final`／`paired-final`へ原本を保持する。compactionは影削減のみ1.6384→試作1.703936msと増え、stage合計の短縮だけで改善とせず不採用にした。

可視bit再利用版は`paired-mask-settled`で、近景のGBuffer4.128768・lighting2.818048・shadow1.6384msが段階間で同値のまま、compaction1.507328→1.245184ms（約17.4%減）。遠景も1.507328→1.376256msだったため採用した。最終のSource-free製品の値は以下。変更していないpassの変動もそのまま記載する。中央値の合計とstage合計の中央値は一致するとは限らない。

### 最終Chrome A/B：stage合計（ms）

| 製品 | 近景 中央値／p95 | 遠景 中央値／p95 |
|---|---:|---:|
| v2（Population v3） | 14.746／15.860 | 12.780／14.615 |
| v4（Population v5） | 13.369／15.532 | 12.124／14.221 |
| 影削減のみ | 11.928／15.401 | 13.107／14.811 |
| 今回（v6・bitmask） | 11.076／11.862 | 8.847／11.796 |

### 近景：pass別 中央値／p95（ms）

| pass | v2 | v4 | 影削減のみ | 今回 |
|---|---:|---:|---:|---:|
| grass-placement | 0.131／0.131 | 0.131／1.769 | 0.131／0.197 | 0.131／0.131 |
| grass-compaction | 1.901／3.473 | 1.245／1.507 | 1.507／1.507 | 1.049／1.311 |
| shadow-sun-shadow-sun-shadow | 5.177／7.012 | 5.046／6.095 | 1.638／4.915 | 1.376／1.901 |
| common-gbuffer | 2.359／3.015 | 3.211／4.391 | 4.129／4.129 | 3.342／5.046 |
| current-device-depth | 0.066／0.066 | 0.066／0.066 | 0.066／0.131 | 0.066／0.066 |
| lighting | 2.294／4.784 | 2.228／3.539 | 2.818／5.636 | 2.294／2.818 |
| sky | 0.459／0.524 | 0.393／0.459 | 0.590／0.590 | 0.459／2.294 |
| tone | 0.131／0.197 | 0.131／0.197 | 0.197／0.197 | 0.131／0.197 |
| validate:resource-batch | 0.524／0.590 | 0.459／2.294 | 0.721／2.818 | 0.590／0.721 |
| history-copies | 0.000／0.000 | 0.000／0.000 | 0.000／0.000 | 0.000／0.000 |
| commit-resolve | 0.131／0.131 | 0.131／0.131 | 0.131／0.197 | 0.131／0.131 |
| present | 0.066／0.066 | 0.066／0.066 | 0.066／0.066 | 0.066／0.066 |

### 遠景：pass別 中央値／p95（ms）

| pass | v2 | v4 | 影削減のみ | 今回 |
|---|---:|---:|---:|---:|
| grass-placement | 0.131／0.131 | 0.131／0.131 | 0.197／0.197 | 0.131／0.131 |
| grass-compaction | 1.769／1.835 | 1.376／3.146 | 1.638／1.704 | 1.114／1.114 |
| shadow-sun-shadow-sun-shadow | 4.915／7.078 | 5.046／5.505 | 1.769／1.835 | 1.507／1.638 |
| common-gbuffer | 1.769／4.129 | 1.835／3.932 | 2.687／5.767 | 2.097／4.129 |
| current-device-depth | 0.066／0.066 | 0.066／0.066 | 0.131／0.131 | 0.066／0.066 |
| lighting | 2.228／4.391 | 2.097／3.408 | 3.015／6.685 | 2.359／2.425 |
| sky | 0.459／0.524 | 0.393／0.459 | 0.590／0.590 | 0.524／1.769 |
| tone | 0.131／0.197 | 0.131／0.131 | 0.197／0.262 | 0.131／0.197 |
| validate:resource-batch | 0.590／0.590 | 0.524／0.524 | 0.721／0.786 | 0.590／3.670 |
| history-copies | 0.000／0.000 | 0.000／0.000 | 0.000／0.000 | 0.000／0.000 |
| commit-resolve | 0.066／0.131 | 0.131／0.131 | 0.131／0.131 | 0.131／0.131 |
| present | 0.066／0.066 | 0.066／0.066 | 0.066／0.066 | 0.066／0.066 |

## 4. NativeとCoreCLRの遅い記録

RTX4070 Laptop／1920×1080、通常self-test内の固定camera・Tick0・warmup4／12sample。旧値はv4通常runで、同一process比較ではない。

| Runtime | v4近景 中央値／p95 | 今回近景 | v4遠景 中央値／p95 | 今回遠景 |
|---|---:|---:|---:|---:|
| CoreCLR | 4.400／33.612 | 15.645／16.971 | 3.972／4.368 | 2.402／11.294 |
| NativeAOT | 4.056／32.785 | 3.176／3.882 | 3.540／3.639 | 2.833／3.244 |

NativeAOTの近景32.8ms外れ値は今回12sampleでは再現しなかった。CoreCLR近景には15.645msの悪化が出たため原本を保持し、段別記録を確認した。例のframe146ではgeometry9.308・lighting3.556msに対し、NativeAOTは1.224・0.578msで、影以外も一様に重い。

この懸念に限って、CPU正当性suite・PNG取得のない固定描画probeを追加した。**同じCoreCLRプロセス、同じRTX、v4→今回、Tick0・同じ近遠camera・初期化後10秒・warmup4／12sample**。読み取り専用NVML clock monitorを併用した追加条件であり、通常runと置換しない。

| 条件 | v4 中央値／p95 | 今回 中央値／p95 |
|---|---:|---:|
| CoreCLR固定比較 近景 | 3.050／3.495 | 2.653／3.095 |
| CoreCLR固定比較 遠景 | 2.717／2.810 | 2.399／2.925 |

追加比較では中央値が短縮し、恒常的な描画退行は確認しなかった。clockはこの追加runで210〜2475MHzを観測した（`native-pair-clocks.csv`）。遅い元runのclockは未取得なので、原因を断定せず継続課題にする。`native-pair-summary.json`／`conditions.json`、元runの生queryを保持する。GPU stageはCPU更新・Present・compositorを含む全frameの60FPS認証ではない。

## 5. 確認・互換・予算

最終SDK33profile／1267payload、旧SDK1252payload・旧preset556file・旧Sample56file同byte（`final-audit3.json`）。Source-freeのRuntime別3空NuGet／CLI cacheと空EM_CACHEからCoreCLR／NativeAOT／WASMを生成・Buildし、各Host31＋Scene100条件成功。Host保存／PCMは同byte、WASM Sceneの全root等も独立参照へ一致。旧v1〜v5の生成Compute5種類は別DLL読み込みの直接照合で同byte。最終の関連Engine Sourceは配布snapshotへ一致する。Source snapshot内の進捗文書はexport時点で、後から確定した本報告と区別する。

両Windows各180Present、W/S／横移動／Far移動、renderer450/450・presenter23/23・handle9/9、通常readback0。12PNG組はCoreCLR／NativeAOTで同byte。全rootと重なり、選別あり／なしのColor・Depth・ID・影完全一致、安定ID列・8引数範囲、風のみの変化、不正候補の旧画像保持を確認した。最終bitmaskの5境界条件（95列端数・96列最大・48列小window・全除外・負高さ）も成功し、141702rootと全8リストを独立CPUへ照合した。`gpu-edges3.json`を参照。

実Chrome／Intelは23描画＋Scene100条件、trusted canvas／Space／Verify／Dispose、近遠・移動・保存復元・風・GPU選別・拒否保持が成功。終了GPU0／audio closed。CDPのbrowser-generated isTrusted経路であり、OS物理deviceは今回未確認。`browser-final3/driver/report.json`と`browser-final3/browser/`へ保存する。

Population GPU buffer24,200,488byte、384byte parameter／32byte root／160byte instance／20byte引数を維持。配置診断は1024slotずつ1,343,648byte、shadow診断は1024²以下のROIで1回4MiBを維持。shader1MiB／数値64MiB／Web transaction256MiBを緩めない。追加storage binding・pass・Texture・通常readbackは0。全旧回帰・clone／CI・他OS／GPU・長期性能は通常確認の対象外で省略した。clean cloneはcommit禁止の指示とも分ける。

## 6. 画像と自己評価

同じCoreCLR／RTX・1920×1080・Tick0・照明／露出／Historyなしで撮影し、v4と左右に並べた。各元画像はnative等倍。

| 条件 | 比較PNG | 今回の元画像 |
|---|---|---|
| 近景 | [comparison3-near.png](../artifacts/instant-game-nature-grass-performance-20261025/comparison3-near.png) | [near.png](../artifacts/instant-game-nature-grass-performance-20261025/matched/current3/near.png) |
| 中景 | [comparison3-middle.png](../artifacts/instant-game-nature-grass-performance-20261025/comparison3-middle.png) | [middle.png](../artifacts/instant-game-nature-grass-performance-20261025/matched/current3/middle.png) |
| 遠景 | [comparison3-far.png](../artifacts/instant-game-nature-grass-performance-20261025/comparison3-far.png) | [far.png](../artifacts/instant-game-nature-grass-performance-20261025/matched/current3/far.png) |
| 短い横移動 | [comparison3-window-move.png](../artifacts/instant-game-nature-grass-performance-20261025/comparison3-window-move.png) | [window-move.png](../artifacts/instant-game-nature-grass-performance-20261025/matched/current3/window-move.png) |

5cameraのIDはv4と全一致。草pixel数は近427427／中534953／遠163192／横531813で完全同数。影削減のみと最終compaction版のColor・Depth・影は全5cameraで完全一致（`image-comparison3.json`）。近景の根元の暗さ・被覆、中遠景の草地・乾いた茶色の斜面、木の影を目視確認し、今回の費用削減に伴う目立つ接地感の後退は見られなかった。遠方の草の影は明示的に省略した表現であり、同一の影品質の無損失最適化とは言わない。

三角形のproxy、同型の根元、点状に見える遠景とsubpixelの時間品質、樹木カードの縞は残る。草原の自然さ・写実品質は引き続き未受理。実写との新しい一致を今回認証していない。

## 7. 失敗原本・残務・試遊

初回sandbox ChromeのGPU起動失敗（`baseline-a`）、Shader entry64文字上限の拒否（`sdk-b`／`stage-b`）、深いpathでのEmscripten失敗（`stage-b2`）、初期化待機なし・旧並列試作の計測、CoreCLRの遅いrunを保持した。entryを短いperf／sperfへ揃え、Web材質checkの配線を修正し、比較用WASMは短い専用Tempへ移した。追加CoreCLR性能probeの最初のJSON reflection/AOT診断も保持し、Utf8JsonWriterへ直して成功した。検査上限や期待画像を緩めていない。

Hi-Z／遮蔽率と実費は未測定。今回の目標へHi-Zなしで到達し、独立shadow casterの費用を削減した。残る主費用はGBuffer・lighting・compactionと条件変動で、段別の負荷と遮蔽率を測ってからHi-Zを選ぶ。coverage mip、草proxy／材質・根元反復、subpixel、風Motion／Temporal、樹木カードの縞、impostor、streaming、N3以後、49カテゴリ、長期／全frame60FPSをBacklogへ残す。

試遊は`pwsh -NoProfile -File eng/play-nature-grass-quality.ps1`（Web8877）、Windowsは`-Runtime CoreCLR`／`NativeAOT`。最終Source-free consumerへpinし、公開SDKからは`new-nature-grass-performance-game.ps1`を使う。

今回の専用Temp・Runtime別SDK cache・成功した隔離Chrome profileを整理し、論理7,639,816,166byteを回収した（`cleanup.json`）。比較用Tempの入力と発行済み製品を照合・保存してから削除した。失敗baselineのprofile、SDK、実行製品、失敗Source／logと生queryは保持する。既存run・他worktree・既存未コミット変更は整理対象にしていない。
