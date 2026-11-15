# .NET 10.0.14 更新の進捗

2026-11-15。`origin/engine` の `b93bdc4f` を基点に `codex/dotnet-10.0.14` で作業。公式 metadata に基づき SDK 10.0.403／runtime 10.0.14、対応する ILCompiler／ILLink と4 runtime pack に更新。SDK archive と各 package の hash を検証した。10.0.401 は残し、標準 `NuGetAudit=false` と browser LLVM rc 固定を維持する。

通常の locked restore は未完了。基点の `Engine.Cli/packages.lock.json` は現在の SDK generator → Vulkan の project graph と不整合で、再生成候補は既存 lock にない Silk.NET 等4 package を追加する。ユーザーが許可した package 差分を超えるため採用せず、.NET だけ更新した一時 lock に対する locked restore で `NU1004` を確認した。検査や基準を緩めていない。詳細、実行の成否・時刻・負荷・ロックと失敗原本は共通 root の `artifacts/engine-dotnet-10.0.14/report.md`。

旧 SDK から生成されたゲームは、再生成または新 SDK への更新まで runtime 10.0.12 のまま。browser の LLVM rc package は対象外。course／gameview／p6／w3 は今回の指定により実行しない。画像品質と正式受入は別途判断する。
