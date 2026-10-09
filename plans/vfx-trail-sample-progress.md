# 双彗星の連結トレイル・制作と確認

2026-10-09。ユーザーの「トレイルを使う、よい感じのエフェクトをサンプルとして」へ、cyan／violetの二つの光が台座を旋回するTrail Labを追加した。[制作ガイド](../assets/showcase/vfx-trail-lab/README.md)／[公開C#のSample契約](../spec/vfx-analytic-trail-sample-v1.md)／[実録画](../assets/showcase/vfx-trail-lab/preview.gif)。

## 見た目と構成

細い白い発光の芯、色のある縁、尾の先細り、先端orbと小さな火花を使う。二つの帯は半周ずらして1.4周し、.45秒から4.65秒にかけて上へ旋回する。直近1.05秒の作者軌道をたどり、5.7秒以降は消える。中央の柱・8面crystalに対するdepth-testで、手前と奥の関係を見せる。円形の暗い台座、頭へ追従する二つのPointLight、明示ambient、10度のCamera移動とBloomを公開C#から組み立てた。

前の魔法弾の粒子残光とは構造が異なる。二本それぞれ80segmentのstripが、共有頂点とindicesで実際につながる。324のstrip頂点＋8の先端頂点＋96の火花頂点＋84の未描画paddingで512頂点、1,116indices。一つのidentity World／Additive Meshを1 Computeで生成する。32byte頂点ABIのPosition／Normal／UVを固定256×4 RGBA32Floatの16KiBへ出力し、既存Geometryの依存・barrier・guardを使う。

初回CompileはMaterialProgramBindingへ存在しないWithParameterを呼んだため停止した。WithUniformsで明示したclockを設定するよう修正し、失敗原本を保持した。最初の実画面では出現直後の尾に切れたcapが見えたため、半幅へ`(1−nodeFraction)^.25`を加え、clipped区間の末端も常に幅0へした。geometry側の変更を独立oracleへ合わせ、改修後の画面を録画した。

描画は8作者Pass／6Compute／8Buffer／0History。内訳は頂点Compute1、既存multiscale Bloom6、Target Tone1。SceneのForwardやGPU guardなどのnative stageは別に計測する。作者24Pass、既定StorageBudget64MiB、Geometry／Shader／保存上限は維持し、外部atlasは使わない。

## 凍結Sourceと製品

ゲーム側の`assets/showcase/vfx-trail-lab`の4C#とLive manifestが実装。`TrailRibbonDefinition`は再利用できるSample helperで、配布engine DLLへ新しいAPIを追加したものではない。既存Magicのaccepted `artifacts/vfx-magic-flight/products/live-v1`を再利用し、エンジンを再Buildしていない。rootの並行Rendering閉包を今回の確認へ取り込まず、Source checkout／既定index／他セッションの変更を維持した。今回のcommit／pushは実施していない。

`artifacts/vfx-trail-lab/`へ原本を保存。`game-source-v1`はCompile失敗版、`game-source-v2`は修正版の初回見た目、`game-source-v3`は尾の改修後。`verification-source`／`source-v1-before-build.json`は既存Probeに新Sampleとfocused検査を追加した凍結Source。Probeはaccepted Engine.Core／Rendering／Vulkan DLLを直接参照し、既存の他suiteは再実行しない。`products/probe-v1`のBuildは警告0／error0、3Engine DLLはLiveとbyte一致。

各`execution-*.json`に引数、Source／Productの実行前後hashを記録し、実行中のProduct不変を確認。`performance-summary.json`、`focused-v1/report.json`、`video-v3-final.gif.manifest.json`とsource PNGを保持する。`preview-v1`のCompile失敗と`preview-v2`の尾改修前を、成功済み最終runへ読み替えない。

## 機能と所有の確認

Windows CoreCLR／HDR Forward／GPU受付容量1でfocused16確認passed（CPU／Cookを含む）、GPU passed。共有辺を持つstrip topology、4,098点の独立double軌道、7clockで全512頂点のPosition／Normal／UVを検査した。最大位置差は約2.84µm、Normal差約1.05×10⁻⁵、UV差約5.96×10⁻⁸。開始前と5.7秒後は、描画される全triangleが有限かつ面積0で残らない。同clockの再現、Cameraを変えた幅とbasis、保守Boundsを確認した。

受理Draw後のSaveCurrentは247,092bytesで既存512KiB内。新ownerへincoming Material bindingを渡さず、保存clock／Shader／defaultsだけから全512頂点と画像をexactに復元した。GPU History checkpointは存在しない。ゼロ法線の不正候補を既存guardで拒否し、旧owner／revision／入力／保存物／頂点が使えること、accepted／cold／rejected資源の正常回収を確認した。

通常Drawの画像／頂点record転送は0。ただし既存Geometry guardは1meshにつき16bytesの検査metadataを取得する。画像転送0をCPU転送全体0としていない。

## 実GPU録画と費用

同Product／同4Sourceで、改修後`video-v3`は360frame／Camera336変更・Profile無効、`profile-v1`は180frame／Camera168変更。animationStepは固定1/60。実Captureは1920×1080、共有Presentは1440×810。両runのHistory0、通常画像転送0、producer／consumer／共有export／NT handleの回収を確認した。

6frameごとの60実Captureを960×540へ縮小・GIF palette変換し、[Sample内のpreview](../assets/showcase/vfx-trail-lab/preview.gif)へ保存した。Pillowが同一画像をまとめて57GIF frame、冒頭200ms＋中間55枚各100ms＋末尾300msで総6秒を保持。生成画像／補間は使わない。GIFのcapture間隔は実機FPSを表さない。Source PNG hashと変換手順をmanifestへ保存した。

Profileのwarm seq31〜180の150frameで17native query stageのclock／順序／delta合計を確認。first-start〜last-end GPU span中央値1.96392ms／p95 3.0392592ms。作者頂点Computeのdelta中央値.006608ms、Bloom6のdelta和.600064ms、Tone .326144ms。群の中央値を足して全中央値としない。共有publication copy／Present／scanoutを含まず、安定60FPSの認証ではない。producer native peakは302,964,272bytes。初期Live DPV256×144の246,763bytesと、全受理defaultsを含むSaveCurrent247,092bytesは別原本。

## 再利用と品質の範囲

[AI素材索引](../assets/showcase/ai-samples.json)の`vfx.twin-ribbon-trails`から4Source、Live入口、実録画、調整点を探せる。`TrailRibbon.cs`のpath／時間／幅・色、`TrailAppearance.cs`の周囲光、`Scene.cs`のCamera／台座／Bloomを調整する。previewを実行用manifestとして渡さず、`trail.json`を使う。

この有限作者軌道は直近の位置を解析式からGPUで再生成する。未知のattachment移動履歴やScene collisionの結果ではない。Additiveの光が交差して加算される芸術的表現で、煙の吸収／透過として使わない。Temporalと前頂点Motion、一般runtime path ring、物理衝突、局所光の影、GPU2／NativeAOT／SDK同梱／他Targetは今回未確認。背景は簡素な制作台で、ゲームSceneの完成品質とは区別する。
