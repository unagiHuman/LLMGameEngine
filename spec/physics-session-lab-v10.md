# Entity Physics Session Lab v10

2026-10-04「よろしく」。W44/W47の限定可視Lab接続。[固定Session](physics-session-v10.md)と[v9 controller](physics-controller-v9.md)の数値・完全保存を利用する。11番目の`EntitySession`を追加し、旧1〜10シーンのfixture/State/PHYLAB01・09を保持する。

## 入力と表示

新シーンは単一identity直立Capsule、並進床100、段差101、壁102、Trigger150、Plane200、有限Mesh300。既存`EntityId`と全rootを固定登録し、UUID suffixは`1000-ColliderId`をlowercase12桁hexで表す。登録順はUUID Ordinalで、Trigger A/Bは元Collider順を保持する。

Lab ownerは`PhysicsSession`を所有する。Stepの入力・床目標、GUIのWalk/Jump/Floor、Save/Load/Replayを公開Entity APIへ通す。入力はraw Q32.32の固定値だけで、pointer/camera/表示floatから入力を作らない。既定はTick0〜79にX 1/64m、64〜95にZ 1/128m、床は最初の32TickだけX 1/128m。手動WalkはX 1/64m、Floorは床の現在位置からX 1/128m、Jumpはpending translationを保持する。

Body/Meshの描画transformは独立コピーの`Poses`から読み、Geometryはnested Worldから読む。Planeはnormal/offsetから表示する。出所はEntity UUIDとColliderIdへ接続する。HUDはcontroller/接地先UUID、pose、nested pending input/床target、段差状態、mapped Triggerを表示する。floatへの変換はPresentationへ閉じる。

HUDはUUID全文を収める幅を確保し、下段の操作・キー説明をclient領域内へ置く。画面取得は固定crop寸法に依存せず、実際のwindow矩形を取得する（各辺最大2048pixel）。

## 保存とReplay

新シーンは`PHYLAB10` / uint10 / uint scenario11 / pause byte / commandCount uint / initialLength uint / currentLength uint（header29）、fixture初期`PHYSES10`、現在の完全`PHYSES10`、適用済みEntity tape、外SHA256を保存する。最大4096Tick、8192適用record、5MiB、nested各2MiBを維持する。

各TickはInput kind1、床Target kind2をこの順に持ち、Tickは1から連続、Sequenceは1から連続。recordはTick int64/Sequence int64/Kind uint/Entity UUID36 ASCII（共通56byte）と、Input vector24+Jump byte（全81byte）、またはTarget vector24+Quaternion32（全112byte）。宛先はそれぞれactor1/floor100。未適用入力はnested Sessionだけが所有し、外側へ別pending authorityを保存しない。操作後Saveには実際のSession pendingが入る。

Loadはhash/版/シーン/flag/件数・長さ・UUID・kind・順序・宛先を検査し、既定fixtureと登録が完全一致することを確認する。適用tapeを初期から再実行し、現在のnestedから導いたpendingだけを再適用して全Saveを比較する。再hashしても現在の全Stateと一致しない適用tapeは拒否する。同じ全Stateへ到達する別の合法な入力履歴は受け入れる。候補検証と結果/tape確保が成功してからownerを交換し、失敗時は全State・pending・tape・pauseを保持する。Replayもpendingを保持して比較する。

## 事前受入

- Entity入力のStepと直接Session APIの全Save/pose/Trigger一致、UUID/Collider出所のFrame、Mesh pose、HUDを確認する。
- Walk/Floor/Jumpの実pending、成功時だけのtape追加、公開clone隔離、無効入力と破損/再hashしたtape・登録・長さ・宛先での失敗保持を検査する。
- pendingと低速段差途中のSave/Load/Replay、別PID128Tickの全State/event/final再開を両Runtimeで確認する。
- 旧Lab286行/727,242bytes SHA `ac8fa1974337cc3d1e40955b9897bf6de25d734d8d8088625b70399347fa0004`を維持する。
- Win32の実controlからEntity操作・Save/Load/Replayし、Capsule/床/段差/Triggerを実Vulkan画面で観察する。正常WM_CLOSEのRenderer live/allocation0とCoreCLR/NativeAOT raw一致を確認する。

通常の`eng/verify-physics-lab.ps1 -Gpu`はCPUと別PID再開を含む。描画接続だけの追加確認は`-Gpu -GpuOnly`（実行fileは`--gpu-smoke`）で全11シーンの実controlを操作し、4つのGPU観測とGUIのpending/最終完全`PHYLAB10`の両Runtime一致を確認する。GPU専用runをCPU検査や別PID128Tickの再実行とは数えない。

これは固定登録と限定Labの主要経路であり、一般mutable ECS、SDK/Console/Scene保存、dynamic push/回転platform、長期/性能・ARM64/他OS/G5、全旧回帰/Clone/CI/正式保存点を認証しない。表示はVulkan Color readback→Win32/GDIで、GPU直接Presentや物理scanoutの検証ではない。
