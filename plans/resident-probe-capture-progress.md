# 常駐Capture・Device再利用と表示切替待ちの削減

2026-10-07の依頼「Captureの常駐化・Device再利用と切替待ちの削減」に対応する。[前工程](development-automatic-gi-progress.md)、[公開C#・所有・操作契約](../spec/resident-probe-capture-v1.md)を参照する。原104週のW70／W75、UE対応表R11／R13／A10に関係する限定改善で、一般GI品質や長期60FPSの認証とは分ける。

## 実装

- 公開`DynamicProbeCaptureContext`をScheduler／Runtime／背景Captureへ接続。同じCapture製品・recipe・固定Mesh／Material・画像依存でRenderer／Deviceを保持し、値・World・Instance変更を次の6面Captureへ渡す。依存変更は背景再初期化。宣言Mesh／MaterialはInstance無効時も保持する。
- 世代終了ごとに単一背景laneを解放する。contextは常駐threadやlaneの占有を要求せず、候補準備を妨げない。Disposeは取消要求、Completionは実回収を含む。Capture後の未完了世代取消も、その世代のidle ticketだけをinvalidateする。
- ConsoleのDevice／Swapchainを維持したまま3 slotをimportする。producer採用前は旧importを保持し、新旧exact IDとScopeを検査。採用後に旧importを破棄し、旧IDの明示ackでproducerを背景回収する。
- pending新接続／retired旧接続の終了ackを分離。採用済み候補のset取消による誤回収を防ぎ、未ackの汎用Disconnectを拒否する。
- Captureのlive lifetimeと固有Device退役を別ledgerへ記録する。保持中のlive資源をteardown成功として数えない。共有切替のPrepare／Import／Commit／Retireとnative確保差を直近16件へ記録する。

通常のpublic制作APIと既存の完全Asset・最新性検査を使い、Sample専用Shaderや固定Pass列を増やしていない。Catalog v41、21契約、Plan15／Shader ABI／既存保存・wire予算を維持する。

## 検証・計測

同じ最終Console製品で、`reuseCaptureDevice=false`＋`--gpu-recreate-consumer`の対照と、既定の両再利用を順番に実行する。条件は前工程と同じ16px Capture、実GravityGate ground／gate、単一Probe、1920×1080共有表示。更新wallはCapture／積分／GPU候補準備／最終Asset診断／表示接続を含む。

原本は`artifacts/resident-probe-capture`へ保存した。最終`products/console-v2`のBuildは0警告／0エラー。Windows CoreCLR対照`console-baseline-v2`は33確認、再利用`console-resident-v1`は34確認passed。API54確認とCatalog v41／21契約／32,653 UTF8 bytesを確認した。NativeAOT Runner publish成功、CoreCLR／NativeAOTの設定・scalar観測・新旧ID requestのsourcegen roundtripも成功。Nativeの自動GI全GPU確認とは分ける。

2世代の完全採用、Play中の旧Tick／実Present継続、strict Source stale拒否で旧TPB／epoch／共有接続／warm History保持、exact Restartの別PID1080p再表示を確認した。再利用runでは、新import後の誤った旧IDによる採用を一度拒否し、旧import・native counters・受理viewが保持され、正しいIDで採用できることを確認した。通常表示は画像readback／CPU画像転送0、GDI scanline0。

|観測（ms）|対照 初回|再利用 初回|対照 gate除去|再利用 gate除去|
|---|---:|---:|---:|---:|
|更新全体wall|2,679.467|2,557.264|2,144.387|3,225.882|
|epoch採用を伴うsample間隔|560.589|312.700|526.834|293.117|
|全sample間隔最大|560.589|369.079|526.834|1,409.426|
|全sample間隔中央値|7.229|10.874|6.056|7.010|
|最終assetCommit IPC|171.639|228.434|163.560|216.755|

これは同じ最終製品・同条件の各1runであり、平均的な速度改善やUIだけの停止時間ではない。初回は双方ともCapture Deviceを作る。再利用側のgate更新ではそのDeviceを維持したが、epoch採用より前のcandidate準備中に1,409msのsample停止が発生し、更新全体は悪化した。この停止は新接続のPrepare／Import／Commit区間ではない。producerの通常gpuFrame／gpuAdvance receiptに100ms超はなく、hidden hostのPresent／message pump／pollを含む区間の詳細原因は未分解。無hitch・安定60FPS、全体更新高速化を認証しない。

共有接続再利用のTotalは45.730ms／34.827ms。内訳はPrepare26.300／23.035ms、import3.761／.516ms、Commit7.200／10.558ms、Retire .638／.361ms。初回Totalには誤旧ID拒否の7.162msを含め、隠して除外していない。consumerの切替ごとの追加native確保は各12個（3 Image・memory・2 Semaphore）。Device／Swapchainの生成は両採用で0回で、Restart時は通常の再生成を使う。最終assetCommitを含む採用sample間隔は約44〜45%短縮したが、最終Capture／完全frame検査の費用は増えており別の残務である。

Capture3世代は対照Renderer3に対し、再利用context1・CreatedRenderers1・ReusedGenerations2・Reinitializations0。3世代で同じDeviceGeneration、同じCreated132／Destroyed19のlive Snapshotを保持し、最後に1回だけ回収した。保持native allocationは2,945,080bytes（約2.81MiB）。これはlogical staging予算やdriverを含む総VRAMではない。新旧importの重なりによるconsumer native peakは53,084,160bytes（50.625MiB）、移譲の安全性のため旧importを採用前まで保持する費用である。

`cube-comparison.json`は正規TPB／SPB／SPV／CUB1をCPUで読み、Diffuse864bytes、Specular全4mip8,160bytes、visibility24,576bytesの計33,600bytes／8,400 float／全36 face-mipが全bits一致。3 CubeのContent SHAも一致。TPBのSource／Run等の署名差、DPV内の重複Cubeは別inventoryへ分けた。表示RGBA全画素の対照一致やCapture更新中の全GPU時間をこの比較から認証しない。

`performance-summary.json`に時系列集計、`recovery-summary.json`に固有ownerの回収集計を記録する。source-freeze前後の714 C#／project／build設定ファイルは変更0。helperのconfig／Capture製品／入力TPB／Console DLLも前後一致。文書・artifact追加はSource凍結に含めない。

再利用runのDeviceGeneration付き11 Renderer（context1を含む）はCreated=Destroyed2,196、startupの別ledger1件93／93を加えた観測12 ownerは2,289／2,289、全live0／allocation0／非poison。対照はDeviceGeneration付き10 owner2,064／2,064、legacy Capture3件396／396、startup1件93／93で、観測14 owner2,553／2,553。legacy Captureの旧receiptにはDeviceDestroyed／wait値が無いため、その欄を成功値へ補完していない。単数teardown・世代別live lifetime・background TeardownsとRetirementsの重複を除いた。

consumerは対照4 owner86／86→再利用2 owner68／68、NT handleは双方36／36。producerは双方4 owner、export36／36・process4／4・Outstanding0。Dispose後のConnectionIdはnullなので、producer集計のidentityは背景観測とsidecarのDeviceGeneration対応を使い、失われた接続IDを捏造しない。exact IDの採用／退役は成功したwire receiptで別に確認している。consumerの最大single-owner native peakは対照33.223MiB→再利用50.625MiB、最大single-Renderer peakは双方453.169MiB。同時の全process／driver／総VRAM peakは未取得である。

`console-baseline-v1`は最初のConsole Buildで`EnableGameDevelopment=true`を指定し忘れたため、development CLIの入口がない製品で即時終了したfailed原本。正しい最終v2製品で両対照を実行した。レビューで検出したpending共有の終了ack、採用済み候補の取消所有、Capture後取消のidle ticket回収も最終Build前に修正した。測定失敗を基準緩和で成功にしていない。

再実行は既存`eng/verify-development-automatic-gi.ps1`を使う。対照には`baseline-config.json`と`-RecreateConsumer`、再利用には`resident-config.json`を指定し、その他の固定Capture／入力TPB／Shader／InputとConsole製品は前工程と同じ入口を使う。各runは未使用の新しいOutputDirectoryを指定する。Probe Shaderの再Cookを要求しない。

## 残る工程

表示producer候補のDevice／Pipeline再初期化と、同期の最終診断Capture／完全frame検査は残る。一般producer Deviceのpool化、既存GPU資源への完全世代更新、最終Capture重複／wire負荷を次の測定対象とする。Probe更新にはHDR／Depth readbackとCPU積分が残り、通常表示の画像転送0とは別である。

一般Sceneの漏れ／遮蔽・連続変化の画質と時間blend、複数Probe／GPU積分／streaming／ray／多bounce、SDK／Native自動GI全GPU／他Target、1080p長期60・LLM制作評価、全旧回帰／CI／正式保存点は後続。2 Probe完全保存容量の延期を維持する。commit／pushは行っていない。
