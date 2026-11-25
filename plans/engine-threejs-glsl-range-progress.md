# Three.js G5 の GLSL 対応範囲

## 区切り 1

GLSL の6入口に、32ビットの `int`・`uint`、整数ベクトル、ビット演算、数値型変換、ビット再解釈を追加した。型付き数値ノードを使うプログラムはシェーダー IR schema 53 に保存する。既存の数値ノードと保存形式を維持する。Stage ごとの入口、追加組み込み、WebGPU の診断は公開契約に記載した。 [GLSL の公開契約](../spec/shader-glsl-subset-v1.md)

局所 `const`、書き換え可能な大域変数、通常関数の `out`・`inout`、式中の `++`・`--`、条件付きプリプロセッサと関数形式マクロに対応した。マクロ展開は128段まで。Windows Vulkan の整数ハッシュは Three.js r187 と CPU 参照の921,600画素に一致した。検査結果、コーパス、比較画像、統合と SDK 公開の記録は共通ルートの専用報告を参照。 [G5 報告](../artifacts/threejs-glsl-range/report.md)
