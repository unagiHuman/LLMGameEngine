# SSGIの受信面に沿う空間フィルター

2026-10-24。`ScreenGlobalIlluminationOptions.SurfacePlaneFiltering` を追加した。
既定は `false`。既存のView-depth判定と生成Planは維持し、使用側が明示して切り替える。

```csharp
var gi = ScreenSpaceGlobalIllumination.Compose(builder, "gi", surface, direct, donor,
    new() { SurfacePlaneFiltering = true });
```

通常SDKでは `new-ssgi-surface-filter-game.ps1` が既存browser-surface templateから例を生成する。
ゲーム所有C#／Cook、CoreCLR・NativeAOT・WasmのBuild入口は従来と同じ。
新しいprofile／IR schema／backend専用shaderは追加しない。

半解像度3×3 spatialと全解像度resolveの両方で、隣接guideの受信面からの距離
`abs(dot(neighborWorld - centerWorld, geometricNormal))` を `SpatialDepthTolerance` と比較する。
斜めに映った同じ床のView Z差が大きくても、面上の隣接サンプルを受け入れられる。
幾何法線は既存のDepthから、各軸の近い側の有効な片側差分で復元する。
退化時のfallbackは既存のshading normal。bounds・有効surface・shading normal cosineの検査も維持する。

`SpatialDepthTolerance` の単位はworld距離。新方式では受信面法線方向、従来方式ではView Z方向の距離となる。
同じ9tapと有効weightの和で正規化するため、定数の有効signalを保存する。
背景／全weightゼロはゼロ、画像外tapは拒否する。明示half代表pixel／奇数extentの規約は従来どおり。
追加buffer／pass／Historyはない。面法線の復元に追加Depth読み取りを使う。

レイの方向・ray数・歩幅・Hi-Z／区間skip・donor・画面外推定・diffuse応答・保存形式は変更しない。
時間蓄積のexact ID／法線・Depth棄却、Motion／reactive／LOD処理も維持する。
この空間フィルター自体はIDを使わず、近接する同じ向きの別面を完全に分離するものではない。
透明面、変形、深度境界の一般品質、Cornell等の物理的な参照画像評価は継続課題。

実行条件・画像・比較値・終了時の資源回収は
[進捗](../plans/instant-game-ssgi-surface-filter-progress.md)を参照する。
