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
## Forward TAA

骨組みでは `ISkeletonPostProcessing.PostSettings` に `new SkeletonPostSettings { TemporalAntialiasing = new() }` を返す。Composer では `c.TemporalAntialiasing("taa", scene.Color)` をつなぎ、`RenderTargetProfile.WindowsForwardTaa` で Compile する。カメラは毎フレーム未 jitter の状態で渡す。
