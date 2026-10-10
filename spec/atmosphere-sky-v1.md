# 大気の空・太陽光・環境光・遠景合成 v1

ゲーム側の標準C#から、同じ大気Sourceを空、太陽光、Diffuse／Specular IBL、遠景の霞へ接続する。実装入口は `AtmosphereParameters` → `AtmosphereModel` → `AtmosphereSky`。表示は公開Shader／Color Pass／Resourceとして制作し、固定Pipeline列やSample名による分岐を持たない。

## 物理モデルと単位

球状Planet、指数密度のRayleighとMie、任意の三角形高度profileのozone吸収を扱う。Rayleigh phaseとHenyey–Greenstein Mie phaseによる**単一散乱**、RGB Beer–Lambert透過、地表球による太陽遮蔽を計算する。距離・密度scale heightはmetres、散乱／吸収係数はinverse metres。`MetresPerWorldUnit` がゲーム座標との変換を明示する。SolarIrradianceは線形RGBのbeam-normal irradiance、散乱結果はradiance。RGBはSpectrumの近似であり、photometric luxへの自動変換はない。

`SunDirection` は太陽へ向かうunit vector、+Yは観測者位置のradial上方向。未正規化・非finite・負係数・範囲外の値は具体的な `ATMOSPHERE_*` Codeで拒否する。内部で作者の不正な設定を補正しない。

CPUのview積分は16／32、太陽側は8／16の有限quadrature。高度が低い区間へsample位置を集中し、segment内のconstant mediumを解析積分する。`SampleRay` は有限区間、または大気の出口／地表までのradianceとRGB transmissionを返す。地表radianceは含まない。`GroundOccluded` はray終端の地表を表し、返すtransmissionに地表opacityを混ぜない。

## 同一Sourceの制作

```csharp
var model = new AtmosphereModel(new AtmosphereParameters
{
    SunDirection = Vector3.Normalize(new Vector3(-.45f, .16f, -.88f)),
    ObserverAltitudeMetres = camera.Eye.Y,
    SolarIrradiance = new Vector3(6f)
});
var sky = AtmosphereSky.Create(model, faceSize: 32);
var environment = sky.BakeEnvironment(diffuseSize: 4, specularSize: 16, samples: 64);
var sun = RenderLight.Directional("sun", model.Parameters.SunDirection,
    model.DirectSunIrradiance, intensity: 1f, castShadow: true);
// environment は既存 MaterialEnvironment.Radiance へ渡す。
var background = AtmosphereSkyAuthoring.Build(composer, sceneOutput, effectsOutput, "air", sky);
var aerial = AtmosphereAuthoring.Build(composer, sceneOutput, background.Output, model, "air",
    new AtmosphereAerialOptions
    {
        ReferenceWorldPosition = camera.Eye,
        MaxDistanceWorldUnits = 64f,
        Steps = 8
    });
return aerial.Output;
```

Skyは所有するlinear HDR RGBA32F Cube（1〜64 axis、single mip）を生成する。IBLは**その同じCube**を既存convolutionに渡す。Solar diskはCubeから除外し、直接光との二重計上と小さいdiskのCube sampling不足を避ける。表示diskはattenuated irradianceと角半径からradianceを求め、Mieのphaseが生成するaureoleへ追加する。描画前のsolar色・強度にも `DirectSunIrradiance` を使う。

Cube／IBLの積分は明示的な準備・再authoring時だけに行う。Tick／DrawからCPUの大気積分を呼ばない。高度・太陽・mediumを変更する場合は新しいSourceと候補を準備する。現在は静的な観測者高度のskyであり、カメラ高度に追従するLUT自動更新はない。

## GPUでの遠景合成

`AtmosphereShader` は型付きのRGB transmissionとscatteringを公開し、`input.rgb * T + S` をHDRで合成する。input alphaを保つ。`AtmosphereAuthoring.Build` は一つのColor PassでDepthを読み、perspective／orthographicのview rayを再構成して8／16 segmentを積分する。clear Depth1の背景は変更しない。

ReferenceWorldPositionをモデル観測者の位置に対応させる。local sphere高度は半径差の安定な式で計算する。solar attenuationは同モデルから準備する17高度knotを線形補間し、通常表示で太陽側のraymarchを繰り返さない。`AtmosphereAerialReference.Evaluate` が同じ近距離近似のCPU参照を提供する。これは任意距離のCPU `SampleRay` と別の近似である。

最大積分距離とreferenceからの位置は `min(10,000m, PlanetRadius*.01)` に制限する。MaxDistanceは明示的なclip距離。solar方向のlocal radial変化は近似し、地形／建物のvolume Shadow、multiple scattering、froxel、Temporal、雲、地表bounceは未対応。近距離の地上Sceneでは霞が薄いこと自体が物理係数に沿った結果であり、見た目のための別色を隠して混ぜない。必要なaerosol densityや世界scaleは作者が明示する。

## Resource・保存・診断

一般Color／ComputeのHDR Cube samplingは `RenderShaderBuilder.Cube`／`ShaderGraphBuilder.SampleCube`／`ColorSampleBinding.Cube` を使う。Material／G-bufferも同じ `TextureCubeAsset` を使う。Deviceの `CubeSamplingSupported` とTarget実装 `hdr-cube-sampling-v1` を検査し、imported imageCubeのformat・extent・mips・hashをInspectへ出す。旧Capability JSONにfactがなければ未確認として拒否する。一般Cube ShaderはIR18、Cubeを含むColor Planはschema16、対応するCook ABIで宣言し、旧CubeなしPlan・ABIの読み取りを維持する。保存した所有closureは既存CUB1を含め、512KiB等の既存保存容量を増やさない。

`AtmosphereSkyComposition` はShader、model SourceHash、Cube ContentSha256を公開する。Aerial compositionはShader PassとCPU Referenceを公開する。CLIの `eng/engine.ps1 shader catalog --id volume.fog` から入口を取得する。`atmosphere-api-probe`／`atmosphere-gpu-probe` はPipelineProbeの限定確認入口。`eng/verify-atmosphere.ps1` へbuilt Product／Shader／新Output directoryを渡して再現できる。Windows代表GPUの実行結果は[進捗](../plans/atmosphere-sky-progress.md)で区別する。

## 参照した物理・描画方式

- [Bruneton / Neyret, Precomputed Atmospheric Scattering の著者実装と解説](https://ebruneton.github.io/precomputed_atmospheric_scattering/)
- [Hillaire, A Scalable and Production Ready Sky and Atmosphere Rendering Technique](https://sebh.github.io/publications/egsr2020.pdf)

これらのmultiple-scattering LUT一式を移植した実装ではない。今回の有限single-scattering Sourceと、公開Resource／Passによる接続を初回範囲とする。
