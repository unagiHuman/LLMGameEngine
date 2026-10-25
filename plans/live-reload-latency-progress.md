# Live初回compiler確認・Module生成・Main切替の待ち時間

2026-10-12。正常なdisk製品を使う変更ではcompiler確認を待たず、実Compileに必要な確認はLiveの背景workerがidle時に準備する。候補宣言の重複CaptureとMainの追加Binding exportを省き、Module生成と切替の内訳を公開した。[所有・検査・計測契約](../spec/live-reload-latency-v1.md)／[原本照合](../artifacts/live-reload-latency-20261012/completion.json)。

最終v5の実編集では、キャッシュ済みDの新Presentは **1150.8309→558.6536ms**。確認費用を編集経路から外せた。一方、新Compileを含むFは **748.1252→961.7163ms**で、全編集の高速化は確認できていない。Module生成とMain停止も大幅短縮を認定しない。以下は同一制作byteの単発実測で、一般LLM制作成功率やGPU描画速度の評価とは分ける。

## 実装

- post／material／gbuffer／gbuffer-lightingの4familyで、通常disk検査とIR／Source／ABI／layout照合を先に行う。正常hitだけはinstalled compiler確認を不要とし、miss・破損では従来の工具検査を維持する。
- `PrepareCompilerForDevelopment()`を追加。Liveの常駐workerで起動後のidleに一度準備し、作者callbackと並行実行しない。確認済みread lockをjob間で保持し、実Process.Start前のexe hash検査とDispose解放を維持する。工具がない場合でも正常disk hitは使え、実missは工具確認を再試行する。`ENGINE_SHOWCASE_SKIP_COMPILER_WARMUP=1`で先行準備を停止できる。
- Moduleは候補ごとに新collectible ALC／PE・PDB stream／作者instanceを作る。Defaultの非collectible Assemblyだけを完全identityで最大256件再利用し、作者Typeやcallbackは保持しない。ALC／Assembly／型／constructor／依存解決の時間を別記録する。
- workerがprivate候補のScene／Plan／外部製品receiptを一度Captureし、各分類で共有する。Mainの実外部byte再hashと同request照合、active Frame／Parametersの同clock取得は残す。
- 最初のprivate snapshotの自己比較で分類の初期経路をworker上で一度準備する。交換不可でBindingは変更せず、成功経路全体のJITを済ませる保証ではない。
- Color交換の成功BindingPlanを実Uniform／ShadowからGPU commit前に準備し、成功したowner命令から返す。Mainの追加Export命令を削減する。旧owner宣言は維持し、拒否時はPlanを返さない。GPU1・入力resourceなし・History0の互換条件、private全float検査、Motion維持・回収を緩めない。

## 最終製品と確認範囲

baselineは前工程の`artifacts/live-cook-dependency-20261012/build-optimized/products`を使い、今回あらためてCPU・実GPUを計測した。作者C／D／E／Fは前工程の凍結byteをコピーして照合した。

最終実行製品は`artifacts/live-reload-latency-20261012/build-optimized-v5/products`。v5はGame Liveだけfocused Build、wall **10.1012秒**／compiler log9.75秒、警告0／error0。Core／Rendering／Vulkan／Rendering.Liveの4DLLはv4から同byteで再利用した。今回の最終Vulkanはv2 Build wall26.5612秒、Rendering.Liveはv4 Build wall4.3576秒。再利用receiptと全製品hash、凍結Source／workspace Sourceの一致はcompletionへ記録した。

CPU11round benchmarkとModule19確認はv4製品で実行した。v5で変更したのは`LiveReloadAuthoring.cs`／`Program.cs`／`LiveReloadLatencyChecks.cs`の3ファイルだけで、benchmark／Module fixtureのSourceと使用engine DLLは同一。v4の測定をv5で再実行した値へ付け替えない。v5は新CPU22確認と新しい実GPU実行を行った。

## compiler確認とCPU反復

同じ初期Cook cacheの独立コピーから、C prime→D→初回E→D／E交互8変更の各11round。Windows CoreCLR、pinned .NET10.0.401、公開C# authoring固定課題、15Pass／History0。作者C#は既存Debug recipeを維持する。

| CPU warm8変更中央値（v4） | baseline | optimized |
| --- | ---: | ---: |
| Compose／Cook Build | 50.8690ms | 55.3369ms |
| Snapshot export・cleanup込みReady | 51.4627ms | 55.9500ms |
| current thread累積割当 | 16,446,544bytes | 16,494,004bytes |
| 依存区間 | 2.2271ms | 2.2524ms |
| Environment Bake | 13.9509ms | 14.6230ms |

両者の全11roundでPlan／Scene・inspection・予算一致、ALC残留0。各warm変更は新Cook／Compiler0、16製品のreceiptと16依存descriptorを再利用する。前工程の依存再利用は維持したが、この工程でwarm CPU反復をさらに短縮したとは主張しない。

初回Cの工具確認は632.3889ms／1回→0回。初回CのBuild全体は1137.5537→2263.2121msで、確認省略を初期化全体の高速化へ置き換えない。自動先行準備を使わないCPU benchmarkでは、確認は最初の実missであるEへ移り664.5198msを要した。最終Liveではidle準備が875.3059ms、確認1回／Compiler起動0。その終了後のD／Fは追加確認0回だった。早い編集やcloseは準備終了を待つ場合があり、全仕事量の消去ではない。

## 実GPUの編集待ち

同じC／D／F byte、同Camera、固定clock1.6、GPU1／render thread、pipeline cache off、GPU profile off。Dはdisk hit／新Cook0、Fは初回新Cook1／Slang起動1。Captureは各cold開始1.5秒／step.016666668／warmup6で条件を照合する。

| 実Reload区間 | baseline D | 最終v5 D | baseline F | 最終v5 F |
| --- | ---: | ---: | ---: | ---: |
| C# Compile | 111.5582ms | 160.5041ms | 125.9528ms | 117.7308ms |
| Module生成 | 78.1461ms | 104.3650ms | 75.8132ms | 73.7464ms |
| Compose／Cook | 838.4999ms | 120.4106ms | 463.5364ms | 686.6035ms |
| Main切替 | 84.5847ms | 131.1155ms | 45.3187ms | 43.3302ms |
| 候補処理総時間 | 1127.5280ms | 543.0824ms | 725.4157ms | 936.8535ms |
| 編集から初回新Present | 1150.8309ms | 558.6536ms | 748.1252ms | 961.7163ms |

Main内訳はDでactive Frame7.6061／分類19.5063／GPU owner96.5996／受理.7597／Present drain5.6780ms、Fで4.2589／2.8339／25.1456／.2306／10.8513ms。GPU ownerにはqueue・private準備・全float検査・cleanupが含まれる。Dのprivate準備20.4478／検査45.5553ms、Fの10.4840／9.5944msはowner区間の内側で、加算して総停止時間を作らない。

Dのworker宣言準備11.6245msには自己比較warmup4.2916msが含まれ、F以降warmup0。v4試作の初回分類32.0856msからv5では19.5063msだったが、Main総時間96.2001→131.1155msで、停止全体の短縮は確認できない。最初の分類経路を背景へ移した効果とGPU owner待ちを区別する。

最終FのSlang実行478.3965ms（baseline319.3173ms）など、今回実Compileを含む値はばらついた。v1／v3／v4のF新Presentは770.3260／726.1849／689.8661ms。良いtrialの値を最終v5の結果へ付け替えず、安定した高速化を認定しない。Moduleの新PEロードは最終D72.6834／F64.8453ms、constructor31.4142／8.6990ms。Default依存は5hit／load0だが、初回PE／JIT費用は残る。

## 拒否・復旧・回収

最終v5のC／D／Fはbaselineの1920×1080実PNGと全byte一致。runtime Uniform1.25と定数1.25の差を分母にした候補は実GPUで`COLOR_SHADER_REPLACEMENT_NONFINITE`拒否、旧Fを保持した。同Source復旧は`LIVE_DELTA_NO_CHANGE`、両CaptureもF PNG一致。

Shader交換後のcyanLift1.25→1.3は`LIVE_DELTA_VALUES`で反映し、実PNGが変化した。1.25へ戻す変更も同経路で反映し、最終実PNGはFと一致。7枚のCaptureは既存Session64MiB上限内。通常画像readback／CPU転送0、共有6586Present、producer603／603・consumer25／25・NT handle9／9・ALC残留0、failure／cleanupFailureなしで閉鎖した。

新CPU22は工具欠落時の4family正常hit、実missの工具確認、破損製品拒否、prepare owner／Dispose、prepared snapshotのrequest／外部byte変更・復旧、純粋な自己比較の不変性を確認。Module19はfresh context／host依存／拒否と退役を確認した。completionの49項目はこれらの原本とhash・実PNG・回収receiptを照合した数で、新しい回帰テスト49本ではない。成功した既存suiteを再実行せず、全root／SDK／AOT／他Targetは未確認。

## 採用しなかった試作と途中結果

- v2のfile-backed PE／PDBロードは冷たい保存149～202msが増え、Module172～253msになり不採用。CPU42確認／11context残留0の原本と試作製品は保存し、最終SourceはDebug streamへ戻した。
- v3のRelease作者最適化はAssembly loadを下げてもconstructor JITが増え、実D Module85.3906／F102.5329ms。大幅短縮を確認できず不採用。
- v1／v4の同じoperand同士を引く分母のprobeはfinite出力として受理され、拒否証拠にならなかった。最適化・clampの原因は切り分けていない。最終は実Uniform minus定数の拒否を確認した。
- v4の8枚目Captureは既存容量上限で拒否。v4の数値復元画像は未確認として保持し、最終v5の7枚で復元画像を確認した。
- completion作成時のSource差分照合がWindows区切りと`/`の表記違いで一度失敗した。pathを正規化して同じ3変更Sourceを照合し直した。実製品・検査条件を変更していない。

## 次の優先

1. Moduleの初回PE／JITと作者constructorの重い生成を分け、制作側の再利用契約で減らす。今回のcacheは作者状態を使い回さない。
2. Environment Bake約14msと変更Shader生成・Slang実行。入力／recipe一致の明示再利用を検討し、診断を古くしない。
3. GPU候補のscratch容量・検査とowner queue／Present待ち。旧版保持・全float検査・Motion／History契約を維持する。
4. resource付きShader／Compute／Resource／Historyの制作課題と差分交換範囲、API探索・接続診断、Session永続復元。

海の参考品質／GPU高速化／安定60FPSは別の描画工程として維持する。
