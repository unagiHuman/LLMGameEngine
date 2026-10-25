# 共通Camera Rigと投影Lens

2026-10-19。P0-09のFollow／FPS／TPS／Orbit／Top-downを`Engine.Gameplay.Scene`から公開する。既存のFree Camera・Input Action・ForwardCamera・Physics Queryを再利用する。Windows CoreCLR／NativeAOTの検証結果は[進捗](../plans/instant-game-camera-progress.md)。

## 対象と更新

`CameraTargetPose(Position, HeadingRadians, Identity, Lifetime)`に現在の対象位置・水平向き・所有者の寿命を渡す。Heading=0は−Z、正は+X。`FromWorld`は実world matrixの位置とlocal −Zの水平投影を使い、垂直でheadingを決められない変換を拒否する。Entity／SceneGraphのhandleを内部へ保存しない。削除した対象はnull、再生成・owner交換はIdentityまたはLifetimeを変更して渡す。

`CameraRigController.Update(mode, target, inputSnapshot, deltaSeconds, obstruction?)`は不変の`CameraRigFrame`を返す。対象の初回取得前はnull。取得後の消失時は最後のposeを保って`HasTarget=false`とし、入力を角度へ取り込まない。再取得、Identity／Lifetime変更、mode変更、明示`Cut()`では現在位置へcutし、yaw／pitch／zoomを設定の初期値へ戻す。`Cut`を使ったrenderer Historyのresetは呼出側の仕事であり、自動では行わない。

|Mode|視点と操作|
|---|---|
|Follow|対象pivotへ追従し、作者指定のworld `FollowOffset`を保つ。手動look／wheelは無視|
|FirstPerson|現在の対象＋回転したTargetOffsetに正確にanchor。対象heading＋相対mouse yaw／pitch。距離0、wheel／obstructionなし|
|ThirdPerson|対象headingに相対のorbitとshoulder offset。mouse yaw／pitch、wheel距離|
|Orbit|対象headingから独立したworld yaw／pitch。mouseとwheelで周回／距離|
|TopDown|真上から−Yを向く。安定したnorthをmouse Xで回転、wheelで距離と投影scaleを変更。mouse Yは無視|

Follow／TPS／Orbit／Top-downのpivotと対象headingには半減期による指数追従を使う。FirstPersonは対象位置／headingを遅延させない。mouseのpixel deltaへdtを掛けず、通常解放前の短いdragを保持し、取消されたlookを無視する。pitchは極より内側、zoomは明示の最小／最大距離に制限する。dtは有限の0〜0.25秒。単一writer threadで使い、update中のcallback再入を拒否する。不正入力／probe例外／不正probe結果では受理済み内部stateとFrameを保持する。`Frame`は他threadから読める不変snapshot。

`CameraRigController.DefaultBindings`は右buttonのlook、mouse delta X／Y、wheelを返す。mode選択・対象移動・UIによる入力所有はゲームが接続する。UIやfocus喪失で`InputActionMap.Cancel()`を呼ぶ既存経路を使う。

```csharp
var rig = new CameraRigController(new() { TargetOffset = new(0, .7f, 0) });
var lens = new CameraLens(Far: 100);
// 毎回、現在のworld transformとowner寿命を解決する。
var target = CameraTargetPose.FromWorld(graph.Get("avatar").WorldTransform, "avatar", lifetime);
var pose = rig.Update(CameraRigMode.ThirdPerson, target, snapshot, dt,
    probe => CameraPhysicsObstruction.Resolve(session.Physics, probe, filter));
var camera = lens.Apply(authoredCamera, pose!, width / (float)height);
```

FPSの移動・重力・ground／jump／slope／stepは既存の物理Controllerから現在poseを渡す。Camera APIは身体の移動solverを所有しない。今回の独立例はSceneGraphの作者操作targetを使い、完全なCharacter Controller Kit（P1-31）は後続工程。

## 投影と遮蔽

`CameraLens`はFOV／near／far／aspect、またはorthographic heightを明示して`ForwardCamera`へ適用する。Eye／ViewDirection／ViewProjection／Orthographicを更新し、VulkanのY反転を行う。作者の光・露出を保つ。新投影なので既存JitterPixelsを0に戻す。必要なTemporal jitterは呼出側がその後に適用する。平行投影のheightは`OrthographicHeight * Frame.ZoomScale`、widthはheight×aspect。壁で距離が短縮してもzoom scaleを変えない。不正／非可逆投影を拒否する。

obstruction callbackにはpivot→希望eyeのsegmentとradius／skinを渡す。結果のDistanceは0〜希望距離で、eyeだけをsegment上で短縮する。`Obstructed`／`StartedInside`で状態を返す。callbackなしでは遮蔽補正を行わない。

`CameraPhysicsObstruction.Resolve`は現在の`RigidDynamicsWorld`に既存の球ShapeCastを行うread-only adapter。Physics Queryの既存上限を守り、64m以内の経路を最大約0.124mのsegmentへ分割する。radiusは0.125〜4m、pivot／eyeの各座標は±1024m、skinは有限かつ非負。対象外は`CAMERA_PHYSICS_BOUNDS`で拒否し、Physicsの上限を広げない。

既定はSolid filterでTriggerを除外。対象自身のColliderはゲームが`RigidQueryFilter.Excluding(currentColliderId)`等で除外する。`MutableRigidSession`はstep／restoreでWorldが変わり得るので、callback内で毎回現在の`session.Physics`を参照する。古いWorldをcaptureし続けない。初期球が重なっていれば距離0／StartedInsideを返す。安全な脱出位置の探索、view frustum全体のsweep、滑走や身体solver、遮蔽解除の距離dampingは含まない。球の選択半径とscene配置は作者が調整する。

## 保存と診断

`Save()`／`Restore(bytes)`の`CAMRIG01`は、設定signature、mode、追従pivot／heading、yaw／pitch／距離、対象identity／lifetimeと取得状態、pending cut、最後のFrameを保存する。SHA256、厳密なUTF8、flag、有限値／範囲／enumと終端を検査する。最大4096byte、未取得状態118byte。設定差・破損・未完入力は公開前に拒否する。更新と同じowner threadで使う。

これは浮動小数点のpresentation state。Physics／Logic／Input／Free Camera／UI／Audio／Lensとrenderer Historyは別ownerであり、ゲーム全体のcheckpointへまとめる場合はゲーム側が保存と検証の順序を定める。今回の同入力と両runtimeで一致しても、任意platformでのbit決定性は保証しない。

主な診断は`CAMERA_TARGET`／`CAMERA_TARGET_HEADING`、`CAMERA_RIG_SETTINGS`／`CAMERA_RIG_MODE`／`CAMERA_RIG_POSE`、`CAMERA_DELTA_TIME`、`CAMERA_LENS`、`CAMERA_OBSTRUCTION_RESULT`、`CAMERA_RIG_THREAD`／`CAMERA_RIG_REENTRANT`、`CAMERA_PHYSICS_BOUNDS`、`CAMERA_SNAPSHOT_*`。公開DLL例と直接関係する検査は[CameraRigStarter](../examples/CameraRigStarter/README.md)、`eng/verify-camera-rig.ps1`／`eng/verify-camera-scene.ps1`。
