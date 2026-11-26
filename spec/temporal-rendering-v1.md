# 公開Motion・数値History・TAA — v1限定契約

2026-10-04。標準C#制作ロードマップS3 / S5の時間方向基盤。Windows Vulkan・単一View・不透明なrigid geometryを対象とする。現フレームから前の完了描画フレームへの対応、pixel jitter、DepthのHistory、公開式によるtemporal resolveを追加する。実施結果は[進捗](../plans/temporal-rendering-progress.md)に記録する。

## 公開Motionと座標

`RenderForwardOutputs.Motion` / `ColorPipelineBuilder.SceneMotion`は公開の所有資源handle。`RenderShaderBuilder.Motion(name, handle)`、低水準の`ColorSampleBinding.Motion`、`ShaderGraphBuilder.Motion2D / SampleMotion`からColor / 数値Computeへ接続する。

`RenderMotionShader.Sample(graph, resource, uv)`は次を返す。

|出力|意味|
|---|---|
|PreviousUv|現在の可視Surface点が前のCameraで投影されたnormalized UV|
|PreviousDeviceDepth|その点を前のVPで投影したVulkan device Depth。前frameで実際に見えていたDepthではない|
|Valid|対応する前Camera / rigid object identity / geometryがあり、前投影が有効か。disocclusion判定は別|
|Delta|`PreviousUv - currentTexelUv`。pixel単位が必要なら作者がextentを掛ける|

raw `SampleMotion`はFloat4 / Noneの`(PreviousUv.xy, PreviousDeviceDepth, Valid ? 1 : 0)`。Nearest / Clamp / LOD0で現在Depth / R32_UINT ObjectIdの同じtexelを読む。背景・前投影の画面外 / 背面・未対応の前objectは安全な0 / falseを返す。非有限なUVや不正LODは候補を拒否する。

GPUで現在Depthをcurrent inverse VPからWorldへ復元し、`inverse(current World) * previous World`を経てprevious VPへ投影する。ObjectIdは整数のまま検索し、floatの数値精度へ丸めない。最大4096 instance、所有tableのID順binary lookup。表はCPUからpose / Cameraのmetadataだけをuploadし、通常表示で画像readbackを要求しない。Shader内の公開Samplingへlowerし、別のSample専用Passを追加しない。GraphにはObjectId / Depthのsampled readとtableのhost-write→compute-readを載せる。

対象は固定geometryのrigid transform。現在Worldはaffineを要求する。Meshの実byte、SourceEntityId、ObjectId、MotionIdentity、Vertex製品が対応しない場合は前poseを借りない。`RenderSceneBuilder`はowner / 登録generationからMotionIdentityを供給する。直接ForwardFrameInputを使う作者は、同じ登録では安定し、削除・再登録では変わるidentityを指定する。一般skin / deformerや透明面のMotionをこの方式の達成に含めない。

MotionはIR schema10 / Plan schema8。旧coord schema9 / Plan7、24 / 44floatのView ABI、32byte vertex / 160byte instance / Frame208byteのraster ABIは保持する。現在Depth extentの`RenderViewShader.TexelSize(graph)`も公開し、作者のneighbor Samplingに使う。

## Jitterと完了frameの所有

`CameraJitter.Halton8(renderFrameIndex)`は固定8frameのpixel offset。`ApplyPixels(unjitteredCamera, offset, width, height)`はrow-vectorのVPへnormalized image offsetを掛ける。毎frame、元の非jitter Cameraから作る。Simulation Tickや物理Stateを変更しない。pixel offsetは有限で各成分絶対値1以内、extentは1〜4096。非zero jitter済みCameraへの二重適用は拒否する。

前Camera / poseと色・数値Historyは、同じrender submissionの完了Fence後にcommitする。Direct Draw / Captureは同Tickでも一描画frameを進める。Tensor取得、History取得、保持Previewからのfull診断copyは進めない。

初回、新Renderer / Resize / 候補交換 / 所有restoreはcold。Run / Build / Asset / RenderEpoch / SimEpoch変更、Tick後退、投影mode変更は不連続としてcoldにする。明示Camera cut等は`ForwardFrameInput.TemporalResetReason`、または`ResetTemporalHistory(reason)`で指定する。Camera / poseを検査してから受入済みのHistoryをResetする。非有限候補の失敗は旧Renderer / Revision / warm stateを保持する。Device failureは既存restart-required契約に従う。

`InspectRenderMotion()`は完了frame数 / 世代 / reset reason / 対応object数 / Camera / jitterを所有コピーで返す。これらは描画の派生cacheであり、Simulation Snapshotや永続checkpointではない。

## 数値History

`Resources.NumericHistory(id, initial)`はFloat4 / Noneの二重GPU bufferを宣言する。`StoreHistory(history, RenderStorageBuffer)`は書込み済みのRender extent Bufferだけを受け入れ、TransferRead usage・所有・単一Storeを検査する。初期値、宣言、現在Uniformと所有製品はPlan8 / DPV3へ保存し、GPU pixelsは保存しない。

`RenderShaderBuilder.NumericHistory`は通常のstorageBufferとして明示Samplingする。色Historyの入口と型を分け、旧`History(id, ShaderSemantic.None)`の拒否を維持する。最大4 History、既存のPass / Resource / 製品1MiB・DPV3保存512KiB / 展開8MiBの予算を緩めない。

## 作者が構成するTAA

`TemporalAntiAliasing.DepthRecord(graph, depth)`は`float4(depth, 0, 0, surfaceValid)`を返す。背景1のvalidは0。作者が数値Computeへ出し、NumericHistoryへStoreする。

`TemporalAntiAliasing.Resolve(graph, currentColor, currentSource, previousColor, previousDepth, motion, historyWeight, depthThreshold)`はColor、HistoryAccepted、HistoryUvを返す。入力色はlinear HDR。HistoryWeightは有限0〜.95、DepthThresholdは有限0〜1の開区間で**device Depth単位**。Perspectiveのworld距離ではない。無効なParameter領域は評価時の候補拒否へつなぐ。

前UVを同extentのtexel中心へ揃え、前色と前Depthを同じdonorから読む。Motion.Valid、前Depthのvalid、predicted PreviousDeviceDepthとの差でHistoryを検査する。現在の中心と8neighborのRGB min / maxへ前色をClampし、作者のweightで混合する。現在alphaは保持する。History Store / jitter / 合成順は作者が公開Pass / Resourceから宣言する。

これは限定的なTAAのresolveである。coplanarな異なるSurfaceの完全識別、4donorを検査するbilinear History、velocity / reactive mask、variance clipping、exposure補償、透明 / sky、Temporal upscaling / TSR、AO / SSR専用denoiseは後続。Camera cutや大きな照明変更のReset方針を作者が選ぶ。一般的なghosting除去や画質・速度向上を、実行の正しさの確認だけで宣言しない。

## 標準C#制作例

```csharp
var scene = composer.Forward("scene", "world", "view");
var depthHistory = composer.Resources.NumericHistory("depth", new(1, 0, 0, 0));
var colorHistory = composer.Resources.History("color");
var depthBuffer = composer.Resources.StorageBuffer("depth", RenderBufferExtent.Render);
var depth = new RenderShaderBuilder(RenderShaderKind.Compute);
var uv = depth.Graph.Input<ShaderFloat2>("uv");
composer.Compute("depth", depthBuffer, depth.Build("depthRecord",
    TemporalAntiAliasing.DepthRecord(depth.Graph,
        depth.Graph.SampleDepth(depth.Depth("currentDepth", scene.Depth), uv))));

var shader = new RenderShaderBuilder();
var current = shader.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
var resolved = TemporalAntiAliasing.Resolve(shader.Graph, current,
    shader.Color("source", scene.Color, TextureFilter.Nearest),
    shader.History("previousColor", colorHistory, TextureFilter.Nearest),
    shader.NumericHistory("previousDepth", depthHistory),
    shader.Motion("motion", scene.Motion),
    shader.Uniform("historyWeight", .8f).Expression,
    shader.Uniform("depthThreshold", .001f).Expression);
var output = composer.Color("taa", scene.Color, shader.Build("resolve", resolved.Color));
composer.Resources.StoreHistory(colorHistory, output);
composer.Resources.StoreHistory(depthHistory, depthBuffer);
return output;
```

Scene Cameraは元Cameraから`CameraJitter.ApplyPixels`で更新する。通常の`RenderAuthoringJob.TryApply`、現在値の保存、Capture / Tensor Inspectを使える。低水準作者も同じShader / Binding / History契約を使う。

API探索は`eng/shader.ps1 catalog --id pipeline.history`。IR / Shader製品 / Passの出所と実Tensorは既存のCapture / Inspectへ接続し、前frame metadataは`InspectRenderMotion()`で所有copyとして取得する。

確認入口は`eng/verify-temporal.ps1 -OutputDirectory <new> -Gpu`。今回のConsole / SDK / 1080p共有Present、安定60FPS、他Target、広範囲の動画画質 / LLM制作効果は別の工程である。
## Forward TAA の選択

`RenderTargetProfile.WindowsForwardTaa` には `RenderAuthoringComposer.TemporalAntialiasing` の resolve 1 件を接続する。骨組みは `SkeletonPostSettings.TemporalAntialiasing` を指定すると同じパスを追加する。HDR の tone 前に Halton 8 jitter と剛体・カメラ再投影を使い、前フレームの深度と画面内条件で履歴を拒否する。採用する色は現在の 3×3 の RGB 範囲に収める。深度と色の履歴は既存形式で保存する。

Forward の透過は背後の不透明面の動きで評価される。変形の motion に opt-in していない物では、剛体の対応しか得られない場合がある。FXAA・MSAA との併用や追加ビューは診断で拒否する。WebGPU は `TARGET_WEBGPU_TAA_UNSUPPORTED`。
