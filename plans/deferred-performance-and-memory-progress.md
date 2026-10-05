# Deferred全体のGPU時間・メモリ削減の実装と実測

2026-10-05（日本時間）。ユーザー依頼「Deferred全体のGPU時間計測とメモリ削減」に対応。[v1契約](../spec/deferred-performance-and-memory-v1.md)、[追加のv2契約](../spec/deferred-memory-reuse-v2.md)、[Deferred制作・保存](../spec/deferred-pipeline-v1.md)、[Console／Reload統合](development-deferred-pipeline-progress.md)の構成を維持する。最新の追加結果を先に記載し、初回のShadowなし計測は後段の履歴として保持する。Windows x64／NVIDIA GeForce RTX 4070 Laptop GPUの限定結果であり、設計上の全Target・長期性能の達成とは区別する。

## 追加：3 Cascadeの計測、History初期化と診断pool

最新owned DPV5（494,121bytes、SHA256 `1a74cc6854504555f1d2ea7909f7642a0059d777e52ed47ed4458b6953a6f639`）を使い、3枚の64／96／128角Cascade、Hi-Z／AO／SSR／空間filter／4 History／Toneを計測した。Fog／Probeをこの主構成へ追加していない。宣言、製品、任意packing、解像度・品質、16公開Tensor、8 History bufferを維持し、前回の未使用Forward画像／packed／要求時readback削減も保持する。

変更を通常Deferredへ反映した。

- 非zero Historyの画面全体uploadを、raw float4の16byte seedからGPU内の非重複copyで展開。同じinitialのseedを共有し、非2冪の末尾まで初期化する。Reset完了後にseedを解放し、poison時はterminal teardownまで保持。`LastColorHistoryInitialization()` で実uploadとReset前・中・後のallocationを取得する。
- Geometry／Lighting／Guide／Shadowの要求時stagingをRenderer所有のTensor／History poolへ共有。各取得は完了Fence後に独立CPU配列へexportし、公開GPU出力を上書きしない。完全ColorとDepth／IDの同時copy用stagingは別に維持。公開 `ReadDeferredGuides` を追加した。
- 未使用の旧Forward UI native bufferを73,728→16bytesへ縮小。通常Pipeline UIは維持。
- owned宣言からGeometry、各Cascade、Lighting、Guideの実Pass IDを取り、同submissionのQuery順で完了差分を集計。各Shadowと合計、21 Post PassのGPU／CPU記録時間の分布、区間合計／全spanを保存する。

Direct公開 `DrawComposition`／`DrawPipeline` の後に完全Development Captureを取ると再描画してHistoryが進む既存接続の不足を検出した。History／Motion付きDeferredの完成metadataと入力を私有copyで保持し、同じ入力の診断をcopy-onlyへ接続した。公開Graphの配列改変が内部へ漏れず、未通知Mesh／Material変更は `RELOAD_UNANNOUNCED_ASSET` で拒否して旧frameを保持する。新描画・値変更・Resetでcacheを無効化する。Consoleの共有Drawへ毎frameの全入力copyは追加していない。

### 1080pの容量

両Runtimeの独立した1frame Direct容量比較は同じ数値を得た。通常GPU-only draw、256×256のHDR／Guide／Geometry ROI各1MiB、最大Tensor／4 History読出、warm Resetの順で測定する。

| native allocatorの観測 | 変更前の方式 | 通常方式 | 削減 |
| --- | ---: | ---: | ---: |
| 通常Direct draw後 | 917,885,016 B | 917,811,304 B | 73,712 B（71.984KiB） |
| 同じ診断後の現在量 | 954,208,344 B | 950,988,904 B | 3,219,440 B（3MiB＋UI） |
| warm Resetの一時upload | 66,355,200 B | 16 B | 約63.281MiB |
| 同試験のwarm Reset中のpeak | 1,020,563,544 B | 950,988,920 B | 約66.351MiB |

**通常常駐量、一時upload、診断保持量は別の削減。** 最大Tensor／History用31.641MiB poolを再利用し、3本の私有ROI stagingを除いた。8本のdevice-local History（253.125MiB）と公開出力は縮めていない。host-visible upload／diagnosticを含むエンジン管理native allocationであり、driver全VRAMやdevice-localだけの容量ではない。constructor途中のinitialization receiptも、完全構築後のwarm Reset peakとは区別する。

### 全GPU時間と実Present

同じ製品・固定4Tick画像確認、2秒warmup＋6秒の手動idle Tick／FIFO共有Presentを使用。新比較は `ENGINE_DEFERRED_LEGACY_HISTORY_INITIALIZATION=1` と `ENGINE_DEFERRED_LEGACY_DIAGNOSTIC_STAGING=1` だけで前回方式を再現し、旧 `ENGINE_DEFERRED_LEGACY_ALLOCATIONS` は両方未設定とする。

| 指標 | CoreCLR前回方式 | CoreCLR通常 | NativeAOT通常 |
| --- | ---: | ---: | ---: |
| 実Present数 | 378 | 326 | 341 |
| 実Present／秒 | 62.822 | 54.280 | 56.763 |
| 外側Frame平均ms | 15.908 | 18.416 | 17.604 |
| 外側Frame p95 ms | 17.710 | 27.788 | 24.484 |
| 全GPU区間平均ms | 10.660 | 10.786 | 10.674 |
| 全GPU区間p95 ms | 12.234 | 12.480 | 12.422 |
| Deferred全span平均ms | 11.719 | 12.432 | 12.270 |
| 通常producer native allocation | 944,437,000 B | 944,363,288 B | 944,363,288 B |

CoreCLR通常の平均はGeometry0.075815ms、Shadow3枚合計0.011532ms、Lighting0.128265ms、Guide0.158875ms、Post10.411996ms。Shadow各mapは0.006302／0.002720／0.002510msで、今回の小さなmapでの観測。**Postが全GPU区間の96.53%**。主要PassはSSR raw2.194479ms、AO raw1.114012ms、AO spatial1.108106ms、SSR spatial0.801726ms、Guide buffer→image copy0.634908ms。全21 PostとSource6区間の分布を集計原本へ保存した。

通常Frameの速度改善は確認していない。CoreCLR前回方式→通常のGPU増加0.126msに対し外側増加は2.508msで、producer CPU時間は12.866→13.896ms、RPC14.358→16.208ms、publish1.550→2.209msだった。複数のCPU準備・記録工程も増加しており、初期化／診断poolは定常Drawでは動かない。環境負荷・GC・スケジューリング・profile I/O等の原因は確定していない。Core通常／Native通常で追加BuildとRunner交換が各1回発生したが、交換Snapshotは全hash一致し、最終PIDへの再接続・asset適用後に計測している。Buildそのものを6秒窓へ含めた値ではない。

3ケースの通常画像readback／CPU画像転送／診断bytesは0。全1,045計測frameのraw Query／Pass ID／revision／submission／区間合計とconsumerを照合し、正常producer21 Renderer／consumer8接続のGPU／NT／process handle回収を確認した。60FPSの速度向上・長期安定は未達／未認証として保持する。

### 確認済みと未達を分ける

CoreCLR／NativeAOT Directは各314検査がpassed。65×49の4frame全Color／Depth／ID／互換Shadow、16 Tensor、4 History、ROI、warm Reset前後の全raw値は**各Runtime内の変更前後で一致**した。1080pの限定容量比較も同じScene／Camera・最大Tensor／4 History／3 ROIで変更前後一致、全Reset initial・8handle保持・非advance・正常回収を確認。両Runtime計8 Direct RendererのCreated／Destroyedは全一致、live／allocation0。

一方、総合集計 `artifacts/deferred-performance-followup/integration-v1/report.json` は末尾の**跨Runtime完全hash一致でfailed**のまま。基準を緩めず、各Runtimeのbefore／after成功や実測と区別する。Core同製品before／afterの1080p固定画像は完全一致。Core通常とNative通常の同画像は158pixel／346channelで異なり、最大channel差29・差合計2,735・channel2超過262。各sequence／SourceDrawRevisionの1..7は対応しており、蓄積回数ズレを示す証拠はない。以前の最大差1のケースへ混ぜず、Runtime間表示差を残課題とする。

原因切分けの `deferred-float-evidence` は同じ65×49のcold1frameだけを追加取得した。全16 Tensor／4 History／Color／Depth／ID、CPU Camera／Mesh／Material／World／clipと実 `RenderViewInputs` の24／44float rawを保存。Camera VP／Light VP・geometry等は一致し、逆VP16floatは最大0.000068665の差を持つ。GPU HDR最大差0.0000000298、AO raw最大差0.000004530、後続AO／合成／Tone／scaled／AO Historyにも小さな差があった。小シーンの最終RGBA8・Depth／IDは一致。CPU逆行列差は相違経路と整合するが、1080p全差の原因を確定したものではない。abs0.003／channel2は独立oracleの参照値であり、SHA完全一致ゲートの代替として使っていない。

今回の実装・容量削減・全段階計測は反映し、跨Runtimeのfloat／画像一致と通常Frame外側時間は未解決として残す。全旧回帰／Clone／CI／SDK／他Target／正式保存点を追加認証しない。次の大きな容量削減には、作者が選べる数値Resource形式と保持期間、Buffer／Imageの公開契約が必要。暗黙aliasや効果削除で現在の公開出力を上書きしない。

### 追加原本・再現

- 各Runtimeの比較：`artifacts/deferred-performance-followup/direct-v2/memory-CoreCLR/report.json`／`memory-NativeAOT/report.json`
- 3 Console測定・厳密集計：`artifacts/deferred-performance-followup/integration-v1/report.json` と各 `console-*/deferred-performance.json`、`timing`、回収原本
- 1frame raw診断：`artifacts/deferred-performance-followup/float-evidence-v1/run-CoreCLR`／`run-NativeAOT`、数値比較 `comparison-v2.json`
- 初回Direct非advance失敗：`direct-v1/memory-CoreCLR/report.json`。検証変数名CS0136失敗は `preflight-core-v3/probe-build.log`、修正後は `probe-build-v2.log`。Build失敗後の誤った起動試行は `direct-v2/CoreCLR.stdout.log`／`stderr.log` に保持

`eng/verify-deferred-performance.ps1` の入口は維持し、最新payloadには `artifacts/cascaded-shadow/integration-v2/run-CoreCLR/console.dpv` を指定する。今回は既に実行したDirectを `-ExistingMemoryDirectory artifacts/deferred-performance-followup/direct-v2`、既存Console製品を `-ConsoleDirectory artifacts/deferred-performance-followup/preflight-core-v3/build-console` で明示利用し、同じGPU比較を繰り返していない。追加診断はPipelineProbeの `deferred-float-evidence --payload <owned> --output <new workspace directory>`。数値差の取得成功と、総合集計の完全一致成功を混同しない。

## 初回v1の履歴（Shadowなし）

初回の最終集計は `artifacts/deferred-performance/integration-v1/report.json` の `passed`。以下の容量・時間・検査件数は初回構成の結果で、上記の最新3 Cascade再計測へ読み替えない。

## 実装した変更

通常のDeferred Rendererへ次の容量削減を反映した。Scene／Material／Light／Shader／Pass／Resourceの公開C# API、任意G-buffer packing、作者値、効果の品質・解像度・順序、4 Historyと8本のread／write bufferを維持する。

| 対象 | 変更と維持する契約 |
| --- | --- |
| 未実行Forward Color／Depth／ObjectId・legacy Shadow画像 | 画像／Framebufferを1×1のdescriptor互換placeholderへ縮小。共通frame ABIと512／128のkeyを残す。実Depth／exact IDは同frameのG-bufferから取得し、独立照明が要求するShadow mapは通常サイズを維持 |
| 診断readback | 旧Forward診断とPipeline Colorのstagingを各16bytesから開始。Fence完了後・command記録前に必要量へ拡張し、後続要求へ再利用。完全Depth／ID、Color、Tensor、History、ROIの取得範囲を削らない |
| 最終`packed` Buffer | mode5が実際に書くRGBA8の1 uint／pixel分だけを確保。余分な3channel分を除去。既存Shader製品・最終画像・公開Tensor取得対象を維持 |

変更はDeferredだけへ適用する。`ENGINE_DEFERRED_LEGACY_ALLOCATIONS=1` は同じ実行ファイル・製品・宣言で旧容量の確保を再現する比較専用入口で、通常は未設定。DPVやゲーム保存のschemaを変更せず、全G-buffer attachment、作者照明HDR、numeric Guide、canonical Surface画像、公開中間Tensor、共有3slotを保持する。診断を要求した後は必要staging分が増加するため、通常表示時の容量と分けて観測する。

GPU profilingは `ENGINE_GPU_PROFILE_DIRECTORY` が指定された共有表示でopt-inとする。Geometry Raster、照明の独立Shadow（宣言時）、Lighting Compute、numeric Guide Computeを、既存Postのtimestampへ接続した。`LastDeferredGpuStageTimings()` とproducer NDJSONは実Pass ID、`SourceDrawRevision`、完了submission、QueryPool／index、raw開始・終端tick、period／validBits／Query resultを保持する。非対応・取得不能は理由付きnullとし、0msへ置き換えない。正常終了と途中constructor失敗でQuery資源を回収する。通常profiling無効時はSource Queryの作成・記録・読取や追加timing配列生成を行わない。

区間合計は各submissionの最初のstart→最初のend、その後は前のend→次のendで区分する。ShadowとLightingも同じsubmissionの完了差分で分け、重なるtop／bottom spanを二重加算しない。Geometry→Post最後のendは `gpuFrameSpanMilliseconds` として別保存し、submission間のCPU／Fence／Queue待ちを含み得る時間軸とする。CPU準備／記録、Query取得、Fence待ち、producer共有copy、consumer処理、実Presentは個別に観測し、画像readbackを計測のために追加しない。今回のfixtureは独立Shadowを宣言しないため、Shadowの実時間は未測定。

## 実1080p Consoleの代表計測

同じowned DPV5（497,973bytes、SHA256 `8bde27e04626763d4626e10883a3189641beede22a29b782429b4349a0781c37`）をConsole／Sampleへ適用した。固定1920×1080 producer、FIFO共有Present、2秒warmup＋6秒観測、同じidle Tick入力でCoreCLRの旧容量／通常最適化とNativeAOTの通常最適化を測った。profiling・JSON／IPC・ログ保存を有効にした代表観測で、無制限のGPU throughputやprofiling無効時の性能を表すものではない。必要時Captureは計測窓の外へ分けた。

| 指標 | CoreCLR旧容量 | CoreCLR通常最適化 | NativeAOT通常最適化 |
| --- | ---: | ---: | ---: |
| 観測した実Present数 | 364 | 362 | 361 |
| 実Present／秒 | 60.6400 | 60.2002 | 60.0275 |
| 外側Frame平均ms | 16.4857 | 16.6058 | 16.6541 |
| 外側Frame p95 ms | 18.8532 | 19.2064 | 18.6657 |
| GPU区間合計平均ms | 11.0948 | 10.9783 | 11.0144 |
| GPU区間合計p95 ms | 12.6939 | 12.6413 | 12.6437 |
| Deferred全span平均ms | 12.2102 | 12.1569 | 12.1972 |
| 通常producer native allocation bytes | 1,057,608,744 | 944,303,688 | 944,303,688 |

CoreCLRの通常確保は **113,305,056bytes（108.056MiB、10.7133%）減少**した。比較する値はエンジンがVulkan memory requirementsに従って所有・追跡するnative allocationで、alignmentを含む。論理bytes、driverを含む全VRAM使用量、device-localだけの容量とは区別する。通常最適化の約900.558MiBには維持した公開中間出力・History等を含む。要求時stagingや別Rendererを含むrun全体peakは、通常Drawの現在allocationと分けて集計する。

CoreCLR通常最適化のGPU区間平均は、Geometry **0.075626ms**、Lighting **0.111879ms**、Guides **0.160735ms**、Post **10.630039ms**。このfixtureではPostが合計の約96.83%を占める。Guide Buffer→sampled imageのGPU copyとHi-Z／AO／SSR／空間・Temporal／History Store／Tone／UI／出力copyはPost側に含む。Postの値をGeometry／Lightingを含む全体時間へ読み替えない。

GPU平均の差は約0.117msで、外側Frame p95とPresent回数は今回改善していない。この結果から速度向上や安定60FPSを約束しない。短時間の平均実Presentは60回／秒を超えたが、外側p95は16.667msを超える。長時間・全窓60以上・physical scanoutの認証は別工程とする。通常表示の画像readback／CPU画像転送は3ケースとも0。

## 値維持・資源回収と証拠

64×48のbounded Direct比較はWindows CoreCLR／NativeAOT各 **202検査**がpassed。各Runtimeで旧容量／通常最適化の同じ4frameを描き、公開中間 **16 Tensor**、**4 History**、最終Color、実G-buffer Depth／exact ID、host生成の互換Shadow planeを全bytes／hashで照合した。保持値の取得でdraw revision／History／Motionがadvanceしないこと、診断staging拡張後の取得、通常Drawの画像転送0を確認した。両Runtime間のDirect Color／Tensor／Historyと診断値も同値で、各Runtimeの旧容量Renderer304／304、通常最適化Renderer308／308のCreated／Destroyed、live0／allocation0を確認した。

Console集計 **87検査**がpassed。3ケースの代表計測 **計1,087frame**すべてでproducer／consumerのraw recordと同じconnection／sequenceを対応付け、Query status・raw tick差・period・Pass順・Source revision・submission・区間合計／全span・有限CPU区間を検査した。機械処理の反復条件224,678回を、独立した制作課題や機能検査の件数として数えない。各ケースで正常producer **5 Renderer**、共有consumer **2接続**、GPU資源・NT／process handleの回収を確認した。

CoreCLR Consoleの旧容量／通常最適化は、計測外の固定4Tick再描画Color SHA256がともに `9f557dadcb4ee9f280923be6d583c9247865ed4c9434a162626ddd654a1f77db`。NativeAOT Consoleの同観測hashはCoreCLRと異なるため、Directの跨Runtime同値をConsoleの跨Runtimecold画像同値へ拡張しない。計測後に原本画像を読み取り比較したところ、1080pの **21channel／21pixel**のみが異なり、最大channel差1・差の絶対値合計21、既存channel2許容を超える値は0。両者の最後のframe sequenceは6、同じTick0→4／診断Tick4／RenderEpoch2で、全GameStateとPreviewのSHAも一致し、Historyの蓄積回数差ではない。原因は未特定で、CPU float SceneやGPU roundingのいずれかへ断定しない。この許容内の差から重要な機能不具合や画質劣化を示す証拠は得ておらず、追加追求で工程を延長しない。

原本の入口は次の通り。

- 最終集計: `artifacts/deferred-performance/integration-v1/report.json`
- Direct CoreCLR: `artifacts/deferred-performance/direct-core-run/report.json`
- Direct NativeAOT: `artifacts/deferred-performance/direct-native-run/report.json`
- 集計に明示再利用したDirect資料: `artifacts/deferred-performance/direct-evidence/memory-CoreCLR/report.json`／`memory-NativeAOT/report.json`
- 実Console: 最終集計配下の `console-CoreCLR-baseline`／`console-CoreCLR-optimized`／`console-NativeAOT-optimized`。`deferred-performance.json`、`timing/producer-*.ndjson`／`consumer-*.ndjson`、shutdown／renderer／handle回収原本を保持

実装途中のpreflight buildでCS7036（比較probeのCheck detail引数不足）を検出し、検証fixtureを修正してから両Runtimeを実行した。この初回Buildの専用失敗logは保存しておらず、tool出力のみ。最終結果の成功と初回失敗を区別する。Directを再度実行せず、今回既に取得した資料を最終scriptへ `-ExistingMemoryDirectory` で明示した。scriptはowned payload SHA／長さ、Runtime、全成功check、正常回収を再検査し、両Runtimeの結果を集計した。既存証拠の再照合と新規GPU実行を混同しない。

## 再現入口と残る作業

通常の入口は `eng/verify-deferred-performance.ps1`。既定`Both`はDirect比較を新規実行し、CoreCLR Console旧容量／通常最適化とNativeAOT通常最適化を順番に測る。`-ExistingMemoryDirectory` は明示した同じowned入力の既存Direct結果を再照合する任意引数で、今回の最終集計でだけ重複GPU検査を省略した。新しいコードや入力の確認では既定の新規実行を使う。

```powershell
eng/verify-deferred-performance.ps1 `
  -OutputDirectory artifacts/deferred-performance/<new> `
  -Pipeline artifacts/deferred-performance/integration-v1/owned-input.dpv `
  -ShaderDirectory .cache/render-cli/shaders-53dbf70a98a0352f/a `
  -DevelopmentShaderDirectory artifacts/gpu-game-view/integration-v7/development-shaders/a `
  -InputFile artifacts/spatiotemporal-screen/console-native-v4/input-fixtures/input-open.json `
  -Runtime Both
```

Build／GPUは排他で実行する。比較窓中のSource変更を止め、出力は既存原本を上書きしない新しいworkspace内directoryを指定する。

次の容量改善は、**8本のHistoryだけで265,420,800bytes**を持つことと、frame後に必要時取得できる全公開中間Tensorを保持する契約から検討する。単純な寿命aliasで公開出力を上書きせず、作者が保存期間・診断保持を選べる公開Resource契約や、必要時取得と通常描画を両立する仕組みが必要。compact G-buffer形式、Historyの縮小／形式、Postの主要Pass・bandwidthやserial submission短縮は今回変更していない。

一般Scene品質、独立Shadow実時間、profiling無効時／長期性能、変更code Reload、SDK／Console本体AOTの追加経路、任意extent・他Target、Clustered／Hybrid、LLM制作評価／DF5、全旧回帰／CI／正式保存点は本追加で認証しない。今回のbounded値比較と代表性能・正常回収を確認した範囲で、次の開発へ進める。
