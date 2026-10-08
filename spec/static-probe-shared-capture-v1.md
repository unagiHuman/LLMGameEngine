# Probeと遮蔽のCapture共有

2026-10-06。[配置・pair予算](static-probe-scene-tuning-v1.md)の次工程。公開`StaticProbePairBakePlanning`を維持し、HDRとDepthを同じCaptureから生成する。[結果・進捗](../plans/static-probe-shared-capture-progress.md)を参照する。

## 実行と所有

Source、options、Material／Shadow、全Camera、全個別・合計予算、cancelをGPU作成前に検査する。同じprivate Sourceから固定した6 CameraとShadow選択Cameraを用意し、一つのRendererで6面をCaptureする。返されたDepthを保持し、同じframeから必要なHDR tensorを取得する。Backgroundとopaque alphaの処理、Depthからradialへの復元、Cube積分の演算順を保持する。

Captureの成功・失敗を問わずRendererはfinallyで回収する。GPU所有物を解放してからCPU積分とAsset生成を行い、SPB1とSPV1の両方、exact association、保存bytes、cancelを検査した後だけ完成pairを返す。旧Assetやファイルを暗黙に更新しない。

Specularは既存`EnvironmentLighting.Bake`を一回呼び、そのDiffuseCubeと全Specular mipからProbeを作成する。Diffuseの同じ積分を先にもう一度行う経路と、そこで作った未使用の6 texelを除去する。一般Environment API、Shader、SPB1／SPV1形式、出所hashの入力・prefixは変えない。

standaloneのDiffuse／Specular／Visibilityも共通Capture部品を使用する。standalone VisibilityはDepthだけを要求し、HDR tensorのreadbackを追加しない。個別jobのauthor thread検査と明示現在Source照合を維持する。

## 見積もりと観測の意味

`StaticProbePairBakeEstimate.TotalCaptureFaces/Pixels`は現在の物理的な共有Captureの6面／`6*C*C`である。旧二つのjobの和12面から訂正した。`LogicalCaptureFaces/Pixels`は個別consumerの見積もり和12面／`12*C*C`を示す。Probe／Visibilityの個別見積もりはstandalone6面の論理payload量を保持する。全readback・VRAM・期限の予測とは分ける。

`StaticProbeBakePlanning.Estimate(specular)`のDiffuse積分は一回分になり、初期の未使用6 source sampleを含めない。Capture32／Diffuse3／Specular8／Samples16では積分3,744→2,880 iterations、直接source sample390→384。SPBとSPVの独立保存量、HDR／Depthの個別logical bytes、既存予算上限は不変。既存budgetはこの減った作業量にも適用できる。

`StaticProbePairBakeResult`の既存positional fieldsを維持する。ProbeBakeは6面、VisibilityBake.CapturedFacesは追加Captureを行わないため0、Totalは6。`DedicatedCaptureRenderers`は1。両nested Teardownは同じownerの観測であり、合計へ二重加算しない。`CaptureTeardown`を一回だけ集計する。

```csharp
var estimate = StaticProbePairBakePlanning.Estimate(options);
estimate.RequireWithin(pairBudget);
var next = StaticProbePairBakePlanning.Bake(package, source, options, pairBudget);
var teardown = next.CaptureTeardown; // 一つのnative owner
var candidate = archive.WithProbe(next.Probe, next.Visibility);
```

旧4fieldの`Timings`は維持する。Validationは事前検査、Radianceは共有Capture＋CPU Probe／SPB生成、VisibilityはCPU Depth変換＋SPV生成、Totalは全同期wall。追加の`CaptureMilliseconds`はRenderer構築・6面・回収、`ConvolutionMilliseconds`はその後のCPU Probe／SPB生成を分ける。時間による強制中断やframe内更新の保証を追加しない。

## 主要確認

旧built hostで新しいbefore runを取り、保存したCapture package、Scene Binding、recipeを新hostへ固定して、4pairの全SPB／SPV bytesと実Deferred結果を比較する。再Cookした別packageの出所を比較元に使わない。追加のDiffuse-onlyと3 Cascade／PCF1でstandalone二つのjob対shared一つのownerを比較する。旧owner保持、予算拒否、cancel、current／stale、cold復元、通常Draw転送0と回収は継続する。

Catalog v24の既存2 Probe契約から発見できる。確認入口は`eng/verify-probe-shared-capture.ps1`。Build／GPUは排他で、built製品、固定Shader、before入力、既存Shadow packageを明示する。Consoleの配置編集、自動scheduler、動的GI、一般Scene品質、1080p再Bake・長期60、他Targetの実装・認証とは分ける。
