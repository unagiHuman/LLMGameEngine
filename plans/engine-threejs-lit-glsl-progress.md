# 照明付き GLSL 材質と切り抜き影 G2

2026-11-24。Windows HDR Forward の名前付き不透明材質向けに `ShaderGlslCompiler.CompileLitMaterial` を追加した。材質値を標準 Forward の方向光、PCF 影、Ambient、HDR 場面環境光に渡す。既存の `CompileMaterial` は発光出力。どちらの入口も `main` 内の `discard` を色と影で評価し、GLSL 頂点からの smooth varying を使える。

SDK の [作例と対応表](../eng/binary-sdk/examples/glsl-lit-material/README.md) に材質の型、既定値、線形色とワールド座標の法線、Three.js の対応名を記載した。影の条件は両投影で評価できる入力を要求する。半透明、Deferred、WebGPU は対象外。

画像、バイト比較、検証、統合、公開 SDK の実行結果は [作業報告](../artifacts/threejs-lit-glsl/report.md) に記録する。
