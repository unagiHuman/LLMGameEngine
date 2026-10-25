# G6 Navigation / NPC — 2026-10-20

Windowsの主要経路を実装・確認した。公開契約は[Navigation / NPC v1](../spec/scene-navigation-npc-v1.md)、独立DLL例は[NavigationNpcStarter](../examples/NavigationNpcStarter/README.md)。G6全体、配布SDK template、Webの完了ではない。

## 実装

`Engine.Gameplay.Scene`へ次の4fileを追加した。既存Physics／Renderer／Gameplay Kitの実装は変更していない。

- `NavigationGraph`：最大4096node／32768有向edge。XZ・4方向のGrid、正の進入cost、任意のWaypoint graph。GridはManhattan下界、Waypointはzero heuristicのA*。同値の順序を固定し、到達不能・不正endpoint・探索予算切れを区別する。最寄りnodeと到達可能な最遠nodeを公開。
- `NavigationAgent`：fixed位置・速度・時間、移動指示、Pause／Resume、複数edgeの移動。途中の再指示は現在edgeを保持し、完走後に新経路へ進む。失敗時に旧経路／進捗を保持する。
- `NpcPerception`／`NavigationPhysics`：距離／dot視野・現在Worldの実Raycast、明示音刺激、可視優先と距離／UUIDによるTarget選択。音は報告位置のみを返し、隠れた対象の現在位置を漏らさない。世代が違う音刺激は対象と結び付けない。
- `NpcController`：Patrol／Chase／Flee／Investigate／Attack／Blocked／Idle。可視対象へのcooldown付き攻撃要求、期限付き記憶、失見時の捜索、記憶期間中の逃走、巡回復帰。攻撃は既存`GameplayEvent`へSource／Targetのidentityを付けて公開し、Damage適用はゲーム側に残す。

`NAVAG001`／`NPCBR001`はbounded binary＋定義hash＋SHA256。経路／区間進捗・pause、tick／巡回index／状態／cooldown／対象記憶を保存する。候補全体を検査してから公開し、破損／異なる定義／切れたpayloadで旧状態を保持する。復元でeventを再発行しない。単一writer threadを維持する。

## Buildと製品

証拠root：`artifacts/instant-game-g6-navigation-20261020`。最終製品は`runtime-v3`。受理済みG5 SDK v3の15DLLを基準に、Scene projectだけ3回限定Build（8.97／7.41／8.11秒、各警告0・error0）。最終の変更は`Engine.Gameplay.Scene.dll`だけ、他14DLLはG5 SDKと同byte。既存SDKを上書きしていない。

CPU例は1 Compile／9 DLL参照、Window例は3 Compile／13 DLL参照。両方ともEngine ProjectReference 0・Engine source Compile 0。CoreCLR／NativeAOTの実製品を別々にBuildして実行した。新規SDKの生成／空cache受入は次のSDK統合工程に残す。

## 動作確認

|対象|CoreCLR|NativeAOT|
|---|---|---|
|CPU|`cpu-core-v4`、61条件passed|`cpu-native-v2`、61条件passed|
|実Window|`window-core-v4`、180Present|`window-native-v2`、180Present|
|操作／行動|5状態・攻撃要求19・音5・Pause／Resume2・保存1／復元1|同じ|
|壁／失敗|壁右への実迂回・半径を含むclearance358回、遮蔽中のInvestigate30frame、不正保存1拒否|同じ|
|Camera|12pose・右drag＋D実入力、native近景／移動／遠景|同じ|
|回収|renderer514/514、presenter23/23、NT9/9、Font566/566|同じ|
|通常画像転送|最終画像readback0／CPU画像転送0|同じ|

CPUは重み付きGridの迂回、向き付きWaypoint、探索予算、途中再指示、失敗時保持、保存継続、single writer、実Physics遮蔽、視野／距離、音位置／世代、target選択、全状態の代表分岐、攻撃間隔と対象消失を確認した。上限の全組合せ・全旧suiteの再実行はしていない。

Window self-testの操作は`SendMessageW`で自身のWindowへ送り、既存Input adapter／Free Cameraを通す。人によるdevice操作・gamepad等の実機確認とは区別する。

最終のCPU保存／trace4組＋Window保存／trace／event14組＝18組は、両runtime間で全byte一致。PNG7組も全byte一致。`completion.json`に比較・DLL境界・13入力hash・測定を記録し、`eng/record-navigation-npc-completion.ps1`で集計できる。起動入口も確認済みNativeAOT製品から追加180Presentで正常終了した。

## 見た目と費用

両runtimeの実1920×1080 `near.png`／`travel.png`／`far.png`を直接閲覧した。frame130／138／156、同Source・runtime・Scene・材質・照明／露出／色処理、NPC時計は連続して進める。通常Windowは1280×720へGPU共有表示する。初期近景の壁によるNPC隠れを同じ側のCameraへ修正し、最終は青NPC・対象・壁端の接続と全景の緑NPC、距離移動中の表示を確認した。

Primitiveによる機能例であり、自然な人物の歩行・足接触・Root Motion・写実品質は認証しない。NPCはkinematic表示で、Physics Characterを駆動しない。全水際など既存の海の画質未受理は継承する。

|代表測定|CoreCLR|NativeAOT|
|---|---:|---:|
|NPC2体Update CPU中央値|0.2986ms|0.1130ms|
|CPU Present中央値|10.7396ms|5.4981ms|
|Forward GPU中央値、warm20除外の160frame|0.038912ms|0.038912ms|
|renderer peak allocation|82,447,632byte|82,447,632byte|

同じ180frameの生profileは各runの`profile/producer-*.ndjson`ほかへ保存した。Forward GPUはoverlay・共有copy・presenterを含まない。測定時刻が違うためruntimeの速度差の断定や、全GPU frame・安定60FPSの認証には使わない。

## 失敗と修正を保持

- `cpu-core-v1`：fixtureのparams引数でtarget-typed `new`が曖昧になりCompile失敗。明示型に修正し、最終両runtimeを実行した。
- `window-core-v1`：旧helperのmodel引数が残り起動拒否。今回の2引数へ修正。
- `window-core-v2`：共有capsule Meshを二重登録し、既存のID重複検査が拒否。例側でgeometry handleを共有した。
- `runtime-v1/v2`、旧CPU／Windowを保持。`window-core-v3`／`window-native-v1`は正常終了したが近景の壁隠れを改善。Fleeが失見後に脅威位置へInvestigateしていた分岐は、記憶期間中も逃走するよう修正し、CPU1条件と最終両Windowで確認した。

## 起動・残務

```powershell
pwsh -File eng/play-navigation-npc.ps1
pwsh -File eng/play-navigation-npc.ps1 -Runtime NativeAOT
```

右drag／WASD・QEで自由Camera。1／2で対象の壁左／右、Nで音、PでNPC停止再開、F5／F9でNPC保存復元、F10で終了。デモのsensorは360度、方向付きFOVはCPU検証。Nav保存にはtarget選択・Camera・HUDの累計を含めない。

次はG6 Combat／Spawn／Inventory／Dialogueを順に共通化し、その後SDKへ接続する。Navmesh・dynamic障害物・local avoidance、Physics Character／Jump／Slope／Stepとanimation結合、一般CombatのHitbox／Projectile／Damage／Knockback、全game checkpoint、Webは未実装。49カテゴリ全体は継続する。
