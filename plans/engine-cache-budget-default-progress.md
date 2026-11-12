# Shader cache の既定 file 上限

2026-11-12：区切り1として、明示 cache 予算のない DeviceBudget 製品は製品の入力予算を file 上限に使い、32 MiB と entry 上限で制限する。旧形式の既定、Compatibility 定数、明示予算、cache 全体の上限と hash 検証は保持する。実装は `0cd3003`。検証条件・結果と未確認は共通 root の `artifacts/engine-cache-budget-default/stage1/report.md` を参照する。engine への merge、push、SDK 公開は行わない。
