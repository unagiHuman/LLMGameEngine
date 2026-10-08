# 反射点移動・材質／照明変更のTemporal進捗

2026-10-06。ユーザーの「次は反射点の移動・材質／照明変化へのTemporal対応」に従い実装。[公開C#・保存・探索契約](../spec/screen-reflection-temporal-v1.md)。Three.js／TSLを参考にした公開組み立ての基礎を維持する。

## 実装

- `ReflectionHistoryValidation.RequirePoint`でreceiverだけでなく中心hitのrigid Motion予測を照合する。旧hit texelとのpixel距離、device depth、exact source ID、world normalを検査。同Objectの別点を古い色で埋めない。
- `ScreenReflectionOptions.ValidateReflectedPoint=true`を既定とし、既存の共有hitを4本目のHistoryへ保存。新current画像Bufferを追加せず、4 History／8 sampled Resource／既存native function上限へ収める。従来source-ID方式は明示opt-outで保持。
- `WithTemporalPointSettings`から有限・範囲検査付きの通常値更新を行う。IR／Binding ABI／Plan15を変更せず、public Pass／Resource／候補交換とowned cold保存へ接続。
- 前completed Drawと現在の受理済みappearanceを照合し、材質／照明／作者Uniform／Shadow変更を次Drawの`appearance-change`へ接続する。既存受理hashを利用し、Texture／Cube／Mesh全bytesを再走査しない。失敗候補は旧署名／warmを保持、Camera／rigid World移動のみではresetしない。
- CLI `render probe ssr-temporal`とCatalog v35から探索する。旧quality／sharing-cost fixtureは`ValidateReflectedPoint=false`を明示し、凍結旧構成との比較範囲を保持する。承認baseline／数値許容値を変更して新機能の成功扱いにしない。

## 確認範囲

Windows x64 CoreCLR／RTX 4070 Laptop、256×144のmixed-material Room、GGX8＋中心point Temporalを代表構成とした。同じ登録を保つScene、GPU Decisionと独立CPU Motion参照でstationary／Cameraのみ移動／SceneとCamera共通translationを比較。受理済み材質Emission／Deferred Light変更、同値更新、失敗候補、owned cold、通常画像転送0と回収を主要確認とした。

[API／Catalog](../artifacts/screen-reflection-temporal/api-core-v4.json)48確認、[GPU report](../artifacts/screen-reflection-temporal/gpu-core-v4/report.json)22確認（CPU3を含む）はpassed。[対象Build](../artifacts/screen-reflection-temporal/build-core-v4.log)は警告0／エラー0。Catalog v35／21契約32,736bytes、全32KiB／各8KiB以内。新ABI／schema上限の拡大はない。

|条件|確認した結果|
|---|---|
|stationary|独立参照と対応するfloor hit7,684を受理|
|Cameraのみx=.25移動|同source IDでも点が離れた3,982画素すべて拒否、Resolvedと現在Filteredの差0。対応する1,410画素は受理|
|Scene＋Cameraの共通x=.04移動|有効登録9objectを維持し、対応する7,684画素を受理。Generationを不要にresetしない|
|材質Emission値変更|次Captureの4 HistoryがFrames1／appearance-change、ResolvedとFiltered一致|
|Deferred Light値変更|setter直後Created304→304／Cook14→14、次Captureはcold。一時seed確保でCreated304→306だがLive256→256／allocation17,643,552bytes維持で回収|
|同値／失敗候補|同値の次DrawもGeneration保持・Frames増・point受理。unused nonfinite照明出力の候補失敗は旧Revision／全History bytes・handle・frames／Motionを保持|
|owned cold|410,178bytesの[point.dpv](../artifacts/screen-reflection-temporal/gpu-core-v4/point.dpv)、現在材質／照明値の復元RGBA一致、GPU Historyはcold|
|転送と回収|通常Draw画像readback／CPU画像転送0。正常4 owner合計Created=Destroyed=997、live0／allocation0|

拒否する分離点は閾値に1pixelの余裕を持つsubset、受理する対応点は閾値から.25pixel以上離れたsubsetを独立CPU参照で選ぶ。境界全画素・全Sceneの品質認証ではない。Probeは保存済み単一SPBを利用し、このSceneの再Bake証明を付与していない。[実GPUの入射反射信号](../artifacts/screen-reflection-temporal/gpu-core-v4/rigid-incident.png)は診断用で、材質応答・Probe合成の再評価とは分ける。

## 代表費用

[計測原本](../artifacts/screen-reflection-temporal/gpu-core-v4/summary.json)。2warm＋4通常Drawのwall中央値3.8576ms、3.0723〜11.2473ms。1回のwarm要求CaptureでGGX8 filter GPU0.205824ms／Temporal resolve0.098304ms／Trace0.796672ms、診断Decision0.067584ms。Post合計1.433664msはreadback／history store／UI／target Postを含み、Deferred source GPUを含まない。全native peak17,643,568bytes。

このsmall構成・短時間の値を1080pや実Present／長期60へ外挿しない。今回の点対応用に新current画像Bufferは追加しておらず、診断fixtureのDecision Buffer1枚は別。appearance署名の32B結果とSHA contextはCPU側に残り、allocation0／性能改善の測定として扱わない。旧ID gateとの同条件性能比較はしていない。

## 原本

- [core-v2 Build](../artifacts/screen-reflection-temporal/build-core-v2.log)は新fixtureの`job.Build`に宣言Device capability引数が欠けてfailed。既存の宣言capabilityを渡す1箇所の修正後、core-v3は警告0／エラー0。
- [gpu-core-v3](../artifacts/screen-reflection-temporal/gpu-core-v3/report.json)はLight変更確認でfailedを保持。点移動／材質変更はpassed。assertionが既存History初期化の一時16B seed確保を値setterの「native新規作成なし」に合算していた。setter直後の費用とCapture後の派生cache初期化を分け、cold／RGBA／Generationと正常回収の条件を維持しcore-v4で上記実数値を確認した。失敗を成功原本に置き換えない。

## 次の工程と限界

次は更新予算付きProbe／動的GIの制作経路へ進む。中心点対応はGGX全footprint、view依存radiance、変形Meshや任意time-varying Shaderの不変性を証明しない。回転normal比較は保守的。appearance変更は全Historyのcold化で、局所材質Revision／局所radiance rejectionは後続。

今回の主要確認を1080p実Present、長期60FPS、一般曲面／normal map／grazing品質、Console UI／watcher、他Target／NativeAOT／SDK／LLM制作評価／全旧回帰／CI／正式保存点の認証へ広げない。2 Probe完全保存容量の延期を維持する。主要確認が通ったため本工程の通常検証を終了し、同じmatrixを理由なく増やさない。
