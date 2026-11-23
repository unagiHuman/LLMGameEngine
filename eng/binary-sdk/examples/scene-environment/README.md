# 場面の環境光と背景

`StudioHdr.cs` が 512×256 の Radiance RGBE を生成します。`Program.cs` は HDR を読み、256×256 の cube 面と拡散・鏡面を明示予算で Cook します。生成した画像と Cook cache は指定した出力フォルダに保存します。

```powershell
& "$sdk/new-game.ps1" -Template game-skeleton -Name Studio -OutputDirectory $game
Copy-Item "$sdk/examples/scene-environment/*.cs" $game
& "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $products
& "$products/Studio.exe" $sdk $capture
```

同じ入口の `-Runtime NativeAOT` で NativeAOT 製品を作れます。`perf` を引数に足すと 1920×1080 の比較を実行します。`furnace` は一様な線形 RGB 1 の環境で金属球を描画し、中心と縁寄り4点の線形 RGB が 1±0.02 に入ることを確認します。標準材質の粗さの下限は0.045です。

`EnvironmentImageCooker.Load` は Radiance RGBE、PNG、JPEG を読みます。線形 RGB の配列は `EnvironmentImage.FromLinearRgb` へ渡します。`EnvironmentLighting.Cook` は点光源を含む画像のサンプリングで元の cube の mip を使います。既定は鏡面 64、拡散 16、128 sample です。64 を越える面には明示予算と GPU の cube 能力が必要です。

`RenderSceneFrame.WithEnvironment` で場面の標準 Forward 材質へ適用し、`ForwardMaterial.EnvironmentIntensity` で個別の強度を指定します。鏡面は積分済みの GGX BRDF と多重散乱を使い、拡散に残りのエネルギーを渡します。Cook の鏡面 cube の LOD は粗さ `r` に対して `r * (2 - r) * (mipCount - 1)` です。面16以上の入力では最終 mip が8×8で、粗いレベルは16×16以下の入力面を立体角で積分します。Cook cache は ENV2 形式です。

`ForwardEnvironmentBackground` に鏡面 cube を渡すと背景のぼかし、強度、yaw を指定できます。大気の背景には `AtmosphereSkyAuthoring` を使い、その同じ空を `EnvironmentLighting.Cook` で反射にも供給できます。

## 明示の材質 graph

```csharp
var shader = new RenderShaderBuilder(RenderShaderKind.Material);
var surface = shader.MaterialSurface();
var material = shader.BuildSurface("studioEnvironmentGraph", surface with
{
    LightingRadiance = MaterialEnvironment.Radiance(cooked, shader, surface)
});
```

`Program.cs` は同じ方法で材質を組み立て、`studio-graph.ppm` を出力します。従来の `Radiance(shader, surface, environment)` は `Bake`／`FromBaked` の cube と解析近似を使います。

`Fox.glb` は SDK の `templates/scene-animation-mixer/Content` に含まれます。ライセンスは同梱の通知を参照してください。
