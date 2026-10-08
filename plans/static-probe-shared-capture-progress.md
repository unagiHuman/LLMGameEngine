# Probeと遮蔽のCapture共有・積分重複削減

2026-10-06。「次の工程にうつってください」により、[実Scene調整の最初の残務](static-probe-scene-tuning-progress.md#次の工程)を実装・主要確認した。[公開契約](../spec/static-probe-shared-capture-v1.md)を参照する。

## 実装と公開観測

同じprivate Source／6 Camera／RendererのHDRとDepthを共有し、SpecularのDiffuse積分を二回から一回へ削減した。一般Environment API、Shader、Cube演算、SPB1／SPV1 codecと出所hashは維持する。独立レビューで重大な問題は検出しなかった。

公開C#のBake／budget／更新判断はそのまま使える。実TotalCaptureFacesは12→6、Pixelsも半減。個別consumerの和は新LogicalCaptureFaces/Pixelsで区別する。CaptureTeardownを一回集計し、nested二つのTeardownを二つのRendererと扱わない。追加Capture／Convolution wallを旧4field Timingsへ接続した。

Capture32／Diffuse3／Specular8／Samples16の積分3,744→2,880 iterations、直接sample390→384。保存bytes／各logical payload／保存・Texture・wire上限は不変。standalone VisibilityにはHDR tensor readbackを追加しない。

## 確認結果

旧built CoreCLR／NativeAOTで新before runを作成し、保存されたCapture packageとScene Binding／recipeを新hostへ固定した。4pairの元／共有の全SPB／SPV bytesがRuntime内で一致。全Depth・HDR・ID raw、PNG／cold PNGを含む各50file、計100fileも全hash一致。画質補正をこの最適化へ混ぜていない。

追加のDiffuse-onlyと3 Cascade／PCF1では、standalone SPB＋SPVの二つのjob対shared一つのownerで全保存bytes／Capture radiance一致、12→6面、native作成量半減を確認。選択Cameraを固定してRaster Eyeを変えたCurrent、CastShadow編集のstale、既定Shadow拒否も確認した。通常Draw画像転送0、TPB2 cold復元、旧Asset保持、全予算／不正Binding／cancelの事前拒否を維持する。

Windows両Runtimeのafter各139検査passed。各19 Renderer、Created=Destroyed=2,726、live／allocation0。before各95検査／21 Renderer／2,836正常回収。beforeはCapture package作成も含み、afterは固定入力Loadと追加互換検査を行うため、report全体のRenderer合計を性能比較へ使わない。4pair本体のCapture ownerは8→4。

Catalog v24／21契約、全UTF8 32,697bytes、各8KiB未満。新共有観測は既存の2 Probe契約から発見できる。

## 更新時間

Cook済み同入力を旧／新hostで各一回ずつ観測した同期wall。CPU初回処理、driver／Renderer初期化、GPU Capture、積分とDisposeを含む。速度分布や長期性能の受入ではない。

|recipe|Core before→after ms|Native before→after ms|
|---|---:|---:|
|安全位置 C16|1,013.87→689.37|711.77→512.18|
|同位置 C32|1,026.41→377.25|711.70→359.51|
|壁近傍 C32|934.50→382.13|698.88→357.33|
|戸口閉 C32|896.71→358.52|714.98→358.22|

C32安全位置のafter内訳はCapture361.25／Convolution2.89／Visibility6.62ms（Core）、358.40／.53／.43ms（Native）。最初のC16の初回費用を保持し、再測定で値を置き換えていない。

同一after host内で別Capture対共有Captureを比較すると次になった。この対照はSpecular積分を既に一回へ削減したstandalone側との比較。

|互換recipe|Core separate→shared ms|Native separate→shared ms|native Created別→共有|
|---|---:|---:|---:|
|Diffuse-only|696.21→343.68|726.61→371.22|276→138|
|3 Cascade／PCF1|1,068.18→535.89|1,106.81→548.49|304→152|

この限定比較で約半分になった。依然として同期更新は数百msで、毎TickのBake、frame内完了、60FPS保証を実現したとは扱わない。

## 原本・再実行

- [集約](../artifacts/probe-shared-capture/acceptance-v1.json)、[全payload比較](../artifacts/probe-shared-capture/before-after-payloads.json)。before／afterのCore／Native各runにreport、summary、helper、commands、stdout／stderrを保存。
- 変更Source／helper13fileのv2前後bytes一致。各runの製品／固定Shader／before package・SPB・SPV／固定Shadow packageの前後bytes一致。独立した全Source閉包や正式保存点ではない。
- 最初のbuild-core-v1.logは検証コードの配列Count参照で失敗し、原本保持。Length修正後のcore-v2は0警告／0エラー、native-v2 publishは正常終了。GPUにfailed runはなく、未成功Build製品をGPU確認へ使っていない。
- 再実行はeng/verify-probe-shared-capture.ps1へ新OutputDirectory、built ProductDirectory、固定ShaderDirectory、before/probe-scene-tuningのBaselineDirectory、固定capture-source.dpvのShadowPackage、RuntimeとGpuを指定する。Build／GPUは排他実行。

## 次の工程

Consoleの配置・Capture条件変更・診断は、後続の[公開再authoring統合](development-probe-authoring-progress.md)へ接続済み。以下の未確認は本共有Capture工程時点の範囲として読む。次は真のreceiver rayの有限角度誤差とspecularの反射方向／parallax品質を比較する。

自動scheduler、動的GI／多bounce／streaming、1080p再Bake・長期60、他Target、全Scene品質／LLM制作成功率、全旧回帰／CI／正式保存点は本工程で認証していない。Consoleの同配置pair更新の既存matrixは再実施していない。
