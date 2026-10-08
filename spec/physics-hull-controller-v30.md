# ControllerとCompoundのConvexHull v30

v29のCook済みConvexHullを、Compoundの子形状とCoupled Controllerの制作へ接続する。Actor自体はidentity姿勢の直立kinematic Capsuleで、Hullは障害物・支持体・動的Bodyとして使う。テスト制作段階の契約である。

## Compound

```csharp
var hull = RigidGeometry.ConvexHull(RigidConvexHull.Cook(points));
var compound = RigidGeometry.Compound([
    new(7, hull, leftOffset, leftOrientation, Fix64.Scale),
    new(11, hull, -leftOffset, leftOrientation, Fix64.Scale)]);
var body = RigidShapeMassProperties.CreateBody(220, Fix64.Scale,
    compound, position);
```

既存の1〜8子、非zeroの一意な子ID、姿勢・範囲・weight・重心検査を維持する。再帰Compoundは受理しない。Hull子の頂点は自身の体積重心を原点にしたcanonical値で、作者の元入力の配置を保つ場合はCookの`SourceCenterOfMass`を子の配置へ反映する。rootのweighted重心残差は各成分64raw以内である。

慣性は各子の体積tensorを姿勢回転し、parallel-axis項とweightを合成する。Query／接触／Plane／静的Mesh／限定CCDは実Hullの形状と子IDを使い、Compound全体のAABBをsolidとして扱わない。

Compound Hullの面CCDでは、全接触法線を既存のunilateral active-setへ渡す。一方の子の3点だけへ先に縮約すると、別の子の有効な接触を失うためである。最大32行・64 active-set反復・impulse上限512、速度・残差・近接継続の検査を維持する。新profileの契約は`RigidDynamicsWorld.CompoundHullContractId`、使用判定は`CompoundHullProfileEnabled`と`ConvexHullProfileEnabled`で取得する。旧primitive Compoundの数値経路は維持する。

## Controller

`CoupledControllerSession`を使うCoupled26／Material27／Joint28で受理する。静的Hull／Hullを含むCompoundの障害物・walkableな面支持、kinematicの並進床、角運動を持たないDynamic支持と、動的HullへのCapsule接触応答を扱う。全Actorを同じ開始Worldから計画し、唯一のRigid／ECS Tickへ渡す。支持の再probe、fullhandleの寿命検査、失敗時の全State保持は既存Coupled契約と同じ。

Hullの非zero角速度を持つkinematic床はSession入口で`CPLCTL_HULL_ANGULAR_PLATFORM_UNSUPPORTED`、直接numeric rate入口で`COUPLED_HULL_ANGULAR_RATE_UNSUPPORTED`を返す。現在支持しているHull体に実角速度がある場合は`COUPLED_HULL_ROTATING_SUPPORT_UNSUPPORTED`でTickを原子拒否する。Box用の支持面投影・回転経路証明をHullへ流用しない。Hullの動的接触応答と、Hullを回転支持床として運用することは別の対応範囲である。

ControllerのHull対Capsule／Sphereでは有限face・edge・vertexから距離の上界を求め、独立support planeから下界を求める。従来の1024raw guardとAdvanceの検査・反復予算を維持し、平坦なHull面のprobe停滞へ対応する。この経路はController30へ限定し、一般公開ShapeCastと単体Hull29の既存sweepを維持する。支持定義hashには全canonical頂点、子ID・姿勢・配置・weightを含める。

旧Dynamic16／Joint18／Locomotion23／Integrated24／Route25／Yaw17の形状profileは今回拡張しない。一般回転Hull支持、有限質量Actor、実行中rosterの変更は後続。

## Game・source SDK9

Sampleと生成SDKの`PhysicsControllerGame`は同じ完全Body命令を使う。既存のCoupled26／Material27／Joint28を選ぶ。

```csharp
long s = Fix64.Scale;
var game = new PhysicsControllerGame(PhysicsControllerProfile.Coupled26);
var entity = EntityId.Parse("10000000-0000-4000-8000-000000000300");
var geometry = PhysicsControllerGame.HullPresetGeometry(compound: true);
var body = RigidShapeMassProperties.CreateBody(300, s, geometry,
    new(2*s, s, 2*s), isStatic: true);
var command = PhysicsControllerGame.CreateBodyCommand(entity, body);
// 既存DevelopmentOwner.Prepareへ渡し、次のstepで唯一のRigid/ECSへ生成する。
```

`hull-body-spawn`の引数は`[UUID, canonicalBase64OneBodyWorld]`。`HullBodyDescriptor`が完全geometry・pose・mass・velocity・angular stateを所有する。復元した1Bodyを再保存してcanonical bytesを照合し、追加World設定・cache・Tickや非canonical文字列を受理しない。最大16,384文字。既存の外側command／Game保存予算は維持する。

- `SupportsHullBodies`は対応profile、`ConvexHullEnabled`は現在のsticky状態、`UsesConvexHullSaveFormat`は履歴を含む保存形式を示す。
- `BodyGeometry(entity)`とInspectから、所有した全頂点・子定義を取得できる。`ActiveControllerContract`／`ActiveExecutionContract`は現在のnumeric契約を示す。hostの`Contract`はScene編集の前後で固定し、既存Load／PrepareCode／Replayへ接続する。
- 既存6引数のpreset `body-spawn`は`ConvexHull`／`Compound`を受理する。任意のHullは完全Body命令を使う。
- Hullのprimitive形状／寸法／質量CASは`CONTROLLER_GAME_HULL_PRIMITIVE_EDIT_UNSUPPORTED`。頂点編集UIは今回の範囲外。

描画はCook済み実triangleと各子のlocal poseを使う。Triggerは実edgeを描き、Compoundの子IDをMotionIdentityへ保持する。

## 保存

Hullを含むCompoundの内側保存は`PHYCVX30`。最大geometryは6,976bytes、専用Shape上限は1,521,869bytes、Activity上限は1,523,917bytes。旧Shapeの上限は変更しない。単体Hullのみの`PHYCVX29`、Hullを含まない`PHYSHAP2`のbytesとfingerprintを維持する。

ControllerのHull利用は`CPLSES30`で明示し、Material／Joint種類の有効状態、canonical全geometry、支持定義、保留生成を保存する。通常のHull削除・保留取消では新profileを保持する。明示Restoreは保存されたprofileを復元する。旧26／27／28は旧形式のまま扱う。

Gameは現在値・初期値・保持checkpoint・入力履歴にHull30がある場合に`PHYCGM30`を使う。1秒履歴のcheckpoint交代後も完全Load／Replayを維持する。Labは`PHYLAB30`で選択Actor／JointとGame30を保存する。Hullを使わない旧Game／Labは既存形式を維持する。

## 可視Labと対象確認

Coupled Controllerの可視Labに`Hull + Pair`を追加した。単体tetraと2子tetra Compoundを同一所有者へ保留生成し、通常のStep／Save／Load／Replayを使う。Hull選択時はprimitiveのShape／Size／Massボタンを無効にし、削除は使用できる。

```powershell
pwsh eng/verify-physics-hull-controller.ps1 `
  -OutputDirectory artifacts/my-hull-check `
  -ProgramPath <built-Samples.PhysicsController.dll>
dotnet <built-Engine.Physics.Lab.dll> --hull-controller-only --output <new-output>
dotnet <built-Engine.Physics.Lab.dll> --hull-controller-gpu-smoke `
  --shaders <fixed-shaders-path> --output <new-output>
```

対象CoreCLR確認には静的面支持・側面clip、並進床、非回転Dynamic支持、押し返し・Joint応答、全所有Stateの拒否保持、Compoundの解析慣性・実子Query／接触・Plane面CCD（32m/sと8m/s）、新旧保存、別PID再開、生成SDK hostと可視Labを含む。一般回転Hullの全CCD・回転床支持、性能・長期品質・出荷受入を認証しない。

制作API・可視表示と対象確認の結果は[進捗](../plans/physics-hull-controller-progress.md)へ記録する。
