# Joint18 numeric Controller Probe

2026-10-06。工程6の限定numeric Probe。[正式原本と進捗](../../plans/physics-joint-controller-progress.md)でCoreCLR／NativeAOT／repeat各2,062検査、pending／mixed各Runtimeの新PID128Tickを確認した。下記3coverage gapは残る。旧goldenや数値oracleを候補の出力へ合わせて変更しない。

production APIとcodecは[v18契約](../../spec/physics-joint-controller-v18.md)を参照する。`JointCapsuleControllerWorld` の DYNJNT18／v18 を使い、Sessionとの二重authorityを作らない。固定した公開ContractIdとExecutionContractIdをreportへ保存する。

## 配置と実行

このdirectoryのliteral ProjectReference `../../src/Engine.Physics/Engine.Physics.csproj` → Physics → Core がBuild閉包となる。既存net10.0／C#14／warnings-as-errors／AOT-compatible propsとlocked WindowsSdk NativeAOT helperを使用する。

CLIは `--output <fresh> [--case <name> | --resume <pending.bin>]`。known caseは `J01`～`J09`、`ownership`、`resume`。unknown caseはfailed report、未知または不完全な引数はexit2。fixture失敗はfailed原本を残してexit1。例外を成功へ変えるfallbackやgolden更新モードはない。

## 事前固定fixtureと独立期待

- J01: Joint0のv18と同入力のv16を8Tick比較。完全Physics Save、Controller State、actual contact/trigger/query eventsを一致させる。outer magic／fingerprint差は別契約。初回SphereのVx2S／外部Impulse2Sは独立解析。
- J02: Sphere2体、mass1／2、半径S/8、中心間S/4、Ball anchors±S/8 X。初期ActorとのgapS/128、wishX=S/32。両Vx2S、spin0、外部normalImpulse6S、kineticEnergy6S。速度・momentum・Impulse許容は**4096raw固定**。Energyは誤差伝播を含む32×4096raw固定で、速度やImpulseの許容を置換しない。
- J03: 同mass1の4球、Ball2組。組間は32raw正gap（4096raw band内）。Actor→D1—Joint—D2→rest D3—Joint—D4の固定点closure。全4Vx2S／spin0／外部Impulse8S／kineticEnergy8Sを同じ4096raw期待で確認。D4だけを省かない。private local inclusionはproductionの新assert、Probeは全4応答・公開残差で観測する。
- J04: 2球を同じ固定static Bodyへ別Ballで吊る。D2の実sleepを先に確認し、D1 impact後もD2 fullBody／Joint warm／sleepが保持されることを要求。共通clockによるawake unrelated pose差をstatic bridgeの証拠にしない。
- J05: yaw Hinge Boxへのoff-center Capsule impact。正normal／正yawの幾何witness、実continuous impulse、Box yaw／軌道COM、Actor exact target／identity、全Joint・contact残差を要求。
- J06: free center-pivot Hinge Motorは既存substep h=S/256、torque S/64。独立期待Ly=4×torque×h、per-substep capを固定。small pure-yawのangle上界はBigInteger比 `2*qY/qW<=limit`（atan(t)<=t）で確認。別のcontact/TOIありMotorはcap不増、locked0 limitは実Motorと逆Limit反力・Ly0／identityを要求する。TOIごとにMotor workを再加算するfixtureへ変更しない。
- J07: quiet Ball島の実sleep→Actor impactで両endpoint wake。別の上下Ball球をPlane支持＋gravityに置き、実nonzero Joint/contact warmと再利用を確認し、その後sleep時のcold規則を確認。
- J08: Layer／Mask、DisabledPairs、direct connected pair除外。独立sensorのEnter／Stay／Exitを確認し、Triggerへのphysical responseを拒否。
- J09: Actor／Trigger／staticstatic／Plane／実Mesh／compound／第二kin／finite支持／33bilateral rowの具体拒否。rank duplicate loop、合法S/8 Sphere鎖の32rest＋Actor1による33closure contact、small lever Hingeのomega／Impulse予算を具体fixtureで到達させ、全Save／Tick／State／pending保持を要求する。初回の第二kin／違法微小半径fixture失敗を保持し、一般World canonicalと初期32resting rowsを別途要求する。

BigInteger RNEによるforward matrix／anchor、cross／長さ、運動エネルギーを使用する。Joint budgetは公開angular velocityを入力に独立point velocityを算出し、hに対する残時間積S/4096、anchor/axisS/1024、limitS/512、omega16／Impulse512／contact32／solver12／batch8の既存条件を維持する。

**現coverage不足**: exactly8 impact batches／12 velocity iterationsの専用拒否fixture、累積JOINT_CCD_POSITION_PATH拒否fixtureは未作成。reportの `coverageGaps` に3件を明示し、full mainでも `coverageComplete=false` とする。`status=passed` は実行したfixtureの成功であり、J09全拒否領域・G5の完成を意味しない。未知の品質拒否を成功へ吸収しない。

## 所有・外部codec

独立World getter、Save bytes、Fork、Resume alias隔離、入力拒否、foreign topology Restore、v16/v18混同を検査する。DYNJNT18固定offsetはmagic0／version8／fingerprint12、settings44/48、state ground56／normal60／displacement84、input flag108、presentXYZ109/117/125／Jump133、nested length134／nested138（absent109/113）、末尾SHA32。

再hashしたmagic／version／fingerprint／flags／length／ground／normal／displacement／pendingY／Jumpを拒否する。Trigger endpointの意味的改変は先に一般RigidDynamicsWorldの完全Save→Load canonical成功を確認し、そのnested保存をouterへ入れた正しいSHA候補からnew profile拒否を確認する。全拒否でownerの完全Saveを前後保存する。

## raw／別PID契約

全main rawは `*.bin`／`*.tsv`。TSVはheaderなし8列、絶対Tick／owned SHA／owned full base64／Physics SHA／Physics full base64／State／PendingInput／全Joint state。binary `JNTTRACE1`＋version1は全owned/Physics bytes、全State、actual impulse／trigger／query、全body pose/V/L、全Joint Definition/State/diagnostics、contact/warm、sleep/island、直接公開queryを含む。PID／Runtime／時計／allocationはJSONだけ。

mainの `pending/` と `mixed/` に `pending.bin`、`states.tsv`、`events.bin`、`final.bin`、`producer.json` を保存する。pendingは初期cold Ball scene＋prescribed push保留。mixedは4Tickの実gravity Joint/contact warmとpending input、Box/sensorを含む。各128Tickをlocal Load replayし全保存／全event／最終保存を一致させる。mixedでは実Joint sleep、sensor Enter／Exitまで確認する。保存しない暖状態を存在した扱いにしない。

`--resume` consumerはrootに同3rawと `consumer.json`。receiptは `{pid,runtime,mode,phase,startTick,endTick,ticks:128,inputSha256,finalSha256,elapsedMilliseconds,producerPid}`。modeはproducer/consumer、phaseはpending/mixed。consumerは同Runtime／distinctPID／完全inputSHAとcanonical／pending／実warm／128Tick範囲を照合し、producerの3raw全bytesと一致させる。親main passed reportと実OS起動PIDの結合、Core/AOT/repeat全raw shape比較、4 consumer distinctPIDは後続execution helperがgateする。

report schema1はstatus／mode／selectedCase／processId／runtime／architecture／ContractId／ExecutionContractId／resumeInputSHA／check array／failure array／rejection array／coverageComplete／coverageGaps／scope。timingはraw IO／厳密Load／コピーを含む全Probe CPU時間でありTPS・frame latency benchmarkではない。Session/ECS／Game/Lab/SDK Console／GPU、一般Joint品質／全旧回帰、ARM64／他Target、G5／CI／正式保存点を認証しない。
