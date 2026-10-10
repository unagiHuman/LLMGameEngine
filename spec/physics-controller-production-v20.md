# 新Controllerの制作接続 v20

2026-10-07の長時間化で、保存・履歴・hostとCLIの最新契約を[checkpointと直近履歴 v21](physics-controller-history-v21.md)へ更新した。以下のv20保存・4096Tick・全tapeの記述は当時の契約であり、v21の説明には使用しない。数値Controllerの対応範囲・既存制作接続の履歴として保持する。

D16のDynamic Capsule、J18のJoint付きCapsule、Yaw17の回転床carryを、公開C#のGame・可視Lab・SDK9／Consoleへ接続する。Windows x64の初回範囲。数値ownerと既存の保存形式・CID・許容値・固定検証器は変更しない。

## 公開Gameと作者Scene

`Samples.PhysicsController.PhysicsControllerGame` は `IDevelopmentGameFork` を実装する。SDK生成後のnamespaceは `Generated.<GameName>`。

```csharp
var game = new PhysicsControllerGame(
    PhysicsControllerProfile.Joint18, stabilized: true);

// 作者が公開数値APIで作ったSceneも独立Forkして所有する。
var ownedGame = new PhysicsControllerGame(authoredJointController);
var frameState = ownedGame.Observe(); // 読み取り用の独立コピー
```

enumは `Dynamic16`／`Joint18`／`Yaw17`。既定はDynamic16、安定化false。D16／J18のtrueは公開 `CreateStabilized` に接続する。Yaw17＋trueは `CONTROLLER_GAME_YAW_STABILIZATION_UNSUPPORTED` で拒否する。起動時のprofile／modeは固定し、live Restoreでの暗黙移行は行わない。Resetは作者の初期numericへ戻す。

Gameは一つのnumeric ownerを直接所有し、TickごとにそのStepを一度だけ呼ぶ。Yawは自身の絶対Tickを使用し、独立したquery WorldのTick0をゲーム時計にしない。D16／J18の可変ECS Sessionへv19を導入した契約ではない。固定UUIDとindex／generationは表示mirrorで、可変ECSの実寿命を表すものではない。

## 操作・診断

- D16／J18: `right`／`left`／`forward`／`back`／`stop`、4引数の `input` (raw x,y,z,jump)、`clear-input`。Jumpは現在のnumeric契約で拒否し、Consoleでは無効。
- Yaw17: `yaw-right`／`yaw-left` はそれぞれ絶対＋90°／−90°へ64Tickで移動。`yaw-target` はraw quaternionとdurationTicks。`clear-target` は保留targetを解除し、進行中のplanは継続。
- 共通: Step、Pause／Play、Save／Load、Replay、Reset、Console Restart、CoreCLR Method、Build／Reload。

略記の移動・Yaw操作は展開した一次入力として記録する。入力型がprofileと合わない場合は明示拒否する。数値入力の範囲・回転・CCD拒否は既存ownerが検査する。

`Controller.state` は選択profile、stabilized、active controller／execution CID、Game Tick、Actor／Ground、raw displacement／carry／normal、pending入力／target、Yaw plan、Joint誤差、logic Scoreを返す。`Controller.pose` は各Bodyのraw位置・姿勢・速度・角運動量。すべて読み取り専用。物理値をInspectorの汎用setで書き換えない。描画のfloat変換をSimulationへ戻さない。

## 保存・失敗保持

`PHYCGM20` はversion20、profile／mode、作者の初期numeric、現在numeric、全accepted一次入力tape、logic before／after、ScoreとSHA256を保存する。外部Loadはnumericのcanonical保存、全tape再生、現在値と完全保存の一致を検査する。instance Loadは同profile／CID／TickHzに加えて初期numericの全bytes一致を要求する。4096Tick／8192command／16MiB以内。

Executeは独立Fork→適用→完全保存→交換。失敗時は旧ownerと保留入力を保持する。返却配列や読み取り用Worldからaccepted ownerを変更できない。

`DEVHOST1/PHYCGM20` は既存hostのPause、Source、branch、SimEpochを含む。snapshot起動は検査済みDEVHOSTからGameを復元し、指定profile／modeを照合する。作者Sceneの初期identityを保ったままCoreCLR MethodとNativeAOTの実publish／別PID交換へ接続する。Restartは明示Pauseのrevisionを記録した後の完全host状態を復元する。

`PHYLAB20` はPause＋完全Game保存の専用outer。旧PHYLAB15／MUTCGM01／SDK8を自動変換しない。Lab／Runnerは独立した表示候補を準備し、Capture成功後にCommit／Adoptする。採用前のLoad／Capture失敗は旧状態・画像を保持する。採用後の不確実な失敗は既存poison境界に従う。

## CLI

```powershell
pwsh -File eng/engine.ps1 physics console --profile joint18 --stabilized true --output artifacts/controller-joint
pwsh -File eng/engine.ps1 physics lab --scenario ControllerProduction --controller-profile Yaw17 --stabilized false --output artifacts/controller-yaw-lab

pwsh -File eng/engine.ps1 project create --name MyController --path games/MyController --template PhysicsControllerDevelopment
pwsh -File eng/engine.ps1 project open --path games/MyController --controller-profile dynamic16 --stabilized true
```

Console profileは小文字 `dynamic16|joint18|yaw17`、Labはenum表記 `Dynamic16|Joint18|Yaw17`。booleanは `true|false`。SDK9のdescriptor IDは `physics-controller-development-v1`、factoryは `PhysicsControllerGame`、serializerは `DEVHOST1/PHYCGM20`。Logicは `PhysicsControllerLogic.cs`。SDK9／新Sampleをprofile省略で開く場合はDynamic16／false。

`--runtime NativeAOT`、Consoleの `--save <DEVHOST1>` は既存経路を使用する。snapshotに合わせたprofile／modeを明示する。実際のCoreCLR Methodは同PID、NativeAOT Build／Reloadは新PIDで、ゲーム状態・画像・選択を保持する。

## 必要な確認と残る範囲

再現入口は `eng/verify-physics-controller-production.ps1 -OutputDirectory artifacts/<new>`。短い5profile／mode確認、Native8Tick再開、SDK9、Lab2形態／16Tick再開、Lab短い実GPU操作、Console3経路だけを行う。復旧用 `-PreparedDirectory <checked-run>` はそのrunの検査済みCPU／SDK／Lab製品を再利用してConsoleだけ確認する。Sourceを変更した場合は通常入口から対象のBuildを行う。

live Body／Joint／地形のCRUDとv19可変Session統合、混合Yaw／walk、旧保存の移行、一般品質・64Hz性能、全旧G5回帰、他CPU／Target、SDK9 NativeAOT独立受入、direct GPU Present、CIは後続。現在の表示はVulkan Color readbackとWin32/GDIの制作プレビュー。今回の主経路確認を物理Alpha全体の完成・長期性能認証と扱わない。

## 試遊・通常テスト・詳細調査のログ

新ControllerのSample／SDK9／Consoleと、通常表示のLab `ControllerProduction` は、起動時に `--log-level play|test|detailed` を選ぶ。既定は `test`。ConsoleのRestart／Build Reloadでは選択を引き継ぐ。保存内のSimulation設定ではなく、起動側の診断設定である。

|値|Console／Sample／SDK9|通常表示のLab|
|---|---|---|
|`play`|操作ファイルを保存せず、最新の完全checkpointと短い終了結果を残す|操作履歴を保存せず、短い終了結果と正常終了時の最新保存を残す|
|`test`（既定）|状態bytes・画像・Inspector・Sourceを含まない短いNDJSON。各256KiB以下の2本を入れ替える|短い終了結果と直近256件のUI操作を残す|
|`detailed`|従来の各操作の完全State／画像を含む `.packet` を全件保存|従来の詳細Reportと全UI操作履歴を残す。毎操作のPNG保存は追加しない|

TestのConsoleログは `operations/test.ndjson` と `test.previous.ndjson`。正常採用後の合計上限は512KiBで、準備中の `.pending` は別に存在する。操作番号・Action・結果・Tick・エラー・State／画像hashと累積 `discardedOperations` を記録する。長いAction／エラーは切詰めを明示する。Labの `run-summary.json` は `discardedUiEvents` を記録する。これらは診断用の末尾であり、完全Replayの入力記録として扱わない。

Consoleの `last-checkpoint.devhost`、Game内のlossless一次入力tape、通信返信、Save／Load／Replayの検査は全levelで維持する。Labの正常終了時 `latest.phylab` は現在の完全Lab保存を上書きし、ユーザーが明示Saveした `session.phylab` は保持する。異常終了からのLab復旧を保証するものではない。途中でScenarioを変更した場合は、現在のScenarioの保存と診断を残す。

```powershell
# 実際の試遊
pwsh -File eng/engine.ps1 physics console --profile joint18 --stabilized true --log-level play --output artifacts/controller-play
# 普段の動作テスト
pwsh -File eng/engine.ps1 physics lab --scenario ControllerProduction --controller-profile Joint18 --stabilized true --log-level test --output artifacts/controller-test
# SDK9の不具合調査
pwsh -File eng/engine.ps1 project open --path games/MyController --controller-profile dynamic16 --log-level detailed
```

公開C#の `DevelopmentRunner` は末尾引数 `logLevel: DevelopmentLogLevel.Play` などで指定できる。旧callerの省略値は互換維持のためDetailed。新制作経路が明示Testを選ぶ。旧制作profileへのCLI指定や未知の値は拒否する。明示的なCPU／GPU検証のReport・比較用保存・画像はログlevelとは別の検証成果物として維持する。

この設定はGameの4096Tick／8192command／16MiB上限を変更しない。必要な次工程は試遊時間の上限と履歴の保存方針の見直しである。
