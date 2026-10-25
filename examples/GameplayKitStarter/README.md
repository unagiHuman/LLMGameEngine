# 共通Gameplay Kitを組み合わせる独立ゲーム

4game C#／11engine DLL参照、Engine ProjectReferenceなし。[公開Kit](../../spec/gameplay-kit-v1.md)／[実結果](../../plans/instant-game-kit-progress.md)。

青い球が自動で進み、黄色のTriggerで一度だけPickupの10点を別Entityのプレイヤーへ渡す。赤い扉との接触はHPを25減らす。黄色内でEを押すとDoorが開き、hostがcollider／描画を除去する。「HPを10回復」で回復し、Timer36論理Tickの満了時に生存＋扉OpenならGoalを完了する。加点Button／world clickは各1点。右dragで視点、WASD／QEでCamera移動、Shiftで加速、Qで終了。球の自動移動とCamera操作は別である。

```powershell
pwsh -NoProfile -File eng/verify-kit-scene.ps1 `
  -EngineProductRoot artifacts/instant-game-kit-20261019/runtime-v2 `
  -ShadersRoot artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1/shaders `
  -OverlayShadersRoot artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1/shaders `
  -Runtime CoreCLR -OutputDirectory artifacts/kit/my-new-run
```

NativeAOTは`-Runtime NativeAOT`。self-testは40Present／160physics Tick、Pickup1／Door1／HP85／Score13／Timer0／Goal完了、UI4／world Click1／取消1、resize・Focus・近遠とCamera移動を確認する。記録したeventを新しいKitScenarioへ流し、同じLogic保存bytesになることも検査する。

通常操作は生成productの`GameplayKitStarter.dll`を固定dotnetで、またはNativeAOTのexeを直接実行し、`<base-shaders> <overlay-shaders> <new-output>`を渡す。`--self-test`を省略する。manualではevent履歴を蓄積しない。`KitScenario.cs`はゲーム側の部品選択と順序・勝利条件、`KitScene.cs`は配置と物理、`Program.cs`は入力／描画hostである。

`session.bin`／`logic.bin`は別ownerの保存、`kit-history.bin`はLE32長さ＋GEVENT01の列、`kit-result.txt`は結果。イベント再生はLogicの再計算で、物理や画面の再生ではない。CPU fixtureでは別々に保存した物理とLogicから再開し、同じ受理bytesへ戻ることも確認する。全gameのatomic checkpointは後続。

黄色はTrigger volumeを可視化した校正表示で、球／壁と交差する。自然な接触画質・写実／海の品質は受理しない。hostは4physics step／Presentの校正用で、実時間追従／60FPSは未認証。配布済みaudio SDKに新Kitは未同梱なので、この例では上記runtimeを使う。次はScene Flowと新APIのSDK接続。
