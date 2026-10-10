# 既知World位置の投影とlinear ViewDepth v1

2026-10-09。`RenderViewShader.ProjectWithDepth`はゲーム側の公開C#から、同じWorld位置のUV、Vulkan device depth、符号付きlinear ViewDepth、投影のValidをまとめて取得する。反射rayで既に分かっているWorld位置を、投影後にinverse VPで再復元する費用を減らす入口である。一般SSR品質や60FPSの完成を意味しない。

## 公開C#の入口

```csharp
var graph = new ShaderGraphBuilder();
var point = graph.Constant(new System.Numerics.Vector3(0, 0, -5), ShaderSemantic.WorldPosition);
ShaderViewDepthProjection projected = RenderViewShader.ProjectWithDepth(graph, point);
// projected.Uv: Float2 / None
// projected.DeviceDepth: Float / None（Vulkan 0〜1）
// projected.ViewDepth: Float / None（World座標と同じ単位）
// projected.Valid: Bool / None
var distance = graph.Select(projected.Valid, projected.ViewDepth, graph.Constant(0f));
var program = graph.Build("projectedDistance", graph.Compose(graph.Broadcast(distance), graph.Constant(1f)));
```

`ShaderViewProjection`と既存`Project`の署名・挙動は維持する。CPU診断には`RenderViewInputs.ProjectWithDepth(worldPosition)`と`RenderViewDepthProjection`を使う。Cameraの値は従来のruntime-owned current Viewであり、IRやCook製品へ固定値として保存しない。

## 座標と無効値の契約

投影のUV、DeviceDepth、Validは従来`Project`と同じ条件と計算で求める。World位置とCamera forwardから、`ViewDepth = dot(worldPosition - Eye, -normalize(ViewDirection))`を求める。Camera距離やdevice depthではない。perspectiveとorthographicに同じ定義を使う。

有限だが画面外・depth範囲外・Camera後方・homogeneous pole・有限性を失う投影はValid=false、UVと両depthは0になる。非有限World入力はCPUの契約エラー／GPUのsticky無効検査に接続し、後段のSelectで隠して成功扱いしない。rayの有効範囲外でlinear距離だけが必要な用途へこのAPIを使うと0になるため、Validを確認する。

`Project`→`Reconstruct`の往復と、既知World位置からのforward dotはfloat演算の順序が異なる。厳密なbit一致は要求せず、SSRの交差／slab境界で結果が変わり得る。新入口を制作側で明示選択し、旧方式を比較に残す。

海面の同View traceは`WaterSceneReflectionOptions.ReuseProjectedViewDepth = true`で選択できる。既定falseは従来のinverse復元を維持する。ray位置のdepthだけを交換し、反射先のtexel中心World復元・Valid・self exclusion・depth crossing・厚み・refinementの方式は維持する。16 march／4 refinementなら22回のray逆復元を省く。変更後のShaderを通常の候補Cook・検査・反映へ接続する。

## IR・Capability・実行

- 新しい`ViewProjectedViewDepth`操作を含むProgramだけIR25にする。操作を使わないIR1〜24のcanonical JSONと生成Shaderの変更を要求しない。
- IR25はCompute専用で、通常Colorとnumerical Computeの既存current-view ABIを使う。Vertex／FragmentやSurface出力への接続は具体的な診断で拒否する。
- Manifestへ`projected-view-depth-v1`を宣言する。既定Targetは追加し、明示Target Profileに不足する場合は`SHADER_CAPABILITY_REQUIRED`で拒否する。
- 同じ引数Nodeの投影出力は1回の`_engineViewProjectWithDepth`呼出しへまとめる。Whenの各実行scopeの所有を維持し、inactive bodyから値を漏らさない。
- When、finite literal proof、outlined Compute validation、ComputePair、条件付きsamplingなどの既存宣言をIR25でも検査・保存できる。新しいBindingやGPU Resource、Uniform成分、Pass、Historyを追加しない。
- Inspectの操作名・型・引数・元C# source mapから投影の出所を確認できる。未使用のAPIはPackage／source／capabilityへ追加しない。

実Build、CPU/GPU照合、旧API不変、一般Sceneの画像差分と性能結果は進捗資料の実測条件を参照し、この仕様だけで認証済みとしない。
