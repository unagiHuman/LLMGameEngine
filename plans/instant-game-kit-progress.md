# 共通Gameplay Kitの実装進捗

2026-10-19。[49カテゴリ](instant-game-capability-roadmap.md)のG3／P0-14へ、HP／Damage・Score・Timer・Pickup・Door・Goalを6部品と接続Rule factoryで実装した。[公開契約](../spec/gameplay-kit-v1.md)。旧来の例固有Ruleを共通部品へ置き換えて独立ゲームで利用する。Scene Flow／新SDKは後続。

## 実装と製品

Engine.Gameplay.SceneのGameplayHealth／Score／Timer／Pickup／Door／GoalとGameplayLinks。各部品を必要分だけ既存LogicRecipeに登録する。値・要求・once状態・残り時間・完了は既存ECS保存に入り、独自World／solver／snapshot codecは追加しない。別EntityのPickup→保存されたrecipient参照→Player Score、pulse→damage／heal／Goal要求を純粋な接続Ruleで扱う。報酬先のcomponent欠落や加算overflowはPickup取得候補もまとめて取り消す。

基準は`instant-game-events-20261019/runtime-v3`の15DLL。Sceneだけ限定Build2回、各6.62秒、警告0error0。最終`artifacts/instant-game-kit-20261019/runtime-v2`、他14DLLは同byte。Renderer／Shaderと既存のState／Rule／保存APIは変更しない。

## 検証

Windows CoreCLR／NativeAOTのCPU fixture各65条件がpassed。境界値・部品連動・保存を検査した。HPのheal-before-damage／巨大damage／死亡pulse／revive opt-in／無敵／disabled、Scoreのsigned端値と飽和、Timerのstart／stop／reset／loop／厳密なtick境界、Doorのlock／要求優先／auto-close、Pickupのrespawn／eligibility、Goalのarm／resetと完了回数を扱う。

受信者null・Scoreを持たない受信者・要求加算overflowで候補が確定せず、取得を失わないこと、修復後の同じ入力の再試行、複数itemから一人への報酬集約、UUID selectorの固定量routingを確認する。通常ECS参照検証も保持し、存在しないEntityへの参照を作ることは入口で拒否される。

同じ部品再宣言のsnapshotを受理し、revive／loopの設定だけを変えると旧保存を拒否して受理Worldを保持する。取得済みPickup・参照・Timer／Goal等を保存復元する。実physicsを40×4step進める共通scenarioを新しいLogicへevent再生し、20frameの物理／Logic別保存から再開して以後の物理eventと最終両ownerのbytesも一致させる。

|独立DLLゲーム|CoreCLR|NativeAOT|
|---|---|---|
|game source／ProjectReference|4／0|4／0|
|Present／physics Tick|40／160|40／160|
|Pickup／Door／HP／Score／Timer／Goal|1／1／85／13／0／完了|1／1／85／13／0／完了|
|UI実行／world Click／取消／UI Down所有|4／1／1／3|4／1／1／3|
|Renderer／Presenter／handle回収|238/238・24/24・9/9|238/238・24/24・9/9|
|Font native／通常image転送|136/136・0byte|136/136・0byte|

実接触でHP100→75、回復Buttonで85、別itemから10点とUI／worldの3点、DoorとTimerの結果でGoalを完了した。event→新Logicの再生もpassed。CPUとwindowは同じKitScenarioをCompileしており、両方の最終Logic12,149byteが同byte。CPU履歴29,639byteと実windowの32,771byteは入力範囲が異なるため、同じものとは扱わない。各履歴のruntime間は一致する。

CPU3file＋window5fileの計8比較が全byte一致。Logic SHA`70b72de849378d5324a690bbd9bb0f2b10ba04b158c174f74f6c254703131b7b`、CPU履歴`313f99e255d954961e1e1bc53e70176988a94b174c007e64d841ca44b29e7596`、実window履歴`eb4a4a61763d5643e7611402ece84e608477d80630bc72a3eff2d861c0dc3665`。旧compiled Event67／Picking53／Action36／Replay71／UI60も新DLLでpassed。

近景・短い移動・遠景のnative1920×1080を両runtimeで実閲覧し、HP／Goal変化と扉の存在／削除を確認。Source／runtime・Scene・照明／露出／色処理・self-test dt／clock・解像度は同じ、Historyなし。hover1pixel／最大16階調、far3pixel／最大26、他5枚同画素、background境界差0。黄色の可視化volumeと球／壁の交差を残すため自然な形・接触画質は未受理。写実／海の品質・60FPSの証拠にしない。

## 保存点と次工程

`artifacts/instant-game-kit-20261019/`以下へ保存する。

|記録|path|
|---|---|
|最終engine|`runtime-v2`|
|最終CPU検査|`cpu-coreclr-v4`／`cpu-native-v4`|
|独立ゲーム|`scene-coreclr-v1`／`scene-native-v1`|
|旧compiled回帰|`legacy-cpu-v2`|
|byte／画素比較|`byte-comparison-v4.json`／`image-comparison-v2.json`|
|Source／製品／結果の最終照合|`completion.json`|

最初のCPU v1は、damageとhealingなど同じcomponentへ書くRule間の順序不足を既存LOGIC_ACCESS_ORDERが拒否した。依存を明示し、compilerの制約を弱めず修正した。CPU v3の追加検査では存在しないrecipient UUIDをECS_REFERENCE_UNRESOLVEDが拒否したため、検査を「生存するがScore componentを持たない受信者」へ修正した。途中結果を保持する。

起動手順は[GameplayKitStarter](../examples/GameplayKitStarter/README.md)。次はP0-15のTitle／Play／Pause／GameOver／Retry／Scene Flowと保存再開、新APIのSDK接続へ進む。Web、全ownerのatomic checkpoint、armor／combat／inventory等の後続部品、自然な接触描画は残る。P0-14はWindowsの主要経路を確認した限定対応として記録し、49カテゴリのgoalを継続する。
