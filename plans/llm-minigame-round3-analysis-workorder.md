# 作業指示：第3回評価（r4a／r4b）と r2・r3 の比較分析（2026-10-26）

r4a（m1→m5）／r4b（m5→m1）：SDK `20261025-124012-1292d4c`（[改善 v2](engine-llm-friction-improvements-v2-workorder.md)入り）、reasoning high、60分、`-Gpu`。速報：10/10 合格。r2・r3 は各課題 1 回、r4 は 2 回。

作業ブランチ：`codex/minigame-calibration`。r2・r3・r4a・r4b の Workspace・保護 run は変更しない。新しい LLM 評価 run、エンジンの変更はしない。

## 内容

1. 第2回と同じ方法（`eng/analyze-minigame-round2.ps1` の流用・一般化可）で r4a・r4b を分析し、r2・r3・r4a・r4b を並べる：合否、agent 時間、初回 Build までの時間、Build（専用／自己／正式）・コンパイル失敗、selfcheck（CPU／GPU）、token（input／cached／output）、変更量、0 以外で終わったコマンドの分類。r4 は 2 回の値と平均・幅を示す。
2. 改善 v2 の 1〜6 それぞれが r4 で使われたか・効いたか・新しい詰まりを生んだかを transcript の該当箇所付きで評価する（特に `find-api.ps1` の利用と索引全文読込みの減少、Capture 寸法の問い合わせ、Window 非依存 Capture、smoke 失敗の診断、shape 寸法の事前検査、Text／Input preflight、状態例）。
3. m2-bowling：r4b が 29.1 分・750 万 token・selfcheck 10 回と大きかった。r4a（20.7 分）との違いと、時間を使った箇所（物理調整、角速度、shape 寸法など）を特定する。
4. 実行順（r4a は正順、r4b は逆順）の影響の有無を見る。
5. 各 r4 ゲームの GPU 代表画面を `artifacts/llm-minigame-eval/round3/<id>-<run>.png` に保存（正式 Finish の Capture、画素無変更）。
6. 結論：改善の効果として言えること・言えないこと（試行数の少なさ、ハーネス版の違い）を分け、次のエンジン候補を優先度順に挙げる。

## 成果物

- `artifacts/llm-minigame-eval/round3/report.md`。commit・push し、`engine` へ `--no-ff` でマージして push（engine の作業フォルダに他セッションの未commit tracked 変更がある場合はマージしない）。SDK の再公開は不要。
- commit message 末尾は `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。force push・main 更新・削除・root checkout の変更はしない。
