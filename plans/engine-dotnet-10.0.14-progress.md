# .NET 10.0.14 更新の進捗

2026-11-15。`origin/engine` の `b93bdc4f` を基点に `codex/dotnet-10.0.14` で作業。公式 metadata に基づき SDK 10.0.403／runtime 10.0.14、対応する ILCompiler／ILLink と4 runtime pack に更新。SDK archive と各 package の hash を検証した。10.0.401 は残し、標準 `NuGetAudit=false` と browser LLVM rc 固定を維持する。

隔離 SDK は payload 全量検証を通過。CoreCLR／NativeAOT とも実行時 10.0.14、各1回の手動 audit は警告なし。新規 `dn-default`／`dn-hr` は実 GPU、NativeAOT、完全検証、ZIP に成功し、既定画像は指定 hash と一致、HR 3視点は前回 PNG と同 byte。HR 開発 session は GameRules と両 shader module を PID 37692 のまま適用。reload/restart は両 Runtime 各100 cycle／305 checks、SDK skeleton 既定／Physics・配布入口・診断文書も成功。runtime pack の PackageDownload が audit の直接対象だったかは未確認。隔離 SDK は source commit `5b808ffb` で、後続 lock・文書の commit を含む最終公開物ではない。

通常の locked restore は未完了。基点の `Engine.Cli/packages.lock.json` は現在の SDK generator → Vulkan の project graph と不整合で、再生成候補は既存 lock にない Silk.NET 等4 package を追加する。ユーザーが許可した package 差分を超えるため採用せず、.NET だけ更新した一時 lock に対する locked restore で `NU1004` を確認した。foundation は両 Runtime の16 checks 通過後、CLI restore で失敗。検査や基準を緩めず、engine への merge／push・SDK 公開は未実施。詳細、実行の成否・時刻・負荷・ロックと失敗原本は共通 root の `artifacts/engine-dotnet-10.0.14/report.md`。

旧 SDK から生成されたゲームは、再生成または新 SDK への更新まで runtime 10.0.12 のまま。browser の LLVM rc package は対象外。course／gameview／p6／w3 は今回の指定により実行しない。画像品質と正式受入は別途判断する。
