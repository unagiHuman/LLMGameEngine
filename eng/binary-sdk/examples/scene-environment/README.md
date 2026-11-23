# 場面の環境光と背景

`StudioHdr.cs` が 512×256 の Radiance RGBE を生成します。`Program.cs` は HDR を読み、256×256 の cube 面と拡散・鏡面を明示予算で Cook します。生成した画像と Cook cache は指定した出力フォルダに保存します。

```powershell
& "$sdk/new-game.ps1" -Template game-skeleton -Name Studio -OutputDirectory $game
Copy-Item "$sdk/examples/scene-environment/*.cs" $game
& "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $products
& "$products/Studio.exe" $sdk $capture
```

同じ入口の `-Runtime NativeAOT` で NativeAOT 製品を作れます。`perf` を引数に足すと 1920×1080 の比較を実行します。

`EnvironmentImageCooker.Load` は Radiance RGBE、PNG、JPEG を読みます。線形 RGB の配列は `EnvironmentImage.FromLinearRgb` へ渡します。`EnvironmentLighting.Cook` は点光源を含む画像のサンプリングで元の cube の mip を使います。既定は鏡面 64、拡散 16、128 sample です。64 を越える面には明示予算と GPU の cube 能力が必要です。

`RenderSceneFrame.WithEnvironment` で場面の標準 Forward 材質へ適用し、`ForwardMaterial.EnvironmentIntensity` で個別の強度を指定します。`ForwardEnvironmentBackground` に鏡面 cube を渡すと背景のぼかし、強度、yaw を指定できます。大気の背景には `AtmosphereSkyAuthoring` を使い、その同じ空を `EnvironmentLighting.Cook` で反射にも供給できます。

`Fox.glb` は SDK の `templates/scene-animation-mixer/Content` に含まれます。ライセンスは同梱の通知を参照してください。
