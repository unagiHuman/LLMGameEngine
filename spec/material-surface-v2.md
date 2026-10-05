# 公開Opaque Material Surface v2

2026-10-04。Three.js/TSL型のゲーム側制作APIを、色だけのMaterialからSurface属性へ進める限定契約。長期描画設計§6.2の入口であり、一般BSDF Closure、透過、Tangent Normal、多Textureの完成ではない。

## 型付き5出力

`ShaderGraphBuilder.BuildSurface(entry, new ShaderMaterialSurface(...))`でFragmentの正規IR schema4を構築する。出力は同一Builder所有で、明示した全Nodeを保持する。

|出力|型|Semantic|実行時の条件|
|---|---|---|---|
|BaseColor|Float4|LinearColor|有限・RGB非負・Alpha厳格に1|
|Metallic|Float|None|有限・0〜1|
|Roughness|Float|None|有限・0〜1。GGXでは既存の0.045 floorを使用|
|Emission|Float3|LinearColor|有限・各成分非負|
|Normal|Float3|WorldNormal|有限、lengthSquaredも有限で1e-8以上。検査後にnormalize|

BaseColor/Emissionには1を超える線形HDR値を許可する。Opaque専用であり、Alphaを暗黙にclampしない。`ShaderProgram.SurfaceOutputs`は5つのNode IDを返し、従来の`OutputNodeId`/`OutputSemantic`はBaseColorを指す。Canonical JSONは`surfaceOutputs`内の`baseColor/metallic/roughness/emission/normal`へ整数IDを保存する。

## 現Profileの入力とBinding

|名前|Kind/型/Semantic|wrapperが渡す値|
|---|---|---|
|sampled|Input Float4 LinearColor|既存BaseColor TextureのsRGB decode・Mip/filter/addressを反映した色|
|factor|Uniform Float4 LinearColor|`ForwardMaterial.BaseColorLinear`|
|uv|Input Float2 None|補間されたMesh UV|
|metallic|Uniform Float None|`ForwardMaterial.Metallic`|
|roughness|Uniform Float None|`ForwardMaterial.Roughness`|
|worldNormal|Input Float3 WorldNormal|Worldに変換しnormalizeしたgeometric normal|
|worldPosition|Input Float3 WorldPosition|補間されたWorld位置|

このsliceは上記Bindingを使い、任意のUniform名/別Texture/一般Resourceは`MATERIAL_SHADER_PARAMETER`または`MATERIAL_RESOURCE_UNSUPPORTED`で拒否する。Tangent座標のNormalはWorldNormalとして暗黙に受け入れない。Surface Fragment entryは任意の有効なauthoring IDを使えるが、wrapperのentry・構造体・global・helper名は`MATERIAL_SHADER_RESERVED_SYMBOL`で拒否する。Vertexは既存の`engineVertex(position)`契約を使う。

factorとmetallic/roughness・sampler設定はinstance単位の値であり、Surface wrapperのVertexOutput color/materialだけを`nointerpolation`にする。透視補間が定数Alpha=1へ丸め誤差を入れると、正しいopaque Surfaceまで厳格Alpha検査で拒否されるためである。location/type/instance strideを維持し、shared interfaceでVertex/Fragment/HDRへ同じFlat属性を指定する。geometryのUV/World位置/Normalは従来通り補間する。旧Material wrapperと固定Shader原本は変更しない。

## ABIと実描画

Surface専用ABIは`engine-opaque-surface-v2`。`MaterialShaderAuthoring.AbiFor(fragment)`で旧`engine-opaque-material-v1`と区別する。Compilerは5出力を`_engineSurface`構造体へlowerし、Node Source Mapと生成関数をwrapperより前へ置く。

既存Forward/HDRのGGXへauthored BaseColor/Metallic/Roughness/World Normalを渡す。Emissionは直接光・定数Ambientへ加算してからCamera exposureを掛ける。Shadow/Depth/ObjectId/Vertex layout/descriptor layoutは既存契約を維持する。NormalはWorld座標であり、`worldNormal`入力だけを使えばgeometryの法線になる。

新ABIのIR Divideは有限operand・非零denominator・有限quotientを要求し、後のSaturate/Select等で隠してもsticky invalidとする。Surfaceの無効field、Normal magnitude overflow、非有限な照明色はliteral NaN sentinelへ変換する。候補拒否にはHDR float出力の有限性検査を使う。RGBA8 UNORM表示だけではNaNを診断値として保持できない。Native Slang式内部はIR Divide guardの範囲外で、返されたSurface fieldの有限性を検査する。

この限定SurfaceのRendererはHDR Pipeline設定を必須とする。設定なしのRGBA8直描きはNative作成前に`MATERIAL_SURFACE_HDR_REQUIRED`で拒否する。Forward方式のScene描画をHDRへ出力し、既存ColorPlan/Tone/UI/Presentへ接続する。Packageは従来通りForwardのfragment製品もCook・保存・layout検査するが、その製品をRGBA8直描きの受入経路として扱わない。Direct HDR Pipeline、DPV1/2、Consoleの経路は既存float診断による候補拒否を使う。

固定Shader原本は変更せず、既知のForward/HDR entry内の式を正確に一箇所ずつ置換する。元の色だけのMaterial、Vertex、`surface`/`warm` preset、旧IR schema1/2/3と旧ABIの生成sourceを維持する。Surfaceでは新しい`surface-default`/`surface-glow`/`surface-invalid` presetを提供する。`surface-invalid`は隠されたゼロ除算を含む拒否確認用である。

Material manifest schema1とvertex/fragment/shadow/hdrの4製品を維持する。新ABIもIR・原本Shader・生成source・binary/reflectionのhash、生成結果との完全一致、固定layoutを検査する。ABIとIRのSurface有無の不一致は拒否する。CacheKeyは新ABIとschema4 IRで区別する。

## ゲーム側制作例とCook

```csharp
var b = new ShaderGraphBuilder();
var baseColor = b.Multiply(
    b.Input<ShaderFloat4>("sampled", ShaderSemantic.LinearColor),
    b.Uniform<ShaderFloat4>("factor", ShaderSemantic.LinearColor));
var program = b.BuildSurface("myGlow", new ShaderMaterialSurface(
    BaseColor: baseColor,
    Metallic: b.Uniform<ShaderFloat>("metallic"),
    Roughness: b.Uniform<ShaderFloat>("roughness"),
    Emission: b.Scale(b.Rgb(baseColor), b.Constant(.5f)),
    Normal: b.Input<ShaderFloat3>("worldNormal", ShaderSemantic.WorldNormal)));
File.WriteAllText("my-surface.ir.json", program.CanonicalJson);
```

```powershell
pwsh eng/shader.ps1 material build --graph my-surface.ir.json --output artifacts/my-surface
pwsh eng/shader.ps1 material build --preset surface-glow --output artifacts/glow-preset
pwsh eng/shader.ps1 material inspect --package artifacts/my-surface/package.json --stage fragment
pwsh eng/shader.ps1 material inspect --package artifacts/my-surface/package.json --stage fragment --node 3
```

`MaterialShaderPackage.Load(...)`を既存`ForwardShaderPaths.MaterialPackage`へ渡し、`ForwardRenderer`にHDR Pipeline設定を指定する。`RenderPipelineShaderPaths.ColorPipeline`のSceneColor以降には従来通り任意のPost/Sampling/Historyを構成する。`DevelopmentPipelinePackage.Create`はMaterialのowned Cook製品を従来通りDPV1/2へ含める。ゲーム側でshader式を変更する際はIR→Cook→候補交換を使い、対応する`ForwardMaterial`のfactor/metallic/roughness値はScene APIから渡す。Package/Node Inspectは5出力のIDと生成sourceの出所を追う入口であり、全Material editorではない。

## 今回の確認と後続

主要確認は型/所有/Stage/schema4往復、旧生成source不変、ABI偽装拒否、実Forward/HDRの5field効果・Emission exposure、World Normal、無効Alpha/範囲/Normal/除算の候補拒否、旧ゲーム保持、Package detached所有と正常Dispose。実施Targetと結果は進捗へ別途記録する。

一般resource/sampling Binding、Normal map/Tangent、透明/Alpha clip、Clearcoat/SSS/Hair/Cloth、BSDF混合、一般Material Instance parameter、Deferred/他Backendのloweringは後続。現在の固定Profileを長期APIの上限としない。
