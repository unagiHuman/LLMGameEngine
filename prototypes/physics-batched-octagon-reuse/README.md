# Batched PointRowsのOctagon境界再利用

2026-10-15、親`94c5ec5`。[契約](../../spec/physics-batched-octagon-reuse-v1.md)。通常`BatchedConstraintSolver.SolveContact`でClampOctagonのside／diagonalを再利用する単独変更。

重複削除として通常採用。[結果](../../plans/physics-batched-octagon-reuse-progress.md)／[集計](results.json)。全Save hash・24統計・品質は一致。ABBA meanはdense64 −7.79%、ragdoll4 +1.90%、friction0 −7.10%。process間変動もあり、全Worldの安定利益は未確定。

実装は既存3引数wrapperを維持し、同じ計算の結果をout引数で返すprivate overloadを追加する。normal更新後のradiusは接線impulse適用で変わらず、最初のOctagonBoundsが成功済みなので二度目のchecked計算を除ける。元のclamp・Apply・SolveRow順とradius0の処理を維持する。公開API・保存形式・dt・反復・品質上限は変更しない。Surfaceと米用Worldは対象外。

## 再現

`verify.py`は新しいprivate source／製品とignored rawへ出力する。前runを上書きしない。既存のrootがある場合は別の絶対pathを指定する。

```bash
export OCTAGON_ROOT=/absolute/new-private-directory
export OCTAGON_RAW=/absolute/new-raw-directory
export OCTAGON_SDK=/absolute/dotnet-10.0.401/dotnet
export NUGET_PACKAGES=/absolute/cached-nuget/packages
python3 prototypes/physics-batched-octagon-reuse/verify.py freeze
python3 prototypes/physics-batched-octagon-reuse/verify.py build base
python3 prototypes/physics-batched-octagon-reuse/verify.py build reuse
python3 prototypes/physics-batched-octagon-reuse/verify.py run base verify base-verify
python3 prototypes/physics-batched-octagon-reuse/verify.py run reuse verify reuse-verify
python3 prototypes/physics-batched-octagon-reuse/verify.py run base cost cost-a1
python3 prototypes/physics-batched-octagon-reuse/verify.py run reuse cost cost-b1
python3 prototypes/physics-batched-octagon-reuse/verify.py run reuse cost cost-b2
python3 prototypes/physics-batched-octagon-reuse/verify.py run base cost cost-a2
python3 prototypes/physics-batched-octagon-reuse/verify.py audit
```

baseとreuseは通常Physicsの1fileだけ異なる。baseも新しい同一Probeをcompileし、reuseの製品へbaseのconsumer／Coreをpinする。Buildとengineは直列、JIT／GC／affinityは既定。固定SDKのlocal cacheだけを使い、Windows用lockは変更せずprivate Linux restoreを行う。PhysicsのAOT解析は有効のまま、NativeAOT製品は作らない。

このcloudにはPowerShellがないため、通常`eng/verify-physics-batched-foundation.ps1`が実行するBatchedProbeへPythonから直接接続する。既存run、SDK、cache、DLL、測定原本はGitへ含めない。Windows／GPU／SDK配布／他CPU／長期性能の確認ではない。
