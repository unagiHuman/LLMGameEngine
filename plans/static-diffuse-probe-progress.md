# Scene-local静的Diffuse Probe GIの進捗

2026-10-04。「順番によろしく」の工程3で、既存公開Material / Cube基盤に接続できる静的GIを追加した。[契約・C#例](../spec/static-diffuse-probe-v1.md)、[空間・TemporalとConsole統合](spatiotemporal-screen-space-progress.md)を参照。新Light Shadow / Cascadeの完成ではない。

`StaticDiffuseProbeBakeJob.Bake`は独立所有Sceneから6方向の実linear HDRを描画し、既存のcosine hemisphere積分でDiffuse irradiance / pi Cubeを作る。`MaterialDiffuseProbe.Radiance`は公開World Position / Normal・Cube Sampling・Uniformの式で1〜2個のProbeを合成する。中心・radius・距離fade・重複正規化・outside・intensityを作者が指定し、直接光やEmissionとの合成を公開C#で組み立てる。通常描画にCaptureを追加しない。

`RequireCurrentSource`はGeometry / index・Transform・Material / Binding・照明・owned製品・設定をhashで検査する。暗黙rebakeなし。宣言・Cube bytes・現在値は通常のowned描画製品へ入り、元Scene / C# / Bakeなしで復元する。作成時provenance objectの完全な保存形式は別の残務。

## Windows主要経路

`artifacts/static-diffuse-probe/integration-v1/report.json`は成功。CoreCLR・NativeAOT各54検査、各parent正常Renderer 8と別PID復元1のlive / allocation 0。

- 全6 Cameraの方向を独立projectionで照合。
- 16×16×6 face、Point GGX直接光＋面別Emissionを独立HDR参照で照合。最大差4.7683716e-7、全1,536 pixelがTone前のHDR。
- Cube境界を含む独立sampling / cosine積分参照の最大差0。
- 2位置で計12面を作成し、1・2 Probeの距離fade・outsideと重複正規化の実GPU HDRを独立参照で照合。
- Geometry編集後のstale、shadow付きCapture、extent不一致、重複donorを具体的に拒否。
- 公開Cube配列の隔離、通常Drawの画像転送0、現在owned製品のin-process / 別PID復元で色全bytes一致を確認。

所有payloadはCoreCLR 51,961 B、NativeAOT 51,962 B。512KiB上限を維持。各Runtimeの作成Cube hashは異なるため、跨RuntimeのCube全bytes一致は認証していない。独立参照の数値精度と、同Runtimeで保存した製品の完全復元を区別する。GPU / Bakeのfloat結果はSimulationへ返さない。

公開Catalogは`render-authoring-v8`、17契約、CLI出力32,177 UTF-8 bytes（LF込み）。32KiB上限内で、統合Screen helperと静的ProbeのAPI / 制限 / 契約を既存entryへ反映した。取得は`--shader catalog --id screen-space.effects`、`--shader catalog --id material.environment`。読み取りだけでDevice検査済みとはしない。

## 確認入口と残る工程

```powershell
pwsh -NoProfile -File eng/verify-static-diffuse-probe.ps1 `
  -OutputDirectory artifacts/static-diffuse-probe/<new> `
  -ShaderDirectory <fixed-pipeline-shaders/a> -Runtime Both
```

Build / GPUは排他。限定fixtureと主要経路の確認であり、全旧回帰 / clone / CI / 正式保存点を追加認証していない。一般Scene品質、壁越し漏れ防止、shadow Capture、複数bounce、動的GI、Lightmap、specular reflection probe、他Target、一般ゲームへの自動配置やLLM制作効果は後続。

影は新Light別の公開Depth producer / Resourceとtyped visibilityから進める。[次工程の追加計画](../spec/shadow-resource-extension-plan.md)へ必要なIR / Material新ABI / Graph / native Bindingを保存した。CascadeにはMapごとの独立投影UBOまたはmatrix tableが必要。既存単一Camera Mapを全新Lightへ流用しない。
