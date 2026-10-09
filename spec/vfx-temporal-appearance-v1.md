# GPU煙のappearance・透明Temporal契約

2026-10-09。repository rootの限定V3を拡張する。Windows CoreCLR／HDR Forward／GPU1。確認済みの範囲・Source／Product条件は[専用進捗](../plans/vfx-temporal-appearance-progress.md)へ記録する。旧[V3初回](vfx-billboard-smoke-v1.md)の保存・測定は履歴として保持する。

## 明示したappearance

`GpuBillboardParticleOptions.InterpolatedAppearance`は既定false。trueでは32byte Position3／Normal3／UV2を維持し、UV.xへ`2*sortedRank+localU`、UV.yへ`localV`を明示して保持する。Materialは同ownerのCenters／SortedSlotsから原slotと正規化ageを取得する。Normalにはageを隠さない。

対応する`SpriteMaterial` overloadは`phase=age*(frameCount-1)`の隣接2frameのRGBAを補間し、tileの最初・最後のtexel中心へUVを収める。Data atlasのRGBは作者が線形の色倍率として与え、補間RGBへtintを掛ける。Atlasの幅・高さはcolumns／rowsで割り切れる必要がある。coverageはalpha×opacity×birth/death smoothstepで連続に変化する。末端は最終frameを保持し、死亡slotは無効になる。旧overloadはnearest atlas／size envelope／device-depth fadeを保つ。

`MaterialOpaqueRayDistanceGap()`はopaque-only snapshotと現在のFragmentから、現在のCamera rayに沿うworld-space距離を返す。Perspectiveは眼からFragmentを通るray、Orthographicは固定View Forward。これはray距離のメートルであり、View Forward方向のdepthやdevice depthではない。`softDistanceMetres`はこの差を0〜1のcoverageへ変換する有限の制作パラメータ。opaqueのないclear depthは大きい有限gap、退化した投影は保守的に0を返す。

Material fieldのForward使用は`forward-material-field-v1`をProfileと実Deviceへ明示する。固定Retained RGBA32F、最大4field、同owner、単一writerとRaster前の依存閉包を維持する。旧`material-field-v1`のfused Deferred契約を変更しない。Forward GPU2を暗黙に有効にしない。

## 粒子の対応と4 History

`GpuParticleEmitterOptions.PackStateHistory`は既定false。trueではbirth／velocityを交互のfloat4へ保存し、packetとstateの2 NumericHistoryを使う。各slotのgeneration、有限timeline、clockのidempotence、rewind／gap／epochの意味は[V2](vfx-gpu-emitters-v1.md)と共通。旧falseのJSON1を維持し、trueだけEffect input JSON2へ保存する。GPU checkpointを保存しない。

`TemporalAppearance`も既定falseで、InterpolatedAppearanceとpacked stateを要する。前回packet clock、前回の原slot birth／velocityからprevious center／radiusを解析再構築する。現在のrankと前回のrankを同じ粒子と扱わない。ordinal／birth-clock／epoch、前回生存と時間範囲が一致する場合だけ対応を受理する。前回成功CameraのRight／Upで同じquad上の点を復元し、rollとsize変化を含むprevious world pointを提供する。

## 透明MotionとTemporal

`BuildPremultipliedTemporalSurface`の明示出力はprevious world Position、対応Valid、exact birth identity、reactive。一般opaque／旧premultiplied SurfaceのABIと出力を保持する。透明の専用Motion／Guide／coverage／premultiplied Color attachmentを使い、opaque Depth／ObjectId／Surface guidesを維持する。`forward-transparent-temporal-v1`と`scoped-temporal-history-v1`を明示し、実Deviceの7 color attachmentと対応するfloat format／blendを要する。

奥から手前へのsortで最後のcovered Fragmentを代表donorとし、複数layerのMotionを平均しない。重なりはcoverageの追加観測から検出し、Temporal混合を保守的に拒否する。この代表処理は全layerの正しい光学的再投影や一般OITの完成ではない。

`TransparentTemporalHistoryAuthoring.Build`はView scopeのSurface／透明HDR2 Historyを構成する。packed Emitter2と合わせて既存4上限へ収める。identity／前回Depth／coverage、対応Validとreactiveを検査して履歴を選び、既存の有限weight上限を維持する。透明層のRGBだけを再投影・3×3 clampし、最終Colorへ`resolvedLayer.rgb-currentLayer.rgb`を加える。現在のcoverageによる背景減衰と最終alphaを保持し、背景込みのColorを煙のMotionで再投影しない。`CurrentLayer`／`ResolvedLayer`でこの独立層を診断できる。

入力は同じForward Viewの未加工`view.Color`に限る。同ownerでもgraded／fogged等の加工Colorは`TRANSPARENT_TEMPORAL_RAW_VIEW_COLOR_REQUIRED`で拒否する。後処理はこのrecipeの`Color`へ接続する。`view.TransparentColor`のalphaはsource-over coverageで、`TransparentCoverage`はsum-alphaの独立観測である。ResolvedLayerのalphaはCurrentLayerのalphaを保持し、最終Colorのalphaも現在のfull Colorを保持する。

billboardはCameraへ向く点の対応を使うため、共通optionsの`NormalCosThreshold`は法線donor判定に使わない。coverage差は`.05`以内を要し、重なり・出生・cold・reactive1は履歴を拒否する。

`ResetViewHistory("camera-cut")`と明示frame resetはView cachesと前回Cameraだけを破棄し、受理済み粒子stateを保持する。Run／Build／Asset／RenderEpoch／simulation branchの変更は従来どおり全Historyをcoldにする。新ownerもcoldで開始し、保存pixelを復元しない。View scopeを使わない旧Planのreset方針は維持する。

同frameでCamera cutとsimulation epoch等の変更が重なる場合は全Historyのcold開始を優先する。Tick rewindも全coldとする。Perspective／Orthographicの切替は透明だけのViewでも検出し、Viewだけをresetする。

## 範囲

単一identity WorldのPremultiplied Instance、既定64／最大128slot。煙のTemporal構成は宣言前に既存の`UseResourceProfile(RenderResourceProfile.Extended)`を明示し、24Pass／4History・既存Shader／native／owned容量内へ収める。Standardの予算を緩めない。複数Emitter全体のsort、GPU2、indirect／大量粒子、一般multi-layer Temporal、TAAU／TSR、NativeAOT／SDK／他Targetと安定60は別の受入を要する。
