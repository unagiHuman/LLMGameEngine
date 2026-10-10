# 大規模物理・ECS・Mutableの明示容量

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の工程4。通常64／Test256の定数、数値範囲、反復数、保存bytesは維持し、新しい試用profileを明示的に選ぶ。

## 容量と作成

|容量|Test1024|Test4096|
|---|---:|---:|
|Body／Collider|1,024／1,056|4,096／4,128|
|対応ECS profile／Entity|Test2048／2,048|Test8192／8,192|
|Mutable FIFO／ECS FIFO|1,024／2,048|4,096／8,192|
|物理候補／接触／persistent cache|262,144／65,536／65,536|同左|
|Trigger／明示disabled pair|65,536／262,144|同左|
|World／ECS／Session保存bytes|16／8／32MiB|16／16／48MiB|
|Mutable保留command総payload|4MiB|8MiB|

BodyにはStatic／Dynamic／kinematicを含める。Plane16／Mesh16、Joint64、Hull32頂点、Compound8子、Mesh1,024 Triangle、個別authoring payload1MiBは既存上限を維持する。World内の全JointとCoupled Solverの64行を同一容量として拡大しない。

```csharp
var physics = new RigidDynamicsWorld(bodies, planes,
    scaleProfile: RigidWorldScaleProfile.Test1024);
var session = new MutableRigidSession(physics, bindings);
session.QueueCreateBodies(creations);
var changes = session.StepChanges();
```

Mutableは物理profileから対応ECS profileを選ぶ。Collider rootだけでなく一般EntityもECS枠へ数える。公開`RigidDynamicsWorld.GetScaleLimits`、`EcsWorld.GetScaleLimits`、`MutableRigidSession.GetScaleLimits`とinstanceの容量propertyで実際の上限を取得する。既存の完全Step／Entitiesは維持し、変更分を使う呼出側は明示StepChangesを選ぶ。

FIFOは入力順に解釈し、受付時に保留commandを実行しない。新しいprofileでも途中のBody／Entity超過、参照、full handle／generation、構造event／warm／wake境界を保持する。Tick0の限定Sphere／Box生成以外の混在構造変更と削除は、既存の逐次境界を維持する。同期batchを黙って複数Tickへ分割しない。

## 容量拒否と所有

candidateはtight boundsとfilterに合格したpairの追加前に検査する。fat node訪問数や全unordered pair数を常設buffer容量へ変換しない。接触、cache、Trigger、disabled pairは別に検査し、黙って接触を捨てない。新profileの大きいWorld保存は書込中にも専用budgetを検査する。

新MutableではKindを含むcommandのwire payloadを累積し、batch authoringを1件ずつencodeする途中で保留総bytesを検査する。個別1MiBだけを検査して全batchを先に大きいbyte列へ変換しない。count／byte／handle／子codec／後段のECS実行の失敗時も、旧World・ECS・RNG・FIFO・Joint寿命は受理状態に残る。Job変更時は完了後に候補を破棄する。

数値容量とbyte予算は同時に使う。大量のCompound／Hull資産、接触、extra componentを最大件数まで同時に格納できる保証ではなく、完全な入れ子の実長が予算を超えれば拒否する。

## 保存契約

新Worldは`PHYSCL37`、新ECSは`ECSWRL02`、新Mutableは`RIGSES37`を使用し、profile・専用fingerprint・容量表を厳密に照合する。RegistryFingerprintは従来どおりschema／system宣言の指紋とし、ECS profileの指紋を分離する。

旧World64／Test256、`PHYSCL31`、`ECSWRL01`、`RIGSES31`は従来のwriterと予算を保つ。外部Loadは全canonical検査と再保存比較を行う。Forkはprofileを継承し、Restore／変更分比較はprofile不一致を拒否する。空間索引、page統計、Job scratchは保存しない。64位置反復modeのWorldは従来と同じ明示wrapperを使い、子が新large profileのときだけ16MiB＋80bytesを扱う。旧子は8MiB＋80bytesのまま。

## 制作接続と確認範囲

工程4の初回対象はstandalone Mutable SessionのSphere／Box。Game／Lab／Console／SDKのlarge profileと保存envelopeは工程7で接続する。旧Controllerのscale profile拒否をこの容量変更で緩めない。

Consoleの旧完全Inspectはmetadata512KiBのままで、1,000 Bodyの全Binding／Poseを毎replyへ載せられない。新制作profileは集計・選択Entity・明示ページ取得を使い、旧完全Inspectと区別する。Game16MiB、checkpoint64MiB、wire66MiBの既存上限を一般的に拡大しない。

小さい旧fixtureの保存・event一致、1,000個の作成／Step／削除／Load、4,000個の基本Session、count／byte／header拒否、古いhandle、失敗rollback、途中Saveからの128Tick suffixを必要範囲で確認する。生成burst・通常Step・Save／Loadを分けて記録し、容量対応を64Hzや密集Sceneの性能保証としない。実装・確認の現在地と残務は[進捗](../plans/physics-large-world-progress.md)を参照する。
