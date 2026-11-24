# 頂点色と名前付きの属性

`ForwardMesh.VertexColors` に頂点ごとの線形 RGBA を渡し、標準材質で `ForwardMaterial.VertexColors = true` を指定します。基本色の RGB に頂点色を掛けます。マスクと半透明は基本色の alpha、画像の alpha、頂点色の alpha を掛け合わせます。glTF の `COLOR_0` は既定の材質へ接続されます。

```csharp
var mesh = ForwardGeometry.Quad("painted", 0);
mesh = mesh with { VertexColors = new Vector4[] { new(1,0,0,1), new(0,1,0,1), new(0,0,1,1), Vector4.One } };
var material = new ForwardMaterial("paint", Vector4.One, 0, .6f, [255,255,255,255],
    new string('0', 64), "paint") { VertexColors = true };
draw.Mesh("panel", mesh, material, Matrix4x4.Identity);
```

`ForwardMesh.VertexAttributes` は `ForwardAttribute` の配列です。各要素に GLSL 名と、頂点数と同じ長さの float、Vector2、Vector3 または Vector4 のストリームを指定します。属性は最大4本です。材質の vertex GLSL で `attribute vec3 paint;` または `in vec3 paint;` と宣言します。typed graph からは `graph.VertexAttribute<ShaderFloat3>("paint")` を読みます。fragment に渡す場合は smooth varying を使います。

頂点 GLSL は `attribute vec4 color;` から RGBA を読みます。fragment は `GlslInputs.Material(graph, time, vertexColors: true)` の `vColor` を読みます。照明付き GLSL では同じ選択で `materialBaseColor` に頂点色を掛けます。

Windows Forward の名前付き材質として Cook します。シーン保存は新項目がある場合に schema 12 を使います。メッシュの個別 FMV1 更新を行う場面では、シーン全体の候補に置き換えます。WebGPU の公開時は対象のメッシュまたは材質を示す診断が出ます。

[Program.cs](Program.cs) は 1920×1080 の全景と移動を撮影します。`node generate.mjs <新規データフォルダ>` で入力 GLB を生成し、プログラムを `game-skeleton` の `Program.cs` に置いて同じ SDK の `build-game.ps1` でビルドします。製品には SDK、GLB フォルダ、新しい出力先の順にパスを渡します。
