# Grid gatherの共通座標 v1

`GridSplatOptions.ReuseGatherCoordinates` は明示opt-in、既定false。falseの生成経路を維持し、trueはdestination UVからsource候補のbase indexを一度宣言し、各整数deltaを加算する。候補順、finite record／residual／mass検査、仮想域外の安全なreadとzero寄与、tent weight、balanced加算木は同じ。

Pass、buffer、dispatch、History、schemaや上限を追加しない。最大361候補のreadは残る。Shader compilerが旧式を既に共有していた場合、性能改善を保証しない。同Productで実GPU出力と性能を比較し、Tidalの採用は実測で決める。shared memory、atomics、一般scatterの実装とは区別する。
