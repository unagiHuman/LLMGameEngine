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

50Hz25Tickと64Hz32Tickは共に半秒だが異なる軌跡となる。新規50Hz seedは整数Tickの鍋動作（W11）を使い、旧W10は従来の連続動作を維持する。同rateでも異profileは異軌跡であり、全Save・仕事量の厳密一致は同rate・同profileの反復間で確認する。20ms／15.625msは各rateの壁時計予算。短窓平均だけで安定実時間や描画FPSを認証しない。

通常Labは `pwsh -File eng/physics-rice-lab.ps1 -Solver adaptive -Shape sphere -AutoToss` で新規50Hz。`-FixedHz 64`で旧rate、保存読込は保存rateを保つ。C#は `new RiceGrainWorld(1000, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50)`。従来constructor・他solverは64Hzを維持する。

時計／鍋速度／codec／late拒否保持のfocusedはRiceProbeの `--solver adaptive --shape sphere --fixed50-fixtures --ticks 1 --output NEW`。accumulatorは描画30/60/144Hz・10秒の500Tick、catch-up8、Pause/Resetを合成timestampで確認する。可視Windows/GPUはこのProbeの対象外。

新しい50Hz鍋動作は[整数Tick authorの契約](../../spec/physics-rice-aligned50-v1.md)／[結果](../../plans/physics-rice-aligned50-progress.md)を参照。RiceProbeの `--aligned50-fixtures` は独立pose/guard・旧42→新25最小区間・W11・再Toss・late拒否を検証する。`--fixed50-fixtures` は保存互換のため旧Continuous profileを明示して検証する。公開CLIの `--bowl-motion aligned|continuous` は新規生成時の明示選択で、読込時は保存profileとの整合検査となる。
