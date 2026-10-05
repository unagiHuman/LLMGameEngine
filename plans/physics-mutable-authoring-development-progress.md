# 可変地形・Body編集のLab／SDK Console接続

2026-10-05、ユーザーの「次よろしく」による[数値／Session v14](physics-mutable-authoring-progress.md)の制作接続。[公開契約](../spec/physics-mutable-authoring-development-v3.md)、[拡張順](../spec/physics-mutable-authoring-extension-plan.md)、長期計画§8〜11／15、原104週W40〜48を参照する。

## 実装と境界

新Game3／MUTGAME3、SDK7、Lab14／PHYLAB14を追加した。fresh制作は三値profileのAuthoringを明示し、既存bool ctorのfalse→Game1／true・引数省略→Game2を保つ。旧Game1／2、SDK5／6、Lab12／13は保存したprofileで復元・Replay・Resetする。SDK6は専用legacy-v2 templateへ凍結し、新SDK7の14 C# SourceとprojectをSampleと同じ原本から生成する。

Plane生成、所有Cook済みMesh生成、地形削除、Body形状／寸法／質量のraw定義CASを、完全UUID／slot／generation付きcommandへ接続した。プリセットは完全primary commandへ展開して権威Game tapeへ保存する。Meshはcanonical PHYMESH1 Base64の最大65,536＋38,344文字の2chunkであり、外部pathに依存しない。床100／Trigger200をpinnedとして削除・編集を拒否する。

InspectはBodyのraw定義・慣性、Plane定義、Mesh Cook hash／triangle数／boundsを返す。Console入力256KiBとwire各引数64KiBを分け、最終metadataの実serializeを512KiB以内にCapture前に検査する。Mesh全頂点をmetadataへ入れない。Console／Labの選択はUUID＋完全handleで保持し、同UUIDの別寿命へ自動で向け直さない。

任意Capsule寸法・Cook済みMesh・Planeの表示AssetをPhysics保存値から生成する。安定recipeと実vertex／index bytesのhashを持ち、instance出所には完全Entity lifetimeを使う。Planeは無限の衝突面と有限quad表示を分ける。FrontOnlyは衝突契約で、描画の片面Cullを実装したとは扱わない。

Asset変更は独立Renderer候補でCaptureし、応答とcheckpoint／operationのpending書込まで成功してからRenderer reference・owner・cached imageを公開する。未commitの孤立候補失敗は回収して旧State／画像を保持し、同pendingから再試行できる。Asset固定の共有Renderer、Commit以降、cleanupの不確実な失敗、IL適用開始後は従来のpoison境界を保つ。disk promotionとnative referenceの交換を単一crash transactionとは扱わない。

Labでは完全PHYLAB14を先に検査し、候補画像のRGBA／BGRA所有copy、Renderer交換／旧資源回収を終えてからownerを採用する。HUDにBody／地形定義・慣性、UUID／完全handle、構造Triggerの両endpointを表示する。描画はVulkan CaptureからWin32／GDIへreadback表示する経路で、直接GPU Presentや性能測定ではない。

## 確認原本

最終統合原本は `artifacts/physics-authoring-development/integration-v1/report.json`、passed。33実reportで5,400検査、実process exit0。report SHAは `929846c430849c9b983ac6bbedb8952161179b2d8501bd7905c57197ce2c9370`。確認入口は次のとおり。

```powershell
pwsh -File eng/verify-physics-authoring-development.ps1 -OutputDirectory artifacts/physics-authoring-development/<new> -Gpu
```

このwrapperは旧profileのhistorical goldenを必要とする。`artifacts/physics-joints/integration-v4/Sample-CoreCLR` と `LegacySdk-CoreCLR` の6fileが存在しない場合は具体的に拒否する。生成SDKは生成直後／Build後／実行後、private製品・依存graph・Shader製品は実行前後で検査する。Console各ケースでは宣言Sourceの変更を拒否する。

|対象|結果|
|---|---|
|Sample／SDK7 × CoreCLR／NativeAOT|各main341・別PID再開263検査、完全State／event／保存／Replay・max Cook canonical2chunk|
|旧profile|旧Sample／SDK6各262・SDK5各203検査、historical golden全bytes維持。新Sample／SDK7両Runtimeから旧SDK5／6 pendingを別PID再開する8ケース各136検査|
|Development共通境界|両Runtime各254検査・258行、metadata実escape容量、Capture前拒否、isolated候補失敗の全保持・retry、shared／Commit／IL／cleanup不確実時poison|
|Lab14|両Runtime各201 CPU検査・別PID128Tick再開・実GPU4主要検査。任意Capsule Asset／Plane／実Mesh、fullhandle選択、保存／Replay、古い寿命／CAS拒否|
|実Console／Reload|新Sample／SDK7両Runtime各43検査・42 control、旧SDK5 Core32／SDK6 Core45検査。Coreは同PID／MVIDのMethod更新、Nativeは実publish／新PID候補|
|全byte比較／別PID|88組・324,270,847bytes全一致、Game3の4・旧保存の8・Lab14の2、計14ケース各128Tick|
|入力／製品監査|宣言261入力、共有依存174入力、private製品・解決済みgraph・Shader製品・生成SDK入力728件の前後変更0。6 Console Source窓も変更0|

Sample CoreCLRはPID29224→4592、NativeAOTは54692→40572、SDK7 CoreCLRは30096→58464、NativeAOTは53824→38716で再開した。Labは10920→48896、55028→39528。main341／resume263の件数と128行、全results成功、report PIDと実起動PIDもwrapperで検査する。全byte比較は実配列のSequenceEqualであり、SHAだけの比較ではない。

実Labは各10 Renderer世代、Created／Destroyed各1,118／1,118、live／allocation0。新Console4ケースは62 capture観測、Coreの各3 Runner合計1,667／1,667、Nativeの各4 Runner合計1,784／1,784。4件の実checkpoint pending IO失敗で未commit候補の回収と旧owner／画像／checkpoint保持・成功retryを確認した。Labと新Consoleの全82 capture観測は合計9,138／9,138、live／allocation0。旧Consoleの各3 Runnerも各303／303で回収し、Coreの12 Runnerすべてでcollectible moduleの登録解除／unloadを確認した。constructor容量拒否等の全失敗経路・全VRAMをこの正常観測へ含めない。

実Consoleではcustom Capsuleとmass、新Terrainと最大1024triangle所有Cookの表示Asset交換、選択解除／ID再利用、混合保留・最大Cook・active Jointを保持する再起動、実Method／Native Build変更、意図したBuild失敗→修正retry、破損Load拒否・旧profile起動を確認した。共通境界のfake codeチェックと実IL／GPU確認は別証拠として扱う。

公開CLIの別原本は `artifacts/physics-authoring-development/public-cli-v1/report.json`、71検査passed、SHA `55a40488b7c859f6ce87c892e16365ac7a189743d4827ceb9ea458f722f992bf`。SDK7の `project open --console --runtime CoreCLR|NativeAOT --save` を実行し、launch receipt、実Console／Runner PIDと可視HWND、read-only定義Inspector、Tick7／pending5の完全owner保持、起動RGBA全bytes一致、WM_CLOSE後の実OS exit0を保持したWin32 process handleから確認した。各Renderer117／117・live／allocation0、Core ALC unload、宣言Source／製品／Shader／保存入力の前後一致。起動・正常closeだけの確認で、この原本にStep／Reloadを含めない。Console／RunnerはCore 55376／45824、Native 59320／60340。

helperは `artifacts/physics-authoring-development/public-cli-helper-v1/run.ps1`。rootだけがBuild／GPU排他で実行し、原本・helperを保持した。統合の5,400検査とCLIの71検査を別集計にし、旧SDKの全公開CLI route・全旧数値suiteの再認証へ広げない。

## 失敗原本と修正

`artifacts/physics-authoring/game-preflight-v1/build.log` は新fixtureでclassのLastStepへ `.Value` を使ったBuild失敗。2参照を修正した。`game-preflight-v2/core/report.json` はTick0のTrigger初期pairを既に確立済みと誤認したfixtureの54検査時点の失敗。通常StepでTick1へ進めた後のMesh追加に修正し、数値ガードを変更していない。途中原本は保持する。

先行CoreCLR Console GPU preflightでは形状／質量・Terrain編集、最大1024triangle Cook、旧owner／画像を保持する実checkpoint IO失敗と候補回収／retry、実Method更新を確認した。Lab GPU preflightでは任意寸法Capsuleの表示Asset交換と通常操作を確認した。これらはpreflightのSourceに対する証拠であり、最終統合原本へ置き換えて成功扱いしない。

## 起動と次の作業

```powershell
pwsh -File eng/engine.ps1 physics lab --scenario MutableBodies --output artifacts/physics-lab/<new>
pwsh -File eng/engine.ps1 physics console --profile mutable --output artifacts/physics-console/<new>
pwsh -File eng/engine.ps1 project create --template PhysicsMutableDevelopment --name MyPhysics --path <new>
pwsh -File eng/engine.ps1 project open --path <project> --console --runtime CoreCLR --save <save>
```

次は可変地形とCapsule controllerのGround／段差途中経路の所有・削除／寿命変更時の再probe。その後にdynamic押し返し／回転床、長期安定性・性能、ARM64／他Target・全旧回帰・CI／clean環境再現を進める。Joint定義のin-place編集／破断、parallel、G5と正式保存点も未完了。Windows x64限定の制作接続を物理Alpha全体の完成とは扱わない。
