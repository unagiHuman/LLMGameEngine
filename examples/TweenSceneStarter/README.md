# TweenSceneStarter

公開DLLだけを使うWindows例。青いBoxの移動・回転・scale、緑の棒のQuaternion回転、橙の球のHermite Curve、数値HUDとバーを共通Tweenで更新する。3Compile／0ProjectReference／11engine assembly。

```powershell
pwsh -File eng/verify-tween-scene.ps1 `
  -EngineProductRoot artifacts/instant-game-tween-20261019/runtime-v2 `
  -ShadersRoot artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/shaders `
  -OutputDirectory artifacts/my-tween-check
```

`-Runtime NativeAOT`にも対応。出力は未作成dirにする。通常操作する場合は生成した製品を`--self-test`なしで起動する。

```powershell
.tools/dotnet/dotnet.exe artifacts/my-tween-check/product/TweenSceneStarter.dll `
  artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/shaders `
  artifacts/my-tween-play
```

Spaceで再生／一時停止、Rで最初から再生、Cで取消、Jで0.6秒へSeek。F5でTweenを保存、F9で同セッションの保存を復元する。右dragで視点、WASD／QEでCamera移動、Shiftで加速、F10で終了。再生完了後のSpaceは最初から再生する。CurveとTRSの定義はcodeに保持し、保存はclock／stateと診断用SceneGraph。任意file pickerや全game checkpointは含めない。

自動操作は140Present、Pause1／Play2／Restart1／Cancel1／Seek1／Save1／Load1、終端到達と通知1を確認。途中保存のclockとSceneGraphを復元frameでexact比較する。12種類のnative1920×1080画像に動作・停止・取消・復元・近景／移動／遠景を残す。通常画像CPU転送0と終了資源回収を検査する。実時間の60FPS／自然な接触画質は未認証。[公開契約](../../spec/tween-curve-v1.md)と[検証記録](../../plans/instant-game-tween-progress.md)。新APIのSDK templateへの追加はG4の後続。
