# Build 失敗の修正候補：区切り 1

2026-11-12。`codex/build-failure-hints` で、SDK 索引に存在する型・member から C# 失敗時の候補を表示し、Shader の永続 cache 超過、作者診断、標準 exporter の依存不足に対処候補を追加した。既存の検査・上限・既定予算を維持。CPU 小例と隔離 SDK の Build／Cook で主要経路を確認した。実行条件、元の 19 候補の再分類、未再現と失敗原本は共通 root の `artifacts/engine-build-failure-hints/stage1/report.md` と `failures.json` を参照。

成功時の通常 Build は従来と同じ呼出。失敗時は索引照合のため、ゲーム source が安定している場合に診断採取用 Build をもう一度実行し、元の終了コードと BinaryLog を保持する。外部依存等の不変性は保証しない。追加時間とカスタム Build target の再実行に注意。直接 `dotnet build` する独自経路は SDK の `build-game.ps1` の追加候補を通らない。B 独自 host が SDK 世代を消費する変更、全 19 件の一対一の再現と実制作の改善量は未確認。engine への merge・push・SDK 公開は行っていない。
