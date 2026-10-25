# ミニゲーム評価校正の進捗

2026-10-25。[作業指示](llm-minigame-calibration-workorder.md)を専用worktreeへ移動し、公開SDK 20261025-042722-d57b31eで実行した。[証拠報告](../artifacts/llm-minigame-eval/calibration-v1/report.md)。

- 実装済み：Calibration Purpose、公開SDK pin、Workspace内Build/selfcheck、Windows sandbox runner、管理者の正式Build/Check/Finish、モデル・effort・時間・token欠測・counter・変更量の記録とPurpose/hash別集計。
- 主要経路確認済み：参照5本の全10case、各GPU Capture、通常Windowのnative入力・正常終了、空ゲーム負例5本、sandbox内Build/selfcheck・保護領域等の書込み拒否、ダミーから集計まで、process timeout。
- 参照解答はeval/minigame-referencesの6d206e0へ単独commit・push。engineへのマージ対象から除外。評価Workspaceへ参照source/pathを配布しない。
- task/replay/contract/checkerと期待値・時間枠は不変。manifest v4へ版上げし旧版と失敗原本を保持。エンジンruntime sourceの変更なし。物理の角速度bound・制作者のCamera設定等の詰まりと対応は報告へ記録。
- 実LLM run0。実agent起動とtoken実サンプル、NativeAOT／他Target、画質・長期性能は未確認であり、正式受入とは区別する。

統合はengineへno-ff・通常push・SDK再公開の運用に従う。次の実LLM評価は別途許可された段階で開始する。
