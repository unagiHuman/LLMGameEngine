# 球形米のNativeAOT・固定予測基準・保存幅hintの検証

2026-10-13のCloud米の[二接触支持block検証](physics-rice-contact-block-progress.md)／[契約](../spec/physics-rice-contact-block-v1.md)：双方unsafeのv1とsafe partnerへの先取りv2を同一DLL OFF／ONで比較。全18reportの品質・自己Replay／Loadと、blockを実行した拒否Stepの公開状態保持が合格。v2の支持チェックは約5.4〜5.5%減だが、全Step初回+4.8%／二回目−5.8%、両窓p95悪化で通常採用見送り。[再構成patch](../prototypes/physics-rice-contact-block-candidates/README.md)と失敗を含む全原本を保持。通常214C#／7設定は23e5f46（数値b528705）と同一、64Hz未達。次は局所時間分割・静止判定。以下は各時点の履歴。

2026-10-13。[試験契約](../spec/physics-rice-frame-aot-v1.md)／[候補と再構成手順](../prototypes/physics-rice-frame-aot-candidates/README.md)。NativeAOT、固定予測基準の局所Coverage、保存成功幅hint二方式を実装し、計32runを比較した。全方式の品質・自己Replay／途中Loadは合格したが、時間利益は安定せず、**通常採用は見送る**。固定予測基準はbox更新走査を約16〜21%削減できた候補として残す。通常214 C#／7設定は基準32567b2（数値sourceはb528705）と同一、64Hzは未達である。

## 基準と計測

基準`32567b2b612a50446553d9b3c59bdce8b705298c`の全214 C#／7設定を凍結。Core／Physicsを変更しない型付きRuntime Probeを追加したsnapshotは215 C#／8設定、実compile closureはCore7＋Physics186＋Runtime Probe1＝194 C#。固定frame・幅hintのRiceProbe付きsnapshotは216／7、型付き比較入口付きは217／8・実compile195である。manifestの全snapshot件数をcompile closureと混同しない。候補どうしを組み合わせた最終製品の測定ではない。

SDK10.0.401／.NET10.0.12／Linux x64／Xeon Platinum8573C／Release。CPU4、cgroup cpu.max=400000/100000。CoreCLRは通常Tier／PGO／GC／affinityを維持し、既採用6methodのAggressiveOptimizationも維持。Nativeは同じ数値sourceをNativeAOT＋`IlcInstructionSet=avx2`で実compileし、両方Avx2=trueを確認した。NativeのDynamicCodeSupported／Compiled=false、CoreCLRはtrue。AOT互換解析は有効のままで、成功製品のBuildは警告0／error0。

元W09入力はTick128／warm5363とTick256／warm5412、SHA `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`／`cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。dt1024raw＝1/64秒、15.625ms予算を維持する。各方式は別processの事前固定ABBA順、各blockでfirst→second。dry warm32→**元serialized warmを再Load**→measured32、relative0であおり、profile=true。型付きStep(bool)だけを計時し、Save・lossless圧縮trace・統計・double品質・JSONは時計外。自然GCは時計を囲む差分で観測し、強制GCは使わない。検証／圧縮は次Tickのcache／GCへ影響し得る。

従来の同process二ALC比較と異なる入口なので、前工程の時間をそのまま比較値へ流用しない。Native→fixed-frame→width-v1→width-v2の全結果を保持する。v2は新selectorの追加試験であり、有利な同候補再測定への付け替えではない。別processでも同製品a／bのSave／統計／公開workは一致するが、時間の外乱を除けるとは扱わない。

## NativeAOT：速度採用は見送り

GCCを正式対応linkerとして使用し、実ELF executableを生成した。CoreCLRを載せたDLLの別起動をNative結果と呼ばない。初回v1は入口の型名誤りでcompile失敗、v2はILLink TaskHostのlocal socket bindがsandboxで拒否され失敗した。両失敗log／sourceを保持。v3は既double oracleと同じquaternion再正規化を加え、ローカルIPCを許可した実行でpublish成功した。SDK／packageを通常repoへ入れず、全EngineのAOT配布受入へ拡張しない。

| run／窓 | mean ms | median ms | p95 ms | max ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| runtime-managed-a-first | 15.187580 | 12.372646 | 32.976253 | 35.814193 | 9 |
| runtime-managed-a-second | 25.505108 | 19.527967 | 63.840531 | 75.903834 | 24 |
| runtime-native-a-first | 35.242518 | 29.647833 | 89.347993 | 99.077293 | 32 |
| runtime-native-a-second | 16.512000 | 15.439103 | 28.858447 | 30.930014 | 16 |
| runtime-native-b-first | 31.418153 | 27.439114 | 63.573440 | 99.940379 | 28 |
| runtime-native-b-second | 30.299500 | 27.138421 | 64.737593 | 93.993958 | 26 |
| runtime-managed-b-first | 28.869041 | 21.493908 | 73.517595 | 123.108515 | 23 |
| runtime-managed-b-second | 28.397164 | 21.888866 | 52.892298 | 89.916623 | 26 |

firstのa＋b各64Tick平均22.028311→33.330336ms、second26.951136→23.405750ms。全128平均24.489723→28.368043ms（観測+15.84%）、超過82→102/128。Nativeの測定caller／process割当は219／213bytes/Tick、CoreCLR292／284、測定区間GCは全0。runtime由来のlayout／割当差を「同割当」と記載しない。

Managed firstのa→bはmean+90.08%、Native secondは+83.50%と同製品差も大きい。Native固有の退行率は断定できないが、今回の速度採用根拠はなく、JITを無くしても最大約99.94msと64Hz未達は残る。JITが尾の全原因だったとは言えない。

Native／CoreCLR間と各runtime自身a／bの8cross、warm32＋measured32の512行で**Save全byte・29統計・全公開Adaptive42／Coverage17／Geometry7が完全一致**。品質辞書も独立比較で一致し、各実行は自己Replay32／Load16suffixを厳密比較した。

## 固定予測基準の局所更新：走査削減を確認、通常採用は保留

前案の「現commonと同じ時だけ局所更新」を改め、位置／origin／dtが同じ成功post-solve区間で最初のuniform common／shiftを固定する。uniform referenceの移動はpair相対軌道で相殺され、既存の整数丸めpadding＋8がendpointの差を覆う。共通平均が変わる度に全Bodyへ戻らず、normal／tangent成功書込hookのdirty Bodyだけpending／boxを更新する。丸め式自体、solve順・guard・repair32・0.25mm・保存形式は維持するが、候補とproof/workの結果は変わり得る新algorithmである。

全速度成分±floor(Int64Max/Count)を満たさない時は元checked平均走査へ戻す。初回成功の全pending準備が完了するまでreceiptを出さない。partial更新前に失効し、checked box／refit／query全成功時だけ再発行。gravity／restore／advance／Begin／dt／単独pending／失敗／終了で失効する。flag falseは旧Coverage数値本体へ委譲。追加payload28×Count＋8×ceil(Count/64)＝1,000粒で28,128bytes、header別。全Loadでprivate prepareを時計外に呼ぶため、準備費が無料になったという意味ではない。

| run／窓 | mean ms | median ms | p95 ms | max ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| fixed-baseline-a-first | 17.138649 | 13.995212 | 33.062549 | 58.788997 | 13 |
| fixed-baseline-a-second | 26.335165 | 19.467529 | 95.721343 | 120.597196 | 21 |
| fixed-frame-a-first | 14.724785 | 12.194017 | 30.646674 | 35.536675 | 8 |
| fixed-frame-a-second | 16.818382 | 15.037978 | 30.281036 | 37.133336 | 14 |
| fixed-frame-b-first | 15.549884 | 11.895519 | 31.436352 | 56.897191 | 9 |
| fixed-frame-b-second | 16.765743 | 14.910292 | 30.244885 | 33.441112 | 15 |
| fixed-baseline-b-first | 15.675105 | 12.433922 | 31.531315 | 56.207043 | 8 |
| fixed-baseline-b-second | 17.414016 | 16.642193 | 31.995805 | 36.249346 | 17 |

first各64Tick平均16.406877→15.137335ms（観測−7.74%）、second21.874591→16.792062ms（−23.23%）。全128平均19.140734→15.964698ms、超過59→46/128、caller／process割当292／284bytesは基準同量、測定GC0。ただしbaseline-a-secondのtick12／13が120.597／95.721ms、baseline-bでは19.292／18.181ms。この2Tickだけでa-second観測短縮の約59.8%を占め、全体−16.59%を確定利益とは扱わない。b比較ではmean改善first0.80%／second3.72%に留まる。

| 対象phaseの平均ms | a-first | a-second | b-first | b-second |
| --- | ---: | ---: | ---: | ---: |
| CoverageUpdate | 1.079925→1.105394 | 2.113201→0.982559 | 1.072911→1.065970 | 1.030318→1.035097 |
| CoverageTreeQuery（上記と重なる） | 0.972878→1.023424 | 2.058130→0.907175 | 0.972117→0.967957 | 0.937183→0.938455 |

対象phaseは大外れのa-second以外では小差又は微増。box走査を削っても木queryの費用とreceipt管理が残り、安定した時間利益を証明できないため通常採用を保留する。

| private診断（1Tick平均） | first | second |
| --- | ---: | ---: |
| ReceiptCalls／LocalCalls | 0.968750／0.968750 | 0.812500／0.812500 |
| RangeFallbackCalls | 0 | 0 |
| VelocityBodies | 2100.218750 | 2370.125000 |
| BoxBodies | 2100.218750 | 2370.062500 |
| SkippedBodies | 556.031250 | 442.437500 |
| BoxBodies＋SkippedBodiesに対する省略率 | 20.93% | 15.73% |

別の計時無しtyped toolから同じ凍結DLLをLoadし32Tick診断。全Save SHA・29統計・42／17／7workが実測候補に一致した。private診断をSave／再開一致が必要な正式public workへ追加せず、時間runへ付け替えない。receipt31/31・26/26が局所経路に入り、前案のcommon変更fallback約94〜100%はこの窓で解消した。ただし全粒処理全体を21%減らした値ではない。

focused6549 case、独立BigInteger丸め境界1620／expiry bound4860、controller36／局所reuse12／fallback13／partial overflow1／実Step拒否4／外部retry1、Failures0。分類は重複し得るため合算しない。位置変更のmanual Begin／invalidateを含み、内部subdivision retryの専用制御注入・一般scene品質を認証しない。

Baseline↔Frame全Save byteと品質はこの二窓で完全一致、Geometry7も同一。ただしmeasured32の29統計はfirst4／second3Tick、全public workはfirst26／second23Tickに相違がある。新algorithmの診断差を消さずcrossに記録し、旧方式との統計一致を合格条件にしなかった。同Frame a／bと各自己Replay32／Load16はSave全byte・29統計・全public42／17／7が厳密一致する。保存一致は他入力でも旧軌道が必ず一致する証明ではない。

## 保存成功幅hint：二方式とも見送り

clock0の初期coarse幅だけを保存済みwarm stepから選ぶ。v1は`stepRaw*128`で一段grow、v2は`stepRaw*64`で直前成功幅そのもの。最低S/32、coarseへclamp、warm無し／非法step／旧CCD／flag falseは元selector。決定入力はW09に保存済みなので非保存cacheに依存せず、全Loadでprivate policyを再設定する。後段の元guard／refinement／rollback／32repairは維持する。末尾の成功幅は最大安全幅ではないので、Retry削減だけで採用しない。

元基準32Tickのsaved step分布はfirst1024:25／512:5／256:2、second1024:20／512:10／256:2。v1は512でcoarseへ戻り利益場面が少ないため、同幅を使うv2を独立source・全ABBAで追加検証した。

| run／窓 | mean ms | median ms | p95 ms | max ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| width-baseline-a-first | 21.109144 | 16.342962 | 44.895367 | 56.874143 | 18 |
| width-baseline-a-second | 29.017799 | 21.097907 | 73.292981 | 167.398497 | 24 |
| width-hint-a-first | 25.354260 | 25.321582 | 58.716100 | 64.017164 | 19 |
| width-hint-a-second | 22.531737 | 17.687795 | 41.619428 | 58.270720 | 18 |
| width-hint-b-first | 28.204199 | 23.124083 | 49.844502 | 65.663415 | 25 |
| width-hint-b-second | 30.889047 | 28.037402 | 67.335550 | 73.364571 | 26 |
| width-baseline-b-first | 38.125525 | 34.438402 | 80.605705 | 91.009615 | 27 |
| width-baseline-b-second | 37.294970 | 31.544958 | 65.298536 | 116.483346 | 30 |

| run／窓 | mean ms | median ms | p95 ms | max ms | 15.625ms超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| width-v2-baseline-a-first | 15.159096 | 12.193149 | 31.086505 | 46.552969 | 9 |
| width-v2-baseline-a-second | 16.583617 | 14.666886 | 30.766230 | 34.229688 | 15 |
| width-v2-hint-a-first | 15.754415 | 13.912578 | 23.399897 | 34.408036 | 9 |
| width-v2-hint-a-second | 15.594686 | 14.219960 | 24.656876 | 32.068821 | 9 |
| width-v2-hint-b-first | 16.804800 | 14.168343 | 28.140817 | 34.441741 | 13 |
| width-v2-hint-b-second | 16.588784 | 14.552095 | 32.820356 | 32.966653 | 14 |
| width-v2-baseline-b-first | 15.356648 | 12.453805 | 33.835671 | 38.869306 | 9 |
| width-v2-baseline-b-second | 16.617048 | 14.819303 | 30.618201 | 33.440167 | 14 |

| 1Tick平均の実処理 | 基準first→v1→v2 | 基準second→v1→v2 |
| --- | ---: | ---: |
| Substeps | 1.375→1.4375→2.3125 | 1.53125→1.53125→2.1875 |
| SegmentRetries | 0.3125→0.3125→0.09375 | 0.46875→0.40625→0.09375 |
| VelocitySolves | 21714.9375→22209.09375→26427.7500 | 24716.90625→24067.53125→25484.34375 |
| BodyIntegrations | 1375→1437.5→2312.5 | 1531.25→1531.25→2187.5 |

v1平均はfirst29.617334→26.779229ms／second33.156385→26.710392ms、超過99→88/128。ただし基準a→bがfirst21.109→38.126ms／second29.018→37.295msと変動、first-a比較は21.109→25.354ms悪化。処理量にも一貫した削減はなく、全体率を確定利益としない。

v2平均はfirst15.257872→16.279607ms（+6.70%）／second16.600332→16.091735ms（−3.06%）、超過47→45/128。失敗分割は大幅に減るが、成功SubstepsとBodyIntegrationsはfirst約68.2%／second約42.9%増、VelocitySolvesも増加する。割当v1は286／292bytes、v2は280／272、両版測定GC0。失敗を避けるだけで全計算量を減らせるとは限らず、二方式とも通常採用しない。

両版それぞれ36selector／5codec、合法savedStep64のsynthetic seedでReplay3／Load3、late accepted prefix2／反復拒否3／external recovery1、Failures0。v1初回width8192・dt128、v2 width4096・dt64。synthetic seedのqualityをW09全窓の時間根拠に混ぜない。旧方式とのSave／統計／work差は記録する一方、各版a／bと自己Replay32／Load16は全Save29／public42・17・7を厳密比較して合格した。

## 品質・保存・原本

32report（measured1024Tick、各warm32）、全passed。各Tickで独立doubleの全499,500pair／鍋・床、production0.25mm／32repairと既oracle閾値0.2501mmを維持し、escape0。Native／固定frame／幅v1の測定最大pairはfirst0.246759895mm／second0.246422311mm、bowl0.230203144／0.208592738、floor0。幅v2の最大pair0.239242174／0.236358835、bowl0.155632756／0.167685676、floor0。qualityが通ることと同じ物理軌道を保証することを区別する。

原本はignored `artifacts/physics-rice-frame-aot-cloud-20261013/`。全source／product manifest、入力hash、正確なrestore／build／run command、失敗log、各ABBA order、32report／lossless warm・measured full Save trace、cross32、focused／診断、aggregate／verification-summary／source-patch-verificationを保持する。凍結sourceと製品は `/workspace/.cache/llmge-rice-frame-aot-20261013/<name>/source`／`managed-product`／`aot-product`又は`product`。

| 実測型付き製品 | Physics SHA-256 | Runtime Probe DLL SHA-256 |
| --- | --- | --- |
| runtime-v3 | `648fc4fbd9d760ace5f58a57bcb98af15f120938fdbb61c09f3eab22f9d9a3e7` | `5e5c8fc49f21a0f4a443dfd4ed553a54947f6c60118423dba13303a6922667ed` |
| frame-runtime | `072e673304f506dfdacaa0a2ae9af466f23a3f3d817152bfe487bb42e9ef21b9` | `dae32abf6bb95dc10553ebe6e2b114ab57746e108ce085432d7a883acbf35c0c` |
| width-runtime | `ae2e17ebc964f55d5ebbff0762627623a9cf411ef36d5967efd6b6b362336778` | `9666631bbc9801883d5d0fd681244f453b012efaa7c490bdde32275f3acbcf27` |
| width-v2-runtime | `c5afe37d931b62cacaa70112efeed9e031adc65de7f9f982254218169dc6de84` | `4713d9766793d64359604c1ad68596cf759f8c19e97bfe9ce6cf5424db47dc21` |

Native ELF SHA-256は`5c9d8e73ae37b614940694a71672085c5fcadddbc4e072fa8a1817af267b14ee`。Core sourceは全snapshotで同一だが私有path等を含むBuildのDLL hashは異なるため、source同一をDLL同一と読み替えない。測定後にも全source／config／製品hashを照合し、7候補snapshotをpatchから全byte再構成できた。 自分で作成した再build可能な中間11folderだけ237,189,542bytes削除し、全凍結source／製品／raw traceと共有SDK／package cacheは保持した。通常214／7は基準と一致する。SDK／NuGet cache／DLL／測定原本はpushせず、Actionsはユーザー指示に従いskipする。

Windows描画／GPU／他CPU・ISA／全Engine NativeAOT／fresh160・旧CCDの今回全窓／長期64Hzは未確認。前工程の成功済み結果を今回へ付け替えない。次の別solver候補は、常時全体走査を避ける局所時間分割、静止判定、接触blockとする。新たな状態・時間分割の意味を導入するので、品質とSave／再開の契約を先に定める。fixed-frameについては木queryの走査自体を減らす案が次の対象であり、今回のbox省略やpredicate並列を再測定するだけの改善とは区別する。
