# Scene変化からの動的GI — 単一Probe runtime更新

更新: 2026-10-07。ユーザーの「動的GIまで進めるなら進めて」に対応。[公開C#・最新性契約](../spec/dynamic-gi-runtime-v1.md)。標準C#制作→型付きSource/Shader/Pass/Resource→背景実行→診断・保存の境界を維持する。R11の単一donor・単一bounceを実行中のScene変更へ接続し、Lumen全体の完成とは区別する。

## 実装した範囲

- `DynamicGiSource.Create`が作者のdirect/emission-only Capture SceneをGPUなしで検査・私有固定する。全実geometry、Material/Light/emission値、明示Shadow、recipeと完全hashを使う。Tickだけの変化やGI自身のAsset更新をdirty理由にしない。公開Sourceを作るのは受理したScene変更時である。
- `DynamicGiRuntimeController.ObserveSource/Advance`は実行中1世代＋最新要求1件を保持する。同hashの再通知で未反映要求を消さず、中間要求を集約する。最小開始間隔、全pair Bake budget、active reservation＋別の最新Source payload、既存single background laneを検査する。
- Capture→SPB/SPV完全化→受理値へrebase→GPU候補→idle採用→退役回収を背景で進める。通常Drawと旧GIは継続し、部分Cubeや一部outputだけの更新を公開しない。背景Capture Advance間の指定yieldも実装した（前工程のCapture loopには休止がなかったため、その計測を本変更後の証拠には使わない）。
- 既定はstrict current hash。明示`AllowSnapshotLag`だけが同scope/identity/recipe内のSource差を許し、固定Capture開始clockからの最大ageをPrepareとCommit直前に検査する。現在とcapturedのhash・revision・ageを別receiptへ記録し、旧snapshotを現在Sourceとして扱わない。
- CodeEpoch/Branch、Capture/Display Scene ID、Run/Build/Asset/Sim/Render epochとrecipeを検査する。表示Asset/RenderEpochは独立表示世代。scope変更は旧Controllerを取消する。Cancel/DisposeはJoinせず、Completionは実回収までを含む。取消時は重量Source/未採用世代参照を外し、最後の軽い診断receiptを保持する。
- 採用成功だけで`Archive`が変わる。旧warm保持・owned TPB2保存、関連追加照明output、既存公開Shader製品を使う。Catalog v39 / 21契約 / 32,745 UTF8 bytes、Plan15、旧TPB2/DPV/wire容量は維持した。

## 代表確認と原本

`artifacts/dynamic-gi-runtime/`:

|原本|結果・役割|
|---|---|
|`build-v1.log` / `products/probe-v1`|初回Build、0 warning/error。|
|`api-v1.json`|54 CPU/API検査成功。Catalog更新前の中間製品。|
|`build-v2.log` / `products/probe-v2`|最終のproduction・fixture、0 warning/error。|
|`api-v2.json`|54 CPU/API検査成功、Catalog v39 32,745 bytes。|
|`gpu-core-v1/probe/report.json` / `summary.json`|Windows CoreCLR / RTX 4070 Laptop GPU、代表GPU54検査成功。|
|`gpu-core-v1/statistics.json`|短いAdvance/Draw測定と割当・回収集計。|
|`gpu-core-v1/probe/light/emission/door.{tpb,rgba}` / `final.tpb`|完全世代・実出力、保存済みcold再構築の入力。|

Capture16pxの同じ部屋、48×32の間接Diffuseだけを表示するreceiverを使った。直接光2倍→間接照明の全RGB energy2倍、赤発光→red成分増加、実扉移動→visibility Depth hashと出力pixel変化を確認。各主照明と追加outputは同じ値を出し、受理済みgain .8を保持した。更新中Cook countは8→8で再Cookなし。

strictではactive Sourceの後に2つの変更要求を送って中間をまとめ、古い完成世代を採用せず最新revision7へ追いついた。途中の旧Archive/画面/warm Historyを保持した。明示lagではrevision20をcurrent21に対してage1で採用し、`CurrentSourceMatched=false` / `SnapshotLagAllowed=true`を記録した後にcurrent21へ追いついた。候補Prepare開始後にSourceを変えageを8超へ進めた場合はCommitで拒否し、旧GPU/Archive/warmを維持した。clock逆行、code/branch scope変更による取消と取消終端、staging参照解放も確認した。

883通常Drawで返却画像bytes0 / readback pass0。取消回収中も旧Drawを続けた。owned coldのRGBA一致、正常回収22観測のCreated=Destroyed=3,230 / live0 / allocation0 / poisonなし。成功した全単一ownerの最大peak allocationは3,074,320 bytes、表示ownerの最大割当は1,057,208 bytesであり、driver/process全体の容量や同時合計peakを意味しない。

|短時間観測|値|
|---|---|
|Source更新→Capture/Prepare/採用/退役を待つwall（light/emission/door）|577.287 / 299.070 / 304.513 ms|
|owner Advance 874 samples|中央値 .0032 / p95 .0124 / 最大3.5192 ms|
|通常Draw 883 samples|中央値 .6703 / p95 2.7056 / 最大38.9683 ms|
|scope変更＋取消呼出し|1.3211 ms（新Source作成・拒否確認を含む）|
|Post GPU時間|未取得。normal Draw receiptのPassTimingsが空であり0とは扱わない。|

作者clockはpoll中固定し、移行時に明示増加した。age1はwall1frameの証明ではない。Draw最大38.9683msが残り、安定60FPS・性能改善を受入済みとしない。GPU initializationのhost停止は前工程の残課題である。

日常確認:

```powershell
./eng/verify-dynamic-gi-runtime.ps1 `
  -OutputDirectory artifacts/dynamic-gi-runtime/<new-run> `
  -ProbeProducts <built-CoreCLR-PipelineProbe-directory> `
  -Gpu -Shaders artifacts/render-authoring/integration-v4/run-CoreCLR/fixed
```

作者向けCLIは`eng/engine.ps1 render probe dynamic-gi-runtime --output <new-directory> --shaders <fixed-directory>`。Build再利用経路は既存CLI共通基盤を使う。新helperはPowerShell構文確認と今回GPU実行済み。CLI routerは構文・分岐を確認し、別の同一GPU重複実行はしていない。

## 次の工程

1. runtime Source/schedulerをRunner ownerの受理Scene変更から作り、前工程のConsole staged Asset／共有Game Viewへ自動接続する。Capture依存identityと表示TPB identityを分離し、GI反映の自己更新ループを避ける。
2. 常駐Capture context/Device再利用、Cube/descriptor部分交換により再初期化と採用の停止を減らす。GPU/host時間・同時VRAMを短く分けて測る。
3. Probe複数配置・dirty領域・優先度、一般Sceneの漏れ/遮蔽品質、更新結果の時間blendと遅延品質を評価する。
4. GPU積分、広域更新/streaming、ray対応、多bounceへ拡張する。未対応Targetは具体的に拒否し、型付き公開契約から組み立てる。

今回のControllerはoffscreen Session限定。Consoleの毎Tick自動GIは未接続、前工程の手動Bake→共有表示は既存機能。1080p/実Present/長期60、NativeAOT/SDK/他Target、全旧回帰/CI/正式保存点/LLM制作成功率の追加受入はしていない。2 Probe完全保存容量の延期を維持する。Build/GPU中のSource編集はなく、依存閉包の独立snapshot監査は今回要求・実施していない。Commit/branch変更は行っていない。
