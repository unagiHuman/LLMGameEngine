# cache 超過の案内と配布時 .NET 指定：区切り1

`codex/cache-oversize-diagnostic` で、既存の process ごと一回の file 上限超過警告を自作 host の authoring 結果にも返す。直接 cooker の stderr 案内と旧統計を維持し、既定値・明示予算の優先・容量枠は変更しない。`release-game.ps1 -Dotnet` は明示 host を先に検証し、Build と後続検証へ伝播する。実行結果・既知問題・未確認は共通 root の `artifacts/engine-cache-oversize-diagnostic/stage1/report.md` を参照。

この区切りは engine への merge・push・SDK 公開を行わない。
