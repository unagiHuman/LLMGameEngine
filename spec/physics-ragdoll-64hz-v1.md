# 混在ラグドールのexact性能改善と明示Converged Solver v1

2026-10-08。[進捗と実測](../plans/physics-ragdoll-64hz-progress.md)。既存の[共有World／ECS v2](physics-shared-ragdoll-v2.md)へ、旧modeのexact結果を維持する性能改善と、明示選択するConverged Joint位置Solverを追加した。後者は旧modeと別の数値結果を許すが、決定性と既存の残差上限を維持する。64Hzの1 Tick予算15.625msに対し、新modeの通常短窓は共有Session中央値約6.4ms、接触が集中する後半窓では約32ms。全Sceneの安定64Hzは未達である。

## 維持する数値契約

代表Sceneは15骨、BallSocket10＋Hinge4、Dynamic Box3個、Plane1。4 substep／Tick、dt1/64秒、速度12反復を保持する。既存の明示Joint位置modeは64反復／substepを保持し、新Converged modeは同じ64上限の範囲で後述の成功証明による早期終了を許す。既存のmaterial、collision exclusion、slop・接触／Joint残差、深い重なり・omega上限、motor／limit、nearest-even、checked overflowを維持する。見た目floatを数値Worldへ戻さない。

Joint Frameは同一Quaternionから求めたexact行列を再利用する。Angular planeのt／u responseを成功後に再利用し、Gaussian solveはflat stackallocを使う。pivot比較・swapと非自明な除算／行消去の順を保持する。非zero pivotのx/xはexact One、normalized pivotに対するfactor−factorはexact Zero、zero factorの行はidentityなので、その計算を省略する。body inverse→world変換の各丸めを、一つの合成tensorへ置き換えない。

通常速度phaseの準備は定義、2Bodyの姿勢、static、Geometry参照に限定する。Frame／point metric／plane metric／axial massを従来の評価地点で遅延確定する。毎rowの現在v／L・Joint state検査、point後のalignment、motor後のlimitは継続する。

通常位置phaseのprojection preflightは、受理済みBall／Hingeの最小行数が32を超えて従来必ずfallbackする場合に使う。位置反復receiptは成功したJoint＋接触の完全入力／出力を最大4件保持し、成功miss時だけarrayを遅延確保する。無変更と短い丸めcycleを同じ順で再生する。PoseFingerprintだけではhitにせず、全StateとGeometry参照・static／kinematic・候補rate／contextを比較する。固定反復枠と最終の接触／Joint残差検査を維持する。

Body validation receiptはThreadStaticのphase所有scopeと、BodyCapacity＋MaximumPlanes以下のID別entryで構成する。初回値は通常検査する。全Body入力が一致し、必要な角速度検査まで成功した場合だけ再利用する。strict→lenientは許可し、lenient→strictは通常検査する。失敗値を記録せず、Disposeで旧scopeを復帰する。通常noActivity／noMesh／noCCD、受理済みBall／Hingeに限定し、scope外の公開操作は従来の検査を行う。

Coreの除算は同じsigned商／剰余を`Int128.DivRem`で同時取得し、同じtie-to-evenを適用する。sqrtはUInt128の整数Newtonでfloor rootを求め、`remainder > root`のnearest判定と正のInt64上限を保持する。整数入力が`[Scale²−Scale+1, Scale²+Scale]`に入る場合、nearest rootがexactにScaleなので即返す。このintervalの外では同じNewton処理を使う。浮動小数点の近似sqrtを使わない。

Capsuleの接触midpointは二つのlongの和をInt128で求め、従来と同じsigned nearest-evenで平均する。有理parameterはGCD前にendpoint／clampを選択し、内部fractionの約分・feature tieと最終丸めを保持する。幾何用exact dotはInt128のprefixが入る場合だけ使い、overflow時には元のunbounded BigIntegerへ戻す。このfallbackを、checked prefix overflowを拒否する通常PhysicsVector3.Dotの契約と混同しない。

Planeはunit normal／offsetの計算が成功したexact immutable入力だけを単entryで再利用し、呼出時のPlane／Body検査を保持する。BoundsはGeometryの同一Quaternionに対する成功行列を再利用し、その行列をprimitive Boundsにも渡す。いずれも丸め位置・contactの点／normal／feature IDを変えない。

## 明示Converged Joint位置Solver

```csharp
// 旧 Create()／Game()／Game(mixed: true) は従来のmodeを選ぶ。
RagdollEcsSession session = RagdollMixedScene.Create(converged: true);
var game = new RagdollGame(mixed: true, converged: true);
bool enabled = game.Converged;
// 一般WorldではTick0にのみ明示選択できる。
RigidDynamicsWorld world = session.Physics;
RigidDynamicsWorld configured = world.WithConvergedJointPosition64();
```

`WithConvergedJointPosition64()`は`ConvergedJointPosition64Enabled`と既存の`DiscreteJointPosition64Enabled`をtrueにする。`WithDiscreteJointPosition64()`は旧64反復modeを選び、Convergedをfalseに戻す。どちらもTick0でのみ選択できる。新modeはBallSocket／Hingeを持つSphere／Box／Capsuleのdiscrete構成に限定する。CCD、kinematic、Sleep、Mesh、Stabilization V19、高度Jointの混在は具体的なprofile診断で拒否する。Controllerに既存の64位置modeを渡せない制約も継承する。

新modeの位置phaseはprojection blockを使わず、Joint IDの正順による逐次PGSでJoint全rowを解き、その後に接触の完全反復を行う。既存のexact iteration receiptは同じ完全入力に対する成功反復だけを再生する。既存の速度solver、4 substep、geometry、materialと各上限は変更しない。一般Joint DAGの並列化は追加していない。

完全反復の後で、現在のBodyからJointをID正順に評価する。anchor／axisのScale/1024、limit violationのScale/512を超える最初のJointで停止判定をfalseとし、次の位置反復へ進む。全Jointが合格した場合だけfreshな全接触を求め、すべてが`RigidContactWorld.MaximumResidualRaw`以内の場合にそのphaseを終了する。成功判定では全Jointと前の接触arrayになかった新接触も必ず照合する。64反復に達した場合も従来の最終残差検査を行い、不合格は受理前に失敗する。少ない固定反復数や緩い許容値への置換ではない。

新modeは`PHYJP642`と`ConvergedJointPosition64ContractId`を保存Worldへ記録する。旧`PHYJP641`とdefault Worldのbytesを維持する。`RAGECS01`／`RAGSHR01`／`RAGGAME2`／`PHYLABR2`の外側schemaは据え置き、nested Worldからmodeを判別する。新modeの旧mode hashへの一致は要求しない。同じ新modeの入力から逐次／Jobs、Save／Load／再開でcanonical stateとevent順の一致を確認する。

Game Profileは`physics-ragdoll-mixed-converged-v1`。Fork／Resetは選択したmodeを維持し、instance Load／Lab Loadはmode不一致を拒否する。caller-owned worker poolは保存authorityに含めず、Fork／instance Loadへ引き継ぐ。static FromSaveは保存modeを復元して逐次を既定とする。Game Inspectの`Mixed.convergedJointPosition64`とLab Inspect JSONの`convergedJointPosition64`から選択を取得できる。

制作入口はSample runnerの`--development-runner --game-profile ragdoll-mixed-converged`と、Labの`--ragdoll-mixed-converged-only`／`--show-ragdoll-mixed-converged`。Consoleは同runner profileを明示して接続する。Labのloadは同じshow modeを指定する。新modeの可視GPU／Console操作は、このCPU性能工程では実行していない。

## 所有・保存・失敗保持

`RagdollEcsSession`は完全な候補pairの検査とencodeが成功した時だけ、物理／ECS／私有canonical bytesを一括受理する。`Save()`は独立したbytesを返す。`Fork()`は変更しない私有bytesを共有できるが、権威ある数値／ECS状態と公開配列は独立させる。外部`Load`／`Restore`のhash、schema、root、Pose、clock、pendingとcanonical bytes検査は維持する。

receipt、worker、host clock、timing、診断counterは保存authorityへ含めない。既存の`RAGECS01`／`RAGSHR01`／`RAGGAME2`と旧独立ragdoll形式のcodec／上限を変更しない。受理前のECS失敗でも、元pair・RNG・allocator・FIFO・表示modeを保持する。

## 明示診断

```csharp
RigidDynamicsWorld world = session.Physics; // 独立した数値World
world.EnableStepTiming();
var result = world.Step();
RigidStepTiming timing = world.LastStepTiming;
long successfulPositionReplays = world.PositionIterationReuses;
```

`EnableStepTiming`は既定無効で、成功StepのCPU観測を`LastStepTiming`へ記録する。preparation／velocity／drift／position／validationとtotal、位置内のjoint／geometry／correctionを持つ。CapsuleBox／CapsuleCapsule／CapsuleSphere／Plane／ShapeBoundsはraw Step全体の当該関数aggregateなので、所属phaseと重なり、位置内訳へ追加加算しない。ShapeBoundsはroot Boundsの時間で、すべてのleaf準備を表す値ではない。ThreadStatic narrow scopeは当該threadを観測し、一般の全worker CPU時間を意味しない。

`PositionIterationReuses`は成功したexact位置反復の再生回数で、保存されない派生counter。新規World／Load／Forkの観測値を跨いで長期累計と扱わない。exact入力に対する成功receiptのhitは、同じ結果の再生を選ぶ条件として使う。実時間やhit率を使って数値仕様、反復上限、許容値を変えない。

`LastConvergedPositionIterationCount`は新modeの直近成功Tickにおける4phaseの位置反復合計で4〜256。保存対象外で、失敗Stepでは直前の成功観測値を保持し、Load直後は0になる。値の大小でSimulationを変更しない。

`ENGINE_PHYSICS_LEGACY_JOINT_PREPARATION=1`はprocess開始時に固定し、比較用の旧Joint準備／旧sqrtなど利用可能な旧経路を選ぶ。同じProductで比較する診断用で、Simulation profile／保存版を切り替えるものではない。Core DivRemと受理済みSession bytesは常に現在の処理を使うので、後期の同Product Legacy時間を純`be02071` binaryの時間として扱わない。初回`legacy-v1`には完全旧Physics処理の比較を残している。

## 必要なCPU確認

2026-10-08の後続[整数kernel・接触割当の削減](../plans/physics-ragdoll-small-kernels-progress.md)は既存modeのexact改善。小さい分子／radicandにUInt64整数経路、root Capsuleの遅延成功matrix、0〜2接触の安定Sort、通常位置phaseのGeometry参照identity＋完全Quaternionによるbounded struct receiptを使う。Body検査とは独立し、失敗・容量超・Legacy／scope外の従来経路、RNE／overflow、PGS順・残差・保存schemaを維持する。位置Localはchecked共役と点差分の順を保ち、共役matrixとexact一致する転置を使う。固定JIT集中窓の共有ECS中央値は約25ms、通常96Tick最大は逐次36.06／4worker35.18msで安定64Hzは未達。

2026-10-08の後続[接触集中の準備削減](../plans/physics-ragdoll-contact-cost-progress.md)では、現在のBroadphaseで成功したGeometry付きsingle primitive pairだけ、同一のleaf bounds再計算を省く。公開Between／両Body検査・Skin・固定順・接触上限を維持し、Compound／Hull／nullは従来経路。Joint Frameは同一Quaternionの成功matrix memoを再利用する。新しい保存版や誤差仕様ではない。専用公開Narrow phase oracleと、元のTick112／旧Tick64 suffix、128Tick完全hashで照合する。

```powershell
pwsh -File eng/verify-ragdoll-64hz.ps1 `
  -Midpoint C:/absolute/accepted/midpoint.ragecs `
  -BaselineReport C:/absolute/accepted/report.json

# worker比較が必要な場合だけ追加する。
pwsh -File eng/verify-ragdoll-64hz.ps1 `
  -Midpoint C:/absolute/accepted/midpoint.ragecs `
  -BaselineReport C:/absolute/accepted/report.json -Workers 4
```

入力は受理済みPhysics／ECS checkpointと、そのTickから続く10 Tickのcanonical pair／event hashを含むpassed baseline report。通常の代表入力はTick64で、65〜66の2warm＋67〜74の8timedを使う。同modeの既存hash suffixがあればTick112から113〜114をwarm、115〜122をtimedとする接触集中窓にも使える。helperは入力を改変せず、SourceのSample Releaseと必要な依存だけを私有build／objへ構築し、raw World／Session／Gameを同じ受理済みcheckpointから実行する。既定は逐次、`-Workers 4`だけ同条件の4worker経路も追加する。Game時計／Score等はsynthetic fixtureであり、数値pairを毎Tick照合する。Game event出力は比較範囲外。

同Productの旧準備／現在準備を別processで比較し、独立の`DenseNumericChecks`を実行する。短窓比較はtiered compilationを0に固定する。`-FullMixed`だけ全混在CPU suiteを追加し、その前にcallerのtiered環境値へ戻す。本工程開始時の旧modeは446確認。`-FullMixed -Converged`は全混在suiteを新modeで実行する選択で、短窓比較の入力を旧modeから新modeへ変換するflagではない。GPU、可視Lab、Console、CIは呼び出さない。CPU時間とall-thread割当の計測区間はStep、raw routeだけphase timing有効。Save／event encode／hash／disk／GPUは区間外である。

出力はcheckoutの`artifacts/`配下に新規作成する。build／obj／CLIとlockfileは一意の作業directoryへ置き、終了時に解決済み範囲とreparseを検査して削除する。残すものはprobe report、失敗時のaccepted checkpoint、入力／Product hash、小さいcleanup JSON。共有NuGet依存cacheはこのhelperの削除対象に含めない。

この確認は代表Sceneのraw結果・失敗保持・費用比較に限定する。helper本体は構文確認済みで、最終計測は個別に実行したprobeの記録に基づく。新mode581確認と旧mode446確認、Scene各窓の費用は[進捗](../plans/physics-ragdoll-64hz-progress.md)へ記録した。Jointと接触が連成する集中窓の高速化、新mode可視Lab／Consoleの短い試遊、長期64Hz、描画／IPC込み試遊、NativeAOT／ARM64／他Target、任意rig／複数ragdollは残作業である。
