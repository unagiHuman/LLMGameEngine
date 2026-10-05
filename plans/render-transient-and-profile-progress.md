# 一時Bufferの実メモリ共有と外側計測の軽量化

2026-10-05。「のこっている残務にとりかかってください」で、制作ロードマップ10.14の実メモリ再利用と外側CPU／pipe計測へ着手した。[資源共有契約](../spec/render-transient-reuse-v1.md)、[計測ログ契約](../spec/gpu-profile-output-v2.md)を参照する。

## 実装と制作入口

作者が公開C#で指定した`FrameTransient`の数値float4 Bufferだけを、同容量・非重複の使用区間で共有する。通常Capture／完全診断／GPU-onlyの3 Graphの寿命を照合し、descriptor生成前に実slotを確定する。初期確保もslot単位で行う。既定Retained、History、色出力、Imageとpackingを保持し、論理StorageBudgetやStandard／Extended、DPV512KiB／wire4MiBを緩めない。

producer直後に全floatのIEEE-754 bitsをGPU検査し、途中のNaN／Infinityを上書き前に16Bのflagへ蓄積する。通常描画にはCPU転送を追加せず、候補／完全Capture／明示有限検査の時に取得する。失敗resourceからproducerを逆引きして診断し、失敗候補の旧Renderer／Revision／warm Historyを保持する。候補検査と保持取得を省略したメモリ削減ではない。

新しいowned製品は固定finite validatorを含む。以前のvalidator無しDPV6はphysical buffersを保持したまま読込・Target再Compileできる。`ForwardRenderer`／`PipelineDevelopmentSession.InspectTransientBufferReuse()`から実VkBuffer handle、slot、寿命と削減量を確認する。CLI owned Inspect／Catalogも能力と旧製品条件を明示する。

公開AO／SSR recipeには`ScreenSpaceEffectsOptions.IntermediateLifetime`を追加した。既定はRetained。明示FrameTransientではHi-Z3／raw AO／Temporal前のspatial AOを一時化し、Guide／Identity／resolved AOと4 Historyを保持する。Shader IR／演算／samples／steps／品質を変更しない。ゲーム側から取得が必要な中間値はRetainedを選ぶ。

opt-in profileはRenderer／Presenter所有の再利用UTF8 writerと参照数管理のappend handleを使う。全receipt／LF／同期Flush／エラー伝播を維持する。生存中のreaderはWindowsで`FileShare.ReadWrite`が必要。最後のownerがhandleを閉じる。logical Memory行はalias時に物理allocationを重複合計しない。reuse観測は一度生成し、各receiptへ記録する。

試験producerの1ms pipe pollingをcompletion待ちへ変更した。HWND consumerのmessage pumpは維持する。production Consoleは既に非同期読取・高解像度timer・completion eventを使い、通常gpuAdvanceのFrameも再利用している。試験のpolling差をproductionの2往復や通常停止の原因として扱わない。

## 主要結果

最終製品は`artifacts/render-transient-followup/build-core-v6`／`build-native-v1`、主要runは`integration-core-v2`／`integration-native-v1`。CoreCLR Buildは0警告／0エラー、NativeAOT Publishも成功。新しいscopeは両Runtime各86検査／21 Renderer正常回収、profile writerは各13検査。両Runtimeのscreen cold／warm／移動の全123 hashと両modeのowned全payload bytesが一致した。全Sourceのfreeze／CI／正式保存点や環境Probe Bake全般のRuntime一致とは分ける。

集計は`artifacts/render-transient-followup/summary.json`に最終製品のbinary hashと各原reportの範囲を記録した。最終製品の`final-image-CoreCLR`／`final-image-NativeAOT`も各88検査／10 Renderer正常回収。R32／RG32／RGBA32 packing／元channel全bits／foreign owner／全finite／現在値保存／別PID cold再生成／Extended24を維持した。新ImageのConsole統合の認証とは分ける。

- 独自の公開Copy／Compute／Image recipeでは一時3 Buffer→物理1 slot。通常1920×1080 GPU実行、明示有限検査、失敗候補、全保持値／History／Color一致、late readerによる2 slotへの増加、旧製品fallbackを確認。
- 上書きされるNaNを含む候補は、保持出力が全て有限でも拒否する。旧版のRevisionとwarm History pixelsを保持する。
- 実用Deferred／AO16／SSR16＋4／Hi-Z3／空間filter／4 Historyは一時5 Buffer→4 slot。cold→warm→移動の3frameで共通保持Tensor／全4 History／Color／Depth／exact IDの全bytesが一致。診断取得はHistoryとMotionをadvanceしない。
- owned DeferredはRetained464,845→Transient467,083bytes。固定validatorを含む完全製品で512KiB以内。通常画像readback／CPU画像転送0、実PresentとGPU／NT／process handle回収を確認。

|CoreCLR・実1080p割当（byte）|Retained|FrameTransient|差|
|---|---:|---:|---:|
|独自recipe resident／初期peak|597,893,472|531,538,304|−66,355,168（約63.28MiB）|
|Deferred recipe resident／初期peak|917,678,632|884,501,064|−33,177,568（約31.64MiB）|

validator flag／readbackの32byteも含む実allocation比較。GPU driver全VRAM使用量とは分ける。共有対象の算術量だけでpeak削減を認定していない。

|CoreCLR・2秒warmup＋3秒実Present|Retained|FrameTransient|
|---|---:|---:|
|Deferred全GPU平均ms|11.216|11.517|
|Post平均ms|10.827|11.127|
|実Present/秒|66.249|64.904|
|frame p95 ms|16.699|17.924|
|frame最大ms|18.885|18.378|
|consumer＋protocol平均ms|1.643|1.641|

メモリは削減したが、全float scanの費用がありGPU平均は約0.30ms増えた。短時間平均60超と長期安定60を区別する。両caseが同じ新profile writerを使うため、この表はwriter／pipe改善の変更前後比較ではない。代表DeferredはCascade／Fog／Probe追加前の既存recipeで、環境統合全体の速度認証ではない。

AOの要求時診断はRetained caseでraw、Transient caseで保持resolvedから取得する。`Signals.AoResource`に出所を記録し、値の段階差を画質差として比較しない。画質一致の判断は別の64×48全保持値比較による。

同じ全receipt256回のCoreCLR部品計測では、allocation21,102,088→0bytes、230.899→41.607ms。最初の部品runは171.919→59.502ms。準備後のserialize／append部分の測定であり、GPU速度や長期FPSを認定しない。

NativeAOTの同Deferred割当はCoreCLRと同byte数。2秒warmup＋3秒の実PresentはRetained67.055→Transient64.862回／秒、全GPU11.218→11.719ms、frame p95 16.629→17.674ms、最大19.060→18.204ms。NativeAOTでもメモリ削減とGPU時間の増加を分ける。profile部品はallocation21,101,864→0bytes、135.521→17.548ms。

## 再現と残務

`eng/verify-render-transient.ps1 -OutputDirectory <new> -ProductDirectory <built-probe> -ShaderDirectory <fixed-shaders> -Runtime CoreCLR|NativeAOT [-Present]`。Buildを暗黙に行わず、GPUとBuildは排他で実行する。公開制作例は[独自資源構成](../src/Engine.Rendering.PipelineProbe/TransientReuseChecks.cs)、[Deferred比較](../src/Engine.Rendering.PipelineProbe/TransientScreenChecks.cs)。

初回fixtureの未定義Material preset／同名ID、1080p論理Budget超過、一定色によるPresent診断の非constant条件違反は原runを保持し、valid preset／別ID／予算内構成／変化する画像へ修正した。既存guardは緩めていない。`transient-core-v1/v2/v3`／`integration-core-v1`等の失敗を成功集計へ混ぜない。

次は少channel数値演算ABIとGuide copy削減、通常Consoleのframe metadata allocationと逐次Fence待ちを計測して改善する。描画機能では一般Computeの型付きShadow bindingを先に公開し、影付きFog→Shadow付きProbe Capture→Projectionの値更新／camera移動→Probe provenance単独保存と再Bakeへ進む。今回Fog／Probeの機能を拡張済みとは扱わない。Consoleの新Image構成統合、長期安定60、一般品質／LLM制作pilot／DF5、他Target／全旧回帰／CI／正式保存点は別の受入に残す。
