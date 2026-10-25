# SSGI 占有セルの深度区間skip

2026-10-23。占有セルでもray区間が深度範囲の手前／奥にあることを証明し、元の格子・最初の交差bracketを保って候補を省略する処理を実装した。Sourceなし・空cacheのCoreCLR／NativeAOT／LLVM WASM、両Windows表示・実Chrome・trusted入力で確認した。

## 実装

一般APIの `ScreenGlobalIlluminationOptions.OccupiedDepthSkip` は既定false。新preset `new-ssgi-interval-game.ps1` で有効にする。[契約](../spec/scene-ssgi-interval-v1.md)を参照。

現在の16／8／4候補が同じcellの1pixel余白に収まる場合に問い合わせる。ray device-depthの安価な候補棄却後、逆VP・eye／forwardの同次分子／分母をUV矩形上で区間評価する。分母が[0,1]全域で正、View depthが単調増加であることを確認し、分子下限÷分母上限、分子上限÷分母下限から保守的なView-depth範囲を得る。繰り返すworld逆投影／再投影と四隅loopは使わない。

手前側は現在区間の最大depthとcell最小depthを比較。奥側は直前点の有効性とdepthも含め、cell最大depth＋Thicknessより奥にある場合だけ省略する。直前点のUVが同じcellにある必要はない。少なくとも0.001または比較深度の100ppmの余白を要求し、条件を証明できない場合は細かい格子へ戻る。背景最大depth=1では奥側の証明を使わない。

共通API `RenderViewShader.DepthBounds`／`RenderViewInputs.DepthBounds` とCPU評価をIR schema33／view-depth-bounds-v1へ追加。既存schema1〜32は維持する。固定格子参照は全階層queryを無効にした共通fine kernelで、empty／occupiedと本体を共有する。以前のliteral固定stepとの先行画素一致、既存3graphのSHA不変も確認した。

IRは2104node／23Native。4096node／32Native上限を維持。1080pの数値buffer44,235,360byte（Hi-Z11,057,760byte）、既存64MiB／Web二世代transaction256MiB／1MiB shader上限（最大803,184byte）を維持し、通常画像readbackは0。Rayの格子・最初のbracket・refinement・Thickness・seed／GI平均と成功後commitは元の契約を保つ。

## 固定SDK・空キャッシュ

manifest SHA256: `8f6c36031c005b69b7455d587566312e456c6fa78aaf5d3deb95872cf29bdb10`。33profile／1055payload／参照2334file。採用Source-free SDK: `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/instant-game-ssgi-interval-20261023/consumer-v4/consumer-runtime-ws7-6f08c58f/S`。同じ親directoryのG／Bに3形式を保持。SDKにsrc／sourcesはなく、game9source／engine ProjectReference0／7DLLでBuild。runtime別3個の空NuGet／CLI cache、空EM_CACHE、SDK内local feedだけを使った。

各runtime167条件＝Host31＋Scene136。保存／8192byte PCMを含むHost JSONは同byte、Scene数値差0（owner GUIDは全単射対応）。旧303templateと全SSGI preset payload、旧single-frame／静止temporal／空cell traversalの3graph SHAを維持した。engine sourceは保存したauditと照合。

[completion](../artifacts/instant-game-ssgi-interval-20261023/completion.json) · [consumer](../artifacts/instant-game-ssgi-interval-20261023/consumer-v4/runtime-report.json) · [SDK summary](../artifacts/instant-game-ssgi-interval-20261023/sdk-summary.json)

## 品質・入力・解放

両Windows各180Present、近遠・回転・正射影・近平面の5Cameraで、階層query無効の固定格子／空cellのみ／占有区間skipのraw GI・HDR・Depth・IDが全値一致。13品質条件と6階層のCPU reduction一致、SSGI10・temporal9・rigid Motion／reactive11条件、LOD5段階と復元を確認した。占有skipは診断mode3で正の候補数、mode2ではskip＋leaf＋early=16・query0..7を確認。統計はpixelごとの8ray平均の合計で、texture命令数ではない。

独立CPU参照267条件は、手前／奥、跨ぐ区間、直前点がdepth範囲を跨ぐ場合、Thickness、背景最大、正射影／perspective、奇数extent、逆深度fallback、斜め投影248受理例の稠密逆投影を含む。GPUと同じShaderExprをCPU評価し、独立したworld逆投影の稠密サンプルとも比較した。

renderer各392/392・handle各9/9を回収。Core／Nativeの31PNG組中30は同byte、補間途中のcamera復帰1組は2298pixel／最大8階調差を原本保持。比較frameは両形式ともskip無効／有効のPNGとScene JSONが一致。

実Chrome headlessはIntel Gen12LP／fallback=false、86＋Scene136条件。928×448と奇数65×33、近遠／回転のGI・HDR・Depth一致、全6階層CPU一致を確認。別profileのDevTools Inputでbrowser生成isTrustedイベントを通す11条件を実行し、右drag／WASD・近遠・LOD境界／5段階・GI／蓄積切替・復帰、終了GPU0／AudioContext closedを確認した。OS物理deviceによる追加操作は未測定。

## GPU時間

単位ms、各環境内で同じframe・phase0・reuse0・解像度を比較。4warmup＋12sample。ssgiTraversal=1のままssgiDepthSkip=0→1を切り替える。階層生成・同じshader生成方針・filter等は両側に含む。

|環境|skip無効stage中央値|有効stage中央値|中央値短縮（負値は増加）|GI traceのみ 無効 → 有効|
|---|---:|---:|---:|---:|
|CoreCLR／RTX4070／1920×1080|6.967|5.712|18.0%|2.263 → 1.871|
|NativeAOT／RTX4070／1920×1080|6.894|6.388|7.3%|2.236 → 2.158|
|Chrome／Intel Gen12LP／928×448|28.049|29.819|-6.3%|16.318 → 17.105|

stageはgeometry／影／guide／照明／donor／階層／filter／temporal／合成等を含む。Windows presenter／compositor、Chromeのqueue gapやCPU prepare等は範囲外。Chrome all-stageはcommit Resolve／Present等の計測spanも含む。CPU wallとGPU stageを加算しない。 stage p95はCore 10.357→5.848、Native 11.349→6.469、Chrome 30.802→30.147ms。

[全sample／pass別／camera sample／容量とscope](../artifacts/instant-game-ssgi-interval-20261023/performance.json)。単一workstationでの結果で、background GPU負荷を完全には制御していない。特に小さい差を一般的な改善率や全frame60FPSと扱わない。以前の別runとの比較も制御比較とは区別する。

Chrome Intelではstage中央値が6.3%増加し、GI traceも16.318→17.105msへ増えた。占有区間の判定費用を回収できておらず、この環境の高速化は未達。一般APIの既定無効を維持し、Webでの判定費用削減はBacklogへ残す。新presetは比較と試遊のため明示有効。

## 修正・保存・整理

初期のworld逆投影／再投影と広範な検査関数化は、shader容量またはGPU時間が悪化した。係数計算へ移し、fine kernelの重複と不要な前点cell制約を除去した。さらにv8は品質／3Runtimeを通したが、Chromeで27.656→29.688msに悪化したため不採用とし、分子／分母のloopなし区間演算へ変更した。失敗shader／IR／生成source、低速候補のDPV・source・manifest、全画像／計測原本を保持する。

専用SDK候補・重複consumer・game bin／obj／Cook中間物・検証profileとexport stageだけを整理。論理20707456255byteを削除（workspace 9293332879＋所有Temp 11414123376）。copy後deleteのTemp移送を含み、物理空き容量の増加量ではない。採用S/G/B・source audit・必要な失敗／画像／ログ・既存試遊を保持。[cleanup](../artifacts/instant-game-ssgi-interval-20261023/cleanup.json)。

## 起動・継続範囲

```powershell
pwsh -NoProfile -File eng/play-ssgi-interval.ps1
# Windows版: -Runtime CoreCLR または NativeAOT
```

Web試遊: http://127.0.0.1:8820/ 。右drag視点／WASD移動、近景・遠景／SSGI／蓄積／LOD遷移buttonを利用する。

今回の対象は固定格子を保つ占有区間省略。全域の連続可変距離march、画面外補完、変形・per-ray reactive、Cornell評価拡充、49カテゴリと全frame費用／60FPSは継続する。
