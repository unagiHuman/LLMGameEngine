# Controllerのcheckpoint・直近履歴 v21

2026-10-07の「履歴は1秒前からでよい」「ではこれで進めてください」に対応する。新ControllerのGame／Console／ControllerProduction Lab／新規生成SDK9に適用する。[v20制作接続](physics-controller-production-v20.md)の保存・履歴部分を更新し、数値Solver・ControllerのCID、形状・入力・安定化の対応範囲は維持する。実測と確認状況は[専用進捗](../plans/physics-controller-history-progress.md)で分けて記録する。

## 既定の保存範囲

初期状態から全操作を保存する方式を、完全numeric checkpointと、その後のlossless一次入力へ変更する。更新間隔はSimulationのTickで決める。wall clockの1秒ではない。64Hzの既定 `1s` は64Tickごとにcheckpointを作り、直前と最新の2世代を保持する。再生の基点は直前のcheckpointなので、実行開始／Reset直後を除き、直近64〜127Tickを再現できる。

|`--history`|公開enum|checkpoint間隔|保持する再生区間|
|---|---|---:|---|
|`1s`（既定）|`Recent1Second`|64Tick|64〜127Tick|
|`5s`|`Recent5Seconds`|320Tick|320〜639Tick|
|`10s`|`Recent10Seconds`|640Tick|640〜1279Tick|
|`full`|`Full`|定期切替なし|初期Sceneまたは直近Resetから全Game操作。8192command／16MiB以内|

通常SceneのTick0からの例では、Tick127で基点0、Tick128で基点64、Tick129で基点64となる。新しいcheckpointの採用と、不要な古い入力の破棄を同じ独立candidate内で行う。失敗時にcheckpointだけ進めたり、受理済み入力だけ削除したりしない。

保持時間とは別に、全policyで保持command最大8192、Game保存最大16MiBを維持する。同じTickで入力を繰り返し送る場合もcommand予算を消費する。`full` は全記録を無制限に拡張する選択ではない。`--log-level play|test|detailed` は診断の出力量で、再生範囲を変更しない。長いDetailed診断のディスク使用量は別に増え得る。

## 公開C#と診断

```csharp
var game = new PhysicsControllerGame(
    PhysicsControllerProfile.Joint18, stabilized: true,
    history: ControllerReplayHistory.Recent1Second);

// 作者のnumeric ownerを渡す形態でも、末尾のhistoryで選ぶ。
var authoredGame = new PhysicsControllerGame(authoredController,
    history: ControllerReplayHistory.Recent5Seconds);

byte[] saved = game.Save();
var restored = PhysicsControllerGame.FromSave(saved);
bool exact = restored.Replay();
```

`PhysicsControllerHistory.Parse`／`Text` は厳密な `1s|5s|10s|full` を扱い、未知の値を `CONTROLLER_GAME_HISTORY` で拒否する。constructorの省略値は `Recent1Second`。

|公開値|意味|
|---|---|
|`History`|保存・再生policy|
|`ReplayWindowTicks`|設定した最小窓。64／320／640、Fullは0|
|`HistoryStartTick`|再生基点のnumeric Tick|
|`HistoryStartSequence`|基点までに受理した絶対command sequence|
|`RetainedHistoryTicks`|現在Tick−基点Tick|
|`AcceptedCommandSequence`|現在までの絶対command sequence|
|`TapeCount`|現在保持しているcommand数|

`Controller.state` とConsole表示、Lab HUDからpolicyと保持範囲を確認できる。権威あるTickは64bitで、旧Gameの4096Tick制限を外す。上限は `long.MaxValue - 1`、sequence／logic／host revision等の整数overflowは明示失敗する。これを実際にその時間まで走行確認した保証とはしない。描画ABIの32bit Tickは循環する表示counterで、完全Game bytesとhost metadataの絶対Tickを置き換えない。

Resetは作者の初期numericとScore0へ戻り、Gameのcheckpoint／再生区間を区切る。policy・profile・安定化modeは保持し、受理sequenceは継続する。FullでもReset以前のGame tapeは残さない。Fullのhost branch診断は後述のv1方式に従う。

## 保存と信頼境界

`PHYCGM21`／version21は、profile／mode／policy、作者の初期numeric、再生基点と最新checkpointのnumeric・Tick・Score・sequence、現在numeric・Score・sequence、保持したaccepted一次入力、logic before／after、SHA256を保存する。位置・速度だけの簡易checkpointではなく、numeric ownerの完全保存を使い、接触／warm start／Joint／Sleep／pending／Yaw plan等も既存ownerの契約に従って保持する。

外部Loadはhash／上限／policy／canonical numeric、checkpointの構造と時刻・sequence整合を検査する。基点から保持commandを再実行し、途中の最新checkpoint、現在numericとScore、完全保存bytesを照合する。instance `Load` はprofile／CID／TickHz／policyに加え、作者の初期numeric全bytes一致を要求する。外部 `FromSave` は保存されたpolicyを復元する。

rolling保存では、基点checkpointを復元の基準として受け入れる。基点より前の入力を保持していないため、初期Sceneからそこへ到達した全経緯は再演して証明しない。SHA256とcanonical検査は破損・構造不整合の検出であり、第三者が作り直したcheckpointの正当な生成履歴を認証する署名ではない。保持区間内の入力はlosslessで、Telemetryの間引きとは区別する。以前のTickの原因調査や初期Sceneからの全再演が必要なら、開始前に長いpolicyかFullを選ぶ。

新Gameの `PHYCGM20`、新Labの `PHYLAB20` は明示拒否し、自動移行しない。旧numeric形式と、旧MutableController／Lab15以下の経路は変更しない。`PHYLAB21` はPauseと完全PHYCGM21を包み、Load時に保存されたpolicyを復元する。Live Game Load・snapshot起動で別policyへの暗黙交換を行わない。

## 開発hostの履歴cutoff

rolling Gameは公開 `IDevelopmentGameBoundedHistory` を実装し、`UsesBoundedHistory` と `HistoryCheckpointSequence` でhostへ基点の変更を通知する。`DEVHOST1` のbinary outer版は1のまま、`DevelopmentControl.Version` はrolling時2とする。

v2は現在のSource branchを1つだけ保持する。Gameのcutoff変更を受けた操作が成功したら、その現在の完全受理Stateをhost journalの新しい始点とし、そこまでのhost commandを外す。Gameの古いcheckpointへhostを巻き戻さないため、過去のMethod境界を現在Sourceで再演しない。Source変更では同じ現在Stateから新しいactive Source／SimEpochを開始し、旧Source branchを外す。Pause／Play／Revision、保存後Ack、独立candidate、失敗旧State保持とpoison境界は維持する。

Game内の保持入力は別に存在し、外部Game Loadは保存されたlogic before／afterから検査する。hostのExact Load／Replayは現在Sourceの始点とcommandを照合する。現在Sourceだけで基点以前や過去全Sourceの実行を再証明したことにはしない。Fullおよび既存の非rolling GameはControl v1と既存のbranch方式・予算を使用する。host／wireの容量上限を拡張する変更ではない。

## Console・Lab・SDK

```powershell
# 実際の試遊: 直近1秒以上の再生範囲、操作診断は省略
pwsh -File eng/engine.ps1 physics console --profile joint18 --stabilized true --history 1s --log-level play --output artifacts/controller-play-new

# 通常Lab: 5秒以上の再生範囲、短いUI診断
pwsh -File eng/engine.ps1 physics lab --scenario ControllerProduction --controller-profile Dynamic16 --history 5s --log-level test --output artifacts/controller-lab-new

# v21を生成するSDK9
pwsh -File eng/engine.ps1 project create --name MyController --path games/MyController --template PhysicsControllerDevelopment
pwsh -File eng/engine.ps1 project open --path games/MyController --controller-profile dynamic16 --history 10s --log-level detailed
```

Consoleのprofileは小文字 `dynamic16|joint18|yaw17`、Labはenum表記。history値はすべて厳密な小文字。新規起動で省略すると1s。Console Restart／Reloadは起動側の選択を引き継ぐ。snapshot起動でhistoryを省略すると保存policyを採用し、明示値が保存と異なる場合は拒否する。Labの専用CPU resumeは保存policyを採用し、起動側のhistoryを重ねて指定しない。通常LabのLoadはPHYLAB21からprofile／mode／policyを復元する。

新SDK9のserializerは `DEVHOST1/PHYCGM21`、migrationは `version21-strict-no-profile-or-layout-migration`。schemaVersion9とtemplate IDは維持する。既存のPHYCGM20 SDK9は自動書換えせず、そのCLIにhistoryを指定すると拒否する。旧Console profile／旧Lab scenarioへhistoryを渡しても明示拒否する。

Consoleの最新checkpoint、Lab正常終了時の `latest.phylab`、明示 `session.phylab` の扱いは[v20のログ操作](physics-controller-production-v20.md#試遊通常テスト詳細調査のログ)を継承する。異常終了からのLab復旧を新たに保証しない。実装checkoutの確認とログ運用にはrepositoryのエンジンスキルを参照する。

## 確認範囲

Windows x64 CoreCLRの対象Game／host／Labと生成SDK Runner、64秒を越える4097Tick実走、checkpointの切替、失敗旧State保持を確認した。保存からの8Tick再開は別PID CoreCLRとNativeAOTで全bytes一致。具体的な条件・保存量・結果は専用進捗を参照する。実GPU／NativeAOT全制作経路／他Target／長期品質・64Hz性能／旧G5全回帰／CI／正式保存点は認証していない。
