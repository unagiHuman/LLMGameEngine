# 照明付き GLSL 材質と切り抜き影

球は `noise-v1` で色、粗さ、法線を変えます。板は GLSL 頂点プログラムで渡した UV を使い、同じ穴が色パスと方向光の影パスに開きます。地面と球は同じ方向光、Ambient と場面の HDR 環境光を受けます。

```powershell
& "$sdk/new-game.ps1" -Template game-skeleton -Name LitGlsl -OutputDirectory $game
Copy-Item "$sdk/examples/glsl-lit-material/Program.cs","$sdk/examples/scene-environment/StudioHdr.cs" $game
& "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $products
& "$products/LitGlsl.exe" $sdk $capture
```

出力は 512×288 の `wide.ppm`、`near.ppm`、`shadow.ppm` と移動途中の captures です。指定した出力先は新規ディレクトリにします。第三引数に手元の Radiance HDR ファイルを渡せます。

| GLSL の材質変数 | 型と既定値 | Three.js `onBeforeCompile` | three-custom-shader-material |
| --- | --- | --- | --- |
| `materialBaseColor` | `vec3(1)`、線形 RGB | `diffuseColor.rgb` | `csm_DiffuseColor.rgb` |
| `materialOpacity` | `float`、1 | `diffuseColor.a` | `csm_DiffuseColor.a` |
| `materialMetallic` | `float`、0 | `metalnessFactor` | `csm_Metalness` |
| `materialRoughness` | `float`、1 | `roughnessFactor` | `csm_Roughness` |
| `materialWorldNormal` | `vec3`、補間したワールド法線 | `normal` はビュー空間 | `csm_FragNormal` はビュー空間 |
| `materialEmission` | `vec3(0)`、線形 RGB | `totalEmissiveRadiance` | `csm_Emissive` |

`CompileLitMaterial` の戻り値を `BuildSurface` に渡し、HDR Forward の名前付き Material に登録します。代入は `void main()` の中で行います。`vNormal` もワールド空間です。テクスチャの色変換は既存のサンプラーに従います。不透明面の描画結果は alpha 1 で、穴には `if (materialOpacity < 0.5) discard;` のように条件を書きます。

`CompileMaterial` の発光出力にも同じ構文を使えます。その戻り値は `GlslOutputs.Material` で接続します。`discard` は両入口で不透明 Forward の二値 coverage として Cook されます。条件にはメッシュの UV、ワールド位置や法線、リンク済み varying、uniform、明示 LOD の 2D テクスチャを使えます。画面微分、投影依存の入力、頂点・Post・Compute・半透明段階、ヘルパー内の `discard` は診断を返します。照明付きの半透明材質は未対応です。

## 物理材質の出力

名前付き Windows HDR Forward 材質として Cook し、`MaterialBinding` を設定して `Describe` で使う。GLSL でテクスチャを読む場合は、サンプル値を各フィールドに渡す。

~~~csharp
var shader = new RenderShaderBuilder(RenderShaderKind.Material);
var graph = shader.Graph;
var glsl = GlslInputs.Material(graph, graph.Constant(0f));
var paint = shader.BuildSurface("filmPaint", glsl.CompileLitPhysicalMaterial("""
    varying vec2 vUv;
    void main() {
        materialBaseColor = vec3(0.45, 0.035, 0.08);
        materialRoughness = 0.29;
        materialClearcoat = 0.68;
        materialClearcoatRoughness = 0.18;
        materialIridescence = 0.65;
        materialIridescenceThickness = mix(180.0, 420.0, clamp(vUv.x, 0.0, 1.0));
    }
    """));
~~~

`find-api.ps1 -ThreeJs CompileLitPhysicalMaterial` で公開 API を引ける。
