# SSGIの静的Mesh／Probe補完

2026-10-23。`ScreenGiMeshScene` は所有indexed triangle geometryをworldへ一度変換し、二面の最近接交差を取る。最大96三角形。`ScreenGiMesh.FromMesh(ForwardMesh,world,radiance)` で通常Meshを接続できる。ゼロradianceはopaque遮蔽物。radianceは作者が指定するDirect＋Emission等の出射輝度で、材質からの自動評価ではない。退化面・非有限値・範囲外index・容量超過は拒否する。動的変形・alpha・大規模BVHは後続。

```csharp
var scene = new ScreenGiMeshScene([
    ScreenGiMesh.FromMesh(emitterMesh, emitterWorld, new(24,3,.5f)),
    ScreenGiMesh.FromMesh(wallWithOpening, wallWorld, Vector3.Zero)
], new ScreenGiProbe(position, 40, radianceCube));
var options = new ScreenGlobalIlluminationOptions {
    Temporal=true, Motion=true, OffscreenFallback=scene.CreateFallback(builder)
};
```

cosine hemisphereの各rayについて、画面外の最近接三角形からradianceを取得する。Mesh missだけを明示Cube Probeで補う。Probeは球形影響域の中心でweight1、半径で0。Cube方向をworldで保持し、視点回転に追従させない。`Radiance` はray方向をsampleする。既存 `StaticDiffuseProbe.DiffuseCube` は `DiffuseIrradianceOverPi` を明示し、受信normalでsampleしたirradiance/piを画面外かつ非遮蔽のray割合で重み付けする局所近似。capture depth／parallax／複数Probe blend・自動更新は含めない。

`ScreenGiOffscreenFallback` はuniformに加えて最大5個の明示 `RenderAuthoringSample` を所有する。予約3slotは変更できず、既存Builderが所有権・型・feedback・容量を検査する。既存Cube／ComputePair／Plan保存とWeb資源経路を再利用し、API未指定の旧graphを変えない。変更時はappearance revision／History resetを所有者が実行する。

画面内hitを除外し、既存screen confidenceの残りへ補完を加算して受信diffuse responseを一度適用する。frustum内だがscreen traceが失敗したhitの補完、境界の連続性、変形、低rayの品質改善は継続する。

今回の主要確認は新規SDKからsourceなし・別々の空cacheによるCoreCLR／NativeAOT／WASM生成Build、3形式のCPU契約、両Windowsの有限Present／資源回収、実Chromeの近遠・マウス視点移動・Probe切替／復元、GPU timestampと代表画像。CPU oracleでtriangle opening／最近接／二面／所有／入力拒否を確認し、GPUでmesh-only発光、Probeの追加光、遮蔽、Depth／ID／screen signal保持、無効候補保持を確認する。全frame FPSの認証は含めない。

確認済みの範囲・GPU時間・画質残務は[進捗](../plans/instant-game-ssgi-mesh-probe-progress.md)を参照。静的24三角形／8rayの配布例を3 Runtime／実Chromeで確認した。96三角形／32rayは一構成の実Cook確認。低rayの斑点と遠景の帯状ムラは残る。
