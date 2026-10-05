# Console / SDKの公開画面効果Pipeline接続 v1

作成: 2026-10-04（日本時間）。「順番によろしく」の工程2。ここでは実装契約と確認入口を記録する。実行結果・性能・正式な受入は実行後の進捗で扱い、この文書だけで認証済みとしない。

## 所有宣言と実行経路

[空間・時間統合の公開構成](spatiotemporal-screen-space-v1.md)を標準C#の制作JobでCompile / Cook / 保存し、そのowned payloadを既存の`render-pipeline` Asset候補としてConsoleからRunnerへ渡す。Sample専用AO / SSRの分岐は追加しない。`DevelopmentPipelinePackage.Load`と既存の候補検査、公開Pass / Resource Graph、実GPU実行を使う。

入力はlogical PayloadVersion 3のMaterial / ColorPlan製品。保存encoding DPV3 / DPV4はlogical versionと区別する。新構成のPlan schema9、Render相対Buffer、明示StorageBufferBudget、3 numeric＋1 colorの4 History、Motion宣言を保持する。保存512KiB・展開8MiB・製品ごとの1MiB、Asset encoding1、要求 / 完全Snapshotの4MiB制限を維持する。未許可のPass削除、step削減、品質の暗黙代替をしない。

通常Game Viewは別Rendererの`CreateGpuPresentationRenderer`へ同じowned宣言を渡し、Render / Outputを1920×1080へ解決する。同GPUの別PID画像 / Semaphore共有とConsoleのSwapchain Presentを使う。通常表示の画像readback・CPU画像転送を要求しない。Capture / 選択 / Source等の完全診断は、保存Settingsの最大256×256の独立Rendererで扱う。要求した1080p画像8,294,400 bytesは通常wire / Snapshotの外に保存する。

## Scene / Material / Motion

Packageは描画宣言・Shader・Material Program / Bindingを所有する。Gravity GateのSimulation / Scene / Camera / Visual Snapshotの代わりにはならない。ゲーム側は固定Entity登録からCameraとposeを作り、全`ForwardInstance`へ`gravity-gate/<SourceEntityId>/registration-1`のMotionIdentityを付ける。このゲームの登録世代は1で固定。任意のEntity生成・削除・同ID再利用を一般化した世代管理ではない。SourceEntityId、Mesh / Vertex hash、ObjectIdは既存のMotion境界でも照合する。

MaterialのdefaultsはゲームのMaterial IDで解決する。制作fixtureのMaterial IDとゲームのIDが一致しなければ、Packageのfallback Materialを使う既存契約に従う。fixtureの2Quad / 直交CameraにおけるAO / SSR品質を、そのままGravity GateのSceneへ移した証明にはしない。描画宣言の接続・表示・保存の確認と、各ゲームSceneの材質・画質確認を分ける。

Consoleの要求時Renderer観測には、Planの数値Buffer予算、各Bufferの固定寸法 / Render相対Level、Motionのframes / generation / validity / matched object数を出力する。これらはGPU由来の診断であり、権威あるSimulationへ戻さない。MotionIdentity追加はSimulation DTOや旧Historyなし描画の意味を変更しない。

## 保存・Reload・復元

完全SnapshotはSimulation、入力記録、pending、Visualのowned payloadを保持する。GPU History pixelsと前完了Camera / pose tableは保存しない。新Renderer・別Runnerはinitial値と現在Sceneからcoldで再蓄積する。warm frameとcold復元frameのColor同値を要求しない。

Camera cut・branch・SimEpoch・Tick後退は既存の共通Resetを使う。成功したAsset候補はRenderEpochを進め、診断Rendererをcoldで開始し、GPU Game Viewの共有資源を再接続する。Runner再起動も完全Snapshotを復元して新PID / 新接続へ移る。保持した診断frameを再取得するだけのSnapshot / CaptureはHistoryとMotionを再advanceしない。独立GPU表示への`gpuFrame`要求は描画frameを進める。

候補失敗は公開済みSimulation / Visual Snapshot、完全frame、診断History、RenderEpochを保持する。失敗したAsset候補を理由に有効なGPU共有接続を交換しない。確認probeは壊したheaderの候補拒否を扱う。一般的なGPU数値候補の失敗保持は公開制作Jobの別確認と合わせて読む。

## 確認・起動入口

専用確認は既に所有したpayloadを受け、Authoring IR / Slang / Cookの再生成を要求しない。Console本体はCoreCLR、Sample RunnerはCoreCLR / NativeAOT、SDK v2生成ゲームは今回CoreCLRを選ぶ。

```powershell
pwsh -NoProfile -File eng/verify-development-screen-pipeline.ps1 `
  -OutputDirectory artifacts/screen-console/new-run `
  -Pipeline <owned-integrated.dpv> `
  -ShaderDirectory <fixed-pipeline-shaders/a> `
  -DevelopmentShaderDirectory <fixed-development-shaders/a> `
  -Runtime Both -SdkV2
```

既存のConsole buildと入力fixtureを再利用する場合は`-ConsoleDirectory <build>`と`-Input <input-open.json>`を付ける。BuildとGPU操作は排他で行う。確認先は毎回新しいworkspace内ディレクトリを使う。HWNDとGPU consumerの作成・Present・破棄は同じ所有threadで行い、専用probeもRunner I/Oの非同期継続へUI操作を移さない。

Sample NativeAOTだけの再確認は`-Runtime NativeAOT`、SDK v2 CoreCLRだけは`-Runtime CoreCLR -SdkOnly`を使う。`-SdkOnly`はSampleを選ばず、SDK生成とその1ケースを確認する。既定のSample両Runtimeと、`-SdkV2`によるSDK追加は維持する。

`DevelopmentController.Play`はSource / 製品のinventory変更やRunner終了を検知すると、完全Snapshot同値の候補Runnerを作ってClientを交換する。これはRuntime固有の切替ではない。Source inventoryには`src / eng / assets / tests / spec / third_party`が含まれるため、計測中の文書編集も再Buildの原因になる。probeはPlay完了後の実Client、Tick、GPU接続のPresent数を基準に取り、Tick差分3と実Present差分3、通常画像転送0を確認する。実行中はこれらのSourceを編集しない。

通常はRunner接続4・GPU producer / consumer各3。Playでexact交換が発生した場合は接続5・各4となり、追加交換のSnapshot同値・PID変更のreceiptを必須にする。資源数を無条件に緩和せず、成功したPlay交換と必須の再起動から期待数を算出し、全資源の回収を確認する。

低水準の接続入口は`Engine.DebugConsole --game-development --screen-pipeline-probe --pipeline <owned>`。通常の可視起動では既存の`--game-development --gpu-game-view --pipeline <owned>`と、root / dotnet / project / runtime / input / shaders / development-shaders / output引数を使う。

専用probeの対象は、4 History / Motion / 相対Resourceの所有・出所、3 Tickの実1080p Present、通常画像転送ゼロ、完全Snapshot、2別PIDのcold同色、成功Reload / 再起動の同じcold蓄積順による表示一致、不正候補保持、GPU / NT handle回収。診断のbounded extentと1080p表示のHistoryは独立している。

## 限定範囲

単一View・不透明rigid・Nearest donor・固定Gravity Gate Scene / SDKを維持する。広いSceneの画質、反射元Motion、skin / deformer / 透明、任意Camera編集、GPU pixels checkpoint、動的Entity登録、他Target実行、SDK NativeAOT、長期安定60FPS・物理scanout、LLM制作成功率、全旧回帰・CI・正式保存点はこの統合probeの認証対象に含めない。
