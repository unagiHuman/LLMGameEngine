# 公開Normal map・Light・環境Cube — v1限定契約

2026-10-04。標準C#描画制作ロードマップS4の初回範囲。ゲーム側からNormal map、Directional/Point/Spot、静的環境IBLを構築し、公開Surfaceと型付きShader式へ接続する。対象はWindows VulkanのOpaque Forward/HDR Materialである。本文は制作APIと限定契約を記録する。実機検査数、性能、他Target、LLM制作成功率の受入結果は別の進捗資料で確認する。

実装・主要経路確認・残務: [進捗資料](../plans/material-lighting-environment-progress.md)。

便利な`MaterialNormalMapping`、`MaterialLighting`、`MaterialEnvironment`は公開Graph/Resource/Bindingの上に置く。Shader文字列や固定Pass列の編集は通常制作に必要ない。`ShaderMaterialSurface.LightingRadiance`を使い、直接光・環境・作者の追加式を合成できる。対応していないStage・形式・影要求を暗黙に削除しない。

## Normal mapと接線座標

`MaterialNormalMapping.Decode(graph, sampledData, strength)`はFloat4/NoneのDataを`rgb*2-1`で復号し、xyにFloat/Noneのstrengthを掛け、zを維持して正規化する。出力はFloat3/TangentNormal。正の接線Yを採用する。負Y形式のAssetは作者がDataのY成分を明示変換する。strengthは有限値で、負値はxyを反転する。値がゼロや非有限になる復号結果はNaN sentinelとなり、Surfaceの候補検査で拒否される。

`ToWorld(graph, tangentNormal, geometricNormal)`は既存のFloat3/WorldNormalを受け、Fragmentの`worldTangent`と`worldBitangent`を取得して合成・正規化する。引数を省略する入口は`worldNormal`も取得する。多重呼び出しは一致する既存Inputとpure helperを再利用する。名前をUniformや異なる型・意味で先に使用すると`MATERIAL_INPUT_CONFLICT`になる。明示T/B/Nを渡すoverloadもあり、T/BにはWorldDirection、NにはWorldNormalが必要である。別Graphの式は`SHADER_GRAPH_OWNER`、意味の不一致は`MATERIAL_NORMAL_MEANING`で拒否する。

初回のGPU接線基底はworld positionとUVのFragment derivativesから作る。幾何NormalにTangentを直交化し、UVのhandednessをBitangentへ反映する。UV determinant、接線長、handednessが退化する面は無効Surfaceとして拒否する。`ForwardVertex`へ作者Tangentを追加する契約、MikkTSpaceとの一致、全UV seamでの同値は含めない。通常のNormal mapは`TextureColorSpace.Data`を使い、sRGB復号を行わない。HelperはFragment専用で、Compute/Vertexへの使用はStage検査で拒否する。

## 所有Lightと合成可能な照明

`RenderLight`は不変のID付きLight、`RenderLighting`は最大16灯の所有集合である。IDは1〜64文字のASCII英数字・`_`・`-`。重複IDを拒否し、実行順はOrdinalで安定させる。`Lights`は独立配列、`WithLight`は同IDの差替えまたは追加、`WithoutLight`は存在するIDの削除を新しい集合として返す。

|種類|方向・単位・減衰|
|---|---|
|Directional|`DirectionToLight`は面から光への方向。linear RGB × radiance。距離減衰なし|
|Point|world position、linear RGB × radiant intensity。距離二乗減衰とrange cutoff|
|Spot|world positionと光から外へ向かう`EmissionDirection`。Pointの減衰にconeのsmoothstepを乗算|

Point/Spotは`1/max(distance², .0001)`と`max(1-(distance/range)^4,0)^2`を使用する。rangeは正。Spot角はradで`0 <= inner < outer <= PI/2`とし、f32の`cos(inner) > cos(outer)`も検査する。角度が異なってもcosが同じf32へ丸められる場合は`RENDER_LIGHT_CONE`となる。linear RGBとintensityは有限・非負。Directional/Spotの方向は有限・非ゼロであり、構築時に正規化する。

新Lightはすべてunshadowed。`castShadow: true`は`RENDER_LIGHT_SHADOW_UNSUPPORTED`で拒否する。旧Camera lightとそのShadow経路は旧Materialで維持する。新しいLightへ旧Cameraのshadow mapを流用しない。

`RenderShaderBuilder.SetLighting(lights)`でMaterialの所有入力を指定し、`MaterialLighting.Direct(graph, surface)`でFloat3/LinearColorのGGX radianceを作る。`MaterialLighting.Lit`はそれを`surface.LightingRadiance`へ設定する便利入口である。新たな照明Resourceの実装はこの公開契約から独立したBackend拡張として扱う。

`LightingRadiance`を省略すると従来のCamera light/ambientを使う。指定するとそのradianceが旧Camera照明を置き換え、Surface Emissionが最後に加わる。直接光と環境光は例えば`graph.Add(direct, ibl)`で組み合わせる。作者の追加radianceも同じ型・意味で加算できる。最終radianceは有限・非負でなければならない。強度などによりoverflowする候補も実GPU検査で拒否する。光の物理単位の規約は、tone mapping後の表示値と区別する。

## 所有HDR Cubeと環境Bake

`TextureCubeAsset`はlinear HDR RGBA32F、正方形6面を深く所有する。サイズは1〜64。全texelのRGBは有限・非負、alphaは1。面の順序は`CubeFace.PositiveX, NegativeX, PositiveY, NegativeY, PositiveZ, NegativeZ`。Data配列の並びはface内でrow-major RGBA、Mipを渡す場合はMip→face→floatの順である。

```csharp
var cube = new TextureCubeAsset(size, sixFaces); // float[6][]、Mip 0のみ
var exactMips = TextureCubeAsset.FromMips(size, mipFaces);
var copy = exactMips.CopyFace(CubeFace.PositiveX, mip: 0);
var extent = exactMips.Extent(0); // 正方形の一辺
var sampled = exactMips.Sample(Vector3.UnitX, lod: 0f);
var restored = CubePayload.Decode(CubePayload.Encode(exactMips));
```

`Size/MipCount/LogicalBytes/ContentSha256`を公開する。Mipの一辺は`max(1, size >> mip)`で、1×1までの上限を超えるMipは拒否する。入力と`CopyFace`は独立copy。CPU `Sample`は明示LODのbilinear/trilinearで、端のtapを隣接faceへ投影する。方向とLODは有限、方向は非ゼロ。CPU referenceはLODを所有範囲へClampするが、GPU `SampleCube`は無効な方向や範囲外LODを無効Surfaceとして検出する。この違いを候補の許可やGPU同値の証拠に使わない。

`Cube.Direction(face,u,v)`は、u/vが[-1,1]の次の方向を正規化して返す。Vulkan cube conventionを使い、面内のvは画像の下方向である。

|face|正規化前の方向|
|---|---|
|+X|(1, -v, -u)|
|-X|(-1, -v, u)|
|+Y|(u, 1, v)|
|-Y|(u, -1, -v)|
|+Z|(u, -v, 1)|
|-Z|(-u, -v, -1)|

`CubePayload`のCUB1は16-byte header（magic、size、MipCount、LogicalBytes）と、全Mip・全faceのlittle-endian f32を保存する。Decodeで再生成せず、すべてのfloat bitとcontent hashを維持する。payloadは1MiB以下。size64のfull Mipはraw 524256 bytes、header込み524272 bytesである。

`EnvironmentLighting.Bake(source, diffuseSize: 4, specularSize: 16, samples: 64)`はboundedなCPU制作Jobで、Frame処理やSimulation演算ではない。diffuseSizeは1〜16、specularSizeは1〜64、samplesは1〜256。固定Hammersley列で次を生成する。

- `DiffuseCube`: cosine hemisphere convolutionによるirradiance/PI。Shader側でPIを再度除算しない。
- `SpecularCube`: GGX importance samplingによるradiance prefilter、full Mip。roughnessは`mip/(MipCount-1)`（1 Mipだけの場合は0）。Mip0はsourceのLOD0で、同サイズならsource faceをexact copyする。

`SourceContentSha256/Samples/ContentSha256`は制作時の結果objectで参照できる。現在のGPU入力・保存は生成したCubeを所有する。source全体、Bake設定・toolchainを含む完全なBake provenance manifestや再Bake用Asset graphは保存しない。CPU Bakeの再現性を決定論的Simulationの保証と混同しない。

`MaterialEnvironment.Radiance(builder, surface, environment, intensity, worldToEnvironmentYaw, name)`はDiffuse/Specular CubeとUniformをMaterial builderへ登録し、Float3/LinearColorのradianceを返す。intensityは有限・非負。`worldToEnvironmentYaw`（WorldToEnvYaw）はworld方向から環境方向への+Y軸回転をradで指定する。変換は`(cos(a)*x-sin(a)*z, y, sin(a)*x+cos(a)*z)`である。

便利入口に加え、`ShaderGraphBuilder`、型付きDiffuse/Specular Resource、specular Mip数、intensity/yawの型付き式を受けるoverloadを公開する。Uniform handleや独自radiance式の組立にはこちらを使える。低水準`builder.Cube`→`graph.SampleCube`でも同じ宣言・所有・保存へ接続する。初回のCube samplingはFragment Surfaceだけで、一般Post/Compute Cubeは拒否する。

環境Specularはanalytic split-sum BRDF近似を用いる。近似の参考はEpic公式の[Physically Based Shading on Mobile](https://www.unrealengine.com/blog/physically-based-shading-on-mobile)。BRDF LUTは生成・Samplingしていない。Diffuse/Specular prefilterと解析近似を、動的GI、SSR、ray-traced reflection、動的Probe captureの完成としない。必要な実Device能力はRGBA32_SFLOATのsampled-imageとlinear filtering。GPU側のqueryで不足を検出した場合は`MATERIAL_CUBE_DEVICE_UNSUPPORTED`となる。WindowsというTarget名やCatalogだけでformat/filter対応を保証しない。

G1 の場面環境光では、`EnvironmentLighting.Cook` の ENV2 と積分済み DFG による多重散乱を使用する。明示 Forward 材質 graph は `MaterialEnvironment.Radiance(cooked, shader, surface)` で同じ式を選べる。先頭引数は `EnvironmentCookResult`。従来の Bake／FromBaked、解析近似の Radiance、静的・動的 probe の契約は上記のまま使える。[SDK 作例](../eng/binary-sdk/examples/scene-environment/README.md)

## Material ABI・更新・保存

sceneLightsまたはTextureCube Resourceを宣言するSurfaceは`engine-opaque-surface-resources-v4` ABIを選ぶ。旧ResourceなしMaterialと旧Texture2D-only契約のsource/ABIは維持する。Normal mapだけでは追加Data Textureと従来のbindings-v3を使える。IRはLightingRadianceのあるSurfaceがschema7、Cubeを持つ場合schema8で、宣言からABI/schemaを検査する。

追加Texture2DとCubeは合わせて最大4 Resource。固定のScene BaseTextureはこの追加4枠と別である。数値Uniformは最大16、320-byte UBO。Lightは別の1040-byte UBO（float4 header + 16灯 × 4 float4）であり、この4 image枠を消費しない。未使用Light slotは0。descriptor set2は数値/meta UBOがbinding0、追加imageがbinding1〜4、Cube samplerがbinding5、Light UBOがbinding6である。Cook Reflectionで型・配置・stride・サイズを検査する。

`MaterialProgramBinding`はoptional `Lighting`と所有`Cubes`辞書を持つ。宣言したimageとsceneLightsへ完全一致するBindingを要求する。`WithUniforms`と`WithLighting`は他の入力を保持し、`WithCubes`はCube辞書全体を差し替える。`RenderShaderDefinition.WithParameter/WithLighting`もCube入力を保持する。Lightの現在値hashはContentSha256へ入り、StaticContentSha256にはLight Bindingの有無だけを含める。Cubeはcontent hashを静的・動的identityへ含める。Cube/Lightなしの旧hashは維持する。値変更とResource内容・Shader式の変更は別の境界として扱う。

Library JSONはCubeなし・Lightなしがschema1、Lightありがschema2、Cubeありがschema3。schema3の`defaults.<material>.cubes`は名前ごとの`path/hash`を所有する。hashは復元したCubeのContentSha256。`MaterialProgramLibraryJson.Write`の第4参照関数でCubeの保存先を渡し、`CubePayload.Encode`でその内容を保存する。旧schema1/2のcanonicalを維持する。

DPV3は現在のMaterial Binding、Light、追加Texture、Cube全Mip、Cook製品を所有し、Cubeのcontent hashで重複を除く。512KiB保存、8MiB展開、各file 1MiBの予算を維持する。size上限内のすべてのAsset群が512KiBへ圧縮できるとは限らず、超過は拒否する。Pipeline保存とScene Geometry/Transform/Camera・権威Simulationの保存は別である。GPU handleやHistory pixelsを保存せず、復元Rendererはcoldから開始する。

## ゲーム側だけで構築・候補反映・保存する例

次の関数はNormal map、3種類のLight、静的IBL、Sceneをすべて公開C# APIで組み立てる。引数の`job/session`はプロジェクトの`ShaderDevelopmentCooker`と`job.CreateSession`から用意する。`settings/effects`はそのプロジェクトのHDR Pipeline設定と固定製品、`simulationBinding`はゲームが作る権威Stateの出所である。コンパイラ・固定製品・Sessionの用意をAsset制作ごとに手作業で行う例ではない。

MaterialのBindingをSceneへ付けてから所有Frameを作るため、ここでは`job.Build`と`session.TryApplyAuthoring`を順に使う。失敗候補は旧Rendererを維持し、成功したcurrent製品だけを保存する。

```csharp
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

public static class GameLighting
{
    public static PipelineApplyResult ApplyAndSave(
        RenderAuthoringJob job, PipelineDevelopmentSession session,
        ForwardBinding simulationBinding, RenderPipelineSettings settings,
        RenderPipelineShaderPaths effects, string savePath)
    {
        var shader = new RenderShaderBuilder(RenderShaderKind.Material);
        var g = shader.Graph;
        var surface = shader.MaterialSurface();
        var uv = g.Input<ShaderFloat2>("uv");
        var normalData = new Texture2DAsset(1, 1, [158, 112, 255, 255],
            TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Clamp);
        var strength = shader.Uniform("normalStrength", 1f);
        var decoded = MaterialNormalMapping.Decode(g,
            g.Sample(shader.Texture("normalMap", normalData), uv, g.Constant(0f)),
            strength.Expression);
        surface = surface with
        {
            Normal = MaterialNormalMapping.ToWorld(g, decoded, surface.Normal)
        };

        shader.SetLighting(new RenderLighting([
            RenderLight.Directional("sun", new Vector3(0, 1, 1), Vector3.One, 2f),
            RenderLight.Point("fill", new Vector3(1, 1, 2),
                new Vector3(.5f, .7f, 1f), radiantIntensity: 3f, range: 8f),
            RenderLight.Spot("spot", new Vector3(-1, 1, 2),
                new Vector3(1, -1, -2), new Vector3(1f, .7f, .4f),
                radiantIntensity: 2f, range: 8f,
                innerRadians: .2f, outerRadians: .6f)
        ]));
        var sixFaces = Enumerable.Range(0, 6).Select(_ =>
            Enumerable.Range(0, 4).SelectMany(_ =>
                new[] { .3f, .35f, .4f, 1f }).ToArray()).ToArray();
        var environment = EnvironmentLighting.Bake(
            new TextureCubeAsset(2, sixFaces),
            diffuseSize: 2, specularSize: 4, samples: 32);
        var direct = MaterialLighting.Direct(g, surface);
        var ibl = MaterialEnvironment.Radiance(shader, surface, environment,
            intensity: 1f, worldToEnvironmentYaw: 0f);
        var definition = shader.BuildSurface("litSurface",
            surface with { LightingRadiance = g.Add(direct, ibl) });

        var scene = new RenderSceneBuilder()
            .AddMesh(ForwardGeometry.Quad("panelMesh"))
            .AddOpaqueMaterial("panel", new Vector4(.6f, .5f, .4f, 1),
                roughness: .4f)
            .AddCamera("main", ForwardCamera.Patch)
            .AddInstance("panelObject", "panelMesh", "panel",
                Matrix4x4.Identity, 1);
        MaterialProgramBinding? materialInputs = null;
        var built = job.Build(compose =>
        {
            materialInputs = compose.Material("litSurface", definition);
            return compose.Forward("geometry", "world", "main").Color;
        }, RenderTargetProfile.WindowsLight, session.Capabilities);
        if (!built.Succeeded)
            throw new InvalidOperationException(built.Diagnostics[0].Code);
        scene.BindMaterialProgram("panel", materialInputs
            ?? throw new InvalidOperationException("Material binding missing."));
        var frame = scene.BuildFrame(simulationBinding, "main");
        var applied = session.TryApplyAuthoring(session.Revision,
            built.RequirePlan(), settings, effects, frame, "world",
            built.MaterialPrograms);
        if (!applied.Applied)
            throw new InvalidOperationException(applied.Code);

        File.WriteAllBytes(savePath, job.SaveCurrent(session));
        _ = session.InspectMaterialPrograms();
        return applied;
    }
}
```

この例のNormal mapとDiffuse/Specularは追加image計3枠を使用する。作者が式を追加して4枠を超えた場合は拒否する。Shader式の変更は新候補、同じ式のParameter/Light値変更は所有入力の更新である。`WithParameter(strength, .5f)`はIRを保持する。変更したMaterial値をGPUへ送る操作と、CPU definitionを返す操作を混同しない。実GPU出力を検査して反映する場合は公開候補境界を使い、候補失敗時の旧版保持を維持する。

## 発見・診断と残る範囲

`eng/shader.ps1 catalog --id material.normal-mapping`、`material.direct-lighting`、`material.environment`からAPI・意味・Stage・制限・例を取得できる。`eng/shader.ps1 capabilities`とMaterial package inspectでABI・IR・生成source・Reflectionへ辿り、`session.InspectMaterialPrograms()`で実際のBinding・製品・GPU資源の観測を取得する。Catalogの取得はDevice queryや実機受入ではない。

SourceはNormal helperの出所、作者の式、環境組立helperへ対応付ける。完全なBake provenanceと、動的Probeの出所・更新世代は後続。Material Resourceを公開したことだけで全Resource Graph・全Pass・全Targetを実装済みとしない。透明、一般BSDF Closure、Deferred/Clustered、複数View、GI/SSR/体積Fog、動的Environment、BRDF LUT、Bake cache、今回の構成のConsole/SDK/1080p共有Presentの統合確認、長期60FPS、他GPU/他Targetはこの初回契約の受入に含めない。
