# GPU火花burst・公開C#契約 v1

2026-10-09。固定capacityのGPU mesh火花を、公開Compute／NumericHistory／GeometryとHDR Forward Additiveから構成する限定V1。対象はWindows CoreCLR、HDR Forward、GPU受付容量1（GPU1）。Build、focused32確認、実1080p共有Present、NoProfile600frameと正常回収を確認した。費用と確認範囲は[進捗](../plans/vfx-gpu-particles-progress.md)を参照。R30／A12全体や安定60の完成とは区別する。

## 公開APIと最小構成

`Engine.Rendering.Vulkan.GpuParticleAuthoring`は次を公開する。

- `CreateMesh(meshId, options)`：slot当たり4頂点・12indexの固定tetrahedron topologyを作る。CPU頂点は初期placeholderで、GPUがPosition／Normal／UVを置換する。
- `BuildBurst(composer, id, meshId, options, initialTime)`：2つのNumericHistory、position／velocity出力、頂点展開Computeとguard付きGeometry consumerを同ownerへ登録する。`id`は既存ID検査に加えて32文字以内。
- `EmissiveMaterial(radiance)`：FragmentのUV.xを正規化ageとして、linear HDR emissionを`radiance * (1-saturate(age/lifetime))²`へ減衰する。lighting radianceは0。
- `GpuParticleBurstComposition`：`Options`、`Positions`、`Velocities`、`Vertices`、`PassId`、`Shader`、`Time`と`WithTime(seconds)`。`WithTime`は同じShader宣言のclock値だけを更新する。

ゲーム側の[最小Scene](../assets/showcase/vfx-lab/Scene.cs)と[Live module](../assets/showcase/vfx-lab/Module.cs)が制作例。Sceneへ同じ`meshId`のMesh、Additive Material、`CastShadow=false`のInstanceを登録し、Composerで次を組み立てる。

```csharp
var options = new GpuParticleBurstOptions { Capacity = 2048 };
var emission = GpuParticleAuthoring.EmissiveMaterial(new Vector3(12, 3, .25f));
var particles = GpuParticleAuthoring.BuildBurst(composer, "sparks", "sparks", options);
composer.Material("sparkSurface", emission);
var color = composer.Forward("scene", "world", "view").Color;

// 同じsession／Revisionへ値更新。Geometryやcapacityの変更は完全候補を作る。
job.SetParameters(session, session.Revision, particles.PassId, particles.WithTime(seconds));
```

Sceneの素材は`ForwardMaterial`の`Blend=ForwardMaterialBlend.Additive`と`ProgramBinding=emission.MaterialBinding("sparkSurface")`を明示する。GPU粒子状態はPresentationに属し、Physics／Simulationへ直接返さない。

Live moduleは`IRenderLiveTargetProfile`で必要な方式とDevice featureを明示する。VFX Labの宣言は次のとおり。

```csharp
public RenderTargetProfile Profile => new(
    "windows-vfx", 1, "windows", ["forward-v1"],
    requiredFeatures: ["forward-additive-hdr-v1"]);
```

同interfaceを実装しない既存moduleは`WindowsDeferred`を既定とする。`forward-additive-hdr-v1`はWindowsの実Device queryで独立BlendとRGBA32FloatのBlend対応が得られた場合に公開し、Profileの必要featureをFeatures／Implementationsへ照合する。不足は候補を拒否する。作者宣言によるdry CompileはDevice実行・Target認証の証拠としない。

## Optionsと容量

|値|既定|受理する範囲|
|---|---|---|
|Capacity|2048|8〜16,384の2の累乗|
|Seed|17|整数0〜1023|
|Origin|(0,1,0)|finite、長さ10,000以下|
|Speed|3|finite、0〜50|
|Gravity|(0,-3,0)|finite、長さ50以下|
|LifetimeSeconds|2|finite、0.01〜10|
|Radius|0.025|finite、0.0001〜1|
|MaximumDeltaSeconds|0.25|finite、0.0001〜1|

Optionsは固定宣言であり、変更はCook／検査／完全候補交換を要する。Clockのみfiniteな秒値、絶対値86,400以下の値更新。入力拒否は`GPU_PARTICLE_BURST_OPTIONS`／`GPU_PARTICLE_CLOCK`／`GPU_PARTICLE_RADIANCE`等の具体的診断を返す。

capacity上限で65,536頂点・196,608indexとなり、既存Mesh上限内。state extentは`min(capacity,128) × max(1,capacity/128)`、vertex extentは`min(capacity*8,512) × max(1,capacity*8/512)`。`LogicalStateAndVertexBytes=capacity*352`は2 state出力、4物理History buffer、生成／guard後頂点streamを数える。静的Mesh／index、Material、attachment、metadata、native allocation全体は含まない。8,192 slotなら2,883,584bytes。この限定上限を将来の大量粒子の設計上限にはしない。

## 状態・時間・頂点

各slotはRGBA32Floatの2 recordを持つ。

|record|RGB|A|
|---|---|---|
|positionAge|位置|age秒|
|velocityClock|現在速度|最後に受理したclock秒|

それぞれ1 NumericHistoryを使い、同frameのComputePairが次の2 recordを出力する。初期positionは`(Origin,0)`、velocityのclockはcold sentinel `-86401`。slotとSeedのfloat32 bit表現から、salt 17／31／53を使うuint32のWang32 hashを作る。各hashの上位24bitを`[0,1)`へ写し、角度・水平速度係数・上向き速度係数へ別々に使う。同slot／Seedは同じ初速度の宣言を再現するが、GPU間の三角関数・float全bit一致は保証しない。

通常advanceではageを`min(lifetime, previousAge + clockDelta)`とする。位置は`Origin + initialVelocity*age + Gravity*age²/2`、速度は`initialVelocity + Gravity*age`で解析評価し、前位置からの反復積分は行わない。

- 初回／cold owner：最初のclockで全slotをOrigin・age0から開始する。絶対clockの大きさを初回ageへ加えない。
- 同clock：同ownerのpositionAge／velocityClockをそのまま保持する。Draw／Captureの繰返しでageを二重advanceせず、state recordのbitを維持する。
- rewind：clockが前clockより小さい場合、同SeedのburstをOrigin・age0から再開始する。
- 長いgap：deltaが`MaximumDeltaSeconds`を超える場合も再開始する。等しいdeltaは通常advanceする。
- 寿命到達：ageはlifetimeへclampし、tetrahedron半径とemissionの寄与を0にする。全capacityの処理・draw topologyは残り、compaction／可変draw数は行わない。

頂点streamは1頂点につきFloat4を2個使う既存32byte ABI。slotごとの4つの固定cornerからtetrahedronを作り、Normalへcorner方向、UV.xへ正規化ageを入れる。公開Boundsは初速度／重力／寿命の保守的envelopeにfloat評価用の余裕を付け、外向きに丸める。既存Geometry guardでfinite／Bounds／頂点入力を検査する。

Live例の3秒周期はゲーム側moduleが`elapsed % 3`で明示rewindする演出。APIに周期Emitter、rate、event列、slot再利用generationは含まれない。

## 同frame依存・保存・所有

Geometry producerの依存閉包で前frameのNumericHistoryを読む限定能力を追加する。`ColorPipelinePlan.UsesGeometryHistory`が真のPlanだけJSON25となり、`compute-geometry-history-v1`を要求する。未使用のPlanは従来schema選択を維持する。Geometry inputはRetained RGBA32Float・固定indexed Mesh・identity vertex経路で、前Rasterへ状態更新／頂点展開を接続する。Camera／Scene Depthを読むproducer、一般frame input、色Historyはこの経路へ暗黙接続しない。

GPU状態とHistoryは既存renderer ownerに属する。完了状態の採用、History交換、候補失敗時の旧版保持、最後の使用後の回収は既存の所有契約へ接続する。Source実装と、失敗／Fence／回収の確認結果は分けて記録する。

owned Pipeline保存は宣言・Cook製品・現在の公開clock値等を保存する。GPUのposition／velocity／ageそのものをcheckpointへ保存しない。Loadから新ownerを作るとcold initialへ戻り、最初のDrawはage0のburstとなる。warm stateの途中再開、GPU checkpoint、入力列warmup／scrubは未実装。

## HDR Forward Additive

`ForwardMaterialBlend.Opaque=0`を既定として、`Additive=1`を明示選択する。OpaqueはJSONで既定値を省略し、既存Opaqueの保存／hash経路を維持する。Blendは固定Raster状態であり、texture候補や同Revisionの値更新で無通知に変更しない。

同じForward subpassで全Opaque drawの後にAdditive drawを実行する。linear HDR RGBは`source + destination`、Depthは既存Opaque DepthへLess testするが書き込まない。ObjectId／Surface guideを更新せず、destination alphaを保持する。素材factorとtexture alphaは従来どおり1／255。coverageやfadeはalpha透過ではなくemission RGBで制作する。Additive Instanceの`CastShadow=true`を拒否する。

初回経路はWindows CoreCLRのHDR Forward、GPU受付容量1（GPU1）、RGBA32Float color attachmentに限定し、Deviceの独立Blendと対象formatのBlend対応を要する。ForwardのGPU受付容量2（GPU2）は未対応で、指定時は`GPU_FRAMES_FUSED_DEFERRED_REQUIRED`を返す。LDR Forward、fused Deferred、単独G-buffer、Probe capture等の非対応経路を暗黙にOpaqueへ置換しない。MaterialTargetがAdditive pipelineを所有し、候補準備／交換／回収とInspectの実pipeline／Blend modeへ接続する。

## 未対応・検証状態

固定tetrahedronの単発burstとAdditive emissionに限定する。CPU粒子、billboard／sprite／flipbook、煙のalpha合成／sort／soft intersection、Scene collision、継続Emitter／event／overflow、ribbon／trail、compaction／atomic／indirect draw、粒子ごとのMotion／透明Temporal、GPU checkpoint、一般fluid／Volumeは未実装。

公開入口はPipelineProbeの`vfx-particles`とゲーム側VFX Lab。`InspectGeometryInputs`／`InspectGeometryValidation`／`InspectColorHistory`／`InspectMaterialPrograms`等で既存の出所・所有を調べられる。通常の全粒子／画像readbackを前提とせず、要求時tensor診断と既存guardの小さいmetadataを区別する。既存Catalog overviewの容量上限は維持する。

検証コードの存在を成功結果にしない。CPU／Cook、独立ballistic oracle、同clock／rewind／gap、owned cold、Additive遮蔽／重なり、候補失敗・回収、共有Present／移動Camera、性能とnative peakは[進捗](../plans/vfx-gpu-particles-progress.md)で個別に確定する。Windows CoreCLR／GPU1でfocused32、実1080p共有表示、NoProfile600frameと回収を確認した。一般品質、安定60、NativeAOT／SDK／他Target認証は未確認。
