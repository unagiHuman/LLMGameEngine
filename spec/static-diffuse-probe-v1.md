# Scene-local静的Diffuse Probe v1

2026-10-05の後続では[明示Shadow Capture](shadow-probe-capture-v1.md)を追加した。`IncludeDeclaredShadows=true`はtyped単一／Cascade mapを含み、既定falseは下記の影なし契約を維持する。

2026-10-04。「順番によろしく」の工程3で既存基盤に接続できる最初のGI。標準C#の制作JobでSceneを6方向へ描画し、既存のowned Cubeと型付きMaterial式へ渡す。確認結果は専用進捗へ記録する。

```csharp
var options = new StaticDiffuseProbeCaptureOptions(
    "room", new Vector3(0, 1, 0), 8f, 32,
    StaticDiffuseProbeSource.DirectAndEmissionOnly);
var baked = new StaticDiffuseProbeBakeJob().Bake(capturePackage, sourceFrame, options);
var shader = new RenderShaderBuilder(RenderShaderKind.Material);
var surface = shader.MaterialSurface();
var indirect = MaterialDiffuseProbe.Radiance(shader, surface, [baked.Probe]);
var definition = shader.BuildSurface("room-lit", surface with
{
    LightingRadiance = indirect
});
```

上は間接光だけを組み立てる最小例。直接光も使う場合は`shader.SetLighting(lights)`を呼び、`shader.Graph.Add(MaterialLighting.Direct(shader.Graph, surface), indirect)`を`LightingRadiance`へ指定する。独自Material / Passの制作入口を閉じず、専用エンジン描画分岐を追加しない。

## Captureと所有

`capturePackage`はRender / Outputが同じ正方形のForward → Toneだけのowned製品。Capture sizeは16〜64、Diffuse sizeは1〜16、積分sampleは1〜256の既存上限内。Post、Bloom / FXAA、History、UI、Ambient、Exposure変更、shadow、既存Cube照明は具体的に拒否する。任意Shaderが本当に直接光・Emissionだけかは作者の明示intentであり、自動的な物理分類はしない。

`CameraForFace`は`Cube.Direction`と一致する6つの90度Cameraを生成。専用Rendererの実linear HDR `extracted`を読み、Depth backgroundだけ明示BackgroundRadianceへ置換する。表示用Tone済み画像を再照明用Radianceへ戻さない。alphaはopaque 1。既存`EnvironmentLighting.Bake`のcosine hemisphere積分でirradiance / pi Cubeを作る。

Captureは制作時の6回だけで、通常描画ではGPU共有済みCubeをsampleする。実行中のSimulationへGPU結果を戻さない。Jobは呼出元threadが所有し、成功・途中失敗とも専用Rendererを破棄する。Cancellationはfaceごとの境界と積分前で検査する。結果の`ExplicitLinearTensorReadbackBytes`は6本のlinear Tensor取得分であり、Capture時のDepth / Color / ID / shadow診断readbackを含む総量ではない。

Sourceは実Geometry / index・Transform・Material値 / Binding・照明・owned製品・capture設定からhashを作り、CPU配列は独立copyする。`RequireCurrentSource`は同じhashを検査し、変更があれば`PROBE_CAPTURE_SOURCE_STALE`で拒否する。暗黙rebake・毎Tick hash検査はしない。StateSHAは作成時の出所であり、Simulation Tick変更だけを新Geometryと扱わない。

## Materialの公開式

`MaterialDiffuseProbe.Radiance`は1〜2個のProbe、intensity、outsideIrradianceを明示して組み立てる。Probeの中心と影響radiusはCube Captureのfar planeと別の意味。距離weightは`max(1 - distanceSquared / radiusSquared, 0)^2`、重複域はweight総和で正規化、総和1未満ではoutsideへfadeする。irradiance / piへBaseColorと`1-Metallic`を掛け、Emissionや直接光との合成は作者が指定する。法線は公開World Normalを使う。

便利APIが使用する資源は通常のtyped Cube Binding。Texture2D＋Cube合計4枠は維持する。既存IBL便利APIはDiffuse＋Specularの2枠を使うため、IBL＋NormalMap＋local Probeなら1 Probeまで。2local Probe＋IBLはNormalMapなしで4枠。未対応資源を黙って削除しない。

## 保存と限定範囲

生成したMaterialのShader / Cube / 現在Uniformは通常のowned DPV3 / DPV4で保存できる。Probe作成時の位置・radiusはShader宣言へ入り、Bake由来のCube bytesも所有する。Probe作成provenance objectの保存形式は別で、DPV内へ作成履歴を完全保存する実装ではない。所有描画製品の復元に元Scene / Bakeを要求しない。

静的・固定位置・Diffuseだけ。影付きCapture、壁越し漏れ防止のvisibility、動的更新・複数bounce、Lightmap、specular reflection probe、scene全体の自動Probe配置、Cascade、UEのGI全体、他Target実行は後続。作者がProbeを更新せずSceneを動かせば古い照明になる。未対応を暗黙に同等品質の代替へ変えない。
