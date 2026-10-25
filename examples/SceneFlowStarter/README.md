# SceneFlowStarter

公開DLLだけを参照する3sourceのWindowsゲーム。青いSphereと赤いBoxの二つの実シーンを切り替え、Title／Play／Pause／GameOver／Retry、物理＋共通Timer／Scoreの保存再開を試せる。

```powershell
pwsh -File eng/verify-flow-scene.ps1 `
  -EngineProductRoot artifacts/instant-game-flow-20261019/runtime-v2 `
  -ShadersRoot artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1/shaders `
  -OverlayShadersRoot artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1/shaders `
  -OutputDirectory artifacts/my-scene-flow-check
```

`-Runtime NativeAOT`も利用できる。既存出力は上書きしない。通常操作する場合は、生成されたCoreCLR製品を以下のように起動する。`new-output`は未作成dirを指定する。

```powershell
.tools/dotnet/dotnet.exe artifacts/my-scene-flow-check/product/SceneFlowStarter.dll `
  artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1/shaders `
  artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1/shaders `
  artifacts/my-scene-flow-play
```

ボタンで開始／停止／再開／Retry／別scene／保存／読込／Titleへ移る。20ゲーム更新後にGameOver。Nは別scene、Bは意図的な候補検証失敗を起こす。右ドラッグで視点、WASD／QEで移動、Shiftで加速、F10で終了。Tab／Enter／SpaceでもUI操作できる。保存はセッション内のcheckpointと出力fileに保持する。別起動からの任意file pickerは含めない。

自動操作は60Present、二回保存・一回読込、GameOverとRetry、失敗時の旧owner保持、押し続けたButtonを切替時にcancelして古いUpで発火しないことを検査する。近景・移動・遠景など8枚のnative1920×1080 PNGを残す。通常表示の画像CPU転送は0。更新は検証用の固定回数で、実時間の60FPS／自然な接触画質を認証するものではない。

FlowLevelの保存範囲は物理とLogicのみ。UI／Camera／音声、跨ownerのゲーム更新atomic commitは対象外。[公開契約](../../spec/gameplay-scene-flow-v1.md)と[検証結果](../../plans/instant-game-flow-progress.md)を参照する。新APIはまだ既存の音声SDKへ追加していない。
