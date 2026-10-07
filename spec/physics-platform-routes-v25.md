# 保存・再開できる移動床Route v25

2026-10-07の試用向け追加。`Route25` は、[Integrated24](physics-integrated-controller-v24.md)の移動床へ一回移動・閉路・往復の予約を接続する。歩行、Jump、Dynamic／Joint応答、支持carryの数値profileはv24をそのまま使う。

## 公開C# API

```csharp
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

var controller = new RoutedControllerSession(world, bindings, actorUuid,
    new CapsuleControllerSettings(actorColliderId));
var handle = controller.Get(platformUuid).Handle;
uint id = controller.GetColliderId(platformUuid);
var start = controller.Physics.Bodies.Single(b => b.State.Definition.Id == id).State.Position;
controller.SetPlatformRoute(platformUuid, handle,
    [new PlatformRouteLeg(start + new PhysicsVector3(Fix64.Scale / 16, 0, 0), 16)],
    PlatformRouteMode.PingPong);
controller.SetInput(controller.ControllerHandle,
    new CapsuleControllerInput(new(Fix64.Scale / 256, 0, 0), Jump: true));
byte[] pending = controller.Save();
var resumed = RoutedControllerSession.Load(pending);
resumed.Step();
```

world constructorはv24と同じ `extraSchemas`／`seed`／`systems` を受け取る。`new RoutedControllerSession(integratedSession)` は呼び出し側のSessionを私有Forkへコピーする。共通 `IControllerSceneAuthoring`、入力、Body／地形／Joint FIFO、`Step`、`Save`／`Load`／`Fork`／`Restore` を公開し、Step結果は `IntegratedControllerStepResult`。`IntegratedSession`／`Session` はコピーであり、取得側の変更をownerへ戻さない。custom ECS systemを持つSessionは直接Stepを使い、任意delegateを制作Gameへ保存しない。

`Routes` は `PlatformRoutePlan[]` を返す。planは `Entity`、full `Handle`、`ColliderId`、`StartTick`、`StartPosition`、`Mode`、`Legs` を持つ。`PlatformRouteLeg` は絶対座標の `TargetPosition`、`DurationTicks`、任意の `YawSpeedRaw`（既定0）。getterはLegsを含めて防御copyする。`PlatformMotions` にはrouteの現在legも含まれる。

## Routeの定義と上限

|項目|契約|
|---|---|
|Mode|`Once = 1`、`Loop = 2`、`PingPong = 3`|
|個数|routeは最大63。routeの現在leg、通常motion、manual targetの合計も最大63|
|Leg|1〜8。各durationは1〜65,536Tick|
|並進|各点の各軸±1024m。各legの `ceil(abs(target-start)/duration)` は各軸1/8m/Tick以内|
|Yaw|raw固定小数点のrad/s、絶対値4以内。非zero yawはTriggerでないpure-yaw kinematic Boxのみ|
|所有|Actorを除くstaticかつkinematic Body。同UUID・index・generation・Collider IDを照合|

各legの始点は直前のtarget、最初だけ予約時の現在位置。将来legも設定／Load時に範囲とyaw profileを検査し、現在legがyaw0でも将来のTrigger回転を拒否する。Loopの最終targetは `StartPosition` とrawで一致する必要があり、開いた列を瞬間移動で閉じない。

PingPongはforward列の後に、最後のlegから最初のlegへ逆順に戻る。逆legは直前の点をtargetにし、durationを維持し、yawの符号を反転する。Loopは各legのyaw方向をそのまま繰り返す。同じ位置をtargetにした1leg Loopで連続pure-yawを宣言できる。

## Tick位相と唯一の権威

位相は `Tick - StartTick` から決める。Loopのperiodはforward durationの総和、PingPongはその2倍。各Tickの並進は現在legの絶対TickからInt128整数補間し、leg終端ではtargetへexactに到達する。wall clockや表示frameで進めない。Onceは全leg終端でrouteを除去する。

唯一の永続Physics／ECS権威はinner `IntegratedControllerSession` のRIGSES22。routeはその公開motionを予約する上位入力であり、追加Worldや追加物理Stepを持たない。私有candidate上で **inner.Stepを一度 → 終端owner検査 → 次leg予約 → 全定義・保存検査 → 交換** の順に進む。境界Tickの最後の移動には旧legのrateを使い、次legのrateは次Stepから適用する。Once終了時もfullhandleを確認してから除去する。

次leg予約、FIFO適用、後段System／RNG、CCD、支持、保存の失敗は、旧route／input／FIFO／inner全bytesを保持する。移動中のBody削除や寿命交換は保留保存できても、Stepでstale ownerを拒否する。先にrouteを止めてから削除する。Gameは現在subplanとOnce全期間の終端を `MaximumTicks` 以内に制限し、Tick加算をoverflowさせない。

## 手動操作との競合・停止

同じownerのroute置換は現在pose・現在Tickから原子的に予約し直す。通常motionまたはmanual targetがあるBodyへの新routeを拒否し、active routeへの `SetPlatformMotion`／`SetKinematicTargets` も競合として拒否する。別Bodyでは共存できる。

`ClearPlatformRoute(entity, handle)` はrouteとその現在legを取り消し、routeのないBodyの通常motionを保持する。`ClearPlatformMotion(entity, handle)` はrouteも取り消し、次の境界で再起動させない。`ClearAllPlatformMotions()` は全route・通常motion・manual targetを同じ候補で取り消す。停止は現在poseを保持し、Tickを巻き戻さない。

## 制作命令と保存

Gameの `PlatformRouteCommand(entity, handle, legs, mode)` は次の5引数命令を生成する。既存 `platform-motion`／`platform-yaw`／`platform-motion-yaw`／`platform-target` を保持し、`platform-stop` はrouteも停止、`clear-target` は全予約を取り消す。

```text
platform-route UUID index generation once|loop|pingpong xRaw,yRaw,zRaw,durationTicks,yawRaw[;...]
```

packed legsは1〜8行、各行は5値、全体は最大2048文字。raw値は符号付き整数のcanonical十進表記で、浮動小数、先頭の `+`、余分な0や空白を受理しない。UUIDとfullhandleは現在ownerに一致する必要がある。全文命令欄で任意点列を指定でき、Console／Labは往復・矩形Loop・連続Yawのpresetを提供する。Inspectは `platformRoutesEnabled`、`platformRoutes` と現在legの `platformMotions`／`platformYawRates` を公開する。

新Sessionは `ROUSES25`／version25、新Gameは `PHYCGM25`、Labは `PHYLAB25`。Sessionの保存予算はv24上限＋32KiB、Gameの16MiB上限は維持する。全route定義と唯一のinner `INTSES24` を保存し、Loadではhash・codec／CID・順序・fullhandle・全legの制限・Tick位相と現在subplanの一致を検査して全bytesのcanonical再生成を照合する。Restoreはlineageとinnerの設定・Actor／ECS寿命・schema／system互換を維持する。

旧 `INTSES24`／数値CID／writer、旧profileのcodec対応は変更しない。Route25へ旧保存を読み替えず、保存magic／versionとprofileの不一致を拒否する。起動でprofileを省略すると保存profileを継承し、明示した異なるprofileは準備前に拒否する。live Loadも同profile／lineageを維持する。新SDK9はPHYCGM25対応を明示し、非対応SDKへroute25を送らない。

```powershell
pwsh eng/engine.ps1 physics console --profile route25 `
  --history 1s --log-level play --output artifacts/my-route-console
pwsh eng/engine.ps1 physics lab --scenario ControllerProduction `
  --controller-profile Route25 --history 1s --log-level play `
  --output artifacts/my-route-lab
```

Scene編集は有効とし、`--scene-editing false`／`--stabilized true` を拒否する。履歴window／ログ政策は既存の制作境界を使い、route定義は短いcheckpointでも完全な一次入力として保持する。

## 回転と未着手の範囲

Yaw姿勢はv24のcertified driftごとのnormalized Eulerが権威を持つ。**閉路でexactに戻るのは位置**。Loopでyawを積算し、PingPongでrateの符号を反転しても、丸めや接触によるdrift分割があるため開始orientationへのexactな周期復帰を約束しない。v17の絶対nlerpやlocal-anchor orbitへ置換しない。

支持carry、有限支持の終端検査、一本直線の実Actor経路、近接回転の具体拒否はv24と同じ。一般3D回転床、dynamic支持／有限質量Actor、複数Controller同一World、折れ線段差／slideの共同経路、曲線／自動経路探索は未着手。Route25の点列は床のTick間予約であり、それらの数値能力追加を表さない。
