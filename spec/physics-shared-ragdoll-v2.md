# 共有Worldの部分ラグドール・ECS制作 v2

2026-10-08。床・普通のDynamic Box3個・15骨ラグドール1体を、単一の数値WorldとECSの所有pairで試す。テスト制作向け。[進捗・実測](../plans/physics-shared-ragdoll-progress.md)。既存の独立ラグドールは[RAGPOSE1](physics-ragdoll-authoring-v1.md)／[RAGGAME1](physics-ragdoll-development-v1.md)を維持する。

## 部分mappingと共通Tick

```csharp
var shared = RagdollPoseBridge.CreateSharedWorld(worldAtTickZero, recipe.BoneBindings);
shared.EnterPhysics(recipe.BindWorldBoneStates);
shared.Step(); // mapped骨とunmapped通常Bodyを同じWorldで一度だけ進める

using var jobs = new Engine.Core.Jobs.JobScheduler(4);
shared.StepJobs(jobs);
```

明示した共有World版だけが、骨に対応しないDynamic Bodyを許可する。mapは最大32骨、一つの親tree、Bodyとの一対一対応で固定する。全Colliderの数値authoring・範囲・接触／Joint残差は既存の検査を使う。初回WorldはTick0、対応形状はSphere／Box／Capsule、通常discreteのBallSocket／Hinge、Plane／Static primitive／Material。既存のJoint位置64 profileも使える。CCD／Mesh／Sleep／Kinematic／安定化／高度Joint等を暗黙に対応させない。

共有版のAnimation／Physics／Recoveryは表示Poseのmodeで、どのmodeでも`Step`は共通Worldを一度だけ進める。Animationでも数値Bodyは引き続きDynamicであり、animationがColliderをkinematic制御するものではない。Recoveryの表示sourceは開始時の固定骨Poseで、数値Colliderは動き続ける。Blend／Animation復帰は表示の補間であり、立ち上がりAIや物理的なget-upではない。

Animationから再びEnterPhysicsを選ぶと、mapped Bodyだけに固定骨Pose・骨原点速度からCOM速度／角運動量を転送する。共通Tick、unmapped Bodyの現在Pose／v／L、無関係な接触／Joint warm stateを保持する。mapped endpointに関係するwarmだけcoldにし、SimulationGenerationを増やす。初期Joint残差と全候補検査が通る前に公開しない。別Bodyが転送先を塞ぐ配置などは、具体Sceneで接触解決できる条件を選ぶ。

共有保存は`RAGSHR01`。prototype、完全warm World、subset、Instance／世代／mode、animationとRecovery source／target／weightを現在状態として保存する。最大4MiB、既存`RAGPOSE1`と異なるfingerprintで明示判別する。旧constructorの全Dynamic coverageと旧保存bytesは維持する。

## ECSとの所有pair

`RagdollEcsSession(sharedBridge, roots, extraSchemas, systems, seed)`は全Colliderを固定Entityへ対応させる。`Step`／`StepJobs`は物理を一度進め、全Body Poseを一括mirrorし、ECS Systemを実行した後に完全pairを公開する。後段ECS失敗でも、物理・allocator／RNG／FIFO・入力ownerを含む元Stateを保持する。mode変更も同Tickの私有pairで行う。

```csharp
var tickZeroBridge = RagdollPoseBridge.CreateSharedWorld(worldAtTickZero, recipe.BoneBindings);
var owner = new RagdollEcsSession(tickZeroBridge, allColliderBindings, extraSchemas, systems);
owner.StepJobs(jobs, impulses: inputs, systems: invocations);
var boneEntities = owner.Query(RagdollEcsSession.BoneBindingComponentId);
byte[] saved = owner.Save();
var resumed = RagdollEcsSession.Load(saved);
```

骨Entityには通常の公開ComponentとしてBone ID／親／InstanceとBody-local骨Poseを持つ。Binding／Pose／BoneBindingと固定root topologyはownerが保護し、ゲームSystemは別Componentを宣言したReads／Writesで更新する。Queryは骨subsetを発見でき、普通の箱は同じPose schemaを使う。`RAGECS01`は完全橋・ECS・全root対応を保存し、Load時にも保護Component、固定root、保留命令、全Pose・clockとcanonical bytesを検査する。

`EcsWorld.SetComponents`は既存Componentを一括置換し、全candidateの検査・公開を一度行う。同じfullhandle／Componentの重複更新は拒否し、途中失敗は全保持する。`EcsWorld.Fork`／`RigidDynamicsWorld.Fork`／`RagdollPoseBridge.Fork`は受理済みの私有状態を独立copyし、保存→decodeの重複を避ける。immutableな定義のみ共有する。外部保存のLoad検査を省略する入口ではない。

Jobsは[既存の明示Island経路](physics-island-jobs-v1.md)を使う。今回の15骨Joint位置解決は逐次で、普通の箱などの独立速度成分と独立ECS Systemをworkerへ渡す。全Sceneの高速化率をworker数から推定しない。

## Game／Lab／Consoleでの試用

```csharp
var game = new Samples.PhysicsController.RagdollGame(mixed: true);
game.UseJobs(jobs); // 呼出側が所有。worker数は保存authorityへ含めない
game.Execute(new("ragdoll-physics", []), static (s,d) => checked(s+d));
game.Execute(new("box-hit", []), static (s,d) => checked(s+d));
game.Execute(new("step", ["32"]), static (s,d) => checked(s+d));
```

mixed profileは`physics-ragdoll-mixed-v1`。床と3箱・固定骨recipe、重力−2m/s²と摩擦1/2を使う。`box-hit`は箱1、`ragdoll-hit`は骨盤へ次のTickのImpulseを保留する。Physics表示modeに限り、同Bodyの二重保留は拒否する。pendingは保存して、正常Stepで一度だけ消費する。Stepは1〜64 Tick、通常の一秒／64操作でhost履歴をrebaseする。

`RAGGAME2`はGame時計／Score／command checkpoint、完全ECS pair、箱と骨の接触累計、保留Impulseを保存する。`PHYLABR2`はさらにpauseと選択骨を持つ。旧profile／codecとの混同を拒否し、worker pool・thread・派生Solver statsは保存しない。

LabではPhysics、Hit ragdoll、Launch box、Step／Step x32、Recovery、Blend、Animation、Save／Load／Inspectを使う。Consoleは同じGame命令と完全checkpointから試せる。混在SceneのUIは再利用pool4 workerを外側で所有し、Fork／Load後も実行policyを引き継ぐ。通常CloseでpoolをDisposeする。

```powershell
# 必要なCPU受入。私有Buildを最後に削除する。
pwsh -File eng/verify-ragdoll-mixed.ps1

# 混在Console。既定ログはtest、試遊ならplay。
pwsh -File eng/engine.ps1 physics console --profile ragdoll-mixed --log-level play --output artifacts/mixed-play-new

# Build済みLabで混在Sceneを表示する。
.tools/dotnet/dotnet.exe <Lab.dll> --ragdoll-mixed-show --shaders <fixed-shaders> --log-level play --output artifacts/mixed-lab-new
```

肌は固定骨からの一方向CPU skin、箱は数値Poseからの公開Forward instanceで、描画floatを物理へ戻さない。表示Poseとnumeric Colliderが異なるRecovery／AnimationではHUD／Inspectのmodeと物理値を分けて読む。通常利用のログはtest／playの既存上限を使い、毎Tickの完全履歴を要求しない。
