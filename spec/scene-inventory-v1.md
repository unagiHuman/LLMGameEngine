# G6 Item / Inventory / Equipment v1

公開型は `Engine.Gameplay.Scene`。Item定義、所持・stack・slot移動、2つのbag間の受け渡し、使用、3部位の装備と保存を扱う。Windows CoreCLR／NativeAOTの[実装・確認](../plans/instant-game-inventory-progress.md)、[独立DLL例](../examples/InventoryStarter/README.md)を参照する。

## 定義と所有

`ItemCatalog`は1～256個の`ItemDefinition`を所有する。IDは1～64文字の小文字ASCII英数字・`.`／`-`／`_`。重複IDを拒否し、ordinal順に同じfingerprintを作る。定義はimmutable recordで、呼び出し元の配列変更は反映しない。

`ItemDefinition(Id, StackLimit=1, Healing=0, Equipment=null, AttackBonus=0, ArmorBonus=0)`：

- stack上限1～9999、回復0～1,000,000HP。
- 装備部位は`Weapon`／`Armor`／`Accessory`。装備品はstack上限1・回復0、各bonusは0～10000。
- 非装備品のbonusを拒否する。使用可能なのはHealingが正の品物。
- 名前・説明・icon・Prefab／武器model等の表示対応はゲームが供給する。重量・耐久・個体固有属性・craftingは含まない。

`ItemInventory(id, catalog, owner, capacity=16)`のcapacityは1～64。所有者はUUIDと完全なECS handleを持つ`GameplayEventEntity`で、UUIDだけの指定を拒否する。bag ID／catalog／owner／capacityが保存の定義境界になる。UUID／handleの意味は呼び出し元のWorld内で解釈する。

`Slots`は安定indexの所有copy。空slotはnull、`ItemStack`はItem IDと正のCount。`Equipment`は部位からbag indexへの参照で、装備品も同じ所持slotを占有する。`Stats`は現在装備の攻撃／防御bonusの和。これらのcollectionを呼び出し元で変更して内部状態を書き換えることはできない。

## 操作と原子性

1 batchは1～32個の`InventoryCommand`。factoryを使い、kindに無関係なfieldを渡さない。

|操作|契約|
|`Add(item,count)`|既存の同種stackをindex順に補充し、その後空slotをindex順に使用。全数量が入らなければ失敗|
|`Remove(slot,count)`|そのslotからexact数量を減らす。足りない／空／装備中は失敗|
|`Move(from,to,count)`|同種stackへの結合または空slotへの分割。異種swap・同じindex・装備slot・上限超過は失敗|
|`Equip(slot)`|定義部位へ装備。同部位の旧装備は所持品として残り、予約だけを解除。既に同じ品を装備している場合は失敗|
|`Unequip(part)`|その部位の予約を解除。空の部位は失敗|
|`Use(slot,target)`|1個の消費と回復effectを準備。完全なtarget寿命が必要。非使用品／装備品／古いtargetを拒否|

数量指定は1～1,000,000だが、実際の所持量はbag／stack上限に従う。自動drop・部分成功・失敗prefixの公開はしない。

`Prepare(commands,isCurrent)`は現状態を変えずに`InventoryPlan`を返す。全commandを順にcandidateへ適用するので、同batchで外してから削除できる。失敗／callback例外では旧slot・装備・revisionを保持する。predicateはread-onlyとする。同じinventoryへの再入とwriter thread外の操作を拒否する。

`Commit(plan,isCurrent)`は同instance・同revision・同restore epochのplanだけを公開する。ownerと使用targetの寿命を再確認し、revisionを1増やす。同じplanの2回目のcommit、別bagのplan、途中変更・Restore後のplanを拒否する。Restoreで同じ保存byteへ戻った場合も古いplanは無効。

`Execute`はPrepare＋Commitの便宜関数。Add／移動／装備等のbag操作に使える。UseをExecuteしてもHPは自動変更しないため、外部effectがある操作は次節の手順を使う。

`ItemInventory.Transfer(source,destination,slot,count,isCurrent)`はexact数量の受け渡し。catalog fingerprint一致・異なるbagが必要。装備中や送り先満杯、いずれかの古いowner、predicate失敗では両方の旧状態を保持する。両bagをcallback中も保護し、成功時は両revisionを1ずつ進める。転送後に自動で装備しない。転送のゲームeventはゲーム側が明示する。

## HP / Combat / Eventの接続

`InventoryPlan.Effects`は`InventoryUseEffect(Item,Healing,Source,Target)`の宣言で、外部Worldを変更する権限ではない。`InventoryEffects.CreateHealingInput`はplanがまだ有効であること、現在の物理owner、明示`InventoryHealthBinding`、Logic／Physicsの次tick一致を確認する。bind先は重複なく最大64個。使用対象にbindがない、Enabled=false、HP0、既に満タンなら失敗し、bagは未消費のまま残る。

同対象への回復を足して既存`GameplayHealth.HealRequest`へ渡し、最大HPへのclampは既存Health ruleが行う。残りHPより大きい回復や同batchの余剰回復は返金しない。蘇生用の使用effectは含まない。

```csharp
// physics / logic / bag は、受理済みgameから構築したcandidateの各domain。
var plan = bag.Prepare(
    [InventoryCommand.Use(selectedSlot, playerOwner)],
    e => e.IsCurrent(physics));
var input = InventoryEffects.CreateHealingInput(
    plan, logic, health, physics.PhysicsQueries,
    [new InventoryHealthBinding(playerOwner, playerActor)]);
logic.Step(input);
bag.Commit(plan, e => e.IsCurrent(physics));
physics.Step();
// 全domainの成功後にgame candidateを公開する。
```

エンジンのbag transactionは外部Logic／Physicsを自動rollbackしない。実例はPhysics／Logic／Combat／2bagを保存から候補構築し、全成功後だけ交換する。所持品の消費より先に外部effectを検証し、任意domainが失敗したcandidateは捨てる。

`InventoryEffects.ModifyAttack(baseDefinition,stats)`はCombat定義のDamageへAttackBonusを加える。`ReduceDamage(incoming,stats)`はArmorBonusを引いて0へclampする。既存CombatSystemの定義を途中で書き換える機能ではなく、ゲームは定義を構築し、現在の装備に対応する攻撃を選択する。実例は素手10／剣18／斧24、敵18・armor時12を実Combat／Healthへ接続する。防御の適用順序・team等のCombat判断はゲームが明示する。

planのEventsは`inventory.add/remove/move/equip/unequip/use`、PhaseはItem ID、Valueは数量または1、Sourceは所有者、UseのTargetは使用対象。`ToEvents(tick,scope)`で現在ゲームの明示tickへ接続できる。revisionはLogic tickではない。Eventの二重投入を防ぐ進行・履歴はゲームが所有する。

## 保存

`INVENT01`／最大16KiB、定義fingerprint・revision・全slot数量／装備index・SHA256。ownerのUUID／handle、bag ID／catalog／capacityをfingerprintに含む。checksum・別定義・不正数値／装備・余剰byteを検査してから一括交換する。失敗時に受理済みのbagを変えない。SHA256は破損検知で、改ざん認証ではない。

未確定plan／effectや発火済みeventは保存しない。Restore後に使用eventを自動再発行しない。複数bagやHPとの全体保存境界はゲームが用意する。一般checkpoint、ネットワーク同期、永続DB／交易、任意装備部位・重量・耐久、UI drag、SDK template／Webは後続。
