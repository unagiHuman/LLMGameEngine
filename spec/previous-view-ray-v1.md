# 前成功Viewのincident ray

`RenderPreviousViewShader.IncidentDirectionAtUv(graph, motion, uv)` は、前回GPU実行が完全成功したCameraの視線方向とValidを返す公開C# API。宣言済みの同owner Motion samplerを再利用し、Depthや物体の剛体Motionを採取しない。入力は明示Float2／Noneの正規化UV、出力方向はFloat3／WorldDirection。

Perspectiveは前inverse VPでdevice depth .5の点を逆投影し、前Eyeからの方向を正規化する。Orthographicは前View Forwardを返す。有限の画面外、cold、cut、世代不一致はDirection=0／Valid=false。NaN／InfinityのUVはcoldでも候補を拒否する。UVはclamp・texel丸めをしない。Temporalでは同じnearest HDR donorのHistoryUvを渡す。

使用したShaderのみIR30と`previous-view-ray-v1`を要求する。ComputeのColor／数値宣言に限定し、未対応StageとCapabilityを具体的に拒否する。使用しない旧ShaderのJSON／生成Sourceと44float header＋20float／objectのMotion ABIを保つ。使用Planだけ既存table末尾へ前inverse VP16float＋orthographic flag1floatを追加し、68bytesの最大確保を増やす。新sampler、画像資源、History、通常readbackは追加しない。

```csharp
var previousRay = RenderPreviousViewShader.IncidentDirectionAtUv(
    shader.Graph, appearance.MotionContext ?? throw new RenderContractException("MOTION_CONTEXT_REQUIRED"), appearance.HistoryUv);
// previousRay.Validと同じ旧guideを用いて、作者のappearance confidenceを構築する。
```

MotionContextは`TemporalSurfaceAppearanceContext`のnullable公開文脈。nullなら作者は必要条件不足として拒否する。Rayは前時刻のsurface位置、first-hit、reflection radianceを提供しない。一般CPU ShaderEvaluatorは前成功Cameraを持たないため拒否し、独立CPU診断は`RenderMotionTable.PreviousIncidentDirectionAtUv`を使う。

既存の`RenderMotionTable.Create(RenderMotionFrame,...,bool allowPrevious=true)`の5引数CLR署名と既定値を維持する。新しい6引数入口は`allowPrevious`と`includePreviousViewRay`を両方明示する。旧入口は追加tailなしへ委譲し、既存コードのtable bytesとバイナリ参照を保つ。

逆投影の有限overflowや小さいhomogeneous WもValid=falseへ戻す。既存GPU2ではGPU依存で順序づけた先行frameのscheduled Cameraを使い、hostのFence観測前でも先行GPU実行を待つ。今回の確認はGPU1を対象とし、GPU2の新ray経路の認証は別工程。

反射方向／roughnessによる時間応答は[appearance契約](temporal-reflection-appearance-v1.md)、使用結果は[進捗](../plans/ocean-near-field-progress.md)に記録する。
