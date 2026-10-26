# 面SolverのBodyアクセス集約

2026-10-10の「つぎよろ」によるBEPU参照改善の第一段階。[面Solver v4](physics-batched-surface-friction-v4.md)の演算と保存契約を変更せず、面を解く間のBody読み書きをまとめる。

## 実装と受入

面のA/BからVelocity・AngularMomentum・Omega・InverseMass・staticを一度読み、同じQ32演算・丸め・checked・面内Feature順で局所値を更新する。法線→同じ更新前速度からの接線残差→X/Y差分適用、または円幅を制限したX→Y fallback→ねじれの順を維持する。成功した面の末尾でDynamicだけを書き戻す。eligible0の離隔面も法線更新を書き戻す。Planeと共有staticを同値で書き戻すことも禁止する。

WarmStart／PointRows／Joint・BodyStore・接触生成は変更しない。面途中の例外でcandidateの部分書戻しが遅れるが、公開前ownerの保持、全worker drain、次回ResetFrom、Speculativeの全状態を戻す再試行を維持する。数値が同じためBATCHQ01 v4、fingerprint、公開設定、warm payloadは変更しない。probe-onlyの旧Body配列経路を同じproductに保持し、旧／新の完全Saveと決定論的統計を毎Tick比較する。Load/Fork後の内部実行スイッチはprobeが再指定し、保存に追加しない。

差分確認はdense64、rag4、滑り／spin／stack／最小支持、混在Speculative／離隔法線だけ、A/B双方のstatic支持（Sphere1点／Box複数点、32Bodyの実Jobs範囲）、実Speculative回転fallback、Point対照。旧serial／新Jobs4とdenseのJobs1/2、途中Load／Fork suffix、late bounds失敗後の保持・scheduler再使用・retryを比較する。準備済みcoupled面をprobeだけでscalar fallbackへ切り替え、実旧／新SolveSurfaceのX→Y枝を比較する。これは自然な近特異行列の認証とは区別する。既存数学oracle／旧codec／GPU／Console／SDKの成功suiteを再実行しない。接触1/128m、Joint1/64、最小支持1/1024mを緩めない。

## 費用と整理

`eng/verify-physics-batched-foundation.ps1 -Probe BodyAccess`。同じ凍結sourceのCoreCLR／NativeAOTで決定論的reportを比較する。CostはSurface／Swept／LocalBlocks／Colored Jobs4を固定し、同product旧→新、dense64／rag4、warm16／measure16、自然なJIT/GCで一回ずつ測る。完全保存と反対のアクセス経路による再実行、測定Tickの独立fresh品質は計測窓外。悪化は保持し、採用は両runtimeの結果で判断する。

工程別時計はprobe-onlyの私有状態で、Snapshot／authority／通常Costへ入れない。別のwarm16／profile8でInputAndCopy、Broadphase、BodyPreparation、Collision、ConstraintPreparation（WarmStart含む）、Solver（Jobs待ち含む）、IntegrationAndValidation、FinalQualityを分ける。時間は排他的な工程合計で、純整数演算とscheduler待ちを分離するものではない。TotalはStepCore内で、StepJobsの入口の空graph検査を含まない。失敗試行も成功Tick内の実費用に加算する。

必要な確認後に今回の私有source／Build／product／CLI cache／stdoutを削除し、小さな結果・SHA・失敗摘要を残す。共有tools／packageを削除しない。15.625ms／512ragdoll／全active数千Body／host／長期／クロスCPUは認証範囲外。

参照：[BEPU v2.4のgather→Solve→scatter](https://github.com/bepu/bepuphysics2/blob/v2.4.0/BepuPhysics/Constraints/TwoBodyTypeProcessor.cs#L190-L210)。構造を参考にした独自Q32実装で、BEPUと同じ速度を保証するものではない。
