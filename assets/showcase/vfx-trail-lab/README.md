preview GIFはローカルのみのLLM解析用で、リポジトリには含まれない。必要時に生成し、解析後は削除してよい。記録されたパスや録画情報は参照用で、ファイルの存在を保証しない。

# 双彗星の連結トレイル

cyanとvioletの2本の発光Ribbonが、暗い円形台座と中央のcrystalを前後から編むSample。隣接する断面の頂点をtriangleで接続し、細い白い芯、彩色した縁、寿命で細くなる尾、発光する先端と小さな火花を、公開C#のCompute／生成Geometry／Additive Materialから構成する。

AI用の制作素材として[素材索引](../ai-samples.json)へ接続する。安定IDは`vfx.twin-ribbon-trails`。[AI参照metadata](ai-sample.json)にLive入口、複製するSource、調整点と確認範囲をまとめた。[実録画preview](preview.gif)はローカルに生成した場合のみ参照でき、リポジトリには含まれない。

`trail.json`をLive Sourceへ指定する。このdirectoryの`Scene.cs`、`TrailAppearance.cs`、`TrailRibbon.cs`、`Module.cs`を一緒に複製すると、新しいSceneを制作できる。画像atlasや外部素材のruntime読込みは必要ない。

.45秒に出現し、4.65秒まで1.4周の有限軌道を進む。2本目は半周ずらす。各帯の80segmentは現在時刻より過去の作者軌道をGPUで評価し、その位置に接続する。尾の寿命は1.05秒で、5.7秒の終了後には帯・先端・火花を消す。時刻をmoduloで繰り返さない。任意の実Objectの移動履歴を保存するattachment trailではなく、有限の作者軌道から再構成する見本である。

全Geometryを固定512vertexのsingle meshへまとめ、通常32byte頂点形式のPosition／Normal／UVをComputeで生成する。strip324頂点、先端8頂点、火花96頂点、未描画padding84頂点。RGBA32Fの256×4 bufferへ1頂点を2個のfloat4として保存する。Historyは使わない。HDR ForwardのAdditiveは帯の色を重ね、中央pillarとcrystalにはopaque Depthで遮蔽される。局所影はなく、cyanとvioletのPointLightは作者の2個の先端位置だけをCPUで更新する。粒子ごとのCPU更新や通常Drawの頂点／画像readbackを追加しない。既存Geometry guardの16bytes検査metadata取得は維持する。

`TrailRibbonDefinition`は`Samples.VfxTrail`に置くゲーム側の制作helper。固定mesh topologyの`CreateMesh`、生成頂点の`Compose`、有限clockの`WithTime`、`Bounds`／`VertexExtent`、診断用`EvaluatePath`、通常Surfaceの`Material`を使える。今回engine DLLを変更せず、受理済み製品の公開Compute／GeometryVertices／Additive／Bloomを再利用した。配布engineの新しいtrail APIやSDK同梱を意味しない。

作者Planは8Pass／6Compute／8Buffer／0History。頂点Compute1、multiscale BloomのCompute5＋Color1、Target ToneのColor1を構成する。Forwardの既存native描画、geometry guardと出力stageはnative台帳で区別する。Extended24Passと既存の保存・容量上限は変更しない。帯の尾は寿命による幅と後方位置のtaperを掛け、先端から尾への細さを保つ。

制作する入口（repository rootから新しい出力directoryを指定する）：

```powershell
$env:ENGINE_SHOWCASE_RENDER_THREAD = '1'
$env:ENGINE_SHOWCASE_GPU_FRAMES_IN_FLIGHT = '1'
pwsh -File eng/engine.ps1 render showcase --watch --live-source assets/showcase/vfx-trail-lab/trail.json --output artifacts/vfx-trail/my-new-run --frames 360 --animation-step 0.016666667 --save-pipeline false
```

調整する主な場所：

- `TrailRibbon.cs`：軌道、開始／終了時刻、尾の寿命、帯幅、細い芯と彩色縁の強度。GPU軌道・tangent・CPU診断式・宣言Boundsを一緒に変更する。生成GeometryとMaterialが同じclockとUV規約を使う。
- `TrailAppearance.cs`：2個のPointLightの色・範囲・終了時の減衰、床と台座が読めるroom光。局所影は含まれない。
- `Scene.cs`：台座、pillar、crystal、Cameraの構図と動き、明示multiscale Bloom。Bloomはnarrow5／wide28px、intensity.75、threshold.7から開始する。Targetへ2個目のBloomを追加しない。
- `Module.cs`：Liveの毎Frame入力。生成頂点用の`Ribbon.PassId`（既定`user-trail-vertices`）へ`WithTime`を渡す。`Scene.cs`ではMaterial bindingの`WithUniforms`から`trailTime`へ同じ効果時刻を渡す。

`FrameAt`では効果時刻とCamera時刻を分けて保持できる。Additiveは通常`BuildSurface`のEmissionへcoverageを一度掛け、opaqueのDepthで遮蔽する。未知attachmentの履歴、前成功meshのMotion、透明Temporal、吸収のある煙、Scene衝突はこの見本に含めない。

2026-10-09の凍結限定CoreCLR／HDR Forward／GPU1製品で、CPU／API／Cookを含むfocused16確認と実GPUをpassedした。描画後`SaveCurrent`は247,092bytesで既存524,288bytes内。全game bindingを外したcoldで、512生成頂点と固定View画像をexact再生成した。History checkpointは使わない。出生前と5.7秒の終了後は全indexed triangleが面積0、zero-normalの候補拒否と旧owner保持も確認した。Probe Buildは警告0／error0、Core／Rendering／Vulkanの3DLLは再利用Live製品とbyte一致。これらを全root Buildや旧VFX工程の件数へ合算しない。

最終`video-v3`の実1080p producer→1440×810共有Presentは360frame／Camera336変更、`profile-v1`は180frame／Camera168変更。両runの通常頂点／画像転送0、History0、正常回収を確認した。producer native peakは302,964,272bytes。Profileのwarm31～180の150frame、17native query stageのfirst-startからlast-endのGPU区間は中央値1.96392ms／p95 3.0392592ms。頂点Compute中央値.006608ms、Bloom6Passをframeごとに合計した区間の中央値.600064ms。共有publication copyとconsumer Presentを含まず、安定60FPSの認証ではない。[性能原本](../../../artifacts/vfx-trail-lab/performance-summary.json)／[制作契約](../../../spec/vfx-analytic-trail-sample-v1.md)／[制作・検証記録](../../../plans/vfx-trail-sample-progress.md)へ条件を分けて保存する。

[実録画preview](preview.gif)は960×540、simulationの6秒。10fpsの時刻で得た実Capture60枚をresize／palette変換し、Pillowの同一frame統合によりGIF57frameとなった。durationは200ms＋100ms×55＋300msで、生成画像や補間を使わない。録画のcadenceを実機FPSへ読み替えない。中央pillarの前後関係、明るい先端と細くなる尾、cyan／violetの縁を読むための小型Sceneであり、全視点・全帯幅の時間品質や完成したゲーム空間の品質見本の認証ではない。GPU2、NativeAOT、SDK同梱、他Targetは別工程に維持する。
