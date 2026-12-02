# フレーム準備の再利用

2026-12-02。Windows Vulkan Forward GPU1 の前フレームのフェンス前に行う準備を計測し、同じ私有シーンの選別、ビュー検査、材質解決、raster 要求を再利用する。影では同じ提出行と GPU バッファを対応づけ、既に詰めた行を使う。TAA の主選別は投影が一致する場合に限り前倒しする設定を追加した。

設定と依存関係は [render-performance.md](../eng/binary-sdk/docs/render-performance.md#gpu1-frame-preparation)。計測、画像照合、候補 SDK の結果は共通ルートの artifacts/frame-prep/p1/report.md を参照。
