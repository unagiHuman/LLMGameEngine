# 明示Large共有Ragdoll・ECS v37

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の工程6.2。大規模Worldの一部Bodyを最大32骨へ対応させ、普通のBodyと一つのTickで進める。試用向けの容量接続であり、一般密接触や長期64Hzの保証ではない。実装・確認結果は[進捗](../plans/physics-large-world-progress.md)へ記録する。

## 明示入口と互換性

```csharp
var shared = RagdollPoseBridge.CreateLargeSharedWorld(worldAtTickZero, boneBindings);
var owner = new RagdollEcsSession(shared, allColliderBindings, extraSchemas, systems, seed);
owner.StepJobs(jobs);
byte[] bytes = owner.Save();
var resumed = RagdollEcsSession.Load(bytes);
```

新factoryはWorldのTest1024／Test4096を要求し、独立した大規模共有フラグを持つ。既存constructorと`CreateSharedWorld`の選択・旧保存bytesは維持する。旧factoryで既に受理される小さいLarge Worldも旧`RAGSHR01`のままとし、子Worldのprofileだけから新codecへ切り替えない。旧`RAGECS01`で既に受理される小さい新ECS子にも、新経路のprofile照合を後付けしない。

subset map、Instance、SimulationGeneration、Animation／Physics／Recovery、全Collider root、BoneBindingの保護、後段ECS失敗時の全pair保持は[共有World契約](physics-shared-ragdoll-v2.md)と同じ。対応する通常discrete Sphere／Box／Capsule、BallSocket／Hinge、Plane／Materialと明示Joint位置64を維持し、CCD／Sleep／Kinematic／Mesh／高度Joint等はこの入口で追加対応しない。

## 専用容量と保存

新Bridgeは`RAGSHR37`、新ECS所有pairは`RAGECS37`を使用する。profile、専用fingerprint、容量値、子profileと実長を厳密に照合し、外部Loadでは全canonical検査と再保存比較を行う。旧Bridge4MiB／旧ECS pair8MiB＋16KiBの上限を変更しない。

|容量|World Test1024|World Test4096|
|---|---:|---:|
|対応ECS profile／Entity・固定root上限|Test2048／2,048|Test8192／8,192|
|World子の最大bytes（Joint位置64 wrapper含む）|16MiB＋80bytes|同左|
|Bridge全体の最大bytes|32MiB＋64KiB|同左|
|ECS子の最大bytes|8MiB|16MiB|

Bridgeは完全prototypeと現在Worldの両方、bindings、animationとRecovery状態を保存する。pairは完全Bridge・ECS・全固定root対応を保存する。pairの最大長は専用headerとdigest、root40bytes×上限、BridgeとECSの各予算をchecked longで加算する。上限値が合法でも、同時に最大資産・extra component・warm／Triggerを収容できる保証ではなく、実長が予算を超えれば候補を拒否する。

新経路の初期root Entityは一括作成して公開を一度にする。通常Stepは従来のPose一括mirror、完全pair検査、ECS結果を維持する。Forkは独立した受理World／ECSと大規模フラグを継承し、Restoreは旧／新経路・profile・Instance・固定bindings・prototype等の不一致を公開前に拒否する。

Bridgeの`LargeSharedWorldEnabled`／`ScaleProfile`／`BodyCapacity`／`BoneCapacity`／`PhysicsSnapshotByteCapacity`／`SnapshotByteCapacity`と、Sessionの`LargeSharedWorldEnabled`／`ScaleProfile`／`EcsProfile`／`RootCapacity`／`RagdollSnapshotByteCapacity`／`EcsSnapshotByteCapacity`／`SnapshotByteCapacity`で選択した経路と実上限を取得する。Session全体の保存上限はTest1024で42,090,608bytes、Test4096で50,724,976bytes。

`RAGSHR37`はversion37、44byte位置からWorld profile・Body容量・骨容量・World子bytes・Bridge全体bytesの5値を持ち、旧状態headerを続ける。binding／state／子payloadの開始は112byte、digestを含む固定部分は144byte。`RAGECS37`はversion37、44byte位置からWorld profile・ECS profile・root容量・Bridge子bytes・ECS子bytes・全体bytesの6値を持ち、root count／子長に続くpayload開始は80byte、固定部分は112byte。専用契約と全宣言値のexact little-endian値をfingerprintへ含める。未知profile、宣言limitsや子profileの不一致を具体的に拒否する。

大規模Worldは既存の高速Ragdoll保存長receiptの対象外である。初回は完全writerへのfallbackを維持し、予算を緩めて高速証明が得られた扱いにしない。公開SaveとLoad、保存長検査の費用をStep時間と区別して記録する。

## 必要な確認と後続

旧小規模Bridge／共有pairの完全bytes、大規模WorldとECSの独立public参照、subset BoneBinding、worker1／2／4、両側Fork、途中保存再開、profile／header／count／byte拒否と後段ECS失敗のRNG／FIFO保持を必要範囲で確認する。1,000／4,000 rootの短いStep測定は新ownerについて記録し、旧版に存在しない大規模pairの性能改善率を作らない。

旧RAGGAME／Lab／Consoleの子payload上限をこの変更で自動拡張しない。新しい制作profile、一般Controller、一般密接触と長期計測は後続工程で扱う。
