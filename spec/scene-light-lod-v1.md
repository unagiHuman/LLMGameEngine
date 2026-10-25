# Scene Light／LOD v1

G7の共通Sceneから既存の照明／トポロジー描画へ接続する。公開API、配布SDKのゲーム例、Sourceなし・空cacheのCoreCLR／NativeAOT／LLVM WASM、実Window／Chromeを今回の対象とする。

`RenderSceneLight` はimmutableな `RenderLight` とSceneGraphから取得したaffine world行列を持ち、Pointの位置、Spotの位置と放射方向、Directionalの方向を解決する。最大16灯。無効化はintensityを0にしてslotを維持する。色／強度／range／coneは既存RenderLight契約を使う。worldの逆行列と有限値を検査する。範囲はworld単位であり、node scaleでrangeは伸縮しない。

`RenderSceneLodGroup(instanceId, meshIds, distances, localCenter)` は1〜8段階の所有定義。境界は正の有限値・厳密昇順、段階数−1個。View eyeとworldへ変換したcenterの距離で選ぶ。境界上は遠い側、doubleの距離二乗で比較する。`RenderSceneLod.Apply(scene, groups)` は全参照とcandidateを検査し、元Sceneを変更せずmesh indexだけ交換する。Object ID・材質・world・shadow flagを維持し、全LOD meshを一度に所有する。自動簡略化、screen-size LOD、hysteresis、crossfade、streaming、別shadow LODは今回の範囲外。

Windowsの `ForwardRenderer.SetDeferredSceneLights` とWebの `drawUpdate(..., lightingUpdates)` は、既存slotのID・type・shadow有無を保持して照明値を更新する。Webは全batchの検査後にuploadし、draw失敗時に前の値を戻す。影を持つ光の方向はCookしたproducerと一致が必要。影カメラの移動や灯slotの追加は明示Cook／Reloadを使う。通常frameでShader Cook・GPU resource生成・画像readbackを行わない。

SDKでは既存 `browser-surface`／schema34を拡張する。同じ9game source／7engine DLL、game所有Cookを維持する。ゲーム例は3灯（Sun／青Point／橙Spot）とsphereの3段階、距離15／25。Webの局所照明／LOD button、WindowsのL／Kで比較し、右drag＋WASD／QEで自由に移動できる。保存は従来Host40byteとcameraの範囲を維持し、全Sceneのcheckpointを意味しない。

確認は生成・3個の空NuGet／CLI cache・空EM_CACHEからのBuild、主要CPU条件、近遠／中間・境界・不正参照保持、実GPUでの照明／LOD画素差と不正照明保持、近遠／mouse camera、終了時資源回収。代表GPU時間／容量を記録し、全frame60FPSや写実品質の認証は行わない。

2026-10-22追記：[stateful hysteresisとLOD履歴の保存復元](scene-lod-hysteresis-v1.md)を追加した。標準browser-surfaceは幅1を利用する。上記の初回実装の限定範囲は当時の記録であり、旧stateless APIの動作は維持する。
