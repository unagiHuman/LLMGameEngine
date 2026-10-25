# 球形米の現在探索への予測共有の進捗

2026-10-12の続工程は[支持の変更範囲と接線scratch](physics-rice-range-progress.md)。支持Body比較・Order→Support共有・接線112Bを採用し、位置cacheと木SIMD二案は見送った。最終52/64Tickが予算超過で64Hz未達。以下は本工程の凍結製品と測定条件の記録。

2026-10-11。[契約](../spec/physics-rice-current-prediction-v1.md)。明示SphereAdaptiveの成功Coverageから、同じ試行の直後のCurrentDiscoveryへ丸め済みmove由来のpendingを共有した。初回sweepと初期化済みdomainの両方を対象にする。追加配列・永続cacheなしで、平均速度の再加算と残差変位の再計算を省略する。

基準は凍結`ec6cb4d0e9bb067fe82cd1b9f42ad3e7ad8ef96a`。ソース編集前に前工程の製品を`/tmp/llmge-rice-current-prediction-baseline/product`へコピーし、DLL hashと206 C#／6設定のcommit一致を確認した。候補製品は下記stage1を固定し、同process独立ALC・Release Linux x64／SDK10.0.401／CoreCLR10.0.12／worker1で比較した。

原本はignoredの`artifacts/physics-rice-current-prediction-cloud-20261011/`。Build・focused・全比較はrootが逐次実行した。変更に関係しない一般World／全root／以前の全Adaptive・支持suiteは繰り返していない。

## 実装と失効

成功Coverageは、Body昇順checked速度和／Countのゼロ方向除算と、Q16最近接偶数丸め済み`(velocity-common)*dt`から既存pending列へManhattan＋8を書く。checked積の成功後のmoveは各成分±2^47なので、Manhattan＋8は追加overflowを作らない。全sweep／tree／domain queryの成功後だけローカルboolを返す。

Tickは同じdtと速度の直後の現在探索へ一度だけboolを渡す。元のMovementClocks処理を先に完了してからpendingを再利用する。候補順、clock、checked順、Future subset失効、normal／摩擦／支持のsolve順、warm・時間分割・0.25mm品質・32repair・W08／W09を維持した。失敗時の部分scratchは消費せず、再試行ごとにboolをfalseから作り直す。Load、異なる幅・速度、次Tickへ持ち越さない。

旧privateメソッドの名前・引数数はfalse wrapperで維持する。既存Future共有とCoverage15fieldの増分条件は変更しない。新CurrentPredictionReuseCalls／CurrentPredictionReuseBodiesは別2fieldで、既存規則に従い試行処理を累積しaccepted Tickで公開する。拒否時の公開workは最終受理値を保持する。

## 確認結果

managed Buildは警告0／error0、AOT互換解析を有効のまま維持した。focused `--current-prediction-fixtures`は成功。Current26caseは初回4／包含4／sparse拡張4／dense拡張4、refusal3、checked和・積overflow2、MovementClocks先行1、trial reset3、旧CCD1。独立BigIntegerのchecked／Q16丸め参照と元wrapperのtwinを比較し、pending、候補集合・順、clock、既存Coveragework、Save／統計を確認した。旧Future16caseとinitial／refusal fallbackも通過し、失敗一覧は空だった。

W09二窓と旧CCD一窓は各warm32→元入力へ再Load→measured32の全Save byte／整数29統計が旧新一致。測定32Tickの既存Adaptive36field、Coverage15field、Geometryworkと品質も全項一致した。各自Replay32／途中Load16suffixは新Current項を含むCoverage17fieldと全公開workが一致する。private normal実準備数は同じcold入力からのReplayで一致し、途中Loadには前工程どおり含めない。公開workのLoad検査は緩めていない。

W09入力は初回Tick128／warm5,363／dt1024、SHA `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`、二回目Tick256／warm5,412／dt1024、SHA `cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。旧CCDはW08入力SHA `3510f73bd4ee1316ed294a10ffe494749704f6489df0fdb52c28f2f77412f115`をsolver変換せず使った。

各窓の独立全pair oracleは15,984,000pairを検査。W09最大米間0.246759895／0.246422311mm、鍋0.230203144／0.208592738mm、床0、escape0。旧CCDも米間0.247919288mm／鍋0.155982284mm、床0、escape0で旧新一致した。

fresh1,000粒→160TickはReplay16／Load32suffix／negative・copy・拒否保持を通過。最終Saveは前工程と同じ`a2197b36943c82338d923a4ebd17cc0d9715500d71d82f60f78764194275f874`。統計の最大米間0.247345mm／鍋0.240479mm、escape0。32Tickごとと末尾の独立oracle最大米間0.239407mm／鍋0.165138mmを、全160Tickの独立double確認へ拡張しない。

## 重複計算と時間

measured32Tickで初回54call／54,000Body、二回目64call／64,000Bodyの現在探索用予測を共有した。速度平均のchecked加算と残差変位のQ16計算をそのBody数だけ省略し、Manhattan＋8自体はCoverageへ移す。旧CCDの新Current2項はともに0。候補・証明・支持・反復の既存workは全項同量である。

| 窓 | 平均ms 旧→新 | 中央値ms 旧→新 | p95ms 旧→新 | 最大ms 旧→新 | 15.625ms超過 旧→新 |
| --- | --- | --- | --- | --- | --- |
| W09初回あおり | 18.977788→18.876193 | 14.920435→14.402815 | 48.440769→53.517423 | 55.856593→68.518484 | 12→12/32 |
| W09二回目あおり | 21.382370→20.737228 | 19.772483→17.728630 | 37.856094→39.232550 | 38.478874→39.679995 | 19→21/32 |
| 旧CCD初回あおり | 33.213264→33.033331 | 29.471266→28.117905 | 56.575990→75.680859 | 74.108460→76.056818 | 32→32/32 |

W09平均は0.54%／3.02%短縮したが、p95・最大は両窓で悪化し、二回目の予算超過は19→21/32へ増えた。新W09は33/64Tickが予算超過で64Hz未達。旧CCDもp95・最大が悪化した。以前の同一DLL対照約15.8%差を保持し、この短窓から全体速度利益を確定しない。良い数字を探す再測定は行っていない。

| phase平均ms | 初回 旧→新 | 二回目 旧→新 |
| --- | --- | --- |
| CurrentDiscovery | 4.002182→3.859999 | 3.842957→3.711009 |
| CandidateCoverage | 3.748553→3.748307 | 3.886933→3.889780 |
| Velocity | 4.226242→4.221520 | 4.769120→4.810210 |
| Position | 0.401039→0.402499 | 1.826741→1.255551 |
| FinalRepair | 0.544514→0.546279 | 2.260693→1.671365 |

現在探索は両窓で約0.13～0.14ms短縮した。一方、二回目には未変更のFinalRepairでも約0.59msの短縮が出ている。全Stepの3.02%を今回の予測共有の確定効果とは解釈しない。phaseの内訳は重なりがあるため足し合わせない。支持の全Body速度比較・copy、接線行のscratch縮小、coverage-tree AABB比較のSIMD化は今回実装していない候補である。次は支持の変更Body集合を使う案を、checked世代更新と相殺・dense／sparse移行の寿命を保つ小変更で評価する。

呼出thread CPU平均はW09初回18.981728→18.878326ms、二回目21.377650→20.741222ms、旧CCD33.202398→33.035854ms。平均割当は初回292／二回目284／旧CCD6,090bytesで旧新同量、全測定GC0。追加配列はないが、新workの2項や分岐の管理費用は全Stepに含めている。

## 製品と再現

最終候補は`/tmp/llmge-rice-current-prediction-stage1/product`。Physics SHA `e16cede927dc9b52e8efc7deef3fd56549d4cf48125815a306dec075ba328af8`、Core `103c51a026a3ab95691124a37dee1921e597a620430f3dfaf8b142b34283ad66`、RiceProbe `a6234569190ce97bd73174200f210da2556164d0e75e30fa97bfedd2c57c486e`。比較Probeは前工程の`/tmp/llmge-rice-preparation-harness/product`、SHA `f209f3c88412b350483c0732c18493169de23172cb96c8c6499c6524731d57cc`を再利用し、比較コードは変更していない。

`final-source-manifest.json`はunique207 C#（Core7／Physics183／RiceProbe16／比較1）と6設定を固定し、`final-product-manifest.json`へ製品を結ぶ。Core7数値sourceは基準と同じで、私有BuildのDLL SHA差をCore数値変更とはしない。測定後も対象source／製品／入力は不変。tracked lockとglobal.jsonは変更していない。

`baseline-manifest.json`／`restore.log`／`build.log`、`current-prediction-fixtures/`／`w09-first/`／`w09-second/`／`ccd-first/`／`fresh-160/`、`integration-summary.json`と実行commandが原本。最終Saveは初回a2197、二回目`1dc6a69c97fddef86acfcbc3997405d013389790b73c490d42a82741b9f8e41e`、旧CCD`894b3a3a358b997dcc311718eb2130a1eae0688db173812e732ca1e1dd5ecd19`で旧新一致する。sourceとcommitの照合はcommit後の`committed-source-verification.json`へ記録する。

ソース・Probe・文書を既存PRへpushする。SDK・cache・DLL・測定原本は送信せず、GitHub Actionsはユーザー指示に従いskipする。Linux managed CPUの限定結果で、Windows描画／GPU／NativeAOT実行／SDK／他CPU・worker／長期64Hzは未認証である。
