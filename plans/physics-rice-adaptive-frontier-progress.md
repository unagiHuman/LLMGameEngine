# 球形米の候補証明・摩擦行走査の進捗

後続の最新結果は[予測共有・整数AABB SIMD](physics-rice-simd-progress.md)。局所collectorは約半減したが全Step速度利益は未確定、64Hz未達。以下の数値は本工程の凍結結果として保持する。

2026-10-11。[走査契約](../spec/physics-rice-adaptive-frontier-v1.md)、[前工程](physics-rice-adaptive-scan-progress.md)、[比較Probe](../tests/Engine.Physics.RiceComparison.Probe/README.md)。SphereAdaptiveの候補証明と接触行の更新範囲を絞った。**同条件の平均は6.48%／3.89%短縮したが、64Hzは未達。** 保存形式や解法・品質上限を変更していない。

## 変更と比較条件

期限切れSeparated・Unknown・必要なActiveだけを、roster indexの固定階層bitsetへ登録する。全Bodyのpending期限gateを残し、少数変更はincident、多数変更は線形rosterへ戻る。新行0件のFuture集合を直後guardへ渡す。密な場合も、既存Futureの全走査中にguard集合を作り、二回目の全roster走査を減らす。旧順とguard最初の失敗までのproof reuseを維持する。dense現在接触の最小期限再構築も既存recheckへ融合した。

法線の既存canonical loopで必要な摩擦行だけを集め、後の摩擦全行走査を省く。正gap・旧tangent両0の係数準備を遅延する。球pairの反対Jacobian／Responseの丸め積を一度だけ求め、両Bodyへ適用する。正負half tie・旧B側overflow・incremental solverOmega・全法線後の摩擦順とRelaxのwarm保存を維持する。

baselineは `3184fc1868645d49cc001a23adc250d76eccc86d` の凍結製品、最終candidateは `adaptive-frontier-stage2`。SDK10.0.401／CoreCLR10.0.12／Release／Linux x64／worker1／profile trueを固定し、tiering／PGO／affinity／GCを変更していない。両製品を同processの独立AssemblyLoadContextへ読み、warm32後に元入力を再Loadして各32Tickを交互測定した。Load／Save／照合／独立oracle／自再現確認は時計外。

入力は前工程のW09 Tick128／256、warm5,363／5,412件・dt raw1,024をそのまま保持する。初回入力SHA256は `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`、二回目は `cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。旧CCD対v9のwarm0変換窓やWindows旧値と改善率を混ぜない。

## 最終時間

| 窓 | wall平均ms 旧→新 | 中央値ms | p95 ms | 最大ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 初回あおり | 21.667→20.262 | 16.791→15.717 | 53.172→44.786 | 56.312→53.440 | 20→16 |
| 二回目あおり | 23.977→23.043 | 21.012→20.536 | 41.890→41.637 | 43.200→44.809 | 25→25 |

平均6.48%／3.89%、中央値6.40%／2.26%短縮。二回目最大は3.72%悪化した。新側41/64Tickが予算超過し、短い窓の改善を長期64Hz合格とは扱わない。thread CPU平均は21.621→20.241ms／23.942→23.038ms。Step割当は旧新とも初回平均292byte、自然GCは0。CPU時間だけから予算を判断しない。

| phase平均ms 旧→新 | 初回 | 二回目 |
| --- | ---: | ---: |
| CandidateCoverage | 5.175→5.062 | 5.190→5.194 |
| ContactDiscovery | 5.102→4.559 | 5.005→5.193 |
| ContactRows | 2.042→1.867 | 2.467→2.320 |
| Velocity | 4.821→4.262 | 5.459→4.834 |

Coverage／Discovery／RowsはPreparationの内訳で、Totalへ加算しない。二回目Discoveryは悪化し、全phaseが一様に短縮したという主張はしない。

## 処理量と初期試行

| 平均work／Tick | 初回 | 二回目 |
| --- | ---: | ---: |
| guard全roster基準→最終実訪問 | 18,838→14,303 | 22,067→15,992 |
| 全法線passの行数→摩擦subset行数 | 8,494→4,260 | 10,105→5,591 |
| dense現在接触のroster訪問 旧→新 | 14,574→7,287 | 21,373→10,687 |
| 最終Future実訪問 | 29,336 | 31,271 |
| 最終guard集合再利用call | 1.69 | 2.00 |

guard訪問24.08%／27.53%、摩擦対象49.85%／44.67%減。baseline3184にはFuture／Guard訪問fieldがないため、guard全roster基準はstage1の追加観測を使う。stage1は全callがdense fallbackで元の全roster guardを実行し、同じ入力の全Save／29統計、候補登録・first-fail prefixを保持している。最終も既存GuardProofReuses／PairRechecks／SupportRowChecks／SupportSolves／FutureRows／LocalUpdates／CandidateMappingsがbaselineと毎Tick一致した。摩擦の「全行数」は最終法線passの観測値で、旧摩擦loopが走査していた全active数に相当する。局所新行の直接solveとRelax保存はこのsubset件数に含めない。

初期stage1は平均21.038→20.818ms／24.168→23.404ms、p95 40.735→46.580ms／42.944→44.709msだった。失効Bodyが毎回25%を超え、少数変更向けsubsetだけではguard reuseが0になった。stage2では密なFuture走査からも集合を渡すよう修正した。異なるsourceの初期時間を最終へ付け替えず、p95悪化の原本も保持する。各最終窓の測定は一回で、成功するまで同製品を再測定して良い値を選んではいない。

## 品質・再開・互換

両窓のwarm32＋測定32で、毎Tickの全Save／29整数統計が旧新一致した。独立raw double oracleで各製品・各窓15,984,000全pairと鍋・床を測定時計外に確認する。最大侵入は米間0.246760／0.246422mm、鍋0.230203／0.208593mm、床0・逃出0。各製品自身のReplay32と途中Load16suffixで、全Save／統計／両work dictionaryが一致した。

最終Save SHA256は初回 `a2197b36943c82338d923a4ebd17cc0d9715500d71d82f60f78764194275f874`、二回目 `1dc6a69c97fddef86acfcbc3997405d013389790b73c490d42a82741b9f8e41e`。旧新で同一。

adaptive27／sphere7／旧CCD12／診断ON・OFF・late拒否保持が成功。候補集合の独立全slot参照8case（sparse6／dense2）は、Unknown・prepared／unprepared Active・期限等号・古い低minimum・rank63／64、4,095／4,096、65,535を確認した。摩擦の旧generic Applyとの227caseには正負half tieとB側overflow後の私有状態を含め、137行の独立旧全摩擦式と76必要行のraw状態も一致した。既存支持16graph／96call、cutoff6,920caseも成功した。

共通SphereRows変更を旧CCDでも確認した。同じW08 warm入力のwarm16＋測定32で全Save／29統計、各自Replay32／Load16suffixが一致。最終SHA256は `894b3a3a358b997dcc311718eb2130a1eae0688db173812e732ca1e1dd5ecd19`。

新規1,000粒のTick0→160を受理し、Replay16／Tick128 Load後32suffix／negative-copyが成功。最終Saveは前工程fresh160と全byte一致。sampled float変換oracleは米間0.239407mm／鍋0.165138mmで、上記の全Tick raw double検査と区別する。冷開始単体probeのquiet96Tick平均22.323ms／p95 47.480ms／46超過、あおり32Tick平均22.193ms／p95 35.494ms／23超過も保持し、同process交互比較の値へ混ぜない。

## 保存点と残る負荷

最終Buildは警告0／error0。Physics DLL SHA256は `d4dd66b01aa96d100291ecab0a865dd3cccb2efcf25bcb657d789e73d4535929`、source／製品／入力manifestは `19f2a684c07045adab5784d67409f7efcb39c62af41656011813743d0f496716`。188個のPhysics／Probe／比較sourceを測定時に記録し、最終sourceとの差分0を確認した。私有原本はignored `artifacts/physics-rice-frontier-cloud-20261011/`、凍結製品は `/tmp/llmge-rice-frontier-stage2/product`。baselineは前工程の `/tmp/llmge-rice-scan-stage5/product`、比較harnessは `/tmp/llmge-rice-scan-cpu-harness/product` を再利用する。再現optionは `--warm 32 --profile true --toss-at 0`。SDK・cache・DLL・測定原本をGitHubへ送信しない。

Futureの一回目の全rosterと全Body期限gateは残る。最終はCoverage約5.1ms、Discovery約4.6〜5.2ms、Velocity約4.3〜4.8msが主負荷で、現在接触の再検査15,912／18,275件も維持する。次は初回domain／refitと現在候補の幾何・witness準備、接触行の定数係数・scratch配置を対象にする。unsafe支持の実行数や品質検査を単に省いて予算を達成したことにはしない。Windows描画／GPU／NativeAOT／SDK／他CPU／複数worker／長期64Hzは未確認。
