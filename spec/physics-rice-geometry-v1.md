# 球形米の位置依存幾何共有

2026-10-11。明示 `SphereAdaptive`／Sphere／W09の派生scratchだけを対象にする。保存形式・解法・反復・0.25mm／repair32は維持する。[進捗](../plans/physics-rice-geometry-progress.md)、[前工程](physics-rice-simd-v1.md)。

## 粒間gap

既存 `persistentGaps[index]` を、同じ位置世代・A／B・exact normalのときだけ再利用する。`GrainSphereNormalRow` 末尾の `GapEpoch` は既存paddingを使い、Linux x64の実測は88byte。新しい全slot gap配列は作らない。normal／pair-kind変更による既存row resetと、endpoint ID変更はstampを無効化する。

whole trialの開始とCOM積分後・Relax前に世代を進める。同位置の幅縮小・velocity／warm rollbackでは維持するが、復帰normalの変化は通常row準備で失効する。世代がint最大値なら全stampをclearして1へ戻す。終端repair後は次のtrial開始までgap helperを呼ばない。将来その区間へ呼出を追加する場合は位置変更時の失効が必要。

missでは元の左結合checked endpoint／arm式とDotのQ16丸めを、元の呼出位置で実行する。全演算が成功してから値とstampを格納する。速度・dt・warm ratio／target／response／摩擦／solveは毎回従来どおり更新する。旧CCDは元のgap計算を使う。

## 鍋のdiscovery幾何

既存のbody別point／localY／radial lengthを、exact pointと物理poseのPosition／CosRaw／SinRawが一致するときだけ共有する。LinearVelocity／AngularVelocityは幾何の鍵に含めず、壁速度と幅依存の未来接触・床条件は毎回元の位置で再計算する。

normalは旧eligible branchでのみ `Normalize(pose.Rotate(radial))` を計算する。初回はineligibleだったsampleが後でeligibleとなる場合、成功済み同入力のinverse rotationからradialを復元し、lengthは共有する。geometry miss成功後はそのbodyのnormalを無効化する。AdaptiveだけにCount個のnormalとboolを構築時確保し、1,000粒なら要素データ約25KBを追加する。

whole trialでは既存 `BeginSphereTickPreparation` がsamplesValidを失効する。completed discoveryの最後にsamplePoseを現moving poseへ更新し、続くrow準備の旧 `BowlGeometryReuses` とwarm対応を維持する。例外後のpartial scratchはauthorityとしない。

## 派生work・計測

`LastAdaptiveGeometryWork` はGapEvaluations／GapReuses／NormalRowBytes／BowlEvaluations／BowlReuses／BowlNormalEvaluations／BowlNormalReusesをaccepted時だけ公開する。whole Tick retryのresetWork=falseでは試行分を累積する。Saveへ入れず、拒否時は前の公開値を保持する。各製品自身のReplay／Load suffixで全fieldを照合する。

`RiceGrainTimings` の既存7引数constructorを維持し、CoverageBuild／CoverageUpdate／CurrentDiscovery／FutureDiscovery／MotionGuard／FinalRepair／CoverageTreeBuild／CoverageTreeRefit／CoverageTreeQuery／PredictionIntegration／AdvanceIntegrationをinit propertyとして追加する。trialごとにresetし、外側の残差retryを累積してaccepted時だけ公開する。

Current＋FutureはContactDiscoveryの内訳。CoverageBuildは初期gridとPrepareCoverage、CoverageUpdateはpost-ImpulseのCheck、MotionGuardは直後のfits判定と被覆失敗時のcoverage reset処理を含み、幅選択時のguardは含まない。被覆失敗時はfits自体を短絡する。treeはCoverage内のさらに内訳。Prediction＋AdvanceはIntegrationの内訳。FinalRepairはPreparation／Position／Geometryをまたぐ包括値なので、親phaseやTotalへ加算しない。

独立比較Probeの `--trace-markers false` が通常測定の既定。trueでは専用EventSourceにproduct／phase／relativeTick／sequenceのStepStart／Stopを時計外で出す。実行サンプリング・runtime eventとの対応専用で、trace有無の時間を混ぜない。重なるJIT／GC eventだけを時間増加の原因証明としない。
