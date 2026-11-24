# G4 基本形状・頂点とインスタンスの属性

[作業指示](engine-threejs-vertex-instance-workorder.md)に沿って、`0e9ffc35` から実装する。

## 区切り1 基本形状

`PrimitiveFactory` に Cylinder、Cone、Torus、Circle、Ring、Lathe、Extrude、Tube、Icosahedron、Octahedron、Dodecahedron、Tetrahedron を追加した。Three.js r187 と同じ直線部分の高さを取る float 版 Capsule を追加した。描画用の UV は左上原点。Extrude は XY の輪郭と穴を正の Z へ押し出す。Tube は折れ線またはパラメトリック曲線を取る。

ゲーム骨組みの `SceneDraw.Mesh` に形状またはメッシュと材質、ワールド行列、影の指定を渡せる。主な形状の短い入口と、SDK の `primitive-surfaces` 作例を追加した。対応表と実画面の確認は[報告](../artifacts/threejs-vertex-instance/report.md)に記録する。
