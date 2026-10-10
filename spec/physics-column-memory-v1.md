# 速度列の比較・独立Island配列の順次試行

2026-10-09。ユーザーの「有効なものを順に試して」により、[工程15](physics-iteration-cost-v1.md)採用後の40ebf13を初期baselineとする。BEPU v2の[必要なBody成分のgather／scatter](https://github.com/bepu/bepuphysics2/blob/master/BepuPhysics/Bodies_GatherScatter.cs)と[分割Buffer・所有pool](https://github.com/bepu/bepuphysics2/blob/master/Documentation/GettingStarted.md)を参考に、既存のSoA／Jobs／同Tick poolを重複実装せず、残るコピー境界を二段階で試す。効果・悪化・採用判断は[進捗](../plans/physics-large-world-progress.md)へ記録する。

二段階の試行を完了した。第1段階は通常採用を見送った。以下の列比較／末scatterは保存した試作の契約であり、現在のproductionへ有効化した機能ではない。Core短窓改善とNative dense悪化を両方保持し、元のproductionをexactに戻した。第2段階は判断commit bdc076fから比較し、割当削減とCore短窓改善として採用。Nativeの平均／p95／最大悪化も保持し、全条件の時間改善とはしない。

## 1：接触のみの列比較とphase末scatter

現行column経路は各速度反復で全candidateをmemoへコピーし、全参加BodyをcandidateへFlushしてから全State／metadataを比較する。`_joints.Length == 0 && contacts.Length != 0`という既存memo条件を保ち、phase内で不変のpose／metadataと参照外Bodyを比較対象から外す。

反復の開始／終了で速度xyz・角運動量xyzの6raw列とnormal／tangent Impulseを完全比較する。一度でも変更されたというflagでは、変更が相殺される反復のbit一致を代替しない。許容誤差や新しい停止条件を加えない。各rowの固定小数点式・丸め・checked順・検査・warm start・反復上限・canonical例外は維持する。全Jobs join後だけ比較し、成功phase出口で一度Flushして、次の全Body検査／cache／driftへ現在値を渡す。失敗phaseの部分値をfinallyでFlushしない。

Joint混在と旧fallbackは従来のmemo／書戻しを維持する。新memo容量はphase私有、exactなBody列数／contact数ごと最大16寸法、毎反復全上書き。同Stepの4substepでjoin後のみ再利用し、次Tick／Fork／Load／保存へ持ち越さない。型・poseの成功検証再利用をJobs2以上へ広げる変更も含めない。

## 2：独立Island入力配列の同Tick再利用

第1段階の採用または見送りを記録・コミットし、そのcommitを第2段階baselineにする。独立Islandのcontacts／target／JointState／normal／tangentと、Staticを含むBody closureの配列を既存のIsland私有workspaceへ配置する。並び・配列Length・proxy合成・local index・全要素の初期化・canonical mergeを維持する。全Jobs drainとmerge完了後だけ再使用し、新poolのBody参照配列を明示的に消す。既存Columnsは次のBeginでpose参照を消し、Step終了時にworkspaceを破棄する契約を維持する。closure発見のHashSetとJob／出力／Layout objectは初回範囲では従来生成を維持できる。

候補所有と失敗時のWorld保持を維持し、worker間・Island間で容量を共有しない。次Tickまで保持する長寿命poolや一般Body COW Solverの改造は含めない。単一dense島はこのJobs branchを使用しないため、密集改善の施策として数えない。

## 必要な受入と測定

新しい最小WorldProbe caseとhelperで、同じ診断sourceを旧／新へoverlayしてCore／Physicsだけのclosureを凍結する。接触・摩擦・3D回転・共有Static／Plane・raw／Joint fallback・参照外Body、worker1／2／4、midLoad／Fork、後段bound失敗保持／retry／peer drainを短く確認し、完全Save／event一致を要求する。現行の明示Box位置modeも1fixtureだけ照合する。列matcherは同じpure helper sourceの取消し変更・normal／tangent差分で、完全一致による停止を確認する。

第2段階は複数Island、共有Static／Plane／Joint、substep間の接触寸法とclosure変化を含め、実際のIsland Jobs採用と寸法変化を時間外で確認する。成立しないfixtureを成功扱いにしない。旧121／143／820・Session／Numeric・GPU／Console／全SDKを繰り返さない。

品質が通った後、CoreCLR通常JIT・自然GC、warm32／測定32の一組を実行する。第1段階はdense serial／dense Jobs4／moving Jobs4、第2段階は独立Island Jobs4だけ。Save／getter／hash／reflection／JSONは時間外、同mode完全replayと全eventを照合する。有望な変更だけ同freezeの既定portable NativeAOTで必要な確認と対応Costを一組実施する。ISA指定やanalyzer無効化を追加しない。悪化を消すための測定反復／閾値探索はしない。

終了後は今回の私有source／build／CLI／product・不要ログを削除し、小さい成功／失敗原本・SHA・timing samplesを残す。graph coloringによる処理順変更、SIMD固定小数点kernel、新solver mode、Joint／CCD／Controller・host／長期64Hzの認証は別工程とする。
