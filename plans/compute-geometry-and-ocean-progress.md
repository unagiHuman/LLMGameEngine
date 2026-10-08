# Compute→Geometry・Gerstner海面 — 進捗

2026-10-07。[公開C#・GPU検査・保存契約](../spec/compute-geometry-and-ocean-v1.md)。[制作ロードマップ](llm-rendering-authoring-roadmap.md)と[UE機能対応表](../spec/ue-rendering-capability-roadmap.md)のR27 Waterに対し、波形Geometryだけを限定着手する工程。

## 今回の実装範囲

数値Compute／CopyのGPU Bufferを、公開`GeometryVertices`から既存Meshの頂点streamへ接続する。固定indices、共通Material／instance World／ObjectIdを保持し、Forwardとfused DeferredのGeometry・Shadowが同frameの生成Position／Normal／UVを使う。頂点ABIは32bytes、数値RGBA32Floatを2要素で1頂点とする。作者がVertexReadを明示し、Retained・固定extent・単一writerと依存閉包を検査する。

Sceneより前のCompute／Copy依存閉包を実行し、GPU guardが生成頂点を検査してsafe streamへ渡す。通常owner Fence後にはMeshごと16bytesの失敗metadataを読み、波形頂点や画像のCPU転送を通常Drawへ追加しない。画像転送0とmetadata取得のCPU費用は分けて報告する。失敗候補の旧Renderer／Plan／値／Revision／warm History保持、guard製品を含むowned保存とcompiler-free cold再生成へ接続する。

GPU変形MeshをCPUのflat頂点だけでcullしない。rigid MotionをそのMeshの前frame変形へ流用しない。初回は旧Deferred逐次Submit比較経路、tangent消費Material、Scene出力に依存する変形、FrameTransient、WhenInputsChangeを明示拒否する。Windows `compute-geometry-v1`を必要能力として宣言し、新機能を使うColorPlanだけschema20にする。既存上限と旧schema／bytesは維持する。

`OceanWaveAuthoring`は1..8のGerstner波、解析的Normal、Time Uniform、全時間の保守的Boundsを作る標準C# helper。通常の`RenderAuthoringComposer.Resources`／`Compute`／`GeometryVertices`を使い、波専用の内部描画分岐を追加しない。初期Scene Meshは固定indicesとflat gridを一度作り、表示波形はGPUで生成する。独立double参照は明示検査用とする。

## 検証状態

Windows CoreCLR、NVIDIA GeForce RTX 4070 Laptop GPU／Vulkan 1.4.341。最終製品`artifacts/compute-ocean/product-v4`の対象Buildは警告0／error0。公開波API＋CatalogのCPU78確認、代表run56確認（CPU契約を含む）がpassed。原本は`artifacts/compute-ocean/api-v4.json`と`artifacts/compute-ocean/gpu-v4/report.json`。Vulkan Validation Layerは無効であり、Layerによる同期認証とは区別する。

|対象|今回に絞った確認|状態|
|---|---|---|
|CPU契約|owner／usage／producer／unbound、cached・transient拒否、schema20 roundtrip、欠落Capability、guard/copy/host込みのBuilder／Target容量拒否|passed。Copy閉包はCPU確認。Scene依存・旧schema全matrixは今回未再実行|
|波helper|grid／index budget、波数・domain／slope拒否、全Time域のBounds、解析的Normalの独立微分参照、Timeのみ同IR|passed。法線差最大1.33e-5|
|代表GPU|Compute→Geometry、Forward反射、fused Deferred・同frame照明、Material経由Directional Shadow|passed。187頂点の全8成分は独立double参照との差≤4.12e-7。Forward全RGBAはCPU変形Meshと完全一致。Shadow全texel差≤2.98e-8|
|不正実GPU|Bounds外Position、有限のゼロNormal|両候補をGPU guardで拒否。NaN／Inf・極端な変換の故障注入は今回未実行|
|失敗候補|旧Revision／保存bytes／現在Time／頂点／画面、候補回収|passed。新しいwarm History fixtureの比較は未実行|
|owned cold|現在Time保存、所有guard／Shaderからcompiler-free再生成、全頂点bits／表示|passed。Forward DPV67,797bytes、Deferred63,188bytes。同Scene入力を別GPU ownerへ渡す。元authoring Shader・固定Shader pathへのfallbackなし|
|資源と通常転送|回収、Meshごとの16B metadata、通常波形・画像転送0|14回収観測Created=Destroyed=1,623、live0／allocation0。24 ordinary Drawで新native0／Cook0、1Submit、16B receipt、画像転送0|
|短時間性能|17×11grid／2波、192×128 Deferred、warm3後24Draw|Draw中央値0.41675／p95 0.6614／最大0.9018ms。通常GPU timestampは空receiptのため未取得|

Uniform値更新のCPU中央値0.01395ms、通常frame metadataのJSON生成中央値0.06970ms／49,692bytesをDraw wallとは別に記録した。このJSON量は診断frameを明示serializeした値であり、Console wire量ではない。native allocationは4,741,568bytes。元頂点とsafe stream各5,984bytes、検査flag／readback各16bytesで、guardの追加論理容量は6,016bytes。性能原本は`gpu-v4/ocean-deferred-draw-timing.json`／`ocean-deferred-memory.json`。Explicit Captureや頂点readbackは通常Drawの計測に混ぜていない。小Sceneのoffscreen実行であり、1080p・実Present・長期60FPSの証明ではない。

製品SHAは`artifacts/compute-ocean/product-v4-manifest.json`。ProbeのBuild SHAは`d4d0a99c673ae3f7a4af9a6aba473243822716a7e4ba8fc795b665c991d6bf25`。guard SHAは`5b4dc5b50de66c0c005eee709600cd6f3826f4de34a5b1c10413a0821a9b1fb3`。Rendering／Vulkan／Probeと固定Shader配下399fileのGPU前後hash変更0（`source-before-v4.json`／`source-after-v4.json`）。これは全repository・外部依存の閉包snapshotではない。

入口は`eng/verify-compute-ocean.ps1 -ProductDirectory artifacts/compute-ocean/product-v4 -OutputDirectory artifacts/compute-ocean/new-run -ShaderDirectory artifacts/compute-ocean/shaders-v1/a -Gpu`。Built Probeの`compute-ocean-api-probe`はGPUなしの公開API／Catalog確認。Catalog v50／21契約／32,693 UTF8bytes、Plan20は新Geometry使用時だけ。新しく空の出力先を使う。

失敗原本は残す。`api-v1.json`はCatalog32KiB境界、`gpu-v1`はfixtureのMaterial ID、`api-v2.json`は既存Pairの条件付きCapability記述欠落でfailed。容量上限を増やさず修正した。`gpu-v3`はMaterialだけで追加されるShadow Passが後からGraphへ挿入され、生成頂点のVertexReadが抜ける失敗。最終Graphを再検査して実Barrierへ接続し、`gpu-v4`でShadowの変化2,046texelと独立参照照合を確認した。変換の絶対envelope／距離二乗、native Descriptor handle種別、実visible数もレビューで修正した。

通常確認はCPU契約と代表GPUへ絞った。変更に関係しない全旧suite、複数Target、Native全GPU、Console／SDKの完全matrixは今回未再実行。短時間性能と制作成功率の評価は分け、LLM制作課題の成功率改善は未測定とする。

## 残る工程

R27のFFT spectrum、透明／屈折、泡、岸／深度、流れ・浮力Simulation、underwater、LOD／tessellationは未対応。今回の波形GeometryからWater全体が完成したとは扱わない。前frameの生成頂点を使う正しい変形Motion、一般tangent検査、transient／cacheとの組合せ、Console／SDKの完全制作統合、他Target、一般動画品質、長期60FPS、LLM制作評価も別工程として残す。

既存Scene／Material／Lighting／Postとの共通制作と実GPU接続を先に確認し、その証拠から次のWater品質工程を選ぶ。GPU float結果を権威あるSimulationへ直接戻す契約は追加しない。
