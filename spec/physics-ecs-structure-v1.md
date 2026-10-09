# 計算用SoA・Narrowphaseバッチ・拘束の依存フェーズ

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の追加工程13。旧productionはf4369c5。実測と確認結果は[進捗](../plans/physics-large-world-progress.md)へ記録する。

## 計算とECSの境界

一般ECSの32slotページ／Component参照を維持し、通常velocity Solverに私有の数値列を追加する。接触またはJointに参加するBodyだけをIDから一度解決し、位置xyz・質量・速度xyz・角運動量xyzを連続long配列へ配置する。定義、Geometry、Quaternionなどの不変poseは別に保持する。速度反復の演算はこの配列を直接読み書きし、反復後にcandidateへ戻す。全Worldのposeや保存を毎row複製しない。

ここでいう対象集合は拘束に参加するDynamic Bodyであり、全稼働Bodyの定義ではない。自由移動・force・Sleep／wakeは従来のcandidate処理を続ける。全Body検証、最終残差、drift、保存容量、ECS pose照合とatomic publicationを省かない。`MutableRigidSession.StepJobs`は従来どおりWorldを進めてからECS候補へposeを反映する。一般ECSのarchetype／数値チャンクへの全面改造や、ECSとWorldの同一buffer所有はこの変更に含めない。

列の容量は一つのStepのworkspaceが所有し、4substep間だけ再利用する。candidateと代理endpoint数／rowの2endpoint数から上限を一度予約し、小さい独立Islandへ一律32slotを確保しない。phase開始時にBody参照と成功計算の証明を全破棄する。独立Islandには別workspaceを与える。次Tick／Fork／Load／保存へ持ち越さない。逆慣性は元のRᵀ→I→Rの3回の固定小数点丸めを維持し、world tensorへの再結合は行わない。成功したpose計算、同momentumのOmega、同vectorの応答だけをphase内で再利用する。

通常のraw／Geometry接触とBall／Hinge速度拘束が対象。Controller統合policy、Advanced Joint profile、CCD guard／Continuous、Legacy比較指定は旧経路へ戻す。Joint本体の計算は既存Solverを使う。warm startと永続接触cacheは保持する。

## Body同士のNarrowphase

`RigidDynamicsWorld.StepJobs`と`StepJobsWithVelocityWaves`の両Jobs入口がcoordinatorにbatch scopeを置く。既存BVH・候補上限・filter callback・pair検証はownerで実行する。32pair以上かつ2worker以上の場合に最大256pairのwindowへBody値とimmutable Geometryを詰め、連続rangeを既存JobSchedulerへ渡す。小windowと任意実装のexcluded setは従来順を維持する。

workerはBody pairのraw／Geometry判定だけを行う。各ordinalへ接触配列または例外を出力する。すべてdrain後、ownerが元のpair順で例外→接触追加→行数上限を処理する。先行pairの容量超過が後続pairの数値異常より先に返る。Plane、Mesh、provider、filter callback、最終canonical sortはownerに残す。coordinatorのvalidation receiptやtiming scopeをworkerへ転送しない。

## 同一Island内の速度拘束

canonical順のcontact行、その後のJoint行について、同じDynamic Bodyを更新した直前の行より一つ後の依存フェーズへ置く。Static／代理endpointはread-onlyとし、競合の対象に含めない。フェーズ内には同じDynamic Bodyを書き換える行が存在しない。worker数に関係なくBodyごとの演算順を維持するため、旧Solverとのbit完全一致を目標とする。異なる数値順へ並べ替えるgreedy coloringは追加しない。

64行以上で、幅のあるフェーズを3行目安の連続rangeへ分割する。通常`StepJobs`は幅16以上を選び、明示試行の`StepJobsWithVelocityWaves`は幅6以上を選ぶ。joinを含むgraphが既存1024node上限内の場合だけjob化する。barrier完了後だけ次フェーズへ進む。連続する細い依存フェーズは一つのserial graph nodeへまとめ、各フェーズの失敗cutoffは維持する。graph宣言は同phaseの反復で再使用する。幅のないchain、上限超過、serial呼出し、独立Island worker内はcanonical serial実行とする。workerからschedulerを再入しない。

密集64Boxの初回候補では1096行／216フェーズでも最大幅7だった。幅6の試行は実際に並列実行されたが、CoreCLR短窓の密集Jobs4は57.195→73.486ms、割当10.604→12.356MB/Tickへ悪化した。この測定を保持し、通常経路ではこの狭いSceneを列の直列計算へ戻した。明示試行は同じ数値順で別のSceneの並列効果を比較するために残す。通常Sessionの呼出を暗黙に試行へ昇格しない。

```csharp
using var jobs = new Engine.Core.Jobs.JobScheduler(4);
world.StepJobs(jobs);                  // 通常：幅と容量による選択
world.StepJobsWithVelocityWaves(jobs); // 明示試行：狭い依存フェーズも測る
```

既存`StepJobs`の3引数APIを維持する。選択は一回の呼出の派生設定で、World／Fork／Load／保存へ追加のmodeを持たせない。両入口が同じ入力検査、drain、候補確定、statisticsを使う。

rowは法線・摩擦／Jointをlocal値で最後まで計算し、成功後だけBody列とImpulse／JointStateを確定する。ordinal別に例外を保持し、barrierで最小失敗ordinalをcutoffにする。後のcanonical行が先のフェーズで失敗しても、cutoff未満の後続フェーズを続け、旧順で最初の例外を返す。失敗時も全jobをdrainしてからWorld／Session候補を破棄する。反復のunchanged判定前には必ずcandidateへflushし、古い速度を比較しない。

position Solver、Coupled Joint位置projection、接触準備の旧job経路と独立Island並列化は維持する。今回の同一Islandフェーズはvelocityに限定し、position連成の一般並列化とは区別する。

## 観測と確認

成功した`StepJobs`の`LastSolverJobStatistics`へ、`VelocityColumnBodies`、`VelocityWaves`、`VelocityWaveJobRanges`、`NarrowphaseBodyPairs`、`NarrowphaseJobRanges`を追加する。保存・hash・simulation入力に含めない。前二つのwave観測は実際にjob化したphaseの構造数で、反復回数を掛けたdispatch総数ではない。失敗Stepは前回成功statisticsを維持する。

helperは`eng/verify-physics-ecs-structure.ps1`。最小World closureで同じ公開probeを旧／新CoreCLRとNativeAOTへcompileし、完全Save／event、worker1/2/4、midLoad、形状・摩擦、混在contact／Joint、Static共有、失敗保持を照合する。明示入口は固定public method signatureで発見し、workers1/2/4の完全Save／eventとmidLoad一致、実採用を確認する。純粋な依存フェーズhelperは同sourceのlinked testで、後ordinalの先wave失敗とcanonical prefix、worker数別の決定性を確認する。ECSとの後段失敗／drain／retryはCoreCLRの最小Session closureに絞る。

費用はdense64／Coupled6のserialとJobs4をwarm32／測定32Tickの短窓で比較し、Save／getter／hash／JSON／独立replayを窓外に置く。CoreCLRは通常JIT flag unset・自然GC、NativeAOTは既定portable x64。異なるruntimeや以前の工程の改善率を合算しない。小batchのjob費用、position／ECS copy、host／描画、長期64Hzと一般4000全稼働は別の課題として扱う。
