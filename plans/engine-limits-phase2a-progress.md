# エンジン上限 第2段階a：実装・確認記録

2026-10-26。基点 `origin/engine c6bc945`、作業ブランチ `codex/engine-limits-phase2a`、作業場所 `artifacts/worktrees/engine-limits`。第2段階bのMaterial ABIは対象外。

## 実装した契約

- `ForwardScene.DeviceBudget`、`RenderSceneBuilder(RenderBudgetPolicy)` とDeviceBudgetのPlanを組み合わせる。Meshの頂点／uint index、Scene資産／Instance、Motion、Texture群を入力byte・native所有量・実device制限で検査する。既定、旧preset、旧public const／CLR入口は維持する。
- Texture2Dの追加constructorはSamplerと明示予算を受ける。Cubeにも明示予算のconstructor／FromMipsを追加。コピー・mip生成・hashの前にbyte積算を検査し、実GPUの画像寸法を割当前に検査する。色空間・format・有限性・三角形・参照・Motion精度の契約は保持する。
- Instance、矩形UI、画像UI、MotionのGPU／CPU容量は必要時に拡張する。通常の初期容量は従来値を保持し、未使用Sceneの確保量を増やさない。増分stagingは実native台帳と別に計上する。in-flightの使用中bufferは完了後に交換し、descriptorも更新する。
- world gridのMesh由来の上限と固定numerical extentをDeviceBudgetの入力・storage rangeへ接続する。旧extent／grid制限、整合検査、overflow guardは維持する。
- 新規模のSceneはschema 10／`device-budget-scene-v1`、Material libraryはschema 7の明示包絡で保存する。読込側にも予算が必要で、旧形式を予算付き入口へ渡しても旧制限を適用する。旧形式のwriter／意味／hashは変更しない。

## 主要確認

最終確認の集計と失敗履歴は以下へ追記する。証拠はこのworktreeの `artifacts/phase2a-*`。他セッションの成果物と共有engine作業フォルダは変更しない。

変更前のCoreCLR Buildは警告0／エラー0。`phase2a-baseline` に第1段階A・Bと代表Sample `target-composition-probe`／`compute-reuse-probe` の実GPU結果・画像を保存した。

CoreCLRの追加fixture `phase2a-gpu4` は46条件、6 teardownを成功。RTX／Intelそれぞれで10万頂点・2万Instance・129 Mesh／Material、Motion2万件の2frame、2048／4096角RGBA8、矩形／画像UI 513 quad・画像UI 33 Textureを実行。実device軸上限超過は必要寸法と上限付きで拒否。予算拒否時は旧owner／画像を保持し、失敗候補と終了ownerを全回収した。生成world grid幅400×高さ250のVulkan／共通作者の保存往復、Scene schema10・Material library schema7も確認した。

## 修正と失敗原本

- 追加fixtureのnullable／反射JSON出力を修正。NativeAOT対応の生成済みJsonTypeInfoへ接続した。失敗Buildは `phase2a-dev3-build.log`。
- 4096角Textureを材質群の64MiB検査が拒否したため、明示予算のときだけ予算判定へ修正した。最初のGPU失敗は `phase2a-gpu1/report.json`。
- Geometry helper接続時の編集構文を修正。失敗Buildは `phase2a-dev5-build.log`。許容値の緩和、成功結果による原本の置換はしていない。

## 統合・公開と対象外

最新origin/engineから一時detached worktreeで `--no-ff` 統合し、代表再確認後にfast-forwardでpushする。専用 `engine-publish-17ade74` から公開する。実行後のmerge commit・push結果・SDK idは最終報告へ記載する。

`artifacts/worktrees/engine` への書込みは行わない。FMV1／FTX2・3／CUB1の旧保存上限を広げない。大きいTextureの旧Reload／archiveへの自動変換、WebGPU DeviceBudget、Uniform16／Texture4／Field4／Program8／Light16の拡張、Shadow cascade構成は今回の対象外。自然環境の増量と画質、時間品質、全frame60FPSの認証は実施しない。

## 停止の判断（2026-10-26）

第1段階Cの保存代表とC本体のCoreCLR／実GPU確認を通過した後、A・Bの非退行process起動で固定.NETに `No frameworks were found` が発生した。`.tools/dotnet/shared/Microsoft.NETCore.App` にruntimeが存在せず、`dotnet --list-runtimes` の出力も空だった。

変更前の `origin/engine c6bc945` から作って保存した `artifacts/phase2a-baseline/build-CoreCLR/Engine.Rendering.PipelineProbe.dll` を同じ固定dotnetで起動しても、同じ診断と終了コード `-2147450730` が発生した。原本は `artifacts/phase2a-regression-c/CoreCLR-engine-limits-phase1ab.log` と `artifacts/phase2a-baseline-runtime-repro.log`。今回のコードが実行される前の工具／runtime障害であり、今回の変更に由来しない。runtimeが失われた原因は未確定。

作業指示書の「今回と無関係な既存の失敗では止めて報告する」に従い、runtimeの再導入や別hostへの切替は行わず停止した。短命ブランチに未commitの実装・文書を保持している。**commit・merge・push・SDK公開は未実施**。一時merge worktreeは作成していない。共有 `artifacts/worktrees/engine` への書込みもない。

確認済みは、基点のBuild／A・B／代表Sample2本、新方式のCoreCLR46条件・6 teardown、最新変更で再BuildしたCoreCLR（警告0／エラー0）のC保存代表とC本体。新方式46条件の後に加えた登録前の集計検査はC用Buildに含む。その後のCatalog v92の案内とin-flight stagingの小容量初期化修正は未Build。NativeAOT、最新版A・BとD、代表画像／通常Scene確保量の変更前後照合、統合後確認、push、SDK公開、自然環境の増量は未確認であり、成功と扱わない。

再開時は固定.NET工具の復旧と、最新 `origin/engine`／worktree差分の確認から行う。成功済み原本と失敗原本を保持し、新しいrunへ確認を出力する。

## 再開確認と再停止（2026-10-26 09:56 JST）

ユーザーから、09:47に外部processがrootの `.tools/dotnet` を部分削除し、Claudeが共有 `artifacts/worktrees/engine` にある同一の完全なinstallから `.tools/dotnet`、`.tools/downloads`、`.tools/slang-2026.19` を復元したとの申し送りを受けた。復元時には `dotnet --list-runtimes` で10.0.12、SDKで10.0.401を確認したとのこと。この復元作業は今回の再開担当では実行していない。

再開担当はgitを最初から昇格権限・`-c safe.directory=*` 付きで実行した。fetch後の `origin/engine` は基点と同じ `c6bc945a4a4b68cbbe81ad966a9ecbfd40a8cc04`。作業ブランチは `codex/engine-limits-phase2a`、未commit実装を保持し、`git diff --check` は成功した。最新のin-flight staging／Catalog差分も読み直したが、Buildによる最終確認は未実施。

一方、09:55〜09:56の実ファイル確認では、rootの `.tools/dotnet/dotnet.exe` が存在しなかった。昇格権限でも同じ結果であり、worktreeの `.tools/dotnet` はこのrootを指すjunctionだった。09:56:12時点でshared配下は46file、sdk配下は6fileで、実行可能な完全installではない。ユーザーが報告した復元後の状態と異なるが、再度欠落した経緯・実行processは未確定。共有engine側のhostは存在することだけを読取確認し、そこへの書込みや、そこからの再復元・別hostへの切替はしていない。

変更前 `c6bc945` の保存済みPipelineProbe製品は存在するが、同じ固定hostでの起動も実行ファイル欠落で失敗した。今回のコードが動く前の工具障害であり、指示書の「今回と無関係な既存の失敗では止めて報告する」に従って再停止する。証拠は `artifacts/phase2a-resume-attempt2-tools.json` と `artifacts/phase2a-resume-attempt2-baseline.log`。前回の原本は保持した。

**最新版のCoreCLR／NativeAOT、新方式fixture、A〜D非退行、代表画像・通常Scene確保量の照合、commit・統合・push・SDK公開は今回未実施。** 未commit実装を保持し、共有 `artifacts/worktrees/engine` への書込みはない。工具の復元完了と安定保持を確認してから、残りの検証を新しいrunで再開する必要がある。

## 再開・工具復旧の原因確定（2026-10-26 10:03 JST以後）

ユーザーの申し送りにより、root `.tools/dotnet` 再欠落の原因は別セッションの整理scriptが `robocopy /MIR` を `/XJ` なしでworktreeへ実行し、`.tools/dotnet` junctionをたどってroot installを削除したことと確定した。当該scriptは10:02に終了。Claudeが10:03に共有 `artifacts/worktrees/engine` の完全installからrootの `.tools/dotnet`、`.tools/downloads`、`.tools/slang-2026.19` を再復元した（runtime 10.0.12、SDK 10.0.401、5577file）。この復元は今回の担当では実行していない。

今回の再開では固定hostによる3runtime 10.0.12とSDK 10.0.401の列挙成功を実確認した。fetch後の `origin/engine` は引き続き `c6bc945`。未commit実装を保持し、旧成功・失敗原本を上書きせず、最新差分・CoreCLR／NativeAOT・A〜D非退行・画像／通常確保量を新しいrunで確認する。共有engine worktreeへは書き込まない。整理でjunctionをたどる再帰削除・mirrorは使わない。

## 再開3の結果：NuGet cache欠落で停止（2026-10-26）

固定.NETは再確認でも5577file、3runtime 10.0.12／SDK 10.0.401が揃っていた。`git diff --check` は成功。未Buildだったin-flight stagingの小容量初期化・予算上限までの拡張とCatalog v92の差分を読み直した。今回の再開で実装コードは変更していない。

最新版CoreCLR／NativeAOT、A・B、代表Sample2本をまとめて確認するため、次を実行した。

```powershell
pwsh -NoProfile -File eng/verify-engine-limits-phase1ab.ps1 -OutputDirectory artifacts/phase2a-resume3-ab -Gpu -Runtime Both -ShaderDirectory artifacts/phase2a-baseline/shaders/a -LegacyExamples
```

最初のlocked Restoreが終了コード1で失敗した。診断は `Could not find a part of the path`、対象は `.cache/nuget/packages/runtime.win-x64.microsoft.dotnet.ilcompiler/10.0.12`。rootの `.cache/nuget` 自体が存在せず、作業worktreeの `.cache/nuget` junctionはその欠落先を指していた。NuGet cache欠落の原因は今回未確定であり、dotnet削除原因の確定と混同しない。

指示書の切り分け条件に従い、隔離したdetached worktree `artifacts/worktrees/engine-limits-baseline-resume3` を未変更の `origin/engine c6bc945a4a4b68cbbe81ad966a9ecbfd40a8cc04` から作り、同じ固定host・同じ `NUGET_PACKAGES`・同じlocked Restore引数で確認した。変更前でも同じパスと診断で終了コード1。baselineの追跡変更なしを確認した。今回の実装がCompile・実行される前の共有cache障害であり、今回と無関係な既存の失敗として停止する。cacheの再導入・別cacheへの切替は今回実行していない。

証拠：

- `artifacts/phase2a-resume3-tools-cache.json`：工具5577fileとruntime／SDK、root cache欠落、junction先。
- `artifacts/phase2a-resume3-ab/restore.log`、同 `report.json`、`artifacts/phase2a-resume3-ab-driver.log`：最新版Restore失敗。
- `artifacts/phase2a-resume3-baseline-restore.log`：変更前でも同じRestore失敗。
- `artifacts/phase2a-resume3-latest.diff`：今回読み直した最新実装差分。

**最新版Build・NativeAOT・新方式fixture・A〜D非退行・画像／通常Scene確保量照合は未完了。commit・merge・push・SDK公開は未実施。** 前回成功と今回成功を混同しない。未commit実装と全原本を保持している。`engine-merge-tmp` は未作成。切り分け用baseline worktreeは証拠確認用に残した。共有 `artifacts/worktrees/engine` へは書き込んでいない。gitと今回の検証scriptは最初から昇格権限で実行し、gitには `-c safe.directory=*` を付けた。

再開条件は共有NuGet cacheの欠落解消、または隔離cacheを用意する作業の追加指示。復旧後は新しいrunへ最新Build・残りの検証を出力し、成功後に作業指示書どおりcommit・一時worktreeでの `--no-ff` 統合・再確認・fast-forward push・専用worktreeからのSDK公開へ進む。

## 再開4：NuGet cache復旧と残りの確認（2026-10-26 10:10 JST以後）

ユーザーの申し送りで、root `.cache` の欠落も同じ外部整理scriptによるものと判明した。Claudeが10:10に共有engine worktreeの `.cache/nuget/packages` からrootの同cacheを復元し、PipelineProbeのlocked Restore成功を確認した。今回の担当はこの復元を実施しておらず、共有 `artifacts/worktrees/engine` へは書き込まない。

不足packageが別projectで必要になった場合は、nuget.orgから固定lock versionの通常locked Restoreを行うことをユーザーが許可した。lock fileとversionは変更しない。過去の成功・失敗原本を保持し、再開4の新しい出力先へ最新差分・CoreCLR／NativeAOT・新方式fixture・A〜D非退行・画像／通常確保量照合を記録する。fetch後の `origin/engine` は `c6bc945`、最新差分の `git diff --check` は成功。gitとgitを呼ぶscriptは最初から昇格権限、gitは `-c safe.directory=*` 付きで実行する。

## 再開4の最終確認

復旧済み固定hostと共有NuGet cacheで最新実装を確認した。今回の再開では実装コードの追加修正は不要だった。PipelineProbeとLiveのlocked Restoreはいずれも成功し、追加のpackage復元やlock／version変更は行っていない。CoreCLRとLiveのBuildは各警告0／エラー0。NativeAOT publishはexit0、logのwarning／error診断0。未Buildだったstagingの小容量初期化／予算上限までの拡張とCatalog v92も含む。

| 確認 | 結果と原本 |
| --- | --- |
| 最新差分 | `git diff --check` 成功。`artifacts/phase2a-resume4-latest.diff`。全対象の差分を読み直し、旧const・既定・保存形式とMaterial ABIを維持することを確認 |
| A・B／代表Sample | `artifacts/phase2a-resume4-ab/report.json`。CoreCLR／NativeAOTともA・B79条件／9 teardown、Target Composition47条件／10 teardown、Compute Reuse88条件／5 teardown成功 |
| 新方式CoreCLR | `artifacts/phase2a-resume4-CoreCLR/report.json`、46条件／6 teardown成功 |
| 新方式NativeAOT | `artifacts/phase2a-resume4-NativeAOT/report.json`、46条件／6 teardown成功 |
| C保存 | `artifacts/phase2a-resume4-c/storage/report.json`、119条件／12 teardown成功。旧TPB代表を生成 |
| C本体 | `artifacts/phase2a-resume4-c/main/report.json`、46条件／6 teardown成功。上の旧TPB代表を入力し、1MiB超製品・新保存・別process・破損入力・cache等を確認 |
| D公開API | `artifacts/phase2a-resume4-d-api.json`、83条件成功。Catalog全体32KiB／詳細8KiBと旧注記・既定・WebGPU拒否を含む |
| D Live | `artifacts/phase2a-resume4-d-live/report.json`、12条件成功。1080p実Present、同じprocessの成功Reload、入力／native拒否で旧revision・画素保持、回復、I診断、全回収 |
| D別process復元 | `artifacts/phase2a-resume4-d-live/restore/report.json`、4条件／1 teardown成功 |
| 変更前後照合 | `artifacts/phase2a-resume4-comparison.json`。変更前 `c6bc945` のCoreCLR代表2本と最新版のPNG全3枚がSHA256同一。15 ownerすべてでnative生成資源数・確保ピークが完全一致 |

新方式は両RuntimeともRTX／Intelで10万頂点・2万Instance・129 Mesh／Material、Motion2万件の2frame、2048／4096角RGBA8、矩形／画像UI513quad・画像UI33Textureを確認。実device軸上限超過の必要寸法／上限診断、予算拒否による旧owner・画像保持と候補／終了時の全回収も成功した。生成world grid幅400×高さ250の保存往復と旧入口拒否を含む。

Live原本はclosed、806frame／806Present、revision3、failure／cleanupFailureなし、liveRetiredContexts0。producer／consumer／候補と共有handleを全回収。自然環境の作者Scene自体を増量する任意確認は実施せず、上の一般Scene2万Instanceを容量境界の確認範囲とする。画質・時間品質・全frame60FPSは認証しない。

これらは作業ブランチの確認結果であり、以下の統合後確認・push・SDK公開とは区別する。統合・公開のcommit／SDK idは共通rootの `artifacts/engine-limits-phase2a-last-message.md` に記録する。旧停止・失敗原本は保持した。
