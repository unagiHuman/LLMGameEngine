# 新Controllerの動的Scene編集 v22

2026-10-07の「動的なScene編集との統合」に対応。[v20制作接続](physics-controller-production-v20.md)と[v21の直近履歴](physics-controller-history-v21.md)の上に置く。テスト制作で使うための接続であり、Unity Physics全機能相当・正式出荷受入を意味しない。

## 所有と採用

`Engine.Physics.Session.EditableControllerSession` は Dynamic16／Joint18 の一つを選び、`RIGSES22` の完全なMutableRigidSessionを唯一の永続権威として所有する。Physics、ECS allocator、UUID／index／generation、Joint世代とendpoint、FIFO、RNG、schema／system宣言を保存する。numeric ControllerはStepの私有候補にだけ作り、FIFO採用後の支持・接触条件を確認して**一度だけ**Rigidを進め、ECS poseを同期してsystemを実行する。失敗時は入力・FIFO・全保存bytesを含む旧Sessionを保持する。

Actorは直立・固定姿勢のkinematic Capsuleで寿命を固定する。Dynamic16はJointを持たず、Joint18はControllerをendpointにしない既存のprimitive Joint／CCD制限を維持する。設定、profile、stabilization modeは編集で変更しない。Yaw17は別の有限回転床モデルなので、このSessionでは拒否する。

支持は現在のUnitYの静的無限Planeと、その実UUID／full handle／Collider ID／定義・filter署名で管理する。FIFO完了後に支持が存在する必要がある。支持だけを削除したpending保存は可能だが、Stepは拒否しqueueを保持する。同じStepで同じ高さのPlaneへ交換するとGround ownerを再probeする。位置の違う床への転送、空中・Jump・段差・移動床の合成はこのControllerの対応外である。

## 公開C#と命令

Sessionは `QueueCreateBody`／`QueueDestroy`、`QueueEditBody(handle, expected, replacement)`、Plane／所有Cook済みMeshの生成・削除、Joint18のJoint生成・削除を提供する。Body CASはprimitive kind／raw dimensions／massを比較し、inertiaを再生成する。Body・Joint・地形の削除やCASには現在のfull handleを要求する。Joint変更は削除＋作成とし、同IDでも新世代を割り当てる。

```csharp
var numeric = ControllerScene.Joint(stabilized: true);
var session = new EditableControllerSession(numeric.World,
    ControllerScene.Bindings(numeric.World), ControllerScene.Entity(numeric.Settings.BodyId),
    numeric.Settings);
var game = new PhysicsControllerGame(session); // 既定1秒の履歴
var entity = EntityId.Parse("7f000000-0000-4000-8000-000000000001");
game.Execute(PhysicsControllerGame.BodyPresetCommand(entity, 400,
    RigidGeometryKind.Box, new PhysicsVector3(-Fix64.Scale, Fix64.Scale, 0)),
    (score, delta) => checked(score + delta));
game.Execute(new DevelopmentCommand("step", []),
    (score, delta) => checked(score + delta));
game.Execute(game.BodyEditCommand(entity,
    game.BodyDefinition(entity) with { MassRaw = 2 * Fix64.Scale }),
    (score, delta) => checked(score + delta)); // 次のStepまでpending
byte[] complete = game.Save();
var restored = PhysicsControllerGame.FromSave(complete);
```

Gameの `editableScene: true` constructorも同じSessionを作る。numeric ownerからの変換は初期Tickの互換Sceneに限定し、既存pending inputを引き継ぐ。実行中のSceneは `EditableControllerSession` を渡す。Sessionは一般ECS schema／systemとinvocationを扱うが、制作Gameの自動Stepはcustom system delegateを保存・実行しないため、system登録のあるSessionをGameへ渡すと `CONTROLLER_GAME_CUSTOM_SYSTEMS_UNSUPPORTED` を返す。custom systemが必要な作者はSessionを直接Stepする。

|Game命令|一次保存に含む入力|
|---|---|
|`body-spawn`|UUID、Collider ID、primitive kind／dimensions／mass、raw position、staticまたはdynamic。動的BodyはCCDを必須化|
|`body-destroy`／`terrain-destroy`|UUID、index、generation|
|`body-edit`|UUID、full handle、expectedとreplacementの各kind／dimensions／mass|
|`terrain-spawn`|UUID、ID、Plane normal／offset|
|`mesh-spawn`|UUID、ID、raw position、canonical cooked Mesh bytesのbase64 2chunk|
|`joint-spawn`|Joint完全定義と双方のUUID／full handle。既存wireの32引数以内|
|`joint-destroy`|Joint ID、generation|
|`clear-commands`|構造FIFOだけを消去し、pending inputを保持|

`body-spawn`の6引数、`terrain-preset`、`joint-preset`は現在のraw値・完全handleへ展開してからjournalへ保存する。描画座標や外部Meshファイルの変化を再生入力に使わない。Sessionの通常ECS編集も保護されたphysics binding／pose境界を維持する。

## 保存・履歴・表示

新Sessionは `MUTEDT22`、内側は `RIGSES22`。editable Gameは `PHYCGM22`、Labは `PHYLAB22`。固定Sceneの既定値は引き続き `PHYCGM21`／`PHYLAB21` であり、旧16／18 Sessionや旧12／13／14の意味は変更しない。Scene方式を切り替えるlive Loadは拒否する。

v21と同じ64Tick checkpoint・既定64〜127Tick保持を使うが、完全checkpointには動的な定義とallocator・世代も含む。保持suffixには構造命令・CAS expected・所有Cook・inputが入る。外部Loadは同じ初期lineage／profile／modeからcheckpointを復元し、suffix再実行の全保存bytesを照合する。checkpointより前の生成履歴を全再証明する意味ではない。Game8192command／16MiB、構造FIFO64、Mesh snapshot／wire、既存数値上限は維持する。

Observation／Inspect／HUDはeditable時に実UUID／full handleを返す。Body・地形のMotionIdentityはその所有寿命、JointはJoint世代と双方のendpoint寿命に結び付ける。現在dimensionsとCookから表示assetを作り、変更candidateは既存の独立Renderer交換へ接続する。独立GPU候補の採用前失敗は旧Game・画像を保持する。共有RendererでGPU実行開始後に障害が起きた場合の安全停止契約は維持し、常に続行できるとはしない。

## Lab・Console・SDK

```powershell
pwsh eng/engine.ps1 physics lab --scenario ControllerProduction `
  --controller-profile Joint18 --stabilized true --scene-editing true `
  --history 1s --log-level test --output artifacts/my-edit-lab

pwsh eng/engine.ps1 physics console --profile joint18 --stabilized false `
  --scene-editing true --history 1s --log-level test --output artifacts/my-edit-console

pwsh eng/engine.ps1 project open --path <新規SDK9-project> --console `
  --controller-profile joint18 --scene-editing true --log-level play
```

新規Sceneは指定省略で固定Scene。snapshot起動の `scene-editing`／`stabilized`／`history` 省略時は保存値を採用し、明示不一致はready前に拒否する。同じConsoleのRestart／Buildへ選択を渡す。新SDK9はserializer `DEVHOST1/PHYCGM21+PHYCGM22` と宣言する。旧SDK20／21の起動識別は残し、それらへの新Scene指定はfalseを含め具体的に拒否する。

ConsoleはBody preset、選択full handleの削除／raw CAS、Plane／Mesh presetと削除、Joint18の生成／削除／世代reuseを既存authoring controlsへ接続する。Joint shortcutはController以外の動的Bodyを双方へ選ぶ。全文命令欄から公開raw命令も送れる。Clear Pendingはinputと構造FIFOを消す。

Labは最新の非Controller・非Joint接続Body、最新の非支持地形、最新Jointを簡便選択として表示する。shape／size／mass CAS、Body生成・削除、Plane／Flat／Ramp、Joint18のBall／Hingeと削除を提供する。pending構造命令はStepまたはClearで処理してから次の簡便編集へ進む。Lab preset位置はCollider IDから決めるため、任意の配置編集UIや大量の連続authoringを提供した意味ではない。checked範囲外は拒否する。

## 制限と確認範囲

- 対応形状はSphere／Box／Capsuleと静的Plane／所有Mesh。Convex／Compound追加、動的Mesh、任意回転支持は含まない。
- Stabilization19のnumeric profileはMeshに対応しないため、編集queue段階で `EDITCTL_STABILIZED_MESH_UNSUPPORTED` を返す。LabのMeshボタンも無効にする。legacy D16／J18の静的Mesh obstacleは扱う。
- 固定upright Actor・水平input・支持Plane、既存CCD／Joint row予算等は変更しない。Actor削除、第二kinematic、外部target、Yaw編集は拒否する。
- Windows CoreCLRの主要経路確認。NativeAOTの新v22全制作接続、他Target、安定64Hz、長期品質、正式保存点・全旧回帰・CIは今回追加認証しない。

結果と必要最小限の証拠は[進捗](../plans/physics-controller-scene-editing-progress.md)にまとめる。
