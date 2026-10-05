# Physics Mutable

Windows x64の可変RigidBody／一般ECS開発Sample。公開 `MutableRigidSession` を使う同じゲームSourceを、Labと生成SDK5でも利用する。[契約](../../spec/physics-mutable-development-v1.md) と [検証結果](../../plans/physics-mutable-development-progress.md) を参照する。

```powershell
eng/engine.ps1 physics console --profile mutable --output artifacts/physics-mutable-dev/<new>
eng/engine.ps1 physics lab --scenario MutableBodies --output artifacts/physics-lab/<new>
eng/engine.ps1 project create --template PhysicsMutableDevelopment --name MyPhysics --path games/MyPhysics
eng/engine.ps1 project open --path games/MyPhysics
eng/engine.ps1 project open --path games/MyPhysics --runtime NativeAOT --save <save.devhost>
```

ConsoleのSphere／Box／Capsuleは生成を保留し、StepでBodyとEntityを同時に適用する。Entityを選び、Destroyで削除、Reuseで直近の削除ColliderIdを別UUID／handleとして再生成する。床100とTrigger200は削除禁止。Fieldの名前／有効値、RNGも次Stepへ保留する。保護Physics Fieldは読み取り専用。

Save／Loadは保留入力も保存し、Replayは記録した全状態を照合する。Source欄の `ReloadGameplay.Step` を編集してMethod／Buildを適用すると、保留ゲームStateを維持する。CoreCLRのMethodは同プロセスで実コードを更新し、NativeAOTのMethodは使用できないためBuildでpublishした別プロセスへ交換する。壊れたLoadや失敗Buildは旧候補を保持する。

LabはBody編集1件を保留してStepする。Deleteは最大ColliderIdのdynamic Body、Reuseは直近の削除IDと形状、Stale IDは古い完全handleの拒否を確認する。UUID／slot／generation、構造Triggerの旧／新所有者を表示する。Labの `PHYLAB12` とConsoleの `DEVHOST1` はそれぞれの画面所有情報を持つため、互いのLoadには使わない。

最大64 Body、ユーザー保留63件、現在Tick4096、受理command8192。保存・姿勢の権威は固定小数点の物理／ECSで、描画は一方向のfloat変換を使う。Joint／地形編集、長期性能、他Target等の範囲は契約に記載する。
