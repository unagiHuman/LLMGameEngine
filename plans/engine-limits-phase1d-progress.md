# エンジン上限 第1段階D：公開経路の接続

2026-10-26。[作業指示書](engine-limits-phase1d-workorder.md)、[設計7章D](engine-limits-unity-parity.md)、[公開契約](../spec/render-device-budget-v1.md#第1段階dliveconsolecatalog公開sdk)に基づく。

## 作業場所と範囲

cleanだった `artifacts/worktrees/engine-limits` で、`engine` の `bc66a95931246016b9c11ea8c8dc67ac3d41c4e2` から `codex/engine-limits-phase1d` を作成した。rootの指示書を同byteでコピーした。今回の指示に従い、このbranchへのcommitだけを行い、merge・push・SDK公開は行わない。

Live／Consoleから明示したDeviceBudgetを使用し、候補交換、DPV7／TPB3、保存状態の別process復元へ接続した。旧preset、旧const、既定、親保存／wire、Shader／Materialの構造安全契約は維持する。ゲーム専用の改良は含めない。

## 実装

| 対象 | 変更 |
| --- | --- |
| Live | `IRenderLiveDeviceBudget` と `RenderLiveAuthoring.Compose`。通常準備・背景Reload・CPU作者計測の入口を統一。既存Pipeline C#の `Resources.UseDeviceBudget` も使用可能 |
| 候補の比較 | `LiveDeltaPlanStructure` にpolicyを含める。予算だけの変更を値更新として通さず、通常の候補検査へ戻す |
| 診断 | 入力、論理量、native、heap、descriptor／layoutの必要量と上限を表示。背景準備の `FailureDetail` をCodeと別に保持し、I診断・CLIへ渡す |
| 保存とConsole | `RenderPipelineArchive.Read/Load/LoadProbe`。新archiveには呼出側の読込予算が必要。CLIの `--pipeline-input-bytes`、PowerShellの `-PipelineInputBytes`、runnerへの明示環境値継承を接続 |
| visual encoding | 5＝DPV7、6＝TPB3。旧1〜4は維持。通常／背景の適用、Reload、Snapshot検査、再起動、Probeの内側契約とvisibility更新を接続 |
| 公開取得API | `RenderBudgetSupport.Query` で実limits、再取得したheap、native／staging／他owner、互換policyを取得。旧constを新上限の取得口にしない |
| 保存済み候補 | `DevelopmentPipelinePackage.WithDeviceBudget`。製品・値を保持して新policyのDPV7を作り、採用時に旧新所有の重複を検査 |
| Catalog | v91、Color Plan schema36。旧presetの数値を注記し `device.budget` を追加。全体は概要、`--id` は完全な契約。入力／出力等の省略を `declarationsComplete` と取得コマンドで開示 |
| SDK | `examples/device-budget` とgeneratorのAPI索引への案内。生成ゲームのC#だけで128資源超、保存・復元・実機情報取得・回収を試せる |
| WebGPU | 共通target検査、composition、Live Module、Shader Cookで `WEBGPU_DEVICE_BUDGET_UNSUPPORTED`。Vulkanの値を流用しない |

公開C#の最小例とConsoleのコマンドは公開契約、独立ゲームの手順はSDK例の日本語READMEに記載する。今回の検証用SDKは `artifacts/p1d2/EngineSdk`。`artifacts/engine-sdk/current.json` は変更していない。

## 代表確認

証拠の正本はこのworktree内のartifacts。失敗runを保持し、成功結果で上書きしていない。

| 確認 | 結果・原本 |
| --- | --- |
| 対象CoreCLR Build | Live、PipelineProbe、開発Console、CLI、開発runnerで警告0／エラー0。`artifacts/phase1d-edit/build-*.log` |
| CLI事前検査 | [5条件](../artifacts/phase1d-edit/cli-preflight.json)成功。DPV7／TPB3初期・Reloadの入口、予算必須、不正値、必要量／80byteの拒否を確認。起動前の検査範囲であり、実表示は下のConsole確認で実施。関係PowerShell4fileの構文検査も成功 |
| Catalog／公開API | [最終83条件](../artifacts/phase1d-edit/api-v4.json)成功。全体31,603 byteで既存32KiB、選択契約の既存8KiB検査も成功。schema36、旧preset注記、既定保持、WebGPU拒否を確認 |
| Live | [最終run](../artifacts/phase1d-live-final/report.json)12条件成功。作者C#の65個の小さいComputeとHistory、1080p実Present、同じprocessで成功Reload、入力／native超過の拒否、旧revision・画素保持、回復、全回収 |
| I診断 | [native拒否表示](../artifacts/phase1d-live-final/native-rejection-inspector.txt)に必要132,714,688 byte／予算1 byte。[入力拒否表示](../artifacts/phase1d-live-final/input-rejection-inspector.txt)にも必要量／80 byteを表示。既存I表示と同じ生成内容を保存 |
| DPV7の別process復元 | [復元4条件](../artifacts/phase1d-live-final/restore/report.json)成功。完成Graph145資源、復元した新Historyの成功frame、保存された2GiB policyと実device取得、全回収 |
| Console DPV7 | [10条件](../artifacts/phase1d-console-new-v3/report.json)成功。実Game View、native超過の拒否、旧Scene・revision・画素保持、Reload、別process再起動と保存状態／実画素一致、consumer／handle全回収 |
| 旧Console preset | [7条件](../artifacts/phase1d-console-legacy-v2/report.json)成功。現在の旧writerのDPV1を予算指定なしで表示・Reload・別process復元し、画素と回収を確認 |
| A・B非退行 | [75条件／8 teardown](../artifacts/phase1d-regression-ab/report.json)、CoreCLR実GPUで成功。両GPUの旧新所有重複時の拒否、暖History保持、全回収を含む |
| C非退行 | [41条件／6 teardown](../artifacts/phase1d-regression-c/report.json)、CoreCLR実GPUで成功。1MiB超製品、DPV7、別process、破損入力、cacheと旧保存の代表。任意の旧TPB入力を省いた代表範囲 |
| NativeAOT Console | [最終publish](../artifacts/phase1d-edit/console-native-v11-result.json)exit0、93,836.9ms、warning／error診断なし。[Native Console＋CoreCLR runner](../artifacts/phase1d-console-native-tpb/report.json)でもTPB3の10条件を確認。NativeAOT runner／Live Roslynの動的更新の認定ではない |
| SourceなしSDK | [SDK export](../artifacts/binary-sdk-export/94c1c1267c464c059f2014751137ba71/report.json)成功。通常の33profileを保持し、公開用current.jsonの採用は実施しない |
| SDK公開例 | [新規cacheの結果](../artifacts/p1d2/check-v2/report.json)成功。SourceなしSDKからscene-windowを生成し、ゲームC#だけでCoreCLR→NativeAOTをBuild・実GPU実行・DPV7別process復元。両方141資源／139Pass、native 3,469,984 byte／予算256MiB、復元後と両Runtimeの画像hash一致、live／allocation0 |

SDK確認のNuGet／HTTP／CLI cacheはsuite開始時に全て新規。同じ専用cacheでCoreCLRの後にNativeAOTを確認した。engineのsrc／sourcesを生成ゲームのCompileへ入れていない。NativeAOTでは固定.NETとインストール済みC++工具を使用し、外部工具自体をSDK内で提供したとは扱わない。

SDK・実機確認後の最終レビューでは、Catalog詳細の旧preset注記が二重になる表示だけを修正した。対象PipelineProbeを再Buildして警告0／エラー0、重複防止を含む上の83条件を再実行した。検証用SDKはその直前のsnapshotであり、この表示修正後のSDK再export・実機suite再実行はしていない。

### TPB3と海の追加確認

TPB3は[CoreCLR Consoleの10条件](../artifacts/phase1d-console-tpb-final/report.json)と[NativeAOT Consoleの10条件](../artifacts/phase1d-console-native-tpb/report.json)が成功。両方ともゲームrunnerはCoreCLRであり、実Game View、native超過拒否、旧Scene／revision／画素保持、同じrunnerのReload、別process再起動後の保存状態／画素一致、consumerと共有handle回収を確認した。元のMaterial版TPB1のProbe・binding・Compositionを保持して、新しいbudget付きDPV7／TPB3を作った代表である。可視Historyの0.5補間は初回／復元後とも25回で同じhashへ収束した。Probe bakeの品質・全形式の組合せを追加受理したものではない。

海は[brk1の元Source](../artifacts/phase1d-edit/sea-source.json)32fileを専用コピーへ取り出し、Pipelineの旧preset宣言1行だけをnative4GiB／入力64MiBのDeviceBudgetへ変えた。他31fileは同byte。元の保存物・通常assetsは変更していない。

[Live結果](../artifacts/phase1d-sea-live/live.json)は1920×1080、Breaker固定Camera、AnimationStep .04、4frame／4Present、29作者Pass／5History、最後のHistory各5frame。failure／cleanupFailureなし、producer947／947・consumer25／25、共有handle9／9、全live／allocation0、retired context0。[実画像](../artifacts/phase1d-sea-live/consumer/aureole-4.png)を保存した。元129資源で拒否されたSourceを開く確認であり、今回のLive reportへ完成Graph総資源数は追加出力していない。

冷間条件の初回Presentは234,757.5ms、うち作者準備136,404.6ms、renderer準備83,778.5ms。多数ShaderのCook／driver準備を含み、通常frame時間や旧版との速度比ではない。画質、写実、時間品質、全frame60FPSは今回受理しない。

## 保持した失敗と切り分け

- 基点のLive.Contracts／CLI依存関係に既存のlocked restore不整合があった。追跡lockとpackage versionを変更せず、私有中間出力・ローカルpackageから対象をBuildした。通常のlocked Build全体の修復・全旧suiteは今回の認定に含めない。
- Live初回の結果JSON読込競合は検証器の再試行で修正。続いてForwardの最小Moduleに明示Targetが必要だったためWindowsStandardを宣言した。製品側のtarget検査は変更していない。
- 1080pの旧新ownerが重なる成功Reloadを512MiBで拒否した。確認例の明示policyを2GiBにし、1 byteの拒否候補は別に確認した。既定や拒否条件の緩和ではない。
- 以前の保存物の一つは基点から既知の `MATERIAL_PACKAGE_SOURCE` で拒否された。旧preset代表は現在の旧writerが生成した保存物を使用した。
- TPB3代表の初版で、検証用のMaterial／Compositionの持ち方が元保存物と合わなかった。元の契約を保持するfixtureへ修正し、実際のConsoleまで確認した。
- TPB3の0.5 History補間を、未収束のまま前後画像で比べた検証器を修正。float32の仮数24bit＋8frameの収束待ち上限を設け、hash列と同じ条件の比較を残す。画質の許容差は追加していない。
- 実TPB3 Reloadで旧encodingを送る接続漏れを検出し、共通候補作成とCLI／PowerShellのReload入口を修正した。
- 初回SDK exportは専用工具のSlang LICENSE不足で停止。既存の固定工具から同byteのLICENSEを補った。NativeAOTゲーム初回は長大な継承PATHでwhere／vswhereを検出できず停止。新規cacheの再確認では検証process内だけPATHを短くし、両Runtimeを完走した。

## 既定とmergeの判断材料

既定は旧presetを維持する提案とする。件数の制作枠と実device／入力／所有量を分ける公開経路は確認できたが、1080p共有表示の旧新重複は小さい互換policyとは異なる量を必要とした。暫定自動policyの1/16・最大256MiBを既定へ切り替える根拠にはしない。

mergeの判断材料は、旧const・旧preset・旧writerと親予算を保ったこと、新しい明示取得APIとSDK例がSourceなしで動くこと、Live／Consoleの受理・拒否・復元と回収の証拠があること、Catalogの既存検査を緩めずに整理したこと。Catalog概要では入力／出力等が省略されるため、利用側は `declarationsComplete` を見て `--id` を使う必要がある。

未確認は、実WebGPUの新方式（今回は明示拒否）、他OS／CPU、長時間churn・メモリ逼迫・heap変動、任意の巨大Shaderのcompiler耐性、全Runtime／旧保存物の網羅回帰、物理入力によるI操作・一般的なUI操作性、画質・時間品質・全frame60FPS。NativeAOTの確認を動的C#更新の対応と解釈しない。

このbranchへのcommit後も、engineへのmerge・push・SDK公開はユーザーの判断に残す。

## 2026-10-26：merge後のNU1004切り分けと停止

rootの `plans/engine-limits-phase1d-lockfix-workorder.md` に従い、既存engineを変更せず、detached worktree `artifacts/worktrees/lf-c`／`lf-origin`／`lf-d` で比較した。以下の証拠は共通rootの `artifacts/phase1d-lockfix-20261026-065604/` に保存した。gitとBuildは最初から昇格権限で実行し、gitには `-c safe.directory=*` を指定した。

| commit | 同一CoreCLR locked Buildの結果 |
| --- | --- |
| `bc66a95`（Cのmerge） | exit1、警告0・NU1004が4件 |
| `a5768d0`（調査開始時のorigin/engine） | exit1、警告0・NU1004が4件 |
| `c0466de`（D） | exit1、警告0・NU1004が4件 |

固定.NET SDK 10.0.401、同じpackage cacheで、各worktreeから次を実行した。`<個別出力先>` は証拠フォルダ内で分離した。

```powershell
dotnet build src/Engine.Rendering.PipelineProbe/Engine.Rendering.PipelineProbe.csproj -c Release -r win-x64 -p:PublishAot=false -p:RestoreLockedMode=true -o <個別出力先>
```

対象は `Engine.Core`、`Engine.Rendering`、`Engine.Rendering.Vulkan`、`Engine.Rendering.PipelineProbe`。全4projectの `packages.lock.json` は3commit間でGit blobまで一致した。lockのnet10.0には `Microsoft.DotNet.ILCompiler 10.0.12` と `Microsoft.NET.ILLink.Tasks 10.0.12` が直接依存としてあり、win-x64にはNativeAOT compilerの依存がある。一方、`PublishAot=false` の評価済み宣言にはILCompilerがなく、共通の `IsAotCompatible=true` によるILLink.Tasksだけが残る（Vulkanには既存のSilk.NET.Vulkan 2.23.0もある）。この宣言とlockの不一致がNU1004の原因で、依存versionの不足ではない。

共通propsのruntime別lock選択は `EnableGameDevelopment=true` の場合だけで、今回の通常Probeでは `NuGetLockFilePath` が空となり既定の `packages.lock.json` を使う。Cで `CollectPackageReferences` の評価結果を保存し、同じprojectを `restore --locked-mode -r win-x64 -p:PublishAot=true` で復元すると4projectすべて成功した。NativeAOTのBuild／実行を追加認定した結果ではない。

Dは依存宣言・lockを変更していない。Cからorigin/engineへの追加 `3c4e945`／`a5768d0` も `src`／`eng`／共通props／global.json／NuGet.Configを変更しておらず、直近の評価分析commitを原因とはしない。比較した最古のCですでに再現するため、「Cでは同じCoreCLR locked Buildが通っていた」という前提は今回の同条件確認では成立しなかった。過去の成功Buildと今回のコマンドが同一だったとは確認していない。

既存engine側の履歴では `b850a4d`（2026-10-25、SDK generatorの固定win-x64 lockを復元）がRendering／Vulkanの既定lockにILCompilerとNativeAOTのwin-x64節を再追加している。Coreの同じlockは `f28c79a` の初期追加から存在する。従ってD起因ではなく、origin/engineに含まれる既存基盤側の問題である。全4件が同時に初めて発生した歴史上のcommitまでは追加実行していない。

指示された他セッション側の停止条件を適用し、製品コード・lockの修正／再生成、修正commit、追加merge、push、SDK公開は行わない。API83条件も、修正成功後の工程なので未実行。既存merge `005a37bbbbf1843d20251e9c6376e620d4c3d706`、短命branch、既存worktree、他セッションの未追跡fileは保持した。この節は調査記録として未commitで残す。

公開SDKは `20261025-183138-bc66a95` のままで、共通rootの `artifacts/engine-sdk/current.json` は変更していない。比較用worktreeも保持した。修復再開には既存engine基盤の通常／NativeAOT lock運用を直す範囲の判断が必要である。

## 2026-10-26：GPU選択の番号依存を修正

[作業指示書](engine-limits-phase1d-gpuselect-workorder.md)に従い、A・BのGPU0／1固定を廃止した。Intel integratedとNVIDIA discreteをvendorID・deviceType・deviceNameで選択し、Microsoft Direct3D12／Dozenを除外後、deviceUUIDでaliasを1つにまとめる。設計3章の取得値・上限・回収条件は維持し、選択deviceのvendor／device ID・名前・種別も実rendererと照合する。C・Dの確認入口とPowerShellには同じ番号固定はなかった。

製品のForwardRendererは種別だけのdiscrete優先から、実ドライバー優先→discrete優先へ変更した。変換層の名前はMicrosoft Direct3D12／Dozenで判定する。実ドライバーが利用不能なら変換層も候補に残し、PhysicalDeviceIndex明示指定はそのindexだけを従来どおり評価する。A・Bへ実integratedと変換層discreteの順位検査、index省略時の実NVIDIA描画、明示Intel／NVIDIAの検査を追加した。

統合後の確認はengineで `eng/verify-engine-limits-phase1c.ps1 -OutputDirectory artifacts/phase1d-gpuselect-20261026 -Gpu -Runtime CoreCLR` を1回実行し、同じ製品でD API入口、CoreCLR LiveのBuildと `eng/verify-engine-limits-phase1d.ps1` を各1回実行する。競合・検証失敗時は停止しpush／公開しない。plain locked Buildの既存NU1004は別課題のまま維持する。NU1004記録は [別課題](engine-nu1004-lockfile-backlog.md) に作成済み。

この追記時点では今回のBuild・実GPU検証・push・SDK公開は未実施。結果は共通rootの `artifacts/engine-limits-phase1d-gpuselect-last-message.md` に記録する。

## 2026-10-26：JSON追加のAOT互換修正と再確認

`EngineLimitsDeviceSelection.cs` の `JsonArray.Add` に `JsonNode` 型を明示し、genericのreflection依存経路を避けた。警告抑制・解析設定変更なし。修正 `35d6a39` をengineへ `--no-ff` で統合（`e559611`）。

engineの `artifacts/phase1d-gpuselect-retry-20261026/` に原本を保存。C確認scriptのCoreCLR Buildは警告0／エラー0、A・B79条件／9 teardown、C46条件／6 teardown、C保存119条件が成功。D公開API83条件も成功。既定実NVIDIA・明示Intel／NVIDIA・変換層除外・UUID重複排除と全回収を確認した。

続くLiveのlocked restoreは既存のLive.Contracts参照不整合でNU1004。既存originとの関連csproj／lock差分0、D初回にも同じ失敗が記録済み。今回追加コードに起因しないため、再開指示の停止条件に従い停止した。詳細は [NU1004別課題](engine-nu1004-lockfile-backlog.md#liveの既存参照不整合2026-10-26再開時)。D Live・fetch・push・SDK公開・比較worktree3本の削除は未実施。restoreが生成した未追跡のLive.Contracts lockだけを除去し、他セッションのfileは保持した。
