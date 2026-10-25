# G6 Spawn / Wave — 2026-10-20

Windowsの主要経路を実装し、CoreCLR／NativeAOTで確認した。契約は[Spawn／Wave v1](../spec/scene-spawn-wave-v1.md)、使用例は[SpawnWaveStarter](../examples/SpawnWaveStarter/README.md)。G6全体、配布SDK／Web、一般Object Poolの完了ではない。

## 公開部品

Scene projectへ4fileを追加した。既存Physics／ECS、Event／Logic／GameplayScore、Rendererの実装は変更せず再利用する。

- `SpawnTypes`／`SpawnDirector`：immutable Wave／entry定義、fixed時間、既存Event条件、Box／Points範囲、seed付き乱数。最大32Wave・計128entry、各entry1024体。round robinと明示step予算、生存＋未確定枠による上限、配置試行・Wave clear待ち、Pauseを公開。
- request発行と生成確定を分離。失敗したrequestは同じticket／UUID／位置でpendingに残り、実生成後だけ完全handleをackする。liveの消失／UUID再利用は世代で照合する。無効なackの成功prefixを公開しない。
- `SpawnPhysics`：既存atomic QueueCreateBodies、生成後Owner解決、現Physicsと予約Sphereのclearanceへ接続。Collider ID／archetype構成はゲーム側が供給し、既存profile上限を維持する。
- `SpawnSnapshot`：`SPAWN001`・最大64KiB、定義hash／SHA256。乱数・due進捗／gate・cursor・pending／live・pause等を保存し、復元でeventを再発行しない。

使用例はPhysics／Director／Logicをcandidateへ用意して全domainの成功後に交換する。spawn.accepted／wave.completedを既存LogicEventBindingsとGameplayScoreへ渡し、手書きのHUDカウントだけでWave完了を判定しない。

## Buildと実動作

証拠：`artifacts/instant-game-g6-spawn-20261020`、最終runtimeは`runtime-v2`。受理済みCombat runtime-v3から15DLLを再利用し、Scene projectだけ2限定Build（8.46／7.94秒、各警告0・error0）。最終変更はScene1DLL、他14DLLは同byte。既存SDKは上書きしていない。

CPU例はCompile2／DLL参照9、Window例はCompile4／DLL参照13。Engine ProjectReference0／Engine source Compile0。各ゲームをCoreCLRでBuild、NativeAOTでpublishして実行した。新SDK生成・Sourceなし空cache受入は後続のSDK統合工程。

|確認|CoreCLR|NativeAOT|
|---|---|---|
|CPU|`cpu-core-v2`、56条件passed|`cpu-native-v2`、56条件passed|
|実Window|`window-core-v3`、180Present|`window-native-v2`、180Present|
|生成／Wave|15体を実生成・削除、3Wave開始／完了、最大生存4体|同じ|
|寿命／上限|Collider ID再利用11回、上限待ち31・条件待ち14・配置待ち5frame、配置拒否27試行|同じ|
|保存／失敗|Wave途中保存1／復元1、Pause切替2、候補失敗2で旧3domain保持|同じ|
|Camera／回収|11pose・近遠／右drag＋D、renderer426/426・presenter23/23・NT9/9・Font554/554|同じ|
|通常画像転送|最終画像readback0／CPU画像転送0|同じ|

CPUはdelay／条件とentry gate、due backlog／burst・round robin／上限、範囲・同batch予約、placement例外／再入・ack失敗の旧状態保持、世代照合、clear有無、pending／乱数を含む保存継続、実Physics生成失敗→再試行／削除まで確認した。無関係な全旧suiteは再実行していない。

CPU保存／trace4組＋Window保存／trace／event18組＝22組は全byte一致。PNG10組も全byte一致。比較・15入力hash・DLL境界・profileを`completion.json`へ記録し、`eng/record-spawn-wave-completion.ps1`で集計できる。起動helperのNativeAOTも追加180Presentで完走した。

## 近遠と代表費用

両runtimeの実1920×1080 near／travel／farを直接閲覧。同Source／runtime・Scene・材質／照明／露出／色処理で、frame114／118／124、同じ4体の緑Sphereが生存している区間を確認した。時計は連続して進める。通常Windowは1280×720へのGPU共有表示。自己検証のキー／dragは自身のWindowへのSendMessageWで、人によるdevice操作とは区別する。

Primitiveによる機能Labであり、人物animation／自然な接触・写実品質は認証しない。削除したinstanceは実Removeし、画面外へ置いて隠す方式を使わない。既存の海などの画質未受理は継承する。

|180frame代表計測|CoreCLR|NativeAOT|
|---|---:|---:|
|game candidate更新CPU中央値|7.5074ms|2.7868ms|
|CPU Present中央値|5.7181ms|1.8263ms|
|Forward GPU中央値、warm20除外160frame|0.079872ms|0.029696ms|
|renderer peak allocation|82,799,952byte|82,799,952byte|

CPUはgame-owned candidate構築・3domain保存復元、配置、実Physics／Logicの全更新を含み、director単体の費用ではない。GPUはForward passのみでoverlay／共有copy／presenterを含まない。別時刻の計測でありruntime間の優劣を断定せず、全GPU frame／安定60FPSは未認証。生profileは各runのprofile/へ保持した。

## 保持した失敗と残務

- `window-core-v1`は3Wave・15体を終えたが、ack時にFrame.Blockedが消え、上限／条件／配置の診断検証でfailed。Acknowledgeで同stepの理由を保持し、CPU1条件を追加して最終両runtimeを再確認した。旧runtime-v1／CPU結果と実Window原本を保持。
- `window-core-v2`／`window-native-v1`は機能passed。Camera移動撮影と自動despawnが重なり敵が消えたため、同じ敵が生存するframe114／118／124へ確認区間を移した。最終両Windowを再確認し、旧画像も保持。
- 共通directorはarchetypeからのNPC／Combat／HP／Prefab構成を自動化しない。例の4Collider枠の再利用は一般Object Poolとは区別する。Navmesh選点・任意形状clearance、大量生成性能、実時間accumulator、一般全game checkpoint、SDK／Webは残る。
- 例は1Presentごとにdirector0.1秒／Physics1固定tickを進める。保存は3domainとgate／寿命設定で、Camera／全UIの保存ではない。

```powershell
pwsh -File eng/play-spawn-wave.ps1
pwsh -File eng/play-spawn-wave.ps1 -Runtime NativeAOT
```

次はG6 Inventory／Item使用・装備、Dialogue、その後SDK統合へ進む。49カテゴリ全体は継続する。
