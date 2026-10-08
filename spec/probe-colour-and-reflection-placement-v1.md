# Probe色差の分解・反射先を考慮した配置と遮蔽

2026-10-06。[方向・Box品質契約](static-probe-reflection-quality-v1.md)の後続。実測と残務は[進捗](../plans/probe-colour-and-reflection-placement-progress.md)を参照する。標準C#でSource、重要なreceiver/view、候補位置、遮蔽式を明示する。エンジン内部の固定Pass列やSample分岐の変更を通常制作へ要求しない。

## 色差の診断

`colour-decomposition`は既存AABB評価の保存済みSPB1を入力とする限定診断。新Bakeをせず、同じ公開Material／Cube／Jobからfull、lookup direction、Cube RGB、unit-Cube BRDF、sphere influence、world position、synthetic rampの7構成を描画する。2Camera、各77重要pixel、48×32の14 HDR出力を保存する。fullとGPU各部品の再合成、独立receiver座標と実GPU位置・方向の参照を分ける。

Synthetic rampは各face/mipにR=(x+.5)/size、G=(y+.5)/size、B=mip indexを格納する。隣接mipの両bilinear footprintが同faceの内部にあるpixelだけを使い、Cube投影／有限補間とmip mixを観察する。元のHDR値からfilter精度をfitしない。

`VulkanDeviceInfo.SubTexelPrecisionBits`／`MipmapPrecisionBits`はnullable。Forward Rendererが実Deviceの値を報告し、未報告Rendererはnullを返す。これらの値だけでCube投影や全filter段階の仕様適合を証明しない。診断passedは部品観測の完了であり、旧HDR基準0.006を満たした意味ではない。旧failed原本・許容値・Cube Asset・Bakeを維持する。

## GPUなしの反射先配置Inspect

`StaticProbeReflectionPlacement.Inspect(source, queries, candidates)`は作者提供のopaque・両面・affine triangle Sourceをコピーし、doubleのfirst-hitから次を返す。

- receiverの反射rayが当たった実形状、位置、Object／Entity／Mesh／instance／triangle出所。missは別に保持する。
- 候補Probeからreceiverまでと、実反射hitまでの可視性を別々に検査し、遮蔽物を返す。
- 近遠clipはCaptureの最大axis距離、influenceはsphere距離で個別判定する。Box方向の誤差、Box適用有無、clearance／near警告、pair Bake予算を併記する。
- いずれかの候補がreceiverと実hitの両方を見られるquery数を返す。これは候補集合の上限であり、実行時のdonor選択を自動化した結果ではない。

queryは1〜256、candidateは1〜8。実描画の1〜2 donor上限は変わらない。query Idは一意・1〜128文字。全vectorはfinite、Normal／TowardEyeの長さは0.0001より大きく、最大反射距離は0.0001〜1,000,000。候補は既存CaptureOptionsの検査を通す。違反は`PROBE_REFLECTION_QUERY_CAPACITY`、`PROBE_REFLECTION_CANDIDATE_CAPACITY`、`PROBE_REFLECTION_QUERY`、`PROBE_REFLECTION_CANDIDATE`で拒否する。

```csharp
var options = new StaticSpecularProbeCaptureOptions(
    "east", new Vector3(-.7f, -1.6f, 1), 8, 32,
    StaticDiffuseProbeSource.DirectAndEmissionOnly)
{
    DiffuseSize = 3, SpecularSize = 8, Samples = 32,
    NearPlane = .05f, FarPlane = 12,
    ParallaxBox = new(new Vector3(-3, -2.5f, -1), new Vector3(3, 2.5f, 3))
};
var queries = new[]
{
    new StaticProbeReflectionPlacementQuery(
        "important-mirror", receiverPosition, worldNormal, towardEyeDirection)
};
var observation = StaticProbeReflectionPlacement.Inspect(
    authoredScene.ToForwardFrameInput(), queries, new[] { options });
```

`DirectAndEmissionOnly`はSource選択の例。実Sceneに合ったbounds、Source、位置を作者が与える。triangle determinantの絶対値1e-12未満を除き、ray始点1e-7 world unitsとsegment終点の相対1e-5を許容する。非常に小さい形状・ほぼ平行な交差・inside-solid・透過／変形の厳密判定、GPU Captureの最新性、真のradianceやSimulationの権威ある結果を保証しない。

## 型付きBox出口の公開

`MaterialSpecularProbe.ProjectedPosition(builder, surface, probe)`はForward MaterialとDeferred G-buffer照明builderから`StaticProbeReflectionProjection`を返す。

|値|型／意味|契約|
|---|---|---|
|Position|Float3／WorldPosition|Box内は宣言AABBの反射ray出口。Box外は元receiver位置|
|Valid|Float／None|inclusive Box内なら1、外なら0|

Box無しは`PROBE_PARALLAX_BOX_REQUIRED`。境界の外向きrayは距離0、`abs(ray.axis)<=1e-8`の軸はexitを制限しない。実Sceneの反射hit、donor選択、Cube読取、fallbackをこのAPIだけでは追加しない。型／Stage／Graph所有権は通常の公開Shader契約で検査する。

作者は既存SPV Factorの入力位置を変更し、receiverの可視性とBox出口の可視性を明示的に組み合わせられる。

```csharp
var b = new RenderShaderBuilder(RenderShaderKind.Material);
var g = b.Graph;
var surface = b.MaterialSurface();
var probes = pairs.Select(p => p.Probe.SpecularProbe!).ToArray();
var visibility = pairs.Select((p, i) => StaticProbeVisibility.Bind(
    b, p.Visibility, p.Probe.DiffuseProbe, "visibility" + i)).ToArray();
StaticProbeCoverageBuilder coverage = context =>
{
    int i = context.ProbeIndex;
    var receiverFactor = visibility[i].Factor(context);
    var projected = MaterialSpecularProbe.ProjectedPosition(b, surface, probes[i]);
    var projectedFactor = visibility[i].Factor(
        context with { WorldPosition = projected.Position });
    var gate = g.Add(g.Multiply(projected.Valid, projectedFactor),
        g.Subtract(g.Constant(1f), projected.Valid));
    return g.Multiply(receiverFactor, gate);
};
var material = b.BuildSurface("reflection", surface with
{
    LightingRadiance = MaterialSpecularProbe.Radiance(b, surface, probes,
        outsideRadiance: new Vector3(.025f, .04f, .055f), coverage: coverage)
});
```

これは明示的に選ぶ近似対策。Box外は追加gateを1とし、通常receiver Factorだけを使う。Box出口は本当の反射hitとは異なるため、正常donorも拒否し得る。領域maskは既存`StaticProbeCoverage.HalfSpace`等で作者が加えられる。既存Radianceの既定式は変更しない。公開のCube／coverage／IRに収まるため、既存TPB2／DPVの所有保存・cold復元に接続する。保存上限を拡大しない。

## 発見と実行

`eng/engine.ps1 shader catalog --id material.specular-probe`から方向、ProjectedPosition、配置Inspectを発見できる。Catalogはv27／21契約、32KiB内。実行例のoutputは新directoryを使う。

```powershell
# GPUなし:公開Inspectと既知Workshopの候補比較。
eng/engine.ps1 render probe reflection-placement --output artifacts/my-placement-cpu

# 同Sceneの明示3pair Bakeと5構成×2CameraのGPU比較。
eng/engine.ps1 render probe reflection-placement --output artifacts/my-placement-gpu --shaders artifacts/render-resources/shaders-v1/a --gpu

# 旧品質原本のSPBを用いる限定色診断。GPU実行は明示操作。
eng/engine.ps1 render probe colour-decomposition --input artifacts/probe-reflection-quality/core-v3/probe-reflection-quality/aabb-room.spb --output artifacts/my-colour --shaders artifacts/render-resources/shaders-v1/a
```

CLIは重複引数、GPU／Shader組合せ、既存output、固定Shader欠落を検査する。通常Drawへ毎frame診断readbackを加えない。built NativeAOT製品には同じ`probe-reflection-placement`／`probe-colour-decomposition`コマンドを渡し、追加の`--engine-root`を指定する。
