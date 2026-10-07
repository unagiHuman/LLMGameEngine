# 新Controller・安定化モードのGame／Lab／SDK接続

2026-10-07の「制作環境への接続」に対応した。公開契約・C#例・CLIは [v20](../spec/physics-controller-production-v20.md)。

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