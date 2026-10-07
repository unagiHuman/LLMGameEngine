# 保存・再開できる移動床経路

一般3D回転床・Dynamic支持・複数Controllerは[Coupled26進捗](physics-coupled-controllers-progress.md)で別profileとして追加した。旧25の経路は維持し、26への経路合成は後続。

2026-10-07の「次すすめて」で、試用制作の次工程としてRoute25を追加した。[公開C#・命令契約](../spec/physics-platform-routes-v25.md)。索引と原W43のController／kinematic、W44の完全保存・pending／寿命、W47のLab制作を確認した。日常開発の対象確認で、出荷の正式受入とは分ける。

## 実装

RoutedControllerSessionは唯一のIntegrated24 ownerに、Once／Loop／PingPongの1〜8legを予約する。各点は絶対raw座標、各legはdurationとpure-Y yaw速度を持つ。phaseはSimulation Tickから導き、境界でinner.Stepを一度だけ行い、受理済みの終点から次legを設定する。Loopの終点は始点とexactに一致させ、PingPongは逆順・同duration・逆yawで復路へ移る。

full UUID／index／generation／Collider ID、全定義、現在subplan、input／構造FIFO／RNG／Joint寿命をROUSES25＋INTSES24／PHYCGM25／PHYLAB25へ保存する。late ECSや次leg設定の失敗で全旧bytesを保持する。停止はrouteと現在subplanを解除し、後のTickで再起動させない。未来legも上限・型・Trigger yawを先行検査するが、全周期の将来衝突を設定時に証明する機能ではない。各Stepでは既存CCD／接触／支持の検査を維持する。

Game／Lab／生成SDK9 Consoleへ、現在のfullhandleから往復、XZ正方形Loop、同位置の継続Yawを追加した。全文命令と公開C#から任意の許可された点列を指定できる。Inspect／HUD、Load／Replay／Method Reload／exact Restartへ接続する。profile省略は保存値を継承し、旧SDKの25指定と明示mode不一致を準備前に拒否する。旧21〜24保存・数値CID／codec／solverは変更していない。

## 必要な確認

|対象|結果|
|---|---|
|Session／Game CPU|29項目passed、PID37468。非均等legの往復端点・Loop wrap・Once終了、単一Physics／ECS Tick、実yaw姿勢、停止、不正／stale／競合／削除拒否、late ECS／RNG境界失敗とretry、129Tickで履歴cutoff後のphase／Replay、旧24保存bytes維持|
|別PID再開|2項目passed、PID43760。active route＋inputから8Tick。全保存SHA256 `5d9daaa0d4ef6185b0ac42bd9470499f2117824189633fa217fec56512e3cd8d` exact一致|
|Lab CPU|6項目passed、PID52752。PHYLAB25途中再開／Replay・HUD、16Tick往復境界、Stop不再開、17Tick継続Yaw、rehashed mode不一致保持|
|生成SDK9・実Console GPU|13項目passed／50操作、PID51788。往復／Loop／Yaw、保存／Load／Replay、active LoopのMethod Reloadと新logic実行、別PID exact Restart、failed Load／Methodの旧state／image保持|
|GPU回収|2 Runner、PID29308／30412。Created＝Destroyed合計202／202、live0／allocation0、非poisoned。submitted36＋25＝completed36＋25|
|起動境界|24項目passed。旧24 SDK・不正Scene／stabilized・明示profile不一致の拒否、Sample／生成SDKのprofile省略起動。各別PID再開で62,223bytesの完全DEVHOST一致。3 PowerShellの構文も確認|

Sample／Session／Lab／CLI／Console／生成SDKの対象CoreCLR Buildは警告0・エラー0。Lab GPUは別実行せず、SDK Consoleの一回で制作表示を確認した。旧Integrated smoke全体・全数値matrix・G5・両Runtime反復・長期品質は再実行していない。境界phase、fullhandle、canonical保存、失敗原子性を読み取りレビューし、具体的な未修正不整合は見つからなかった。

再現入口はbuilt Sample `--verify-routes --output <new>`／`--resume-routes <pending.game> --output <new>`、Lab `--production-controller-only --controller-profile Route25`、Console `--verify --profile route25`。Source／templateと必要記録の保持、private生成物の削除量は `artifacts/routes25/summary.json` に記録する。共有tools／NuGet供給と旧記録は保持する。

最終差分では9組のSource／templateと両READMEのbytes一致、git diff --check、Engine.Physics／Simulation／Coreの変更なしを確認した。今回のprivate Build・生成SDK・Shader・作業cache・重複logの129.21MiBを削除し、結果・再現用保存・GPU回収receipt・実画像の13file／192.25KiBと短いsummaryだけ残した。保持先は `artifacts/routes25/evidence`。改行整理と文書更新による動作変更はなく、成功済みの検証は繰り返していない。

## 残る範囲

位置のclosed loopはexactだが、回転は既存normalized Eulerと接触によるdrift分割を使い、周期後のorientation一致は保証しない。床の点列を予約する今回の実装と、Actorの任意折れ線／段差／slide経路合成を区別する。

一般3D回転床、dynamic支持／有限質量Actor、複数Controller同一World、一般品質・性能は後続。kinematic／ActorのJoint endpoint、未証明運動、primitive／Joint row等の既存制限も維持する。新25のNativeAOT全制作、他CPU／Target、長期64Hz、全旧回帰／CI／正式出荷受入は未認証。
