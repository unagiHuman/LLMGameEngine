# Batched最終接触検査の型別処理と作業領域

工程19.2b。実験 `BatchedRigidWorld` の数値契約・公開既定・Snapshot v4は変更しない。最終姿勢の独立接触検査を保持し、Boxの準備と一時出力の所有をWorldへ移す。

## 最終検査の入力と順序

- 毎回candidateの現在姿勢をadapterへ反映し、全Bodyのcanonicalize／Validateを実行する。
- 最終専用spatial indexを全BodyからSyncし、tight boundsの `PairsBounded(null,false,MaximumPairs)` を取り直す。Solverの候補・swept envelope・古い姿勢・warm接触は検査の根拠にしない。
- 元のcanonical pair順、Joint除外とDynamic Body／Plane順を維持する。
- Box／BoxとBox／Planeだけ既存のprepared kernelへ接続する。固定topologyの形状・寸法検証がGeometryとDefinitionの一致を保証する。Sphere／Capsuleとその他の組合せは旧generic判定を使う。
- 全接触fieldとkey順を維持する。完全key tieには元の挿入ordinalを加え、旧LINQのstable sortと同じ順にする。
- 元と同じpair／Plane直後にcapacityを検査し、`SHAPE_CONTACT_COUNT`／`WORLD_SCALE_CONTACT_COUNT` の区別と失敗順位を保つ。最後に元の接触残差・Joint診断を検査する。

## 作業領域の寿命

PreparedBoxとprepared mask、BoxWorkspace、接触sort／output配列はWorld私有。maskは各最終検査でclearし、現在姿勢を最初の使用時に一回準備する。workspaceは逐次kernelだけが使い、Solver Jobsへ渡さない。拒否候補のscratchは次回全入力から作り直す。別World・Load・Forkは別ownerを持ち、派生scratchをSnapshotへ保存しない。

外側に旧 `RigidContactBatchScope` がある場合は元builderへ戻り、そのJobs・例外順を維持する。公開 `Contacts` getterも旧generic oracleを維持する。新counterは最後に試行した最終検査のworkで、拒否候補も含む。公開LastStatisticsや保存authorityへ加えない。

## 必要な確認と費用比較

`eng/verify-physics-batched-foundation.ps1 -Probe FreshQuality` を使う。raw／Geometryの小境界12case、dense16・回転primitive混在8・rag4の8Tickで全fresh接触field／順・完全Save・全公開統計を旧新照合する。workers1／2、Load／Fork、実Box処理後の最終capacity失敗・全drain・scheduler再利用・retryを確認する。数値算法を変えないため、成功済みenergy／数学／codec／Box全suiteは繰り返さない。

同じ凍結SourceからCoreCLR／NativeAOTを作り、全focused verify bytesを比較する。Costは1substep×8反復・Surface／Swept／LocalBlocks／Coloredの旧新を同product内でpaired warm16／measure16、別profile8で計測する。Save／getter／独立品質・全thread割当取得はStep時計外。対向serial replayで全測定統計・最終Save／fresh接触を照合する。結果と採否は[進捗](../plans/physics-large-world-progress.md#工程192b最終検査のbox準備と一時配列をworldで所有する)へ記録する。

今回の範囲は実験Batchedだけ。CCD／Sleep／Controller／動的Scene編集・ECS／Game／Lab／SDKへの制作移行、数千active・512rag・長期host64Hzは別工程。
