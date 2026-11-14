# 開発 session を既定にする接続：途中経過（2026-11-14）

基点 `origin/engine` `d9efed65`、隔離 worktree `artifacts/worktrees/engine-dev-session`、branch `codex/dev-session-default`。統合・push・公開なし。これは未完了の作業であり、接続段階の受入ではない。

`dev-game.ps1` の単発 start/update/status/stop、任意の保存監視、session 動作中の Build/check 案内、skeleton の直近 120 frame 間隔統計、SDK 入口の文書を実装。隔離 SDK の新しい skeleton で 3 回の C# 更新、固定 Tick 0 の基準画像、compile error の旧版保持を確認。初回の起動が出力ハンドルを保持した失敗と、NativeAOT の vswhere 不在による失敗は原本を保持し、修正後の別試行で確認した。

未完了：Shader 交換を session と skeleton へ接続すること、汎用 host adapter・B の接続と視点／時刻の撮影 hook、B と Shader の各 3 回の計測、tidal-cove 基準画像、これらを含む全体検証。既存 Shader 交換は単一 Color／Material 候補を対象とし、B の共有ソースが生成する Compute を含む複数 pass の一括交換は接続だけでは扱えない。拒否を削除していない。通常製品の開発撮影メソッド残存を発見し、開発構成へ限定。生成ゲームに同じ修正を適用した検証用コピーで CoreCLR／NativeAOT 製品と代表シンボルの非混入を確認したが、修正を含む最終 SDK の再 export は未実施。

詳細な条件・時間・エラー・証拠は共通 root の `artifacts/engine-dev-session/stage1/report.md`。公開済み SDK は変更していない。
