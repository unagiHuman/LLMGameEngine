# Entity Physics Sessionの可視Lab接続

2026-10-04「よろしく」。直前の可視LabをSession経由の操作・保存へ接続する提案を実装した。[v10 Lab事前契約](../spec/physics-session-lab-v10.md)、[固定Physics Session](physics-session-progress.md)、原W44/W47を参照する。

## 実装と使い方

11番目の`EntitySession`は直立Capsule、並進床、6.25cm段差、壁、非solid Trigger、Plane、有限Meshの7rootを固定UUIDへ登録する。Walk/Jump/Floorと各Tickの既定入力は公開`PhysicsSession.SetInput` / `SetKinematicTargets` / `Step`へ通す。Body/Meshの表示poseと出所はSessionのEntity姿勢・UUIDへ接続し、HUDはactor/接地先UUID、pending入力・床target、段差途中状態とmapped Triggerを表示する。

```powershell
eng/engine.ps1 physics lab --output artifacts/physics-lab/entity-interactive-new --scenario EntitySession
eng/verify-physics-lab.ps1 -OutputDirectory artifacts/physics-lab/entity-verify-new -Gpu
```

Walk（W）は次TickにX 1/64m、Move Floor（F）は床をX 1/128m、Jump（I）は既存のpending translationを保持してJumpを指定する。Step（N）、Pause/Run（Space）、Save/Load（S/L）、Replay（P）、Reset（R）を利用できる。入力は固定小数点の定数であり、表示/cameraのfloatをSimulationへ戻さない。

新しい`PHYLAB10`はfixture初期と現在の完全`PHYSES10`、pause、適用済みUUID tapeを持つ。pendingはnested Sessionだけに保存する。各成功TickのInput/床Targetを81/112byteの2recordとしてcommitし、Load/Replayは適用tapeを初期から再実行してpendingを再適用し、全Saveを照合する。候補が完成してから交換する。hash、再hashした値・順序・UUID・長さ・tape・nested pendingの不正は全State/tape/pending/pauseを保持して拒否する。同じ全Stateへ到達する別の合法な入力履歴は受け入れ、履歴の署名・真正性を保証する形式ではない。

旧1〜10シーンのfixture、数値、`PHYLAB01` / `PHYLAB09`を維持した。LabのSession Project参照と必要なLab lock graphの2project entryだけを追加し、外部packageのversion/contentHashを維持してlocked restoreする。Core/Contracts/Physics/Session libraryの数値・保存は変更していない。

## 検証

CPU＋実GPUの原本は`artifacts/physics-lab/entity-20261004-v2`。CoreCLR/NativeAOT各837検査（CPU833＋GPU4）と597操作/553Step/598Frameが成功し、635行/1,928,389bytesの完全State/eventが一致した。SHAは`9ef3a98d777e6c73721781c8e22b4c5e6e55b7da7b0d00f073452e159dfb8edc`。旧10シーン286行/727,242bytesの固定SHA `ac8fa1974337cc3d1e40955b9897bf6de25d734d8d8088625b70399347fa0004`も保持した。通常pendingと段差途中の両Runtime各2ケース、計4別PID128Tickのsuffix/finalが一致し、13の全byte比較を通過した。

|Runtime|主PID|通常pending再開PID|段差途中再開PID|
|---|---:|---:|---:|
|CoreCLR|54880|48416|50376|
|NativeAOT|50892|55028|18768|

各Renderer Created229/Destroyed229/live0/allocation0、submitted/completed serial617。UUID全文・下段操作・キー説明が収まる実画像を確認した。ただし実行中に並行描画作業が`TemporalScreenSpaceEffects.cs`を変更し、wrapperの全Source固定監査はfailedのまま原本を保持した。187登録Source中、この1file以外のhashは一致した。Labは固定Forward/Shadow/UI SPIR-Vとpipeline設定なしRendererを使い、この静的Shader制作helperを呼ばないことを独立の読み取りレビューで確認した。これを同Source全監査の成功とは数えない。

続く`artifacts/physics-lab/entity-gpu-20261004-v3`は最新BuildのGPU専用追加確認。両Runtime各4GPU検査と同じ597操作/553Step/598Frame、各Renderer229/229/live0/allocation0/serial617を確認した。GUIで保留Jump/床targetを保存した20,450bytes（SHA `4a8610ed520fcf5c5a95f77178b024274e75038b0301eace54e6e1bbb31fef0d`）と、最後のReplay後の完全20,558bytes（SHA `e2c6ea3636c62b33aac815cd8f76a5429ce612e07c0fd03a7642ee4f5927b1b5`）が両Runtime全bytes一致。最終Vulkan ColorのRGBA SHAも両方`e6b8d527f2101a5a39c7c1346933d83602c0ea8e259ec0f98ac96b27fa71b4c8`。GPU専用runでCPU833検査や4別PID再開を再実行したとは扱わない。

v3でも並行作業による`ScreenDepthHierarchy.cs`の新規追加が全Source guardに検出され、wrapper failedを保持した。開始時の187登録Sourceは全て保持し、新規1fileだけが追加されている。新helperも明示Shader制作APIで、Labから未使用・静的初期化/自動登録なしと読み取りレビューで確認した。v2後の追加差分はGPU専用CLI/検証script・説明とGUI最終保存出力であり、数値・Session・Lab owner/fixture/CPU検査のSourceを変更していない。Source全体固定、fresh clone/CI/正式保存点の受入は未完了として残し、検査条件を緩めて成功扱いしない。今回の結論は固定Lab接続の実装と、上記Buildごとの主要CPU/GPU経路の成功である。

[保留入力の実画面](../artifacts/physics-lab/entity-gpu-20261004-v3/CoreCLR/entity-pending-window.png)、[UUID Triggerの実画面](../artifacts/physics-lab/entity-gpu-20261004-v3/CoreCLR/entity-trigger-window.png)、[段差上のEntityの実画面](../artifacts/physics-lab/entity-gpu-20261004-v3/CoreCLR/entity-session-window.png)を保存した。

事前CoreCLR `artifacts/physics-lab/entity-preflight-20261004-v1`は833検査成功、635行/1,928,389bytes、SHA `9ef3a98d777e6c73721781c8e22b4c5e6e55b7da7b0d00f073452e159dfb8edc`。直接Session APIとの全Save/pose/Trigger/Hit、actorのEnter/Exit・6.25cm段差・合計25cm carry、FrameのUUID出所とMesh pose、clone隔離、pending Walk/Floor/Jump、破損/再hashしたtapeとnested pendingの拒否保持、合法な無効果air Jump履歴の受理を確認した。

通常pending保存はTick8/16適用record/6,562bytes。段差途中保存はTick165/330適用record/36,939bytesで、どちらも実際のSession inputとfloor targetのpending2件を持つ。段差ケースは静止床の現在位置/姿勢を目標として保留し、再開後も毎Tick X 1/256mの低速入力を続ける。同processのLoadと各128Tick全State/event/finalが一致し、段差経路が完了してEntity101上へ接地した。

最初の両Runtime run `artifacts/physics-lab/entity-20261004-v1`はCoreCLR837検査/実GPU、597操作/553Step/598Frame、正常Renderer Created229/Destroyed229/live0/allocation0、serial617完了を確認した。CoreCLRの2ケース別PID128Tick suffix/finalも一致し、187Source前後変更0。しかし実画像を読んでHUDのUUID末尾と下段操作・キー説明が見切れることを検出した。ウィンドウ/HUDの幅と操作配置を修正し、固定914×651 cropを実際のwindow矩形取得へ変更した。client領域の最小寸法検査も追加した。再検証に移るため自分のNativeAOT CPU子PID54716を停止し、wrapper failedを原本のまま保持する。この中断をNativeAOTの成功やGPU回収確認には数えない。

## 範囲と次

今回の対象は固定登録・単一controllerの可視Labと完全操作保存である。一般mutable ECS/構造変更、SDK/Console/Scene保存、複数controller、dynamic push、回転platform、長期・性能/ARM64/他OS/G5、全旧回帰/fresh clone/CI/正式保存点は追加認証しない。表示はVulkan Color readback→Win32/GDIであり、GPU直接Presentの経路とは分ける。

次の候補は、ゲーム側から固定Entity SceneとPhysics Sessionを構築する最小sample、入力記録、poseの描画接続と完全保存を公開経路で通す工程。旧60Hz一軸GameState/SDKへ暗黙に置換せず、64Hz Sessionの所有境界を明示する受入範囲に分ける。
