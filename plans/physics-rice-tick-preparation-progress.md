# 球形米のTick単位準備再利用

2026-10-11。[再利用契約](../spec/physics-rice-tick-preparation-v1.md)／[前回CCD](physics-rice-sphere-ccd-progress.md)。SphereCcdのpair slot検索と分離証明を、候補配列indexからBody組 `(A,B)` のTick寿命へ移した。候補の置換・並べ替え・追加で既存準備を捨てず、接触生成直後の鍋径も同COM／同Poseのwarm準備へ共有する。**数値を保つ再利用を実装したが、接触準備全体をTick一回へ移した完成形ではなく、64Hzも未達**。候補集合・区間幅・接触normalの更新条件、gap／warm／摩擦spin、W08と旧modeを維持する。

## 実装

| 対象 | 変更と保証 |
| --- | --- |
| pair準備の所有 | `(A,B)` の有界hashから準備slotを取得し、候補のrevision変更時にだけcurrent pair indexへ対応付ける。既知組の接触slot検索とnegative証明を再利用 |
| 分離の条件 | positive manifold判定を先に行う。negativeは保存距離の厳密floor・reach・64rawから得たMarginと、現在の相対COM変化のL1を毎回確認。証明外はfresh計算 |
| 試行と容量 | constructorでscratchを確保しTick／拒否後の再試行でclear。履歴は最大65,536組、small Worldは全Body組数。履歴満杯時は準備だけ捨ててcurrent全候補を再mapし、候補・warm本体・上限と拒否条件を変えない |
| 鍋の重複計算 | discoveryのradial.LengthRawを直後のwarm Rowsのgapへ共有。同COM／同Poseのみ。積分後のhard relaxation、wall速度、回転後normalのRootは従来式で計算 |
| scratch整理 | SphereCcdで未使用となる旧pair-index分離証明と旧slot配列を確保しない。置換配列のpayloadは旧約6.03MB→新約3.97MB、約1.96MiB／World減。array headerや他scratchを含む総heapではない |
| 診断 | Preparation内のCandidateCoverage／ContactDiscovery／ContactRowsと四つの再利用counterを追加。保存・数値authorityに使わず、内訳をTotalへ二重加算しない |

候補unionをTick全体へ固定する案は、余分な候補によるwarm activationと幅hintの変更、履歴容量満了に対する追加条件が必要だったため今回のexact変更へ含めない。各区間の候補集合とCCD guardはv8のまま。接触方向やanchorの更新頻度を落とす近似、Sphereの局所group時計／Jobsは追加していない。

## 比較とボトルネック

限定Windows x64／CoreCLR10.0.12／SDK10.0.401／Release、1,000粒・W08 Tick128 warm入力・worker1。旧版は830bbafの凍結製品、新版は未使用配列を外す前の同数値実装v2を比較した。両製品を別AssemblyLoadContextに読み、各32Tickを先に実行して同じ入力へ戻し、測定32Tickの実行順をTickごとに交互にする。二つのWorldを保持する条件で、単独ProbeとはJIT／cache／reflection呼出が異なる。Saveは測定外で全32Tickを比較した。

| [同process交互比較](../artifacts/physics-rice-tick-preparation/interleaved-32.json) | 旧CCD | Tick準備再利用 |
| --- | ---: | ---: |
| 平均ms/Tick | 46.560 | 45.195 |
| p95 ms | 92.128 | 84.115 |
| 15.625ms超 | 32/32 | 32/32 |
| 準備平均ms | 24.756 | 23.654 |
| manifold refresh／Tick | 8,894.625 | 4,642.438 |
| pair tests／Tick | 13,578.594 | 9,326.406 |
| 法線solve／Tick | 55,312.969 | 55,312.969 |
| 区間／Tick | 5.156 | 5.156 |
| 終端repair／Tick | 3 | 3 |

再生成は約47.81%、pair testsは約31.32%減ったが、全体の短縮は約2.93%。物理の仕事・軌道を変えて得た差ではない。新版は平均14,792.188回の準備entry生成、分離証明11,284.844回／鍋径2,197.844回を再利用し、履歴満杯resetは0だった。容量fallbackはhash負荷とcurrent候補容量から終了することを独立レビューで確認したが、実overflow試験とは扱わない。全32Tickの完全Saveが旧版と一致し、最終SHAは `672e3808…d3895`。

新版準備の内訳は候補／CCD9.716ms、接触探索・生成5.407ms、gap／target／warm準備8.145ms、準備合計23.654ms。速度拘束12.328ms、位置2.243ms、幾何3.565msも残る。終端BuildPairsは従来のGeometryへ含め、ContactRowsはPreparation内のwarm準備だけを測る。hard準備はVelocity内。幅hint等の一部時間はTotalだけに含まれるため、部分時間を完全な全Step分解と読み替えない。

この比較だけで普遍的な速度差を認証しない。最終v3は未使用配列の確保を省いただけで、[単独Load初回32Tick](../artifacts/physics-rice-tick-preparation/first-toss-32/report.json)は平均28.608ms・超過28/32、[二回目32Tick](../artifacts/physics-rice-tick-preparation/second-toss-32/report.json)は29.673ms・超過26/32だった。前回fresh61.026msや交互比較45.195msとはwarmup・process条件が違うので、大きな改善率の根拠にしない。

## 必要な確認と入口

- v2のCCD12／Sphere7 fixture、最終v3のCCD12 fixtureがpassed。候補index変更、新partner、warm Load、床／鍋、摩擦spin、拒否後の同World再試行を確認した。未使用配列の整理後に同じSphere全fixtureを重複実行しない。
- 最終初回32Tickは再実行16／Load32／negative・copy一致、米間0.246735mm・鍋床0.189209mm・逃出0、旧最終Save `672e3808…d3895` と一致。
- 最終二回目32Tickは再実行16／Load32一致、米間0.248413mm・鍋床0.190277mm・逃出0、旧最終Save `73bcfb59…0db53` と一致。前回の無変更休止96Tickを再実行しない。
- 旧SphereContactsのwarm32TickもSHA `c2401a07…7648` を保持。旧Capsule全suiteを反復せず、Labの既定256粒cold4Tickを確認した。
- 最終Probe Buildは59.57秒・警告0／error0。LabのC#は変更していないため受理済みLab／Rendering／shader製品を再利用し、Core／Physics／Probeを検証済みDLL/PDB等8fileへ差し替えた。W08 Tick288→292と既定Tick0→4のCPU入口を確認し、新GPU実行へ拡張しない。

```powershell
./eng/physics-rice-lab.ps1 -Grains 1000 -Solver ccd -Shape sphere -AutoToss -Product artifacts/physics-rice-lab/product-20261011-tick-preparation
```

再現入力は前回のW08 Tick128／256保存を参照し、今回の二回目あおり後保存と小原本、比較harness Sourceを残した。[製品記録](../artifacts/physics-rice-tick-preparation/product.json)の194Source／31製品と再現保存3点のhashを整理前後で確認し、[結果](../artifacts/physics-rice-tick-preparation/completion.json)へ限定条件を記録した。private build・途中製品・重複保存／ログ・旧Lab製品の161file／24,811,863bytes（約23.66MiB）を回収し、小さな[cleanup](../artifacts/physics-rice-tick-preparation/cleanup.json)を残した。共有tools／packages／Renderingと他作業cacheは保持する。

次の対象は**gap／warm準備と速度拘束の実行用データ・反復処理**、併せて候補／CCD guardの計算重複。接触生成だけをさらに削れば64Hzへ届くという根拠は今回得られていない。anchor固定等を試す場合は、従来結果のexact再利用とは別の数値変更として誤差・決定性を確認する。一般World／ECS／SDK、NativeAOT、他CPU／Target、長時間／出荷・全root Buildは今回の受理範囲外。
