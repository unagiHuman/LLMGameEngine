# G6 Spawn / Wave v1

固定Q32.32の時間・座標による共通生成schedule。最大32Wave／計128entry、各entry最大1024生成。時間・既存GameplayEventCondition・Box／Point範囲を組み合わせる。Live＋未確定requestの上限を共有し、1stepの生成数・配置試行回数を明示的に制限する。

request発行とEntity確定を分け、実生成後だけ完全なUUID＋世代handleをacknowledgeする。失敗した生成はpendingに残り、同じID・位置を再試行できる。Waveは全pending確定後、必要なら当Waveの全Entity削除を待って次へ進む。削除／再生成は完全lifetimeで照合し、UUID再利用を前の敵の生存と混同しない。

乱数・due時刻・entry残数・Wave gate・pending／live・pauseを保存する。callback例外／不正ack／不正保存で候補を破棄し旧状態を保持する。配置や通常の容量不足はquotaを消費せず次stepへ延期し、理由をFrameへ返す。公開APIと両runtimeの結果は[専用進捗](../plans/instant-game-spawn-wave-progress.md)へ記録した。

Physics生成には既存MutableRigidSessionのatomic QueueCreateBodiesを使う。共通directorがPrefabやNPC／Combat／HPの構成を暗黙に決めることはしない。ゲーム側がarchetypeからEntity・Bodyを構築し、必要なdomain全体のcandidateを成功後に交換する。配布SDK／Web・一般Object Pool／Navmesh上の配置は別工程。

## 使用例と確定手順

```csharp
var region = SpawnRegion.Box(new(-4*Fix64.Scale, Fix64.Scale, -2*Fix64.Scale),
                             new(4*Fix64.Scale, Fix64.Scale, 2*Fix64.Scale));
var director = new SpawnDirector("encounter-1",
    [new SpawnWaveDefinition("first", [new("enemy", 8, Fix64.Parse("0.5"), region)])],
    seed: 42, limits: new(Alive: 4));

// candidateへ準備したPhysicsとdirectorを使う。全domain成功後だけゲームを交換する。
director.Step(Fix64.Parse("0.015625"), e => e.IsCurrent(physics), currentEvents,
    probe => SpawnPhysics.IsSphereFree(physics.PhysicsQueries, probe,
        Fix64.Parse("0.35"), _ => Fix64.Parse("0.35"), collisionFilter));
SpawnPhysics.QueuePending(physics, director, request => CreateGameBody(request));
physics.Step();
SpawnPhysics.Acknowledge(physics, director);
var facts = director.Frame.ToEvents("game");
```

`CreateGameBody`はrequest.Entityとrequest.Positionを保ち、空いているCollider IDとarchetypeの既存Asset／Componentを使うゲーム側factory。helperは既存IDとの重複を拒否し、全batchを検査してから既存QueueCreateBodiesへ渡す。Physicsの既存body／FIFO上限は維持するため、static colliderを含む余裕をcallerが設定する。

同じWorld内のdirectorには一意のscopeを割り当てる。scope＋ticketからSHA256でstable UUIDを生成する。ticketは発行成功ごとに増え、生成失敗でpendingを再試行してもID／位置を変えない。異なるseedだけで同scopeを多重使用しない。

genericなEntityには`Acknowledge(receipts, isCurrent)`も使える。receiptはpending ticketと同じUUID、nullでない完全世代handleを必要とする。全receiptを検査してからまとめて公開する。成功済みreceiptの再送を拒否し、失敗したprefixをliveにしない。生成失敗はackを送らずPendingから再試行する。Physics helperは生成前のTick+1と生成後の同Tickを照合し、確定前にhandleを発明しない。

## 時間・条件・配置

- 1stepは0〜0.25秒。positive stepでlogical Tickを1進める。Pause／dt0は時間・乱数・request・live照合を進めずeventも出さない。
- Wave Delay後、Wave Conditionが当stepで成立すると開始をlatchし、entry時計を0から始める。遅延の超過時間は持ち越さない。Waveを跨ぐ遷移は1step最大1回。
- entryのdueはDelay＋発行済み数×Interval。entry Conditionは当stepに再評価する。catch-upはentryをround robinで処理し、NewPerStepで制限する。Interval=0のburstも上限を超えない。
- 条件には既存GameplayEventConditionのAll／Any／Not等を使用する。events=nullは条件gateを閉じる。Notを空入力に対して評価したい場合は、upcoming Tickの空GameplayEventBatchを明示する。Waveの開始条件はlatch、entry条件は継続gate。
- `SpawnLimits`既定はAlive32／Pending32／NewPerStep8／PlacementAttempts8。最大は64／64／32／16。live＋pendingをAlive上限へ数え、pendingにも別の上限を設ける。Frame.BlockedのDelay／Condition／Capacity／Placement／Budgetは同stepの診断であり、ackでも保持する。
- 座標は±1024m以内。Boxは各軸min-inclusive／max-exclusive（extent0なら同一点）。Pointsは最大64の作者順序付き候補。xorshift32の非zero seedと整数による範囲変換を使う。Boxは3draw、Pointsは1drawで、暗号用や連続空間の厳密な一様分布を保証しない。
- 配置callbackには先行pendingの予約一覧を渡す。IsSphereFreeは現PhysicsのSolid overlapと予約Sphere同士の接触を確認する。radius／filterはarchetypeに合わせてcallerが決める。配置が塞がった通常ケースでは試行の乱数は消費するが、ticket／quotaは消費しない。失敗したentryは次stepに再試行する。
- 同期callbackはdirectorへ再入せず、accepted Worldを変更しない。例の診断counter等の副作用もgame-owned candidate内に限定する。callback例外ではdirectorの時間・乱数・発行状態を公開しない。

## 寿命・保存・統合範囲

各stepでliveの完全lifetimeをisCurrentへ照合し、消失をretired eventと空き枠へ変える。HP0でもEntityを残した場合、標準のIsCurrentでは生存扱いになる。deathからのdespawn／掃除はゲーム側が行う。WaitForClear=trueは当Waveの全Entity削除を待ち、falseは次Waveへliveを残せる。どちらもpendingの確定を待つ。

`SPAWN001`は最大64KiB、定義／scope／seed／limitsのhash＋SHA256。Wave／entryカウンタ・時間／gate・round robin cursor・乱数・serial／accepted／retired・pause・pending／liveを保存する。変更した定義を旧保存へ暗黙適用しない。復元直後のRequests／Events／Blockedは空で、Pendingから未確定要求を再取得する。単一writer threadと再入禁止を維持する。

Wave／spawn factsは既存GameplayEventBatchへ接続できる。例は`spawn.accepted`／`wave.completed`を既存LogicEventBindingsとGameplayScoreへ渡す。汎用Prefab／NPC／Combatの自動構成、一般Object Pool／Navmesh選点・任意形状clearance、実時間accumulator、大量生成性能、SDK／Webは未対応。[独立例](../examples/SpawnWaveStarter/README.md)のCollider ID再利用は一般Object Poolとは区別する。
