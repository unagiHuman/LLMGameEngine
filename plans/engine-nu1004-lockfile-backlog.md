# CoreCLR／NativeAOTのlock分離（解決済み・統合確認成功）

2026-10-26：[インフラ修正報告](engine-infra-lock-publish-progress.md)の方式で解決した。通常Sourceの対象7projectはCoreCLR用 `packages.source-coreclr.lock.json` とNativeAOT用の既存 `packages.lock.json` を選択する。Liveの参照を反映し、Contractsの通常Source lockも追加した。packageのversionは変更していない。一時detached統合後の両Runtime locked確認・短いCoreCLR確認・139lock不変を確認済み。push・SDK公開の最終結果は共通rootの `artifacts/engine-infra-lock-publish-last-message.md` を参照。以下は修正前の原因・再現記録であり、現在の未対応状態を表さない。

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

## Liveの既存参照不整合（2026-10-26再開時）

`Engine.GraphicsShowcase.Live` の `restore -r win-x64 -p:PublishAot=true --locked-mode -p:NuGetAudit=false` でもNU1004が発生する。`Engine.Rendering.Live.Contracts` への新しいproject参照と、`Engine.Rendering.Live` の依存変更が追跡lockに反映されていない。対象は `Engine.Rendering.Live` と `Engine.GraphicsShowcase.Live`。上記4projectのCoreCLR／NativeAOT依存差とは別のlock不整合である。

既存origin `a5768d0` と再開時engine `e559611` のLive csprojおよび両lockの差分は0。D初回の `artifacts/worktrees/engine-limits/artifacts/phase1d-edit/build-live-v1.log` にも同じ拒否があり、今回追加したGPU選択検証コードの不具合ではない。依存参照を含めたlock運用の別課題として修正する。追跡lock・解析設定は変更していない。

再現原本：engine worktreeの `artifacts/phase1d-gpuselect-retry-20261026/restore-live.log`。ユーザーの「今回と無関係な失敗では停止」に従い、D Live検証・push・SDK公開は未実施。
