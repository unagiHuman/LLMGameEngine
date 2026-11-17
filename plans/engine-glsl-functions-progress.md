# GLSL 関数化の進捗（2026-11-18）

作業中。`codex/glsl-functions` は `origin/engine` の `837a0f3c` から作成した。大域定数・`refract` と数値 fixture、既存 `reflect` の確認を追加した。GPU CoreCLR の GLSL math probe 29 条件と CPU probe は成功した。

## 段 a（2026-11-18）

型付き graph 関数と call、CPU 参照、関数付き schema 39、Slang 本体内 PerNode 検査を実装。手組みの 3 call は本体4＋呼び出し側9 node、CPU と RTX 4070 Laptop GPU の展開版に一致。GPU 32 float・保存復元・NaN 拒否と旧状態保持、FinalOutput の展開版一致、旧 reader 拒否、関数なし IR／Slang／DPV の byte 一致を確認。CPU probe 78 条件、GPU probe は CPU 条件を含む53条件成功。production `bba2e433`、基本検証 `808a6336`。追加検証で既存 cache 容量に達した失敗を保持し、独立 cache で全条件を再実行した。実測と失敗原本は共通 root の `artifacts/engine-glsl-functions/report.md`「段 a」を参照する。

GLSL lowering は未接続。B-3／B-4 の画像と GPU 時間、B-4 元の noise、B-2 と正式回帰、統合・push・SDK 公開は未実施。上限・既定・基準画像は保持。
