# 波・泡・光学の公開C# Shader部品 V1

`OceanShaderComponents` は [型付きShader部品](shader-components-v1.md) の公開契約に従い、既存のTidal Coveの式を組み合わせ可能な標準C#部品へ移したライブラリである。`Engine.Rendering.Vulkan` 名前空間から利用する。波、泡、光学の構成は制作者が選び、同じ型・座標意味を持つ自作の `ShaderComponent<TInput,TOutput>` へ交換できる。新たな独自Shader言語や固定Pass列を導入しない。

V1の4部品は型付き算術だけを生成し、Native関数、sampled resource、Pass、Historyを追加しない。Compute／Vertex／Fragmentの宣言を受け付ける。これは各Stageでの純算術の制作契約であり、実Device、全Target、任意のGeometry／Material実行経路を認証するものではない。入力を生成する側のresource・Stage・capacity契約は別途満たす。

| Factory | 入力 | 出力・方針 |
| --- | --- | --- |
| `CreateDepthEnvelope(fullWaveDepth)` | `OceanDepthEnvelopeInput(HeightGradient, GroundHeight, GroundGradient)` | cubic包絡と地形勾配の積微分を適用したpacked Float3 |
| `CreateResidualNormal(normalizeBaseNormal: false, upwardOnly: true)` | `OceanResidualNormalInput(BaseNormal, ResidualHeightGradient)` | 残余勾配を加えて正規化したWorldNormal |
| `CreateCoverageCore(Squared / Boosted)` | 有効coverageのFloat | `OceanFoamCoverageResult(Value, Derivative)` |
| `CreateOpticalMicroSurface()` | `OceanOpticalMicroSurfaceInput(Position, Normal, ResidualHeightGradient)` | 仮想光学面の `ShaderOceanRenderedSurfaceSample(Position, Normal)` |

すべての入力は同じ `ShaderGraphBuilder` の式である。Positionは `WorldPosition`、Normalは `WorldNormal`、packed値・terrain値・coverageは `None` semanticを要求する。異なるsemanticを持つFloat3や別Graphの式は具体的に拒否する。HeightGradientとGroundGradientのように型とsemanticが同じ入力の交換はport検査だけでは検出できず、packed順・座標・datumは呼出し側の契約である。部品のdefinitionは複数Graphで再利用できるが、返された式は元Graphのownerに属する。

`HeightGradient` と `ResidualHeightGradient` は `(height, dHeight/dWorldX, dHeight/dWorldZ)` の順である。残余はrequested minus representedであり、負の成分も維持する。worldはY-up、長さはm。`GroundGradient` はworld XYZの地形勾配でX/Zを使う。`GroundHeight` は基準海面を0mとした符号付きterrain heightであり、変形水面との実water depthやcontactを表していない。この包絡を異なる水面datumに使う場合は、呼出し側が明示的に同じ基準へ変換する。

DepthEnvelopeは `s=saturate(-GroundHeight/fullWaveDepth)`、`a=s²(3−2s)` を使う。heightへ `a` を掛け、X/Z勾配は `a * inputGradient + inputHeight * envelopeWorldGradient` とする。旧式と同じfloat32係数 `-1f/fullWaveDepth` と `-6f/fullWaveDepth` をC#側で生成する。`fullWaveDepth` が非有限または非正なら `OCEAN_COMPONENT_DEPTH`、正でも係数がoverflowする場合は `OCEAN_COMPONENT_DEPTH_COEFFICIENT` としてShader生成前に拒否する。GPU側のDivideへ置き換えない。

ResidualNormalは先に残余のX/Z slopeを生成し、必要ならbase Normalを正規化する。その後、`upwardOnly: true` では `max(baseNormal.Y, 0)`、falseでは符号付きYを残余に掛け、合成Normalを正規化する。正規化の長さ二乗floorは旧式と同じ `1e-12f`。Tidalの可視Normalは正Ygateを維持する。OpticalMicroSurfaceはrepresented Positionへ残余heightをworld-Y方向に加えた後、符号付きYで同じ残余勾配をNormalへ加える。この光学近似は生成triangle位置からの仮想面であり、foldの実接線変形、実際のray intersectionや追加Geometryではない。可視Normalの正Y方針と集光のsignedY方針を暗黙に統一しない。

CoverageCoreは呼出し側が作った有効coverage `q` のみを受ける。年齢や輸送stateを隠して生成せず、入力のclampもしない。必要ならcallerが `storedCoverage * ageFade` を作る。Squaredは `Value=q²`、`Derivative=2q`。Boostedは `Value=q(1.8−0.8q)`、`Derivative=1.8−1.6q`。未知enum値は `OCEAN_COMPONENT_COVERAGE_SHAPE` として拒否する。Valueだけを使ってもDerivativeの式は生成する。既存のeager有限値検査に関わる未使用式を削除しない。

Factoryのdepth、bool、enumは明示したC#の構造選択であり、Uniformではない。選択を変える場合は候補Shader宣言を作り直してCompile／検査／Cookする。動的値は入力式としてcallerが公開Uniformへ接続できる。部品内で新しいUniform、Input、resourceを隠して追加しない。

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;

var graph = new ShaderGraphBuilder();
var requested = graph.Uniform<ShaderFloat3>("requestedHeightGradient");
var represented = graph.Uniform<ShaderFloat3>("representedHeightGradient");
var groundHeight = graph.Uniform<ShaderFloat>("groundHeightDatumZero");
var groundGradient = graph.Uniform<ShaderFloat3>("groundWorldGradient");
var baseNormal = graph.Input<ShaderFloat3>("normal", ShaderSemantic.WorldNormal);

var envelope = OceanShaderComponents.CreateDepthEnvelope(2f);
var filtered = envelope.Compose(graph, new(requested, groundHeight, groundGradient));
var residual = graph.Subtract(filtered, represented);
var detailNormal = OceanShaderComponents.CreateResidualNormal().Compose(
    graph, new(baseNormal, residual));
var effectiveCoverage = graph.Uniform<ShaderFloat>("effectiveCoverage");
var foam = OceanShaderComponents.CreateCoverageCore(OceanFoamCoverageShape.Squared)
    .Compose(graph, effectiveCoverage);
// 同じdetailNormal／foam.Valueを再利用すれば同じnodeを参照する。
var inspection = graph.InspectComponents();
```

この例は式の組立てまでであり、Scene、実resource binding、Shader出力、Passへの接続はcallerが宣言する。同frame波面・接触・光学のデータを束ねる際は [OceanSurfaceData](ocean-surface-data-v1.md) を使う。V1の固定world X/Z、datum、仮想面の制約を一般のfolded surfaceや任意basisへ拡張したと見なさない。未対応構成は既存の具体拒否を維持する。

`InspectComponents()` は生成式、共有入力、出力経路と未到達式の構造を確認する入口である。暗黙のCSEやDCE、部品固有のGPU性能推定を行わない。receipt上限128、graphの4096node／32Native／8resourceなど既存の枠は変更しない。

新部品だけのCPU確認は `eng/verify-ocean-shader-components.ps1 -BuiltProductDirectory <固定製品> -OutputDirectory <新規run>`。旧helperから移したlegacy式と、SourceSpanだけを除いたnode順・演算・値bits・引数IDを比較し、生成Shader Sourceと独立数値参照も確認する。C#ファイル移動でCaller情報が変わるため、これをcanonical IRの同一性やCook keyの同一性と呼ばない。所有／semantic／Stageの拒否、返却式再利用、別Graphでのdefinition再利用、明示的なcoverage部品交換、Catalog上限と探索を同じ新fixtureで確認する。既存の成功済みsuiteを再実行・合算しない。GPU、見た目、時間、全Targetの確認は専用進捗で別に記録する。
