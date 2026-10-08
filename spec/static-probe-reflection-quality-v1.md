# 静的Probeの反射方向・Box parallax品質評価

2026-10-06の追加: [保存Depth shellの有界補正と明示fallback](probe-depth-parallax-v1.md)。CatalogのTraceReflection／TraceRay、options／result、StaticSpecularProbeDirectionBuilderは同契約を参照する。実Scene hitの保証と保存済みDepthの補正を区別し、既存の色差基準を維持する。

2026-10-06の後続で[色差の部品分解・反射先配置と遮蔽](probe-colour-and-reflection-placement-v1.md)を追加した。Catalogが示す`MaterialSpecularProbe.ProjectedPosition`と`StaticProbeReflectionPlacement.Inspect`の契約・公開C#例は同資料にある。[結果](../plans/probe-colour-and-reflection-placement-progress.md)では差をCube samplingへ局在し、明示対策の効果と正常寄与を失う代償を記録する。本書の旧HDR2条件failed／0.006基準は維持する。

2026-10-06。[Console配置・Capture条件](development-probe-authoring-v1.md)の後続。数学契約の一致と、実形状に対する近似品質を別に評価する。一般GIやpath tracingの完成条件ではない。

## 公開方向API

`MaterialSpecularProbe.SampleDirection(builder, surface, probe)`はForward MaterialとDeferred G-buffer照明builderを受け、通常の`Radiance`が使う同じtyped `WorldDirection`を返す。実Surfaceのnormalとsurface→eye方向から反射方向を作り、Box内なら宣言AABBのexit点からCapture位置への補正を行う。Box外とbox無しは元の方向を使う。

```csharp
var b = new RenderShaderBuilder(RenderShaderKind.Material);
var surface = b.MaterialSurface();
var direction = MaterialSpecularProbe.SampleDirection(b, surface, probe);
var specular = MaterialEnvironment.SpecularRadiance(
    b.Graph, surface, b.Cube("room", probe.SpecularCube),
    probe.SpecularCube.MipCount, b.Graph.Constant(1f),
    b.Graph.Constant(0f), sampleDirection: direction);
var material = b.BuildSurface("reflection", surface with { LightingRadiance = specular });
```

これは一つのCubeを明示接続する例。sphere／coverage重み、複数donor合成、outsideRadiance、intensityが必要なら既存`MaterialSpecularProbe.Radiance`を使う。方向APIだけではこれらを加えない。roughness LODやBRDFも別の契約である。方向を独自式や診断出力へ接続でき、固定Pass列・特定Sample・新しいShader ABIは要求しない。既存`Radiance`の生成式は維持する。

## 評価の独立参照

- 反射rayは、receiver平面についてeyeを鏡像へ移し、鏡像eyeからreceiverへの向きを参照とする。
- 閉じたAABB室では12triangleのdouble交差から実hit点を求め、hit−Capture位置とBox有無の方向誤差を比較する。
- 斜め壁・柱・戸口を含むSceneも同じtriangle first-hitで比較し、Box境界より先の遮蔽物や非AABB形状の残る誤差を記録する。
- Capture位置から実hitが見えるかの別ray照合と、有限Cubeの解像度・sampling誤差を区別する。理想hit方向から同じCubeを読む対照も、真のreceiver radianceではない。
- Camera、receiver、roughnessを変え、公開ShaderのGPU出力と式の契約一致を確認する。品質値を成功判定へ合わせて補正しない。

評価用Cube参照は、面の両軸外に出るbilinear tapを3つのincident faceのcorner texel平均として扱う。[VulkanのCube corner規則](https://docs.vulkan.org/spec/latest/chapters/textures.html)の推奨処理であり、仕様は条件付きで別処理も許す。数値一致は今回のDeviceについて評価する。既存の`TextureCubeAsset.Sample`、Bake積分、旧検査の単一面corner参照をこの評価に合わせて変更しない。

## 近似と適用範囲

Boxはworld-aligned AABBだけを表す。面／edgeの境界も内部として扱い、外向きrayの距離0を許す。`abs(ray.axis) <= 1e-8`の軸はexitを制限しない。この平行近似は面の直内側では正確なtriangle rayと異なる場合がある。全座標・全方向の完全一致を約束しない。

roughnessは既存GGX-prefilter CubeのLODとsplit-sum BRDFへ接続する。単一補正方向で既に畳み込んだCubeを読むため、receiver位置で全GGX lobeを再積分した結果ではない。高roughnessで差が小さくても、光漏れ・遮蔽・反射featureが正しくなった証明にはならない。

不規則な部屋には適切なdonor配置、明示coverage、複数Probe等を作者が選ぶ。自動Probe配置、exact reflection tracing、動的更新、multi-bounce、透過／変形、長期性能は別工程である。実測結果と次の判断は専用進捗へ記録する。

## 発見と実行

API Catalogの`material.specular-probe`から方向APIと本契約を取得する。[実測・未解決条件](../plans/static-probe-reflection-quality-progress.md)は方向品質、GPU色照合、回収を分けて記録する。最終測定は両RuntimeともHDR2条件が基準を超えるため、全passedとして扱わない。

```powershell
# CPU参照controlと実API探索の確認。GPU品質は測らない。
eng/engine.ps1 render probe reflection-quality --output artifacts/my-reflection-cpu

# 公開CLI:固定Shaderを明示し、CoreCLR製品を依存照合して用意する。
eng/engine.ps1 render probe reflection-quality --output artifacts/my-reflection-gpu --shaders artifacts/render-resources/shaders-v1/a --gpu

# BuildとGPUを排他にし、既にBuildした製品を一回だけ比較する。
eng/verify-static-probe-reflection-quality.ps1 -OutputDirectory artifacts/my-reflection-native -ProductDirectory artifacts/probe-reflection-quality/products/native-v3 -ShaderDirectory artifacts/render-resources/shaders-v1/a -Runtime NativeAOT -Gpu
```

Outputは新directoryにする。GPU数値契約の失敗も全品質観測を保存して終了code1を返す。CaptureやCookを伴うGPU評価は明示操作で、通常Drawへ毎frame診断readbackを追加しない。
