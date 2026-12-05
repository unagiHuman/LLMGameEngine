# 面と深度を選ぶ

`GameRules.cs` の先頭に `using Engine.Rendering;` と `using System.Numerics;` を追加します。`Describe(SceneDraw draw)` でメッシュの材質と描画順を宣言します。

```csharp
var material = new ForwardMaterial("leaf", new(.3f, .7f, .2f, 1), 0, .6f,
    [255, 255, 255, 255], new string('0', 64), "leaf.material")
{
    RasterState = new() { Side = ForwardSide.Double, DepthWrite = false }
};
draw.Mesh("leaf", ForwardGeometry.Quad("leaf-mesh", 0), material, Matrix4x4.Identity,
    castShadow: false, renderOrder: 3);
```

`ForwardSide.Front`、`Back`、`Double` が Three.js の `FrontSide`、`BackSide`、`DoubleSide` に対応します。省略時は従来の両面描画と法線を保つ `Legacy` です。`DepthCompare` に比較関数、`PolygonOffset` に傾き係数と単位を渡します。複数の印を重ねるには `DepthTest = false` を指定し、同じ描画キューの中で `renderOrder` を調整します。

半透明の Double は裏面、表面の順に描きます。一度で描くには `ForceSinglePass = true` を設定します。深度の書き込みを上書きするには `DepthWrite` を設定します。`DepthTest = false` の材質は深度を書きません。

`draw.InstancedMesh` には同じ材質と `renderOrder` を渡せます。`draw.Gltf` の `rasterState` を省略すると、モデルの `doubleSided` の値に従います。明示した値でモデルの各材質のラスタライズ設定を置き換えられます。

影は省略時に従来どおり両面を描くため、開いた片面が落とす影は Three.js と異なることがあります。Three.js の通常の深度影に合わせるには `ShadowSide = ForwardShadowSide.ThreeJs` を設定します。影の面を直接選ぶ場合は `Front`、`Back`、`Double` を指定します。

名前付き GLSL 材質は `GlslInputs.Material` から `gl_FrontFacing` を読み、面ごとに値を選べます。面・深度の明示設定は Windows Forward で使い、WebGPU のターゲット検査では診断を確認できます。

`CompileLitMaterial` の裏面の照明には、材質に指定した Back または Double の状態を `composer.Material(id, shader, rasterState)` にも渡します。低レベルの Cook を使う場合は `cooker.CookMaterial(fragment, rasterState)` で同じ製品を作れます。

## 両面の lit GLSL

骨組みの `MaterialModule.BuildMaterialPrograms` で、`CompileLitMaterial` と `BuildSurface` から作った `fragment` を名前付きで宣言します。

```csharp
new SkeletonMaterialProgram("leaf", fragment) { CookFacingNormals = true }
```

`GameRules.cs` の材質 ID を `leaf` に揃え、`RasterState = new() { Side = ForwardSide.Double, ShadowSide = ForwardShadowSide.ThreeJs }` を指定します。色パスでは裏面の照明用法線を反転します。影パスは既存の深度と切り抜き処理を使い、`ShadowSide` で影を落とす面を選びます。`ThreeJs` と `Double` の組み合わせは影も両面です。

## 静的メッシュを結合する

同じ `leaf` 材質を使う二つの板に配置を焼き込み、結合結果を一つの instance として登録します。

```csharp
var cards = ForwardGeometry.MergeMeshes("cards",
    [(ForwardGeometry.Quad("left", 0), Matrix4x4.CreateTranslation(-.6f, 0, 0)),
     (ForwardGeometry.Quad("right", 0), Matrix4x4.CreateTranslation(.6f, 0, 0))]);
scene.AddMesh(cards).AddInstance("cards", cards.Id, "leaf", Matrix4x4.Identity, 1, castShadow: true);
```

法線には逆転置を使います。鏡映した入力は三角形の巻き順と接線の符号を補正します。UV・頂点色・カスタム属性の値はそのまま引き継ぎます。接線と頂点色の有無、カスタム属性名と型を揃えてください。結合後は一つの物体 ID、材質、カリング範囲になります。個別に動かすメッシュや異なる材質は別に登録します。

Windows Forward で `RasterState = new() { Wireframe = true }` を選ぶと、色と影の三角形を 1 px の辺として描画する。
WebGPU の診断は `TARGET_WEBGPU_WIREFRAME_UNSUPPORTED`。Vulkan の `fillModeNonSolid` が無い場合は `FORWARD_WIREFRAME_DEVICE_UNSUPPORTED`。
