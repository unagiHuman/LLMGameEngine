# 日本語HUDの独立DLLゲーム

Engineの11 assemblyを参照し、Engine ProjectReferenceなしで日本語／Unicode textとPanelを表示する。[API契約](../../spec/text-ui-v1.md)／[実行結果](../../plans/instant-game-text-progress.md)。

右dragで視点、WASD／QEで移動、Shiftで加速、SpaceでScore、Escで終了。`--self-test`では実Win32入力でScoreを36回更新し、40Presentの近景・視点変更・移動・遠景を保存する。文字はWindows system fontからCookし、`.texta`へ保存して読み戻す。

```powershell
pwsh -NoProfile -File eng/verify-text-ui.ps1 `
  -EngineProductRoot artifacts/instant-game-text-20261019/runtime-v5 `
  -ShadersRoot artifacts/instant-game-interaction-sdk-20261019/EngineSdk-v3/shaders `
  -OverlayShadersRoot artifacts/instant-game-text-20261019/shaders-v4 `
  -Runtime CoreCLR -OutputDirectory artifacts/text-ui/my-new-run
```

NativeAOTは`-Runtime NativeAOT`。出力先は未作成のdirectoryを指定する。自己試験を行わず操作する場合は、作成済みCoreCLR productへ以下を渡す。

```powershell
./.tools/dotnet/dotnet.exe <product>/TextUiStarter.dll <base-shaders> <overlay-shaders> <new-output>
```

UI shader原本は`assets/shaders/ui-overlay/ui.slang`。固定slangcでvertexMain／fragmentMainを`-target spirv -profile spirv_1_3`としてcompileする。新しいUI APIは前工程のSDK-v3には未同梱。Button／Focus／Anchorと一般cacheは後続工程。
