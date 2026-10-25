# 実resourceを受ける海Shader部品 V1

`OceanResourceShaderComponents` は [型付きShader部品](shader-components-v1.md) と [波・泡・光学部品](ocean-shader-components-v1.md) に、実sampled handleを明示入力とする2部品を加える。`Engine.Rendering.Vulkan` 名前空間の標準C# APIであり、既存のShaderGraph、Cook、Binding、Passへ接続する。部品内で新規Input／Uniform／resourceを生成しない。

| Factory | 明示入力 | 出力 |
| --- | --- | --- |
| `CreatePeriodicFoamSample(tileWorldSize)` | `OceanPeriodicFoamSampleInput(Texture, MaterialCoordinate, Lod)` | DataのFloat4 sample |
| `CreateMaterialFoamDetail(options: null)` | `OceanMaterialFoamDetailInput(Binding, Material, MaterialFootprint)` | detail適用後の数値coverage |

両方ともresource port `DetailTexture` は `texture2D / Float4 / None` を要求する。名前やtype文字列だけではBindingを満たさず、実際の `ShaderSampled2D` を `ShaderComponentResource.From` へ渡す。Material部品は入力 `WaterFoamDetailBinding.Texture` の実handleを投影する。binding名は任意だが、handle・全値portはCompose先と同じGraphに属する。別Graphの同名handle、storageBuffer、LinearColor Textureは具体的に拒否する。入力port検査での拒否ではbodyを実行せず、Graphを維持する。

Periodic部品の `MaterialCoordinate` は泡の宣言planeにおけるm単位のFloat2／None、`Lod` は既にcallerが求めた明示LODのFloat／Noneである。bodyは旧読取りの順番どおり `Constant(1f/tileWorldSize)` → `Scale(MaterialCoordinate, reciprocal)` → `Sample(Texture, uv, Lod)` の3nodeを生成する。LODの計算、clamp、Camera／footprint取得、texture宣言はcaller側に残す。Tidalの `ShoreFoamPattern.Sample` では既存 `tidalFoamPatternLod` のCallを先に生成してから、この部品へ渡す。

`tileWorldSize` は有限正の静的C#値である。非有限／非正は `OCEAN_COMPONENT_TILE_SIZE`、極小正値でfloat32の逆数がoverflowする場合は `OCEAN_COMPONENT_TILE_COEFFICIENT` としてShader生成前に拒否する。GPU Divideや新Uniformへ置き換えない。Periodicという名称はm座標をtile UVへ写す操作を表す。graph handleのresource portが検査するのはkind・GPU型・semantic・ownerであり、Repeat／Linear sampler、Textureサイズ、mipの有無や周期境界の画質はこのhandleだけから認証しない。callerがowned assetとsamplerを明示する。既存TidalはLinear／Repeat・mip付きData atlasを使う。

Material部品の値portは `Material.Coverage`、`Material.Age`、`Material.MaterialCoordinate`、`MaterialFootprint` の4つ、すべてNone semanticである。coverageは[0,1]、ageは秒で[0,86400]、coordinateはplaneのmで各成分の絶対値≤1,000,000、footprintはplaneの保守的pixel径mで[0,100,000]。元の `WaterFoamMaterialDetailAuthoring.SampleMaterialCoverage` を直接呼び、既知constantの範囲検査、runtimeの有限値／範囲guard、age応答、mip計算、patch／bubbleの2sampleを維持する。Nativeは既存2宣言を共有し、式内の呼出しはLOD2回とcoverage1回。部品化による追加Native／resource／sample／Pass／Historyは0である。

`WaterFoamMaterialDetailOptions` はfactoryで検査し、scalarだけを持つimmutable recordをcopyして保持する。これは静的C#の構造選択であり、Uniform値ではない。Texture幅と `BubbleMean` はCompose入力Bindingのimmutable owned `FoamDetailTexture` から読む。同じdefinitionを別Bindingで使うとその入力assetのmetadataを使い、以前のBindingや別Graphをfactoryのclosureへ捕捉しない。Material readerやClock、History、deformation policyは内部に作らない。必要なmean-cohort sampleとfootprintはcallerが用意する。部品body内で元helperの入力guardが失敗した場合は、その候補Graphを以後使用できない。

```csharp
using Engine.Rendering;
using Engine.Rendering.Vulkan;

var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
var graph = shader.Graph;
var atlas = FoamDetailTexture.Create(128, 731);
var texture = shader.Texture("foamAtlas", atlas.Texture);
var coordinate = graph.Input<ShaderFloat2>("materialCoordinate");
var lod = graph.Uniform<ShaderFloat>("explicitLod");
var reader = OceanResourceShaderComponents.CreatePeriodicFoamSample(.7f);
var sample = reader.Compose(graph, new(texture, coordinate, lod));

// このbindingは部品外で同じGraphへ作成し、何度でも入力として使う。
var binding = WaterFoamDetailAuthoring.Bind(shader, atlas, "materialDetail");
var material = new ShaderWaterFoamMaterialSample(
    graph.Input<ShaderFloat>("coverage"), graph.Input<ShaderFloat>("ageSeconds"), coordinate);
var footprint = graph.Uniform<ShaderFloat>("materialFootprintMetres");
var detail = OceanResourceShaderComponents.CreateMaterialFoamDetail(
    new WaterFoamMaterialDetailOptions { PatchWorldSize = 1.8f, BubbleWorldSize = .4f });
var detailedCoverage = detail.Compose(graph, new(binding, material, footprint));
// sample／detailedCoverageを既存の出力式へ接続する。出力やPassはcallerが宣言する。
var inspection = graph.InspectComponents();
```

Compute／Fragmentだけを宣言する。既存基盤のFragment samplingはopaque Material Surfaceへ接続して `BuildSurface` する経路を使い、resource付きの裸のFragment `Build` は許可しない。Vertex Buildは `SHADER_COMPONENT_STAGE` で拒否する。これはsampling／Nativeの制作契約であり、全Targetでの実実行認証ではない。独自の同型・同意味・同resource契約の部品へ交換できる。返された式を再利用すると同じnodeを参照し、Composeを2回呼ぶと2回分の式と読取りを生成する。未使用の出力やguardを暗黙に削除しない。128receipt、4096node／32Native／8resourceなどの既存上限を増やさない。

新部品だけのCPU確認は `eng/verify-ocean-resource-shader-components.ps1 -BuiltProductDirectory <固定製品> -OutputDirectory <新規run>`。Periodicの旧Scale／Sampleと、Materialの旧helper直接呼出しについて、SourceSpanだけを除いた演算・node順・引数ID・float bits・resource契約・Native本文／signatureと生成Shader Sourceを比較する。canonical IRやCook key全体の同一性をこの比較だけから主張しない。PeriodicのCPU参照は実owned atlasと明示sampler callbackを使い、座標・LOD・1回の読取りを確認する。MaterialのNative本文をCLRで実行したと扱わず、実GPU出力は統合の代表確認へ分ける。owner／Data意味／kind／Stage／静的option拒否、metadataのBinding別選択、再利用と明示resource交換も同じfixtureへ限定する。既存成功suiteの再実行や性能・海の参照画質の認証はこの工程に含めない。
