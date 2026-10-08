---
name: llmgameengine-physics-logging
description: "LLMGameEngineの物理Controllerを試遊・通常テスト・詳細調査するとき、Console／Lab／SDK9のログレベルを選び、保存と容量を管理する。ログ量の切替、起動方法、残す記録の相談で使う。一般的なUnityログ操作や物理機能の追加には使わない。"
---

# 物理エンジンのログ運用

## 実行先を確定する

1. ユーザー指定のcheckoutを優先する。指定がなければ現在のcheckoutと既存worktreeを確認し、対応する実装を再利用する。
2. 実行先に `spec/physics-controller-production-v20.md`、`src/Samples.PhysicsController` があり、`eng/physics-console.ps1` と `eng/physics-lab.ps1` に `--log-level` があることを確認する。`plans/README.md` と `plans/physics-controller-production-progress.md`、上記specの「試遊・通常テスト・詳細調査のログ」を読む。新しい履歴保持を使う場合は `spec/physics-controller-history-v21.md` と `plans/physics-controller-history-progress.md`、各入口の `--history` 受理条件も確認する。存在するだけで対応済みと判断せず、現行CLIの受理条件と照合する。
3. 作成時点（2026-10-07）の実装は、プロジェクトrootから `artifacts/physics-next/worktree`、branch `codex/physics-controller-next` にある。これは探索候補であり、固定の実行先ではない。対応していないprimary checkoutで実行したり、別作業中のbranchを切り替えたりしない。
4. 確認したrootを以下の `$engineRoot` とする。説明・スキル更新だけの依頼ではアプリを起動しない。実行を依頼された場合は目的、profile、ログレベル、出力先を短く伝えて実行する。

## 目的からレベルを選ぶ

明示指定を優先し、値は厳密な小文字 `play|test|detailed` を使う。目的が普段のテストなら `test`、実際の試遊なら `play`、不具合の詳細調査なら `detailed`。容量を減らす依頼だけで詳細調査へ切り替えない。

|値|Console／新Sample／SDK9|通常表示のLab|
|---|---|---|
|`play`|各操作のログファイルを保存せず、最新の完全checkpointと短い終了結果を残す|操作履歴を保存せず、短い終了結果と正常終了時の最新保存を残す|
|`test`（新制作経路の既定）|状態bytes・画像・Inspector・Sourceを含まない短いNDJSONを2本で循環保存|短い終了結果と直近256件のUI操作を残す|
|`detailed`|各操作の完全State／画像を含む `.packet` を全件保存|詳細Reportと全UI操作履歴を残す。毎操作のPNG保存は追加しない|

- ConsoleのTestログは `operations/test.ndjson` と `test.previous.ndjson`。採用済み2本は各256KiB以下、合計512KiB以下。準備中の `.pending`、checkpoint、Build／Shader準備などはこの上限に含まれない。全出力の容量上限と説明しない。
- Consoleの `discardedOperations`、Labの `discardedUiEvents` から捨てた件数を確認する。短い末尾ログを完全Replay入力として扱わない。Labの256件は物理Tick数ではなくUI操作数。
- 設定は起動時に選び、ConsoleのRestart／Build Reloadへ引き継ぐ。実行中のレベル変更を対応済みと説明しない。

## Console／Lab／SDKの起動

以下は確認した実装rootを作業ディレクトリにして実行する。`--output` は毎回新規の場所にする。既存出力がある場合は新しい名前を選び、再実行のために既存記録を消さない。準備用 `<output>.prepare` も新規である必要がある。

```powershell
Set-Location -LiteralPath $engineRoot

# 実際の試遊：Console
pwsh -File eng/engine.ps1 physics console --profile joint18 --stabilized true --log-level play --history 1s --output ("artifacts/controller-play-" + [DateTime]::UtcNow.ToString("yyyyMMdd-HHmmssfff"))

# 普段の動作テスト：可視Lab
pwsh -File eng/engine.ps1 physics lab --scenario ControllerProduction --controller-profile Joint18 --stabilized true --log-level test --history 1s --output ("artifacts/controller-test-" + [DateTime]::UtcNow.ToString("yyyyMMdd-HHmmssfff"))

# 不具合調査：既存のSDK9プロジェクト
pwsh -File eng/engine.ps1 project open --path games/MyController --controller-profile dynamic16 --log-level detailed --history 10s
```

必要な例だけを実行する。SDK例のpathは対象の既存プロジェクトへ置き換え、`game-sdk-manifest.json` のschemaVersion 9／templateId `physics-controller-development-v1` を確認する。ログ設定のために新しいSDKプロジェクトを作らない。

対応範囲はConsoleの `dynamic16|joint18|yaw17`、SDK9の `PhysicsControllerDevelopment`、Labの `ControllerProduction`。Labのprofile値は `Dynamic16|Joint18|Yaw17`。`Yaw17` に `--stabilized true` は指定できない。旧profileや別scenarioへの指定は拒否されるため、勝手にprofileを変更して通さない。

公開C#で新しくhostを組む場合は、`DevelopmentRunner` の末尾引数に `logLevel: DevelopmentLogLevel.Test` などを明示する。旧callerの省略値は互換維持のため `Detailed`。新制作CLIの既定Testと区別する。

## 必要な保存を残す

- Consoleの `last-checkpoint.devhost` は実際のRunner出力内にある。Console起動では `runner-NNNN` の下も確認する。
- Labは正常終了時に `latest.phylab` を上書きする。明示Saveの `session.phylab` は別に保持し、通常UIのLoadはこの明示保存を読む。`latest.phylab` の起動時自動復元や異常終了の復旧を保証しない。
- v21ではログレベルと再現履歴を独立して選ぶ。`--history 1s` が既定。64Hzで64Tickごとに完全checkpointを採り、直近64～127Tickの一次入力を保持する。`5s`／`10s` はより長い再現区間、`full` はReset以後の全入力を保持する。詳細ログを選んだだけで全履歴へ変わらない。
- v21の通常保持は4096Tick上限を外し、保存・Load・Replayはcheckpoint＋保持区間の完全入力で現在状態を再構成する。捨てた区間の初期Sceneからの全再演はしない。Gameは8192件の保持入力と16MiBの保存上限を維持し、`full` や同一Tickで入力だけを大量に送る場合はこの上限へ達し得る。Resetで履歴を区切る。
- `PHYCGM21`／`PHYLAB21` は旧v20保存を明示拒否する。既存SDK9がserializer `DEVHOST1/PHYCGM20` の場合は `--history` を渡さず、旧4096Tick契約を使う。既存保存のRestartで `--history` を省略すると保存内の保持方針を維持し、明示した値が不一致なら拒否する。
- 明示CPU／GPU検証の比較Report・保存・画像は通常利用のログレベルとは別に作られる。Play指定で検証成果物も消えるとは説明しない。

## 最小限の確認と後片付け

通常利用は起動時の表示、必要な操作、終了結果と上記の保存を確認する。ログ切替の説明やスキル編集だけでBuild／GPU／NativeAOT／全物理回帰を開始しない。実装修正の検証が必要な場合だけ、変更した主経路の短い確認を選ぶ。

削除依頼がある場合は終了済みの今回のrunを対象にし、短い結果、必要なcheckpoint、未解決不具合の再現入力・失敗証拠を残す。稼働中の出力、Source、Git、共有 `.tools`／NuGet、既存の受入証拠、別作業のcacheは一括削除しない。再帰削除の前に絶対pathと対象範囲を確認する。

完了時は実装root／profile、選んだレベル、実際に確認した結果、残した保存の場所、整理した容量を短く報告する。説明だけの場合は実行済みと表現しない。
