# 柔らかい肉Sample：連続配列と既存JobScheduler

2026-10-10。`codex/venison-butchery`、開始commit `7c33013`。[公開契約](../spec/soft-meat-jobs-v1.md)／[Sample入口](../src/Samples.SoftMeat/README.md)／[前工程](soft-meat-slice-optimization-progress.md)。肉の数値状態を連続配列へ移し、分離した肉片を既存 `Engine.Core.Jobs.JobScheduler` で並列処理した。旧切断・たわみ・接触・静止結果を維持している。**このPCで切断から静止まで安定60FPSは未達**。物理単体は短縮したが、今回の描画込み比較では配列の逐次処理が最も速く、worker増加だけでは総時間が縮まらなかった。

## 実装と品質

- Position／Old／Velocity／Mass、tet頂点ID／rest逆行列／体積／lambdaを連続配列へ置いた。成功cutによるrevision変更時だけ不変情報を再構築する。切断のNode／Tet参照identityと旧 `Step(double)` CLR署名を保持し、借用pool付きoverloadを追加した。
- 頂点を共有するtetをcomponentへまとめる。単一塊は配列の逐次処理、分離後はcomponent全体をworkerへ配分し、各片の元tet相対順とdouble演算を保つ。片内部の拘束順は変更していない。
- 6反復それぞれの片Job→grab→床→現在の主肉AABB→slice接触を依存graphでつなぐ。4回のvolume barrierと接触も元順で行う。2片では19Job・一tick一Schedule／Complete。最大4batchでも31Jobで、既存上限1024を変更しない。
- Hostがpoolを一つ所有し、reset後も再利用する。join後にcanonical状態を公開する。失敗・caller interruption時はJobをdrainしてから配列を再利用する。切断・Inspect・surface・描画はJobと競合させない。
- Host／Checksの既定は2worker、`-Workers 1|2|4` で比較できる。2片のこのシナリオは4worker poolでも同時処理が最大2。EcsWorldへsystemを追加する方式ではなく、連続した数値データと既存worker poolを利用する。

120Hz・6反復・4barrier、解像度、係数、刃、切断予算、数値guard、静止判定は維持した。15mmのsliceは240nodes／840tetsから350／1000へ変わり、10回の成功cut、切離phase105、静止確認phase176が全方式で一致した。最大たわみ4.580457mm、最大剛体fit RMS 2.897526mm／最大誤差11.023157mm、最終傾斜89.863623°／厚さ方向高さ14.905252mm、床30接点、主肉proxy貫通0を維持した。

## CPU確認と棄却した候補

最初の候補は4頂点の依存waveを作り、小さなJobをまとめた。数値は一致したが、切断後173wave・最大幅11の多数小Jobと同期を使う方式では確保量とPhysics時間が増加した。切断中の2ticks/frame Physics中央値は旧版2.655〜2.813ms／配列逐次2.422〜2.662msに対し、2worker 6.679〜7.317ms、4worker 8.305〜9.051msへ悪化した。GPU主測定に進まず、component単位へ交換した。[v1凍結原本](../artifacts/soft-meat-jobs/core-source-v1/manifest.json)／[悪化したCPU二窓](../artifacts/soft-meat-jobs/timing-v1/timing.json)は保持する。

最終component-v2は各方式600frame warmup＋600frame測定、二窓目の順を逆にした。CPUのみ、GPU／描画なし。切断開始phase60〜静止確認176の117frame、2ticks/frameのPhysicsは次のとおり。

| 方式 | 一窓目中央値 | 二窓目中央値 | 一窓目p95 | 二窓目p95 |
|---|---:|---:|---:|---:|
| 旧Stage2 | 2.8547ms | 2.8550ms | 3.5726ms | 3.1200ms |
| 配列・1worker | 2.6852ms | 2.6793ms | 3.1025ms | 3.1057ms |
| 片Job・2worker | 2.2342ms | 2.2871ms | 4.1916ms | 2.7505ms |
| 片Job・4worker | 2.2211ms | 2.2445ms | 2.6368ms | 2.6821ms |

物理単体では配列逐次から約15〜18%短縮した。一方、一窓目2workerの切断中61frameは中央値3.0800ms、逐次2.6046msより悪かった。切断中のworking set／graph再構築とJob確保を含むため、全区間で常に速いとはしない。117frameの物理側submitting thread allocationは旧153,216B、配列2,291,944B、Job2／4 2,859,456B。worker側を含む総確保量ではない。前工程の切断候補allocation削減と今回のJob増分を混同しない。[二窓全24集計と原本](../artifacts/soft-meat-jobs/timing-v2/timing.json)。

確認済み:

- [旧Stage2と初回slice版への厳密照合](../artifacts/soft-meat-jobs/exact-v2/comparison.json)：1／2／4workerそれぞれ1,860照合点。1200tick状態・60 cut直後・600 surface frameの状態／診断／slice／topology／Position・Normal・indexが一致。1,860描画frameではない。
- [機能確認](../artifacts/soft-meat-jobs/checks-v2/checks-2.json)：既存39項目を1／2／4worker各実行し全通過。[最終実製品の39確認](../artifacts/soft-meat-jobs/product-checks/checks.json)も全通過。
- [失敗時の確認](../artifacts/soft-meat-jobs/failure-v2/failures.json)：disposed poolの単一／分離経路、invalid dt、cut拒否後cache、Job→serial→Jobなど7件全通過。canonical状態・counter保持と次tick結果を確認した。
- [実並列の限定CPU観測](../artifacts/soft-meat-jobs/concurrency-v2/concurrency.json)：分離済み2片で2／4workerとも実同時実行2、数値一致。観測probeは主製品へ入れていない。

## このPCの描画込み測定

i7-13620H／16論理CPU、RTX4070 Laptop 8188MiB／driver610.78、Windows CoreCLR、固定 .NET 10.0.401。受理済みEngine.Core／Rendering／VulkanのDLLとPDB、同shaderを旧版と新製品で再利用した。engineのECS／Job実装・描画コード自体は変更していない。

各版を順番に一回ずつ、600frame warmup＋1,800frame、15mm、1920×1080 producer／1440×810 consumer、FIFO・3 Present contexts、60Hz pacing、2×120Hzで実行した。Capture／内部GPU Profile／追加latency観測はOFF。Workは入力・切断・物理＋診断・surface・Draw／共有・consumer返信を含む。切断開始から30連続frameの静止確認まで117frame×3周期＝351frameを全対象集計した。

| 方式 | 中央値 | p95 | 最大 | 16.67ms超過 | 刃終了後の超過 / 168 |
|---|---:|---:|---:|---:|---:|
| 旧Stage2 | 12.0500ms | 19.8381ms | 37.3074ms | 42 / 351 | 23 |
| 配列・1worker | 8.3905ms | 16.6054ms | 33.1760ms | 18 / 351 | 9 |
| 片Job・2worker | 9.9045ms | 16.7629ms | 28.9567ms | 20 / 351 | 6 |
| 片Job・4worker | 9.4070ms | 18.1836ms | 49.4025ms | 30 / 351 | 10 |

全1,800frameの超過は順に119／71／76／134。2workerのframe開始間隔は平均16.666467ms（平均60.00072FPS）、p95 17.1202ms／最大38.8682msであり、pacingの平均60を安定60へ読み替えない。2workerの期限超過20frameで最も長いstageはPhysics7／Cut6／Draw6／Mesh1。これらは単一原因の証明ではなく、stage内のwall時間比較である。cutだけで最大19.9386ms、physics＋診断は最大16.1409msのframeが残る。

この比較では1workerの総中央値と超過数が最良だった。2workerのCPU単体短縮・刃終了後の超過減少は確認したが、並列が描画込みで最速とはしない。2workerを既定として実並列経路を検証でき、`-Workers 1` で今回速かった逐次経路を選べる。4workerへ増やす理由はこの2片シナリオではない。

前工程の同旧製品は中央値26.7642msだったが、今回12.0500msへ変わった。製品が同一でもPC実測の変動があるため、原因を未確認のpower／温度／sandboxへ帰属しない。今回のmatched比較だけを今回の数値として扱い、異なるrun・CPU短窓・初回／録画／latency診断を合算しない。主比較も版の実行順を反転していないので、差のすべてをコードへ帰属する厳密な環境制御試験ではない。[全主測定と2,400row品質照合](../artifacts/soft-meat-jobs/comparison.json)。

## 初回・待ち診断・実録画

別run `cold-2` はwarmupなし600frame。切断〜静止117frameの中央値5.8923ms／p95 14.6140ms／最大38.5620ms、超過3。刃終了後56frameは超過0だったが、切断中の3超過があり安定60は未達。全600frame最大133.9466msの初期費用も保持した。[初回集計](../artifacts/soft-meat-jobs/cold-2/analysis.json)。

追加 `--latency` は別600frame、warmupなし。切断〜静止のDraw observationは平均2.48431ms、submit .06168ms／fence wait .63786ms／残りwall 1.78478ms、2submit/frameだった。残りwallは純CPU時間ではなく、fence waitも純GPU時間ではない。この診断の時間分布が主runと異なるため、主runの超過原因をこの一runだけで決めない。RenderThreadHostを使った次frame物理との併走は今回実装していない。[待ち診断](../artifacts/soft-meat-jobs/latency-analysis.json)。

`visual-2` は同製品の実動作を2frameごとに300PNG記録した。主性能から除外し、同Frame／Tickのslice診断と旧版のdecoded RGBAを300枚完全照合した。[画質照合](../artifacts/soft-meat-jobs/recording-quality.json)／[実録画GIF](../artifacts/soft-meat-jobs/slice-15mm-jobs.gif)。GIFは960×540、10秒のsimulation clock再生で、実wall FPSを示さない。

## 製品・回収・範囲

最終focused Build 3.71秒、warning0／error0。Sample DLL SHA256 `b9f06cfcb3f640da189af5e3f41174e3e5bd68cc771762bad322e02b71b3a170`、[Source8件とEngine製品照合](../artifacts/soft-meat-jobs/component-v2-freeze.json)。CPU probeのcore3Sourceと主製品Sourceが一致することも別に確認した。[凍結CPU台帳](../artifacts/soft-meat-jobs/core-source-v2/manifest.json)／[完成台帳](../artifacts/soft-meat-jobs/completion.json)の54集計確認は全通過。各runに製品・source・shader・hardwareのmanifestを残す。初回の集計器はFailureをnull、Presentedを整数と誤って仮定し、正常終了7件を誤拒否した。実schemaの空文字とsnapshotへ修正し、条件を緩めず同原本だけを再集計した。[集計器の失敗原本](../artifacts/soft-meat-jobs/completion-gate-schema-v1-failure.json)も保持する。

主4run・初回・録画・latencyの全7runが正常終了。producer／consumerのLive・AllocationBytesは0、送信／完了serialとNT handleの開閉が一致し、通常画像readback0を保持した。Captureによる画像転送は録画だけにある。

次の性能対象は成功cutの再構築／確保と物理・描画の外れ値、およびsnapshotとrelease ACKを維持した物理／描画の併走である。単一塊内部の安全な並列化はwave幅と同期費用の制約があり、数値順を変更するなら今回の厳密一致契約とは別の品質評価が必要になる。今回はWindows CoreCLR／このPC／15mmの限定Sampleであり、一般soft self-contact、皮・骨・調理、SDK／NativeAOT／他Target、全engine回帰と安定60の認証へ広げない。
