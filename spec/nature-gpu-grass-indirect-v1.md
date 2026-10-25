# GPU草の配置・選別・compaction／Indirect v1

`RenderGrassPopulation`は所有`TerrainHeightfield`、seed、格子寸法／間隔／中心、草丈、作者指定の道の中心線・除外幅と4つのMesh／Material batchを持つ。各batchは通常群のbase/detail、IDで4分の1を保持する群のbase/detail。毎frameのCPU配置済み行列・可視ID表・描画件数を入力にしない。

初回は最大32×32候補、Terrain最大129×129、地形絶対高さ40m・隣接高差10m以内。既存整数mm地形のh10-h01対角、負の高さのfloor、600permille傾斜判定をGPUのsigned32bit整数演算で再現する。道は作者の地形行ごとの中心Xmmを線形補間し、GPUが各候補へ適用する。配置はseedによるjittered gridと16方向の固定yaw。旧CPUの連続yaw／解析sin道と同じ方式だとは扱わない。

所有Sceneは`GpuGrassWindTick`と`GpuGrassPopulation`を併記。公開Scene schema9、Web packet13、GBuffer package schema2が配置・compactionの2つの固定Computeを配布する。旧Scene／packet／packageは維持する。Webは4batchのpaletteを静的所有データとして保持する。Population／paletteの変更はownerを作り直し、camera／風時計は動的な384byte parameterで更新する。

GPUは64threadの配置passで32byte rootを生成し、8workgroupの選別passでcamera／light各4batchを圧縮する。距離帯は既存の詳細22〜34m・通常48〜64m・保持74〜90m。完全fade＋草丈×0.6の外側を除去し、風・回転を包む保守AABBで視錐台判定する。色と影は同じ主cameraの距離基準を使い、影の視錐台はlightとする。画面外のcasterをcameraの選別で捨てない。

各workgroupは64laneの安定prefix scanをtileごとに実行する。最大capacity以内の160byte instance領域と、20byte indexed-indirect引数（indexCount／instanceCount／firstIndex／vertexOffset／firstInstance）をGPUだけで作る。firstInstanceは常に0、各batchのvertex binding offsetで領域を選ぶ。0件もそのまま安全に発行する。通常frameの件数readback・CPUによるdraw count更新は行わない。generated IDはbase`0x10000000+id`、detail`0x20000000+id`の予約域を使う。

VulkanはCompute→Compute、Compute→VertexInput／DrawIndirect、および前frameの利用から次の書込へのbarrierを記録する。WebGPUは独立Compute passとIndirect／Vertex usageを持つbufferを同じcommand streamで使う。毎frame、未使用のinstance領域も明示clearし、診断へ未初期化領域を返さない。色・影は既存の根元固定GPU風と逆Jacobian法線を共有する。

対象はopaque StandardHalf GBuffer、4batch、identity vertexと固定Mesh、単一directional shadow map。indexed頂点は最大風振幅を足しても水平半径0.6以内であることを検証し、未参照のbounds頂点はこの判定へ含めない。Motion／History・追加layer・generated geometryとの併用、cascade population、遮蔽／Hi-Z、動的な道や地形、対話物理のauthoritativeな草状態は初回対象外。SimulationはGPUのfloat結果を取り込まず、seed／地形／作者のmask／時計を保存する。

shader1MiB／数値64MiB／Web transaction256MiBを維持し、Population bufferを所有・storage予算へ含める。`CaptureGpuGrassCompute`／Web`readGrassPopulation`は4MiB以内の明示診断で、通常描画の件数feedbackにはしない。従来`InspectGpuGrass`のinstance数はCompute使用時-1、draw回数はCPUが発行したIndirect call数。実際の圧縮件数は診断時の引数から読む。

検証は独立CPU参照との全root比較、安定ID順序・引数範囲、選別有無の色／深度／ID／影の一致、遠景0件、風時計だけの輪郭／影変化と圧縮matrixの不変、不正候補の旧画像保持、終了時回収を行う。GPU queryは近遠の短い代表測定とし、全frame60FPSとは区別する。

生成入口は配布SDKの`new-nature-gpu-grass-indirect-game.ps1`、共通C#例は`tools/nature-gpu-grass-indirect/SurfaceRecipe.cs`／`SceneDemo.cs`。試遊は`eng/play-nature-gpu-grass-indirect.ps1`、既定Web8851。
