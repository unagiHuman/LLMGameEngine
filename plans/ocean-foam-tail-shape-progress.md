# 輸送泡の白面・細い孔縁と泡筋の崩れ

2026-10-11。[前工程](ocean-foam-edge-time-progress.md)に残る白い面と角張った孔縁を、ゲーム側の公開C# Shader／Geometry／Materialから調整した。[仕様](../spec/ocean-foam-tail-shape-v1.md)／[凍結・実行の証拠](../artifacts/ocean-foam-tail-shape/completion.json)。

## 変更と実画面

保存されたcoverage、mean age、出生座標、泡源・輸送・減衰は保持した。旧appearanceの`Smooth(.018,.16,c)`は、age fade前のraw coverage≥.4をほぼ一律の白さへ変えていた。平らな内部と未解像領域は実際の密度cを使い、年齢に応じて内部の残片を減らす。細い孔縁だけは`1-(1-c)^6`による厚い光路を明示し、内部を白く埋め戻さない。孔とbridgeは同じ輸送material座標の静的atlas、年齢応答を.25〜3.3秒へ合わせ、絶対clockによるnoise再配置を加えない。

Geometryの既存四tapへC1補間とその正確な勾配を接続した。B mip4／R mip6、四tapの範囲、RawMaterialGradient、coverage／age／bridgeの積微分を維持する。coarse開口の遷移幅を.05297→.12593へ広げ、既存格子が隆起した縁を拾いやすくした。body1.25cm／rim5.5cm・最大9.5cmのBoundsは維持するが、遷移帯の実高さとrim位置は変わる。affine fieldの厳密再現、cohort map全体のC1、fine孔とcoarse Geometryの完全一致は保証しない。

低密度の細部を弱めるだけでは隆起した縁も灰膜へ戻るため、private Float4 field v3の未使用Yへ同Geometryの光学Crownを公開した。Xのfresh支持、ZのWash.Leading、Wのcoarse body/rim支持は維持する。Signalは既存の同frame・同三角形readからYを取り、`Max(fine*W,Crown)`を使う。両者は同じcohortであり、`Crown≤W`と最終値≤Wを保持する。contactの元depthとFilm再構成は変えず、追加read／resource／stored cohortはない。

閉じた泡筋は12side断面に対する5θの高い周波数を2θへ変え、3θ/.10→.06、5θ/.06→2θ/.035とした。二つのneckの肩を広げ、出生ageに先端最大.20秒／neck最大.06秒の空間進みを加える。消散は2.10+.1seed〜2.62+.15seedへ前進し、先端と弱い首から沈む。既存7.10〜7.45秒の全沈没、curve／index／UV、前成功形状Motion、exact-ID閉泡のTemporal cap.308を維持する。独立solverによる流体破断ではない。

[同clockの実比較](../artifacts/ocean-foam-tail-shape/recording-final/comparison-360.png)では、旧版の高opacity白plateが大きく弱まり、水と砂が見える。中間候補の黒い四角い縁も弱まり、細い白い曲線と枝が残る。[複数時刻](../artifacts/ocean-foam-tail-shape/recording-final/contact-sheet.png)では発生、首の弱まり、消散と退き際を確認した。広い灰白い薄層、部分的な多角形輪郭、大きく滑らかな青い泡塊は残り、参考動画の微細な気泡・自然な裂け方には未達。5fps Captureから60fpsのちらつきや残像の解消を認証しない。

## 実行と予算

Engine Build0。[部分水没build-v5](../artifacts/ocean-foam-submersion/build-v5/receipt.json)の25runtimeをhash照合して再利用した。変更したLive入力はPipeline／CoastalRecipe／Scene／Moduleの4つ。Live16C#、CPU検査を含むunion17C#＋2manifestの19入力をstage-v1〜v4へ凍結し、最終stage-v4は実行後もworkspaceと一致する。

最終moving-v4はWindows CoreCLR／Vulkan Deferred／GPU1、CoastSun／Continuous／Reference／Spectral／Material／Raster／Reflection。Compile1.692秒、警告0error0、Cook5製品／compiler starts11／cache hits30、renderer準備53.828秒、初回Present78.386秒。1920×1080 producer／共有1440×810 scaled、600Present／Camera599変更、24作者Pass／4History世代1、通常画像readback／CPU転送0、native資源・共有handle・contextの全回収を確認した。

新Cook原本は8IR（3Materialのvertex／fragmentを含む）。Geometry4037nodes／32Native／5resources、Signal1763／29／8、Sand fragment334／28／7。Color／Temporalなどはcache製品を再利用し、今回の新原本とはしない。4096nodes／32Native／8resourcesを超えない。private fieldの意味だけv3へ替え、Float4 ABI／engine保存schema／既定予算を維持した。

stage-v1は白面を抑えたが灰膜と暗い孔縁を残し、最終画質として受理しなかった。v2はCrownを追加したが同cohortのunionがWを超える問題を数式レビューで発見、v3でMaxへ修正した。v4はMaxを保持し、明るいR6の縁と広いcoarse遷移幅を使う。各中間run600Presentの原本を保持し、最終SourceSha256と録画はv4だけへ対応付ける。

変更したSceneの[focused CPU Inspect](../artifacts/ocean-foam-tail-shape/cpu-shape-v1/receipt.json)は14clock／70確認、同clock hash、安定UV／topology、閉辺の逆winding、Bounds／Normal、1msの選択step、周期端の沈没をpassed。Sceneと検査Sourceはstage-v1／最終v4で全byte一致。最大高さ.2313m／1ms最大頂点step7.836mm。check manifestのSourceSha256を最終LiveSourceSha256へ付け替えず、光学contact／全時刻GPUの認証とは分ける。CPU生成中央値15.098msはこの独立Inspectの結果で、通常実行の高速化ではない。

[C1・chain・ageの独立fixture](../artifacts/ocean-foam-tail-shape/c1-crown-check.json)は中間R3のCrown式を含む。[最終delta](../artifacts/ocean-foam-tail-shape/r6-width-delta-check.json)でR6の範囲・ゼロ境界、新幅の勾配、疎な内部と明るいrim、Crown／Max≤Wを確認した。double式のassertをC#／Shader／GPU件数へ合算しない。成功済みの旧suiteは再実行していない。

新Pass／Buffer／History／texture／Native名追加0。閉Mesh20,260頂点／119,664indices／1,126,976論理bytes、水格子169×193、Deferred256MiB、Cook32製品64MiB、owned8MiBを維持する。tracked allocation884,955,856bytesは前工程と同じ。

## 性能・録画と次工程

[最終Profile](../artifacts/ocean-foam-tail-shape/performance-final.json)のwarmup30／Capture等を除く522件はGPU stage中央値25.130ms／p95 27.413ms、Draw wall32.015ms／p95 42.459ms。共有copy／Presentは範囲外、Capture近傍の費用は残る。前工程25.578msとは別runであり、速度改善や安定60FPSを示さない。

[泡の実GIF](../artifacts/ocean-foam-tail-shape/recording-final/foam-tail-shape.gif)／[全景GIF](../artifacts/ocean-foam-tail-shape/recording-final/preview.gif)は最終GPU Capture27枚、animation3.6〜8.8秒をcadence.2秒で表示し時間補間0。録画cadenceを実壁時計FPSへ読み替えない。

次は約21cmのraster格子とcoarse material開口の制限を、近景の明示的な解像度予算・輪郭接続へ整理する。大きく滑らかな塊と広い灰白い薄層を減らし、小さな泡の密集・分岐・独立した消散を制作する。全fine孔の閉Geometry、CPU生成／hash／upload、安定60、隠れたfirst-hit／Camera水没・裏側、参照品質、完全owned8MiB、全root／SDK／NativeAOT／他Targetは残務として保持する。
