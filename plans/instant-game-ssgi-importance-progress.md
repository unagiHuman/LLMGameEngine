# SSGI 画面外補完のノイズ低減・時間安定化

2026-10-23。実装とSDK-v3のsource-free 3Runtime／実Chromeの主要確認を完了。

## 実装範囲

公開C# `ScreenGiProxyScene.CreateImportanceSampledFallback()` を追加した。発光球の見かけのsolid angleへrayを配り、cos/PDFでirradiance/piを補正する。対向方向と補数半径の4ray組により、非遮蔽・半球内の球では解析的な光量を保ちながらphaseによる変動を抑える。各発光体4〜32ray・4の倍数、最大4発光体／8 AABB。既定は8ray。交差・最前owner／AABB遮蔽・幾何半球・最大距離・画面内hit除外は既存の意味を維持する。

新presetは比較用 `ssgiOffscreenSampling` 0／1を公開し、共通の交差kernelでcosine／重点方式を切り替える。Windows I、Web「重点サンプル」で比較できる。F／画面外補完、G／SSGI、T／蓄積の切替も保持する。既存の空間filter、rigid Motion／depth・normal・exact IDと局所reactiveによる時間蓄積を使う。履歴の保存形式・再投影規則は変更せず、その入力雑音を低減した。旧 `CreateFallback()` は変更しない。

追加buffer／pass／Historyは0。元の2補完buffer／1 ComputePairを再利用する。比較variantは248node／28 native function。最大4発光体／8遮蔽物の4・8・32rayは宣言・strict roundtrip・Source生成をCPUで確認し、953node／23関数に収まった。この最大構成を全GPUへ受入済みとするものではない。

## Source-free SDKと動作確認

採用SDK manifest SHA256 `e3334f63549034c6926414ad9d2cb581b072f98f0ecbcfb7dbafac0f8f8d4b7d`。33profile／1085payload、参照2345file。採用Sは `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/instant-game-ssgi-importance-20261023/consumer-v3/consumer-runtime-ws7-d1735813/S`。同じ親のG／Bに3形式のsource／製品を保存した。SDKのsrc／sourcesなし、game9 C# source、engine ProjectReference0／SDK7 engine DLL。3個別の新NuGet／CLI cacheと空EM_CACHE、local feedだけで生成・Buildした。

CoreCLR／NativeAOT／LLVM WASMは各187条件（Host31＋Scene156）。保存と8192byte PCMを含むHost JSONは全byte一致、Scene数値差0。旧template・全SSGI preset／generatorの381 payloadと、旧single／temporal／traversal／interval／interval-web／offscreenの6graphを維持した。通常入口は採用SDKのnew-ssgi-importance-game.ps1とbuild-game.ps1。

両Windowsは各180Present、近遠／mouse移動・LOD5段階、GI10／temporal9／Motion11／Hi-Z18／補完15／重点8条件を確認。renderer450/450、presenter23/23、handle9/9を回収し、通常画像readback0。負の光量は採用Cookと同じ独立候補で実GPUのPIPELINE_NONFINITE_RESULTへ到達し、候補資源0／採用HDR保持を確認した。in-place SetColorUniformsのrollback契約を追加したものではない。

PNG 41組中40組が同byte。gpu-rejected.png は補間途中のcamera差により6973pixel／最大19階調差を原本とともに保持する。26組の固定条件比較は通過。

実Chrome headlessは113＋Scene156条件、Intel Gen12LP／fallback=false、880×424で確認。別profileのDevTools Inputは15条件、browser生成isTrustedで近遠・右drag／W/S・LOD境界（Weight0.296875）／5段階、GI／蓄積／補完／重点方式の切替と同一paused画像への復元を確認した。未処理例外0、GPU資源0／AudioContext closed。OS物理deviceの測定とは区別する。

## ノイズと蓄積品質

測定は同じGeometry／Camera、screen trace phase0／donor黒で補完光を分離し、各方式8phaseと、別のphase32〜39を平均した64ray相当の参照を比較した。比較信号はfilter後のirradiance/pi、RGBの1/17 pixelを同じ位置で測る。8frame蓄積後の誤差も両cameraで減少した。別に非遮蔽球の解析値、半遮蔽、独立した球の面積積分、horizon clippingをCPUで確認した。

下表は旧cosine方式に対する二乗誤差／phase間分散の割合。近景と視点移動後それぞれを固定して測る。全面的なpath tracing参照や、全camera移動のちらつき認証ではない。

|環境|近景MSE比|移動後MSE比|近景／移動後の分散比|
|---|---:|---:|---:|
|CoreCLR|0.181%|0.140%|0.157% / 0.140%|
|NativeAOT|0.181%|0.140%|0.157% / 0.140%|
|Chrome|0.203%|0.169%|0.203% / 0.196%|

## GPU時間

同じframe・phase0・reuse0、traversal1／depthSkip2、各4warmup＋12sample。比較variantの0→1、GPU query中央値、単位ms。両モードとも6段Hi-Z、2補完bufferと共通kernelを含む。

|環境|補完pass cosine → 重点|GPU stage合計 cosine → 重点|
|---|---:|---:|
|CoreCLR / RTX4070 Laptop / 1920×1080|0.524 → 0.306|12.938 → 8.113|
|NativeAOT / RTX4070 Laptop / 1920×1080|0.498 → 0.318|12.720 → 8.405|
|Chrome / Intel / 880×424|0.983 → 1.049|27.787 → 27.066|

Chromeの補完pass中央値は約6.7%増えた。GPU clock／cache・他appの負荷は完全固定しておらず、合計値の減少やWindowsの差を一般的な高速化として受理しない。全sample／p95／最大とcamera別の値はperformance.jsonへ保存した。presenter／compositorを含む全frame時間や60FPSの認証ではない。

数値bufferは60,824,160byte、既存64MiB以下。最大SPIR-Vは862968byteで1MiB以下。Web256MiB transaction枠も維持する。

## 修正と整理

診断PNGのnullable、Deferred donorの値更新先、失敗候補のCook選択を修正した。Chromeでは大きな符号なしsuffixなし整数がi64へ推論される問題を確認し、hash定数を32bit範囲へ限定した。実Cook出力を使う別の実Chrome module検証で旧i64拒否と修正後エラー0を確認し、修正後SDKで全3Runtime／実Chromeを再実行した。ブラウザー検証器は初期化失敗のDOM状態を読み取り、長いtimeoutまで待たず記録できるようにした。検証条件・予算は緩めていない。

専用中間物／Tempの論理13937290432byteを整理。採用S／G／B・export時の参照source、測定・画像、失敗したsource／manifest／Shader・ログを保存した。旧previewは保持し、今回の試遊は http://127.0.0.1:8826/ 。起動はeng/play-ssgi-importance.ps1。

## 残る範囲

作者指定の静的発光球／保守AABBによる1 bounce。一般Mesh／Probe capture、変形／per-ray reactive、透明／複数bounceは含まない。部分遮蔽／半球・画面境界の低rayノイズ、AABBの過遮蔽、画面内SSGIの距離／欠落を含む境界の連続性、Cornell／path tracing参照の拡充、全frame費用／60FPSと49カテゴリ全体を継続する。proxyや光量・方式の変更時はゲームがappearance revision／History resetを所有する。

[API契約](../spec/scene-ssgi-importance-v1.md) · [全結果](../artifacts/instant-game-ssgi-importance-20261023/completion.json) · [GPU時間](../artifacts/instant-game-ssgi-importance-20261023/performance.json) · [ShaderのWeb再現](../artifacts/instant-game-ssgi-importance-20261023/wgsl-cooked-probe-v3/report.json)
