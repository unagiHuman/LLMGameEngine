# Dynamic／Joint応答と回転床の統合

一般3D回転床・Dynamic支持・複数Controllerは[Coupled26進捗](physics-coupled-controllers-progress.md)へ進んだ。旧24／25の契約と以下の時点の記録は維持する。

現在の移動床経路制作は[Route25進捗](physics-platform-routes-progress.md)へ進んだ。Once／Loop／PingPongと継続YawのGame／Lab／SDK Console操作を追加し、ここで示すv24数値solver・保存契約は維持する。以下はv24受入時点の記録。

2026-10-07の依頼で実装。入口は[v24公開C#・制作契約](../spec/physics-integrated-controller-v24.md)。原W43のController／kinematic、W44の完全保存・pending／寿命、W47のLab制作に関係する限定統合。テスト制作段階として、Physics Alphaや出荷の完成とは扱わない。

## 実装

新Integrated24は任意World・全binding・Actor UUID・Capsule settingsを受けるIntegratedControllerSessionを持つ。唯一の永続Physics／ECS権威はRIGSES22。v9の歩行／Jump／段差計画から実Actorの直線経路を再検査し、Joint18のDynamic／角Impulse／摩擦／warm／CCD閉包を一つのRigid Tickへ接続する。Dynamicを静止障害物へ置き換えず、折れ線だけが通れる配置は具体拒否する。

pure-Y yaw Box床は保存planの実角速度をCCD／接触点速度／solverへ供給し、実Rigid driftとSweepが同じnormalized Eulerを使う。並進は絶対Tickの整数補間で終点exact、carryはsurface tangent積分。Actor経路のtop-plane／全orbit cylinder証明と実終端支持を検査する。側面Sphere接触後の非単調な離反は元の全時間区間で丸め誤差込みpositive gapをBernstein証明し、旧64 advance／band4096／guard1024／bisect32を維持する。

INTSES24／PHYCGM24／PHYLAB24／SDK9へinput・fullhandle plan・manual target・構造FIFO・完全Joint寿命を保存する。床削除・寿命変更、late ECS／RNG、CCD／crush等では旧input／queue／plan／全bytesを保持する。candidate-only yaw rateは保存前に消し、次Tickは外側planから再供給する。旧21／22／23、数値CID／codec／回転しない演算経路を維持する。

Game／Lab／SDK ConsoleへJump・床並進・停止・Yaw ±・Dynamic Body／Joint編集を同じmodeで接続。Inspectは実pose／UUID／fullhandle・ground／air・capability・platformYawRates／実回転lawを公開する。profile省略snapshot起動は保存modeを継承し、明示不一致と旧SDKの24非対応を具体拒否する。

## 必要な確認

|対象|結果|
|---|---|
|Session／Game CPU|28項目passed。単一Physics／ECS Tick、Ball／Hinge chainへの押し出し、実yaw姿勢とsupport、任意Actor17／床220のtangent carry、Jump、側面normal Impulse＋摩擦角Impulse、全保存／Replay、stale・rate・競合・削除拒否、late ECS／RNGとretry、初期nested target拒否、旧23／編集22 roundtrip|
|別PID再開|2項目passed。producer46664／consumer63456、active yaw plan＋inputから8Tick。全保存SHA256 `1d7bf7b49acbd12db2aeb0a19fc1cd8af82397e1ee5d2555a4d012cbc3b97aaa` exact一致|
|Lab CPU|10項目passed、PID44052。並進／yaw plan・carry、midplan PHYLAB24復元、Replay、Jump／air HUD、Dynamic／Joint応答、共通Body／Ball操作、mode拒否|
|生成SDK9・実Console GPU|25項目passed／24 controls、PID58376。Dynamic／Joint応答、fullhandle yaw・live床q、Jump、plan保存／Load／Replay、進行中の正／負yawをMethod Reload・新logic・別PID exact Restartへ保持、failed Load／Methodの旧state／image保持|
|GPU回収|2 Runner／Renderer、PID58512／70452。Created＝Destroyed 202／202、live0／allocation0、非poisoned。submitted34＋6＝completed34＋6|
|起動境界／scripts|9拒否境界＋3 PowerShell parse＋profile省略のCPU起動1、計13項目passed。旧23SDK拒否、Scene false／stabilized true拒否、保存profile継承／明示不一致を準備前に検査。省略Runner起動のGame全bytes一致|

Sample／Session／Lab／CLI／Console／生成SDKのtargeted CoreCLR Buildは警告0・エラー0。Lab GPUは別実行せず、SDK Consoleの一回で共有制作表示を確認した。旧全数値matrix・両Runtime repeat・G5全suiteを反復していない。新24のNativeAOT全制作、他CPU／Target、一般品質・長期64Hzは未確認。

初回Sample Buildの異なるowner型のnull-coalesceとテストJSON reflectionのAOT診断を修正した。任意Actorの二Tick目では回転後の実support normalを保存し、支持ID・skin・clearanceの検査を維持した。側面摩擦後にNONCLOSING_ROTATION_PROXIMITY／ADVANCE_LIMITを観測し、実closing manifoldを持つ証明済みprefixと元の全区間の厳密positive-separationを追加した。単独2項目で修正確認後、全統合28項目を一回確認した。閾値・反復上限・oracleは緩めていない。最終の診断cleanupは正常pathの試行用文字列／余分なdepth観測と誤コメントだけで数値predicate／CIDは変更していない。

profile継承の最初の手動起動はCoreCLRのreload環境がなくMETHOD_UPDATE_DISABLEDで失敗した。通常launcherと同じDOTNET_MODIFIABLE_ASSEMBLIES=debugで再実行し成功した。CLIの不要な--output、旧SDK拒否が先行するfixtureは呼出し条件を修正し、対象診断を個別確認した。重複logは残さず短い失敗要約を保存する。

Session／Gameの原子採用、fullhandle／Joint寿命、Tick統一と保存codecを読み取りレビューし、positive-gap証明も独立読み取りで確認した。重大な漏れは見つからなかった。

SourceはHEADの主な改行方式を維持し、新規SourceはLFへ整理した。9組のSource／templateと両READMEの完全一致、git diff --checkを確認済み。数値動作の変更はない。今回のprivate Build・生成SDK・Shader・重複log・試行cacheの129.03MiBを削除し、短いreport・pending Game／Lab・最新Console保存・2 GPU回収receipt・実画像・失敗要約・summaryの17file／144.42KiBだけ残した。保持fileと削除量は `artifacts/integrated24/summary.json` を参照。共有tools／NuGet package供給・旧受入記録は保持した。

## 次に残る範囲

一般3D回転床、dynamic支持／有限質量Actor、複数Controller同一World、任意の段差／slide配置を実Rigid経路へ合成する一般化、任意経路／loop UI、一般品質・性能は別工程。kinematic／ActorをJoint endpointにする契約はなく、Body primitive限定・全dynamic CCD・Joint row32と旧未証明運動の拒否を維持する。

NativeAOT新24全制作、他CPU／Target、長期試遊・64Hz、全旧回帰／CI／正式出荷受入は未認証。通常の再現はbuilt Sample `--verify-integrated --output <new>`／`--resume-integrated <pending.game> --output <new>`、Lab `--production-controller-only --controller-profile Integrated24`、必要時のConsole `--verify --profile integrated24`。側面の局所修正は `--verify-integrated-side` を使える。
