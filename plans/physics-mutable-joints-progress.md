# 可変Jointと制作接続

2026-10-05、ユーザーの「順番に進めていってください」に対応する第一工程。[限定契約](../spec/physics-mutable-joints-v13.md)、[前工程](physics-mutable-development-progress.md)、長期計画§8〜11/15、原104週W40〜48を参照する。

現在: Joint編集とSession／Lab／SDK／Consoleの限定受入は完了。最終Session matrix v4は両Runtime／repeat各2,473検査、fresh統合v4は30 report計3,764検査、公開CLIのfresh再確認は92検査passed。初期SAT closing点と固定support軸の全経路rest証明で、静止後Joint削除時の接触境界も確認した。全旧suite／他Target／長期性能・G5の認証とは分ける。後続の地形・Body編集は[数値／Session基盤の受入](physics-mutable-authoring-progress.md)まで進み、Game／Lab／SDK制作接続が次の作業。

## 制作接続の最終受入

原本は `artifacts/physics-joints/integration-v4/report.json`。Sample／SDK6／旧SDK5のCoreCLR・NativeAOT、新codeでの旧Game1読込、LabとConsoleの計30 report／3,764検査がpassed。80全byte比較324,648,305bytesで全State・raw event・完全Save・画像が一致した。通常Game6、新codeで旧v1再開4、Lab Body2／Joint2の計14件を別PIDから128Tick再開し、main／resume PIDが異なることを確認した。

新Console4ケースは各49検査／64操作、旧SDK5の2ケースは各32検査／38操作。Core3ケースは実Method本体を更新し同PID／MVID、Native3ケースは実publish後の新PID／BuildHashを確認した。新4ケースでは現在codeを持つ有効な旧ProfileのLoadを `DEVELOPMENT_RESTORE_PROFILE` で拒否し、直前owner全bytes・RGBA・frameCanonical・PIDを保持した。正常RunnerはCore9／Native12の計21、各Renderer101／101、live／allocation0、Core ALC9／9 unloadと登録／保持owner空を観測した。Labは各339 CPU＋4 GPU検査、各Renderer233／233・live／allocation0。実行中の関連227＋共有167入力、各Consoleの394入力窓、private572製品は変更0。これはその実行scopeの記録で、後続編集後のSource一致やrepository全体のfreezeではない。

公開CLIは `artifacts/physics-joints/public-cli-lifecycle-v1/acceptance-v4-retry1/report.json`、92検査passed。SDK6両RuntimeとSDK5 CoreCLRの実 `project open`、同PID／既知Console classの可視HWND、実status Tick、Joint寿命／両endpointの一覧、完全保留状態・warm Hinge、実GPU RGBAを確認した。PIDを照合して生存中に保持したOS process handleからWM_CLOSE後のConsole／Runner各exit0を取得し、各Renderer101／101・live／allocation0、Core2 ALC unloadを確認した。SDK6の最終保存36,550bytesとRGBA262,144bytesはRuntime間全bytes一致。統合scope394入力とprivate CLI／SDK／shader／製品・入力保存は実行中変更0。

公開CLI初回 `acceptance-v4/report.json` はfailedのまま保持する。`MainWindowHandle`で拾った同PIDのtop-level Windowからchild controlsを取得できず、Ready status検査に失敗した。helper原本を `run-before-ready-repair.ps1` に保持し、同PID＋`Engine.PhysicsDevelopment.Console` classのWindowを探索し、実statusを最大15秒待つ検査へ修正した。failed runには通常回収の成功を追加せず、完全fresh retryの結果だけを上記受入へ数える。engine実装変更ではなく検査helperの修正である。

初回helperの終了時に残ったConsole／Runnerは、元起動receiptのPID・開始時刻・実行pathと既知Window classを照合し、実ConsoleへWM_CLOSEを送って回収した。独立原本 `public-cli-lifecycle-v1/failed-launch-cleanup-v1/report.json` は両OS process exit0、正常Renderer101／101・live／allocation0を確認する。この後処理は初回failed helperの受入結果を書き換えるものではない。

## 実装

`RigidDynamicsWorld.WithJointChanges` とopt-in `MutableRigidSession` v13に、BallSocket／Hingeの生成・削除を接続した。Body raw、既存Joint warm、無関係contact cacheとkinematic targetを保持し、新規Jointはcold、直接接続pairのcontact cacheを除去、全dynamic島をwakeする。既存Joint解法・limit／motor・Joint付きCCDの数値ガードと整数投影を使う。新profileのみBox面CCDの独立normal basisを解決し、旧profileの解法を保持する。

Joint IDとは別にSessionが単調ulong寿命を所有する。同ID再作成でも旧handleの削除を拒否し、両endpointのUUID／ECS完全handleをqueue／FIFO適用の双方で検査する。Joint削除→Body削除の順を許可し、接続Jointが残るBody削除は拒否する。RIGSES13は寿命表・次番号と完全pendingを保存する。v12既定／旧codec・拒否は保持する。

制作層はMUTGAME2／PHYLAB13／SDK6。完全32引数 `joint-spawn`、寿命付き `joint-destroy`、現姿勢からの `joint-preset`、read-only整数JSON、実削除履歴由来のUI token、Joint線・anchor・Hinge軸と両endpointの出所へ接続した。旧MUTGAME1／PHYLAB12／SDK5は元profileでLoad／Save／Replay／Resetし、Joint編集を明示拒否する。外部Game Loadは初期Stateから全tapeを再実行し、Joint寿命表も含むcurrent bytesを照合する。

## Sessionの原本

最終数値原本 `artifacts/physics-joints/session-acceptance-v4/report.json` はpassed。新suiteは両Runtime／repeat各2,473検査、1,315行／SHA `df5b0b1402c3f0011313433d9efc2ebe7e6c7edf733dcd3f76ab81918bf7c08d` 一致。下記8落下条件に加え、指定raw V／omega・256rawの初期gapのBox床／Planeについて、公開慣性から作ったL、独立4支持点速度、初期poseでのfraction0応答、全normal残差、同Saveからの全bytes／event再開を検査した。3073raw深さの両Worldは `SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY` で拒否・全保存保持を確認した。これは前段discreteも含むpublic Stepの結果で、private初期depth gate単体の観測とは扱わない。

各新Session別PID128Tickは257検査、旧Body v12各1,155／固定SHAと旧ECS各341／固定SHA・別PID再開を維持した。26全byte比較21,635,133bytes、関連114入力・private59製品・既存4lockの実行中変更0。独立追加fixture `artifacts/physics-joints/legacy-position-guard-v2/run/report.json` は16検査passed。Geometry=nullの未CCD Sphereの浅い初期Plane侵入について、旧profileの実位置補正は成功、新profileでは既存position pathを超える候補を拒否し、Sleepなし／Quiet8の両方で完全SaveとLoad後の拒否を保持した。fixtureは最終matrixのimmutable DLLを参照し、engineを再Buildしていない。

数値更新前の原本 `artifacts/physics-joints/session-acceptance-v3/report.json` はpassed。新suiteは両Runtime／各repeatとも2,441検査、1,309行／payload SHA `7f04dd1da0a6b67b0d2f6f5ff4820d396fc3970a546df319f98e903ab222fd9c` 一致。0.5m／2m×Box床／Plane×Joint0／別BodyのBallという8条件を128Tick進め、公開rawから独立構築した4支持点のgap／法線速度、初回COM速度、全期間omega≤1/65536rad/s、同保存からの全Save／raw events一致を検査した。wrapperの旧inner bytes、候補変更時のflag、再SHA二重wrapper拒否、Restoreのmode違い保持も含む。

新Session各別PID128Tickは257検査、旧Body v12は各1,155検査・固定SHA維持、旧ECS各341検査・固定SHAと別PID128Tickを維持。26全byte比較21,605,184bytes、実行中の関連113入力／private製品は変更0。Lab／SDK／Console／GPUはこの数値原本のscopeに含まない。

`artifacts/physics-joints/session-acceptance-v1/report.json` はpassed。

- 新Joint suiteはCoreCLR／NativeAOT／各repeatとも561検査、271行／1,697,143bytes一致。
- 新Session各別PID128Tickは257検査、全State／手書きraw event／最終Save一致。旧固定ECS各別PID128Tickも一致。
- 旧v12 Bodyは各1,155検査、182行と固定SHA `d43ae2ef4a7d50c2201077adce978cc6eabba805ea6dae9bcad563f41151c27c` 維持。旧固定ECSは各341検査／固定SHA維持。
- 26全byte比較、12,134,690bytes。実行中の関連111入力／private製品59は変更0。

このCPU scopeはRendering／Lab／SDK／Consoleを含まない。後のv2作者Box CCDの説明追加は文書変更で、このSession実行中のSource変更ではない。既存全suite／G5／CI／他Targetの認証とは区別する。確認入口は `eng/verify-physics-mutable.ps1 -Joints -OutputDirectory <new>`。

## 事前検証で見つけた境界

初回Sessionビルドのdummy EcsCommand null／Probe using不足を修正後、新suite561検査が通った。Game CoreCLRの事前製品は250検査passedで、後のregistry再SHA改変・Box CCD追加検査を含む最終受入ではない。

Lab事前CPU原本 `artifacts/physics-joints/lab-preflight-v1/run-v1/report.json` はfailedのまま保持する。Box3がCCD未指定のまま落下し、commit済みTick27→候補28で `JOINT_CCD_POSITION_PATH`（28,415,737raw／上限1,048,576raw）を返した。Joint1のBallSocketが別Bodyに残るため、未接続Boxも全dynamic位置補正予算に入る。数値ガードを変更せず、新v2では3primitive全てを作者生成時に明示CCDへ接続し、旧v1 Boxのdiscrete指定を保持した。統合検証はこの修正後のfresh製品を使う。

Lab事前Buildは、並行変更中の共有Vulkan `ColorHistory.cs` にあるloop内stackallocのCA2014でも停止した。Rootは16bytesのscratchをloop直前へ移す2行の修正だけを行い、次Buildの警告／エラー0を確認した。新compact History処理自体の機能受入や描画側工程の完成はこの物理検証で認証しない。

## 次の依存順

統合三回目 `artifacts/physics-joints/integration-v3/report.json` は、new Game／SDK6／旧SDK5のCPUと14別PID128Tick再開、両Runtime Lab各339 CPU／各4 GPU、Console Sample両Runtime各49検査を通過した。Lab各Renderer233／233・live／allocation0、Sample Nativeの4 Runner各101／101・live／allocation0を観測した。ただしNative Console操作窓中に別作業が共有入口 `eng/engine.ps1` へrender showcase routingを加えたため、input guardでfailed。物理／共有描画Source・private製品の変更とは分け、script変更2差分とfailed原本を保持する。残りのConsole／全工程の成功には数えず、全入力を現在値から再取得したfresh v4で受入する。

統合二回目 `artifacts/physics-joints/integration-v2/report.json` は、Sample／SDK6／旧SDK5のCPU・別PID再開とCoreCLR Lab CPUを通過後、実LabのJoint削除・同ID再作成でfailed。関連226／共有167入力とprivate572製品の実行中変更は0。静止Boxのcold床接触でGJKの単一証人は離反を示したが、面の別点がclosingだった。UI smokeが最初のStep拒否を見落とす経路も修正し、最初の失敗と完全pendingをその場で記録する。

新profileには、初期bandのSAT実closing点を先にfraction0応答へ渡す処理と、固定support軸の投影角rate・全正規化Euler経路からrestを認証する処理を追加した。旧profileの初期拒否／codec、4096raw band、1024raw guard、32basis／8batch・位置／角速度上限は保持する。事前 `lab-manifold-preflight-v2`／`v3` の拒否と診断を保持し、`v4/run/report.json` は339検査passed。Tick110の静止状態からBall→Hinge→削除→同ID新寿命→stale試行→Replayと128Tick継続、削除保留のSave／Loadを追加した。v4後の投影丸め厳密化と専用fingerprint更新を含む最終Sourceは別のfresh matrix／統合で確認する。

統合初回 `artifacts/physics-joints/integration-v1/report.json` はSample Coreの2m Box落下で `RIGID_ANGULAR_SPEED`（Tick43／substep2／Box920、87,021,789,341raw）となりfailed。Labの低いBox落下も `SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY` でfailedとなった。作者CCD指定だけでは既存単点接触からの余分な回転を解消しないため、fixtureや数値上限を緩めず、新PHYPAT13数値profileに認証poseの独立SAT／Plane面manifoldを追加した。事前 `manifold-preflight-v5/run/report.json` は262検査passed。GJK inside normalの傾きにより面が外れる途中runとBuild修正runを含め原本を保持し、最終matrixとは区別する。

新wrapperは数値契約を識別し、旧Physics／RIGSES12／Game1を旧solverのまま保持する。Joint0のBoxにも独立basisを使い、省略点の全normal残差と旧32row／8batch／位置・角速度ガードを維持する。DevelopmentRunnerでは異なるProfile／Contract／TickHzのLoad候補をCapture／公開前に `DEVELOPMENT_RESTORE_PROFILE` で拒否する。同factoryによる旧Gameの初期起動Loadは維持し、既存ownerを別profileへ黙って交換しない。

1. 完了: このJoint工程のLab／SDK／Consoleと旧保存互換の限定受入。
2. Plane／Meshの生成・削除、Body形状／寸法／質量編集。専用profile／codecと寿命、関連warm／filter／Triggerを整理する。
3. 可変地形とCapsule controllerの統合、dynamic押し返し、回転床。Ground／段差途中経路／保留入力の完全保存を設計する。
4. 長期性能・決定性、ARM64／他OS、全旧回帰、CI・clean環境の再現。未実行Targetを成功扱いしない。

可変地形のGame／Lab／SDK接続、既存Joint定義のin-place更新・破断／controller統合、parallel、長期性能、全旧suite、ARM64／他Target、G5／正式保存点は現在未認証。
