# 静的ProbeのDepth補正と明示fallback

2026-10-06。[Box・配置・遮蔽契約](probe-colour-and-reflection-placement-v1.md)の後続。標準C#で保存済みDepthを使う補正と、その失敗時の処理を構築する。[実測と残務](../plans/probe-depth-parallax-progress.md)に品質と確認範囲を記録する。

## 公開API

`StaticProbeVisibilityBinding.TraceReflection(builder, surface, options)`はForward MaterialとDeferred G-buffer照明builderを受ける。`TraceRay(origin, direction, options)`は同じGraphのWorldPosition／WorldDirectionを明示入力する。後者は現在のSurfaceを要求せず、非zero方向を正規化する。SPV Bindのexact Probe照合とGraph所有権を維持する。

`StaticProbeDepthParallaxOptions`の既定はSteps16、RefinementSteps4、MaxDistance8、OriginBias0.05、MaximumBracketWidth0.04、AxisBias0.02。Stepsは8／16／32、refineは0〜4。MaxDistanceは0.0001〜1,000,000、OriginBiasは0以上かつMaxDistance未満、幅予算は0より大きくMaxDistance以下、AxisBiasは0〜1,000,000。全floatはfinite。違反は`PROBE_DEPTH_PARALLAX_OPTIONS`で拒否する。AxisBiasは既存SPVのworld-axis距離であり、ray厚みではない。

|結果|型／意味|契約|
|---|---|---|
|Position|Float3／WorldPosition|hitは最後に可視だったbracket端。missは入力origin|
|Direction|Float3／WorldDirection|hitはPosition−Probe位置の単位方向。missは入力rayの単位方向|
|Hit|Float／None|保存shellの収束条件を満たすと1、それ以外0|
|Distance|Float／None|入力ray上の距離。missは0|
|BracketWidth|Float／None|最終区間の幅。missは0|

## 探索と限界

`t_i=OriginBias+(MaxDistance−OriginBias)*i/Steps`のSteps+1点で既存SPV Factorを読む。近遠Capture範囲内の隣接点について最初の可視1→不可視0を選び、refine回の二分探索を行う。始点が不可視でも、後に隣接した可視→不可視を観測すれば区間を作れる。範囲外によるFactor0をhitとして採用しない。refine中にCapture範囲を逸脱するとmissを維持する。

最終両端が範囲内、幅が予算以下、Probeから補正位置へのdeltaが非zeroのときだけHit1を返す。有限性のsticky候補拒否は既存Divide／Factorへ接続する。零ray・NaNを有限なmissとして受理しない。現在のGraphはeagerなのでhit後も全sampleを実行し、既定21 sample／donorが発生する。新GPU資源、Shader ABI、現在Sceneの幾何queryをこのAPIへ追加しない。

SPVにはProbeから見えた最初の面しかない。Depth shellのsilhouetteやtexel境界の不連続も1→0を作り得る。Hit1は実Scene rayがその面に当たった保証ではなく、隠れた面・薄い形状・未Capture範囲を復元しない。Sourceの最新性照合も別の明示操作である。方向誤差、誤hit、見落とし、fallback数を同じ実triangle参照で評価する。

## 公開C#の構成例

```csharp
var b = new RenderShaderBuilder(RenderShaderKind.Material);
var g = b.Graph;
var surface = b.MaterialSurface();
var visibility = pairs.Select((p, i) => StaticProbeVisibility.Bind(
    b, p.Visibility, p.Probe.DiffuseProbe, "visibility" + i)).ToArray();
var traces = visibility.Select(v => v.TraceReflection(b, surface)).ToArray();
var radiance = MaterialSpecularProbe.Radiance(
    b, surface, pairs.Select(p => p.Probe.SpecularProbe!),
    outsideRadiance: new Vector3(.025f, .04f, .055f),
    coverage: c => visibility[c.ProbeIndex].Factor(c),
    sampleDirection: c => g.Lerp(c.DefaultDirection,
        traces[c.ProbeIndex].Direction, traces[c.ProbeIndex].Hit));
var material = b.BuildSurface("reflection", surface with { LightingRadiance = radiance });
```

新しい`StaticSpecularProbeDirectionBuilder`はdonorごとのGraph／Surface／Probe／index／WorldPosition／ReflectionDirection／DefaultDirectionを受け、typed WorldDirectionを返す。`DefaultDirection`は既存Box補正込み、`ReflectionDirection`は未補正ray。所有権・型・意味は通常のShader接続で検査し、不正な返値を無視しない。callback未指定なら既存Radianceの生成経路を保持する。

作者は次のfallbackを明示的に選ぶ。

- **Box**：上の例。補正miss時は既存AABB方向を使う。
- **同Cubeの未補正ray**：`c.DefaultDirection`を`c.ReflectionDirection`へ変える。追加Texture不要。
- **outside色**：coverageを`Factor(c) * traces[c.ProbeIndex].Hit`へ変える。補正できないdonorを除き、既存outsideRadianceへ不足重みを接続する。この値は既にshadingされたLinearColorであり、incident Cube RGBではない。

現在のMaterial Texture上限4の中で2Specular＋2SPVを使用する。別environment Cubeを加える構成は上限不足として明示拒否する。SSRは公開Color／Resource Passで別に組めるが、本比較のreceiver専用Sceneに画面内のWorkshop反射先が無いため、SSR品質を証明しない。full Sceneでの追加比較を別工程にする。

保存は既存TPB2のexact Factor経路・SPV receipt検査を通す。新しいNative helperは`depthProbe*`であり、既存`staticProbeVisibility*`の検査を緩めない。IRやCook製品の増分も既存DPV／TPB2 512KiBへ含める。Graphの4096node／32Native、Materialの4Textureを維持し、複雑な追加構成が予算を超えれば拒否する。

今回のC32／Specular8比較では2donor DPVは398,721bytesで受理するが、全Assetを所有するTPB2は既存512KiBを超え明示拒否する。単一donorの同補正TPB2は334,824bytesでcold復元を確認した。2donor owned保存やConsole採用まで完了したとは扱わない。

## 発見と実行

Catalogの`material.specular-probe`からTraceReflection／TraceRay、options／result、direction callbackを取得する。本資料は同Catalogの[既存品質契約](static-probe-reflection-quality-v1.md)から参照できる。

```powershell
# 保存済みpaired Assetの照合とForward／Deferred式生成。GPUなし。
eng/engine.ps1 render probe depth-parallax --input artifacts/probe-colour-and-placement/placement-integrated-core-v1 --output artifacts/my-depth-cpu

# 同じCubeを再Bakeせず、4構成×2Cameraと明示診断を比較。
eng/engine.ps1 render probe depth-parallax --input artifacts/probe-colour-and-placement/placement-integrated-core-v1 --output artifacts/my-depth-gpu --shaders artifacts/render-resources/shaders-v1/a --gpu
```

これは既知Workshop・saved east/north pairの限定比較入口。outputは新directoryを使う。通常Drawに診断readbackを加えず、比較時だけ入力位置／方向とtrace結果／HDRを取得する。旧色差のfailed2条件・HDR0.006基準は維持する。
