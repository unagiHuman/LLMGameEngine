# 肉スライスSampleの処理・allocation削減と同条件比較

2026-10-10。`codex/venison-butchery`。[操作入口](../src/Samples.SoftMeat/README.md)／[契約](../spec/soft-meat-slice-v1.md)。**CPU Cut allocationは約67%減り、品質と実PNG300画像は旧版に一致。主FPS改善は確認できず、常時60FPS未達。** [初回の制作と実測](soft-meat-slice-progress.md)は原本として保持し、この工程の比較で上書きしない。

## 目的と変更範囲

代表15mmの一枚を切り、たわんでまな板へ倒れ、静止する同じ負荷の費用を減らす。CPU doubleの体積XPBD、120Hz・6反復、有限刃の材料patch、signed体積・質量・接続guard、床と+X一方向AABB proxy、切断予算と既存操作を保持する。エンジンの公開Vulkan Renderer／Presenterを変更せず、Sampleの `SoftMeat.cs`／`MeatScene.cs`／`Program.cs` を対象にする。

Stage1は、不変なrest辺長、componentとtopology診断のrevision cache、tetが所有する不変行列の共有、有限patch判定の一時配列削減を接続した。component／topologyは受理cut後の `TopologyRevision` で更新し、受理前の候補接続検査と旧状態保持は省略しない。現在位置と変形を静的cacheへ置き換えない。

SceneはCameraをYaw／Pitch変更時に更新し、instanceの並びをmesh構成ごとに保持する。indexのuint変換は実際の全index列が同じ場合だけ再利用し、現在のwindingと退化face除外を追う。頂点と法線は同じ現在surfaceから供給する。Hostのframe観測rowは値型とし、warmupを含む必要容量を先に確保する。Workとframe開始間隔の計測範囲は保持する。

Stage2の追加は一件だけ。既に保持した同一coplanar面があり、authoritative restの全tetがその面をstraddleしていない場合、候補cloneの前に有限patchが未切断の内部face pairへ触れるかを調べる。cacheは `TopologyRevision` とheld planeのobject identityに結び、失敗候補のface／planeは入れない。旧処理のpair→triangle→incident entry順を保ち、全pairが0hitと証明できた場合だけ `CUT_NO_NEW_MATERIAL` を返す。一つでもhit、初回heldなし、rest straddling、非coplanarなら従来のclone・refinement・全guardへ戻す。先行する入力／切断上限guardと拒否理由も保持する。代表1cycleの60回 `CutSweep` 中39回がno-op対象、10回のaccepted cutは変わらない。

## 現時点の品質根拠

[Scene比較原本](../artifacts/soft-meat-optimize/scene-quality.json)はpassed。旧新Sceneへ同じモデル状態を渡し、10／15／20mm各600frame、合計1,800frameのvertex bytes、index、Camera、Material、Instance、Bindingを一致確認した。orbitによるCamera更新、肉塊reset、Ray／OnPlaneの一致も含む。これはScene入力のCPU比較であり、GPU描画やFPSの達成判定ではない。

[core初期候補の比較原本](../artifacts/soft-meat-opt-probe-agent/candidate-stage1-compare/comparison.json)はpassed、1,860 checkpointで差分0。600frame中の60有限sweep、毎frameの2物理tick、frame末尾のpiece数・診断・slice診断・topology・surfaceを比較した。位置・速度・接続等を含むstate fingerprint、surface bytes、slice重心を含む診断が一致し、最終stateは旧製品と同じ `56f8560c69b6fb15f808848152f0c42ae3412c4f267b0cf839879474534ed590`。checkpoint件数を描画frame件数へ読み替えない。

[Stage2比較原本](../artifacts/soft-meat-opt-probe-agent/candidate-stage2-compare/comparison.json)も1,860 checkpointで差分0。[core CPU検査](../artifacts/soft-meat-opt-probe-agent/candidate-stage2-checks/checks.json)と[代表製品のCPU検査](../artifacts/soft-meat-optimize/checks-v2/checks.json)は各39/39 passed。state、cut結果、診断、surfaceとtopologyは旧v1に完全一致し、係数・120Hz・6反復・処理順と品質閾値を緩めていない。[凍結Sourceと照合manifest](../artifacts/soft-meat-opt-probe-agent/candidate-stage2-source/manifest.json)へ、1,200 authoritative tick／60 cut result／600 surface frameの対応を残す。

代表Buildは3.59秒、警告0／error0。[optimized-v2 freeze](../artifacts/soft-meat-optimize/optimized-v2-freeze.json)のCore source SHA256は `34c1bfaab03fd051aa3f1581e605f1fbff7549c42479af7ca229d2442cdc5653`、Sample DLLは `6414f28b71c7988f78e2915e999f96d9231921d53072bdd74ceeb2a79e4d4d95`。`EngineCodeChanged=false`、旧受理v1のEngine.Core／Rendering／Rendering.Vulkan DLLとPDB各3本を完全一致で再利用した。新Buildのengine出力は別原本へ保持し、測定製品へ混ぜない。

GPU主測定の[benchmark品質照合](../artifacts/soft-meat-optimize/benchmark-quality.json)もpassed、warmupを含む旧新2,400 frameの非時間fieldで差分0。全cut結果、node／tet／piece数、volume／strain、slice重心・たわみ・着地等が同じ。代表3cycleの切断開始／分離／静止確認は660／705／776、1260／1305／1376、1860／1905／1976を保持し、最大たわみ4.580457mmも一致した。主・coldともRejectedSteps0、最大350node／1,000tet、最終topologyの4不整合件数0。完了済み全runは `completed`／`CleanupPassed=true`、最終stateは上記 `56f856…ed590` に一致し、通常画像転送0を保持する。

## CPU短窓の費用と限界

[Stage2 timing原本](../artifacts/soft-meat-opt-probe-agent/candidate-stage2-timing/timing.json)は、旧新それぞれ600frame warmup後、同じ600frame／2×120HzのCPU負荷から切断61frameを二窓比較した。Cut allocationは約66.9%減った。

| 窓・版 | Cut allocation bytes | Cut中央値ms | Cut p95 ms | Cut最大ms |
| --- | ---: | ---: | ---: | ---: |
| 0・旧v1 | 94,154,760 | 1.5633 | 12.5037 | 35.6258 |
| 0・Stage2 | 31,191,712 | .0490 | 18.7573 | 21.0975 |
| 1・旧v1 | 93,874,664 | 1.2157 | 13.7797 | 26.5450 |
| 1・Stage2 | 31,091,336 | .0581 | 8.9419 | 33.6124 |

中央値とallocationは減少したが、窓0のp95と窓1の最大は悪化しており原本へ保持する。短窓は診断とtopology APIを毎frame呼ぶためHostの呼出し頻度とも異なる。GPU Draw／共有／Presentを含まないCPU probeであり、この数値やScene allocation probeをFPSの達成根拠へ換算しない。

## 主性能の同条件比較と未達結果

旧版の全frame分析では、温まった主測定の切断中20/183超過、刃終了後〜静止確認0/168超過、全測定54/1,800超過。全54件の最長stageはCut10／Physics26／Draw18で、切断以外の費用も対象にする。coldは切断中9/61、刃終了後5/56、全76/600。GC回数やthread CPU時間の記録がないため、wall時間の塊を周期的GC・OS schedulingと確定しない。

今回の旧版測定は前回の初回制作runより遅く、[default入口のbaseline-pair-v1](../artifacts/soft-meat-optimize/baseline-pair-v1/analysis.json)と[PC側のbaseline-host-v1](../artifacts/soft-meat-optimize/baseline-host-v1/analysis.json)を両方保持した。[default JobのCPU制限query](../artifacts/soft-meat-optimize/default-job.json)はFlags0／Rate0で、明示rate capを確認できない。電源／clock policyは変更しておらず、前回からの環境差の原因は未確認。sandbox・電源・clock等を原因として推測しない。最終主比較は同じPC側入口の `baseline-host-v1` 対Stage2 `candidate-v2`。

| 測定原本（切断〜静止351frame） | 平均ms | 中央値ms | p95 ms | 最大ms | 16.67ms超過 |
| --- | ---: | ---: | ---: | ---: | ---: |
| baseline-pair-v1（旧default） | 27.7171 | 24.3050 | 48.2173 | 124.8872 | 322 |
| baseline-host-v1（旧PC側） | 27.4515 | 24.7615 | 48.4983 | 94.2135 | 325 |
| candidate-v1（Stage1 PC側） | 27.7865 | 23.6823 | 62.3420 | 90.4203 | 271 |
| candidate-v2（最終Stage2 PC側） | 29.0789 | 26.7642 | 50.6877 | 144.8642 | 330 |

Stage1は中央値と超過数が減った一方、p95は悪化し常時60未達。その原本を保持する。最終Stage2の主比較は中央値／p95／最大／超過数が旧PC側より増え、FPS改善を確認できなかった。[最終comparison](../artifacts/soft-meat-optimize/comparison.json)は `Constant60FpsAchieved=false`。allocation削減と品質一致を、FPS改善の達成へ読み替えない。

最終Stage2の[主測定原本](../artifacts/soft-meat-optimize/candidate-v2/analysis.json)は600frame warmup＋1,800frame。Windows CoreCLR、同じGPU、producer1920×1080／consumer1440×810、FIFO・3 Present contexts、60Hz pacing、固定2×120Hz、15mm・同じfinite swept blade、Capture／内部GPU Profiler停止を維持した。

| 最終Stage2の区間 | frame数 | 中央値ms | p95 ms | 最大ms | 16.67ms超過 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 切断中 | 183 | 26.4242 | 51.8072 | 144.8642 | 170 |
| 実トポロジー変更 | 30 | 43.5541 | 67.7127 | 144.8642 | 30 |
| 刃終了後〜静止確認 | 168 | 26.9993 | 38.9791 | 68.5574 | 160 |
| 全測定 | 1,800 | 26.8321 | 39.7980 | 144.8642 | 1,681 |

active超過330件の最長stageはDraw268／Physics54／Cut8。active平均stageは旧→最終でCut2.4066→1.2134ms、Physics11.5926→10.3378ms、Mesh.3328→.2430ms、Draw11.3129→15.3097ms、Present返信1.8019→1.9710ms。このpairでのwall観測であり、Drawを純GPU実行時間としない。最悪frame1884はWork144.8642ms、Cut41.6992／Physics25.1115／Draw74.0271ms。CPU削減だけで全費用の期限を満たしたとはいえない。

[主report](../artifacts/soft-meat-optimize/candidate-v2/report.json)の全frame開始間隔は平均27.2335ms、p95 39.8000ms、最大144.8684ms、平均36.7195 frame開始/秒。完全49個の1秒窓は24〜53 frame開始で、60待機を指定しても実測60には達しない。Present retirementでありphysical scanoutの測定ではない。

## 初回coldと実録画

最終候補の[cold-v2](../artifacts/soft-meat-optimize/cold-v2/analysis.json)はwarmup0＋600frame、Capture／Profileなし。切断開始60／分離105／静止確認176、初回actual cut72を保持した。

| cold-v2の区間 | frame数 | 中央値ms | p95 ms | 最大ms | 16.67ms超過 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 切断〜静止確認 | 117 | 20.8116 | 65.4467 | 141.1115 | 71 |
| 切断中 | 61 | 9.8597 | 65.4467 | 90.6536 | 22 |
| 刃終了後〜静止確認 | 56 | 26.1674 | 64.1633 | 141.1115 | 49 |
| 全測定 | 600 | 20.0021 | 41.4453 | 141.1115 | 371 |

coldも常時60未達。最悪frame134は刃終了後で、Work141.1115／Physics93.0309／Draw45.6188ms。温まった主測定やCPU短窓と集計を混ぜない。

実録画[visual-v2](../artifacts/soft-meat-optimize/visual-v2/report.json)は同じ最終製品のwarmup0＋600frame、CaptureEvery2で実PNG300画像を別runへ保存した。[recording品質照合](../artifacts/soft-meat-optimize/recording-quality.json)はpassed、同じFrame／Tickのslice診断とdecoded RGBA全pixelが旧visual-v1に一致し、300画像の差分0。FinalState一致、正常回収も確認した。録画のwall費用はFPS判定へ入れない。

実PNG300画像から[slice-15mm-optimized.gif](../artifacts/soft-meat-optimize/slice-15mm-optimized.gif)を960×540で生成した。[録画metadata](../artifacts/soft-meat-optimize/recording.json)に30Hz原本、10秒simulation再生、30／40msのGIF duration量子化を記録する。GIFの再生速度は実wall FPSの測定結果ではない。

製品と凍結Source、PC条件は各runの[旧版主manifest](../artifacts/soft-meat-optimize/baseline-host-v1/manifest.json)／[最終主manifest](../artifacts/soft-meat-optimize/candidate-v2/manifest.json)／[cold manifest](../artifacts/soft-meat-optimize/cold-v2/manifest.json)／[録画manifest](../artifacts/soft-meat-optimize/visual-v2/manifest.json)へ残す。

[最終completion台帳](../artifacts/soft-meat-optimize/completion.json)へ、Source／製品、CPU・主測定・実画像の一致、allocation削減と全run回収、未達の性能判定をまとめた。

切断phase60〜120、受理cutのphase、分離と静止確認のframe、体積・strain・質量・たわみ・着地・topologyと回収を旧版へ照合した。中央値／p95／最大／16.67ms超過を同じ式とframe範囲で比較し、平均60frame開始/秒だけで期限達成としない。切断中、刃終了後、静止中、全測定のtailを残し、範囲を狭めて成功へ置き換えない。

主性能とcoldは未達結果を確定し、性能残務を保持する。次に費用を絞る際はDraw wallの内訳とCPU／同期のtailを対象にし、原因未確認の環境差を推測して閾値やframe範囲を緩めない。初回の常時60未達の結果、旧default／PC側baseline、Stage1、失敗と旧run原本を保持する。今回のallocation削減を、皮・骨・調理、一般soft contact／self contact、材料物性の校正、SDK／NativeAOT／他Targetの追加へ読み替えない。
