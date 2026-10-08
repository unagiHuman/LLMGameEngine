# 新Controller・安定化モードのGame／Lab／SDK接続

動的Scene編集の後続は[v22進捗](physics-controller-scene-editing-progress.md)／[公開契約](../spec/physics-controller-scene-editing-v22.md)を参照。fixed21保存と新editable22を区別する。

最新の時間・履歴方針は[checkpointと直近履歴の進捗](physics-controller-history-progress.md)／[v21契約](../spec/physics-controller-history-v21.md)を参照する。以下のPHYCGM20／PHYLAB20・4096Tick・完全tapeの記述と結果は各時点の履歴として残す。

2026-10-07の「制作環境への接続」に対応した。公開契約・C#例・CLIは [v20](../spec/physics-controller-production-v20.md)。

## 2026-10-07: 試遊・通常テストのログ切替

新Sample／SDK9／Consoleと通常表示のControllerProduction Labに `--log-level play|test|detailed` を追加した。既定Test、Console Restart／Reloadは選択を引き継ぐ。Playは操作ログを作らず、TestはConsoleで各256KiBのNDJSONを2本、Labで直近256件のUI操作を保持する。破棄件数を明示し、Detailedは従来の完全診断を残す。Lab通常表示は以前から毎操作のState／PNGを保存しておらず、その方式は追加しない。

Game／DEVHOSTの完全入力tape、wire、Save／Load／Replayは維持する。Consoleの最新checkpoint、Lab正常終了時の `latest.phylab` を残し、Labの明示 `session.phylab` を上書きしない。ログ設定はSimulation保存外に置く。4096Tick上限は維持しており、長い試遊のための時間・履歴方針は次工程。

必要なCPU確認だけを実施した。集約は [acceptance.json](../artifacts/log-levels-summary/acceptance.json)。

- CoreCLR／NativeAOTの公開Runnerで各62確認。3levelの完全wire／checkpoint一致、拒否時の旧owner／画像保持、2回のrotationと累積破棄件数、長いエラー、準備IO失敗の保持・poisonを確認。Fake game/codeのhost確認で、実GPU／IL更新の代用ではない。
- 実Sampleと生成SDK9のCoreCLR Runnerで各80確認。Joint18＋安定化、各level／省略Test、入力・2Step・失敗保持、完全保存一致、別PIDのexact再開。専用入口は `eng/verify-physics-controller-logs.ps1 -ProgramPath <built.dll> -OutputDirectory <new>`。
- Lab専用 `--production-logging-only` の17確認。Play／Test／DetailedのUI履歴、最新保存の完全bytes／上書き、明示Save保持、保存失敗の扱い。物理Step／GPUは実行しない。
- Sample／SDK9／CLI／Console／Labの対象Build、5 PowerShell parse、compiled CLI／Consoleと公開Labの5件の不正・非対応設定拒否を確認。新Sampleのproject open識別で区切りが混在していた箇所も修正した。

検証用RunnerのReload有効化環境変数漏れ、Windows故障注入で返るUnauthorizedAccessExceptionの未捕捉、Console起動前の不正設定の未捕捉を修正した。失敗履歴は小さい集約へ残す。CLIはログ文字列の検査・転送だけを担い、新しいruntime依存・lock変更は追加しない。

GPU描画・物理数学・保存schemaの変更はなく、今回GPU／全旧G5／長期seed／clean clone／CIは追加実行していない。検証製品・生成SDKコピー・dotnet-home・詳細packet／rawログは整理し、短いreportと再開に必要な保存だけを残す。削除量は [cleanup.json](../artifacts/log-levels-summary/cleanup.json) に記録する。

## 実装した範囲

`Samples.PhysicsController` とSDK9の `PhysicsControllerDevelopment` を追加。Dynamic16、Joint18、Yaw17から一つを明示選択し、Dynamic／JointではStabilization19を有効化できる。Yaw＋安定化は明示拒否する。選択は起動時固定で、Reset・保存・Restore・Reloadでも保持する。公開numeric ownerを受け取るconstructorで作者の初期Sceneを保持する。

Gameの `PHYCGM20` は初期／現在numeric、mode、全一次入力／logic tapeを保存し、外部Loadで完全再生と全bytes一致を検査する。旧MUTCGM01／PHYLAB15／SDK8／Session codecは変更しない。実行中のScene identityも固定する。UUIDは表示mirrorで、可変ECSの実寿命を作ったものではない。

Labの `ControllerProduction`／`PHYLAB20`、Consoleのprofile／mode、公開CLI・SDK生成／project openの経路を接続した。移動±／Yaw絶対目標±90°／保留解除、raw状態・Ground／Joint・CID、Save／Load／Replay／Resetを共有する。Yawの時計はGame Tickを使用する。採用前Capture／Load失敗は旧owner・画像を保つ。CoreCLRは実Method変更、NativeAOTは実publishした別Runnerへ復元する。

## 今回の必要な確認

原本は [acceptance.json](../artifacts/cp20-summary/acceptance.json)。12件の主要成功receiptを保持した。

- Game CoreCLR: 有効な5profile／mode、各8Tickの188確認。pending・コピー隔離・全保存／再生・失敗保持・mode混在拒否・Reset・DEVHOST。
- NativeAOT: CoreCLRのDynamic16＋安定化のpending保存を別PIDで8Tick再開、5確認。最終完全Game 2,599bytes一致。
- SDK9: 実project create／生成Build、Joint18＋安定化の38確認。生成SDKの実Console Method／Restartも確認。
- Lab: Joint＋安定化／Yawの各35確認、Jointの別PID16Tick再開17確認。完全PHYLAB20 4,240bytesと16行trace 1,103bytes一致。比較3件合計7,942bytes。
- 実Lab GPU: Joint／Yaw各8Tickの操作、実画面17frameずつ、Save／Load／Replay、正常close各4確認。正常Rendererは105／105と101／101、live0／allocation0。[Joint画面](../artifacts/cp20-run1/lab-gpu-joint/production-controller-window.png)、[Yaw画面](../artifacts/cp20-run1/lab-gpu-yaw/production-controller-window.png)。
- Console: SDK9 CoreCLR Joint＋安定化、Sample CoreCLR Yaw、Sample NativeAOT Dynamic＋安定化で各16確認。保留Save／Load、完全Replay、選択・Game・画像保持、実logic実行、失敗Load／Method保持、exact新PIDRestartとReset。
- 公開 `eng/engine.ps1 physics console` 経由のSDK9 Joint＋安定化も16確認。最終ProjectCli BuildとYaw＋安定化の起動前拒否、4 PowerShell入口のparseを確認。

上記正常GPU ownerは11、Created=Destroyed=1,143、live0／allocation0。7件の直接Console Runnerと2件の公開CLI Runnerを含む。全old G5／長期seed／clean SDK clone／全環境audit／CIは行っていない。旧v15のLab codecは短いCPU確認で維持を確認したが、全旧制作経路を再認証したものではない。

## 準備失敗と整理

Console表示hintのescapeを修正した。最初のConsole smokeはRestartが追加するPause revisionを考慮していなかったため、比較対象を実際のpost-Pause完全candidate保存へ修正した。Game／画像の一致と新PIDは維持する。

再確認helperの引数処理不良による重複CPU／Buildと、空shader pathの `SPIRV_SIZE` 拒否は失敗履歴に残し、成功数へ加算しない。helperをliteralな分岐へ修正後、検査済みGame／SDK／Lab製品を使ってConsoleだけを確認した。物理数学・固定入力・旧oracle・許容値は変更していない。再現入口は `eng/verify-physics-controller-production.ps1`。

確認後、Source copy／生成SDK／Build／製品／詳細log・packet／dotnet-homeを5,236file／1,163,556,565bytes削除した。必要なreport・pending／resume親・終端・Lab画像を45file／273,796bytes保持し、別に小さい集約・削除receiptを残した。[整理記録](../artifacts/cp20-summary/cleanup.json)。削除済み失敗rawは現在再照合できるものと扱わない。共有SDK／NuGet、Source／Gitと以前の正式受入親は保持した。

## 残る作業

live可変ECSのv19 Session統合とBody／Joint／地形CRUD、新Controllerの同時Yaw／walk、一般Controller品質・64Hz性能、他CPU／Target、SDK9 NativeAOTの独立受入、direct GPU Present、全Physics Alphaの認証は後続。今回の完了はWindowsの制作接続の主要経路であり、限定G5の旧受入へ確認数を加算せず、性能改善や全ロードマップ完走とも扱わない。
