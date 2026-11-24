# 基本形状と `SceneDraw.Mesh`

公開 SDK の `new-game.ps1 -Template game-skeleton` で生成したゲームの `GameRules.Describe` から呼びます。

```csharp
draw.Cylinder("column", new Vector3(-2, 1, 0), radiusTop: .4f, radiusBottom: .6f, height: 2);
draw.Icosahedron("fixture", new Vector3(2, 1, 0), radius: .6f, detail: 2, castShadow: false);

var outline = new Vector2[] { new(-1,-1), new(1,-1), new(1,1), new(-1,1) };
var hole = new Vector2[] { new(-.4f,-.4f), new(.4f,-.4f), new(.4f,.4f), new(-.4f,.4f) };
var frame = PrimitiveFactory.Extrude("frame-mesh", outline, [hole], depth: .25f, bevelSize: .05f);
var material = new ForwardMaterial("frame-mat", new(.3f,.6f,.8f,1), 0, .5f,
    [255,255,255,255], new string('0', 64), "frame");
draw.Mesh("frame", frame, material, Matrix4x4.CreateTranslation(0, 1.1f, 0));
```

`draw.Mesh` は `ForwardMesh` も受け付けます。位置・向き・拡縮は行列で指定します。`castShadow: true` のメッシュを置くと方向光の影が有効になります。`draw.ShadowsEnabled` でフレーム全体の影を選べます。共有のメッシュと材質はそれぞれ一度登録し、`draw.Builder.AddInstance` で参照できます。直接描画の例は [Program.cs](Program.cs) にあります。

`Cylinder` と `Cone` は Y 軸、`Circle`、`Ring`、`Torus` は XY 平面が基準です。`Lathe` は (半径, Y) の点列を下から上へ渡します。`Tube` は折れ線または `[0,1]` を取る曲線を弧長でサンプリングします。滑らかな閉曲線は始点と終点を一致させます。`Extrude` は輪郭と穴を XY に並べ、+Z へ押し出します。UV は左上原点です。角度はラジアンです。`Capsule` の float オーバーロードの `height` は半球を除いた直線部分、従来の Fix64 オーバーロードの `height` は全高です。

形状あたり 65,536 頂点と 196,608 インデックスまで使えます。超過時の `PRIMITIVE_TESSELLATION` には形状と要求数が出ます。

撮影例を実行するには `Program.cs` を生成したゲームの同名ファイルにコピーし、同じ SDK の `build-game.ps1` を使います。製品に SDK のパスと新しい撮影ディレクトリを渡すと、1920×1080 で全景から近景までの4枚を保存します。画像の格子は作例内で生成します。
