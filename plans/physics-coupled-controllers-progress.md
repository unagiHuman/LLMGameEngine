# 3D回転床・Dynamic支持・複数Controller

2026-10-07の依頼でCoupled26を実装した。[公開C#・命令](../spec/physics-coupled-controllers-v26.md)を入口にする。原W43のkinematic／Controller、W44の完全保存／寿命、W47の制作Labに関係する統合で、テスト制作段階の主要経路確認。Physics Alpha全体・出荷完成とは扱わない。

## 実装

CoupledControllerSessionは任意World・全bindingと固定Actor rosterを受け、一つのRIGSES22を所有する。全Actorの入力・carry・歩行／Jump／段差計画を同じ開始Worldから求め、全Actor targetと床targetをまとめて唯一のRigid Tickへ渡す。全poseのECS転記後にECSを一回だけStepする。Actorは直立identity kinCapsuleの無限応答質量を維持する。

kinBox床は任意初期姿勢と世界角速度XYZ（norm4rad/s）を受ける。実drift／Sweep／接触点速度が同じ角速度を使い、Box支持faceの予測投影と全TickのBernstein plane証明を通す。未知のCCD分割は最大36driftのL2丸め誤差とEuler分割角差を包含し、実終端で支持normalとwalkable閾値を再probeする。Dynamic支持は実速度・角速度・有限質量を維持し、外力／角Impulse／接触／Jointは同じsolverで解く。開始速度によるcarryと実終端支持を区別する。

Entity順roster／全fullhandle／settings／state／input、XYZ床plan、manual target、所有ImpulseをCPLSES26へ保存する。全Actor＋床targetの合計64、Body64／Joint32row／構造FIFO64を維持する。Scene FIFO変更後は全Actorを再probeし、同Collider ID再生成でも旧StepProgressを破棄する。数値・late ECS／RNG・保存候補失敗は全入力・queue・旧Worldを保持する。

Game PHYCGM26、Lab PHYLAB26、26対応SDK9とConsoleへ接続。Consoleは選択Actorの入力、選択kinBoxのPitch／Roll／XYZ、Dynamic Impulseを操作する。LabはActor NextとPitch／Roll／Yaw／Dynamic Kick、選択ActorをLab保存へ含める。Inspectorは全Actorの支持・carry・pendingと全XYZ角速度planを公開する。全Actorを編集pinとして保護する。旧24／25の数値・codec・SDK pairは維持する。

## 今回の必要な確認

|対象|結果|
|---|---|
|Session／Game CPU|26項目passed、PID3244。任意Actor17／18／19、同時input・Rigid／ECS各1Tick、XYZ実姿勢・2人の回転支持、Dynamic支持・所有Impulse、外部角Impulse、Joint固定支持、傾いた初期Box／walkable閾値越えのair、Actor接近停止、fullhandle／pin／plan競合／削除／late ECS・RNG原子保持、世代再生成／Replay／旧25保存bytes維持|
|別PID再開|2項目passed、PID26448。全3input＋XYZ plan＋Dynamic Impulseから8Tick。完全Game SHA256 `036e45f8a6745da32ecc6c95799201e592e033f08fb48053740438901093bddb` exact一致|
|Lab CPU|6項目passed、PID66012。選択Actor／全pending保存、single Tick、Pitch／Roll／選択Jump、midplan Load／Replay、Dynamic Kick、strict封筒／選択index／candidate Capture失敗保持|
|生成SDK9・実Console GPU|21項目passed／27 controls、PID60888。3Actor個別操作・batch1Tick、Pitch／Roll／XYZ・副Actor carry、Dynamic応答と支持、全pending保存／Load／Replay、Method Reload、新logic、failed Load／Method旧state／image保持、別PID exact Restart|
|GPU回収|2 Runner PID60648／47976、Created＝Destroyed202／202、live0／allocation0、非poisoned、submitted34＋7＝completed34＋7|
|起動境界|29項目passed。3 PowerShell parse、Sample／SDK／CLIのScene false・stabilized true準備前拒否、旧25 SDKと不正26 pair拒否、明示profile不一致、省略snapshot継承・Game 31,684bytes完全一致。新focused helperのparseも別1項目確認|

Sample／Session／CLI／Lab／Console／生成SDKのtargeted CoreCLR Buildは警告0・エラー0。Lab GPUは追加せず、Console一回で共通制作表示を確認した。全旧数値matrix／G5全suite・両Runtime全面repeatは行っていない。

最初のSession Buildでは別assemblyからinternal collision filter helperへ参照していた2箇所を公開Filtersへ修正した。独立数値レビューで全Tick誤差累積の座標maxとL2の違いを指摘し、36×128→36×256へ安全側に修正した。誤差を広げることで未証明を受理しやすくせず、旧CCD band／guard／反復上限は維持する。修正後の最終26項目と別PID結果は上表。Source改行だけの整理後は数値・GPUを反復しない。

起動fixtureの失敗と修正は実Runner metadataをPowerShellで再直列化したprivate fixtureの非canonical JSON拒否と、helperのbyte[] castの2件。metadata文字列を維持し、通過済み17項目は繰り返さず残りの確認で修正。Source不具合ではない。private試行logは短い要約を残す。

Sessionのroster対応／pin／common budget／fullhandle／canonical／原子性と、回転face証明／実drift対応を独立読み取りレビューした。上記L2修正後の追加の危険な経路省略は見つからなかった。

今回のprivate Build・生成SDK・Shader・cache・重複log約129.68MiBを削除し、短いreport・CPU pending・Lab midplan・Console最新保存・画像・2 GPU回収receipt・要約の12 evidence file／161.02KiBとsummaryだけ残した。共有tools／NuGet package供給と旧記録は保持。詳細は `artifacts/coupled26/summary.json`。13組のSource／templateと両READMEの完全一致、HEADの同値行の元改行と新規Source LF、git diff --checkを確認した。

## 後続

Controller本体の有限応答質量、実行中roster登録・解除、26でのLoop／PingPong合成は未実装。一般の段差／slide経路合成、大人数性能、任意のedge／corner支持も別工程。静止支持上の単純なActor接近は停止できるが、動く支持や段差開始との重なりで証明できない場合はTick全体を拒否する。Box支持projectionのnormal Y<1/4も具体拒否し、無制限の回転経路を受理したとは扱わない。

NativeAOT全26制作、他CPU／Target、長期試遊64Hz、全旧回帰／CI／正式受入は未認証。通常の確認は `eng/verify-physics-coupled-controllers.ps1 -Program <built Samples.PhysicsController.dll> -OutputDirectory <new>`。UIはLab `--production-controller-only --controller-profile Coupled26`、必要時Console `--verify --profile coupled26`。既定1秒の完全checkpoint＋入力suffixとログlevel独立を維持する。
