# 影付き追加出力・照明一括Reload・1080p guide容量

2026-10-06の後続は[roughness対応GGX filter](screen-reflection-ggx-progress.md)。この文書の「次はGGX」は直前工程の履歴として読む。

2026-10-06。ユーザーの「影付き追加出力、一括Reload、1080p向け容量削減」を実装。[公開C#・保存・診断契約](../spec/surface-lighting-reload-and-memory-v1.md)。Windows CoreCLRの主要経路を確認した。正式受入・全Target確認とは区別する。

## 実装

- 任意の追加Lighting outputがmainと同じID／宣言hash／layoutのShadow Mapを借用する。mainだけRaster／Map／Queryを所有し、outputは独立sampling metadataを持つ。Shader resource名は異なってよい。現在Projection／Camera値更新を全関連出力とowned保存へ接続した。
- `SetDeferredLightingBatch`は全対象のIR／layout／static資源／byte範囲を先に検査し、一Fence後にupload・commitする。成功はRevision一回、Cook／native新規確保なし。main／outputsの現在Bindingを`SaveCurrent`へ反映する。
- `ReloadDeferredLighting`は指定した照明のみCookし、Geometry／Post／History宣言・未指定outputを保持して一候補Applyする。失敗は旧Renderer／Revision／画面を保持する。資源変更の候補Renderer初期化は残る。
- TPB1／TPB2へ明示`DeferredLightingOutput` targetを追加。`WithProbe`でmain／base／specularの宣言Cube pathを一つのowned archiveへ交換する。`WithPipeline`で一般Reload後の新製品と既存receiptを再検査する。既存Console Apply Probeの共通処理へ同じTPBを渡せる。配置変更・再Bakeの作者interfaceはmain単一Targetの拒否境界を維持した。
- 明示`RenderDeferredGuideStorage.GBufferImage`が既存normal.xyz／roughness.w RGBA32 attachmentを直接sampleする。Guide BufferとImage copyを省き、任意packing／Buffer guideの既定Decodedを保持する。不適合layout／Buffer readerを具体拒否する。
- 新Deferred schema3／Color Plan15、Catalog v33。通常のDPV／TPB各512KiB、専用Deferred最大256MiB、旧診断Session／保存解像度、Profile／wire予算を維持する。CLI Inspectに全output、共有元、guide storageと1080p容量見積もりを追加した。

## 代表確認と証拠

[最終GPU report](../artifacts/surface-lighting-residuals/gpu-core-v3/report.json)は44確認passed。RTX 4070 Laptop／Windows x64 CoreCLR、256×144のmixed metal／dielectric・発光・Direct・保存済みDiffuse／GGX donorを使うRoom。単一64px Shadow、Camera／Projection変更2回を確認した。

- mainとbaseの実Map Image／ImageView／Resource IDは一致、baseのMap所有0、ShadowCasterDraws0、metadataは別buffer。実GraphにShadow Raster一つ。
- Decoded Image対GBufferImageのguide全f32、hit record、RGBAは一致。Graphでnormal-rough planeのRaster writerから`surface-data`読者へ接続し、Guide producer／copyなし。
- 影値更新は同じMap、全読者のpending／現在hash、Cook／native creationなし。Base＋Specularは初期・移動時差0、一括Light／gain変更・IR Reload後は最大2.3841858e-7。
- 値一括更新は一Revision、後段の不正Programは全旧Binding／画面を保持。IR Reloadは主照明＋baseを一候補で交換し、未使用outputの非finite候補も拒否して旧画面／Revisionを保持。
- 現在Uniform／Light／Shadow／追加outputのowned cold RGBA一致。TPB全明示pathのCube交換、同Probe no-op、未知output拒否、新IR製品へのWithPipeline、更新後の実cold描画を確認。
- 通常Drawの画像readback／CPU画像転送0。正常10 Renderer合計Created=Destroyed=2,990、live0／allocation0。今回History付き比較、Console UI／Runner再起動は追加実行していない。

[CPU／Catalog](../artifacts/surface-lighting-residuals/api-core-v2.json)は48確認passed、[Catalog v33](../artifacts/surface-lighting-residuals/catalog-v33.json)は32,687bytes／21契約／各8KiB未満。Buildは警告0／エラー0。GPU製品core-v3とCPU製品core-v2のEngine.Rendering／Vulkan DLLは全bytes同じで、Probe hostはfixture修正で異なる。最後のcore-v4はCLI Inspectのみを追加変更した。[旧14／新15のCLI確認](../artifacts/surface-lighting-residuals/cli-core-v4-checks.json)は10項目passedで、Engine.Rendering／Vulkan DLLはGPU製品core-v3と全bytes同じ。GPU再実行とは区別する。

## 1080p容量と短時間性能

[計測](../artifacts/surface-lighting-residuals/gpu-core-v3/performance.json)と[実GPU PNG](../artifacts/surface-lighting-residuals/gpu-core-v3/1080p.png)。[display.dpv](../artifacts/surface-lighting-residuals/gpu-core-v3/display.dpv)を既存`CreateGpuPresentationRenderer`へ復元し、1920×1080で描画した。主照明＋base／specular／responseの3追加出力、同じShadowとImage guide、16＋4 step hit record、明示Probe fallback、Target Bloom／Tone／FXAAを使う。

|項目|値と範囲|
|---|---|
|専用Deferred論理|248,879,024bytes = 237.35MiB、既存256MiB内|
|同recipeのDecoded Buffer guide見積もり|282,057,120bytes、256MiB超過|
|同recipeのDecoded Image guide見積もり|315,234,720bytes、256MiB超過|
|省いたguide storage|Buffer比較31.64MiB＋496bytes、Image比較63.28MiB＋496bytes。未実行旧1080pとの実VRAM比較ではない|
|native allocation peak|481,828,896bytes = 459.51MiB。Post・要求した診断等を含み、専用予算と区別する|
|通常Draw wall|2 warm＋4frame、中央値9.50205ms、平均10.4537ms、最大13.4744ms|
|要求した初回Capture Post GPU|1sample合計42.084384ms、readback等を含む。source GPUを除外し、warm通常Draw／全GPU／Present性能の値ではない|
|通常画像転送|0、実GraphにGuide Buffer／copyなし|

今回のPNGは機能確認用Room・粗い64px Mapで、細かなShadow／反射品質の認証ではない。donorは凍結したSPBを使い、現在Sceneからの再Bakeや最新性を再証明していない。数値の一致と一般映像品質を区別する。

保存サイズはvalues.dpv214,940bytes、reloaded.dpv215,202bytes、display.dpv214,698bytes、baseline.tpb225,495bytes、updated.tpb225,497bytes。performance.jsonのsmallTpbBytes225,233は一般Reload前のarchive長であり、保存したbaseline.tpbとは段階が異なる。

## 原本・検証の修正

- api-core-v1はCatalogの既存PublicApi文字列を新APIへ統合したことでfailed。旧文字列を保持して新WithPipelineを別登録し、CPU v2で確認した。予算・検査条件は緩めていない。
- gpu-core-v2はsmall39確認／正常8 owner回収後、1920×1080を診断Sessionへ渡したfixtureが既存PIPELINE_EXTENTでfailed。productionは変更せず、small owned製品から専用1080p Rendererへ接続する実行例へ修正し、gpu-core-v3全44確認を通した。失敗原本を保持する。
- 旧schema14 DPVのGPUなしInspectで、既存CLIのplanSchemaVersionが10と表示される不整合を見つけた。CLIのみを修正し、旧14／新15・guide方式／追加出力／容量をcore-v4のGPUなしInspectで確認した。BackendのGPU結果へ遡って新hostの成功とはしない。

## 入口と残務

```powershell
./eng/engine.ps1 render shader catalog
./eng/engine.ps1 render probe lighting-residuals --probe <saved.spb> --output <new-directory> --shaders <fixed-directory>
./eng/engine.ps1 render pipeline inspect-deferred --payload <saved.dpv>
```

ゲーム側だけの最小実行例は[SurfaceLightingResidualChecks.cs](../src/Engine.Rendering.PipelineProbe/SurfaceLightingResidualChecks.cs)。Build→候補・値変更→GPU確認→保存／復元の各入口を同じ公開契約へ接続した。

次はroughness依存GGX screen filterの品質／費用、反射点のMotion／照明変化検査、その後に更新予算付きProbe／動的GI。複数outputを含む配置変更・再Bake、必要なConsole UI／watcher操作、History付き新構成の比較、Cascade共有のGPU代表確認、実Present／全GPUと長期60FPS、他GPU／Target／NativeAOT／SDK／LLM制作評価／全旧回帰／CI／正式保存点は別工程。2 Probe完全保存容量の延期を維持する。今回の通常主要確認はここで終了する。
