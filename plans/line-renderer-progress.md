# 点列のLine Renderer・制作と確認

2026-10-09。ユーザーのUnity LineRenderer相当の依頼で、公開engine helper `RenderLineDefinition`／`RenderLineOptions`を追加した。[公開C#契約](../spec/line-renderer-v1.md)／[制作Sample](../assets/showcase/line-renderer-lab/README.md)／[実録画](../assets/showcase/line-renderer-lab/preview.gif)。

点列のimmutable更新、世界mの全幅と幅curve、HDR RGBA gradient、View／FixedNormal、local-to-world変換、Loop、Stretch／距離Tile UV、Miter／Bevel／Round corner、Butt／Square／Round capを扱う。1024点・8keys、既存32byte頂点と通常Material Surfaceへ接続する。前の解析GPUトレイルSampleと異なり、任意の現在点列をCPUでMeshへ変換しGPUへuploadする。自動attachment履歴や新Backend／shader ABI／packet／保存schemaを追加しない。

## 制作Sample

33点の青紫waveを毎frame動かし、幅を端から中央へ変える。7点のmagenta boltでは丸い角と端を見せ、64点のgold ringはFixedNormal／Loopとlocal点の`WithTransform`を使う。opaqueの球と台座、room／PointLight、20度のCamera移動、明示multiscale Bloomを置く。動的Meshの全候補とMaterialのlength uniformを作ってから、Scene.TryEditで原子的に更新する。同Materialを使い、点更新ごとにCookしない。

Sampleは7作者Pass／5Compute／7Buffer／0History。Bloom6とTarget Tone1で、線そのもののComputeはない。既存Pass／Geometry／Buffer／保存上限を維持する。画像textureは使わず、Tileは普通のMesh UVとgradient正規化を示す。Texture画像が必要なら公開Custom MaterialへUVを渡す。

## Source・Buildと失敗原本

新engine Sourceは`src/Engine.Rendering.Vulkan/RenderLineAuthoring.cs`のみ。accepted MagicのVulkan Sourceへこの1fileを加えて凍結し、Core／Rendering／Live host DLLはaccepted製品を再利用した。root並行OceanのSourceを取り込まず、Catalog v84を今回の検証製品へ更新した扱いにしない。発見入口は公開仕様とAI素材索引。SDK exporterと全root Buildは今回実行していない。

`artifacts/line-renderer/verification-source-v3`／`source-v3-before-build.json`は452ファイルの凍結Source。新helper SHA256は`ed1450cb1b529ed1751c718eb7a63728b547266ca2013e3d8e048299f7d5f125`、focused Sourceは`2d22f486955e41195f7333c7cad78a277e2cf7c20d57c657d3ba4b6204749f3e`。`products/probe-v2`のWindows CoreCLR／win-x64 Release Buildは警告0／error0、1分12.95秒。Core／Renderingはaccepted Liveとbyte一致、Live-v2のVulkanはProbeとbyte一致。他4個のEngine DLLはaccepted製品と一致。

`restore-v1.log`はネットワークからNuGet脆弱性情報を取得できずNU1900で停止した原本。以降は同じ固定cached packageでrestoreし、今回のoffline Buildに限ってNuGet auditを無効にした。新packageを追加していない。`build-v2.log`はSampleのLineAppearanceでVulkan namespaceを欠いたCompile失敗、`products/probe-v1`は部分出力として保存する。修正後の最終Source／Productと混同しない。

read-only reviewで、正の小さいTile UV lengthが1e-6へのclampによりgradientを壊す問題を修正した。正値は保持し、collapsedのみ1、Nativeは1e-20で防御する。閉Loopの3distinct条件・終端近点のwhile除去と、Round capの最小2分割を追加し、最終focusedへ境界検査を接続した。code／sampleの初版、source-v1／v2、game-source-v1／v2を保持する。

## 独立CPU／実GPU・保存と所有

`focused-v1/report.json`は38確認passed（CPU／Cookを含む）、GPU passed。独立double arc／変幅／UVが全straight頂点を検査し、Camera／固定法線、世界変換、Miter上限とBevel fallback、Round support、Loop closing、重複・反転・平行・幅0・保守Boundsを確認した。通常Drawの画像転送0、点とlengthを変更してもMaterial Cookなしを確認した。CPU Mesh uploadを0とは表現しない。

実GPUのtone前HDRを既知opaque背景と独立gradient／opacity／featherから評価した。Additive2,800pixelの最大差約.0021925、更新Tile3,160pixel約.0022065、合法tiny Tile80pixel約.0019864、Premultiplied2,800pixel約.0021494。opacityを一度だけ掛ける。CPU ShaderEvaluatorはNativeを明示拒否し、CPUからNative式を実行した扱いにしない。

受理後SaveCurrentは40,951bytesで既存512KiB内。ShaderとMaterial defaults／最新Tile normalizationを保存し、同じimmutable caller Scene meshを使うbindingなしcoldでHDRと画像がexact一致した。点列そのものやScene geometryをPipelineへ自動保存した結果ではない。不正な負のradiance候補を拒否し、旧revision／入力／defaults／HDR／画像を保持した。accepted／cold／replacement／rejected ownerのnative回収を確認した。

## 実画面・録画・費用

`video-v1`は実1080p producer→1440×810共有Presentで360frame／Camera359変更、Profile無効。`profile-v1`は同Product／同3code Sourceで180frame／Camera179変更。両runとも通常画像転送0・History0、producer／consumer／export／NT handlesの回収、failure／cleanup failureなしを確認した。video producer4,616／4,616、consumer25／25、NT9／9。台帳の件数は資源観測であり、独立寿命の総数へ合算しない。

6frameごとの実Capture60枚から960×540・60GIF frameを生成し、[Sample内preview](../assets/showcase/line-renderer-lab/preview.gif)へ保存した。各100msでsimulationの6秒、2,784,586bytes、SHA256 `86dde8fd24e2095795566c034f671df4ccb54530025f94354ce499c9ef4ad109`。RGB変換・LANCZOS縮小・GIF palette変換のみで、生成画像／補間は使わない。GIF再生速度は実機FPSではない。source PNGのhashを`video-v1-final.gif.manifest.json`へ保存する。

warm seq31〜180の150frame、13native query stageのclock／順序／deltaを監査。first-start〜last-end GPU span中央値1.803024ms／p95 3.379208ms、Bloom6のframeごとのdelta和中央値.55296ms、Tone .292864ms。共有publication copy／consumer Present／scanoutとCPU Mesh生成を含まず、安定60の認証ではない。producer native peak302,938,080bytes。初期Live DPV256×144は226,342bytesで、focusedのMaterial保存40,951bytesとは別原本。

## 再利用の範囲

AI索引の`render.point-lines`からSourceとLive入口を探す。幅curveは点でsamplingして区間を補間するため、細かい形には点を増やす。Loopは幅端値一致を要求し、色端値の差は許可する。自己交差やnonplanar反転の幾何union、任意attachment履歴、Scene collision、tangent Normal mapping、Temporal／前頂点Motion、局所shadow、複数線の一般alpha透明は今回の範囲に含めない。Windows CoreCLR／Forward／GPU1が実確認範囲で、GPU2／NativeAOT／SDK同梱／他Targetは未確認。今回のcommit／pushは実施していない。
