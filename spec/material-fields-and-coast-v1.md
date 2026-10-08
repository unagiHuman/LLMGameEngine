# Material fieldと沿岸History v1（10.59）

標準C#の公開Shader／Pass／Resource／Historyから、同frameのCompute数値fieldをMaterialのSurfaceへ接続する。便宜helperも同じ宣言・Cook・所有検査・保存・候補交換を使う。

## 公開契約

`RenderShaderBuilder.Buffer`をMaterial Fragmentで使い、`Graph.Sample(..., uv, 0)`でRGBA32Floatを読む。`RenderAuthoringComposer.Material`はProgramId／sample名／ResourceId／extent／filter／addressをPlanへ登録する。fieldを参照するShaderだけ`engine-material-field-surface-v7`／`material-field-v1`、Uniform384bytes、set2 binding12〜15を使う。未使用時は旧320bytes／ABI／宣言bytes／binding identityを維持する。1 Program最大4field、1 Plan最大32binding。LOD0、Nearest／Linear、Clamp／Repeatを明示する。

最初の実行範囲はWindows Vulkanのfused Deferred。fieldは同ownerの固定extent・Retained・RGBA32Floatで、ComputeまたはCopyのproducerが先に宣言されている必要がある。先行依存もRetainedとし、CPU数値／owned Texture／旧NumericHistoryは使える。Scene Color／Depth／G-buffer／Cameraへの同frame依存、直接History binding、Vertex読み、Fragment書込み、FrameTransient、packed／relative extent、Forward／他Targetを具体的に拒否する。

Planの依存閉包をGeometry prepassと合わせてSource前に一度実行し、Compute→Fragment barrierを経てmainと背景Layerが同じfieldを読む。同期・descriptor・Cookをゲーム側で手作業にしない。fieldはproducer bufferを直接参照し、新しいTexture／画像転送を作らない。通常Drawへreadbackを追加しない。

Sceneの`MaterialProgramBinding.Fields`には`RenderMaterialFieldBinding(ResourceId, Width, Height, Filter, Address)`を渡す。`WithFields`、`WithUniforms`、材質Texture編集は他のbindingを保持する。Scene構築をCompose前に行う既存Jobでは、安定したResourceIdとextentを先に宣言する。実際のPlanとProgram／sample／extent／samplerが一致するか毎Draw検査する。c.Materialが返すbindingも同じ型である。ゲーム側でbindingを自動配布する制作工程の拡張は別工程。

`ColorPipelinePlan.InspectMaterialInputs`、`ForwardRenderer`／`PipelineDevelopmentSession.InspectMaterialFields`から資源、形式、実buffer、完了submissionを辿る。CompositionのSurface Passにfield入力と`fragment-read`を表示する。`--shader catalog --id material.program-binding`と`--shader catalog --id pipeline.numeric-buffer`が探索入口。

使用PlanだけColor JSON24とする。Material libraryのdefault bindingにfieldがある場合だけJSON5。完全owned保存・cold復元に宣言とShader製品を含み、GPU field／History画素は保存しない。既存の512KiB DPV、GPU容量、Pass／Historyの上限を維持する。

## 泡＋湿り

`WaterFoamAuthoring.BuildCoast`は泡sourceと独立したgroundContact（各[0,1]）を受け、1 retained field＋1 NumericHistory（2 physical）を作る。RGBAは **(foamCoverage, completedTime, wetness, valid)**。旧`Build`のrecord `(coverage,time,reserved0,valid)`と検査を維持し、混在時のNative helper名も分ける。

泡は旧flow donorを移流・減衰・生成し、湿りは同じground texelの旧wetnessを使う。wettingは `1-(1-old*exp(-drying*dt))*exp(-contact*wettingRate*dt)`。同時刻はexact保持、rewind／MaximumDeltaSecondsを超えるgapは空から再開始、初回deltaは明示設定による。画面Camera／Motionを湿りの位置へ使わない。

```csharp
var coast = WaterFoamAuthoring.BuildCoast(c, "coast", foamSource,
    groundContact, new WaterCoastOptions {
        Foam = new WaterFoamOptions { Resolution = 128, Origin = corner,
            Size = size, Boundary = WaterFoamBoundary.Clear },
        WettingRate = 8, DryingRate = .045f
    });
var b = new RenderShaderBuilder(RenderShaderKind.Material);
var g = b.Graph;
var surface = b.MaterialSurface();
var world = g.Input<ShaderFloat3>("worldPosition", ShaderSemantic.WorldPosition);
var wet = coast.SampleWetness(b, world);
var binding = c.Material("sand", b.BuildSurface("wetSand", surface with {
    Roughness = g.Lerp(surface.Roughness, g.Constant(.27f), wet)
}));
// Runtime:同じIRのClockだけ更新。候補構造の変更とは分ける。
job.SetParameters(session, session.Revision, coast.Foam.PassId, coast.WithTime(time));
```

例のgroundContactは作者が水位と符号付きground高さから作る。非負の`WorldBathymetry`を乾いた地面高さの代わりにはしない。`SampleWetness`のbounded地面domain外は0、泡のRepeat政策とは独立である。

Tidal CoveはFFTの逆写像／減衰後水位＋同event heightと、地形生成に使う解析式から近似接触を作る。砂だけ別Programを使い、BaseColorとRoughnessを両Layerのraster前に変更する。128fieldの約.5×.4375m texel、解析groundと三角形raster／33knots bathymetryの差、乾いた地面で波高が減衰する制約が残る。**湿り保持／乾燥の基盤であり、十分な遡上／引き波・砕波の完成ではない。**

## GPU計測の修正

PreSource Compute／Geometry guard→Deferred Source→Postを、successive bottom timestampで重複なく分割する。Source最初の区間は最後PreSourceの完了、Post最初の区間は最後Sourceの完了から求める。raw timestampは保持し、未取得boundaryはnullとする。`GpuFrameSpanMilliseconds`はPreSourceがあればその開始→最後Post、なければGeometry開始→最後Post。後続共有copy、consumer Present、scanoutは含まない。

過去の生成Geometry付き`GpuStageMilliseconds`はSource重複を含んだ。旧原本を残し、raw区間と新集計で比較する。周期Captureは通常表示性能へ混ぜず、GPU Profileとtrue NoProfileのhost計測を分ける。
