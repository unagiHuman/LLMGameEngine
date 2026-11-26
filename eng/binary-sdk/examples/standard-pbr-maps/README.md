# 標準 PBR 材質の画像マップ

公開済み SDK の `new-game.ps1 -Template game-skeleton` で作ったゲームに [Program.cs](Program.cs) と [StudioHdr.cs](../scene-environment/StudioHdr.cs) をコピーします。同じ SDK の `build-game.ps1` でビルドし、製品に SDK のパスと新しい出力ディレクトリを渡します。Windows Forward の実 GPU で球、切り抜き影、半透明を撮影します。

| 入力 | 指定 |
| --- | --- |
| 基本色 | `ForwardMaterial.BaseTexture` に sRGB。RGBA の A×基本色の A をマスクと半透明に使用 |
| 法線 | `ForwardPbrMaps.Normal` に線形の接線空間 RGB。`NormalScale` で XY の強さを指定 |
| 粗さ・金属度 | `MetallicRoughness` に線形画像。G が粗さ、B が金属度。それぞれ材質の係数と掛ける |
| AO | `Occlusion` に線形画像の R。`OcclusionStrength` で間接光を調節 |
| 発光 | `EmissionColorLinear × EmissionStrength`。`Emission` の sRGB 画像を線形にして掛ける |
| UV | 各 map の `TextureUvTransform` と基本色の `BaseTransform`。UV0 を拡大、原点回りに回転し、オフセットを足す |

Three.js の `roughnessMap` と `metalnessMap` が別画像なら、前者の G と後者の B を同じ線形画像に詰めます。`alphaMap` を使う場合は、その G を基本色画像の A に掛けてから画像を作ります。マスクは `AlphaCutoff`、半透明は `Blend = ForwardMaterialBlend.AlphaBlend` を使います。

`PbrMaps = new ForwardPbrMaps { Unlit = true }` を指定すると、基本色の係数・画像・頂点色だけで材質の色が決まります。通常どおり `AlphaCutoff` または `AlphaBlend` を指定できます。glTF の `KHR_materials_unlit` は skeleton の `draw.Gltf` と既定の Forward アダプターでこの経路を選びます。

鏡面反射の係数は `PbrMaps = new ForwardPbrMaps { DielectricSpecular = new() { Ior = 1.7f, Intensity = .8f, ColorLinear = new(.9f, 1, .95f) } }` で指定します。glTF の `KHR_materials_ior` と `KHR_materials_specular` の係数も同じ材質に読み込みます。

`PbrMaps = new ForwardPbrMaps { Clearcoat = new(.8f, .15f) }` は塗装のコートを重ねます。既存の `ForwardPbrMaps` に `with` で追加でき、`DielectricSpecular` を併用できます。

`ForwardMesh.Tangents` を渡す場合は XYZ と `cross(N, T) × W` の方向を使います。上左原点の UV で接線を省くと、法線マップの +Y は V が減る向きです。`RenderMeshTangents.GenerateMikkTSpace` は UV0 と形状から接線を作り、接線の不連続位置で頂点を分けます。この作例では、増加する V に沿う生成済みの従接線を、法線画像の規約に合わせて W の符号で反転します。glTF の TANGENT は読み込んだ値を使います。GLSL の描画も同じ規約で画像の法線をワールド空間へ変換し、`materialWorldNormal` に渡します。

## Three.js の UV を移す

UV と画像の原点を揃えます。Three.js の `flipY` を使っていた場合は、画像の上下または UV の V を対応させます。`TextureUvTransform` は軸別の拡大の後、正の角度でサンプル座標の +U を −V へ回し、オフセットを加えます。

通常の Three.js `Texture` の `rotation` が `r`、`center` が `p`、`offset` が `o` の場合、`d = uv - p`、`c = cos(r)`、`s = sin(r)` として次の座標をサンプルします。

```text
u = p.x + o.x + repeat.x * ( c * d.x + s * d.y)
v = p.y + o.y + repeat.y * (-s * d.x + c * d.y)
```

均一な `repeat` なら、同じ角度を `TextureUvTransform.Rotation` に渡し、上式に `uv = (0,0)` を代入した値を `Offset` に渡すと一致します。回転と非均一な `repeat` を併用する場合は、上式を GLSL でサンプルに適用するか、同じ UV を使うマップ向けに頂点 UV へ焼き込みます。glTF の `KHR_texture_transform` は拡大→回転→オフセットの順なので、標準マップへ各値を直接渡せます。

## 透過と厚さ

スケルトンの Windows HDR Forward シーンで材質の `PbrMaps` に次の値を設定する。glTF から作る場合は `GltfRenderBinding` の既定アダプターが同じ材質を作る。床や背景など、透過色に写す不透明面を同じ View に置く。

~~~csharp
var glass = opaqueMaterial with
{
    Roughness = .18f,
    PbrMaps = new ForwardPbrMaps
    {
        DielectricSpecular = new ForwardDielectricSpecular { Ior = 1.5f },
        Transmission = new ForwardTransmission(.95f, .22f)
        {
            AttenuationDistance = .8f,
            AttenuationColorLinear = new(.75f, .9f, 1f)
        }
    }
};
~~~

`find-api.ps1 -ThreeJs KHR_materials_volume` で型と関連作例を確認できる。

## 布の sheen

スケルトンの HDR Forward 材質で PbrMaps に ForwardSheen を追加できる。すでに使っている材質の色や画像と組み合わせられる。

~~~csharp
var fabric = opaqueMaterial with
{
    Roughness = .69f,
    PbrMaps = (opaqueMaterial.PbrMaps ?? new ForwardPbrMaps()) with
    {
        Sheen = new ForwardSheen(1f, new(.62f, .11f, .042f), .62f)
    }
};
~~~

find-api.ps1 -ThreeJs KHR_materials_sheen で C# と glTF の入口を確認できる。

## ヘアラインの異方性

スケルトンの `Describe` で、UV0 を持つ円柱などの材質を作るときに追加する。接線データを持つメッシュも使える。`Map` を指定する場合は Data 画像の RG で接線空間の方向、B で強さを設定する。

~~~csharp
var brushedMetal = opaqueMaterial with
{
    Metallic = 1,
    Roughness = .29f,
    PbrMaps = (opaqueMaterial.PbrMaps ?? new ForwardPbrMaps()) with
    {
        Anisotropy = new ForwardAnisotropy(.8f, MathF.PI / 2)
    }
};
~~~

`find-api.ps1 -ThreeJs KHR_materials_anisotropy` で公開 API と作例を確認できる。

## 薄膜干渉

スケルトンの `Describe` で球の材質に `Iridescence` を追加する。シャボン玉など透ける物は HDR Forward で `Transmission` と組み合わせる。厚さは nm 単位で、厚さマップが無い場合は最大値を使う。

~~~csharp
var bubble = opaqueMaterial with
{
    Metallic = 0,
    Roughness = .11f,
    PbrMaps = new ForwardPbrMaps
    {
        DielectricSpecular = new ForwardDielectricSpecular { Ior = 1.36f },
        Iridescence = new ForwardIridescence(1, 1.3f, 170, 460),
        Transmission = new ForwardTransmission(.97f)
    }
};
~~~

`find-api.ps1 -ThreeJs KHR_materials_iridescence` で設定を確認できる。

## クリアコートと鏡面反射の画像

スケルトンの `Describe` で車の塗装などに `ForwardClearcoat` と `ForwardDielectricSpecular` を設定する。同じ UV0 変換の契約を使い、法線画像はコートだけに作用する。

~~~csharp
var paint = opaqueMaterial with
{
    Roughness = .32f,
    PbrMaps = new ForwardPbrMaps
    {
        Clearcoat = new ForwardClearcoat(1, .36f)
        {
            AmountMap = new(coatDataTexture), RoughnessMap = new(coatDataTexture),
            NormalMap = new(coatNormalTexture), NormalScale = new(.2f)
        },
        DielectricSpecular = new ForwardDielectricSpecular
        {
            Intensity = .94f, IntensityMap = new(specularDataTexture), ColorMap = new(specularSrgbTexture)
        }
    }
};
~~~
