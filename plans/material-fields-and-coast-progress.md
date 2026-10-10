# Material field・沿岸の湿り保持と性能調査（10.59）

2026-10-08の「次進めて。パフォーマンスに関しても、何ができるか検討して」に対応する。[Tidal Cove画質制作](tidal-cove-progress.md)の計画3に必要な公開制作基盤と、湿り保持／乾燥の初回実装を進める。参照映像の品質達成とは分けて判断する。

## 実装

- 標準C#のMaterial Fragmentから、同ownerのRetained RGBA32Float fieldをLOD0で読む。Program／sample／資源／extent／samplerを公開宣言へ登録し、一般Compute／Copyの依存閉包をDeferred Source前に実行する。mainと背景Layerは同じ完了fieldを読む。
- `MaterialProgramBinding.Fields`／`WithFields`、宣言・実GPUのInspect、機械可読Catalog、Cook／所有検査／保存復元／候補交換へ接続する。通常表示へTexture変換・画像readbackを追加しない。
- `WaterFoamAuthoring.BuildCoast`は既存の泡fieldと1 NumericHistoryを `(foamCoverage, completedTime, wetness, valid)` として共有する。泡のflowとは独立に、固定ground texelへ湿りを保持して指数的に乾燥させる。同時刻の保持、rewind／長いgapの再開始を明示する。
- Tidal Coveの砂だけ別Material Programへ接続し、両LayerのBaseColorとRoughnessをraster前に更新する。24 Pass／4 Historyを維持する。接触源はFFTの逆写像・波減衰後水位と同event height、地形生成の符号付き解析高さから作る。
- PreSource／Deferred Source／PostのGPU時間集計でSource区間が重複していた問題を修正した。原timestampは維持し、先行Computeを含む全区間と重複しないstage合計を出す。

公開契約・最小C#例・診断入口は[Material fieldと沿岸History](../spec/material-fields-and-coast-v1.md)。最初の実行範囲はWindows Vulkanのfused Deferred、1 Program最大4field／1 Plan最大32binding。使用時だけPlan24、Material libraryのfield付きdefault使用時だけJSON5。旧schema／ABIと既存保存・容量上限を維持する。Forward、直接History、Vertex、Transient／packed field、Scene Color／Depth／Cameraへ循環する先行依存は明示拒否する。

## 検証

原本は `artifacts/coast-material-fields/`。成功済み旧GPU suiteを全再実行せず、この能力の保存／同期／値更新／Historyと実Scene表示を確認した。Windows CoreCLR、最終Live `product-v2`／Probe `probe-v4`のBuildは警告0／エラー0。

- `fields-gpu-v5`の19確認passed／failed0。Materialの同frame field→BaseColor／Roughnessがmain／背景Layerへ反映、Compute→Fragment依存、値更新の再dispatchと再Cook／再確保なし、WhenInputsChange再利用、owned保存／compiler-free cold画面一致、NaN候補での旧Revision／保存／画面保持、未対応Forward／Scene循環依存の拒否を確認した。
- 泡と湿りの同居、同Clockの全bit保持、非ゼロ泡flowでも固定ground texelに湿りが残ること、指数式のwetting／dryingとMaterial反映、旧泡recordのz=0、rewind／長いgapの空から再開始を実GPUで確認した。5 owner観測は76／76、191／191、193／193、193／193、174／174、live0／allocation0。各観測を独立寿命の総数へ合算しない。
- 水面／FFT CPUとCatalogの `catalog-api-v2` は92確認passed。Catalog v57／21契約、保存したCLI出力31,416bytes（改行込み）。探索は `--shader catalog --id material.program-binding`／`pipeline.numeric-buffer`。旧6引数のMaterialProgramBindingとfield未使用の320byte ABIを維持する。
- 最終Tidal Coveの `tidal-v2` はProfile180frame／Camera179変更、`normal-v1` はtrue NoProfile600frame／Camera599変更。固定animationStep1/60、24Pass／4Historyは全てgeneration1、成功181／601frameを保持。producer1920×1080／consumer1440×810縮小共有Present、通常画像readback／CPU転送0。producerはProfile625／625・NoProfile621／621、両runともconsumer23／23・discovery76／76、NT9／9、outstanding0／ALC0、live0／allocation0で正常回収した。
- producerの台帳上native peak832.26480MiB、consumer別peak33.22266MiB。対照producerとの差は64bytesで、fieldは泡の既存buffer／Historyを使う。追加のMaterial Program等により、Profile同士のnative object数は614→625。論理budgetとdriver内部を含まない台帳の全native peakを分ける。

失敗原本 `fields-gpu-v1`〜`v4` は保持する。診断文字列の比較／scalar Depthのfixture構築を修正したほか、再利用Computeがimported readとなるframeでは依存のwriter edgeがなく、公開merged Graphの準備markerがraster後に並ぶ問題を修正した。実GPUの先行実行順とcache skippingを維持して診断宣言を一致させ、再利用frameと更新frameの両方を検査した。Live本体を固定した後の最後の修正はProbeのDepth fixtureだけ。

Source／製品hashは `source-final.json`／`product-fingerprints.json`、完了範囲は `completion.json`。451 sourceの最終checkout観測であり、全依存工具のsnapshot／純main／正式保存点ではない。高品質Scene全体の大容量owned保存／GravityGate Console Reloadを今回認証したものではなく、完全保存と失敗保持は小さい一般Material field構成で確認した。

## 性能の判断

今回の品質追加を、性能改善と同一視しない。通常表示は周期Captureなしで測り、GPU Profileとtrue NoProfileのhost計測を分ける。GPU timestampには共有copyのqueryなし末尾、consumer Present、物理scanoutを含めない。hostのloop→inputには未完了Present返信待ちが含まれ、純粋なScene準備時間ではない。

| 条件 | warm点 | GPU全区間 中央値／p95 | host Draw 中央値／p95 | 隣接reply間隔 p95 |
|---|---:|---:|---:|---:|
| 対照 `baseline-v1` Profile180・周期Capture0 | 147 | 11.6209／13.7208ms | 14.3722／18.0879ms | 21.0660ms |
| 新 `tidal-v2` Profile180・周期Capture0 | 147 | 10.4042／12.1106ms | 12.8548／14.7420ms | 17.7722ms |
| 新 `normal-v1` true NoProfile600・周期Capture0 | 567 | 未取得 | 12.6959／15.9702ms | 20.0260ms |

Profileの全180frameで有限・非負、stage合計とraw timestamp全区間の最大差5.33e-15ms、全360 main／背景rasterが同frameの沿岸field完了後。true NoProfileの566隣接reply区間は99区間が16.667ms超、最大31.298ms、観測throughput66.7639FPS。短時間の平均60超と、安定60／長期／物理scanoutは分ける。対照との差には材質・Shader・fieldの品質変更と計測修正が入り、GPUの温度・負荷差も未分離なので純粋な最適化率を主張しない。[比較・回収原本](../artifacts/coast-material-fields/comparison-v1.json)。

最終構成の主な中央値は反射2.1422ms、可視雲輸送1.5192ms＋合成.3635ms、Temporal resolve.6922ms、2画像History store合計.5288ms。沿岸field更新は.0174ms、旧泡fieldは.0184ms。現在のGPU容量を維持して湿りを接続できたが、Material rasterの追加費用だけを分離した測定ではない。

次の改善を優先する。

1. **雲・水面反射の評価**。同じ密度scale／step／照明LUTを保って、noise関数の費用を減らす候補と反射雲S/Tだけの低解像度化を比較する。後者は薄形状・水面境界・遠景の品質、追加資源と現在のPass上限を確認する。full-resolutionの細波法線／Sun GGXは別に扱う。候補は未実装・未採用である。
2. **Temporal／出力の画像帯域**。Historyへの直接書込み／ping-pong、同extentのscale省略、Tone／FXAAの融合を公開Pass・保存・Inspect・失敗旧版保持へ接続して比較する。
3. **host／Presentのばらつきと残るGPU待機**。true NoProfileで返信間隔・owner Fence・Present待ちを分解し、平均FPSだけで完了扱いしない。Frame／値setterの複製、毎frameのhash、field binding検査の小さい確保はその後のCPU候補。

旧10.58の同98点では反射約2.51ms、可視雲輸送約1.82ms＋合成約.42ms、water Signal／Color約1.34ms、Temporal resolve／surface／store約1.58ms、Tone／FXAA／scale／UI／output copy約1.42ms。FFT7 Pass合計約.036ms、泡約.022ms、Geometry Compute約.009msであり、先に解像度を落としても主費用を解決しない。main／背景Layerの重複には削減余地があるが、屈折用の海底を保持する必要があり、背景Layerを単純に削除しない。

## 残務と次

2026-10-08の参照映像との再比較で、[海の参照品質ロードマップ](ocean-reference-quality-roadmap.md)を追加した。湿りのGPU値が正しく更新されることと、参考映像の遡上・引き波・水膜の見た目は別の完成条件である。次は波高・帯域・浅瀬減衰の診断と主波の輪郭／素材・照明をQ0・Q1で整え、下記の遡上／引き波をQ2で進める。性能の優先候補は維持し、各品質工程と比較して採用する。

湿りの保持・乾燥を実装した。十分な遡上／引き波・砕波は未完成である。乾いた地形で波高が減衰する現在の接触式、128fieldの約.5×.4375m texel、解析groundと64cellの三角形／33knots bathymetryの差が品質上の制約。次は公開の沿岸水位／接触fieldへ遡上・引き波を与え、泡と湿りが岸でどう変化するかを動く近景で評価する。

高品質Sceneの大容量owned bundle／Console統合、一般clipmap／breaking／TIR／caustics／spray、Native全GPU／SDK／他Target、長期60／scanout、LLM制作評価／全旧回帰／CI／正式保存点は別工程。現在のcheckoutの描画overlayに対する結果であり、純mainの認証とはしない。
