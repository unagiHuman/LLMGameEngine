# G6 Inventory / Item使用 / 装備 — 2026-10-20

Windowsの共通APIと独立DLLゲームを実装し、CoreCLR／NativeAOTで確認した。契約は[Item／Inventory v1](../spec/scene-inventory-v1.md)、使用例は[InventoryStarter](../examples/InventoryStarter/README.md)。配布SDK／WebやG6全体は未完了。

## 公開した部品

Scene projectに`InventoryTypes`／`ItemInventory`／`InventorySnapshot`／`InventoryEffects`の4fileを追加した。

- immutable ItemCatalog／ItemDefinition、最大256定義・64slot、個数stackの補充・分割／結合・削除。weapon／armor／accessoryの3部位を同じbag slotへ予約する。
- 最大32commandのPrepare／Commit、instance／revision／restore epochを検査するplan。失敗時に成功prefixや消費だけを公開しない。2bag受け渡しも双方を検証して一括公開する。
- UUIDと完全handleのowner／使用target、再入・単一writer。消滅したownerや古いtargetでは所持品を変更しない。
- potionの回復宣言を既存GameplayHealth入力へ、装備bonusを既存Combat定義のDamageと適用damageへ接続。満タン／無効な使用targetの拒否は消費前に行う。
- `INVENT01`・最大16KiB、catalog／bag／owner定義と全slot／装備／revisionの保存。SHA256・不正状態検査後だけ交換し、Restoreで古いplanを無効にする。

ゲーム側のcandidateはPhysics／Logic／Combat／Player bag／Chestの5domain。物理overlapで実Potionを取得し、全数量が入った場合だけEntity／Colliderを削除する。Sword→Axeの交換、Armorの実被ダメージ減少、Potion消費／回復とHUD／装備instanceを同じ受理済み状態へ接続した。

## Buildと検証

証拠は`artifacts/instant-game-g6-inventory-20261020`、最終runtimeは`runtime-v1`。前工程Spawn runtime-v2の15DLLからSceneだけを限定Buildした。`build-scene.targets`で既存ProjectReferenceを固定DLLへ置換し、他のengine projectを再Buildしない。Build28.49秒・警告0／error0、Scene1DLLだけ変更・他14DLL同byte。既存SDKは上書きしていない。

CPUは2Compile／9DLL参照、Windowは4Compile／13DLL参照。両方ともEngine ProjectReference0・Engine source Compile0。ゲームをCoreCLRでBuild、NativeAOTでpublishして実行した。新SDKの生成・Sourceなし空cacheからの受入はSDK統合工程へ残す。

|確認|CoreCLR|NativeAOT|
|---|---|---|
|CPU|`cpu-core-v1`・60条件passed|`cpu-native-v2`・60条件passed|
|実Window|`window-core-v4`・180Present|`window-native-v1`・180Present|
|Item操作|使用3／装備5／移動1／受け渡し6／物理取得1|同じ|
|実Health／Combat|回復75HP・被ダメージ30・与ダメージ42、最終Player100／Enemy58|同じ|
|装備|剣18→斧24damage、敵18→armor時12、最後に攻撃+14／防御6|同じ|
|保存／失敗|装備＋所持途中の保存1／復元1、操作拒否3、保存候補失敗2、Pause切替2|同じ|
|Camera／回収|11pose・近遠／右drag＋D、renderer422/422・presenter23/23・NT9/9・Font792/792|同じ|
|通常表示画像転送|最終画像readback0／CPU画像転送0|同じ|

CPUはstack補充／分割／結合・上限、混在batch失敗保持、装備交換／予約、両bag転送失敗保持・callback再入／例外、実Health回復と満タン消費拒否、実Combat hitへの装備効果、全slot／装備保存・続行一致、checksum／状態拒否、古いowner／target・plan／threadまで確認した。無関係な全旧suiteは実行していない。

CPU5組とWindow21組、計26組の保存binary／trace／eventが両runtimeで全byte一致。PNG11組も全byte一致。`completion.json`に比較、15入力Source hash、DLL境界と生profileを記録し、`eng/record-inventory-completion.ps1`で集計する。試遊helperからのNativeAOTも追加180Presentで完走した。

## 近遠と代表費用

両runtimeの実1920×1080 near／travel／farを直接閲覧した。frame110／114／120で、同じScene・材質／光／露出・装備・actorを保持し、Camera移動中も時計を進めた。通常Windowは1280×720へのGPU共有表示。自己検証は自身のWin32 Windowへキー／dragを送る方式で、人のdevice操作とは区別する。

HUDを右上へ移して赤Enemyを覆わない配置へ修正した。左上に操作、右上に6slotと装備／HPを表示する。装備はPrimitiveで、自然な衣服・武器保持／人物animationを認証するものではない。既存の海等の画質未受理は継承する。

|180frame代表計測|CoreCLR|NativeAOT|
|---|---:|---:|
|game candidate更新CPU中央値|3.3623ms|1.5766ms|
|CPU Present中央値|7.9823ms|3.9042ms|
|Forward GPU中央値、warm20除外160標本|0.037888ms|0.033792ms|
|renderer peak allocation|83,137,328byte|83,137,328byte|

更新CPUは5domainの保存・候補構築、実Physics／Logic／Combatを含む。GPUはForward passのみでoverlay／共有copy／presenterを含まない。別時刻の測定なのでruntime間の優劣を断定せず、全GPU frame／安定60FPSは未認証。

## 失敗原本と残務

- `window-core-v1`はgameのnamespace import不足でCompile失敗。修正後、`window-core-v2`ではhelp文字の高さ不足をDirectWriteが拒否した。幅／高さを明示し直して実Windowを確認した。各logを保持。
- `cpu-native-v1`では別processのMSBuild TaskHostを起動できなかった。最終は固定DOTNET_ROOT／clean PATHと承認済みの工具実行でpublish・60条件を完了。原因をエンジン機能の失敗と混同しない。
- `window-core-v3`は機能passed。近景のHUDがEnemyの一部に重なり、取得EがCamera上下Eと重なっていたため、HUD右上・取得Lへ修正。最終両runtimeを再確認し、旧画像を保持した。
- Engineは外部domainを自動rollbackしない。例の5domain candidateはゲーム側の明示構成。Camera／選択slot／HUD累積記録を含む一般checkpointではない。
- 重量／耐久・固有属性／crafting、任意装備slot／bone socket、一般inventory UI drag、実時間accumulator、SDK／Webは残る。例の1PresentはPhysics／Logic／Combatの1/64秒tickに対応する。

```powershell
pwsh -File eng/play-inventory.ps1
pwsh -File eng/play-inventory.ps1 -Runtime NativeAOT
```

次はG6 Dialogue／Choice／分岐・表示、その後G6 SDK統合へ進む。49カテゴリ全体は継続する。
