# Navigation / NPC v1

G6のWindows向け共通部品。固定Q32.32の位置・速度・時間を使い、描画floatからsimulationへの暗黙変換をしない。既存Physics Query、GameplayEventEntity、GameplayEventの契約を再利用する。

- immutable `NavigationGraph`：最大4096node／32768有向edge。GridはXZ・4近傍、blocked cellと正の進入cost。Waypointは明示有向edge。A*はGrid Manhattan／Waypoint zero heuristic、同値はh→node ID、隣接ID順で決定。探索予算切れと到達不能を区別し、部分経路を成功扱いしない。
- `NavigationAgent`：node間の直線移動、Pause／Resume、途中での移動指示は現在edgeを完走してから新経路へ。失敗した指示は旧経路保持。速度0〜32m/s、1step 0〜0.25秒。Navmesh、動的障害物、agent間回避、物理Character／Jump／Slope／Stepは対象外。Gridのblockedは作者がagent半径と壁の余裕を含めて設定する。
- `NpcPerception`：距離64m以下、固定dotによる視野、現在worldのRaycast遮蔽。候補最大128・音刺激64、可視優先→距離→UUID→世代で選択。音は明示の1step刺激、減衰／伝播や実audioの自動検出はしない。source／target collider除外は呼出側が明示する。
- `NpcController`：Patrol／Chase／Flee／Investigate／Attack／Blocked／Idle。現時点で可視の対象だけAttack可能、消失後は期限付きの最終位置へInvestigateする。Flee dispositionは記憶期間中も最後の脅威位置から逃げる。攻撃はcooldown付きの`npc.attack` GameplayEventであり、Hitbox／Projectile／Damage適用は呼出側へ渡す。TargetのUUID＋任意世代handleを保持するがWorldへのmutation capabilityにしない。
- agentとNPCの保存はversion magic・定義hash・SHA256を持つbounded binary。候補を全検査してから公開し、不正保存／設定違いで旧状態を変えない。保存はNav/NPC状態のみであり全game checkpointではない。復元時に攻撃eventを再発行しない。

公開API・独立DLL使用例・CPU／実Window両runtimeの結果は[専用進捗](../plans/instant-game-navigation-npc-progress.md)へ記録した。SDK template／Web、Combat／Spawn／Inventory／DialogueなどG6残務は別工程。

## 最小使用例

```csharp
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay.Scene;

var graph = NavigationGraph.Grid(8, 8, Fix64.One, blocked: [18, 26, 34]);
var agent = new NavigationAgent(graph, 0, Fix64.FromInt64(3));
var command = agent.MoveTo(63);
if (command.Status == NavigationPathStatus.Complete)
    agent.Advance(Fix64.Parse("0.1"));
var fixedPosition = agent.Position; // PhysicsPresentation等で描画へ一方向変換
var checkpoint = agent.Save();
agent.Restore(checkpoint);
```

NPCは`new NpcController(graph,start,source,settings,patrolNodes)`を作り、現在のtarget候補から`NpcPerception.Observe(...)`を呼ぶ。その返値を`Update(dt, observation)`へ渡す。`Frame.Events`は当stepの攻撃要求だけを含む。`GameplayEventBatch`へ渡せる同じ型だが、自動的なDamage適用はない。復元後／停止中／dt=0の更新には新しいeventを出さない。攻撃間隔より大きいdtでも1step最大1requestとする。

Worldへの効果を適用する側は、候補の現在性とevent recipientの寿命を確認する。既存Sessionなら`GameplayEventEntity.IsCurrent(session)`を使える。保存した記憶identityを、復元後の別Worldへのmutation capabilityとして使用しない。

Gridは有限・immutable。再構築した異なるgraphへ旧snapshotを復元できない。探索は同期で最大4096nodeまで、Waypointは一般costのためzero heuristic。辺の連続空間安全性・可動障害物への追従・回避・physics移動との同期は作者が担当する。Fleeは到達可能node中の脅威からの距離最大点を選ぶ簡易方式で、途中の脅威回避や複数脅威の最適化はしない。

Snapshotは`NAVAG001`／`NPCBR001`、SHA256は破損検出であり署名ではない。Npcの定義hashにはGraph／Source identity／Settings／巡回点を含む。保存するのは移動経路・区間進捗・pause、tick／状態／巡回index／cooldown／最後のtargetと記憶残秒。現在の可視／音の観測flag・eventは再入力が必要。単一writer threadを跨ぐagent／NPCの操作は拒否する。

例と入口：`examples/NavigationNpcStarter`（DLL参照のみ・Engine source Compileなし）。実WindowはPrimitive NPC2体、360度の距離sensor＋Raycast遮蔽、音、巡回点と経路を表示する。方向付きFOVはCPU例で確認する。F5／F9はNPC2体の状態のみで、targetの選択・攻撃要求のHUD累計・Cameraは含めない。

```powershell
pwsh -File eng/play-navigation-npc.ps1
pwsh -File eng/play-navigation-npc.ps1 -Runtime NativeAOT
# 再検証は eng/verify-navigation-npc.ps1 と eng/verify-navigation-npc-window.ps1
# EngineProductRoot・ShadersRoot・存在しないOutputDirectoryを明示する
```
