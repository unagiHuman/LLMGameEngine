# 一般ECS・SDK Console / Reloadの接続

2026-10-04「一般ECSとSDKのConsole／Reload接続」。事前契約は[physics-ecs-development-v1](../spec/physics-ecs-development-v1.md)。原長期計画§8/9/11/15とW44〜47の接続を進める。Windows x64先行、既存の物理分岐で作業する。

## 実装

`Engine.Simulation`にHost所有のschema別Component storage、安定ComponentId/FieldId、複数Component、UUID順Query、slot/generation・最小free再利用、FIFO構造コマンド、宣言Reads/Writes付きSystem、整数RNG/cursorと完全Snapshotを追加。最大256 Entity/16 schema/16 fields/16 systems/1024 pending。旧Motion Worldは独立して維持する。

`EcsPhysicsSession`はTick0のPhysicsSessionから固定rootを登録し、任意保存Tickから再開する。pinned Binding/Poseは物理から更新し、非physics EntityとゲームComponentを編集する。入力保留の同Tick同期と、物理Step後のTick+1更新を区別する。LoadではPose鏡像、登録、allocator、RNG、pendingを含む全状態を検査する。Bodyの動的登録・削除はこのprofileの範囲外。

`Engine.Development`はgame owner/opaque完全Save/readonly Entity・Field情報と、旧GravityGate DTOから独立したDPDEV002を公開する。DEVHOST1は現在game、code別branch開始Save、全command/source、RunMode/Revision/SimEpochを所有する。Replayは現在branch。旧branchの初期Saveも外部Loadでcodec/canonical検査する。Frameには完全checkpointの小さいcommitmentを渡し、別raw全Saveへ結合する。

Physics Walkは旧PHYWALK1とECSPHY11の両物理Saveを完全一致させてPWECDEV1へ保存する。WalkScore/WalkLabel、保留Field編集のoverlay、RNG、Entity構造操作をゲーム側で定義した。内部コピーは受理済みStateの所有Fork、外部Loadは完全journal replayを維持する。

新ConsoleはEntity/Fieldの汎用一覧、Field編集、移動/Jump/Floor、構造操作、Step/Play、Save/Load/Replay/Reset、Method/Build Reload/Restartを実Win32 controlsとVulkan readback表示に接続する。CoreCLRは同PID/MVIDの実Method delta、NativeAOTは実publishと別PID候補。pauseした旧Runnerを保持し、候補の全Game bytes・画像・実product hash/Runtimeを確認して採用し、旧Runnerを退役する。コード適用が不確実、または適用後publish失敗ならRunnerをpoisonして再利用を拒否する。

## 公開ECS APIの最小例

schemaと安定IDはゲーム側で定義する。値はHost所有のprimitiveデータで、任意のC# objectやReload対象Typeを保存しない。

```csharp
using Engine.Contracts;
using Engine.Simulation;

var scoreId = ComponentId.Parse("60000000-0000-4000-8000-000000000001");
var valueId = FieldId.Parse("61000000-0000-4000-8000-000000000001");
var score = new EcsComponentSchema(scoreId, "score", 1,
    [new(valueId, "value", EcsValueKind.Int64, EcsValue.FromInt64(0), 0, 100000)]);
var world = new EcsWorld([score], seed: 7);
var actor = EntityId.Parse("62000000-0000-4000-8000-000000000001");
var handle = world.Create(new(actor, "Actor", [score.DefaultComponent()]));
world.QueueSet(handle, new(scoreId, [new(valueId, EcsValue.FromInt64(10))]));
world.Step(); // FIFOの保留変更を適用してTickを進める。
var entities = world.Query(scoreId); // Entity UUID順、返却値は所有copy。
byte[] complete = world.Save();
var restored = EcsWorld.Load(complete); // allocator/pending/RNG/schemaも復元。
```

複数Componentは`EcsEntityDefinition.Components`へ追加し、`Query(scoreId, labelId)`で共通Entityを取得する。Systemは`EcsSystemDefinition`のReads/Writes/UsesRandom/AllowsStructureを宣言し、`Step`ごとに`EcsSystemInvocation`を渡す。Physics接続では`EcsPhysicsSession.Queue*`を使う。`World`/`Physics` getterの返却copyを変更してもadapterへ反映されない。ゲーム側の実例は[DevelopmentEcsGame](../src/Samples.PhysicsWalk/DevelopmentEcsGame.cs)、所有・拒否の実行例は[EcsChecks](../src/Engine.Physics.Probe/EcsChecks.cs)。

## 起動

```powershell
eng/engine.ps1 physics console --output artifacts/physics-ecs-dev/my-console
eng/engine.ps1 physics console --output artifacts/physics-ecs-dev/my-native-console --runtime NativeAOT
eng/engine.ps1 project create --template PhysicsWalkDevelopment --name MyEcsWalk --path games/MyEcsWalk
eng/engine.ps1 project open --path games/MyEcsWalk
eng/engine.ps1 project open --path games/MyEcsWalk --runtime NativeAOT --save <console-output>/user.devhost
eng/engine.ps1 project open --path src/Samples.PhysicsWalk/Samples.PhysicsWalk.csproj --console
eng/verify-physics-development.ps1 -OutputDirectory <new-directory> -Gpu
```

SDK v4の`physics-walk-v2`を明示的に選ぶ。旧PhysicsWalk/schema3とGravityGate/schema2は残す。`user.devhost`はSave操作、`final.devhost`は正常Close時、各Runnerの`last-checkpoint.devhost`はack前の完全Checkpoint。ConsoleはCoreCLR host、game Runtimeを切り替える。

構造とField編集は次Stepで適用する。入力は整数raw値を使い、移動ボタンはS/64、controller入力上限はS/32。任意commandはJSON string array、例は`["input","67108864","0","0","false"]`。コード更新の数値ABIは`public static long ReloadGameplay.Step(long stateRaw, long deltaRaw)`。このprofileは任意layout migrationやC#全体の決定性証明を提供しない。

## 検証と制約

2026-10-05（日本時間）、[最終の限定集計](../artifacts/physics-ecs-dev/integration-summary-20261004-v1/report.json)がpassed。事前Build済みv6のSample/SDK × CoreCLR/NativeAOTと、独立出力のCPU/Console/CLI証拠を結合した。元の逐次wrapperは各mainのexit0後に意図して中断し、wrapper全工程成功とは扱わない。内部Replayにも開始Stateの所有copyを使い、外部Loadでは全旧branchのcodec検査を維持する。

|検証|確定結果|
|---|---|
|一般ECS/Physics adapter|両Runtime各341検査・163 payload行一致。各別PIDの128行suffix/最終完全Save一致|
|開発境界・所有・poison・保存/wire拒否|両Runtime各217検査・221 payload行一致。実IL/GPUは下のConsoleで別に確認|
|Sample/SDKのgame CPU|4ケース各1,229検査・340行/169,111,859bytes全一致|
|通常入力・段差途中の独立PID再開|8ケース各415検査/128Tick。各全State・接触event・最終Save一致。通常は保留入力/RNG/構造変更、段差はTick165途中からTick293へ復元|
|旧PHYWALK1回帰|4ケース各448検査・433行/17,500,013bytes。旧SHA `09a4244d182a310fc891392e6745e2c0a50f0b128e5b41c3fd8344628d249f7c`維持|
|実Win32 Console/Vulkan readback|4ケース各22検査/28 controls、最終全DEVHOST1/PNG一致。正常14 Runnerは各Created89/Destroyed89/live0/allocation0、CoreCLR module正常unload|
|生成SDK v4の実CLI open|両game Runtimeで保留29,188bytesを復元、CLI終了後の可視Console存続、正常close/exit0と全保存一致、各Renderer正常回収|

game CPUは各ケース1,229＋415＋415＋448＝2,507検査。集計の51全byte比較は1,159,805,638比較対象bytesで一致。game状態列SHAは `8ea12c116519ec5197fd5cc05ec483e194b769d34dfa427c557cf40b66acb0b4`。4ケースのpayload SHAも `6ce60dec6f8968ae1858b59545eacd54e5e929bc6188ea8df400b41899369c77`で一致した。これらの件数は各証拠の限定Scopeで、性能計測やG5全受入とは扱わない。

v6 private製品144fileは集計前後で変更0。今回の実装・契約・テンプレートを含む298入力もv6から変更0。全Source監査は485→498fileの共有編集/追加を検出したため`changed-not-certified`として原本を保持する。Rendering、GravityGate、既存Console GPU Pipeline probeの差を除いた対象数と元299内の差も記録し、全Source固定の保存点とは認証しない。SDK Nativeの候補Buildは変更中の描画依存を使用したため、Build入力と初期private製品を別に保存した。文書の結果追記はコード検証後の文書差分確認として分ける。

[実SDK v4 CLI起動](../artifacts/physics-ecs-dev/open-proof-20261004-v1/report.json)はCoreCLR/NativeAOT game両方で成功。独立binary RunnerでTick0の保留spawn/RNG/movement/Jump/floorを作成し、CLI `project open --save`で可視Consoleへ復元した。CLI終了後のHWND所有PID・存続と、事前にpinしたkernel handleのwait258→0/exit0、正常Close後の全DEVHOST1一致、Renderer Created89/Destroyed89/live0/allocation0を各Runtimeで確認。CoreCLR code moduleも正常unload。主runのSource-beforeと同じ485Sourceを前後照合し変更0。主CPU/GPU matrixとは別の起動証拠で、通常engine.ps1が使うCLI/launch/physics-console経路を事前Build済みCLIから呼んだ。

CPU main/suffixはBuild済みv6の製品を各process専用outputで並列実行する。物理・ECS・開発コードと製品を変更せず、Build/GPUはrootだけが逐次実行する。逐次verifierの未実行分を重複実行した成功とは数えない。最終集計は実際に完了した個別runを結合する。 保存済みcheckpointから独立suffixを先行実行する`parallel-early-v6`を追加。元mainのhandleは終了前にpinし、exit0/Report PID確認後だけ元の逐次helperをCIM identity照合して止める。元helperを全工程成功とは扱わず、専用outputの128Tick全State/event/finalと旧goldenを集計する。

可視ConsoleはSample/SDK v4 × CoreCLR/NativeAOTの4ケースとも各22検査/28 controlsを確認。実Method更新、実Native publish/new PID、保留状態のrestart、失敗Build→修正Buildの再試行、破損Load拒否、最終全DEVHOST1/PNG一致を含む。正常14 Runnerは各Renderer Created89/Destroyed89/live0/allocation0、CoreCLRのcode moduleもunloadした。[初回matrix](../artifacts/physics-ecs-dev/parallel-v6/console-summary.json)はSDK Native再Build中の共有描画編集で`MaterialProgramBinding.Shadows`未定義となりfailed。原本を保持し、タスクコードを変更せず[新しい出力先の再検証](../artifacts/physics-ecs-dev/parallel-v6/console-retry-reviewed.json)で機能と全bytes比較が成功した。再検証の全Source監査も並行GravityGate Presentation編集を検出してfailedとして保持する。PhysicsWalk候補のproject参照にGravityGateは含まれない。再検証の時点では描画/GravityGateを除く299 Sourceがv6・前後で変更0。その後、並行する旧Console GPU Pipeline検査の`DevelopmentPipelineProbe.cs`変更を検出したため、最終時点の299全固定とは扱わない。[299内の差分原本](../artifacts/physics-ecs-dev/parallel-v6/legacy-console-source-change.json)を残し、この既存probeを除く298入力を別に照合する。新PhysicsDevelopmentはこの旧probeを参照せず、private検証製品も変更していない。初期private製品と候補Build入力を保存し、全490 Source固定の単一保存点とは認証しない。

integration-v2は全Build成功後、ECS resume fixtureの期待TSVがCRLF、再開出力がLFという保存行終端の差で失敗した。128行の全State/base64は一致しており、期待writerを既存Probeと同じLFへ揃えた。game-cpu-v2は内部Replayが開始Stateを毎回外部codecへ渡して物理journalを重複実行していたため中断し、branch開始の所有copyへ修正した。両runの原本を保持する。

integration-v3はECS/境界Probeの両Runtimeが通った後、レビューでBuild失敗後の再試行が旧作業dirへ衝突する不具合を検出して中断した。Build専用attempt番号を導入し、実Win32 Buildボタンによる「失敗→修正→成功・新PID・完全game/画像保持」を追加した。game-cpu-v3も重複履歴検査の削減に伴い中断。現在gameのcodecを16Tick境界で検査し、全旧branchのcodecはcheckpoint/別PID開始/最終で全件検査する。

integration-v4は事前レビューでConsoleの入力列に差を検出して中断。Native Buildが送るpauseをCore Methodにも同じように与え、Revisionを含む全Stateを比較する。integration-v5は各16Tick branchの全prefixを毎Tick Replayしていた重複を削減するため中断。branch終了直前とpending/別PID開始/最終のReplayへまとめ、各128Tickの全Save・event・mirrorを維持する。また内部Forkの未使用初期Scene構築を所有copy constructorへ変更した。性能予算の変更や数値Solverの変更ではなく、外部codecは維持する。

失敗/未完了runは保持する。初回restoreは既定NuGet cacheで既存packageを見つけられずNU1801になり、workspaceの固定cacheとoffline sourceへ修正。初期ConsoleはEdit通知をbutton操作として扱って循環し、button click/selection通知に限定した。検査のField名がqualified名と合わなかった失敗も修正。game-cpu-v1は内部copyのstrict全journal再実行が過剰で中断し、所有Forkへ修正。integration-v1はPowerShell引数連結の括弧不足でCLI Restore前に失敗し、引数を修正した。

原W29〜48/G5、一般mutable物理topology、parallel/archetype/SIMD、任意schema/layout移行、SDKの任意game/Renderer拡張、他OS/ARM64、Console host NativeAOT、GPU直接Present・長期性能、全旧suite/fresh clone/CI/正式保存点は追加認証しない。旧4MiB JSONL契約は変更していない。新wireはmetadata512KiB/checkpoint64MiB/image256²×4/総66MiB。
