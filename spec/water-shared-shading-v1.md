# 水面の同画素Shading共有 v1

2026-10-09。既存の公開ComputePair／Bufferと候補交換を使い、同じ水面Normalの反射・屈折・Colorでの再評価を減らす。実測と残務は[進捗](../plans/water-shading-sharing-progress.md)へ記録する。

## 制作API

`WaterSurfaceAuthoring.BuildAuthoredShared`に`WaterSurfaceShadingFactory`と`reflectionFactory`を渡す。factoryはSignalのbuilderで一度呼ばれ、`ShaderWaterSurfaceShading(Normal, Footprint)`を返す。Normalは同builderの非零WorldNormal、Footprintはworld単位の有限幅 `[0,10000]`。clear／opaque画素でも有限な式を構築する。

```csharp
var water = WaterSurfaceAuthoring.BuildAuthoredShared(
    composer, view, background, "water", appearance,
    (b, position, geometricNormal) =>
        new ShaderWaterSurfaceShading(geometricNormal, b.Graph.Constant(0f)),
    shared => BuildReflection(composer, view, shared),
    signalLifetime: RenderResourceLifetime.FrameTransient,
    backgroundColour: background.Color);
// BuildReflectionの公開Shader内:
var shading = shared.Sample(shader, uv);
// shading.Normal / shading.Footprintを同builderで使用する。
```

実制作例は[Tidal Cove](../assets/showcase/tidal-cove/Pipeline.cs)。IRの存在だけで実GPU制作を完成扱いせず、検査・Inspect・必要時Captureへ接続する。

## 値・資源・更新

- Signalの既存RGBA `(UV.xy, optical path, foam)`とinactive sentinel `(-1,-1,0,0)`を維持する。
- 同dispatchの第二出力はRGBA32F `(unit Normal.xyz, Footprint)`。両出力名は`optical`／`shading`。Render extent・寿命を共有し、書込み先は別資源。
- `WaterSurfaceShadingData.Sample`はNearest／Clamp／LOD0と画素中心への整列で読む。finite・unit長許容 `.001`・Footprint範囲を検査し、格納済みNormalを再正規化しない。
- 作者は**同frame／同View／同じ画素UV**を使う。屈折先・再投影先・別ViewのUVへ流用しない。動的UVの意味まで所有検査が証明するものではない。
- `FrameTransient`は最終consumerまで有効で、Historyではない。追加はRender-size Buffer1つで、1080pでは33,177,600bytes（31.640625MiB）。Pass／Historyは追加しない。既存の256MiB・24Pass・4History・8 Shader resource上限を維持する。
- Timeはfactory内の宣言済みClock UniformをSignalへ更新する。Viewは通常のFrame契約へ接続する。`WithOptions`は旧API同様Signal／Color双方の値更新を返し、原子的なsetterではない。

## Callback依存と互換

`appearance.Normal`とshared factoryは競合として拒否する。factoryの式の他builder所有、不正Normal／Footprint、別ownerの反射Colorは候補を拒否する。

幾何Normalが不要な水膜は`SurfaceCoverageFromPosition(builder, position)`を明示する。既存`SurfaceCoverage(builder, position, geometricNormal)`と同じfinite `[0,1]`検査を使い、両者の同時指定を拒否する。shared Colorが幾何Normalを読むのは旧coverage callbackまたは`GeometricFacing`診断が必要なとき。shading Normalを幾何Normalの代わりとして渡さない。

旧`Build`／`BuildAuthored`のCLR署名とfactoryなしのIRを維持する。新構成は既存numeric-compute-pair-v1／IR／Plan保存契約を使用し、schemaや予算を新設しない。GPU1／GPU2等の実認証範囲は進捗に従う。Materialのworld受光causticsは別位置の評価であり、この画素cacheへ置換しない。

Tidalの`GeometricFacing`は、8 resource枠で実幾何Normalを診断するため旧`BuildAuthored`を明示選択する。これはsampleの診断構成で、shared APIの暗黙fallbackではない。通常の見た目はshared recipeを選び、Source inspectionの`sharedWaterShading`に実選択を記録する。
