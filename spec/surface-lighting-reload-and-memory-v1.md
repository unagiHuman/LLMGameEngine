# 照明出力のShadow共有・一括Reload・G-buffer guide再利用 v1

2026-10-06。[照明成分の制作API](surface-lighting-authoring-v1.md)の残務を補う。標準C#で任意の照明式・Pass・Resourceを構成する基礎を維持し、固定された成分列を実行基盤へ追加しない。代表確認・計測・未確認範囲は[進捗](../plans/surface-lighting-residual-progress.md)を参照する。

## 影付き追加出力

`RenderAuthoringComposer.Deferred(outputs: ...)`の最大4追加出力へShadow Bindingを接続できる。mainとoutputのShader resource名は異なってよい。参照するShadow producerのID・現在宣言hash・Map layout・Sceneは一致しなければならない。mainに無い影、独立した同IDの別宣言、異なるlayoutは具体的に拒否する。Composerでは宣言した所有handleを要求する。

主出力のShadow Mapを追加出力のdescriptorで借用する。Raster、Map画像、Shadow用geometry uniform、Queryはmainだけが所有し、出力ごとのShadow sampling metadataは独立所有する。追加出力は同じG-bufferと先行する同frame Shadowを読む。古いMapを暗黙に使わない。単一Map／既存Cascade ABIを使い、追加Shadow producer能力の実装とは区別する。

`InspectDeferredOutput(id)`の`SharedShadowProducerId`、`OwnedShadowMapCount`、`ShadowMetadataBuffer`で共有範囲を取得する。`InspectDeferredOutputShadows(id)`は実際の共有Map ID／ImageViewを返す。`ReadDeferredOutputShadow(id, cascadeIndex)`は必要時だけ取得する。通常Drawへの画像転送は加えない。

`SetDirectionalShadowValues`はmainと全関連outputのmetadataを先に検査してから揃えて更新する。再Cook／Map再確保を行わず、旧画像は更新待ちとして取得を拒否し、次のDrawで同frameのMapを使う。現在値をowned保存へ含める。

## 二種類の一括更新

同じIR・layout・static Cube／ShadowのUniformとLight値は、次の公開入口を使う。

```csharp
job.SetDeferredLightingBatch(session, session.Revision,
    lighting: updatedMain,
    outputs: new Dictionary<string, RenderGBufferLightingDefinition> {
        ["base"] = updatedBase, ["specular"] = updatedSpecular
    });
```

変更対象は明示する。未指定のoutputへ推測で値を伝播しない。全ID、Program、Binding、全upload byte範囲を検査し、一Fence後にuploadする。値を全件commitした時にSession Revisionを一度増やす。Cook、Renderer交換、native新規確保、History resetを行わない。失敗した後段ID／型／static resourceの変更は前段を変更せず旧状態を保持する。accepted値を`SaveCurrent`へ含める。値setter自体は任意Shader式のGPU有限性検査ではない。

IR、Cube、Probe等のstatic資源を変えるときは一候補の入口を使う。

```csharp
var result = job.ReloadDeferredLighting(session, session.Revision, frame,
    lighting: newMain, outputs: changedOutputs);
```

選択した照明だけCook Cacheへ接続し、Geometry、Post、History宣言、Target、未指定出力を保持する。一つのRenderer候補のGPU検査に成功したら交換し、Revisionを一度進める。候補失敗時は旧Renderer／warm History／画面を保持する。成功時のHistoryは既存候補Applyと同じcold状態。資源変更はRendererを作るため、同IRの値setterと異なり初期化ゼロではない。

## ConsoleのProbe一括Reload

TPB1／TPB2の明示Bindingへ`StaticProbePipelineBindingTarget.DeferredLightingOutput`を追加した。`TargetId`は作者が付けたoutput ID。mainは従来の`DeferredLighting`／producer IDを使う。

```csharp
new StaticProbePipelineBinding(
    StaticProbePipelineBindingTarget.DeferredLightingOutput,
    "base", "diffuseCube", probeId, StaticProbePipelineComponent.Diffuse);
```

作者はmain、base、specular等で同Probeを読む全必要pathを列挙する。`WithProbe`は宣言したpathだけを一つのowned Pipelineへ交換する。TPB2のProbe＋Visibilityも同じtransactionで更新し、outputのVisibility式にもreceipt／定数照合を行う。既存ConsoleのApply ProbeとAsset Reloadへ同じTPBを渡せる。新wireや専用Sample分岐は追加しない。

`WithPipeline(newOwnedDpv)`は一般照明Reload後のowned DPVへ既存receipt／Bindingを再検査して接続する。Load／同配置Reloadは現在SourceのBake証明を付与しない。配置・Capture条件を変える作者interfaceは現在main単一Targetの範囲なので、output混在の再BakeはCapture前に明示拒否する。2 Probe完全保存容量の延期、TPB512KiB、DPV512KiBは維持する。

## 1080pのguide容量削減

`RenderDeferredGuideStorage.GBufferImage`をComposer.Deferredの明示オプションとして追加した。

```csharp
var scene = composer.Deferred("geometry", "world", "view", main,
    memoryBudget: RenderDeferredPipelineDefinition.MaximumMemoryBudget,
    outputs: outputs, guideStorage: RenderDeferredGuideStorage.GBufferImage);
// Normal/Roughness Image handleで読む。例: shader.Normal("normal", scene.Normal)
```

`NormalX/Y/Z,Roughness`が同一RGBA32 attachmentのxyz/wに並ぶlayoutを必要とする。標準layoutは対応する。法線やroughnessを量子化せず、その既存ImageViewを`surface-data`へaliasする。Guide Compute BufferとImage copyを省く。raw planeは既存lightingの全Surface検査を通り、背景zero／normal.xyz／roughness.wの意味は維持する。

既定`Decoded`は任意packing、Buffer guideと従来Image guideを維持する。GBufferImageにBuffer guideを接続した場合は`DEFERRED_DIRECT_GUIDE_IMAGE_REQUIRED`、不適合layoutは`DEFERRED_DIRECT_GUIDE_LAYOUT`として具体的に拒否する。暗黙にBufferを追加したり、packingを読み替えたりしない。

`InspectDeferredGuideStorage`はstorage mode、元attachment、実ImageView、copy有無、専用guide bytesを返す。公開Compositionと実GPU Graphの両方でRaster writerと読者を同一Resourceへ対応付ける。既存budget上限を拡大しない。

3追加出力とShadowを含む代表recipeの実1080p専用Deferred論理容量は248,879,024bytes（237.35MiB）。同recipeのDecoded Buffer guide見積もり282,057,120bytesに対し31.64MiBとmetadataを省く。Decoded Image guide見積もり315,234,720bytesとの比較では63.28MiBを省く。旧方式の同recipe・1080pは未実行であり、実VRAM比較とは区別する。Shadow Map等は引き続き予算に含め、Post、診断readback、実allocation alignmentは別に検査する。

## 保存・探索・確認入口

新modeまたはShadow outputを持つDeferred JSONはschema3、Color Planはschema15。旧schema1/2・Color Plan14以下のreaderと、既定Decodedの旧writerを維持する。DPV5のowned製品保存・dedup、finite検査、Graph／Target予算を使う。Catalog v33から公開入口を探索できる。

```powershell
./eng/engine.ps1 render shader catalog
./eng/engine.ps1 render pipeline inspect-deferred --payload <saved.dpv>
./eng/engine.ps1 render probe lighting-residuals --probe <saved.spb> --output <new-directory> --shaders <fixed-directory>
```

実装に一致するゲーム側の組み立て例は[SurfaceLightingResidualChecks.cs](../src/Engine.Rendering.PipelineProbe/SurfaceLightingResidualChecks.cs)。代表Windows CoreCLR確認に限定し、一般Shadow品質、roughness依存GGX filter、全GPU／Present／長期60、他Target／NativeAOT／SDK／LLM制作成功率を完成扱いにしない。
