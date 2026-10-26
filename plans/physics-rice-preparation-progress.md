# 球形米の現在接触・行準備の削減

2026-10-11のCloud米予測共有：[最新進捗](physics-rice-current-prediction-progress.md)／[契約](../spec/physics-rice-current-prediction-v1.md)。成功Coverageの予測を同じ試行の直後のCurrentDiscoveryへ共有し、初回54,000／二回目64,000Body分の再計算を省略。追加配列なしで丸め・checked順・候補／反復・warm／保存を維持し、全Save／29統計・既存work、各自Replay32／Load16の新Current2項、focused26＋Future16、旧CCD・fresh160再開／拒否保持が一致した。平均18.978→18.876ms／21.382→20.737msだが両窓p95・最大が悪化し、33/64Tickが15.625ms超過で64Hz未達。旧同一DLL対照約15.8%差も保持し全体速度利益は未確定。次は支持の全Body速度比較・copyを変更Bodyへ絞る案。Linux managed CPUの限定結果で、製品hash・原本は専用進捗へ。以下は前工程の履歴。

2026-10-11。[契約](../spec/physics-rice-preparation-v1.md)／[前工程の共通物理への反映](physics-engine-feedback-progress.md)。現在接触探索とnormal／摩擦／支持行の重複準備を削減する。

## 実装

現在接触discoveryのendpoint allowanceは同call内の成功済みchecked加算だけを共有する。入口で全valid flagを消し、元の遅延評価とA→B短絡を保つ。接触判定の距離平方はAppendのbasis選択の後、元のRoot位置で再利用する。Future／guard、別dt、試行を跨ぐgeometryの判定は省略しない。

normal massは旧Dot／denominatorのchecked評価後、normがS±32の場合だけ厳密整数式で求め、範囲外は元の除算へ戻す。摩擦2軸は成功済み線形速度差を共有し、t0の更新をt1の評価より先に保つ。rowサイズ88bytesとPrepared／GapEpoch／frictionPreparedの寿命を維持する。

支持グラフはslot endpointとcanonical rankを別に扱い、同trialの局所追加では新slotだけ隣接chainへ入れる。全active rank・dirty／unsafe／velocity世代の走査と昇順solveは維持する。Begin／全行準備／cold支持cache／dt変更で失効し、int世代wrapではmembershipをclearする。cutoffのdyadic divisorは同callで共有する。

追加scratch payloadは1,000粒でallowance9KB、32,768slotのmembership128KiB。snapshot・公開既定solver・候補順・品質0.25mm／最大32repairは変えない。新7診断をaccepted TickのAdaptive workへ追加し、normal実fast初回準備数だけをprivate cache診断へ分ける。既存logical workは維持する。SupportGraphRowsはsparse支持のgraph／rank登録でのactive走査数（denseでは0）、新Build／Reuseはedge準備量を表す。

## 比較条件

基準は凍結`9bc2267f93c469144bbd3c03f20721dd779e5d2c`、`/tmp/llmge-rice-preparation-baseline/product`。Physics SHA `7d811d2ce2d4ab04d44963c7edfafd838867a8535da02b4b30213126c7d027bc`、Core `c982d3cca5b14a4a11d6da8dd0abac4096c52f4f05202f3bcfc8c18979ef3774`。原本は新しい`artifacts/physics-rice-preparation-cloud-20261011/`へ保存する。

SDK10.0.401／CoreCLR10.0.12／Release Linux x64／worker1。同process独立ALCの旧新交互呼出、dry warm32後に元snapshotを再Loadし、あおりから32Tickを測る。Step時計外のSave・統計・oracle・reflection・自己確認は含めず、通常PGO／GC・affinityを維持する。phaseは内訳が重なるため全てを足してTotalとしない。Windows描画／GPU／NativeAOT／SDK／他CPU・worker／長期64Hzは対象外。

W09初回入力はTick128／warm5,363／dt1,024raw、SHA `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`。二回目はTick256／warm5,412、SHA `cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。前工程と同じserialized warmを保持し、solver変換をしない。

## 主要確認と測定

対象Buildは警告0／error0、AOT互換解析を維持したmanaged製品。最初のBuildはProbeの`pair.GetType().GetField`にIL2075が3件出たため、既知nested typeをliteralから取得しDAM注釈付きpropertyへ置き換えた。productionは変更していない。失敗の`build.log`／`stage1-source-manifest.json`と成功の`final-build.log`を別に保持する。

focused `--preparation-fixtures`は成功。normal149caseは独立BigIntegerによるS±32全値／範囲外・ゼロ分母・checked overflow・Prepared bypassを比較する。例外後の保持は反射refのcopy-backだけに頼らず、実normal配列でも3case確認した。allowance6case、距離平方10case（実Recheckのhit／miss含む）、摩擦のt0→t1例外・mutation4caseが一致した。

支持は既存16graph／96callの旧full-scan参照と、cutoff6,920case（fallback1,750／overflow362）を通過。新2graph／19callでrank0／64／末尾の3局所挿入、dt変更、全行準備、Begin、世代wrapとincident chain・rankの一致を確認した。旧SphereRowsのapply227case／filter137行（eligible76）も一致する。失敗一覧は空で、scratchだけの検査によるSave・受理統計・公開workの保持も確認する。

初回`w09-first`はwarm32／measured32の全Save・29統計が一致したが、candidateの途中Load16suffixで新設NormalMassFastRowsだけが3,793→4,220へ変わり失敗した。既存Prepared cacheはsnapshotに含まれず、cold Loadで実準備数が増えるためで、数値・保存・既存workの差ではない。この未公開項を公開recordから外してprivate cache診断へ移した。比較の全公開work照合を緩めず、同じcold入力からのReplayではprivate値も照合する。初回失敗report・source／製品manifestと`/tmp/llmge-rice-preparation-initial/product`を保持し、修正後の結果を別directoryへ保存する。

最終stage2は対象RiceProbe・比較Probeとも警告0／error0。final focused fixtureも上記全caseを通過した。W09二窓と旧CCD一窓はそれぞれwarm32／measured32の全Save・整数29統計が旧新一致。測定各32Tickの既存Adaptive29field／Coverage／Geometry workと品質が全項一致した。新側の公開Adaptiveは36fieldで、各自Replay32／Load16suffixでは新7fieldも含め全公開workが一致する。private normal実準備数は同じcold入力からのReplayでも一致し、途中Loadには含めない。

W09独立全pair oracleは各窓15,984,000pairを検査し、最大米間0.246759895／0.246422311mm、鍋0.230203144／0.208592738mm、床0、escape0。旧CCDのW08入力SHA `3510f73bd4ee1316ed294a10ffe494749704f6489df0fdb52c28f2f77412f115`もserialized warm保持で比較し、米間0.247919288mm／鍋0.155982284mm、床0、escape0。旧CCDの新Adaptive workは全0のまま。

fresh1,000粒→160TickはReplay16／Load32suffix／negative・copy・拒否保持を通過し、最終Saveは前工程と同じ`a2197b36943c82338d923a4ebd17cc0d9715500d71d82f60f78764194275f874`。位置統計最大米間0.247345mm／鍋0.240479mm、escape0。32Tickごとと末尾の独立oracle最大米間0.239407mm／鍋0.165138mmを、全160Tickの独立double検査へ拡張しない。

## 重複計算の削減量

次表は最終measured32Tickの合計。normalだけprivate実準備診断で、他は公開workである。

| 処理量 | 初回あおり | 二回目あおり |
| --- | ---: | ---: |
| allowance checked加算の実評価 | 21,996 | 31,992 |
| allowance checked加算の再利用 | 222,633 | 327,950 |
| 距離平方の再利用 | 87,169 | 83,279 |
| normal除算を厳密整数式へ置換 | 143,000 | 148,071 |
| 摩擦2軸の線形速度差再利用 | 136,307 | 178,910 |
| 支持topology edgeの構築 | 142,948 | 118,123 |
| 支持topology edgeの再利用 | 15,685 | 14,637 |
| 支持cutoff divisorの共有 | 271,945 | 323,473 |

allowance加算の91.01%／91.11%を回避し、sparse graph準備の9.89%／11.03%で既存edgeを再利用した。必要なCurrent pair recheckや全active rank／dirty／seed走査は省略していない。graphの構築＋再利用合計158,633／132,760は、旧SupportGraphRowsと一致する。divisor共有数を除算削減率と混同しない。

## 全Step時間と残る負荷

CPUはIntel Xeon Platinum 8573C。同host・同条件の最終非trace窓である。

| 窓 | 平均ms 旧→新 | 中央値ms 旧→新 | p95ms 旧→新 | 最大ms 旧→新 | 15.625ms超過 旧→新 |
| --- | --- | --- | --- | --- | --- |
| W09初回あおり | 18.933430→18.185685 | 14.621576→14.321983 | 54.939360→40.603300 | 69.156507→68.223007 | 12→12/32 |
| W09二回目あおり | 21.001192→20.503972 | 18.990359→18.019357 | 36.778438→37.785141 | 37.079809→39.198765 | 20→19/32 |
| 旧CCD初回あおり | 32.812197→33.035149 | 28.492777→28.236556 | 74.279581→75.415043 | 74.459262→77.100944 | 31→31/32 |

W09平均は3.95%／2.37%短縮したが、二回目p95・最大と旧CCD平均は悪化した。新W09の31/64Tickが予算超過し、64Hzは未達。以前の同一DLL対照約15.8%差と今回の増減を保持し、全体の速度利益は未確定とする。速度の良い値を探す再測定は行っていない。

呼出thread CPU平均はW09初回18.929502→18.191296ms、二回目21.003011→20.508319ms、旧CCD32.812506→33.036765ms。平均割当はそれぞれ292／284／6,090bytes同量、全測定GC0。追加scratchはWorld生成／Load時にStep時計外で確保するので、Tick平均割当が同じことを追加メモリ0とはしない。

| phase平均ms | 初回 旧→新 | 二回目 旧→新 |
| --- | --- | --- |
| CurrentDiscovery | 3.915936→3.436937 | 3.734815→3.741531 |
| ContactRows | 1.516056→1.422953 | 1.785407→1.757882 |
| Velocity | 4.244547→4.169694 | 4.738557→4.770379 |
| CandidateCoverage | 3.758842→3.693255 | 3.841289→3.783197 |
| FinalRepair | 0.527682→0.527782 | 2.205649→1.697261 |

二回目平均の短縮は未変更FinalRepair側にも大きく出ており、準備再利用の確定効果とは解釈しない。現在探索とVelocityは引き続き大きい。既存のnormal係数／tangent軸はDirection等が同じなら既にPreparedを保持するため、次に単純なcacheを重ねない。次候補はCurrentDiscoveryのwarm drift／FutureImpactで必要な位置・速度依存を分けることと、支持のrank／dirty／seed走査の統合。失効条件・最初のchecked例外・候補順を証明した小変更に分ける。Native／GPUへの移行や品質・反復予算の緩和で達成扱いにしない。

## 最終製品と再現

最終測定製品は`/tmp/llmge-rice-preparation-stage2/product`。Physics SHA `314a5afdd7392e63245c7eee2b7606d7451915f96a8c5d4b30699164091f135b`、Core `d2fa001b221c1c315e8eab2457d15a0d0b401f3588c0a791d65169d0ff845f69`、RiceProbe `f87407074b9a4bf5a68d93ad2d217d11f953f6ed803a22b3380641e7aa6846a2`。比較Probeは`/tmp/llmge-rice-preparation-harness/product`、SHA `f209f3c88412b350483c0732c18493169de23172cb96c8c6499c6524731d57cc`。

`final-source-manifest.json`はunique206 C#（Core7／Physics183／RiceProbe15／比較1）と6設定を固定し、`final-product-manifest.json`へ最終製品を結ぶ。Core7数値sourceは基準と同じで、private BuildによるDLL SHA変化をCore数値変更とはしない。測定後は対象sourceを変えず、commitと照合する。tracked lock・global.jsonは変更していない。

原本の`final-preparation-fixtures/`／`final-w09-first/`／`w09-second/`／`ccd-first/`／`fresh-160/`と`integration-summary.json`が最終結果。最終Saveは初回a2197、二回目`1dc6a69c97fddef86acfcbc3997405d013389790b73c490d42a82741b9f8e41e`、旧CCD`894b3a3a358b997dcc311718eb2130a1eae0688db173812e732ca1e1dd5ecd19`で旧新一致する。失敗Buildと初回比較を残し、初回製品の数字を最終製品へ付け替えない。ソース・Probe・文書を既存PRへpushし、CPUの限定確認として引き継ぐ。
