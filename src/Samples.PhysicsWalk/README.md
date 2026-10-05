# Physics Walk

一般ECS・Console・Reloadは追加profileとして接続した。`eng/engine.ps1 physics console --output artifacts/physics-ecs-dev/my-console`でEntity/Field編集、構造操作、Save/Load/Replay、CoreCLR Method更新またはNativeAOT Build再起動を使う。生成SDKは`project create --template PhysicsWalkDevelopment --name MyEcsWalk --path games/MyEcsWalk`、オープンは`project open --path games/MyEcsWalk`。[契約](../../spec/physics-ecs-development-v1.md)と[検証・制約](../../plans/physics-ecs-development-progress.md)を参照。以下は旧SDK v3と専用Windowの説明で、一般ECS/Console未接続の記述はそのprofileの履歴として読む。

公開Physics/Session/Rendering APIだけで作る固定6root・64Hzの最小ゲーム。動く床からCapsuleを歩かせ、6.25cm段差101に到達する。ゲームの構築は`PhysicsWalkScene.cs`、入力と完全保存は`PhysicsWalkGame.cs`、所有poseからの描画は`PhysicsWalkPresentation.cs`にある。Lab/旧GameSessionへ依存しない。

```powershell
eng/engine.ps1 physics game --output artifacts/physics-game/my-first-play
eng/engine.ps1 project create --template PhysicsWalk --name MyWalk --path games/MyWalk
eng/engine.ps1 project open --path games/MyWalk
eng/engine.ps1 project open --path games/MyWalk --save <previous-session>/game.phywalk
eng/engine.ps1 physics game --output artifacts/physics-game/resumed-play --load <previous-session>/final.phywalk
eng/verify-physics-game.ps1 -OutputDirectory artifacts/physics-game/my-verification -Gpu
```

新しいoutput directoryを指定する。最初はpause。Runで再生し、矢印を保持して移動、Spaceでジャンプ。Pause/Run=P、Step=N、Save/Load=S/L、Replay=R、Reset=Home、Move Floor=F、Close=Escape。Pause中のWalk/Jump/Floorは次Tickの実pendingになる。`game.phywalk`はSave操作、`final.phywalk`は正常Close時の完全保存。`--load` / `project open --save`は別Windowで全入力保留も復元し、pauseから始める。

```csharp
var game = new PhysicsWalkGame();
game.QueueInput(new(new(PhysicsWalkScene.S / 64, 0, 0)));
game.QueueJump(); // preserves queued translation
game.QueueFloor();
byte[] pending = game.Save();
var result = game.Step(); // 64Hz, exactly two accepted records
var poses = result.Poses; // Entity UUID + authoritative fixed-point pose
var resumed = PhysicsWalkGame.Load(pending);
resumed.Step(); // identical full State and applied journal
resumed.Replay();
```

`QueueFloorTarget`はゲーム側から任意の並進床目標を渡す。Session/controllerの範囲内で検査され、Step失敗時も完全ゲーム状態と保留入力を保持する。返却Session/pose/resultは所有コピー。描画・clock・OSの入力完了時刻から物理値を作らず、記録した整数入力だけでReplayする。

SDK v3は同じ8Sourceをnamespace置換して複製し、6公開Project参照と実hashをmanifestへ記録する。旧既定GravityGate v2のConsole/Reloadとは別profileで、PhysicsWalkのWindowは実Vulkan ColorをreadbackしてWin32へ表示する。[保存契約と範囲](../../spec/physics-walk-game-v1.md)を参照。性能/GPU直接Present、一般ECS、複数controller/回転platform/dynamic push、Console/Reload、他Target/G5の受入は後続。
