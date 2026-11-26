# Forward の線、Sprite、SSR

- `new RenderLineDefinition(points, new() { Dash = new(.8f, .3f) })` で世界距離の破線を指定する。対応する `line.Material()` は既定で加算。画面幅の mesh は `line.CreatePixelMesh("lane", camera, 1920, 1080, widthPixels: 3)` で生成する。大きな点列は `RenderLineOptions.DeviceBudget` に入力予算を渡す。
- `ForwardGeometry.Sprite("sign", camera, new(0,1,0), new(2,1), rotationRadians: .3f, sizeAttenuation: false)` はカメラを向く quad を生成する。ベーステクスチャと色を掛けた不透明材質は `MaterialShaderAuthoring.UnlitSurface()` で Cook できる。
- 骨組みの `ISkeletonPostProcessing.PostSettings` で `new SkeletonPostSettings { ScreenSpaceReflection = new() }` を返す。反射だけを撮る場合は `new(ReflectionOnly: true)` を使う。

`find-api -ThreeJs` では `Line2`、`LineDashedMaterial`、`SpriteMaterial`、`SSRPass` から探せる。
