# GLSL の太陽で半透明と光の筋を遮る

Windows Forward の `RenderAuthoringJob.Build` で、`composer.DirectionalCascades` の戻り値を受光材質に結びます。半透明を置くインスタンスは `CastShadow = false`、材質のブレンドは `ForwardMaterialBlend.Premultiplied` にします。GLSL では RGB と alpha を渡し、ブレンド用の乗算はエンジンが行います。

```csharp
// sunMaps is the RenderDirectionalShadow returned by composer.DirectionalCascades.
var material = new RenderShaderBuilder(RenderShaderKind.Material);
var g = material.Graph;
var glsl = GlslInputs.Material(g, g.Constant(0f));
glsl.BindShadow("sunDepth", material.Shadow("sunDepth", sunMaps));
var rgba = glsl.CompileTranslucentMaterial("""
    uniform sampler2DShadow sunDepth;
    void main() {
        float light = shadowVisibility(sunDepth, vWorldPosition);
        gl_FragColor = vec4(vec3(0.06, 0.28, 0.36) * (0.2 + light), 0.55);
    }
    """);
composer.Material("glass", material.BuildSurface("glass", GlslOutputs.TranslucentMaterial(g, rgba)));
var binding = new MaterialProgramBinding("glass",
    shadows: new Dictionary<string, RenderDirectionalShadow> { ["sunDepth"] = sunMaps });
```

`CompileMaterial` と `GlslOutputs.Material` でも同じサンプラーと関数を使えます。通常の PBR `AlphaBlend` は標準 Forward 照明の影を受けます。追加ビューで受光する材質は同じフレームの主ビュー側の影を使います。名前付きサンプラーの可視率を色に掛けるかどうかは GLSL が決めます。

## Color pass

`sun` は `ForwardSceneLighting` に渡した `ForwardLightShadow.DirectionalCascades` の光源 ID です。マップ、投影、選択用の主ビュー深度境界を同じ GPU フレームから読みます。

表面の照り返しやコースティクスを遮る場合は、対象の表面位置で可視率を評価し、その寄与にだけ掛けます。`vWorldPosition` は現在の深度から復元した位置です。水面より下の地形が深度に入っている場合は、実際の水面位置を材質から引き渡すか、水面の材質で評価します。下の光芒例は視線上の別の点 `a` と `b` を使うので、表面とは別の影を描きます。

```glsl
// Use this when the depth at the pixel belongs to the surface that receives the glint.
float visibility = vSurfaceValid ? shadowVisibility(sunDepth, vWorldPosition) : 0.0;
color = vec4(scene + glint * visibility, 1.0);
```

カスケードの `filter` は光源と `ForwardDirectionalShadow` でそろえます。材質やビューで PCF 半径を上書きした場合、Color pass は光源の半径を読みます。単独の `ForwardLightShadow.Directional` で表面と Color pass に同じフィルターを使う場合は、光源の設定に `.WithPostCompatiblePcf()` を追加します。両方が位置だけで補間付きのボックス PCF を評価します。`normalBias` は 0、`filterRadius` は 0〜4 の整数を指定します。

```csharp
var shader = new RenderShaderBuilder();
var graph = shader.Graph;
var post = GlslInputs.Post(graph, graph.Constant(0f),
    graph.Constant(System.Numerics.Vector2.One), shader.Color("source", colorInput));
post.BindShadow("sunDepth", shader.ForwardDirectionalShadow("sunDepth", "sun"));
var lightShaft = post.CompilePost("""
    uniform sampler2DShadow sunDepth;
    uniform sampler2D iChannel0;
    void mainImage(out vec4 color, in vec2 pixel) {
        vec3 ray = vWorldPosition - cameraPosition;
        vec3 a = cameraPosition + ray * 0.4;
        vec3 b = cameraPosition + ray * 0.8;
        float beam = exp(-12.0 * abs(b.x + 0.4 * b.y));
        float lit = 0.5 * (shadowVisibility(sunDepth, a) + shadowVisibility(sunDepth, b));
        vec3 scene = texture(iChannel0, vUv).rgb;
        color = vec4(scene + (vSurfaceValid ? beam * lit : 0.0) * vec3(0.3, 0.24, 0.16), 1.0);
    }
    """);
var output = composer.Color("shaft", colorInput, shader.Build("shafts", GlslOutputs.Color(graph, lightShaft)));
```

`find-api.ps1 -ThreeJs 'God rays'` または `find-api.ps1 -Type ShaderGlslCompiler -Member BindShadow` で検索できます。
