# Joint付きCapsule Controller v18

2026-10-06。工程6の限定契約。Windows x64 CoreCLR／NativeAOT／repeat・8別PID128Tickと、同じ最終Sourceのv16／旧public Step回帰を確認した。[専用進捗と原本](../plans/physics-joint-controller-progress.md)を権威とする。fixtureは[Numeric Probe](../tests/Engine.Physics.JointController.Probe/README.md)／[Session Probe](../tests/Engine.Physics.JointControllerSession.Probe/README.md)。3専用境界fixtureの不足を保持し、104週W43〜48／G5全完成・性能の認証にはしない。

execution v5修復後の正式numeric／Sessionはjnt-v2で14 report・8別PID128Tickを通過した。私有fork・補正前contacts／Island共有・単一CCD TOIのdirected NormalMetric再利用を追加し、完全raw同値と所有境界を検査する。最新Sourceの正式Joint／旧回帰・長期G5・clean再現の範囲と原本は専用進捗で確認する。過去v3の受入と追加最適化の診断を区別し、性能予算・全Alpha認証を数値同値だけで成立したと扱わない。

## 初回profile

単一のidentity直立kinematic Capsule Actorが、静止した無限Planeの上で水平XZ直線targetへ移動し、primitive dynamic BodyとBallSocket／Hinge Jointに既存CCD／接触solverを通じて作用する。kinematic Actorは既存の無限応答質量によるprescribed motionである。設定massを有限質量の相互応答へ置き換えず、Actorのtargetを押し戻す機能とはしない。

- Body geometryはSphere／Box／Capsule。全dynamic Bodyの明示CCDとContactManifoldCcdProfileが必須。
- kinematicはActor一体だけ。ActorはCapsule、orientation=Identity、AngularMomentum=0、non-trigger。外部pending kinematic targetは受理しない。
- Jointはdynamic–dynamicまたはdynamic–固定static Body。Actor自身／kinematic／trigger／static–static endpoint、Plane／Mesh／非物理Entity endpointを拒否する。
- Joint全sceneの保守的bilateral row見積り`3*BallSocket + 6*Hinge <=32`を要求する。Joint保存件数上限を同時品質の認証と解釈しない。
- 支持はexact UnitY normalの静止無限Planeだけ。現在／target／終端Groundが同Planeまたは同高のcoplanar Planeであり、Actor Y一定と合わせて全水平直線の支持を証明する。有限Mesh／static primitiveは障害物としてのみ扱う。
- Jump／air／step／移動床／回転支持床／compound／第二kinematic／Body in-place編集／terrain編集／Joint in-place編集・破断は含まない。工程5のyaw carryとの合成は別契約。

Skinは`S/4096..S/1024`、S=`Fix64.Scale`。入力は既存`CapsuleControllerInput`でJump=false、Translation.YRaw=0、X／Z各絶対値<=S/32。入力targetはstatic queryのhitによりSkinを保持した水平直線へ制限される。static queryからdynamicはfilter mask=0で除外され、planner／Groundの静止地形として扱われない。

## 公開numeric API

```csharp
public readonly record struct JointCapsuleControllerSettings(
    uint BodyId, long SkinRaw = Fix64.Scale / 4096);
public readonly record struct JointCapsuleControllerState(
    uint GroundId, PhysicsVector3 GroundNormal, PhysicsVector3 Displacement);
public readonly record struct JointCapsuleControllerStepResult(
    DynamicsStepResult Dynamics, JointCapsuleControllerState State,
    RigidQueryHit[] StaticHits);
```

`JointCapsuleControllerWorld(RigidDynamicsWorld world, JointCapsuleControllerSettings settings)`は完全保存／Loadした独立Worldを所有する。初期Actor velocity=0と初期profile／clearance／Ground／完全保存を検査する。Settings／State／PendingInput／Tickを公開し、World getterは完全な独立copyを返す。

`ValidateInput`／`SetInput`／`ClearInput`、`Step`、`Resume(world, settings, state, pendingInput?)`、`WithTopologyChanges(world)`、`Fork`／`Save`／`Load(ReadOnlySpan<byte>)`／`Restore(ReadOnlySpan<byte>)`を持つ。WithTopologyChangesは同Tick／同Settingsのauthoring candidateを完全検査し、Actorの現在Groundを再probeする。Tickは進めない。numeric RestoreのWorld topology互換条件は既存RigidDynamicsWorld.Restoreに従う。

```csharp
// worldは上記profileを満たす独立したRigidDynamicsWorld。
var controller = new JointCapsuleControllerWorld(world,
    new JointCapsuleControllerSettings(actorColliderId));
controller.SetInput(new CapsuleControllerInput(new PhysicsVector3(dxRaw, 0, dzRaw)));
var step = controller.Step();
byte[] checkpoint = controller.Save();
var resumed = JointCapsuleControllerWorld.Load(checkpoint);
```

## 単一StepとJoint／接触固定点

accepted Worldから独立candidateを作り、static-only queryで実targetの同じ直線経路を証明した後、Actor targetを一度設定する。新内部`StepWithJointControllerContacts`を通じ、唯一の`RigidDynamicsWorld.Step`を一度呼ぶ。別Stepや合成ImpulseでJointを後から戻す手順を設けない。

各certified TOIの固定poseで、simultaneous impactのdynamic endpointsをJointClosureへ展開する。次にこの集合へ接触するfinite primitive band rowsを収集し、新dynamic endpointsを加え、JointClosureを再展開する。Body集合／接触rowsが増えなくなるまで同poseで繰り返す。static／kinematic endpointはconstraintとして収集してもdynamic集合の橋にはしない。Layer／Mask／DisabledPairs／Trigger／直接Joint接続pairの衝突除外はPhysicalPairAllowedを維持する。

固定点の後にkinematic CCD responders／wake／local／incident Joint／Schur metricを確定する。全incident Jointのdynamic endpointがlocalに含まれることをmetric前に検査する。各pairのvisitedはこの固定poseだけで有効であり、新TOI／post-impulse sweepへ持ち越さない。Meshは既存のcertified finite impact manifoldだけを使い、near-contact closureへ遠方Meshを追加しない。

既存Joint-nullspace Schur projection、独立normal basis、同時contact blockを使う。Joint18かつaffected local JointがあるCCD接触の摩擦は、Jointと正normal行の両方を保持する下記batchへ接続する。無関係なfree impactは旧摩擦経路を維持する。impact manifoldのbase restitutionを保持し、closureで追加したrest rowのbaseは0。同じphysical rowのimpact targetをrestへ置き換えない。yaw Box／identity Capsuleのpredictive normal targetは数値stabilizationとしてbaseとmaxを取り、各既存normalSolve直前のcurrent V／Lで再計算する。basis mappingと最終all-row residualにも最新targetを適用する。

predictive biasは全経路proofの代替ではない。post-solveの実normalized-Euler drift segmentを既存sweep／yaw Bernstein／Joint rest proofで検査し、証明できない運動を拒否する。終端pose一致だけで回転の全経路を通過扱いしない。Jointの連続時間analytic円軌道を実driftへ置き換えない。rank／pivot／逆行列／normal残差／Joint残差が成立しない場合も拒否し、row削除や無拘束fallbackで成功にしない。

通常velocity phaseもJoint18かつJointがある場合だけ、awake Jointのdynamic endpointからcurrent physical contactのdynamic endpointへ閉包を取る。static／kinematic Actor／Planeを橋にせず、この閉包の接触だけ新batchへ接続する。独立したfree島は元のscalar normal→frictionと同じcontact順を、同じ12反復の中で維持する。初回warmの全coupled接線は元のApplyと同じmass除算・合成N+Tの丸めを正確に戻し、Nだけを再適用した状態へ変更する。その後basis外warm normalのJoint投影寄与とJoint accumulatorを差し戻してcoldへ変更する。予測target、全閉包rowの不等式、正normal lambda行の等式許容S/65536、Joint velocity残差を最終検査する。閉包外も既存の全Body／CCD経路／position／State検査を維持する。独立free島へ新しいSchur32row制限を加えない。

Joint18かつJointがある場合のActor接触と、direct Joint endpointのdynamic単体Sphere／exact UnitY Plane支持だけ、position activationを既存値と1024rawの小さい方にする。depth全量補正が累積path上限を超える前に補正するためで、16反復と残差／COM累積path上限は維持する。同profileのCOM中心単体Sphereはsupport／boundsがorientation非依存なので、幾何pathの回転課金だけ0にする。Joint anchorの回転／残差／velocity／角速度とcompound／off-centre geometryの全経路課金は維持する。Joint0／Dynamic16／Legacyの算術は変えない。

### v5の摩擦batch候補

各既存12passのnormal solve前に、前passのJoint投影済みTと対応Joint反力を戻してT=0とする。前batchのcounter normalはnormal総cacheと物理応答へ残し、次normal solveが総Nを差し替える。CCDではresetしたlocalを先にbodiesへ戻してからJoint solveを行う。初回CCDのT=0はno-op。

正normalの独立行≤32の既存Schur／pivot64／inverse4096を使い、その法線速度を保持する各接触の局所2×2接線提案を同じnormal済み速度から計算する。全Tを共通Q32.32 alphaで縮小し、counter Nと全Joint反力を一回のprivate Applyへまとめる。全N>=0／<=512S、全接線cone64／直交64、全contact不等式と正Nの等式S/65536、Joint保持を実candidateで検査する。別の13回目normal solveや32行を超えるinverseを加えない。

alphaは全量1回＋最大32二分の新しい明示search予算。丸めを含むため最大alpha／一般Coulomb最適解を主張しない。実before／after速度の未丸めInt128成分積でrelative tangent workの符号を検査し、正仕事のcandidateは拒否する。counter normalの非zero target仕事とActor外部仕事、全body energyはこの判定に含めない。境界／metric／overflow例外はfatalで、非zero提案に非zero検査済みcandidateが無ければJNTCTL_FRICTION_ALPHA_PROGRESSと拒否内訳を返す。摩擦0への暗黙fallbackは設けない。丸めた提案が正確に0、または接線DOFが固定された場合のno-opは区別する。

Actorの終端position=target、orientation=Identity、Y一定、displacement／velocity一致、static clearance／Groundと全contact residualを検査し、完全snapshotを生成してからnumeric authorityを交換する。失敗時は元World／State／pending inputを保持する。

## 既存v16／public Stepと予算

私有execution policyはLegacy／Dynamic16／Joint18。public RigidDynamicsWorld.StepはLegacy、既存StepWithControllerContactsはDynamic16、新StepWithJointControllerContactsだけJoint18。再入を拒否し、成功／失敗の双方でfinallyによりLegacyへ戻す。policy／closure／metric／predictive targetはephemeralで保存しない。

Dynamic16のNoJoint拒否と既存primitive recoveryを保持する。PHYKIN08／PHYCTL09／MUTCTL15／DYNCTL16／MUTCTL16／RIGSES14／PHYPAT13の意味・fingerprint・writerは変更しない。旧profileでJointを受理するaliasを設けない。Joint0のnumeric Physics／State／events比較と、異なるv16／v18 outer envelope比較を区別する。

Body64／Joint64／構造FIFO64、bilateral32／contact32、8impact batches／Substep、12velocity iterations、既存active-set／position iteration／residual予算を増やさない。contact normal許容S/65536、contact penetrationの既存MaximumResidualRaw、Joint anchor／axis／limit、velocity×remainingと累積position path、angular speed／Impulse boundsを維持する。Motorは通常Substepに一度適用し、CCD solveで再適用しない。world共通TOI clockによるdrift分割のため、異なるscene構成間でawakeな無関係Bodyの全raw独立性は約束しない。

## 公開Session APIと唯一authority

`MutableJointControllerSession(physics, bindings, controllerEntity, settings, extraSchemas?, seed=1, systems?)`は初期Tick0のphysicsと全ColliderのPhysicsEntityBindingを受け、authoringTopology有効のMutableRigidSession一個を持つ。持続physics authorityは唯一の完全RIGSES14。numeric Controllerは各candidateの検証／Stepにだけ存在し、outerに二重Worldを保存しない。

Settings／State／Ground／ControllerEntity／ControllerHandle／PendingInput／PendingCount／Tick、独立Session／Controller／Physics／World、Entities／Schemas／Systems／PhysicsBindings／JointBindingsを公開する。`MutableJointControllerSupport`はGround UUID／完全handle／ColliderId／Plane kind／definition SHAを持つ。`MutableJointControllerImpulseEvent`は数値eventと両UUID／完全handleを保持する。`MutableJointControllerStepResult`はController／Ecs／TopologyEvents／TopologyChanged／ImpulseEvents／TriggerEventsを持つ。

Body create／destroy、一般Entity／componentのcreate／add／set／remove、Joint create／destroyは同一の既存FIFO64へ入る。Joint APIは既存型を使う。

```csharp
MutableJointHandle GetJointHandle(uint id);
MutableJointBinding[] JointBindings { get; }
void QueueCreateJoint(JointDefinition definition,
    EcsEntityHandle bodyA, EcsEntityHandle bodyB);
void QueueDestroyJoint(MutableJointHandle handle);
```

CreateJointはqueue時とFIFO Apply時に両Body ID／UUID＋完全handleを検査する。endpoint Bodyはすでに存在しなければならず、保留Body生成の未解決future handleを使わない。current Jointとpending各prefixに保守row予算を適用する。Joint delete→同ID createは新ulong Generationになり、番号は成功したFIFO Applyだけが消費する。同ID・同定義の再生成でもJoint寿命／allocator更新をTopologyChangedへ反映する。Joint削除→Body削除は合法順序、接続Jointを残したBody削除は拒否。前FIFO commandでendpointがstaleになったケースはApply時に拒否する。

SetInput／ClearInputはpinned Actorの完全handleを要求する。ClearCommandsは構造FIFOだけを消去しpending inputを保持する。NextRandomUInt32は同一ECS RNGをcandidate交換で更新する。Body in-place／terrain／外部kinematic targetを拒否し、Binding／Poseのcomponent保護とPhysics System write制限を維持する。

Step順は独立ECS／Physics／Joint lifetime allocator clone→同FIFO Apply→profile／Actor完全owner検査→new numeric Controller唯一Step→Pose mirror→ECS System／RNG→完全SaveCandidate→owner付きevents→全層交換。後段System例外／不正write／保存拒否でも元Tick／Body／Joint／warm／Sleep／Trigger／RNG／allocator／input／全pendingを保持する。

Sleep islandは既存Joint＋physical contact connectivity／stable min-IDとwakeを使う。新closureでJoint全dynamic連結体をwakeする。Joint warm／contact warm、sleep時cold規則、trigger owner mapping、Joint topology変更時のconnected pair／cache整理を既存RIGSES14へ委譲する。Jointを架空のEntity／Colliderへ変換しない。

## 保存とRestore

numeric magicはDYNJNT18／version18。Settings／State／nullable input、完全PHYPAT13を一個、SHA256を持つ。Session magicはMUTJNT18／version18。fingerprint／lineage、pinned Actor UUID＋full handle、Settings／State／nullable input、Ground完全owner、唯一の完全RIGSES14、SHA256を持つ。Joint current binding／generation／allocator／warm／pending／endpoint ownershipはnested RIGSES14が所有し、outerへ重複Joint表を作らない。

new ContractId／ExecutionContractIdをnumericとSession双方fingerprintへ接続し、execution policy／Joint+contact closure／solver意味を検出する。v5候補は`controllerccd-joint18-fixedpoint32-contact32-ordinaryjointislandschur12-actor1024-jointsphereplane1024-sphererotation0-predictiveyaw-fullpath-v5`と`physics-joint18-friction-jointnormal-batchschur32-cone64-alpha32-reset-counterlambda-relativework-atomic-v1`を連結する。codec layoutは維持するが、このfingerprintを持たない旧v3／v4 outerは新policyへ暗黙移行しない。既存general Projection／public／v16のfingerprintは維持する。numericの固定outerは145bytes＋nested＋optional input25bytes、Sessionは305bytes＋nested＋optional input25bytes。numeric上限は既存MaximumKinematicSnapshotBytes＋80＋512、SessionはRIGSES14の16MiB＋4096を維持する。

### codec offsets（little endian、0基準）

Nはnested完全snapshot長。SHAは末尾32bytesで、それ以前の全payloadを対象にする。

|DYNJNT18 field|offset／bytes|
|---|---|
|magic／version／fingerprint|0/8、8/4、12/32|
|Settings.BodyId／SkinRaw|44/4、48/8|
|State.GroundId／Normal／Displacement|56/4、60/24、84/24|
|input present flag|108/1|
|present input Translation／Jump|109/24、133/1|
|nested length／PHYPAT13|absent109/4、113/N。present134/4、138/N|

|MUTJNT18 field|offset／bytes（inputなし／あり）|
|---|---|
|magic／version／fingerprint／lineage|0/8、8/4、12/32、44/32|
|Controller UUID／handle Index／Generation|76/36 ASCII canonical UUID、112/4、116/4|
|Settings.BodyId／SkinRaw|120/4、124/8|
|State.GroundId／Normal／Displacement|132/4、136/24、160/24|
|input present flag|184/1|
|present input Translation／Jump|185/24、209/1|
|Ground UUID／handle Index／Generation|185/36・221/4・225/4 ／210/36・246/4・250/4|
|Ground ColliderId／Kind／Definition SHA|229/4・233/4・237/32 ／254/4・258/4・262/32|
|nested length／RIGSES14|269/4・273/N ／294/4・298/N|

外部Load／Resume／Restoreは全profile／geometry／Ground／owner／Joint lifetime／endpoint／pending／canonical検査を行い、私有accepted proofを外部checkpointへ流用しない。Saveのbyte[]は独立copy。SHAは破損検出であり、任意外部履歴の真正性証明ではない。

Session Restoreは同Settings／Actor UUID＋full handle／initial lineageを要求する。固定Plane／Mesh definitionと完全owner、同UUID＋full handleで双方に残るBodyのbinding-kind／ColliderId／definition／geometry／mode／filterとstatic pose、protected両endpointのDisabledPairsを保護する。逆方向のnonphysics→Body変換も許可しない。dynamic pose／V／L／Tick／warm／RNG／pendingは復元対象で、different-generation Body再生成は合法topologyとして扱う。

双方にsame Joint ID＋Generationが残る場合、完全JointDefinitionと両endpoint UUID＋full handleを一致させる。ColliderIdはDefinitionのBodyA／BodyBに含まれる。一般RIGSES14の同寿命Joint in-place checkpointを受理して禁止APIを迂回しない。removed／different-generation Jointは合法再生成のRestoreとして許可する。新Joint topologyから導出する直接connected pair衝突除外と、固定DisabledPairs改変を区別する。

主なnew拒否はActor／trigger／kin／Body以外／static–static endpoint、row予算、finite support、closure endpoint不足、same-lifetime Joint Restore改変を具体的に識別する。queueは既存RIGSES14へ先に委譲するため、既存Joint定義自体が不正な入力ではJOINT_BODY等が先に返る。既存solver／CCD／full handle／lifetime診断を包括catchで成功へ変えない。

## 限定受入と残る範囲

独立readonly source reviewと実Compile／数値品質／Runtime一致／別PID完全復元は別の証拠である。数値ProbeはJoint0対照、Ball連結の独立質量／Impulse参照、Joint→contact→Joint closure、static橋排除、Hinge角応答／Motor cap／limit、Sleep／warm／Trigger、拒否／rollbackを要求する。Session Probeは共同FIFO、完全endpoint寿命、same-lifetime Restore adversarial、codec、late System/RNG rollback、mixed pendingとsleep/warmの別PID128Tickを要求する。

v5修復後の正式jnt-v2は14 report・runtime20,256＋helper108,869検査、1,226全bytes比較515,719,080bytesがpassed。exact8 impact batch／exact12 velocity iteration residual／累積JOINT_CCD_POSITION_PATHの専用拒否fixtureは未作成で、Numeric coverageComplete=falseを維持する。初回有限fixtureの成功を任意ragdoll／closed loop／高曲率Joint／長時間安定／性能改善／64Hz／parallel決定性と呼ばない。W48 G5複数seed、Game／Lab／SDK Console／Reload／ARM64・他Target／CI／正式Alpha保存点は独立受入を必要とする。


## 同値性を保持する私有再利用

Joint Controllerの受理済み現在WorldからStep用candidateを作る内部forkは、19の永続slotを保持し、mutable containerを個別に所有する。geometry／mesh／filter／SleepSettingsのsealed immutable値だけを共有する。Saveに含まれない7つのStep cursorはfresh Loadと同じ初期値へ戻す。公開constructor／Load／Resume／Restore／getter／Forkの検査は維持する。最終全profile／State／canonical Save検査と原子authority交換の前に候補を公開しない。

|永続slot／Step cursor|所有・再開方針|
|---|---|
|`_bodies`, `_planes`, `_joints`, `_jointStates`, `_cache`, `_continuousBodies`, `_triggerPairs`, `_sleepStates`, `_kinematicBodies`, `_pendingKinematicTargets`, `_meshes`|11配列を個別clone。要素のraw値を保持し、Geometry／Meshのimmutable参照だけ共有|
|`_indices`, `_connected`, `_physicalExcluded`|3mutable containerを個別所有。旧`_physicalExcluded`と`_connected`のaliasは新owner内だけで保持|
|`_collision`, `_sleepSettings`|2sealed immutable値の共有|
|`_settings`, `ContactManifoldCcdProfile`, `Tick`|3値の完全保持。計19永続slot|
|`_kinematicStarts`, `_kinematicDeltas`|2配列をfresh空へ戻す|
|`_kinematicElapsed`|0へ戻す|
|`_kinematicStepMoving`, `_kinematicCcdResponders`, `_ccdPositionPath`|3一時参照をnullへ戻す|
|`_controllerExecutionPolicy`|Legacyへ戻す。計7 cursor|

`RigidDynamicsWorld`のpartialにinstance stateを追加するときは、この26 slot、codecの包含、内部forkのclone／resetと所有・rollback検証を一緒に見直す。

Joint18＋Joint有＋activityの位置補正前では、WakeとPositionActivityが同一poseのcontacts／Island graphを共有できる。Wakeはsleep stateだけを変更する。Joint補正・islandのpose変更・drift以後のqueryは再生成し、velocityに依存するMesh queryを全pose共通cacheへ拡張しない。

CCDのretained normal basisでは、Joint18＋affected Joint有の単一TOI内12 velocity passだけdirected Kijを成功時にmemoする。Projection同一性、全ordered raw contacts、Body order／definition／COM／Q／static／kin／immutable Geometry referenceを照合し、V／Lだけをkeyから除外する。不一致はmemoを永久破棄し当該callから旧計算へ戻る。n>32拒否とn0の全既存処理を維持し、例外を保存しない。Kij／Kjiを別々に元式で計算し、各passのfresh Kへ旧RNE対称平均を行う。現在velocity／target／normal／RHS／active inverse／friction／Apply／残差・pathの検査を省かず、World field／codec／CIDを増やさない。