# GLSL ノイズ集と材質の明示微分（B2／A4）

## 実装

- A4 は Windows Vulkan の opaque／半透明材質で明示微分と勾配サンプリングを受ける。暗黙 mip の計算と既存の保存経路を維持し、新しい演算は shader IR 51 で保存する。
- B2 は `#include "llmge/noise-v1.glsl"` にノイズ、Worley、domain warp、反復を崩すサンプルと AA 補助を提供する。資源なしの本体を Graph で共有する。
- [仕様](../spec/shader-glsl-subset-v1.md)／[SDK 関数表](../eng/binary-sdk/docs/glsl-noise-library.md)／[ゲーム側の作例](../eng/binary-sdk/examples/glsl-noise-library/README.md)

## 検証・公開

GPU、互換性、B-9 の複製、および統合・公開の実測結果は、共通 root の `artifacts/glsl-noise-library/report.md` を参照。作業範囲と継続条件は [作業指示](engine-glsl-noise-library-workorder.md) に記録する。
