# 一般Shaderの型付きShadowと影付きFog v1

2026-10-05。一般Color／数値Computeから既存のDirectional Shadowを読む公開契約。実測・主要経路の確認結果は進捗へ分ける。

同じMap構成のProjection／Cascade値は[Shadow現在値更新](shadow-projection-values-v1.md)で明示的に変更できる。Fog／Color／Material／Deferredは受理した同じ現在値を読み、構造変更は候補交換へ進む。以下の投影変更を候補交換とした記述は初回実装の範囲として読む。

`RenderShaderBuilder.Shadow(name, shadow)`／`ColorSampleBinding.Shadow(shadow)`は、Materialで使う型付きShadowを一般Compute Stageへ接続する。`Graph.ShadowVisibility(resource, worldPosition)`へWorldPositionを渡す。1灯・単一Mapまたは1〜4 Cascade、既存Nearest／3×3 PCF、距離split／blend／bias／outsideの意味を共有する。旧Materialの製品とABIは維持する。新しいComputeのABI／IR schema17を使用し、packed Buffer ABIとBuffer Guideの併用も明示して検査する。

作者は公開Composerで同じSceneへShadow producerを宣言する。Idだけで接続を推測せず、Scene／宣言の内容hashとproducerを検査する。ForwardはMaterialがShadowを読まない構成でも宣言したMapを生成できる。DeferredではLightingが所有する同じ宣言のMap／metadataを再利用し、汎用Pass用の重複Mapを作らない。異なる投影を同じIdへ接続しない。

Pass Graphは実際に読んだ全Cascadeとproducerの依存を公開する。MapのDepth書込からCompute sampled読込への同期、必要時Captureの後の読込状態を管理する。Inspectと保存は宣言hashを含み、ColorPlan schema13へ完全なShadow宣言を保存する。owned製品の現在Uniform・Bindingを閉じて保存し、元CookディレクトリやCompilerなしでcold復元する。GPU pixelsは保存しない。既存Storage・Profile・DPV／wire上限は緩めない。

Fogは既存`VolumeFogAuthoring.Build`の公開medium callbackで組み立てる。各積分点のWorldPositionでVisibilityを読み、作者が散乱radianceへ掛ける。密度・extinction・Depth clip・8／16 midpoint積分は既存契約のまま。専用のFog Shader文字列や固定内部Passは追加しない。density／radianceの現在値更新は再Cook・GPU資源新規作成を要求せず、投影・Cascade構造の変更は候補交換で扱う。候補失敗時は旧Renderer／Revision／warm Historyを保持する。

以下の`shadow`は同じComposerで同じSceneへ宣言したhandle、`scene`はForward／Deferredの同View出力である。

```csharp
var fog = VolumeFogAuthoring.Build(compose, scene, "fog", new() { Steps = 16 }, shader =>
{
    var map = shader.Shadow("sunDepth", shadow);
    var density = shader.Uniform("density", 0.04f);
    var radiance = VolumeFogShader.LinearRadiance(shader.Graph,
        shader.Uniform("radiance", new Vector3(0.3f, 0.4f, 0.5f)).Expression);
    return point => new(density.Expression, shader.Graph.Scale(radiance,
        shader.Graph.ShadowVisibility(map, point.WorldPosition)));
});
```

生成する汎用Visibility／Cascade helperだけにSlangの[`noinline`属性](https://docs.shader-slang.org/en/latest/external/core-module-reference/attributes/noinline.html)を指定し、積分点ごとの共通処理の展開を抑える。旧Materialのsource／ABI、固定Compilerと`-O2`、Map／PCF／step数は変えない。製品ごとの上限と全体保存上限を維持するためのCook側の実装であり、品質を下げるfallbackではない。

制作例は`src/Engine.Rendering.PipelineProbe/ShadowFogChecks.cs`。主要確認は一般Color／Computeの生成・Reflection・所有・Stage／producer拒否、実Mapからの8／16 step独立参照、透過の不変・散乱の減少、Forward／Deferredの再利用、現在値変更、閉じた保存・別PID cold復元、失敗時保持とGPU資源回収。通常画像readback／CPU画像転送は追加しない。

これはshadowed single scatteringの入口である。Shadow付きProbe Capture、Projectionの無再確保更新、froxel／temporal Fog／多重散乱／一般品質、Console新構成統合、長期安定60FPS、他Targetは別工程として残る。
