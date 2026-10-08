# 海面の色境界とQ2の遡上・水膜・引き波（10.61）

2026-10-08のユーザー依頼「海面の色境界の修正→Q2の遡上・水膜・引き波」に対応。標準C#の公開Shader／Pass／Resource／Historyで構成する。[公開契約](../spec/coastal-runup-v1.md)、[参照品質ロードマップ](ocean-reference-quality-roadmap.md)を参照。

## 色境界の切り分けと修正

10.60のSourceを[変更前snapshot](../artifacts/coastal-runup/before-source)へ保存。Offshore、Time=5、1920×1080、16 Presentで、水Color Passの診断を切り替えた。`AirSideMask`では大きな色境界に対応する表裏判定落ちはなく、`FallbackValidity`の背景欠落領域とcyan領域が一致した。`OpticalPath`では欠落時の最大光路への切替を確認した。

光路のみを地形へ置き換えた`optical-fix-only-v2`でも色境界は残った。同Viewの背景ColorがSky／Cloudを含み、海底Depthが無効な画素でも空のRGBを水越しに透過させていた。明示した地面の輝度をbaselineに使う`FallbackRadiance`と、flat-up Snell vertical proxyの地形光路を併用した`optical-fix-only-v4`で、大きなcyan段差と島状境界が改善した。元の波・Camera・時刻を保つ光学だけの比較である。

- [旧画面](../artifacts/ocean-quality-q1/offshore-fixed-v1/consumer/aureole-16.png)
- [表裏mask](../artifacts/coastal-runup/diagnostic-facing-v1/consumer/aureole-16.png)、[光路](../artifacts/coastal-runup/diagnostic-optical-v1/consumer/aureole-16.png)、[背景validity](../artifacts/coastal-runup/diagnostic-validity-v1/consumer/aureole-16.png)
- [光路だけの結果](../artifacts/coastal-runup/optical-fix-only-v2/consumer/aureole-16.png)、[光路＋明示輝度の結果](../artifacts/coastal-runup/optical-fix-only-v4/consumer/aureole-16.png)

最終Sceneは同じ砂Texture・Sun・baked diffuse Skyとsigned terrainのgradientからlocal Lambertの輝度を作る。取得できたscreen donorは従来のconfidence・深度／ray検査で受理する。fallbackの光路・照明は近似であり、画面外の影／遮蔽物、屈折rayと地形の交差を復元しない。光学比較のconstant ground radianceと、最終SceneのTexture付きrecipeを混同しない。

## Q2の初回接続

- `WorldTerrainHeight`の絶対signed高さ・三角補間・勾配を公開。97×97の描画地面と水面を同じXZ domain／diagonalに揃え、旧33×33 bilinear Bathymetryと解析接触地形の不一致を取り除いた。WTH1は32＋9409×4＝37,668bytes。
- `CoastalRunupAuthoring`で共通水位・勾配・厚さ・接触・world XZ flowを作る。Native4、追加Pass／Resource／History0。沖のheightは浅瀬で0へ潰さず、Yの沿岸増幅／上限と水平taperを分離する。
- GeometryとCoastは同時刻のFFT／eventを読み、同じ地形・水位・接触を使う。Coastの6回のworld inverseには残差0.05 FFT texelとpositive Jacobianの拒否guardを維持。GeometryはNative29、Coast31で上限32以内。
- 泡は現在texelの明示flowで移流する。湿りは同ground texelに残して乾燥する。旧RGBA `(foam,clock,wetness,valid)`、同clock保持／rewind・gapの再開始、旧Build／BuildCoastのCLR署名を維持した。
- 乾燥側の水頂点を地面より25mm下へ隠し、15mm以上の厚さを見える水膜にする。より薄い接触は湿り材質へ渡す。水位capは上.65m／下.28m、flow上限2.8m/s。rateは`-worldGradient dot (1.3,1.8)`という明示したpropagation proxyで、FFTの厳密な時間微分ではない。
- ゲームから同Native契約を安全に再利用できる`ShaderGraphBuilder.EnsureNative`を公開。異契約・owner・semantic・frozen拒否を維持。Catalog v59へ探索を接続した。

## 確認結果

Windows CoreCLRで光学27／signed terrain41／runup・flow・Native再利用23＝**CPU91確認passed**。修正前fixtureのABI誤指定・任意Color入力を直し、失敗原本を保持した。代表GPU `numeric-v3`は**15確認passed**、両三角・deep・dry land・薄膜を8位置×遡上／引き波でCPU参照と照合した。最大差5.9604645e-8。値編集はCook／native allocationなし、通常転送0、初期76／76・候補113／113の正常回収。

`runup-video-v1`は1920×1080 producer／1440×810縮小共有Presentの**1200frame・20秒**、Camera1199変更、4History全世代1／frame1201、通常表示の画像readback／CPU画像転送0を確認した。録画の100回Captureは明示診断であり、FPS測定に使わない。producer705／705・consumer23／23・NT9／9・共有残存0・ALC0で終了した。

[実GPU録画GIF](../artifacts/coastal-runup/tidal-cove-runup.gif) / [録画条件・hash](../artifacts/coastal-runup/recording.json) / [GPU数値原本](../artifacts/coastal-runup/numeric-v3/report.json) / [Source inspection](../artifacts/coastal-runup/source-inspection-v2.json)。録画は`product-v2`と[録画Source](../artifacts/coastal-runup/video-source)、最終製品はCatalog更新を含む`product-v3`。後のSource metadata訂正は描画式を変えない。[最終照合](../artifacts/coastal-runup/completion.json)／[Source fingerprints](../artifacts/coastal-runup/source-final.json)／[Product fingerprints](../artifacts/coastal-runup/product-fingerprints.json)を保存した。

## 描画費用と60FPS

同じ`product-v3`で変更前10.60のSourceと最終Q2 Sourceを順番に実行。両方Beach Camera・animationStep=1/60・180 Presentで、先頭32frameと明示Captureを除く147sampleを比較した。GPU Queryありの全描画spanの中央値は**11.024160→11.114560ms（＋0.090400ms）**、p95は13.2518048→13.2487744ms。追加処理の中央値費用は小さいが、単発runのp95差を改善とはしない。host Draw中央値は14.2642→14.3763ms、p95は16.10898→18.57202msだった。[変更前統計](../artifacts/coastal-runup/before-profile-stats.json)／[変更後統計](../artifacts/coastal-runup/after-profile-stats.json)。

最終SourceのQueryなし600frameでは`gpuProfilingEnabled=false`、Camera599変更、通常画像転送0。warmup／Captureを除くhost replyの実効値は**59.0684FPS**、間隔中央値16.09695ms／p95 23.55545ms／最大60.7129ms、16.6667ms超は234／566区間。Draw中央値14.1478ms／p95 18.2449ms。全History世代1・正常回収を確認した。**安定60FPSは未達**であり、scanout・長期運転の測定でもない。[通常実行統計](../artifacts/coastal-runup/after-normal-stats.json)。

最終ProfileのPass中央値は反射2.399232ms、雲輸送1.743488ms、Temporal .708608ms、水Color .661504ms、水Signal .526336ms、Coast field .017408ms、Geometry .009216ms。Passごとの中央値は総時間へ足し合わせない。次の性能調整では反射・雲・Temporalとhost待ちのばらつきを優先し、Q2の格子品質改善と同一条件で比較する。

## 次と完成範囲

Q2のbounded authored recipeは接続済み。参照映像の岸の品質を完成とはしない。次は水際の格子の角・薄膜境界のalias／Temporal、流速と波の到着phaseの品質評価、泡の伸長・分裂・細部のQ3へ進む。厳密なSWE／質量保存、水位・速度の反復state、実breaking、透明sprayは未実装。

光学ではsameUV Depthが欠けるとSignalの屈折検索を開始しない制約と、accepted donor／fallbackの差が残る。Q4で実shading normal・屈折方向を使う明示seed光路、実Scene SSR／Probe・causticsを検討する。今回の地形fallbackをray intersectionやScene反射の完成へ拡張しない。

24Pass／4History、旧512KiB保存・256MiB numerical budgetを維持する。高品質Scene全体の大容量owned bundle／GravityGate Console、安定60FPS／長期運転、Native全GPU／SDK／他Target、参考映像品質は別工程。今回のcheckout描画overlayは純mainや正式保存点ではない。成功済みの過去GPU suiteは繰り返していない。
