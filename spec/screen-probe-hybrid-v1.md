# 実SceneのSSR＋Probe反射合成

2026-10-06。[Depth補正とfallback比較](probe-depth-parallax-v1.md)の後続。公開C#で反射の入力・材質応答・重み・fallbackを組み立てる。[実測・残務](../plans/screen-probe-hybrid-progress.md)に確認範囲を記録する。

## 公開合成API

`ScreenReflectionComposition.SpecularWeight(graph, surface, viewDirection)`はBaseColor／Metallic／Roughness／N·Vから、既存Probeのanalytic split-sumと同じ反射応答を返す。viewDirectionはSurfaceからCameraへ向かうWorldDirection。normalとviewは有限・非zeroで正規化する。型付き式はCompute／Fragmentで生成でき、今回のGPU確認はColor／数値Computeで行った。Material Fragmentの使用は別確認である。

SSRの`Radiance`は合成前のScene HDRをhit UVで読んだ値であり、receiverのBRDFはまだ適用していない。Probeの`MaterialSpecularProbe.Radiance`はBRDF適用済みである。SSR側へ同じ応答を一度掛け、既にshadingした反射項同士を交換する。

`ScreenReflectionComposition.BlendShaded(graph, screen, screenShaded, fallbackShaded, requestedWeight)`は`ShaderReflectionBlend(Radiance, ScreenWeight)`を返す。hit時は明示weightを0〜1へclamp、miss時は0。RGBは`lerp(fallbackShaded, screenShaded, ScreenWeight)`。confidenceを暗黙に掛けず、作者が渡す。両RGBはLinearColor、weightはFloat／None。Graph所有権・型・意味を検査し、miss／weight0で隠れる非finite値も既存sticky候補拒否へ接続する。

このAPIはPassやfallbackを自動生成しない。既存の加算helperや既定Pipelineを変更しない。作者はbase／direct／diffuseと反射項を分離してから合成する。Probe込みの最終色へSSRを加算すると同じ反射の交換にならない。

```csharp
var response = ScreenReflectionComposition.SpecularWeight(g, surface, viewToEye);
var reflected = ScreenReflectionComposition.BlendShaded(
    g, ssr, g.Multiply(ssr.Radiance, response), probeShaded,
    ssr.Confidence);
var finalRgb = g.Add(baseRadiance, reflected.Radiance);
```

roughnessを使う応答だけでscreen sampleのGGX convolutionを行ったとは扱わない。高roughness反射のfilter、Temporal、一般材質のbase／specular自動分離は別の能力である。SSR sourceはTone／反射合成前HDRへ接続する。

## 比較用の実Sceneと制作例

`src/Engine.Rendering.PipelineProbe/ScreenProbeHybridChecks.cs`は公開Scene／Material／Deferred／Shader／Compute／Colorから壁、柱、斜め板、色panelと純反射のmetal床を作る。同じSourceから静的Probeを一度Bakeし、4合成×2Cameraへ再利用する。既知metal床はProbe反射だけ、他Surfaceは既知emissionのHDRである。Capture packageは32×32、表示と比較は256×144。SurfaceにLightingRadiance recipeを入れず、Capture側のLightIntensity／Ambientは0へ明示する。床だけをexact uint ObjectId（low／high16）とDepth validityから選び、その他の色を保持する。この制作例を全Materialの自動分離としない。

SSR raw RGB＋confidence、hit UV／distance／flagを公開Bufferへ出し、作者のColor Passで応答・fallbackを合成する。2D screen入力を現在非対応のG-buffer照明ABIへ無理に接続しない。鏡面reflection-onlyという作者の明示条件を使い、source色がその反射項である領域だけを交換する。

|構成|SSRの重み|miss|
|---|---|---|
|Probeのみ|0|Probe|
|SSRのみ|hitなら1|黒（明示fallback）|
|hard hybrid|hitなら1|Probe|
|confidence hybrid|SSR Confidence|Probe|

画面内projectionとCameraからのvisibilityを分け、固定疎ROIを実triangle first-hitでvisible／offscreen／hidden／physical missへ分類する。今回の疎ROIは29点、hiddenは0であり隠れ面の品質を確認したとは扱わない。SSR hitをoracleにしない。Shader契約の合成一致と、理想的な一反射色との誤差を別に記録する。一般材質の方向依存radianceを証明せず、既知emission Sceneに限定する。

通常Drawは画像転送なし。比較時のCapture／Tensor取得、GPU候補検査、所有保存は既存の公開入口を使う。DPV／Graph／Shader製品・Resourceの上限を変更しない。2 Probeの完全保存容量の削減はこの工程の対象外である。

## 発見・実行

Catalogの`screen-space.effects`に`ScreenReflectionComposition.SpecularWeight/BlendShaded`を登録する。実Sceneの最小制作と診断入口は次の公開CLI。

```powershell
eng/engine.ps1 render probe ssr-hybrid --output artifacts/my-ssr-hybrid --shaders artifacts/render-resources/shaders-v1/a
```

GPUを使う代表比較。outputは新directoryにする。短時間・小解像度のGPU／wall／memory観測を1080pや長期60FPSの保証にしない。
