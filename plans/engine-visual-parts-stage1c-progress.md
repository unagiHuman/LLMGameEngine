# 見た目の部品：区切り1c

2026-11-11：第2回統合 R2。`c73d257` までを GPU2・Build 変更と統合し、FXAA の後に明示 overlay を適用する。代表確認と engine 反映・公開 SDK の証拠は共通 root の `artifacts/engine-round2-integration/R2/report.md`。弱いコースティクス、WebGPU 沿岸作例、画質と時間品質は継続。

作者が座標の意味を明示するAPIと、既存の公開水部品を組み合わせる沿岸形状の便利APIを追加した。公開SDKだけを参照する作例はFFT、遡上、膜、泡、屈折・吸収、空と環境反射、地形を受光面としたコースティクスを接続する。水座標の宣言は変換ではなく、位置・高さ・微分が既にWorld空間にあることが前提。

既定Forwardには固定Shaderを用いるFXAAの明示opt-inを追加した。色の受渡し、同期、表示・readback、UI順序、資源回収と診断を接続し、既定off画像を維持した。SDK出力は固定Shader契約v2として新Shaderを含み、旧契約も受け入れる。

代表GPU実行と1920×1080のB視点2枚・短い移動を記録したが、水際・遠景に目立つ欠陥があり画質は未受理。コースティクスも極めて弱い。WebGPU Cook入口は未対応、他Targetや長期性能は未検証。画像・条件・失敗と詳細は共通rootの `artifacts/engine-visual-parts/stage1c/report.md` を参照。engineへの統合・push・SDK公開は行わない。
