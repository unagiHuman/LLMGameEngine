# Screen構成の容量と1080p実行 v1

2026-10-04。ユーザー依頼「16ステップ構成の容量削減と、新構成の1080p性能測定」の限定契約。[Screen品質](screen-space-quality-v1.md)のShader / Pass / Resource構成を維持し、公開APIから高解像度へ接続する。数値・画像の最終結果と測定条件は[進捗](../plans/screen-capacity-and-1080p-progress.md)に記録する。

Slang 2026.19のCookを明示`-O2`へ変更した。Shader IR、生成Source、Binding ABI、有限値検査は変えない。開発Cook依存Keyは`authoring-cook-v2-O2`とし、以前の設定と混同しない。製品Manifestは従来通りSource / Binary / ReflectionのSHAを検査する。既存owned製品はCookせず読み込む。

所有保存の512KiB、展開8MiB、各ファイル1MiBは維持する。Material Program付きclosureは従来のDPV3 / Brotli quality5を最初に試し、超過時だけquality9を試す。さらに超過した時はDPV4を使い、`.spv`のuint32の各byteを4列へ配置してからBrotli圧縮する。転置は長さを変えず、復元後の全wordと浮動小数点bitは元と同じである。命令の省略、精度の削減、Pass削除、ステップ数変更は行わない。DPV4でも予算を超えるclosureは拒否する。

LoaderはDPV4の場合だけSPIR-V byte配置を戻し、その後に従来のSHA、Source、Reflection、SPIR-V検査を実行する。DPV1 / 2 / 3の読込は維持する。`PayloadVersion == 3`はMaterial Programを持つ論理内容を表す。保存encodingのDPV4とは別であり、以前の実行ファイルが新DPV4を読めることは約束しない。

```csharp
// compose は RenderAuthoringJob の公開制作callback。
var scene = compose.Forward("scene", "world", "view");
compose.Resources.StorageBudget(256L * 1024 * 1024);
var levels = ScreenDepthHierarchyAuthoring.BuildRender(
    compose, "hiz", scene.Depth, levels: 3);

var shader = new RenderShaderBuilder();
var hierarchy = ScreenDepthHierarchyAuthoring.BindRender(
    shader, "hiz", levels[2], level: 2);
// hierarchy を TraceRefined(..., steps:16, refinementSteps:4, hierarchy:hierarchy)へ渡す。
// Guide / Identity / AO / SSR / 空間filterも公開Resource / Passで宣言する。
```

`RenderBufferExtent.RenderLevel(level)`は各軸を`ceil(render / 2^level)`へ解決する。0は従来のRender、範囲は0〜11。固定extentの各軸1〜512は維持する。相対levelと固定extentの併用は拒否する。1920×1080の3階層は1920×1080、960×540、480×270となる。NPOTの最終行・列もceil縮約で残す。

Shaderの低水準入口は`ScreenDepthHierarchy.SeedView / ReduceView / SampleView`。現在ViewのTexelSizeから基準extentを取得する。固定extent版のShader Sourceは変えない。`BindRender`は資源の宣言levelを検査しNearest / Clampへ接続する。所有関係は後続の公開Plan構築境界で検査する。SSRの単調性による点単位cull、同texel bracket、miss保持の契約は従来通りであり、階層ray traversalにはしない。

`StorageBudget(bytes)`は一般数値Bufferの論理byte合計の明示上限。既定64MiB、許可範囲は1byte〜256MiB。Planが所有し、Export / 保存 / Target再構成へ保持する。Rendererは実際のextentで合計を計算し、宣言予算とDeviceの単一storage-buffer rangeをGPU割当前に検査する。この上限はImage、History、Shader、共有slot、stagingを含む総VRAM予算ではない。今回の相対Hi-Zを含む数値7本は176,256,000bytesを使う。

相対extentか非既定予算を使うPlanだけschema9にし、`renderLevel` / `storageBufferBudget`を保存する。旧Planのschema、canonical、identityは新機能未使用時に維持する。不正level、未知field、重複field、旧schemaへの新field偽装、過大予算は拒否する。

性能probeは実1920×1080のForward、AO16 samples、SSR16 march / 4 refinement、Hi-Z3階層、AO / SSRの3×3filter、typed合成、Tone / outputを実行する。Temporal History、Bloom / FXAA、Neuralは含めない。Cameraは16:9直交、2枚の不透明Quad。一般的なゲームや最悪負荷の代表とはしない。

別PID consumerのSwapchainへGPU画像を共有し、各Present完了とreleaseを確認する。2秒warmupの後6秒間を測定し、完了数を実経過時間で割る。CPUの外側時間にはShader実行待ち、共有copy、consumer Present、JSON / IPC、profileファイル書込み、1ms pollingを含む。GPU時間は成功したtimestampの連続bottom-of-pipe完了差分を合計する。GPU Pipeline時間へconsumer Presentや共有copyの時間を混ぜない。

計測中は画像readback、CPU画像転送、画像Captureを要求しない。終了後に1回の1080p画像と、効果のhit / AO遮蔽を確認するTensor診断を取得し、計測対象から除外する。短時間の実Present回数と、物理scanout、Consoleの64Hz再生、長時間安定60FPSは区別する。GPU / NT資源回収と失敗原本も進捗へ残す。

発見方法は`eng/shader.ps1 catalog --id pipeline.numeric-buffer`、`--id screen-space.effects`。Plan JSON / Inspectに各producer、extent、Shader出所があり、性能rawには同じPassIdが入る。再実行は`eng/verify-screen-performance.ps1`を使う。
