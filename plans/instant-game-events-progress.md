# 共通Event・Triggerと保存条件の実装進捗

2026-10-19。[49カテゴリ](instant-game-capability-roadmap.md)のG3／P0-13に着手し、入力／UI／pointer、実物理Trigger／contactの共通形式と条件・保存接続を実装した。[公開契約](../spec/gameplay-events-v1.md)。P0-14のPickup／Score／DoorはこのAPIの使用例であり、汎用Kitの完成とはしない。

## 実装と製品

Engine.Gameplay.Sceneへowned event batch／GEVENT01、世代付きsource／target、単event filterとbatch条件のAll／Any／Not、typed Count／Sum／Any／Condition入力、LogicEventTriggerを追加した。once／cooldown／Totalは既存Logic ECSで保存し、入力と消費Ruleを同じatomic Stepで確定する。物理sourceは既存のstructural／dynamic Enter・Stay・Exitと正のcontact impulse。接触のEnter／Exitを推測しない。

PrimitiveSceneに既存Createのsignatureを保持したCreateWithCollisionを追加し、同じUUID／形状／描画BindingでTriggerの可視化とsolidの配置を作れる。既存の物理solver、Logic保存codec、Renderer／Shaderは変更しない。Source上限とaccepted列上限を分け、filterで全件除外される無限sourceも65536件で拒否する。

基準は`instant-game-audio-sdk-20261019/EngineSdk-v1/lib/scene-window/coreclr`の15DLL。Scene DLLだけ限定Build3回（28.52／7.37／6.89秒、警告0error0）。最終は`artifacts/instant-game-events-20261019/runtime-v3`、他14DLLは同byte。新SDKはexportしない。

## 検証

CoreCLR／NativeAOT各67条件passed。不正scope／Unicode／record／entity、列容量拒否後の保持、同frame複数count／sum、世代filter、All／Any／Notと別event同士の条件、bounded式、GEVENT01／hash／末尾拒否／最大UTF-8、実Action tap・UiInteraction、typed mappingを確認した。

消費Ruleの失敗で入力・trigger・Tickがすべて未確定となり、同じ入力を再試行できた。once guardの通常Logic save／restore、expired／foreign actor、異なるscope／Tick、重複field、同じ条件の再宣言でのsave受理と、条件だけを変更した旧save拒否後の保持、cooldown1／4／7Tick、入力なしのpulse消失とdisabled時の消費を確認した。

実fixed physicsの128stepでEnter1／Stay24／Exit1、solid contactの正impulse、同じTickでdestroy→同UUID／collider recreateした旧Exit／新Enter、IsCurrentの旧世代拒否、古いstep結果の拒否を検査した。変換前後でsession bytesが不変。両runtimeのCPU4fileが全byte一致し、128frame履歴10,663byte SHAは`57e5b08325a40eda53158b457bdcc4bfbb0533d840f550021a06a9348ff4e69d`。

|独立DLLゲーム|CoreCLR|NativeAOT|
|---|---|---|
|game source／ProjectReference|4／0|4／0|
|Present／physics Tick|40／160|40／160|
|Pickup／Door／contact／Score|1／1／1／113|1／1／1／113|
|UI実行／world Click／取消／UI Down所有|3／1／1／2|3／1／1／2|
|resize／Anchor／Focus・event→Logic再生|passed|passed|
|Renderer／Presenter／handle回収|230/230・24/24・9/9|230/230・24/24・9/9|
|Font native回収／通常image転送|117/117・0byte|117/117・0byte|

4physics stepごとの観測とそのframeのAction／UI／pointerを同一batchへ接続した。sensorのEnterで一度だけ加点、StayとEのAND条件でdoor発火、成功後のhostがQueueDestroyして次のphysics境界でcollider／描画を削除する。Scene ownerとLogic ownerを一つのatomic checkpointにしたわけではない。40event batchの新Logicへの再生で同じ保存bytesを確認した。

最終両runのsession4,851byte／Logic3,290byte／UI trace453byte／event履歴32,665byte／結果48byteも全byte一致。履歴SHA`2904955260261f389b06c63279b5e421e2a8d9cdad989786161cb511ce32dd5d`、Logic SHA`ce92353c8d7bdc06e9dee4e79fa1e0632370f0481fca70e7693c879429204c1e`。旧compiled Picking53／Action36／Replay71／UI60も新DLLでpassed。

近景・短いCamera移動・遠景のnative1920×1080を両runtimeで実閲覧し、球の進入・扉の存在と削除・HUDの変化を確認した。Source／runtime製品・Scene・照明／露出／色処理・self-test dt／時刻・解像度は同じ、Historyなし。runtime画素差はhover1pixel／最大16、far3pixel／最大26、他5枚同画素、background境界差0。黄色のvolumeと球／壁の交差は校正表示のため残し、自然な接触・形の画質受理、写実／海の品質／60FPSは主張しない。

## 保存点・残務

`artifacts/instant-game-events-20261019/`以下に保存した。

|記録|path|
|---|---|
|最終engine|`runtime-v3`|
|CPU両runtime|`cpu-coreclr-v4`／`cpu-native-v4`|
|最終GPU／操作|`scene-coreclr-v4`／`scene-native-v3`|
|旧compiled回帰|`legacy-cpu-v3`|
|byte／画素比較|`byte-comparison-v4.json`／`image-comparison-v3.json`|
|Source／runtime／結果の最終照合|`completion.json`|

初回exampleのctor／型名／stackalloc3compile error（scene-coreclr-v1）、sensorの既存最小半寸法を下回ったSHAPE_DIMENSIONS（v2）を保持した。既存物理の制約は広げず、例の高さを0.25mへ修正した。v3はruntime-v2での先行成功、最終CoreCLRはruntime-v3のv4、NativeAOTはruntime-v3のv3で区別する。

起動は[EventTriggerStarter](../examples/EventTriggerStarter/README.md)。次はこの共通基盤上のHP／Damage／Score／Timer／Pickup／Door／Goalを汎用Kitへまとめ、Scene Flow／保存再開・新SDKへ進む。hostの未投入eventと物理／Logic／Camera／UI／audioを含む完全checkpoint、Web、接触begin／end推定、高密度worldの対象別filter／予算は残る。P0-13は限定対応、全49カテゴリを継続する。
