# WaterSurfaceAuthoring の低解像度 pass

`WaterSurfaceOptions.SignalResolution`、`ColourResolution`、`ReflectionResolution` はそれぞれ `WaterPassResolution.Full`（既定）または `Half` を選ぶ。変更は構造変更なので、新しい候補を構築する。`WithOptions` に解像度変更を渡すと `WATER_RESOLUTION_REQUIRES_REBUILD` で拒否する。既定の Full は従来の pass と保存・cache を維持する。

例えば、共有 shading を使う reflection のみを Half にする場合、既存の scene、surface、background、foam、reflection 式の構築に次を組み込む。

```csharp
var options = new WaterSurfaceOptions {
    ReflectionResolution = WaterPassResolution.Half
};
var water = WaterSurfaceAuthoring.BuildAuthoredShared(
    composer, surface, background, "water", appearance, shadingFactory,
    shared => {
        var shader = shared.CreateReflectionShader("reflection");
        var uv = shader.Graph.Input<ShaderFloat2>("uv");
        var normal = shared.Sample(shader, uv).Normal;
        // 色と空などの入力を、この shader の graph から構築する。
        var rgba = BuildReflectionColour(shader, uv, normal);
        return shared.BuildReflection("reflection", surface.Color,
            shader, "reflectionMain", rgba);
    }, options: options);
```

`BuildReflectionColour` は作者が用意する式である。reflection Half では同じ `shared` の `CreateReflectionShader`／`BuildReflection` を使用する。任意の Full `RenderColor` を渡すだけでは Half 計算にならないため、factory 不在は `WATER_LOW_RESOLUTION_REFLECTION_FACTORY_REQUIRED`、未宣言の戻り値は `WATER_LOW_RESOLUTION_REFLECTION_DECLARATION_REQUIRED` として拒否する。shader 内の入力も compute で対応するものに限る。

colour Half の作者 `FoamRadiance`／`ScatteringRadiance`／`TransmissionRadiance`、fallback radiance／optical path、donor confidence は数値 Compute 上で評価する。既存 Color と同じ色の意味、有限性・各範囲の検査と、違反した候補を拒否して旧候補を保持する契約を維持する。作者式が Compute で未対応の入力を要求するときは、既存の具体的な Shader 診断で拒否する。

Half buffer は render extent の各辺を切り上げて 1/2 にし、普通の DeviceBudget と寿命の検査に含む。元の大きさへ戻す際は、同一 view の Full depth、surface identity、geometric normal を使って四点を重み付けする。同じ identity、相対 view-depth 差 2.5% 以下、法線内積 0.95 以上の tap だけを使い、境界をまたぐ補間を避ける。有効 tap が無い場所は signal を無効、reflection を黒、colour を元の画面／指定背景とする。薄い泡が Half signal の標本に入らない場合は復元できないため、目的の画面と動きで確認して signal を Full に保つ選択を行う。

構築済みプランの `InspectBuffers()` は `water-signal-half`、`water-colour-half`、reflection ID に `-half` を付けた buffer と `Extent.RelativeLevel == 1` を示す。Composition Inspect ではそれらの resource と `-reconstruct` pass、`InspectResourceBudget` では関連する資源量を確認できる。低解像度化による性能や細い泡の品質は場面ごとに実測する。

colour Half の再構成では各tapの有限性とαが [0,1] であることを検査する。有効なtapの凸結合は数学上 [0,1] にあるため、正規化の丸めでのみ外れた結果を範囲内に戻す。入力自体が不正な場合は非有限診断を維持し、隠さない。
