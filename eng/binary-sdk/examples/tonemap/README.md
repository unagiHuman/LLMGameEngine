# Tonemap: ACES, Reinhard and exposure

`TonemapExample.Build()` selects ACES on the direct generic Color plan; its input must already have exposure applied. `ProfileTonemapExample` selects the profile-owned final pass from a `RenderAuthoringComposer` with an explicit exposure. That fixed exposure is saved, is visible through `RenderTargetCompositionJson.Write`, survives profile Recompile, and requires a new candidate to change. It replaces the legacy tone pass and does not apply `RenderPipelineSettings.Exposure`, Contrast or Saturation. Use the original signatures for the existing Reinhard/settings behavior. Both paths output encoded sRGB; a non-linear input, unknown operator or invalid exposure is rejected.

The ACES option is the per-channel pre-exposed fit by [Krzysztof Narkowicz (2016)](https://knarkowicz.wordpress.com/2016/01/06/aces-filmic-tone-mapping-curve/): `saturate(x*(2.51*x+0.03)/(x*(2.43*x+0.59)+0.14))`, followed by sRGB encoding, with negative input clamped to zero. It is an approximation, not full ACES and not a claim of matching three.js. Bright colors can oversaturate.

Cook and inspect the returned plan with the ordinary `VulkanRenderAuthoring`/`RenderAuthoringJob` route; save/load uses the existing shader-plan representation. Search `find-api.ps1 -Type ToneMapOperator` or `-Code TONEMAP_OPERATOR_UNSUPPORTED`, and the `color.tonemap` authoring catalog entry. On failure discard the candidate and retain the accepted plan.
## Forward SSAO

骨組みの `ISkeletonPostProcessing.ConfigurePost` から次のように接続する。PostModule の `BuildShader` が読む `iChannel0` が SSAO 後の HDR 色になる。

```csharp
public SkeletonPostPass ConfigurePost(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker)
    => new(ForwardAmbientOcclusion.Add(colors, cooker, "room-ao", colors.SceneColor,
        new(Radius: .6f, Strength: .8f, Samples: 16, HalfResolution: true)));
```

Composer の場合は `c.AmbientOcclusion("room-ao", scene.Color)` を tone 前に配置する。`VisibilityOnly: true` で可視率を表示し、`Blur: false` でフィルタを外せる。

`Radius` は世界単位での試行点の広がり、`Bias` は受光面の法線方向の最小間隔。試行点を投影した先の線形視深度差で遮蔽を数える。深度差の範囲は `Radius` に比例し、カメラの far clip を変えても範囲は一定。既定のぼかしは 2×2 の回転パターンを 3×3 の重み付き平均でならす。

エンジンの GPU 確認は `eng/verify-forward-ssao.ps1`。室内の接地、開けた床、平面だけの場面を全・半解像度で測り、極小半径で接地の検査が失敗することも確認する。
## Forward TAA

骨組みでは `ISkeletonPostProcessing.PostSettings` に `new SkeletonPostSettings { TemporalAntialiasing = new() }` を返す。Composer では `c.TemporalAntialiasing("taa", scene.Color)` をつなぎ、`RenderTargetProfile.WindowsForwardTaa` で Compile する。カメラは毎フレーム未 jitter の状態で渡す。
## Forward lens effects

骨組みの `ConfigurePost` は次のように HDR 色の接続を返す。必要な効果だけを組み合わせる。

```csharp
public SkeletonPostPass ConfigurePost(ColorPipelineBuilder colors, ShaderDevelopmentCooker cooker)
{
    var hdr = ForwardLensEffects.Bokeh(colors, cooker, "lens", colors.SceneColor, new(Focus: 4f));
    return new(hdr);
}
```

Composer では `c.Bokeh("lens", scene.Color, new(Focus: 4f))`。輪郭線は `ForwardSelectionOutline.Add` または `c.SelectionOutline` に同じ HDR 色を渡し、各フレームに `ForwardSelectionOutline.SelectionView("outline", camera, width, height, selectedIds)` を付ける。追加のビューは同じカメラ、同じ描画解像度で選択した ID だけを描く。脈動を使う場合は作者がそのパスの `pulseTime` を秒単位で更新する。

グレーディングは `ColorLut.Cook(assetPath)` で読み、`ForwardColorLut.Add` または `c.ColorLut` へ渡す。`ColorLutLayout.Volume` と `Stacked2D` を選べる。骨組みの `PostSettings` では `MotionBlur = new()` を指定できる。Composer で TAA と組み合わせる場合は `c.MotionBlur("blur", resolved)` の `resolved` に TAA の出力を使う。

## GLSL display

`AfterToneMap: true` の `SkeletonPostSettings` と `GlslInputs.ScreenPost(graph, displayColor: true)` を使う。最後に `GlslOutputs.Color(graph, rgba, ColorOutputEncoding.DisplaySrgb)` を宣言する。

```glsl
void mainImage(out vec4 result, in vec2 fragCoord) {
    vec2 center = vUv * 2.0 - 1.0;
    float vignette = 1.0 - 0.3 * smoothstep(0.35, 1.4, length(center));
    vec2 separation = center * 0.0015;
    vec4 sampleColor = texture(iChannel0, vUv);
    vec3 chroma = vec3(texture(iChannel0, vUv + separation).r,
        sampleColor.g, texture(iChannel0, vUv - separation).b);
    float grain = fract(sin(dot(fragCoord, vec2(12.9898, 78.233)) + time) * 43758.5453) - 0.5;
    result = vec4(clamp(chroma * vignette + grain * 0.015, 0.0, 1.0), sampleColor.a);
}
```

全景の toon 輪郭を自作する場合は HDR の `ScreenPost` で、隣り合うピクセルの `opaqueViewDepth` と `sceneWorldNormal` を比較する。

```glsl
void mainImage(out vec4 result, in vec2 fragCoord) {
    vec2 next = vUv + vec2(1.0 / resolution.x, 0.0);
    float depthJump = abs(texture(opaqueViewDepth, vUv).r - texture(opaqueViewDepth, next).r);
    float normalJump = length(texture(sceneWorldNormal, vUv).xyz - texture(sceneWorldNormal, next).xyz);
    vec4 color = texture(iChannel0, vUv);
    result = vec4(color.rgb * (1.0 - 0.85 * max(step(0.12, depthJump), step(0.3, normalJump))), color.a);
}
```
