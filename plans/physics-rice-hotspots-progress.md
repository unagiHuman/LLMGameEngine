# SIMD採用後の残留負荷と次の候補（2026-10-15 JST）

ここで挙げた3候補の実装・採否は[優先3候補の比較結果](physics-rice-priority-progress.md)へ。

**次はJITのOSR再コンパイルと、分離証明の両端予算を扱う。支持no-op省略は今回0件で除外する。** 通常コードは`71efc56c735269191d04026867c5ffd2ff08749e`の216 C#／7設定から変更していない。[契約](../spec/physics-rice-hotspots-v1.md)／[入口・復元patch](../prototypes/physics-rice-hotspots/README.md)／[集計JSON](../prototypes/physics-rice-hotspots/results.json)。

通常4process、detail4、仕事量observer2、trace2、内部計時ON／OFF8の全20reportを元二W09から取得。全reportはwarm32→元入力再Load→measured32、各自Replay32／Load16suffix、全Save byte／29統計・公開work42／17／7と独立品質が一致した。同じ二軌跡の繰り返しであり、独立多数sceneではない。SDK10.0.401／.NET10.0.12／Debian13 managed、Xeon8573C／AVX2、cgroup4CPU、dt1024raw＝1/64秒、予算15.625ms。PGO／GC／affinity、侵入production0.25mm／oracle0.2501mm、repair32、escape0を維持した。

入力SHAはfirst `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`、second `cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。通常・診断はSIMD既定ONで、未採用guard等を含まない。

## 通常版の負荷

first→second→second→first、各元入力2process×32Tickの集計。profile=true、Stepだけの外時計。前回とは実行時刻・consumerの構成が異なり、同じ数値仕事でも大きく変動するため、前回19.14／22.12msからのコード退行率とは扱わない。

| ms／Tick | first | second |
| --- | ---: | ---: |
| mean | 33.860437 | 22.968883 |
| median | 26.541321 | 19.260332 |
| p95 | 76.243404 | 46.222388 |
| max | 82.384211 | 58.071433 |
| 15.625ms超過 | 52/64 | 44/64 |
| Preparation平均 | 18.612046 | 11.542941 |
| Velocity平均 | 8.840749 | 6.007497 |
| Geometry平均 | 3.756381 | 2.405068 |
| Position平均 | 0.838764 | 1.684921 |
| Integration平均 | 0.119390 | 0.150231 |
| 内部Total−主要5phase和 | 1.687192 | 1.174183 |

Preparationが約55%／50%、Velocityが約26%。内部のCurrentDiscoveryは6.256／3.743ms、FutureDiscovery1.915／1.127ms、ContactRows2.811／2.030ms、CoverageTreeQuery2.017／1.105ms。これらは親phaseに含まれ、表へ追加して合算しない。外Step−内部Totalは平均0.0059／0.0040ms。通常allocation292／284bytes、測定GC0。通常・detail・仕事量observer計10runのcgroup throttling増分は0だった。

上位16/64行が全時間の47.83%／43.03%を占める。retryあり14／24行の予算超過時間shareは47.07%／78.38%、repairあり8／20行は12.60%／47.00%。両群は重なるため加算不可。前回とshareが変わっても仕事量は一致しており、時刻だけで負荷原因を断定しない。repairは`PositionIterations`等を使う。`PositionRepairs`はこのsolverで0でも実repairはあり、0を「修復なし」と解釈しない。

## 詳細版で見える対象

別snapshotのprivate時計を使うため、以下は通常版そのものの内訳時間ではない。時計・counter・scratchとJIT／cacheの影響がある。detail平均は22.318／25.978msで通常版と上下し、その差を最適化利益へ使わない。全Save／公開workの一致で観測対象を揃えた。

| detail平均ms | first | second |
| --- | ---: | ---: |
| Current pair | 3.1952 | 3.6600 |
| Current bowl | 0.8087 | 0.6302 |
| Current order | 0.0918 | 0.1010 |
| Normal | 0.6397 | 0.7834 |
| Friction | 1.6629 | 2.2473 |
| Support | 1.9909 | 2.2278 |
| Relax normal | 0.8987 | 0.6306 |
| Relax friction | 0.4122 | 0.3554 |
| Final static grid | 2.0249 | 2.1986 |
| Final residual初回 | 0.4588 | 0.3216 |
| Final authority | 0.7345 | 0.7232 |

支持と摩擦、現在pair処理は依然大きい。ただし後述のとおり、単純な「同じ結果のsolveを省く」案の機会はほぼ無い。detailのscratch payload3,738,552B、実配列割当3,738,720B、仕事量observerは819,200B／819,296B。各Load後の最初の測定Tickへ計上され、通常時間と混ぜない。いずれも今回の測定GCは0。

## 実測から残した候補

| 優先 | 候補 | 確認した機会・対象 | 次の検証条件 |
| --- | --- | --- | --- |
| 1 | hotな子関数のOSRを測定窓から外す | 新SIMD探索、Current準備、sweep列挙で測定中のTier1 OSRを実記録。最大1区間11.10ms | 全体のtieringを切らず、対象method限定の先行最適化等を個別比較。cold費・PGOを失う影響も測る |
| 2 | 分離証明の残余予算を両端で共有 | Current期限切れ2,207／3,003訪問のうち384／552（17.40%／18.37%）が合算では生存。Future1,592／1,541、Guard982／1,047も生存 | warm優先・checked順と寿命／minimum再構築を維持。古いexpiryを放置する単純skipは採らない |
| 3 | normal準備時の単位長分類をguardへ共有 | 実norm再計算1,275／1,043回中986／796回（77.32%／76.33%）がPrepared・同Direction・同じ単位範囲 | Preparedだけは単位長を保証しない。準備時に成功した分類certificateを保持し、未知は旧Dotへ戻す |
| 低 | 摩擦Clampの成功証明再利用 | 2,520／3,381回、全Clampの16.11%／17.43%（非zeroの26.84%／26.99%）で前回出力と同tangent・同capまたは拡大cap | 全件が既存の円内枝でRoot省略hitは0。平方比較の節約とcache費の比較が必要 |
| 低 | sparse Currentの二度目Body gateを省く | 約1,031回中1,025／1,026回がcleanで再gate | 決定済みdirty IDの保持案。minimum再構築は約1,008／1,007Bodyで実更新しており、その走査全体を不要とはできない |

件数はTick平均の訪問数で、固有pair数ではない。Future／Guardは同じpair再訪問を含み、上の件数を足して固有削減量へしない。期限切れ訪問に対する合算生存率はFuture14.88%／14.22%、Guard16.29%／16.21%。Current生存分はAxisFar250／339＋NegativeRecertify134／213で、今回warm／appendは0。これは一般にwarmが無いという証明ではない。

合算の数学は、旧margin Mのquotaで`qa+qb=M−1`、`EA=C0A+qa+1`、`EB=C0B+qb+1`より、`a+b<EA+EB−1`が消費和<Mと等価になる。both-expiredで成立した例は0。Currentは全certify8,549／9,495件の最大4.49%／5.81%に当たり、17〜18%を全Current処理の削減率にしない。再認証を省けば後の期限・queue仕事量が変わる可能性があり、次実験は数値とpublic workの契約を明示する必要がある。

norm分類共有はnormal·normalのDotだけが対象で、guard全体や端点projectionを77%省く案ではない。88B行のpaddingを使えば追加配列なしにできる見込みだが未実装。Clampもsqrt／摩擦solve全体の省略率ではない。

## 今回除外した案

最初に有望と見えた、同一support callのpass≥1での「unsafe継続・endpoint世代不変」は**両窓とも0件**。unsafe solve6,307.72／6,929.31回は全件でImpulseを更新し、SupportNoDeltaも0だった。normalのΔ0はほぼ既存early return、摩擦2軸solveもほぼ毎回両軸が変わる。したがってno-op memoやcap到達だけでの省略を次の本命にしない。

この仮説の十分条件は独立レビューで整理したが、発生量が0なら今回の負荷は減らせない。支持gate総34,672／38,393回のうちsafe判定は多く残るため、さらに大きく削るには依存方向を扱う別の安全証明、反復／時間分割そのものの見直しが必要になる。それらの速度利益はこの工程では測っていない。

## 新traceで確認したOSRと時間変動

通常版と**同じPhysics／Core DLL**を別consumerから参照し、EventSource／Linux CPUをStep時計外へ追加した。二capture各112start／112end、eventsLost0、JIT start→load各2,485対応・未対応0、GC各6対応・未対応0。測定32窓中、main threadのJIT区間重なりは**first14、second9**。重なり区間のunion合計35.938／23.477ms。全64測定窓のGC区間重なりは0であり、capture全体のGCが0という意味ではない。

| 測定中のmain-thread区間 | first | second |
| --- | ---: | ---: |
| PreparePersistentContactsWithCoveragePrediction | 11.100ms ×1 | なし |
| BuildSphereGridPairsSimd | 3.601／3.310／3.729ms | 3.850ms ×1 |
| EnumerateSphereSweepBounds | 2.273／2.563ms | 2.413／2.540ms |

これらのtierは`OptimizedTier1OSR`。既存6hot methodの指定は子関数へ伝播せず、新SIMD探索も指定されていない。したがって対象methodを絞った追加実験には根拠がある。ただし区間は排他的compiler CPUではなく、収集・待機を含み得る。35.938／32等をそのまま期待短縮時間として引かない。これは現在のtraceであり、以前の819系列のJIT記録を今回へ流用したものではない。

main-thread測定内sampleは492／611、Physics frameなし2／0。nearest Physics frameにはCurrent／row準備、摩擦、支持、guard、gridが分散し、最多でも28／492、43／611件。一つのkernelだけが全体を占める観測ではない。inlineもあるため、最も近いPhysics frameを排他的CPUや関数の完全な時間と扱わない。

traceの平均wall21.390／32.861ms、thread CPU18.265／29.473ms、process CPU26.705／42.742ms。measured全体のvoluntary switch456／593、involuntary1／4。thread CPUにはmarker・native読み取りの費用、process CPUにはruntime別threadが入る。wallとthread CPU差は実行待ち等を含む候補であり、全てをschedulerやJITへ断定しない。traceの時刻・条件で得た値を通常速度へ置き換えない。

## 内部計時そのものの費用

traceでProfileElapsedも見えたため、同じ数値DLL・同じconsumerの`CollectTimings=true→false→false→true`を別のABBAで確認した。唯一の意図した切替は内部計時flag。全Save／公開work／自己Replay／Load・品質は全8reportでcurrentと一致、測定GC0。

| 計時ON→OFF | first | second |
| --- | ---: | ---: |
| mean ms | 18.702356→17.790132 | 20.805697→19.630704 |
| median ms | 14.832035→14.476826 | 17.913646→17.966538 |
| p95 ms | 42.803656→36.776612 | 43.005351→38.696056 |
| 予算超過 | 27→27/64 | 38→37/64 |

平均は約0.91／1.17ms減だが、second medianは微増。最初の通常4runとはconsumer・時間帯が異なり、33.86→17.79msの改善とは読まない。計時OFFでも平均17.79／19.63ms、**64/128Tickが予算超過**で64Hz未達。計時を切るだけでは解決していない。

## 保存と範囲

ignored `artifacts/physics-rice-hotspots-cloud-20261015/`に全commands／Build logs／source・製品hash／20report／gzip全Save／二trace・ETLX／CPU／比較／分類を保持。private sourceと製品は`/workspace/.cache/llmge-rice-hotspots-20261015/`。初回NuGet接続失敗とUnix socket権限拒否、parserのThreadSample名不備、CPU stub予熱前のsource manifestも残し、最終Buildのsource hashと区別した。最終parserは同じcaptureを解析し直しただけで、良い速度を探す再採取をしていない。

今回、通常コードの最適化は追加していない。未実装候補の有効性は次の個別比較で判断する。SDK／tool／package／DLL／測定原本をpushに含めず、Actionsは指示に従いskipする。Linux managed CPUの限定観測で、Windows描画／GPU／他CPU・ISA実機／NativeAOT／一般World／長期64Hzは未確認。
