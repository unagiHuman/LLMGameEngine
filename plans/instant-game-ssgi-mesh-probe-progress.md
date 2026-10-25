# SSGI 一般Mesh／Probeの画面外補完

2026-10-23。中断後に再開し、公開API・通常SDKへの接続と依頼された3 Runtime／実ブラウザーの主要確認を完了。正式な全Target受入や参照画質の認証ではない。

## 実装と使える範囲

`ScreenGiMesh.FromMesh` で通常のindexed `ForwardMesh` とworld変換、出射radianceを所有する。最大96三角形の二面・最近接交差で、黒いMeshを遮蔽物にできる。例の発光quad／開口壁は描画とGIで同じ三角形を使用し、箱で閉じてしまう開口を保持する。計24三角形・8rayの例を配布した。材質・照明からの自動radiance取得、BVH／大規模Mesh、変形・alphaは含めない。

`ScreenGiProbe` は明示Cubeとworld位置・影響半径を持つ。`Radiance` はray方向、`DiffuseIrradianceOverPi` は法線方向の畳み込み済みCubeをsampleする。後者は既存 `StaticDiffuseProbe.DiffuseCube` を渡せる。Mesh missと画面外visibilityで補い、screen confidenceの残りへ合成し、受信diffuse responseを一度だけ適用する。capture depth／parallax／複数Probe blend・自動更新は後続。

`ScreenGiOffscreenFallback` に最大5個の所有sample bindingを追加し、既存2引数constructorと無指定時の経路を維持。共通CubeのVulkan adapterも接続。既存Cube／ComputePair／JSON／Web resource経路と各予算を再利用する。詳細は[公開契約](../spec/scene-ssgi-mesh-probe-v1.md)。

## 配布と再現

最終SDKは33profile／1,095payload・参照2,348file。manifest SHA256は `de955e3b1f097b6de6139686e8928cf748de6a023f04c8d56388057d95ab28d3`。

保持したSDK：
`artifacts/instant-game-ssgi-mesh-probe-20261023/consumer-v2/consumer-runtime-ws7-0e330f59/S`

同じ親の `G` に3ゲームsource、`B` にCoreCLR／NativeAOT／WASM製品を保持。`S` にはengine sourceを含めず、対応sourceは `accepted-source-audit/` に分離して保存した。

通常SDKの `new-ssgi-mesh-probe-game.ps1` で生成し、`build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm` でBuildする。試遊入口は `eng/play-ssgi-mesh-probe.ps1`。既定WASM、近遠button・右drag／WASD/QE、画面外／Probe／蓄積を操作できる。

[試遊](http://127.0.0.1:8830/) ／ [機械集計](../artifacts/instant-game-ssgi-mesh-probe-20261023/completion.json) ／ [性能原本](../artifacts/instant-game-ssgi-mesh-probe-20261023/performance.json)

## 確認結果

- 3個の独立空NuGet／CLI cacheと空EM_CACHEから生成・Build。各Runtime **Host31＋Scene164＝195条件**。game C#9file、engine ProjectReference0、SDK DLL7参照のみ。保存／8,192byte PCMを含むHost JSON同byte、Scene数値差0。
- CoreCLR／NativeAOTは各180Present。Camera52／45、移動16。通常画像readback0、renderer456/456・presenter23/23・handle9/9。画面外15条件、Mesh／Probe4条件、既存GI／Temporal／Motion／Hi-Z・LODの同じ例内の確認を通過。独立した不正GPU候補は拒否・全回収し、元HDRを保持。
- 実Chromeは **109＋Scene164条件**。Intel Gen12LP、fallback false、880×424。近遠／mouse、Meshだけの発光・Probe追加光・遮蔽、切替復元、終了GPU0／audio closed。
- 別のtrusted CDP Input 15条件。右drag・W/S前後移動、近遠button、LOD途中weight0.265625と5段階、GI／補完／Probe／蓄積、paused PNG復元を確認。keys3／pointers2、エラー0、終了GPU0。DOM dispatchEventは使用せず、OS物理deviceによる確認とは区別する。
- Probe encodingのfocused GPU例はNative5／実Chrome4条件。固定法線+Yが緑のCube面からirradiance/piを一度だけ加算し、coverageとの誤差0。Radiance encodingではray方向の他の色を取得。Depth／ID保持、両世代を回収。
- 96三角形／32rayのauthoring上限例は2620nodes・native32、実SPIR-V Cook604,904byte。これは最大形状の一構成のCompile確認であり、最大条件のGPU時間／任意の組合せの受入ではない。通常3製品の最大post Shaderは862,968byte。1MiB shader・64MiB numeric・Web256MiB transaction枠を維持。
- 旧template／SSGI preset等391payloadが同byte。旧sphere importance例を新DLLで再生成し、Plan SHA256 `0c92a4998e51d4aaa4e62e46cc4b9a5be2eff9e17ccf46dd7b22619217a8233e` が完全一致。
- 両Windowsの37PNG組中36同byte。`gpu-rejected.png` は戻り途中のcameraが最大5e-6異なり、4,595pixel／最大71階調差。固定26 controlsは一致。原本と差を保持している。

## GPU時間と見た目

同じ凍結Scene／camera、4warm＋12sample、8ray。次はMesh＋Probe ONの中央値。NativeはRTX 4070 Laptop、ChromeはIntelであり、機器・解像度は同一ではない。

| Runtime | extent | 画面外補完pass | 計測GPU stage合計 |
|---|---|---:|---:|
| CoreCLR | 1920×1080 | 1.252ms | 7.558ms |
| NativeAOT | 1920×1080 | 1.674ms | 9.145ms |
| Chrome | 880×424 | 8.454ms | 35.127ms |

Meshだけの出力とProbeを加えた出力は同じCube binding／shaderのuniform切替で計測した。clock・背景負荷・cacheは固定しておらず、後半の時間低下を一般的な高速化とは扱わない。GPU stage合計はpresenter／compositor・全frame時間を含まず、60FPSは未認証。Nativeの実確保最大475,044,784byteは全GPU資源であり、64MiBのnumeric buffer枠とは別。

実画像：[近景](../artifacts/instant-game-ssgi-mesh-probe-20261023/accepted-browser/browser/003-offscreen-near-on.png)、[遠景](../artifacts/instant-game-ssgi-mesh-probe-20261023/accepted-browser/browser/005-offscreen-far-on.png)、[マウス移動後](../artifacts/instant-game-ssgi-mesh-probe-20261023/accepted-browser/browser/007-offscreen-mouse-on.png)。発光面と壁の開口、暖色Mesh光、青系Probeの追加光を確認した。

**近景の低ray斑点と、遠景の補完ON時の帯状ムラは残る。** 補完OFFとの比較も保存し、影が原因とは断定しない。sampling／filter、screen confidenceとfrustum境界の混合品質、連続移動時のちらつきは次の品質改善項目。変形／per-ray reactive・Cornell／参照評価と全49カテゴリも継続する。

## 修正・失敗記録・整理

中断時の未完成SDK-v1は使用せず再export。最初の実Chromeでは、実際の164条件に対して検証側の旧件数156が残り停止した。`failed-browser-v1/` に失敗JSONと当時のJS／publicationを保持。旧CubeProbeの「Windows未対応」期待も更新し、対応する公開判定をfocused確認した。これらの修正でRendering／Vulkan DLLのbyteは変わらないことを記録し、最終SDK-v3／consumer-v2で3形式とブラウザーを再確認した。

補助fixtureの公開Input APIや私有CLI source-root不足の失敗もlogを保持。完了時には不要なSDK重複・obj／bin・Cook work・試験profileと専用Tempを整理し、論理 **10,386,553,515byte** を回収。最終S/G/B、対応source、画像／GPU原本、失敗記録を保持した。共有工具／共有cacheと旧試遊8826には手を加えていない。[整理記録](../artifacts/instant-game-ssgi-mesh-probe-20261023/cleanup.json)。

中断時の申し送り原本は `artifacts/instant-game-ssgi-mesh-probe-20261023/pause-resume-notes.md` と `pause.json` に保存。今回の依頼範囲の主要確認は完了。
