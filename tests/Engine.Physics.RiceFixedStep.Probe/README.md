# 球形米の固定50Hz CPU Probe

新規米Adaptive/Sphereの50Hz固定更新を、描画なしで検証する。[仕様](../../spec/physics-rice-fixed50-v1.md)／[実測](../../plans/physics-rice-fixed50-progress.md)。一般WorldやPhysXの比較ではない。

```bash
# --mode seeds: fresh1,000粒を4秒進め、全Tickの独立球間/鍋/床検査を行う。
dotnet run -c Release --project tests/Engine.Physics.RiceFixedStep.Probe -- --mode seeds --fixed-hz 50 --output /tmp/rice50-seeds-new
# --mode measure（既定）: 保存rateに従って半秒warm→元保存再Load→半秒測定。
dotnet run -c Release --project tests/Engine.Physics.RiceFixedStep.Probe -- --input /tmp/rice50-seeds-new/first.rice.bin --profile false --output /tmp/rice50-measure-new
dotnet run -c Release --project tests/Engine.Physics.RiceFixedStep.Probe -- --mode loop-fixtures --output /tmp/rice50-loop-new
```

本計測はRelease製品を先にBuildし、`dotnet <product.dll>`で起動する。出力は新規directoryを指定する。`--fixed-hz`はseeds生成時の50/64選択で、測定時は入力保存のrateが権威。測定は直接型付きStep(bool)だけを時計に含め、全Save／統計／仕事量／oracleを時計外で記録。測定全窓の自己Replayと中間Load後suffixを照合する。全保存列はgzipにlength-prefix付きで保持する。

50Hz25Tickと64Hz32Tickは共に半秒だが異なる軌跡となる。全Save・仕事量の厳密一致は同rateの反復間で確認する。20ms／15.625msは各rateの壁時計予算。短窓平均だけで安定実時間や描画FPSを認証しない。

通常Labは `pwsh -File eng/physics-rice-lab.ps1 -Solver adaptive -Shape sphere -AutoToss` で新規50Hz。`-FixedHz 64`で旧rate、保存読込は保存rateを保つ。C#は `new RiceGrainWorld(1000, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50)`。従来constructor・他solverは64Hzを維持する。

時計／鍋速度／codec／late拒否保持のfocusedはRiceProbeの `--solver adaptive --shape sphere --fixed50-fixtures --ticks 1 --output NEW`。accumulatorは描画30/60/144Hz・10秒の500Tick、catch-up8、Pause/Resetを合成timestampで確認する。可視Windows/GPUはこのProbeの対象外。
