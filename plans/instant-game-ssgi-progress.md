# SSGI 初期実装・受入結果

2026-10-23。opaqueの1 bounceのSSGIを実装し、通常の配布SDKへゲーム所有presetとして統合した。半解像度8ray、深度・法線filter／upsample、影付きDirect Diffuse＋Emission、HDR合成とON/OFFを提供する。現在frameから再計算する初期版。仕様は [scene-ssgi-v1](../spec/scene-ssgi-v1.md)、残る段階は [実装計画](ssgi-implementation-plan.md)。

## 配布と実行

- 固定SDK：33 profile／1006 payload、対応する参照snapshot2320 file。manifest SHA256 `d093b28e2b3f2c752566e8c178657d0dbae31429d8c07a7d23abfc926b8fc7fd`。
- 採用SDKは `artifacts/instant-game-ssgi-20261023/consumer-v3/consumer-runtime-ws7-9a4673b7/S`。src／sourcesなし。対応参照snapshotは `accepted-source-audit` に分離して保持。
- SDKの `new-ssgi-game.ps1` でbrowser-surface profileのSSGIゲームを生成する。新preset9 payloadを追加し、旧template303 fileのうち302は同byte。1件はSceneDemoのCamera規約修正。
- 起動：[eng/play-ssgi.ps1](../eng/play-ssgi.ps1)。[ローカル試遊](http://127.0.0.1:8809/)。Webは右drag＋WASD／Q/E、SSGIボタンでON/OFF。Windowsは同scriptへ `-Runtime CoreCLR` または `NativeAOT`、Gで切替。

|対象|結果|
|---|---|
|Sourceなし・個別3空cache／空EM_CACHE|CoreCLR／NativeAOT／実LLVM WASMの各126条件＝Host31＋Scene95。Compile9 file、engine ProjectReference0、engine DLL7。package sourceはSDK内だけ|
|Runtime照合|Host JSON・40byte保存・8192byte PCM同byte。WASM Scene数値差0。LOD途中122byteの保存・復元も既存条件を維持|
|両Windows|各180Present／Camera更新CoreCLR52・NativeAOT45回／移動16frame。通常画像転送0。renderer310/310・presenter23/23・handle9/9|
|Vulkan GI画素|各56,003 signal pixel。追加HDR2,688,687channel／最大.052717086、暗化0。黒Donor0、一定HDR／全レイ平均の誤差0、完全金属のdiffuse GI0。ON/OFFでDepth／ID保持、復帰raw同byte|
|LOD組合せ|5段階、保存／反転／拒否保持。共通11,692pixelのDepth mask不一致0・ID穴0|
|Native PNG|27組中26同byte。従来の戻りCamera補間1組は2,255pixel／最大9階調差。Camera uniform最大5e-6差を原本と比較表へ保持|
|実Chrome|headless／Intel gen-12lp／fallback false、52＋Scene95条件。1032×496の実描画。12,039 signal pixel、追加HDR591,005channel／最大.0506546497、暗化0・一定HDR誤差0。GPU0／audio closed|
|trusted入力|Chrome Input domainのisTrusted経路で10条件。右drag／WASD、後退中Weight.296875の境界越え、5段階、SSGIボタンで実画素変化と完全復帰。終了解放。OS物理deviceは未確認|
|既存CPU回帰|RenderColorFeatures 141条件。従来の投影SSR本体は変更なし|

[受入集計](../artifacts/instant-game-ssgi-20261023/completion.json)、[SDK監査](../artifacts/instant-game-ssgi-20261023/sdk-summary.json)、[画素比較](../artifacts/instant-game-ssgi-20261023/windows/pixel-comparison.json)、[GPU計測](../artifacts/instant-game-ssgi-20261023/performance.json)を保持する。

## 修正と境界

共通Windows Planへ追加Lighting出力・G-buffer guide／添付画像・Color／Computeを接続した。配布Cookは限定2Pass以外を同じ変換へ通し、SSGI専用Backend列を持たない。Scene所有情報・guide／独立影mapの予算も接続した。

既存デモのViewDirectionがView APIと逆だったためSurface→Eyeへ修正した。初回のDonor alpha案はopaqueのalpha=1契約へ修正し、必要な失敗DPV／IRとログを保持した。画素ごとの整数hash回転と幾何半球外の棄却で少数レイの帯状模様を改善し、half中心は整数へroundした寸法からceil-halfを作る。

照明値はNativeの既存atomic batchとWebの同じframeでmain／donorへ更新する。公開 `SetDeferredSceneLights(lights, includeOutputs:true)` と `RenderGBufferLightingDefinition.FromProgram` を追加し、旧1引数APIを維持した。crossfade＋Motionの拒否も維持する。

GPU記録はNativeの1920×1080の描画stage和中央値7.126／7.359ms、p95 14.199／15.505ms。Chromeの1032×496では12測定frameのstage和中央値34.210ms、p95 34.996ms。機器・解像度・計測範囲は異なる。disabled構成との全frame比較、OS合成、全frame60FPSは認証していない。Webの既存256MiB transaction上限は変更せず、通常の容量計算で描画寸法を選ぶ。

## 整理と継続

旧SDK・旧consumer製品・専用Cook／build中間物・試験profileを整理。Tempを含む論理16,485,642,286byteを削除した。採用Source-free SDK／3形式のgame sourceと実行製品、必要な記録／失敗原本、参照snapshotを保持し、共有cacheと他taskは変更していない。

SG2／SG3のsingle-frame最小版とSG7の配布preset／3Runtime受入は完了。SG0のCornell評価拡充、SG1のhalf-resolution Color History、SG4／SG5のtemporal／reactive mask、SG6のHi-Z／全frame比較は継続。薄い面・画面端の漏れ、微細なsampling noise、Object IDを使った幾何近傍の厳密除外、Probe補完も残る。透明・画面外の真のGI／複数bounce／Hardware RT／写実品質は初期版の範囲外。
