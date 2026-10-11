# 球形米の準備再利用・低反復Solver

2026-10-11。[v7契約](../spec/physics-rice-sphere-contacts-v7.md)／[前回の球形化](physics-rice-sphere-progress.md)。接触準備を再利用し、明示 `SphereContacts` では区間ごとの法線passを3→2、接線速度passを2→1へ減らした。摩擦の回転応答・warm・最後のCoulomb clampと侵入上限0.25mmを維持する。**1,000粒のあおりを64Hzで動かす目標は未達**。単独Probeでは既存保存からの32Tickが平均26.273ms、新Solverでcoldから積んだ32Tickは44.115msだった。測定条件・揺れを隠して最小の結果だけを受理値にしない。

## 実装

| 範囲 | 変更 |
| --- | --- |
| 数値を保つ準備削減 | 球のexact normal／pair-kindが同じ間は実効質量・摩擦軸・responseを再利用。gap・壁速度・warmは更新する |
| 数値を保つkernel | 法線のzero角項を省略、soft係数とtargetの重複計算を削減、正規化lengthを流用、整数Rootの探索hintと厳密補正、範囲証明付きInt64摩擦scale |
| 球専用準備 | pair revisionごとのslot cache、Tick内で新contactだけをsortして既存canonical順へmerge、COM距離の分離証明。scratch追加512KiB／World |
| 球専用反復 | soft normal一回＋摩擦一回→積分→hard normal一回＋摩擦clamp差分。最後の接線速度再計算を省く |
| 保存・入口 | 末尾enum値4、SphereだけW07。Probe／Lab／wrapperは `sphere` と `shape sphere` を明示。旧既定／形式を維持 |

浮動平方根は探索hintだけで、隣接平方の整数比較からfloorを確定し旧nearest整数Rootと同じ結果を返す。浮動値を位置・速度・Impulseへ採用しない。RootのUInt64全域境界をUInt128の独立半整数平方境界と旧実装で確認した。新Solverの反復順序は変わるためv6との軌道一致は要求せず、従来Persistent経路の数値・work・最終保存一致は別途要求する。

## 比較条件と原本

限定Windows x64／CoreCLR10.0.12／SDK10.0.401／Release、1,000粒・半径1.481mm・Tick1/64秒。測定Stepの外で保存、identityと独立幾何oracleを行った。通常の単独Probeはprofile有効・worker1、同じW06 Tick128から初回あおりを入力した32Tick。v7へのSolver変換は元warmを検証して破棄する。

| 単独Probe・既存W06入力 | 平均ms | p95 ms | 最大ms | 15.625ms超 |
| --- | ---: | ---: | ---: | ---: |
| [凍結v6](../artifacts/physics-rice-sphere-fast/baseline-sphere-32/report.json) | 55.433 | 110.879 | 173.268 | 32/32 |
| [途中のexact準備再利用](../artifacts/physics-rice-sphere-fast/exact-cache-sphere-32/report.json) | 39.108 | 70.975 | 134.339 | 31/32 |
| [初回v7試行](../artifacts/physics-rice-sphere-fast/sphere-contacts-v1-32/report.json) | 32.433 | 59.044 | 166.839 | 29/32 |
| [最終v7](../artifacts/physics-rice-sphere-fast/sphere-contacts-v2-32/report.json) | 26.273 | 41.288 | 137.343 | 25/32 |

途中試行のSource／Productと最終製品は区別する。最終v7のphase平均は準備11.784ms、速度8.231ms、位置2.680ms、幾何1.806ms。v6 baselineでは準備24.659ms、速度23.662msだった。ただし逐次別processのwall timeは変動し、これだけで普遍的な倍率を認証しない。

今回のfresh matched warmup128では、v7の初回あおりが[途中69.689ms](../artifacts/physics-rice-sphere-fast/sphere-contacts-v1-fresh-32/report.json)→[最終44.115ms](../artifacts/physics-rice-sphere-fast/sphere-contacts-v2-fresh-32/report.json)、最終従来Persistentは[84.960ms](../artifacts/physics-rice-sphere-fast/persistent-v2-fresh-32/report.json)だった。v7と従来版では積み上がった配置・warm・軌道も変わる。従来版の最終保存は前回v6の `c83a9326…0385db` と一致し、数値悪化で計算仕事が増えた結果ではない。これらのwall time差を正確な因果へ分解していない。

ばらつき確認のため、旧Persistent・最終Persistent・最終Sphereを別AssemblyLoadContextへ隔離した同processで各32Tickを先に実行し、同じ入力へ戻して32Tickの実行順をTickごとに回転した。三つのWorldを保持する実験で、通常の単独ProbeとはJIT・cache・reflection呼出条件が違う。Save／Load／statsは時刻外。同じ形式のStep呼出を測る。

| [交互比較](../artifacts/physics-rice-sphere-fast/interleaved-32.json)・通常JIT | 旧Persistent | 最終Persistent | 最終Sphere |
| --- | ---: | ---: | ---: |
| 平均ms/Tick | 161.150 | 101.141 | 88.840 |
| 準備平均ms | 74.942 | 51.083 | 41.732 |
| 速度平均ms | 70.347 | 38.321 | 26.464 |
| 法線solve/Tick | 100,991.438 | 100,991.438 | 65,104.625 |
| 区間/Tick | 6.344 | 6.344 | 6.188 |
| 終端repair/Tick | 2.469 | 2.469 | 4.281 |

同process比較の旧→最終Sphere短縮は約44.87%、数値を保つ最終Persistentだけでも約37.24%。法線solveは約35.53%減。一方でpair testsと終端repairは増えた。反復を減らしただけで全仕事が比例して減る構造ではない。補助の[固定最適化JIT比較](../artifacts/physics-rice-sphere-fast/interleaved-optimized-32.json)は実行processだけ `DOTNET_TieredCompilation=0`、平均134.847→88.628→72.119ms。engine／Labの既定JIT設定は変更していない。両比較の全32Tickが64Hz予算を超える。

## 必要な確認

| 対象 | 結果 |
| --- | --- |
| [v7 fixture](../artifacts/physics-rice-sphere-fast/fixtures-v2/sphere-fixtures.json) | 8case passed。pair／鍋／床一点、滑りspin、厳密Coulomb円、離床→再支持、warm速度拒否、末端位置拒否二再試行、W06／W07不正・変換、Root境界 |
| [Local Sphere](../artifacts/physics-rice-sphere-fast/fixtures-local-v2/sphere-fixtures.json) | 3case・worker1/4・Load一致。小fixtureのJobs dispatchは0で、規模の性能確認ではない |
| [旧Capsule golden](../artifacts/physics-rice-sphere-fast/capsule-v4-golden-32/report.json) | W02 Tick128から32Tick、旧SHA `7b666e7d…7979c85` 一致 |
| 従来Sphere | fresh／交互比較とも旧SHA `c83a9326…0385db` 一致。交互比較の旧新workも同一 |
| 最終v7・既存保存から初回32Tick | 再実行16／Load32／negative・copy一致、米間最大0.245514mm・鍋床0.151825mm、逃出0 |
| 最終v7・fresh warmup128＋初回32Tick | 受理、再実行16／Load32一致、最大米間0.241699mm・鍋床0.159912mm |
| [休止寄り96Tick](../artifacts/physics-rice-sphere-fast/sphere-pile-v2-96/report.json) | Tick160→256受理、平均13.256ms、予算超16/96、最大米間0.248566mm・鍋床0.228577mm |
| [二回目あおり32Tick](../artifacts/physics-rice-sphere-fast/sphere-second-toss-v2-32/report.json) | Tick256→288受理、再実行16／Load32一致、平均26.003ms・予算超26/32、最大米間0.245209mm・鍋床0.217743mm |

初回release fixtureは離床後の第3Tickに床へ再接触しており、法線Impulseが下がり続けるという期待が不正だった。初速やSolverを変えず、離床中のImpulse低下と再接触時の正支持を分けた最終fixtureで確認した。最初の失敗原本を保持する。旧Capsuleの補助runはW04 warm入力からのSHA `3237d2e7…e21069` を記録し、W02 golden試験へ混同しない。

## 入口・記録・次の仕事

```powershell
./eng/physics-rice-lab.ps1 -Solver sphere -Shape sphere -AutoToss
```

LabのCPU入口は検証済みPhysics製品をbyte一致で再利用し、W07 warm LoadでTick288→292と旧既定256粒のcold4Tickを確認した。Probe／LabのBuildは警告0／error0、既存Rendering／shaderを再利用し新GPU実行を認証しない。最終Source・DLL/PDBのhash、試行別条件、回収内容は [product](../artifacts/physics-rice-sphere-fast/product.json)／[completion](../artifacts/physics-rice-sphere-fast/completion.json)／[cleanup](../artifacts/physics-rice-sphere-fast/cleanup.json)へ保存する。再現入力と小原本・一つの最新実行製品を残し、private build／途中製品／重複保存・ログを回収する。

整理は179file・36,167,970bytes（34.49MiB）を回収した。v7のwarm再現保存3個と旧W06／W02入力、小JSON・比較harness Source、最新Lab／Probe製品を保持する。凍結v6の旧実行製品も世代更新として回収し、旧manifest／測定原本は維持する。共有NuGet／tool／Rendering製品と他作業のcacheへ触れない。整理後の191入力・32製品hashは一致した。

次の主な削減対象は、最大16区間になる全World細分化と、そのたびに走査する候補／接触。高速粒・相対接触近傍だけへ予測とCCDを限定し、密集pileのrepair増加を抑える必要がある。移動guard・候補coverage・0.25mmの侵入上限・摩擦円を緩めて64Hzを達成したとはしない。一般Rigid World／ECS／SDK、GPU込みhost、NativeAOT、他CPU／Target、厚いrim／連続時間の侵入上限、長時間・出荷の受入を今回の限定CPU確認へ拡張しない。
