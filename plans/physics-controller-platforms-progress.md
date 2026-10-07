# Controllerと移動床の汎用化

2026-10-07の依頼で実装。入口は[v23公開C#・制作契約](../spec/physics-controller-platforms-v23.md)。原W43のController／kinematic、W44の完全保存・allocator／pending、W47のLab制作に関係する限定接続。テスト制作段階とし、各週全体やPhysics Alpha／出荷の完成とは扱わない。

2026-10-07の後続統合は[Integrated24の進捗](physics-integrated-controller-progress.md)／[公開契約](../spec/physics-integrated-controller-v24.md)を参照する。以下はv23受入時点の記録。Dynamic／Joint応答とpure-Y yaw床の限定合成は新modeへ接続し、v23自体の契約は維持する。

## 実装

公開LocomotionControllerSessionが任意World・全binding・Actor UUID・Capsule settingsを受ける。既存MUTCTL15を唯一の永続物理／ECS権威とし、Jump／空中・段差・有限支持・並進carryを制作Gameへ接続した。新LOCSES23はfullhandleの床planを所有し、絶対TickのInt128整数補間、終点exact、同床plan置換、手動target競合、終端時も含む旧寿命検査を行う。構造FIFO・late ECS／RNG・crush失敗ではinput／plan／target／queue／全bytesを保持する。

IControllerSceneAuthoringはLocomotionとv22のD16／J18を同じUUID・fullhandle・CAS命令から制作できる境界。公開capabilityでモードを明示し、対応外の機能を自動合成しない。作者がkinematic Bodyを新規生成できるRigidShapeMassProperties.CreateKinematicBodyを追加した。旧numeric実行経路・CID・writerは維持し、v15には既存nullable inputを消す公開ClearInputだけ追加した。

Game PHYCGM23／Lab PHYLAB23へ床motion・stop・manual target・Jump・Scene編集、直近1秒のcheckpoint履歴と完全Replayを接続。InspectはGround0のair、実UUID／fullhandle・現在pose、capability／active planを返す。Lab／ConsoleにJumpと床移動・停止、CLI／RunnerにLocomotion23、新SDK9に21＋22＋23の明示descriptorを追加した。旧SDK20／21／22の識別を残し、旧SDKへの新profileとScene false／stabilized trueは起動準備前に拒否する。

## 必要な確認

|対象|結果|
|---|---|
|Game／Session CPU|91項目passed、約9.4秒。任意Actor17／床220・UUID、3軸の非割切補間と終点、carry／Jump／air、plan置換／停止、manual共存、床削除・別寿命再生成、stale拒否、FIFO／RNG例外保持、rolling Tick129、固定21／編集22互換|
|別PID再開|2項目passed。producer52232／consumer60044、Tick129のactive plan＋inputから8Tick。全保存21,131bytes・SHA256 `1fee9864751ab441bf945d267d392c1c047548f4ad3fb0dc02d4b76453815f0a` 一致|
|Lab CPU|10項目passed、約5秒。UI共用helperの床16Tick・carry、Jump／air HUD、pending PHYLAB23、完全Replay、取消、static authoring／Reset|
|生成SDK9・実Console GPU|21項目passed／17 controls。選択fullhandle・Actor拒否、carry／Jump、active plan保存／Load／Replay、Method Reload、score新logic、別PID exact Restart、failed Load／Methodの旧state／image保持|
|GPU回収|2 Runner／2 Renderer、Created＝Destroyed 202／202、live0、allocation0、非poisoned。submitted24＋6とcompleted24＋6一致|
|起動境界／scripts|9項目passed。Runner／CLI／Shellの方式・mode拒否、旧22SDK拒否、3 PowerShell parse。拒否時のoutput／準備未生成|

Session／Sample／Lab／CLI／Console／生成SDKのtargeted CoreCLR Buildは警告0・エラー0。既存数値matrixや全旧suiteを反復していない。LabのGPUは別に再実行せず、共有表示素材を使うSDK Consoleの一回だけ実GPUを確認した。通常readbackを改善した性能確認、64Hz・長期安定性認証ではない。

初回Sample BuildはBodyTopologyAdditionに存在しないKinematic引数の使用で失敗し、公開kinematic Body factoryへ修正した。読み取りレビューでLabのstructに対するnullable演算子と床Stop／help重なり、Iキー経路を修正してからLab Build・CPUを確認した。閾値・solver・oracleを緩めていない。詳細な重複出力は保存せず、この要約と短いreport／再開入力を残す。

Sourceの改行はrepositoryの `* -text` に従ってHEADの保存方式へ戻し、9組のSource／templateと両READMEの完全一致、git diff --checkを確認した。これによる数値動作変更はない。一時Build・SDK・Shader・重複logの130.93MiBを削除し、再開入力・短いreport・2回収receipt・実GPU画像・summaryの11file／85.51KiBだけ残した。正確な削除量・保持fileは `artifacts/locomotion23/summary.json` に記録済み。共有tools／NuGet package供給・旧受入記録は保持した。最終の読み取りレビューでも保存・時計・所有境界の重大な不整合は見つからなかった。

## 次に残る範囲

Locomotion23とD16／J18のdynamic押し返し／Joint応答の合成、yaw／一般回転床との合成、複数Controller同一World、任意配置・経路・往復／ループの一般Scene UI、一般品質・性能は別工程。現在の床planは固定姿勢・一つの直線区間で、作者が次の区間を明示指定する。

NativeAOT新v23全制作、他CPU／Target、長期試遊・64Hz・全旧回帰／CI／正式出荷受入は未認証。今後の変更でも直接影響する境界に絞って確認する。通常の再現入口はbuilt Sampleの `--verify-locomotion`／`--resume-locomotion`、Labの `--production-controller-only --controller-profile Locomotion23`、必要時だけConsoleの `--verify --profile locomotion23`。
