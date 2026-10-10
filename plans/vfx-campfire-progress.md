# 共有Campfire・広いBloom・Heatの進捗

現在のLive Sampleは[炎の立体感と煙の流れ](vfx-volume-flow-progress.md)へ進み、21Pass／4Historyを明示選択する。以下の19Passの結果は旧構成と凍結製品の履歴として保持する。

凍結製品と後発rootの作者Normal／previous-view-ray差分は[最終検証範囲の補足](../artifacts/vfx-campfire/final-scope-clarification.md)へ記録する。

2026-10-09。compact後のcomposite-v2は67確認、Bloomのbloom-v4は84確認、統合Campfire／Heatのcampfire-v6は116確認、旧単体炎の回帰は34確認／GPU passed。現SourceのCatalog v80／catalog-v8は76確認passed。最新19Passで3 atlas owned保存／2 cold owner／scopeと後半Heat、同live-v7／ゲームSourceの実720frame／最終GIF／Profile180／NoProfile600を確認した。[完了台帳](../artifacts/vfx-campfire/completion-v1.json)は各原本hashと3run後のゲームC#不変を記録する。旧18Passの動画・性能・失敗原本も維持し、atlas無しのLive初期DPVと受理Materialを保存する完全owned SaveCurrentを区別する。[公開契約](../spec/vfx-campfire-v1.md)、[全体VFX計画](vfx-gpu-particles-plan.md)、[設計履歴](vfx-composite-effects-design.md)。別suite、単体炎の既存結果や他セッションの10.74描画成果へ件数を合算しない。

## Sourceで追加した範囲

`GpuParticleEffectOptions/Frame/Controller` と `GpuParticleEffectAuthoring` で、1〜3Emitter／各8section／総128slot以内を一つの共通clock、packet、packed state、global stable sort、identity WorldのPremultiplied meshへ組み立てる。固定partitionでrecipe、rate／burst／life／velocity／shape／appearance／atlasをEmitter別に保つ。粒子Historyは共有2本に収め、直接透明TemporalのView2本と計4本を維持する。

Campfire sampleはflame64／embers32／smoke32、燃料／coals、公開PBRのfloor／wall／boxと有限PointLightを追加した。調整版は新しい `CampfireFuel.cs` の丸い薪3本／炭18個を含む6 C# files、Point intensity係数2.4、embers radius .015m、smoke opacity .16、Bloom threshold .6／intensity1.1／wide64px。Stop後に残るflameの寿命から照明を減らし、煙・火の粉は別recipeで残す。煙は芸術的なemissive sprite、PointLightはlocal shadow無し、燃焼や温度を解くSimulationは追加していない。

`MultiScaleBloomAuthoring` は既存builtinを保つ別recipe。bright-before-average、奇数edgeの元pixel面積で重み付けした2×2縮小、狭広の横9／縦9tap ComputePair、HDR合成を公開APIで宣言する。新しい `MaximumPrefilterLevel` は1〜2（既定2）で、最初の抽出levelを `min(MaximumPrefilterLevel,DownsampleLevel)` へ選ぶ。既定2／L3の最大4×4・5Pass／6 FrameTransient Buffer／History0と5つの生成production Source hashを保持する。明示1／L3は最大2×2抽出→level2／3縮小で6Pass／7Buffer、同じ最終bright平均とhaloをfloat丸めの許容内で保つ設計。各設定変更は候補Cookを要する。

旧18Pass実測の1080p Bloomは論理4,665,600bytes、再利用後の物理5 Buffer／4,147,200bytes。518,400bytesの差は論理総和との比較で、owner全体のnative peak削減A/Bではない。明示1／L3の最新Sourceは論理12,960,000bytes、差8,294,400bytesを追加の低解像度fieldへ使い、最初のprefilter SPV／owned保存容量を小さくする。最終Profile-v2の実handle／寿命照合は物理6 Buffer／12,441,600bytesを確認し、同じ518,400bytesを再利用した。producer native peakは727,986,608bytesで旧18Passとの差8,294,640bytes。ただしSource／Productが異なる工程で、純粋な同製品A/Bや性能改善率とは扱わない。atlasやRenderの解像度、engineのpackage／DPV上限を維持した費用のtradeoffとして残す。

`HeatDistortionAuthoring` は1 HDR Color Pass／History0。有限ellipsoidと同View opaque Depthで元rayをclipし、移動先のbilinear4 donor Depthを保守的に検査する。offset最大8 Render pixel、zero strengthのexact identity、元alpha保持。Centerの巨大値を拒否するbounded APIで、物理燃焼／屈折率場は扱わない。

透明Temporalは明示 `AppearanceScope=TransparentLayer` の追加Sourceへ接続した。Plan28／`transparent-layer-history-appearance-v1` は使用時のみ。透明appearanceとその実producerの依存閉包を照合し、opaque light／materialと後段Heat／Bloomの値更新でView cacheを毎frame resetさせない。旧AllAppearanceの保守signatureは維持する。旧実720frameは更新とCamera719変更の後も4 History generation1を保った。campfire-v6でCPU拒否／依存閉包、opaque／Heat変更のwarm保持、透明atlas変更のView-only resetとShared保持、2 cold ownerを確認した。

|最新Campfire Source予算（明示MaximumPrefilterLevel1）|宣言値|
|---|---:|
|粒子Compute|8|
|直接透明Temporal|3Pass（pack Compute1含む）|
|Heat／Bloom／Tone|1／6／1Pass|
|総Pass／Compute|19／14|
|Buffer／History|19／4（Shared2＋View2）|
|Material texture／field|3／4（sampled resource7／8）|
|固定mesh|128slot、512頂点、768index、32byte vertex|

BloomのL4は既定2なら6Pass／7Buffer、明示1なら7Pass／8Bufferで、同sampleは19または20Pass／Bufferになる。最大でも既存Extended24Pass／24Buffer／4Historyの検査を受け、一般memory／Graph／package budgetも維持する。Sourceの定数予算内であることからCook、DPV、GPU性能を合格扱いしない。

## 原本・SourceとProductの対応

原本置き場は [artifacts/vfx-campfire](../artifacts/vfx-campfire)。[初期Source台帳](../artifacts/vfx-campfire/verification-source-initial.json) はaccepted前工程のVulkan／Probeと今回のoverrideを記録する。その後[Rendering Source台帳](../artifacts/vfx-campfire/rendering-source-at-catalog.json)からCatalog更新を含むRenderingを隔離checkoutへ採用した。`verification-source/Rendering`／`Vulkan`／`Probe` はaccepted Coreを参照する。初回rootの別工程PreviousGuide compile failureは履歴に残し、この工程での修復や現在の全root Build結果とは扱わない。[scopeの採用境界](../artifacts/vfx-campfire/scoped-appearance-source-contract.md)も残す。

|実行|製品／ゲームSource|結果原本|
|---|---|---|
|共有Effect composite-v1|probe-v4、Probe hash `00e6bb8f…`|[report](../artifacts/vfx-campfire/composite-v1/report.json)：67／67 passed、GPU passed|
|compact stateの共有Effect composite-v2|probe-v13、Probe hash `9bfb65aa…`|[report](../artifacts/vfx-campfire/composite-v2/report.json)：67／67 passed、GPU passed|
|広いBloom bloom-v3|probe-v7、Probe hash `ad3a8117…`|[report](../artifacts/vfx-campfire/bloom-v3/report.json)：62／62 passed、GPU passed|
|小さい抽出を含むBloom bloom-v4|probe-v12、Probe hash `2501f080…`|[report](../artifacts/vfx-campfire/bloom-v4/report.json)：84／84 passed、GPU passed|
|Campfire preview-v1|live-v3、game Source5 C# files、compile hash `0bf87b40…`|[Live](../artifacts/vfx-campfire/preview-v1/live.json)／[起動・hash](../artifacts/vfx-campfire/execution-preview-v1.json)|
|調整版 preview-v2|live-v4、game Source6 C# files、compile hash `5e61781e…`|[Live](../artifacts/vfx-campfire/preview-v2/live.json)／[起動・hash](../artifacts/vfx-campfire/execution-preview-v2.json)|
|統合検査の途中Build|probe-v8、Probe hash `41822536…`|[Build](../artifacts/vfx-campfire/build-probe-v8.log)：warning0／error0。[campfire-v1](../artifacts/vfx-campfire/campfire-v1/report.json) はCPU途中で停止、GPU unverified|
|実動画／Profile／NoProfile|live-v5、game Source6 C# files、compile hash `21a77c7a…`|[動画](../artifacts/vfx-campfire/video-v1/live.json)／[Profile](../artifacts/vfx-campfire/profile-v1/live.json)／[NoProfile](../artifacts/vfx-campfire/no-profile-v1/live.json)：720／180／600frame完了|
|focused検査用Build|probe-v10、Probe hash `37f1978e…`|[Build](../artifacts/vfx-campfire/build-probe-v10.log)：warning0／error0。[campfire-v2](../artifacts/vfx-campfire/campfire-v2/report.json)：51確認後に初期DPV保存を拒否。Catalog-v6は76／76 passed|
|CompactJsonへ揃えた検査Build|probe-v11、metadata／harness更新|[Build](../artifacts/vfx-campfire/build-probe-v11.log)：warning0／error0。[campfire-v3](../artifacts/vfx-campfire/campfire-v3/report.json)：52確認後も初期DPV保存を拒否、GPU unverified|
|MaximumPrefilterLevel1の19Pass検査Build|probe-v12|[Build](../artifacts/vfx-campfire/build-probe-v12.log)：warning0／error0。[campfire-v4](../artifacts/vfx-campfire/campfire-v4/report.json)：52確認後SaveCurrent容量拒否。Catalog-v7は76／76 passed|
|一時容量診断Product|probe-diagnostic-v1、frozen保存closureに診断文言だけ追加|[report](../artifacts/vfx-campfire/campfire-diagnostic-v1/report.json)：52確認後に圧縮／raw／top filesを記録して容量拒否。一般Sourceの修復／成功Productとは扱わない|
|compact stateのCampfire／Heat検査|probe-v13|[Build](../artifacts/vfx-campfire/build-probe-v13.log)：warning0／error0。[campfire-v5](../artifacts/vfx-campfire/campfire-v5/report.json)：前段保存／cold／scope成功、92件目Heat oracleでfailed／GPU unverified|
|Heat oracle訂正後の最終検査|probe-v15、Probe hash `8847d4c0…`|[Heat-v2](../artifacts/vfx-campfire/heat-v2/report.json)：41／41 passed。[Campfire-v6](../artifacts/vfx-campfire/campfire-v6/report.json)：116／116 passed、共にGPU passed|
|旧単体炎の最終回帰|同probe-v15|[legacy-fire-v1](../artifacts/vfx-campfire/legacy-fire-v1/report.json)：34／34 passed、GPU passed|
|最終19Passの実動画／Profile／NoProfile|live-v7、game Source6 C# files、compile hash `6f2d1527…`|[動画](../artifacts/vfx-campfire/video-v2/live.json)／[Profile](../artifacts/vfx-campfire/profile-v2/live.json)／[NoProfile](../artifacts/vfx-campfire/no-profile-v2/live.json)：720／180／600frame完了|

probe-v7も[Build](../artifacts/vfx-campfire/build-probe-v7.log) warning0／error0。preview-v1のRendering DLLは `9a7e8371…`、preview-v2／probe-v7／probe-v8は `f6cbd25c…`。Vulkan DLLはこれらで `f003a414…` を共有するが、ゲームSourceとRendering DLLが異なる両previewをsame-product A/Bにしない。preview起動台帳は各runのProductBefore／After一致とExit0を記録する。これはdisk上のhash・起動の出所であり、loaded-image自己証明ではない。

旧video／Profile／NoProfileのlive-v5はaccepted host／Coreにprobe-v9のRendering `0a043347…` とVulkan `f003a414…` を合わせた製品で、3runの5 DLL hash、ゲームcompile hash、各ProductBefore／Afterが一致しExit0。[動画起動](../artifacts/vfx-campfire/execution-video-v1.json)／[Profile起動](../artifacts/vfx-campfire/execution-profile-v1.json)／[NoProfile起動](../artifacts/vfx-campfire/execution-no-profile-v1.json)に引数・環境を保存した。probe-v10はCatalog fullscopeのPair復元、metadata alias検査、追加cold owner検査を含む別Buildで、Rendering `5295de26…`、Vulkan `abd1947c…`。当時のVulkan Sourceがv7以降同じでも、参照製品を変えて再BuildしたDLL hashを同一としない。その後のsmall prefilter／compact state Source変更を旧製品へ読み替えない。

最終live-v7はaccepted host／Coreとprobe-v13のRendering `6608cd87…`／Vulkan `ac8f5760…` を使用した。[初回最終台帳](../artifacts/vfx-campfire/source-product-final-probe-v15.json)と[実行完了後台帳](../artifacts/vfx-campfire/source-product-final-probe-v15-completion.json)は540対象Sourceを記録し、probe-v13と最終probe-v15のCore／Rendering／Vulkanがbyte一致、差がHeat oracleを含む検査側であることを照合する。video-v2／Profile-v2／NoProfile-v2の5 DLL hash、ゲームcompile hash `6f2d1527…`、各ProductBefore／Afterが一致し、全Exit0。[動画起動](../artifacts/vfx-campfire/execution-video-v2.json)／[Profile起動](../artifacts/vfx-campfire/execution-profile-v2.json)／[NoProfile起動](../artifacts/vfx-campfire/execution-no-profile-v2.json)と[ゲームSource保存](../artifacts/vfx-campfire/game-source-video-v2)へ出所を残す。[完了台帳](../artifacts/vfx-campfire/completion-v1.json)は5suite（Heat-onlyは統合suiteと重なるため別加算しない）、3run、ゲームC#不変、owned2保存、GIF／性能原本のhashをまとめる。rootの別Guide／previous-view-ray工程の後発差分は凍結製品へ含めず、Source台帳の各hashと採用境界を参照する。隔離製品のdisk hash／起動照合であり、loaded-image自己証明や全root Build成功ではない。

現在のRendering Catalog Sourceは `render-authoring-v80`／Plan最大28。[catalog-v8](../artifacts/vfx-campfire/catalog-v8.log) は76／76確認passed、実UTF8 32,695bytesで32,768bytes以内。先行[catalog-v6](../artifacts/vfx-campfire/catalog-v6.log)も76／76、同じoverview bytesだった。正確なAPI member／aliasとGeometry／Pair fullscopeを照合した。旧版の途中失敗をこの成功へ書き換えず、GPU未実行のCatalog検査をGPU品質の認証としない。

[catalog-v7](../artifacts/vfx-campfire/catalog-v7.log) も76／76 passed・UTF8 32,695bytes。新Bloom optionの長いfullscopeを更新し、上限とoverviewの実測値を維持する。

Effect schema1のinput snapshot最大1MiBと、完全owned DPV512KiB／Post package上限は別に照合する。初期Live DPVについて重要訂正：preview-v1の516,019bytes、調整版／video／Profile／NoProfileの516,602bytesはsave extent256×144／compact encodingで512KiB内でも、Material libraryの `defaults={}`・texture0で3 atlasを所有していなかった。宣言の `builder.Texture(name, recipe.Atlas)` defaultsと、保存した受理Material-IDのdefaultsを混同していた。旧Live／GIF／性能は描画観測として保ち、完全owned保存完成の証拠から外す。

Draw後の `SaveCurrent` で初めて受理Material-IDを追加し、3 atlasのFTX2計303,176bytesを含む。明示MaximumPrefilterLevel1の診断は圧縮payload568,568bytes／raw5,124,949bytes／151filesで512KiB超。最大SPVは `camp-state` の890,292bytesだった。Bloom抽出の縮小やCompactJsonだけで解決せず、shared state shaderをlossless compact化してprobe-v13へ採用した。固定partitionのrecipeを先に選び同じ8rowを一度だけ評価する。paddingの有限なstripe0／capacity1と最終sentinel gate、global identity、Emitter／Effect epoch、Kill rowの順序を保ち、Native23／32。root／frozen Source SHA `934d3bc1…` 一致。

最終campfire-v6では、Apply受理後の初期 `SaveCurrent` が520,410bytes、Draw後が520,409bytesで、双方3 atlas defaultsを所有して512KiB内。各DPVのfresh ownerで4 invalid History、全incoming Material bindingを外した3 GPU atlasとopaque fuel／light、独立birth oracle、exact packed stateと透明／不透明HDR、初回旧Camera invalid、普通画像転送0を確認した。これはLive起動時のatlas無しDPVとは別の保存・復元検査。新video-v2／Profile-v2／NoProfile-v2のLive initial Create DPV451,510bytesもtexture0で、完全ownedの証拠は上記SaveCurrent／2 cold ownerへ限定する。既存opt-in CompactJson、engineの512KiB上限／既定encodingを維持する。先行v5のHeat失敗と最終v6の116／116・GPU passedを分ける。

## 確定した限定結果

Bloomは97×65・既定L3、5 Production Pass／6 FrameTransient Buffer／History0で、5種類の既知信号を独立double Gaussianへ照合した。最終HDR、元alpha exact、各横／縦field、奇数edge、普通Drawの画像転送0、failed candidateのowner／owned bytes保持を確認した。検査fixtureだけRetained Copyを5本追加し、CPU recipeの予算と区別する。native回収は76／76と180／180、live0／allocation0。L4／全extent・Target、動画品質／性能を認証しない。

bloom-v4はprobe-v12で84／84確認／GPU passed。既定2の5 production Source hashはbloom-v3と一致し、明示1のprefilter SPVは225,068→60,600bytes。7 Production FrameTransient Bufferにfixture-only Retained Copy5本を追加し、97×65の定数／右下odd partial block／最大65504 HDRについて、独立double oracleと既定2の実Prefilter、最終HDR、alpha exact、普通転送0を確認した。3つのowner receiptは76／76・180／180・192／192、全live0／allocation0。このfocused成功をCampfireのowned DPV成功へ読み替えない。

composite-v2はprobe-v13で67／67確認／GPU passed。compact state Sourceを既存の独立timeline／packet／global permutation oracleへ照合し、packet prefix／packed末尾exact、padding identity0、最大16,777,215の直接GPU値、selective sameclock epoch、Effect epoch、Kill／rewind／coldを確認した。5つのowner receiptは76／76・283／283・279／279・76／76・277／277、全live0／allocation0。小さいComposite fixtureのowned coldと、実Campfireの3 atlas保存を別に記録する。

heat-v2はprobe-v15で41／41確認／GPU passed。97×65のortho／perspectiveで独立near-ray／ellipsoid／4 donor depth／Clamp bilinear oracleへ照合した。時刻.125／.625の最大誤差はortho7.6294e-6／7.5102e-6、perspective2.9325e-5／2.9802e-5。zero strength／元alpha／前景exact、finite warp、invalid candidate後のowner／pixels保持、通常転送0を確認し、4 receiptは76／76・121／121・76／76・121／121、全live0／allocation0。

campfire-v6は同probe-v15で116／116確認／GPU passed。3 atlas所有／2 cold owner／lighting／scope／通常転送0に後半Heatを含む。8 receiptは76／76・468／468・468／468・526／526・76／76・121／121・76／76・121／121、全live0／allocation0。Heat-only41件はこの統合検査と重なり、独立件数として合算しない。probe-v13とv15のCore／Rendering／Vulkanはbyte一致し、差は検査側。新19PassのLive動画・性能は次節へ分ける。

旧単体炎のlegacy-fire-v1は同probe-v15で34／34確認／GPU passed。既存単体経路の回帰として共有Campfireと分ける。5 owner receiptは76／76・303／303・301／301・76／76・299／299、全live0／allocation0で回収した。過去の炎品質検査や他suiteと件数を合算しない。

## 最終19Pass Sourceの実動画・Profile／NoProfile

|同live-v7／ゲームSourceの確定観測|video-v2|profile-v2|no-profile-v2|
|---|---:|---:|---:|
|frame／completed GPU frame／Camera変更|720／720／719|180／180／179|600／600／599|
|parameter更新|1,440|360|1,200|
|Pass／Compute／Buffer／History|19／14／19／4|19／14／19／4|19／14／19／4|
|最終History generation／frame|全て1／721|全て1／181|全て1／601|
|通常共有画像readback／CPU転送|0／0bytes|0／0bytes|0／0bytes|
|producer回収 created／destroyed|474／474|474／474|474／474|
|discovery／consumer回収|76／76・25／25|76／76・25／25|76／76・25／25|
|共有export handle／consumer NT回収|各9／9|各9／9|各9／9|
|producer native peak|727,986,608bytes|727,986,608bytes|727,986,608bytes|
|GPU timestamp profile|無効|有効|無効|
|Live initial DPV（texture0）|451,510bytes|451,510bytes|451,510bytes|

全runは実1920×1080 producer→1440×810 FIFO共有Present、GPU1／host待ち上限2で完了。failure／cleanupFailureはnull、producer／discovery／consumerのlive／allocationは全0、consumer process終了確認済み。共有process handle1／1、remote duplicate9／adopted9／revoked0、outstanding slot0も照合した。discovery peak2,936,080bytes、consumer peak34,836,480bytesはproducer peakと別ownerの観測で、異なる寿命のpeakを同時確保量として合算しない。videoの実PNGはRGBA8で、診断8に加えて12〜720の60regular Captureを保持する。

[性能集計JSON](../artifacts/vfx-campfire/performance-summary-v2.json)／[条件と全Pass表](../artifacts/vfx-campfire/performance-summary-v2.md)／[再計算script](../artifacts/vfx-campfire/performance-analyze-v2.py)は同Product／ゲームSourceと原本hashを照合した。warm GPUはsequence31〜180の150frame、R7線形補間で、巨大timestamp整数を先に差分する。各Passのcompletion deltaは前の実行PassのBottom→現在Bottomで、frame内の合計後に集計する。個別Start〜Endや中央値を足した値ではない。

|warm GPU150frame|中央値ms|p95 ms|
|---|---:|---:|
|34 native Graph query span|4.962704|7.301968|
|宣言19Passのcompletion delta合計|2.617888|4.628029|
|残る15 native Graph stageのdelta合計|2.222624|4.095640|
|粒子8Pass|0.204368|0.247718|
|直接透明Temporal3Pass|1.077760|1.381939|
|Bloom6Pass|0.568320|1.607885|
|Heat1Pass|0.287808|0.583936|
|Tone1Pass|0.294912|0.494592|

全180frame×34 query pair＝6,120pairはResult0／period1ns／validBits64、不足行とlogger delta差異0。Geometry guard／検査copy／host、History store／output-copyを含み、Transient finite scanはPass内部。共有publication GPU copyは最後のGraph timestamp後で、同Submit／Fenceに含まれるが時間は未測定。最初のquery前のvalidation初期化、consumer Present／scanoutも測定外。原本 `gpuStageMilliseconds` は180／180行nullで、0とせずtimestampから再計算した。

Bloom receiptは全180行で論理7 Buffer／物理6／inline finite scan1。相対extent、actual handleとbytes、同handleのPass寿命非重複を照合し、論理12,960,000bytes／物理12,441,600bytes／再利用518,400bytesを確認した。これはBloom低Bufferの量で、producer owner全体の727,986,608bytesとは別。

NoProfile600のconsumer診断Captureは8／600。warm sequence31〜599の非Capture569frame／reply隣接568intervalを使用した。

|warm NoProfile host指標|中央値／p95 msまたはthroughput|
|---|---:|
|sent→reply|1.791800／2.860060ms|
|loop開始→reply|18.991100／22.547600ms|
|producer enqueue interval throughput|149.069295回／秒|
|consumer reply interval throughput|149.018996回／秒|

Profile180はclock約0〜3秒、NoProfile600は約0〜10秒でStop／残留煙／再点火／burstを含み、長さ・phaseが異なる。FPS比やspeedupへ換算しない。host reply throughput／FIFO queue観測は物理scanout FPSや長期安定60の認証ではない。旧18PassともSource／Productが異なるため、GPU中央値の差を純粋な同製品A/B効果としない。

[最終GIF](../artifacts/vfx-campfire/vfx-campfire-final.gif)はvideo-v2のsequence12〜720を12frame間隔で選んだ60枚の実GPU PNG。768×432、各200ms／12秒／loop0、8,083,608bytes、SHA256 `a318a28f1417807c6a6948309b127282208e7b3e25c39b50d1540a38a4dd8fbb`。[manifest](../artifacts/vfx-campfire/vfx-campfire-final.gif.manifest.json)へ原PNG hash、LANCZOS縮小／RGB／palette変換、再openで60frame／各200ms／loop0の検査を保存した。生成画像・補間frameは使わず、200msをhost Captureの実wall-clock間隔や60fpsの時間品質へ換算しない。

[可視確認](../artifacts/vfx-campfire/visual-observations-v2.md)は実Captureの[96](../artifacts/vfx-campfire/video-v2/consumer/aureole-96.png)の炎・薄い煙・細い火の粉・広い発光と燃料／床の照明、[336](../artifacts/vfx-campfire/video-v2/consumer/aureole-336.png)の消火後の残留煙、[432](../artifacts/vfx-campfire/video-v2/consumer/aureole-432.png)の再点火／暖色の床を記録する。炎の平面感・根元と一般多視点の制作、煙の丸いpatch／流れ、local PointLight shadowは改善対象。数値oracleや縮小GIFの成立から、physical combustion／volume smoke／参照作品相当の品質を認証しない。

## 旧18Pass Sourceのpreview履歴

|実Live観測|preview-v1|preview-v2|
|---|---:|---:|
|frame／completed GPU frame／Camera変更|180／180／179|180／180／179|
|Pass／History|18／4|18／4|
|最終History generation／frame|全て1／181|全て1／181|
|通常共有画像readback／CPU転送|0／0bytes|0／0bytes|
|producer回収 created／destroyed|456／456|464／464|
|consumer回収 created／destroyed|25／25|25／25|
|共有export handle／consumer NT handle回収|各9／9|各9／9|
|producer native peak|719,686,816bytes|719,691,968bytes|

両previewは1920×1080の実RGBA Capture、1440×810共有Present各180件、parameter更新360、GPU1、render-threadのhost待ち上限2。failure／cleanupFailure無し、allocation0で終了、consumer processの終了確認済み。ゲームSourceは[初回](../artifacts/vfx-campfire/game-source-preview-v1)と[調整版](../artifacts/vfx-campfire/game-source-preview-v2)を分けて保存した。capture-every12、GPU profile無効の短いpreviewを通常NoCapture描画のFPSやGPU pass時間へ換算しない。

## 旧18Pass Sourceの実動画・Profile／NoProfile

|同live-v5の確定観測|video-v1|profile-v1|no-profile-v1|
|---|---:|---:|---:|
|frame／completed GPU frame／Camera変更|720／720／719|180／180／179|600／600／599|
|parameter更新|1,440|360|1,200|
|Pass／History|18／4|18／4|18／4|
|最終History generation／frame|全て1／721|全て1／181|全て1／601|
|通常共有画像readback／CPU転送|0／0bytes|0／0bytes|0／0bytes|
|producer／consumer／共有NT回収|464／464・25／25・9／9|464／464・25／25・9／9|464／464・25／25・9／9|
|producer native peak|719,691,968bytes|719,691,968bytes|719,691,968bytes|
|GPU timestamp profile|無効|有効|無効|

全runでfailure／cleanupFailure無し、全allocation0、consumer process終了を確認。[動画集計](../artifacts/vfx-campfire/video-v1-summary.json)と[ゲームSource保存](../artifacts/vfx-campfire/game-source-video-v1)を維持する。producer／consumer／NTの件数は観測台帳別であり、独立資源寿命総数として合算しない。

[性能集計JSON](../artifacts/vfx-campfire/performance-summary.json)／[条件と全Pass表](../artifacts/vfx-campfire/performance-summary.md)／[再計算script](../artifacts/vfx-campfire/performance-analyze.py)は同live-v5／ゲームSourceと各原本hashを照合した。warm GPUはsequence31〜180の150frame、quantileはR7線形補間。各Passのcompletion deltaは前の実行PassのBottom timestampから現在Bottomまでの差で、frame内の合計後に集計する。中央値の和や、重複し得る各Start〜Endの和ではない。

|warm GPU150frame|中央値ms|p95 ms|
|---|---:|---:|
|33 native Graph query span|5.038000|7.088421|
|宣言18Passのcompletion delta合計|2.620192|4.686032|
|残る15 native Graph stageのdelta合計|2.329328|4.278277|
|粒子8Pass|0.221888|0.267597|
|直接透明Temporal3Pass|1.214976|3.037952|
|Bloom5Pass|0.489472|0.773222|
|Heat1Pass|0.283648|0.448838|
|Tone1Pass|0.291840|0.349952|

全180frameの33 query pair（5,940 pair）はResult0／period1ns／validBits64、不足行0。Geometry guard／検査copy／host、History store／output-copyはこのGraph測定に含む。共有publication GPU copyは最後のGraph timestampより後で、同Submit／Fenceに含まれるが時間は未測定。最初のquery前の初期化、consumer Present／scanoutも範囲外。原本の `gpuStageMilliseconds` はnullなので0とせず、timestamp整数差から上記を再計算した。

NoProfile600でもconsumer診断Captureは8／600にある。warmのsequence31〜599、非Capture569frame／568隣接intervalを使う。

|warm NoProfile host指標|中央値／p95 msまたはthroughput|
|---|---:|
|sent→reply|1.813000／2.903520ms|
|loop開始→reply|19.212600／22.544620ms|
|producer enqueue interval throughput|147.767126回／秒|
|consumer reply interval throughput|147.878107回／秒|

Profile180とNoProfile600は長さとStop／残留煙／再点火のphase範囲が異なるため、FPS比やspeedupを主張しない。host reply throughput／FIFO queue観測は物理scanout FPSや安定60の証明ではない。Bloomの物理5低Bufferは4,147,200bytes、Scene ownerのnative peak719,691,968bytesと区別する。これらは旧18Pass／MaximumPrefilterLevel2の値で、新19Pass／明示1の値へ読み替えない。

[実GIF](../artifacts/vfx-campfire/vfx-campfire.gif) はvideo-v1のsequence12〜720を12frame間隔で選んだ60枚の実GPU Capture。768×432、各200ms、12秒、8,083,627bytes、loop0。[manifest](../artifacts/vfx-campfire/vfx-campfire.gif.manifest.json)へ原PNG hash、縮小／palette変換、再open検査を保存した。最初の960×540候補は11,682,481bytesで、768×432へ縮小した。新規生成frameや補間は加えていない。200msはsimulationの12frame／60Hzに対応する表示時間で、host Captureの実wall-clock間隔を推定しない。

実Captureの[336消火後](../artifacts/vfx-campfire/video-v1/consumer/aureole-336.png)では炎が消え煙が残る。[432再点火](../artifacts/vfx-campfire/video-v1/consumer/aureole-432.png)では炎と燃料、暖色の床／壁、煙と独立した火の粉が見える。[720](../artifacts/vfx-campfire/video-v1/consumer/aureole-720.png)でも細い火の粉、煙、炎のcoreと周囲のglowを確認した。静止Captureの可視確認と数値検査を分け、一般的な燃焼／volume煙／PointLight shadowや参照作品相当の完成品質を主張しない。

## 検証・実画面の受入範囲

上記Composite／Bloom／Heat／Campfire focused oracleと19Passの限定Live／Profileは確認済み。以下は受入で照合した項目と、全extent／Target／一般品質へ拡張しない境界を記す。

- Composite：独立の有限birth列、packet stripe、global identity、packed state、local generationのshape、global depth permutationを照合する。同clockのevent保持、Emitter epochの選択受理、Effect epoch、複数Kill／rewind／gap、padding、counter上限、遅いBurst再送を確認する。
- Material／所有：3atlasと各life HDRを実pixelから独立予測し、rolled／orthographic Cameraで旧点を照合する。候補失敗後の温かいowner、Camera-only resetでShared保持、saved defaultsだけのcold texture／state復元、全native回収を確認する。
- Bloom：定数信号、中央／端impulse、subthreshold、有限HDR最大信号、97×65のpartial blockを独立doubleの9×9 Gaussianへ照合する。中間横Buffer、最終狭広Buffer、alpha exact、普通Draw転送0、所有・回収は既定L3で上記確認済み。L4や別extentは結果の範囲を分ける。
- 小さいBloom抽出：1〜2の検査、既定2のbloom-v3生成Source hash、明示1の6Pass／7Bufferと小さいSPV、97×65の独立double oracle／既定2 GPU比較、alpha exact／普通転送0はbloom-v4で確認済み。統合ownedはcampfire-v6、19Pass Live費用は上記v2原本へ分ける。
- Heat：既知opaque planeとHDR pattern、perspective／orthographicの独立inverse／ray／ellipsoid oracleを使う。zero strength exact RGBA、前景pixel、Nearest depthだけでは漏れるbilinear donor境界、alpha、finiteなwarp、failed candidate保持、通常転送／回収を確認する。
- integrated／Live：opaque fuelとPointLightの変更で粒子／View Historyを毎frame resetしないこと、透明atlas変更でViewのみresetすることを確認する。同Source／Productの実Capture／GIFで、炎のcoreとhalo、独立した火の粉、煙の密度・層、火床への照明、前景の歪み保護、Stop／再開と移動Cameraを判断する。静止画の数値検査から動画品質を推定しない。
- Profile／NoProfile：同Product、同extent／Camera／入力条件でGPU pass時間、全GPU、host reply、native peakを測る。Captureを含むrunを通常描画のFPSへ換算せず、回収台帳は独立資源寿命総数へ合算しない。

## 途中失敗と修正

最初の[Bloom原本](../artifacts/vfx-campfire/bloom-v1/report.json)はpublic Cookで `POST_PACKAGE_SIZE` を拒否し、GPUは未確認。最初の直接8×8 prefilterはSPV882,732bytes、狭広9×9の2D blurがPost package上限を超えた。上限を拡大せず、bright抽出の最大4×4＋面積重み縮小と、separable9tapのrecipeへ変更した。[bloom-v2](../artifacts/vfx-campfire/bloom-v2/report.json) はCPU／CookとGPU applyを通過した後、ColorをImage readする検査側の `PIPELINE_IMAGE_ID` で停止。公開Tensor readとfixture-only Retained Copyへ修正し、probe-v7のbloom-v3で62確認／GPU passed。両失敗原本は保存する。

[catalog-v1](../artifacts/vfx-campfire/catalog-v1.log) の `catalog-version-bounded`、更新Renderingを採用した[catalog-v2](../artifacts/vfx-campfire/catalog-v2.log) の `catalog-packed-surface-history`、[v3](../artifacts/vfx-campfire/catalog-v3.log)／[v4](../artifacts/vfx-campfire/catalog-v4.log)／[v5](../artifacts/vfx-campfire/catalog-v5.log) のAPI shorthand／fullscope整合途中の失敗を残す。v5の `catalog-water-fft-layer-discovery` 等をまとめて照合し、v6で76／76確認passed。Catalog版名の更新だけから成功を推定していない。

新しい[campfire-v1](../artifacts/vfx-campfire/campfire-v1/report.json) は39確認を記録した時点で、CPUの `history-scope-owned-declaration-roundtrip` が失敗し、GPUはunverified。成功したBloom／previewへ合算せず、当該runの統合scope／Heat／coldは未到達として残す。後続campfire-v6の成功でこの失敗原本を書き換えない。

[campfire-v2](../artifacts/vfx-campfire/campfire-v2/report.json) はprobe-v10で51確認の全Checkがtrue、GPU Apply成功後、最初の `SaveCurrent` を `DEV_PIPELINE_SIZE` で拒否した。suite statusはfailed／GPU unverifiedのまま。producer ownerの76／76と452／452は回収され、live0／allocation0。検査Cookの既定 `CompilerJson` と成功済みLiveの明示compactとの差を当初の原因候補とし、既存opt-in CompactJsonへ揃えてv3で再検査した。3 atlas defaultsを削除せず、保存上限も緩めない。

[campfire-v3](../artifacts/vfx-campfire/campfire-v3/report.json) はprobe-v11でCompactJson明示のCheckを含む52確認がtrue、Apply成功後も初期 `SaveCurrent` で同じ `DEV_PIPELINE_SIZE` を拒否した。failed／GPU unverifiedであり、reflection encoding差だけで解決したとは扱わない。当該runのcold受入は未到達。

[campfire-v4](../artifacts/vfx-campfire/campfire-v4/report.json) はprobe-v12の19Pass／小さいBloom抽出で52確認がtrue、Apply成功後の `SaveCurrent` を同じ容量上限で拒否した。v2／v3／v4はCPU／CookとApplyまでの観測で、後半のHeat GPU／owned cold検査へ未到達。suite failed／GPU unverifiedを維持する。

[campfire-diagnostic-v1](../artifacts/vfx-campfire/campfire-diagnostic-v1/report.json) は一時frozen-only Productで圧縮payload568,568bytes／raw5,124,949bytes／151filesとtop filesを記録した。最大は `color/shader05/post.comp.spv`（camp-state）890,292bytes、3 atlas FTX2は合計303,176bytes。診断の[追加Source](../artifacts/vfx-campfire/DevelopmentMaterialProgramClosure.diagnostic-v1.cs)と[復元前bytes](../artifacts/vfx-campfire/DevelopmentMaterialProgramClosure.pre-diagnostic.cs)を残し、終了後のfrozen保存closureはroot／復元前とhash一致。一般root保存Source・上限を変更した工程や成功製品に含めない。

公開Bloomの `MaximumPrefilterLevel` は既定2を変えず明示1を選び、最初のshader展開を2×2へ減らして面積重み縮小を1段増やした。Campfire Sourceは19Pass／19Bufferへ更新し、素材とilluminationを保つ。BloomのSPV削減／focused GPUはbloom-v4で確認したが、当時のcampfire-v4はowned保存を拒否した。shared state compact化後の初期／Draw後DPVとcold2 owner復元はcampfire-v6、19Passのvideo-v2／Profile-v2／NoProfile-v2は同live-v7で確認した。旧成功原本とGIF／18Pass性能、保存拒否の失敗原本を維持する。

[campfire-v5](../artifacts/vfx-campfire/campfire-v5/report.json) はprobe-v13のcompact stateで保存上限を通過し、前段Campfire／light／scope／2 cold owner／普通転送0／回収がpassed。初期520,410bytes・Draw後520,409bytesの3 atlas owned DPVを生成した。一方、92件目の別Heat ortho fixture `heat-ortho-independent-warp-0.125` が失敗し、suite全体はfailed／GPU unverified。Heat zero strength exact、既知plane／HDR sourceは通過したが、warpの最終受入は未完了。6 owner receiptは76／76・468／468・468／468・526／526・76／76・121／121、全live0／allocation0。前段の成功を末尾失敗の消去や全suite成功へ扱わない。

原因は独立ortho oracleが `camera.ViewDirection`（eye-target）を前方向として使った検査側の誤り。Production ray helperを呼ばず、独立inverse projectionのnear点→depth .5点の方向へ訂正した。production Heatと許容.003は変更しない。probe-v15のheat-v2で41／41、続くcampfire-v6で116／116・GPU passedとなった。失敗原本を成功へ書き換えず、Core／Rendering／Vulkan byte一致を確認した検査Productの差として扱う。

再検査の理由は、初期sentinelに対する新テスト側の誤想定、全Campfireのcold2 owner検査追加、Catalog metadataの既存APIをまとめたslash表記と検査の不一致、初期／Draw後DPV検査のreflection encoding条件合わせ、実bytes診断に基づくsmall prefilter／lossless state compact化、独立ortho oracle方向の訂正。metadataは正確なOwner／memberと実APIの `nameof` で照合し、必要なGeometry／Pair fullscopeを復元した。新API／limits／Plan28を下げて通過扱いにはしない。Source修復を採用したprobe-v13と、検査側のみ直したprobe-v15のEngine byte一致を記録し、旧Liveや未確認Targetへ結果を広げない。

検査側の公開Pass IDの `user-` 接頭辞も訂正した。共有controllerの過去identified Burst再送で共有clockが巻き戻る候補は、共有Seek前にchildの冪等／conflict照合を行うSourceへ修正した。これらの修正済みSourceと、実行された製品の一致は最終記録で確認する。失敗原本を最終成功へ書き換えない。

## 残務

19Pass／compact stateの限定基本受入は、Composite-v2、Bloom-v4、Heat-v2／Campfire-v6、旧単体炎のlegacy-fire-v1、Catalog-v8、同live-v7のvideo-v2／最終GIF／Profile-v2／NoProfile-v2として確定した。旧18Passの動画・性能・失敗原本も各条件の履歴として維持し、atlas無し初期Live DPVを完全owned保存完成としない。炎の根元／平面感と一般多視点の制作、煙の丸いpatch／流れ、local PointLight shadowは可視品質の残務。共有publication copy／PresentのGPU費用、長期安定60、大量粒子、indirect／GPU2、一般ribbon、任意Shader family、volume smoke、SDK／NativeAOT／他Targetは未確認または未完成。次の魔法弾・trailは別工程として、公開API・独立oracle・実画面・保存／寿命／性能を接続する。
