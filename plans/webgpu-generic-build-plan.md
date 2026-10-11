# 汎用 WebGPU ビルドの引き継ぎ計画

2026-10-11。ユーザー提供の Windows 側計画を引き継ぐ。海は共通 C# 制作 API を使う代表シーンとし、海だけを通す別 Renderer や専用 publish 分岐は作らない。最新 main `a2ebd65` の実装を基準とする。

作者は描画の意味、論理資源、依存、寿命、更新条件を宣言する。Target ごとの binding 番号・物理配置はエンジン側で解決する。対応できない場合は Pass、作者 Source、必要数、対応する工程を診断し、必要な処理を暗黙に省かない。

## 必要機能と現在地

| 汎用機能 | 既存の土台 | 追加する機能 |
|---|---|---|
| 共通 Render Plan | `Engine.Rendering` の未 Cook Plan、型付き Scene、Material、Compute、Copy、Geometry、History と所有 JSON | Windows の高度な描画宣言を backend に依存しない Plan へ接続する |
| Shader Cook | 同じ IR／Slang から WGSL、Uniform lowering、reflection、Source map、永続 cache、失敗候補保持、bounded Fold／outlined Compute validation／outlined Native の Cook、必要 Shader だけの再 Cook | 残る共通描画機能の Shader／ABI を追加する |
| GPU 資源・更新 | 数値 Buffer、Texture／Mip、Retained／FrameTransient、依存順、成功時の候補交換、回収、Retained Compute の `WhenInputsChange`、read-only arena | 一般 image、書込み資源を含む Target 別配置 |
| Deferred・画面データ・Layer | Forward HDR、現在 View／Depth、共通 schema4 の StandardHalf 完全 GBuffer、作者照明、Normal／Roughness guide、HalfUV の全精度 split raster、schema5 の選択 Layer Color／Depth と明示深度・不透明度合成 | 透明 Material MRT／OIT、他layout |
| 生成 Geometry・Temporal | 固定頂点 Compute Geometry、rigid Motion、PreviousView、View／Shared History、WorldGrid と前成功生成頂点の barycentric Motion | 任意topology／skin／非identity World、disocclusion、Depth／Normal／Identity を使う Temporal resolve |
| Material・照明・Post | 既定 PBR、opaque 作者 Material、Texture／field、作者 Color Shader、GBuffer Surface と作者照明、schema6 owned LightingBindings（Directional／Point／Spot）、Tone、Windows と固定 source を共有する FXAA | GBuffer MaterialField、Shadow／Cascade、Cube／IBL、Bloom、必要な画像処理 |
| Browser Host・公開 Build | 共通 Plan の静的 site。別経路に GravityGate の NativeAOT-LLVM WASM、入力／保存、Browser SDK | 任意 Game module、時計／Camera／Uniform の batched 更新、一般 C# WASM 公開と SDK 接続 |
| Target 診断・資源配置 | 完全 Plan の事前診断、共通物理配置、同一資源の重複 binding 除去、metadata Uniform 化、異なる read-only Buffer の arena packing、Cook reflection、Browser の limits／容量確認 | 一般 image の配置、必要 features／limits の包括的検査 |

初期文書に残る「Motion／History 未対応」は当時の記録である。現在の実装範囲は [View／Material](../spec/render-authoring-view-material-v1.md)、[Motion](../spec/render-authoring-motion-v1.md)、[Motion／History](../spec/render-authoring-motion-history-v1.md) と `RenderTargetSupport` の実装を参照する。

## Linux での最初の工程

今回の範囲は「共通 Plan の Linux build host を動かし、早期資源診断を改善する」。`render example-webgpu`／`render check`／`render publish --target webgpu` を Linux x64 の固定 .NET 10.0.401 と Slang 2026.19 CLI へ接続する。Windows の既存入口と profile は維持する。

- 公式 Linux Slang archive の SHA256 を lock へ保存し、Windows と設置先を分離する。
- 固定 SDK と compiler を OS に応じて探索し、既存 cloud の `DOTNET_ROOT`／NuGet cache を使う。
- Linux lock は ignored directory へ派生させ、既存 Windows／NativeAOT lock を変更しない。初回生成後は locked restore を使う。
- extensionless compiler と `lib/*.so`／version 付き library を Cook identity に含める。session 中の library 変更・追加は停止し、再構築後は新 cache key を使う。旧受理 receipt は保持する。
- `render check` の `storageBufferBudgets` へ Pass／stage／固定 wrapper 数／named resources／Motion table／caller 宣言数／必要数／上限を出す。Scene 付き check でも保持する。

終了条件は対象 build、代表 Motion／History site の WGSL／ABI と host checks、warm Cook の実 Compile／Process 起動 0、対応外機能・compiler 変更の拒否時の旧成果物保持である。Browser 実行は別の結果へ記録し、GPU が利用できない場合はその理由を保持する。検証結果は今回の新しい `artifacts/webgpu-linux/run-*` へ保存する。

共通描画 site の生成には Emscripten や Gameplay WASM は不要。GravityGate の NativeAOT-LLVM route は Windows tool／package を含んでおり、Linux の一般 Gameplay WASM 公開が完成したことにはしない。

## Linux 準備時の結果

2026-10-11、Linux x64 で上記の最初の工程を実装した。記録は [completion.json](../artifacts/webgpu-linux/run-20261011-ODusM2/completion.json)、公開物は `artifacts/webgpu-linux/run-20261011-ODusM2/final-site`。

- 固定 Slang の公式 Linux archive の hash を確認して設置し、共通 Tool／Target Tool を警告 0・エラー 0 でビルドした。
- Motion／History の共通 Plan と Scene から WGSL／manifest／HTML を生成し、host checks 25 件、Shader Cook／ABI／cache checks 48 件が成功した。
- 同じ入力の最終再公開は Shader compile 0 回、compiler process 起動 0 回。Plan／manifest hash は最初の公開と一致し、最終 Browser module は編集したソースと byte 一致した。
- `render check` は compiler 未配置を明示しても成功し、4 Pass の stage 内訳（5／6／6／5 本）を返した。別の検証入力では 9 本の拒否、Motion table の加算、作者 Source と数値 Actual、Windows の既存判定を確認した。
- GPU error scope の拒否でロック解除／候補回収を飛ばしていた 2 箇所を共通 Browser executor で修正した。実 module に対する fake-device 故障注入 4 件が成功し、24 個の候補 Buffer を回収しつつ既存 host 資源を保持した。

Browser の描画確認は未完了。この環境には物理 GPU device がなく、Chromium 154 の Google SwiftShader で offscreen 候補の採用後、初回の画面描画が `OperationError: Instance dropped in popErrorScope` で失敗した。watchdog 無効でも同じ失敗を観測したが、一次原因は確定していない。修正後の最終公開物では `ownedResources=0`／`resourcesAfterDispose=0` まで回収でき、二次的な `WEBGPU_AUTHORING_BUSY` は発生しなくなった。失敗の raw report と screenshot を保持し、GPU 認証成功とは扱わない。

この準備時点では自動資源配置、一般 Gameplay WASM、海全体の Shader／描画機能は後続だった。Windows 実機での再検証も Linux 結果には含めない。

## 実装優先で進めた共通機能

追加指示「画面の確認ではなく、実装の方を出来る限り進める」に従い、画面確認を今回の工程から外して次の二工程を実装した。仕様は [共通資源配置・入力変更時更新](../spec/webgpu-resource-layout-v1.md)。記録は [completion.json](../artifacts/webgpu-linux/implementation-20261011-1800/completion.json) に分離し、上記の準備時の失敗原本を保持する。

- `WebGpuRenderResourceLayout` が論理 sample を物理 binding へ配置し、同じ Kind／ResourceId の読取りを統合する。各 sample の filter／address／metadata は独立したまま。Uniform と sample／View metadata を binding 3 の Uniform Buffer へ移し、Cook の WGSL／ABI／reflection、manifest、Browser の bind group を同じ配置へ接続した。代表入力の従来宣言 11 本は物理 Storage Buffer 5 本に収まる。
- Retained Compute／ComputePair の `WhenInputsChange` を共通 executor へ接続した。f32 Uniform、必要 View、extent、前段の受理済み世代を比較し、変更した Pass とその依存だけを再実行する。未変更出力は前成功 Buffer を読み、Pair の両出力も保持する。世代／signature／実行統計は既存 GPU transaction の成功後に採用し、失敗・再試行で旧状態を保持する。`resetComputeReuse`／`inspectComputeReuse` を公開する。
- Linux の対象 Build と通常 `render publish` が警告 0・エラー 0 で成功した。build-host 42 件、実 JavaScript executor の fake-device 検証 102 件が成功。後者は不正配置の allocation 前拒否、Uniform upload、依存更新、Camera、Pair、失敗保持／再試行、回収、旧 Storage Uniform ABI を確認し、GPU 数値結果や画像の検証とは扱わない。
- 最終再公開は Shader compile 0 回、compiler process 起動 0 回。新 ABI の layout を削除して旧 ABI へ偽装する入力は拒否し、実際の旧公開 manifest は旧経路で受け入れる。共通 Plan の保存 schema と Windows の wrapper は維持する。
- 最新 main `a2ebd65` の `PipelineProbe` の既存 `CS0121` は `default(OceanSurfaceExpressions)` による overload 明示で修正済み。HEAD のソースと一致し、追加編集は不要だった。今回の [確認記録](../artifacts/webgpu-linux/implementation-20261011-1800/pipelineprobe-cs0121-already-fixed.json) へ保存し、過去の build 成功と今回の実行を区別する。

この工程では Browser／実 GPU／画面の確認を実行していない。GPU 時間、描画品質、Windows 実機は未検証。この時点では一般 Gameplay WASM、異なる Buffer 同士の arena packing、海全体の描画対応が残っていた。

## arena／Shader IR／FXAA の追加結果

2026-10-11、追加指示「残る工程を進めて」に従い、read-only arena、共通 Shader IR、FXAA を実装した。記録は [completion.json](../artifacts/webgpu-linux/remaining-20261011-arena-ir/completion.json)。仕様は [arena／Shader IR](../spec/webgpu-arena-and-shader-ir-v2.md) と [共通 Post](../spec/webgpu-post-v1.md) を参照する。

- 重複 binding を除いても Storage Buffer が 8 本を超える Pass だけ、異なる read-only ResourceId を `webgpu-resource-layout-v2` の scalar arena へまとめる。論理 extent／format／filter／address／semantic を保持し、Pass の実行直前にその時点の accepted／candidate Buffer を copy する。Retained の未変更 Pass は copy も省き、Pair、History、失敗保持、回収の所有契約を維持する。上限 8 と caller の宣言数の下限は変更しない。
- bounded `FoldRange`、outlined Compute validation、選択した outlined Native を既存 typed IR／Slang から WGSL へ Cook する。count／nesting／pure Native の既存制限を保持し、Source map、loop／finite guard、reflection、不正 Native の actual compiler failure と旧 manifest 保持を確認した。
- 公開 C# の Tone → Fxaa を共通 publisher と Browser executor へ接続した。Windows の固定 `effects.slang` の FXAA 式と境界処理を共有し、`engine-fxaa-64-v1` の source／kernel ABI、8×8 dispatch、二つの Storage Buffer と 64 byte Uniform を検査する。Bloom は後続とする。
- Linux の [build-host 66 件](../artifacts/webgpu-linux/remaining-20261011-arena-ir/authoring-complete/site/build-report.json)、実 JavaScript executor の [Node fake-device 218 件](../artifacts/webgpu-linux/remaining-20261011-arena-ir/node-complete.json)、[Shader Cook 51 件](../artifacts/webgpu-linux/remaining-20261011-arena-ir/shader-cook/report.json) はすべて成功した。成功操作、配置・ABI の allocation 前拒否、copy 順、依存更新、失敗保持／再試行、資源回収を確認した。build-host の warm Cook は Shader compile 0 回、compiler process 起動 0 回だった。
- 通常の `render publish --target webgpu` でも [arena](../artifacts/webgpu-linux/remaining-20261011-arena-ir/arena-final/build-report.json) と [FXAA](../artifacts/webgpu-linux/remaining-20261011-arena-ir/fxaa-final/build-report.json) の site を生成した。両方とも警告 0・エラー 0、最終 warm 公開の Shader compile／compiler process は 0 回で、公開した Browser module は現在の source と byte 一致した。arena の共通 cache 初回登録は別原本 `arena-published` の 11 compile／11 process として保持し、warm と混ぜない。通常 Target check も arena の二つの Pass を各 4 Storage binding、Fxaa を 2 本として受理した。

この工程も実 GPU／Browser 画面の検証は実行していない。GPU 数値、FXAA の実画像品質、Windows 実機との全画素一致は未検証。arena の scratch memory と GPU 内 copy は増えるが、copy cost／GPU 時間／driver 使用量／性能上の損益は未計測。これらは実装・主要経路の確認と分けて残す。

## 共通 GBuffer の追加結果

2026-10-11、続く「残る工程を進めて」により、公開C#の完全GBufferと作者照明をLinux共通publisher／executorへ接続した。仕様は [共通 WebGPU GBuffer](../spec/webgpu-gbuffer-v1.md)、証拠は [gbuffer-20261011](../artifacts/webgpu-linux/gbuffer-20261011)。前工程の42／102、66／218と準備時の失敗原本は、各時点の結果として維持する。

- `GBuffer`／`GBufferLighting`／`RenderAuthoringSample.Normal`／`Roughness` とschema4／`deferred-surface-v1`を追加した。GBufferなしの既存canonicalを維持する。StandardHalfの三RGBA16F＋R32UIntは28 byte/sampleで、Surface全項目、同frame Depth／Identity、normal再正規化とfinite／背景guardを共有Windows生成器からCookする。
- 明示LinearColorの作者照明からguide consumer、Shared History store、Tone／FXAAへ接続する。旧Forwardの暗黙SceneColorを使うPlanは拒否する。lighting／guideは8×8×1、出力Storage一本、View176／作者Uniform320／extent16の共有ABIを使う。constant lightingでもguideのworld reconstruction用Cameraを検査する。
- layout／ABI／MRT／reflection／manifestをallocation前に照合し、private plane、guide・照明・History二面、Depthとguardを固定256MiB所有予算へ含める。finite／error scope失敗時のaccepted front／Depth／History保持、retry、resize候補失敗時の旧owner保持と候補回収、成功resize時の旧資源回収を対象確認へ含める。
- [最終focused host](../artifacts/webgpu-linux/gbuffer-20261011/focused-history/site/build-report.json) の12件が成功し、対象Buildは警告0／error0、main Shader compile／compiler processは0回だった。[最終Node executor](../artifacts/webgpu-linux/gbuffer-20261011/node-history-final.json) の253件は旧fixture回帰とHistory付きGBufferを含み、legacy3件を省略した。History copy元／先を直接照合する確認を強化した [最終GBuffer focused](../artifacts/webgpu-linux/gbuffer-20261011/node-gbuffer-focused-final.json) は38件成功した。各runを合算しない。以前のHistory追加前の `node-gbuffer-scene.json` 254件（GBuffer36件／legacy3件を含む）は別時点の原本として保持する。
- [通常Target check](../artifacts/webgpu-linux/gbuffer-20261011/target-check-final.json) はcanExecute=true／diagnostics0、lighting1／surface-consumer5／Fxaa2本を返した。[最終通常公開](../artifacts/webgpu-linux/gbuffer-20261011/published-final/build-report.json) はpassed、Shader compile／compiler process0回で、公開8moduleは現sourceとbyte一致した。[completion.json](../artifacts/webgpu-linux/gbuffer-20261011/completion.json) に集約し、検証中の初回compiler失敗logを保持する。

この工程はC#／Slang／WGSLと実JavaScriptのfake-device主要経路確認であり、実GPU／Browser／画面／性能は実行していない。GPU数値、半精度画質、copy cost／GPU時間／driver使用量は未確認。初期layoutをStandardHalfへ限定し、SurfaceUvの精度や既存予算を緩めない。新しい共通GBuffer宣言のWindows adapterは明示未実装で、旧Forward／既存Vulkan Deferredの成功をそのadapterの受入へ合算しない。

## 全精度 SurfaceUv／固定グリッド Motion の追加

2026-10-11、続く実装工程として `StandardHalfWithSurfaceUv` と公開 `RenderAuthoringGeometryMotion` を共通入口へ接続した。契約は [全精度UVと固定グリッド変形Motion](../spec/webgpu-surface-uv-and-geometry-motion-v1.md)、証拠は [completion.json](../artifacts/webgpu-linux/surface-uv-motion-20261011/completion.json) に集約する。上のHalf初期結果と各工程の原本は保持する。

- logical layout／hashとschema4を維持し、基本Surface28 byte MRT＋別の `rg32float` UV描画で全精度を保つ。UV描画は同じvertex／index／instance／triangle順を私有Depthのclear1／write／lessでreplayし、第一Identityを照合する。同Object内の同深度UV seamも先勝ちの順を再現する。共有full Surface評価とfinite／half／normalguardは残し、derivative評価の後にIdentity discardを置く。
- `RenderAuthoringSample.SurfaceUv`／`SurfaceUvBuffer`／`SampleSurfaceUv`／作者照明の `SurfaceUv(gbufferSurface)` を追加した。UVとguide／lightingの共有readerを同じ四planeへ接続し、metadata／source ABI／reflection／allocation前照合と所有予算を更新する。Halfの既存branchとWindows lock／NativeAOT配布には変更を加えない。
- `RenderAuthoringGeometryMotion.Build` が固定3頂点の前成功streamをNumericHistoryから読み、既存Vulkanと同じbarycentric式とPreviousViewでMotionを生成する。公開consumerはnumeric RGBA32Fの前UV／depth／validを読む。固定normalized UV／index順／単一matchingObjectId／identity WorldをC#Scene／packetとruntimeで拒否検査し、GPUguardでも生成UVを厳密照合する。
- geometry correspondenceのsource／incarnation／mesh／vertex ABI／grid変更はShared numeric頂点Historyと前Cameraを同時coldにする。時刻はHistoryClock、色HistoryはView scopeへ分離する。失敗・retry・resize・reset時の前成功vertex／Camera／History保持と資源回収を同じtransactionへ接続する。

- [UV host14件](../artifacts/webgpu-linux/surface-uv-motion-20261011/uv-host-first/site/build-report.json) と [Motion host11件](../artifacts/webgpu-linux/surface-uv-motion-20261011/motion-host-fixed/site/build-report.json) が成功し、対象Buildは警告0／error0。UV初回mainCookは9 compile／9 process、修正後Motion mainCookは0／0。最初のnegative fixture契約失敗は修正後の新runと分けて保持した。
- [最終Node executor340件](../artifacts/webgpu-linux/surface-uv-motion-20261011/node-complete.json) はUV53／旧Half38／Motion34と旧fixtureを含み、すべてpassed。focused Motion34はこの最終結果に含まれる別runであり合算しない。最初のNode検証器のJSON参照失敗も原本を保持した。
- 通常入口の [UV公開](../artifacts/webgpu-linux/surface-uv-motion-20261011/uv-published/build-report.json) と [Motion公開](../artifacts/webgpu-linux/surface-uv-motion-20261011/motion-published/build-report.json) はpassed、両方main compile／compiler process0／0で各focused hostと同じPlan／manifest hashだった。対象Buildは警告0／error0、各公開8moduleが現sourceとbyte一致した。[通常Motion Target check](../artifacts/webgpu-linux/surface-uv-motion-20261011/target-motion.json) はcanExecute=true／diagnostics0、Motionの保守的Storage必要数6、Cook active4本を返した。

これらは実GPU／Browser／画面の受入へ合算しない。追加raster一回とUV8＋privateDepth4 byte/pixel、UV extracted二面32 byte/pixel、numeric vertex History／safe candidateを予算へ含めるが、UV tie／MotionのGPU数値・画質、実GPU時間／copy cost／driver memory／性能上の損益は未検証である。

## 選択 Layer Color／Depth と明示合成の追加

2026-10-11、共通 `Layer`／`RenderAuthoringSceneSelection`／`RenderAuthoringSample.Depth(layer)`／`CompositeOver` を schema5・Linux Cook・WebGPU executor へ接続した。契約は [選択Layer](../spec/webgpu-selected-layer-v1.md)、証拠は [completion.json](../artifacts/webgpu-linux/layers-20261011/completion.json)。海専用 Renderer／公開分岐は追加していない。

- Include／Exclude の owned ObjectId 選択で、主描画と同じ Camera・Material・生成safe候補を再描画する。元instance offsetと描画順を維持し、HalfUVはLayer私有のIdentity／Depthで全精度UVをreplayする。receipt待機中の呼出し元frame変更はsnapshotで隔離する。宣言IDの欠落はScene／frame双方でGPU書込み前に拒否する。
- Layer ColorとRGBA32F deviceDepthのaccepted／candidateを独立所有する。共有Surface／Camera／finite guardのDepth readerはbackground=1を保存し、opacityと厳密nearer-depthの合成、明示Color History、Tone／FXAAへ接続する。tieはback、output alpha=1、不正runtime opacity／depthは候補拒否。透明Material MRT／OIT／peeling／透明geometry Historyは未実装。
- [修正後host13件](../artifacts/webgpu-linux/layers-20261011/host-fixed/site/build-report.json) が成功し、警告0／error0、main compile／process0／0。[最終Node389件](../artifacts/webgpu-linux/layers-20261011/node-complete.json) は新Layer49件を含み全成功した。Layer focused49はその部分集合で合算しない。失敗保持／retry／resize／回収と不正metadataのallocation前拒否を確認した。
- [通常Target check](../artifacts/webgpu-linux/layers-20261011/target-check.json) はcanExecute=true／diagnostics0。[通常公開](../artifacts/webgpu-linux/layers-20261011/published/build-report.json) は修正後hostと同じPlan／manifest hash、compile／process0／0。公開時点のsource9moduleはbyte一致した。初回NodeがDepth metadataのoutputChannels欠落で拒否した原本と、6 compile／6 processの初回hostを保持した。

Layerは一枚、Sceneは既存opaque packetの範囲。追加scratch36 byte/pixel（HalfUV48）、Depth二面32 byte/pixel、Color二面・guard・Uniformを固定256MiBへ計上する。実GPU／Browser／画面／数値深度／UV tie／copy cost／GPU時間／driver memoryは未検証であり、Windows新共通Layer adapterも明示未実装。次はowned LightingBindings、汎用Color／Compute HDR Cube、実Shadow producerと進める。

## owned LightingBindings の追加

2026-10-11、Layer工程に続いて `GBufferLightingBound`／`LayerBound` とschema6のowned LightingBindingsを追加した。契約は [共通照明binding](../spec/webgpu-lighting-bindings-v1.md)、証拠は [completion.json](../artifacts/webgpu-linux/lighting-20261011/completion.json)。既存Uniform引数へnullを渡す呼出しの曖昧さを増やさない別名APIを使う。

- Directional／Point／Spot最大16灯を既存共有group2/binding6の1040-byte Uniformへ接続し、primaryとLayerに独立のowned bufferを配置する。作者Uniform320 byte／binding0とCamera frame単一Lightは別に保持する。RenderLightingのordinal ID＋全1040bytes hash、padding／未使用record0、float32方向／range／Spot coneを保存とBrowserで照合する。float32π/2のJSON丸めと負の微小cosも受け入れ、underflow rangeとcollapsed coneは拒否する。
- schema6はLayerなしでも使え、非nullの空Light集合も明示bindingを持つ。missing／orphan／重複binding、Cube／Shadow／CastShadow、型／semantic／ABI偽造とDevice Uniform limitは事前拒否する。従来schema1～5／UVとLayerのcanonicalは維持する。Light値変更はPlan／metadataだけを変え、同じShader製品を再利用する。今回の更新は新Planのprepare／applyであり、動的Light setterはまだない。
- [host13件](../artifacts/webgpu-linux/lighting-20261011/host-first/site/build-report.json) は全成功、Build警告0／error0、新Shader compile／process1／1。primary-only、空照明、Point強度変更、warm Cookはcompile／process0／0。同じIRのactual reflectionでLight1040／作者320／Storage出力一本を確認し、compiler失敗時の旧manifestを保持した。
- [最終Node423件](../artifacts/webgpu-linux/lighting-20261011/node-complete-fixed.json) は照明34／Layer49と既存fixtureを含み全成功。focused34は部分集合で合算しない。初回combinedがresources配列を省略する旧Shader IRで失敗した原本を保持し、optional配列の互換修正後に再確認した。静的Light／Color／Depth／Historyの失敗保持、retry、owned回収とScene資産保持を確認した。
- [通常Target check](../artifacts/webgpu-linux/lighting-20261011/target-check.json) はcanExecute=true／diagnostics0、primary／LayerのStorage必要数は各一本。[最終通常公開](../artifacts/webgpu-linux/lighting-20261011/published-final/build-report.json) はhostと同じPlan／manifest hash、compile／process0／0、公開source10moduleはbyte一致した。互換修正前の公開と失敗reportを新runで置き換えない。

実GPU／Browser／画面・Lightの数値radiance／画質／GPU時間／driver memoryは未検証。Cube／Shadow producer、新Windows共通adapter、動的C# WASM更新と一般SDK公開は残る。次は海にも大気にも使える汎用Color／Compute HDR Cubeを接続し、既存RGBA32F・全Mip・6面・hash契約を保ちながらsampling feature／manual samplingと資源配置を決める。

## 汎用 Color／Compute HDR Cube の追加

2026-10-11、共通 `RenderAuthoringBuilder.Cube`／`RenderAuthoringSample.Cube` とschema7のowned CUB1資産をLinux Cook／executorへ接続した。契約は [汎用 HDR Cube](../spec/webgpu-cube-sampling-v1.md)、証拠は [completion.json](../artifacts/webgpu-linux/cube-20261011/completion.json)。海の反射や大気Skyも通常のShader／Computeで利用できる。

- RGBA32F／全authored Mip／六面を無変換で保持し、NPOTとpartial chainを受け入れる。coreの六layer `texture_2d_array<f32>` と手動bilinear／trilinearで追加のfloat32-filterable featureを要求しない。Cube-bearingの物理ABIはv3で、alias dedupとStorage arenaを独立に適用する。7 distinct Storage＋Cubeの8 logical inputsをStorage4本へ収めた。上限8と固定256MiB owner予算は維持する。
- CUB1のbounds／RGB finite非負／alpha1／全bytes hash、所有／sample type／binding／Texture limitsをallocation前に検査する。Immutable Cubeをnumeric front/back、History、finite-buffer guard、arenaから分離し、WhenInputsChangeのasset依存として内容hashを保存する。候補失敗では旧Cube／front bytes／History／reuseを保ち、候補資源を回収する。
- [host13件](../artifacts/webgpu-linux/cube-20261011/host-first/site/build-report.json) と [Node490件](../artifacts/webgpu-linux/cube-20261011/node-complete.json) が全成功。focused Cube67件は490件に含まれる。Build警告0／error0、main新Shader compile／process2／2、データ変更とwarm Cookは0／0。通常Color／Compute、GBuffer＋Layer＋Lightingとのschema7共存、Mip upload、size1／5partial／64全Mip、70k HDR、-0、失敗／retry／部分upload回収／owner置換を確認した。
- [通常Target check](../artifacts/webgpu-linux/cube-20261011/target-check.json) はcanExecute=true／diagnostics0。[通常公開](../artifacts/webgpu-linux/cube-20261011/published/build-report.json) は同じPlan／manifest hash、compile／process0／0で、source11moduleがbyte一致した。検証用report抽出のpath／複数行JSONの初回失敗は残し、production変更やBuild再実行なしで修正した。意図したcompiler negativeの失敗原本も保持する。

実GPUの補間値／画質／seam／時間／driver memoryは未確認。v3の角tapは既存CPUの一面再投影で、nativeの三面平均との完全一致は保証しない。方向／norm／LODのstrict Shader guardとWindows native wrapperは保持した。GBuffer lighting内Cube、reflection probe producer、実Shadow／caster packet、一般C# WASM Host／SDKと新Windows共通adapterは残る。

## binding 制約を作者から切り離す工程

WebGPU core の Storage Buffer 上限 8 は、Scene 全体の Buffer 数ではなく stage ごとの同時 binding 数である。完全な共通 Plan を `render-authoring-webgpu-v1` で check／publish する場合は、共通配置から次の保守的な物理数を用いる。

```text
max(caller 宣言数, 固定 input/output/aux 3 + 配置後の named Storage binding 数 + Motion table)
```

v1 の named Storage binding 数は同一 Kind／ResourceId の重複を除いた数。これを使った必要数が 8 を超える場合に v2 arena へ配置し、read-only Storage sample の binding 数を一本へ減らす。ComputePair は aux を第二出力へ置換する。Depth／ObjectId／Cube の texture 自体は Storage Buffer に加算しない。Cube-bearingのv3でも同じ必要数からarena適用を独立に決める。完全な Plan を持たない request は従来の固定 4 本＋論理 sample 数で判定し、caller の宣言数は下限として保持する。上限 8 は変更しない。実 active binding 数は Cook の reflection で別に確定する。

WebGPU 用の共通物理配置 map を wrapper・所有 manifest・Browser executor へ同時に導入し、異なる read-only 資源の packing まで接続した。

1. 実装済み：同じ Kind／ResourceId の read-only sample の重複 binding を除去し、filter／address／semantic の metadata は別々に残す。
2. 実装済み：metadata／Uniform を Uniform Buffer 化し、上限を超える Pass の互換 read-only 数値・色資源を arena へ配置する。各論理資源の offset／extent／format／寿命と所有を保持し、解決済み byte 数から scratch を容量・所有予算へ計上する。
3. 書込み先、ComputePair、History の前成功／候補は独立して保持する。Retained 再利用を含む資源更新・失敗保持・回収を arena 使用時も主要経路で確認済み。write arena、出力の物理 alias、自動 Pass 分割は後続とする。
4. 実装済み：Cook reflection と runtime layout を照合し、まだ収まらない場合は必要数と原因を返す。

複数 bind group への移動や単純な GPUBuffer suballocation だけでは stage ごとの binding 数は減らない。既存 `packed-buffer-v1` は R32／RG32 のチャネル密度であり、複数論理 Buffer の binding 統合とは区別する。Pass 分割や解像度変更は追加費用・品質への影響を伴うため、作者が許可した代替だけを採用する。

## その後の実装順

共通宣言／診断と物理配置、Shader IR／資源更新／FXAA、完全GBuffer／全精度SurfaceUv／固定グリッド生成頂点Motion、選択Layer Color／Depthと明示合成、owned LightingBindings、汎用Color／Compute HDR Cube、実Shadow producer／caster packet、primary GBuffer／選択Layerのowned baked Cube・共通IBLを土台として、次は任意GameのWASM／Browser Host／公開SDKへ進める。Scene reflection probeのcapture／更新producerは独立した後続工程とする。透明Material MRT／OIT、GBuffer MaterialField、他layoutと新Windows共通adapter、任意mesh／skinのMotion、disocclusionも後続とする。

固定グリッド以外の生成頂点Motionは、既存の「generatedはrigid correspondence対象外」という条件を外すだけでは実装にならない。今回のhelperは明示されたnormalizedUV／固定index順／identityWorldとNumericHistoryを使う。任意meshやskinには、その形状の前成功vertex／対応を現在の可視画素へ結ぶ別の明示契約が必要である。

- 全精度UVのsplit rasterを維持し、精度を暗黙に落としたりcoreのattachment／binding予算を増やしたりしない。
- 新しい対応でも現在と前成功vertex、Identity、topology／asset／vertexABIの一致を検査する。cold、対応変更、camera cut、epoch、resizeで適切に無効化し、候補失敗では前成功vertex／Retained出力／History／Cameraを進めない。FrameTransient Motionは同frame内のみで、前成功byteの保持を保証しない。
- 形状時刻には `HistoryClock`、数値状態には `NumericHistoryInputUniform` のroleを使う。通常UniformのMaterial／照明appearance resetとView／Sharedの区別を維持する。

各工程は少数の共通 Scene と今回の変更に直結する成功・失敗経路で確認する。海の FFT、泡輸送、水光学、大気はこれらの共通 Shader／Compute／Material／History を使って最後に接続する。Windows CoreCLR／Vulkan、数値契約、既存性能予算を維持する。全 Target 認証、外部 HTTPS、長期性能、海の品質完成は個別に確認する。

## 汎用 Shadow producer／caster packet の追加

2026-10-11、最新 `origin/main` の `af23924` を競合なく取り込み、共通 `RenderAuthoringBuilder.Shadow`／`RenderAuthoringSample.Shadow` をLinux Cook・executor・通常公開へ接続した。契約は [汎用 Shadow](../spec/webgpu-shadow-v1.md)、証拠は [completion.json](../artifacts/webgpu-linux/shadow-20261011/completion.json)。特定Sceneへの分岐は持たない。

- Plan schema8／typed Scene3／browser packet5でowned directional producer、明示Scene ID、Cascade選択Camera、instanceごとの `castShadow` を保持する。既存schemaとunshadowed canonical hashは維持する。単一map／1～4 Cascade、Nearest／Interpolated、radius0/1 PCFを既存共通Shader式で使う。
- R32Float arrayの成功済み／候補を別々に持ち、Depth32Float scratchと独立VP64 Uniformで全Cascadeを毎frame描く。実WGSL reflectionの頂点locationを使用し、異なるmap sizeのpaddingまでclear1する。CasterはLayer選択と独立し、生成Meshは同frameで検証済みの `safe.back` をprimary rasterと共有する。
- Color／numeric Computeはv4の一つのarray bindingと80／384B metadataを使う。primary／Layer照明はLight UBO2/6、Shadow UBO2/7、Shadow array2/8を共有する。Cube＋六Storageのread-only arenaを併用でき、Storage上限8、256MiB owner予算、全精度depthを維持する。追加sampler／optional featureは不要。
- 作者宣言／所有hash／Uniform bytes／Scene／選択Camera／caster affine bounds／device capacityを事前診断する。Shadowの `WhenInputsChange` とpre-raster循環は拒否する。scope／numeric receipt／commit失敗でも成功済みShadow array・numeric bytes・生成頂点・Historyを保持し、retryで一度だけ更新する。Scene交換の成功・失敗と部分allocation回収も確認した。
- [host15項目](../artifacts/webgpu-linux/shadow-20261011/host-final/site/build-report.json) と [Node539項目](../artifacts/webgpu-linux/shadow-20261011/node-complete.json) が全成功。Shadow49項目は539項目に含む。Build警告／error0、初回成功Cookは新Shader compile／process6／6、data変更・最終warmは0／0。[通常Target check](../artifacts/webgpu-linux/shadow-20261011/target-check.json) はcanExecute=true／diagnostics0。[通常公開](../artifacts/webgpu-linux/shadow-20261011/published/build-report.json) は同じPlan／manifest hash、compile／process0／0、source12moduleがbyte一致した。

生成Meshのfixture World／caster mask、WGSL vertex locationの対応、resources配列省略の初回失敗と修正前reportは保持する。意図したcompiler負例も保存した。今回Shadow fixtureはMotion／static reuseを有効にしていないため、それらとShadowを同時使用するrollbackは別途確認が必要。既存Motion／reuseの独立検証は統合539項目に含む。実GPU／画面／PCF数値／画質／時間／driver memoryは未検証。opaque depth caster以外のalpha／透明coverage、Point／Spot Shadow、新Windows共通adapterは後続とする。

Shadowに続くowned baked Cube・共通IBL工程は下記のとおり実装済み。Scene probe capture／更新producerは独立した後続工程とする。

## GBuffer／選択Layerのowned HDR Cube・共通IBL

2026-10-11、`GBufferLightingBound`／`LayerBound` にowned Cube handlesを接続し、既存Vulkanのgraph-level IBL式を共通 `MaterialEnvironmentShader` へ移した。既存Vulkan APIは同じ式／Native source spanを保ってforwardする。契約は [共通GBuffer IBL](../spec/webgpu-gbuffer-ibl-v1.md)、証拠は [completion.json](../artifacts/webgpu-linux/ibl-20261011/completion.json)。

- schema9の `cubeBindings` がpass／logical name／owned resourceを保持する。Shader resource順のgroup2/b1～4を使い、logical aliasは別slotのまま同じasset／view／uploadを共有する。binding辞書の欠落・余剰、foreign owner、asset hash不一致を事前拒否する。schema1～8のcanonical hashを維持する。
- GBuffer wrapperのsuffixだけを六layer array＋手動bilinear／trilinearへlowerし、既存方向／LOD／finite guardを維持する。320B author Uniformのslot16+iへ毎dispatch `[mipCount,baseSize,0,0]` を設定する。active CubeにはUniformを要求し、未使用CubeはSlangのDCEを許容する。Windows既存Uniform bytesは変更しない。
- primary／Layerは同じowned diffuse／specular資産を共有する。Uniform intensity／yaw変更でCubeを再uploadせず、data-only asset変更はShader cacheを再利用する。Light／Shadow b6～8とHalfUVに共存し、追加sampler／optional float32 filtering featureを要求しない。Storage上限8、固定256MiB owner予算を維持する。
- [C#13項目](../artifacts/webgpu-linux/ibl-20261011/host-first/site/build-report.json)、[Node577項目](../artifacts/webgpu-linux/ibl-20261011/node-final.json) が全成功。IBL38項目は577項目に含む。Build警告／error0。receipt／scope失敗、候補pipeline準備失敗、owner交換失敗で旧Cube／numeric bytes／Historyを保持し、候補を回収する。成功交換で旧ownerを破棄する。
- [通常Target check](../artifacts/webgpu-linux/ibl-20261011/target-check.json) はcanExecute=true／diagnostics0。[通常公開](../artifacts/webgpu-linux/ibl-20261011/published/build-report.json) は同じPlan／manifest hash、compile／process0／0、source12moduleがbyte一致した。data-only／warm Cookも0／0。意図したcompiler負例の原本を保持する。

実GPU／画面／IBL数値radiance／seam／画質／GPU時間／driver memoryは未検証。今回IBL fixtureはMotion／static reuseを有効にしていないため、それらとの同時使用rollbackは別途確認が必要。既存Motion／reuseの独立検証は統合577項目に含む。新Windows共通adapter、Scene probe capture／更新は後続とする。

次の最小工程は、一般C# Gameを既存NativeAOT WASMへbuildし、共通Plan／Scene／AssetsとまとめるBrowser Host／公開SDKの接続。Scene clock・Camera・author Uniform更新を同じ契約で渡し、失敗した更新で成功済み描画状態を進めないことを確認する。その後にScene probe producer、海の共通Shader／Compute接続を進める。

## 汎用 Browser Render Game／公開SDKの接続

2026-10-11、`IBrowserRenderGame` の静的factory、候補更新C ABI、共通Plan／Scene／Assetsと合わせる `render-game-webgpu-v1` Host／三IL binary SDKを実装した。契約は [Browser Render Game](../spec/webgpu-render-game-v1.md)、証拠は [completion.json](../artifacts/webgpu-linux/browser-host-20261011/completion.json)。実NativeAOT WASMの確認は下記のネットワーク制約で未完了。

- C#が所有するstate／clock／Camera／既存instance／author Uniformの候補を、real executorの成功後にのみ受理する。成功Commitはallocation 0、module再評価なし。失敗時は同じ所有候補をretry、またはdiscardできる。古いsequenceと処理中Disposeを拒否する。Uniform batch全体の事前検査とNonMotion候補History resetで、成功済みfrontを保持し既存二本の資源予算を維持する。
- `browser-render.json` の時計指定は明示で、全HistoryClockを自動time更新しない。実Motion publicationのtimeのみ指定でき、rejectFrameは0を維持する。Gameの動的patchはstatic Mesh／Material／caster／Motion identityを保持する。
- Linux x64／Windows x64のLLVM host packageを選択し、.NET／Emscripten／Nodeのportable path、SDK/Game相対path、fixed global.json、成功Restoreだけのlock固定を接続した。SDK source snapshotとContent／RenderingをCompileから除外し、三IL・全payload hash／inventory・profile bindingを検証する。通常CLIからbound SDK Gameのpublishを呼べる。
- [CoreCLR/C ABI18項目](../artifacts/webgpu-linux/browser-host-20261011/coreclr-first/coreclr.json)、[Node592項目](../artifacts/webgpu-linux/browser-host-20261011/node-final.json)、[SDK境界22項目](../artifacts/webgpu-linux/browser-host-20261011/sdk-boundaries-complete/report.json)、[wrapper再試行2項目](../artifacts/webgpu-linux/browser-host-20261011/wrapper-retry.json)が成功した。SDK検証は実三DLL／実Cook payloadとMSBuild Compile評価を使い、Native bytesは明示fixtureで未実行。NodeのGame15項目は592に含む。既存Motion／Shadow／IBL等の独立検証も592に含むが、Game候補とそれらの同時使用rollbackは別途確認する。
- Linux Emscripten 3.1.56 install／version確認とengine IL buildは成功、build警告／error0。共通描画の[通常公開](../artifacts/webgpu-linux/browser-host-20261011/published-rendering/build-report.json)はcompile／process0／0、source12moduleとmainがbyte一致した。SDK exportはfeedに存在する固定LLVM nupkgの303転送先でproxy CONNECT 403となり、成功SDK出力を公開していない。

環境設定案へ、既存設定を保持してEmscripten setup／再開手順と実許可domainを保存した。Review/SaveとPublishが適用に必要。ネットワーク適用後、新規outputでSDK export／Game publishし、`eng/verify-webgpu-render-runtime.cjs` で実WASMとCoreCLRのproposal／C ABI同値を確認する。画面・実GPU・性能・Windows host・Game固有のAOT互換性は未確認。初回のfixture cleanup、古いLayer fixture選択、Python path列挙、失敗Restore由来のlock不整合と403の記録は残している。

次は実WASM確認の完了、Scene reflection-probe capture／更新producer、その後に海の共通Shader／Compute接続とする。
