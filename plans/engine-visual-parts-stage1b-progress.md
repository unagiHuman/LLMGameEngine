# 見た目の部品：区切り1b（2026-11-11）

対象は `codex/visual-parts`。SDK固定Shaderの欠落を修正し、私有SDKを使った公開APIの沿岸作例をWindows CoreCLRでCook・実GPU描画した。実装commitは `8e26d1e`。engineへの統合・push・SDK公開はしていない。

公開SDKに無かった `geometry-validate.comp.spv`、`resource-pack.comp.spv`、`finite-validation.comp.spv`、`hdr.frag.spv` と `neural.comp.spv` および後二者のreflectionをexportし、新しい固定Shader契約付きmanifestで存在・ハッシュを検証する。古いmanifestの読み方は維持し、`SPIRV_SIZE` の欠落診断にpathを追加。欠落・inventory除外・破損と旧SDKの検査を確認した。

沿岸の作例はFFT形状・時間更新、累積泡、同視点反射、同じFFTを用いたコースティクスを公開APIで組み立てる。32 frameの実行と近景・全景、終了時のlive／allocation 0を確認。コースティクスの見た目は弱い。黒い空、矩形に終わる水、濁った色、硬い岸が残り、画質は未受理。時間方向の正式受入、長時間安定、NativeAOT、全Target・60FPSは未確認。

時間付きFFTを遡上へ接続する公開宣言は、位置の `Float3/None` と要求される `Float3/WorldPosition` が一致せず `SHADER_NATIVE_SIGNATURE` で止まる。遡上と膜は未接続。Bloom除外WebGPU planはdry checkを通るが、SDK `surface-game` の制限で `GAME_COOK_PLAN_UNSUPPORTED` となりBrowser未実行。既定ForwardのFXAAはopt-in実装・同一経路off／on計測とも未完了。Bの置換比較は区切り2以降へ延期。

実行条件、負荷・lock状態、画像、失敗原本と私有SDKは共通rootの `artifacts/engine-visual-parts/stage1b/report.md` を参照する。
