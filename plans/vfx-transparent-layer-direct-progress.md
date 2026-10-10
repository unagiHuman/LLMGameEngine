# 透明Temporalの直接Image入力・進捗

2026-10-09。Windows CoreCLR／HDR Forward／GPU1の限定経路を実装・確認した。[公開契約](../spec/vfx-transparent-layer-direct-v1.md)。透明Temporalを4→3Passにし、1080pのproducer native peakを33,177,664bytes（約31.64MiB）削減した。同最終Productの旧→直接→旧・各180frameで画像は完全一致、Temporal中央値は1.396／.903／1.309ms。4History・既存上限・通常画像転送0・正常回収を保持する。並行描画や以前のVFX製品の結果へ合算しない。

## 実装と互換範囲

`TransparentTemporalHistoryAuthoring.BuildFromImage`が同Viewの透明MRTをresolveの現在色・周囲8sample・合成差分から直接読む。取り込みColor PassとそのRGBA32F bufferを省き、`CurrentLayer=null`、`CurrentLayerImage=view.TransparentColor`を公開する。`ResolvedLayer`をHDR Historyへstoreし、現在coverageの背景減衰と現在full alphaを保持する。公開Sampleは直接経路を明示し、`ENGINE_VFX_SMOKE_DIRECT_LAYER=0`で旧経路を選ぶ。

旧`Build`は4Pass・既定・公開引数・生成IRを保持する。変更前の[owned DPV](../artifacts/vfx-v3-quality/temporal-v3/transparent-temporal.dpv)と4つの旧Temporal Shader Source hashが一致した。共通particle／packed SurfaceのIRとSourceも一致し、新しいBackend／IR／Plan schemaを追加していない。Catalogはv75、Plan27、raw32,370bytesで32,768bytes内。24Pass／4History・32byte頂点・既存Shader／native／保存上限を維持する。

Coreの`TemporalAntiAliasing.ResolveSurfaceSampled`は同GraphのLinearColor／Float4／texture2Dを受け、従来の3×3 RGB clampとalpha保持を使う。Core handleはImageと線形Texture assetを区別しない。Vulkan helperが実際の同owner／同View／Render extent／RGBA32F ImageとNearest／Clamp／mip0を指定する。旧TAA入口の入力制限を維持した。

## 最終Source・Productと途中原本

現在checkoutはrepository root、branch `codex/learning-walk-experiment`、HEAD `cdba8f3b09aec8a28ee9fc997b071376f875726c`。Git変更／他sessionの未コミット変更を回収せず、task差分を原本へ保存する。

最終製品は[probe-second](../artifacts/vfx-temporal-direct/products/probe-second/)と[live-second](../artifacts/vfx-temporal-direct/products/live-second/)。Buildはともにwarning0／error0（Probe70.95秒／Live26.97秒）。[Probe Source snapshot](../artifacts/vfx-temporal-direct/source-at-build-probe-second.json)／[Live Source snapshot](../artifacts/vfx-temporal-direct/source-at-build-live-second.json)の556fileは完全一致し、[実行後差分](../artifacts/vfx-temporal-direct/after-final-runs-delta.json)は0。Core／Rendering／Vulkanの3 DLLもbyte一致、Vulkan SHA256は`aed2701574d05c3b37216faf93cf09808d91be60f38a31f8ed13ee360b42a521`。

[製品manifest](../artifacts/vfx-temporal-direct/product-manifest.json)／[実行記録](../artifacts/vfx-temporal-direct/execution-record.json)に完全hash・引数・環境・終了結果を保存する。最終Live launcherは実行前後の製品hashも照合した。これはon-disk製品と親の起動記録で、loaded dependency自己証明ではない。[task Source manifest](../artifacts/vfx-temporal-direct/task-source-manifest.json)と閲覧用patchは共有fileの観測差分を含み、専有変更や一括commitの一覧とは扱わない。

先行live-first／probe-firstとProfile3run、GPU-firstは履歴として保存する。並行したGridSplat Source更新で先行と最終のVulkan DLLが異なったため、最終同DLLのGPU-finalを確認した。Catalog先行runは既存FFT API表記の照合不一致で29確認時に停止。GridResolution／ButterflyStagesPerPassの現行表記に検査を合わせ、最終runを成功させた。失敗原本と成功数を合算しない。

## 検証台帳

|最終対象|結果・原本|
|---|---|
|新API／Cook CPU|[cpu-second](../artifacts/vfx-temporal-direct/cpu-second/report.json)：21確認passed。3／4Pass、Color buffer差1、共通IR／Source、raw Color拒否、Profile、semantic／foreign Graph、ExportFiles resolver roundtrip、旧4 Source照合|
|Compute／Ocean＋Catalog CPU|[catalog-api-second](../artifacts/vfx-temporal-direct/catalog-api-second.json)：91確認passed。新入口探索・既存上限・現行FFT表記|
|focused CPU／Cook＋実GPU|[gpu-final](../artifacts/vfx-temporal-direct/gpu-final/report.json)：106確認passed、failed0。CPU21を含むため上段へ加算しない|
|数値一致|97×65 odd矩形のcold／2warm／Camera roll＋yawでraw HDR・current／resolved layer・final HDR・Motion／Guideの旧新誤差0。covered border110pixel／4channelの誤差0、透明／full alphaはexact保持。zero-RGB煙は現在背景を保持|
|Temporal／所有|独立HDR／対応点oracle、sort入替、overlap拒否、slot置換／Kill／rewind／gap／epoch、View cut粒子保持、全cold優先、投影切替、owned fresh cold、候補失敗旧owner保持|
|同期・通常転送|resolve前のColorAttachmentWrite→sampled-read実Image barrier、resolve／composeの両Graph sampleと実output buffer barrierを4連続frameで確認。read→readには追加Image barrierを要求しない。通常Drawのhost mapped／copy0|
|GPU回収|17 native receiptすべてcreated＝destroyed、live／allocation0。receipt件数は独立資源寿命の総数へ合算しない|
|実Live|最終同Product Profile180×3、true NoProfile600、preview720。各consumer／producer／export／NT正常回収|

## 同最終Product・1080pの費用

同live-second、同Source hash `d4810e5b84cd9507b1904f062e8bfcf782c008bc88b4df0a4475cdc72b3a3d81`、seed／clock／event／Camera／step `.016666667`／1920×1080 producer→1440×810 Presentを共通にし、旧→直接→旧を逐次実行した。各180frame／Camera179変更／4History世代1・frame181。標準Capture8／180のPNG bytesとRGBA全2,073,600pixelは3run完全一致。

warm sequence31〜180の150record、p95はnearest-rank。[集計](../artifacts/vfx-temporal-direct/metrics.json)／[独立監査](../artifacts/vfx-temporal-direct/review-final-profile-audit.json)。報告`gpuMilliseconds`は各Pass end−前Pass end（先頭は自身start）でgapを含む。全Pass和はfirst-to-last timestamp spanと一致するが、各Pass自身のend−startとは区別する。consumer／Present／scanoutは含まない。頻回Captureのpreviewを性能対照へ使わず、hostは非Captureの149recordで集計した。

|条件|透明Temporal中央値／p95 ms|producer全span中央値／p95 ms|host reply中央値／p95 ms|
|---|---:|---:|---:|
|旧4Pass・old-final|1.396224／2.240512|3.489808／5.647136|12.9816／18.8285|
|直接3Pass・direct-final|.903168／1.232896|2.895488／4.297184|11.8273／13.0912|
|旧4Pass再測定・old-final-repeat|1.309184／1.521664|3.204160／4.837952|11.8968／13.0619|

初回旧→直接のTemporal中央値約35.31%減／全span約17.03%減。旧再測定にもばらつきがあり、一定改善率や長期性能を保証しない。Sceneの公開Passは13→12、透明recipeは4→3。producer peakは682,058,368→648,880,704bytes、差33,177,664bytes＝RGBA32F取り込みbuffer33,177,600＋Uniform64。consumer peak34,836,480bytesは共通。owned保存は256×144設定で363,256→361,692bytesであり、1080p packet保存容量の値ではない。

## 通常再生・実画面

[NoProfile600](../artifacts/vfx-temporal-direct/noprofile-final/live.json)はProfile disabled／Camera599変更／4History世代1・frame601、非Capture warm569replyの中央値11.8655／p95 12.9846／最大15.6884ms。通常転送0、producer323／323・consumer25／25・NT9／9・export9／9・process handle1／1を回収した。短期host replyを物理FPSや安定60の認証へ使わない。

[preview720](../artifacts/vfx-temporal-direct/preview-final/live.json)はCamera719変更／4History世代1・frame721、同回収・通常転送0。3〜3.5秒のclock pause、停止／再開、Emitter移動、Killと再開、Camera rollを実際に再生した。頻回Captureありのhost reply p95 66.4938msを性能改善へ合算しない。

[実映像GIF](../artifacts/vfx-temporal-direct/vfx-smoke-direct.gif)は当該runの61枚のGPU Captureから作成（960×540／200ms／933,490bytes）。[Capture sequence原本](../artifacts/vfx-temporal-direct/gif-manifest.json)を保存し、生成画像で動きを再現していない。煙がopaque boxへsoftに交差し、Camera移動に追随する実画面を確認した。一般動画品質の人間受入とは分ける。

## 残る範囲と次

次は複数の有限Emitterを単一透明Instanceへ束ねる共通sort／clock／generation契約。まず最大128slotの共有atlas・材質と4Historyの範囲で設計し、64parameter制限を守る入力分割を検討する。Emitterごとの独立Drawを一般multi-layer品質の解決としない。

大量粒子／indirect／atomic、一般multi-layer Temporal、GPU2、NativeAOT／SDK／他Target、長期性能・安定60、一般煙／炎の制作品質とLLM制作評価は未完成。今回の改善で旧上限やGPU結果をSimulationへ戻さない所有境界を緩めない。
