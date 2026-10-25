# G6 Combat v1

固定Q32.32の共通Combat。既存Entity Physics Query・GameplayEvent・GameplayHealth・BodyImpulseへ接続する。Windows CoreCLR／NativeAOTを今回の対象とし、SDK template／Webは別工程。

- 最大64定義・64active attack・64actor・64request／step。Sphere Projectileは最大64m/s、1step 0〜0.25秒、既存1/8m以下のSphere Sweepへ分割し、最初のsolidで停止する。friendly／登録外の壁も遮蔽として扱い、triggerは除外する。貫通・跳弾・弾同士の衝突は対象外。
- Sphere Hitboxは明示の短い有効時間とsource位置への平行移動追従を持つ。同activation中は同じUUID＋世代＋colliderへのdamageを1回にする。sourceからtargetへの実Raycastで壁越しの命中を防ぐ。回転する剣の連続sweepや任意Mesh／Box Hitboxは別工程。
- cooldownはSourceの完全lifetime＋定義別。無効なrequest・query失敗・命中容量超過でcombat候補を破棄し旧状態を保持する。通常のcooldown／active容量不足／source消失はrequest結果として返す。rosterから除外したSourceのattack／cooldownを退役し、旧世代の判定を次のEntityへ持ち越さない。rosterに残したSourceのEnabled=falseはattackを退役するがcooldownを経過させ、再有効化でtimerをリセットしない。
- `CombatFrame`はimmutableな命中要求・衝突・開始結果と当stepのEvent。Damageは既存`GameplayHealth`の受け口へ集約し、無敵／死亡／heal等の規則を維持する。Knockbackは重心へのBodyImpulseを現在のlifetimeへ解決する。static targetは動かさない。総Impulseは既存32Nsの成分上限を維持し、超過を黙って丸めない。
- Combat／Logic／Physicsは各自の保存・transactionを所有する。共通effect adapterは純粋なinput／impulse準備で、複数domainの一括commitを暗黙に行わない。ゲームはcandidateを準備して全domainを成功後に交換する。Tick整合・recipient lifetimeを再検査し、古いframeの次tickへの再適用を拒否する。
- bounded binaryはmagic／定義hash／SHA256を持ち、active位置・残時間・hit ledger・cooldown・serial・pause／tickを保存する。破損・違う定義の復元は旧状態保持、復元で命中Eventを再送しない。全game checkpointは呼出側がLogic／Physics／Combatを組み合わせる。

描画例は共通APIだけを使う独立DLLゲームとし、Projectile／Hitbox・HP／無敵／Knockback・途中保存復元を両runtimeの実Windowで確認する。近景／遠景・短い自由Camera移動と資源回収、代表CPU／GPU費用を記録する。

## 公開APIの使用

`CombatSystem`へimmutableな`CombatAttackDefinition`を渡す。現在の`Combatant` rosterにはPhysicsQueryOwner・team・fixed source位置・damage可否／有効状態を明示する。Targetの幾何は既存Queryから取得し、Hitbox追従／遮蔽に使うactor位置は呼出側が現在のfixed poseから供給する。異なるWorldのhandleを混ぜない。

```csharp
// candidateの各domainはaccepted gameから用意する。下の全処理成功後だけゲームを交換する。
var frame = candidateCombat.Step(Fix64.Parse("0.015625"), candidatePhysics.PhysicsQueries, actors,
    [new CombatRequest("bolt", sourceOwner, muzzlePosition, aimDirection)]);
candidateLogic.Step(CombatEffects.CreateDamageInput(candidateLogic, health, frame,
    candidatePhysics.PhysicsQueries, bindings));
var eligible = bindings.Where(b => b.Actor.Read(health.LastDamage) > 0).Select(b => b.Owner);
candidatePhysics.Step(impulses: CombatEffects.CreateImpulses(candidatePhysics, frame, eligible));
```

`CombatFrame.Hits`／`Events`はdamage要求で、実HP減少は`GameplayHealth.LastDamage`から読む。無敵／死亡による0 damageを尊重してKnockbackを抑制する場合は上例のeligibilityを渡す。省略すると命中要求すべてにImpulseを準備する。複数命中のImpulseはtargetごとに合算し、重心へ加える。static bodyやmesh colliderにはImpulseを出さない。

`Frame.ToEvents(scope)`は既存Event／Logic接続にも使える。`CombatEffects.FromNpcAttack`は既存NpcControllerの`npc.attack`要求をcurrent source／target ownerで照合し、同じupcoming tickのCombatRequestへ変換する。Source／Targetの世代・古いrequestを拒否する。一般の命中結果を次tickに再適用することもadapterが拒否する。

1stepでqueryする対象は現在のcommitted pose。Projectileはそのposeに対する自身の連続並進Sweepであり、動くtargetとの相対CCDを解くものではない。Hitboxは離散Overlap＋LOSで、source平行移動だけを追従し、攻撃のDirectionは開始時のものを保持する。Projectileはsourceがrosterから消える／無効になると消去する。Pause／dt0はclockを進めず、新しい命中eventを出さない。requestは自動queueしない。

`COMBT001`保存は最大256KiB。定義hashに全定義と明示limitsを含める。active attackごとのdedup ledgerも最大64target lifetimeで、超過はcandidate失敗となる。snapshotは状態の破損検出用SHA256であり、署名・ネットワークのauthorityではない。復元後の`Frame.Hits`／Events／Requestsは空。Physics・Logic・Combatのtickをそろえて再開する。

独立DLL使用例は[CombatStarter](../examples/CombatStarter/README.md)、実測・両runtimeの結果は[専用進捗](../plans/instant-game-combat-progress.md)。
