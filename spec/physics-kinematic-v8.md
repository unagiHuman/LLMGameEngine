# 並進Kinematic・移動床 v8 事前契約

2026-10-04、「次よろしく」でW43のKinematic body、W44のpending完全保存、W47の移動床Labを追加する。独立C#・Q32.32・single-thread・64Hz/固定4Substep・既存反復と予算を維持する。事前の範囲であり、実測結果は別進捗へ記録する。

## 入力と運動

`RigidDynamicsWorld` 最終引数 `kinematicBodies` は最大64件の一意BodyId。指定bodyは `IsStatic=true`、primitive/flat Compound Geometry必須、角momentum0、固定orientationのnorm誤差8raw以内。solverの応答mass/inertiaは0で、重力・force・Impulse・位置補正に動かされない。`ContactBody.IsKinematic` は観測専用。旧ContactWorldへのKinematic入力は拒否する。

`KinematicTarget(BodyId,Position,Orientation)` と `SetKinematicTargets` は次Tickの目標batchを所有して一括置換する。ID順、自己所有コピー、未知ID/重複/64超を拒否。Position各成分±1024m、現在位置との差は各成分1/8m以内。Orientationは現在の固定raw姿勢と同一に限る。回転targetは明示拒否する。pending無しbodyは次Stepで静止する。

Step開始でprescribed velocity=target delta×64を設定する。速度各成分±8m/s・64rawの倍数。Tick起点/目標と累積Q32.32時間からposeを求め、CCDによる時間分割でも目標終端位置をexactに保つ。終端velocityは直前Tickの運動を表し、次Step入力で更新される。未指定は0。pendingは成功Stepでのみ消費される。authoritative入力にwall clockやfloatを使わない。

## 相互作用

通常接触・2接線摩擦・warm start・Ball/Hinge/MotorはKinematicの並進速度を相対速度へ含める。無限mass相手のdynamicだけが応答する。kin同士、kin対static Body/Plane/Meshはsolver応答を持たず、目標を止めるcontrollerではない。移動Mesh/Plane、回転Kinematic、任意移動量、一般character controllerは対象外。

kinを全primitive CCD seedとして扱い、moving kinに物理接触/Joint接続するdynamic peerもdynamic Joint closureのseedへ追加する。hitのdynamic responderは同Tickの全4SubstepでCCDを継続する。次Tick以降の独立した高速運動には従来のcontinuousBodies指定を使う。kinはIslandを橋渡しせず、到達時にdynamic targetの島をwakeする。FrontOnly Meshから純winding方向へ退出するcurveの証明は、kin worldでは現在pose/velocityから一貫して接触抑制にも適用し、candidate集合によるSave/Loadの差を作らない。既存4096raw ProximityBand、数値証明/refusal、impact/normal/row/位置補正予算を維持し、厳密physical first-touchを約束しない。kin自身はstaticに阻まれないため、動的物体をimmovable壁へ押し込む等、予算内の解が無い入力はStepを全State保持して拒否する。

moving kinとの物理接触/Jointはdynamic島全体をwakeし、低速でもsleep quietを抑止する。Trigger/Layer/Mask/disabled pairで物理接触を除外したkinは接触wakeを起こさず、Joint接続はfilterから独立する。共通kinに触れる別dynamic島は統合しない。Queryは現在poseを読むのみ。Triggerは従来どおりTick終端のroot overlap、連続通過の検出はしない。

## 完全保存と失敗

kin IDが非emptyのworldだけ `PHYKIN08` を外側へ追加する。固定ID/姿勢、pending targets、v7以下の完全nested World、fingerprint、SHA256を保存。kin contextをCollision/Mesh/Activity/Shapeの各decoderへ渡し、body validation前に移動staticを識別する。未知/重複ID、static flag/Geometry/固定姿勢/momentum/速度/target範囲、nested/canonical不正は拒否する。kin無し旧Save bytes/fingerprintは維持する。

Restoreのtopologyはkin ID/形状/固定姿勢と既存settings/filter/Mesh/Jointを比較し、kin位置は可変Stateとして復元する。SetTargetsの拒否は旧pendingを保持。Step失敗はpose、v/L、contact cache、Joint accumulators、sleep、Trigger前集合、pending、Tickを保持する。candidate-only drift cursorはserialized stateではなく、新Stepで初期化する。

## 受入と境界

独立解析の定速・raw±1〜3終端、無限mass衝突、摩擦床/無摩擦対照、垂直lift、Joint anchor追従、睡眠peer wake/非橋渡し/filter、moving target相対CCD、pending保存/失敗保持/破損拒否を確認する。Windows CoreCLR/NativeAOT/repeatの全bytes、pending付き別PID128Tick再開、Source前後一致、可視Lab/Replay・GPU資源回収を受入範囲とする。ARM64/他OS、一般ECS/SDK/Console、長期大規模性能、正式保存点/Clone/CI/G5は追加認証しない。
