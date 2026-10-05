# C#決定論的Physics：分岐計画と実装順序

2026-10-05「次の作業にはいってください」で[可変地形とCapsule ControllerのSession](physics-mutable-controller-progress.md)を追加。Joint／Terrain・Body制作接続後の新MUTCTL15は、Ground／段差／保留床targetの完全owner、寿命変更時の再probeと旧段差証明解除、唯一のRIGSES14と単一64Hz Step、後段System／RNG失敗時の全保持を扱う。両Runtime計8,200検査・4別PID128Tick・42全bytes比較に成功した。次は新Controller sceneの可視Lab／Game／SDK Console。[公開C#契約](../spec/physics-mutable-controller-v15.md)のstatic／並進kin地形限定で、dynamic push／回転床・長期性能／他Target／G5は別工程。以下のJoint／地形／Controller未実装と「次」の表現は各時点の履歴として読む。

2026-10-05「次は可変Bodyの可視Lab／SDK Console接続」で[可視Lab／SDK5の追加](physics-mutable-development-progress.md)を実装。公開MutableRigidSessionの3形状生成／削除・ID再利用、完全handleと構造Trigger所有者、MUTGAME1／PHYLAB12、Entity／Field Consoleと実Reloadを接続した。新Profile統合は両Runtimeの1,828検査・47全bytes比較180,523,423bytes、6別PID128Tick再開、実Lab／Consoleと正常資源回収を確認。実行中関連212＋共有155入力・private451製品は変更0。失敗原本、削除token修正、報告メタデータと追加CLI／旧回帰を進捗で区別する。一般Joint／地形編集、長期性能／他Target／G5／正式保存点は後続。以下の可変Body可視／SDK接続が未実装という記述は各時点の履歴として読む。

2026-10-05「つぎよろ」で[可変RigidBodyと一般ECS Session](physics-mutable-session-progress.md)を追加。旧Capsule専用Session／SDK v4と別profileで、Body生成・削除、FIFO構造変更、ID再利用／generation、構造trigger、完全RIGSES12を実装。Windows両Runtime／repeat各1,155検査・182行全bytes一致、新旧計4別PID128Tick、旧ECS各341と固定SHA維持を確認。26全bytes比較／13,630,709bytes、実行中107入力・59 private file変更0。[v12契約](../spec/physics-mutable-session-v12.md)と集計メタデータ修正／境界・未認証範囲を進捗で区別する。一般Joint／Plane／Mesh編集とSDK可変Body Consoleの接続は別工程。

2026-10-04「一般ECSとSDKのConsole／Reload接続」で[一般ECS・SDK Console / Reload](physics-ecs-development-progress.md)を追加。[事前契約](../spec/physics-ecs-development-v1.md)のHost所有schema・安定FieldId・構造変更/RNG/完全Snapshot、固定Physics root adapter、汎用開発境界、SDK v4/可視Consoleと両ゲームRuntimeのReloadを実装。2026-10-05に限定集計passed。両RuntimeのECS各341/境界各217、Sample/SDK各2,507 CPU検査・340行一致・8別PID128Tick再開、4 Console/Reload各22検査/28 controlsと正常14 Renderer ownerを確認。関連298入力とprivate製品144fileは変更0。共有描画/GravityGate/旧Console probeの全Source変更を記録し、全Source保存点とは認証しない。一般mutable rigidbody topologyや原W29〜48/G5全体の完成とは区別し、以下の一般ECS/SDK Console未接続の記述は履歴として読む。

2026-10-04「進めてください」で[Physics Walkのゲーム側・SDK接続](physics-walk-game-progress.md)を実装。固定Entity Scene/入力/pose描画/完全PHYWALK1を公開APIだけの64Hzゲームにし、SDK v3と専用CLIへ接続した。Sample/SDKのCoreCLR/NativeAOT各451検査、433行全bytes一致、8別PID128Tick再開、実GPU各174操作/83Step/175Frame・資源0、282Source変更0を確認。前LabからPhysics/Session関連57Sourceは変更0。一般ECS/構造変更、SDK Console/Reload、長期/性能/他Target/G5/正式保存点は後続。以下のゲーム側sample/SDKが次候補という記述は履歴として読む。

2026-10-04「よろしく」で[Entity Sessionの可視Lab接続](physics-session-lab-progress.md)を追加。公開Entity操作/pose/UUID出所、実pendingと適用tapeを持つ完全PHYLAB10・11番目シーンを実装した。Windows両Runtime各837主要検査・635行全bytes一致、通常/段差途中の4別PID128Tick再開、実GPU各597操作/553Step/598Frame・正常資源0を確認。最新GPU専用追加確認は両Runtime各4検査、GUI pending/final全Save一致。並行描画helper変更/追加による全Source監査failedを原本保持し、正式freezeは未認証とする。旧数値/Session/10シーンは維持。次の候補はゲーム側sample/SDKへの固定Scene・入力記録・pose・完全保存の統合。以下の「次はLab」等は各時点の履歴として読む。

2026-10-04、追加「次よろしく」でW44/W45の限定[固定Entity Physics Session](physics-session-progress.md)を追加。[v10契約](../spec/physics-session-v10.md)の最大96 UUID/全Collider一対一登録、Entity入力/terrain target、Body/Mesh pose・Ground/Trigger写像、nested pending/段差途中の完全PHYSES10を実装。Windows両Runtime/repeat各55,811検査・17,319行/24,105,046bytes一致、15領域別PID128Tick再開、120Source実行中変更0、旧v9固定SHA維持。旧60Hz/EntityHandle/数値/保存は変更せず、SessionとProbeの2 lock graphだけを必要なProject参照へ更新した。一般mutable ECS/構造変更/RNG/SDK・Console、dynamic push/回転platform、長期/性能/ARM64/G5/正式保存点は後続。今回はGPU/Labを変更・再検証していない。次は可視LabのEntity入力/pose/保存をSessionへ接続する。以下の固定Session未実装記述は各時点の履歴として読む。

2026-10-04、追加「次よろしく」でW43/W44/W47の限定[Capsule controller](physics-controller-progress.md)を追加。[v9契約](../spec/physics-controller-v9.md)の直立Capsule/static・並進kin terrain、slide4・6.25cm step/低速64Tick経路・serial carry・Jump・pending完全PHYCTL09を実装。Windows CoreCLR/NativeAOT/repeat各53,392検査/16,841行全bytes一致、13領域別PID128Tick再開、104Source実行中変更0、旧v8 SHA維持。最終Lab v3は両Runtime各359検査/実GPU・504操作/470Step/505Frame・286行State一致・163Source変更0、各Renderer Created229/Destroyed229/live0/allocation0。低速step不具合と共有描画Source変更の失敗runを保持した。次はW44固定Entity登録/64Hz入力/pose/完全Snapshotを持つPhysics Sessionの限定統合を優先する。一般ECS/SDK/Console・dynamic押し返し・回転platform・長期/ARM64/G5/正式保存点は後続。以下のcontroller未実装記述は各時点の履歴として読む。

2026-10-04、追加「次よろしく」で[並進Kinematic・移動床](physics-kinematic-progress.md)を追加。[v8契約](../spec/physics-kinematic-v8.md)の固定姿勢/目標batch・無限応答mass、摩擦/Joint/相対CCD・wake/quiet抑止・pending完全PHYKIN08を実装。Windows CoreCLR/NativeAOT/repeat各48,698検査/15,495行bytes一致、11領域別PID128Tick再開、99Source変更0、旧v7 SHA維持。9番目KinematicPlatforms Labは最終v2で両Runtime各341検査/実GPU・417操作/388Step/418Frame、273行raw一致、150Source変更0、資源残存0。共有描画Source変更による初回Lab失敗とProbe/restore失敗を保持。並進各成分1/8m/Tick以内、固定姿勢、無限mass同士は目標を止めない。一般controller/ECS/SDK/Console、回転kin、長期/性能/ARM64/G5/正式保存点は後続。以下のKinematic未実装/「次」は各時点の履歴として読む。

2026-10-04、「次進めて」で[World Query・Filter・Trigger](physics-query-filter-progress.md)を追加。[v7契約](../spec/physics-query-filter-v7.md)の全primitive/有限Mesh Raycast・exact overlap・限定並進ShapeCast、mutual Layer/Mask・個別pair除外・Tick終端Enter/Stay/Exit・PHYQRY07を実装。両Runtime/repeat各47,626検査/15,261行bytes一致、10領域別PID128Tick再開、94Source変更0。8番目QueryTriggers Labは最終v5で両Runtime各322検査/実GPU・380操作/355Step/381Frame・260行raw一致・140Source変更0・資源残存0。ShapeCastは各成分1/8m以内・回転なし・非initial4096raw近接帯、TriggerはTick終端sampleで連続検出ではない。次はKinematic/移動床、一般World/ECS/SDK統合。ARM64/長期/性能/G5/正式保存点は後続で、以下のQuery/filter/trigger未実装は各時点の履歴として読む。

2026-10-04、「Mesh CCDとCapsuleの一部境界配置に対応して」で[静的Mesh CCDとCapsule境界](physics-mesh-ccd-progress.md)を追加。[限定契約](../spec/physics-mesh-ccd-v6.md)の有限全primitive回転sweep・Joint closure/独立normal basis・証明付きCapsule外周退出・PHYMESH6/旧5移行・停止後の接触を検査するSleepを実装。Windows CoreCLR/NativeAOT/repeat各47,247検査/15,075行全bytes一致、9領域別PID128Tick再開、86Source変更0。7番目MeshCcd Labは最終v2で両Runtime各301検査/実GPU・247行raw一致・126Source変更0・Renderer残存0。一般凹境界/未証明回転近接は明示拒否し、TOIは4096raw近接帯。次の共通依存はWorld Query/filter/trigger/kinematic・一般World統合。ARM64/G5/長期/正式保存点は後続で、以下のMesh CCD未対応は各時点の履歴として読む。

2026-10-04、追加「次よろしく」でA6/W35の[静的Triangle Mesh / BVH](physics-static-mesh-progress.md)へ進んだ。[限定契約](../spec/physics-static-mesh-v5.md)の決定論Cook・有限全primitive接触、摩擦/Joint/Sleep/PHYMESH5、6番目Terrain Labを追加。Windows両Runtime/repeat各46,404検査/14,794行bytes一致、8領域128Tick別PID再開、Lab両Runtime各282検査/実GPU/正常資源0。Mesh CCDと一般凹patchのCapsule外側支持は未対応として明示拒否する。次の依存はWorld Query/filter/trigger/kinematic・一般World統合。長期/クロスCPU/ARM64/G5/正式保存点は未認証で、下記の旧「次」は履歴である。

2026-10-04、追加「joint付きccdよろ」でA10/W42の限定Joint CCDを[実装・主要経路確認](physics-joint-ccd-progress.md)した。32row Schur/32同時normal、dynamic連結伝播、Hinge limit/Motor cap、累積position guardとPHYCCD04を追加。Windows CoreCLR/NativeAOT・CoreCLR repeat各44,284検査/14,162行bytes一致、7領域別PID128Tick再開。JointCcd Labは両Runtime各179検査/実GPUと通常終了の資源0。保証不能な回転近接・rank・位置予算の拒否を保持し、一般ragdoll全姿勢/長期・Mesh/一般World・ARM64/G5/正式保存点は後続。

2026-10-04、追加「新形状のCCD、Sleep／Island、可視Lab」で、A10/W42・A11/W43・A15/W47の限定部分へ進んだ。[事前契約](../spec/physics-activity-lab-v3.md)と[結果・起動](physics-activity-lab-progress.md)を参照。Windows両Runtime/repeat各42,305検査・13,785行bytes一致、別PID128Tick再開を確認。Lab両Runtime各160検査・実Vulkan操作と通常終了の資源0。CCD/島単位のsleep/wake/完全保存は実装済みだが、JointCCD・Mesh・一般World接続・長期性能・ARM64/G5/正式保存点は残る。下記の旧「次」は履歴である。

2026-10-04、追加「じゃあそれをよろしく」でA5/W34の限定Capsule・flat Compound/full慣性/ChildId/全Snapshot・小型ragdollへ進んだ。[事前契約](../spec/physics-shapes-v2.md)と[結果・API・制約](physics-shapes-progress.md)を参照。Windows両Runtime/repeat各41,715検査/13,501行全bytes一致、別PID128Tick再開と2m/gravity−8の512Tickを確認。接触とJointの競合を最大32rowの連立/nullspace position補正で解消し、旧契約/予算を保持した。次はSleep/Island、可視Lab、新形状CCD、Mesh/一般World統合。大規模・長期/ARM64/G5/正式保存点は未完了で、下記の旧「次」は各時点の履歴として読む。

更新日: 2026-10-03。ユーザー依頼「ブランチを分岐して、C#による決定論的な物理エンジンの計画を進めてほしい」、追加回答「計画を固め、最小構成の実装・検証まで進める」に対応する。

ブランチ: `codex/deterministic-physics-plan`。分岐元: `codex/sample-project-open`、HEAD `299815c021c0077cae60aa1af624d87406461780`。描画・Shader関連の未コミット編集を保持して分岐したため、HEADだけでは現在の作業ツリー全体を表さない。既存変更を本Physicsの変更や検証成果へ混ぜない。

参照: [原長期計画](CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)§8/9/17/22、[原104週計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)P4 W29〜48、[数値v0事前契約](../spec/physics-numerics-v0.md)、[限定Sphere基盤](../spec/deterministic-physics-foundation-v1.md)、[数値試作](../spec/numeric-prototype.md)、[ADR0004](../adr/0004-windows-foundation-selection.md)、[UE機能対応](../spec/ue-rendering-capability-roadmap.md)E03/E04。原計画本文と旧goldenは維持する。

## 到達目標と現状

同じSimulation仕様・初期State・入力・Cook済みPhysics Assetに対し、認証したx64/ARM64・CoreCLR/NativeAOTでPhysics/Gameplayの正規Stateをbit一致させる。Managed C#、固定Tick、明示入力、再開可能な全Snapshot、局所診断を必須とする。描画/MLのfloatはPresentation側へ閉じる。

着手前の既存基盤は`Fix64`のscalar Q32.32、1軸`Engine.Simulation`、P6の1sphere対静的AABB/floor。A0の限定Sphere接触に続き、A1のQuaternion/Matrix/慣性と自由回転剛体を[実装・主要経路確認](physics-rotation-progress.md)した。その後、下記の回転接触と摩擦/Joint/限定CCDへ進んだ。一般World Snapshotは後続。P6や描画の成功をG5通過として扱わない。

追加の回転Box/角Impulse依頼で、A2/A3/A4/W31〜33とA8/W37の限定[接触World](physics-contacts-progress.md)へ進んだ。15軸SAT/face・edge manifold、normal回転有効質量、Sphere/OBB/Planeの全SaveとWindows独立oracleを確認した。

追加の「摩擦・warm start・Joint・CCDをよろしく」で、A7/A8/A9/A11の限定[RigidDynamicsWorld](physics-dynamics-progress.md)へ進んだ。永続anchor/cache/2接線摩擦、Ball Socket/Hinge/limit/motor、Sphere CCD、全SnapshotをWindows両Runtime各32,389検査/12,174行bytes一致・別PID128Tick再開で確認。次はCapsule/Compound/Mesh、sleep/island/一般World接続・可視Labと大規模/長期fixture。Box CCD/ARM64/G5/正式保存点は未完了。

着手後、同じ作業フォルダの別チャットが`Engine.Gameplay.DeterministicPhysicsWorld`と限定基盤probeを実装中と判明した。A0ではSolverの重複作成を避け、こちらは独立`Engine.Physics`の製品数値候補・BigInteger oracle・補足物理検証を追加し、その基盤の主要経路を確認した。後続の回転接触は`Engine.Physics`の別契約として実装している。基盤のper-product Dotと本候補のone-round Dotは別契約で、無断で入れ替えない。Quaternion/慣性を含むW29/W30全体の完成とは区別する。

## 所有と接続

```mermaid
flowchart LR
  Core[Engine.Core scalar Fix64] --> Math[Engine.Physics 数値候補]
  Math --> Rigid[自由回転Sphere / Box]
  Input --> Rigid
  Rigid --> RigidSave[回転全Snapshot / canonical hash]
  Rigid --> ContactWorld[新Sphere / OBB / Plane接触World]
  ContactWorld --> ContactSave[接触World全Snapshot]
  Rigid --> Dynamics[摩擦 / Joint / Sphere CCD World]
  Dynamics --> DynamicsSave[全contact cache / JointState Snapshot]
  Dynamics --> Shapes[Capsule / Compound / full inertia / Joint nullspace]
  Shapes --> ShapeSave[全shape / child / Joint / contact Snapshot]
  Core --> Physics[Gameplay内の限定Sphere基盤]
  Input[記録済みIntent / Impulse] --> Physics
  Physics --> Save[限定完全Physics Snapshot / canonical hash]
  Physics --> Presentation[後続Presentation Snapshot]
  Probe[Engine.Physics.Probe 独立oracle / Replay] --> Math
  Probe --> Physics
  Adapter[後続Simulation / Gameplay adapter] --> Physics
```

|責務|実装位置/予定|境界|
|---|---|---|
|Scalar|既存`Engine.Core.Numerics.Prototypes.Fix64`|旧契約を維持。製品math移行は新ID/adapterで行う|
|製品数値候補/自由剛体/接触・Dynamics World|新`src/Engine.Physics`|Vector/Quaternion/Matrix/慣性、自由剛体/SAT、摩擦/warm/Joint/限定CCD/完全Save。OS/GPU/Console/壁時計へ依存しない|
|限定Sphere基盤|並行追加の`src/Engine.Gameplay/DeterministicPhysics*`|独立所有・固定topology。今後一般Physicsへ抽出する依存を評価|
|Lab/検証|新`src/Engine.Physics.Probe`、`eng/verify-physics.ps1`|独立oracle、Runtime比較、新process復元、失敗原本|
|ECS接続|後続adapter|BodyIdとEntityId/generationの対応、固定System順、command/eventを正規化|
|Game/開発接続|後続schema/adapter|既存GameStateがSphereBody固定であるため、新schemaと明示migrationが必要|
|描画|後続Physics Lab可視表示|Physics Stateの片方向抽出。可視成功とraw認証を分ける|

## 受入単位と原計画の対応

原P4は20相対週・人間400時間の見積仮定。以下は依存順であり、暦日や今回全工程の完成を約束しない。各内部Stateを追加した段階でSnapshotも拡張し、W44まで保存設計を後回しにしない。

|段階|原週|作業/成果|先へ進む条件|
|---|---|---|---|
|A0 最小縦断|W29/30/31/32/37/38/44の限定部分|Vector/sqrt数値候補、並行のSphere/floor/static AABB、sweep-and-prune、normal impulse/摩擦/warm cache、限定完全Snapshot|数値独立oracleと基盤の妥当性・raw比較・新process復元・失敗保持|
|A1 製品math/剛体|W29〜30|Quaternion/Matrix/慣性、world/local角速度、正規化周期、dot丸め、数値範囲|独立oracle、回転解析、物理単位・中間overflow予算を試験前固定|
|A2 Broadphase|W31|AABB、static構造、deterministic sweep-and-prune候補|全探索oracleとpair集合・順序一致、同座標/BodyId tie|
|A3 Sphere接触|W32|Sphere–Sphere/任意Plane/回転Box、退化とfeature ID|接触距離/法線/点の独立幾何oracle|
|A4 Box|W33|15軸SAT、face/edge manifold、clip順/tie|分離/完全重なり/平行軸/面稜頂点golden|
|A5 Capsule/Compound|W34|必要pair、stable ChildShapeId、形状上限|ragdoll形状構成、未対応pair明示拒否|
|A6 Static Mesh|W35|固定cook、量子化、triangle feature、deterministic BVH|同じCook bytes/hash、degenerate/one-sided規則|
|A7 Manifold|W36|永続点、local anchor、削減順、cache key|点の安定性、全cache Snapshot再開一致|
|A8 Solver|W37〜39|回転有効質量、摩擦、warm start、位置安定化、固定Substep|運動量/energy/stack/摩擦を独立判定、対応質量比/速度域を事前固定|
|A9 Joint|W40〜41|Ball Socket/Hinge/limit/限定Motor|anchor/angle誤差、競合、退化、有界motor impulse|
|A10 Island/Sleep|W42|stable island/constraint順、sleep/wake|counter/ID履歴/順序を含む再開一致|
|A11 Query/CCD|W43|Raycast/overlap、限定sphere/capsule sweep、kinematic|同距離tie、指定速度域、unsupported形状をManifest化|
|A12 完全World接続|W44|ECS/Gameplay/Contacts/Impulse/Sleep/allocator/pending/RNG/events|途中の全World Snapshotと未中断suffix一致、first divergence|
|A13 認証|W45|x64/ARM64、CoreCLR/AOT、同Profile/Input/Cook|実行したmatrixの毎Tickbytes/hash一致。未実行Targetを明示|
|A14 最適化|W46|SoA/再利用、独立island並列候補|single-thread oracle維持。worker数非依存不成立ならsingle-thread認証|
|A15 Physics Lab/G5|W47〜48|stack/振り子/ragdoll/階段/斜面/外乱、長時間複数seed|決定性Reportと独立安定性Report、性能/対応範囲を確定|

将来のUE相当はE03の汎用rigid body/ragdollから拡張し、E04のfracture/cloth/soft/fluid/vehicleを別工程として残す。原v1外の動的凹Mesh・全形状CCD・学習歩行を今回のv0へ混ぜない。高度な機能は上位目標から削除せず、Physics/Asset/Animation/描画の依存と追加受入を後から定義する。

## 最小構成の作業カード

|ID|実装物|主要確認|
|---|---|---|
|PHY-001|数値v0と限定Sphere基盤の事前契約を保存|原数値/旧schemaから変更範囲を分離|
|PHY-002|immutable Vector3、one-round Dot/Cross、integer sqrt/normalize|BigInteger oracle/zero/tie/overflow|
|PHY-003|並行追加のbounded Sphere World/candidate Tickを確認|自由運動/拒否時の全State保持|
|PHY-004|並行追加のordered floor/pair/normal impulse/摩擦を確認|momentum/energy/床/退化/Authoring順序|
|PHY-005|独立所有の完全binary Snapshot、復元、差分確認|warm cacheを含む途中再開、新process、壊れた版/状態の拒否。Pending queueは基盤に存在せず、後続|
|PHY-006|PowerShell7 locked restore、CoreCLR/AOT、run保存|全Tickbytes/raw/hash比較、source前後hash、性能は観測のみ|

## 検証と完了判断

日常確認は追加した数値/Physics/保存のCPU主要経路のみ。旧scalarのSourceと凍結fixtureを保持し、新Vectorは独立oracleで確認する。今回は旧numeric probe全3155検査を再実行していない。GPU資源/描画を変更しないためGPU再試験は不要。一般PhysicsをRendererへ接続した段階で該当GPU経路を追加する。

実行は新しい`artifacts/physics/run-<UTC>/`へ保存。共通仕様fingerprintと正規Stateを実行metadataから分離し、source hash・Build hash・各PID/runtime・input/fixture hashを保持する。比較器はhash改変とhash再計算済みのpayload差の負対照を検出する。ARM64/他OS、旧機能全回帰、fresh clone/hosted CI/正式保存点は今回の通常確認に含めない。

Snapshotへ永続Stateを追加する際はwarm impulse、manifold local anchor/feature、sleep counter、ID high-water/generation/free-list、pending/events/RNG、math/solver/cook fingerprintまで追跡する。再構築可能なcacheは、その順序を再構築できること自体を試験する。

A0が通れば、数値候補と限定Sphere基盤をそれぞれ「最小構成を実装・Windows主要経路確認済み」と報告してA1へ進める状態にする。G5は未達のまま。製品数値範囲/Joint誤差/stack/CCD/Physics p95/GCの予算は別の事前fixtureで固定する。性能未達だけで開発全体を停止せず、失敗結果を保持し改善Backlogへ記録する。G5で成立しない場合は原計画の8〜24週再見積もりを行う。

## 今回の実行結果

### 実装と修正

`Engine.Physics`へimmutable Vector3、checked演算、one-round Dot/Cross、UInt128 integer sqrt/Length、zeroを拒否するNormalizeを追加した。独立`Engine.Physics.Probe`はBigInteger有理数/Newton sqrt oracle、正負tie・Int128/long境界・固定seed、物理の解析/衝突/床、完全Save bytes、拒否/隔離と新process再開を検査する。外部Physics依存は追加せず、新projectのlockを固定した。

並行追加された限定Sphere基盤をレビューし、以下を修正した。

- **自己Saveの復元失敗:** 合法な速度・半径から1rawずつの斜め中心差へ到達し、非unit法線をcacheへcommitしていた。元の[失敗run](../artifacts/physics/initial-probe-20261003-a/report.json)と[tiny Snapshot](../artifacts/physics/initial-probe-20261003-a/tiny-contact.bin)を保持。微小lengthでは最大成分でrescaleしてから正規化し、自己復元・速度反転・momentum/energy・unit法線の回帰を追加した。最初の試行は開発中の非正式runで、[失敗context](../artifacts/physics/initial-probe-20261003-a/failure-context.json)にSource取得時点とBuild hashの条件を記録する。
- **固定topologyの保持:** `Restore`が別Body集合・別設定を受理していた。固定Sphere定義、Box定義、Settingsの同一性を復元前に確認し、拒否時の旧Save bytes保持を検査した。別World生成は`Load`を使う。

### Windows主要経路の結果

```powershell
pwsh -NoProfile -File eng/verify-physics.ps1 -OutputDirectory artifacts/physics/run-20261003-reviewed-v1
pwsh -NoProfile -File eng/verify-physics-foundation.ps1 -OutputDirectory artifacts/physics/foundation-after-review-20261003-v1
```

|確認|結果/原本|
|---|---|
|数値oracle＋補足Physics|[main report](../artifacts/physics/run-20261003-reviewed-v1/report.json)。CoreCLR/NativeAOT各4,643検査、CoreCLR別PID repeatも4,643成功|
|全payload|各4,171行、全bytes一致。内訳: 数値3,656行、Sphere Save515行。SHA256 `062f0e5b6a56a82095d83a5df1eb3a409b6aa6fc9b4586f8a4abaccbd6009b6b`|
|完全Snapshot再開|両Runtimeの別PID再開、全128Tick suffix bytesと最終binary一致。warm cacheが有効な床接触中から復元|
|比較器|payloadだけ改変/再hash済み差分を共に拒否、最初の行を特定。binary差分はbyte offsetを扱う|
|Source/Build|実際にcompileするCore/Gameplay/Physics/Probeとproject/lock/config/spec/scriptの36files前後変更0。Build hash/PID/command/logを保存。未commit作業ツリーの確認|
|wrapper|8コマンド、32script確認成功。NuGet auditを有効にしたlocked restore|
|基盤の直接回帰|[foundation report](../artifacts/physics/foundation-after-review-20261003-v1/report.json)。各Runtime265検査/1,344Tick、static Box、摩擦、stack、Broadphase oracle、Raycast/overlapと完全新process再開に成功。基盤script側のNuGet auditはoffline/unverified表記で、上記の別runではaudit有効|

ここまでを「数値候補と限定Sphere基盤を実装・Windows主要経路確認済み」とする。数値候補のone-round Dotは限定Sphere基盤へ未接続。基盤のQueryはRaycast/overlapの限定範囲が追加されているが、shape cast/CCD/一般controllerは後続。G5、ARM64/他OS、正式保存点、全旧回帰、fresh clone/hosted CI、GPU/可視Physics Labは未検証。

### 次の作業と既知の制限

追加の「次よろしく」でA1/W29b・W30の自由剛体へ進み、[事前契約](../spec/physics-rotation-v0.md)と[結果](physics-rotation-progress.md)を追加した。Quaternion/Matrix/慣性・world L・force/torque/重心外Impulse・完全Saveを実装。Windows各Runtime9,739検査、7,385行全bytes一致、回転中の128Tick別PID再開を確認した。その時点の後続接触/Joint/CCDへは上記の追加実装で進んでいる。既存Prototype/Saveの一括置換はしない。

中心差がtinyなVector API自体はunit長を保証せず、幾何側の別処理が必要。基盤はtranslation-onlyで、回転摩擦・Joint・CCD・sleep・生成削除/pending/RNGがない。再hashされたcontact cacheの点/featureと形状の幾何的整合性を全て検査する受入は未完成なので、後続Manifold/Snapshotの課題に残す。64sphere fixtureの性能観測を汎用Solver予算やzero allocation達成と扱わず、数値/physicsの比較payloadとprofilingを分ける。
