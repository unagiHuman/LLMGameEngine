# GLSL の環境反射

作例は `scene-environment/StudioHdr.cs` が生成した HDR を使い、手書き GLSL で Fresnel と反射方向を計算します。`texture` で拡散環境光、`textureLod` で GGX の鏡面 mip を読みます。結果は発光として Forward 材質に渡します。

```powershell
& "$sdk/new-game.ps1" -Template game-skeleton -Name Mirror -OutputDirectory $game
Copy-Item "$sdk/examples/glsl-environment/Program.cs" $game
Copy-Item "$sdk/examples/scene-environment/StudioHdr.cs" $game
& "$sdk/build-game.ps1" -Project $game -Runtime CoreCLR -OutputDirectory $products
& "$products/Mirror.exe" $sdk $capture
```

`RenderShaderBuilder.GlslMaterial` は `RenderSceneFrame.WithEnvironment` に指定するものと同じ `ForwardEnvironment` を受け取ります。GLSL からは `sceneEnvironmentDiffuse`、`sceneEnvironmentSpecular`、`sceneEnvironmentSpecularMipCount`、`sceneEnvironmentIntensity`、`sceneEnvironmentYaw` を読めます。

`EnvironmentLighting.Cook` で作った cube の明示 LOD は、粗さ `r` に対して `r * (2 - r) * (mipCount - 1)` です。従来の `Bake` の cube は `r * (mipCount - 1)` を使います。

任意の cube は `compiler.BindCube("envMap", shader.Cube("envMap", cube))` で登録できます。材質の fragment で `uniform samplerCube envMap;` を宣言します。対応する呼び出しは `texture(envMap, direction)` と `textureLod(envMap, direction, lod)` です。頂点、投影座標、明示勾配の cube サンプルには診断が返ります。

大きい面を読む場合は、既存の DeviceBudget Scene・Pipeline と可変 Material ABI を選びます。作例は Face 64 の既定を使用します。
