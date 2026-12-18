# 回転Boxと接触角Impulse v0：試験前契約

2026-10-03、ユーザーの「回転Boxの衝突判定と接触時の角Impulseよろしく」に対応。原P4 W31〜33/W37の限定部分。[回転v0](physics-rotation-v0.md)のraw契約・旧Save・予算を維持し、新しい接触Worldを追加する。独立C#、固定Tick、CPUのみ。

2026-12-18 ユーザー決定（J11b）。作者入力だけで 16 rad/s を超える場合は入口で拒否する。solver・積分の結果は [回転 v0](physics-rotation-v0.md#j11b) に従って 16 rad/s 以内に切り詰める。

## 形状と幾何

Geometry ID: `physics-obb-sat15-manifold4-q32.32-v0`。Sphere–Sphere、Sphere–回転Box、Box–Box、Sphere/Box–Planeを扱う。Body定義/座標/qは回転v0の範囲。Planeはnonzero uint ID、unit normal（norm²差inclusive64raw）、`n·x=offset`、負側がsolid、offset±1024m。すべて同じID namespaceで重複を拒否。

- BetweenはBodyId昇順にcanonicalize。法線はA→B。Planeはbody A、plane Bを保つ。PenetrationRaw=max(0,-signed gap)、gap≤64rawを接触とし、各pair最大4点。1つの共有world pointを両bodyのleverarmに使う。
- 回転AABBはR列のabsolute projectionによるhalf extentを使い、各軸64rawを拡張。Sweep-and-pruneはMinX/BodyId順、YZも確認、static–staticを除き、pairをBodyId順にする。独立全探索oracleで集合・順序を確認する。
- Sphereのzero中心差は+X。Sphere中心がBox内部では最寄りexit face（-X,+X,-Y,+Y,-Z,+Z tie順）の**反対向き**をSphere→Box normalとし、depth=radius+face distance。
- Box SATはA face XYZ、B face XYZ、AX×BX..AZ×BZの15軸順。最大signed gapの軸を選び、exact tieは先の軸。crossは未丸めQ64.64成分がすべて0の場合だけskip。非zeroはmax成分rescale後に量子化し、微小axisを通常Vector Normalizeへ直接渡さない。
- Face manifoldはincident faceの順序付きquadをreference -U,+U,-V,+Vでclipする。inside距離≤0、各補間座標は有理数で1回RNE。incident/projected witnessのmidpointを共有点にする。edge SATは有限segment closest pointsのclampと共有midpoint。
- edge closest-pointのdot determinantはInt128を超えうるため、この有界helperだけBigInteger exact rationalを使う。SAT/clip/normalはbounded Int128。浮動小数点やepsilonによる平行fallbackは導入せず、allocation最適化は後続にする。
- Featureはkind/ref/incident face・vertex mask/clip-plane mask、edge axes/support signsを整数で識別。world point完全重複はlower featureを採用。4点超はdeepest、以後既選択点からの最小距離最大、feature tieで削減し、最後にfeature順。

## normal impulse

Solver ID: `physics-contact-normal-angular-sub4-iter8-pos16-v0`。ContactBodyはFreeRigidBodyとIsStatic。静的bodyはv/L=0を要求し、逆質量/逆慣性0。ContactSettingsはgravity各component±16、restitution0..1。dynamic/static Sphere/Boxを含め最大64body、最大16plane。呼び出しはsingle-threadで直列化する。

contact point c、rA=c-pA/rB=c-pB、world inverse inertiaを使う:

```
u  = (vB + omegaB cross rB) - (vA + omegaA cross rA)
vn = dot(u,n)
sA = rA cross n; sB = rB cross n
k  = (invMassA+invMassB)*dot(n,n)
     + dot(sA, IworldInvA*sA) + dot(sB, IworldInvB*sB)
delta = (bounceTarget-vn)/k
lambdaNew = max(0,lambdaOld+delta)
J = n*(lambdaNew-lambdaOld)
A: v-=J/mA; LA-=rA cross J
B: v+=J/mB; LB+=rB cross J
```

kのnorm²項は量子化unitの誤差を含める。Box inverse inertiaはR*(IbodyInv*(Rᵀv))、Sphereは等方。各constraintの現在のLからomegaを再導出。bounceTargetは最初の接触速度が-1/8m/s未満なら-restitution*vn、それ以外0で、8velocity反復中は固定。Impulse accumulatorは各substepの0から始め、normalだけ、tangent/frictionなし。

Tick=1/64、4substep=1/256を維持。各substepは全dynamic自由積分→SAP/幾何→pair/feature順8velocity反復→16position反復。Positionはpairごとの最大depthに対しmass比で**COM位置だけ**補正する（q/L/vを変えない）。Slop=1/4096m、係数3/4、1反復補正cap1/4m、depth>1/2mは明示拒否。最後の残差≤1/2048m。回転による位置補正/摩擦/stack安定化は別工程。

入力はforce/torque/COM-relative world impulseを回転v0と同範囲で同期消費。staticへの入力を拒否。全candidate/substep/最終範囲検証が通過してからbodyとTickをcommit。k≤0、範囲/作者入力の角速度/深いoverlap/残差超過を含む失敗では全旧Save保持。

## 保存と観測

World ID: `physics-contact-world-sphere-obb-plane-v0`。完全Snapshotは版/contract fingerprint/Tick/settings、固定body定義/IsStatic、position/v/q/L、plane定義とSHA256をlittle endian・厳格count/lengthで保存する。Loadは版/hash/canonical/order/範囲を検査、Restoreは設定/固定topologyも一致してから交換する。

静的bodyのposition/qも固定collider配置に含め、Restoreでは一致を要求する。別配置の新World生成はLoadを使う。Geometry authoringはbodyのqをlocal copyでcanonicalizeし、q/-qを同一にする（Snapshot Loadは非canonicalを拒否）。

接触候補/manifold/lambdaはsubstep-local scratchでTick跨ぎ保持なし、warm cache/pending/allocator/RNGは存在しない。Contactsは現在のbody/planeから正規順に再構築し、StepのImpulse eventsは独立コピーの戻り値でWorldへ保持しない。これらは完全Checkpointではない。後でwarm/persistent stateを追加する際はSnapshot版も追加する。

## 事前受入

|Fixture|予算|
|---|---|
|AABB/SAP|別BigInteger rational AABBとraw差≤64（shape projection fixture）、全探索pair集合/順序raw完全一致|
|回転Box幾何|独立高精度15axis SAT（製品helper不使用）、seed/face/edge/corner/containment/parallel/tiny/separated。境界4096raw以内はmargin帯として明示、帯外classification一致。normal norm²差≤8raw。解析caseのdepth/point/normal差≤4096raw|
|Box face manifold|既知face overlap4点・feature一意/順序、逆authoring/符号q同一、回転/平行/稜線ケース。position witnessの形状整合性を確認|
|offcenter direct impact|A Box mass3/half(1,1,1)/center0、B Sphere mass5/r1/center(2,.5,0)/v(-1,0,0)、c=(1,.5,0)、n=+X。k=79/120。e1 J=240/79、vA=-80/79、vB=-31/79、LAz=120/79。e0 J=120/79、vA=-40/79、vB=-55/79、LAz=60/79。独立丸めoracle差≤128raw|
|上記momentum/energy|線形momentum誤差≤1e-6、total angular H=sum(L+p cross m*v)誤差≤1e-5。elastic energy相対差≤1e-5。e0 energy≤初期、解析275/158Jとの差≤1e-5（fixture限定）|
|回転接触World|offcenter衝突がL/qへ反映、separatingでは非引力、Box–Plane/回転staticBox接触。512Tickのfloor fixtureでdepth≤1/2048、有限範囲、energyを記録（摩擦/汎用stack認証ではない）|
|完全再開|CoreCLR/AOT/repeatの全Tick Save/event bytes一致、接触中checkpoint→別PID128Tick suffix/fullSaveとfinal一致|
|拒否/所有|遅いcandidate失敗/static入力/unknown/duplicate/深いoverlap、壊れた版・hash・契約・unit・shape・static state・topology、公開copy隔離、拒否時全旧bytes保持|

古いfree rotation v0のpayload SHAを保持し、substep helper抽出後も旧全raw結果を変えない。Windows x64両Runtime日常確認は`eng/verify-physics.ps1`を新runへ保存する。ARM64/他OS・GPU・可視Lab・SDK/Console・全旧回帰/fresh clone/CI/正式保存点/G5は今回未検証。原計画W36の永続manifold、W38の摩擦/warm、Joint/CCD/Sleepは未完了。
