# 作業指示：ゲーム骨組みテンプレートと1コマンド確認（v5）（2026-10-26）

根拠：r2〜r6 の作業記録。5課題とも、表示ホスト・HUD・保存復元・Inspect・入力対応・Capture の配線を毎回 250〜500 行自作している。token の約 97% は対話の再読（cached input）で、コマンド実行の回数そのものが負担。ユーザー指示：この 2 点（骨組みテンプレート、1コマンド確認）を実装する。

## 進め方（ルール）

- [エンジンビルドの公開・参照](../spec/engine-sdk-publication-v1.md)・[ブランチ運用](../spec/git-branch-workflow-v1.md)に従う。`engine` 先端から `codex/llm-skeleton-v5`（新 worktree `artifacts/worktrees/llm-skeleton-v5`）、項目ごとに別 commit。終了後 `engine` へ `--no-ff` でマージ・push し、`engine` の作業フォルダで `eng/publish-engine-sdk.ps1` を実行して再公開する。**engine へのマージ・push、SDK 公開先 `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\engine-sdk\` への書込み、評価ハーネスの版更新（項目3）はユーザーが許可している**。engine の作業フォルダに他セッションの未commit tracked 変更がある場合はマージせず報告。
- **課題・判定の公平性**：`eval/minigames/**` の task.md・replay・期待値・判定条件（正式 30 秒枠を含む）は変更しない。テンプレートは汎用で、5課題や参照解答の内容・題材・数値（コイン、ピン、足場、Wave、肉など）を含めない。テンプレートが「勝敗・スコア・タイマー・選択」のような課題の答えそのものを持ち込まないよう、ゲームのルールは空のまま作者が書く形にする。
- 既存の上限・検査・保存契約・既存テンプレートは維持（新テンプレートを追加し、既存は互換で残す）。

## 1. ゲーム骨組みテンプレート（`new-game.ps1` の新しい既定候補）

ゲームのルール以外を最初から用意し、作者は 1 つのクラスだけを書けば遊べる 3D ゲームになる構成にする。

- 作者が書く部分（例：`GameRules.cs`）だけを空の雛形として置く：状態型（保存対象）、`Step(in Input input)`（1/64 秒、移動軸・ボタンの押下状態と押下端・ポインタ）、`Describe(SceneDraw draw)`（箱・球・平面などの描画指示と Camera）、`Hud(HudLines hud)`（表示する文字行）、`Inspect(JsonFields)`（状態の公開値）。
- テンプレート側が持つ部分：ウィンドウ・Renderer（CreateDefault）・HUD の Text 生成（Fit／advice 付き）、入力対応（WASD・矢印／Space／R／ポインタ、押下端の検出と保存）、固定 64Hz 更新、状態の source-generated Save/Load と復元、`Inspect()` JSON、offscreen Capture（Window 非依存）、`Dispose`、`run-game.ps1` の smoke／`-Script` 対応。
- 状態は作者の状態型を丸ごと保存するので、保存復元の配線を作者が書かなくてよい。描画は状態から毎フレーム作る（表示と判定が同じ状態）。
- 物理（剛体 World）を使うゲーム向けに、World の作成・Step・pose 同期・保存を骨組みに含める選択肢（`-Physics`）を用意する。安定性の事前検査（既存 preflight）を骨組みの初期化で呼ぶ。
- 生成直後に Build・smoke が通ること（空のルールで、床と Camera と HUD が出る）。
- QUICKSTART の先頭で、この骨組みを使う流れ（`GameRules.cs` だけを編集）を 1 画面で説明する。

## 2. 1 コマンドで確認（`check.ps1`）

- ゲームフォルダで 1 コマンド（例：`pwsh ./check.ps1 [-Gpu] [-Smoke] [-Script <json>]`）で、Build→（あれば）自己確認／テスト→任意の smoke・入力スクリプト→結果要約を実行する。
- 出力は短い要約に限る（目安 30 行以内）：各段階の成否・所要時間・失敗時は最初の診断コードと該当 file:line／値・次に打つべきコマンド。全ログはファイルに保存し、パスだけ表示する。
- 全段階が成功したら最後に `ALL PASS` と明示し、それ以上の確認が不要であることが分かるようにする。

## 3. 評価ハーネスへの反映（版更新）

- 評価 Workspace の空ゲーム（Prepare で作る `Game/`）を、項目1の骨組みテンプレートから生成し、そこへ評価用の状態契約（`EvaluationContract.cs`／`MiniGameEntry`）をつなぐ薄い adapter を置く形にする。adapter は骨組みの状態・Step・Inspect・Save/Load・Capture を契約へ写すだけで、課題の内容を持たない。
- Workspace の自己確認入口を項目2の `check.ps1` に統一（Build→正式と同じ 30 秒・同じ Runner の selfcheck→要約→`ALL PASS`）。既存の build.ps1／selfcheck.ps1 は互換で残す。
- 空ゲームの負例 5 本が引き続き不合格になること、参照解答による校正（`eval/minigame-references` を骨組み用に移植した場合）または既存の判定器の動作を確認する。manifest の版を上げ、変更理由・旧版を保存する。課題・replay・期待値・30 秒枠は変えない。

## 成果物

- `artifacts/engine-llm-skeleton-v5/report.md`：骨組みの構成と作者が書く行数の目安（空のルール時）、`check.ps1` の出力例、ハーネス版、負例・校正の結果、公開 SDK id。
- commit message 末尾は `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。force push・main 更新・削除はしない。root checkout の作業ファイルは変更しない（SDK 公開先への書込みのみ許可）。
