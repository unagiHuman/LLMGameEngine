# Controllerのowned copy・現在状態証明とLoad計測 v1

2026-10-05、ユーザーの「約90秒かかるLoad応答の改善」に対応する実装契約と計測手順。[Session v15](physics-mutable-controller-v15.md)、[Game／Lab／SDK8契約](physics-mutable-controller-development-v1.md)、[既存の応答観測](../plans/physics-mutable-controller-development-progress.md)の後続である。原104週W43〜47のうち、現在状態証明の重複削減と決定性回帰に限定する。この文書は実測値の受入を示さず、結果・失敗原本・検証範囲は進捗資料とraw reportで扱う。

## 実装境界

対象はWindows x64のsingle-thread Controller profile。唯一の持続するPhysics権威はRIGSES14を所有する `MutableControllerSession` のままで、Body／ECS／FIFOの参照共有や一般COWを追加しない。Gameのprivate Forkは `MutableControllerSession.Load(currentBytes)` から既存の安全な `Session.Fork()` へ接続する。Hostのowned copyの同値検査、Game自身の実行候補、外部Loadの全履歴検査を維持する。

この契約に対応する4 production sourceのSHA256は次のとおり。診断frontend・Probe・検証helperの入力固定は別途記録する。

|Source|SHA256|
|---|---|
|[MutableControllerSession.cs](../src/Engine.Physics.Session/MutableControllerSession.cs)|`4b4c00f1c9133ffb81e71cfb3176f60f34b62b9be52fefe4b20c413c3e04f0d7`|
|[MutableControllerSnapshot.cs](../src/Engine.Physics.Session/MutableControllerSnapshot.cs)|`d55b61a59275da8983f81249e95cfb34e76d2a3a94087ca5ae5e343651af005c`|
|[MutableControllerGame.cs](../src/Samples.PhysicsMutableController/MutableControllerGame.cs)|`2744e221a1f2ec7c40d0a18981cc05f31f03831572665c26b5b057c235503205`|
|[CapsuleControllerWorld.cs](../src/Engine.Physics/CapsuleControllerWorld.cs)|`6c1978578a9c2cf2a304fa5239a4be82a1f163808efd9dde5bdfe0cd0e97d5de`|

## 受理済みownerのForkと保存

`MutableControllerSession.Fork()` のprivate constructorは、既に受理したそのSession objectだけを入力にする。nested `MutableRigidSession.Load(_session.Save())` は残し、数値World、ECS allocator／generation、RNG、構造FIFO、raw cacheを独立所有する。ControllerのSettings／State／支持witnessは値としてcopyし、lineageとpending target owner配列はcloneする。busy中のForkは拒否する。

完全MUTCTL15と幾何依存の受理済みbyte配列は、private内部で変更せず、Fork間で共有できる。成功した候補は新しい配列を作って交換するため、片方のmutationや失敗が他方の配列を変更しない。公開 `Save()` は完全MUTCTL15配列のcopyを返し、作者に内部配列や証明を渡さない。公開World／Session／ObservationのcopyとGame tape／command argumentsの隔離も維持する。

公開constructor、外部Load、Step、Restoreのprivate候補はfull validationを通り、完全canonical encodeを成功させてから受理済みcacheを持つ。Save時の同一状態の再検査は、この成功済み完全bytesのcopyへ置き換える。外部bytesをcacheへ直接採用せず、外部Loadでは従来writerによる再encodeと全bytes比較を行う。

## Editで再利用できる幾何証明

private Edit候補は、受理済みownerからSettings／State／pinned UUID・完全handle／lineage／Ground・StepTargetを固定copyする。現在の入力、構造FIFO、RNG、未来terrain targetの更新は、現在の姿勢や支持地形を適用前に動かさない。ただしtyped Editの現在の実装だけに依存せず、次の依存byte列を候補ごとに作る。

1. 独立した `Session.Physics` copyのpending kinematic targetsを空にし、完全数値 `Save()` を保存する。target setterはpending配列だけを交換する。現在のBody、pose／velocity／geometry、Plane／Mesh、filter、cache、Tick、World settings等は全て比較対象に残る。
2. PhysicsBindingsをUUID順に並べ、全bindingのUUID・slot／generation・ColliderIdを保存する。数値定義が同じでも寿命が違う場合は一致しない。
3. 上記のlengthと全bytesを、同じownerに結合したprivate受理済み依存cacheと完全比較する。

一致した場合に限り、現在幾何への `CapsuleControllerWorld.Resume` を再実行せず、元ownerの成功した証明を再利用する。不一致なら従来のfull Resumeへ戻る。単なるTick、ColliderId、定義hash、作者の指定値によるcache hitにはしない。

どちらの経路でもpinned owner、authoring profile、全Controller FIFO command、支持witness、terrain targetの完全ownerと対応数を毎回検査する。新しいpending inputも毎回値検査する。`CapsuleControllerWorld.ValidateInput` はY=0、X／Zの既存範囲と既存診断を返す公開の純粋validatorであり、World／State／ownerの証明を作らない。terrain targetの位置・姿勢・数量・owner・actor target禁止とcanonical保存も検査する。

入力やFIFOの受付に成功しても、将来の地形編集を適用済みとは扱わない。実StepではFIFO適用、完全寿命変更の判定、同raw別寿命を含む再probe、旧段差証明解除、当TickのController移動、pose mirror／ECS Systems、完全保存後の交換を維持する。

## 外部境界・失敗保持

外部MUTCTL15 Load、公開 `CapsuleControllerWorld.Resume`、Restore、実Step、公開Game Session getterはfull geometry検査を維持する。段差Origin／Targetの証明、Ground照合、速度とdisplacement、clearance、actor profileを外部データだけで省略できない。Capsule Stepの開始・終了検査、`WithTopologyChanges`、当Tickのcast／slide／carry／着地判定も今回変更しない。

`MUTCTL15` v15、`RIGSES14` v14、`MUTCGM01` v1、`DEVHOST1` v1のwriter順序、fingerprint、保存bytes、上限、契約IDを変更しない。private cacheは保存もSimulation状態も構成しない。`LoadTrusted`、公開skip引数、外部発行可能なproof tokenは追加しない。

Edit／Step／Restoreは独立候補の全検査と完全encodeが終わった後だけ、nested Session、State／input、支持／target、完全保存cache、幾何依存cacheを一括交換する。入力範囲、stale owner、重複FIFO、重なり、後段System／logic、保存失敗では前ownerの完全bytes・pending・RNG・支持を保持し、修正retryを可能にする。既存のConsole checkpoint／Capture候補の保持と、不確実な適用時のpoisonは継続する。single-threadと既存busy guardの範囲であり、複数threadからの同時操作を認証しない。

## 固定入力と計測区間

計測入力は旧Consoleの段差途中保存 `user.devhost`。109,820bytes、Tick228、1 branch・457 commands、Revision457／SimEpoch1、default logic `checked(stateRaw + deltaRaw);` を固定する。

|固定物|SHA256|
|---|---|
|完全DEVHOST1|`50d9f8b1c82817b4ad9e85134ab76281ce3c2d436d749138743782106d25c9d3`|
|保存内default logicのUTF-8 source|`83b8ba333628d6c91a5edef534297c9709e3b2dd5e95918b808157a3bfbe066d`|

CPU Probeは新規初期fixtureだけをwarmupし、長い計測入力のunreported replayをwarmupにはしない。`strict-game-load` はMUTCGM01のstrict FromSaveから完全Saveまで、`strict-host-load` はDEVHOST1のcurrent Game、各branch InitialGame、active command replay、canonical検査と完全SaveまでをStopwatchで測る。owned Game Fork／Session Fork／Session Saveは別区間で測る。各区間のelapsed、process全体のmanaged allocated bytes・GC差、PID、Runtime、入力と結果hashを保存する。allocator値はその区間のGC全体計数であり、特定メソッドだけのallocationとは扱わない。Build、GUI、wire、GPUはCPU区間に含めない。

実Console計測は可視Win32 Load buttonのClick開始から、作業完了後のRefresh／Pumpが返るまで。strict replay、binary transport、実Vulkan Capture、checkpoint、UI更新を含む外側応答であり、内部Loadだけの時間と分ける。起動／Buildと、破損Load拒否／修正retryは報告する時間区間から除く。各応答の完全保存・256×256 RGBAを照合し、正常Runner終了と資源回収も確認する。

比較はbeforeの最初の長いLoad 1回と、afterの3回のraw sampleおよびmedianを明示する。初回／繰返し、JIT／driver／OS cache、GCなどの条件が完全一致したcold／warm実験とは扱わない。CoreCLR／NativeAOTの実操作は直列に行い、固定shader製品と入力を用いる。少数sampleから一般的なp95／最大遅延、長期性能、FPS、別sceneの改善率は導かない。

## 再現入口と受入条件

`eng/verify-physics-controller-load.ps1` は検証用の独立したbefore入力コピーに置いて呼ぶ。このhelperはそのコピーの4 production sourceを候補へ交換するため、通常workspaceをbefore sourceの代わりに扱わない。before／afterのtimed frontendとshader製品は固定し、検証用source修正や継承結果がある場合は別source段階として記録する。

```powershell
# 独立したbefore入力コピー内のhelperを使用。候補と固定baselineは絶対pathで指定する。
eng/verify-physics-controller-load.ps1 `
  -CandidateSourceRoot <candidate-source-root> `
  -BaselineDirectory <fixed-baseline-root> `
  -OutputDirectory artifacts/controller-load/<new>

# 私有Build済みCPU Probe。CoreCLRはbundled dotnet、NativeAOTは生成exeを使う。
.tools/dotnet/dotnet.exe <probe.dll> `
  --save <fixed-user.devhost> --output <new-output> --iterations 3 --verify
```

受入では、前後の完全Game／MUTCTL15／DEVHOST1・画像一致、Sample両Runtimeと生成SDK8の実Console、mixed／stage各Runtimeの別PID128Tick再開を確認する。owned Forkの両方向変更、公開保存・nested Observationのalias、正しく再hashした不正geometry／owner／input／Game ledger／Host branch、後段失敗とretryを検査する。入力・製品・raw reportの前後hashを保持し、失敗runを成功へ混ぜない。通常の制作Consoleにはこれら計測用の内部cache詳細を表示しない。

外部LoadとReplayは全command履歴を再実行するため、履歴長に応じた仕事量が残る。現在状態の再利用による改善と、全履歴を検証しない別codecや履歴短縮を区別する。今回の契約はCapsuleの広範なproof最適化、一般並列ECS、dynamic push／回転床、ARM64／他Target、長時間、G5／全旧suite／Clone／CI／正式保存点の受入を追加しない。
