# 柔らかい肉の自由切断サンプルと60FPS実測

2026-10-10。`codex/venison-butchery`。[起動と操作](../src/Samples.SoftMeat/README.md)／[限定契約](../spec/soft-meat-sample-v1.md)。皮・骨・調理に先立ち、CPUの肉塊をつかみ、有限の刃で浅く切開し、横断して分離し、別の位置で再切断する操作を制作する。engine／Shaderの変更はない。

## 最終制作と判定

最小Sampleを実装した。左dragで肉をつかんで変形、右dragで任意の画面位置を切り進め、Shiftで浅い切開、中dragで視点と次の切断方向を変えられる。横断すると分離し、分離した片も柔らかさを保って再grab・再切断できる。受理した切断ではgrabを解除する。Rで初期状態へ戻す。

適合する全plane refinementと有限patchの分離を分け、共有面とcrack tipの接続を修正した。実1080pのつかみ→浅切り→完全切断→再切断→断片の再grabを確認し、旧版の大きい三角形の裂けを解消した。CPU27確認passed、最終Build警告0／error0。600frameの実録画は[GIF](../artifacts/soft-meat/soft-meat-delivery.gif)、原本PNGは `artifacts/soft-meat/visual-delivery/captures`。60Hz待機で記録した40画像を960×540・250ms間隔に符号化した10秒のsimulation録画で、録画runの費用をFPS判定へ使わない。

**このPCで常時60FPSは未達。** 最終製品を600frame（10秒）warmupし、60Hz待機ありで1,800frame（30秒）測定した。内部Profiler／PNG Captureなし。Intel Core i7-13620H、RTX 4070 Laptop GPU、Windows CoreCLR、producer1920×1080／表示窓1440×810、FIFO・3 Present contexts。GPU clock、driver、機械全体のtimer設定を変更していない。別Engine／Unity描画processを終了済みで確認し、通常desktop／Codexの負荷を残す条件で測った。

| 最終測定区間 | 件数 | 処理中央値 | p95 | 最大 | 16.67ms超過 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 全frame | 1,800 | 7.791ms | 13.711ms | 30.058ms | 41 |
| 刃を操作しているframe | 960 | 8.032ms | 15.040ms | 30.058ms | 35（3.65%） |
| 実際にtopologyを更新したframe | 114 | 10.196ms | 18.679ms | 28.366ms | 11 |

全frame開始間隔の平均は16.6570ms（60.0347回/秒）、p95は17.0719ms、最大30.0598ms。完全な29個の1秒窓は59〜61frame開始。待機が遅れを後から取り戻すので、平均60を各frameのdeadline達成と同一視しない。frame開始とPresent retirementの観測であり、physical scanoutの60FPS認証ではない。

切断中のstage中央値はCut .322ms／Physics 2.471ms／Mesh .058ms／Draw 3.672ms／Present返信 .636ms。最大frame1005は新材料なしの命令で、Cut22.939ms、Physics4.062ms、Draw2.569ms、Present返信.406ms。超過35件で最も長いstageはCut17件、Physics5件、Mesh4件、Draw9件。Draw wallはCPU upload／GPU待機等も含むので、Shaderだけを原因としない。次の性能作業は切断候補・接続検査の費用と、CPU体積更新／Mesh upload・Draw待機を個別に短縮すること。

測定3cycleは114回の受理切断、最大540node／1432tet、3片。最小体積比.550003、最大strain.350225、Step3600適用／拒否0。`FinalTopology`は適合true、未対応内部face／非多様体face／境界tag不一致／非多様体表面edgeの4件数すべて0。全2,400frameのPresent retirement、通常画像readback0、producer／consumerのLive0・AllocationBytes0を確認した。

主原本は `artifacts/soft-meat/benchmark-delivery/{report.json,frames.jsonl,cuts.json,stage-analysis.json,manifest.json}`。最終Product SHA256は `276437b070ade6191b431663df2e4aca17a83d38747901b2f42b79262bbffe5e`、DLL一式と一致するSample Sourceは `artifacts/soft-meat/products/delivery` に凍結した。主測定と実録画は同製品／同最終state hash。直前の `benchmark-60hz-final` は960切断frame中68超過だった。後の変更は入力窓と診断入力ログであり、同CPU coreのrun間ばらつきを速度改善の比較へ読み替えない。NativeAOT／SDK／他Targetや無制限の細分化を認証していない。node1500／tet2000／受理切断64回の上限を保ち、上限を超える操作は旧状態を保持する。

## 初期版で見つかった問題と保持した証拠

- `artifacts/soft-meat/visual-v1`は数値発散。終端9,831tet／3,832node、最小signed体積比−3,755.86、最大strain47.62。有限値だけを確認する判定では不足した。録画runなのでFPSの比較値に使わない。
- v2／v3は同じworld planeをmaterial planeへ固定し、上限、signed体積・ひずみguard、rollback数を追加。CPU21確認passed、600frameのgrab→partial→full→recut→regrabは3片、rollback0になった。
- **実画面ではv2／v3を未受理。** 隣接したtetの一方だけを細分化し、次のbatchが別IDの交点を作るため、共有面が一致しない。局所体積が正でも表面が三角のひだや裂けになる。`visual-v2/captures/frame-0038.png`と`visual-v3/captures/frame-0038.png`を原本として保持した。finite・mass・片数だけを表面品質の合格へ読み替えない。

## v3の性能原本

測定PCはIntel Core i7-13620H（16 logical processors）、RTX 4070 Laptop GPU（8,188MiB）、driver610.78。Windows CoreCLR、固定.NET 10.0.401。GPU clock／driver／電源設定を変更していない。別のEngine／Unity描画processがないことをCIMで確認した。通常desktop／Codexの負荷は残っている。

producer1920×1080、表示窓1440×810、FIFO、3 Present contexts。600frame warmup後に7,200frameを無待機の固定負荷で観測した。1frameごとに120Hzを2step、600frameごとに新しい肉塊へ戻し、つかみ変形→浅い切開→横断切断→別位置の再切断→断片の再grabを繰り返す。主測定ではPNG Captureと内部Profilerを無効にした。

| v3の測定区間 | 件数 | 中央値 | p95 | 最大 | 16.67ms超過 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 全frameの処理 | 7,200 | 5.973ms | 10.135ms | 30.986ms | 226 |
| 刃を操作しているframe | 3,840 | 6.001ms | 10.178ms | 30.986ms | 117 |
| 実際にtopologyを更新したframe | 276 | 6.073ms | 11.245ms | 20.438ms | 10 |

この版は**常時60FPS未達**。平均の提出frame間隔は6.246ms（約160件/秒）だが、全frameが16.67ms以内ではない。提出／retirementの観測を物理scanoutの160FPS認証にはしない。主測定は肉の入力、cut、solve、品質検査、表面生成、GPU Draw／共有copy、別processのPresent返信を含み、frame間隔には観測bufferとlogも含む。

最大frame3733ではcut0.0457ms、physics0.4489ms、Draw2.2014ms、Present返信28.2726ms。別runの内部Profilerでは、consumerのframe607でcopyのdraw-fence待ち21.4055ms、Acquire0.0259ms、QueuePresent0.0432msを確認した。Shaderだけを原因と断定しない。1ms Windows timerを両processで要求する独立probeでも超過は残ったため、その要求は既定へ採用していない。

v3全7,800frameのPresent retirementを観測し、producer／consumerともLive0・AllocationBytes0、通常画像readback0、主測定のStep14,400／rollback0を確認した。**これは表面品質の合格ではない。**

原本は `artifacts/soft-meat/benchmark-v3/{report.json,frames.jsonl,cuts.json,manifest.json}`、追加診断は `diagnostic-v3`／`profile-v3`、timer比較は `timer-probe-v3`。主製品hashは `464a37517e15ec2e48dc2c4a7ce857719cf5f917ae1bbccdabaff74ee7fbf02f`。DLL一式とSample Sourceを `products/v3` に凍結し、後発Sourceから区別する。録画・Profilerの測定値を主測定へ混ぜない。

## 接続修正

v4では、同planeの面を隣接tetまで一致させるrefinementと、刃が通った有限patchを分離する操作を分けた。Tag0内部面の隣接、外側／断面の境界、表面辺の接続数も検査へ追加した。v4の実録画は適合true・3片・rollback0だが、初回60Hz測定は960切断frame中100超過でstrict60未達。その製品とsourceは `products/v4`、原本は `benchmark-v4`／`visual-v4` に保持する。

最終Hostは入力edgeの順番を最大64件queueで保ち、右解放時の切断を次の押下より先に処理する。左右buttonの座標を混用せず、同じ親子窓間のfocus移動で浅切り指定を消去しない。`FrameRow`のgrab／断面数とcutの刃depthを観測可能にした。途中Hostの製品／原本も `products/v5`／`benchmark-final` に保持し、最終製品の証拠へ読み替えない。

実入力窓の検査では、WM_MOUSEMOVEごとのSetCapture再取得が自分のcapture-lossを起こし、gestureを消す問題を確認した。Down時のみ取得し、同じ親子窓間の移動を取消対象から外した。修正後の `native-input-capture-fixed` は浅切り.10m／1片、grabと変形、同frameに来る3edgeから2回の切断／2→3片、取消、reset、正常回収とrollback0を確認した。ただし浅切り後に変形し、近くの別planeで深切りした操作は `CUT_TINY_ELEMENT_OLD_STATE_HELD` により保持された。変形後の反復切断が任意の位置で必ず成立する保証にはしない。拒否原本は `native-input-final`／`native-input-focus`／`native-input-capture-fixed` に残す。`native-input-delivery` は前景喪失で後続の自動入力を止め、正常回収した原本を保持する。これらのCapture／入力検査はFPS主測定へ含めない。

最終製品の `native-input-individual/native-input-checks.json` は実WndProc→入力queue→Hostを通る10項目すべてpassed。自分で起動した前景consumerだけへDPI対応の座標で入力し、左grabの91frame保持と変形・解放、親窓のShiftから画像窓へ移った浅切り.10m、つかみ変形後の深切り.60m／2片、同frameの右解放→再押下→再解放による2切断／2→3片、取消で追加切断なし、R reset、Cの実画像6枚、物理Step拒否0、正常終了・資源回収を確認した。浅切り・深切り・高速再切断はそれぞれ新しい肉塊へresetして検査した。これは各機能と入力順序の確認であり、上記の浅切り→変形→近接別planeでの深切り拒否が解消したという結果ではない。最終製品と同じhashの実入力原本・manifestを残し、診断Captureや初回切断を含むこのrunの時間をFPS評価へ使わない。
