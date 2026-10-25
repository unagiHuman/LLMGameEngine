# 共通Gameplay Kit v1

2026-10-19。[49カテゴリ](../plans/instant-game-capability-roadmap.md)のG3／P0-14。Engine.Gameplay.Sceneの6部品と接続Rule factory。状態と実行は既存`LogicState`／`LogicRecipe`／atomic ECSを使い、新しいWorldや保存codecを作らない。[実結果](../plans/instant-game-kit-progress.md)。

## 組み込み方

各部品は`State`、`Rule`、typed fieldを公開する。必要なStateだけをrecipeへ登録し、Ruleを明示順序でUseし、actorへState.Createをspawnする。同じ部品宣言で複数actorを動かせる。部品の出力を物理・UI・音へ反映するのは成功Step後のhostで行う。

|部品|主な要求／設定|保存される状態と観測|
|---|---|---|
|GameplayHealth|DamageRequest／HealRequest、Maximum、Enabled、Invulnerable|Value、LastDamage／LastHealing、Died／Revived|
|GameplayScore|signed AddRequest、Enabled|Value、Applied、Changed|
|GameplayTimer|StartRequest／StopRequest／ResetRequest、Duration、Enabled|Remaining、Running、Expired、Cycles|
|GameplayPickup|CollectRequest、Allowed／Enabled、Reward、Recipient|Available、Collected／Respawned、Total、RespawnRemaining|
|GameplayDoor|OpenRequest／CloseRequest／ToggleRequest、Locked／Enabled、AutoCloseTicks|Open、Opened／Closed／Denied、Remaining、OpenCount／LastChangedTick|
|GameplayGoal|CompleteRequest／ResetRequest、Allowed／Enabled|Completed、JustCompleted、CompletedTick、Total|

要求はそのStepで消費し、無効・拒否された要求も次のStepへ持ち越さない。pulse出力は毎Stepで更新する。設定・要求以外の出力fieldは部品Ruleが所有するものとして扱い、独自Ruleで書き換える場合はその意味と順序をゲーム側で定める。

## 数値と順序

Healthは整数HP、最大1〜1,000,000,000。最大値変更時は現在HPをclampする。healを最大HPまで適用してからdamageを0まで適用し、実適用量を返す。初期0HP／復活の許可はconstructorで明示する。Died／Revivedは受理前後のHPで決まり、同Step中の中間値の生死では発火しない。Invulnerableはdamageだけを防ぎ、Enabled=falseは回復・damage要求を消費して無視する。

Scoreはconstructorのminimum／maximumへ飽和する。加算はInt128中間値で扱い、signed longの端値でwrapさせない。Appliedは実差分。複数sourceが要求fieldへ加算する段階のlong overflowは、接続Ruleがtransaction全体を拒否する。scoreの最終飽和と要求集約の容量拒否を区別する。

Timerの単位はLogic Tick。Reset→Start→Stop→countdownの順で、StartしたStepも一Tickに数える。StopはRunningをfalseにし、ResetはRemainingをDuration、Cyclesを0へ戻す。Startは停止中なら残りから再開し、残り0ならreloadする。loopは満了時にDurationへreloadしてRunningを維持する。非loopは残り0で止まり、Expiredは満了Stepだけtrue。Enabled=falseではcommandsを消費し、進行を止める。Duration変更時はRemainingを現在Duration以内へclampする。

Pickupは初期Available=true。AllowedかつEnabledのCollectRequestで一度だけ取得し、Collectedを一Stepだけ出す。respawnTicks=0は自動復活なし、正なら取得の次Stepから残りを減らし、0になったStepで再取得可能になる。その境界に要求があれば即再取得できる。Enabled=falseではrespawnも進めない。Recipientは通常のECS EntityReferenceで、参照先の存在検証など既存制約を保持する。

Doorはauto-closeを先に進め、その後Close→Open→Toggleの優先順で要求を適用する。Lockは開く操作を拒否し、閉じる操作を許可する。auto-closeとopen要求が同Stepに重なった場合も受理前後のOpen状態でOpened／Closedを決める。Open要求を受理するとauto-close残りを設定し直す。OpenCountはclosed→openの受理回数。部品はcolliderの作成／削除を直接行わない。

GoalはAllowedかつEnabledの要求で一度完了し、完了Tickを保存する。Resetは再armとCompletedTick=-1、Totalは生涯回数として保持する。Resetと要求が同Stepなら新しいarmを完了できる。Goal条件はゲームがAllowedへ設定し、部品は特定のHP／Score／Sceneへ固定しない。

## 部品同士の接続

`GameplayLinks.AddWhen`はbool pulseから定数longを要求fieldへ加算、`AddValueWhen`はsourceのlong値を加算、`RequestWhen`はbool要求を立てる。標準は同じactor。加算は既知のsource／target UUID、またはsourceに保存されたrecipient参照で別actorへ渡せる。recipientと固定targetは同時指定しない。UUIDは毎LogicFrameの現在actorへ解決し、古いLogicActor handleを保存しない。

発火したsourceに必要な受信componentがない／recipientがnullの場合は`GAMEPLAY_LINK_TARGET`で失敗し、先に候補で変更したPickupのAvailabilityも確定しない。修正後に同じ未確定入力を再試行できる。moduleの要求fieldの単位に合わせてamountを選ぶ。raw接触impulseをHP単位とみなすような暗黙の変換はしない。

```csharp
var coin = new GameplayPickup("coin", reward: 10);
var points = new GameplayScore("points");
var world = new LogicRecipe(coin.State, points.State)
    .Use("pickup", coin.Rule)
    .Use("reward", GameplayLinks.AddValueWhen(coin.Collected, coin.Reward,
        points.AddRequest, recipient: coin.Recipient), ["pickup"])
    .Use("score", points.Rule, ["reward"]).Build();
var player = world.Spawn("player", "Player", points.State.Create());
var item = world.Spawn("coin-a", "Coin", coin.State.Create(coin.Recipient.Value(player.Id)));
world.Step(world.CreateInput().With(item, coin.CollectRequest, true));
```

producer→接続→consumerの依存を明示する。同じcomponentの別fieldに書く複数Ruleにも順序が必要で、未指定なら既存`LOGIC_ACCESS_ORDER`で拒否する。signal自体のpulse化／消費はproducerが担当する。継続trueのsignalを渡すと継続して要求する。

## 保存と確認範囲

部品の要求・残り・取得済み・扉・完了状態は通常のLogicWorld.Saveへ入る。各Ruleのversion／configurationとState schemaで互換性を検査し、revive／loop等の意味が変わった保存を無検査で読まない。Restore後はactorとEventBindingsを再解決する。外部の物理・UI・Camera・audioはこの保存に含まない。

Windows CoreCLR／NativeAOTの検証、独立DLLの操作例は[進捗](../plans/instant-game-kit-progress.md)／[GameplayKitStarter](../examples/GameplayKitStarter/README.md)。SDK同梱、Web、Title／Pause／GameOver／Retry等のScene Flow、全ownerのcheckpoint統合は後続。armor／combat／inventory等はこの基礎の上の別項目。論理時間の確認を実時間追従／60FPSの認証に広げない。
