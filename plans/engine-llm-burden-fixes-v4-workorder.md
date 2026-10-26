# 作業指示：負担軽減 v4（第4回分析の P0〜P2）（2026-10-26）

根拠：[第4回評価 r5 の分析](../artifacts/llm-minigame-eval/round4/report.md)「残す／縮める／元に戻す判断と次の優先順」。ユーザー指示：修正してから軽く評価する。

## 進め方（ルール）

- [エンジンビルドの公開・参照](../spec/engine-sdk-publication-v1.md)・[ブランチ運用](../spec/git-branch-workflow-v1.md)に従う。`engine` 先端から `codex/llm-burden-v4`（新 worktree `artifacts/worktrees/llm-burden-v4`）、項目ごとに別 commit。終了後 `engine` へ `--no-ff` でマージ・push し、`engine` の作業フォルダで `eng/publish-engine-sdk.ps1` を実行して再公開する。**engine へのマージ・push、SDK 公開先 `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\engine-sdk\` への書込み、評価ハーネスの版更新（項目2）はユーザーが許可している**。engine の作業フォルダに他セッションの未commit tracked 変更がある場合はマージせず報告。
- `eval/minigames/**` の task.md・replay・期待値・判定条件（30秒枠を含む）は変更しない。追加する例・説明は汎用とし、課題や参照解答の内容を持ち込まない。既存の上限・検査は緩めない。
- 各項目で関係する確認。最後に公開 SDK からのゲーム生成・Build・GPU smoke。

## 1. P0：find-api の署名欠落の修正

- `[string]$Member` 引数と表示ループ変数 `$member` の衝突を解消し、通常表示と `-Json` の両方で実際の署名が出ることを、第3回 SDK（`20261025-124012-1292d4c`）と同じ query（例 `-Type Engine.Rendering.UiCanvas`）で比較確認する。API_FIND_EMPTY の候補提示が実在名へ収束するかも確認。

## 2. P1：自己確認と正式判定の条件の一致（ハーネス版更新）

- agent の selfcheck を、正式判定と同じ Runner・replay・**30 秒の時間枠**で、**現在の最終製品**に対して実行する（時間切れは正式と同じく失敗として返す）。selfcheck の結果に、製品の SHA256 と stage 別経過時間（Build、各 case の Simulation／保存復元／Capture／Dispose）を出す。正式判定にも同じ stage 時刻を記録する。
- manifest の版を上げ、変更理由・旧版を保存する。課題・replay・期待値・正式 30 秒枠は変えない。異なる版の結果を同一条件として扱わないことを報告に明記する。

## 3. P1：通常入力の代表確認の共通化

- SDK の `run-game.ps1` に、実ウィンドウへ意味的なキー／ポインタ操作を時刻付きで送り、指定フレーム後の `Inspect()` 状態を receipt に出す汎用モード（例 `-Script <json>`）を用意する。ウィンドウの検出・起動待ち・正常終了を launcher 側で扱い、ゲームごとに Win32 の探索・待機スクリプトを自作しなくて済むようにする。課題特有の操作列は入れない。

## 4. P2：案内を短い独立入口に縮める

- getting-started の冒頭に足した早見表等を外し、短い独立した `QUICKSTART.md`（目安 6KB 以下：SDK root の確定式、Build／実行／selfcheck、最小構成の型名、詳細は find-api で引くこと）を新設する。getting-started 本体は v2 相当の長さへ戻し、v3 で追加した詳細は必要時に開く個別ページ（物理 preview、Text、preflight 等）へ移す。生成ゲームの README 先頭から QUICKSTART だけを案内する。
- v3 の API（接触診断、PhysicsPreview、locator、FitWithCanvasAdvice、receipt、preflight）は残す。

## 5. P2：Text advice の保持・物理診断の重複縮小

- 例・テンプレートでゲーム側が Text の advice（必要寸法）を独自の短い例外に置き換えないよう、advice を保持して投げる書き方にする。
- 物理例外の profile／cause／内側診断の同文反復を短くし、局所値（tick／substep／body／実値／上限）は残す。

## 成果物

- `artifacts/engine-llm-burden-v4/report.md`：項目ごとの変更・確認、公開 SDK id、QUICKSTART と getting-started のサイズ、ハーネス版。
- commit message 末尾は `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。force push・main 更新・削除はしない。root checkout の作業ファイルは変更しない（SDK 公開先への書込みのみ許可）。
