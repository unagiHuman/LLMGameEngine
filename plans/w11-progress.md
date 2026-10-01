# W11: 最初の3DコースとScenario

更新日: 2026-10-01。ユーザーの「W11進めて」に従い、Windows x64の先行受入を完了。保存Sourceのfresh clone、CoreCLR/NativeAOT、実GPU、GitHub CPU CI、独立監査を確認した。他Targetや一般接触物理の完成を示すものではない。

試験前基準は[W11受入](../spec/w11-course-acceptance.md)、設計判断は[ADR 0005](../adr/0005-w11-kinematic-course.md)。原計画書を実績として書き換えない。

## 実装と結果

`Engine.Course`にreadonly XYZ/box IR、bounded JSONC compiler、固定入力tape、静的solidのswept AABB/足中心support/goal判定、first failure Tick、CLI/UI共通のpatch/restore/sessionを追加した。Vulkanにはperspective/depth付きbox renderer、DebugConsoleには3D modeのHierarchy/InspectorとPlay/Pause/Step/Reset/Reload/Capture/Run input/Apply patch/Restore fileを追加した。

|固定入力の実行|結果|最初の終端Tick|終端XYZ（m）|
|---|---|---|---|
|初期Scene revision7|FALL|17|(-1.75,-0.5,1)|
|橋幅だけ修正|DOOR|36|(3,0.5,1)|
|橋halfZ=1.5＋扉open=true、revision8|SUCCESS|55|(7.75,0.5,1)|
|初期Sourceを全byte復元、revision7|FALL|17|(-1.75,-0.5,1)|
|横移動を除いた別の負の入力|OBSTACLE|41|(4.25,0.5,0)|

主比較は同じ64 Tickのinput全byteを使う。変えるのは指定橋の幅と指定扉の開閉だけで、player/goal/input/判定コードは変更しない。復元後はbeforeのTick0〜17の全canonical Stateが一致する。異なる入力の障害物対照を主比較と混ぜない。

候補の`eng/verify.ps1 -Gpu`は[run report](../artifacts/windows-foundation/w11-dev-20261001-053125-934/report.json)で成功。CoreCLR/NativeAOTそれぞれ116検査、13種類×fresh2回、各497 Stateのstreamを保存し、跨Runtimeの全byteを比較した。raw fingerprintは`f0424d13b882b696e93f297dc05bdef4ae41ea8a913aa925cecea95ce1b95f89`。各34検査のhidden HWND/実GPU course probe、5 frame＋4 depth対照も成功し、全State/RGBA byteが跨Runtimeで一致した。旧W1〜W10の検査も成功した。このrunは未commit候補で、保存Sourceの最終証拠と区別する。

復元ガード強化後の[再検証](../artifacts/windows-foundation/w11-restore-guard-20261001-055027-664/report.json)も全面成功。各116headless検査/13ケース/497 Stateは同じfingerprintを保ち、35GPU/UI検査（同revisionの外部変更拒否を追加）、5 course frames/4 depth対照と全跨Runtime byte一致を確認した。旧W1〜W10も成功。保存済み最終Sourceのfresh clone/CIは下記に記録した。

固定manifest SHA256は`bf8bf876d21a4888c26933984c10f591d358336dcb98012e0c45a4d2b21f7762`、初期Sourceは`618bf47a4695a1bccfe931c3ec4e506d99f687261a822dae27eb25f58ae609e0`、主inputは`0b078994d44ef221a0c08fcfe42e2d15e1471b69f31a81a2bd06bcb152219119`。

## 保存Sourceの最終検証

採用Sourceは[`e1b2230a75cb6500af87dd90795bfa46271e9cac`](https://github.com/unagiHuman/LLMGameEngine/commit/e1b2230a75cb6500af87dd90795bfa46271e9cac)。`eng/verify-clean.ps1 -Gpu`で同一PCの新規clone、空NuGet cache、固定SDK/Slang archiveのhash再確認・新規展開から成功した。

- [新規clone記録](../artifacts/windows-foundation/clean-20261001-055916-796/reproduction.json)、[全実行report](../artifacts/windows-foundation/clean-20261001-055916-796/execution/report.json)、[W11 report](../artifacts/windows-foundation/clean-20261001-055916-796/execution/course/report.json)。Source一致、working tree clean、Build/NuGet cache持込false。主22command/9check、235 source/3315 artifact SHAを保存。
- W11は両Runtime各116 headless検査、13ケース×fresh2回、各497 State、同じraw fingerprint。各35 native UI/実GPU検査、5 course frame＋4 depth対照、State/RGBAの跨Runtime全byte一致。旧W1〜W10の受入も成功。W11外側の受入scriptは8command/186check成功。
- 実GPUはRTX 4070 Laptop / Vulkan1.4.341 / driver610.78、Windows26200.9550/x64、SDK10.0.401/runtime10.0.12。source bundleは414,911 bytes、SHA256 `143d902023e086b45d7f5e12226800f16266145be63116d07800d52ada7435b3`。同一PC/native toolchainの検証であり、別PC/他GPUの結果と混ぜない。
- 実GPU画像: [落下直前 Tick16](../artifacts/windows-foundation/clean-20261001-055916-796/execution/course/gpu-nativeaot/capture-0001/frame.png)、[初期失敗 Tick17](../artifacts/windows-foundation/clean-20261001-055916-796/execution/course/gpu-nativeaot/capture-0002/frame.png)、[変更後の橋通過 Tick24](../artifacts/windows-foundation/clean-20261001-055916-796/execution/course/gpu-nativeaot/capture-0003/frame.png)、[ゴール Tick55](../artifacts/windows-foundation/clean-20261001-055916-796/execution/course/gpu-nativeaot/capture-0004/frame.png)、[復元後 Tick17](../artifacts/windows-foundation/clean-20261001-055916-796/execution/course/gpu-nativeaot/capture-0005/frame.png)。同じfolderのbundle/state/source/input/shader/build hashへ対応する。

[最終独立監査](../artifacts/windows-foundation/w11-independent-20261001-050244/final-fresh-source-gpu-audit.json)は282検査、失敗0。235 SourceのGit blob/実file/clone全byte、3315 artifactの実SHA、source bundleとclean来歴を確認。1988 canonical Stateを独立整数geometryで照合し、18PNGをsignature/CRC/zlib/filterから復号して全RGBA一致、事前固定cameraのrayとboxの独立計算で安定sample 1,167,096画素（course646,512＋depth520,584）、mismatch0。35UI、同revision外部編集拒否、CLI/UI全State、旧回帰も確認した。監査Agentはengine build/GPU/UIを再実行していない。
[Source差分](../artifacts/windows-foundation/w11-independent-20261001-050244/source-restore-guard-delta.json)の4検査と[保存file集合](../artifacts/windows-foundation/w11-independent-20261001-050244/final-file-coverage.json)の1検査も成功。実行folderは宣言3315＋report自身1の3316 files、hiddenを含め欠落・余分0。

数学oracle・画像reference・固定manifestは試験前のhashを維持する。追加のoverflow拒否は初回正式compile/GPU前、Restoreの35番目の拒否対照は候補GPU後・最終Source再検証前の強化。[overflow追加記録](../artifacts/windows-foundation/w11-independent-20261001-050244/criterion-addendum.json)、[Restore追加記録](../artifacts/windows-foundation/w11-independent-20261001-050244/criterion-addendum-restore-guard.json)は、追加paragraphを除いた従来全文byte/SHA一致を証明する。基準値・色・形状・閾値を結果へ合わせていない。

[CI run 36822419084](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36822419084)は同じSourceで成功。Windows26100/x64、固定SDK/runtime、235 source/2890 artifactを記録。W11は各116 CPU検査と同じ13ケース・State比較、固定Shader生成を実行し、GPU/UIは未検証と明記する。取得した[実行report](../artifacts/windows-foundation/ci-36822419084/artifact/report.json)とjob logを保持する。

[CI独立監査](../artifacts/windows-foundation/w11-ci-audit-36822419084/result.json)は13,385検査、失敗0。CI記録235 source SHAをSourceのGit blobと照合し、ローカルの235 source記録・実fileとも一致。CIにはSource全fileのコピーを含めないため、記録digest照合と実byte比較を区別する。2890宣言artifactの実SHAと2891 download files（report自身を含む）を確認し、hiddenを含め欠落・余分0。28 CPU payload/ordered observations、W11全1988保存State、156 source/input/IR、SPV8種の24比較で全byte一致。W7/W10は完全なordered observationsを監査側で直列化して比較し、Runtime/path等のmetadataと状態本体を混同しない。

初回保存`bdab7f2`の[新規clone](../artifacts/windows-foundation/clean-20261001-054348-299/reproduction.json)と[CI 36821172769](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36821172769)はRestore強化前の履歴証拠として保持し、最終受入には採用しない。各runのSource/Build/Stateを混ぜない。

## 最終証拠の保存

採用監査は[選別一覧とSHA256](../artifacts/windows-foundation/archives-w11-e1b2230/selected-audits.json)の4 JSON。新規clone282、Source差分4、file集合1、CI13,385検査を採用し、候補・旧失敗記録は履歴として残す。

|保存物|内容・照合|
|---|---|
|[local ZIP](../artifacts/windows-foundation/archives-w11-e1b2230/w11-e1b2230-local.zip)|最終fresh cloneの全report/log/Build/画像/Stateとsource bundle。63,689,360 bytes、3322 file entries|
|[CI ZIP](../artifacts/windows-foundation/archives-w11-e1b2230/w11-e1b2230-ci.zip)|最終CIの取得済み全file。62,034,686 bytes、2891 file entries|
|[metadata・監査ZIP](../artifacts/windows-foundation/archives-w11-e1b2230/w11-e1b2230-metadata-audit.zip)|CI/job情報、独立監査の参照コード・全版、選別一覧。1,527,858 bytes、30 file entries|

[全ZIP entry照合](../artifacts/windows-foundation/archives-w11-e1b2230/archive-content-validation.json)で、元fileの長さと展開byteのSHA256を全件確認。local SHA256 `a7c58b2fdabbbd16b71c48841e682ea1f23885b90f75de13dca3c86702b8cdc4`、CI `6960f5d203e5da74940343674ed6936a2d719a6c3b27539858754f6007d784f2`、metadata `0514cdc269d4b1e2985c483b8000e323e6b25ee3091a016c692d9ee53130f580`。SDK/NuGet cacheは含めない。GitHub保存14日とは別のローカル保管であり、外部backupは未整備。

CI監査の後追いmetadata対照510件（State linkage497＋terminal13）は[別の補助ZIP](../artifacts/windows-foundation/archives-w11-e1b2230/w11-e1b2230-ci-audit-addendum.zip)へ保存した。[照合記録](../artifacts/windows-foundation/archives-w11-e1b2230/ci-audit-addendum-archive.json)で2entriesの全byte一致を確認。初回採用JSON・driverは保存snapshotと同じSHAへ戻してfreezeし、追加版13,895検査を初回13,385検査へ混ぜていない。Source/実行証拠は変わらない。

## 起動と再現

PowerShell 7でrepo rootから実行する。

```powershell
pwsh -File eng/verify.ps1 -Gpu
pwsh -File eng/verify-clean.ps1 -Gpu
```

verified source/Buildを可視windowで開くには、成功した実GPU runまたはfreshcloneの`execution`を指定する。

```powershell
pwsh -File eng/open-course.ps1 -EvidenceDirectory <成功した証拠フォルダ>
```

今回の保存済みBuildをそのまま開くコマンド:

```powershell
pwsh -File eng/open-course.ps1 -EvidenceDirectory artifacts/windows-foundation/clean-20261001-055916-796/execution
```

launcherはSource/全artifact SHAを確認し、`artifacts/course-play/session-*/source`へScene/input/patchのコピーを作る。固定fixtureは操作の保存先にしない。`Run input`で初期の失敗、`Apply patch`→`Run input`で成功、`Restore file`→`Run input`で元の失敗を確認できる。途中はStep、画像/StateはCaptureで保存する。CoreCLRを使う場合は`-CoreClr`を付ける。CLIは`course --help`で構文を返す。`course run`のexit0/successは実行自体の成功を表し、ゲーム結果は`status`で区別する。

## レビューで修正した問題

- open doorの表示Y+3m overflowを独立レビューで発見。全候補compileでlift後boundsまで検証し、途中の橋変更も保存せず拒否する。
- X移動/FALL Y更新のchecked overflowでもState/Tick/playing/Sourceを保持する対照を追加した。
- 初回統合runは検査recordのExpected引数4箇所不足でcompile停止。失敗runを保持し、4引数へ修正後に新runで全面検証した。基準値・case数・許容差を緩めていない。
- 新しい外部packageはない。CLI/DebugConsoleのlockはEngine.Course project referenceだけ追加し、新Courseは既存固定SDKのILCompiler/ILLinkとCore/Contractsを使う。
- 候補受入後のレビューで、UI Restoreが現在file hashを期待値として読み直し、同revisionの外部変更を上書きする穴を発見。期待hashをloaded Sessionのものへ直し、native Restoreで外部file・全Session・画像の保持を検査する35番目の受入を追加した。従来の34検査/5 course frames/4 depth対照/幾何・画像基準は維持し、最終Sourceを別runで再検証する。

## 境界と次の作業

小型kinematic courseであり、一般の動的剛体・接触solver・gravity/jump・摩擦・斜面・途中Snapshot再開の認証はしていない。foot center支持、即terminalの1m落下表示、box goalは限定ruleとして明示した。旧Scene v1/ECS/1軸GameViewの契約は維持した。新Course契約は手書きで、W9生成やPrefab/migrationへは後続で統合する。

実GPUはこのWindows/RTX 4070 Laptop、実UIはhidden native control操作の自動受入。人間による可視UI/DPI/keyboard/accessibility、validation layer、swapchain/XR、GPU timestamp性能、ARM64/Mobile/他GPUは未検証。ユーザーが後回しにした実機詳細の棚卸しを再要求しない。

次はW12の3種以上のLLM開発タスクと、失敗率・介入時間・token・初回原因特定時間の基準測定。W11の成功からG0/G1/G2の全項目達成を推定しない。
