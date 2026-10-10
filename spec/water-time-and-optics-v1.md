# 水膜・appearance Temporal・Q4光学の公開C#契約

2026-10-08。[作業結果](../plans/water-time-and-optics-progress.md)／[品質ロードマップ](../plans/ocean-reference-quality-roadmap.md)。標準C#からShader／Pass／Resource／Historyを構成し、Sample固有Backend分岐は追加しない。

## 水膜と時間方向

`WaterFilmAuthoring.Surface`は同world X/Zの水位・水位勾配・地形高・地形勾配から、render-onlyの高さと解析勾配を返す。厚さt=max(water-ground,0)、w=smoothstep(0,TransitionThickness,t)として高さはground-DrySeparation+w*(t+DrySeparation)。その解析勾配も同時に宣言する。dryでは同じ地形より下、厚い水では元の水面となり、15mmの旧二値分岐を使わない。数値高さの絶対値1000000／勾配各成分10000以内、有限値を明示検査する。浮動小数点のため、巨大world座標で微小な水膜の精度を保証しない。

`Coverage`は実Geometry高さと同terrainからsmoothstep(0,CoverageThickness,water-ground)を返す。`WaterSurfaceAppearance.SurfaceCoverage`へ接続し、active水画素だけ完全な水radianceと同UV背景を混合する。opaque／clear／構造診断の選択は変えない。callbackはfinite[0,1]、同builderのFloat／None。visibilityで不正値を隠さない。Depthを透明にする契約ではなく、格子による水際の輪郭を完全に解決する機能ではない。

```csharp
TemporalSurfaceHistoryAuthoring.Build(composer, view, current, "temporal", motion,
    new() { HistoryWeight=.56f }, appearanceConfidence: (shader,a) =>
        TemporalAppearanceAuthoring.ColorConfidence(shader,a.CurrentColor,a.PreviousColor,
            new() { AbsoluteColorTolerance=.035f,RelativeColorTolerance=.2f,RejectionMultiplier=3 }));
```

callbackは幾何／ID／Depth／Normalが受理したnearest HDR donorへ掛けるconfidence。旧RGBはprevious resolved HDRであり、旧raw泡／反射や前粒子位置ではない。`ColorConfidence`はRGB差を絶対＋相対許容で正規化し、滑らかに1→0を返す。`ReactiveConfidence`は明示finite[0,1]のreactiveを1-reactiveへ変換。confidenceは既存HistoryWeightを減らすだけで、幾何不一致を再受理しない。背景／coldでもcallbackは評価され、座標を読む作者は安全な入力を構成する。追加Pass／Historyはない。既存null callbackは旧宣言を保持する。

## 同Viewの水面とScene反射

`WaterSceneReflectionAuthoring.Trace`は同View main receiverと、その正確に登録されたwater除外Layer donorを使う。作者はshading WorldNormal、数値roughness、距離／厚み／step／refinement予算を指定する。既存のReflection Passへ式として融合でき、追加Pass／Historyはない。別owner／別View／未登録Layerは拒否する。

```csharp
var hit=WaterSceneReflectionAuthoring.Trace(shader,view,background,
    receiver,waterEligible,shadingNormal,roughness,
    new(){Steps=16,RefinementSteps=4,MaximumDistance=36,Thickness=.18f});
var hybrid=WaterSceneReflectionAuthoring.BlendIncident(shader,hit,skyAndCloudIncident);
// hybrid.Radianceを既存reflection passへ。Water側はIncidentRadianceとしてFresnelを一回適用する。
```

world距離の有限stepと、Depthを再sampleするbinary crossing refinementを行う。missは0confidence、粗さ・距離・画面端でconfidenceを減らし、作者の環境radianceへ混合する。全pixel走査、画面外geometry、遮蔽物裏側、GGX方向積分を完成するものではない。SSRのhitは現在donorの可視面に限る。`ScreenSpaceReflectionProjected.Trace`にも明示receiver／donor overloadを追加し、旧same-source入口を維持する。

## 屈折の同じ方向

水Surfaceのaccepted探索は以前から作者NormalでSnell方向を作る。新`RefractedFallbackOpticalPath`は同shadingNormalと、同じRefractionStrength-blended normalized Snell方向をcallbackへ渡す。finite[0,max]のpathを返し、旧`FallbackOpticalPath`との同時指定を拒否する。nullは旧Graphを維持する。

Tidal Coveはflat-up seedをこの方向のY成分へ変更する。地形のlocal高さからの垂直path proxyであり、terrain ray intersectionや画面外の完全光路ではない。accepted／fallback radianceを各々のBeer–Lambert光路で合成する既存契約を維持する。

## 同波・Sun・地形のcaustics

`WaterCausticsAuthoring.SampleEnhancement`は同波height／slope／Hessian、receiver WorldPosition／unit WorldNormal、unit Sun WorldDirection、finite[0,1] visibility、world footprintから、Snell方向の微分とreceiver局所平面の照射面Jacobianを評価する。finite太陽角・footprint／濁り／水深で減衰し、flat／陸／夜／深度外／visibility0を0、増分をMaximumEnhancement以内とする。`SampleHeightPatch`は同height callback6回から中央差分slopeとHessianを宣言する。軸の混合差分はforwardで、spacingはsource格子に合わせる。CPUの独立double `Evaluate`／`EvaluateHeightPatch`を診断に使える。

9 Native、height patch併用は11 Native。Material／Color／Computeで使え、追加Pass／Resource／Historyはない。作者は増分を同Sunの直接照度へ掛け、Sky全体や材質色を無条件に増幅しない。Tidal Coveは既存FFTの最終column fieldをMaterialの明示numeric bindingに追加し、同Sun geometry Shadow、world derivative footprint、砂のalbedo×solar/πで増分をEmissionとして一回だけDeferredへ渡す。地形normal／domainは同Sceneの受光面を使い、正の地形高はfadeで消す。

これはoffshoreの同XZ局所集光近似。実照射位置の逆写像／ray-splat／光束保存／太陽disk積分、水平choppyの完全写像、沿岸run-upの屈折集光を解いていない。変形水面exit・全反射・一般水中横断はQ5として残す。

`RenderAuthoringComposer.DirectionalShadow(immutableDeclaration)`はScene Materialと同View lightingが同じ宣言を共有する入口。等価な別instanceのbindingは既存exact所有検査で拒否し、数・容量・Scene／Light検査を緩めない。

Deferred MaterialのShadowは[同frame G-buffer契約](deferred-gbuffer-v1.md#同frameのmaterial-shadow1063)を使う。Materialがmapを所有し、Lighting／追加出力／Layerはimage／viewと完了receiptを共有する。借用者の実Shadow drawは0。geometryのGPU query区間へShadow描画を含め、後のLightingで同じShadow時間を再計上しない。

## 発見と検証

Catalog `pipeline.numeric-buffer`とTidal Coveの[Pipeline](../assets/showcase/tidal-cove/Pipeline.cs)／[CausticsRecipe](../assets/showcase/tidal-cove/CausticsRecipe.cs)が公開の制作例。focused commandsは`water-time-quality-api/gpu`、`water-scene-optics-api/gpu`、`water-caustics-api/gpu`。GPU commandは`--output 新規dir --engine-root checkout --shaders 固定dir`を使う。通常画像転送0と必要時のdiagnostic readbackを分離し、確認結果は進捗へ記録する。4History、96 Graph resource／48 pass、24Extended Color pass、数値256MiB／既存512KiB保存上限は維持する。
