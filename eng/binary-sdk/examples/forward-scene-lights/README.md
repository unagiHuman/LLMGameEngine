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

`ForwardSceneLighting` の第4引数は光の ID から `ForwardLightShadow` への辞書です。点光源は6層、spot と平行光は各1層を使い、合わせて4灯までをカメラの平行光と併用できます。`ReceiveShadow` の既定値は `true` です。GLSL 照明付き材質の製品を単独で Cook する場合は `UseLocalShadows` を有効にします。Windows Forward の経路です。

`CompileLitMaterial` に書くのは材質値です。`RenderAuthoringJob.TryApply` は候補の場面に追加光があれば対応する製品を Cook します。先に別途 Cook する経路では `RenderAuthoringComposer.UseSceneLighting` または `CookMaterial` の `sceneLighting` を有効にします。
点光源・spot の `shadow:` に `new ForwardLightShadow(Radius: 4) { Filter = ForwardLocalShadowFilter.Pcf }` を渡すと、5点の円盤サンプルで影を比較する。既定の `Legacy` は従来と同じ 3×3。`PcfSoft` は `Pcf` と同じ動作をする。

平行光の PCF は `ForwardLightShadow.Directional` で、影を落とす物と受ける面を含むワールド空間の球を指定します。spot の cookie は `Texture2DAsset` の RGB を照度に掛けます。描画対象のテクスチャはゲーム所有の `Texture2DAsset` として保持します。

```csharp
var towardSun = Vector3.Normalize(new Vector3(-4, 6, 2));
draw.DirectionalLight("sun", towardSun, Vector3.One,
    ForwardLightShadow.Directional(towardSun, Vector3.Zero, radius: 6, normalBias: .02f, filterRadius: 4),
    intensity: 2);

var window = new Texture2DAsset(2, 1, [255,219,170,255,0,0,0,255], filter: TextureFilter.Linear);
draw.SpotLight("window", new(2,5,2), new(-.3f,-1,-.4f), Vector3.One,
    cookie: window, intensity: 70, angle: .65f);
```

| Three.js r187 | Engine |
| --- | --- |
| `DirectionalLight.shadow.camera.left / right` | 光空間の X 方向を球の中心から `±radius` で覆う。 |
| `DirectionalLight.shadow.camera.bottom / top` | 光空間の Y 方向も `±radius` で覆い、Vulkan 用に Y を反転する。 |
| `DirectionalLight.shadow.camera.near / far` | 光カメラを光側へ `radius + 0.5` 移動し、手前を `0.5`、奥を `0.5 + 2 * radius` にする。深度は `[0,1]`。 |
| `shadow.mapSize` | `mapSize` は正方形の一辺。既定で X/Y の中心を固定ワールド座標の texel 格子に丸め、半 texel の余白を加える。 |

カメラの移動だけでは固定した影の球は動きません。球の中心を移動させる場合も、光空間の X/Y は texel 単位で動きます。`stabilize: false` で丸めを外せます。任意の長方形や clip 面は `DirectionalProjection` で指定できます。`Matrix4x4.CreateOrthographic` のレンズで `M22` を反転し、`view * lens` を渡してください。

影を落とすメッシュの CPU bounds がすべて clip 範囲外なら `FORWARD_DIRECTIONAL_SHADOW_EMPTY` 警告が出ます。`castShadow`、照明と投影の向き、中心と半径を確認してください。GPU 変形などで範囲を証明できない場合は警告を控えます。

骨組みの名前付き `CompileLitMaterial` と `CompileLitPhysicalMaterial` は、場面光と局所影の変種を自動で Cook します。全景、近景、葉の穴の影を撮れる [作例](../skeleton-scene-lights/README.md) があります。Forward の画面法線や粗さを読む Post と組み合わせる場合は、これらの読み取りを外してから使ってください。

## Rectangle lights

`GameRules.Describe` に追加します。幅と高さはワールド単位で、光る側は `Vector3.Cross(up, right)` です。

```csharp
draw.RectAreaLight("panel", new(0, 2, 1), Vector3.UnitX, Vector3.UnitY, 2, 1, new(1, .72f, .5f), 4);
draw.Plane("floor", 6, 4);
```

発光する板を画面に出すときは、別途メッシュと unlit 材質を配置します。標準材質と clearcoat が光を受けます。lit GLSL を単独で Cook するときは `sceneLighting: true` を指定します。

## 材質の霧と旧型照明

骨組みの `MaterialModule` で `ISkeletonMaterialPrograms` を実装し、作った定義の `Program` と `Uniforms` を登録します。この例は既定の2段トゥーンと指数二乗の霧を使用します。`fog: null` の材質は自身の霧を持ちません。

```csharp
var fog = new ForwardDepthFogSettings(new(.12f,.24f,.38f), ForwardDepthFogMode.ExponentialSquared, Density: .09f);
var clay = ForwardClassicMaterials.Toon("clay", new(.6f,.24f,.1f), fog: fog);
return [new SkeletonMaterialProgram("clay", clay.Program, InitialUniforms: clay.Uniforms)];
```

`ForwardMaterialFog.Standard` は名前付きの標準 PBR Surface に同じ霧を付けます。GLSL では `GlslMaterialFog.Functions` を連結し、`vMaterialViewDepth` を渡すと RGB の霧を自分で適用できます。`ForwardMaterialFog.BuildSurface` は照明済みの RGB に適用し、premultiplied の alpha は保持します。線や billboard の材質を作るときは `Material(..., fog)` や `SpriteMaterial(..., fog)` を選べます。
