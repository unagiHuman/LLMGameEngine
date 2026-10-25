# G7 Scene Light／距離LOD

2026-10-21。G7のLight／LODを共通Sceneと通常配布SDKへ接続する。[公開契約](../spec/scene-light-lod-v1.md)。今回の記録は `artifacts/instant-game-light-lod-20261021/`。

## 変更

- `RenderSceneLight`：SceneGraphのworldからDirectional／Point／Spotを解決。色・強度・range・coneは既存RenderLightを再利用し、無効灯は強度0でslotを保持する。
- `RenderSceneLodGroup`／`RenderSceneLod.Apply`：登録済みの1〜8meshと昇順距離を所有するCPU選択。Object ID・材質・world・shadow flagは維持し、全参照と候補の検査後に新しいSceneを返す。全LOD meshを一度だけGPUへ所有する。
- Windows `SetDeferredSceneLights` とWeb `drawUpdate` のlighting batch：Shader Cookや新しいGPU resourceなしで既存uniformを更新。不正slot／非有限値／影方向を事前拒否し、Webのdraw失敗時は前の値を戻す。
- 既存 `browser-surface`／schema34・9game source／7engine DLLを拡張。SceneGraphに追従する3灯、sphereの3段階を共通C#で実行する。LOD切替とLight更新をJSの別実装で再現しない。
- Cookしたlight値をC#側のbasisへ渡し、Reload後もその世代の値と実行中のnode変換を合成する。basis JSONの不正入力は以前のbasisを保持する。
- 自己検証では近→中→遠のCamera経路を実際に通り、照明ON／OFF・低LOD／高精細固定・不正lightの比較時はCameraとtickを固定する。

## 配布・確認

通常入口 `eng/engine.ps1 sdk build --output <new>` から `EngineSdk-v3` を出力した。33profile／971payload・878,213,812bytes、AI参照2280file。manifest SHA256は `33f19778ed004c021cff550f153803ed47a6ec0cfd1adf7801d5524e73e58721`。先行2SDKは初期照明位置・basis引継ぎ・連続Camera確認を整える途中の世代で、最終製品とは区別する。

`eng/verify-light-lod-sdk.ps1` はSDK manifestに載ったpayloadだけをcheckout外へコピーし、`src`／`sources` 不在を検査する。ランタイムごとの空NuGet／CLI cacheと空EM_CACHEから生成・Buildし、game Compile9・engine DLL7・engine ProjectReference0とlocal feed出所を確認する。

最終記録は `completion.json`、実行可能な移設先は `consumer/runtime-report.json`。生成時のcheckout外Tempは削除し、配布payloadのS・gameのG・製品Bだけを記録側へ保持した。

|確認|結果|
|---|---|
|Sourceなし／3空NuGet・CLI cache／空EM_CACHE|CoreCLR／NativeAOT／実LLVM WASMを生成・Build・実行。各Host31＋Scene25条件passed。game Compile9／engine DLL7／engine ProjectReference0|
|共通保存・PCM|Host JSON全byte一致。40byte checkpoint・8192byte PCMを含む|
|Scene／Light／LOD数値|3Runtime最大差0。WASMの0／-0表記差80箇所は原本へ保持|
|実Windows|各180Present、近中遠・16移動frame。Camera観測49／42。renderer各231/231、presenter23/23、handle9/9、通常画像転送0|
|固定条件A/B|照明ON／OFF・遠景低LOD／高精細固定の実画素差。ONへ復帰後／不正light後はnear PNGと全byte一致|
|runtime間のGPU記録|PNG14組中13組同byte、JSON等を含む45組中42組同byte。Camera補間途中の1PNGは2602pixel・最大4階調差。対応Camera uniformの最大差約5e-6を保持|
|実Chrome|25条件passed。21地点の近→中→遠経路で全3段階。実4Object ID、影／材質の画素差、DOM mouse回転／WASD、focus・保存／復元・音声・終了を確認。1480×712のPNGを保存|
|実入力|CUAのtrusted pointer2／Space2。発射3→4→保存復元3、音声running・nonzero PCM、終了GPU0／audio closed／cleanup error0|
|Light Reload|Sourceなしの公開JSON CookでPointの位置／色を変更。実Chromeの固定Canvasバッファで追加9条件passed。不正WGSL準備と不正receiptで旧basis／世代／PNG保持、全GPU解放。peak197,018,320bytesで既存256MiB内|
|配布CPU事前検査|light slot／有限値／影方向／collapsed cone／batchの7条件passed。実WASM C ABIでもbasis変更・不正入力保持を確認|
|既存生成互換|旧32template・294file同byte。不正descriptor8件拒否|

主要入口は `eng/verify-light-lod-sdk.ps1`、`eng/verify-light-lod-window.ps1`、`eng/compare-light-lod.cjs`、`eng/compare-light-lod-png.cjs`、`eng/verify-light-value-staging.mjs`、`eng/write-light-reload-check.cjs`。追加Reloadは `browser-light-reload/005-browser-reload.json` が正本。初回のviewport切抜き比較は不一致で判定保留とし、scroll／位置合わせの影響は仮説に留めた。`failures/manual-viewport-comparison.json` に残し、固定tick／CameraのCanvas PNG比較で再確認した。

## 性能と整理

Windowsの既存opt-in GPU timestampは各180標本・先頭10を除き、stage中央値CoreCLR **1.439712ms**／NativeAOT **1.416992ms**。1920×1080、観測native allocation最大223,108,320bytes。Chromeはwarmup4＋12標本でstage sum中央値0.458752ms／p95 0.524288ms、通常logical134,887,988bytes／主要確認peak139,262,516bytes。全frameのCPU／compositor・driver VRAM・60FPSを表さない。`performance.json` と生NDJSONを保持する。

外部Tempは11395file・3,378,158,880論理bytesを削除。さらにSDK試作2世代・専用EM cache・重複Cook staging・obj等9470file／1,959,753,797論理bytesを整理した。合計20865file／5,337,912,677論理bytes。net空き容量の増加量とは区別する。`cleanup.json` とTemp削除記録を残し、最終SDK・Source・game・最新PNG／JSON／NDJSONを保持する。

## 試遊

```powershell
pwsh -File eng/play-light-lod.ps1
pwsh -File eng/play-light-lod.ps1 -Runtime CoreCLR
pwsh -File eng/play-light-lod.ps1 -Runtime NativeAOT
```

Webは近景／遠景、局所照明、LOD／高精細固定のbutton。WindowsはLで局所照明、KでLOD／高精細固定。共通して右dragで視点、WASD／QEで移動する。

## 見た目と範囲

例のsphereは作者が24×12／12×6／6×3、実際には528／120／24三角形の3meshを宣言し、world距離15／25で切り替える。低LODの角張った輪郭と境界の段階的切替はこの例の明示的な挙動であり、滑らかなLOD遷移の品質受理ではない。近中遠とmouse移動の実画像を目視確認し、対象の欠落は見られなかった。近景の細い帯状濃淡も従来から残る。写実品質・全frame60FPSは未受理／未認証。

自動mesh簡略化、hysteresis・crossfade、screen-size選択、streaming、shadow専用LOD、動く影光源／cascade、全template移行・一般透明／motion、watcher／EnC、全game checkpointと残る49カテゴリは後続とする。
