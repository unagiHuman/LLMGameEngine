# GPU煙のappearance・透明Temporal進捗

2026-10-09。repository rootでユーザーの「残務よろしく」を受け、V3初回のframe切替・消失・交差fadeと透明Motion／Temporalの残務を進めた。[公開契約](../spec/vfx-temporal-appearance-v1.md)。Windows CoreCLRのTemporal最終suiteは36確認passed／failed0。追加appearance25、packed state31、旧V3回帰38確認は、それぞれ実行したProductを分けて記録する。移動Cameraの1080p共有720frameとtrue NoProfile600frameも終了原本で確認した。

開始時点のroot描画は10.72、Catalogは途中でv71。並行する描画10.74・物理・Build／SDKの結果をこの工程へ合算しない。旧[V3の38確認・1080p720frame](vfx-billboard-smoke-progress.md)は前製品の履歴として維持する。この資料の代表経路確認を、全VFX・一般動画品質・他Targetの完成とはしない。

## 追加範囲

- opt-inの2frame補間、half-texel tile範囲、連続coverage fade、同rayのmetre単位soft intersection。
- 一般Forward GPU1の同owner Material fieldと明示feature。
- opt-inのinterleaved birth／velocity保存による2 NumericHistory、旧defaultのSource／JSON保持。
- stable original slotのprevious shape／birth identity、前回成功Cameraのrollを含む点の対応。
- 専用透明Motion／Guide／coverage、View scopeの2 History、Camera cutと粒子stateのreset分離。

## 検証台帳

原本は[artifacts/vfx-v3-quality](../artifacts/vfx-v3-quality/)へ保存した。[集計JSON](../artifacts/vfx-v3-quality/evidence-summary.json)は[更新用script](../artifacts/vfx-v3-quality/summarize_evidence.py)から再生成できる。未記録の測定はnullとして扱い、途中失敗・成功・Source・Product・回収receiptを分ける。各suiteにはCPU／Cook／実GPUの正負例が含まれ、確認数を独立したGPU試験数や他suiteとの総数へ合算しない。

|run／原本|結果|実行Product|History宣言|native回収receipt|
|---|---|---|---|---|
|[packed-v2](../artifacts/vfx-v3-quality/packed-v2/report.json)|31 passed／0 failed|probe-fourth|2 NumericHistory|3件、全回収|
|[appearance-v2](../artifacts/vfx-v3-quality/appearance-v2/report.json)|25 passed／0 failed|probe-fifth|3 NumericHistory|6件、全回収|
|[legacy-v1](../artifacts/vfx-v3-quality/legacy-v1/report.json)|38 passed／0 failed|probe-fifth|3 NumericHistory|12件、全回収|
|[temporal-v3](../artifacts/vfx-v3-quality/temporal-v3/report.json)|36 passed／0 failed|probe-eighth|2 NumericHistory＋2 View History|9件、全回収|

公開API／Catalogの[api-v1](../artifacts/vfx-v3-quality/api-v1.json)はprobe-sixthで77確認passed／failed0。Catalog v73／最大Plan27、全Target overviewの32,326bytesを既存32,768bytes内で確認した。これはCPUによる探索・宣言の確認で、Device認証とは分ける。

全観測receiptでcreated＝destroyed、live＝0、allocationBytes＝0、submittedSerial＝completedSerial、poisoned＝falseを確認した。receiptは同じ資源の観測を含み得るため、件数やcreatedを独立資源総数へ合算しない。通常のpixel／particle readbackなしはappearance・legacy・temporalの明示検査がpassed。packed単独には通常転送量の直接観測がなく、0と補完しない。診断用の明示Captureは通常転送と分ける。

### 数値と契約の代表確認

- packed stateは独立した有限event列挙とballistic oracleでbirth／velocity／generation、rowをまたぐinterleaved bit保持、ring recycling、複数Kill、rewind、gap、同clockの新epoch、fresh owned coldを確認。代表最大誤差は`2.384185791015625e-7`。圧縮はHistory件数を減らす構成で、state texel数の削減とはしない。旧falseのEffect JSON1と、明示trueのstrict JSON2を分ける。
- appearanceは独立atlas oracleで7／8frameのRGBA補間、半texel tile端、原slot参照、1回のpremultiplyを確認（2916pixel、誤差最大`3.2633543014526367e-6`）。birth／death coverage誤差最大`4.202127456665039e-6`、Perspective near/far変更とOrthographicのworld ray／planeによる`.08m`交差fade誤差最大`1.1771917343139648e-6`。128slotのquad／Bounds／sort／90度roll、同clockのparticle保持、一般static mesh Material field、同owner／Profile不足拒否、owned cold、失敗候補旧版保持を確認した。
- Temporalは独立current Depth unprojectionと旧Camera basisから原slotのprevious pointを確認。通常72pixelのUV誤差最大`1.1158014785905834e-5`、rankを意図的に入れ替えた187pixelでは`1.5084215192473494e-5`、Depth誤差は両方`1.1920928955078125e-7`。
- 透明層だけのdonor判定／reactive weight／3×3 clampをCPUで計算し、81pixelでlayer resolveと`currentFull + resolvedLayer - currentLayer`のRGB誤差0を確認。異なる旧atlas donorを持つ重なり72pixelはcurrent layerへ戻り、移動するzero-RGB煙の72pixelでは現在の背景減衰を保った。背景込みColorを煙Motionで再投影する問題を、この限定fixtureで解消した。
- Camera cutとPerspective→Orthographic変更は粒子packet／stateのbit・世代・成功frameを保持し、View scopeの2 cacheだけをresetする。最初の対応無効と次の同clock対応有効、slot replacement／Kill／rewind／gap／epochの無効化、SimEpoch変更とcutが同時の全History coldを確認した。
- 実際の5番目History候補の失敗は、受理済みrevision・Source／Product bytes・GPU Historyを保持した。owned coldは入力宣言から再構築し、旧CameraやGPU pixel checkpointを復元しない。加工済みColorをraw透明layerへ合成する入力は具体的に拒否する。7 color attachment・明示feature不足も拒否する。

### Source／Productの対応

最終Probeの[Buildログ](../artifacts/vfx-v3-quality/build-probe-eighth.log)は警告0／error0、58.97秒。[Live-second Build](../artifacts/vfx-v3-quality/build-live-second.log)は警告0／error0、25.80秒。最終Probeの[553file manifest](../artifacts/vfx-v3-quality/source-at-build-eighth.json)と[Live-second manifest](../artifacts/vfx-v3-quality/source-at-build-live-second.json)は同一で、manifest SHA256は`e08cdb1691cc2d2752dc443b5af4724a953ced8bf02a07b63998eb8133ab0e68`。各Build後の[Probe差分](../artifacts/vfx-v3-quality/after-eighth-build-delta.json)／[Live差分](../artifacts/vfx-v3-quality/after-build-live-second-delta.json)は0file。文書更新はこのSource manifestの対象外である。

最終Live2run後の[Source差分](../artifacts/vfx-v3-quality/after-live-runs-delta.json)も0file。branchは`codex/learning-walk-experiment`、HEADは`cdba8f3b09aec8a28ee9fc997b071376f875726c`を保持した。rootの既存未コミット成果と並行作業を保ち、Gitのbranch／HEAD／indexは変更していない。

追加Profile後の[差分](../artifacts/vfx-v3-quality/after-profile-run-delta.json)も0file。[最終対象Sourceと初期baseline](../artifacts/vfx-v3-quality/task-source-manifest.json)、[製品manifest](../artifacts/vfx-v3-quality/product-manifest.json)、[閲覧用差分](../artifacts/vfx-v3-quality/task-delta.patch)を保存する。共有Catalog／AGENTS等は他セッションの更新を含み得るため、この差分を一括適用・一括commitのリストには使わない。

|保存Product|Probe DLL SHA256先頭16桁|Vulkan DLL SHA256先頭16桁|対応するSource manifest|
|---|---|---|---|
|[probe-fourth](../artifacts/vfx-v3-quality/products/probe-fourth/)|`2010619de100b46a`|`41c70e846c5dcc40`|[source-at-build](../artifacts/vfx-v3-quality/source-at-build.json)、Build後差分0|
|[probe-fifth](../artifacts/vfx-v3-quality/products/probe-fifth/)|`2cdfa4d7fd34329a`|`db052fb9867444ac`|[source-at-build-fifth](../artifacts/vfx-v3-quality/source-at-build-fifth.json)、Build後差分0|
|[probe-eighth](../artifacts/vfx-v3-quality/products/probe-eighth/)|`1098b769fa51daf5`|`3d54f60624e42333`|source-at-build-eighth|
|[live-second](../artifacts/vfx-v3-quality/products/live-second/)|対象外|`3d54f60624e42333`|source-at-build-live-second|

完全hashは集計JSONに保存する。Probeのreport.buildHashは管理Probe DLLのhashであり、Backend全体のhashではない。probe-seventhとeighthはProbe DLLが同じでもVulkan DLLが異なるため、buildHashだけで製品を一意に同定しない。最終ProbeとLive-secondのCore／Rendering／Vulkan DLLはすべて同一byte。旧31／25／38確認を最終eighthで再実行したとは記録せず、上表のProductの結果として保つ。旧defaultのraw string改行は編集前のLFへ復元し、既存5 literalのbyte一致を静的に確認した。

### 実Liveとtrue NoProfile

|run／原本|終了|frame／GPU完了|Camera変更|共有Present|History最終世代／成功frame|
|---|---|---|---|---|---|
|[live-smoke-v2](../artifacts/vfx-v3-quality/live-smoke-v2/live.json)|closed、failure／cleanupFailureなし|720／720|719|1440×810、720回|4件すべて世代1／721|
|[noprofile-v1](../artifacts/vfx-v3-quality/noprofile-v1/live.json)|closed、failure／cleanupFailureなし|600／600|599|1440×810、600回|4件すべて世代1／601|
|[profile-v1](../artifacts/vfx-v3-quality/profile-v1/live.json)|closed、failure／cleanupFailureなし|180／180|179|1440×810、180回|4件すべて世代1／181|

producerは1920×1080、公開宣言13Pass／4History、owned Pipelineは363,256bytes。両runの受理Source SHA256は`5fbec0e4af0a54357d0ec29aad047ab35a60ce18f978838c1fee851dddce783c`で一致し、初回と最終の4 History世代はすべて1。通常imageReadbackBytes／cpuImageTransferBytesは両runとも0。720frame runは12frameごとの明示Capture、NoProfile600はcaptureEveryFrames＝0。両runともgpuProfilingEnabled＝falseなので、GPU stage時間を測定済みとはしない。

両runともproducer333／333・live0・allocation0、consumer25／25・live0・allocation0、NT9／9・export9／9・process handle1／1で回収し、consumer終了を確認した。producer serialは727／727と607／607、consumerは720／720と600／600。producer native peakは各682,058,368bytes、consumerは各34,836,480bytes。異なるprocessのpeakを同時peakへ合算しない。

[短期host集計](../artifacts/vfx-v3-quality/live-metrics.json)はsequence＞30の非Capture frameを対象とする。true NoProfile600の569件でreply中央値11.9503ms／p95 14.277ms／最大23.6781ms、16.67ms超13件、host Draw中央値4.1943ms／p95 6.605ms。enqueue間隔から求めたhost throughputは164.1295frame/sで、物理scanoutや表示FPSの証明ではない。720frame runの非Capture632件ではreply p95 56.6201msで、12frameごとのCaptureによる待ちを含む実行条件のため性能A/Bとして比較しない。

追加した4 Temporal Passの費用を調べるため、同じlive-second製品・Source・1080pでgpuProfilingEnabled＝trueの180frameを逐次計測した。[GPU集計とPass別原本](../artifacts/vfx-v3-quality/gpu-metrics.json)はsequence＞30の150recordを対象にし、4 Pass合計中央値1.327104ms／p95 1.624064ms、透明View Historyの2 store合計中央値.529424ms、透明Raster中央値.0256msを観測した。producerの全timestamped Pass合計とfirst-to-last spanは中央値3.228672ms／p95 4.188msで一致した。consumer／PresentはこのGPU時間へ含めず、旧製品とのA/B高速化や長期性能を示すものではない。

profile-v1もproducer333／333・serial187／187、consumer25／25・180／180、NT9／9・export9／9、通常画像転送0・consumer終了を確認した。native peak682,058,368bytesは他の最終2runと同量。全解像度の透明層とHistory保持の費用を、64slotの煙update自体の費用と区別する。GPU時間と容量の削減は後続の課題である。

[実画像GIF](../artifacts/vfx-v3-quality/vfx-smoke-temporal.gif)は61画像、960×540、各200msの再生設定、933,490bytes。720frame runのconsumer Captureから作成した見た目確認用の記録であり、限定Temporal oracleの通過と一般的な見た目改善の受入を分ける。参考映像品質や人間の動画受入を、このGIFだけで完了とはしない。

Live原本自体には実行DLL hashがなく、自己申告hashによるProductの一意照合は未確認。[親の実行記録](../artifacts/vfx-v3-quality/execution-record.json)は保存製品live-secondで、実行引数・環境値・終了コードと受理Source hash・保存製品hash・上記Build snapshotを別に残す。長期性能・安定60・人間による一般動画品質受入はpendingとする。短い実共有表示と正常回収をその受入の代わりにしない。

### 途中失敗の原本

|run|記録された結果|原因／訂正範囲|
|---|---|---|
|Build probe-first／second|error1／3|初期Source compile errors。[first](../artifacts/vfx-v3-quality/build-probe-first.log)／[second](../artifacts/vfx-v3-quality/build-probe-second.log)原本を保持し、後続成功へ合算しない|
|[packed-v1](../artifacts/vfx-v3-quality/packed-v1/report.json)／[appearance-v1](../artifacts/vfx-v3-quality/appearance-v1/report.json)|5／18確認後にPOST_PACKAGE_SIZE|Cook memo／persistent cacheのportable referenceを外部pathとして読むfixtureを、owned ExportFiles＋resolverへ訂正。一般Cook契約は変更しない|
|[focused-v2](../artifacts/vfx-v3-quality/focused-v2/report.json)|26確認後にSHADER_SYMBOL_DUPLICATE|Temporal fixtureのentry／native名衝突|
|[focused-v3](../artifacts/vfx-v3-quality/focused-v3/report.json)|28 passed／1 failed|透明Fragment helperをVertexへ挿入した生成SourceのMATERIAL_COMPILER失敗|
|[temporal-v1](../artifacts/vfx-v3-quality/temporal-v1/report.json)|4 passed／1 failed|COLOR_HISTORY_GRAPH_BUDGET。煙構成で既存Extended Profileを明示し、Standard上限は維持|
|[temporal-v2](../artifacts/vfx-v3-quality/temporal-v2/report.json)|8確認後に例外|Forward pass初期化のNullReference。補正したeighth製品でtemporal-v3を確認|
|[live-smoke-v1](../artifacts/vfx-v3-quality/live-smoke-v1/live.json)|0描画frame、初回候補失敗|MATERIAL_PREVIOUS_VIEW_REFLECTION。discovery76／76の回収のみ確認し、producer／consumer描画の回収や通常転送0とはしない|

失敗途中の空teardownsは「観測receiptなし」であり、「全資源が0／全回収」とは扱わない。temporal-v2には1件の回収receiptがあり全回収を確認したが、suite全体の成功とは分ける。失敗原本を置換せず、後続runを別directoryに保存した。

## 残る範囲

複数Emitter全体のsort、一般multi-layer Temporal reconstruction、Forward GPU2、indirect／大量粒子、NativeAOT／SDK／他Target、GPU checkpoint、一般動画品質と安定60は今回の限定scopeと区別する。LLM制作の成功率・修正回数・操作数・完成時間は未測定で、数値oracleのpassedを制作評価の改善とはしない。GPU結果は権威あるSimulationへ戻さない。既存24Pass／4History・32byte頂点・Shader／保存上限を緩めない。
