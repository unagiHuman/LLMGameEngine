# 新Controllerと動的Scene編集の統合

2026-10-07の後続「Controllerと移動床の汎用化」は[Locomotion23進捗](physics-controller-platforms-progress.md)へ追加。任意Scene・Jump／空中・段差・並進床と制作Game／Lab／SDKを接続し、D16／J18やYawとの数値合成は別工程とする。以下はv22時点の実装と検証。

2026-10-07の依頼へ対応。[公開契約・C#／起動例](../spec/physics-controller-scene-editing-v22.md)。[直近履歴](physics-controller-history-progress.md)の次工程で、テスト制作向けの接続と必要な主要経路確認を完了した。

## 実装済み

- Dynamic16／Joint18の `EditableControllerSession`、唯一のRIGSES22所有権、MUTEDT22完全保存。legacy／明示Stabilization19を維持。
- Body生成・削除／raw定義CAS、Plane・所有Cook済みMesh生成／削除、Joint18のJoint寿命操作。FIFO後の支持再probe、一度だけnumeric Step、ECS pose／system同期、完全候補保存後に原子交換。
- 実Entity UUID／allocator full handle、支持witness、Joint世代／endpoint寿命を保存・Inspect・MotionIdentityへ接続。
- Game PHYCGM22／Lab PHYLAB22へ構造一次命令と完全checkpointを接続。既定1秒の保持方式、8192command／16MiB・旧fixed21と旧Session意味を維持。
- Labの簡便Body・terrain・Joint編集、Console既存authoring controls、SDK9テンプレートとCLI／Runnerへ `--scene-editing` を追加。保存からの方式・mode省略infer、明示不一致拒否、Restart／Reload時の保持。

## 必要な確認の結果

今回も全物理matrixを反復せず、直接影響する境界を確認した。

|対象|結果|
|---|---|
|Game／Session CPU|73項目passed、D16 legacy／J18 stabilized。pending保存・1 Step、CAS／古いhandle拒否、支持Plane交換／削除失敗保持、Mesh／Joint世代、rolling Tick128／129、ECS RNG消費後の例外原子性、custom systemのGame拒否、fixed21互換|
|別PID再開|2項目passed。D16 Tick129のBody CAS＋input pendingを別CoreCLR PIDで8Tick進め、producerの完全保存24,807bytes・SHAと一致|
|Lab CPU|J18 legacyの実UI共用authoring helper、13項目passed。pending roundtrip、CAS、Plane／Mesh、Joint fullhandles、候補Capture失敗保持、Replay、HUD、Reset／fixed21|
|生成SDK9・実Console GPU|J18 legacy、23項目passed／39操作。Body CAS・Mesh・Joint編集、stale拒否、独立candidateの保存失敗・旧画像保持、Method Reload、完全Replay、pending別PID Restart|
|GPU回収|2 Runner・8 Renderer（1 aborted含む）、Created＝Destroyed 884／884、live0、allocation0|
|SDK Runner設定|4項目passed。Scene／mode指定省略の完全host一致、pending Inspect、別PID正常close、明示Scene方式不一致をready前拒否|

専用CoreCLR Session／Sample／Console／CLI／Lab／生成SDKのBuildは警告0・エラー0。最終Game確認数と再開SHA、出力削減量は `artifacts/editable22/summary.json` に保存する。数字は代表Sceneの境界確認であり、一般Scene品質や性能改善率ではない。

CLIのYaw編集拒否、Shellの旧profile指定の準備前拒否、4 PowerShell parseも確認した。結果6件は `launch-checks.json`。対象確認の後、一時Build／生成SDK／Shader／重複runと、不要になったprivate Console準備出力を約215MiB削除した。共用 `.tools` とNuGet package供給は維持し、短いreport・要約とD16／Lab／SDKのpending再開データ3件、計約128KiBだけを `artifacts/editable22` へ残した。

初期SDK BuildはControllerSceneのhelper同期漏れ、Lab Buildはtarget-typed newのoverload ambiguityで失敗し、修正した。LabのRID付きprivate再Buildはrestore対象との不一致NETSDK1047を返し、既存net10.0 restoreに一致するBuildへ修正した。最初のGPU故障注入は既存Capsuleと同じ寸法に変更してasset setが不変だったため、shared Renderer実行後のIO障害としてRunnerが安全停止した（105／105回収）。異なる寸法で独立candidateを作る確認へ修正し、旧State／画像保持とaborted Renderer回収を確認した。これらの失敗は短い要約に残し、容量の大きい失敗runや重複製品は整理する。

原計画のW44完全Snapshot・allocator/RNG／pending、W47 Lab制作操作、W48保存再開と関連する。今回の限定接続で各週全体・Physics Alpha・Unity Physics機能相当の完成とは扱わない。

## 残る範囲

Yaw17の動的Sceneとの合成、Jump／空中／段差／移動床とD16／J18応答の合成、stabilized Meshのnumeric対応、任意配置UI／一般Scene制作、一般形状・長期品質・64Hz性能は別作業。Sessionはcustom ECS systemを直接Stepできるが、制作Gameの保存・自動再生へcustom invocationの実行を接続する工程は未対応。NativeAOT新v22全制作／他CPU／全旧回帰／CI・正式出荷受入は今回行わない。

通常確認はSampleの `--verify-scene-editing` とLabの `--production-controller-only --scene-editing true` を使い、旧fixture全体を回さない。GPUを必要とする変更では、Console `--verify --scene-editing true` の専用短い経路を使う。新規SDKは同じConsole経路を選べる。SDK pending snapshotの方式inferだけは `eng/verify-controller-scene-runner.ps1` にProgram／Snapshot／新Outputを指定する。
