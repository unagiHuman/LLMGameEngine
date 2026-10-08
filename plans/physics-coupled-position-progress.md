# Tree Jointと接触の位置連成

2026-10-08。開始点`8d9ab8a`、物理用`codex/physics-controller-next`。共有Worldの15骨／14Joint／Dynamic Box3個で、Jointと接触が互いの残差を壊す位置反復を減らす明示Coupled Solverを追加した。[公開C#・計算・保存契約](../spec/physics-coupled-position-v3.md)。長期計画の8／9章、W46の最適化とraw回帰、W47の代表Scenarioに対応する。テスト制作向けのWindows CoreCLR CPU確認であり、出荷受入ではない。通常Sceneの最大Step時間は短くなったが、15.625msの安定64Hzは未達。

## 実装と維持する条件

- `WithCoupledJointPosition64()`／`CoupledJointPosition64Enabled`と独立した`PHYJP643`を追加。旧641／642の既定選択・軌道・保存bytesを維持する。Coupledは旧modeとは別軌道で、同じ643入力の逐次／4worker／保存再開が一致する契約とする。
- 対象は単体Sphere／Box／CapsuleとPlaneのdiscrete World、BallSocket／Hingeのcycleがないtree。worst Joint rowは全World合計64以下。現在の接触batchも全World合計64以下で、超過・metric不成立・残差認証不成立はその位置反復を全Body入力poseへ復元して通常PGSへ戻す。CCD／Sleep／高度Joint／Mesh／Compound／Hullなどはこのmodeの対象外で、選択時に具体診断で拒否する。
- minimum-degreeのsymbolic fill、canonical row indexでのtie、raw LDLと64raw pivot guardを使用。全rowのBody index列が完全一致するときだけ、phase内最大16件のsymbolic順序を再利用する。数値factorを古いposeから再利用しない。metricのCSRはexact zeroだけを省き、canonical非zero積順と最後一回のRNEを保持する。
- 同じposeの全接触をJoint nullspaceへ投影し、coldな非負multiplierをcanonical順のPGS最大64 sweepで解く。内部接触認証は固定`SlopRaw/2`、Joint線形解とnullspaceは既存の比例認証を保持する。全Bodyへ共通pose capを適用し、接触batchのpose変更を一度で公開する。
- 各反復の冒頭にfreshな全状態を認証し、既に最終残差内ならposeを変えず終了する。Jointだけが認証済みでpose無変更なら最初のfactorと冒頭の現在接触を使用する。Joint補正後とfallback後は接触を採り直す。受理前の全接触・Joint anchor／axis／limit、checked overflow、Body上限、warm／event順は維持する。
- Game／Lab／開発runner／Consoleへ`ragdoll-mixed-coupled`を接続し、nested modeをFork／Reset／保存／Loadへ保持。ECS一括Pose同期・完全pair・pending FIFOの原子性を維持する。外側`RAGSHR01`／`RAGECS01`／`RAGGAME2`／`PHYLABR2`と容量、Consoleの固定時間Playと手動Stepは変更しない。

反復回数は認証だけでposeを変更しなかった反復も含む。新modeは各substepが1～64、Tick合計が4～256。`LastCoupledPositionFallbackCount`も含めて非保存の診断であり、失敗時は直前の成功値を保持する。詳細なguard・計算式・CLIは公開契約を参照する。

## 必要なCPU確認

Windows x64、SDK10.0.401／CoreCLR10.0.12 Release。最終Sample／Lab／Console／Physics.Probe Productは警告0／error0。[Source](../artifacts/ragdoll-coupled-position/source.json)は開始commit・20変更Source・元入力、[Products](../artifacts/ragdoll-coupled-position/products.json)は実行した各Productの依存DLL／設定hashを保持する。これらの範囲とrepository全依存のsnapshotを区別する。

|確認|結果と範囲|
|---|---|
|[新643混在Scene](../artifacts/ragdoll-coupled-position/scene-final/report.json)|768確認passed。128Tickの逐次／4worker／途中再開、全保存・event順、Joint／接触残差、nested mode、tree／row制限、保存改ざん拒否、失敗元pairと診断保持を確認|
|[旧642混在Scene](../artifacts/ragdoll-coupled-position/scene-control/report.json)|581確認passed。元の全128Tick State／event hashと直接一致。旧反復合計1886／最大99を維持|
|[新643接触集中短窓](../artifacts/ragdoll-coupled-position/impact-memo/report.json)|229確認passed。新643のTick90からraw World／共有ECS／Game、逐次／4workerの全数値pairと保存再開を確認。Game eventは比較対象外|
|[旧642集中短窓](../artifacts/ragdoll-coupled-position/old642-late/report.json)／[旧641互換短窓](../artifacts/ragdoll-coupled-position/old641-compat/report.json)|各175確認passed。受理済みTick112／Tick64の6routeと原本を照合|
|[Lab CPU](../artifacts/ragdoll-coupled-position/lab-cpu/report.json)|10確認passed。pending・Recovery・4worker・完全Game／Lab保存、候補失敗旧owner保持。GPU statusはunverified|
|[既存Joint18 CCD再開](../artifacts/ragdoll-coupled-position/legacy-ccd-resume/report.json)／[直接比較](../artifacts/ragdoll-coupled-position/legacy-ccd-resume/comparison.json)|再開1確認、原本とのbyte比較2確認passed。既存Tick4 checkpointから128suffixの全event payloadと最終Worldが一致。新TOI配置やCCD拡張の確認ではない|

[比較原本](../artifacts/ragdoll-coupled-position/comparison.json)は、旧642の全128State／event hashの元原本一致と、新643のv3→exact CSR／symbolic memo／同pose接触再利用後の全128hash一致を保持する。新643を旧642の軌道へ一致させる比較ではない。

初めに旧Controller20の保存を現Controller21で再開しようとしたが、`CONTROLLER_GAME_SAVE_VERSION`で拒否された。[失敗原本](../artifacts/ragdoll-coupled-position/legacy-joint-resume/report.json)を保持し、成功扱いしない。既存の互換Worldを直接再開するJoint18 CCD確認へ対象を切り替えた。旧mode全suite、GPU可視操作、Console実試遊、Native／他Target、CI、長期soakは反復していない。

## 同Productの通常Scene比較

同じ最終Sample Product、同じSceneとTick1のBoxHit入力、`DOTNET_TieredCompilation=1`を明示して別processで逐次実行した。旧642と新643は異なるSolver契約・軌道だが、制作条件と計測条件は共通。各Sceneの最初32Tickをwarmとし、Tick33～128の96Tickを計測する。Step CPUにはPhysics／ECS mirror／ECS／検査／encodeとsystem呼出し構築を含む。Save・event hash・再開照合は時間外。描画／IPCを含まず、Sceneの割当は未測定。[旧642](../artifacts/ragdoll-coupled-position/scene-control/report.json)／[新643](../artifacts/ragdoll-coupled-position/scene-final/report.json)。

|共有World＋ECS|旧642 中央値ms|新643 中央値ms|旧642 最大ms|新643 最大ms|15.625ms超 旧→新|
|---|---:|---:|---:|---:|---:|
|逐次|8.47560|8.07145|35.8778|28.4135|23→5／96Tick|
|4worker|8.55095|7.93360|37.2375|25.1536|23→4／96Tick|

全128Tickの位置反復合計は1886→536、Tick最大は99→11。新643のfallbackは0だった。大きな一つのJoint Islandの位置連成はcoordinatorで逐次に解いており、worker一般性能やSolver全体の並列化を認証する値ではない。

## 集中短窓と不採用候補

新643の接触集中窓は、受理済みTick64から無入力26TickでTick90を作り、Tick91～92をwarm、93～100をtimedとした。別process・`DOTNET_TieredCompilation=0`、rawのみphase timingを有効化。Stepには各routeのtransaction／検査／encodeを含み、Save・event encode／hash・disk／GPUは時間外。Gameの時計／Score／commandは開始Tickに合わせた合成値で、完全数値pairを毎Tick照合する。[原本](../artifacts/ragdoll-coupled-position/impact-memo/report.json)。

共有ECSの4worker中央値は11.7499ms、最大16.8622msで、集中窓にも予算超過が残る。旧642のTick112開始・115～122timedの別軌道窓は中央値25.6831ms／最大27.4232msだが、軌道と窓が異なるため、この二つから直接の改善率を主張しない。通常tiered比較、固定JIT短窓、描画／IPC込み実時間を分ける。

不採用候補の原本も保持する。局所接触の[初回v1](../artifacts/ragdoll-coupled-position/scene-v1/report.json)は最大逐次122.9130／4worker126.5221ms、厳しい内部接触認証の[global batch v2](../artifacts/ragdoll-coupled-position/scene-v2/report.json)は277.5729／254.6611ms、fallback合計64で悪化した。両者とも物理残差の確認はpassedだが性能候補として不採用。固定`SlopRaw/2`へ調整した[v3](../artifacts/ragdoll-coupled-position/scene-v3/report.json)を採用し、最終CSR／memo／接触再利用はその全128Tickの数値軌道を保持した。これら中間runはtiered環境値が明示されておらず、最終の明示1比較へ時間改善率を合算しない。

## 記録・整理と残務

小さいreport、比較、Source／Product identity、新643 Sceneの4保存とLab最終保存を保持する。[整理記録](../artifacts/ragdoll-coupled-position/cleanup.json)の701file／142,409,979bytesを削除した。対象は今回の私有Build／obj／CLI／build log、元原本または新643最終原本へSHA一致を確認した旧／v3／CCDの重複と、不採用v1／v2のsnapshotである。不採用reportとProduct identity、共有`.tools`／NuGet供給、既存受理済み原本は保持する。私有cacheはcheckout内境界とreparseを確認して削除した。

JSONの意味値を変えずUTF-8 noBOM／LFへ正規化し、[書式変換記録](../artifacts/ragdoll-coupled-position/evidence-format.json)へ21fileの検証時／保持時SHA mappingを残した。reportの`baselineReportSha256`やProductからSourceへの依存hashは検証時のbytesを指し、書式だけ変更した現在のbytesと直接一致しない場合はこのmappingで追跡する。最終保持は28file／851,541bytes。[完了台帳](../artifacts/ragdoll-coupled-position/completion.json)に確認範囲・最終report／保存のidentityと残務を記録した。

安定64Hzは未達。通常96Tickでも接触集中で最大25.1536ms／4worker、固定JIT集中窓でも最大16.8622msで予算を超える。次はその少数の集中Tickの幾何／batch計算・割当とhost変動を絞って調べる。CoupledのGame／Lab／Consoleコード接続は済んだが、このmodeの実可視GPU／Console試遊は今回未実施。任意rig・複数ragdoll・大きな接触batch、CCD／Sleep／高度Jointとの合成、実get-up、長期／描画込み64Hz、Native／他Target、出荷受入は別工程である。
