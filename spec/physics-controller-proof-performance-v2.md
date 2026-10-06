# Controller現在状態proofの再利用と計測 v2

2026-10-06。工程3の限定契約。v1の[Session／Game／Host Load改善](physics-controller-load-performance-v1.md)に続き、Capsule内部の重複した現在状態検査を2 sourceだけで削減した。[受入結果](../plans/physics-controller-proof-performance-progress.md)と分け、外部保存の意味・全履歴検査・旧profileの形状／数値予算を維持する。Windows x64、CoreCLR／NativeAOT、single-threadが今回の範囲である。

## 私有proofの境界

`CapsuleControllerWorld.WithTopologyChanges`はsame Tick／settingsを検査し、供給Worldの**完全Save bytes**が所有Worldと一致し、`forceReprobe=false`の場合だけ、受理済みControllerからprivate constructorでコピーする。Settings／State／pending Inputは値としてコピーし、numeric Worldは従来の完全Save／Loadで独立所有する。比較はhashのみではなく全bytesであり、pending targetも比較対象に入る。呼出側のWorldやStateをprivate constructorへ渡すAPIは追加しない。

bytesが違う場合、または同じ数値でもUUID／完全handleの寿命境界から`forceReprobe=true`を要求された場合は、従来のprofile／current clearance／Ground再probeへ進み、段差証明を解除する。同じColliderId／raw配置を同じ所有寿命と推定しない。v15 Sessionの所有者検査とforce指定を維持する。

`CapsuleControllerWorld.Step`開始時は、constructor・前の成功Step／Restoreで受理したcurrent Stateの重複`ValidateState`を省く。current geometryへ外部参照はなく、`World` getterは独立完全コピーである。SetInputは値検査、SetKinematicTargetsは将来target検査を行う。Stepは従来どおり独立Worldを完全Loadし、profile／input、実carry／Cast／slide／step／snap、終端clearance、body速度・displacement、Ground／段差進行、全新Stateを検査する。新Stateの完全検査とresult配列準備に成功した後にだけ交換する。

これはpublic skip flagや一般的な未検証Worldの受理ではない。public constructor／Resume／Load／Restore、変化したTopology、forceReprobe、実移動経路、Step終端の検査とcanonical保存は維持する。Game／Hostの全履歴replay、MUTCTL15／PHYCTL09等のversion／fingerprint／writer順序／完全bytesは変更しない。失敗時はState／World／pending Input／FIFO／RNG／warm／前画像を保持する。

## 数値保存と受入

変更対象は`CapsuleControllerTopology.cs`と`CapsuleControllerWorld.cs`だけ。focused ownership／forced reprobe／rollback testは**同じ入力を両phaseへ先に適用**し、変更前142・変更後146検査を両Runtimeで確認する。増えた検査数を異なるbefore oracleとして使わない。accepted ownerのコピー隔離、外部Resume／不正Stateの拒否、forced同raw寿命再probe、段差証明、Step後の失敗と再試行を確認する。

固定保存は109,820bytes、Tick228、1 branch／457 commands、default logicの`user.devhost`、SHA256 `50d9f8b1c82817b4ad9e85134ab76281ce3c2d436d749138743782106d25c9d3`。混在FIFO／段差途中のCoreCLR・NativeAOTで、各2つの新しい別PID consumerが固定された受入producerの128Tick suffix・全event・最終保存と一致することを要求する。実Consoleの完全保存／RGBAも前後一致させる。時間、PID、GCのreceiptを決定性比較へ混ぜない。

## 時計とallocation

strict CPU LoadはGame／Hostの完全replayとcanonical検査を含むin-process区間で、GUI／wire／GPU／Buildを含まない。変更前の長履歴Load1回と変更後3回のraw値を保存し、初期fixtureのwarmupと長履歴JITの差を明記する。特にHost Loadの時間を一律改善と扱わない。

通常操作はground→stageの順に各64Tick、同じraw X=S/256のinputとstepを交互に与える単一serial pass。4区間は`DevelopmentOwner.Prepare(input)`、`Prepare(step)`、owned Game getter＋`Game.Observe`、`DevelopmentOwner.Save`。Prepareはproductionのowned Copy／Fork・Execute・canonical Saveを含む。setupのstrict Load、command構築、hash／event保存、disk IO、GPU／wire／UIはoperation区間外である。

各区間の64 sample、nearest-rank `ceil(p*N)-1`のp50／p95／最大値、`GC.GetTotalAllocatedBytes(true)`と各世代CollectionCountの差を保持する。allocationはprocess内の**累積managed確保**であり、live heap／peak memory／GPU allocationではない。JIT／GCを含み得る全sampleを保持し、除外や非報告warmupをしない。stageはground後のprocess warmを共有する。この64 sampleのp95を一般のtail latency保証にしない。

実Console Loadは同じ固定frontend／shader／保存のWin32 Load actionから応答完了までで、wire／GPU Capture／Refresh等を含む外側区間。Sample両Runtimeと生成SDK8 CoreCLRを測る。変更前1回と変更後3回の中央値は、一般cold／warm統一実験、安定64Hz、FPS、長期・別sceneの性能保証ではない。

## 保存した確認入口

`eng/verify-physics-controller-proof.ps1`は外側`artifacts/physics-next/verify-controller-proof-draft.ps1`とbyte-identicalで、SHA256 `ebd0b21e8cadc8dd2e964f92c2845c67d7b8d4bf29478448dba795b67d1f6950`。**受入済み変更前source checkoutと工程2の固定製品／reportを用意する比較helper**であり、現在の変更後checkoutへ盲再実行する入口ではない。

helperはbaseline source／lock／frontend／shader／SDK製品／公開open reportを照合し、focused testを両phaseへ適用する。全before受入後に`DraftSourceRoot`の2 Capsule sourceを`SourceRoot`へ**意図的に適用**し、afterを私有Build・測定する。SourceRootを修正するこの比較操作は明示した独立before checkoutに限定する。missing baseline・不一致・failedで停止し、原本を保持する。自動retry／golden採用／部分成功継承は行わない。

```powershell
# BEFORE sourceと受入済み製品が揃った独立checkoutを指定する。現在のafter checkoutでは実行しない。
<saved-helper>/verify-physics-controller-proof.ps1 `
  -SourceRoot <accepted-before-checkout> `
  -BaselineRunDirectory <accepted-integrated-controller-v2> `
  -ProjectOpenReport <accepted-integrated-controller-open-v1/report.json> `
  -FixedSave <fixed-user.devhost> `
  -DraftSourceRoot <owned-candidate-source-root> `
  -OperationsProject <owned-operations-probe.csproj> `
  -OutputDirectory <accepted-before-checkout/artifacts/new-proof-run>
```

通常操作Probeは`tests/Engine.Physics.ControllerOperations.Probe`へ移設した。`Program.cs`は計測済みdraftと同一、SHA256 `8521ec6a8cdf323bd52ed03e5059ab93869cf7d76b12f03baf72cf988b1e2efe`。csprojは既定`EngineSourceRoot`だけ`../worktree`→`../..`へ変更した。restoreとbuild双方の明示`EngineSourceRoot`／import指定は維持する。**移設project／helperをこの配置からBuild・実行した受入ではない**。元の計測原本と移設後の説明・path変更を区別する。

旧全suite、dynamic push／回転床／Joint混在、ARM64／他Target、長期・大規模性能、G5／fresh clone／CI／正式Alpha保存点は今回追加認証しない。
