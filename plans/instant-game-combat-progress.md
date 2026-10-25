# G6 Combat — 2026-10-20

Windowsの主要経路を実装し、CoreCLR／NativeAOTで確認した。契約は[Combat v1](../spec/scene-combat-v1.md)、独立DLL例は[CombatStarter](../examples/CombatStarter/README.md)。G6全体、SDK／Web、武器Inventoryやanimation結合の完了ではない。

## 公開部品

`Engine.Gameplay.Scene`へ4fileを追加。既存Physics Query／Session、GameplayHealth／Logic、Event、Rendererは変更せず再利用した。

- `CombatTypes`／`CombatSystem`：immutable定義と命中Frame、Sphere Projectile／Hitbox、source lifetime＋定義別Cooldown、team／friendly fire、Pause、明示容量。Projectileは既存ShapeCastへ1/8m以下に分割し、最初のsolidで停止。HitboxはOverlap＋LOS、activationごとのtarget lifetime dedup、source位置への平行移動追従。
- `CombatEffects`：既存GameplayHealthへのdamage集約、実BodyImpulseへのKnockback集約。死者／無敵で実damage0の場合はcallerのeligibilityでImpulseを抑制する。現在のUUID＋世代＋colliderとtickを照合する。既存NpcControllerの実`npc.attack`からProjectile→HPまでCPU例で接続した。
- `CombatSnapshot`：`COMBT001`、最大256KiB・定義hash＋SHA256。飛行位置／残時間、hit ledger、cooldown／serial・tick／pauseを保存。破損／違う定義で旧状態を保持し、復元でeventを再発行しない。

共通adapterはeffectの準備だけを行い、複数domainの一括commitはゲームが所有する。例の`CombatArena`はPhysics／HP Logic／Combatをcandidateへ復元してStepし、全部成功した場合だけ交換する。途中domainの失敗で旧3状態を保つ例も残した。

## 製品と検証

証拠：`artifacts/instant-game-g6-combat-20261020`、最終製品：`runtime-v3`。受理済みNavigation runtime-v3の15DLLからSceneだけ限定Build3回（8.01／7.82／7.80秒、各警告0・error0）。最終変更はScene1DLL、他14DLLは同byte。既存SDKを上書きしていない。

CPU例はCompile2／DLL参照9、Window例はCompile4／DLL参照13。Engine ProjectReference0／Engine source Compile0で、ゲーム自身のCoreCLR Build／NativeAOT publishを行った。エンジンSource不要の新SDK生成／空cache受入は未実施。

|確認|CoreCLR|NativeAOT|
|---|---|---|
|CPU|`cpu-core-v3`、53条件passed|`cpu-native-v2`、53条件passed|
|実Window|`window-core-v4`、180Present|`window-native-v2`、180Present|
|攻撃|弾6／Hitbox2、命中要求7、Cooldown拒否1、壁停止1|同じ|
|HP／Impulse|赤80→0・死亡1、黄80維持、無敵防御1、実Knockback最大X移動約3.8625m|同じ|
|保存|弾が飛行中に保存1／復元1、3domain byte一致、候補失敗2で旧状態保持|同じ|
|Camera／回収|12pose、近遠／右drag＋D、renderer370/370・presenter23/23・NT9/9・Font346/346|同じ|
|通常画像転送|最終画像readback0・CPU画像転送0|同じ|

CPUは8mを1stepで進む弾と薄い壁、trigger除外、味方の遮蔽とfriendly fire、Hitbox重複／壁越し拒否、Cooldown／有効化切替、HP／無敵／死亡、static／dynamicへのImpulse、集約上限と失敗保持、型付きNPC接続、Entity／collider再利用と世代、途中保存／継続・single writerを確認した。無関係な全旧suiteは再実行していない。

CPU保存／trace4組＋Window保存／trace／event17組＝21組は両runtime全byte一致。PNG9組も全byte一致。比較・15入力hash・DLL境界・profileは`completion.json`へ記録し、`eng/record-combat-completion.ps1`で集計できる。起動helperからNativeAOTを追加180Presentで完走した。

## 実画像と費用

両runtimeのnative1920×1080 `near`／`travel`／`far`を直接閲覧した。同Source／runtime・Scene・材質／照明／露出／色処理、frame130／138／156で時計は進める。通常Windowへの表示は1280×720のGPU共有。CPUによる最終画像転送はない。自己検証のキー／右dragは自身のWindowへのSendMessageWで、実device操作の認証とは区別する。

最初の例で床下へ置いた非表示Hitboxが遠景の床端から見えたため、不要instanceをRemoveし、有効期間中だけ紫の輪郭点を登録する形に修正した。赤標的を隠す大きな不透明球も除いた。最終の近遠とCamera移動でこの欠陥がないことを確認した。Primitiveによる機能Labであり、歩行・足接触・自然な被弾／死亡animation・写実品質を認証しない。

|180frame代表計測|CoreCLR|NativeAOT|
|---|---:|---:|
|game candidate更新CPU中央値|15.5500ms|10.4995ms|
|CPU Present中央値|4.1419ms|1.1922ms|
|Forward GPU中央値（warm20除外160frame）|0.320512ms|0.047104ms|
|renderer peak allocation|82,504,240byte|82,504,240byte|

CPU更新は毎tickのgame-owned candidate構築・Physics／Logic／Combatの保存復元と全Stepを含む。共通Combat判定だけの費用ではなく、この保守的な例の構築費用は改善余地として残す。GPUはForward passだけでoverlay／共有copy／presenterを含まない。測定は別時刻で、GPU値の差をruntimeの優劣と断定しない。全GPU frame／安定60FPSは未認証。生profileは各runの`profile/`へ保存した。

## 保持した失敗・制限と次

- `window-core-v1`：例のScene namespace参照不足でCompile失敗。追加して以後の対象Buildは警告0・error0。
- `runtime-v1/v2`、旧CPU／Windowは保持。`window-core-v2`／`window-native-v1`は動作passedだが非表示球の遠景残像があり、最終描画へ修正した。
- 無効化されたsourceのCooldownが消える分岐を修正。無効化中もtimerを経過させ、再有効化でリセットできないことを両runtimeで2条件追加確認した。
- 共通Sphere Hitboxのみ。回転する剣／Box・Capsule・Mesh判定、弾の貫通／反射／homing、動くtargetとの相対CCD、武器／Inventory、animation／Root Motionとの結合、SDK／Webは残る。
- Labは1Presentにつき固定1/64秒を1tick進める。実時間accumulatorや大量戦闘の性能認証は別工程。保存はこの例の3domainであり、Camera／UI選択／HUD累計まで含む一般の全game checkpointではない。

```powershell
pwsh -File eng/play-combat.ps1
pwsh -File eng/play-combat.ps1 -Runtime NativeAOT
```

次はG6 Spawn／Wave、Inventory／Dialogue、その後SDK統合へ進む。49カテゴリ全体は継続する。
