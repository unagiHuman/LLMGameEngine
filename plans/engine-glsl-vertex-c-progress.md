# GLSL 頂点・段 c

段 a1・a2・b の受入済み作業を `e5a7599b` から引き継いだ。NativeAOT で段 a2 プローブがエンジンのシステム Vulkan ローダーを使うようにした。既存プリセットのソースマップもバイト一致するように、追加オーバーロードを既存プリセットより後に配置した。

- 公式 GPU 回帰は CoreCLR／NativeAOT の順に shader authoring 108／108 条件、rendering authoring 186／186 条件。描画 Catalog は 32732／32732 byte、上限 32,768 byte。
- GLSL プローブは CPU 99／99 条件、GPU 53／53 条件。varying の GPU プローブは各 256 成分で CPU と一致。既存のシェーダー生成物は 67／67 ファイルが基準とバイト一致。
- skeleton 2 枚、tidal の 16 frame 後の画像、coastal-water 22 枚は基準とバイト一致。B-2 は 6871 node、1441471／2097152 byte で Cook。B-4 のコピーは候補 SDK で再 Cook 後、視点 1・時刻 0 の画像が基準とバイト一致。
- 候補 SDK は `SDK_BINARY_FULL_VERIFICATION` 成功。候補 manifest の SHA-256 は `7d050f2aa1c040d04fa51dd11bd67700e70874e6e178ca5f7976a8ca4c098969`。

初回失敗ログ、統合・公開の記録と公開 SDK から生成した製品の画像照合は、共通 root の `artifacts/engine-glsl-vertex/report.md` の「段 c」と `artifacts/engine-glsl-vertex/c/` を参照。
