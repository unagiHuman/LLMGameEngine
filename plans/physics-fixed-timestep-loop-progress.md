# 物理Consoleの固定時間更新ループ

2026-10-08。物理用`codex/physics-controller-next`で、ユーザー依頼「UnityのfixedtimeStepにしてほしい。手動Stepによる検証経路は残し、試遊用に追加する」に対応する。[公開C#・保存と時間契約](../spec/physics-fixed-timestep-loop-v1.md)。長期計画の固定Tick／Snapshot／host境界と、W46の既存raw結果を守る改善に対応する。

前工程の[混在ラグドール64Hz性能](physics-ragdoll-64hz-progress.md)とは別の外側ループ改善である。通常短窓約6.4ms、接触集中時最大約41msという物理Step費用を、この変更による高速化として更新しない。

## 今回の変更

物理ConsoleのPlayに、実時間を蓄積して必要な回数の固定Stepを実行するループを追加する。1 Tickは従来の1/64秒。実時間が1 Tick未満なら0回、遅れた場合は複数回を実行する。描画の遅れを大きい可変dtで物理へ渡さない。

`DevelopmentFixedStepLoop`はcallerが渡すStopwatch timestamp／frequencyを整数creditへ変換する。既定の最大追いつきは8 Tick、64Hzでは125ms。端数を含む総残時間に上限を適用し、超過分は破棄して小さい診断へ残す。無制限の追いつき待ちを蓄積しない。処理能力が不足し続けるとSimulationが実時間より遅く進む。

UIはidle時にだけ時計を進め、`fixed-step N`を一件のrequestとして送る。`DevelopmentOwner.PrepareFixedSteps`は引数なしの既存StepをN回候補上で実行する。1〜32回、playing中だけを許可する。成功時は最終Stateのcapture／checkpointを一回作り、journalとrevisionには個々のStepを残す。後半Stepが失敗した場合も元の受理済みownerを保持する。

Play／Pause、手動Step、Load／Replay／Reset／Restart、Method、Build／Reloadでは試遊時計を設定し直す。停止中や編集・復元の待ち時間を再開時の物理負債へ含めない。通常の入力操作の処理時間は次の更新へ含める。自動batchの失敗時は時間を消費せず、時計を停止して残りを破棄する。

`--max-catch-up-steps 1..32`をConsole起動へ追加し、既定8とした。statusで固定Hz、直近の更新回数／上限、破棄実時間の累計を確認できる。clock、credit、補間率、上限設定を保存Stateへ追加していない。補間率の診断はあるが、実際のPose描画補間は今回の変更へ含めない。

## 維持する経路と範囲

- 物理の固定dt、既存Solver／精度／残差上限、Physics fingerprintと保存schemaを維持する。
- 手動Step、headlessの決定性検証、Labの更新ループを維持する。
- 同じplaying初期Stateから引数なしの手動StepをN回実行した場合と、固定batchの完全`DEVHOST1`／journal／revisionを一致させる。
- 更新した`Engine.Development`を参照してビルドするSDK projectは同じhost経路を使う。既存SDKのRunner／DLLの自動更新や再exportは行わない。
- [UnityのFixed updates](https://docs.unity.com/en-us/engine/6000.3/manual/scripting/managing-time-and-frame-rate/fixed-updates)にある固定更新と上限付き追いつきの仕組みに対応する。UnityのPlayer Loop全体や`Time` APIとの互換完成として扱わない。

## 必要な確認と現在の状態

Windows CoreCLR Releaseで、変更したhost境界の短い確認を完了した。

|対象|確認する内容|状態|
|---|---|---|
|Release build|Development Probe／物理Sample／Consoleと依存のcompile|3 project、警告0・error0|
|合成時計＋実Game|端数・0／複数Step・8回上限・破棄・停止と逆行拒否、実混在ラグドール64Tickの完全Game／DEVHOST1一致、保留Impulse一度適用・失敗／再試行|[94確認passed](../artifacts/physics-fixed-loop/physics-checks/report.json)|
|Runner候補|1／8／32Tickと手動N回の完全保存・strict replay、後半Step／isolated capture失敗保持、batchの一回capture／checkpoint|[65確認success](../artifacts/physics-fixed-loop/host-probe/report.json)|
|focused Console|実native window Timer／worker／IPC、Play／Pause、8回の追いつき上限、手動Step、Load後の旧負債なし|[9確認passed](../artifacts/physics-fixed-loop/console-cpu/report.json)|

実Gameの94確認は時計と64Tickの保存・再開一致であり、全event配列を別出力して比較した証拠ではない。物理Solverと手動Stepは変更していない。既存の全物理回帰や成功済みGPU suiteは反復していない。

Consoleは`ragdoll-mixed-converged`、CPU capture、Playログで実行した。意図的に1frameを遅らせ、最大8Tickのbatch・超過時間の破棄、Pause後のTick保持、手動1Tick、完全checkpoint Loadを確認した。観測は自動12Tick／catch-up 2frame／最大8Tick、破棄0.1019201秒。[診断](../artifacts/physics-fixed-loop/console-cpu/fixed-loop.json)。通常のFPS／64Hz throughput測定ではなく、新modeの可視GPU確認とも分ける。exit／module回収は正常でstderr空。

[Source](../artifacts/physics-fixed-loop/source.json)／[Product](../artifacts/physics-fixed-loop/products.json)／report、再現用の最終paused checkpointと[cleanup](../artifacts/physics-fixed-loop/cleanup.json)／[completion](../artifacts/physics-fixed-loop/completion.json)を保持した。途中build／obj／CLI、重複checkpointと実行module cacheは範囲・reparseを確認し、638 file／125,921,848 bytesを削除した。残す証拠は記録追加前133,101 bytes。共有工具・NuGetと前工程の受入原本を維持した。

## 残る作業

2026-10-08の後続[混在試用確認](physics-mixed-trial-progress.md)で、Converged混在Sceneの実Vulkan capture付きPlay／Pause／手動Step／Loadを確認した。最大8Tick追いつきと超過wall時間破棄、paused完全checkpoint保持を含むConsole20確認passed。外側ループの可視GPU未確認をここで解消する。以下の長期性能・補間・Lab自動固定更新などは継続する。

この外側ループにより描画やIPCの短い遅れを複数固定Tickで取り返せる。接触が集中するTickの物理費用は前工程の残課題であり、上限付き追いつきだけで長期実時間64Hzが達成したとはしない。

Pose描画補間、Labの自動固定更新、timeScale、一般的な描画／物理thread分離、配布SDK再export、NativeAOT／他Target、長期64Hz・描画込み試遊性能は後続である。
