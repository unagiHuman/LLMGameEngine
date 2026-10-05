# AO / SSRの空間・時間統合とConsole接続

2026-10-04。「順番によろしく」の工程1・2。公開C#の組み立てを基礎とし、既存のHi-Z、精密化、空間filter、Temporalを接続する。[制作契約](../spec/spatiotemporal-screen-space-v1.md)と[Console契約](../spec/development-screen-pipeline-v1.md)を参照。正式保存点・UE全体の完成とは区別する。

## 公開構成

`ScreenSpaceEffectsAuthoring.Build`と`ScreenSpaceEffectsOptions`を追加。作者がScene、prefix、明示Buffer予算と品質値を渡す。Render相対3階層Hi-Z → Guide / exact Identity → AO16・SSR16 / refine4 → 3×3空間filter → AO / SSR別Temporal → 全色AO乗算・confidence付き反射加算を、既存の公開Shader / Pass / Resourceだけで構築する。

raw / spatial / resolvedの中間producer、4 History、Pass実ID・Shader定義・typed Parameterを返す。値変更は同IRの公開Parameter更新でCook / native再確保を要求しない。作者による別合成にも使える。固定エンジンPass列や特定Sampleの効果分岐は追加しない。

## 工程1の確認

- CoreCLR `artifacts/spatiotemporal-screen/run-core-v2/report.json`、NativeAOT `run-native-v1/report.json`：各44検査成功。
- 独立した空間・Temporal数値参照、移動 / jitter / registration世代、current SSR miss、camera cut、4 Store、保持診断の非advance、通常描画の画像copyなし、無効候補の旧warm保持、値noCook、現在値所有保存、別PID cold一致を確認。
- 各Runtimeのparent正常Renderer 4、別PID復元Renderer 1でlive / allocation 0。1080pのproducer / consumerのGPU・NT資源も正常回収。
- owned payload 482,498 B、展開5,299,351 B。512KiB / 展開8MiB / 製品1MiB上限を維持。両Runtimeの所有payloadは全bytes一致。GPU History pixelsを含めずcold復元する。

64×48の品質fixtureと1080p測定は`ReflectionThickness=.08f`を明示し、それ以外はAO16・SSR16 / 4・3階層の設定を使用した。helperの既定thickness `.02f`は変更していない。最初のCore run-v1は既定thicknessでfixtureのSSR hitを得られず失敗している。その原本を保持し、特定fixtureの作者設定を明示した。default品質や一般Scene品質の成功とは称さない。

## 1080pの代表計測

RTX 4070、Windows x64、2秒warmup＋6秒観測。実1920×1080のRender / Output、別PIDの共有画像・Semaphoreと実Swapchain Present。値更新・保存確認後のowned製品を使い、AO History weight `.7`・SSR weight `.8`、reflection thickness `.08`。通常観測区間に画像readback・CPU画像転送・診断を含めない。終了後のCapture / Tensor取得は別区間。

|Runtime|実Present / 秒|Pipeline GPU平均|frame p95|
|---|---:|---:|---:|
|CoreCLR|72.092|9.744 ms|16.113 ms|
|NativeAOT|71.833|9.817 ms|16.091 ms|

原本は各runの`present1080/measurement.json`。両runともAO occluded 320,370 pixel、SSR hit 84,240 pixelを測定後の明示Tensor取得で確認。短時間代表値であり、64Hzゲーム再生・長期安定60・全時間窓60以上・物理scanoutの認証ではない。GPU時間はbottom-of-pipe Query完了差で、overlapしたPass spanの総和と区別する。

数値8本209,433,600 B、4 Historyの二重buffer265,420,800 B。数値Bufferの256MiB予算はHistoryや画像・Motion・共有slot等を含む総VRAM予算ではない。Coreの追跡allocationピーク933,735,096 BはCPU stagingも含み、driver全体のVRAM使用量ではない。

## 工程2の確認

Console / SDKへowned Plan9、Render相対Resource、4 History / Motionを接続した。新規probeはHWND / GPU consumerの所有threadを維持してRunner I/Oを同期的に待つ。

|対象|主要検査|原本|
|---|---:|---|
|Sample CoreCLR|35|`artifacts/spatiotemporal-screen/console-integration-v3/sample-CoreCLR/report.json`|
|Sample NativeAOT|36|`artifacts/spatiotemporal-screen/console-native-v4/report.json`|
|SDK v2 CoreCLR|36|`artifacts/spatiotemporal-screen/console-sdk-v1/report.json`|

各caseで実1080p Present、通常画像readback / CPU画像転送 / 診断0、3 Tick・Present差分、完全Snapshotと4MiB wire、別2 PIDのcold同色、Reload / restartのRenderEpoch・接続交換・同じcold蓄積順での画像一致、壊した候補の旧State / frame / History / 接続保持を確認した。正常producer Rendererは各9・計27、consumer接続は各3・計9。live / allocation 0、export / process / consumer NT handleを正常回収した。

CoreCLRのv3結果は追加したPlay交換検査の前。最終probeのPlay交換・実delta検査はNativeAOTとSDK CoreCLRで確認し、無関係なCoreCLR本体のGPU反復は追加しない。最新scriptのNative集計42・SDK集計45検査も成功。SDKは`-SdkOnly`で生成ゲームだけを確認できる。既存入力fixtureは`-InputFile`（互換alias `-Input`）で再利用する。PowerShellの自動変数`$input`との衝突を避け、不要なfixture Buildを除いた。

初回integration-v1は既存の追加ProjectReferenceとlockの不一致（NU1004）で失敗。明示lock更新後、v2はprobe内await継続がGPU consumerの所有threadを変更し`GPU_SHARED_PRESENT_THREAD`で失敗。安全検査は維持しprobeのみ修正した。各失敗runを保持する。

integration-v3のNativeAOTは、並行した文書変更をConsoleのSource inventoryが検知しPlayでexact Rebuild / Client交換が起きた。正常な交換後のPresent counterとClientをprobeが誤参照して失敗。最終probeは実Clientへ再bindし、交換の完全Snapshot同値と実Tick / Presentの差分を検査する。成功したexact交換receiptの数から接続 / producer / consumer数を厳密に解決する。最終Native / SDK実行中はSourceを固定した。ConsoleのSource inventoryはspecも含むため、文書変更だけでもBuild cacheが無効になる現在の挙動は別の制作工程改善候補。

Material IDが品質fixtureとGravity Gateで異なるため、ゲームSceneでは既存fallback Materialを使う。fixtureのAO / SSR品質や72 Present/sをそのままGravity Gateの品質 / 60FPS達成とは称さない。保存するのは宣言・製品・現在値と完全Simulationであり、GPU History pixelsのcheckpointではない。

## 確認入口と次工程

工程1は`eng/verify-spatiotemporal-screen.ps1 -OutputDirectory <new> -ShaderDirectory <fixed/a> -Runtime Both -Present`。工程2は`eng/verify-development-screen-pipeline.ps1`にowned `integrated.dpv`と両Shader directoryを渡す。BuildとGPUは排他。

単一View・不透明rigid・Nearest donorを維持する。13制作/Tone Pass＋4 Storeが現在の容量境界。TAA / 追加常設診断を暗黙挿入せず、予算超過は拒否する。反射元Motion、階層ray traversal、広範囲動画品質、他Target、LLM制作成功率、CI / clone / 正式保存点は追加認証していない。

工程3では[静的Scene-local Probe GI](static-diffuse-probe-progress.md)を追加した。次は[公開Directional Shadow Resource](../spec/shadow-resource-extension-plan.md) → 新Lightへのtyped visibility接続 → Cascade。Lightmap、動的GI、画面外反射・Volume、Clustered / GPU-driven / Streaming / RTは後続。新Shadowを計画だけで実装済みとしない。
