# 公開Temporal AO・SSR — v1限定契約

2026-10-04の継続依頼。既存[AO / SSR](screen-space-effects-v1.md)と[Motion / 数値History](temporal-rendering-v1.md)を公開C#から接続する。実施結果は[進捗](../plans/temporal-screen-space-effects-progress.md)。単一View・不透明rigid geometry・Nearest donorを初回範囲とする。

## Surfaceと履歴の照合

`RenderMotionShader.SurfaceIdentity` / `ShaderGraphBuilder.SampleSurfaceIdentity`は既存Motion bindingから現在R32_UINT ObjectIdを整数のまま読み、Float4 / Noneの`(low16, high16, 0, valid)`へ分割する。両chunkは0〜65535の厳密整数で、floatへuint全体を変換したりNaNのbit patternとして保存しない。背景は0。IR schema11はこの操作がある場合だけ使う。Motionだけのschema10 / source / ABI、Plan8と所有保存の形式を維持する。

`TemporalScreenSpaceEffects.SurfaceGuideRecord(depth, worldNormal)`はFloat4 / Noneの`(deviceDepth, WorldNormal.xyz)`。背景は`(1,0,0,0)`、有効surfaceのNormalはunitを要求する。`Reproject`は現在Guide、前Guide / Identity、Motionと閾値を受け、同じNearest donorの前Depth・World Normal・exact ObjectIdを検査する。Motionの登録世代 / geometry対応も必要。前UV・HistoryAccepted・検査のDecision `(donorUV, accepted, configurationValid)`を返す。

device Depth thresholdは有限で0より大きく1未満、Normal cosine thresholdは有限0〜1。現在Normalと前のWorld Normalを直接照合するため、回転した物体の履歴は保守的に拒否し得る。前poseでNormalを運んだ期待値や変形Motionではない。閾値・非有限Guide等の不正設定はcold時もDecisionのNaNとして出し、DecisionまたはResolve Recordの有限出力検査で候補を拒否する。BoolのHistoryAcceptedだけの可視化を構成validationの代わりにしない。色と数値Computeの所有・型は既存の契約で検査する。

## 効果を別々に蓄積する

|Record / API|契約|
|---|---|
|`AmbientOcclusionRecord`|Float4 / None `(visibility,0,0,surfaceValid)`。visibilityは0〜1、背景は1 / invalid|
|`ReflectionRecord`|linear Float4 `(Radiance.rgb, Confidence)`。confidenceは0〜1、current missは0|
|`ResolveAmbientOcclusion`|Surfaceと前AOのvalidityを検査し、旧visibilityを現在3×3の有効AO近傍へclampしてblend|
|`ResolveReflection`|Surface一致と現在 / 前confidence>0を検査。旧RGBを現在3×3のhit近傍へclampし、RGBとconfidenceを別にblend。current missは即0として旧反射を残さない|

両resolveはRecord、利用するVisibilityまたはRadiance / Confidence、効果ごとのHistoryAcceptedを公開する。weightは有限0〜0.95。無効weightはwarm / coldを問わず候補を拒否する。作者がAOをAmbientだけへ使うか全色へ掛けるか、SSR / IBLの合成・強度・miss代替を宣言する。前の最終色へAOを重ね掛けしない。Guide、Identity、AOのNumericHistoryとSSRのcolor Historyで合計4枠。Storeは作者が明示し、全て同じ完了frameでcommitする。

`ApplyAmbientOcclusion(graph, color, aoRecord, strength)`は保存AOのvisibilityを指定色へ明示乗算し、`AddReflection(graph, color, reflectionRecord, strength)`は保存Radianceにconfidenceとstrengthを掛けて加算する。両方とも現在alphaを保持し、strengthは0〜1。通常の合成で独自Shader文字列を記述する必要はない。Energy-conserving BRDFやAmbientの自動分離を装わない。

近傍の足幅は現在Depthのtexel sizeを使う。以下の制作例は全信号をRender extentへ作り、現在3×3信号texelと一致させる。低解像度の数値入力を作者が明示的にsampleする場合は、その同じnormalized footprintをNearestで読むためtapが重複し得る。History StoreのsourceはRender extentを要求する。

通常制作は`RenderAuthoringJob`からCook / Binding / 所有候補を生成し、値変更・Capture / Inspect・現在値の保存・別Renderer cold復元へ接続する。旧Renderer / warm cacheは候補失敗時に保持する。cut / branch / Tick後退の共通Resetと保持Preview→full非advanceは既存契約を使う。描画GPU結果を権威あるSimulationへ戻さない。

## 標準C#での制作例

Scene / Materialを登録済みの`RenderAuthoringJob.TryApply`のcomposer callbackで使う。jitter / cut / 照明急変のResetはゲーム側が選ぶ。

```csharp
var scene = c.Forward("scene", "world", "view");
var oldGuide = c.Resources.NumericHistory("guide", new(1, 0, 0, 0));
var oldId = c.Resources.NumericHistory("identity");
var oldAo = c.Resources.NumericHistory("ao", new(1, 0, 0, 0));
var oldReflection = c.Resources.History("reflection");
var guideData = c.Resources.StorageBuffer("guide", RenderBufferExtent.Render);
var idData = c.Resources.StorageBuffer("identity", RenderBufferExtent.Render);
var aoData = c.Resources.StorageBuffer("ao-current", RenderBufferExtent.Render);
var filteredAo = c.Resources.StorageBuffer("ao-filtered", RenderBufferExtent.Render);

var guide = new RenderShaderBuilder(RenderShaderKind.Compute);
var guv = guide.Graph.Input<ShaderFloat2>("uv");
c.Compute("guide", guideData, guide.Build("guide",
    TemporalScreenSpaceEffects.SurfaceGuideRecord(guide.Graph,
        guide.Graph.SampleDepth(guide.Depth("depth", scene.Depth), guv),
        guide.Graph.SampleNormal(guide.Normal("normal", scene.Normal), guv))));
var id = new RenderShaderBuilder(RenderShaderKind.Compute);
c.Compute("identity", idData, id.Build("identity",
    RenderMotionShader.SurfaceIdentity(id.Graph, id.Motion("motion", scene.Motion),
        id.Graph.Input<ShaderFloat2>("uv"))));

var ao = new RenderShaderBuilder(RenderShaderKind.Compute);
var auv = ao.Graph.Input<ShaderFloat2>("uv");
var visibility = ScreenSpaceAmbientOcclusion.Visibility(ao.Graph,
    ao.Depth("depth", scene.Depth), ao.Normal("normal", scene.Normal),
    ao.Uniform("radius", .8f).Expression, ao.Uniform("bias", .02f).Expression);
c.Compute("ao-current", aoData, ao.Build("aoCurrent",
    TemporalScreenSpaceEffects.AmbientOcclusionRecord(ao.Graph, visibility,
        ao.Graph.Sample(ao.Buffer("guide", guideData, TextureFilter.Nearest),
            auv, ao.Graph.Constant(0f)))));

var ssr = new RenderShaderBuilder();
var hit = ScreenSpaceReflection.Trace(ssr.Graph,
    ssr.Color("source", scene.Color, TextureFilter.Nearest),
    ssr.Depth("depth", scene.Depth), ssr.Normal("normal", scene.Normal),
    ssr.Roughness("roughness", scene.Roughness),
    ssr.Uniform("distance", 2.4f).Expression,
    ssr.Uniform("thickness", .08f).Expression,
    ssr.Uniform("maxRoughness", .5f).Expression);
var reflectionData = c.Color("reflection-current", scene.Color,
    ssr.Build("reflectionCurrent", TemporalScreenSpaceEffects.ReflectionRecord(ssr.Graph, hit)));

ShaderTemporalSurface Surface(RenderShaderBuilder s, ShaderExpr<ShaderFloat2> uv)
    => TemporalScreenSpaceEffects.Reproject(s.Graph, s.Motion("motion", scene.Motion),
        s.Graph.Sample(s.Buffer("guide", guideData, TextureFilter.Nearest), uv, s.Graph.Constant(0f)),
        s.NumericHistory("oldGuide", oldGuide), s.NumericHistory("oldId", oldId),
        s.Uniform("depthTolerance", .001f).Expression, s.Uniform("normalCos", .9f).Expression);

var a = new RenderShaderBuilder(RenderShaderKind.Compute);
var av = a.Graph.Input<ShaderFloat2>("uv");
var source = a.Buffer("current", aoData, TextureFilter.Nearest);
var aoResult = TemporalScreenSpaceEffects.ResolveAmbientOcclusion(a.Graph,
    a.Graph.Sample(source, av, a.Graph.Constant(0f)), source,
    a.NumericHistory("previous", oldAo), Surface(a, av), a.Uniform("weight", .8f).Expression);
c.Compute("ao-filtered", filteredAo, a.Build("aoFiltered", aoResult.Record));
var r = new RenderShaderBuilder();
var current = r.Graph.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
var reflectionResult = TemporalScreenSpaceEffects.ResolveReflection(r.Graph, current,
    r.Color("current", reflectionData, TextureFilter.Nearest),
    r.History("previous", oldReflection, TextureFilter.Nearest),
    Surface(r, r.Graph.Input<ShaderFloat2>("uv")), r.Uniform("weight", .8f).Expression);
var filteredReflection = c.Color("reflection-filtered", reflectionData,
    r.Build("reflectionFiltered", reflectionResult.Record));
c.Resources.StoreHistory(oldGuide, guideData);
c.Resources.StoreHistory(oldId, idData);
c.Resources.StoreHistory(oldAo, filteredAo);
c.Resources.StoreHistory(oldReflection, filteredReflection);

var composite = new RenderShaderBuilder();
var g = composite.Graph;
var uv = g.Input<ShaderFloat2>("uv");
var color = g.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
var shaded = TemporalScreenSpaceEffects.ApplyAmbientOcclusion(g, color,
    g.Sample(composite.Buffer("ao", filteredAo, TextureFilter.Nearest), uv, g.Constant(0f)),
    composite.Uniform("aoStrength", .6f).Expression);
var output = TemporalScreenSpaceEffects.AddReflection(g, shaded,
    g.Sample(composite.Color("reflection", filteredReflection, TextureFilter.Nearest), uv, g.Constant(0f)),
    composite.Uniform("reflectionStrength", .6f).Expression);
return c.Color("composite", scene.Color, composite.Build("composite", output));
```

探索は`eng/shader.ps1 catalog --id screen-space.effects`。Pass / Shader / View操作 / History sourceはPlan Inspect、current / resolved / Decisionは必要時のTensor Inspectで取得する。確認入口は`eng/verify-temporal-screen-effects.ps1 -OutputDirectory <new> -Gpu`。

## 初回範囲と次の依存

これはSurfaceの再投影による信号平滑化であり、SSR hit位置 / 反射元のMotionを追跡する処理ではない。反射元・照明・roughnessや効果の設定が急変した時は作者がResetする。miss保持、bilinearの全donor検査、Hi-Z / refinement / 空間denoise、variance / exposure / reactive mask、skin・deformer・透明 / 複数View、画面外反射は後続。shader製品1MiB・History4・Pass16・DPV3保存512KiB / 展開8MiBなどの予算は緩めない。動画品質・長期性能 / 安定60FPS、Console / SDK / 1080p共有Present、他Target・LLM制作課題の成功率は実行数値確認とは別に受入する。
