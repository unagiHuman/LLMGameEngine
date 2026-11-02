# 公開C#の水面法線・泡と屈折confidence（10.58）

2026-10-08。[Tidal Coveの画質制作順](../plans/tidal-cove-progress.md)の1・2に対応する。実装は `WaterSurfaceAuthoring.BuildAuthored` と `WaterSurfaceAppearance`。既存 `Build` の署名と既定経路は維持し、新しい屈折方式は明示opt-inする。水面は通常の公開Compute＋Colorであり、専用Backend分岐を追加しない。

## 制作契約

`Normal` はworld位置と基底WorldNormalから有限・非zeroのWorldNormalを返す。helperが正規化し、Signalの屈折rayとColorのFresnel／屈折に同じ宣言を使う。反射は作者が同じ関数をreflection Passへ接続する。callbackは別々のbuilder上で宣言されるため、他builderの式を閉じ込めない。geometry、Depth、Motionを変えるAPIではない。air-side判定には元のgeometry法線を使う。

`FoamCoverage` は瞬間的な泡とworld泡の合成後のcoverageを受け、有限の[0,1]を返す。疎密や色への寄与を作者が構成できる。新しい泡生成・移流・乾燥モデルを暗黙に加えない。空／clear画素にもcallbackのIRが存在し、非active画素の法線入力はUnitY。callbackのNaNや不正法線をvisibility／foam=0で隠さず、候補のfinite検査で拒否して旧版を保持する。

```csharp
// viewはmain Surface、opaqueは同Scene・同Viewで水面を除いたLayer。
// declaration関数は必ず渡されたbuilderに所属する式を返す。
var water = WaterSurfaceAuthoring.BuildAuthored(c, view, opaque, "water",
    new WaterSurfaceAppearance {
        Normal = (shader, world, normal) => normal,
        FoamCoverage = (shader, world, normal, coverage) =>
            shader.Graph.Multiply(coverage, shader.Graph.Constant(.7f)),
        RefractionEdgeFadeUv = .02f,
        RefractionRayErrorWorldUnits = .2f,
        RefractionRayErrorRelative = .015f
    }, signalLifetime: RenderResourceLifetime.FrameTransient,
    options: new WaterSurfaceOptions(), reflection: reflectedRadiance);
return water.Color;
```

Tidal Coveの細波はゲーム側のworld/time関数とscreen footprint filterで構成する。時刻UniformをSignal・Color・反射で同じelapsedへ更新する。構造変更は完全候補、値変更は既存typed Uniform setterを使う。`WithOptions` はSignalとColorの両definitionを更新するが、二つのsetter自体はatomicな一括操作ではない。次Draw前に両方を設定する。

## 屈折と限界

同Viewのopaque DepthからSnell rayを有限回探索し、投影されたray方向の距離で次の検索点を選ぶ。Depthのnearest texel中心でworldを復元し、behind-water／projection／monotonic条件を満たす候補だけを有効とする。confidenceは画面端とrayの垂直残差から有効領域内で滑らかに減る。

受理した屈折先と元UVのfallbackは、各々の距離でBeer–Lambertを評価してからradianceを混合する。UVや光路長の補間による架空の接続は作らない。元UVの背景にもbehind-water条件を適用する。Ray errorの許容値は絶対world距離＋相対距離、edge fadeはUV幅である。範囲外は `WATER_SURFACE_APPEARANCE`。

Signal ABIは引き続き `(UV.xy, opticalPath, foamCoverage)`。新Buffer／Historyは追加せず、既存形式・寿命・保存・512KiB等の上限を維持する。Colorは追加の背景Depth bindingを使う。callbackを含むCook製品とparameterはowned保存へ接続する。GPU History画素は保存しない。

screen-space近似のため、画面外の屈折先・遮蔽物の背後・複数層の透過は再現しない。細波の前時刻法線をTemporalへ渡す能力、砕波／遡上、濡れ領域History、変形水面のexit／TIR、causticsは別工程。機能検査passedを一般動画品質や参照映像の達成と区別する。

## 発見と確認

Catalog `pipeline.numeric-buffer` から入口とこの契約を取得する。実装に一致する細波／泡の例は [Tidal Cove Pipeline](../assets/showcase/tidal-cove/Pipeline.cs)。focused commandは `Engine.Rendering.PipelineProbe water-appearance --engine-root ... --shaders ... --output 新規directory`。GPUを使い、有限signal、clear画素のidentity法線、compiler-free cold復元、値更新、NaN候補の旧版保持、通常画像転送0、owner回収を確認する。成功済み全suiteの再実行を要求しない。

## 明示的な Water Signal 実行範囲（PC）

`WaterSurfaceOptions.SignalEvaluation` の既定値 `Eager` は従来の全画素評価と検査を維持する。`WaterSignalEvaluation.Scoped` は Signal の optical body のみを water mask の真の場合に実行し、偽の場合は従来と同じ `(-1,-1,0,0)` を返す。偽の画素では実行されない body 内の途中値・sample・作者 callback の有限性検査は行われない。入力、uniform、mask、共有 shading、fallback と選択結果、および実行された body の検査は維持する。Colour や他 pass の意味は変えない。変更には composition の再構築が必要で、共有 shading または Colour を独自に条件付きとする target policy との併用は `WATER_SIGNAL_SCOPE_INCOMPATIBLE_TARGET_POLICY` で拒否する。

## 水面 callback の画素位置

Signal・Colour の作者 callback は `b.CurrentWaterPixel()` で現在の `Uv` と `Texel` を取得できる。`Texel` は整数値を持つ Float2 の index であり、公開 `LoadBufferTexel` の型に一致する。水面外・頂点等は `WATER_PIXEL_CONTEXT_REQUIRED`、半解像度の Signal／Colour では `WATER_PIXEL_FULL_EXTENT_REQUIRED`。何も呼ばない既存 callback の式は変わらない。

```csharp
FoamCoverageWithVisibility = (b, world, normal, foam, active) => {
    var pixel = b.CurrentWaterPixel();
    var value = b.LoadCurrentWaterPixel("foamByPixel", renderExtentFoamBuffer);
    return b.Graph.Component(value, 0);
};
```

`LoadCurrentWaterPixel` は Compute の raw buffer 用で、`RenderBufferExtent.Render` 以外を `WATER_PIXEL_BUFFER_EXTENT` として拒否する。座標と読んだ値は通常の Compute の検査と同じ有限性検査を通る。Colour の callback は `Uv` と既存の sample API を使えるが、source と目的 pass が同じ render extent であることを作者が宣言する。入力・所有権・範囲・有限性の既存契約と Scoped の実行範囲は変えない。
