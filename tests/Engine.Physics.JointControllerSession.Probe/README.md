# Joint Controller Session Probe

2026-10-06。工程6の限定Session Probe。[正式原本と進捗](../../plans/physics-joint-controller-progress.md)でCoreCLR／NativeAOT／repeat各2,952検査、pending／mixedの4新PID128Tick各527検査を確認した。GPU／Game／SDK制作接続は本Probeの範囲に含まない。

S01〜S08を、[v18 API／codec契約](../../spec/physics-joint-controller-v18.md)へ接続した。
唯一のpersistent authorityは完全RIGSES14。outerはMUTJNT18で、Joint表を重複保存しない。
旧v16のpublic API型名/profile診断だけを置換し、既存DS01〜DS15のcase・入力・独立
normal4096raw、接地32raw、angular16、Skin=S/4096、Score schema／seed41、失敗時全Save保持、
双方Body-kind／ColliderId／static pose／filter／terrain／protected pair保護を省略しない。
旧v16のJoint全拒否2項目は、このprofileのActor endpoint拒否／未知Joint handle拒否へ
明示変更した。元fixture／旧goldenは編集していない。新profileの成功を旧profile受入に代用しない。

## 実行前に固定したJoint oracle

S=2^32、Actor100はidentity Capsule r=S/8/half=S/4、
Ground300はexact UnitY infinite Plane y=0、ActorY=3S/8+Skin。
dynamicは全explicit CCDで、Mesh／primitiveは障害物のみ。

静かなowner/FIFO fixtureは、零gravityのSphere10=(4S,ActorY,0)、
Sphere11=(4S+S/4,ActorY,0)、Sphere20=(8S,ActorY,0)、
Sphere21=(8S+S/4,ActorY,0)。Ball50は10→11、
Hinge60は20→21、anchors±X*S/8、Hinge axesY/referenceX。
両anchorは最初から一致する。constructorへHinge→Ballの逆順で渡しても
ID順generationは**50→1、60→2、next3**。BodyのUUIDはcollider番号から独立に
固定し、endpoint期待はUUIDとGetした完全handleから組み立てる。
JointBindingsを自分自身の期待値にしない。

Joint70を初回生成するとgeneration3、同FIFOのdelete/recreateで4。
late stale fixtureは最初の候補Joint番号消費後にendpoint再生成を行い、最後の
古い完全handleで失敗する。全owner保持後の正常retryはgeneration1を取らなければ失敗する。
Body future handleは、現在のEntity数にgeneration1を付けた未存在handleとして具体拒否する。

継続fixtureは既存v16のBody push／contact warm／Body2 sleep／sensor trigger／RNG
を保持し、次の遠方島を追加した。正式jnt-v1の全Runtime／再開で下記warm／sleep条件を観測した。

- driven Hinge50: dynamic Sphere10=(12S,S,0)、static Sphere11=(12S,2S,0)。
  anchors±Y*S/2、axesY/referenceX、Motor speedS/8／torque capS/64。
  world anchor1.5Sは一致し、gravityを受ける**実nonzero Joint LinearImpulse**を要求する。
- quiet Ball60: dynamic Sphere12/13=(-12S,S/8-32,0)/(-12S+S/4,S/8-32,0)、
  anchors±X*S/8。24Tick prelude後に両Bodyがsleepし、Joint stateが全coldになることを要求する。
- unconnected Sphere14/15=(-16S,S/8-32,0)/(-16S+S/4,S/8-32,0)は、
  public numeric topologyでBall70を追加する対照に使う。new Joint全cold、
  retained Hingeの実warm全rawと無関係Body1 contact warm／全Body rawの保持を要求する。

既存 solver の32bilateral/contact rows、8impact batches、12velocity/16position
iterations、position／Impulse／angular／residual guardは変更しない。
pending row estimateは30まで受理し33を具体拒否する。複数Ballを同pairへ
queueするrow-only境界fixtureは数値Stepを行わず、rank／closed-loop品質の成功を主張しない。

## 全case

|CLI case|固定した要求|
|---|---|
|owner/lifetime/fifo/system/refusal/snapshot/ownership|元DS01〜DS14を新profileで実行。NoJoint解析／Body寿命／ECS RNG／Pose保護／terrain・kind双方Restore／gettersとresult隔離を維持|
|joint-owner|S01/S02: 初期定義・generation・両endpoint完全owner、getter隔離、現在Body生成後のJoint生成・destroy・ID再利用、old handle、new cold／retained実warm／unrelated cache|
|joint-fifo|S03/S04/S08: Joint→Body destroy合法、逆順拒否、候補番号消費後のlate stale全rollback、clear/retry/fork、Joint／Body／Entity／field/input/RNGの6FIFOと全replay、future／wrong-owner endpoint|
|joint-system|S07/S08: Pose Writes登録拒否、read-only Pose.Setのmirror後拒否、実warm/sleep＋Joint FIFO/Body/field/RNG後throw、全Save/寿命保持、正常retryの単一番号・Tick・RNG、双方Fork隔離|
|joint-snapshot|S05/S06: semantic/canonical外部候補のsame-lifetime Joint anchor/axis/limit/motor/BodyID／双方UUID/fullhandle Restore拒否、別generationの新定義Restore受理。固定Mesh定義/filter/owner/pairも保護。invalid lifetime/next/endpoint/pending codecを別fixtureで拒否|
|resume|S01/S02/S04/S07/DS15: pending/mixedの実Jointwarm＋sleep/cold/trigger checkpoint。各128Tickの全Save／contact／events／owner／Joint寿命／RNG／同PID replayと別PID resume|

## adversarial inputとcodec

外側offsetはinput flag184、absent nested length269/start273、
present294/298。fixed outer全長305+N、inputは25追加。
outer parserは全fieldを順に数え、public現在値をcrosscheckする。
RIGSES14 tailはheader92 + fixedBinding40*n + 完全ECS length + 完全Physics length、
nextulong8/count4/各ID4+Generation8/pending。読み取りcursorをpublic Joint ID/Generationへ
crosscheckする。pendingCreateJointはkind7、両handle16、Joint definition194の計214bytes。
これらは生成した入力の検査だけで、製品codecのコピーや編集APIにはしない。

same-lifetime Joint定義候補はpublic Physics/一般Session constructorを使い、
元のopaque nested lineage32だけを転写してSHAを再計算する。
両endpointの寿命候補はpublic一般SessionのJoint destroy→Body destroy/create→Step→
current endpointでJoint create→Stepを行う。生成されたnew Joint寿命表だけを
旧generationへ変えたgenerated external inputである。next番号と他Jointを保持し、
**nested public Loadのcanonical成功→outer public Loadのsemantic/canonical成功を先に必須**
とする。その後に狭いRestore guardの具体コードと旧ownerの全bytes保持を要求する。
Loadが先に失敗した候補をRestore成功coverageへ数えない。
両endpointのUUID変更とsame-index/different-generationを個別に試す。

invalid codecは別扱い。zero Actor/Ground UUID/index−1/256/generation0は元DSで維持し、
Joint endpoint両UUID0、JointId/Generation/next0、重複寿命、next境界、
pending両handleのGeneration0/index−1/256/現在の違うBody ownerを追加する。
ECS変異はECS自身→nested→outerの全SHAを再計算してからspecific refusalを要求する。
duplicate pending Jointは一般Sessionのpublic queue/Loadがcanonicalに通る対照の後、
new outerのprefix ID conflict拒否を要求する。nextulong.Maxのvalid外部allocatorからの
生成はapplicationで具体exhaustion拒否＋全保持を要求する。

## 128Tick suffixと実行入口

    <probe> --output <new-main>
    <probe> --output <new-case> --case joint-snapshot
    <probe> --output <new-consumer> --resume <accepted-main>/pending/pending.bin
    <probe> --output <new-consumer> --resume <accepted-main>/mixed/pending.bin

pendingはTick24のinput保留/FIFO0、Joint50/60のgeneration1/2。
mixedは同checkpointからBody1 delete/create、game Entity create、Score Set、
driven Joint50 delete/createの6FIFO、inputと追加RNGを保存する。
suffixではi32/64/96でもBody/Jointを再生成し、final Joint50 generation6、
quiet Joint60 generation2、Body1 generationが計4回進むことを独立要求する。
Joint10/11/12/13の全endpoint handleは保持する。

各directoryへpending.bin、states.tsv（128行、Tick/full outer SHA+base64/full result bytes）、
events.bin、final.bin、producer.jsonを出す。eventsは全result／contactに加え、
全Physics/ECS/nested Save、JointBindingsの全定義と両owner、Joint warm state、
Sleep／TriggerPairを含む。partial rawは毎Tick flushし、失敗prefixを残す。
同PID replayとconsumerは**全bytes**を比較し、consumerはactual PIDの相違、
role/input SHA/start/end/128/final SHAをreceiptへ結び付ける。
同PID replayの戻りrawも出力直下のresume-{phase}-local.states.tsv／.events.bin／.final.binへ
保存し、総合helperがproducerのstates/events/finalと全bytesを独立照合する。

各Runtimeで2consumerを新PIDに起動して計4別PID、main/repeatの全rawも比較する。
総合helperはproducer report passed/coverageComplete、期待actual Runtime/x64、
4consumer PID相互独立、source/project/lock/製品の事前事後pin、file集合と全bytesを
別途gateする。report/receiptの時計/PID/allocationはJSONだけでrawへ入れない。

reportは全caseの成功かつgapなしのmainだけcoverageComplete=true。
単一case/consumer passedをS01〜S08完成や旧v16回帰の代わりにしない。
意味的Loadの不成立、未到達、想定specific codeの差はfailed原本としてrootのBuild/runで
調査する。oracleや予算・拒否集合を結果に合わせて広げない。
TPS／64Hz性能・128Tickを超える安定性・一般Joint品質・G5／ARM64／Lab/Game/SDK/GPUは別受入。
