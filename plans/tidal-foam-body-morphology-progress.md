# 統合泡の白帯・薄片の形態修正

2026-10-15追記：[動き全体の不自然さと不採用試作](tidal-foam-temporal-quality-progress.md)を確認した。次工程は[時間状態から形を作る契約](../spec/tidal-foam-temporal-quality-v1.md)を優先する。下記rim-v2は復元・保持した作者入力であり、自然な動きの受理版ではない。

2026-10-15。既存の砂浜・海・太陽Sceneを継続。[制作契約](../spec/tidal-foam-body-morphology-v1.md)、[距離別品質ルール](../spec/render-distance-quality-review-v1.md)を適用した。

**局所改善はあるが、画質は未受理。** 旧v5の太い白帯・角張る孤立片は弱まった。最終rim-v2でも細長い三角／帯状の片、白い面の平板感、青い下縁、遠景の細い白線と疎な後方泡が見える。自然な密な気泡・孔縁・崩れ方には達していない。機能と数値の成功を画質の合格に読み替えない。

## 実装

- 共有Modelへ明示CoastalBodyを追加。全xの低く狭い不均等な供給spineと、写真Guideの排水・枝・孔を同じsigned fieldへ接続。既定Legacyと独立LabのMesh抽出は維持した。Legacy式のSource比較は実施、全clockの実行回帰は行っていない。
- 640×96候補格子から2D適応抽出し、局所H／rho誤差を見て内部をまとめ、輪郭に頂点を配分。上面と孔壁を持つopen-bottom interfaceへ変更し、不可視の底面は作らない。下端は実GPU水／地形seatの0.2mm下。旧追加0.3mm持上げを除去。
- shape-v1では境界のほとんどが実H代理0.45mmへ潰れた。rim-v2は凝集と排水に応じて境界を厚くし、低packingの後方片を実footprintから侵食。境界H中央値0.45→1.220mm、P10 1.057mm／P90 2.036mm。これは今回shape-v1→rim-v2の比較であり、旧v5の値ではない。厚い境界約11%だけに丸い肩を追加し、全周を一様なtubeにはしなかった。
- micro Normalをmin(.20mm,.20H)とrhoへ制限し、独立したRGB斑点を除去。σ330／連続alpha／同じSun・Sky・Shadow、既存の水Temporal→泡→共通Air→Lensを維持。新Pass／Historyは追加していない。
- 作者CameraへDistanceReviewを追加。Closeを4.5秒保持→8.5秒までOverviewへ引く→保持。波clockは通常どおり進む。FreeCameraのidle pose保持による上書きを避け、録画はClose＋NoFreeCameraで実行。

## 固定Sourceと製品

最終は `artifacts/tidal-foam-body-morphology-20261015/candidate-rim-v2/receipt.json`、32入力（31C#＋manifest）。aggregate SHA-256:

`2b374783cd5056c44879c6f60282f5558730e6092133652d1021a7384ce7a00d`

Geometry `75daea6990ad1e7831ea2a1fb3afb0e32cfb992ada6a50c9194abf9930d15115`、Model `61ab94e881349cf90b22e11f4ea988da57f060e5dfacb18a2b2ce02605f0e5cb`。

runtimeは前taskの `artifacts/tidal-foam-outline-optics-20261015/build-late-premult-v5/products23` を23file同byte再利用。今回Engine Build0。Vulkan DLL SHA `9bc19d7ac9a727935e3b77491e21263ec505219469bbf882227fc85a014ae5bd`。前taskの6Compileは今回の実績へ加えない。前task最終v5と初期Sourceをbaseline-initialへ保存し、過去の証拠は編集していない。

## 限定CPU／GPU証拠

`variant-rim-v2/result.json`：clock3.8、39,449 used／39,552 padded頂点、189,999index、上面29,877triangle、輪郭15,085辺。意図した開口は全て下壁端で、他の開口0／向き不正0／Normal不正0、面積1e−10m²未満0（最小4.092e−9m²）。H代理0.838〜8.2mm、投影面積3.972m²。metadata1024×309／1,265,664bytes、Content SHA `3bc58453a11ee5897897673e3c51137960debb4bee953ca3fc173d5d70b1425b`。

新indexed三角形への供給支持801/801は16m template＋実adapter逆写像のCPU検査。4tileのREST X[-32,32]・Camera非依存配置は維持するが、このCPU値だけで実64mの可視連続被覆を認定しない。抽出1回のhost時間約4.861秒はGPU時間や安定速度ではない。

`gpu-check-near-rim-v2-final-v2.json`：実tile1の全39,552 padded頂点でUV H／rhoのbit不一致0、全finite、Normal長最大誤差1.46e−7。contact257点は全finite／valid、bracket内。最大隣接Z jump4.722158m、1m超3区間が残る。ほか2.169m／3.949m。新候補の残る3GPU streamは再読取しておらず、全域の接触連続性／全4streamの支持は未認証。旧候補の値を付け替えない。

## 実画像と動作

最終同Source／runtimeの3runを `final-audit-rim-v2.json` で照合。近景4＋遠景4＋移動140＝148Present。native Captureは1920×1080、共有Game View1440×810。通常表示の画像readback／CPU画像転送0。終了3runのGPU／共有handle／作者contextは全回収。描画Pass28／History4、既存Pass上限32・合成47/48等の予算を保持。

| 観察 | 保存先 | 条件／判定 |
| --- | --- | --- |
| 近景 | [実1080p](../artifacts/tidal-foam-body-morphology-20261015/near-rim-v2-final/consumer/aureole-4.png)／[等倍crop](../artifacts/tidal-foam-body-morphology-20261015/review-final/front-after-1to1.png) | Eye(-3,.65,3.2)、pitch−.55、FOV.70rad、clock3.8。太い白幕は減るが平板な白面と薄片・青い下縁が残る。 |
| 遠景 | [実1080p](../artifacts/tidal-foam-body-morphology-20261015/far-rim-v2-final/consumer/aureole-4.png) | Eye(0,24,28)、FOV76deg、clock3.8。全幅の細い泡線が見えるが、自然な密度・枝合流・反復を合格にしない。 |
| 近→中→遠 | [実GIF](../artifacts/tidal-foam-body-morphology-20261015/motion-rim-v2-final/recording/wave.gif) | 140frame×step.08秒、4frame毎35PNG。実Camera51frame変化。作者clock再生で、実測FPSの動画ではない。 |
| 旧候補比較 | [before/after](../artifacts/tidal-foam-body-morphology-20261015/review-final/before-after.jpg)／[観察とcrop座標](../artifacts/tidal-foam-body-morphology-20261015/review-final/review.json) | 旧最終v5と同runtime／Scene／光・露出・clock3.8・native解像度。形・材質・seatを変更。 |

近景／遠景ともHistoryの実完了数は各[5,5,5,5]・generation1。移動は各141。初期GPU検査drawを含むためPresent数と同一ではない。各pending0・scheduled==completedを確認した。比較PNGは最終Drawで保存し、テンポラル品質の受理と区別する。

今回見た実写は保存済みEleana MelidisのPexels写真#19487606。薄い後方から密な縁へ不均等につながる形と比較したが、同じ写真はGuideの作者入力でもあり独立した一般化評価ではない。新たな実写動画は今回閲覧していない。以前の観察を今回の新観察に見せない。

## 候補・不採用・途中失敗

- 材質のみcandidate-material-v1の実近景は形の欠陥をほぼ改善せず。candidate-shape-v1では広い白帯・角片は減るが、低い白ribbonと紙状断片が残りrim-v2へ進んだ。中間のnear／far／motion証拠は最終148Presentへ合算しない。
- 初期CPUの予算超過案はGPUへ渡さず、頂点／index上限を引き上げなかった。
- H／rho Atlas案は凍結shape-v1の44万点CPU比較で不採用。旧三角形補間とのalpha差P99約.37〜.41が残り、元chartを正確に運ぶ契約なしで単純置換しない。`material-chart-prototype/summary.json`参照。製品にAtlasは追加していない。
- movie step.1のfloat丸めによるValidateRange失敗、tensor array呼出しとprefix誤りは `tool-failures.json` に保存し、成功合計から除外。GPU検査script初回はTextureのtyped Content hashとraw pixel hashの混同2条件だけ失敗したため、v2でheader込み正規hashへ修正した。これをGPU障害とは扱わない。

## 操作と次工程

`artifacts/tidal-foam-body-morphology-20261015/movie.ps1 -Name <新規名> -Stage candidate-rim-v2` で同じ録画を再現。`run.ps1 -Name <新規名> -Stage candidate-rim-v2 -ShoreView Scene -Frames 0 -CaptureEvery 0 -AnimationStep 0` はrealtime FreeCamera操作用。RMB＋マウス／WASD、Shift加速等は既存操作。demo-rim-v2-liveは最終148Presentの終了監査から分ける。

次は、白い面の内部にある低い凝集・排水と、細長い片の断面・輪郭を同じH／rho場で整える。局所自己遮蔽／泡内の光の広がり、正しいcontact Jacobian Normal、元chartの保持も必要。σや全体alphaを下げて欠陥を隠さない。

templateの形は引き続き3.8秒固定で、現在GPU水面へ移動・変形する。今回の動画は自然な出生・輸送・孔成長・切断を実装した証拠ではない。固定形状の時間接続とPrevious World、複数wet interval／岸線branch、4chartの継ぎ目、残る3stream検査、GPU時間／60FPSは残務。参考品質・沿岸部品化・画像自動修正も未完。
