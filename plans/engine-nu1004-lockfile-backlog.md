# CoreCLR／NativeAOTのlock分離（未対応）

2026-10-26。第1段階Dとは別の既存問題として記録する。今回、製品コード・lockは修正しない。

- 原因：既定の `packages.lock.json` はNativeAOT用の `Microsoft.DotNet.ILCompiler 10.0.12` を含むが、`PublishAot=false` のCoreCLRではその依存宣言が外れ、locked restoreがNU1004で拒否される。通常Probeには `EnableGameDevelopment=true` 用のruntime別lock選択が適用されない。
- 対象：`Engine.Core`、`Engine.Rendering`、`Engine.Rendering.Vulkan`、`Engine.Rendering.PipelineProbe`。C `bc66a95`、調査時origin `a5768d0`、D `c0466de` の全てで同じ4件を確認し、4projectのlockは3commit間で同一。
- 再現：固定.NET SDK 10.0.401で、source checkoutから以下を実行する。

```powershell
dotnet build src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj -c Release -r win-x64 -p:PublishAot=false -p:RestoreLockedMode=true -o <新しい個別出力先>
```

- 修正の方向：通常source projectでもCoreCLR／NativeAOTのlockを分離する、または依存集合に合うlock選択・復元ルールへ見直す。両Runtimeのlocked restore／Buildと追跡lockの非書換えを確認する。
- 切り分け：`PublishAot=true` のlocked restore後にCoreCLRを `--no-restore` でBuildする既存確認経路と、上記のplain locked Buildは区別する。確認経路の成功を本問題の解消と扱わない。

調査証拠は共通rootの `artifacts/phase1d-lockfix-20261026-065604/`、詳細は [D進捗](engine-limits-phase1d-progress.md#2026-10-26merge後のnu1004切り分けと停止)。
