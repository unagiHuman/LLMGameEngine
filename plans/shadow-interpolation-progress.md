# 影のPCF比較結果補間

2026-10-09、10.67。ユーザーの「影のPCFフィルターの補間」への対応。[公開C#・Filterと保存契約](../spec/shadow-interpolation-v1.md)。10.65で投影範囲を改善した後も、旧PCFは整数texelへ固定され、fractional UVによる細かい段差が残っていた。今回はゲーム作者が補間を明示できる一般のsampling契約を追加した。

## 制作と互換

公開`RenderShadowFilter.Interpolated`／`WithFilter(...)`で、`uv*size-.5`のtexel中心座標から**深度比較結果**をbilinear補間する。深度を補間してから比較しない。radius0は最大4texel、radius1は3×3のbilinear PCFを重複のない4×4・最大16texelへ集約する。範囲外receiver／tapはlit、非finite・不正depthは従来のguardへ報告する。Cascadeの選択とboundary blendは各mapのvisibilityの後に行う。

APIの既定値`Nearest`は旧JSON schema1／2、hash domain、旧IRと生成Shader Source hashを保持する。補間宣言だけJSON3／4の厳密な`filter:"Interpolated"`、新resource kind／IR22／明示Capabilityを使う。Single／Cascade、Material／G-buffer Lighting／Color／数値Computeの同じowner検査へ接続し、Filterの異なるBindingを拒否する。80／384byte metadataとdescriptor配置、旧保存／容量上限は維持する。

Filter変更は候補Cook・検査・交換を要し、no-Cookの値更新には使わない。`HasSameLayout`で変更を拒否し、`WithProjection`／`WithCascades`／`Refit`はFilterを保持する。Tidal Coveは`run.ps1 -ShadowFilter Nearest|Interpolated`で比較でき、Sampleの既定値はInterpolated。一般APIの既定値とは区別する。追加Map／Pass／History／Samplerはない。Catalog v64／21契約・raw32,737bytes、出力32,739bytesで従来の32,768bytes内。

## 実画面と回収

- 同Runup Camera／固定Time6の公開Shadow可視率を同じTarget Post後に表示し、[実GPUの3倍crop比較](../artifacts/shadow-interpolation/shadow-comparison.png)で細かい段差が滑らかになることを確認した。[比較条件](../artifacts/shadow-interpolation/comparison.json)。Nearestは`live-v1`、補間は後述のclamp修正済み`live-v2`。旧Nearest生成Sourceは変更していない。
- 最終`interpolated-video-v1`は`live-v2`／`source-v2`、Beach、animation step1/60、180frame。Camera179変更、1920×1080 producer→1440×810縮小共有Present、4History世代1・各181frame、180Present完了／pending0。通常画像readback／CPU転送0、failure／cleanup failureなし。[実画面](../artifacts/shadow-interpolation/interpolated-video-v1/consumer/aureole-180.png)／[3秒GIF](../artifacts/shadow-interpolation/interpolated-video-v1/preview.gif)は30frameごとの6枚の明示Captureで、連続60FPS録画ではない。
- producer709／709・consumer23／23・NT9／9、live／allocation0・retired ALC0、正常回収。producer native peak857,786,768bytesは10.66のCoastalと同じ。補間はShadowの読取り回数を変え、map容量やPass数を増やさない。[実行原本](../artifacts/shadow-interpolation/interpolated-video-v1/live.json)。

## 短い費用比較

同じ`live-v2`／`source-v2`、Beach、AirMode Coastal、animation step1/60、Profile有効、各180frame。Captureと初回32frameを除いた各147sample。queryの無い共有copy、consumer、物理scanoutは全GPU区間へ含まない。

|測定|Nearest|Interpolated|
|---|---:|---:|
|全GPU区間中央値|16.8835ms|18.9677ms|
|全GPU区間p95|17.4865ms|21.0532ms|
|Air Pass GPU中央値|2.0408ms|3.4365ms|
|Air Pass GPU p95|4.2016ms|5.9745ms|
|host Draw中央値|19.4894ms|21.6200ms|
|host reply span throughput|45.1754FPS|41.5912FPS|

全GPU中央値は約2.0843ms増えた。mist積分の各stepが同Shadowを読むAir Passの中央値差は約1.3957msで、補間品質の費用が目立つ。各1runの短い比較で既存Passの変動も含むため、全差を補間helper単独の費用としない。両modeとも146／146のreply間隔が16.67msを超え、安定60は未達。[Nearest原本](../artifacts/shadow-interpolation/profile-nearest-v1-stats.json)／[補間原本](../artifacts/shadow-interpolation/profile-interpolated-v1-stats.json)。

## focused確認と途中失敗

最終focused [`gpu-v4`](../artifacts/shadow-interpolation/gpu-v4/report.json)は**71確認（CPU12＋GPU／lifecycle59）passed、failed0**。独立oracleは各PCF tapを4比較してbilinear合成し、製品の16texel集約式をそのまま検証器へ写さない。Color／Computeの最大差1.9073486e-6、Fragment Materialは3.8146973e-6で、許容差8e-5を維持した。旧JSON／IR／生成Source hash、Single／Cascade・radius0／1、境界・bias、Material／Color／Compute、owned復元、Filter変更拒否を確認した。

9回収観測は合計1,252／1,252、live／allocation0。discovery76件を含む観測数で、独立した資源寿命総数と混同しない。Probe v5の最終CoreCLR fixture Buildは61.42秒、警告0／error0、`BuildProjectReferences=false`で参照を再Buildせず、RuntimeのEngine DLL hashは`live-v2`と一致。`EnableAotAnalyzer=false`／`EnableTrimAnalyzer=false`はこのCoreCLR fixture Buildだけに適用したもので、NativeAOT／trimの認証とはしない。

途中原本は保持する。Sample `source-v1`は未修飾`Environment`の参照でCompileに失敗し、`System.Environment`へ修正した。`gpu-v1`はfixtureのRefit Camera投影で`RENDER_SHADOW_CASCADE_FIT_PROJECTION`、`gpu-v2`はfixtureのNative式が`SHADER_NATIVE_EXPRESSION`、`gpu-v3`はFragmentの独立期待値との差.0002613で失敗。fixtureを正しいperspective Cameraへ修正し、同じoracle座標を型付き公開ノードで組み立て直し、Fragment receiverの投影頂点をviewportへ正確に合わせてsubpixel rasterizationによるWorldPositionのずれを避けた。許容差.00008を広げて成功扱いにはしていない。最終再確認は上記`gpu-v4`に分ける。

初回実Scene `interpolated-visibility-v1`は`PIPELINE_NONFINITE_RESULT: resource=extracted`で失敗した。float32の正重み加算が全litでも1.0000001192へ丸まる例と、厳密なcausticsのvisibility検査→不正Emission→G-buffer guardへの経路を[再現証拠](../artifacts/shadow-interpolation/roundoff-evidence.json)へ保存した。新helper末尾だけを`[0,1]`へclampし、causticsの入力検査は緩めない。修正後の`interpolated-visibility-v2`と通常Sceneは実GPUで成功した。失敗pixelの直接readbackはなく、この丸めだけを唯一の原因と断定しない。

## 残る範囲

補間による段差低減と、一般の公開C#からのmode選択を実Sceneへ接続した工程。Slope bias／contact shadow、Camera距離に応じた一般Cascade、動く影のTemporal品質、Native／SDK／他Targetは未認証。1080p producerと縮小共有Presentを区別し、一般動画品質・長期安定60・UE Shadow全体の完成とはしない。次の費用削減では、特に8stepの沿岸Airで繰り返すShadow読取りと低解像度輸送を検討する。

最終[source-v2.json](../artifacts/shadow-interpolation/source-v2.json)の描画Source498fileは現checkoutとのhash差分0。Sample `source-v2`の15fileも現在Sourceと一致した。現在の描画overlayの証拠で、pure mainや全依存snapshot・正式保存点とは区別する。最終Product・Source範囲と各原本の入口を[completion.json](../artifacts/shadow-interpolation/completion.json)へ保存し、status passedを確認した。
