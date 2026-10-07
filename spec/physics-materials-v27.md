# 物理Material v27

Collider単位の静止摩擦・動摩擦・反発係数を、決定論的Rigid接触に設定する。W37の反発・W38の摩擦／warm、W43のController、W44の完全保存／寿命、W47の制作Labに対応するテスト制作向け契約。

## 公開C#

```csharp
const long S = Fix64.Scale;
var rubber = new PhysicsMaterial(S / 2, S / 4, S / 2,
    PhysicsMaterialCombine.Maximum, PhysicsMaterialCombine.Maximum);
var world = new RigidDynamicsWorld(bodies, planes, settings,
    materials: [new ColliderMaterialBinding(floorId, rubber)]);
PhysicsMaterial effective = world.ResolveContactMaterial(bodyId, floorId);
PhysicsMaterial? authored = world.MaterialFor(floorId);
```

すべてQ32.32 raw整数。静止／動摩擦は0〜2、静止≧動、反発は0〜1。enumはAverage／Minimum／Multiply／Maximum。境界外・未知ID・重複ID・未知enumを具体拒否する。返されるbinding配列とSnapshotはコピー。

`materials: null` は旧numeric profile。`materials: []` は上書き0件の明示Material27 profile。未指定Colliderの `MaterialFor` はnullで、WorldのFrictionRawを静止／動両方、RestitutionRawを反発、Averageをcombineとして継承する。双方未指定の接触は従来の演算経路を維持する。

2つのMaterialについて摩擦／反発のcombineを独立に選ぶ。両者が異なる指定の場合は上記enum順の大きい方を採用する。AverageとMultiplyはnearest-evenで丸める。Multiplyの摩擦積は2へ飽和する（2×2の4は2）。反発積は1以下。交換順で結果は変わらない。

## 接触応答

法線Impulseには合成した反発、接線Impulseには合成した摩擦を使う。全累積接線Impulseの無拘束proposalが静止円錐に収まる場合はstick、超える場合は動摩擦円錐へclipする。隠れたslip状態は持たない。warm cacheは静止円錐上限で検査し、現在proposalを再評価する。

通常接触、sphere／shape／Mesh CCD、Joint付きCCDとController投影batchの行別接触へ接続する。Meshは全triangle、Compoundは全childが親Colliderの同じMaterialを使う。RigidContactWorldの旧frictionless契約は別。v19安定化は従来の反発0制限を維持し、非zero反発のbindingを具体拒否する。

直立kinematic Controllerの作者入力・幾何carryは既存の移動契約を維持する。MaterialはRigid接触Impulseに作用し、歩行速度や作者inputを自動で氷上移動へ変換しない。

## 実行中編集・所有者

```csharp
var candidate = world.WithMaterialChanges([
    new ColliderMaterialChange(floorId, null, rubber)
]);
session.QueueEditMaterial(fullHandle, expected: null, replacement: rubber);
```

Worldは同Tickの独立CAS候補を作り、元Worldを変更しない。SessionはUUIDに対応する完全ECS handleと現在のnullable authored値をqueue時・FIFO適用時に再確認する。nullのReplacementで継承へ戻る。1寿命につきMaterial編集の保留は1件、既存構造FIFO64内。生成時の追加payloadは既存契約を維持し、生成成功後のfullhandleへMaterialを編集する。

係数の実変更では当該Colliderを含むcontact cacheだけを破棄し、実接触／Joint隣接のDynamic Islandをwakeする。無関係warm／Sleep、Joint warm、pose／速度／角運動量／Tick／target／triggerを維持する。真のno-opは完全bytesを維持。Body／Plane／Mesh削除でbindingを消し、同ID再生成へ引き継がない。Shape CASやJoint変更では現存bindingを保持する。

MutableRigidSessionのRIGSES27、CoupledControllerSessionのCPLSES27で保留Material、全Actor input、床plan、ImpulseとRNGを所有する。late数値／ECS／保存失敗では全候補を破棄し、旧Worldと保留入力を保持する。Restoreは同初期lineage・同profile内でMaterialも巻き戻す。

## Game／Lab／SDK Console

`PhysicsControllerProfile.Material27` はCoupled26の固定roster・世界XYZ回転床・Dynamic支持を継承する明示profile。Game `PHYCGM27`、Lab `PHYLAB27`、Runner wire `physics-controller-material27-v1`、SDK9の27pairを使う。旧26以下を暗黙昇格せず、封筒とnested ownerのprofile一致を検査する。

```csharp
var game = new PhysicsControllerGame(PhysicsControllerProfile.Material27);
var command = game.MaterialEditCommand(entity, rubber);
// CASを明示する場合
var exact = PhysicsControllerGame.MaterialEditCommand(entity, handle, expected, replacement);
```

命令は `material-edit UUID index generation expected replacement`。descriptorは `inherit` または `staticRaw,dynamicRaw,restitutionRaw,FrictionCombine,RestitutionCombine` のcanonical文字列。小数や未知表記を受理しない。Inspectでowned Colliderのauthored／effectiveMaterial、profile／contract、pendingMaterial編集を確認する。

Consoleは選択Body／Terrain、Labは選択Actorの支持体にIce／Grip／Bounce／Resetを設定する。Labで支持がない場合は既存Dynamic支持候補、kin床、terrainの順で対象を選び、HUDへIDとfullhandleを示す。対象がなければ具体拒否。Material編集は次Tickで反映され、Save／Load／Replay／Method Reload／Restartへ含まれる。既定直近1秒の完全checkpoint＋lossless入力suffixと、ログlevelの独立性を維持する。

## 範囲

異方性・転がり摩擦・接触粘性・速度依存係数・Compound child／Mesh triangleごとのMaterial・外部Material asset参照・自動Controller氷上移動は未実装。NativeAOT全制作・他CPU／Target・長期64Hz・全旧回帰／出荷受入は今回の対象確認とは別。
