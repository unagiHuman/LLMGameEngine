# G4 基本形状・頂点とインスタンスの属性

[作業指示](engine-threejs-vertex-instance-workorder.md)に沿って、`0e9ffc35` から実装する。

## 区切り1 基本形状

`PrimitiveFactory` に Cylinder、Cone、Torus、Circle、Ring、Lathe、Extrude、Tube、Icosahedron、Octahedron、Dodecahedron、Tetrahedron を追加した。Three.js r187 と同じ直線部分の高さを取る float 版 Capsule を追加した。描画用の UV は左上原点。Extrude は XY の輪郭と穴を正の Z へ押し出す。Tube は折れ線またはパラメトリック曲線を取る。

ゲーム骨組みの `SceneDraw.Mesh` に形状またはメッシュと材質、ワールド行列、影の指定を渡せる。主な形状の短い入口と、SDK の `primitive-surfaces` 作例を追加した。対応表と実画面の確認は[報告](../artifacts/threejs-vertex-instance/report.md)に記録する。

## 区切り2 頂点色と名前付きの属性

`ForwardMesh.VertexColors` は線形 RGBA、`VertexAttributes` は float から vec4 のストリームを4本まで取る。標準材質の `ForwardMaterial.VertexColors`、頂点 GLSL の `attribute`／`in`、typed graph の `VertexAttribute<T>` に接続する。頂点番号と draw 内の基点から追加バッファを参照する。基点は既存160バイト instanceのパディング12バイトに入り、専用の頂点入力 location 14から読む。未使用の既定経路は従来の入力配置を使う。

静的・骨格付き glTF の `COLOR_0` を既定の材質に渡す。白一色は旧経路と同じ画像になる。Scene は機能を使う場合に schema 12 を選び、FMV1 と WebGPU は診断を返す。骨組みの `castShadow` をフレームの方向光シャドウパスに接続した。
