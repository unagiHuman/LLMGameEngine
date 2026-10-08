# 大気・雲の再利用LUTと低解像度評価 — 進捗

2026-10-07、制作ロードマップ10.46。ユーザーの「次は大気・雲の再利用LUTと低解像度評価による高速化」に対応。
[公開C#・保存・診断契約](../spec/atmosphere-volume-performance-v1.md)と[前工程](atmosphere-transport-progress.md)を参照する。

## 実装した制作経路

一般Computeに明示 `WhenInputsChange` を追加した。Retained出力だけを対象に、Uniformの全f32 bits、実View、所有immutable Texture/Cube、先行cached Computeの成功generationを検査する。同frameのpending世代をconsumerへ伝播し、成功Fence後だけ確定する。Draw内部の失敗時は実行したcacheをinvalidに戻し、未実行の完了世代を保持する。ValidはFence完了を示し、独立finite検査の品質認証とは分ける。finite失敗候補は新owner全体を拒否・回収し、旧ownerを保持する。Inspect／明示Reset、Graphのno-dispatch、owned coldでの再生成へ接続した。従来EveryFrameとcache metadataを持たない旧保存bytesは維持する。

公開 `AtmosphereLowResolutionAuthoring` は再利用透過LUT、実Eyeの128×64 Sky View LUT、低解像度Aerial S/T、全解像度合成の5Pass。Skyの地表／空bankを分離し、地平線と太陽方向にサンプルを集中する。太陽diskは実Eyeの透過率で全解像度評価する。Camera移動はSky世代を更新し、medium表は同じ入力なら維持する。View全payloadの保守的な依存なので、Camera回転でもSky再生成する。

公開 `VolumeTransportAuthoring` と `VolumetricCloudLowResolutionAuthoring` は作者の型付き評価callbackを2 Compute＋1 Colorへ接続する。既定level2は各axis1/4、pixel数1/16で、S/Tを別々に評価する。RGB透過率を維持し、Depthを全解像度texel中心へ揃え、同じ背景／geometryと相対ViewDepthで4tapを選ぶ。雲の太陽光は再利用した大気透過LUTを使う。独立した雲lighting 3D LUTやAerial距離3D LUTはまだない。

PRISM ATRIUMはゲーム側だけで直接／高速レシピを選ぶ。高速側は既存Extended profileを作者が明示し、21Pass。標準16／Extended24の上限は変更しない。[Pipeline.cs](../assets/showcase/prism-atrium/Pipeline.cs)／[起動](../assets/showcase/prism-atrium/run.ps1)の既定は高速側、`-Reference` は同Sceneの直接経路。

Catalog v44／21契約／32,322bytes、cacheを使うColorPlanのみ17。既存IR／Binding ABI／32Native／4096node／数値buffer・DPV上限を維持した。共通制約に収めるためSkyの方向生成を小さいNativeへ分離し、Catalogの説明文を短縮した。公開APIと契約・上限の項目は維持する。

## 同条件1080p測定

原本は [performance.json](../artifacts/atmosphere-volume-performance/performance.json)、`direct-v2`／`optimized-v2` と各 `-profile`。Windows CoreCLR、同じProduct・Scene、fixed-time0、各240共有Present。producerは1920×1080、Swapchainは1440×810のscaled Present。Swapchain自体の1080p認証とは分ける。

opt-in profilingで、33〜239の207 warm frameを比較した。Capture8／240を除外した。各Pass GPU値は当該frameの完了timestamp区間で、raw QueryPool／query番号／ticksを保持する。

|ms|直接 中央値 / p95 / 最大|高速 中央値 / p95 / 最大|
|---|---:|---:|
|大気＋雲GPU|16.502784 / 17.259520 / 19.064832|4.748288 / 6.676480 / 7.016448|
|producer wall|33.4919 / 40.5892 / 57.4547|21.6126 / 24.5064 / 34.4897|
|active GPU stage合計 中央値|26.838080|16.005984|
|GPU frame span|27.838848 / 29.635008 / 32.798912|16.723456 / 17.610880 / 19.114176|

大気＋雲の中央値は**約71.23%減**、producer wallは**約35.47%減**。通常の画像readback／CPU画像転送0。60FPSは未達で、長期実行の安定FPSも測定していない。profilerの小さいLUT時間だけからdispatch省略を断定しない。再利用の実行回数と世代は下記の専用Inspect検査で確認する。

両runともexport／NT各9／9、process1／1、outstanding0。producerは直接538／538・高速584／584、discovery各76／76、consumer各23／23、終了live0／allocation0。全native allocationは758,440,008→762,721,256bytes、**4,281,248bytes増**。Post・共有・診断を含む観測で、総VRAM削減とは呼ばない。

低解像度の4 logical transient bufferは既存寿命解析で2 physical slotを共有する。480×270×RGBA32Fは一枚2,073,600bytes。4枚を独立確保する場合から4,147,200bytesを回避するが、新LUT・資源の追加を含む全体allocationは増える。

表示RGB uint8の同時刻差はMAE .0577186／255、p95 0、最大24、何らかのRGB差があるpixel7.0827%。[直接画像](../artifacts/atmosphere-volume-performance/direct-v2/consumer/aureole-240.png)／[高速画像](../artifacts/atmosphere-volume-performance/optimized-v2/consumer/aureole-240.png)。凍結した全Scene画質合格基準ではなく、このScene一時刻の観測。

## 主要確認と証拠

今回の公開契約・実GPU・保存・候補保持へ絞って検査した。再実行入口は [verify-atmosphere-volume-performance.ps1](../eng/verify-atmosphere-volume-performance.ps1)。built CoreCLR Productと固定Shaderを渡す。最終runは個別CLIで逐次実行し、helper全体の新しい一括runは行っていない。

|原本（artifacts/atmosphere-volume-performance内）|範囲|
|---|---|
|cpu-final.json|68 passed。新API18＋Catalog50、Sky／Native上限・NPOT mapping・不正宣言|
|reuse-v1/report.json|88 passed。3段cached依存、±0、A→B→A、View／Uniform、Reset、immutable交換、失敗旧warm、旧schema bytes、owned cold|
|precision-v2/report.json|7 passed。fractional4tapのvacuum、透過率unit境界、invalid tapをmatched／zero-weightでも拒否、旧候補保持|
|volume-v2/report.json|17 passed。低解像度の独立4tap oracle、NPOT、薄い形状、229,981bytes owned coldと不正候補保持|
|atmosphere-v2/report.json|18 passed。Sky／Aerialの直接比較、cache世代、Camera移動、MS／ground、421,338bytes owned coldと高高度disk|

上記4 GPU runの24 owner回収観測は3,591／3,591、live0／allocation0、通常画像readback／CPU画像転送0。level0 Cloudの直接全HDR最大差2.3841858e-7。level2は97×65／25×17で直接経路との平均差.00645001／最大2.318742、Depth一致無し27pixel、細形状20pixelすべてがその制限に該当した。独立4tap再構成との最大差4.7683716e-7であり、直接積分との画質一致とは区別する。

[completion.json](../artifacts/atmosphere-volume-performance/completion.json)に最終report／performanceのhash、Sample source、Source124file／Product17fileの再照合結果を保存した。最終targeted Probe buildはwarning0／error0、helper PowerShell parserもerror0、担当tracked diffのwhitespace検査も成功。GPUはNVIDIA GeForce RTX 4070 Laptop、Vulkan1.4.341。Validation layerは未有効で、その認証は含まない。

Atmosphere level0のgeometryは直接経路とexact、level2最大差.000320673。Sky表は背景5,592pixelの平均差.000100893／最大.001346692。地平線abs(mu)≤.02の162pixelでは平均.000361032／最大.001346692で、画質閾値は設定していない。実Eyeの高高度比較は最大差1.4901161e-7、disk peak1,061.3439。cache同値はmedium／Sky各generation1のままno-dispatch、Camera移動はSkyだけ再生成した。

精度検査では数学上のconvex combinationがGPUのreciprocal／FMA丸めでT=1の直上になる事例を修正した。正規化値とweightのfinite検査を先に行い、unit境界を閉じる。元の不正Tをclampして許可せず、全tapがDepth不一致でもNaNをidentity fallbackで隠さない。

Source receipt `engine-source-precision.json` はroot／準備checkoutの描画関連124fileのhash一致と検証前後の変更0を記録する。Product receipt `product.json` は起動前17fileのhashを照合する。準備checkoutは既知main `4d9fe1be1bbff055e6073fb6db0212cbffa22856` ＋現在の描画overlay。fresh fetchした純mainや全依存閉包のsnapshot証明とは区別する。Sampleはlive compilerが受理したhashを各live.jsonへ記録した。

失敗原本を保持する。`cpu-v1.json` はCatalog容量超過、`optimized-v1/live.json` はT丸めによる最初の候補非finite拒否。`precision-v1` は期待する診断prefixのテスト誤りで、実拒否は正しかった。`atmosphere-v1` の高高度fixtureはgeometryとreferenceの差80kmが旧Aerial局所10kmを超えていた。最終fixtureはこのgeometry構成の拒否／旧候補保持を確認してから、同じ実Eyeのsky-onlyでobserver1km／81kmを比較する。容量・domain・finite・誤差閾値を緩めて通していない。

## 制限と次の順序

一致Depth tapの無いpixelはidentity S0/T1。背景からの漏れを抑える代わりに、薄いgeometryの霧／雲が欠ける。一般動画Scene、画面端・地平線・雲輪郭の品質、Temporal、必要pixelだけの直接fallbackは次の品質工程。geometry world Shadowは毎frameの低解像度評価に含め、Sky cacheへ焼かない。

1. 残るproducer host費用とGPU全体を計測し、60FPSに向けて次の主費用を絞る。S/Tの2回積分を1回へまとめるには、一般複数出力Compute契約などの基盤拡張が必要で、固定Sample分岐で代替しない。
2. 薄形状・雲輪郭のfallbackとTemporal、一般高度／Camera移動・動画Sceneの品質を比較する。作者がlevelを下げる／直接経路を選べる現行契約を維持する。
3. dirty CPU表の依存別再利用、背景GPU候補採用待ち・連続Source lag／時間blend、雲lighting LUT／雲影、joint atmosphere-cloud transportを進める。

NativeAOT全GPU／SDK／他Target／長期60／LLM制作評価／全旧回帰／CI／正式保存点は別工程。GI同期負荷と2 Probe完全保存容量の延期を維持する。
