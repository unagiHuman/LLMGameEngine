# GLSL 関数化の進捗（2026-11-18）

作業中。`codex/glsl-functions` は `origin/engine` の `837a0f3c` から作成した。大域定数・`refract` と数値 fixture、既存 `reflect` の確認を追加した。GPU CoreCLR の GLSL math probe 29 条件と CPU probe は成功した。

主目的の graph 関数化、呼出し単位の検査、保存・読戻し、画像と GPU 時間の比較、B-4 の元の noise、B-2 と正式回帰は未実施。統合・push・SDK 公開も未実施。作業内容、測定値と既存診断の位置情報は共通 root の `artifacts/engine-glsl-functions/report.md` を参照する。
