# 作者 Shader の配布対応

2026-11-15。開発 session の Material／post module を製品へ持ち込む入口を追加し、Windows の代表経路を確認した。統合・公開結果と失敗原本、各実行時間・CPU・GPU lock は共通 root の `artifacts/engine-author-shader-release/report.md` を参照する。

- 開発 session と製品は `AuthorShaderComposition` で同じ Forward／Color の構成と初回 finite 検査を使う。開発は Iteration、Build／release は CoreCLR 専用工具で Standard Cook。cache は `.cache/shader/author-standard/`。製品には package と source／SDK hash・package key の目録を含め、固定 Shader への暗黙の代替は行わない。両 module がない旧 host は再生成を案内して拒否する。
- `as-default` の NativeAOT／完全検証／ZIP、既定画像 hash `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`、旧 SDK 既定の 56 file 名（game 名正規化）一致を確認。`as-sample` は両 module の実変更を同一 PID で適用し、NativeAOT／完全検証／ZIP と完全検証受領書の再利用を確認。
- `as-hr` の aerial／shore／close と作例は、開発・製品の各 1920×1080 画像で差画素0、最大 channel 差0、PSNR 無限大。判定閾値は設けず、PNG を報告へ保存。製品の視点指定は `--capture-view <view> <image> <shaders> <new-output>`、tick 0。画像の自然さ・動き・画質は未受理。
- 不正 module の名前・code・行、片方欠落、旧 host の再生成案内、Iteration 製品と ZIP の拒否、1 byte 改変製品の起動・完全検証失敗を確認。CoreCLR／NativeAOT の作者 package 20 file を製品識別に含め、開発部品の file・依存と NativeAOT 実行 file の該当文字列は検出されなかった。skeleton／配布入口／診断索引 verifier も成功。
- 作者 package の GPU2 は明示拒否し、既定の GPU1 を使用する。WebGPU、広範な旧機能回帰、長時間安定・画質は未検証。固定 .NET 10.0.12 の手動 NuGet audit は高重大度 `NU1903` を検出した。標準 SDK Build は従来どおり audit 無効であり、audit 成功を意味しない。依存更新と影響範囲は別工程。
