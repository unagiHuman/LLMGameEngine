# 球形米の予測共有・整数AABB SIMDの進捗

後工程の最新結果は[同位置retryの幾何再利用](physics-rice-geometry-progress.md)／[契約](../spec/physics-rice-geometry-v1.md)。Adaptiveのpair gapと鍋sample／lazy normalを再利用した。以下の計測・「次」はSIMD工程時点の記録として保持する。

2026-10-11。[契約](../spec/physics-rice-simd-v1.md)、[前工程](physics-rice-adaptive-frontier-progress.md)。予測の重複計算を除去し、明示SphereAdaptiveの初回AABB走査へAVX2を導入した。**計測付きcollectorの局所比較は約半減。全Stepの速度利益は未確定で、64Hzは未達。**

## 変更と適用範囲

成功したpost-Impulse Coverageで既に計算する丸め済み残差移動量を、直後Futureのpendingへ共有する。caller-local flagだけで消費し、局所Impulse後は新Coverage、初回Build・拒否・幅変更は従来計算へ戻る。checked積をQ16で丸めた成分は±2^47以内なので、Manhattan3成分+8はoverflowせず、既存pendingへ直接格納できる。追加24KB移動配列とFutureのconsume全Bodyループは除去した。ペア相対sweep、全Body期限gate、解法・反復・品質は維持する。

初回minX／Body順を維持し、境界5列をsorted SoAへ置く。4候補のY／Zをsigned Int64で比較し、hitを低laneから旧membership／capacity／appendへ渡す。X途中終了・端数をscalarで扱う。列は構築時40KB、copyはこの窓で40KB/Tick。AVX2・Count>=5の明示Adaptiveだけで動作し、旧CCD・非対応CPUは元のscalarループを使う。比較に浮動小数や近似乗算はない。

PredictionBodies／PredictionReuseCalls／PredictionReuseBodies、BoundsSimdBuilds／BoundsCopiedBodies／BoundsSimdBatches／BoundsScalarTestsを派生Coverage workへ追加。拒否後のaccepted work保持と、resetWork=falseの試行累積を維持する。BoundsScalarTestsはcollector内のtail等だけを数え、元のproduction scalar fallback全走査は含まない。

## 管理費込みのcollector比較

[独立Bounds Probe](../tests/Engine.Physics.RiceBounds.Probe/README.md)で最終製品の同一World・実初回sweepを使用。各32回warm後、各128回を交互先行順で測った。SoA copy・境界検査・membership・append・counterを時計内、sort・reset・Save・照合を時計外にした。比較するscalar(false)にもScalarTests加算があり、旧23dbc2b scalarとの直接比較ではない。

| 入力 | mean ms scalar→SIMD | median ms | p95 ms | max ms |
| --- | ---: | ---: | ---: | ---: |
| 初回あおり | 1.0193→0.4900 | 0.8055→0.4022 | 1.1330→0.6228 | 23.7742→6.1164 |
| 二回目あおり | 1.0842→0.5471 | 0.8108→0.3961 | 3.4040→0.5350 | 9.2457→8.5314 |

両入力で128対の候補prefix・全membership・成功／added／needsReplayが一致し、Save・29統計・sweep geometry／順序が不変。測定内割当0／自然GC0、thread CPU平均は1.0225→0.4926ms／1.0580→0.5479ms。局所collectorの時間であり、sort／tree query／解法の費用や全Stepの速度利益を表さない。SphereAdaptive内の局所改善として導入し、全体性能の受入は保留する。

## 最終全Step比較

基準は `23dbc2bc6073fc259f0ff49d872ba1bca082070b` の凍結製品。SDK10.0.401／CoreCLR10.0.12／Release Linux x64／worker1／profile trueを固定。tiering／PGO／affinity／GCは変更していない。[比較Probe](../tests/Engine.Physics.RiceComparison.Probe/README.md)を同processの独立ALCで実行し、各warm32後に元入力を再Load、各32Tickを交互測定した。Load／Save／全照合／oracle／Replayは時計外。

W09 Tick128／256・warm5,363／5,412件・dt raw1,024を維持。入力SHAは初回 `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`、二回目 `cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。

| 窓 | mean ms 旧→新 | median ms | p95 ms | max ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 初回あおり | 25.120→22.547 | 16.980→16.303 | 60.697→46.249 | 137.316→93.939 | 20→20 |
| 二回目あおり | 24.949→28.826 | 21.486→21.854 | 52.371→83.754 | 54.616→128.597 | 24→24 |

新側44/64Tickが予算を超える。thread CPU平均は25.096→22.551ms／24.954→28.829ms。初回の短縮と二回目の悪化をともに保持する。同じDLL同士の対照でもmean41.970→35.353ms、p95134.428→87.451msという約15.8%の差が出た。CPUも同方向で、単純な実行待ちだけでは説明できず、原因は未確定。全Stepの確定高速化率や長期64Hz合格とは扱わない。

| phase mean ms 旧→新 | 初回 | 二回目 |
| --- | ---: | ---: |
| CandidateCoverage | 5.804→5.317 | 5.600→5.278 |

CoverageはPreparationの内訳で、Totalへ重ねて加算しない。最終も初回scanは各1回/Tick。SIMD batchesは平均19,684／19,694、collector scalar testsは2,484／2,478、約97%の対象候補をvectorで処理する。共有pendingは平均2,656／2,813 Body/Tick。tree query・候補の相対幾何・支持と局所solveの訪問件数は削減していない。

## 初期stageと対照の保持

| stage | 初回mean ms 旧→新 | 二回目mean ms 旧→新 |
| --- | ---: | ---: |
| 1: 移動配列24KB＋Future consumeループ | 22.185→22.455 | 30.677→30.204 |
| 2: direct pending＋CCD共通AVX2 | 32.752→32.765 | 39.463→50.526 |
| 3: direct pending＋計測付きscalar | 21.477→21.137 | 23.469→23.590 |
| 4: 最終、Adaptive限定AVX2／旧CCD旧scalar | 25.120→22.547 | 24.949→28.826 |

stage1は速度差が小さく、管理量を減らすため配列とconsumeループを除去。stage2の二回目悪化は2TickのPosition／Coverage等の巨大な尾が差の約94%を占め、同一DLL対照も揺れた。SIMDに原因を帰属できない。全stage・対照・raw sampleを保持し、良いrunだけを選んで改善率にしない。stage3からstage4は適用範囲を絞った変更後の必要な全一致確認。

## 正確性・品質・保存点

最終二窓で全warm／測定TickのSave全byteと29整数統計が一致。各自Replay32／途中Load16suffixはSave・統計・全派生workが一致。各測定32Tickのraw double全499,500pair／鍋／床oracleは、初回max米間0.246760mm／鍋0.230203mm、二回目0.246422mm／0.208593mm、床0／escape0。0.25mm／repair32を維持する。

adaptive27／sphere7／旧CCD12、診断ON・OFF／late拒否保持が成功。予測fixture16caseは正負half tie・平均除算・初回／拒否fallback・RNE後の範囲を確認。独立旧scalar bounds oracle756caseにはvector250／容量132／overflow72／fullBuild88を含み、candidate列・全membership・Order・revision・ref出力とchecked例外後の部分状態を比較した。既存支持16graph／96call、cutoff6,920case、摩擦227case／137行も成功。

旧W08 CCDはwarm16＋測定32でSave／29統計・Replay／Load suffixが一致、最終SHA `894b3a3a358b997dcc311718eb2130a1eae0688db173812e732ca1e1dd5ecd19`。新規1,000粒はTick0→160受理、Replay16／Tick128 Load後32suffix／negative-copy成功、最終Saveは前工程fresh160と全byte一致。sampled float変換oracleは米間0.239407mm／鍋0.165138mmで、全Tick raw doubleと区別する。cold単体のpile96平均17.983ms／p9535.068ms・44超過、toss32平均27.173ms／p9556.842ms・27超過を保持し、交互比較へ混ぜない。

最終Physics DLL SHA `6c77ba967e7fcb7a822133fae401af3e098319cbfefa82480e92e98d666d3a63`、192個のPhysics／Probe／比較sourceと入力・製品のmanifest SHA `675c0c0e42d6b032e369850d3f87b1e3a374fb1fb1dfcb63df7457fbdfb87b06`。Bounds harness SHA `709bd9914eb7d3d20c0c75ddb06f979339635d7a3558b9a34678d6104a45d1cb`。Buildは警告0／error0、原本はignored `artifacts/physics-rice-simd-cloud-20261011/`。最終製品 `/tmp/llmge-rice-simd-stage4/product`、基準 `/tmp/llmge-rice-frontier-stage2/product`、全Step harness `/tmp/llmge-rice-scan-cpu-harness/product`、局所harness `/tmp/llmge-rice-bounds-harness/product`。SDK・cache・DLL・原本をGitHubへ送信しない。

次はtree query／refitと現在候補の幾何・witness準備、再試行時の共通準備の寿命。大きなCPU phase尾の原因も先に確定する。Windows描画／GPU／NativeAOT／他CPU／ARM SIMD／複数worker／長期64Hzは未確認。
