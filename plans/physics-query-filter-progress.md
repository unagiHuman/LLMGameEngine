# World Query・Collision Filter・Trigger

2026-10-04、「次進めて」でW43 Query、W44完全保存、W47 Labの共通基盤を追加した。[事前契約](../spec/physics-query-filter-v7.md)、[物理分岐計画](deterministic-physics-plan.md)を参照。

## APIと挙動

新 `RigidDynamicsWorld` のRaycast／Overlap／ShapeCastはSphere・回転Box・Capsule・flat Compoundの全leaf、Plane、静的有限Meshを対象とする。TargetId、ChildId、TriangleId、SourceChildId、FeatureIdとraw結果を返し、安定順に並べる。Body配列、Query入力、World Stateを変更しない。Rayは64m以内、ShapeCastは各成分1/8m以内の並進で対象の現在poseを固定する。

Ray/Overlapの幾何はSolverのSkin、最大貫通、Capsule patch支持条件から独立したexact rational距離・affine Box/SAT。touchと1rawのgapを区別し、深いOverlapも受理する。ShapeCastの非initial hitは4096raw ProximityBandであり、厳密physical first-touch保証ではない。Meshの初期有限面接触はsidednessにかかわらずfraction0/Normal0、その後のRay/CastはFrontOnlyに従う。Overlap/TriggerはTwoSided有限面との幾何overlapで、閉Mesh volumeの内部判定ではない。

`RigidCollisionConfiguration` はimmutable authoring。未指定はLayer1/Maskall/solid、Layerはsingle nonzero bit、Mask0を許す。mutual mask・個別pair無効化・Trigger指定を通常接触、全CCD経路、warm cache、位置補正、接触Island/wake、Mesh停止/Sleep検査へ適用する。除外はnarrowphase前に行い、Joint拘束は維持する。QueryのSourceIdは自己除外と個別pair無効化、IncludeTriggersはTrigger検索の可否を指定する。

TriggerはTick終了poseのroot pairでEnter/Stay/Exitを生成する。CompoundのleafやMesh triangleの重複をroot pairへ集約し、ID順で返す。物理Impulseや接触wake/Island接続を作らない。Tick0は前集合が空で初回StepでEnterする。高速通過が終端で重ならない場合はイベントを生成しない。

```csharp
long s = Fix64.Scale;
var mover = RigidShapeMassProperties.CreateBody(1, 2*s,
    RigidGeometry.Sphere(s/8), new(-s, 0, 0), new(s, 0, 0));
var sensor = RigidShapeMassProperties.CreateBody(100, s,
    RigidGeometry.Box(new(s/4, s, s)), default, isStatic: true);
var world = new RigidDynamicsWorld([mover, sensor],
    collision: new RigidCollisionConfiguration([new(100, 1, uint.MaxValue, true)]));
var filter = new RigidQueryFilter(1, uint.MaxValue, SourceId: 1);
var ray = world.Raycast(new(-2*s, 0, 0), PhysicsVector3.UnitX, 4*s, filter);
var volume = RigidShapeMassProperties.CreateBody(400, s, RigidGeometry.Sphere(s/8), default);
var overlaps = world.Overlap(volume, filter);
var casts = world.ShapeCast(volume, new(s/8, 0, 0), filter);
var events = world.Step().TriggerEvents;
var resumed = RigidDynamicsWorld.Load(world.Save());
```

Ray/Cast通常hitのNormalはtargetから外向き。初期hitはNormal0。Overlapは識別子とStartedInsideを返しPoint/Normal/Distance/Fraction0、MTDを表さない。ShapeCastの初期hitもsurface witnessを持たない。全結果は8192件上限、無効入力や証明不能Castは診断で全State保持。

## 保存と失敗保持

collision=nullの旧Save bytes/fingerprintは維持する。明示configだけ `PHYQRY07` を追加し、metadata/disabled pair/前Tick activepair/従来完全Saveを所有する。configをnested Mesh/Activity/Shape/legacy decoderのconstructor、cache、Island検証へ渡し、Trigger集合を現poseから再検査する。config込みtopologyが違うRestoreは拒否する。StepもTrigger生成完了まで候補状態で処理し、成功時に全Stateを一括確定する。

独立Query数学、unsupported solid Meshのnamed拒否→mask/disabled回避、非zero Trigger/Joint/Sleep状態からのlate failure、rehashed Trigger cache/owner/count/flag不正、全保存保持を検査した。Queryの数値レビューでMesh面上のRay初期法線/片面cullの不整合を修正した。

## 検証記録

CPU最終runは `artifacts/physics/query-filter-20261004-v1`。Windows x64 CoreCLR/NativeAOT/CoreCLR repeat各 **47,626検査 / 15,261行 / 20,906,117bytes**、全payload SHA `2ef9ea23d7646a8a4a49840614f187a74ee1dec97f5e8f5c606bbffae3f3f78f` が一致した。旧15,075行SHAを保持し、10領域×両Runtimeの別PID128Tick suffix（全Save/物理event/Trigger event）・final binaryが一致。94Sourceの実行中変更0。26 commands、347 wrapper検査、44比較（正常42＋意図した破損control2拒否）を確認。

事前確認 `artifacts/physics/query-filter-preflight-v3` はCoreCLR378検査、186payload行を通過。v1は定速後Motor accumulatorが残るとしたProbeの誤前提で失敗し、継続外力へ対抗するMotor fixtureに修正。v2は既存形状最小radius1/8mより小さいProbe入力で失敗し、最小形状を維持して通過chordを変更した。両失敗runを保持する。予算を変更していない。

Lab初回 `artifacts/physics-lab/query-filter-20261004-v1` は共有描画Sourceの `ComputeShaderAuthoring.cs:77` → `ColorShaderAuthoring.SamplingSource` のアクセス権CS0122でBuild停止し、139Source中3差分を記録した。v2はHUDの文字列構文、v3はQuery Probeのlocal変数名scope衝突でBuild停止し、両方を修正した。CoreCLRの `query-filter-preflight-v4` は警告/エラー0とCPU Session318検査成功。

`artifacts/physics-lab/query-filter-20261004-v4` は両Runtime各322検査/実GPU、各380操作/355Step/381Frameと正常資源回収を確認したが、共有描画Sourceの実行中変更によりwrapperは失敗。異なるSourceの両binaryを同一Sourceの検証済みとして扱わない。表示した実画像からTrigger体積の遮蔽とHUDの窮屈さを見つけ、ワイヤー表示・範囲線・Query専用HUDへ改善した。描画側のBuild/GPU排他を保ち、改善後は後述のv5で確認した。CPU物理runは描画Sourceに依存せず上記94Source一致を維持する。

改善後の最終Labは `artifacts/physics-lab/query-filter-20261004-v5`。両Runtime各 **322検査 / 380実UI操作（全適用） / 355Step / 381Frame / 393Paint**。全260行/677,141bytesのraw State SHA `f4f3fe519cde39fea43711fe9cac44034e3b4e7b2cdc135681eafd7d00b87de5` が一致し、140Sourceの実行中変更0。各Renderer Created225/Destroyed225/live0/allocation0、submitted/completed400/400、poisoned=false。QueryシーンのPNGは両Runtime同一SHA `7a0b23da8890531e12efcdd9c0f9ea1be8f6173456e7ac55ce6977e4a50136d2`、[実ウィンドウ画像](../artifacts/physics-lab/query-filter-20261004-v5/CoreCLR/query-trigger-window.png)で内部Capsule・Query範囲・ID・Triggerを確認した。

## 起動と範囲

```powershell
pwsh -NoProfile -File eng/verify-physics.ps1
pwsh -NoProfile -File eng/verify-physics-lab.ps1 -OutputDirectory artifacts/physics-lab/query-check-new -Gpu
pwsh -NoProfile -File eng/engine.ps1 physics lab --output artifacts/physics-lab/query-view-new --scenario QueryTriggers
```

8番目QueryTriggersは移動Capsule・Trigger Box・静的Sphere・有限Terrainを表示し、raw固定Ray/Overlap/Castの範囲・hit・外向き法線とTrigger activepair/イベントを表示する。CyanがRay/normal、GreenがOverlap、PurpleがCast/hit、黄色ワイヤーBoxがTrigger。Save/Load/ReplayはTrigger集合も保持する。実画像はVulkan Color readback→Win32/GDIであり、直接GPU Present/速度評価は別工程。

Kinematic/移動床、一般ECS World/SDK・Console接続、一般controller、任意長/回転ShapeCast、連続Trigger、長期/大規模World/性能、ARM64/他OS/G5、Clone/CI/正式保存点は未認証。旧GeometryなしSphere CCD sceneのdynamic Box拒否は継承する。次はKinematic/移動床のauthoritative pose・wake・接触/CCD・完全保存を定め、World統合へ進む。
