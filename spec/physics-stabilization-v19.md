# 明示Stabilization v19 — 統合候補v6の限定契約

2026-10-06。v5を反映済みの本実装へ、回転Sphere/Boxの全区間norm下限を使う丸め誤差境界を追加した候補改訂v6。対象を絞った検証と正式G5受入は別であり、全Physics Alpha・実時間64Hz・性能改善を宣言しない。既存Dynamics／Dynamic Controller v16／Joint Controller v18の公開所有・保存境界と、固定Probe／入力／oracle／thresholdを維持する。

v6はmode内の数値証明の改訂であり、binary family/versionは19、公開API名と保存配置は維持する。World／Proof CIDと派生Fingerprintを更新し、未受入の旧v5 mode付き保存を明確に拒否する。Solver CID、既存default／v16／v18保存は維持する。最新の保持データと検証状況は[順次進捗](../plans/physics-next-progress.md)を参照。

## 1. 既定・明示opt-in・対象条件

`RigidDynamicsWorld`の既存constructorは`StabilizationV19Enabled=false`で始まる。setterや暗黙の有効化、disable APIはない。`WithStabilizationV19()`は旧Worldを`Load(Save())`で独立所有し、候補のmodeをtrueにし、profile検査・完全保存・再Loadを経て返す。元Worldは成功・失敗とも保持される。

Worldのmode有効化は次を要求する。

- `ContactManifoldCcdProfile=true`、Mesh collider件数0、restitution raw=0。
- 全moving BodyはSphere／Box／Capsuleのroot primitive。dynamicとkinematicの双方を検査する。kinematicは無限mass表現のため`IsStatic=true`でもmovingとして検査する。
- dynamic／kinematic Compoundは拒否する。immobile static CompoundはWorld profile自体には許可されるが、下記generic R経路や各証明の対象とは限らない。

modeだけではSleep設定、負のgravity、摩擦、Joint、明示CCD、特定形状の全域品質を要求・保証しない。各数値経路は追加条件を持ち、満たさない場合は元の経路／元の拒否を使う。新しい近接支持補正やcertificateは、対象外入力を成功扱いするfallbackではない。

|経路|追加対象条件と保持する挙動|
|---|---|
|generic Rの公開`RigidDynamicsWorld.Step`|mode=true、内部execution policyはLegacy、Joint0、Mesh0、kinematic0、restitution0、friction非zero、**全owned Body（staticも含む）**がSphere／Box／Capsule。static Compoundを含むWorldはmodeを保持できても、このgeneric primitive経路には入らない|
|Dynamic Controller|`CreateStabilized`／`ResumeStabilized`で明示する。既存D16の単一identity直立kinematic Capsule Actor、exact UnitY無限static Plane支持、水平直線target、全dynamic primitive明示CCD、Joint0を維持する。no-Joint full-normal／新摩擦は対象contactにactive kinematic endpointがないときだけ|
|Joint Controller|`CreateStabilized`／`ResumeStabilized`で明示する。既存J18のprimitive・単一Actor・Ground・Ball/Hinge／row32等を維持する。execution policyはJoint18で、**`allowQuantizedRest=false`の従来Joint摩擦経路**を維持する。Jointが0でもDynamic16／generic Legacyへ偽装しない|
|旧mode|既存public／Manifold／Controller／Joint sweep入口の新mode引数は既定false。旧Snapshotのmagic、fingerprint、上限、公開constructor、旧Joint18呼出を保持する|

generic Rはsame-TOIのprimitive band contactを収集し、dynamic endpointだけを通じて応答集合を閉じる。static／Planeは拘束として収集しても、別dynamic島への橋にしない。filter／Layer／Mask／DisabledPairs／Trigger／直接Joint pair除外は既存のphysical pair判定に従う。visited pairやgraphはこの固定poseに限り、新TOI／応答後のposeへ流用しない。wakeは回収後の最終接触集合も参照する。

Dynamic Controllerのstatic-only queryはdynamicの一時maskを0にした独立Query Worldであり、権威Worldのfilterを変更しない。支持は現在／target／終端でexact UnitYの同高無限Planeを要求する。Y=0の入力、XZ各成分絶対値`<=S/32`、Jump=false、Skin`S/4096..S/1024`と単一64Hz World Stepを保持する。有限支持、air、step、carry、回転支持床、第二kinematic、一般有限mass character responseを追加しない。

## 2. 公開C# API・所有・候補交換

`S=Fix64.Scale=4294967296`。次の例の`authoredRigid`／`authoredDynamic`／`authoredJoint`は、それぞれ上記既存profileを満たす独立Worldである。例はAPIの使用方法であり、任意Sceneの品質を認証するfixtureではない。

```csharp
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

static RigidDynamicsWorld EnableRigid(RigidDynamicsWorld authoredRigid)
    => authoredRigid.WithStabilizationV19();

static DynamicCapsuleControllerWorld EnableDynamic(
    RigidDynamicsWorld authoredDynamic, uint actorColliderId)
{
    var controller = DynamicCapsuleControllerWorld.CreateStabilized(
        authoredDynamic, new DynamicCapsuleControllerSettings(actorColliderId));
    controller.SetInput(new CapsuleControllerInput(
        new PhysicsVector3(Fix64.Scale / 64, 0, 0), false));
    DynamicCapsuleControllerStepResult step = controller.Step();
    byte[] checkpoint = controller.Save();
    return DynamicCapsuleControllerWorld.Load(checkpoint);
}

static JointCapsuleControllerWorld EnableJoint(
    RigidDynamicsWorld authoredJoint, uint actorColliderId)
{
    var controller = JointCapsuleControllerWorld.CreateStabilized(
        authoredJoint, new JointCapsuleControllerSettings(actorColliderId));
    byte[] checkpoint = controller.Save();
    return JointCapsuleControllerWorld.Load(checkpoint);
}
```

World getterは`Load(Save())`の独立copyを返す。D/Jの`Fork`、外部`Load`、`ResumeStabilized(world, settings, state, pendingInput?)`も全profile・geometry・Ground・pending・canonical検査を維持する。旧constructor／旧`Resume`へenabled Worldを渡すとfactory-requiredを拒否する。`ActiveContractId`、Jointの`ActiveExecutionContractId`、`StabilizationV19Enabled`から受理modeを読む。

WorldのBody／BodyDefinition／Terrain／Jointの4 reconstructionは所有元modeを候補へ引き継ぎ、mode profileを再検査してから保存／公開する。With APIやtrue no-opもmodeを保持する。候補Mesh追加やmoving Compound化は有効modeのまま受理しない。D/Jの`WithTopologyChanges`は同mode・同Tickを要求し、現在Groundを再probeする。Restoreは同modeを含む既存settings／完全topology条件を検査し、modeを暗黙変更しない。

単一threadの候補でinput／Solver／pose／warm／sleep／Trigger／State／result／完全Saveを準備し、成功後にだけ権威を交換する。D/Jは別Physics Stepや合成Impulseを後挿入しない。拒否時は旧owner、pending inputと全Save bytesを保持する。公開配列やSave byte[]の編集で内部ownerを書き換えられない。SHAは破損検出・契約bindingであり、外部編集履歴の真正性証明ではない。

旧Capsule Controller、MutableRigidSession／可変Controller Session、SDK／Game／Labは自動で新modeへ移行しない。新modeとSession owner／lineageの統合は別工程である。

## 3. no-Joint normal・摩擦候補の固定手順

この節のfull-normal／量子化rest／work-triggerは、対象generic RまたはD16のmode付きno-Joint経路に限定する。Projectionの`allNormalConstraints=false`と摩擦の`allowQuantizedRest=false`は旧既定であり、Joint18の従来callerは既定falseを保持する。内部allowtrueもJoint row／JointStateが存在すると`STB19_FRICTION_JOINT_SCOPE`を拒否する。

normal metricは既存directed Response／RNE順序で構築し、元の対称RNE平均を保つ。最大normal row32。全normal制約を保持し、各active-set solveは64trial以内で最負lambdaを削除し、zero lambdaも固定equalityから除き、全inactive inequalityを既存64rawで検査・追加する。lambdaは非負、上限`512*S`。退化metric、64trial超過、bounds／overflowを成功へ変えない。

摩擦候補は同poseで次を行う。

1. 原始contact layout・index・全start feasibilityを検査し、接線accumulator0を要求する。正normal行から旧2D tangent basis／metricで提案を作る。
2. 新modeの**個別提案容量**はchecked `RNE(muRaw * normalRaw / S) + 64`。提案長のceilingとRNE係数で縮小する。これは既存のcone64 shellを提案生成にも使う量子化モデルであり、strict authored `mu*N` diskと同じ契約ではない。RNE rescaleで厳密円内を保証したとは扱わず、最後のexact-square cone検査を必須にする。
3. original clipped proposalを変更せず、最初に`Candidate(S)`を1回試す。各candidateでは丸め済みTをそのalphaから全再構成し、Tだけのprojected trial velocityからfull normalの**total lambda**を求める。RHSは`target - Dot(normalRow, trialVelocity) + K*oldNormal`。全rowの`deltaN=nextN-oldN`を使う。
4. `T + ALL deltaN`のgeneralized rowを一括構築し、private Body cloneへ**ONE combined Apply**する。Tを先にApplyしてnormal solveする二段更新は行わない。predicted LCPだけでは受理しない。
5. actual post-Applyのnormal／全contact inequality／cone／bounds／Joint scope／下記rest／**両actual work**を検査する。選択されたcandidateだけを保存配列へ交換する。

alpha探索は最初のSと既存最大32midpoint、計最大33candidateである。各candidateのfull-normal64、既存velocity12を増やさない。丸めfeasibilityは単調とは限らず、これはbounded safe searchであって、最大alpha・最大散逸・全方向探索の認証ではない。

### original full-S tangent-work triggerとrest mask

最初の**未mask**`Candidate(S)`が元のT-work検査まで到達し、そのunrounded actual tangent workが正だった場合だけ、残る32midpoint用に提案をmaskできる。combined-only拒否、normal／cone／Joint拒否だけではtriggerしない。拒否済みSの仮想combined workの符号はtrigger条件ではない。新たにmasked Sを試すことはない。

mask対象はoriginal Nが正で、original **clipped proposalが実際にnonzero**で、次の同一per-contact predicateを満たすrowだけである。

- checked Int128 `muRaw * normalRaw <= S`。これは**TRUE authored Coulomb半径<=1raw**であり、RNE容量やcone+64は使わない。
- または、generalized unit tangent ContactRow dot actual V/omegaの2D unrounded numerator diskと、`RigidFrictionSolver.RelativeVelocity`のphysical tangent 2D unrounded numerator diskが**双方**`<= (64*S)^2`。各componentのabsを先に`64*S`以内で検査し、checked平方和を比較する。

単なるrounded Dot=0、片方だけの64raw、normal residual65536への読み替えは許可しない。各masked rowはONE Apply後の**actual nextBodies／actual nextVelocity／nextNormal**で同じORを再検査する。他rowのTやcounterNがmasked rowのslip／loadを変えた場合、beforeだけを根拠に省略しない。original zero proposalやN0 rowに新しい省略義務を付けない。

全33候補が未受理でも、active>0、work拒否>0、cone／normal／Joint／post-rest拒否0、全T0、全active rowが同じORを満たし、全original start feasibilityを再検査したときだけ、Body／Joint／N／Tを**一切書かず**returnできる。それ以外は元の`JNTCTL_FRICTION_ALPHA_PROGRESS`拒否を保持する。真の半径<=1rawでも他の表現可能方向が存在し得るため、全方向が非passiveという不実現性証明にはしない。省略Impulseのper-contact予算と64raw residualは、累積velocity drift上限の証明ではない。

### BOTH actual work

T rowについて`sum rowComponentRaw * (beforeVelocityRaw + actualAfterVelocityRaw)`をchecked Int128で計算し、**未丸めで<=0**を要求する。allowtrueでは同じactual V／omegaから、Tと全deltaN rowのcombined workも別に**<=0**を要求する。1/2と固定scaleは正なので符号検査に省略できる。丸めDot=0で微小正仕事を隠さない。normal active-set変更を仕事中立と仮定しない。

いずれもcandidate交換前の局所検査であり、target／external workを差し引かない。新no-Joint scopeでは計上外Joint reactionを作らない。**wholeStep energy、重力／position補正を含む総energy、D/Jのprescribed kinematic external work、physical contact-point最大散逸は未測定・未認証**である。局所generalized work条件をそれらの代用としない。Joint18の旧Joint-preserving摩擦・T-work契約は別の従来経路として保持する。

## 4. original-motion全区間証明・prefix・補正

新sweep引数`stabilizationProfile`は`controllerRest`と独立し、旧入口ではfalseである。modeだけで対象外のprimitive／Motionを証明済みにしない。generic Rの狭いprimitive/noJoint/noKin経路とD/Jの既存recovery条件に従って呼び出す。

Sphere/Box・Box/Planeのcertificateはoriginal quaternion4成分、Motionと同じ丸め済みdq、元durationのnormalized Eulerを使う。`p_i(u)=2*S*q_i + dq_i*duration*u`、`D=sum p_i^2`とnorm下限を全区間で証明する。一般回転matrix誤差、normalize/RNE、Box vertex／COM／Sphere支持／unit dotの誤差を外側へ加算する。固定face、moving face、selected-axis squared distanceをdegree6までの整数Bernstein／de Casteljauで証明し、各polynomial invocationのpop上限32を保つ。sampleは候補face／axis／maskの選択だけであり、endpoint／chordの一致で全区間を受理しない。

Sphere/Boxだけで、元の全区間norm下限S/2と旧budget正値の検査後に、同じdegree2のDから追加下限R=S-16を整数Bernsteinで証明する。成功時はE=ceil((max_i|dq_i|+S)/(2S))、qError=max(8,ceil(4SE/R)+4)を使い、旧qErrorより小さい場合だけ既存matrix／vertex／dot誤差包絡を再計算する。証明できなければ旧8*preError+16を保つ。元のMotion・3072raw band予算・1024raw guard・prefix32／CA64／impact8／solve12の上限は維持する。

strict separated-pathのnull recoveryは全original区間にstrict separationを証明したときだけ。initial bandのbounded recoveryは元のInitialFaceImpactとinitial非closing判定の後に限定し、sharedHit midpointのexact normal velocity thresholdも保持する。early-separatedのclosing未来接触をbounded nullで消さない。proof false／対象外／証明の曖昧さは既存certificate／旧CA／元拒否へ戻る。

正prefixは元Motionのprefix全区間を証明し、Fractionから積をRNEして**同じprefix timeへ戻ること**、actual finite distanceがInsideまたはUpper<=4096raw、At(prefix)のshared midpoint／Normalでactual normal velocity `<-65536raw`を要求する。true-nullを返すprefixはない。最大32回のprefix二分探索（proof成功でlowerをmidへ、失敗でupperをmidへ更新）／既存separated interval探索の固定予算を維持する。first TOIの厳密性、全future検索の完全性、任意高曲率形状を追加認証しない。

mode付きD16/noJoint/noMeshのdynamic Sphere–Boxだけでposition activationを1024rawにする。既存Actor／Joint-Sphere/UnitY Plane activationと旧modeを保持する。query／discrete contact margin64、CCD band4096、DistanceGuard1024、通常residualを拡大しない。

### quiet Plane settleとSleep wake

実current-substep CCD proximity・positive N・tangent0・exact UnitY Planeの支持を証明したawake島だけを、既存position phaseのpath reset直後に試す。Sleep設定、mesh0、負のY gravity・XZ gravity0、全dynamic member V=L=0／pure primitive、同Plane／同gap `64<gap<=1024raw`、非driven、force／kickなしを要求する。motor／static Joint endpoint／島外Joint endpoint、foreign／ordinary／tangent eventは根拠にしない。

全memberのCOMを同じ`-gap*UnitY`へ並進し、姿勢／V／Lを保持する。全rounded supportがgap0・実ordinary contactを作ること、全移動区間のmargin込みendpoint-union AABBが島外全collider（Trigger／filter除外も含む）とstrict disjointなこと、他全Planeとのcontactがstart／end双方にないこと、JointDiagnostic raw同値を要求する。曖昧なら旧経路を保持する。cache／event／quiet／sleepを人工生成しない。

補正は既存`GuardCcdPosition`へ課金し、累積`S/4096=1048576raw`以内を要求する。これはgap1024rawや「pospath4096」の分母表記と異なる。guard拒否は握りつぶさず、補正後のposition graphは再生成する。

静的UnitY Plane支持でalready-awakeかつquiet進行済みのmemberは、それだけを新外部wake要求とせずquietを保持できる。Sleeping／Quiet0、membership変更、dynamic／kinematic／motor影響、回収したnon-Plane rowは元のwake規則を維持する。初回hitsだけで回収後接触のwakeを落とさない。全押されたBodyやJoint島のSleep、slidingとrollingの一般品質を一つのquiet witnessから認証しない。

## 5. 固定数値予算

|項目|v5でも保持する予算|
|---|---:|
|Tick／substep|1/64秒／4×1/256秒|
|velocity／position反復|12／16|
|impact batch／CA advance|8／64、各substep|
|prefix二分探索／既存bisect|各最大32回|
|polynomial pop／separated interval pop|各invocation最大32（prefix探索とは別枠。複数呼出のkernel性能は未測定）|
|contact／normal rows|32|
|normal active-set試行|各solve最大64、摩擦の各tested alphaでも最大64|
|摩擦alpha|original S 1回＋最大32midpoint＝最大33候補|
|normal impulse上限|`512*S`、既存bounds／checked overflowを保持|
|normal／Joint velocity residual|65536raw＝S/65536|
|contact band／DistanceGuard|4096raw／1024raw|
|Coulomb丸めshell|既存exact-square radius `RNE(mu*N)+64raw`|
|quantized rest／TRUE cone quantum|64rawの両exact2D disk／真のmu*N<=1raw|
|ordinary geometry margin|64raw|
|CCD position path|累積1048576raw＝S/4096、各position phase|
|contact／Joint最終幾何|既存contact S/2048、anchor／axis S/1024、limit S/512の限定検証を維持|

既存bounds・Actor input・Joint row予算・finite geometry拒否は上表だけで置換しない。新予算は正常な範囲すべてが必ず受理されることを保証せず、上限やquality残差で全Tickを拒否する。

## 6. 保存・fingerprint・mode同一性

3つの新CIDは`RigidStabilizationSnapshot.cs`の単一宣言元から固定する。旧CID文字列、旧D16／J18 fingerprint構成、旧World maximumは変更しない。次が本候補のexact UTF-8 CIDである。

```text
StabilizationV19ContractId=physics-stabilization-explicitoptin-allnormal64-zero-prune-fullinequalities-normal32-friction32-directedfullnormal64-per-testedalpha33-onecombinedapply-bothT-and-combinedactualworknonpositive-individual-existing-cone64-shell-ceilproposal-before-sharedalpha32-initial-fullS-tangent-work-positive-trigger-nonzero-clipped-restmask-in-remainingalpha32-same-before-after-rest64-or-truecone1-exactmuN-genericpublicprimitive-nojoint-nokin-sameTOIclosure-originalquat4-degree6-bernstein32-midpointtol65536-sphereboxposition1024-quietplane1024-staticUnitY-supportwake-recoverednonPlane-oldwake-path1048576-sub16-tightnormSminus16-maxcomponent4SEoverRplus4-min8-oldfallback-v19-v6
StabilizationV19SolverContractId=physics-stabilization-directed-normal32-active64-zero-prune-fullinequalities-batchfriction32-directedfullnormal64-per-testedalpha33-onecombinedapply-bothT-and-combinedactualworknonpositive-individual-existing-cone64-shell-ceilproposal-before-sharedalpha32-worknonpositive-initial-fullS-tangent-work-positive-trigger-nonzero-clipped-restmask-in-remainingalpha32-same-before-after-rest64-or-truecone1-exactmuN-genericpublicprimitive-nojoint-nokin-sameTOIclosure-exact2d-physical2d-wholestartfeasible-pos16-targetzero-activation1024-path1048576-staticUnitY-supportwake-recoverednonPlane-oldwake-v19
StabilizationV19ProofContractId=physics-stabilization-originalquat4-normalizedeuler-fullinterval-degree6-bernstein-decasteljau32-normhalf-conditionalnormSminus16-qerrorMax8ceil4SEoverRplus4-legacy8e16fallback-matrix8e4e2-strictseparation-initialband-midpointtol65536-exactprefix32-planePrefix32-band4096guard1024-quietplanecommontranslation1024-corridor64-directedfullnormal64-per-testedalpha33-onecombinedapply-bothT-and-combinedactualworknonpositive-individual-existing-cone64-shell-ceilproposal-before-sharedalpha32-initial-fullS-tangent-work-positive-trigger-nonzero-clipped-restmask-in-remainingalpha32-same-before-after-rest64-or-truecone1-exactmuN-genericpublicprimitive-nojoint-nokin-sameTOIclosure-legacyfloorproof-v19-v6
```

World fingerprintは`SHA256(UTF8(WorldCID + "|" + old ContactManifoldCcdContractId + "|" + SolverCID + "|" + ProofCID))`。D/Jの新fingerprintはそれぞれ**旧fingerprint byte[32]**に`UTF8(WorldCID)`を連結してSHA256する（文字列hexや追加separatorではない）。`StabilizedContractId=old ContractId+"|"+WorldCID`、Jointの`ActiveExecutionContractId=old ExecutionContractId+"|"+WorldCID`。3CIDの改訂がWorldのnested canonical保存を通じてD/Jへbindingされる。

### World PHYSTB19

|offset|bytes|内容|
|---:|---:|---|
|0|8|ASCII PHYSTB19|
|8|4|little-endian UInt32 19|
|12|32|上記World fingerprint|
|44|4|nested length N|
|48|N|**complete PHYPAT13だけ**、nested fingerprint／SHAを含む|
|48+N|32|全preceding outer bytesのSHA256|

新外側overheadは80bytes。`MaximumStabilizationSnapshotBytes=MaximumKinematicSnapshotBytes+160`、N上限は`MaximumKinematicSnapshotBytes+80`。PHYSTB19は新mode bitを表し、nested body/state列へ追加flagを挿入しない。Loadはlength／hash／version／fingerprint／nested magic・残tail／下層profile／canonical全Saveを検査する。PHYPAT13 readerはPHYPAT13とPHYSTB19をnestedとして先に拒否するため、`PHYSTB19 -> PHYPAT13 -> 既存lower codec`の固定深度を守る。任意alternating recursionを許可しない。

### DYNSTB19／JNTSTB19

|offset（inputなし／あり）|bytes|内容|
|---|---:|---|
|0|8|DYNSTB19またはJNTSTB19|
|8|4|UInt32 19|
|12|32|各StabilizedFingerprint|
|44／48|4／8|Settings BodyId／SkinRaw|
|56／60／84|4／24／24|GroundId／GroundNormal／Displacement|
|108|1|input present flag0/1|
|109（present時）|25|Translation24＋Jump1|
|109／134|4|nested length N|
|113／138|N|**complete PHYSTB19だけ**|
|113+N／138+N|32|全preceding outer bytesのSHA256|

全長は145+N／170+N。`MaximumStabilizedWorldSnapshotBytes=RigidDynamicsWorld.MaximumStabilizationSnapshotBytes`、wrapper maximumはその+512。旧DYNCTL16／DYNJNT18は元PHYPAT13のみ、旧maximumを保持する。外側modeとnested modeの混在、rehashされた別CID／不正flag／length／余剰tailを受理しない。Restore mode違いを型が同じという理由で受理しない。

### 20 persistent＋7 scratchの所有台帳

|slot|方針|
|---|---|
|`_bodies`, `_planes`, `_joints`, `_jointStates`, `_cache`, `_continuousBodies`, `_triggerPairs`, `_sleepStates`, `_kinematicBodies`, `_pendingKinematicTargets`, `_meshes`|11配列を独立clone。raw要素保持、sealed immutable Geometry／Mesh参照だけ共有|
|`_indices`, `_connected`, `_physicalExcluded`|3mutable containerを独立所有。connected／exclusion aliasは新owner内だけ|
|`_collision`, `_sleepSettings`|2sealed immutable値を共有|
|`_settings`, `ContactManifoldCcdProfile`, `Tick`, `_stabilizationV19Enabled`|4値の完全保持。計20persistent|
|`_kinematicStarts`, `_kinematicDeltas`|fresh empty|
|`_kinematicElapsed`|0|
|`_kinematicStepMoving`, `_kinematicCcdResponders`, `_ccdPositionPath`|null|
|`_controllerExecutionPolicy`|Legacy。計7scratch|

新normal／rest／proofの永続solver stateを追加しない。private accepted forkはmodeを含む20値を保持し、7scratchはfresh Loadと同じresetを行う。公開getter／Load／Resume／Restore／Forkの検査を省略する根拠にはしない。追加fieldを評価側のoracleから隠して成功扱いせず、所有台帳とcodec／public roundtripを別々に検証する。

## 7. 明確な拒否

|境界|具体診断（最初に成立する既存検査を優先）|
|---|---|
|World profile|STABILIZATION_V19_MANIFOLD／MESH／RESTITUTION／BODY_SHAPE|
|World envelope|STABILIZATION_V19_SNAPSHOT_LENGTH／HASH／FORMAT／NESTED／CANONICAL。readerの既存DYNAMICS_SNAPSHOT_FORMAT／COUNTも保持|
|mode違いのWorld Restore|DYNAMICS_SNAPSHOT_TOPOLOGY|
|旧D/J factory／Resume|DYNCTL_STABILIZATION_FACTORY_REQUIRED／JNTCTL_STABILIZATION_FACTORY_REQUIRED|
|D/J topology mode／Restore mode|STABILIZATION_TOPOLOGY_MODE／DYNCTL_RESTORE_PROFILE／JNTCTL_RESTORE_PROFILE|
|D/J snapshot|元DYNCTL_*／JNTCTL_* LENGTH／HASH／FORMAT／FLAG／NESTED／CANONICAL|
|Capsule／mutable Session|CONTROLLER_STABILIZATION_UNSUPPORTED／MUTABLE_STABILIZATION_UNSUPPORTED／MUTABLE_BODY_STABILIZATION_UNSUPPORTED|
|新no-Joint摩擦scope／layout／start／progress|STB19_FRICTION_JOINT_SCOPE／JNTCTL_FRICTION_LAYOUT／START／ALPHA_PROGRESS／FINAL|
|contact／metric／active-set／position|JOINT_CCD_CONTACT_COUNT／CONTACT_METRIC／CONTACT_ACTIVE_LIMIT／POSITION_PATH、既存DYNAMICS_IMPULSE_BOUNDS／CCD impact・advance上限等|

profile／proofが対象外の分岐は成功診断へ置換しない。証明がfalseなら元のfallbackが拒否する場合もある。数値limit／residual失敗を「想定した拒否」として本来の品質caseの成功数へ混入しない。再hashed semantic candidateも全canonical／mode／profile検査対象である。

## 8. 証拠、必要な受入、未測定

私有v51・固定D16 seed1の4096Tickだけは、CoreCLR PID56752のproducer原本がstatus=passed、275check／failure0。contact maximum894raw、独立Plane10raw、firstActorcontact Tick1、warm77Tick、**無関係quiet Box** quiet4049／sleep4019Tick、sensor Enter32／Exit32を記録した。固定fixture／oracle／thresholdは変更0。これは旧CIDを使った私有数値試行であり、new CIDを持つ統合v5、4seed、NativeAOT、repeat、96 consumer、whole G5の正式受入ではない。原report SHAは`010b6aeb4a3e83ee87899101e7f52b3cfe69926fbed7d14e82f1fedff94bd1dd`。

同reportのpublic Step warm3968sampleはmean18.6942ms、p99 259.6321ms、max387.4577ms、mean allocation18,559,920.69bytes、max447,364,568bytes、warm window Gen2=3で性能passed=false。kernel attribution、外側計測環境qualification、runtime matrixを認証しない。numericCoverageComplete／localDeterminismPassed／residualAndGeometricStabilityPassed／numericPerformancePassed／g5Certificateはすべてfalseを保持する。quiet Box witnessを押された全Body／全Joint島のSleep認証にしない。

正式採用前には少なくとも次を独立原本で閉じる。

- old modeのWorld／D16／Joint18／Yaw／public raw、診断、元fixture・閾値・code／tool／lock／製品の完全比較。新fieldとmodeの互換境界を別に検査する。
- 公開opt-in／defaultfalse、owner isolation／Fork／With／4Topology、mode違いRestore、nested alternating／rehash corruption／tail／profile拒否、late Step失敗時の全pendingとowner保持。新明確拒否を品質通過と混ぜない。
- 物理focused caseの解析normal／friction、滑走／rolling／実接触、sleep／wake／recovered non-Plane、Joint legacy path、codec／保存再開。静的API／syntax照合は実Compileや数値到達の代替ではない。
- 固定4seed `[1, 0x13579BDF, 0x2468ACE1, 0xC0FFEE01]`、R free旧mode4096／support新mode8192、D16新factory4096、Y17旧mode8192、J18新factory4096。CoreCLR／NativeAOT／Core repeatをserialに実行し、全State／event／Snapshotのrawを比較する。
- accepted CoreCLR主producerの48checkpointだけを親とし、各checkpoint×両Runtimeの**96新PID**で128Tick suffix。Native／repeatの全checkpoint・期待／local rawはCore主へfullbytes拘束するが、別producerから新PID再開したとは称しない。合計99report、PID／runtime／checkpoint SHA／receipt binding、source／lock／製品／raw／終端guardを全確認する。
- public StepのみのStopwatch／allocation sampleとreceiptを全保持し、proposal性能目標p99／max15.625ms、通常64KiB／Joint128KiB、Gen2=0を緩めない。数値通過とbudget達成、環境qualification、最終performance flagは別に判定する。

原12scenario／4時間／200GB案、長いSession／ECS／Game／SDK／GPU／一般Alpha、pure kernel性能、wholeStep energy・閉鎖系energyの一般認証、D/J external kinematic work、Hinge／limit／motorの本G5 lane到達、全bodyのphase反復、他CPU／ARM64／parallel／CI／fresh clone／正式保存点は未測定・未認証として残る。環境上限20GiB／producer計2時間を原提案の達成と読み替えない。

**strict authored Coulomb disk、physical contact-point最大散逸、一般maximum dissipationをこのcone64-shell候補から認証しない。** 新CID付き統合v5と正式matrix／clean再現が閉じるまでは、私有passを旧accepted sourceやfailed G5の代替証明にしない。
