# W11: 最初の3DコースとScenario

更新日: 2026-10-01。ユーザーの「W11進めて」に従い、Windows x64の実装と候補受入を確認した。保存Commitのfresh clone、CI、独立監査の結果は検証後に追記する。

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

復元ガード強化後の[再検証](../artifacts/windows-foundation/w11-restore-guard-20261001-055027-664/report.json)も全面成功。各116headless検査/13ケース/497 Stateは同じfingerprintを保ち、35GPU/UI検査（同revisionの外部変更拒否を追加）、5 course frames/4 depth対照と全跨Runtime byte一致を確認した。旧W1〜W10も成功。保存済み最終Sourceのfresh clone/CIの結果は次の記録へ残す。

固定manifest SHA256は`bf8bf876d21a4888c26933984c10f591d358336dcb98012e0c45a4d2b21f7762`、初期Sourceは`618bf47a4695a1bccfe931c3ec4e506d99f687261a822dae27eb25f58ae609e0`、主inputは`0b078994d44ef221a0c08fcfe42e2d15e1471b69f31a81a2bd06bcb152219119`。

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
