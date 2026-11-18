# GLSL 頂点・段 b

`codex/glsl-vertex` の `dc26669c` から開始。段 a1・a2 の上限、既定、基準画像を維持した。

- `CompileVertex` がローカル変位上限を受け取る。通常の Forward と Compute 生成メッシュを併用する Forward で、CPU メッシュの視錐台判定に上限を反映した。影のカスケードはカメラの分割範囲、距離 LOD は作者の指定中心を使う。
- `PipelineDevelopmentSession.TryApplyPrograms` で、実 GPU 描画後に Forward の頂点・fragment と影の頂点を一括交換した。非有限値候補の拒否後は revision、画像、影深度、保存データが一致した。
- [作例](../examples/GlslVertexWater/README.md)では 1080p の二位相で水面と影が動き、影の深度を CPU で変位させた格子と照合した。各位相の CoreCLR と NativeAOT の PNG はバイト一致。RTX 4070 Laptop GPU の 30.001819 秒・11,404 フレームで GPU 平均 1.314896 ms、p95 1.652288 ms。
- `vertexShader` は `threejs-map` の該当行を 1 件返す。実測はマップ 32,336 byte、描画 Catalog 32,732 byte。実行証拠と範囲確認は共通 root の `artifacts/engine-glsl-vertex/report.md` の「段 b」と `artifacts/engine-glsl-vertex/b/` に保存した。
