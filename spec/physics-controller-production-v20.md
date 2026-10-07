# 新Controllerの制作接続 v20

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