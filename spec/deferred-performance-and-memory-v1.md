# Deferred全体のGPU時間とメモリ削減 v1

作成: 2026-10-05（日本時間）。ユーザー依頼「Deferred全体のGPU時間計測とメモリ削減をよろしく」の事前契約。既存の[Deferred制作](deferred-pipeline-v1.md)と[Console／Reload統合](development-deferred-pipeline-v1.md)を維持し、通常の実行資源と計測を改善する。記載した確認方法は受入範囲であり、実行結果・削減量・性能達成の証拠ではない。実測値と失敗runは別の進捗資料へ記録する。

## 対象と維持する制作契約

Windows x64、同GPUのConsole／Runner画像共有、固定1920×1080 producer、CoreCLR ConsoleとSampleゲームのCoreCLR／NativeAOTを対象とする。同じowned DPV5／Plan10から、G-buffer Geometry、作者照明、typed numeric Guide、Hi-Z／AO／SSR／空間filter／Temporal、4 History、作者Post／UIと最終画像を実行する。

Scene／Camera／Material／Light／Shader／Pass／Resourceの公開C#宣言、Shader IR／製品、任意channel配置、作者Uniform、History初期値・Store元、GPU結果と権威あるSimulationの境界を変えない。特定Sampleの分岐、Pass削除、品質・解像度・march数の変更、暗黙の代替による削減は行わない。構成の保存512KiB／展開8MiB／製品1MiB、wire4MiB、専用Deferred／一般数値Bufferの個別予算は維持する。

## 削減する資源

最適化はDeferredを持つRendererだけへ適用する。既存Forwardのallocation／表示契約を変更しない。比較用に `ENGINE_DEFERRED_LEGACY_ALLOCATIONS=1` を持つRendererは旧容量の確保を使い、通常は未設定で最適化する。同じ実行ファイル・製品・宣言を使ってallocation方式だけを比較する。この環境変数は診断用で、DPV／ゲーム保存内容や制作APIへ追加しない。

| 対象 | 通常のDeferred確保 | 要求時・維持する意味 |
| --- | --- | --- |
| 未実行ForwardのColor／Depth／ObjectId | 1×1のdescriptor互換placeholder | 実画面のDepth／exact IDは同frameのG-buffer。placeholderのpixelsを画面・診断へ採用しない |
| legacy Shadowの512／128用画像 | 1×1のdescriptor互換placeholder | 共通frame ABIと既存keyを維持。旧互換Shadow診断は従来どおりhostで512／128角clear-oneを生成 |
| 旧Forward診断readback | 初期16bytes | Deferred完全診断時にDepth＋ObjectIdの必要bytesだけへ拡張。legacy ShadowのGPU readbackは追加しない |
| Pipeline Color readback | 初期16bytes | Color Capture時にOutput幅×高さ×4bytesへ拡張 |
| `packed`出力 | Output幅×高さ×4bytes | 既存mode5 ShaderはRGBA8を1 uint／pixelへpackする。余分な3channel分だけを除く |

placeholderは実Image／Viewとして所有し、Framebufferの寸法も画像と一致させる。作者照明が要求する独立Directional Shadow画像、G-buffer全attachment、lighting HDR／numeric Guide、Surface sampled image、8本のHistory read／write buffer、全公開中間Tensor、最終画像、共有3slotを縮小・省略しない。

readback拡張はcommand記録とdescriptor／barrier使用より前に必要容量を確保し、既存のowner threadとGPU完了Fenceを守る。確保済みstagingは後続要求に再利用する。GPU使用中の資源を解放せず、失敗時は既存poison／安全なteardown規約に従う。要求後のstaging増加は削減が失われた不具合ではなく診断の実容量として記録する。

通常 `DrawPipeline`／`DrawSharedGpuFrame` は画像readback／CPU画像転送0を維持する。`CapturePipeline`、保持frameの完全Capture、`ReadPipelineTensor`／`ReadColorHistory`／`ReadDeferredGBuffer`／`ReadDeferredLighting` は従来の全値・ROIを取得できる。公開Tensorをframe後に読むため、単純なPass寿命aliasで過去の出力を上書きしない。`packed`は既存の公開Tensor取得対象外である。

## 全Deferred GPU時間

既存のPost-only timestampへ、Geometry Raster、照明側の独立Shadow（宣言がある時）、作者Lighting Compute、numeric Guide Computeのtimestampを加える。Stage名は実producer／Pass IDと対応させ、Source draw revision、完了submission、QueryPool／index、raw tick、timestampPeriod／validBits、取得resultを保持する。利用不能なQueryは理由付きnullで返し、0msとして成功扱いしない。

Queryはopt-inのGPU profilingで記録し、既に完了したsubmission Fence後に結果を読む。Query取得のための追加GPU待機・画像readbackを行わない。Source Stageの記録は通常の3／4serial submissionを増やさず、保持frameのCaptureもGeometry／History／Motionをadvanceしない。値取得のCPU費用、Fence待ち、共有copy、consumer Presentはそれぞれ区別して観測する。

全体には次の異なる値を残す。

- **GPUの各区間合計**: 各submissionで最初のstart→最初のend、その後は前のend→次のendの完了差分で区分する。Source区間とPost区間を加算し、独立top／bottom spanの重なりを二重加算しない。
- **Deferred全span**: Geometry最初のstart→Post最後のend。3／4つの直列submission間にあるCPU／Fence／Queue待ちも時間軸に含み得るので、区間合計のGPU仕事時間と同一視しない。
- **producer CPU外側時間・consumer／実Present**: command記録、JSON／IPC、profile保存、共有copy、Fence待ち、consumer処理を含む実経過時間。GPU Stageだけの時間へ混ぜない。

tick差は有効bitをmaskし、timestampPeriodからmsへ換算する。同じGPU／Queueの記録から求め、consumerの別Device clockと無条件に引き算しない。producer共有copyや診断submissionはDeferred Post最後のendの外側として分離する。

## 比較と完了判断

同じSource／製品／owned payloadからbuildした実行ファイルで、legacy確保と通常最適化を切り替える。比較中にsrc／eng／assets／tests／spec／third_partyを変更せず、Build／GPU操作は排他で実行する。旧原本を上書きせず、baseline・optimized・失敗runを別保存する。

1. **bounded数値・画像**: 64×48の同じScene、Camera、Uniform、History初期値、蓄積順で、全公開中間Tensor／HistoryとColor／Depth／exact ID／互換Shadowのhashを比較する。CoreCLR／NativeAOTのbaselineと最適化を照合し、Draw後の保持取得が非advanceであることを確認する。
2. **CoreCLR Consoleの1080p比較**: 同じowned DPV5とゲーム入力で2秒warmup＋6秒の観測をlegacy／最適化に実行する。実 `vkQueuePresentKHR` 完了回数、実経過時間、producer外側時間、Source／Post GPU区間、全span、Query result、通常画像転送0、native allocationを保存する。計測中は画像Captureを要求せず、必要な画像・完全Snapshot・Tensor診断は計測外へ分ける。
3. **NativeAOT Console最適化**: 同じ範囲の共有1080p表示・GPU時間・allocation、保持Capture、正常終了後のproducer／consumer GPU資源・NT／process handle回収を確認する。NativeAOTのlegacy長時間対照やSDKの全再確認はこの工程へ自動追加しない。

容量はnative allocatorで観測した現在bytes／peak bytesを使い、constructor・通常Draw・要求時diagnostic後を区別する。論理幅×高さ×bytes、Vulkan memory requirementsのalignmentを含むallocation、Dedicated MemoryBudget、driver全VRAM使用量を混同しない。初期placeholderと要求後stagingの差も内訳へ残す。

完了判断は、元の構成・全公開値を維持した削減、全Deferred時間を実Stageへ対応付けたQuery取得、実1080p Presentと通常画像転送0、GPU／共有handle回収で行う。短時間のPresent回数を長期安定60FPS、物理scanout、一般Scene品質の認証へ広げない。他Target、変更code Reload、SDK NativeAOT／Console本体AOT、一般Image形式・compact G-buffer、Clustered／Hybrid、LLM制作評価・DF5、全旧回帰／CI／正式保存点は別工程とする。
