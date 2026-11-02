# 60FPS優先工程 — CPU準備・輸送二出力・共有表示

2026-10-07、制作ロードマップ10.47〜10.48。最新10.48はCamera移動時CPU準備とSource／Postの残るFence削減。実測結果は確認後に追記する。
[公開C#・所有・保存契約](../spec/render-60fps-priority-v1.md)、[前工程](atmosphere-volume-performance-progress.md)を参照する。
Sourceは現在workspaceの描画実装で、fresh main fetchや純mainの検証ではない。

## 実装した順序

1. CPU準備。同期Draw内で私有Frameの隔離・検査・assets準備を共有し、全byte一致のMesh、Instance packing、Uniform uploadを再利用する。外部の可変配列、作者SHA、object identityだけを信頼しない。
2. 公開named Compute pair。型付きShaderの二rootを一回評価し、二つのRGBA32F Resourceへ出力する。一般Pass／Resource／Target／finite検査／Retained cache／owned保存へ接続。大気・雲のS/Tが一回のraymarchになる。
3. SSR／AO。既存GBufferImageを明示借用し、guide生成／copyを除く。九tapを維持して中央のSignal／Guide／Identity／ViewDepthを再利用する。既存conditional fetchは同条件比較で悪化したため、Sampleでは無効を維持。
4. Postと共有image copy。空きslotをDraw前に検査し、Postとcopyを同じSubmit／Fenceへまとめる。Source Fenceは維持し、定常producerの3→2回を確認。

pair選択だけShader IR19／pair ABI／ColorPlan18。単出力の旧4種類のbyte hashを確認した。標準16／Extended24Pass、32Native、4096node、8 sampled Resource、数値buffer／DPVの上限は維持。
初回Catalog v45／21契約／32,758bytes、最終はv46／21／32,763bytes。PRISM ATRIUMは19 author Pass、pair／GBufferImage／center reuseを明示した既定レシピへ変更した。
[起動script](../assets/showcase/prism-atrium/run.ps1)は現在workspaceのエンジンを使う。旧prepared checkoutを自動選択して新APIの無いDLLへ接続しない。

## 段階別の同条件比較

原本は `artifacts/render-60fps-priority`。各比較は**同じProduct・同じScene・fixed-time0・各240共有Present**で、33〜239の207 warm frame。Capture8／240を除外する。
producer1920×1080／Swapchain1440×810のscaled Present。各phaseは別runの比較であり、異なるphaseの数値を一つの前後runとして足さない。

|工程／原本|対照→改善の主要結果|
|---|---|
|CPU／performance-cpu-v1.json|producer wall中央値20.4211→18.9394ms。共有ack throughput42.78→46.15FPS。画像exact|
|S/T／performance-transport-v2.json|大気＋雲GPU中央値4.740096→2.887680ms、約39.08%減。wall19.0921→17.4253ms。画像exact|
|guide／performance-guide-v3.json|wall17.2506→16.1491ms、active GPU12.570144→11.468512ms。native762,719,528→694,151,976bytes、約65.39MiB減|
|center／performance-spatial-v3.json|AO spatial1.178624→1.103872ms、SSR spatial.882688→.828416ms。wall中央値16.1491→16.0451ms。p95とack throughputは悪化|
|conditional／performance-conditional-v3.json|AO raw.974848→.897024msだがSSR raw2.000896→2.083840ms。GPU合計／wall中央値は悪化。Sampleでは不採用|
|共有Submit／performance-shared-v4.json|全207frameでFence3→2。wall15.9048→15.8265ms、約.49%減。p95／ack throughputは微悪化|

全比較の最終PNG／RGB全画素は一致。各normal207frameの画像readback／CPU画像転送0、producer／consumer／discoveryの正常回収、NT／export handle balance、outstanding0を確認した。
大気・雲pairは97×65のlevel0／2で、splitのS/T／full composite／gather weightsすべて最大f32差0。直接全解像度の画質一致や一般動画品質とは別の確認である。

共有Submitのpost＋copy phaseから同frame Fence待ちを除いたhost残差中央値は.1515→.0771ms。command終了／Fence reset／metadata・cache等も含み、QueueSubmit単独へ帰属させない。
GPU timestampは最後のPostの完了までで、共有copy tailを含まない。GPU spanとproducer wall、共有Present返信間隔は別の値として保持する。

## 動画Sceneの実測

[animated-final-v4/live.json](../artifacts/render-60fps-priority/animated-final-v4/live.json)／[frames-animated-final-v4.json](../artifacts/render-60fps-priority/frames-animated-final-v4.json)。当時のNoProfile指定で、同じ既定レシピを600共有Present実行。下記の空環境変数問題によりProfiler無効の証明として扱わない。
33以降のnormal567frame、成功Present ack throughput **49.7103FPS**。間隔中央値19.9332／p95 23.7317／最大33.4966ms。551／567が16.67msを超えた。
入力・watcher中央値1.9429ms、Renderer16.2739ms、Present返信1.5702ms。通常画像転送0、producer551／551、live0／allocation0、全600 Present完了、pending0、終了失敗無し。
**60FPS未達**。固定時刻・profiler付きの前工程42.78FPSと条件が異なるため、その数値から動画FPSの向上率を作らない。
モニターのphysical scanout、Swapchain1920×1080、長期安定60の認証は含まない。

## 直接Scene入力とLiveの2件FIFO

初回4段階の後、構築時に完全検査した私有 `RenderSceneFrame` のexact内部証明を、typed Composition／共有Drawへ接続した。
public exportのfresh copyと、外部Frame・Backend Material／View／Motion／実Shadowの検査は維持する。
Liveに最大2件のpendingと直列の非同期reply readerを追加。次Drawとconsumer返信を重ね、GPU操作／exact releaseはownerが行う。
Source変更・Reload・Save・Close前にdrainし、別Revisionのreplyを新ownerへ渡さない。consumer終了未確認時はproducer明示回収をskipし、失敗と未回収を記録する。

同じ `render-v5` Productで各600動画Present、当時のNoProfile指定、33以降normal567frame。実際には空環境変数によりProfilerが有効だった（下記訂正）。入力時刻からDraw完了までの全コピーを含める。
成功Present replyをhostでread／parseした間隔の平均からthroughputを計算し、consumer生成時刻／scanoutとは区別する。

|条件／原本|reply throughput|入力中央値|Draw中央値|reply間隔中央値／p95|
|---|---:|---:|---:|---:|
|可変Scene入力・同期／scene-legacy-animated-v5|48.9922FPS|2.0490ms|16.4824ms|20.2669／24.0229ms|
|typed私有入力・同期／scene-direct-animated-v5|52.1592FPS|2.0623ms|15.1979ms|19.0488／22.2147ms|
|typed私有入力・2件FIFO／present-fifo-animated-v5|57.2215FPS|1.9855ms|15.2207ms|17.4101／20.9010ms|

[CPU入口比較](../artifacts/render-60fps-priority/frames-scene-v5.json)／[FIFO比較](../artifacts/render-60fps-priority/frames-present-v5.json)。FIFOでは343／567間隔が16.67msを超え、**60FPSは未達**。
FIFOのreply read→owner Ack中央値15.792msはownerの次Draw待ちで、IPC費用の悪化へ帰属させない。Draw自身のGPU Fenceは外していない。
全runが正常終了。各producer551／551、consumer23／23、discovery76／76、通常画像転送0、NT／export9／9、outstanding0。

`scene-frame-v5b/report.json` の54確認passed。legacy／typedの各8段階でMaterial／pose／Camera／UI／Mesh／旧Snapshot、全保持G-buffer／HDR／History／RGBA bitsが一致し、公開bad exportとwrong Scene拒否の旧状態保持、2 owner632／632の回収を確認。
`fifo-pixels-v5.json` は各32 fixed Presentの最終PNG hash一致。`fifo-reload-v5` は52Present／2接続でinvalid source保持→旧Capture→valid Reload→新Capture→Close、全資源回収とALC0を確認。
FIFO統合helperの初回判定は `outstandingFrames` と `outstandingSlots` の取り違えで失敗。正常終了済みの原本を正しいschemaでoffline再確認し、GPUを再実行せず `fifo-reload-v5-verification.json` を保存した。
`scene-frame-v5` 初回fixtureは、拒否後の診断readback Submitまで拒否処理のserial増分として数えたため失敗。拒否直後にnative ledgerを取得する順へ修正し、閾値や実装を緩めずv5bで確認した。

ここまでのv5は固定Product16fileとsource380file。後続Builder検査cacheは別Productへ分け、この結果に含めない。

## Builderのexact検査再利用と最終測定

Builderの私有MeshとWorld／ViewProjection／LightViewProjection／Eyeの全f32 bits・Orthographicが一致するinstanceについて、頂点変換loopを直近成功Frameから再利用した。
静的資産／shape／ID／Camera／inverse／clip matrix／Binding／UIは毎回検査し、完全Frame成功後だけreceiptを採用する。最大4,096件、Remove／Geometry交換の参照除去、TryEdit失敗旧cache保持を維持。
公開 `InspectValidation()` でinstance頂点loopの実行／再利用回数を取得できる。10.47時点ではCameraが動くと全依存がdirtyとなり、この再利用の利得は消える（下段10.48で変更）。

同じ最終 `render-v6` Product、同じ動画Source、各600Present、両方FIFO／当時のNoProfile指定。実際には空環境変数によりProfilerが有効だった（下記訂正）。違いはBuilder生成前の比較環境変数だけ。
[frames-builder-v6.json](../artifacts/render-60fps-priority/frames-builder-v6.json) のnormal567frameは次の結果。

|条件|reply throughput|入力中央値|Draw中央値|reply間隔中央値／p95|
|---|---:|---:|---:|---:|
|頂点loop再利用なし|56.5921FPS|1.8873ms|15.5162ms|17.6518／20.9234ms|
|exact receipt再利用あり|**61.1537FPS**|**.6440ms**|15.3877ms|15.9836／20.2378ms|

平均reply間隔16.3522ms、最大32.5831ms、188／567が16.67ms超。**平均60FPSを超えたが、安定60FPSは未達**。
producerは1920×1080、Swapchainは1440×810のscaled Present。monitor scanout／長期／移動Cameraの60FPSは認証していない。
最終Drawのp95 18.9288ms／最大31.5416msが残る。当時はGPU profiler無しと記載したが誤りだった。これらの集計だけで外れ値を特定Pass／QueueSubmit／Fenceだけへ帰属させない。
各producer551／551、consumer23／23、discovery76／76、通常画像転送0、export／NT9／9、process1／1、outstanding0、ALC0、失敗無し。

`catalog-v46.json` は73 passed、21契約／32,763bytes。`scene-frame-v6/report.json` はCPU66＋GPU49の115確認passed、全保持値bits／拒否旧保持／Camera全依存／signed zero／Mesh交換／failed FrameとTryEdit／4,096件上限／正常2 owner632／632を確認。
最終Probe／Live Buildは警告0／error0。`completion-v6.json` はSource380fileとProduct16fileの測定前後照合、同じSample source hash、資源balanceと結果を記録する。外部依存の全snapshotや他Target認証へ広げない。
PRISM ATRIUMの `run.ps1` は最新workspaceのエンジンとFIFOを明示選択する。汎用Live hostの同期既定は維持し、Sample起動の `-SynchronousPresent` で比較できる。

## 必要な確認と保存互換

通常検査を変更範囲へ絞った。[helper](../eng/verify-render-60fps-priority.ps1)はbuilt CoreCLR Probe／固定Shaderを受ける。
最終実行はhelperの `focused-v2` と個別Catalog／共有Submit CLIで、後から追加したhelper全工程を再実行してはいない。

|原本|確認|
|---|---|
|catalog-v45.json|72 passed。公開API／CLI／Capability／Catalog容量|
|focused-v2/compute-pair-probe/report.json|61 passed。二root／IR19／ABI／strict Plan18／旧golden4hash／一世代cache／second-only不正候補保持／owned compiler-free cold全f32 bits|
|focused-v2/screen-spatial-center-probe/report.json|45 passed。既定false旧IR、NPOT65×49／cold／warm／rigid移動／perspective全保持値bits、失敗旧warm／owned保存|
|focused-v2/volume-pair/report.json|29 passed。level0／2の両record・合成exact、独立4tap oracle／薄形状制限／完全候補・保存・cold・拒否保持|
|focused-v2/cpu-preparation/report.json|68 passed。旧／新の全保持値bits、同じ作者SHAのmutable Mesh／Texture更新、NaN／index／alpha拒否・旧版保持|
|shared-copy-v1/report.json|親8＋対照32／改善38確認passed。各5実Present、import／busy／sequence拒否、exact release、3slot再利用／再接続、4History、RGBA一致、Fence3→2、回収|

前4GPU reportの21回収観測は4,007／4,007、live0／allocation0。共有Submitの両producer326／326、両consumer35／35、各二接続のNT／export18／18。
Windows CoreCLRの代表経路であり、Validation layer、Native全GPU／SDK／他Target／全旧回帰／CI／正式保存点を追加認証しない。

`source-final-v4.json` はRendering／Vulkan／Live／Probeの379 source／project fileを記録し、v4比較後に一致を確認した。外部compiler／runtime／NuGet／全依存閉包のsnapshot証明とは分ける。
Product receiptはCPU v1／早期v2／v3／最終v4ごとの16〜17fileを起動時照合した。v2のCatalogはv44、v3／v4はv45。旧wrapper改行の修正前のv2／v3測定を最終v4の互換検査へ流用しない。

失敗原本を保持する。`cpu-check-v1` は材質係数更新にもnative生成0を求めたfixtureの誤りで、既存material再作成を維持して無変更／poseだけへ確認範囲を修正した。
`focused-v1` は単出力wrapperの14追加CRをgoldenで検出。旧snapshotの元改行へ戻し、旧hashを変更せず `focused-v2` の全4hashを確認した。保存上限／有限値／画質閾値を緩めて通していない。

## 10.48 — Camera移動とSource／Postの同一Submit

ユーザーの「描画時間のばらつきと残るGPU待機の削減」「1stpersonviewでも」に対応する追加実装。最終v9のProbe／Live Buildは警告0／error0。GPU／CPUの代表境界と移動Cameraの実Presentを確認した。旧10.47のProfiler付き数値から改善率を作らない。

Camera変更時も、既に完全成功したexact私有Mesh／Worldの頂点検査を再利用する。初回にsource Positionの最大絶対値と実World transform出力の最大絶対値を保持し、現在のclip／lightClipの各成分とPerspectiveのEye差／LengthSquaredへdoubleの保守的上界を適用する。
`MaxFloat/32`より小さい十分なheadroomを示せる場合だけ頂点loopを省く。上界不足は旧full loopへ戻すため、大座標の有効なcancellationを拒否しない。World／Normalの検査とNormalの1e-8境界はexact旧成功receiptを使い、近似boundsへ置き換えない。
Camera／inverse／composite matrix／静的資産／shape／ID／Binding／UIの検査、完全Frame成功後だけの採用、4,096件上限、削除とfailed TryEditの保持は維持する。公開mutable Frameはfull検査のまま。`InspectValidation()`の`CameraHeadroomReuses`／`CameraHeadroomFallbacks`で実行経路を観測できる。

`RenderSceneFrame.Camera`は可変配列を持たない現在の値Cameraを返す。`BuildFrame`末尾の任意`directionalShadowSelectionCamera`で、明示Cascade選択Cameraを一回のowned検査に含める。旧nullの意味と保存を維持し、with helperによる追加full検査を必要としない。

DeferredはSource Geometry／Lighting／追加出力とPost、通常共有copyを一つのcommand／Submit／owner Fenceへまとめる。Source用208bytes UniformとdescriptorをPost用から分離し、同Submit内のhost上書きを防ぐ。instance順は同じまま、GPU readbackは追加しない。成功する共通Fence後だけSource metadata／Query、History／View／Motion／compute cache／共有publicationを確定する。受理済みSubmit後の失敗はpoisonで扱う。
`DeferredFrameSubmissionMode`とprofileの`DeferredFrameSubmission`が`frame-batch`／比較`source-post`を返す。対照はowner生成前の`ENGINE_RENDER_LEGACY_DEFERRED_FRAME_SUBMISSION=1`。cold History初期化・explicit reset／Captureは別Submitとして残り、常に全operationが1Fenceになるとはしない。

[first-person recipe](../assets/showcase/prism-atrium/live-first-person.json)は、目高1.72mを中心としたbounded translationと独立yaw／pitchを毎Frame公開`SetCamera`へ渡す。raster FOV.82rad、固定の明示Cascade選択FOV1.50radを使う。同固定時刻で同Camera値を再生成し、入力を積分して差を蓄積しない。任意の長距離移動／Cascade配置の自動更新や入力Controllerをこのfixtureの確認範囲に含めない。実Eyeに依存するSky LUTはtranslationで正しく更新し、View依存を細分化する最適化は本工程に含めない。

### 10.47のNoProfile条件の訂正

旧launchはPowerShellでnullを`SetEnvironmentVariable`へ渡した結果、Windowsで空文字の環境値が残った。旧`GpuProfileOutput.DirectoryPath`は空文字を有効なdirectoryと扱い、NoProfile指定でもGPU queriesと毎Frame metadataを有効にした。
v6の証拠はrepository rootの[producer-63484.ndjson](../producer-63484.ndjson)、12,596,371bytes。**v5／v6の48.99／52.16／57.22／56.59／61.15FPSなどの原本・数値は保持し、Profiler無効の比較とした記述を訂正する。** Profilerの費用を推定して元数値を補正しない。
新launchは`[NullString]::Value`で環境値をunsetし、保存した旧環境の復元にも同じ扱いを使う。エンジン側も`string.IsNullOrWhiteSpace`でempty／whitespaceを無効とし、ownerの`IsGpuProfilingEnabled`でconstructor時の状態を確認する。新しいProfiler無し結果とProfiler付きのPass分析は別runで残す。

### Material契約の再利用

profile付きv8でMaterial検査の外れ値6.2326msを観測したため、v9はownerの材料ID別最大128件で、**exact ShaderProgram参照＋immutable resolved Binding参照**の成功検査を再利用する。対象はShadow無しBindingだけ。Binding契約、immutable Texture／CubeのDevice検査とその論理容量subtotalを再利用し、Camera／現在Shadow／可変Mesh UV／BaseTexture／合計64MiB予算は毎Draw検査する。参照の違う同値Bindingも再検査する。
これはimmutable契約だけのproofであり、GPU Frame成功や旧画面採用の証拠ではない。削除IDは回収し、候補失敗時の旧GPU／History保持を維持する。比較はowner生成前の `ENGINE_RENDER_LEGACY_MATERIAL_VALIDATION=1`。public／保存schema／Catalog／IR／ABIは変えない。

### 同時刻の移動Camera測定

`--animation-step 0.0166666667` でframe番号に同じScene時刻を与え、Cameraと展示物を動かした。壁時計進行のv7は予備結果として保持する。標準の制作実行は壁時計のまま、`--fixed-time` は別の停止条件である。
各runは600の実Present、warmはseq33以降、Captureと隣接間隔を除いた567区間。いずれも最大2件FIFO、producer1920×1080／Swapchain1440×810 scaled、Camera変更599件、**IsGpuProfilingEnabled=false／新PIDのroot metadata file無し**を確認した。

|同Product比較|平均reply read FPS|入力中央値ms|Draw p95 ms|reply read p95 ms|16.67ms超／567|reply最大ms|
|---|---:|---:|---:|---:|---:|---:|
|v8・旧Builder＋Source/Post二段階|60.17395|1.5188|17.4300|20.0612|245|25.9816|
|v8・Camera headroom＋二段階|60.04819|.9262|18.5725|20.3533|249|25.8642|
|v8・Camera headroom＋Frame batch|62.30774|.7872|18.4098|20.1290|164|30.4872|
|v9・Material再利用off／Frame batch|63.36068|.7637|17.8555|19.8416|138|29.5352|
|v9・Material再利用on／Frame batch|63.87478|.6504|17.5400|19.1548|113|30.8118|

v8のGPU統合は平均／超過件数を改善したがp95はほぼ同じで最大は悪化。v9のMaterial追加は平均約.81%、reply p95約3.46%の改善に留まり、最大値は悪化した。**安定60FPS、長期／physical scanoutは未達・未測定。** 異なるProductのv8→v9を一つの改善率へまとめない。
原本は `fps-comparison-v8.json`／`fps-material-comparison-v9.json`。`fps-pixels-v8.json`／`fps-pixels-v9.json` は各対照のseq8／600の全RGBAと初期／最終Camera値の一致を記録する。input、Draw、host reply read、owner Ackを区別し、FIFO owner処理の遅れをIPC待ちと呼ばない。

profileは別240run／normal207件。v8 Source/Postの実GPU active中央値11.361664ms、span12.373536msに対し、Frame batch active／spanは11.303200msで、間のhost gapを短縮した。`gpu-profile-comparison-v8.json`を参照。
v9 `gpu-profile-v9.json` のFrame batch GPU span中央値11.295104／p95 13.027808ms、Fence待ち中央値11.7893／p95 13.2813ms。Material検査中央値.2349／p95 1.2962／最大2.1009ms、Lighting準備最大5.2998ms。これらはProfiler付き結果で、NoProfile FPSへ補正加算しない。共有copy tailは最後のPost timestamp外で、QueueSubmit単独／GC／OS scheduleを計測したとはしない。

### 確認と回収

|原本|結果|
|---|---|
|profile-output-v7/report.json|17 passed。unset／empty／whitespaceと明示directory、既存出力契約|
|moving-camera-v7/report.json|182 passed。Camera上界とfull oracle／fallback／private Mesh／拒否保持、代表GPU全保持bits。2owner640／640|
|frame-submission-v7/report.json|117 passed。旧／新×mutable／typed、移動／yaw／pose／UI／材質／cut、全保持bits／RGBA、steady2→1。4owner1,248／1,248|
|shared-copy-v8/report.json|親9＋対照32／改善38 passed。各5実Present、default steady分離2／統合1、slot再利用／reconnect、全RGBA／拒否／NT回収|
|catalog-v47.json|75 passed。21契約／32,756bytes、Camera／選択／fallbackとowner mode／profileの発見|
|material-validation-v9/report.json|57 passed。exactref／newref／Uniform／actualMesh、Texture意味／UV／予算／BaseTexture拒否、旧HDR／candidate保持。4owner582／582|
|fifo-reload-v8-verification.json|77実Present。invalid Sourceで旧Capture、valid候補／再接続後Capture、Close。2producer1,106／1,106、consumer35／35、discovery76／76、NT／export18／18、outstanding0／ALC0|

各通常Drawの画像readback／CPU画像転送は0。v9の600対照各producer553／553、consumer23／23、discovery76／76、NT／export9／9、process1／1、outstanding0、ALC0、live0／allocation0。
`completion-v9.json` は最終Source384file／Product16fileの測定後照合とrun状態・資源回収を確認する。v7／v8 focusedはそれぞれの凍結製品で、v9はMaterial変更境界と最終実Sceneを追加確認した。全旧回帰を再実行したとはしない。Source scopeは外部compiler／runtime／NuGet／全依存閉包のsnapshotではない。

起動: `./assets/showcase/prism-atrium/run.ps1 -FirstPerson`。自動のbounded walk／yaw／pitchで、ゲーム用WASD／collision Controllerは別工程。Cascade選択の固定範囲外には公開Refitと値更新が必要。

## 次の残費用

三Cascade×Casterの頂点finite検査がMaterialとLighting準備の両方にあり、Shape culling、入力／watcherを含むCPU外れ値も残る。次はこの重複を所有とfinite契約を保って減らし、GPU主費用を計測に沿って改善する。旧2Fence／Camera変更時の全再走査は上段10.47の履歴である。
真の複数frame GPU同時進行は、frame別Uniform／descriptor／command／Fence／Query／History・transient所有の別工程。単にWaitを消さない。
SSR rawは約2msの主GPU費用として残る。conditional一括の悪化を保持し、GPU品質設定を自動で下げない。
薄形状・雲輪郭のfallback／Temporal／雲lighting 3D LUT・雲影、一般GI品質、2 Probe完全保存容量の延期は維持する。

## 2026-11-03：WithCamera の検証済み receipt 再利用

`RenderSceneFrame.WithCamera` に、Builderの完全成功済み私有Mesh・instance配列へ結び付いたproofを渡す。MeshとWorldが一致し、同じCameraまたは現在Cameraの保守的headroomが成立する場合だけ、以前成功したMesh／頂点の検証結果を再利用する。Camera・Cascade選択、shape、material、instance、Binding、UIと派生行列は今までどおり検査する。proofなし、LOD crossfade、headroom不足では従来の完全走査を行う。Builderの後続編集・失敗を元Frameのproofに混ぜず、公開可変exportにはproofを渡さない。公開APIと拒否規則は維持する。

CoreCLR moving-camera probe 142条件、scene-frame preparation probe 成功。追加9条件は再利用数、元の公開完全検証との出力・診断一致、非有限／範囲外Camera、大座標の有効cancellationとoverflow、proofなしfallback、拒否後の旧Frame保持を確認。既知のsampling／history／temporal／emitterの4失敗は基点と同じ診断。海のGPU2・自由Camera入力なしでは、入力構築中央値が固定stepの2組で11.741→0.174／11.431→0.171 ms、実時間で11.172→0.186／11.629→0.181 ms。Present中央値も各組で短縮。作者Cameraの2組は中央値の差が−0.163／＋0.265 msで、p95は1組が増加し別組が減少しており、残る変動を過小評価しない。

海の作者Cameraの候補はGPU2でproduction6と471/471 frame一致し、自由Camera入力なしの固定stepは基準とframe 8／135が2組とも一致。実際のカメラ入力、他のScene／Target、NativeAOTの追加確認、長期安定60 FPSは今回未確認。統合および公開結果は作業報告を参照する。
