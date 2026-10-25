# 共通Gameplay Event・Logic Trigger v1

2026-10-19。[49カテゴリ](../plans/instant-game-capability-roadmap.md)のG3／P0-13。公開APIはEngine.Gameplay.Scene、数値・保存・実行は既存Simulation／Physicsを使う。[実結果](../plans/instant-game-events-progress.md)。

## イベント列と識別

`GameplayEvent`はCategory（Custom／InputAction／Pointer／Ui／PhysicsTrigger／PhysicsContact）、Name／Phase、ValueRaw、SourceTick、任意のSource／Targetを持つ。valueの単位は発生源に従い、ActionはQ32.32、接触は法線impulse raw、その他の既定は1。過去の観測でありWorldを書き換えるcapabilityではない。

`GameplayEventEntity`はUUIDと任意のECS full handle（index／generation）。physics adapterは必ず世代を保持する。filterのLifetime省略は明示UUID-only、指定時は同一世代だけに一致する。`IsCurrent(session)`で現在の寿命を確認できるが、hostは対応するsessionとscopeを使用する。別Worldの同じUUID／handle数値をglobalに区別する識別子ではない。

`GameplayEventBatch(tick,scope,events)`は一つの次Logic Tick向けのowned immutable列。scopeは1〜80字の小文字ASCII key、Name／Phaseは128 UTF-16 code unitまでの正しいUnicode。Phaseは空も許可する。最大1024event。Appendは新しい列を返し、上限拒否で既存列を変更せず、黙ってeventを捨てない。SourceTickは発生源のclock、Batch.Tickは宛先Logicのclockであり、異なるclockを暗黙sortしない。hostがAppendした順序を保持する。

## Adapter

`GameplayEventAdapters.Actions`はAction名のordinal順、その中でactive→pressed→released→cancelled順に該当する観測を作る。同frame tapのpressedとreleasedを両方残す。ValueRawはsnapshotの最終値なので、このtapはValueRaw=0になり得る。元のhardware sample順を復元するAPIではなく、必要なら既存InputRecordingを使う。

`Pointer`／`Ui`は既存のinteraction event列を順序通り変換する。target resolverでworld描画identity／UI widgetをゲームのUUID・handleへ解決できる。resolverは純粋なlookupとして使用する。filtered-outも含む走査は65536source eventまで、accepted eventは1024までで拒否する。

`Physics(session,step)`は同じsessionの直近の成功stepを受ける。structural TopologyEventsを先に、その後Dynamics.TriggerEvents、正のContact impulseを既存順序で変換する。削除時のExitはpre-removal handleを保持し、同じUUID／colliderを再生成したEnterと区別する。接触は`physics.contact`／`impulse`で、接触Enter／Exitを推測しない。triggerは`physics.trigger`／enter・stay・exit。大きいworldは`includeContacts:false`やimmutable include filterで必要な観測に絞る。adapterは物理を進めず、所有stateを変更しない。

## 条件とLogic

`GameplayEventFilter`は一つのeventのcategory／name／phase、source／target／involves、raw値範囲を条件にし、All／Any／Notで合成する。一つのeventがAnyの複数枝へ一致しても一回だけ数える。filterは最大64node・深さ8、各合成1〜16枝。

`GameplayEventCondition`はevent列全体の条件。filterへの最少一致数（1〜1024）、All／Any／Notを扱い、「センサーのEnterまたはStayがある AND interactがpressed」のように別event同士を合成する。filter込み最大128node・深さ12。fingerprintは固定UTF-8 SHA256。

`LogicEventBindings(world,scope)`はCount／Sum／Any／Conditionをtyped fieldへ書く既存`LogicInputBatch`を作る。欠落時は0／falseを書き、複数eventのcount／signed sumを保持する。scope／次Tickの不一致、foreign・期限切れactor、重複field、値範囲等は生成時または既存Step入口で拒否する。sum overflowも確定前に拒否する。条件計算でeventやWorldを消費しない。

`LogicEventTrigger(key,condition,once,cooldownTicks)`はStateと既存`ILogicRule`を提供する。Stateをrecipeへ登録し、Ruleを消費側より前に配置し、そのStateをactorへspawnしてBindings.Bindする。StateのPendingは入力、Enabledは有効性、Matched／Firedは直近Tickのbool、Total／LastFiredTickは発火履歴。条件成立の一Tickに一度だけ発火する。cooldownは前の発火との最少Tick差、onceは最初の一度に限定する。RuleはPendingを毎回消し、入力なしのStepで前のpulseを再利用しない。

```csharp
var inside = GameplayEventFilter.Any(
    new(GameplayEventCategory.PhysicsTrigger, phase: "enter", involves: sensorEntity),
    new(GameplayEventCategory.PhysicsTrigger, phase: "stay", involves: sensorEntity));
var pressed = new GameplayEventFilter(GameplayEventCategory.InputAction, "interact", "pressed");
var condition = GameplayEventCondition.All(new(inside), new(pressed));
var door = new LogicEventTrigger("door.trigger", condition, once: true);
var world = new LogicRecipe(door.State).Use("door", door.Rule).Build();
var actor = world.Spawn("door", "Door", door.State.Create());
var bindings = new LogicEventBindings(world, "level-a").Bind(door, actor);
world.Step(bindings.CreateInput(new(world.Tick + 1, "level-a", observedEvents)));
// After a successful Step, host applies presentation/physics effects when actor.Read(door.Fired).
```

型付きRuleと入力・RNG・Tickは既存のatomic ECSで同時に確定する。消費Ruleが失敗したら同じ入力を再試行でき、triggerのonce／cooldownも失敗分を保持しない。Rule内の外部side effectはrollbackできないため、扉のphysics変更や音は成功後にhostが適用する。

## 保存・再生の境界

TriggerのTotal／LastFiredTickと消費済み状態は通常のLogicWorld.Saveへ入る。条件fingerprint／once／cooldownをRule contractに含み、設定変更後の旧snapshotを拒否する。Restore後はactorとBindingsを再解決する。Worldのownerとepochの検証を迂回しない。

イベント列は`GEVENT01`で別途保存できる。little-endian、tick／scope／順序／UTF-8文字列／UUID／任意handle／値、末尾SHA256、最大1MiB。読込は長さ・hash・形状・個数・Unicode等を検証し、余分な末尾を拒否する。これは過去のevent入力で、信頼元の認証やゲーム全体のcheckpointではない。

hostの未投入event、物理、Logic、Camera、UI、音を一つにatomic saveする仕組みは今後の統合。イベント再生は同じ初期Logic／条件設定でLogicを再計算する経路であり、物理・UI・Cameraそのものの再シミュレーションと区別する。新APIの配布SDK同梱、Web／実device入力の統合、汎用Gameplay KitとScene Flowは後続。旧SDKは変更しない。
