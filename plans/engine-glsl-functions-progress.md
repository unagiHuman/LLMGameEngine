# GLSL 関数化の進捗（2026-11-18）

作業中。`codex/glsl-functions` は `origin/engine` の `837a0f3c` から作成した。大域定数・`refract` と数値 fixture、既存 `reflect` の確認を追加した。GPU CoreCLR の GLSL math probe 29 条件と CPU probe は成功した。

## 段 a（2026-11-18）

型付き graph 関数と call、CPU 参照、関数付き schema 39、Slang 本体内 PerNode 検査を実装。手組みの 3 call は本体4＋呼び出し側9 node、CPU と RTX 4070 Laptop GPU の展開版に一致。GPU 32 float・保存復元・NaN 拒否と旧状態保持、FinalOutput の展開版一致、旧 reader 拒否、関数なし IR／Slang／DPV の byte 一致を確認。CPU probe 78 条件、GPU probe は CPU 条件を含む53条件成功。production `bba2e433`、基本検証 `808a6336`。追加検証で既存 cache 容量に達した失敗を保持し、独立 cache で全条件を再実行した。実測と失敗原本は共通 root の `artifacts/engine-glsl-functions/report.md`「段 a」を参照する。

段 a 時点では GLSL lowering は未接続。B-3／B-4 の画像と GPU 時間、B-4 元の noise、B-2 と正式回帰、統合・push・SDK 公開は未実施だった。上限・既定・基準画像は保持。

## 段 b と c（2026-11-18）

GLSL の in 数値・bool 関数を graph 関数へ接続。資源参照・17 引数以上・表せない形は旧展開と理由を維持し、out／inout と再帰は従来どおり拒否。大規模 PerNode の固定 compiler stack overflow を分割の維持で修正し、CPU 83 条件・実 GPU 53 条件、31 teardown の全回収を確認した。

同じ診断 harness で B-3 は 9,259 → 6,066 node、1,813,298 → 1,201,228 byte、B-4 は 10,225 → 5,736 node、2,023,459 → 1,158,413 byte。1080p・時刻 0 の FinalOutput は両コピーの視点 1・9 とも全画素一致。B-3 PerNode は視点 1 で94画素、視点 9 で83画素、最大8-bit差1。B-4 PerNode の変更前は両視点で既存10秒 fence timeout、前後差は未判定。FinalOutput の視点1・30秒 stats の GPU 平均は B-3 10.701 → 10.780 ms、B-4 25.188 → 25.547 ms。B-4 の4隅 hash noise 復元版は 5,728 node・1,157,644 byte で Cook、1080p視点1・9を描画した。

詳細・代表画像・失敗原本は共通 root の `artifacts/engine-glsl-functions/report.md`「段 b と c」参照。上限・既定・基準画像は変更せず、B-4 PerNode の基準画像取得が阻害条件。段 d の全回帰、統合・push・SDK 公開は行っていない。

## 段 d（2026-11-18）

段 b・c は作業指示で受入済み。公式 shader authoring は両 Runtime 各108条件、rendering authoring は各186条件成功。catalog は 32,725 / 32,768 byte。GLSL CPU／GPU probe は両 Runtime 各83／53条件、GPU 各31 teardown 成功。GLSL を使わない tone／warm の IR・関数 Slang・manifest・診断は旧版と byte 一致。

候補 SDK は `SDK_BINARY_FULL_VERIFICATION` 成功。skeleton 基準一致、coastal-water 22枚全 byte 一致、tidal 16 frame 基準一致。B-2 は 6,871 node、1,442,299 byte で Cook・製品ビルド成功。tidal は初回に別 runtime 内の固定 compiler archive 欠落で失敗し、同一固定工具を持つ作業 worktree を工具 root にして同条件を再実行した。失敗原本と各実測は共通 root の `artifacts/engine-glsl-functions/report.md`「段 d」参照。上限・既定・画像・許容値は変えていない。統合・公開・新規ゲームは未実施。
