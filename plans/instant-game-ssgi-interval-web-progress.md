# SSGI Webの占有深度区間判定の高速化

2026-10-23。占有Hi-Z cellのView深度min/maxを先に生成し、ray queryごとの同次区間変換を短い比較に置き換えた。既存のray格子・最初の交差bracket・refinement・GI平均を保持する。

## 実装と公開API

[契約](../spec/scene-ssgi-interval-web-v1.md)。`ScreenGlobalIlluminationOptions.PrecomputeDepthIntervals=true` を `OccupiedDepthSkip=true` と併用する。一般APIは既定falseで旧graphを維持。新preset `new-ssgi-interval-web-game.ps1` は明示有効。

既存RGBA32のXYにdevice min/max、ZWにView min/maxを保存する。初段は4pixelのDepth取得・再構築と縮小を融合し、上位5段はmin/maxだけを集約する。coverageはdevice min/maxから復元。背景をView最小値から除き、再構築できない占有pixelは[0,float.MaxValue]を保持して安全に細かい格子へ戻る。毎frameの現在Camera／Sceneから作り、前frameの階層は流用しない。

`ShaderScreenDepthLevel.HasViewDepthBounds` でlayoutを明示し、device-onlyとの混在や通常SSRへの誤bindingを拒否する。`ScreenDepthViewHierarchy` のSeedReducedView／ReduceView／SampleViewと `ScreenSpaceRayDepthInterval.CanSkipView` を公開。比較深度に直前点も含め、少なくとも0.001または100ppmの余白を取る。1e30以上の巨大値は加算前にfallbackし、float.MaxValueの非有限演算を避ける。

新presetの `ssgiDepthSkip` は0=空cellのみ、1=従来のquery変換、2=View minmax比較。通常2。`ssgiTraversal=0` は全階層queryを無効にした固定格子参照。mode1でも同じdevice/View階層を作り、比較時の生成費用を両側に含める。

14作者pass／10数値buffer／2History・stage上限と同じstorage binding数を維持。1080pの数値buffer44,235,360byte、Hi-Z11,057,760byte。追加buffer／passは0。IRは2568node／17Native、最大SPIR-V 862968byteで4096node／32Native／1MiB以内。数値64MiB／Web二世代256MiBの上限を維持する。IR33／Plan12・View ABI・資源ABIは増やさない。

## Sourceなし・空キャッシュ

SDK manifest SHA256 `79fad06dc1096b97aace0f3430989ac5aa5bf8a2a424065b5176fb7e69636528`。33profile／1065payload、参照2337file。採用SDK `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/instant-game-ssgi-interval-web-20261023/consumer-v1/consumer-runtime-ws7-50039712/S`、同じ親のG／Bに3形式のsource／製品を保持。SDKにはsrc／sourcesがない。game9source、engine ProjectReference0、SDK内7DLLのみでBuild。3個の空NuGet／CLI cacheと空EM_CACHEを使い、local feedだけから復元した。

CoreCLR／NativeAOT／LLVM WASMは各171条件（Host31＋Scene140）。保存／8192byte PCMを含むHost JSONは全byte一致、Scene数値差0。owner GUIDは全単射対応。旧303template・全SSGI presetと旧4graph（single-frame／静止temporal／空cell traversal／query変換）のSHAを維持した。

[SDK／source照合](../artifacts/instant-game-ssgi-interval-web-20261023/sdk-summary.json) · [3Runtime consumer](../artifacts/instant-game-ssgi-interval-web-20261023/consumer-v1/runtime-report.json) · [全結果](../artifacts/instant-game-ssgi-interval-web-20261023/completion.json)

## 画質・入力・資源

両Windows各180Present。近景・遠景・回転・正射影・近平面の5Cameraで固定格子／空cellのみ／query変換／View minmax比較のraw GI・HDR・Depth・IDが全値一致。18品質条件、GI10・temporal9・rigid Motion／局所reactive11とLOD5段階を確認した。CPU区間参照139条件は最初のbracket、Thickness、無効な前点、巨大値fallbackと256乱数区間を含む。

6段のdevice min/maxはCPUとexact、View min/maxはCPU再構築との浮動小数差を絶対0.0003＋相対100ppm以内で確認する。これは新階層のCPU診断条件で、GI等の上記画素比較は許容差0のまま。診断統計で占有skip>0、skip＋leaf＋early=16・query0..7を確認。統計はpixelごとの8ray平均の合計で、texture命令数ではない。

renderer 392/392、presenter 23/23、handle 9/9を両形式で全回収。通常画像readback0。Core／NativeのPNG 31組中30同byte。差のある原本は gpu-rejected.png 2298pixel／最大8階調。同じ形式内の比較frameのPNG／Scene JSONは一致。

実Chrome headlessはIntel Gen12LP・fallback=false、90＋Scene140条件。近遠／回転・奇数65×33の画質と6階層、履歴／Motion／LODと正常復帰を確認。別profileのDevTools Inputでbrowser生成isTrustedイベント11条件、右drag／WASD・近遠・GI／蓄積・LOD境界／5段階を操作し、終了GPU0／AudioContext closed。OS物理deviceの追加確認は含めない。

## GPU時間

同じframe・phase0・reuse0・解像度でquery変換1→事前計算2、各4warmup＋12sample。GPU queryを用い、min/max生成費用を両側に含む。単位ms、変化率が負なら短縮。

|環境|query変換 stage中央値|事前計算 stage中央値|変化率|GI traceのみ query → cached|
|---|---:|---:|---:|---:|
|CoreCLR／RTX4070／1920×1080|7.873|5.916|-24.9%|2.729 → 1.873|
|NativeAOT／RTX4070／1920×1080|9.472|5.882|-37.9%|3.441 → 1.852|
|Chrome／Intel Gen12LP／928×448|30.081|28.836|-4.1%|18.088 → 16.777|

[全sample・pass別・camera sample・容量・device](../artifacts/instant-game-ssgi-interval-web-20261023/performance.json)。Windowsはgeometry／影／guide／照明／donor／6階層／GI／filter／temporal／合成・記録したcopy等のproducer stage sum。presenter／compositorを含めない。Chrome all-stageにはcommit Resolve／Present等の計測spanも含み、queue gap／CPU prepare／compositor等を含めない。CPU wallは別値であり、GPUへ加算しない。

比較1にも新階層の事前計算費用が含まれるため、旧SDK製品と新SDK製品の全体差を直接証明するpairではない。前工程の別run（Chrome query 29.819ms）を今回の制御比較とは扱わない。単一workstation・driver既定clockで、background GPU負荷を完全には制御していない。長期／全frame60FPS・他deviceの一般的改善率を認証しない。

## 修正・整理・起動

初回SDK出力は作業中の入力変更をguardが拒否。v2では旧graphのconstant生成順変更を互換性probeが検出したため、旧経路の生成順を戻した。新Web self-testのScene件数も140へ修正し、v3で再出力した。失敗log・旧graph結果・対応source／manifestを保持する。

今回専用のSDK候補、export stage、Cook／bin／obj、検証profileと所有Tempを整理。論理5601715377byte（workspace 2099400273＋Temp 3502315104）。Tempのcopy後deleteを含み、物理空き容量の増加量ではない。採用S/G/B・source audit・実画像・GPU原本・必要logと既存試遊は保持。[cleanup](../artifacts/instant-game-ssgi-interval-web-20261023/cleanup.json)。

```powershell
pwsh -NoProfile -File eng/play-ssgi-interval-web.ps1
# Windows版は -Runtime CoreCLR または NativeAOT
```

Web試遊: http://127.0.0.1:8822/ 。右drag視点／WASD移動、近景・遠景／SSGI／蓄積／LOD遷移button。

画面外補完、変形／per-ray reactive、Cornell評価拡充、49カテゴリと全frame費用／60FPSは継続。
