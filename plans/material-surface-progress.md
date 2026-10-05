# 公開Opaque Material Surfaceと実Forward接続

2026-10-04。「UE相当ロードマップを進めて。ただし、LLMが描画全体を組み立てられる要素を基礎に置いた上で開発して」の継続。[UE対応表](../spec/ue-rendering-capability-roadmap.md)のR03/R05/A03とD1/D4/D10、[長期描画設計](../spec/llm-rendering-development-architecture.md)§6.2のSurface入力を進めた。公開View・Sampling・Historyに続く素材制作の基礎であり、一般BSDF Closure、Deferred、UE相当の材質領域全体の完成ではない。

## 実装した公開契約

[限定契約とゲーム側制作例](../spec/material-surface-v2.md)に従い、`ShaderGraphBuilder.BuildSurface(entry, new ShaderMaterialSurface(...))`から同一Graphの5出力を構築する。各出力をゲーム側の型付きノード・再利用関数・Native純粋式で組み立て、IRからCookして既存Material Packageへ接続する。特定Sampleや固定Shader原本の編集を素材制作の入口にしない。

|出力|型・意味|現在のOpaque条件と実描画への接続|
|---|---|---|
|BaseColor|Float4 / LinearColor|有限・RGB非負・Alpha厳格に1。既存GGXのBaseColor|
|Metallic|Float / None|有限・0〜1。既存GGXの金属度|
|Roughness|Float / None|有限・0〜1。既存GGXは明示した0.045 floorを使う|
|Emission|Float3 / LinearColor|有限・各成分非負。直接光とAmbientへ加算してからCamera exposure|
|Normal|Float3 / WorldNormal|有限・lengthSquaredも有限で1e-8以上。検査後にnormalizeして照明へ渡す|

BaseColorとEmissionは1を超えるHDR値を許可する。NormalはWorld空間で明示し、Tangent入力を暗黙に変換しない。現在の入力は`sampled`・`factor`・`uv`・`metallic`・`roughness`・`worldNormal`・`worldPosition`。`sampled`は既存BaseColor TextureのsRGB decode・Mip/filter/addressを反映する。任意のUniform名、別Texture、一般Resourceは具体的な未対応診断で拒否する。

`ShaderProgram.SurfaceOutputs`は5つのNode IDを公開し、正規IR schema4へ保存する。従来の`OutputNodeId`はBaseColorを指す。Source Map、Manifest、Package/Node Inspectから全出力と生成Source位置を追える。`ShaderEvaluator.EvaluateSurface`はCPU側で5属性を取得する入口であり、照明結果や任意Native ShaderのCPU実行を代替しない。

## GPU・Package・候補交換の境界

新ABIは`engine-opaque-surface-v2`。`MaterialShaderAuthoring.AbiFor(fragment)`で旧ABIと区別する。5出力を構造体へlowerし、既存Forward/HDRのGGXへ渡す。Forward方式・単一方向光・定数Ambientの現Profileを維持し、ColorPlan/Post/Tone/UIへ接続する。Depth/ObjectId/Shadowと既存Vertex・descriptor layoutは変更しない。

Surfaceのper-instance factorとmetallic/roughnessはflat入力とする。透視補間によるOpaque alpha=1の丸め誤差を避け、Uniformとしての意味をGPU上でも維持する。幾何のWorld位置・Normal・UVは従来通り補間する。旧ABIの補間や生成Sourceは変更しない。

無効属性、Normal magnitude overflow、非有限照明はHDR floatのNaN sentinelを通して候補の有限性検査で拒否する。新ABIのIR Divideは有限operand・非零denominator・有限quotientを要求し、Saturate/Selectで隠しても拒否する。Native式内部の演算はIR guardの範囲外で、戻ったSurface属性を検査する。RGBA8 UNORMではNaNを保持できないため、SurfaceはHDR Pipeline設定を必須にし、設定なしの直描きをNative作成前に`MATERIAL_SURFACE_HDR_REQUIRED`で拒否する。

旧single-output Material、Vertex、旧IR schema1/2/3、旧ABIの生成Sourceを維持する。Material manifest schema1とvertex/fragment/shadow/hdrの4製品はそのまま使い、ABIとSurface有無の不一致、IR/Source/Binary/Reflection hashの改変を拒否する。DPV1/DPV2は所有Material製品へschema4を含める。512KiB payload、1MiB asset、4MiB wireの既存予算を維持する。

## 実施した確認

|証拠|結果|確認した範囲|
|---|---|---|
|`artifacts/material-surface/direct-v1/report.json`|Windows CoreCLR/NativeAOT各59検査・実GPU成功、各15 Renderer live/allocation=0|型・意味・所有・Stage・schema4往復、5出力の生成/Inspect、旧Source不変、ABI偽装拒否、実GGX/Emissionの独立double oracle、GPU-only通常draw、無効候補の旧版保持、所有DPV1/DPV2の実GPUと回収。透視の複雑Sceneは未確認だった初回結果|
|`artifacts/material-surface/integration-v1/report.json`|失敗。`package-gpu-exit`で中断|Demo Sceneの`surface-glow`を使うPackage GPU経路で`PIPELINE_NONFINITE_RESULT`。失敗原本を保持|
|`artifacts/material-surface/direct-v2/report.json`|Windows CoreCLR/NativeAOT各62検査・実GPU成功、各17 Renderer live/allocation=0|最終Direct結果。Surface専用のflat入力修正、透視の床/Sphere/Box・異なるper-instance値の有限性を追加。glow/constant-alphaはともに非有限成分0|
|`artifacts/material-surface/discovery-report.json` / `frame-inspect-final.json`|実CLI成功|capabilities/Material Package/実Forward Passから新ABI・schema4・5出力のNode ID/型/Semanticを取得|
|`artifacts/material-surface/integration-v2/report.json`|88 script検査、Package CPU26/GPU6、Core Console→Sample Core38/Native36/SDK v2 Core36検査成功|修正版glow Packageと公開View距離Fog Plan、隠れた除算の拒否候補。元Material/Color authoringファイルを参照できない所有Package、Preview/完全診断/交換・旧版保持/別Runner全Snapshot・画像復元|
|`artifacts/material-surface/integration-observation.json`|正常producer28 Renderer・GPU consumer3のlive/allocation=0|3経路の独立Game Viewは各1920×1080実Present8回、通常画像readback/CPU画像転送0、NT opened9/closed9|

初回Directは既知のQuadに対して、照明Shaderの実装を流用しないdouble GGX式とEmissionのexposure順を比較した。World Normal・Metallic・Roughness・Emissionの変更で実GPU画像が変わり、無効Alpha/範囲/Normal/隠れた除算の候補が旧画像・Revisionを保持して拒否されることを確認した。

初回統合は透視の複雑Sceneで25,524成分が非有限になった。同じRGBに定数alpha=1を使うGPU対照は0成分となり、instance色をsmooth補間したOpaque alphaの丸め誤差へ原因を絞った。Surface専用wrapperで色と材質係数をflatへ修正し、direct-v2へこのSceneを追加した。修正版の両Runtimeでglow/constant-alphaともに非有限成分0を確認し、そのglowを使ったintegration-v2も成功した。初回59検査の成功と、追加した透視・統合の成功を分けて記録する。

Consoleの隠れたゼロ除算候補は`PIPELINE_NONFINITE_RESULT`で拒否され、旧Material/Pipelineの組を保持して候補を回収した。正常producerは退役22・最終6 Renderer、正常consumerは3接続を回収した。通常表示の画像転送0と、明示Captureの診断readbackを区別する。8回の実Presentは機能確認であり、60FPS・長期性能の認証ではない。NuGet audit endpointはoffline/unverifiedで、lockは変更していない。

## 制作・発見・次の依存

[実行可能なC#例](../spec/material-surface-v2.md#ゲーム側制作例とcook)でSurfaceを構築し、正規IRを保存してCookする。

```powershell
eng/engine.ps1 shader capabilities
eng/engine.ps1 shader material build --graph my-surface.ir.json --output <new>
eng/engine.ps1 shader material build --preset surface-glow --output <new>
eng/engine.ps1 shader material inspect --package <package.json> --stage fragment
eng/engine.ps1 shader material inspect --package <package.json> --stage fragment --node <id>
eng/engine.ps1 shader frame --report <report.json> --capture <capture-id> --pass forward-pass --material-package <package.json>

eng/verify-material-surface.ps1 -OutputDirectory <new> -Gpu -ShaderDirectory <fixed-shaders>
```

Console保存経路は`eng/verify-development-color-pipeline.ps1`へ所有Surface Packageと公開Color Planを渡して確認する。`direct-v2/run-CoreCLR/cook-glow/package.json`と既存View Planの組合せが最終統合に使ったゲーム側制作例であり、失敗Materialは`cook-bad-divide/package.json`。生成元のフォルダに依存せず実行する。

`MaterialShaderPackage.Load`を`ForwardShaderPaths.MaterialPackage`へ渡し、HDR Pipeline設定付きRendererを作成する。対応する`ForwardMaterial`のfactor/metallic/roughnessとBaseColor TextureはScene APIから渡す。実Rendererが使用するPackageはScene全体で1つであり、Materialごとに別プログラムを選ぶ機能はまだない。

次の共通依存は、公開の複数Material Program slotとMaterialごとの型付きUniform/Texture Binding。Sceneだけを変更して異なる素材プログラムと入力を接続できるようにし、その上へNormal map、環境光/反射などを構成する。slot数・Binding容量・Target能力は次の契約で明示し、無制限のプログラム数を約束しない。一般Compute Resource/Store/dispatch、複数Light、Normal/Motionの画面データも別の基礎として残る。

Tangent/Normal map、多map、透明/Alpha clip、Coat/SSS/Hair/Cloth、BSDF混合、Deferred/他Backend、Neural組合せ、他Target、性能・長期60FPS、全旧回帰/Clone/CI/正式保存点は今回追加認証していない。5出力APIを任意のMaterial Closureや描画全体の自由な制作の完成とはしない。
