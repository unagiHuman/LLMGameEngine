# 開発 session を既定にする接続：途中経過（2026-11-14）

## 比較検査の準備：SDK 方針と撮影視点

SDK root の厳密に検査する方針 file で、更新時に開発 Build・旧 process 停止・状態なしの冷間起動・撮影を選べるようにした。file が無い場合は従来の差し替えを維持する。skeleton の session 撮影に `-View` を追加し、`SceneDraw.CaptureView` と session 開始時の `-FixedTick` を作者へ渡す。結果には方針と Build・起動・撮影時間を含む。未対応 host では視点を拒否する。

隔離 SDK の完全検査と方針付き検査に成功。作者 post の代表更新で、通常側は同一 PID・保存から結果 1,081.8 ms、冷間側は旧 PID の正常終了後に新 PID・15,922.9 ms（Build 2,971.4、起動 11,452.4、撮影 156.9 ms）。各々1回の試験値であり、比較検査の本測定ではない。失敗原本・負荷・lock は共通 root `artifacts/threejs-hot-reload-check/prep/` を参照。公開 SDK、浜辺、各3回・画像基準の確認は後続。

基点 `origin/engine` `d9efed65`、隔離 worktree `artifacts/worktrees/engine-dev-session`、branch `codex/dev-session-default`。統合・push・公開なし。これは未完了の作業であり、接続段階の受入ではない。

`dev-game.ps1` の単発 start/update/status/stop、任意の保存監視、session 動作中の Build/check 案内、skeleton の直近 120 frame 間隔統計、SDK 入口の文書を実装。隔離 SDK の新しい skeleton で 3 回の C# 更新、固定 Tick 0 の基準画像、compile error の旧版保持を確認。初回の起動が出力ハンドルを保持した失敗と、NativeAOT の vswhere 不在による失敗は原本を保持し、修正後の別試行で確認した。

未完了：Shader 交換を session と skeleton へ接続すること、汎用 host adapter・B の接続と視点／時刻の撮影 hook、B と Shader の各 3 回の計測、tidal-cove 基準画像、これらを含む全体検証。既存 Shader 交換は単一 Color／Material 候補を対象とし、B の共有ソースが生成する Compute を含む複数 pass の一括交換は接続だけでは扱えない。拒否を削除していない。通常製品の開発撮影メソッド残存を発見し、開発構成へ限定。生成ゲームに同じ修正を適用した検証用コピーで CoreCLR／NativeAOT 製品と代表シンボルの非混入を確認したが、修正を含む最終 SDK の再 export は未実施。

詳細な条件・時間・エラー・証拠は共通 root の `artifacts/engine-dev-session/stage1/report.md`。公開済み SDK は変更していない。

## 接続 1c

新規 skeleton の `AuthorShaders` に置く Material／post module を開発 session に接続。各3回、同一 process の候補交換と撮影を確認し、Material は保存→結果 1,911.33〜2,070.27 ms、post は 1,064.18〜1,136.61 ms。2 module 同時変更は理由付きで段3、C# 構文・Shader 入力エラーは旧版保持。logic 段1・2と既定画像も確認した。保存→結果の process 起動・要求受渡し・入力検査・撮影等の内訳は共通 root の報告を参照する。

追加確認で、単独の非有限 Shader は GPU 候補検証で拒否し、非有限 Shader を含む段3候補は初回 frame の有限性検査で拒否して、いずれも旧 PID と画像を保持。作者 Shader が有効な session で logic 段1／2も確認した。`0/0` の別負例は拒否されず、その原本も保持する。

隔離 SDK の新規ゲームで post の交換・Shader エラー、CoreCLR／NativeAOT／release、既定・tidal-cove 画像を確認した。交換部品の構造上の拒否の振り分けを修正し、単独交換と複数変更の段3を追加確認。最終 SDK の identity と検証は共通 root の報告を参照する。作者 module の通常製品用 Cook／runtime binding は未実装で、無視した製品を作らないよう Build／release は明示拒否する。独自 host adapter、B の配線と撮影 hook は後回し。全 Target・長期安定・画質の正式受入、engine 統合・push・公開は行っていない。失敗原本、測定環境、製品 scan の切り分けと詳細は共通 root の `artifacts/engine-dev-session/stage1/report.md`。
