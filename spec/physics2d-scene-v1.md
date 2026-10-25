# XY Collider／Trigger／Character Controller v1

2026-10-19。P0-18の限定対応。`Engine.Gameplay.Scene`の公開APIから、既存の固定小数点Physicsとv15 Controllerを使う。新しいSolverや積分器は追加しない。[進捗](../plans/instant-game-physics2d-progress.md)。

## 対応するScene

`Physics2DScene.Create(colliders, settings?, seed=1)`。1〜64個の固有UUID付きColliderを所有し、ちょうど1個を`Character`に指定する。ほかは`Static`または平行移動だけの`Kinematic`。Characterは回転なしの直立Capsule、非Trigger。初期侵入は既存Controllerが拒否する。CharacterなしのScene、複数Character、動的剛体・回転する移動床・Polygon／Edge／Mesh Collider、実行中の構造編集は未対応。

|API|意味|
|---|---|
|`PhysicsVector2(XRaw,YRaw)`|Q32.32のXYメートル。Yが上。`From(Fix64,Fix64)`で作成。`ToVector2()`は描画用|
|`PhysicsRotation2D(SinHalfRaw,CosHalfRaw)`|反時計回り角の半角sin／cos。Identityを明示。unit norm許容8raw、float角を物理へ逆流させない|
|`Physics2DShape.Circle(radius)`|半径1/8〜4m|
|`Physics2DShape.Box(halfExtents)`|XY各半寸法1/8〜4m。内部だけZ半寸法4mへ押し出す|
|`Physics2DShape.Capsule(radius,halfHeight)`|local Y方向。半径1/8〜4m、半中心線0〜4m。全高は2×(radius+halfHeight)|
|`Physics2DCollider`|Entity、Shape、Position、Mode、Rotation、Layer／Mask、IsTrigger|

Circle／CapsuleをZ=0、BoxをZ方向に対称に置いた断面を利用する。静的Colliderには平面内の回転を指定できる。2D作者にはZ座標を公開しない。受理する全bodyのZ位置・Z速度、回転X/Y、AngularMomentum、ControllerのGroundNormal／Carry／Displacement／段差進行、pending入力・移動予定を検査する。逸脱を値の丸めで隠さず候補を拒否する。

## 移動・観察・寿命

`Resolve(EntityId)`／`Character`から現在の`Physics2DHandle`を取得し、`Get(handle)`で姿勢・形・filterを読む。handleはScene固有tokenとUUID・完全なECS lifetime・Collider IDを持つ。他のSceneや復元前のhandleは拒否する。authoritative session／Worldを可変参照で外へ渡さない。各Sceneは作成threadで使用する。

`SetInput(Character,new CharacterInput2D(translationXRaw,jump))`は次のtickの入力を置き換える。Xは±1/32m/tick。Yは既存の重力・Jump／接地・slide・小段差・snapが計算する。`SetKinematicTargets`は明示した移動床の次のXY位置を一括置換し、各成分±1/8m/tick、回転維持。`ClearInput()`と空のtarget batchで取り消せる。

`Step()`は1/64秒の固定tick。独立candidateを作って既存v15 Step、planarity／hit検査まで済ませてから公開する。失敗時はtick・world・入力・target・Trigger履歴を保持する。`CharacterController2DSettings`はv9範囲を維持する。既定gravity−8m/s²、Jump2m/s、最大落下4m/s、skin1/4096m、段差上限1/16m、snap1/64m、歩けるNormal.Y≥.75。大きい段差を一般Character Kitとして認証したものではない。

`Physics2DStep`は新tick、`CharacterState2D`、読み取り専用のhit／Trigger列を返す。TriggerはLayer1bit／Mask32の相互条件と既存のtick終了時closed overlapを使う。Enter／Stay／Exitを保存履歴から作り、固体応答は行わない。静的Collider同士でもfilterが合えばTriggerになるため、SampleはActor=Layer1、Terrain=Layer8、Trigger=Layer2/4・Mask1で対象を限定する。tick間で完全に通過するTriggerの連続検出は追加していない。

`GameplayEventAdapters.Physics2D(scene,step,include?)`で既存の`PhysicsTrigger / physics.trigger / enter・stay・exit`へ変換し、UUIDとECS lifetimeを保持する。scene tick／ownerを照合し、古いstepや復元前のhandleを拒否する。共通Event上限を維持し、暗黙のdrop／Logic実行は行わない。接触impulseやsolid Enterを推定して追加するAPIではない。

## 読み取り専用Queryと描画

`RaycastAll`／`OverlapAll`／`ShapeCastAll`は既存のwhole queryを完了してからXY結果を返す。並びは既存のfraction／Collider ID順を維持する。`Physics2DQueryFilter`はLayer、Mask、IncludeTriggers、明示した現在のSource handle。省略時はLayer1／Maskall／Trigger込み。自己除外は自動ではない。

Ray距離は0〜64m、centerは各±1024m、ShapeCastは各translation成分±1/8m。既存の近接帯4096rawと数値上限を変えない。OverlapのPoint／Normalはzero。押し出したBoxの3D接触点にはZの任意性があるため、PointだけをXY境界へ写す。法線・状態・移動のZは厳密に0を要求する。

ShapeCastの`ProximityBand`とbackend witness Normalを保持する。厳密な最初のTOIや各面の正確な法線を保証しない。回転Boxが壁へ接近する検査では、fractionは約.60000086だがNormalは約(−.832,−.555)だった。2D facadeで面Normalと偽って軸へ補正せず、そのまま返し、元の3D queryとの一致を検証した。Characterの移動はこの公開Queryから自作せず、既存Controller専用のcast／slideを使う。Boxcastの厳密な面Normalは残務。

`ApplySprite(collider,sprites,sprite,scale,offset)`は現在のfixed姿勢をfloatのSprite Transformへ一方向に反映する。Artworkのscale／world offsetを明示する。SpriteのPivot／形・filter・表示順はSpriteSceneの所有。描画からPhysicsへ座標・寸法・経過時間を取り込まない。物理とSpriteのUUID接続はSampleが明示する。

## 保存

`Save`／`Load`／`Restore`の`PHYS2D01`はmagic8＋nested length4＋MUTCTL15全体＋SHA256の32byte、合計上限16MiB。pending input／targets、Controller状態、完全なECS lifetimeとTrigger履歴を含む。通常の3D保存を包んだだけでXY違反がある候補は拒否する。成功したRestoreは全facade handleを無効化するためUUIDから再取得する。失敗時は前owner・bytesを保持する。tokenは非永続で保存bytesには含めない。

Camera／Sprite／診断counter・UI・音声・Input保持は別owner。SampleのF5／F9はPhysics・Sprite・Cameraの明示保存をまとめて事前検査し、入力をCancelして復元する。全gameの一般transactional checkpoint APIではない。

Windows CoreCLR／NativeAOTを代表対象とする。新APIのSDK template・Sourceなし配布検証、Web、dynamic2D／複数Character・構造編集、一般的な大段差／Boxcastの面Normal、自然画質・GPU時間／60FPSの認証は別途進める。
