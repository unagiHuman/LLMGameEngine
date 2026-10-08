# Roughness対応GGX screen reflection filter v1

2026-10-06。[公開反射recipe](screen-reflection-quality-v1.md)へ、作者が明示選択する局所GGX gatherを追加する。Scene／Shader／Pass／Resourceの標準C#構成を使い、固定Pass列やShader文字列の編集を制作条件にしない。[進捗と計測](../plans/screen-reflection-ggx-progress.md)を参照。

## 制作API

```csharp
var reflection = ScreenReflectionAuthoring.Build(composer, scene, "ssr",
    new ScreenReflectionOptions(128L * 1024 * 1024) {
        GuideStorage = ScreenSurfaceGuideStorage.Image,
        Filter = ScreenReflectionFilterMode.Ggx,
        GgxSamples = 8,                      // 8 / 16、構造変更は候補交換
        GgxSourceDistanceTolerance = .25f,   // 再構築位置と予測位置のWorld距離
        GgxSourceNormalCosine = .8f,
        GgxMaxRadiusPixels = 32,              // 中心hit UVからの画面距離
        Temporal = false                    // filter単独制作。既存Temporalも明示選択可
    });
// reflection.Filtered / Resolvedを通常Color / Computeで読む。
// SpecularWeightは一度だけ掛け、作者が宣言したProbe反射項とBlendShadedで交換する。
```

既定Filterは従来`Bilateral`。`Spatial`、`FilterReflectedSource`、`ShareHitInformation`をtrueにするGGX構成だけを受理する。不適合は`SCREEN_GGX_REQUIRES_SHARED_SOURCE`、sample数は`SCREEN_GGX_SAMPLES`、不正な設定は`SCREEN_GGX_SETTINGS`で拒否する。無視や別方式への暗黙代替はしない。

一般Passの作者は`ReflectionSignalFilter.Ggx`を直接使える。入力はLinear HDRのraw signal／Scene color、同frame roughness、guide、identity、hit record。guideは(deviceDepth, worldNormal.xyz)、identityとhitは[既存のexact record](screen-reflection-hit-sharing-v1.md)。同extent・nearest・同Viewで接続する。6 sampled resourcesで、宣言した所有権／色空間を既存境界で検査する。

`ReflectionSignalFilter.GgxSample`は型付きN、surface-to-eye V、roughnessと明示unit-square sampleからDirection／Weightを返す。独自のPass／資源構成でも同じprimitiveを再利用できる。Native関数はエンジン側の実装であり、作者はShader文字列を書く必要がない。

## Kernelと信頼度

perceptual roughnessから`alpha=max(roughness²,0.0004)`を使う。GGX NDFを固定Hammersleyの8／16点でsampleし、実Vとhalf-vectorから反射方向Lを作る。Smith G1(V)G1(L)とNDF反射PDFにより、Fresnel-freeの重みは`G1(V)G1(L)(V·H)/((N·V)(N·H))`。RGBは受理した重みで正規化し、材質Fresnel／既存split-sum応答をここで二重に掛けない。GGX／Smithの根拠は[pbrtのMicrofacetモデル](https://www.pbr-book.org/4ed/Reflection_Models/Roughness_Using_Microfacet_Theory)。roughnessのalpha写像は本エンジンの選択であり、pbrtの写像との互換を装わない。

中心のSSR hitを通るguide法線の局所平面へ各Lを交差させ、現在Viewへ投影する。新しいvisibility rayはmarchしない。投影前後の有効性、中心hitからのpixel半径、exact source ObjectId、source normal cosine、実Depthから再構築した位置と予測位置の距離を検査する。画面外を先に拒否し、clampした端pixelを新しいhitにしない。

信号のRGBは入射HDR、alphaはconfidence。中心rawがmiss／confidence0ならzero、roughness≤.02ではrawをそのまま保持する。roughness>.02のconfidenceは`rawConfidence × acceptedWeight / allHemisphereWeight`。画面外・ID違い・距離／法線拒否・半径上限を分母から除かず、未解決寄与を作者のProbe fallbackへ残す。拒否後の受理tapだけでconfidenceを再正規化しない。設定、record、roughness、normal／viewのfinite checkpointはsmooth／missでも保持する。

## 変更・保存・費用

`reflection.Passes["filtered"]`に`sourceDistanceTolerance`、`sourceNormalCos`、`maxRadiusPixels`のtyped Parameterを公開する。通常は`reflection.WithGgxSettings(distance, cosine, radius)`で全3値のfinite／範囲を先に検査し、`session.SetParameters(expectedRevision, pass.Id, definition)`へ渡す。Uniform変更は再Cook／native新規確保なし、不正範囲は交換前に拒否する。低水準`Definition.WithParameter`も公開するが、その値setterだけで任意Shader式のGPU有限性や意味範囲を証明したとはしない。sample数・方式変更は通常Jobの候補Cook／Applyを使う。

GGXは共有hitと既存guide／identityを読む。Temporal=falseなら不要な`hit-source` Pass／Bufferを作らない。既存Historyを選んだ場合は現在filtered色からclamp／resolveし、既存source ID／Motion検査を維持する。Kernelに新しいBuffer／Historyは必要ないが、Scene HDR／guide／IDのtap取得と演算は増える。Traceは一度のまま。既存Target、DPV512KiB、Storage256MiB、Deferred256MiB、IR／Binding ABI／Color Plan schemaの上限を拡大しない。

Cook済み製品・現在Parameter・宣言Passは既存owned保存へ含める。Catalog `screen-space.effects`、通常Composition／Pass InspectとGPU timingから出所を取得できる。

```powershell
./eng/engine.ps1 render shader catalog --id screen-space.effects
./eng/engine.ps1 render probe ssr-ggx --probe <saved.spb> --output <new-directory> --shaders <fixed-directory>
```

ゲーム側の最小実行例は[ScreenReflectionGgxChecks.cs](../src/Engine.Rendering.PipelineProbe/ScreenReflectionGgxChecks.cs)。

## 範囲

等方性、単一layer、局所平面のscreen gather近似。GGXの全visibility積分、隠れ面、多層／透過／異方性、画面外ray、新しいReflection Targetを実装したとは扱わない。guideの法線はshading normalなので、normal mapや曲面で局所平面と実形状が異なる。ID／法線／位置検査だけでreceiverからtapまでの遮蔽を証明しない。

固定8／16点はGGXの長いtailを十分積分できない場合がある。半径上限や拒否条件による品質／費用の変化は作者が明示選択する。既存Temporalは中心hitのsource登録を検査し、全footprintの反射点移動・材質／照明変化を自動証明しない。Probeの再Bake／動的GI、実Present・長期60、他Target／LLM制作評価は後続。
