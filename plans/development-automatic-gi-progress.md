# 受理済みSceneからの動的GI・Console共有表示

2026-10-07。ユーザーの「つぎよろ」で、前工程の[動的GI runtime](dynamic-gi-runtime-progress.md)をRunnerの受理SceneとConsoleへ接続した。[公開C#・操作契約](../spec/development-automatic-gi-v1.md)。R11の単一Probe／単一bounceの開発経路であり、Lumenの全品質・長期60FPSの完成とは区別する。

## 実装した範囲

- `DynamicGiSceneCapture`が作者のObject ID、Material→Capture Program role、Mesh依存とowned direct/emission-only製品を受ける。受理済みSceneの意味値と依存hashからSourceを作り、Tickや表示TPBの採用だけで再Captureしない。任意表示ShaderからCubeを推測して除去せず、Capture製品のdefaultsを明示使用する。影付きrecipeは初回helperで具体的に拒否する。
- `DynamicGiCaptureScheduler`は表示Rendererを持たず、active1＋最新Source1、開始間隔、pair予算、payload予約、single background lane、取消Completionを公開する。完全SPB/SPVだけをReadyにし、strict／明示lagの固定開始clock・最大ageをPrepare、poll、最終Capture後のCommit直前に検査する。
- Capture依存identityを表示TPB／epochから分離した。Run／Build／Code／Sim／branch、Capture依存、recipeの変更は旧Scopeを取消し、回収完了後に新Scopeへ進む。Mesh／Texture差替えを許可lagの内容変更として跨がない。
- generic `IDevAutomaticAssetProvider`に小さい`automaticAssetPoll`、scalar観測、process-local候補を追加。Runner ownerの受理済みSceneから通知し、既存staged Asset CAS／64KiB metadata上限／最大2 private Rendererを使う。成功した完全State採用後だけ同ownerでpublicationをAckする。
- Consoleのopt-in `--automatic-gi <config.json>`から背景更新と共有Game Viewを自動接続。更新中の旧Tick／Present、成功時のcold History・完全Snapshot、再接続とexact旧connection ack後のproducer回収を維持した。設定はRunner再起動へ引き継ぐ。
- `WithDeferredMemoryBudget`で作者が保存Planの専用予算をCookなしで明示変更できる。Shader製品・Pass・Resource・Historyを保ち、宣言hashを更新する。既定64MiB／上限256MiBを変更せず、代表fixtureだけが明示256MiBを選ぶ。

公開入口は[最小C#例／config／所有・最新性](../spec/development-automatic-gi-v1.md)と`eng/engine.ps1 shader catalog --id material.environment`。Catalog v40、21契約、32,667 UTF8 bytes、Plan15、既存DPV／TPB／wire上限を維持した。

## 代表確認と原本

原本: `artifacts/development-automatic-gi/`。

|原本|結果・範囲|
|---|---|
|`build-console-v8.log`／`products/console-v8`|Console Build、0警告／0エラー。|
|`console-core-v3/console/report.json`|Windows CoreCLR Console／Runner、実共有GPU、30確認passed。|
|`console-core-v3/console/automatic-gi-measurement.json`|252個のbounded時系列、strict stale拒否、更新全体のwall。|
|`console-core-v3/console/automatic-accepted.tpb`|完全Probe＋visibility、主照明と追加出力を含む受理済み所有保存。|
|`console-core-v3/console/connection-*/runner/renderer-evidence`|Capture／background／producer／最終ownerの回収原本。|
|`build-probe-v3.log`／`api-v3.json`|最終Catalog metadataのBuild 0警告／0エラー、CPU/API54確認passed。|
|`publish-runner-native-v1.log`／`contracts-{core,native}-v1.log`|NativeAOT Runner publish成功、両Runtimeの新scalar観測・設定sourcegen roundtrip成功。Native自動GI全GPU統合の認証ではない。|

代表SceneはGravityGateの実ground／gate（Object ID2／3）を明示選択し、sphereとUIを除外する。既存16px Capture／単一Probe製品を使い、表示は実1920×1080。固定Roomの旧Depthから現在geometryへ更新し、実gateのField4変更でSource／Depth世代が変わることを確認した。主照明と明示追加outputは同じ完全世代である。Tickだけ、除外sphereの移動、GI自身のmanifest／epoch更新では新Captureを起動しない。

準備中にgateを戻した古い候補は`PROBE_CAPTURE_SOURCE_STALE`で拒否した。旧TPB bytes／epoch／共有connectionを保ち、拒否直前に温まった受理ownerのHistory generationを保持した。exact Restartで同Snapshot／TPBを別PIDへ復元し、新connectionから1080p実Presentを確認した。

通常共有表示は画像readback／CPU画像転送0、GDI scanline0。必要時Captureと診断はreadbackを使う。4consumerの回収はCreated=Destroyed86、NT handle36／36。producer export36／36、process handle4／4、Outstanding0。重複receiptを除く14Renderer owner（Capture3を含む）はCreated=Destroyed2,535、全live0／allocation0／非poison。単数Capture receiptと3件ledger、final disposeとlegacy退役末尾、backgroundのTeardownsとRetirements.Resourcesを二重加算しない。

|更新の短時間観測|初回実Scene|gate除去|
|---|---:|---:|
|更新開始から採用後pollまでのwall|2,820.3846ms|2,275.9853ms|
|受理Tick|0→120|169→299|
|旧connection内の実Present|2→118|9→134|
|sample間隔最大|719.6384ms|591.8031ms|

hidden hostのfixtureでTickとPresentを手動interleaveした。wallはCapture・候補準備・採用・再接続を含む累積時間で、通常Draw／poll一回の費用やUI停止時間ではない。sample間隔には表示切替とfixture処理を含む。無hitch・60FPS達成や従来比の高速化を証明しない。本工程は自動配線が中心で、全GPU区間時間／同時VRAM peakの再測定はしていない。

失敗原本を保持する。`console-core-v1`は小解像度Planの64MiB予算を1080pへ適用して`DEFERRED_MEMORY_BUDGET`で拒否した。作者が公開APIから明示予算を保存するfixtureへ修正し、既定／上限は緩めていない。`console-core-v2`はgeometry変更直後のcached Captureをwarmと誤認するfixtureで失敗した。受理済み旧ownerを新Tickで温め、拒否前後の同History generationを比較するv3で確認した。初回Buildのuint定数型／internal Pass参照等のfixture修正もログに保持する。

`api-v1/v2.json`はCatalog短縮時の既存探索リンク／APIの欠落を検出したfailed原本。既存情報を戻し、重複説明と例を短縮した最終v3がpassed。GPU確認後の変更はCatalog metadataとAPI fixtureの版識別であり、成功済みGPU suiteを無関係に再実行していない。新helperの前後一致はconfig／Capture DPV／入力TPB／Console DLLの4入力について確認し、全Source依存閉包の独立snapshot監査とは分ける。

再実行:

```powershell
./eng/verify-development-automatic-gi.ps1 `
  -OutputDirectory artifacts/development-automatic-gi/<new-run> `
  -ConsoleDirectory artifacts/development-automatic-gi/products/console-v8 `
  -Pipeline artifacts/dynamic-gi-runtime/gpu-core-v1/probe/final.tpb `
  -Configuration artifacts/development-automatic-gi/strict-config.json `
  -ShaderDirectory artifacts/render-resources/shaders-v1/a `
  -DevelopmentShaderDirectory artifacts/development-pipeline/integration-v2/development-shaders/a `
  -InputFile artifacts/probe-pipeline-development/integration-v1/input-fixtures/input-open.json
```

固定製品を使いCapture Shaderを再Cookしない。検証processだけ`NuGetAudit=false`でrestricted hostの外部audit取得を省き、production設定は維持する。

## 次の工程

1. 常駐Capture context／Device再利用、既存descriptor／Cube交換を公開所有契約へ接続し、再初期化と採用・consumer切替の待ちを減らす。host／GPU時間と同時VRAMを代表条件で分けて測る。
2. 一般SceneのProbe配置・漏れ／遮蔽品質、連続移動と許可lagの画質、結果の時間blendを少数Sceneで確認する。
3. 複数Probe、dirty領域と優先度、GPU積分、streaming、ray／多bounceへ拡張する。

設定watcher、任意作者Uniform／表示Lightingの自動Capture写像、影付きhelper、SDK、Native自動GI全GPU、他Target、長期60／LLM制作成功率、全旧回帰／CI／正式保存点は後続。2 Probe完全保存容量の延期を維持する。branch／commit／pushは行っていない。
