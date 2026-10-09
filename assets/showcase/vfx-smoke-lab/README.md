# GPU billboard smoke

`smoke.json`をLive sourceへ指定する。標準C#で有限Emitter、64個のGPU depth sort、Camera-facing quad、4×4 Data atlas、Premultiplied HDRとopaque Depth snapshotを組み立てる。

4秒停止／5秒再開、6秒移動、8秒Kill／8.5秒再開、11秒停止。host3〜3.5秒はparticle clockをpauseし、Cameraは動く。Cameraは軌道移動とrollを行う。

atlasはゲーム側で生成する32pixel tile×16frameのowned Data texture。half-texelのtile境界内で隣接2frameを補間し、ageによるcoverage fadeを使う。soft rangeは同Camera rayに沿う`.15m`。mipは無効。

Live例はpacked粒子stateの2 NumericHistoryとView scopeのSurface／HDR2 Historyを使う。原slot／birth identityと前回成功Cameraから透明Motionを生成し、重なる煙はHistory混合を保守的に拒否する。`ResetViewHistory("camera-cut")`は表示履歴だけを破棄して粒子stateを保持する。通常のRun／Asset／RenderEpoch変更と新ownerはcoldで開始する。

Windows CoreCLR／HDR Forward／GPU1、最大128slot、単一identity transparent Instance。制作・受入範囲は[appearance・透明Temporal契約](../../../spec/vfx-temporal-appearance-v1.md)を参照する。

Live例は`TransparentTemporalHistoryAuthoring.BuildFromImage`で現在の透明MRTを直接読み、透明Temporalを3Passにする。`ENGINE_VFX_SMOKE_DIRECT_LAYER=0`を指定すると旧`Build`の4Passを選ぶ。同じLive製品での比較用で、particle clock、Camera、4History、seed、atlasは両条件で共通。[公開契約と確認範囲](../../../spec/vfx-transparent-layer-direct-v1.md)を参照する。
