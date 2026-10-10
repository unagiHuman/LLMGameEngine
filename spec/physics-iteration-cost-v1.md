# 速度検証・Tick配列・位置収束の順次試行

2026-10-09。ユーザー依頼により[工程14](physics-ecs-residuals-v1.md)の次を順番に試す。初期baselineは3e6ba74。各段階のsource／productを凍結し、前段採用後のcommitを次段baselineにする。未測定の効果を改善済みとしない。結果・採用判断・整理は[進捗](../plans/physics-large-world-progress.md)へ記録する。

## 1：速度列の不変検証

通常contact-onlyのGeometry Box／Dynamicで、phase内に不変な定義・位置・Quaternion・Geometry・特殊flagsの成功検証を再利用する。最初は元の`RigidContactSolver.Validate`を完全に実行し、成功した同workerの列だけへ証明を置く。mutableな速度→角運動量の範囲検査は各Impulseで元順のまま行う。角速度検査を要求した呼出しは常に元のvalidatorを使う。

初回Core比較ではserialが改善した一方、Jobs4は悪化した。この原本を保持し、採用候補v2はcoordinatorのserial／Jobs1だけへ限定する。Jobs2以上と私有Islandでは旧validatorを使い、新証明配列も割当しない。v2は完全保存・eventの短い全経路確認とserialだけの費用比較を行う。

`RigidVelocityColumns.Begin`で全証明・counterを破棄し、ThreadId変更は完全検証に戻す。PoseとflagsはAdd後不変、列へのWriteはV／Lだけ。同waveで同Dynamic Bodyを更新しない既存契約を利用し、ownerのThreadStatic証明をworkerへ転送しない。raw／Joint／Static／kinematic／特殊Controllerは従来の経路を維持する。Body組立ては構造体コピーであり、この省略をGC割当削減と呼ばない。

`VelocityPoseValidationReuses`は最後の成功Jobsの派生診断だけ。列別に数え、join後にownerで集計する。保存／入力へ含めず、失敗Tickは前成功の診断を保持する。

## 2：同Tickの配列容量

既存velocity workspaceへ、normal／tangent／target、endpoint／writableと反復比較memoの未再利用配列を追加する案を試す。既存metrics／Columns／BodyMath／位置witness容量の再実装はしない。exact-lengthを保ち、初期化・全上書きと既存Length／比較／checked順を維持する。

所有は一つのStepとprivate phase／Islandに限定する。4substep間は全Jobs join後だけ容量を再使用し、証明はphaseで消す。次Tick／World／Fork／Load／保存へ持ち越さない。count別の保持は最大16寸法、超過は局所割当とする。寸法が毎phase変わる場合は利益が無い可能性があるため、movingも比較する。

## 3：限定Box位置収束modeの事前条件

旧defaultとJoint専用`WithConvergedJointPosition64`は維持し、独立した明示modeを試す。最初はGeometry Box＋Plane、Joint／CCD／Sleep／Mesh／kinematic／特殊Controller等なしに限定する。4substep、velocity12反復、position上限16を維持する。

完全位置反復と全Jobs join後だけ、現在poseからfreshな全接触を取り直し、全点の残差が固定`3*Scale/8192`（約0.366mm）以下なら終了する。途中groupや旧接触だけを使わず、新接触も含める。未収束なら16まで続け、旧最終残差`Scale/2048`（約0.488mm）の検査を維持する。保存・再開はmodeを識別し、Fork／Restore／明示編集／Session固定契約へ照合する。旧modeとの完全bit一致と新mode内の決定性は区別する。

試行入口はTick0専用`WithConvergedBoxPosition16()`、公開flagと固定StopResidualRaw、成功Tickの実反復数（4phase合計）とする。旧Joint64契約は変更しない。outer `PHYBPC01`／Version1は完全旧snapshotを内包し、contract／長さ／SHAを検査する80byte追加契約。相互nested modeは拒否し、旧保存予算を緩和せず、このenvelopeだけ80byteを加える。Fork／Restore／topology候補でflagを保持・照合し、Sessionではauthoring topology分岐より前にmodeを比較する。対応していない保存長shortcutはeagerへ戻す。

このmodeの初回試行前に、次の短い受入を固定する。結果が上限を超えた場合に、成功するまで閾値を緩めない。

- 各Tickのfresh全接触と支持床の沈みは旧MaximumResidual以下。
- 32Tick（0.5秒）の各Dynamic Bodyで、旧16反復に対するCOM位置差の最大は`Scale/512`（約1.953mm）、Quaternionの符号を除いた回転差は0.5度以下。World平均で差を相殺しない。
- Dynamicの運動エネルギーは旧値＋`max(旧値の1%, Dynamic Body数×10µJ)`以下。位置補正によるpotential変化は別に記録する。
- workers1／2／4、CoreCLR／NativeAOT、新mode内の保存／event、途中Load／Fork suffixを一致させる。限定profile違反は元状態保持で拒否する。

## 必要な確認と費用比較

新helper `eng/verify-physics-iteration-cost.ps1`／新WorldProbe caseを使い、旧／新の同じ診断sourceと最小Core／Physics closureを凍結する。1／2はGeometry／回転Box／共有Static／Plane、raw／Joint fallback、worker／途中Load／Fork、後段bound失敗保持／retryに絞る。完全保存・event一致を要求する。

CoreCLRのdense serial／dense Jobs4／moving Jobs4を通常JIT・自然GC、warm32／測定32の短い一組で比較する。測定loopへgetter／reflection／Save／JSONを入れず、完全replayと採用counterは窓外で確認する。有望な段階だけ同freezeのNativeAOTを確認する。旧143／Legacy全suite／Numeric／Session／GPU／Console／全SDKは反復しない。各stageの悪化・拒否と原台帳を保持し、終了後は今回の私有source／build／CLI／productを整理する。

graph coloringは後続候補で、今回の三段階へ暗黙に追加しない。長期host／描画60FPS・一般Joint／Controller／CCD・全稼働数千Bodyの認証とは区別する。

3の診断は旧defaultの共通authorityと新modeのauthorityを分け、APIの無いbaselineを新mode成功扱いにしない。Coreの固定品質boundに違反した場合、原本を保持してNative／Costへ進まない。候補が触るSessionもcompileするため、3だけCore／Physics／Contracts／Simulation／Sessionの5engine closureとし、mode保存・Restoreの1Session fixtureを短く確認する。Session全suite／Numericを繰り返さず、性能窓にSessionを混ぜない。

## 明示Box modeの試用

制作済みのTick0 Worldが限定profileを満たす場合、返された独立Worldを使用する。

```csharp
var trial = authoredWorldAtTick0.WithConvergedBoxPosition16();
trial.StepJobs(scheduler);
int completedIterations = trial.LastConvergedBoxPositionIterationCount;
var resumed = RigidDynamicsWorld.Load(trial.Save());
```

modeは保存から復元される。`completedIterations`は最後の成功Tickの4phase合計だけで、Load直後は0。通常Stepにも使え、既存defaultを自動変更しない。対応外のshape／Joint／CCD／Sleep／Mesh／kinematic／Controllerや併用solver modeは `BOX_POSITION16_PROFILE_UNSUPPORTED`、Tick0以外の選択は `BOX_POSITION16_INITIAL_TICK` を返す。topology編集も限定profileを再検査する。非共有Ragdoll Bridgeはこのmodeを拒否する。Game／Lab／SDKへの自動選択は追加していない。

初回3fixtureは浅い接触だけだったため、実補正で新接触が生じる3Boxのstandalone境界caseを追加する。既存凍結Core DLL2本と同probe SourceをCore／AOTで使い、初回4反復超・fresh新BCpairを成立条件にする。固定品質boundとworkers1／2／4・midLoad／Fork一致を確認し、既存820確認と性能窓は繰り返さない。停止残差の条件は、一般Sceneの軌道／energy誤差を常に保証する定理とは区別する。

2026-10-09の採用判断：1はserial／Jobs1限定、2は割当削減として採用。3は固定品質と両runtimeの決定性を確認し、CoreCLRで試すための明示選択として残す。NativeAOTの密集短窓は悪化したため、runtime共通の時間改善やdefaultへの採用を主張しない。失敗原本と悪化を含む実測は進捗資料へ記録する。
