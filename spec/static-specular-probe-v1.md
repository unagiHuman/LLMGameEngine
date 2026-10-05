# Static Scene-local Specular Probe v1

2026-10-05の後続は[明示Shadow Capture](shadow-probe-capture-v1.md)。`IncludeDeclaredShadows=true`で同じShadow付きHDR CubeからDiffuse／Specularを生成し、既定falseは下記の影なし契約を維持する。

2026-10-05。標準 C# の creation job と公開 Material / G-buffer lighting recipe を追加する限定契約。実装と検証結果を分け、対応する進捗資料の実行結果を参照する。

## 範囲と依存

- `StaticSpecularProbeBakeJob` は既存 `StaticDiffuseProbeBakeJob` の実 HDR 6 face capture を一度行い、その同じ captured Cube から `EnvironmentLighting.Bake` の cosine diffuse と GGX-prefiltered specular mips を作る。Specular mip ごとに追加 GPU capture は行わない。
- 現在の capture source は明示 `DirectAndEmissionOnly`、Forward、単一 View、opaque、16〜64 square。Shadow のない実直接照明と Emission を作者が指定する。任意 Shader が source intent に従うか自動推論しない。
- 新 Specular wrapper は Deferred capture を `PROBE_CAPTURE_PIPELINE`、既存 capture は Shadow 有効を `PROBE_CAPTURE_SHADOW_UNSUPPORTED`、Cube lighting を含む再帰入力を既存の具体診断で拒否する。Shadow を黙って除いた GI として扱わない。
- 生成後の通常描画は既存 GPU Cube / typed Shader / Material / G-buffer lighting の実行だけで、Bake・CPU convolution・image readback を毎 frame 行わない。GPU pixel を Simulation へ戻さない。
- 動的 GI、visibility、影付き多重反射、遮蔽物漏れ対策、Reflection Capture 更新 scheduler、一般光源 Probe capture、一般動画品質は後続。AABB parallax は room reflection の近似で、実 geometry tracing ではない。

## 公開 creation API

`StaticSpecularProbeCaptureOptions(Id, Position, InfluenceRadius, CaptureSize, Source)` の init 値:

|値|既定 / 範囲|意味|
|---|---|---|
|`DiffuseSize`|4 / 1〜16|irradiance / pi の 1 mip Cube|
|`SpecularSize`|16 / 1〜64|GGX prefilter、`TextureCubeAsset.FullMipCount(size)` の全 mips|
|`Samples`|64 / 1〜256|固定 Hammersley convolution の bounded サンプル数|
|`NearPlane`, `FarPlane`|0.05 / 64|capture 用。near > 0、far > near、far <= 1,000,000|
|`BackgroundRadiance`|0|実 Depth が clear の texel に入れる非負 Linear HDR|
|`ParallaxBox`|null|optional world-aligned AABB|

Influence は capture far plane と別の world sphere。有限 center の各座標絶対値 <= 1,000,000、radius は 0.0001〜1,000,000。`StaticProbeParallaxBox(Minimum, Maximum)` は各座標有限 / 絶対値 <= 1,000,000、各辺 >= 0.0001、capture position は厳密に内部。`PROBE_SPECULAR_BOUNDS` / `PROBE_PARALLAX_BOX` で不正値を拒否する。共通 capture options の既存診断を維持する。

```csharp
var options = new StaticSpecularProbeCaptureOptions(
    "room", new Vector3(0, 1, 0), 6, 32,
    StaticDiffuseProbeSource.DirectAndEmissionOnly)
{
    DiffuseSize = 4, SpecularSize = 16, Samples = 64,
    ParallaxBox = new(new(-4, 0, -4), new(4, 4, 4))
};
var result = new StaticSpecularProbeBakeJob().Bake(
    capturePackage, sourceFrame.ToForwardFrameInput(), options, cancellation);
var probe = result.Probe;
StaticSpecularProbeBakeJob.RequireCurrentSource(
    probe, capturePackage, sourceFrame.ToForwardFrameInput(), options);
```

`Bake` は owner thread で実行する。結果は `Probe`, `CapturedRadiance`, `CapturedFaces`, `ExplicitLinearTensorReadbackBytes`, `Teardown` を返す。明示 tensor readback bytes は 6 × CaptureSize² × 16 で、creation 中の他の診断転送や全 GPU メモリと区別する。Capture renderer は例外・cancel を含め既存 finally で回収する。

`StaticSpecularProbe` は `Id`, `Position`, `InfluenceRadius`, `DiffuseProbe`, `Environment`, `SpecularCube`, optional `ParallaxBox`, `Provenance`, `ContentSha256` を公開する。Cube は deep-owned / immutable、face export は copy。Environment の diffuse Cube と既存 `DiffuseProbe.DiffuseCube` は同じ生成値であり、別の capture ではない。

`StaticSpecularProbeProvenance` は既存 capture provenance、specular size、combined source hash、specular Cube hash、Environment hash を保持する。`RequireCurrentSource` は現在の実 geometry / transforms / material / lighting / capture products / options と prefilter size / box を比較し、変更は `PROBE_CAPTURE_SOURCE_STALE` として拒否する。変更後に自動 rebake しない。旧 capture の input snapshot / simulation binding と derived Cube hash は別物。

## 公開 Shader 制作

Forward と Deferred は同じ式、既存 ABI の Cube sampling を使う。

```csharp
// Forward: Scene の Material を公開 Job/Composer で登録する。
var b = new RenderShaderBuilder(RenderShaderKind.Material);
var surface = b.MaterialSurface();
var reflection = MaterialSpecularProbe.Radiance(b, surface, new[] { probe });
var diffuseGi = MaterialDiffuseProbe.Radiance(b, surface,
    new[] { probe.DiffuseProbe });
var material = b.BuildSurface("roomSurface", surface with
{
    LightingRadiance = b.Graph.Add(reflection, diffuseGi)
});
// c.Material("paint", material); c.Forward("scene", "world", "view").Color

// Deferred: captured same-pixel Surface を Compute lighting の式に使う。
var d = new RenderGBufferLightingBuilder(RenderGBufferLayout.Standard);
var specular = MaterialSpecularProbe.Radiance(d, d.Surface, new[] { probe });
var diffuse = MaterialDiffuseProbe.Radiance(d, d.Surface,
    new[] { probe.DiffuseProbe });
var lighting = d.BuildRadiance("roomLighting", d.Graph.Add(specular, diffuse));
// c.Deferred("scene", "world", "view", lighting).Color
```

上記は間接成分だけの最小式。直接照明は `MaterialLighting.Direct` 等を作者が加える。Forward `BuildSurface` の Surface Emission と Deferred `BuildRadiance(addEmission: true)` の Emission は既存契約通り別に一度加算する。

`MaterialSpecularProbe.Radiance` は `RenderShaderBuilder` / `RenderGBufferLightingBuilder` の両 overload、`surface`, `IEnumerable<StaticSpecularProbe>`, `intensity = 1`, `outsideRadiance = default`, `name = "reflection"`。1〜2 donor、unique ID。1 donor は specular Cube 1 binding を使う。Name は ASCII Shader 識別子 / 32文字以内、intensity / outside は有限非負。不正な donor / 値 / name を具体拒否する。

- world position の重み `max(1 - distance²/radius², 0)²`。
- 各 donor の roughness explicit LOD = roughness × (mipCount - 1)。既存 Environment の analytic split-sum specular BRDF を掛ける。
- `(weightedSum + outsideRadiance × max(1 - totalWeight, 0)) / max(1, totalWeight)` を intensity で scale。
- `outsideRadiance` は既に shading 済みの出力 LinearColor で、incident illumination や diffuse irradiance ではない。
- Box 内では reflection ray の AABB 正の exit point と capture center から Cube direction を求める。Box 外は元の reflection direction。ほぼ平行な軸は exit を制限せず、ゼロ除算をしない。

低水準の公開 `MaterialEnvironment.SpecularRadiance(graph, surface, specular, specularMips, intensity, worldToEnvironmentYaw, sampleDirection = null)` は specular だけの式を返す。任意の型付き world-direction を `sampleDirection` に接続でき、未指定時は Surface reflection。World-to-environment yaw は radians。全 IBL の旧 `MaterialEnvironment.Radiance` も同じ五つの pure Native functions を再利用し、旧式の node order / source / ABI を維持する。

既存 `MaterialDiffuseProbe.Radiance` の Forward overload は維持。追加 Deferred overload は同じ sphere blend / outside irradiance / pi / metallic diffuse reflectance を captured same-pixel Surface で組む。Native pure helper は Fragment または G-buffer Compute の正しい Stage に限定する。

## 保存・診断の境界

既存 `RenderAuthoringJob.SaveCurrent` / DPV3・DPV5 は Shader IR、Cook products、local center / radius / box constants、current uniforms、全 face / mip の Cube を deep-owned closure として保存する。cold / 別 PID restore は capture source / creation probe object / author C# を必要としない。Shader capacity / Cube bounds / 既存 owned package 容量は維持する。

**Creation Probe provenance と source-current 検査 object の standalone codec は今回追加しない。** Pipeline 保存は生成済みの描画製品を保存するもので、creation recipe / capture provenance を再構築する保存ではない。Pipeline を restore しただけで現在 Scene の Probe が最新と認証しない。編集時の invalidation / rebake は保持した creation probe/options に明示 `RequireCurrentSource` を呼ぶ。

公開 Catalog、Shader diagnostics / source map、Cube content hash、Composition / actual Pass Inspect、必要時 Capture / `extracted` tensor read を既存入口として使う。描画の成立や GPU 数値検査と LLM 制作成功率を区別する。

## 限定検証入口

PipelineProbe の `static-specular-probe --output <new> --engine-root <repo> [--gpu --shaders <products>]` と `static-specular-probe-restore`。16²、2 capture positions、GGX samples32 / specular8 の bounded fixture で実6面HDR、独立 Cube projection / convolution / BRDF / ray-AABB / sphere blend、Forward・Deferred / diffuse GI、roughness、通常転送0、owned cold / 別PID、source stale / 明示拒否 / 回収を検査する。

旧 diffuse source の固定参照は既存 `artifacts/static-diffuse-probe/integration-v1/run-CoreCLR/cook/` の実装前 SHA-256。`cook-0003` は1 donor（`89304036…`）、`cook-0004` と `local-probes.dpv` は2 donor（`a0781dd7…`）で別の source。旧 owned IR の CPU source generation と、同じ公開 old helper recipe の新 generation を各対応 source と比較する。旧 GPU suite の全面再実行、跨 Runtime Cube bytes 同一、性能・長期安定60、一般 GI 品質の認証は含まない。
