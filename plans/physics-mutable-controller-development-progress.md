# 可変ControllerのGame／Lab／SDK Console接続

2026-10-05、ユーザーの「次お願いします」で[Session v15](physics-mutable-controller-progress.md)の後続を実装した。原104週W43〜45／47、[今回の制作契約](../spec/physics-mutable-controller-development-v1.md)、[MUTCTL15](../spec/physics-mutable-controller-v15.md)を参照する。Windows x64の限定工程であり、物理Alpha全体の受入とは分ける。

## 実装した範囲

新 `Samples.PhysicsMutableController` が唯一の `MutableControllerSession` を所有する。単一のidentity直立kinematic Capsuleとstatic／並進kinematic地形を公開C#から制作する。旧dynamic／JointのGame3・SDK7・Lab14のsceneへControllerを混在させず、新profileを追加した。

完全 `MUTCGM01` は初期／現在Session、全primary command tape、各Stepのゲームlogic結果を保存する。外部Loadは全accepted tapeを再実行し、canonical bytesを照合する。入力・床target・支持地形削除・Body定義CAS・Field編集はUUIDと完全slot／generationへ結合する。所有Mesh Cook、Plane生成、ColliderIdの別寿命での再利用、一般Entity／Label／RNGも扱う。FIFOはScore更新の1枠を予約し、ゲーム側上限を63にする。

通常の描画は派生したowned Observationを使う。返したWorld・Entity配列・nested component配列・保存bytesを変更しても権威Gameは変わらない。受理済みprivate bytesをcacheし、command候補の最初で無効化、成功時だけ交換する。公開Session getterの完全検査と外部Loadの全tape replayは維持する。

可視Labの新scenario `MutableController` は同じGameを唯一の権威として持ち、完全 `PHYLAB15` にLab PauseとGameを保存する。HUDにActor／Ground／段差TargetのUUID・index:generation・ColliderId・kind・定義hash、Grounded／垂直速度／Carry／段差開始Tick／保留入力・床target・FIFOを表示する。支持地形の削除・ID再利用・stale拒否、Capsule寸法／質量CAS、Plane／Flat・Ramp Meshを実操作へ接続した。

SDK8 `PhysicsMutableControllerDevelopment` はSampleと同じ13 sourceと公開APIを生成する。profile `physics-mutable-controller-v1`、serializer `DEVHOST1/MUTCGM01`、strict v1である。Console `--profile controller` に完全保存／Load／Replay、一般Entity／Field、入力／床、地形／CAS、実Runner再起動／Method・Build Reloadを接続した。CoreCLRの同PID／MVID Method更新と、NativeAOTの実publish／新PID候補交換を区別する。

可変表示Assetは独立Renderer候補を準備し、Game完全保存・metadata・実Capture・checkpoint準備が成功してから交換する。破損保存、古いowner、不正C#、pre-commitのcheckpoint IO失敗は旧owner・保留・画像を保持する。適用が不確実な共有境界は既存poison契約を維持する。表示は要求時GPU Color readbackを含み、GPU値をSimulationへ戻さない。

## 限定検証

最終統合原本は `artifacts/controller-snapshot-v2/artifacts/ccon-v1/report.json`、status `passed`、SHA256 `b78cac5cfe09f0dee849590aeddcfbd737bc3406d32e4283877207c55f9148c4`。Windows x64の22 report・10,248検査、10別PIDの各128Tick再開、85全bytes比較446,851,466bytesが一致した。

二つのsource段階を分ける。親 `cdev-v1` はConsoleのtimeoutでstatus `failed` のまま保持し、成功したCPU／Labだけの18 report・10,144検査と、79全bytes比較446,002,520bytesを原本hash／PID／結果／実製品から再監査して継承した。新 `ccon-v1` はConsoleの4 sourceの厳密に指定したtimeout／案内変更と新helperだけを受け入れ、Console／CLIを私有再Buildして4 Console・104検査、6全bytes比較848,946bytesを追加した。成功済みCPU／Labを再実行したものでも、同一sourceの全matrix再検証でもない。公開project openは後述の第3 source段階の補足で、この集計には含めない。

|成功した検証（CPU／Labはphase1、Consoleはphase2）|CoreCLR|NativeAOT|
|---|---:|---:|
|Sample Game main|1,612|1,612|
|SDK8 Game main|1,612|1,612|
|Sample／SDK mixed別PID128Tick（各）|393|393|
|Sample／SDK 段差別PID128Tick（各）|394|394|
|Lab CPU main|141|141|
|Lab段差別PID128Tick|129|129|
|Lab実GPU|4|4|
|Sample Console／実Reload|26|26|
|SDK8 Console／実Reload|26|26|

phase1の宣言263入力・共有182入力・共有lock54・私有製品／解決済みgraph等513件は実行中変更0。これは上記の成功したGame／Lab範囲を再利用する証拠であり、Console失敗を含む親report全体の成功ではない。

phase2は宣言264入力・共有182入力・lock54・継承と新製品／graph等648件が変更0。Console各操作窓446入力も全4件変更0で、SDK8の13 source／manifestと旧SDK7の生成source互換を再照合した。旧SDK7の主要操作／Reload／全旧suiteの再実行ではない。旧SDK7の起動／idle closeは後述の別追試で確認した。

各Labは実611Frame・5 Capture観測、Renderer Created549／Destroyed549・live0／allocation0。Console各496操作、正常14 Runner（CoreCLR各3／NativeAOT各4）の各資源とCaptureを回収し、CoreCLRのALC unloadも確認した。LabとConsoleの正常16 owner合計はCreated4,336／Destroyed4,336・live0／allocation0。40 Capture観測はownerを構成する世代であり、資源合計に再加算しない。全4 Consoleの最終完全DEVHOST1と256×256 GPU PNGは全bytes一致した。初回timeoutで強制終了したRunnerは正常回収集計へ含めない。

公開SDK8 CLIの補足原本は `artifacts/controller-snapshot-v2/artifacts/copen-v2/report.json`、status `passed`、21検査、SHA256 `d055027078a7b1376707ebaa8fa2d662463efcbb1a7f4275435a4c64b1598694`。CoreCLR／NativeAOTの実 `project open --console --save` で69,435bytesの完全保存を復元し、実HWNDのclass／可視性／所有PIDを照合してWM_CLOSEを送った。両Console／Runnerの正常終了0、startup／最終保存全bytes一致、256×256画像、read-only支持地形Inspect、WindowのRun／Close／Destroy／返却とController完了を確認した。両Runnerは各Renderer105／105・live0／allocation0。この追試はConsoleのWindow／Programだけの終了処理変更後の第3 source段階であり、phase2の実Reload検証や全CPU／Labを新sourceで再実行したとは扱わない。idle終了の検証で、操作中closeの一般認証には広げない。

元workspaceへのsource照合は `artifacts/physics-controller-development/source-audit-v2/report.json`、SHA256 `ff484e9eb55c40c0201637e679e2dfa395757ba53e58ef888baa02bd2b16259e`。task選択149file／1,536,503bytesは元sourceとsnapshot全hash一致。phase2の宣言264入力との差分は上記Program／Windowの2 sourceだけで、残り262と54 lockは元hashを保持する。Labの旧Compile Link8と数値helper1は初期snapshot receiptで別照合し、実行窓guardへ混ぜない。公開CLI helperはphase2 manifest外の別hashとして記録した。共有描画の既存30差分と新1fileは別laneとして記録し、戻したり、元sourceの描画を再認証したりしていない。公開CoreCLRの実ALC unload・registrationsAfter／retainedOwners 0もraw hash付きで確認した。NativeAOTにALC unloadの主張はしない。

共通終了loopの旧profile回帰は `artifacts/controller-snapshot-v2/artifacts/clegacy-v1/report.json`、status `passed`、33検査、SHA256 `a74a9185293ce7881ea644eabb40c0ee41b9b4296d73d97e6daadd5ca4cadc52`。生成済みSDK7 authoringのCoreCLRを公開CLIで実Build／起動し、実HWNDのWM_CLOSE、保持したOS process handleによるConsole PID43216／Runner PID44792のexit0、ordered lifecycle、26,989bytesの初期／final／exit packet完全一致、256×256画像・read-only定義Inspectを確認した。2全bytes比較53,978bytes、Renderer101／101・live0／allocation0、実ALC unload／登録残り0。Window／Programとhelper、コピー元／先SDK、私有CLI bundleは前後変更0。新helper SHA256は `25cb4968b8c0869c9ff0af583d385f59547fdd8243123af395f24813c090d8aa` で元workspace／snapshot一致。SDK7のStep／編集／Reload／NativeAOT回帰へは広げない。公開SDK8の21と旧SDK7の33は補足54検査であり、main10,248検査／正常16 ownerの集計へ加えていない。

## 失敗・修正の記録

`preflight-v1` のLabローカル変数によるfield shadow、`preflight-v2` のSampleのusing不足を修正した。Labで複数地形を保留したときの同一ColliderIdも検出し、primary tape sequenceを使ったID候補へ修正した。

`preflight-v3` のCPUと `preflight-v4` の実Lab GPUは、通常の観測で完全Controller証明を繰り返していたため途中停止した。完全なteardown受入として数えない。owned Observationと受理済みbytes cacheへ変更し、外部Loadのstrict検査は保持した。

`integration-v1` はConsole fixtureの再起動時Pause Revision比較と、CoreCLR Method更新前PauseのRuntime間差を読み取りレビューで発見して中断した。再起動は実候補保存との完全比較とゲームbytes／画像保持、Method更新前は同じPause境界へ修正した。失敗・中断出力は残し、最終検証へ混ぜない。

元workspaceの `integration-v2` は全BuildとLab CPU各141／別PID各129検査を通過したが、実行中に共有Vulkanの既存12入力の変更を検出して中断した。物理側の宣言263入力とlockはその時点で変更0。途中のSample／SDK結果を全体の固定source受入へ混ぜず、共有描画変更も戻していない。停止理由と差分hashは同runの `interrupted.json` に残した。

最初のwhole-src独立コピー `artifacts/controller-snapshot-v1/_snapshot/report.json` は、コピー前後の別描画Probeの更新／新規を検出してfailed。実Build・runtimeに必要なProjectReference／Compile Linkの23 source閉包へ絞り、共有Rendering／Vulkanは固定対象に含めて `controller-snapshot-v2` を作成した。1,033 owned file／8,854,882bytesのコピー全hash一致、元入力のコピー前後変更0、静的参照63件を確認した。receipt SHA256は `9db1948b25804e26d01b9c8d6c468e806c32e25dff1358aa3a579cf675d2d31f`。snapshot input manifest SHA256は `738b92728d39c2a3497a265d5a4f9dea5085e1ef6b41cdc0fe38d898e1d3e0b6`。

`.tools` とNuGet packagesは既存資材へのjunction参照、source・第三者資料・dotnet-homeは独立コピーである。junction自体はOS上のread-onlyを強制しない。関連入力を固定した検証用コピーであり、全repositoryのfresh Git clone／CI／正式保存点ではない。後続の別描画laneによる元workspace変更をこのsnapshot検証で認証したとは扱わない。

snapshot `cdev-v1` の最初のConsoleは段差途中Tick228／457 commands・109,820bytesの完全保存をLoadする際、transportの60秒期限でRunnerを強制終了した。通常Stepと段差到達までは通過しており、Load完了・正常teardownの受入には数えない。Controllerだけの保存からのREADY／restore／replayを10分、実操作の外側を12分のbounded待機へ変更した。通常操作と旧profileは60秒を維持し、全履歴・canonical・owner検査を減らしていない。変更はConsoleの4 sourceだけで、成功済みGame／Labの製品と入力を照合してConsole／CLIだけを新しい私有製品で検証する。親原本SHA256は `18804de3313b39a831c876fa5cb9aec32992f21727757542dbfe9aa0bb237e31`。

新 `ccon-v1` のSample CoreCLRでは同じ段差Loadが完了し、完全State／画像が一致した。packet461完了から462（restore応答）完了まで90.201秒を観測した。この差分はUI／wire／strict再検証／Captureを含む実検証の応答間隔で、Load内部だけのbenchmarkや一般性能保証ではない。長い履歴のLoad／再起動が重いことは後続の性能工程へ残す。

公開起動 `copen-v1` はCoreCLRの実表示と完全保存復元を通過したが、WM_CLOSE後の終了を30秒で確認できずfailedとした。共通ConsoleのPumpがWM_QUITを捨て、Runが破棄状態を持たない経路を修正し、WM_DESTROY／WM_QUITで閉鎖状態を保持するPeek loopと作業joinへ変更した。ただし初回の通知消費箇所そのものは確定していない。Readyに実long HWND、phase／lifecycleの観測を追加し、helperも送信成功と所有者を照合した。初回Console PID38728はboundedな通常close再試行後に停止し、正常Console終了の受入へ含めない。失敗原本と停止記録を保持する。修正後の `copen-v2` は両Runtimeの通常終了に成功した。

初回Console停止後、Runner PID19120はstdin EOFで終了し、後からexit／module-unloadのraw観測が得られた。Renderer105／105・live0／allocation0とALC解放は失敗caseの後処理観測として保持し、正常Console終了・最終保存・正常owner集計へ加えない。

## 起動と再現

ゲーム側の最小例。`Observe()` は独立した表示／Inspect用の現在値を返し、完全再開は `Save()`／`FromSave()` を使う。

```csharp
using Engine.Development;
using Engine.Physics;
using Engine.Physics.Session;
using Samples.PhysicsMutableController;

var game = new PhysicsMutableControllerGame();
static long Score(long before, long delta) => checked(before + delta);
game.Execute(game.InputCommand(new CapsuleControllerInput(
    new PhysicsVector3(MutableControllerScene.S / 256, 0, 0))), Score);
game.Execute(new DevelopmentCommand("floor", []), Score);
game.Execute(new DevelopmentCommand("step", []), Score);
var current = game.Observe();
var supports = (current.Ground, current.StepTarget);
var restored = PhysicsMutableControllerGame.FromSave(game.Save());
```

```powershell
eng/engine.ps1 physics lab --scenario MutableController --output artifacts/physics-lab/<new>
eng/engine.ps1 physics console --profile controller --output artifacts/physics-console/<new>
eng/engine.ps1 project create --template PhysicsMutableControllerDevelopment --name ControllerGame --path <new>
eng/engine.ps1 project open --path <project> --runtime CoreCLR --console --save <save.devhost>
eng/verify-physics-controller-development.ps1 -OutputDirectory artifacts/physics-controller-development/<new> -Gpu
eng/verify-physics-controller-project-open.ps1 -InputDirectory <passed-integration> -OutputDirectory artifacts/physics-controller-development/<new-cli>
```

Sample／SDKのCPUは保留と段差途中の各128Tick、Labは段差途中128Tickを別PIDで再開する。共有Build／GPUは排他とし、Console検証中は関連src／eng／assets／tests／specを固定する。

## 残る工程

2026-10-05の追加依頼で[Load応答改善](physics-controller-load-performance-progress.md)を限定受入した。現在状態の証明再利用とコピー隔離を維持し、実ConsoleをCoreCLR93.961→48.542秒／NativeAOT102.559→52.993秒へ短縮した。外部Loadの全履歴・幾何検査を残し、4別PID128TickとSDK8を再確認した。以下の重複削減・90秒Loadを「次」とする記述は制作接続完了時点の履歴であり、最新の結果・残る数十秒の応答と全履歴コストは追加進捗を参照する。

次は候補複製・保留更新・Saveで重複する現在状態証明の削減と実操作時間の測定を優先する。外部Loadの全履歴検査、公開コピー隔離、失敗時の全保持を維持した上で進める。その後にdynamic押し返しと回転床のController境界を設計し、数値／Sessionから進める。今回はstatic／並進kinematicの専用sceneで、dynamic body／Joint／actor回転の一般Controllerを実装したものではない。長期・大規模性能、ARM64／他Target、全旧回帰／G5／fresh clone／CI／正式保存点、実GPU直接Presentは別工程である。

通常commandで全tapeを再実行しないことは読み取りレビューで確認した。ただしDevelopmentOwnerの候補Fork、Game内部Fork、Session編集／Saveの現在状態clearance・Ground・段差証明は重複して残る。CPU fixtureは2回ずつの128Tick継続と外部Loadのbranch／全tape検査も行う。今回のprivate bytes cache／ObservationでUI性能改善や安定TPSを認証したとは扱わず、通常commandの証明重複削減と実操作性能測定を後続課題へ残す。
