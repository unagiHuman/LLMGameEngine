# GLSL ノイズ集と textureNoTile の GPU 性能

Vulkan 向け Cook では、Slang が共有した SDK ノイズ関数の SPIR-V から DontInline を解除する。対象は IR で SDK ノイズ関数と識別できる関数で、ほかの関数の制御フラグを維持する。ノイズ集を使う Cook の依存キーを更新し、旧パッケージは引き続き読み込める。

B-9 の砂で textureNoTile を 3 回使う場合、forward-pass の中央値が 33.34／33.70 ms から 10.52／10.52 ms に短縮した。隣接する未変更版との差は 4.34／4.35 ms。視点 1・9 の画像は前後で全バイト一致した。B2 のノイズ画像 16 枚のうち 14 枚は全バイト一致し、残り 2 枚の最大差は 8 bit の 1 段。

関数別の軽負荷計測は [SDK の関数表](../eng/binary-sdk/docs/glsl-noise-library.md) に掲載する。Cook 時間、互換性、既知の失敗、統合と SDK 公開の記録は共通 root の artifacts/glsl-notile-perf/report.md を参照。
