# Time値更新とGPU upload割当削減の進捗

後続の1→2（Uniform export／検査／packing再利用→Live背景監視）は[Uniform準備・監視の進捗](render-uniform-watch-progress.md)で実装・確認した。以下の「次」と数値は本工程時点の履歴として保持する。

2026-10-08、`codex/render-thread` の `91dd0ce` を基礎とする追加工程。公開契約は [render-frame-allocation-v1](../spec/render-frame-allocation-v1.md)。[owner直接通知・Mesh再利用](render-host-publication-progress.md)の成功結果を維持し、今回はShader値更新とGPU2 upload snapshotの管理割当に絞った。Windows CoreCLRのfocused CPU80／同製品比較45確認passed。process累積割当は約6.704→3.160GB、約52.9%減。全体throughputの改善・安定60は認証しない。

## 実装

- 公開 `RenderShaderDefinition.WithParameter` はそのまま使う。初期宣言の完全検査を保持し、値更新ではimmutable Program／Resource／Clockを再利用する。更新対象のowner・Uniform node・名前・型・幅・有限値を検査し、private値辞書と変更値だけを作る。旧Definitionと公開exportの編集隔離、IR／Cook／保存の同一性を維持する。
- GPU2の各slotに独立したCPU byte arenaとstruct metadataを持つ。Write時点で値をcopyし、順序・上書き・4byte整列・累積64MiB上限を維持する。成功Fence／guard／Finish後だけmetadataをresetし、warm容量を再利用する。Submit後失敗はTerminal保持、native Buffer拡張時の旧record参照はFenceまたは安全なteardownまで保持する。
- `ValueUpdateMode`、`InspectGpuUploads`、retirement receiptとLive最終reportに小さい観測を接続した。通常のGPU query／画像readback／毎Frameの追加ファイル出力は増やしていない。
- Shader値更新とuploadの旧政策は初期constructor固定の比較用flagで残す。GPU2／scheduled History・Motion／exact shared Release／Reload・Close／ALCの既存契約は維持する。今回のGPU2はfused source／Postの1 Begin／1 Submitで、一般的なcommand reset後のprefix再recordは追加していない。

CPU arena容量は管理storageで、native staging・画像・metadata容量とは異なる。Clearはnative安全性の証明を作らない。失敗後の同owner再開や未出版GPU pixel復元は今回の範囲に含めない。

## 確認条件と原本

製品は `artifacts/render-frame-allocation-build-v1`。固定.NET10.0.401、locked Restore（PublishAot=true）後、CoreCLRをno-restore・単一MSBuild worker・shared compiler無効でBuildした。Live35.45秒／Probe41.81秒、警告0／error0。実際にBuildしたのはこの2製品で、正式SDK／NativeAOT／他Targetの認証ではない。

built Probe DLLの `render-frame-allocation-api-probe` は [CPU原本](../artifacts/render-frame-allocation-api-v1/report.json)の80確認passed／failed0。Color／Compute／Material値・数値・IR・binding、旧版とexport、owner／不正handle／非有限値拒否、Lighting・Shadow完全検査、uploadの2slot独立・順序・cursor・累積上限・Pending／Terminal保持・退役を確認した。

1,032nodeのShaderでwarmup64回後の384値更新は、現thread管理割当71,065,272→182,784bytes（約99.74%減）。測定loopにCompiler／GPU／export／JSONは含めていない。CPU upload helperはwarm後128Frame／512Writeの測定loopで管理割当0bytes。これをLive全体の割当ゼロと解釈しない。

比較helperは [measure-render-frame-allocation.ps1](../eng/measure-render-frame-allocation.ps1)。[summary・製品hash](../artifacts/render-frame-allocation-comparison-v1/summary.json)、[旧政策分析](../artifacts/render-frame-allocation-comparison-v1/legacy-allocation/analysis.json)、[再利用分析](../artifacts/render-frame-allocation-comparison-v1/reused-allocation/analysis.json)、各 `live.json`・stdout／stderrを保持する。45確認passed／failed0。成功済みGPU2／Console suiteは再実行していない。

| 条件 | 固定値 |
| --- | --- |
| 製品・Source | 同built Live／consumer・固定Shader、同Tidal Cove source。run内Build／Restore／DLL置換なし、前後hash一致。 |
| 比較順 | Shader値更新とupload両legacy flag1→両flag0。実 `ValueUpdateMode`／upload Modeを照合。 |
| その他政策 | GPU2、CPU Jobs0、owner直接通知、私有Mesh cache有効、true NoProfile。 |
| 時刻・Camera | fixed animationStep1/60、Camera6120変更、4History／Motion。 |
| 表示 | producer1920×1080／既存同期consumer1440×810縮小表示・1 Present context。 |
| Frame | warmup120＋通常6000＋診断tail1、各6121 Publish／Present。通常seq121〜6120の5999reply interval。 |
| 診断 | seq8／6121 Captureと隣接intervalを通常性能比較から分離。有界scalar6121／drop0。 |

## 実Sceneの結果

時間はhost時計のms、FPSはreply throughput。process割当・GC差にはwarmup／診断／drainと他threadを含む。累積割当は保持RAMやGPU容量ではなく、両変更をまとめた比較だけで寄与を個別に断定しない。

| 観測 | 旧値更新＋Write別snapshot | 値更新＋slot arena再利用 |
| --- | ---: | ---: |
| process累積管理割当bytes | 6,703,771,976 | 3,160,106,344 |
| Gen0／1／2回数差 | 537／536／1 | 254／253／1 |
| upload Appends／Growths／Reuses | 195,872／195,872／0 | 195,872／6／195,866 |
| upload CPU payload bytes | 56,704,944 | 56,704,944 |
| drain後のCPU storage bytes | 0 | 32,768 |
| native staging allocation bytes | 24,576 | 24,576 |
| reply throughput FPS | 68.37587 | 67.30575 |
| reply p50／p95／p99／最大 | 13.4303／27.4663／34.9323／79.7510 | 14.6931／18.0954／19.5177／30.8796 |
| reply16.667ms超／5999 | 762 | 967 |
| 入力制作 p50／p95／最大 | .4828／1.4119／7.0440 | .2254／.6027／3.0253 |
| publication→Main採用 p95／最大 | 2.5129／56.6653 | .1443／3.6545 |
| consumer copy Fence p95／最大 | 1.5416／34.1500 | 1.4824／4.0518 |

累積割当を3,543,665,632bytes削減し、Gen0／1回数も減った。Writeごとのsnapshot配列を外し、32KiBのwarm arenaを2slot合計で保持した。native upload量とstaging容量、producer native peak872,717,504bytesは同じだった。slot外のWrite84回／927,328bytesは両条件同じで、即時native Map／copyは今回変更していない。

reply p95／p99／最大と大きいhost外れ値は減ったが、中央値と平均FPS、16.667ms超件数は悪化した。全体高速化や安定60達成とはしない。600Frame窓のreply平均は旧13.9689→17.6496ms、再利用14.7992→14.9346ms。旧runに時間変動があり、比較順・外部負荷・GPU cadenceの影響を分離できていない。GC回数差を個々の遅延の原因・停止時間へ換算しない。

再利用runのowner assets／prepare／record平均は.9379／1.0379／.5696ms、watcher平均.4170ms。nativePending平均23.6870／p95 27.8158ms、capacityWait平均13.8228msが残る。nativePendingはqueue／実行／host観測を含み、GPU Shader時間ではない。Frame間のphaseは重なるため足し合わせて原因比率を作らない。GPU queryを無効化した今回のrunだけでGPU処理の変化を断定しない。

両runとも4History世代1／完了Frame6122、scheduled／completed History・Motion一致、GPU peakPending2・drain後Pending0。seq8／6121のPNGはbyte一致、通常画像readback／CPU転送0。Mesh Hits24,476／Misses8／Commits6,121／Count4を維持した。正常退役後Mesh Count0、upload slot／metadata／storage0で累積counter保持。producer687／687・discovery76／76・consumer23／23、export／NT9／9、native live0／allocation0、ALC0、owner／worker閉を個別receiptで確認した。件数とpeakを独立資源の総量へ重複合算しない。

[completion](../artifacts/render-frame-allocation-comparison-v1/completion.json)に最終確認と保存点を記録する。海の動画品質は [参照映像ロードマップ](ocean-reference-quality-roadmap.md)で別に評価する。

## 次の依存

1. 約3.16GB残るprocess割当のうち、公開export／packet／owner準備・検査の重複を出所別に絞る。immutable旧版保持と公開可変入力の検査を維持し、GPU2のslot安全性を省略しない。
2. watcher／owner CPU準備の定常費用と外れ値を調整する。今回の再利用run最大はwatcher9.1360ms、assets8.6978ms、prepare8.4507msで、低下した割当だけで全解消としない。
3. nativePending／capacity待ちとconsumer copy Fenceのcadenceを対象別に調べる。新runのQueuePresent call最大2.5654ms／copy Fence最大4.0518msだけで旧方式を置き換えず、必要な対象だけ追加計測する。

成功済みGPU2／scheduled観測／Console有界Submit・Complete・完了中Closeを未着手として再開しない。任意consumer異常終了・未出版guard失敗の同process回収、NativeAOT／正式SDK全export／他Target、main再統合、長期安定60／一般画質・LLM制作評価は別工程として維持する。
