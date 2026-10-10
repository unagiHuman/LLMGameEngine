# 有限GPU Emitter・公開C#契約 v1

2026-10-09。VFX開発のV2として、固定capacityのtetrahedral mesh粒子にrate、識別付きburst、開始／停止／kill、有限timeline、pause／step、保存を追加する。公開Compute／NumericHistory／Geometryと[HDR Forward Additive](vfx-gpu-particles-v1.md)を再利用する。対象はWindows CoreCLR、HDR Forward、GPU受付容量1（GPU1）。この文書はSourceの契約であり、検証結果・性能・実共有Presentの受入は[進捗](../plans/vfx-gpu-emitters-progress.md)で別に確定する。

## 公開APIとゲーム側構成

`Engine.Rendering.Vulkan`の公開APIを使う。

- `GpuParticleEmitterAuthoring.CreateMesh(meshId, options)`：slot当たり4頂点・12indexの固定tetrahedron topology。
- `BuildEmitter(composer, id, meshId, options, initialFrame)`：入力packet、birth／velocity、頂点展開の3 Computeと3 NumericHistoryを同ownerへ登録する。`id`は既存ID検査に加えて32文字以内。
- `GpuParticleEmitterComposition`：`Options`、`Births`、`Velocities`、`Vertices`、`Packet`、`PassId`、`Shader`と`WithFrame(frame)`。`WithFrame`は検査済みpacketを同じShaderのUniform値として一括更新する。
- `GpuParticleEmitterController`：有限scheduleを管理する小さいCPU入力controller。粒子ごとのCPU更新・GPU readbackを行わない。
- `GpuParticleEmitterFrame`／`GpuParticleEmissionSection`：ownedのclock、epoch、kill cursor、有限section列。`Sections`はcopyを返す。
- `GpuParticleEmitterSnapshotJson.Write/Parse`と`Controller.Save/Restore`：効果設定、有限入力列と現在のplayback状態を保存する。

Sceneへ同じmeshIdのMesh、Additive Material、`CastShadow=false`のInstanceを登録する。[Scene.cs](../assets/showcase/vfx-emitter-lab/Scene.cs)／[Module.cs](../assets/showcase/vfx-emitter-lab/Module.cs)が完全なゲーム側例。

```csharp
var options = new GpuParticleEmitterOptions { Capacity = 1024, Rate = 220 };
var controller = new GpuParticleEmitterController(options, running: false);
controller.Burst(0, eventId: 1, count: 128);
controller.Start(0);
controller.Stop(2);
controller.Start(3);
controller.Move(3.5f, new Vector3(.5f, 1, 0));
controller.Burst(4, eventId: 2, count: 64);
controller.Kill(5);
controller.Start(5.5f);
controller.Stop(8);

// RenderAuthoringJobのauthoring delegate内。SceneのMesh/Material bindingは別に登録する。
var emission = GpuParticleAuthoring.EmissiveMaterial(new Vector3(8, 2, .1f));
var emitter = GpuParticleEmitterAuthoring.BuildEmitter(
    composer, "particles", "particles", options, controller.Frame());
composer.Material("particleSurface", emission);
var color = composer.Forward("scene", "world", "view").Color;

// 受理済みsessionへ同じ宣言の値更新。構造変更は完全候補を作る。
controller.Seek(seconds);
job.SetParameters(session, session.Revision, emitter.PassId,
    emitter.WithFrame(controller.Frame()));
```

Materialは`Blend=ForwardMaterialBlend.Additive`と`ProgramBinding=emission.MaterialBinding("particleSurface")`を明示する。Liveは`IRenderLiveParameters`から`new RenderLiveParameterUpdate(emitter.PassId, emitter.WithFrame(frame))`を返す。必要なForward方式と`forward-additive-hdr-v1` featureを`IRenderLiveTargetProfile`で宣言する。Planはさらに`compute-geometry-history-v1`／`numeric-history-input-v1`のimplementationを要求する。不足するDevice／Targetを暗黙に別経路へ切り替えない。

GPU粒子はPresentationの状態。Gameの受理済み入力を一方向に渡し、生成位置・乱数・GPU結果を権威あるPhysics／Simulationへ直接戻さない。

## Options・予算・構造変更

|値|既定|受理する範囲|
|---|---|---|
|Capacity|2048|8〜16,384の2の累乗|
|Seed|17|整数0〜1023|
|Rate|256|finite、0〜16,384 births/秒|
|LifetimeSeconds|2|finite、0.01〜10秒|
|Radius|0.02|finite、0.0001〜1|
|MaximumDeltaSeconds|0.25|finite、0.0001〜1秒|
|Origin|(0,1,0)|finite、OriginMinimum〜OriginMaximum内|
|OriginMinimum／Maximum|(-4,0,-4)／(4,5,4)|finite、各vectorの長さ10,000以下。Originを含む各軸の範囲|
|SpawnExtent|(0,0,0)|各成分0以上、finite、長さ100以下|
|Velocity／VelocitySpread|(0,2,0)／(2,1,2)|finite、Spread各成分0以上、`length(abs(Velocity)+Spread) <= 50`|
|Gravity|(0,-3,0)|finite、長さ50以下|

これらは全て固定宣言で、rateも構造値である。変更はCook／検査／完全候補交換を要する。開始／停止、originのsection追加、識別付きburst、playback clockは同じ構造の入力値更新で扱う。rate0でもburstは使える。Clockとsection時刻はfinite、絶対値86,400以下。

state extentは`min(capacity,128) × max(1,capacity/128)`、vertex extentは`min(capacity*8,512) × max(1,capacity*8/512)`。control packetは8×8のRGBA32Float。`LogicalStateAndVertexBytes = capacity*352 + 3072`はstate出力、物理History buffer、生成／guard後頂点stream、packet出力とそのHistoryを数える。静的Mesh／index、Material、attachment、metadata、native allocation全体は含まない。capacity上限では65,536頂点・196,608indexとなる。既存Pass／Resource／History／storage／owned保存上限を緩めない。

`Bounds`は全sectionのorigin envelope、SpawnExtent、速度範囲、重力、寿命、Radiusから保守的に求め、float評価用の余裕と外向き丸めを加える。`Move`はこのorigin envelope内だけを受理する。Geometry guardは既存finite／Bounds検査を行う。

## 有限schedule・イベント・ring

1 effectにつき最大16 section。rate interval、burst、killは同じsection予算を使い、移動や再開によるinterval分割も数える。常時流入する無限event queueはない。17 section目、総birth数超過、無効値は入力候補を拒否してcontrollerの旧scheduleを保持する。

rate intervalは開始時の小数phaseを保持する。時刻tまでの生成数は`floor(max(0, min(t,end)-start) * Rate + fraction)`。Stopでintervalを閉じ、Startで残りphaseを次へ渡す。phaseは0以上1未満。burstはその開始時刻以降に固定countを生成する。各sectionは連続した`FirstOrdinal`を持つ。

birth ordinalは0始まりで、birth総数の上限は16,777,215。GPU velocity recordのWへordinal+1を保持し、0は空slot。eventId／epochも1〜16,777,215に限定する。float32の正確な整数範囲を超える前に拒否し、wrapしない。

overflow policyは`replace-oldest-scheduled`。ordinalを`ordinal % Capacity`へ割り当て、各slotで現在clockまでの最新ordinalを選ぶ。生存particleも新しいbirthで置き換え得る。空slot探索／dead list／生存数readbackは行わず、全capacityの処理とdraw topologyを維持する。`ScheduledBirthCount`／`SlotReuseCount`は入力scheduleから求めるCPU診断で、GPUの生存数ではない。

Controllerのcommandは時刻順。同時刻での複数commandは呼出順を保つ。未来のcommandを先に登録した後で過去時刻へ新規commandを挿入すると`GPU_EMITTER_COMMAND_ORDER`。既存eventIdへの同じ時刻／countの`Burst`再送はno-opで、後のMoveでも元burstのoriginを変えない。時刻／countが異なる再送は`GPU_EMITTER_EVENT_CONFLICT`。直接Frameを構築する場合もeventIdの重複、section順序、phase／ordinalの連続性を検査する。

|操作|意味|
|---|---|
|Start|停止中ならrate intervalを開く。開始済みなら追加しない|
|Stop|rate intervalを閉じる。既存birthは寿命まで描画する|
|Move|originを変え、開始中ならintervalを分割する。過去birthのoriginは維持|
|Burst|eventId付きの固定countを追加。開始中のrate intervalを必要に応じて分割|
|Kill|rate intervalを閉じ、当該時刻までのbirthを消すkill sectionを追加。再生成にはStartまたはBurstを使う|
|Reset|schedule／phase／kill cursorを空にしてepochを1増やす。指定clockへ戻り、既定ではrate開始。epoch超過は拒否|

複数killをtimelineに保持する。rewindしたclockに対して到達済みのkillだけを適用するため、過去kill前のbirthやkill間の新birthを再構成できる。Resetは新epochの別timelineであり、前epochのevent／birthを再生しない。

## Clock・pause・packet受理

`Pause`中の`Advance(delta)`はclockを進めない。`Resume`は通常advanceへ戻す。`Step(delta)`はpause状態を維持して1回進める。Advance／Stepはfiniteな0〜MaximumDeltaSecondsのdeltaだけを受理する。`Seek(time)`は有効範囲内の任意clockを指定でき、pauseでも時刻を変更する。`Frame(time)`は指定時刻の入力copyを作り、controllerのTime自体を変更しない。

GPU入力Computeはclock／epoch／control／全sectionを1つのpacketへ出力する。前packetとclockおよびepochが同じなら前packetをそのまま返す。通常の同clockで追加したBurst／Kill／Moveなどは次のclock変更まで保留され、packetの一部だけを先に適用しない。新epochは同clockでも新packetを受理する。

V1 burstと時間政策は異なる。V2ではrewindや長いgapも保存した有限timelineを当該clockで再評価する。MaximumDeltaSecondsを超えるSeekでV1のようにage0へresetしない。生存数／slotを順にCPUでwarmupせず、現在clockまでの最新birthを直接選ぶ。rate intervalが長いgap中に生むbirthもring policyに従い最新capacityへ置き換える。

現在のUniform入力とGPUが受理済みのpacketは区別する。同clockの保留入力を含むSaveCurrentを新ownerへ復元すると、cold packetはその入力を初回に受理する。warm／cold画像の同条件比較や受理済みpacketの再現が必要な保存は、入力更新後のclock進行と成功Drawを経て行う。

## GPU layout・解析評価・座標

3つのNumericHistoryはpacket、birth、initial velocity。1 V2 Emitterで既存4 History中3を使い、独立したV2 Emitterを2つ登録すると既存上限を超えて拒否される。粒子slotの2 recordはV1 burstとは異なるlayoutを持つ。

|record|RGB|A|
|---|---|---|
|birth|birth時のorigin＋seedからのspawn offset|birth clock|
|velocity|birth時のinitial velocity|birth ordinal+1、空なら0|

slotのageは`clamp(packetClock-birthClock,0,LifetimeSeconds)`。位置は`birthOrigin + initialVelocity*age + Gravity*age²/2`。反復積分せず、warm／coldとも同じ有限schedule、seedとclockから解析評価する。同clock／epochのrecordは条件が一致すれば前Historyのbitを保持する。uint32 Wang hashの上位24bitを`[0,1)`へ写してSpawnExtentとVelocitySpreadへ使う。GPU／Targetをまたぐfloat全bit一致は保証しない。

寿命到達または空slotはtetrahedron半径とemission寄与を0にする。頂点は既存32byte ABIでPosition／Normal／UVを作り、UV.xは正規化age。表示fadeは`GpuParticleAuthoring.EmissiveMaterial`のRGB emission減衰を使う。

APIのOrigin／Velocity／Gravity／Boundsはmesh-local座標。Instance.Worldを変更すると過去birthもそのrigid transformに従う。world birthの例では`Instance.World=Matrix4x4.Identity`とし、Moveへworld位置を渡す。既存birthは記録したworld位置を維持する。別のlocal/world enum、birth時の任意回転／scale捕捉、動くEmitter transformの自動補間は含まれない。

## NumericHistoryInput・保存・所有

一般能力`RenderShaderBuilder.NumericHistoryInputUniform`はFloat／Float2／Float3／Float4のfinite、semantic None Uniformをnumerical state入力として明示する。低水準では`ColorPipelineBuilder.NumericHistoryInput("user-<pass-id>", uniformName)`を使う。宣言数は1 Passあたり最大64、重複／HistoryClockとの重複を拒否する。

役割付きPassはnumerical出力のComputeで、同PlanのNumericHistoryをsampleしなければならない。同ownerのPlanにcolor Historyが1つでもある構成は`NUMERIC_HISTORY_INPUT_COLOR_HISTORY_UNSUPPORTED`。全Historyをnumericに限定した範囲で、役割付き値をappearance reset hashから除外する。通常Uniform変更は従来どおりreset対象。Run／Build／Asset／render epoch／simulation discontinuity等の既存resetを保持する。役割の追加／削除は構造変更で、同じShaderの値更新に偽装できない。

役割使用時だけColor Plan JSON26、Passの`numericHistoryInputs`、`UsesNumericHistoryInputs`と`numeric-history-input-v1`を使う。Inspectは役割名を返し、Cook／Target identity／owned保存／値更新検査へ接続する。未使用Planのschema選択は維持し、元のV1 burstはJSON25と従来のcold age0契約を保つ。Geometry前依存でのNumericHistory読出し／guard／Fence後確定／候補失敗旧版保持／回収は既存owner契約を使う。

効果JSONは手書きのbounded形式。`schemaVersion:1`、`algorithm:"finite-ring-emitter-v1"`、`options`、`frame`を保存する。optionsは全固定設定、frameはclock／epoch／kill cursor／pause／last command／origin／最大16 section。UTF-8は最大65,536bytes、JSON深さ6、vectorは3成分。全objectで未知field／欠落field／重複field、無効version／algorithm、非finite／順序／範囲違反を拒否する。reflection依存の汎用serializerを契約にしない。

```csharp
string effectJson = controller.Save();
byte[] pipeline = job.SaveCurrent(session);
var replay = GpuParticleEmitterController.Restore(effectJson);
var owned = DevelopmentPipelinePackage.Load(pipeline);
// 別ownerではGPU Historyはcold。保存済みUniform packetと有限timelineから再構成する。
```

効果JSONはcontroller再開用、owned PipelineはScene／Shader／Cook製品／現在Uniform用。同じ効果設定・clock・入力列で組を保存する。GPU packet／birth／velocityのcheckpointやGPU pixel復元は保存しない。cold ownerの最初のDrawで有限timelineを解析的に再構成する。これはV1のage0再開始とは別の明示政策`reconstruct-finite-timeline`。失敗した編集で受理済みProduct／Revision／旧表示を交換しない。

## 例・CLI・未対応

ゲーム側LabにはSparks、Rain、Dustの3例がある。全て固定tetrahedronとForward Additiveを使い、Dustも加算emissionの粉塵表現。煙のalpha透過・吸収・sortを実装した例ではない。[起動と確認](../assets/showcase/vfx-emitter-lab/README.md)を参照する。

focused入口はPipelineProbeの`vfx-emitters --output <new-run> --engine-root <toolchain-root>`。GPU確認には`--gpu --shaders <fixed-shaders>`を追加する。wrapperは`eng/verify-vfx-emitters.ps1`。出力は`report.json`／`plan.json`、GPU時の`emitter.dpv`／`emitter-input.json`等。別processのowned再構成入口は次のとおり。

```powershell
& <dotnet.exe> <Engine.Rendering.PipelineProbe.dll> vfx-emitters `
  --restore-pipeline <emitter.dpv> --snapshot <emitter-input.json> --output <new-restore-run>
```

`InspectHistory`／`InspectGeometryInputs`／`InspectGeometryValidation`／`InspectColorHistory`／`InspectMaterialPrograms`と要求時`ReadPipelineTensor`を使って出所・役割・所有・状態を確認する。通常frameの全粒子／画像readbackを要求しない。

Forward GPU2は未対応で、`GPU_FRAMES_FUSED_DEFERRED_REQUIRED`を返す。fused Deferred／G-buffer／Probe captureへのAdditive、alpha煙／billboard／sprite／flipbook／soft intersection／sort、collision、ribbon／trail、粒子Motion／透明Temporal、無限event queue／rate値の動的変更、compaction／一般atomic／indirect、GPU checkpoint、一般fluid／Volumeは範囲外。検証コードの存在をpassed扱いにせず、実GPU・共有Present・性能・保存再開・回収の結果は別台帳へ記録する。
