# SSGI 画面外補完の進捗

2026-10-23。実装と最終SDKのsource-free 3Runtime／実GPU受入を完了。

## 実装範囲

`ScreenGiOffscreenFallback` は半解像度のirradiance/piを供給する作者指定callback。`ScreenGiProxyScene` はworld座標の発光球1〜4個とAABB遮蔽物0〜8個から初期providerを作る。表示Depthの外にある発光面の寄与を、画面内の受信面へ返す。球の最前entryとbox slab遮蔽、幾何法線のoffset／半球gate、current-view projectionによる画面内hitの除外を使う。

`screen.rgb + (1-screen.a)*external.rgb*strength` を空間filterと既存時間蓄積の前に置き、screenのhit confidenceを維持する。受信面のbase color／metal／diffuse応答は最後に1回だけ適用する。2つのceil-half bufferを1つのComputePair passで出力し、標準17pass枠（15作者pass＋2History）と64MiB数値buffer／Web256MiB transaction枠を維持する。1080p数値bufferは60,824,160byte。SSGI未指定時の旧5graphと旧303template／全presetを維持する。

発光球中心(-14,5,10)・半径2.25・radiance(24,3,.5)を表示Mesh／材質／proxyで共有する。近景と移動後は発光球のObjectId pixel0、遠景は実発光体が見える。source-free SDKの `new-ssgi-offscreen-game.ps1` と通常build-game.ps1を使う。Windows Fで補完、GでGI、Tで蓄積を切替。Webの画面外補完buttonも同じ経路。

## 受入記録

採用SDK manifest SHA256 `f24285255d4b8eadaa410a62a51735a26cf227814c0e6b3e897a0ed3da67eb6d`。33profile／1075payload、参照2342file。採用SDKは `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/instant-game-ssgi-offscreen-20261023/consumer-v4/consumer-runtime-ws7-22c091b8/S`、同じ親のG／Bに3形式のsourceと製品を保持。SDKにsrc／sourcesなし。game9source、engine ProjectReference0、SDK内7DLL、3個の新規NuGet／CLI cacheと空EM_CACHE、local feedのみで生成・Buildした。

CoreCLR／NativeAOT／LLVM WASMは各179条件（Host31＋Scene148）。保存と8192byte PCMを含むHost JSONは全byte一致、Scene数値差0。旧303template／全SSGI presetと旧5graphのSHAを維持。追加は2buffer／1pass、Shader IR／Plan schemaは変更しない。最大SPIR-V 862968byteで既存1MiB上限内。

両Windowsは各180Present。各15補完条件、Hi-Z18／GI10／temporal9／rigid Motion11、近遠・mouse・LOD5段階を確認。補完によるDepth／ID／元のscreen GIの差0、近景でHDR 666888成分増加・proxy hit 3006pixel・遮蔽差37662成分。混合式と2倍energyのCPU誤差は両形式で0。画面内発光体への補完0、energy0で元HDR同値。負のenergyを与えた独立GPU候補の拒否・候補資源0・採用HDR保持を確認。公開SetColorUniformsによるin-place更新そのもののrollback契約を追加したものではない。

rendererは両形式 450/450、presenter Core 23/23・Native 23/23、handleは両形式9/9を全回収。通常画像readback0。Core／NativeのPNG 37組中36同byte。補間途中の差を持つ原本と比較JSONを保持。

ブラウザーの補完専用6PNGは、固定labelを追加した検証用 `eng/preview-ssgi-offscreen.cjs` のbounded sinkで保存する。game／WASM／shaderはSDKの採用製品をそのまま使用した。通常の近遠／mouse画像と、別profileの補完ON／OFF／復元画像も保持する。`eng/play-ssgi-offscreen.ps1` は同じsinkを使う。

実Chrome headlessは880×424、Intel GPU／fallback=falseで105＋Scene148条件。補完15条件でHDR 118173成分増加、混合CPU誤差1.126900315284729e-7、energy誤差0。別profileのDevTools Inputで13条件、browser生成isTrustedの近遠・右drag／WASD・LOD境界／5段階、GI／蓄積／画面外補完の切替と復元を実画素で確認。未処理例外0・GPU資源0／audio closed。OS物理deviceの追加確認は含めない。

## GPU時間

同じframe・phase0・reuse0、traversal1／depthSkip2、各4warmup＋12sample。OFF／ONの両方に6段Hi-Zと2補完buffer／1passを含める。下表はGPU queryの中央値、単位ms。

|環境|補完pass OFF → ON|GPU stage合計 OFF → ON|
|---|---:|---:|
|CoreCLR／RTX4070 Laptop／1920×1080|0.040 → 0.329|7.100 → 7.134|
|NativeAOT／同GPU／1920×1080|0.058 → 0.446|11.594 → 9.207|
|Chrome／Intel／880×424|0.131 → 0.918|43.450 → 25.887|

順次計測でGPU clock／cacheや他appの負荷は完全固定していない。合計の変化を高速化として受理しない。追加処理の局所費用、全sample／p95／最大、各cameraのGPU値と範囲をperformance.jsonへ保持。presenter／compositorと全frame latencyの測定ではなく、60FPS認証は行っていない。

## 修正と整理

初期SDKのSource更新拒否、uniform全項目不足、fixtureの4→6体更新、in-place更新とGPU候補の検査範囲、AOT非対応の診断serializer、描画中のWeb resetHistory呼出を修正し、失敗source／log／画像を保持した。最終Webボタンは次の描画キューでcold再利用となる。専用中間物／Tempの論理17770822070byteを整理し、採用S／G／B・参照source・計測／画像／失敗原本を残した。旧previewを維持し、今回の試遊は http://127.0.0.1:8824/ 。起動は `eng/play-ssgi-offscreen.ps1`。


## 残る範囲

作者指定の静的proxyによる初版。任意meshやScene Light tableの自動capture、一般の複数bounce、Vulkan専用Probe captureのWeb公開は含まない。AABBは曲面を余分に遮蔽しうる。8ray単一frameにはMonte Carlo斑点が残り、既存の空間／時間filterに依存する。画面内hitを除外するため、画面内SSGI側の距離／遮蔽／screen欠落を全て埋める一般GIではない。Proxy形状・色・光量を変更するgameはappearance revisionとHistory resetを所有する。変形、per-ray reactive、Cornell／path tracing参照の評価拡充、全frame費用／60FPSと49カテゴリ全体を継続する。

[API契約](../spec/scene-ssgi-offscreen-v1.md) · [全結果](../artifacts/instant-game-ssgi-offscreen-20261023/completion.json) · [GPU時間](../artifacts/instant-game-ssgi-offscreen-20261023/performance.json)
