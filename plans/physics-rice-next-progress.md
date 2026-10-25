# 恒常費の追加削減：丸めと支持管理（2026-10-15 JST）

後続のユーザー指定による実際の刻み変更は[50Hz固定更新](physics-rice-fixed50-progress.md)へ。この文書の比較は変更前の64Hzのまま。

**限界とは言えなかった。整数丸めの同値carry算術と、支持の重複管理走査を削る二案を採用した。** 最終の親版との直接比較は平均21.491→14.580ms／22.279→18.511ms。予算超過81→48/128Tickで、安定64Hzはまだ未達。[契約](../spec/physics-rice-next-v1.md)／[再現patch・入口](../prototypes/physics-rice-next/README.md)／[集計JSON](../prototypes/physics-rice-next/results.json)。

親`faebe1972dd61c66096984fd9ee7cd3eb207d5a0`の通常216 C#／7設定から開始した。三候補の単独比較、丸めだけに対する併用版の比較、最終親版との比較を各8processのOFF→ON→ON→OFFで実行し、別の支持診断4processを加えた計44reportを保持。全て元二W09のwarmを維持し、warm32→元入力再Load→measured32、各自Replay32／Load16、全Save gzip、29統計・公開work42／17／7、独立499,500pair＋鍋／床oracleが一致した。仕事量の許容差は追加していない。同じ二軌跡の繰り返しであり、独立多数sceneではない。

SDK10.0.401／.NET10.0.12、Debian13 managed、Xeon8573C／AVX2、cgroup4CPU。primaryは`CollectTimings=false`の直接型付きStep(bool)外時計。dt1024raw＝1/64秒、予算15.625ms、侵入production0.25mm／oracle0.2501mm・repair32・escape0、既存JIT指定9method、PGO／GC／affinityを維持した。Build・engineは直列。観測版の時間を速度利益へ使わない。

## 1. 共通Q16丸めのcarry算術：採用

`GrainScalar.Round`のデータ依存条件式を、`floor=value>>16`、`r=value&65535`、`carry=(r+32767+(floor&1))>>16`、`floor+carry`へ置換した。`r<32768`ならcarry0、超えるなら1、half tieではfloorの奇数時だけ1となり、負値のfloorでも同じ偶数丸めになる。

floorは`[-2^47,2^47−1]`、carry分子は`[32767,98303]`なので加算は安全。最終和もInt64内であり、呼出側のchecked積／Dot部分和は元の位置に残した。float・近似逆数・精度緩和は使わない。変更範囲は全grain modeの共通Roundで、一般RigidWorldやFix64の算術までは変更していない。

| ms／Tick、基準→carry | first | second |
| --- | ---: | ---: |
| mean | 16.993717→13.815865 | 19.215238→14.544470 |
| median | 13.721048→11.626200 | 17.565660→12.997651 |
| p95 | 36.311641→25.933489 | 38.290605→26.942477 |
| max | 58.583878→28.551640 | 45.534520→27.817742 |
| 15.625ms超過 | 24→22/64 | 37→18/64 |

同じconsumer sourceの二DLL比較で平均18.70%／24.31%減。BigIntegerの符号・絶対値から導く独立丸め参照で、全65,536 remainder×正負偶奇・Int64両端を覆う6floor＋4端の393,220case、呼出側overflow3caseが合格した。最初のwarm Stepは基準first204.298／200.030ms→carry183.177／187.886ms、second208.211／199.803ms→182.335／182.497ms。このStepはWorld生成やアプリ起動全体の費用ではない。

## 2. sparse支持pass末尾のrank union：採用

従来はBodyの最初の速度変更時にincident列を歩いて後方rankをCurrentへseedし、pass末尾で同じBodyのincident列を再走査してNextを作っていた。最初の走査中にrank unionを集め、末尾はそのunionを一度列挙して世代確認する形へ変更した。

既に消費した`adaptiveSupportRosterSeeds`をscratchへ再利用し、追加配列0。receiptを無効化・消費して既存seedを読み終えた後にactive prefixだけclearする。Current seed順、UnsafeのNext seed、checked世代更新、canonical solve順、最終Next集合と公開SupportSeedsを維持した。例外でもpass-activeをfinallyで閉じる。

同一DLLのprivate flagによる単独比較はmean17.979654→17.266075ms／18.979576→18.708179ms（3.97%／1.43%減）、medianも両窓改善。first p95は36.233713→36.298907msへ微増、secondは37.851483→36.262727msだった。一次計測にはhot loopの診断callと診断専用引数評価を含めない。7counterのStep入口resetは残り、その費用をゼロとは扱わない。

別のaudit製品だけPhysicsのcompile symbolで診断を有効化し、同じsource・数値・公開workを確認した。末尾の旧linked訪問10,091.3125／9,199.84375回/Tickに対し、union列挙は7,414.375／6,678.75回。世代確認の重複2,676.9375／2,521.09375回、26.53%／27.40%を省いた。最初のincident走査は残る。これは管理上の世代確認の削減であり、公開SupportRowChecksやsolve回数を27%減らしたという意味ではない。

Primary／Auditのfocusedは各113caseが合格。16graph×6call、137rankの4pass、63／64・127／128境界、重複と後半reseed、receipt、A側更新後のB側checked世代overflow、resetを確認した。既存full-row oracle16graph／96callも合格。実Stepの2受理後の公開拒否保持は通るが、その拒否中のunion到達はAuditでfalse、Primaryでは未計数のnull。到達を確認したprivate partial failureと区別し、同じ拒否Step内に新経路が実行されたとは主張しない。

丸めだけの版に対する、default-ON併用版の**二DLL**比較でもmean17.321718→15.476951ms／18.897897→16.579365ms、median15.791171→13.760734ms／14.343172→13.853346ms、p95と予算超過も改善した。そのため両者を併用した。単独比較の率を足して合成利益にしていない。

## 3. packed Morton sort：見送り

既存30bit Morton keyとBody IDをUInt64へpackし、delegate comparerを使わず数値sortする試作。全key計算と旧uint列書込みを元順で終えてからsortし、key→Bodyの厳密順を保った。順序／tree／leafの30case、centroid／range／quantize積overflow3case、全8reportの保存・数値・公開workは一致した。overflow fixtureは非zeroの部分更新prefixまで実証したものではなく、順序保持はsource reviewと併せて確認した。

1Tickあたり1build／1,000key。mean18.073369→29.302821ms／22.950430→21.594037ms、超過26→48/64／45→48/64で全体の安定利益はなかった。これだけでpacked sort自体の恒常費が62%高いとは断定しない。OFFにも専用UInt64配列8,000B payload（1,000粒）があり、そのメモリ費を同DLL切替では比較できない。通常版へ残さない。

## 最終の親版との直接比較

併用版と親の数値版を、同じfeature切替なしconsumer sourceの二DLL・独立ABBAで比較した。最終通常sourceはこの計測済み併用snapshotと全byte一致する。

| ms／Tick、親→最終 | first | second |
| --- | ---: | ---: |
| mean | 21.490721→14.580164 | 22.279283→18.510620 |
| median | 18.692939→12.301140 | 19.292664→15.311061 |
| p95 | 41.263295→28.024946 | 46.844467→36.519641 |
| 15.625ms超過 | 39→19/64 | 42→29/64 |

この対照で平均32.16%／16.92%減、両窓のmedian／p95／超過も改善した。ただし**48/128Tickが予算超過**し、second平均も予算外。安定64Hz達成とはしない。丸め単独の13.82／14.54msとは別時間帯・製品のため絶対値を横並びにして退行や追加改善を計算しない。全比較の増減を保持した限定結果であり、一般的な同率改善の保証ではない。

丸め単独と最終版のそれぞれで、fresh旧CCD64球／CachedContacts64capsule×16Tickを親製品と比較し、全最終Save・各Tick29統計・各自Replay16／Load16が一致した。採用版の丸め393,220＋overflow3と支持113も再確認した。44reportの測定GC0、allocation平均292／284bytes、cgroup throttling増分0。今回新traceは採っておらず、尾の原因をJITやGCへ断定しない。

## 保存・次の制約

最終通常219 C#／7設定（新規は支持helperと二つのfocused partial）、比較用併用版220／8、runtime実compile196。初稿Morton focusedのprivate型参照CS0246×4、支持focusedの変数名衝突CS0136×2は凍結原本を保持し、fixtureだけv2へ修正して**同じ数値DLL**を再利用した。最終各Buildは警告0／error0。全9snapshotを保存patchから全byte再構成した。

source／製品hash・commands・全Save gzip・失敗を含む原本はignored `artifacts/physics-rice-next-cloud-20261015/`、private source／製品は`/workspace/.cache/llmge-rice-next-20261015/`。SDK／cache／tool／DLL／測定原本をpushへ含めず、Actionsをskipする。

今回、演算・管理の同値変形だけでも改善余地があった。残る密集接触の逐次依存や時間分割、局所時計・静止判定・競合しない行の並列化は別の設計余地であり、その効果・品質はこの工程では検証していない。prepared成分がほぼ全粒で繋がる既観測から、単純なisland分割だけでは十分ではない。次の対象は変更後の内訳を計測して選ぶ。Windows描画／GPU／他CPU・ISA／NativeAOT／一般World／長期64Hzは未確認。
