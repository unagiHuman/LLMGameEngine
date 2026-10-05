# 標準C#のNormal map・複数Light・静的環境IBL — 実装と現在地

2026-10-04（日本時間）。ユーザーの「その順で実装よろしく」に従い、Tangent / Normal map → Directional・Point・Spot → Cube Texture / IBL / 環境反射を実装した。[制作ロードマップ](llm-rendering-authoring-roadmap.md)のS4初回範囲であり、S4全体やUE相当の完成ではない。

契約とゲーム側C#例: [公開Normal map・Light・環境Cube v1](../spec/material-lighting-environment-v1.md)。LLMと人間は同じ型付きShader / Resource / Bindingと制作Jobを使う。通常制作でShader文字列、固定Pass列、Sample専用分岐を編集する必要はない。

## 実装した範囲

|順序|公開制作APIとGPU接続|今回の境界|
|---|---|---|
|1. Normal map|`MaterialNormalMapping.Decode` / `ToWorld`、TangentNormal / WorldDirectionの意味、Fragment derivativesのTBN、公開SurfaceとNormal MRTへの接続|正の接線Y、Data Texture。作者TangentのVertex保存やMikkTSpace一致は含まない。退化UVはupload前に拒否|
|2. 複数Light|不変の`RenderLight` / `RenderLighting`、最大16 Directional・Point・Spot、所有Light UBO、`MaterialLighting.Direct`、`RenderShaderBuilder.SetLighting`|線形RGBと明示した強度・距離・角度。新Lightの影要求は明示拒否。Light値・灯数だけの更新はCook / native Pipeline再作成なし|
|3. 環境反射|所有HDR `TextureCubeAsset`、6面・全mipの実Vulkan Cube、型付き`SampleCube`、CPUの静的`EnvironmentLighting.Bake`、`MaterialEnvironment.Radiance`|Diffuse irradiance/piとGGX prefilterを作り、解析的split-sumで合成。動的Probe / GIやBRDF LUTは含まない|

`ShaderMaterialSurface.LightingRadiance`へ直接光・IBL・独自の照明式を接続できる。指定した場合は既存のカメラLightと定数Ambientを置き換え、EmissionとExposureを別の契約どおり一度だけ適用する。空のLight集合では直接光を加えない。旧Surface・旧ABIの経路は保持する。

新Material resource ABI、schema7/8 IR、名前付きCube / Light Binding、現在値の所有DPV3を追加した。Texture2DとCubeは合計4 slot、numeric Parameterは16個の既存制限を使う。CubeのRGBA32F・filter・transfer対応は実Deviceへqueryし、不足は具体的に拒否する。Cubeの初回StageはFragment Surfaceのみで、一般Color / Computeへのsamplingを実装済みとは扱わない。

保存では、成功した現在FrameのMaterial Bindingを公開Sessionから取得し、現在のParameter / Light / Texture / Cubeと全mip・Cook製品を所有する。復元に元のShader source、Compiler、制作Bindingを渡す必要はない。Pipeline保存にScene Geometry / Transform / CameraやSimulation Stateは含まれず、別の所有Frame / 保存契約で管理する。Bake元の全provenanceを記録するAsset manifestは後続である。

## 確認結果

最終結果: [integration-v1/report.json](../artifacts/material-lighting/integration-v1/report.json)。Windows x64でlocked restore、CoreCLR build、NativeAOT publish、GPU実行、関連制作APIの回帰を直列で実施した。

|経路|新機能検査|関連制作API回帰|正常Renderer回収|
|---|---:|---:|---|
|CoreCLR|88成功|128成功|新機能15、回帰7。全live / allocation 0|
|NativeAOT|88成功|128成功|新機能15、回帰7。全live / allocation 0|

別PIDで復元する子processも正常終了し、Rendererのlive / allocation 0を確認した。今回のprobeのDevice欄は未記録であり、新たな機種認証を行ったとは扱わない。

主要な確認は次のとおり。

- 独立したTBN参照で通常 / mirrored UV / reflected world TransformのNormalを比較。Normal mapの公開MRTを後段Computeから実際に読んだ。退化UVや無効候補では旧Revisionと画像を保持。
- Directional / Point / SpotのGGX、距離減衰、range window、Spot coneを独立参照とlinear HDRで比較。16灯への値更新でnative UBO / Pipelineを保持。極小coneのf32 cosine幅と影要求を拒否し、非軸方向のraw値・hashを保存復元。
- 実Cube viewの6面をLOD 0 / 0.5 / 2で確認し、HDRと補間を比較。方向 / LODの値変更でnative Cube / Pipelineを保持。CUB1の全mip raw保存と公開copy隔離を確認。
- 一定HDR環境のDiffuse / GGX Bake保持、独立split-sum参照、黒いrough metalの有効性を確認。Normal map・複数Light・2つの環境Cubeを同一Surfaceで合成。
- 合成構成のDPV3は両Runtimeで87,372 bytes。現在Light値とNormal Data / 2つの全mip Cubeを保存し、別Rendererと別PIDで元制作参照なしに画像一致。通常Drawの画像readbackは0。

数値比較はfixture限定のabsolute tolerance 0.003を使う。ゲーム全般の画質や、UEとの画像同等性を保証する結果ではない。関連Catalogの32KiB出力予算、旧制作経路、失敗候補保持も回帰範囲で確認した。

探索Catalogは`render-authoring-v2`の16契約。新規IDは`material.normal-mapping`、`material.direct-lighting`、`material.environment`で、入力・Stage・制限・Capability・最小例へ辿れる。

```powershell
pwsh -NoProfile -File eng/shader.ps1 catalog --id material.normal-mapping
pwsh -NoProfile -File eng/shader.ps1 catalog --id material.direct-lighting
pwsh -NoProfile -File eng/shader.ps1 catalog --id material.environment

# OutputDirectoryには未作成の場所を指定する。GPUとBuildは排他で実行する。
pwsh -NoProfile -File eng/verify-material-lighting.ps1 -OutputDirectory artifacts/material-lighting/<new-run> -Gpu
```

最終runは既存の固定Shader fixture `artifacts/gpu-game-view/integration-v7/shaders/a`を`-ShaderDirectory`へ渡した。初回`normal-run-v1`の`PIPELINE_TENSOR_ID`は検査側のTensor名の誤りであり、名前を修正して再実行した。失敗runと段階ごとの成功runは保存している。

## 残る作業

新LightのShadow / culling / Clustered、作者Tangent / MikkTSpace、Cube Asset import・Bake provenance・再利用Cache、動的Probe / GI、BRDF LUT、一般Cube sampling Stage、透明や一般Material Closureは後続。Console / SDKへの今回の構成の統合確認、1080p / 長時間 / 安定60FPS、他Target実機、全旧回帰 / fresh clone / CI / 正式保存点、LLM制作成功率の測定は今回追加していない。

次の描画能力は、既存Depth・Normal / Roughnessを使う公開AO / SSRから、Motion / 再投影 / TAA、体積Fog / GIへ必要依存を選んで進める。機能ごとに標準C#での組立・変更・診断・所有保存を同時に接続し、上記未完領域を暗黙に完成扱いしない。
