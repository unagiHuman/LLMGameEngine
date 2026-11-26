# 公開View座標・AO・SSR — v1限定契約

2026-10-04。標準C#制作ロードマップS5の初回範囲。現在のDepth / World Normal / Roughness / linear HDR Colorを読み、公開Shader式で遮蔽と反射を構成する。対象はWindows Vulkanの単一View。結果、確認範囲と残務は[進捗](../plans/screen-space-effects-progress.md)へ記録する。

便利APIは既存の型付きShader / Pass / Resource / 制作Jobの上に置く。作者がPassの順序、効果の利用先、強度、合成を選ぶ。固定Sample分岐、専用の隠れたPass、GPU結果からSimulationへの入力は追加しない。

## 任意UVの位置復元と投影

|入口|入力と結果|
|---|---|
|`RenderViewShader.Reconstruct(graph, uv, deviceDepth)`|Float2/None UVとFloat/NoneのVulkan device Depth。WorldPosition、ViewDepth、CameraDistance、Validを返す|
|`RenderViewShader.Project(graph, worldPosition)`|Float3/WorldPositionを現在のViewへ投影。Uv、DeviceDepth、Validを返す|
|`RenderViewShader.TexelUv(graph, uv)`|現在Depth extentのNearest / Clampで選ぶtexel中心UV。任意extentのComputeからも同じDepth座標へ接続|
|`RenderViewShader.Eye(graph)`|現在Camera Eye、Float3/WorldPosition|
|`RenderViewShader.IncidentDirection(graph, worldPosition)`|PerspectiveはEyeからSurfaceへ、Orthographicは一定View Forward。Float3/WorldDirection|

row-vectorと現在のVulkan UV / device Depthを使う。ReconstructはUVをClampせず復元する。Depthは`0 <= depth < 1`が有効、背景の1は無効で、安全な0と`Valid=false`を返す。Projectは有限でも画面外、Cameraの背面、無効Depth、極小/負homogeneous Wでは安全な0とfalseを返す。UV境界0と1は投影域に含め、実際のNearest sampleは端texelへClampする。非有限な入力は無効な候補として拒否する。

Depthを任意UVでNearest samplingした場合は、**sampleに使ったUVをTexelUvへ通してから復元する**。投影した任意UVをそのままNearest Depthの位置と解釈すると、texel中心との差が出る。TexelUvのClampとProjectの画面内判定は別であり、画面外にClampされた端の値をhitとして採用しない。

Camera操作はColor / 数値Computeのみ。Material / Postでは具体的に拒否する。新IRはschema9、ColorPlanはschema7。新View ABIだけ44floatを使用し、inverse VP、Eye、Forward、Depth extent、元VP、Orthographicを持つ。旧pixel Viewの24float / ABI / 生成sourceと旧schemaを保持する。Camera値は毎frameの所有Frameから供給し、Pipeline保存へScene / Cameraを含めない。

## 公開AO式

`ScreenSpaceAmbientOcclusion.Visibility(graph, depthResource, normalResource, radius, bias, samples=16)`はFloat/Noneのvisibilityを返す。1は遮蔽なし、0は完全遮蔽を表す。radiusとbiasはworld単位で、有限の`radius > 0`、`0 <= bias < radius`が必要。samplesは8〜32でShader構造の一部。radius / biasは型付きParameterにできる。

固定golden-angleのhemisphere kernelをWorld Normal基底へ向け、sphere内の複数距離でprojectする。実際のNearest Depthからneighbor位置を復元し、normal方向の差、距離範囲、probeとsampleのDepthを用いて寄与を蓄積する。背景や画面外は寄与0。乱数StateやHistoryはない。GTAO全機能やray-traced AOの実装ではない。

`Apply(graph, linearColor, visibility, strength)`はRGBへ`1-strength+strength*visibility`を掛け、alphaを保持する。strengthは有限の0〜1。**これは全色への明示的な乗算**で、最終色からAmbientだけを自動分離するものではない。作者がAmbient式を持つ場合はvisibilityをその項にだけ利用できる。

## 公開SSR式

`ScreenSpaceReflection.Trace(graph, color, depth, normal, roughness, maxDistance, thickness, maxRoughness, steps=32)`は`ShaderScreenReflection`を返す。

- `Radiance`: 現在のsource Colorをhit UVで読むlinear HDR RGB。missは0。
- `Hit`: 現在の固定stepでhitを得たか。
- `HitUv` / `HitDistance`: 最初に採用したhitの投影UVとworld ray距離。missは0。
- `Confidence`: roughness、画面端、距離による0〜1のweight。hitでもweight0はあり得る。

maxDistance / thicknessはworld単位。有限の`maxDistance > 0`、`0 < thickness < maxDistance`、`0 < maxRoughness <= 1`が必要。stepsは8〜64でShader構造の一部。World Normalで入射方向を反射し、normal方向の小offsetを持つoriginからworld一定stepでmarchする。PerspectiveとOrthographicの入射方向を区別する。

画面内で有効なSurfaceを読み、rayとSurfaceのViewDepth差が0〜thickness、originからの前進距離が`2*thickness`より大きい最初の候補を採用する。roughnessがmaxRoughness以上の面はhitを採用しない。固定stepのため薄い面や途中の交差を見落とし得る。画面外、他の物体に隠れた面、sourceに描かれていない物体は取得できない。hitがない場合に他方式へ暗黙に置換しない。

`Add(graph, color, reflection, strength)`はconfidenceとstrengthを掛けたRadianceをRGBへ明示加算し、alphaを保持する。strengthは有限の0〜1。作者が別の合成を選ぶ場合は各出力を直接使える。最終色に対する加算は、Metallic / Fresnel / Diffuseと環境反射を分離したenergy-conserving Material responseではない。既存IBLを使う場合の交換・重み・miss処理も作者が宣言する。

## 標準C#から組み立てる例

既存のScene Frame、`RenderAuthoringJob`、Session、settings / effectsを使う例。GeometryとMaterialはゲーム側で通常の公開Scene APIから作る。

```csharp
var applied = job.TryApply(session, session.Revision, frame, "world",
    settings, effects, composer =>
{
    var scene = composer.Forward("geometry", "world", "view");
    var shader = new RenderShaderBuilder();
    var graph = shader.Graph;
    var depth = shader.Depth("sceneDepth", scene.Depth);
    var normal = shader.Normal("sceneNormal", scene.Normal);
    var roughness = shader.Roughness("sceneRoughness", scene.Roughness);
    var colorSource = shader.Color("unreflected", scene.Color);
    var color = graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);

    var radius = shader.Uniform("aoRadius", .6f);
    var bias = shader.Uniform("aoBias", .02f);
    var ao = ScreenSpaceAmbientOcclusion.Visibility(graph, depth, normal,
        radius.Expression, bias.Expression, samples: 16);
    var shaded = ScreenSpaceAmbientOcclusion.Apply(graph, color, ao,
        shader.Uniform("aoStrength", .7f).Expression);

    var reflection = ScreenSpaceReflection.Trace(graph, colorSource,
        depth, normal, roughness, shader.Uniform("maxDistance", 4f).Expression,
        shader.Uniform("thickness", .1f).Expression,
        shader.Uniform("maxRoughness", .5f).Expression, steps: 32);
    var result = ScreenSpaceReflection.Add(graph, shaded, reflection,
        shader.Uniform("reflectionStrength", .3f).Expression);
    return composer.Color("surfaceEffects", scene.Color,
        shader.Build("surfaceEffects", result));
}, RenderTargetProfile.WindowsLight);

if (!applied.Applied)
    throw new InvalidOperationException(applied.Diagnostics[0].Code);
File.WriteAllBytes(savePath, job.SaveCurrent(session));
```

AO / SSRを別Computeへ出し、公開Buffer / Copy / Color Passへ接続する構成も使える。IRやCook製品・名前辞書を通常制作で手作業管理する必要はない。同じShader意図のParameter値は`WithParameter`と`session.SetParameters`で更新でき、構造変更は新候補として反映する。無効な値領域のGPU評価は候補反映の境界で行う。SetParameters自体を任意式の実GPU検査と扱わない。

生成Shaderの1MiB製品上限、PlanのPass / Resource / Uniform上限、DPV3の保存512KiB / 展開8MiB等を維持する。samples / stepsの上限は全効果を最大設定で同時にCookできる保証ではなく、製品やGraph予算を超えた組合せは具体的に拒否する。

## 発見・診断・残務

`eng/shader.ps1 catalog --id screen-space.effects`から入力、Stage、上限、例へ辿れる。公開Plan Inspectは各PassのView操作とUniform float数、Surface reads、資源・Shader製品を示す。GPU Capture / Tensor取得は必要時に行い、通常Drawは画像readbackを要求しない。失敗候補では旧Renderer / Revision / 表示を保持し、候補資源を回収する。

Hi-Z、binary refinement、denoise、blur、Temporal / Motion / 再投影、複数View、offscreen / ray-traced反射、GI、一般BSDF合成は後続。今回の構成のConsole / SDK / 1080p共有Present、安定60FPS、他Target実機、LLM制作効果は別の確認範囲である。
## Forward SSAO の接続

`ForwardAmbientOcclusion.Add` と `RenderAuthoringComposer.AmbientOcclusion` は、同じ深度・world 法線から可視率を作り、HDR 色全体に適用する。半解像度設定では可視率バッファだけを縮小する。任意の blur は中心と上下左右を平均する。可視率表示と他のシェーディングを組み合わせるときは既存の `ScreenSpaceAmbientOcclusion.Visibility` も利用できる。サンプル数は 8～32。GTAO の指定は `FORWARD_GTAO_UNSUPPORTED`。
