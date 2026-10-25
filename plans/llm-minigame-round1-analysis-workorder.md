# 作業指示：初回評価（r2）の判定確認と詰まりの分析（2026-10-25）

初回評価 r2（`eng/eval-run-agent.ps1 -RunId r2 -ReasoningEffort high -TimeLimitMinutes 60 -Gpu`、SDK `20261025-055853-3f79ed9`）の結果：m1／m3／m4／m5 合格、m2-bowling 不合格。r1 は実行スクリプト（Claude 作成の driver）の引数誤りで agent が起動せず全件 `model_not_found`。r1 は infrastructure として扱い、制作結果に数えない（`C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\eval-round1-NOTE.txt`）。

作業ブランチ：`codex/minigame-calibration`（この worktree）。r2 の Workspace・保護 run を変更・削除しない。

## A. 判定の不具合の切り分け

1. **GPU 確認が実行されていない**：r2 は `-Gpu` 付きで起動したが、全課題の正式 Check の case が `capture: unverified: GPU check not requested`。`eng/eval-run-agent.ps1` の正式判定ループで自動変数 `$args` を代入に使っている点などを確認し、`-Gpu` が正式 Build/Check/Finish に届かない原因を特定・修正する。
2. **m2 の `PIPELINE_ARGUMENTS`**：m2 は状態上 Won／10本／2投に到達したが、case `two-throws-save` が `ForwardRenderer` の `PIPELINE_ARGUMENTS`（settings と pipelinePaths の片方だけ指定）で失敗。agent の selfcheck は合格と申告。selfcheck と正式 Check で、環境変数（`MINIGAME_SHADERS` 等）・作業ディレクトリ・引数・GPU 指定などが異なるかを比較し、原因が (a) harness の環境差、(b) agent のゲームの不具合（例：保存復元や Capture でだけ Renderer を作る）、(c) エンジン／SDK API の分かりにくさ、のどれかを、根拠（コード行・ログ）付きで判定する。
3. harness 側の誤りは修正し、manifest の版を上げる（理由と旧版を保存。期待値は緩めない）。修正後の harness で **r2 の各 Workspace をそのまま再判定**（agent の出力は変更しない。`-Gpu` 付き）し、結果を `r2-regrade` として別に集計する。各課題の GPU 代表画面を PNG で `artifacts/llm-minigame-eval/round1/<id>.png` に保存する。
4. (b) の場合は m2 を不合格のまま記録する。(c) の場合はエンジン側の改善候補として B に含める。

## B. 制作の詰まりの分析

r2 の 5 本の transcript（保護 run の `transcript.jsonl`）と Workspace の差分から、課題ごとに次をまとめる。

- 所要時間、Build 回数・失敗、selfcheck 回数、token。
- agent が時間を使ったところ：エラー（コンパイル・実行時例外・診断コード）、SDK の API や README を探した箇所、試行錯誤した仕組み（物理、入力、Camera、UI、保存、Capture など）。
- それぞれについて、エンジン／SDK の改善案（API の追加・既定値・診断メッセージ・README／テンプレートの説明）を、根拠となる transcript の該当箇所付きで挙げる。課題固有の工夫（参照解答で必要だった回避策を含む。例：m2 の `RIGID_ANGULAR_SPEED` 上限）との関係も書く。
- 優先度（影響した課題数・失った時間）順の改善候補リストを作る。

## 非目標

- 新しい評価 run、エンジンの修正（候補の提示まで）、課題・replay・期待値の変更。

## 成果物

- `artifacts/llm-minigame-eval/round1/report.md`：A の原因と修正・再判定結果（r2 と r2-regrade を分けた表）、代表画面、B の課題別分析と改善候補リスト。
- 修正を commit し、`codex/minigame-calibration` を push。`engine` へは `--no-ff` でマージして push（engine の作業フォルダに他セッションの未commit **tracked** 変更がある場合はマージしない）。
- commit message 末尾は `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。
