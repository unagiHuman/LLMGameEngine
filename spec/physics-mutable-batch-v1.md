# Mutable Sessionの一括受付・Pose同期・遅延保存

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の工程1初回。容量と数値順、既存保存schemaは変えない。一般Mutable Sessionの通常Stepを対象とし、Controller専用Stepは従来経路を維持する。

## 公開C# API

```csharp
var creations = new[]
{
    new MutableRigidBodyCreation(entityA, new BodyTopologyAddition(bodyA)),
    new MutableRigidBodyCreation(entityB, new BodyTopologyAddition(bodyB))
};
session.QueueCreateBodies(creations);
session.Step(); // FIFOを適用し、物理とECSを同時に受理
session.TryGetHandle(entityA.Id, out var handleA);
session.TryGetHandle(entityB.Id, out var handleB);
session.QueueDestroyBodies(new[] { handleA, handleB });
session.Step();
```

`QueueCreateBodies(IEnumerable<MutableRigidBodyCreation>)`と`QueueDestroyBodies(IEnumerable<EcsEntityHandle>)`は入力順で既存FIFOへ一括受付する。保留件数は単体操作と合わせて64。上限超過、古いhandle、入力の不正を拒否した場合は既存保留入力・RNG・World・ECSを維持する。空batchは何もしない。受付後に呼出側の入力配列を変えても保留内容は変わらない。新handleはStep成功後にEntity UUIDから解決する。

旧Queueと同じく、受付時のhandle検査は現在の受理状態に対して行う。既存保留操作や同batchの構造変更は受付時には実行しない。重複削除などは受付できてもStepで失敗する場合があり、その場合はbatch全体を保持する。成功した最後の状態だけを見て途中の不正を許可しない。

一般ECSには`CreateEntities(IEnumerable<EcsEntityDefinition>)`と`QueueCommands(IEnumerable<EcsCommand>)`を追加する。前者は1候補へ入力順で作成し、新しいEntityの参照は各作成直後に解決する必要がある。後続Entityの作成で前の不正参照を修復しない。後者は既存Queueの構文・現在handle検査を維持して一括受付する。両方とも候補全検査・保存容量検査の後で公開する。

## 所有とStep

一般Mutable Stepは受理済みECSとPhysicsの私有Forkを作り、保留入力、物理Step、Pose同期、ECS systemを実行する。PhysicsのBody・Meshを同期用に一度だけ取得し、Collider ID辞書からPoseを求める。ECSのPoseは一括SetComponentsで検査・公開する。途中でsystemが失敗しても、Jobの終了を待って私有候補を破棄し、World・ECS・保留入力・Joint寿命・RNG・Tickを変更しない。

外部Physicsを渡す初期constructorでは従来の完全Load(Save)検査を維持する。公開World／Physicsは独立したForkであり、公開配列やSaveのbyte列から私有状態を変更できない。Forkは未保存の診断値も保持するため、旧Loadによる診断値の初期化とは異なるが、権威ある状態と保存bytesは同じである。

連続CreateBodyの実行を1回のWithBodyChangesへまとめるのは、Tick0、Sphere／Box、CCDなし、kinematicなし、Sleepなし、Meshなしの入力に限る。単調な件数検査とEntity参照の各境界を維持する。集約候補が拒否された場合は旧逐次適用へ戻り、最初の失敗と診断順を維持する。Tick進行後、混在操作、削除は旧構造境界を維持する。Trigger event、warm破棄、wakeのある一般journalは後続工程で扱う。

## 保存

Test256のPhysicsはSaveと同じpayload writerで全意味検査と正確なbyte長を計数する。Count-only streamはWorldの出力byte列とSHAを作らない。ECS受理長とPhysics長、全pending payloadを同じSession writerで検査し、16MiB上限を公開前に確認する。明示Save時には従来通り完全byte列とSHAを生成する。外部Loadのcanonical再保存照合とRestoreの公開前検査を維持する。

非Scale／JP64等のnested Physics codecはSave().Lengthで検査する。Geometry／Joint／Mesh資産の小さい内部codecと全数値検査も残る。今回の変更を全Serialization・全copyの除去とは扱わない。既定64／Test256、ECS256、FIFO64、World8MiB／ECS4MiB／Session16MiBの上限を維持する。

## 診断と確認

`eng/verify-physics-large-world.ps1`は旧commitのproductionと現行productionを私有mirrorで最小buildし、同じ診断sourceを各独立ALCへ読み込む。Release CoreCLR、固定JIT、同seed、64／255 Body＋Planeで疎配置・独立Box床接触・Sleepを比較する。Stepの区間外で毎Tickの完全Session／Physics保存とeventを照合する。Save／Load、旧Pose同期の独立観測、64件生成削除burstは別に記録する。

性能結果と失敗、限界は[進捗](../plans/physics-large-world-progress.md)へ記録する。短い測定を長期64Hz、数千Body容量、Game／Console全応答の証明にしない。
