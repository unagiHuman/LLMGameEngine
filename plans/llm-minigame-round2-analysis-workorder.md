# 作業指示：第2回評価（r3）と第1回（r2）の比較分析（2026-10-25）

r3：SDK `20261025-095322-9f26632`（[改善1〜7](engine-llm-friction-improvements-workorder.md)入り）、それ以外は r2 と同条件（reasoning high、60分、`-Gpu`）。速報：5/5 合格（r2 は 4/5）。m3・m4 は r2 より時間・token が増加。r3 では api-index・getting-started・run-game.ps1 を全課題で使い、DLL reflection は 0。

作業ブランチ：`codex/minigame-calibration`。r2・r3 の Workspace・保護 run は変更しない。新しい LLM 評価 run は行わない。

## 内容

1. r2 と同じ方法（`eng/analyze-minigame-round1.ps1` を流用・一般化してよい）で r3 を分析し、r2 と並べた表を作る：合否、agent 時間、初回 Build までの時間、Build（専用／自己／正式）・コンパイル失敗、selfcheck（CPU／GPU）、token（input／cached／output）、変更量、0 以外で終わったコマンドの内訳（grep の不一致など無害なものと、Build・実行・診断の失敗を分ける）。
2. 改善 1〜7 のそれぞれについて、r3 で実際に使われたか・効いたか・新たな詰まりを生んだかを、transcript の該当箇所付きで評価する（例：索引で API を見つけた、run-game の smoke で起動確認した、新しい診断で即修正できた、Fit を使った、ValidateBody を使った、CreateDefault を使った）。
3. m3・m4 で時間・token が増えた理由を特定する（新しい資料を読む時間、smoke／GPU selfcheck の追加、試行錯誤の箇所、1 回の run のばらつきの可能性）。1 回ずつの比較であり、改善率を断定しない。
4. 各 r3 ゲームの GPU 代表画面を `artifacts/llm-minigame-eval/round2/<id>.png` に保存（正式 Finish の Capture から。画素は無変更）。
5. 次に直すべきエンジン側の候補（r3 で残った詰まり）を優先度順に挙げる。評価条件の改善案（同じ課題で複数回 run してばらつきを見る等）も書く。

## 成果物

- `artifacts/llm-minigame-eval/round2/report.md`。commit・push し、`engine` へ `--no-ff` でマージして push（engine の作業フォルダに他セッションの未commit tracked 変更がある場合はマージしない）。エンジン本体の変更はしない。
- commit message 末尾は `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。force push・main 更新・削除・root checkout の変更はしない。
