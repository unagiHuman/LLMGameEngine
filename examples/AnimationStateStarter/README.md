# Animation State Starter

エンジンSourceをCompileせず、公開DLLだけを参照するWindowsゲーム。公式[Fox](../../assets/models/fox/README.md)のSurvey／Walk／RunをIdle／Walk／Runへ対応させ、Runの単発・1.4倍速をDashとして使う。Dashは姿勢の単発再生で、Objectの移動や攻撃判定を実装したものではない。右個体は独立Survey。

```powershell
pwsh -File eng/play-animation-state.ps1
pwsh -File eng/play-animation-state.ps1 -Runtime NativeAOT
```

1／2／3でspeed parameterを0／1／2に変更し、条件からIdle／Walk／Runへ遷移する。SpaceはDash Trigger。切替中は待機し、単発終了後はspeedに応じて戻る。PはPause／resume、Rはfade中にも割り込むReset cut。F5／F9でparameter／Trigger／現在state／両時計／fadeを保存・再開する。F10で終了。右dragで自由視点、WASD／QEでCamera移動、Shiftで加速。

[StateLabDefinition.cs](StateLabDefinition.cs)がゲームの状態・条件・優先順位を宣言し、ProgramはAction入力を型付きparameterへ渡す。エンジンへゲーム固有のstate名を埋め込まない。

```csharp
var definition = new AnimationStateMachineDefinition(
    [new("Idle", 0), new("Action", 2, new() { Iterations = 1 })], "Idle",
    [new("action", AnimationParameterKind.Trigger)],
    [new(null, "Action", [new("action")]),
     new("Action", "Idle", ExitNormalizedTime: 1)]);
var machine = new GltfAnimationStateMachine(asset, definition);
machine.SetTrigger("action");
machine.Advance(dt);
machine.Apply(instance);
byte[] checkpoint = machine.Save();
```

再Buildは `eng/verify-animation-state-window.ps1 -EngineProductRoot artifacts/instant-game-animation-state-20261020/runtime-v3 -ShadersRoot artifacts/instant-game-g4-sdk-20261020/EngineSdk-v2/shaders -OutputDirectory <新dir> [-Runtime NativeAOT]`。4game Compile／0ProjectReferenceを確認し、180Presentで4state・10遷移・3単発・cut・Pause・保存再開・失敗保持・近遠／マウス移動を検査する。自動入力はWindows messageをWindow adapterへ送り、ActionMapを通す。物理的なkeyboard／mouseの手操作認証とは区別する。

[公開契約](../../spec/animation-state-machine-v1.md)。G4 SDKにはまだ新APIを追加していない。階層state／blend tree／additive／mask／非zero fade割込み、Root Motion／物理結合、新SDK／Webは残務。
