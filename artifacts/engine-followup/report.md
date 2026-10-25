# engine follow-up — 2026-10-25

作業先は `artifacts/worktrees/engine`、ブランチは `engine`（開始 `5f1a0c43e9e87933e076f0d7581979c277028dda`）。A→B→C→D の順で実行。root checkout の読み取りは状態比較・D の棚卸しだけに限定する。削除、force push、main 更新は行わない。

## A — SDK restore 修正

固定 .NET 10.0.401 で、各 ref の project closure と共通 props/config を engine worktree 内の隔離 snapshot に展開した。いずれも generator に `restore -r win-x64 -p:PublishAot=true -p:EnableGameDevelopment=false -p:NuGetAudit=false --locked-mode --artifacts-path <snapshot>/restore` を実行した。これは通常 `Get-EngineCliProduct` の非 Development generator restore と同じ profile。snapshot のみへ obj を出し、元 checkout へは書いていない。

| ref | 固定 revision | exit | NU1004 |
|---|---|---:|---:|
| origin/main | ca4c51f30cc226a0380a3cd6ea9a1379641ba5e1 | 0 | 0 |
| learning-walk（現在の先端） | 6349ab311fdd910436192d80cd46741e25ed2107 | 1 | 8 |
| learning-walk（実際の統合親） | 28df29de385b4907c400e745694abb90d4278076 | 1 | 8 |
| engine（修正前） | 5f1a0c43e9e87933e076f0d7581979c277028dda | 1 | 6 |

原因は learning-walk 由来の通常 `packages.lock.json` が RID なし・ILCompiler なしだったこと。統合は Engine.Core の正しい main lock を保持したが、Gameplay / Rendering / Rendering.Vulkan の 3 lock は learning-walk 側を継承した。generator の Rendering.Vulkan 参照追加は既存の機能で、取り除かない。project・共通 props・generator profile の比較は `profile-objects.tsv`、実 restore は `restore-*.log` / `restore-comparison.json` / `restore-parent.json` に保存した。統合前から片側にある不整合を継承したもので、統合で新しい依存や RID を導入した結果ではない。

最小修正は次の 3 file を origin/main の既存 lock と byte 一致する内容へ戻すこと。再生成・依存バージョン変更・csproj/profile 変更は不要。各 22 行追加は既に固定された Microsoft.DotNet.ILCompiler 10.0.12 と win-x64 / runtime compiler の graph を回復する。通常の locked restore、manifest、hash、SDK guard は維持した。

- `src/Engine.Gameplay/packages.lock.json` — main blob `41a69d0ce3ffd3b262697d4dbd6ffd4cc5a6f301`
- `src/Engine.Rendering/packages.lock.json` — main blob `4e111a5656aa493d20c7e70e848d51e2e4872eb4`
- `src/Engine.Rendering.Vulkan/packages.lock.json` — main blob `e9f18593dd20e3c2cf7493c8c434fca869e0f08b`

修正後の同条件 locked restore は全 5 project 成功、exit 0（`restore-fixed.log`）。通常 SDK コマンド `pwsh -NoProfile -File eng/engine.ps1 sdk build --output artifacts/binary-sdk/EngineSdk-consolidation-v2` は exit 1。generator の locked restore と Build は成功（警告 0 / エラー 0）し、NU1004 は再発しなかった。Gravity / Physics / Scene / Scene Window / Browser Host の準備も通過したが、次の fixed template shaders 工程で `.tools/downloads/slang-2026.19-windows-x86_64.zip` が存在せず停止した。配布 SDK は未完成で、binary-sdk.json はない。`sdk-build-v2.log`、`sdk-build-v2-exit.txt` と `artifacts/binary-sdk-export/360ed1ebc82548fb88e8aa39e2a3c749/` に原本を保持した。指示書 A.4 に従い追加の SDK retry は行わず B へ進む。SDK 成功が前提の Showcase 2 Build / CPU 起動再確認は未実施。**Push は実行しない。** GPU 試験・画質 / 性能再評価も未実施。

## B — AGENTS 整理

AGENTS.md は **561,505 → 14,781 byte**（UTF-8）。元522段落のうち508を9領域の plans/history/*.md へ原文移動し、14をそのまま保持した。重複する同文段落のみ共有した。段落の境界改行を除き内部改行・文字を変えずSHA-256を計算し、移動後の各文書を再度段落分解してhash集合を照合した。**522/522存在、欠落0**（paragraph-verification.json）。索引の旧長文も保存し、規則・現在地・領域別最新進捗と履歴リンクへ縮約した。履歴は日付降順・同日は元の順。原文の相対リンクはroot基準と各履歴冒頭に明示した。新しい現在地リンクは存在確認済み、Cで作る運用仕様のリンクのみ次工程へ接続。Bは文書変更のためBuildを追加していない。

## C — ブランチ運用・棚卸し

[運用仕様](../../spec/git-branch-workflow-v1.md) と [全件棚卸し](../../plans/branch-inventory-2026-10-25.md) を作成。全63 ref、16 worktreeについて先端hash・committer日付・engineに対するahead/behind・worktree有無・推奨を記載した。基点はB完了の engine e1e69ae98ccbc33ff8e271bf593329336cf87c44。Git読み取りのみで、fetch・tag作成・削除・worktree変更なし。remoteは取得時点のローカル追跡refで、サーバー最新値とは断定していない。機械可読の全件は branch-inventory.json。AGENTSのブランチ運用節から仕様へ接続した。

## D — artifacts 棚卸し・証拠ルール

[容量棚卸し](../../plans/artifacts-inventory-2026-10-25.md)を作成。root artifacts を.NETのFileSystemInfo列挙で1回だけ走査し、直下・1段下5,652行の全子孫を集計した。**325,776,545,210 byte / 303.403 GiB、1,624,740 files**、走査・index取得111.157秒、読み取りエラー0。reparse point40件は追跡せず二重集計を避けた。上位50と直下全件を文書へ、全5,652行を artifacts-inventory.json へ保存。Git管理はroot・登録worktreeと独立clone2件のindexを照合し59,316 files。候補は再生成の根拠・保存pin・失敗原本の条件を添え、容量や古さだけで不要と断定しない。親子行は重複範囲のため合計へ二重加算しない。論理容量であり実ディスク使用量とは異なる。実行中の他作業による変動もある。

AGENTSに要約JSON・代表画像・必要な失敗原本を残し、Build・cache・中間物・一時録画は恒久保存しない方針を追加した。GIF／producer ndjsonは解析後に整理可能だが、ユーザーの削除禁止を優先し、**今回の削除は0**。最終AGENTSは **14,979 byte**（15KB以下）。全522段落のhash照合を再実行して欠落0、AGENTSのリンク欠落0。文書のみのB〜DでBuildを追加していない。

## 最終状態と未完了事項

- A: b850a4d、B: e1e69ae、C: d58e135 と表示補正 cba4d24。Dは本報告と同じcommitに保存。各commitに指定のCo-Authored-By trailerを付けた。
- 修正した3 lockはmain blobと一致、restore検査は維持。通常SDKはSlang配布ZIP欠落で未完成。次にSDKを完成させるには固定2026.19配布archiveの準備と、新しい出力先での通常SDK再Build、その成功後にShowcase 2 Build／CPU起動確認が必要。今回の指示の失敗時分岐に従い追加retryとpushは行っていない。
- root HEADは6349ab311fdd910436192d80cd46741e25ed2107で不変、既存のtracked／untracked status行も不変。並行して root に未追跡の plans/llm-minigame-eval-harness-workorder.md と spec/nature-tree-quality-v2.md が追加されたため、root全statusの完全一致は主張しない。こちらの変更はengine worktree内だけで、この2 fileには触れていない。
- engine以外の全local／remote branch refsとtagsは開始時と一致。ブランチ・tag・worktree・artifactsの削除、force push、main更新、remoteへのpushはいずれも0。共有Gitメタデータにはengineのstage／commitだけを書いた。
- 最終検査はfinal-verification.json、段落照合はparagraph-verification.json、raw build／restoreとsnapshotはこのディレクトリ内に保持。Native全体publish・GPU・画質／性能再評価は今回の範囲外。

## 追加 Phase 1 — 固定Slang準備後の通常SDK再Build（2026-10-25）

ユーザーの再実行指示により、開始revision `42fd4fe` の `engine` worktreeだけで通常コマンド `pwsh -NoProfile -File eng/engine.ps1 sdk build --output artifacts/binary-sdk/EngineSdk-consolidation-v3` を実行した。既存のconsolidation／v2出力と失敗原本は保持し、新しい証拠は `phase1-20261025-v3/`、export中間出力は `artifacts/binary-sdk-export/1142dc8376e74a4ead87fbea2712ac2a/` に分離した。

- `.tools/downloads/slang-2026.19-windows-x86_64.zip` のSHA256は `fc922f214b5d115f663932e59e80e0f6b6cc6fae140979cf307da6459b6f8f33` で `eng/shader-toolchain.json` と一致。固定template shaders工程を通過し、前回のZIP欠落は解消した。
- Gravity CoreCLR／NativeAOT、Physics CoreCLR／NativeAOT、Scene CoreCLR、Scene Window CoreCLR、Browser Host、generatorの8 Buildはすべて警告0・エラー0。Scene／Scene WindowのNativeAOT用ILは検査済み製品を再利用。generatorのlocked restoreも成功し、NU1004は再発していない。
- **通常SDK Buildはexit 1**。`Preparing versioned default Scene Material` で `Engine.Rendering.RenderContractException: MATERIAL_WRAPPER_SOURCE`。`ShaderDevelopmentCooker.FixedMaterialSources`（255–256行）がHDR wrapperのhashを拒否した。`EngineSdk-consolidation-v3/binary-sdk.json` は存在せず、この出力を完成SDKとして利用しない。rawログは `phase1-20261025-v3/sdk-build.log`、exit codeは同 `sdk-build-exit.txt`。
- `assets/shaders/w66-forward/forward.slang` の実SHA256 `b8fc50dbac99b94e7d364c1fbeb5640873f904d94c8b7e0b7fa63437911df6d6` は契約どおり。一方、`assets/shaders/pipeline/hdr.slang` の実SHA256は `7af887944784298428b33b3ed28b6c481da88f4c9519073be4ddcb314c47e32a`、`MaterialShaderPackage.FixedHdrSha256` は `ac84eebf3306e69bfa7b0d4c64dc83ff00172c01be703016d6edd5455f9eab36` で不一致。
- 統合commit `fd85aed` は元commit `264eafa36b1e9d6d4609d345d5b8f0b954555e77` の `MaterialShaderPackage.cs` だけを取り込み、対になる `assets/shaders/pipeline/hdr.slang` のreceiver-plane shadow修正を含んでいない。元commitのdiffと実hashからこの取り込み漏れを確認した。旧package読込の互換性許可は、新規Cookの厳密な固定source検査とは別であり、現在の不一致を解消しない。

Part A.3の「成功したらShowcase再確認」とA.4の失敗時分岐に従い、SDK失敗後の追加retry、Showcase 2 Build／CPU起動再確認、`git push -u origin engine` は実行しない。前回のShowcase／CPU成功を今回の成功として流用しない。**Phase 2は未着手**：workorderコピー、ハーネス実装、LLM評価runはいずれも実行していない。

次に必要な作業は、HDR wrapperと固定hashの対になる統合修正を確認し、新規出力先で通常SDKを再Buildすること。その成功後にShowcase CoreCLR 2 BuildとCPU起動を確認し、全成功時だけ通常push、その後にPhase 2へ進む。今回は診断と記録だけで、production source・Shader・lock・検証器・baselineは変更していない。削除、force push、main更新、root checkoutへの書込み、GPU試験は行っていない。

## 追加 Phase 1 — HDRの3-way補完と通常SDK v4（2026-10-25）

開始revision `829e1c4`、branch `engine`、作業ツリーはclean。元commit `264eafa36b1e9d6d4609d345d5b8f0b954555e77` の親から当該commitまでの `assets/shaders/pipeline/hdr.slang` だけをfull-index patchへ保存し、`git apply --3way --index` で適用した。競合なし、変更は27行追加の1 fileだけ。commit **`bbbd5c3a45532386487c1a8bdf3beef8f96f9b4a`** の本文に `Source-Commit: 264eafa36b1e9d6d4609d345d5b8f0b954555e77` を付けた。他の現行実装は維持し、固定hash・checkerは変更していない。

適用後の実SHA256は **`ac84eebf3306e69bfa7b0d4c64dc83ff00172c01be703016d6edd5455f9eab36`**。`src/Engine.Rendering.Vulkan/MaterialShaderPackage.cs` の `FixedHdrSha256` と完全一致。新しい証拠は `phase1-20261025-v4/` に保存した（`hdr-source.patch`、`hdr-hash.json`）。

通常コマンド `pwsh -NoProfile -File eng/engine.ps1 sdk build --output artifacts/binary-sdk/EngineSdk-consolidation-v4` を実行した。export中間出力は `artifacts/binary-sdk-export/db9b5a015cba4e418591b8e7b473f7f1/`。Gravity／Physics／Scene／Scene Window／Browser Host／generatorとSurface toolの実Buildは警告0・エラー0。Scene／Scene WindowのNativeAOT用ILは検査済み製品を再利用。固定template shader、既定Material Cook、共通Surface／lighting／shadow Cookを通過し、**`MATERIAL_WRAPPER_SOURCE` は再発していない**。

ただし**通常SDK全体はexit 1**。参照Source snapshotコピー後、`eng/export-binary-sdk.ps1:379` のbundle最終再照合から `eng/private/development-engine-bundle.ps1:407` が **`Engine source/tool/package inputs changed during game build; previous products remain available.`** を返した。`EngineSdk-consolidation-v4/binary-sdk.json` は存在しないため、完成SDKとして使用しない。rawログは `phase1-20261025-v4/sdk-build.log`、exitは `sdk-build-exit.txt`、export診断の保存コピーは `sdk-export-report.json`。

Build前後で、次の通常lock 4本が各22行減っていた。`eng/private/export-browser-surface-sdk.ps1:11` はSurface toolを `-p:PublishAot=false -p:RestoreLockedMode=false` でBuild／restoreし、これらから `Microsoft.DotNet.ILCompiler` と `net10.0/win-x64` graphを除去していた。`Get-EngineCliInputGraph` はbin／obj以外のproject file全体をhashするため、通常lockも入力再照合の対象である。

- `src/Engine.Core/packages.lock.json`
- `src/Engine.Gameplay/packages.lock.json`
- `src/Engine.Rendering/packages.lock.json`
- `src/Engine.Rendering.Vulkan/packages.lock.json`

失敗時の4 fileは `locks-after/`、開始時のHEAD bytesは `locks-before/`、差分は `build-mutated-locks.patch`、双方と復元後のhashは `lock-side-effects.json` に保存。失敗原本を保持したうえで、Buildの副作用だけを開始時のbytesへ復元し、4 lockと固定hash定義に差分がないことを確認した。SDKの不完全出力と中間出力はそのまま保持した。

このSurface exporterは追加元 `5a358c79c0bdcdc6586d8b1c10b3070cd2d31cf7` と現在のblobが同じ `70638cc05b539f51f9564393819a97cf7e7ca925` であり、今回の失敗を対になる元commitの取り込み漏れとして修正できる証拠は得られていない。ユーザーの「それ以外の失敗なら停止」に従い、exporter／checker／lock契約の変更と追加retryは行わない。

**Showcase CoreCLR 2 Build、CPU起動確認、`git push -u origin engine` は未実施**。SDK成功の前提を満たしていないため、workorderコピー・評価基盤実装・2回目のpushも未実施。LLM評価runは0。次の作業はSurface toolのrestore profileと入力不変性を両立する修正の検討であり、今回の純粋な取り込み漏れ補完の範囲を超える。削除・force push・main更新・root checkoutの作業ファイルへの書込みは0。共有Git metadataへの変更はengine専用indexとengineのcommitだけ。GPU試験・画質／性能の受理は行っていない。

## 追加 Phase 1 — Surface toolのlocked Cook profile修正（2026-10-25・v5）

開始revision `08c1d3934f8800716451b7a67c17159a14ab5622`、branch `engine`、作業ツリーclean。ユーザーがv4で判明したbuild-script bugの修正を明示許可したため再開。Surface toolのBuildに `NuGetLockFilePath=packages.webgpu-cook.lock.json` をglobal propertyとして渡し、toolと全ProjectReferenceに既存のRIDなしCoreCLR Cook profileを選択、`RestoreLockedMode=true` に変更する。Engine.Assetsだけ同名lockがなかったため、既存の通常RIDなしlockと同byteの専用Cook lockを追加した。通常AOT lock、依存バージョン、入力再照合、hash、checkerは維持する。依存不整合はlocked restoreで拒否し、通常lockへの書換えへfallbackしない。

修正を先にcommitし、新規 `EngineSdk-consolidation-v5` の通常SDK、Showcase 2本のCoreCLR Build、`free-camera-check` の順に確認する。既存run・失敗原本は保持する。結果は本節へ追記する。全成功かつtracked lock不変の場合だけ `git push -u origin engine`、続いて評価基盤指示書をこのworktreeへコピーして実装する。LLM評価runは実行しない。

修正commitは **`b0a144a`**。通常コマンド `pwsh -NoProfile -File eng/engine.ps1 sdk build --output artifacts/binary-sdk/EngineSdk-consolidation-v5` は **exit 0**。出力の `binary-sdk.json` SHA256は `6faceb2e6496b253db5197fc27c82aea023576b6756d94b77ad7ec53d58098b6`。export中間は `artifacts/binary-sdk-export/50b467f4603142e1a7dd278bb344673b/`。Surface tool全7 projectのlocked restoreとBuild、固定Material／Surface／lighting／shadow Cook、bundle／generatorの最終入力再照合まで通過した。全実Buildの警告0・エラー0、Scene／Scene WindowのNativeAOT用ILは検査済み製品再利用。NativeAOT whole-program publishは実行していない。

続いて `Engine.GraphicsShowcase` と `Engine.GraphicsShowcase.Live` をCoreCLRでBuildし、両方 **警告0・エラー0**。Liveのcustom targetは既存guardによりfull Buildへfallbackし、検査を迂回していない。新規Showcase製品に対する `free-camera-check` は **exit 0、28 CPU checks passed**。GPUは未実行。

SDK後とShowcase／CPU後の両方で、**tracked lock全259本のSHA256は開始時と一致、git statusはclean、lock差分0**。通常lock 4本を復元する操作は不要で、一度も書き換わっていない。証拠は `phase1-20261025-v5/` のSDK／Showcase raw log・exit、`locks-before.json`、`sdk-validation.json`、`final-validation.json`、`showcase-builds.json`、`showcase-cpu-smoke.json`（拡張子にかかわらずCPU出力はplain text）に保存。結果をcommit後、許可された通常pushへ進む。

## 追加 Phase 2 — 評価基盤の着手と停止（2026-10-25）

Phase 1の全成功後、結果を `e7958bf` にcommitし、**`git push -u origin engine` はexit 0**。新規 `origin/engine` を作成して追跡設定した。forceなし、main更新なし。

続いてrootの指示書を読み取り、`plans/llm-minigame-eval-harness-workorder.md` へコピーした。5課題の日本語仕様・固定replay、状態／step／保存／capture契約、空ゲームscaffold、共有C#判定器、Prepare／Build／Check／Finishと集計・負例確認のPowerShell入口を作成した。判定器／課題／scriptのSHA256を `eval/minigames/manifest.json` に記録し、PowerShell 3入口の構文解析は成功。ただしまだ未承認・未検証のdraftで、評価基盤の完成とは扱わない。

**最初の空ゲーム準備でexit 1となり停止**。`eng/verify-eval-minigame.ps1 -OutputDirectory artifacts/llm-minigame-eval/negative-controls-v1 -Sdk artifacts/binary-sdk/EngineSdk-consolidation-v5` が、編集可能Workspaceを判定器の保護領域 `artifacts/llm-minigame-eval` 内に指定してしまい、`eng/eval-minigame.ps1:109` の配置guardに拒否された。これは今回作成した検証入口の配置ミス。m1のgame生成前であり、空ゲームBuild・C# checker実行・LLM評価runはいずれも **0**。ユーザーの「別の失敗なら停止」に従い、修正・retry・guard緩和・2回目のpushを行わない。失敗原本は `artifacts/llm-minigame-eval/negative-controls-v1.log` と同 `negative-controls-v1/m1-collect-prepare.log`、要約と未完了範囲は同 `report.md`／`summary.json` に保存した。

未完了はWorkspace配置修正後の5負例確認、checker Compile／各計測の動作確認、`plans/llm-3d-minigame-evaluation-plan.md` とAGENTS目標2行、Phase 2のcommit／push。作成途中のファイルは未commitで保持し、削除しない。凍結replayの正解到達・GPU capture・画質／性能・LLM制作能力の評価は未確認。

同時に別セッションが同じengine worktreeへ樹木品質・GIF追跡解除を統合し、最初のpush後に `c8a3859` をcommitした。この作業による変更ではなく、取り消し・stage・pushしていない。SDK／Showcase／CPUの証拠は先の `b0a144a` 製品に対応し、この別統合の再検証を意味しない。停止時点でも開始時からのtracked lock259本のhash変更0。root作業ファイルへの書込み、ファイル削除、force push、main更新はこの作業では0。
