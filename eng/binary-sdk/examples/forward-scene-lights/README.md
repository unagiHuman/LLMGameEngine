# Forward の点光源、スポットと半球光

`game-skeleton` の `GameRules.cs` に `using System.Numerics;` を追加し、`Describe` に置きます。色は線形 RGB です。点光源とスポットの強さはカンデラ相当で、距離0は距離上限なし。スポットの向きは光が進む方向、角度はラジアンで円錐の半角です。

```csharp
draw.PointLight("fire", new(-2, 1.5f, 1), new(1, .26f, .08f), intensity: 12, distance: 8);
draw.SpotLight("lamp", new(2, 4, 1), new(-.2f, -1, -.25f), Vector3.One,
    intensity: 24, angle: .58f, penumbra: .5f);
draw.HemisphereLight(new(.12f, .35f, .8f), new(.48f, .25f, .12f), intensity: .5f);
```

`draw.DirectionalLight` を複数追加できます。平行光の向きは表面から光に向かう方向です。`ForwardCamera` の既存光と G1 の環境光も使えます。

低レベルの Scene API は `RenderSceneFrame.WithLighting(new ForwardSceneLighting(directLights, hemisphere, falloff))` です。`directLights` は所有済みの `RenderLighting`、`falloff` のキーはその光の ID です。上書きがなければ既存の距離と円錐角を使い、減衰指数は2です。既定は全16灯まで、`RenderBudgetPolicy` で増やせます。

`CompileLitMaterial` に書くのは材質値です。`RenderAuthoringJob.TryApply` は候補の場面に追加光があれば対応する製品を Cook します。先に別途 Cook する経路では `RenderAuthoringComposer.UseSceneLighting` または `CookMaterial` の `sceneLighting` を有効にします。
