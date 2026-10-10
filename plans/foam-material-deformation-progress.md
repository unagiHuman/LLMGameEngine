# 泡の伸長・分裂と物質footprintの進捗

2026-10-10、海制作10.84。[公開契約](../spec/foam-material-deformation-v1.md)／[制作順](ocean-brushup-roadmap.md)。ユーザーの「次よろしく」に従い、B2のmean material mapの局所変形、穴の拡張、material footprintを既存Tidal Coveへ接続する。広いRunup Cameraと青い昼空を維持する。

## 実装

- 現在atlasの同じ4tapからpremultiplied material momentsのquotient微分を公開する。追加のstrain Historyを作らない。
- 支持不足等の有限mapは明示confidence0／identity、nonfiniteは候補拒否と旧版保持へ接続する。
- material座標が既に表現する伸長へ、年齢と伸長に応じた穴・見た目の消散を追加する。蓄積massは変更しない。
- 最大map特異値からmaterial footprintを決め、既存owned detailの2tap／Mipへ接続する。
- `FoamDeformation Auto／Mean／Gradient`とSource Inspectを提供する。Signalだけへ追加し、反射／Water Colorの上限32を維持する。

## 確認

限定Windows CoreCLR／GPU1で実装と確認を完了した。受理済み229 sourceへhelper2を加えた231の限定Vulkan Buildで、Core／Rendering／Liveは前工程のDLLを再利用した。初回は19.00秒、SVD修正後は40.22秒、警告0／error0。最終`build/product-live-v2`／`vulkan-build-receipt-v2.json`はreader1だけの変更、並行VFX混入・凍結後source差分・非Vulkan製品差分0。全root／SDK Buildとは区別する。

初回`verified-v1/report.json`は103（CPU24＋GPU経路79）passed。19 synthetic、5 liveの通常Draw画像転送0、停止／反転／clock保持、invalid候補旧版保持、回収を確認した。しかし実`scene-v1`に黒いchecker斑点が出たため、映像を受理しなかった。メタデータ`closed`／120Presentを映像の合格へ読み替えない。

原因は近等方float32 SVDの桁落ちと1ulpの特異値順位逆転。正しい有限値を厳密な`max>=min`検査で拒否し、SignalへNaN sentinelを出していた。列norm差の安定式、hi／loの明示整序、`stretch=1/lo`へ修正し、検査を緩めず再確認した。

最終`verified-isotropic-v2/report.json`は45（CPU5＋GPU経路40）passed。近単位行列／等方.7076600194／stretch／shear／variable coverage／薄支持／operator上限／foldの8代表と失敗旧版保持・正常回収を確認。厳密順位違反0、最大Gradient／Material差2.38419e-7、SVD4.76837e-7、Detail4.35399e-8。通常8Drawの画像転送0。最終checker Source／DLL／Vulkan product hashを照合した。初回103や前工程104、CPU単独の件数へ合算しない。

`scene-v2/live.json`は1920×1080 producer／1440×810 scaled Swapchain、共有120Present／Camera119変更。通常image readback／CPU画像転送0、成功候補・最後の明示Capture・正常Close／process退出・ALC0を確認。producer802／802、consumer25／25、NT9／9、export9／9、live0／allocation0／outstanding0。最終Captureの黒斑点は解消し、同water ROIの低RGB画素数は失敗版10,786→修正版0、全画面は28,127→0。これは指定ROIと実画像の不具合確認で、一般品質の自動認証ではない。

実CookはSignal Native32／542node／6resource、Reflection32／2747／8、Water Color32／670／8。24作者Pass／4History、Buffer上限24と既存上限を維持する。reader Compute8／Fragment10、Detail4 Native、最終式括弧最大37。追加のPass／Buffer／History0、実native allocation859,699,392bytesで前工程と同じ。

sequence31〜120の90frameはGPU stage合計中央値15.390304ms／p95 15.82048ms、Draw wall中央値19.61075ms、Signal中央値1.22368ms。共有copy／Presentはquery範囲外、Profiling有効・最後に診断Capture1回の短いrunである。前工程は別runでGPU clock等を固定した比較ではないため高速化率を計算しない。Signalの追加計算と全体費用を分け、安定60FPSの完成とはしない。初回Present84.81秒にはShader Cookを含み、C# Compile1.042秒とは分ける。

最終照合は`artifacts/foam-material-deformation/completion.json`。231 engine source、23 game入力（16C#・6manifest・wrapper）、Product、checker、GPU原本、Captureをhashで照合した。Source Inspectの`foamDeformation=Gradient`／支持bounds／穴の応答が実runのSource hashへ一致する。

通常Drawはnonfinite sentinelと一部inline scanを持つが、候補準備時の全field finite検査を通常Drawごとにhostへ通知する経路は今回対象外。Signal／Shadingの1080p全Tensor各31.64MiBは既存診断16MiB上限を超えるため取得せず、上限／寿命を拡大しなかった。全frame finite、一般時間品質、SDK／NativeAOT／他Target／全旧回帰／CIは未認証。

## 起動

```powershell
pwsh -File assets/showcase/tidal-cove/run.ps1 `
  -View Runup -LightingPreset ClearDay -FoamTransport Material -FoamDeformation Gradient `
  -SurfaceTimeModel Spectral -GeometryDetail Grid -CausticQuality Sharp `
  -CausticSurface Rendered -RefractionBoundary SurfaceMatched `
  -WaterTemporal Reflection -RefractionHeight Baked `
  -ProductDirectory artifacts/foam-material-deformation/build/product-live-v2 `
  -ShaderDirectory artifacts/ocean-quality-q1/fixed-shaders/a `
  -SourceDirectory artifacts/foam-material-deformation/source-v1
```

`-Frames 0`はCloseまで継続する。`-FoamDeformation Mean`で10.83の比較方式へ戻せる。[実GPU画面](../artifacts/foam-material-deformation/scene-v2/consumer/aureole-120.png)。

## 次

B2の一般時間品質・複数cohortのmap混合は残る。次の制作優先はB3の水照明・泡照明・波頭透過光、続いてB4の広域Camera追従格子／LOD。現在の引いた構図では固定格子の外周が見える。安定60FPS、完全owned8MiB、他Target等は既存ロードマップへ継続する。
