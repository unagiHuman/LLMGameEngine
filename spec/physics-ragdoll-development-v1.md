# ラグドールのGame／Lab／Console接続 v1

2026-10-08。テスト制作向け。数値の骨・COM・世代・復帰の契約は[固定Poseラグドール](physics-ragdoll-authoring-v1.md)に従う。

## Game側の所有者

`Samples.PhysicsController.RagdollGame`は既存Physics制作の`IDevelopmentGameFork`と`IDevelopmentGameBoundedHistory`を実装する。Sphereだけを扱う旧`IGameModule`ではなく、Controllerや可変Rigid Gameと同じ公開制作境界を使う。

```csharp
var game = new RagdollGame(); // Animation、15骨の固定recipe、重力-2、床
game.Execute(new("ragdoll-physics", []), (state, delta) => checked(state + delta));
game.Execute(new("step", []), (state, delta) => checked(state + delta));
byte[] saved = game.Save();
var restored = RagdollGame.FromSave(saved);
var frame = new RagdollGamePresentation().Frame(restored, buildHash);
```

Game時計はPhysics世代と別に保持する。Animation／RecoveryでStepしてもGame Tickとlogic Scoreは進み、物理は進まない。Animationから再びPhysicsへ入るとPhysics Tickは0、新しいSimulationGenerationとなり、Game時計は引き継ぐ。明示Resetだけは初期Animation・Tick0・Score0へ戻す。

Gameは既存`HumanoidRagdollRecipe`の全15Body／14Jointと床を独立に所有する。`Bridge`／`Recipe`／`WorldBoneStates`は読み取り用の独立値を返す。共有Game Worldの一部Bodyだけを骨へ対応させるAPI、可変骨roster、import／retarget、起き上がりAIは今回含まない。

|Command|引数と作用|
|---|---|
|`step`|省略時1、明示時1〜64 Tick。Physicsでだけ数値Step|
|`ragdoll-physics`|Animationから表示中の固定骨Pose／速度を転送|
|`ragdoll-recovery`|Physicsを凍結しRecoveryへ|
|`ragdoll-blend`|Q32.32 raw weight、0〜4294967296。recipe bind poseへ表示補間|
|`ragdoll-animation`|weight1のRecoveryを終えAnimationへ|
|`ragdoll-animation-shift`|Animationの全骨へraw x,y,zを加算|
|`reset`|初期Animationへ|

すべて候補Forkで実行し、数値と完全保存の検査後に交換する。mode違い、不正raw、Joint残差、数値範囲の失敗は旧Gameを保持する。固定Poseからfloat meshへの変換は描画だけで、Simulationへ戻さない。

## 保存とInspect

`RAGGAME1`はversion1、Game Tick、Score、accepted command count、完全`RAGPOSE1`、SHA256を保存する。最大4MiB+72bytes。Loadは長さ・hash・clock・recipe／prototype／骨map／Instanceのidentity・canonical bytesを検査する。旧Controller codecを変更しない。

host保存は既存`DEVHOST1`を使い、Source、pause/play、SimEpoch、現在Game、直近の再生入力を含む。64Game Tickまたは64commandを越えた受理時に現在所有状態へrebaseする。Stepをまとめても数千Tickの再生入力を保持しない。全履歴は必要としない。

`Inspect()`はsummaryと15骨の固定ID・親・Body ID・表示Pose・骨原点速度／角速度・物理COM／角運動量を返す。summaryにはmode、generation、Physics Tick、recovery weight、logic Score、Joint14のraw anchor／axis／angleを含む。表示と凍結したPhysicsを区別する。全fieldは読み取り専用。UUID／index／generationは固定recipeのpresentation identityで、可変ECS寿命とは異なる。

## Console入口

```powershell
pwsh -File eng/engine.ps1 physics console --profile ragdoll --log-level play --output artifacts/ragdoll-play
```

実Sample Runnerの直接入口は`--development-runner --game-profile ragdoll --output <new> --shaders <fixed>`。CPUだけなら`--cpu`。保存起動は`--snapshot <DEVHOST1>`でprofileを継承する。新ragdollにはController専用の`--stabilized`／`--scene-editing`／`--history`を指定しない。

ConsoleのPhysics／Recovery／Blend 50%／Blend 100%／Animationボタンは上記commandを実行する。Step／Play・Pause／Save・Load／Replay／Reset／Restart、CoreCLR Method、Build・Reloadは既存制作hostの操作を使う。`PhysicsControllerLogic.cs`のstateless StepはScoreを変更し、数値ownerやfloat描画を直接書き換えない。Method候補の採用と保存済みSourceによる別PID復元に完全Gameを渡す。

既定logは`test`。`play`は短い終了結果と最新checkpoint、`test`はbounded要約、`detailed`は各操作の完全packetを記録する既存規則。Gameの完全再開・再生状態と診断ログは別に保存する。

## 描画と確認範囲

`RagdollGamePresentation`は既存`CpuSkinning.Apply`と公開Forwardを使う。15骨のsegmented box meshで、衝突形状の正確な表面とは異なる。skin assetが変わる候補は独立RendererでCapture→Commitし、採用前失敗の旧画像を保持する。現在Consoleは256×256 Vulkan readbackをWin32/GDIへ表示する制作プレビューで、direct Present／64Hz描画の証明ではない。

対象CPU入口は`Samples.PhysicsController.dll --verify-ragdoll-game --output <new>`。実Console確認は`Engine.DebugConsole.dll --physics-development --profile ragdoll --root <checkout> --project <Sample.csproj> --program <built-Sample.dll> --runtime CoreCLR --shaders <fixed> --output <new> --verify`。共有World内の部分ragdoll、SDK再生成、NativeAOT・他CPU・一般Rig品質は別工程。

## 可視Labの入口と操作

built `Engine.Physics.Lab.dll`の専用入口は、旧Labのscenario／codecから独立して同じ`RagdollGame`を使う。出力先は新しいdirectoryを指定する。

```powershell
.tools/dotnet/dotnet.exe <built-Lab.dll> --ragdoll-show --shaders <fixed-shader-dir> --log-level play --output artifacts/ragdoll-lab-play
.tools/dotnet/dotnet.exe <built-Lab.dll> --ragdoll-show --ragdoll-load <saved-PHYLABR1> --shaders <fixed-shader-dir> --log-level test --output artifacts/ragdoll-lab-resume
```

Physicsは固定Animation Pose／速度を数値ownerへ転送し、Stepは一度だけGameを進める。RecoveryはPhysicsを凍結し、Blend +1/4で固定weightを増やす。weight1でAnimationボタンが有効になる。Pose +XはAnimationだけの全骨移動、Bone Nextは表示骨の選択である。HUDはGame TickとPhysics Tick、mode／generation／recovery weight、選択骨のBody／親／raw位置・速度、Jointの最大anchor errorを分けて表示する。

Pause／Runは表示側の進行を切り替える。実時間に追いつくために物理Tickを飛ばしたり、時間差を巨大なStepへ変換したりしない。現在のskin候補はasset変更時に独立Rendererを作る制作プレビューで、実時間64Hzや描画の性能保証とは区別する。

## Lab所有保存と失敗の保持

`PHYLABR1`はversion1、pause、選択Bone ID、完全`RAGGAME1`、SHA256を保存する。最大4MiB+125bytes。長さ・hash・boolean・選択骨の存在・nested Game／numeric canonical bytesを検査してから全ownerを交換する。旧`PHYLAB`の保存形式と操作は変更しない。

Saveは現在の完全所有状態を`session.phylab`へ原子的に書く。Loadボタンは保存済みpause／選択を含めて復元する。CLIの`--ragdoll-load`は完全Gameと選択を復元してから、画面をpausedで開始する。途中Recoveryのsource／target／weightと凍結Physicsも完全に保持する。終了時の`latest.phylab`は明示Saveを上書きしない。

通常操作は完全LabをForkし、Game操作・Save検査・公開Frame構築・GPU Capture／Commit／lease退役を終えてから候補ownerを採用する。不正command／Load／GPU準備の失敗は旧Gameと表示を保持する。共有native ownerへ触れた失敗、Commit／退役に不確実さが残る失敗では進行を止め、Save／Inspectを残して再起動を要求する。GPU側の不確実な交換をrollback成功と扱わない。

Inspect JSONボタンは明示操作時だけ`inspect.json`を出す。保存hash、pause／選択、mode／世代／2時計、固定表示骨の位置／回転／骨原点速度・角速度、物理BodyのCOM／v／L、全Jointのraw anchor／axis／angleを記録する。表示がRecoveryで補間中でも、凍結numeric Stateとは混同しない。

## Labのログと限定確認

既定は`test`。`play`はUI eventを保持せず、`test`は直近256件まで、`detailed`は明示した詳細診断を保持する。通常の`--ragdoll-show`では操作ごとの保存や画像を作らず、終了時のlatestと`run-summary.json`を残す。Detailedではbuild／window／資源診断を含む`report.json`を残す。完全再開の保存とUI診断の件数は独立している。

```powershell
.tools/dotnet/dotnet.exe <built-Lab.dll> --ragdoll-only --output <new>
.tools/dotnet/dotnet.exe <built-Lab.dll> --ragdoll-gpu-smoke --shaders <fixed-shader-dir> --output <new>
```

CPU入口はRecovery途中の完全保存・再開suffix、破損hashとauthenticatedな不正選択の旧owner保持、Capture前失敗、Commit前のauthority保持、公開Frameの完全Lab bindingを対象にする。GPU入口は実際の可視Win32 HWNDと同じWM_COMMAND操作から、Physicsへの転送、8Tick、Physics／RecoveryのSave・Load、固定blend完了、Animation復帰、Inspectを短く確認する。GPU画像とwindow PNG、通常Close後の全Renderer回収を記録する。Vulkanで描いたColor readbackをWin32／GDIで表示しており、offscreen画像だけの確認、direct GPU Present、長時間64Hzの証明とは異なる。

## 共有World版

2026-10-08に[共有Worldの部分mapping・ECS・混在Scene v2](physics-shared-ragdoll-v2.md)を追加した。新しい`RAGGAME2`／`PHYLABR2`だけが普通のDynamic箱と骨を共通Tickで動かし、Recovery／Animationでも数値Worldを継続する。この文書の`RAGGAME1`／`PHYLABR1`は独立World・Recovery凍結の旧契約を維持する。

## ビルドと今回の受入

ConsoleのPrepareとBuild／Reloadは私有出力先にCLI homeを置き、MSBuildを1 node・node reuseなし・compiler serverなしで実行する。共有NuGet供給を再利用し、候補失敗時は旧Runnerを保持する。初回staged Restoreの入口失敗をこの設定で修正し、実ボタンのBuild／Reload成功と新PIDでの完全Game／画像保持、変更Scoreの実行を確認した。CoreCLRの短い実確認で、NativeAOTの全経路受入とは区別する。

今回の確認結果と正確な性能・ビルド対応・残務は[専用進捗](../plans/physics-dense-ragdoll-development-progress.md)へ記録する。Game／Lab／Consoleの可視確認後の最終変更は、成功した同一position反復で不要な配列Cloneを遅らせるものだけである。その変更は完全状態／eventとGameの着地・保存で確認し、同じUI／GPU smokeを再実行しない。
