# 主ビューの受影と深度先行描画 F2

Windows Vulkan Forward の名前付き lit GLSL 材質で、選んだカスケードを読み、移行帯で隣の段を読む Cook 方式を追加した。新規の骨組みは `SelectedCascade` を選ぶ。既存のパッケージを照合する際は記録された版のソースを再構築する。材質の `ShadowPcfRadius = 0` で片段の読みを一回にする。

`WithDepthPrepass()` は、不透明の深度描画の後に色を深度一致で描く。切り抜きは専用 Cook の出力で色と同じ被覆率を計算する。条件、GPU の計測、撮影、互換性、候補 SDK は作業報告に記録する。 [作業報告](../../../main-view-cost/f2/report.md) [公開 API](../eng/binary-sdk/docs/render-performance.md)
