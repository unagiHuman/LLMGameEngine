# Button・Focus・Anchorの独立ゲーム

11 engine DLLだけを参照する3Compileの例。Engine ProjectReferenceなし。[公開UI API](../../spec/ui-widgets-v1.md)／[実結果](../../plans/instant-game-ui-widgets-progress.md)。

「加点する」はLogicWorldのScoreを更新し、次のButtonは右上の説明Panelを切り替える。灰色Buttonは無効。Tab／Shift-Tab／上下でFocus、Enter／Spaceで実行、Escで取消。右dragでCamera、WASD／QEで移動、Shiftで加速、Qで終了。UI外の3D形状をclickしてもScoreが増える。右下のHUDはresize後も右下Anchorへ配置する。

```powershell
pwsh -NoProfile -File eng/verify-widget-ui.ps1 `
  -EngineProductRoot artifacts/instant-game-widgets-20261019/runtime-v4 `
  -ShadersRoot artifacts/instant-game-interaction-sdk-20261019/EngineSdk-v3/shaders `
  -OverlayShadersRoot artifacts/instant-game-text-20261019/shaders-v4 `
  -Runtime CoreCLR -OutputDirectory artifacts/widgets/my-new-run
```

NativeAOTは`-Runtime NativeAOT`。自己試験は実Win32 messageによる40Present、Button3実行（加点2＋説明切替1）、3D選択1、押下取消1、実window resize、Camera近遠／移動、7PNGとowner別の保存を検査する。通常の手動操作は生成productへ`<base-shaders> <overlay-shaders> <new-output>`を渡し、`--self-test`を省略する。CoreCLRは固定dotnetで`WidgetUiStarter.dll`、NativeAOTは`WidgetUiStarter.exe`を実行する。

この例は機能の校正sceneで、写実・海の品質／60FPSを認証しない。UI treeと一時入力状態の保存はまだなく、`session.bin`と`logic.bin`は各ownerの保存である。旧SDK-v3にはこの新APIは未同梱。
