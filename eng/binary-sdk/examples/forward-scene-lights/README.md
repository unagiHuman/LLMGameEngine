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

点光源・spot の影は、骨組みの `Describe` から光ごとに指定します。

```csharp
draw.PointLight("point", new(-2, 4, 2), new(1, .76f, .49f), intensity: 40,
    shadow: new ForwardLightShadow(MapSize: 512, Bias: -.0004f, NormalBias: .03f, Radius: 1.5f, Near: .25f, Far: 20));
draw.SpotLight("spot", new(2, 5, 2), new(-.3f, -1, -.4f), new(.42f, .7f, 1),
    intensity: 70, penumbra: .4f, shadow: new ForwardLightShadow(MapSize: 1024, Far: 20));
draw.Box("column", new(.1f, 1, .1f), new(.6f, 2, .6f), castShadow: true);
draw.Plane("floor", 10, 8);
draw.Plane("panel", 3, 2, new(2, .01f, 1), receiveShadow: false);
```

`ForwardSceneLighting` の第4引数は光の ID から `ForwardLightShadow` への辞書です。点光源は6層、spot は1層を使い、合わせて4灯までをカメラの平行光と併用できます。`ReceiveShadow` の既定値は `true` です。GLSL 照明付き材質の製品を単独で Cook する場合は `UseLocalShadows` を有効にします。Windows Forward の経路です。

`CompileLitMaterial` に書くのは材質値です。`RenderAuthoringJob.TryApply` は候補の場面に追加光があれば対応する製品を Cook します。先に別途 Cook する経路では `RenderAuthoringComposer.UseSceneLighting` または `CookMaterial` の `sceneLighting` を有効にします。
点光源・spot の `shadow:` に `new ForwardLightShadow(Radius: 4) { Filter = ForwardLocalShadowFilter.Pcf }` を渡すと、5点の円盤サンプルで影を比較する。既定の `Legacy` は従来と同じ 3×3。`PcfSoft` は `Pcf` と同じ動作をする。
