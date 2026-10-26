# 球形米の局所Coverage更新と探索並列化

2026-10-13のCloud米の追加検証：[NativeAOT・固定予測基準・保存幅hintの結果](physics-rice-frame-aot-progress.md)／[契約](../spec/physics-rice-frame-aot-v1.md)。4方式・全32runの品質と自己Replay／Loadは合格。NativeAOTは速度利益未確認、固定予測基準はbox走査約16〜21%省略だが対象時間の改善不安定、保存幅二案は失敗削減と成功substeps増加が相殺するため通常採用見送り。[再構成patch](../prototypes/physics-rice-frame-aot-candidates/README.md)と全原本を保持。通常214C#／7設定は32567b2（数値b528705）と同一、64Hz未達。次は木query削減と局所時間分割・静止判定・接触block。以下は各時点の履歴。

2026-10-13。[試験契約](../spec/physics-rice-local-parallel-v1.md)。基準b528705から局所更新統合と独立探索並列化を別snapshotで実装・検証した。保存・再開・品質は一致したが、代表あおり窓の時間利益を確認できず、**両案の通常採用を見送る**。並列結果bufferを48→16bytesへ縮めたv2も試した。凍結製品／全測定と[再構成できるpatch](../prototypes/physics-rice-local-parallel-candidates/README.md)を保持し、通常compiled source214／設定7は基準と同一である。

## 基準・測定条件

基準`b5287053ee3133e4eee0569f1ff731534ef7358a`の全214 C#／7設定が前工程の凍結sourceと一致することを確認して私有再buildした。前日製品のhashや時間へ付け替えない。候補はいずれも216 C#／7設定、Core数値source／保存／既存公開work定義を変更しない。SDK10.0.401／CoreCLR10.0.12／Linux x64／Xeon Platinum8573C／Release managed／通常TieredCompilation・PGO・GC・affinity、IsAotCompatible解析を有効のまま全Build警告0／error0。hostのEnvironment.ProcessorCount=4、allowed CPUs0–4、cgroup cpu.max=400000/100000。

二W09入力はTick128／warm5363、Tick256／warm5412の元bytes、dt1024raw（1/64秒）。SHAは`b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`／`cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。各runは同processの独立ALCで先行順を交替し、dry warm32→元serialized warmを再Load→measured32、あおりrelative0、profile=true、非trace。Save／reflection／work／JSON／double品質oracleはStep時計外、phaseは重なるため加算しない。50Hzへdtを変えた試験ではなく、15.625ms予算を維持する。

同DLL対照→local→parallel2→parallel4の順を保持した。v2はv1で観測したbuffer交通量／初回Step割当を減らした新sourceの追加試験で、同候補を成功するまで再測定したものではない。変更無しの繰返しを選別せず、全run・悪化・初期化費を記録する。短窓は別時刻・別processのbaseline平均にも大きな変動があり、窓を跨ぐ大小から利益を算出しない。

## 同DLL対照

| 比較／窓 | mean ms | median ms | p95 ms | max ms | 15.625ms超過（各32） |
| --- | ---: | ---: | ---: | ---: | ---: |
| control-first | 20.127388→21.342539 | 15.798137→15.022891 | 54.552025→76.139557 | 62.380086→87.255199 | 16→15 |
| control-second | 20.451323→18.827985 | 17.228853→16.426887 | 38.445226→35.163494 | 40.609872→36.112586 | 18→18 |

baseline側に対するmean差は+6.04%／−7.94%、CurrentDiscoveryも4.014632→4.343521ms／3.616435→3.261478ms。harness-v2、worker1／pool無しの有界対照で、ばらつきの上限や将来の安定性を証明する値ではない。候補はconstructor失敗時のpool所有を改善したharness-v3、compact候補はsetup計測を追加したv4を使う。旧controlのsource／DLL／reportは保存し、どのharnessでも既存exact検証を緩めない。

## 局所更新統合：見送り

成功post-solve Coverageから次の局所Future更新まで、固定位置／origin／dtのreceiptに速度snapshot・合計・shift／commonを保持する。既存normal／tangent成功書込hookでdirty Bodyを記録する。全速度成分±floor(Int64Max/Count)なら旧ascending checked prefix sumの非overflowを保証し、Int128差分合計から同じtoward-zero commonを作る。範囲外は元走査。common同一の場合だけ昇順dirty集合のbox／pendingを再計算し、common変更時は全Bodyへ戻す。gravity／restore／advance／dt／Begin／単独pending／直接caller／拒否／終了で失効する。

追加固定payloadは28×Count＋8×ceil(Count/64)、1,000粒で28,128bytes（配列header別）。同じpost-solveループで速度snapshotを作り、既採用Coverage→Current/Future pending共有を維持する。既存logical workは同じで、実Body訪問はprivate診断へ分ける。

| 比較／窓 | mean ms | median ms | p95 ms | max ms | 15.625ms超過（各32） |
| --- | ---: | ---: | ---: | ---: | ---: |
| local-first | 15.592895→15.675665 | 12.715931→12.650116 | 35.769743→36.067888 | 51.282628→37.306601 | 9→9 |
| local-second | 17.125934→17.253099 | 15.163622→16.150205 | 33.398340→33.173247 | 34.405478→34.391155 | 15→17 |

| 1Tick平均のprivate診断 | 初回 | 二回目 |
| --- | ---: | ---: |
| ReceiptCalls | 0.968750 | 0.812500 |
| LocalCalls（common同一） | 0.062500 | 0 |
| CommonFallbackCalls | 0.906250 | 0.812500 |
| BoxBodies | 2609.812500 | 2812.500000 |
| SkippedBodies | 46.437500 | 0 |
| VelocityBodies | 2100.218750 | 2370.125000 |

common変更はreceipt再利用の約93.55%／100%。box省略は46.44Body/Tick／0に留まり、snapshot／hook／bitmap管理の費用が残る。CoverageUpdateは1.041668→1.101759ms／1.010624→0.958452msと混在、全Stepmeanは両窓微増、二回目超過15→17/32。candidateは26/64予算超過、割当292／284bytesは基準同量・GC0。短窓の微差を確定退行率と扱わないが、この窓で採用に足る処理・時間利益はない。

v1 focused47caseは成功。reviewで不足した境界をfixtureだけ強化したlocal-v2はproduction全sourceをv1へbyte一致させたまま、57case／Failures0を通過した。untouched pending実変更2、same-dt／common不変で先行dirty Bodyのpending・domain書込後に次Body product overflow1、独立BigInteger／元full scratch・counter比較を含む。実Stepのlate拒否3＋注入overflow拒否1はSave／統計／Timing／公開3work保持、外部再試行1はcold Loadと一致。内部subdivision retryの制御注入は未認定で、失効経路のsourceレビューと区別する。v2を新しい性能runへ付け替えず、v1の時間を保持する。

## 独立探索並列化：v1／v2とも見送り

Current discoveryのdelta／axis／平方／FutureImpactだけを2／4粗rangeで計算する。完了後のallowance・negative proof・counter・例外・Find／warm／Append／SetActiveは旧roster／queue順で反映し、Velocity solve・Coverage木query・FutureRowsは並列化しない。未失効negativeはworkerもskip。閾値1,024候補、worker1／小roster／旧CCDはserial。caller-owned Core JobSchedulerを製品ALCごとに作り全Loadへ注入、同製品の逐次実行worldで共有、全laneComplete後に次phaseへ進み、Replay／Load後にDisposeする。Worldの正式公開Jobs API／保存設定を追加した通常featureではなく、私有設定の候補である。

v1は48byte結果×65,536＝3,145,728bytes。元bytes再Loadでderived bufferがcoldとなるためmeasured先頭Stepでlazy確保し、最初のcaller割当3,150,200／3,151,664bytes、32平均約100KB/Tickに出る。先頭を除いた31Tickのw2 Current診断も3.439792→3.733955ms／2.652288→2.890536msと悪化しており、cold割当だけを原因と断定しない。この31Tickは補助診断であり、32Tickの公式mean／超過を置換しない。

v2はFailure参照＋flagsの16byte cell＝1,048,576bytes。deltaを同じ不変入力からcaller再計算し、axisNearの安全な平方はAppendが必要な時だけ再算出する。scratch／graphを全Loadの設定時に事前準備するのでその費用はStep外へ移る。clock外setupは各report8calls、caller合計8,394,184bytes（w2）／8,396,616bytes（w4）、2.32–2.92ms合計で、pool作成と通常Loadを含めず費用を消したとも言わない。Coreの各dispatch snapshot／Run割当・同期は残る。

| 比較／窓 | mean ms | median ms | p95 ms | max ms | 15.625ms超過（各32） |
| --- | ---: | ---: | ---: | ---: | ---: |
| parallel-w2-first | 21.242338→21.388299 | 17.336526→18.169548 | 45.937402→33.538101 | 53.998103→84.400134 | 19→21 |
| parallel-w2-second | 16.834181→16.955706 | 15.804752→15.874949 | 32.181231→33.397528 | 33.609829→33.952369 | 16→17 |
| parallel-w4-first | 15.997441→16.304094 | 12.912277→13.330493 | 32.185498→33.993969 | 58.706057→59.629774 | 9→9 |
| parallel-w4-second | 29.647766→31.305817 | 26.358975→27.485303 | 75.044837→79.909253 | 77.571569→93.542912 | 26→27 |
| parallel-v2-w2-first | 15.214256→15.773487 | 12.799160→12.743170 | 32.746697→32.615471 | 36.835693→41.427932 | 9→12 |
| parallel-v2-w2-second | 17.397130→17.971681 | 15.944363→16.434632 | 32.040954→35.185096 | 38.239352→37.541573 | 16→18 |
| parallel-v2-w4-first | 20.900340→21.011661 | 17.065266→17.404069 | 38.859493→51.928649 | 84.332456→88.272793 | 19→19 |
| parallel-v2-w4-second | 18.832837→19.373143 | 15.781654→17.314056 | 34.462740→36.427319 | 76.149251→76.242577 | 17→19 |

| 比較／窓 | CurrentDiscovery ms | process CPU ms | caller allocation bytes/Tick | process allocation bytes/Tick |
| --- | ---: | ---: | ---: | ---: |
| parallel-w2-first | 3.881707→4.729944 | 25.211369→25.225051 | 292.000000→99852.750000 | 572.000000→100201.000000 |
| parallel-w2-second | 2.736753→3.005047 | 20.279212→21.063488 | 284.000000→100074.750000 | 564.000000→100434.750000 |
| parallel-w4-first | 3.186894→3.440550 | 18.995699→21.165860 | 292.000000→100253.750000 | 572.000000→100602.000000 |
| parallel-w4-second | 5.104545→6.539036 | 33.159737→37.267672 | 284.000000→100548.250000 | 564.000000→100909.000000 |
| parallel-v2-w2-first | 2.969124→3.343882 | 19.127354→18.861028 | 292.000000→1534.000000 | 572.750000→1881.500000 |
| parallel-v2-w2-second | 2.943420→3.356304 | 20.457030→22.428634 | 284.000000→1756.000000 | 564.750000→2116.000000 |
| parallel-v2-w4-first | 4.344032→4.674798 | 26.235428→26.166880 | 370.500000→1925.500000 | 805.000000→2273.000000 |
| parallel-v2-w4-second | 3.134294→3.487487 | 22.819382→24.098236 | 415.750000→2220.000000 | 850.250000→2580.750000 |

v1／v2の2／4worker全8窓でCurrentDiscoveryが悪化（約7.6–28.1%）。v2の全Stepmeanも4窓全て微増、new予算超過30/64（w2）／38/64（w4）。初期化費を移しbufferを縮めても採用利益は確認できず、両版を見送る。process CPUには一部低下もあり全差を特定kernelへ帰属しない。

measured dispatch平均1.6875／2、predicate15,907.28125／18,270.6875/Tick、fallback0。w2 batches3.375／4、w4 batches6.75／8。v2 caller割当1,534–2,220bytes/Tick、process割当1,881.5–2,580.75bytes/Tick。v2-w4の基準側もcaller370.5／415.75bytesへ変動した値を保持する。全runの測定GC0。process allocationはGC.GetTotalAllocatedBytes preciseでworkerとSample等の近接bookkeepingも含み、caller allocationや純Step割当と同じ量ではない。Linux clock_gettime ID2のprocess CPUは全process threadと近接clock・背景JITを含み、ID3 caller CPUはworkerを含まない。いずれもwall-time予算の代わりにしない。parallel全8比較のcgroup増分throttled0だが、全比較・validationを囲むcgroup診断でありStepごとのCPU専有を証明しない。

v1 focusedはsuccess9／overflow2／dispatch5／lifecycle7、v2は12／2／5／10、いずれもFailures0。1／2／4workerのdense・retained・queue、閾値fallback、二lane checked firstfailure／prefix部分書込、drain／retry、不正／missing／mismatch／disposed pool・worker再帰拒否を確認。v2はprepared storageがSave・public workを書かない経路も確認する。分類は重複し得るので合算しない。合法mapping/frontierのchecked失敗がscopeで、内部mapping自体を壊した人工入力はCore JobExecutionExceptionになり得る。未消費failure cellは次dispatch又はworld回収まで残る。この限定を一般の失敗全ての旧prefix認証へ拡張しない。

## 保存・品質と原本

12report全てpassed、各warm32／measured32の全Save byte／29統計が二ALC間で一致。測定JSONの全Adaptive42／Coverage17／Geometry7と品質を独立全field照合した。各製品のReplay32／途中Load16suffixは保存・統計・全公開workに一致し、元W09 warmの保持・roundtripも確認した。追加private診断はcache性能の値であり、途中Loadと同一でなければいけない公開workに混ぜない。独立double全pair／鍋・床の品質を各Tickで確認し、0.25mm／32repairのproduction boundと既oracle閾値を維持した。旧CCD全窓／fresh160／Windows描画／GPU／NativeAOT／他CPU／正式Jobs API／長期64Hzを今回へ反復・合算しない。

原本はignored `artifacts/physics-rice-local-parallel-cloud-20261013/`。conditions／run-order、全source・product・harness manifest、正確なcommands／Build／focused／comparison／cgroup、verification-summary／source-patch-verificationを保持する。製品とsourceは `/workspace/.cache/llmge-rice-local-parallel-20261013/<name>/source`／`product`。local-v2はfixtureのみ差分、parallel-v2は実装＋fixture差分であり、Core sourceの同一性をDLL hash同一性へ読み替えない。

| 製品 | Physics SHA-256 | Core SHA-256 | RiceProbe SHA-256 |
| --- | --- | --- | --- |
| baseline | `5a5596a92be5b2812de59c8f6583b587c7904dd71018d914d5b9e2217a4fb727` | `0dfc049bd3fe8253e0e929aeb2206e6d7db2c8a28f7a483ac5ecefc6a7c32753` | `3fd312036825700e4e1780ef299ddea1ac9852efa99bbd1ab49abed4bc2759e9` |
| local | `dd1789d9c3bab97cb3d809bf3f0dfb0c10f67341bdb3ff44f488a66f29b22874` | `e72eaf95ad69fa00d93c6cf43f7004d9cae494a7590db4045256ca6753cd1ef2` | `7db1b2e67465aeebbca36b1ba1ee3b9ca5ae51423a118dde825abe094323a271` |
| local-v2 | `08438fa7d473df40317cc201d6f3a2c468887495fbe6a144629024bd4a7f49f9` | `b591a019c6ab5403835397cdb6eff59868c8786996ceedc2d052388aed93553b` | `f546f7f47fb7dd6e64201281734644cb1376e8e7dd27d7a8dc0df4bc8a3181e8` |
| parallel | `3052c10d7e8f4614e24fce0c63a8821386d3af823476bac6f164d9f04751ab87` | `2172ddb3234dda04b69109ae184158acaa92449dfd203d161eeffa2844379336` | `f00aa37e5a9a79f78c70e5faef50960882a1675ae4d40f7b84768a5707d6a09f` |
| parallel-v2 | `6aa79bb4379d80f9da17561153f92635a09e915662403f7f0265e5c63442c350` | `ce0e64e49f043fab5721bb0d49b3e50d559304bb643069fbc0c341c3a5dfdd79` | `27bef9ae839fd83fc39601616bc17fa07083214122d1ad33e1b134f07ec65983` |

| 比較harness | source SHA-256 | DLL SHA-256 |
| --- | --- | --- |
| harness-v2 | `e2b5ef260ad4694d8117cf46aa919ebdfa83350b78bac76c6fd276a1f9a7abcc` | `0daae50a9d1634eb9601eb1b0d440690291eda9906b8f204a850bfa5975bf433` |
| harness-v3 | `6793a0c1199f18da4ef6990b790b043c4495ca345e9fae735375050444b40ebf` | `b68a5f623770f2c13dc8bb885b3eda27227e654b1464710776be13a1125f0ed9` |
| harness-v4 | `8441e658320c06302cf463171c49fa8fad6f8c224bf697eb5f2d0ff3af55d684` | `1d3d98efa361c267d82b0857ca52fb6a63ef98e50040615d2767593230851d19` |

[patch README](../prototypes/physics-rice-local-parallel-candidates/README.md)の順で基準へ適用し、私有candidate全216source／7設定のbyte再構成を確認した。通常全214source／7設定は基準に一致する。commit後はpatch／文書と通常sourceのgit object一致を確認して既存PRへpushする。SDK／compiler package cache／DLL／測定原本は送信しない、Actionsはユーザー指示に従いskipする。

次はglobal commonが変わる度に全Bodyの丸め予測を更新する設計と、密集接触の逐次依存を再検討する。残る局所証明の統合案まで否定した検証ではない。今回のexact-cache／単純predicate分担を繰り返す利益は小さく、別solverの局所時間分割・接触block・Sleepは品質と自己再現／再開を維持する別工程として評価する。
