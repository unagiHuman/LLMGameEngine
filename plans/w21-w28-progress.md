# W21〜W28 Windows Reload Alphaの進捗

更新日: 2026-10-01。ユーザーの「W21〜W28まで進めてください」に従い、**Windows x64限定Reload Alpha／G4先行受入を確認した**。保存Source `4f2dfd48b48f8b8e2f70e3f1d8cce894197bf438` のfresh cloneでCoreCLR・NativeAOT・実GPUが成功し、同Sourceの[GitHub CPU CI 36853234079](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36853234079)も成功した。原計画の全Platform・一般ECS・対話操作までの完成判定ではない。今回の範囲はW28までで、W29は未着手。

W20保存Source `bae20ca`を基点に[試験前受入](../spec/w21-w28-windows-acceptance.md)・[100cycle fixture](../tests/reload/alpha-v1.json)・[Presentation oracle](../tests/reload/presentation-v1.json)を実装前に凍結した。新しい限定HostのFieldId付きraw DTOを処理Moduleから分離する。旧course/W20 prefix checkpointとは別契約で、一般World Snapshotではない。公開IPCと制限は[使用範囲](../spec/reload-alpha.md)、判断は[ADR 0007](../adr/0007-w28-windows-reload-alpha.md)を参照する。

## 週ごとの実装と受入範囲

|週|対象|Windowsで確認した結果|
|---|---|---|
|W21|Data transaction / Undo|queueではState不変、Tick境界で候補を全交換。理由・全旧新値・revision・拒否を保存。unknown/duplicate/stale/overflow/Undo失敗と半適用防止を確認|
|W22|Mesh / Texture / Shader|各Runtimeで各資源100回、計300交換。実GPU draw、実Fence後の旧資源回収、全PNG/asset hash/RenderEpochを保存。invalid300件と実compiler失敗3件で旧表示保持|
|W23|CoreCLR method|同PID/MVIDで固定methodへ100実ApplyUpdate。全Source・candidate PE/PDB・delta・diagnosticsを保存。compile失敗とshape非対応を分け、有効な非対応候補は実ALC交換へ送る|
|W24|Code / State所有|Hostがstable ID/raw Stateを所有、処理はstateless固定ABI。単一所有Threadを強制。Module8操作とHost14操作の実別Thread拒否で全State/所有を保持|
|W25|collectible ALC|通常回収・外部delegate保持失敗・解放後回収を実測。失敗時は停止/restart-requiredとし、その正確なSnapshotを実CoreCLR/AOT別Runnerへ渡して入力suffixを実行|
|W26|FieldId / Schema移行|同ID rename、default付きadd、remove/Resetの損失記録。pending付き移行拒否、途中失敗とcode＋layout共同候補失敗で旧Module/Stateを保持|
|W27|CoreCLR / NativeAOT再起動|異なるcompile-time処理2版を各Runtimeで実build/publishし、100回実別processへ復元。candidate復元・次Tick成功まで旧Runnerを保持。破損Snapshot失敗25/50/75とReplay branchを確認|
|W28|G4連続試験|CPU100cycleとGPU各資源100交換を両Runtimeで実行し、全State・入力・epoch・branch・失敗・Build・画像・資源・latencyを独立監査。CPUとGPUは別sessionで、対話UXのinterleave試験ではない|

CPU100cycleの最終position rawは`1503238553600`（Q32.32の350）。奇数cycleのfactor1/step1、偶数cycleのfactor3/step2による固定oracleと一致する。Host suiteは各Runtime40検査、CoreCLR Code suite223検査、GPU suiteは各Runtime1816検査。100再起動は事前buildした2版を交互に使い、100回のBuildとは称さない。100Shader交換も100compiler invocationとは別。

GPUは256×256 RGBA8、clip-space六頂点mesh、1×1 opaque nearest texture、固定ABIのSlang/SPIR-V。RenderEpochは各Runtime301、実submission/completion serialは705。mutable/transient資源ledgerはDispose前live9、Dispose後全typeのcreated=destroyed、live/allocation bytes=0。固定renderer部分・driver内部memoryのリークゼロを証明するものではない。Vulkan validation layer、実device-loss/wait-timeout注入は未検証。

## 保存Sourceの再現と独立監査

- [fresh reproduction](../artifacts/windows-foundation/clean-20261001-110607-442/reproduction.json): Git bundleから新規clone、空NuGet cache、新SDK/Slang展開、locked restore、`eng/verify.ps1 -Gpu`成功。Build/cache持越しなし。同じWindows PCのnative toolchainであり、別PC検証とは分ける。
- [fresh全体report](../artifacts/windows-foundation/clean-20261001-110607-442/execution/report.json): schema7、Source313件、主実行25 commands/12 checks、保存物10,163件（report自身込み）。Reload専用18 commands/9 checks。既存W1〜W20も回帰成功。
- [CI artifact report](../artifacts/windows-foundation/ci-36853234079/artifact/report.json): Source313件、主実行25 commands/12 checks、保存物7,782件。ReloadはCPU検査成功、GPU明示unverified。元hosted CoreCLR host/framework DLL bytesはartifact未収録で、ローカルSDKを代用しない。
- [独立採用一覧](../artifacts/windows-foundation/w28-independent-20261001-095842-592/accepted-audits-20261001-4f2dfd4.json): fresh45,389検査、CI39,590検査、計84,979検査/失敗0。W28単体は44,981/39,251、旧W20/W11回帰も別監査。各runの実210 process/1,016 IPC replies、freshのReload602 PNGと旧描画を含む626 PNGをdecode。Reloadは21,421,568固定領域画素に不一致0、全RGBA/PNG保存物と失敗時の全画像保持も照合。
- [Source/CI保存物の別監査](../artifacts/windows-foundation/w28-ci-audit-helper/final-4f2dfd4/result.json): 43,571検査/失敗0。Source313件・1,862,447 bytesをGit blob/current bytes/両manifestと全照合。保存物missing/extra0、22 SPIR-V、旧CPU raw全文・全course State・Context埋込Sourceも確認。

Source scopeHashは`a3d5a4a0d71fb6eff9ba65756b798d4a0e4035983230cbb71bc7182d74fd1aa2`。対象は`src/eng/tests/assets/spec/third_party`とSDK/solution/CI等で、README/plans/AGENTS/ADRは対象外。最終引継ぎ文書のCommitと実装Sourceを区別する。

独立フォルダの47 filesは凍結し、`freeze.json`自身を除外してSHA/sizeを再照合。freeze SHA `397b40811986971d44c77cdecbda4018dc1edffd00dce92b30ae848da09795c5`、採用manifest SHA `d51d7d54e511413c7ab0f4ad39af54034d7f3337103a319107b228a397cbecab`。別CI監査helperの8 filesも凍結、freeze SHA `a1e36e37930b8af350ff96b60d2faf3830d38ef9a243cf2e330db15bbab9a234`。旧W20の凍結保存物・golden・原計画は変更していない。

追加cross-host監査の最初の400差異は[元failed監査](../artifacts/windows-foundation/w28-independent-20261001-095842-592/final-ci-w28-audit-20261001-4f2dfd4.json)を保持した。deltaのEnC識別子・PDB IDと、callerがrunごとに作るtransaction UUIDまで同一bytesを要求したadapterの分類誤りを修正した。全100世代のMVID/EncId/EncBaseId chainと原差異offset、200組の両run原TxId対応・request→reply→pending→restore→journal結合を保存し、それ以外の全fieldsを比較する。Source/candidate PE/candidate PDB/IL全文一致の条件は維持。原本のhashを書き換えていない。[修正記録](../artifacts/windows-foundation/w28-independent-20261001-095842-592/ci-adapter-correction-20261001-4f2dfd4.json)と[Roslyn公式Source](https://source.dot.net/Microsoft.CodeAnalysis/Compilation/Compilation.cs.html)を参照する。

Runnerのactual Build/codeHashと派生Snapshot hashはhost間で異なる。各runの保存PE/EXEとの結合を検証し、全Gameplay values/schema/input/epochs/branch構造とaudit payloadは一致する。restartのcanonical State全文やNativeAOT binary bytesのcross-host同一性、native toolchain同一性は認証していない。[追加offline観測](../artifacts/reload-crosshost-observation-20261001-113544/observations.json)でも100 delta/200 Snapshotを全数照合。native linkerは実PEでfresh14.39/CI14.51と確認し、native全byte差の原因分解は未完了。

## 実測時間

freshのp95、単位ms。凍結目標はData200、Asset2000、対応Code5000、再起動15000を維持し、今回の限定試験ではすべて達成した。p50/max/全samples/測定範囲は[採用facts](../artifacts/windows-foundation/w28-final-supplement-20261001-111319-826/final-report-facts-corrected.json)と元reportに保存する。

|操作|CoreCLR|NativeAOT|測定範囲|
|---|---:|---:|---|
|Host Data|0.0226|0.0141|固定同期queue→Tick boundary。watcher/人間操作待ちは除外|
|Data＋method試験のData区間|0.764|対象外|100cycle Code試験内のData処理|
|対応Code更新|40.0208|対象外|限定methodのparse/compile/PE・PDB・delta保存/実ApplyUpdate|
|Mesh交換|6.9203|7.0404|交換→Fence/draw/readback。事前compile済み資産|
|Texture交換|11.2609|7.4288|同上|
|Shader交換|5.5401|6.6493|同上。実compiler失敗3件は別操作|
|再起動復元|230.8846|136.3295|candidate起動→restore→最初のsuffix Tick→旧Runner終了。Snapshot生成/Build除外|

CoreCLR2版の実Buildは2788.4712/2654.6273ms、NativeAOT publishは8016.8385/8104.6192ms。100再起動の値へ混ぜていない。CIのCode p95は7.4949ms、再起動CoreCLR251.4182/AOT154.9075ms。ALCのfresh通常回収23.5119ms、外部delegate保持失敗635.7698ms/20GC、解放後回収10.4505ms。20GCまたは既定2000msの早い方で停止する固定stateless pluginの実測で、任意finalizerへの保証ではない。

## 保管と事前試験

事前凍結コピーは`artifacts/windows-foundation/w28-preimplementation-20261001-095846-099/`。受入SHA `36a6a7f7a2155c0ccac3c4d995d4fb0beef6a255a8bc268407ab4f8a8ba69378`、CPU fixture SHA `78274f52234dac0930187c7079ebb514a6b8164e87187c96c5cc97ce6f207f11`、Presentation SHA `4f87a899407c97e178b9395515728c7a70cc2472c749641f0ece9bd6f803d09f`。

- `w28-shaders-20261001-100543-840`: 固定Slangで新旧11種を独立2回compile、全22 SPIR-V一致、invalid source実compiler failure/no output。
- `w28-lane-a-20261001-101451-935`: 機能215検査成功だがALC負対照2012.69msで2000ms超過。最終採用外。後続でGC試行上限を追加。
- `w28-assets-gpu-preflight-20261001-101835-324`: harnessの入力パス誤りでGPU構築前に拒否。`101914-942`は実装のState16k上限不足で構築前拒否。固定基準を変えず、100branchを扱う新Host契約のUTF8 65,536bytes上限へ修正。
- `w28-integrated-20261001-102415-796`: harnessのNativeAOT単要素Build array serialization誤り。修正後の専用候補・保存Sourceで再確認。
- `w28-full-20261001-102945-438`: 両Runtime/実GPUの全体候補成功。独立レビューでStop判定競合を指摘し、単一所有Threadを強制する修正後、`w28-final-candidate-20261001-104623-146`と保存Sourcefresh/CIで再検証。

失敗runを含む原raw証拠はローカル保持。空き容量確保はNTFS圧縮でbytes/filenameを維持し、操作logは`w28-cache-compression-20261001-101141-770/`、`w28-evidence-compression-20261001-105150-359/`、`w28-final-cache-compression-20261001-111447-265/`に保存。最後は性能試験終了後の新clone dependency cacheだけを圧縮した。

[ZIP保存と全entry検証](../artifacts/windows-foundation/archives-w28-4f2dfd4/archive-content-validation.json)も成功。展開SHA/sizeと原inventoryを全照合し、local10,169 files/144,328,506 bytes、CI7,782 files/137,415,906 bytes、metadata・監査82 files/10,112,993 bytesを保管した。SDK/NuGet cacheは含めず、SourceはGit Commitとbundleで再構築する。全歴史的failed BuildをZIPへ収録するものではなく、採用Sourceのfresh/CI全保存物・監査・凍結基準・選択した過去reportを保管する。採用factsは`facts-selection.json`で指定し、最初のCI GPU report有無の仮定を誤った抽出も保存する。GitHub artifactは14日、外部長期バックアップは未整備。

|ZIP|SHA256|
|---|---|
|w28-local.zip|`161aef6c5caf990550fd9a4f84f0bee5ac200aefc77f4438d1ab7a13e9a847cb`|
|w28-ci.zip|`f4c1fece6cff14955676fc15d37eb62e45a35d91978af04ca7904ce522c5b685`|
|w28-metadata-audit.zip|`131bb766223970376b59afa30b2db563f3bc49162be360ab73646403daf3c4cd`|

## 残課題

一般ECSのLayout/World Snapshot・RNG/allocator/jobs/async、任意C#編集、既存Course/Consoleへの一般Reload統合、OS native callbackの実呼出し/解除、watcher・可視UI操作は未認証。ARM64/Mobile/Mac/他GPU、G0全体の依存は未達を引き継ぐ。

W20のG2実LLM/token/人間/first-cause時間はnullと理由を維持。log負荷≤5%は今回も未達で、fresh CoreCLR26.34%/AOT18.77%、CI20.87%/64.78%。検索や限定Reloadの成功をG2/log目標の達成に置き換えない。W29以降はこの依頼では開始しない。
