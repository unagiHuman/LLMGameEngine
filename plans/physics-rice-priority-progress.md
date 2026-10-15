# 残留負荷3候補の比較結果（2026-10-15 JST）

続く未検証候補の結果は[丸めと支持管理の追加削減](physics-rice-next-progress.md)へ。

**JIT対象を3関数追加する変更だけを採用した。両端証明予算と法線分類共有は見送る。64Hzは未達。** [事前契約](../spec/physics-rice-priority-v1.md)／[再構成patch・入口](../prototypes/physics-rice-priority/README.md)／[集計JSON](../prototypes/physics-rice-priority/results.json)。親`46ff73ced2307af1cbd245b2b25b7a8d13c2c118`の通常216 C#／7設定から開始し、最終通常版の差は3属性だけ。ファイル数・設定・数値演算・保存形式・公開APIは同じ。

各候補を優先順に、独立processのOFF→ON→ON→OFF、各元入力2回ずつの8reportで比較した。元二W09のwarmを保持し、warm32→元入力再Load→measured32、各自Replay32／Load16suffix、全Save gzipと独立499,500pair＋鍋／床oracleを時計外で確認。primaryは`CollectTimings=false`、直接型付きStep(bool)の外時計。最初のwarm Stepとwarm32合計も別記録した。最初のStepはアプリ起動／World生成の全費用ではない。

SDK10.0.401／.NET10.0.12、Debian13 managed、Xeon8573C／AVX2、cgroup4CPU。dt1024raw＝1/64秒、予算15.625ms、侵入production0.25mm／oracle0.2501mm、repair32、escape0を維持。global tiering／PGO／GC／affinityは変えず、Buildとengineは直列。前回のprofile=true通常版33.86／22.97msや、別時間帯の計時OFF値から今回の改善率を計算しない。

## 1. 対象関数の先行最適化：採用

前回新traceでOSRを記録した`PreparePersistentContactsWithCoveragePrediction`、`BuildSphereGridPairsSimd`、`EnumerateSphereSweepBounds`に`AggressiveOptimization`を追加した。既存6指定から子関数へは伝播しないため、合計9指定となる。属性はcompile時metadataなので、同じconsumer sourceの基準／候補2製品を比較し、3属性以外のsource・7設定一致を確認した。同DLLのbool切替ではない。

| ms／Tick、OFF→ON | first | second |
| --- | ---: | ---: |
| mean | 23.801829→19.213089 | 26.570753→21.888741 |
| median | 19.850525→15.130367 | 21.037476→18.644394 |
| p95 | 53.185060→39.615467 | 59.023514→39.636950 |
| max | 94.095246→63.125187 | 89.130782→54.061423 |
| 15.625ms超過 | 42→31/64 | 48→43/64 |

このABBAで平均19.28%／17.62%短縮し、両入力のmedian／p95／最大／超過も改善した。ONでも**74/128Tickが予算超過**。限定した二軌跡での結果であり、全sceneの同率改善や長期64Hz達成ではない。測定allocation292／284bytesとGC0は同じ。

初回Step費用は増えた。firstのOFF2本202.013／222.651ms、ON307.948／230.122ms。secondはOFF206.645／280.157ms、ON480.356／292.066ms。warm32合計の平均はfirst1149.096→1210.442ms、second1596.665→1606.328ms。指定methodの同期最適化compileとdynamic PGO等を使えなくなる影響があり、無料化ではない。起動時の待ちと長期PGOの効果は別の課題として残す。

正確な候補Physics／Core DLLを参照する別consumerで二traceを追加した。各112start／112end、eventsLost0、未対応marker0。対象3関数の測定中main-thread JIT区間は両入力とも0件。全methodでは5／6測定窓にJIT区間が残り、GC区間重なりは0。測定内sampleは508／586件で、sampleをmsと扱わない。traceの絶対時間や過去のJIT区間を期待短縮量として引かない。traceも全Save・29統計・公開workと自己Replay／Loadが一致した。

Current予測fixture26＋Future16、grid SIMDのmask260／rounding18／roster17／capacity5／refusal2が合格。旧CCDは同じ基準／候補製品のfresh64粒×16Tick、全最終Save・各Tick29統計・各自Replay16／Load16が一致。最終通常216 C#／7設定は計測済みJIT snapshotと全byte一致し、別の最終全Step再計測は追加していない。

## 2. 分離証明の両端残余予算：見送り

Currentだけを対象に、成功した位置clock／pending／mappingのreceiptを持つ呼出し内で、warm優先後のCertifyを代替した。旧expiry総和と元witnessを保持し、残余`R=EA+EB−CA−CB−2`からpendingを確保して両端へ再配分する。Int128で純粋事前確認を終えてから両expiryを書き、低下する側を含め双方のminimumを既存dense fold／sparse再構築へ渡す。domain外は旧処理。新配列0、Future／Guardへの直接共有は実装していない。11個のprivate診断を含む同DLLのflag OFF／ONで比較した。

| OFF→ON | first | second |
| --- | ---: | ---: |
| mean ms | 19.165323→18.164079 | 20.058852→20.233958 |
| p95 ms | 38.324554→43.884804 | 38.819727→39.387086 |
| 予算超過 | 26→25/64 | 41→38/64 |
| 再配分成立／Tick | 371.46875 | 555.78125 |
| PairRechecks／Tick | 15911.53125→15957.84375 | 18274.5625→18337.125 |
| GuardPairVisits／Tick | 14302.5→14396.625 | 15991.8125→16138.125 |

成立はdense369.469／554.156、sparse2／1.625件、総和invariant failure0。平方根を省いても、古いwitnessの余裕を使い続けるため、fresh再認証より期限が短くなる場合がある。実際に後のpair／guard訪問が増え、全体の安定利益はなかった。first平均約5.22%減だがp95悪化、second平均約0.87%増。

全8reportは独立品質・自己Replay／Loadが合格し、OFF／ONの全warm・measured Save byteも一致した。ただし`PairTests`6387.90625→6388.09375／8979.0625→8979.1875、`ManifoldRefreshes`5358.03125→5358.21875／5386.34375→5386.46875が変化し、事前契約にも不合格。計測前に仕事量として明示した`SeparationProofReuses`とAdaptive18項以外は許容していない。結果を見て許容範囲を追加せず、旧counterを模造する補正も入れていない。

focusedの純算術59、state20、実Current3、lifecycle2、旧overflow2は合格し、Currentで新処理2件に到達した。実Step拒否fixture v1は鍋外の床配置がescape0へ抵触したため、v2はその1行だけを鍋内へ修正し、**同じ数値DLL**を再利用してfocused consumerだけを再Buildした。品質・自己Replay4／Load2・3拒否の公開状態保持と回復は通ったが、同じ拒否Step内の新処理到達は0で3件不合格。未確認のまま残し、成功するまで場面を追加しない。v1／v2両原本を保存した。

## 3. 法線の単位長分類共有：見送り

normal rowの既存paddingへbool1個を置き、従来Dot→denominator→inverse massが全て成功した後だけ`norm∈[S−4,S+4]`のpositive certificateを保存した。guardでPrepared・同Direction・positiveが揃うとDotを省き、それ以外は元のchecked Dotへ戻る。Direction／pair-wall種別変更は既存row resetで失効。行88B・配列payloadは同じ。private hit／checkを数える同DLLのflag比較で、実producer→guard利用も確認した。

| OFF→ON | first | second |
| --- | ---: | ---: |
| mean ms | 17.848810→17.799840 | 19.358080→19.418214 |
| median ms | 13.611822→13.839707 | 17.747172→17.634322 |
| p95 ms | 38.035887→37.053055 | 36.884968→37.427780 |
| 予算超過 | 24→23/64 | 36→40/64 |
| 実hit／norm check | 985.9375／1275.1875 | 796.15625／1043.09375 |

実hitは77.32%／76.33%だが、対象はnorm Dotだけ。平均差−0.049／＋0.060ms（−0.27%／＋0.31%）で安定利益はない。8reportの全Save・29統計・公開work42／17／7、自己Replay／Loadと品質は一致。default／単位範囲端／generic mass／divide0／Dot・denominator overflow／flagOFF／方向・kind変更／Load／行サイズのfocused34caseは合格。成功classified rowとconsumerの接続は実MotionFitsのhitで確認した。行証明・追加分岐と書込みの費用を含む今回の実装を通常版へ残さない。

## 記録と限界

全26report（比較24＋trace2）の品質・自己Replay32／Load16と全Save byteを保持。JIT／normは公開統計・workも全一致、proofの不一致は別に記録した。比較24runの測定GC0、cgroup throttling増分0。候補ごとに実行時刻と製品が異なるため、各表の同候補OFF／ONの範囲で判断する。normの17.80msを最終通常版の速度とは呼ばない。

通常source216／設定7、比較snapshot217／8、proof219／8、norm218／8。runtime実compileは基準／JIT／norm195、proof196。Buildは警告0／error0。原二W09は前回と同じSHAで、source／製品hashと全commands、比較失敗・fixture失敗を含む原本はignored `artifacts/physics-rice-priority-cloud-20261015/`、private source／製品は`/workspace/.cache/llmge-rice-priority-20261015/`へ保存した。最初のfreezeは通常manifestとruntime manifestの同名衝突で2回停止し、Build前に名前を分けた。SDK／tool／DLL／cache／測定原本をpushせず、Actionsをskipする。

次の大きな対象は、残る密集接触の支持／摩擦反復と、保守的な時間分割の依存構造。今回の小さなnorm証明や分離proofの単純再配分を全体短縮の本命としない。Windows描画／GPU／他CPU・ISA／NativeAOT／一般World／長期64Hzは未確認。
