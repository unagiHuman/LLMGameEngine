# 公開Shader Sampling / Binding v1

2026-10-04、「次をよろしく」に対応する[描画構築API](render-composition-v1.md)の次の基礎。実装・実測の結果は[進捗](../plans/shader-sampling-progress.md)へ分離する。

## 今回の契約

ゲーム側の型付きCompute Shaderから、所有RGBA8 Texture2D、同じフレームで先行する色PassのRGBA32 buffer、同フレームのdevice depthを名前で参照する。一般Buffer、書込Image、History、Cube、Volume、時間方向・複数queueは今回の範囲外。

- `ShaderGraphBuilder.Texture2D/ColorBuffer/Depth2D`で資源を宣言する。`Sample(handle, uv, lod)`はfloat4、`SampleDepth(handle, uv)`はfloat。UVは正規化座標、Depthはdevice値0..1で距離ではない。Computeのみ、最大8宣言。宣言した未使用資源もBindingを要求する。
- Textureの`LinearColor`はsRGB画像をGPUで一度decode、`None`はUNORM Data。Alphaはdecodeしない。ColorBufferの意味はproducerに一致させ、sRGBを再decodeしない。現在の色演算制約を維持する。
- TextureのFilter/Addressは所有Texture2DAssetから、ColorBufferはBindingから指定。nearest/linear、clamp/repeat、TextureのMipを手動Loadで実装する。nearest LODは四捨五入、linearは2 Mip補間。ColorBufferは1 Mip、DepthはLOD0・nearest・clamp固定。Texture/ColorBufferの有限LODは有効Mipへclampする。
- UV/LODの非有限値を整数indexへ変換しない。GPU helperはfloatのbitから有限性を調べ、異常をinvocation内のprivate flagへ記録して安全な値で戻る。Sampling ShaderのDivideはゼロ/非有限のoperandを先に検査する。最後にbinding2のuint bufferへNaN literal bitsを書き、候補検証はそのPassを拒否して旧版を維持する。論理データは従来通りRGBA32 floatで、通常出力もasuintによる同じbits。極端な有限UVも先にclamp/repeat処理する。CPU評価は非有限値を明示拒否する。一般演算やNative式のIEEE NaN/Inf伝播保証を追加したものではない。
- 旧資源なしIR schema1/2とABIを維持。SamplingはIR schema3、`engine-sampled-color-64-v1`。resourceはNameのOrdinal順、numeric Uniformの後ろに16float/資源のimmutable metadataを置く。Uniform更新はそのprefixのみ。
- Passごとにdescriptor layoutを所有する。base0..4の後、5以降に宣言順でSampledImageまたはStorageBufferを置く。実Deviceのdescriptor限界を検査する。
- Texture全Mipのupload完了後にtransfer→compute可視性を確保する。中間色のproducer→consumer、Depthのattachment→computeを実Graph/barrierに含める。通常GPU chainにreadbackを足さない。
- Repeatのbilinear tapは、UVを正規化した後の`-1..extent`に対して1回の加減算でwrapする。負operandの整数剰余は使わない。[VulkanのSPIR-V仕様](https://docs.vulkan.org/spec/latest/appendices/spirvenv.html#_precision_and_operation_of_spir_v_instructions)ではmaintenance8未有効の負OpSRem/OpSModは未定義であり、後からextentを足しても保証できない。
- 最大16色Pass、14 distinct Texture（Neural/診断を含む既存Graph64資源予算を予約）。Planは不変、返却Inspectはコピー。GPUの寿命はRenderer所有でFence後に回収する。

## ゲーム側の制作例

```csharp
var shader = new ShaderGraphBuilder();
var uv = shader.Input<ShaderFloat2>("uv");
var offset = shader.Uniform<ShaderFloat2>("offset");
var scene = shader.ColorBuffer("sceneImage");
var lut = shader.Texture2D("overlay");
var shifted = shader.Sample(scene, shader.Add(uv, offset), shader.Constant(0f));
var image = shader.Sample(lut, uv, shader.Constant(0f));
var program = shader.Build("customEffect", shader.Lerp(shifted, image, shader.Constant(.3f)));
File.WriteAllText("effect.ir.json", program.CanonicalJson);
// eng/engine.ps1 shader color build --graph effect.ir.json --output cooked --engine-root <engine>
var cooked = PostShaderPackage.Load("cooked/package.json");
var pipeline = new ColorPipelineBuilder();
var pass = pipeline.Shader("shift-overlay", pipeline.SceneColor, cooked,
    new Dictionary<string,float[]> { ["offset"] = [.01f, 0f] },
    samples: new Dictionary<string,ColorSampleBinding> {
        ["sceneImage"] = ColorSampleBinding.Color(pipeline.SceneColor),
        ["overlay"] = ColorSampleBinding.TextureFile("overlay.ftx2")
    });
var plan = pipeline.Build(pipeline.ToneMap("encode", pass));
```

`ColorSampleBinding.Texture(asset)`は不変Assetを直接所有参照してC#実行できる。制作Manifestへ書く際は`TextureFile`の出所参照が必要で、欠落時は`COLOR_SAMPLE_TEXTURE_REFERENCE_REQUIRED`を返す。

## Manifest・発見

資源なしColorPlan JSON schema1を維持。Sampling Planはschema2の`samples`へ、IR名→kind、Texture path/content hash、Color source/filter/address、Depth kindを保存する。Load時にTextureを所有しhash一致を検査する。これはpath参照を持つ制作Manifestで、DPV1やConsoleのportable complete Snapshotではない。1MiB Manifestと従来asset/wire予算を混同しない。

`shader color build --graph`、`shader color inspect --package ... --node ...`、`shader capabilities`、`ColorPipelinePlan.Inspect()`、`ForwardRenderer.InspectColorPipeline()`、CaptureのGraph/Shader hashで発見する。`render capture --color-plan ...`でゲーム側の構築結果を実行できる。

今回の最小例・局所検証は`ColorSamplingChecks.cs`と`eng/verify-shader-sampling.ps1 -OutputDirectory <new> -Gpu`。既存Compositionの主要回帰も含める。Windows CoreCLR/NativeAOT以外、SDK、Sampling PlanのGPU共有Present/Neural組合せ、性能は別途確認する。
