# Jointの種類 v28

BallSocket／HingeにFixed／Distance／Slider／Spring／SixDofを追加する、テスト制作向けの明示profile。原W40〜41のJoint、W42のCCD、W43のController、W44の完全保存、W47の制作Labを拡張する。既存の数値契約と保存形式を変更せず、新しい種類は `jointTypes: true` で有効にする。

## 種類と拘束

|種類|作用|
|---|---|
|Fixed|両anchorと両local frameを一致させ、相対移動3軸・相対回転3軸を固定|
|Distance|両anchorの距離をRestLengthに保つ。接線方向と相対回転は自由|
|Slider|A frameのX軸に沿った移動。Y/Z移動と全回転を固定、XはFree／Locked／Limitedとdriveを選択|
|Spring|距離差と相対速度にばね・減衰を作用させる。硬い距離拘束は追加しない|
|SixDof|移動3軸・回転3軸をそれぞれFree／Locked／Limitedに設定し、各軸に任意のdrive|

BallSocket／Hingeの従来定義はAdvanced=null。新種類は `JointDefinition.Advanced` にreadonly record structの `JointAdvancedSettings` を設定し、従来axis/reference/limit/motor欄はゼロとする。所有配列とsnapshotはコピー、設定と累積ImpulseはすべてQ32.32 raw整数。

## 公開C#

```csharp
const long S = Fix64.Scale;
var settings = JointAdvancedSettings.SixDof(
    localFrameA, localFrameB,
    new(JointAxisMotion.Limited, -S, S),
    new(JointAxisMotion.Locked), new(JointAxisMotion.Locked),
    new(JointAxisMotion.Free), new(JointAxisMotion.Free), new(JointAxisMotion.Free));
var definition = new JointDefinition(10, JointKind.SixDof, bodyA, bodyB,
    anchorA, anchorB, default, default, default, default) { Advanced = settings };
var world = new RigidDynamicsWorld(bodies, joints: [definition], jointTypes: true);
```

Factoryは `Fixed(localFrameA,localFrameB)`、`Distance(restLengthRaw)`、`Slider(localFrameA,localFrameB,axis)`、`Spring(restLengthRaw,springRaw,dampingRaw,maximumForceRaw)`、`SixDof(localFrameA,localFrameB,linearX,linearY,linearZ,angularX,angularY,angularZ)`。

`JointAxisSettings` はMotion、LowerRaw、UpperRaw、DriveEnabled、TargetPositionRaw、TargetVelocityRaw、SpringRaw、DampingRaw、MaximumForceRawを持つ。Lockedは座標0、Limitedは指定範囲、Freeは硬拘束なし。driveはtarget位置／速度と非負のばね／減衰を暗黙積分し、累積Impulseを `MaximumForceRaw * hRaw` に制限する。回転axisのMaximumForceはtorqueとして扱う。通常4 substepのhは1/256秒。硬いaxis limitをdriveの後に解き、driveだけをCCD／Controllerの硬いnullspaceへ混ぜない。

移動座標はA frameで表したanchor差。回転座標は `log(Ra^-1 Rb)` のrotation vectorで、Euler角ではない。回転するA frameの移動JacobianとSO(3) logの微分を使用する。Distance／Springの座標は距離−RestLength。

anchor各成分は±16、距離RestLengthは1/1024〜32、移動limit／targetは±32、回転limit／targetは±(π−1/1024) radians、target速度は±8。ばね／減衰／最大力は0〜128。未使用欄、未知enum、非canonical／非unit frame、static-static／同一endpointなどを具体拒否する。非ゼロsoftnessの `h*(c+h*k)` が表現不能なら `JOINT_SOFT_ROW_QUANTIZATION`。相対frameの角度がπ−1/1024以上は `JOINT_ROTATION_CHART_PI` で拒否し、連続回転のunwrapは行わない。

`JointState.Advanced` のHardLinearImpulse／HardAngularImpulse／DriveLinearImpulse／DriveAngularImpulseに12のaxis-local scalarを保存する。`JointDiagnostic` のAnchorErrorRaw／AxisErrorRawは硬い拘束の違反、SoftErrorRawはdrive位置差、LinearCoordinate／AngularCoordinateは現在座標。Springの距離差を固定拘束違反として報告しない。

## 所有編集と保存

Worldの `WithJointDefinitionChanges([new(id,expected,replacement)])` は同Tickの完全定義CAS。Joint IDと両Body IDの変更は拒否する。同値は全保存bytesを維持。実変更は対象Jointのwarmだけcoldへ戻し、Material・contact cache・無関係Joint warm・pose／速度／Tickを保持して実接続Islandをwakeする。

Sessionの `QueueEditJoint(jointHandle,bodyAHandle,bodyBHandle,expected,replacement)` はJointのID＋ulong世代と両Bodyの完全ECS handleをqueue／FIFO適用時に照合する。保留編集はJoint寿命ごと1件、構造FIFO64内。再接続はdestroy→Step→createで新しいJoint寿命を取得する。後段ECS／RNG失敗はphysicsと全保留を採用しない。

`JointDefinitionCodec.Save/Load` は4096bytes以下のcanonical descriptor。PHYJNT28をnumericの最外層とし、genuine定義と全Joint warmを所有する。内側の旧numericには同じendpointを持つcold transport Jointを保存し、transportをStepしない。Material27を使う場合もPHYJNT28→PHYMTL27→旧numericの順。旧27以下に新28を隠したnestedデータは拒否する。

RIGSES28／CPLSES28はMaterial有効bitを独立保存する。Game／SDKのJoint28はMaterial27と複数Controllerを包含し、PHYCGM28／PHYLAB28／wire `physics-controller-joint28-v1`、SDK9の専用pairへ接続する。Game profileはmaterial=true／jointTypes=true／stabilization=falseで、旧profileとの誤指定を拒否する。既定の直近1秒履歴、64〜127Tickのlossless suffixと16MiB上限を維持する。

## 制作

```csharp
var game = new PhysicsControllerGame(PhysicsControllerProfile.Joint28);
var definition = game.JointPresetDefinition(10, JointKind.Slider,
    ControllerScene.Entity(102), ControllerScene.Entity(103));
game.Execute(game.CreateJointCommand(definition,
    ControllerScene.Entity(102), ControllerScene.Entity(103)), (value, delta) => checked(value + delta));
// 次のStepで生成。以後JointEditCommand(id,replacement)で完全定義を編集する。
```

Console／Labは全7種類の選択、preset生成、選択Jointへの種類変更CASを公開する。Distance／Springは両COMの現在距離、Fixed／Slider／SixDofは現在poseからframeとanchorを作る。数値の詳細設定は同じ公開C#から行える。Labの選択Joint ID／世代もPHYLAB28へ保存する。

機械可読のInspectはjointTypesEnabled、supportedJointKinds、全definition descriptor、完全owner、誤差・座標・保留expected/replacementを返す。生成命令 `joint-spawn28` は8引数（id、A UUID/index/generation、B UUID/index/generation、descriptor）、編集 `joint-edit28` は10引数（id、Joint世代、A full owner、B full owner、expected、replacement）。外側ID／所有者とdescriptorのBody IDを照合する。descriptorはcanonical Base64。既存32引数の `joint-spawn` は維持する。`joint-edit-preset` shortcutはexpectedとownerを保持したままcanonical編集へ展開する。

起動は `eng/physics-console.ps1 --profile joint28 --output <new>`、Labは `eng/physics-lab.ps1 --scenario ControllerProduction --controller-profile Joint28 --scene-editing true --output <new>`。新profileは生成SDK9か対応Sampleを要求する。限定Controller／CCDでは従来のprimitive endpoint／hard row32、pivot／逆行列／pose guard／反復・残差上限を維持し、不成立配置を具体拒否する。

一般Joint graphの無制限解法、破断・gear／pulley、連続角unwrap、外部Joint asset、あらゆる接触配置の品質、長期64Hz／大規模性能、全NativeAOT・他Target・出荷受入は別工程。[実装と対象確認](../plans/physics-joint-types-progress.md)を参照。
