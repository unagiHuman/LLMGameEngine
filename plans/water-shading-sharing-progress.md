# 水面Shading共有と完全保存容量の進捗

2026-10-09、描画制作10.71。反射／Signal／Colorで繰り返す8細波の同画素評価を、公開ComputePairの第二出力へ集約する。[契約](../spec/water-shared-shading-v1.md)／[保存容量診断・Compact Cook](../spec/owned-deferred-capacity-v1.md)。Windows CoreCLRの代表確認済み、完全owned Saveには容量残務がある。

既存root overlayとbranchを維持し、10.70のSourceを`artifacts/shallow-water-sharing/baseline-source`へ固定した。旧APIを新Product上で同条件実行して比較する。過去の別Camera／Productの測定を改善量へ合算しない。

## 実装

Signal ComputePair `(optical, shading)`→作者のReflection→Water Colorの順で接続。Normal／Footprintを一度計算し、Timeの更新もSignalだけへ流す。水膜は明示position-only coverageを使う。geometry／world Materialのcaustics評価は維持する。旧Build／BuildAuthoredの署名・factoryなしのIR、既存24Pass／4History・容量・検査を保つ。

完全保存ではwriterとInspectorを同file集合へ接続し、logical expandedの総量・内訳・超過量・exact重複を取得する。新形式aliasや上限緩和で容量問題を回避しない。

## 受入と結果

今回に直接関係するBuild、旧owned fixtureのCPU容量診断、新旧の短い1080p共有表示と同時刻Capture、Time／Camera更新、History、明示Saveとcompiler-free Loadを確認する。新Guideの費用・容量増とShader製品減を合わせて報告する。成功済み全GPU suiteは繰り返さない。

|確認|結果|
|---|---|
|Build|Liveの新API／最終Compact Cook、PipelineProbeはwarning0／error0。Probeの統合済みVFXテストにあった13件のAPI参照不一致を公開full診断Capture等へ修正し、比較式・閾値・回収検査を維持した。VFX GPU全検証は本工程では実行しない。既存Build helperのmultiprocess Restoreはexit1・error0で失敗し、単一ノードで復旧した。最終Productを`build/final-product`へ固定|
|CPU|旧DPV5容量13、shared API／Catalog25、full-info Compact Reflection13、既存visible-sun-api／Catalog97確認passed。途中Catalog超過2回の原本を保持。最終Catalogはv69／Plan26、overview31,723／numeric6,737／development3,876bytes。VFX由来のv69／Plan26を維持し、water自体で新schemaは追加しない|
|固定比較|同じpre-Compact v2 Product、Shallows／Time6、各120frame。seq20以降101点。GPU中央値24.192640→23.529280ms（約2.74%減）、p95 26.543136→25.327744ms|
|主Pass|reflection6.859776→6.321152、water Color1.056768→.903168、Signal3.074048→3.086336ms。新Guideの書込み費用を含む|
|host費用|Draw中央値27.1258→26.9130ms、p95 30.4129→33.7587ms／最大31.6713→40.1688ms。GPUの小改善だけでhostばらつき改善や安定60としない|
|同時刻画像|1920×1080 PNGでRGB平均差.00002749／最大5、変更159／2,073,600画素、差2超は1画素、PSNR92.70dB。格納Normalの丸め差があるためbits完全一致とはしない|
|容量|数値Buffer論理134,387,744→167,565,344bytes、既存256MiB内。native producer peak840,635,296→873,812,896bytes（+31.640625MiB）、consumer34,836,480bytes。VRAM削減ではなくGPU費用との交換|
|動き／History|最終ProductのBeach、FixedTimeなし、animationStep1/60、120frame／Camera119変更／parameter480更新。4Historyとも世代1・frame121。通常画像readback／CPU転送0、1920×1080 producer→1440×810共有Present120件|
|回収|動く最終runはproducer803／803、consumer25／25、export／NT9／9、live／allocation／ALC0、failure／cleanupFailureなし|
|既存診断|GeometricFacingは明示旧recipeで20Pass／1History／Present8、734／734回収・正常終了。公開shared APIの暗黙fallbackではない|
|Save容量|旧11,646,794→shared11,724,005bytes。共有自体は77,211bytes増えた。Compact Reflectionで9,556,786へ2,167,219bytes削減。reflection3,246,654→1,079,435、他カテゴリは全量一致。なお8MiBを1,168,178bytes超過し、`DEV_PIPELINE_EXPANDED_SIZE`。上限・旧readerを維持し、完全Save成功／compiler-free浅瀬cold Loadは未達|
|Cook互換|Material4／GBuffer4／Lighting2／Post22の32 Packageで、新旧IR／Shader Source／SPIR-V／layoutの146file・8,152,395bytesがexact一致。52 Reflectionとも全tree DeepEquals一致、新raw hash／Package CacheKeyは別。旧実Cook10＋legacy cache22をread-only照合し、byte数だけから同値を推測しない|
|Compact実表示|最終ProductでCompactJsonを選択、Shallows12frame／Camera11変更／parameter48、4History世代1・frame13、通常転送0・正常回収を確認。新encodingをCPU診断だけで実行済み扱いしない|

`shared-motion`はFixedTime6がanimationStepより優先された固定試行であり、Camera変更0。動きの根拠には使わず、設定を修正した`shared-camera`を採用する。静止比較は両者のCamera／Timeを合わせるため意図的に固定する。

索引・Source／Product hashと失敗試行は[completion.json](../artifacts/shallow-water-sharing/completion.json)。原本は`artifacts/shallow-water-sharing/paired-comparison.json`と各runの`live.json`、CPUは`cpu-final2`および`artifacts/owned-closure-capacity/`。比較は先に実行したpre-Compact Productについて、容量と最終の移動表示は固定した最終Productについて記録する。過去の10.70測定と改善率を合算しない。root dirty overlayの確認で、純main／NativeAOT／SDK／他Target／全VFX認証ではない。

## 次

主なGPU費用は反射Cloud積分と同frame輸送に残る。共有は作者が選ぶ公開構成とし、31.64MiBを許容しないProfileは旧APIを選ぶ。品質は前方屈折ray格子からterrain／stoneへの受光、offscreen fallback／画面下端境界、素材／Glare PSFの順を維持する。

完全保存には残り1.11MiBの実製品削減、またはQ7の明示大容量owned bundle契約が必要。JSONのlayout情報削除や既存8MiB上限引上げ、重複量の予算控除で済ませない。旧DPVはそのまま保持し、新しい保存Profileが必要なら資源所有／hash／限界／cold再開／失敗保持を独立に設計する。参照動画品質・一般光束保存・長期60FPSは未完成。
