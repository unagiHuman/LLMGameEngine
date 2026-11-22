# GLSL 数値テクスチャの RGBA16F と mip

Windows Vulkan のゲーム側C#で、CPUのテクスチャとGLSLが毎回または入力変更時に書くターゲットを宣言できます。ここでは `ConfigureTargets` の `targets` と `cookPass` を使います。

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// In ConfigureTargets(ColorPipelineBuilder targets, Func<ShaderProgram, PostShaderPackage> cookPass):
var detail = targets.DataTexture("detail", 2, 2,
    [.125f,0,0,1, .875f,0,0,1, .875f,0,0,1, .125f,0,0,1],
    mipFilter: TextureMipFilter.Linear, address: TextureAddress.Repeat,
    format: RenderBufferFormat.Rgba16Float);
var sky = targets.GlslTarget("sky", 128, 64, TextureFilter.Linear, TextureAddress.Clamp,
    mipFilter: TextureMipFilter.Linear, format: RenderBufferFormat.Rgba16Float);

var graph = new ShaderGraphBuilder();
var pass = GlslInputs.Pass(graph);
pass.BindResource("detail", detail.Sampler(graph, "detail"));
var pixels = pass.CompilePass("""
    uniform sampler2D detail;
    void main() {
        float t = textureLod(detail, vUv, vUv.y).r;
        gl_FragColor = vec4(vUv.y * t, vUv.y, 1.0, 1.0);
    }
    """, "sky.glsl");
targets.Compute("bake-sky", cookPass(sky.BuildGlslPass(graph, "bakeSky", pixels)), sky,
    RenderComputeUpdateMode.WhenInputsChange,
    samples: new Dictionary<string, ColorSampleBinding> { ["detail"] = ColorSampleBinding.DataTexture(detail) });
```

材質から読む場合は `targets.MaterialField("sand", "detail", detail, TextureFilter.Linear, TextureAddress.Repeat)` で登録し、材質側の GLSL に `uniform sampler2D detail;` を宣言します。反射には `textureLod(sky, skyUv, roughness * 6.0)` を使えます。Graphとターゲットを同じ C# の処理内で組める場合は `sky.Sampler(graph, "sky")` で結びます。skeleton のように Post や Material を先に Cook する場合は、同じ設定を `graph.StorageBuffer("sky", TextureMipFilter.Linear, halfFloat: true)` で宣言します。宣言同士の一致は plan または material の接続時に検査されます。

幅と高さは半分ずつ切り捨て、最小値を1にします。奇数辺は出力texelが覆う入力面積で加重平均します。数値は線形のまま扱い、half は各段の書き込み時に binary16 に丸めます。明示 LOD は mip の範囲へ clamp します。

材質フラグメントでは `texture(detail, uv)` が隣の画素との UV 差に応じて mip を選びます。vertex や `CompilePass`／`CompilePost` では、段を選ぶ箇所に `textureLod(detail, uv, lod)` を使います。
