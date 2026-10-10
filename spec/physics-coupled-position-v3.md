# Tree Jointと接触の位置連成 v3

2026-10-08。明示Coupled modeの公開契約。今回の確認対象はWindows CoreCLRのCPU経路で、受入条件・測定・残務は[専用進捗](../plans/physics-coupled-position-progress.md)を参照する。既存の[共有World／ECS](physics-shared-ragdoll-v2.md)と[Converged mode](physics-ragdoll-64hz-v1.md)を基礎とする。描画込みの長期64Hz、Native／他Targetの受入は別に扱う。

## 選択と適用範囲

```csharp
// 有効なdiscrete primitive BallSocket／Hinge WorldのTick0で選ぶ。
RigidDynamicsWorld configured = worldAtTickZero.WithCoupledJointPosition64();
RagdollEcsSession session = RagdollMixedScene.Create(converged: true, coupled: true);
var game = new RagdollGame(mixed: true, converged: true, coupled: true);
bool coupled = configured.CoupledJointPosition64Enabled;
```

Coupledは`DiscreteJointPosition64Enabled`／`ConvergedJointPosition64Enabled`もtrueにする。識別には`CoupledJointPosition64Enabled`／`game.Coupled`／Game Profileの`physics-ragdoll-mixed-coupled-v1`を使う。旧`WithDiscreteJointPosition64()`／`WithConvergedJointPosition64()`はCoupledをfalseにする。選択はTick0のみで、既存呼出しの既定modeを変更しない。

Jointを一つ以上持つ、ownedな単体Sphere／Box／Capsuleのdiscrete Worldが対象。Plane、Jointへ接続しない通常Body、骨への部分mapを同じWorldへ置ける。各Joint接続成分はcycleのないtreeに限定し、全Worldのworst row合計を64以下に制限する。BallSocketは3、Hingeは5、`LimitEnabled`ならさらに1と数える。現在inactiveなlimitも予約する。component別に64を許可する上限ではない。

cycleは`JOINT_POSITION64_COUPLED_TREE_REQUIRED`、row超過は`JOINT_POSITION64_COUPLED_ROW_CAPACITY`で拒否する。CCD、kinematic、Sleep、静的Mesh、Compound／Hull、高度Joint、Stabilization V19／JointTypesの混在は既存`JOINT_POSITION64_PROFILE_UNSUPPORTED`で拒否する。非対応Worldのmodeを暗黙に変換しない。

## 位置計算の契約

4 substep／64Hz Tick、速度12反復、位置最大64反復／substep、既存Body／接触／Jointの残差上限を保持する。Joint IDと各rowの構築順をcanonicalとする。Joint metricはbody incidenceからsymbolic fillを構築し、minimum-degree、同degreeはcanonical row indexで選択する。Q32.32のraw LDLを使い、pivotは64rawより大きいことを要求する。dense inverseや浮動小数点での数値判定へ置換しない。

解の各row残差と投影後のJoint nullspaceは、`1024 + Sum(Abs(rhsRaw)) * 4096 / Fix64.Scale`以内で認証する。これは内部線形計算の許容値で、最終的な物理残差の上限を緩める値ではない。disjoint Bodyのexact zero以外を近似的に省略しない。

Joint／接触metricのrow積はexact zeroだけを省くCSRを使い、非zero列のcanonical順とchecked Int128の積和順、最後一回のnearest-even丸めを保持する。symbolic fillとminimum-degreeの順序は、全rowのBody index `(A, B)` 列が完全一致するときだけ再利用する。memoは同じStep内の最大16件で、数値metric／factor／poseやWorld ownerを保持しない。数値factorは現在poseから計算する。

2026-10-08の[一時割当削減](../plans/physics-tick-memory-progress.md)では、同じStepに専有workspaceを置き、前後metricの2slot、RHS・factor・CSR・接触batch・復元用配列を再利用する。各使用前のclear／全上書きとgeneration／lease検査、現在poseからの数値再構築を必須とする。projection dimensionは合計16、内部batch dimensionは8、外側witnessは16まで保持し、満杯は従来割当へ戻る。別World／同時worker／外部callbackへscratchを共有せず、snapshotと物理的許容値は変えない。

各位置反復は回数を加算した後、現在poseの全Jointとfreshな全接触を認証する。既に最終残差内ならposeを補正せず、そのsubstepを終える。最初のJoint metricを作成でき、Jointだけが認証済みならposeを変更せずそのfactorを接触へ再利用する。この枝だけは、同じ反復の冒頭で採った全接触も再利用できる。Jointが残差外ならJointを補正し、変更後のposeからmetricと接触を再構築する。fallbackでposeを変更した場合も冒頭の接触を再利用しない。

現在の全接触を、変更していない一つのposeでJoint nullspaceへ投影し、global batchで解く。batchは全World合計64接触以下で、補正開始の閾値以下の接触も数える。この上限はJointのworst row上限とは別である。補正対象のrhsは既存pose cap以下のdepth、閾値以下のrhsは0にする。全接触が閾値以下なら接触poseを変更しない。

metricは各rowへ作用するdirected raw responseを使う。multiplierはcoldな0から始め、canonical接触順に非負PGSを最大64 sweep行う。内部接触認証の固定許容値は`RigidContactWorld.SlopRaw / 2`（`Scale/8192`）とする。正のmultiplierのrowは等式残差、0のrowは非貫通の不等式を照合する。認証済みbatchの全Body motionを一度だけposeへ適用し、各接触間でposeを更新しない。投影のJoint nullspace認証には上記の比例許容値を引き続き使い、外側のfreshな全状態認証を必須にする。

全Bodyのlinear／angular motionの長さから共通pose capを適用する。上限は`Scale/4`、縮小時の分子は`Scale/4 - 1raw`で、成分ごとの独立clipをしない。Quaternion更新は既存の正規化・canonical化を使う。

## fallback・受理・保存

rank／pivot／Hinge軸のmetric生成不成立はpose変更前にPGSへ戻る。Joint補正後のmetric生成不成立、接触batchの64件超過、補正対象rowのeffective responseが64raw以下、64 sweep内の残差認証不成立などの`DYNAMICS_POSITION_LINEAR_RESIDUAL`では、その位置反復の入力poseを全Bodyへ復元し、Joint ID正順のPGSと通常接触補正をやり直す。途中までの連成poseを残して続行しない。その他の未処理Step例外は元Worldを保持する。

完全反復の後、現在poseでJoint anchor／axisは`Scale/1024`、limit violationは`Scale/512`以内か確認する。全Joint合格時だけ現在の全geometryから接触を採り直し、`RigidContactWorld.MaximumResidualRaw`を確認する。64反復の上限後も同じ最終検査を必須にし、不合格は候補受理前に失敗する。処理時間や反復回数で許容値を変えない。

保存Worldは`PHYJP643`と`CoupledJointPosition64ContractId`のSHA-256 fingerprintを使う。641／642とは独立した軌道で、旧modeのhashへの一致を要求しない。同じ643入力の逐次／Jobs／保存再開はcanonical Stateとevent順の一致を要求する。unknown fingerprintとJoint64 envelopeのネストは拒否する。旧641／642の保存bytes、外側`RAGSHR01`／`RAGECS01`／`RAGGAME2`／`PHYLABR2`と容量を維持する。

World／Bridge／Game／LabのFork・Resetはmodeを保持し、instance Restore／Loadはmode不一致を拒否する。static Load／FromSaveはnested Worldからmodeを復元する。Gameのcaller-owned JobsはFork／instance Loadへ引き継ぎ、static FromSaveでは逐次を既定とする。物理後のECS失敗やGame候補失敗でも元pair／pendingを保持する。

`LastConvergedPositionIterationCount`は直近成功Tickの位置反復合計で、poseを補正しなかった認証だけの反復も数える。Coupledでは各substepが1～64、4 substepのTick合計が4～256となり、実際のpose変更回数とは異なる。`LastCoupledPositionFallbackCount`は実行したPGS fallbackの回数。両者は保存authorityに含めず、失敗時は直前の成功値、Load直後は0。worker、receipt、host時計、CPU timingも非保存の診断／実行資源である。

## 制作入口

ビルド済みSample／Labを、それぞれの引数で起動する。`--output`は新規directoryを指定する。

```text
Samples.PhysicsController --development-runner --game-profile ragdoll-mixed-coupled --cpu --output <new>
Engine.Physics.Lab --ragdoll-mixed-coupled-only --output <new>
Engine.Physics.Lab --show-ragdoll-mixed-coupled --shaders <directory> --output <new>
pwsh -File eng/physics-console.ps1 --profile ragdoll-mixed-coupled --runtime CoreCLR --log-level play --output <new>
```

Lab showは同modeの`--ragdoll-load <PHYLABR2>`を受ける。Console wrapperは`--save <DEVHOST1>`からprofileを継承できる。Game Inspectの`Mixed.coupledJointPosition64=true`とLab Inspect JSONの`coupledJointPosition64`で選択を確認する。Console Playの固定時間更新と手動Stepは既存経路を使う。CPU確認、可視GPU操作、長期の描画込み64Hz、Native／他Targetの受入はそれぞれ[専用進捗](../plans/physics-coupled-position-progress.md)に記録する。
