# 可変Bodyの可視Lab／SDK Console v1

2026-10-05。独立C#エンジンのWindows x64向け限定制作契約。検証結果は [進捗](../plans/physics-mutable-development-progress.md) を参照する。長期仕様 §8〜11/15 と原104週計画 W44〜48 を完成済みとは扱わない。

## 共通ゲームと入力

`Samples.PhysicsMutable.PhysicsMutableGame` は `IDevelopmentGame` / `IDevelopmentGameFork` を実装し、公開 `MutableRigidSession` を物理／ECSの唯一のState所有者とする。Labは同じゲームSourceをCompile Linkし、SDK5は同じSourceを生成する。CoreCLR／NativeAOTとも64Hz・single-threadのQ32.32物理を使う。

初期Sceneはdynamic Sphere1、static床100、非solid Trigger200。重力−8m/s²、摩擦0.5、warm start、Sphere/Capsuleの明示CCD、Sleep／Islandを使う。床／TriggerのUUIDはゲームで固定・削除拒否する。動的BodyはSphere、Box、Capsuleの3種、質量1、Sphere半径1/8m、Box各半寸法1/8m、Capsule半径／半高各1/8m。生成速度／角運動量0、姿勢identity、入力位置は各軸±8mのraw整数。新Joint／Mesh／Plane編集は提供しない。

|Command|Arguments|適用|
|---|---|---|
|`body-spawn`|UUID、ColliderId、`Sphere` / `Box` / `Capsule`、xRaw、yRaw、zRaw|次Stepの構造FIFO|
|`body-destroy`|UUID、slot index、generation|現在の完全handleを照合して次Step|
|`entity-spawn` / `spawn`|UUID、名前|物理を持たないEntityの次Step生成|
|`entity-destroy`|UUID、slot index、generation|現在handleを照合して次Step|
|`destroy`|UUID|現在寿命をUUIDで解決する互換alias。handle照合が必要な入力は `body-destroy` / `entity-destroy` を使う|
|`set-field` / `set`|UUID、ComponentId、FieldId、文字列形式の値|作者のScore／Labelのみ次Step|
|`add-label` / `remove-label`|UUID|次Step|
|`rng`|なし|所有RNGを進め、結果Fieldを次Stepに保存|
|`step`|なし|全FIFO→Physics→ECS mirror、作者Score加算|
|`reset`|なし|初期Session／保留を戻す。適用履歴は保持|

Sessionの最大64 Body／FIFO64を維持し、ゲームはScore更新用の1枠を予約する。ゲームの全保留上限は63件（初期Score／Label追加2件を含む）。64件目は `MUTABLE_GAME_PENDING_RESERVED` で全State／tape保持のまま拒否する。Body数上限、重複UUID／ColliderIdなどの構造矛盾はStep候補の失敗として全State／pending／RNGを保持する。

ColliderIdは作者指定でECS handleとは異なる。同ID再利用後も別UUIDとslot/generationで寿命を区別する。生成保留のEntityにhandleを発行しない。保護Binding／Pose Fieldはread-only。Scoreは削除禁止の床Entityが所有し、動的actorを削除しても実行を継続する。構造Trigger Exitは削除直前のUUID／完全handleを持ち、再利用後Enterの新所有者と区別する。

## 保存とReplay／Reload

`MUTGAME1` version1 は初期／現在の完全 `RIGSES12`、適用command tape、各Stepの作者logic入力／結果rawを所有する。最大16MiB、現在Tick0〜4096、全command最大8192。リセット反復もcommand数で有界。外部LoadはSHA、長さ、UTF-8、schema／初期Scene、全commandの順序／Tick、Step ledgerの入力、物理／ECS全再実行、現在Session全bytesとcanonical Saveを検査する。受理済み内部Forkは独立コピーを作り、毎操作で全履歴を再実行しない。

過去code epochのlogic結果は記録値としてReplayする。範囲内の過去logic結果と全関連Stateを一貫して再作成した履歴について、過去のC#式の正しさをゲームcodecだけで自動証明しない。`DevelopmentOwner` の `DEVHOST1` は現在branchを現在の実logicで再実行し、ゲームtapeを含む全bytesを比較する。

Consoleは既存 `DPDEV002` / `DEVHOST1` の汎用所有・候補交換を使用。CoreCLRは同PID／MVIDの実Method更新、NativeAOTは実publish→別PID候補への完全保存復元。更新直前の保留Body／Field／RNGを保持する。Build失敗、壊れたLoad、古いhandle、保存容量超過は旧版保持。適用済みILの整合が不明な場合は既存Runnerのpoison契約を維持する。任意layout移行、任意C#の純粋性自動証明は提供しない。

SDK5テンプレートは `PhysicsMutableDevelopment` / `physics-mutable-v1`。旧 `PhysicsWalk` / `PhysicsWalkDevelopment`、SDK3／4、旧 `PHYWALK1` / `PWECDEV1` は維持する。新Gameと旧GameのSnapshotを相互移行しない。

## 可視Lab／Console

12番目のLab Scene `MutableBodies` は生成3種、削除、同ColliderId再利用、古いhandle拒否を実controlsへ接続する。LabのBody編集は1件を保留してStepし、Deleteは最大ColliderIdのdynamic Body、Reuseは直近の削除IDと形状を使う。`PHYLAB12` は完全gameとPause、UI入力UUID sequence、削除／保留削除tokenを保存し、再開後も同じ入力を作る。tokenは実command履歴から再構築した保留／適用済み削除情報と完全照合する。古いhandleの試行は候補上で行い、実ownerを変更しない。HUDは動的Entity先頭4件のUUID／slot／generation、保留／Body件数、構造Trigger先頭1件の旧／新所有者を表示し、Sleep／Islandは色と減光で表す。

SDK ConsoleはEntity／Field Inspect、生成3種、Body削除／ID再利用／古いhandle、値編集、Save／Load／Replay／Restart／Method／Buildを使う。実画面は共通Vulkan rendererの256×256 Colorを読み出してWin32 windowに表示する。GPU-only Present性能や画像CPU転送0を本機能の保証としない。通常Play timer16msは固定1Tick入力で、実時間64Hz／安定60fpsの性能認証ではない。

描画は保護ECS Poseからfloatへ一方向変換し、出所にUUIDと完全handleを含める。描画／camera／GPU結果は物理力・RNG・位置へ戻さない。有限のSphere／Box／Capsule geometryを登録し、生成／削除時はInstanceと寿命の出所を更新する。

## 入口

```powershell
eng/engine.ps1 physics lab --scenario MutableBodies --output <new>
eng/engine.ps1 physics console --profile mutable --output <new>
eng/engine.ps1 project create --template PhysicsMutableDevelopment --name MyPhysics --path <new>
eng/engine.ps1 project open --path <project> --save <save.devhost>
eng/verify-physics-mutable-development.ps1 -OutputDirectory <new> -Gpu
```

物理数値／可変Sessionの受入は既存 [v12](physics-mutable-session-v12.md) と分ける。今回の追加検査はSample／SDK両Runtimeの同入力全bytes、保留保存から別PID128Tick再開、実Lab／Console controls、実Reloadと失敗保持、正常資源回収、限定入力／製品監査。長時間／一般Joint編集／地形編集／他Target／ARM64／parallel／原W29〜48・G5／全旧suite／Clone／CI／正式保存点は後続。
