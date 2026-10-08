# 大気LUT・複数散乱・動的世代・Volume Shadow・雲の初回実装

2026-10-07の「実装を順番によろしく」で、提案した5工程を順に追加した。現在地10.45。[公開C#契約](../spec/atmosphere-transport-v1.md)、[前工程10.44](atmosphere-sky-progress.md)、[制作ロードマップ](llm-rendering-authoring-roadmap.md)を参照する。限定した実行経路の確認であり、UE Sky Atmosphere／Volumetric Cloudの全品質完成とはしない。

## 実装範囲

|順|公開制作経路|今回の範囲|
|---|---|---|
|1|AtmosphereLookupShader／AtmosphereLookupAuthoring|球状mediumのRGB透過率を公開ComputeでRGBA32F LUTへ生成。公開BufferからColor／Compute／雲のsolar transmissionへ接続|
|2|AtmosphereModel／AtmosphereMultipleScatteringLut／AtmosphereTransportTable|local isotropicの有限な複数散乱近似とLambert ground。per-unit solarのCPU表を所有HDR CUB1に保存しGPU積分へ渡す|
|3|AtmosphereRuntimeController／AtmosphereRuntimeAuthoring|active1＋最新dirty1、CPU背景準備、完全Sky／直接太陽光／IBL／transport世代、同owner候補成功時だけAck|
|4|AtmosphereGpuAuthoringのvisibility callback|名前付きShadowを直接のgeometry in-scatteringへ接続。global isotropicと背景Skyを局所Shadowで消さない|
|5|VolumetricCloudShader／VolumetricCloudAuthoring|公開Color PassのBox雲。作者のdensity／大気solar transmission／world Shadow、自己遮蔽、Depth clipping、値更新と所有保存|

LUTは既定32×16／8KiB、明示16／32軸・16／32 ray step、最大16KiB。log／linear高度とhorizon-relative二次solar cosine座標を明示する。opaque planet遮蔽はRGB0、horizon境界は可視側の片側極限。表のSource identityはextinction／radii／settingsで、太陽方向・energy・observerを含めない。FrameTransientのため**GPU表は毎Draw再生成**する。dirtyだけ再生成する常駐GPU cacheは未実装。

GPU SkyとAerialは公開同View Depthを使う1 Color Pass。球状経路を8／16／32 segmentへ分け、RGB T／Sとground terminalを合成する。geometryはreference周辺の局所距離制限を維持し、backgroundは実View eyeからのsky ray。惑星内部のSolarTransmittanceは0、未使用の内部queryもfiniteにする。大気上端より外側は未対応の具体的拒否を維持する。

複数散乱はper-unit Psi＝seed／(1-medium feedback)のlocal isotropic近似。feedbackが非収束なら拒否し、clampで隠さない。地表の直接光とsingle-sky illuminationをseedへ含め、outward hemisphereの散乱積分をgroundへ戻す。真空で凸地表が自分自身を照らす誤ったfeedbackは除去した。非localの完全連成solve／全bounce品質ではない。GroundAlbedo=0、MultipleScatteringScale=0の既定は旧ATMOS1 hashと単一散乱演算を保持する。

動的Sourceは通知Revisionとcontent hashを分け、同値は再準備しない。完全Model／Sky／Environment／TransportをTask.Runで私有準備し、値を先に直接光へ反映しない。Prepare前後と成功Ackで最新Source・exact lease・ownerを照合する。失敗候補は旧世代・画面・owned bytesを保持する。取消は非blockingでCompletionがCPU worker終了を観測する。**strict latestのため連続変更では採用が遅れる可能性があり、GPU候補生成・最終交換は同期**。任意callbackが同bundleを正しく使うことまで自動証明しない。

雲は8／16 view step＋4 sun sampleの単一散乱。RGB extinction／albedo／HG phase、soft ellipsoid＋sinの既定density、作者の型付きdensity callbackを使う。Cloud専用のfull-resolution numeric Bufferは増やさず、Color出力とinput alphaを保持する。3D Texture／weather streaming／cloud multiple scattering／Cloud→ground shadow map／Temporal／大気と雲のjoint transportは未実装。

## 公開境界と保存

RenderShaderBuilder.RequireParameter<T>(name)で同ownerの既存Uniform handleを再利用できる。cloudSunからDirectionToSunを通して大気のsolar queryへ接続する最小例は公開契約に記載した。固定Pass列、Shader文字列やSample名のエンジン分岐を通常制作へ追加していない。

一般Colorのraw所有保存が512KiBを超える場合も既存DPV6へ圧縮する。physical512KiB／expanded8MiB、所有ファイル数、Plan／IR／Binding ABI、native32／node4096等の既存上限は維持する。小さい旧DPV2は従来形式のまま。データCubeはRGBA32Fのまま、元表のgridをsquare containerへ保持してbilinear knotをresamplingしない。

Catalog v43／21契約／32,682bytes。volume.fogから新API・bounds・最小例・診断を取得でき、pipeline.colorで型付きUniform再利用を発見できる。古い汎用capabilitiesのvolume.fogもimplemented-limitedへ修正した。

## 主要確認と原本

Windows CoreCLR、RTX 4070 Laptop GPU。新規工程に対応したfocused確認で、全旧回帰やNative全GPUの再認証ではない。原本はartifacts/physical-atmosphere配下。Build成功後に実行し、失敗原本を成功runへ上書きしていない。

|原本|結果|owned保存bytes|native生成／回収（discoveryを含む）|
|---|---|---:|---:|
|helper-cpu-eye/cpu.json|CPU189 passed。物理・Runtime・Cloudと既存Cube／Catalog境界を含む|—|—|
|lookup-gpu-final/report.json|29 passed。Earth log／小惑星linear、全texel・bilinear・世界位置solar query・不正候補|91,001／76,293|1,008／1,008|
|transport-gpu-eye/report.json|15 passed。MS／ground／E2／Shadow／高度0／owned cold|190,221|745／745|
|runtime-gpu-v1/report.json|16 passed。背景完全世代E1→E2、失敗旧版保持、owned cold|119,309|614／614|
|cloud-gpu-v3/report.json|50 passed。CPU28を含む。実HDR、自己遮蔽、callback、GPU不正値拒否、owned cold|95,968|642／642|

全GPU runは通常Drawの画像readback／CPU画像転送0、正常終了のlive0／allocation0。元Cook folderを外したcompiler-free coldで全HDR tensorと表示RGBAが一致した。設定値のみの変更は追加Cook／native生成0を確認した。

透過LUT全texelの独立double参照との差はEarth最大7.152557e-7、小惑星最大1.859665e-5。opaque planet内部64点×2条件はexact0、observer64点×2条件の最大差5.960465e-8。MS／ground／discのsolar E2は全HDRがexact2倍。Volume Shadowはgeometry552pixelを減光し、背景5,592pixelをexact保持した。雲の既定procedural全HDRの最大差7.390976e-6、凍結許容2e-5＋2e-4*abs(reference)。coverage0／vacuumはexact identity。

最終読み取り監査で、背景Skyは実Camera Eyeを使う一方、Solar diskだけがreference observer高度の透過率を使う不整合を検出し修正した。diskも実EyeのSolarTransmittanceへ揃え、不要なNativeを1個除去した。transport-gpu-eyeの追加条件では、100m/world unit・observer1km・Eyeがreferenceの800unit上の構成と、observer81km・referenceをEyeに合わせた構成が同じ物理位置を記述する。全background HDR（visible disk peak1,061.3439）の最大差1.4901161e-7、no-Cook／native生成0を確認した。

初回lookup-gpu-v1／v2の保存容量失敗、cloud-gpu-v1のUniform/native名重複、v2の一般Color保存容量失敗、初回transport-live-profileのbelow-planet unused solar queryによるGPU非finite拒否を保持する。それぞれ公開境界・容量・finite検査を緩めず修正した。最新lookupで最後の修正を直接検査した。古いbinaryで実行したCPU中間runを最終拡張確認に数えない。

再実行入口は[verify-atmosphere-transport.ps1](../eng/verify-atmosphere-transport.ps1)。built CoreCLR Probeと固定Shader directoryを受け、CPUまたはLookup→Transport→Runtime→Cloudを逐次実行する。helperのparser確認と最終Cpu scopeのCPU189をhelper-cpu-eye/cpu.jsonで確認した。GPUは個別CLIで上表を実行し、helper全体の新しい一括runは行っていない。最終CLI発見はcapabilities-transport-final.json／catalog-transport-final.json。

## 実Sampleと費用

PRISM ATRIUMの公開Deferred／Shadow／AO／SSRへ新LUT・transport・雲を接続した。Sky＋Aerialの2 ColorをLUT Compute＋combined Colorへ置換し、Cloud Colorを足して作者16Pass。storage budget256MiBの作者明示値を維持する。

最終transport-live-profile-eyeで1920×1080 GPU描画／共有画像、1440×810 Swapchainへのscaled Presentを240回確認した。前工程資料の「実1080p表示」はproducer画像解像度を指し、Swapchain自体の1920×1080 Present認証とは区別する。通常画像転送0、export／NT各9／9、process1／1、outstanding0、producer538／538・discovery76／76・consumer23／23、live0／allocation0。最終PNGは[実GPU画像](../artifacts/physical-atmosphere/transport-live-profile-eye/consumer/aureole-240.png)。

fixed-time0、opt-in profiling、warm207frame（33〜239、Capture8／240除外）。GPU Pass値は連続する完了timestamp間の区間を分割した観測。

|ms|中央値|p95|最大|
|---|---:|---:|---:|
|透過LUT GPU|0.007168|0.007168|0.008192|
|Sky＋Aerial transport GPU|9.332736|11.334656|11.675648|
|Cloud GPU|5.443584|7.340032|7.702528|
|同frameの大気＋Cloud GPU|16.243712|16.979968|18.606080|
|producer wall|33.2229|37.6049|49.8080|
|active GPU stage合計|26.047872|27.776096|28.952896|
|GPU span|26.837024|28.610144|29.633440|

原本はtransport-live-profile-eye/live.json／同-profile/*.ndjson／performance-transport-eye.json。全native allocation758,440,008bytesは他Passと診断も含み、雲だけのVRAMではない。重い旧雲設定のv2とdisk修正前のv3は別runとして保持し、sample変更を同条件高速化と呼ばない。**60FPS未達**。新しい球状積分・複数散乱／ground lookupと雲を追加した費用で、旧局所17高度knotより高速になったとはしない。

起動は既知main 4d9fe1be1bbff055e6073fb6db0212cbffa22856に現在の描画overlayを適用した準備checkout。今回fresh fetchした純mainではない。Source receipt engine-source-transport-eye.jsonの118fileはroot／準備側hash一致、Product receipt product-transport-eye.jsonの17fileを起動前に照合した。sample sourceはlive compilerが受理したhashをlive.jsonに記録する。これらは全依存閉包のsnapshot証明とは区別する。

## 次の優先順

1. 1080p費用を削減する。まずSky View／Aerial Perspectiveの再利用LUT、低解像度評価＋Depth-aware upsample等を公開Pass／Resourceで選べる制作APIへ追加する。geometry／cloudのGPU実行範囲を絞り、現行全解像度の参照経路を比較基準として残す。
2. dirty LUT／依存別cacheとGPU候補背景準備を接続し、連続太陽・observer変更の明示lag／時間blendと最終採用待ちを調整する。完全世代と失敗旧版保持を維持する。
3. 雲影、空／雲のjoint transport、時間方向filter、一般高度・地平線・雲品質を拡張する。MSの非local品質とGPU準備は別に比較する。

NativeAOT大気全GPU／SDK／他Target／長期60／LLM制作評価／全旧回帰／CI／正式保存点は別工程。GI同期負荷、2 Probe完全保存容量の延期を維持する。
