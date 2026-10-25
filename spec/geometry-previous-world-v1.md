# 任意indexed GPU Meshの前成功World頂点

2026-10-13。標準C#で制作する任意の固定indexed Meshへ、作者Computeが作る前成功World位置を接続する公開契約。Material UV、現在の波面、CPUによる近似波面を頂点対応の代用にしない。初期の実検査はWindows CoreCLR／Vulkan Deferredの小さな非格子triangleであり、海の活動泡Sceneの成功・参考画質・流体破断・着水衝突・60FPSを認定する仕様ではない。

## 公開入口と資源

入口は`ColorPipelineBuilder.GeometryVertices(meshId, vertices, bounds)`に続く`GeometryPreviousWorld(meshId, currentFramePreviousWorld, objectId)`。`RenderAuthoringComposer.Resources`から同じ公開builderを使える。現在頂点は既存`engine-geometry-vertex-32-v1`、旧World頂点は`engine-geometry-previous-world-16-v1`。Target実装識別は`ColorPipelinePlan.GeometryPreviousWorldCapability`の`gpu-indexed-deformation-motion-v1`。

|資源|契約|
|---|---|
|現在頂点stream|Retained／RGBA32F／VertexRead。1頂点につきrow-majorの2 Float4、32bytes。Position／Normal／Material UVを既存Mesh indexで読む|
|currentFramePreviousWorld|Retained／RGBA32F／VertexRead。1頂点につきrow-majorの1 Float4、16bytes。要素数は現在streamの半分と一致|
|作者NumericHistory|旧位置・出生・世代などを作者が保存する資源。単体をVertexReadへ直接接続せず、現在frameの検査済みCompute出力を接続する|

現在頂点数は3〜65,536、1PlanのGeometry宣言は最大16。旧位置は同じvertex indexの前成功World位置。重複Material UV、UV seam、非格子の閉shellも使えるが、index／頂点対応は作者が維持する。bindingに使うObjectIdは0以外、重複宣言は拒否する。

GPU頂点生成は従来どおりローカルの数値座標を出力する。この初期契約ではMeshごとにidentity Worldの1instanceだけを許可し、そのinstanceのObjectIdを明示する。`ForwardMesh.FixedTopologyMotion`はfalseとし、同MeshのCPU Motionと併用しない。`RequireWorldSpaceFixedGrid`との同時宣言も拒否する。任意instance変換、複数instanceの共有stream、任意の動的topology対応は今回の契約に含めない。

## canonical recordと制作順

旧World recordのxyzは全成分有限、wは**正確に+1または-1**とする。

|入力record.w|意味|
|---|---|
|+1|作者が同vertexの前成功位置・現在の生存／出生／世代／clock対応を確認した|
|-1|宣言済みだが対応を使えない。xyzも有限値を出す|
|0／その他／非有限|不正な入力。暗黙のrigid代替にせず拒否する|

`GeometryPreviousWorldAuthoring.CheckedRecord(shader, packed)`を**producerの最後の出力式**に使う。Compute専用・Float4／Semantic.None・同Graphの式が必要。canonical guardは全成分の有限性とw=±1を確認し、不正値をNaNにして既存のCompute有限出力検査へ送る。`CheckedRecord`の後に別演算を加えたrootや、名前だけを似せたNative式は`GEOMETRY_PREVIOUS_WORLD_CHECKED_RECORD_REQUIRED`で拒否する。

producerはEveryFrameのComputeで、ComputePairではこのresourceに対応するnamed outputのrootをguardにする。guard済みrecordのCopy、Once／OnChange更新、guardを通さないHistory直結で代用しない。通常の`GeometryVertices`宣言とproducer依存を先に作り、その後に旧World bindingを宣言する。

以下は既存Mesh／現在頂点producerへ接続するcold recordの最小断片。`composer`、`meshId`、`vertices`、`bounds`、`vertexExtent`、`objectId`は同じ制作工程で用意する。`vertexExtent`は旧Worldの要素数が頂点数と一致するextentである。

```csharp
composer.Resources.GeometryVertices(meshId, vertices, bounds);
var previous = composer.Resources.StorageBuffer(
    "previous-world", vertexExtent,
    RenderBufferUsage.All | RenderBufferUsage.VertexRead);
var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
var cold = GeometryPreviousWorldAuthoring.CheckedRecord(
    shader, shader.Graph.Constant(new Vector4(0, 0, 0, -1)));
composer.Compute("previous-world", previous,
    shader.Build("coldPreviousWorld", cold));
composer.Resources.GeometryPreviousWorld(meshId, previous, objectId);
```

実際の変形Motionでは、作者がNumericHistoryから旧位置を読み、現在の生存／出生／epoch／clockでwを決める。同Graphの`currentWorldRecord`と`authorValidatedPriorRecord`を制作し、次の形で書き分ける。

```csharp
var pair = motionShader.BuildComputePair("worldMotion",
    new("current", currentWorldRecord),
    new("previous", GeometryPreviousWorldAuthoring.CheckedRecord(
        motionShader, authorValidatedPriorRecord)));
composer.ComputePair("motion-pack", pair,
    new("current", currentWorldBuffer),
    new("previous", currentFramePreviousWorld));
composer.Resources.StoreHistory(worldHistory, currentWorldBuffer);
composer.Resources.GeometryPreviousWorld(
    meshId, currentFramePreviousWorld, objectId);
```

この断片のcurrent／previous式とHistory readerは作者の責務である。完全な実装例と凍結した検査条件は[限定checker](../artifacts/shoreline-quality-20261012/gpu-foam-api-checks/Program.cs)を参照する。

## 作者とrendererの有効性

作者は出生ID、寿命、epoch、clockの逆行／ジャンプ、離脱snapshotなどを現在Computeで検査する。rendererはHistoryのxyz／wだけから泡の生存や同一粒子を推測しない。初期Historyは有限xyz／無効markerで作る。非表示の子shellや新しく露出したvertexに、以前の隠した座標を有効な旧位置として与えない。pause、cold late開始、巻戻し、固定時刻Captureをどう扱うかは作者が宣言する。特定の泡の100ms step上限や7.5秒周期はこの汎用APIの制限ではない。

rendererは別に、完了した前owner／Camera／Objectの対応を検査する。`RenderMotionTable.Valid`、SourceEntityId、空でないMotionIdentity、MeshHash、VertexHash、現在／前Worldのidentityが一致した場合だけ、作者のcurrent previous-world bufferをVSへ接続する。初回、reset、対応不一致ではrenderer所有の有限`(-1,-1,-1,-1)`bufferへ切り替える。GPU `CmdFillBuffer`を使い、CPUの頂点配列生成・map・per-vertex uploadは行わない。

未完了のGPU frame／予定frameを前成功baselineにしない。pendingまたはrecording GPU frameがある経路は`GEOMETRY_PREVIOUS_WORLD_COMPLETED_OWNER_REQUIRED`で拒否する。作者のNumericHistoryとCamera／ownerの成功baselineは既存のframe成功完了に従う。候補の有限出力検査失敗時は旧revision・旧Historyを保持する。

## RasterとMotionへの接続

Deferredのprimary layoutに`PreviousWorldX/Y/Z`と`DeformationValid`を同じRGBA32F attachmentとして明示する。既存`RenderGBufferLayout.StandardHalfWithSurfaceUvAndDeformation`を使える。rendererはbinding2／location13へ旧World Float4 streamを渡し、現在三角形のperspective-correct重みで旧xyzを補間する。wだけはnointerpolation。その後に旧Cameraへ投影する。Material UVによる旧位置lookupや、頂点ごとの旧UVを先に投影して補間する手法ではない。

既存`CpuDeformationMotionAuthoring.Merge(shader, view, screenUv, camera, fallback)`がこのattachmentも融合する。名前にCPUとあるが、入力attachmentの契約は同じ。`camera`は`shader.Motion(..., view.Motion)`、fallbackは他の表面に対する既存Motionである。

Raster attachmentのw=0は未宣言Mesh／背景としてfallbackを使う。新APIが出すw=-1はMotion valid0となり、rigidへ代替しない。w=+1でも旧投影の不正・画面外などでMotionが無効になり、後段Temporalも遮蔽・Depth・色・Normalなどの検査でHistoryを拒否できる。

## 容量と完全Graph検査

`ExtendedGeometry`は制作時に明示して選ぶ有限profileである。旧profileの上限は変えない。

|profile|作者Pass／buffer|History|combined宣言上限|完全backend resources／passes|
|---|---|---|---|---|
|Standard|16／16|4|17|64／32|
|Extended|24／24|4|32|96／48|
|ExtendedGeometry|32／32|6|40|128／64|

combinedは作者Pass＋Image＋History＋3×Geometry宣言数で検査する。Target Compileが加えるPassやShadowなども実装どおりに再計上する。`COLOR_HISTORY_GRAPH_BUDGET`はphase／profile／combined／estimatedResourcesなどの内訳を持つ。

ExtendedGeometryの作者resource見積りだけは、Forward／Deferred共通の固定18resource予約を加えない。実際のsource raster、Lighting、attachment alias、検査資源などは完成したbackend Graphが計上する。**予約0は完成Graphが空き容量を保証する意味ではない。**作者の見積りを通っても、最初のDraw／History commit前の完全Graph Compileで資源数・Pass数を検査し、超過は`GRAPH_BOUNDS`で拒否する。新専用backendの128／64も有限枠であり、旧Extendedの96／48へ暗黙変更しない。

途中の海Sceneは完成Graph 111resources／53passesで旧96／48を超えた。receiptのまとめ方を変えるだけでは収まらず、この専用枠を追加した。新枠に数が収まることだけでは、そのSceneのGPU実行・画像・回収成功を認定しない。

Storage bufferの既定64MiB／公開最大256MiB、Deferred ownerなどの既存byte予算と実Device検査は維持する。Geometry用safe stream・数値検査flag／receipt・最大旧World extentのinvalid bufferも所有容量へ計上する。previous-worldは16bytes×頂点数で、最大65,536頂点なら1MiB。NumericHistoryのread/write、現在生成buffer、GBuffer attachmentも別に費用を持つ。GPU内のCopy／Fill、16byte数値検査receiptのhost読取、通常の画像readbackはper-vertex CPU転送と区別する。

## 診断・保存

`ColorPipelinePlan.InspectGeometryInputs()`はMeshId／resource／Bounds／PreviousWorld(ObjectId／resource)を返す。`ForwardRenderer.InspectGeometryPreviousWorld()`はDeclaredMeshes、MatchedMeshes、VertexUploadedBytes、Rejectionsを返す。VertexUploadedBytes=0はこの旧World入力経路のper-vertex uploadを表し、全rendererのCPU転送ゼロを表さない。MatchedMeshesも作者の出生・離脱・水面接触を認定しない。

ColorPlan JSON schema31はPreviousWorldのbuffer／ObjectId／ABIと`ExtendedGeometry`profileを保存し、復元時に型・producer guard・所有・extent・capabilityを再検査する。旧schemaで新宣言を装わない。保存するのは宣言とShader製品であり、作者のruntime NumericHistoryやrendererの前成功Camera／World頂点をcheckpointしない。owned製品から新ownerを作る場合もcoldで始める。

## 実検査と限定範囲

[gpu-v1原本](../artifacts/shoreline-quality-20261012/gpu-foam-api-checks/gpu-v1/receipt.json)は見える741画素／valid741／flag成功だが、理想CPU depth-rayとraster補間の距離3.705209e-5が検査許容2e-5を超えて失敗した。identity VP・64×64 viewportに対する8bit subpixel丸めのCPUモデルは同じ741画素と3.707715e-5を再現した。この8bitは診断仮定でDevice値の実測ではない。

checkerは頂点±.6→±.625、移動量.13→.125を二進正確なpixel境界へ合わせた。許容2e-5は変えず、旧Source／失敗receiptを保持した。[精度監査](../artifacts/shoreline-quality-20261012/gpu-foam-api-checks/oracle-precision-audit.json)に差分と推論の範囲を記録している。

[gpu-v3実receipt](../artifacts/shoreline-quality-20261012/gpu-foam-api-checks/gpu-v3/receipt.json)はCPU14条件、GPU12条件、全owner回収1条件の計27条件がpassed。重複Material UVを持つ3頂点・非格子indexed triangleで、見える800画素／valid800／flag成功、旧World距離の最大は1.260558e-7。cold無効、作者life無効、再出生の初回無効、次frame復旧、w0／非有限候補拒否、旧revision／保存宣言／History保持、owned cold／旧World upload0を確認した。4ownerはそれぞれcreated=destroyed、live0、allocation0で回収した。

対象`Engine.Rendering.Vulkan.dll` SHA256は`bed454b5b1fb6778e215c2e838062988fe08aaaeb365986591d9350d65f340e9`（Vulkan v5）。この実検査は新しい128／64 backend枠のGPU認証へ付け替えない。海Sceneの40shell・状態付き離脱・画質・着水／一般collision・自由落下の物理精度・性能、SDK／NativeAOT／他Target／全rootは別に確認する。

最終の[GPU API receipt](../artifacts/shoreline-quality-20261012/gpu-foam-api-checks/gpu-final-v7/receipt.json)はVulkan v7／Rendering foam-v1の実DLLで39条件passed（CPU26・GPU12・回収1）。新旧backendのmax受理／resourceとPassの各1超拒否・不正enumを12条件追加した。同じ最終製品を使う海Sceneは近景／全景各240Present、通常画像転送0・全回収を[専用進捗](../plans/breaker-foam-geometry-progress.md)へ保存した。これは当該Sceneと限定Motion経路の実行確認であり、物理精度・参考画質・60FPSを認定しない。
