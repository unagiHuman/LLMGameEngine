# Shadowを含む静的Probe Capture v1

2026-10-05。「つぎよろ」の次工程。既存の6面Forward HDR Captureへ、公開C#で宣言したDirectional Shadowを明示接続する。独自のProbe専用Lighting／Shadow Shaderは追加せず、Material／Pass／Resourceとowned Packageを使う。

既存の[Diffuse Capture契約](static-diffuse-probe-v1.md)と[Specular Capture／照明契約](static-specular-probe-v1.md)を基礎とし、本書はShadow opt-inの追加範囲を定める。

後続の[Shadow現在値更新](shadow-projection-values-v1.md)でProjection／Camera値を明示更新できる。生成済みProbeはcreation sourceを保持し、更新後は既存stale検査を使う。暗黙再Bakeやprovenance単独保存は追加しない。

## 公開制作入口

```csharp
// capturePackage は公開Jobで構築・保存した正方形Forward→Tone製品。
// MaterialのLightingRadianceが、同ComposerのShadow Visibilityを消費する。
var options = new StaticSpecularProbeCaptureOptions(
    "room", new Vector3(0, 1, 0), 6, 32,
    StaticDiffuseProbeSource.DirectAndEmissionOnly)
{
    DiffuseSize = 4, SpecularSize = 16, Samples = 64,
    IncludeDeclaredShadows = true
};
// sourceFrame.ShadowEnabled はfalse。名前付きproducerの実行とは別の旧flag。
var baked = new StaticSpecularProbeBakeJob().Bake(
    capturePackage, sourceFrame, options, cancellation);
StaticSpecularProbeBakeJob.RequireCurrentSource(
    baked.Probe, capturePackage, sourceFrame, options);
// MaterialSpecularProbe / MaterialDiffuseProbeの公開式で、
// ForwardまたはDeferredの照明へ生成済みCubeを合成する。
```

Diffuse／Specular両CaptureOptionsへ`IncludeDeclaredShadows`を追加。既定falseは従来の影なし契約とShadow拒否を維持する。trueはPackage所有のtyped Directional producerを1つ要求し、単一Mapまたは1〜4 Cascade、既存Nearest／3×3 PCF・bias・split・blendをそのまま使う。Materialに宣言したVisibility／直接光／Emissionの意味は作者の責任であり、任意Shaderの光学的分類を自動推論しない。

## Raster CameraとShadow選択Camera

`ForwardScene.DirectionalShadowSelectionCamera`は任意の明示Camera。制作Jobへ渡す所有Snapshotは`frame.WithDirectionalShadowSelectionCamera(camera)`で作れる。nullの場合は従来通りScene.CameraをCascade宣言と照合する。明示時は、このCameraが宣言済みSelectionViewのEye／ViewDirectionと一致することを検査する。通常Viewのcamera移動で必要な再Fit／candidateを黙って省かない。

Probe Bakeはsourceの明示SelectionCamera、なければsource.Scene.Cameraを固定する。その上で6面のRaster Cameraだけを交換する。六面ごとにCascadeを再Fit・再Cookしたり、通常のCascade検査を削除したりしない。一般の複数View描画も同じScene入力を使える。Preview入力・private prepared assetへのBindでも明示Cameraを保持する。

これは既存Mapが全方向のgeometryを必ず覆う契約ではない。Map外／slice外は既存のlit規則。作者はCapture対象を覆うprojection・splitを宣言する。画面Camera向けfitをそのままCube全方向の品質保証にしない。Projectionを現在値で更新する工程は別に残る。

## 検査・所有・出所

- enabled時のtyped producer不在は`PROBE_CAPTURE_SHADOW_PRODUCER_REQUIRED`。旧`ShadowEnabled=true`は`PROBE_CAPTURE_SHADOW_UNSUPPORTED`。宣言と選択Cameraの不一致は`RENDER_SHADOW_CASCADE_VIEW_MISMATCH`。
- Deferred source、Post／History／UI、Ambient／Exposure変更、再帰Cube照明、extent／数値不正は既存の具体診断で拒否する。準備検査をnative作成前に行う。
- Mesh／index／Material CPU配列を独立copyし、immutable Shader Binding／Shadow宣言を所有する。1つの専用Rendererで6 faceを取得し、成功・途中例外・cancelでfinally Disposeする。Shadow mapの要求時診断は公開Rendererから取得し、Bake結果へ毎回余分なmap readbackを付けない。
- `ExplicitLinearTensorReadbackBytes`は6 × CaptureSize² × 16だけ。Depth／IDなどの診断転送を含む総readback量とは分ける。通常の生成済みCube描画でBake／readbackをしない。
- provenanceは`Shadows=true`、`ShadowDeclarationSha256`、`ShadowSelectionSha256`を持つ。source hashは実CastShadow／transform／Material現在値／Package製品に、enabled時だけversion付きpolicy／宣言／選択を加える。旧影なしhashのbytesは維持する。無関係なRaster Camera変更と、照明選択の変更を分ける。
- `RequireCurrentSource`は編集を検査し、staleを拒否する。暗黙再Bakeしない。生成済みCubeを含む描画製品は既存DPVで保存・cold復元できる。creation provenance objectの独立codec・再Bake recipe保存は後続。

## 今回の主要確認

単一Map／3 Cascade × Nearest／3×3 PCFを、独立room／caster ray交差と実map depthからのCPU samplingで比較する。直接光・Emissionを分けた公開Lambert recipeを使い、caster flagだけの変更でgeometryを保ってCaptureを比較する。同じ実HDR CubeのDiffuse／GGX全mip積分、生成済みProbeのForward／Deferred照明・所有保存・別PIDcold復元・通常画像転送0・正常資源回収を確認する。

これは限られたSceneの数値検査であり、一般GI品質、遮蔽物漏れ防止、動的更新、多bounce、UE全体、1080p性能・Console統合・他Targetの完成ではない。結果は[専用進捗](../plans/shadow-probe-capture-progress.md)へ記録する。
