# 共通PreviousView／Motion v1

2026-10-11、`codex/webgpu`。Windows CoreCLR／Vulkanの公開Shader演算と実行経路を維持し、同じ未Cook Plan／SceneからWebGPUの前成功Cameraと通常MeshのMotionを制作する。profileは `render-authoring-webgpu-v1`。[公開C#例](../assets/showcase/render-authoring-motion/SceneRecipe.cs)、[操作](../assets/showcase/render-authoring-motion/README.md)、[検証の現在地](../plans/render-authoring-motion-progress.md)を参照する。

## 制作API

`RenderAuthoringSample.Motion()` を `ShaderGraphBuilder.Motion2D(name)` のresource名へ束縛する。`RenderMotionShader.Sample` は前成功frameへのUV／device Depth／Validを返し、`SurfaceIdentity` は現在の可視opaque ObjectIdをlow16／high16のfloatへ分割する。Identityは初回やcutでも有効で、前回対応のValidとは別に扱う。

`RenderPreviousViewShader.Project` は現在world点を前成功Cameraへ投影する。`IncidentDirectionAtUv` は前成功CameraのUVに対応するworld視線を取得する。UV／device Depthは既存Windows規約を維持し、明示numerical Computeでは `RenderViewShader.Reconstruct` と組み合わせる。全演算はpost-rasterのMotion contextを明示する。LOD0・Nearest／Clampに固定し、Geometry／Material fieldの描画前producerからの参照を拒否する。

Sceneには既存 `ForwardInstance.MotionIdentity` を明示する。ObjectIdが同じでも再生成した物体には新しいidentityを与える。共通チェックはnonempty・最大256文字、SourceEntityId、可逆affine World、可逆Cameraを確認する。Window側は `VulkanRenderAuthoring.Compile`／既存 `ForwardFrameInput` を使う。

## 前成功frameの所有

BrowserはGPU guard／queue完了と候補交換の成功後にCamera／pose metadataを採用する。各Motion draw開始時に小さなframe packetをコピーし、その同じsnapshotをCPU tableとRasterに使う。失敗したdraw／候補交換は前成功frameと受理済みColor／Depth／diagnostic buffersを保持する。通常Drawの画像CPU転送は0。

前回参照は初回、明示 `resetReason`、Run／Build／Asset／RenderEpoch変更、SimEpoch変更、tick巻き戻し、projection mode変更、appearance変更、resize／Scene・Plan交換で無効にする。同tickのCamera／pose変更は有効。次の成功frameは新しいbaselineになる。Camera jitterは既に適用されたViewProjectionと観測用pixel値を受け取り、二重適用しない。

物体対応にはObjectId／SourceEntityId／MotionIdentity、実Mesh bytesのhash、Vertex program hashが全て必要。world変換は `inverse(currentWorld) * previousWorld`。GPU生成Geometryは変形前後の頂点対応が未実装のため通常rigid Motionを常に無効にし、前Camera投影とは区別する。背景・depth>=1・視野外・Camera背面も無効。disocclusion判定やTemporal resolveをこのValidの意味に含めない。

Window側は従来の前成功frame・Temporal処理を維持する。今回Windowの失敗保持確認はCPU事前拒否であり、通常post ColorへのGPU NaNを新たなrollback契約として追加しない。

## 保存・Browser ABI

共通Scene schema1／2、Plan schema1／2／3と非Motionのcanonical bytesを維持する。Motion PlanをBrowserへ出す場合だけpacket4とし、`ToWebGpuPacketJson(plan, binding, resetReason)` で既存 `ForwardBinding` を完全検証する。bindingを省略する旧overloadはMotionを明示拒否する。

Browserへ渡すbindingはRunId／BuildHash／AssetHash／Tick／SimEpoch／RenderEpochだけ。simulation CanonicalState／StateSha256は送らない。Scene packet bodyのexact JSONとSHA256を検査し、instanceへSourceEntityId／MotionIdentity、frameへresetReason／jitterPixelsを追加する。Build／Asset hashはlowercase SHA256、epochは非zero uint、tickは非負int。

CLI `render publish` は静的Sceneの初期render identityを生成する。BuildHashはPlan、AssetHashはSceneのMesh／Material本文から求める。一般Gameplay hostが動的frameを出すときは、そのhost自身のBindingを公開C# overloadへ渡す。

Motion tableは44float header＋ObjectId昇順の各20float＋前Camera ray用17float。ObjectIdはfloat laneのuint bit patternとして保存し、NaNに見えるbitも有限値検査へ入れない。Browserは32instance上限の701float／2,804bytesをowner-privateで持つ。現在の `r32uint` identity、GPU copyした現在Depthと、既存wrapperの最終storage bindingへ束縛する。Rayを含むIR schema30をWGSL cookerへ通すが、Fold／outlined validation等の未対応guardは維持する。

## 対応範囲

初回の0 History確認の後、[Motion／View History併用](render-authoring-motion-history-v1.md)を追加した。共通scopeに従ってcut／epoch時のHistory初期化を成功時に採用し、MotionとHistoryの一律拒否を解除する。既存の非Motion HistoryとWindowsのHistory経路は維持する。下記の代表確認件数は初回0 Historyの凍結結果であり、新しい併用確認とは分ける。

通常opaque CPU Meshと既定identity Vertexを代表検証する。作者Materialの共通Vertexはhash対応を持つが今回のGPU組合せ確認へ含めない。変形Geometry Motion、Transparent Motion、Temporal resolve／disocclusion、Shadow／Cube／GBuffer、WorldGrid、NativeAOT GPU／SDK同梱、一般Gameplay WASM、他GPU／Target、全海・VFX、1080p長期性能は未認証。上限・StorageBudget・256MiB候補owner予算は増やさない。

代表確認はhost26（CPU21含む）／Windows32／Browser34成功、通常画像readback0と所有資源の全回収。最終原本・短期費用・失敗修正は[進捗](../plans/render-authoring-motion-progress.md)へ記録した。
