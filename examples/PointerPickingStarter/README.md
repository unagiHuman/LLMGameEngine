# 選択とドラッグの独立DLL例

左clickで物理objectを選択し、黄色markerを表示、対応EntityのHPを1減らす。紫cubeはScene Graphのrender-only objectで、左dragに追従する。右drag／WASD／QE／Shiftは自由camera、Escで終了。

現在検証したCoreCLR製品を、checkout rootから起動する。出力directoryは新規を指定する。

```powershell
./.tools/dotnet/dotnet.exe artifacts/instant-game-picking-20261019/window-coreclr-v4/product/PointerPickingStarter.dll artifacts/instant-game-window-sdk-20261019/EngineSdk-v2/shaders artifacts/instant-game-picking-20261019/try-picking-01
```

終了時にpicking.json、既存Sessionのsession.bin、SceneGraphのscene-graph.jsonを保存する。Cameraや入力保持は保存しない。通常表示ではdiagnostic画像を取得しない。

`--self-test`を追加すると28Presentで終了し、same-frame click、戻るdrag、upだけの最終移動、focus取消、resize、登録再生成、4500messageによるoverflow取消、Entity更新を確認する。近遠・中間距離・操作前後の5枚の元GPU画像を1920×1080で取得する。実hardware入力とは区別する。

DLL参照だけのgame Compile3file／engine ProjectReference0。再検証は以下（NativeAOTは`-Runtime NativeAOT`）：

```powershell
pwsh -File eng/verify-pointer-window.ps1 -EngineProductRoot artifacts/instant-game-picking-20261019/runtime-v4 -VulkanProductRoot artifacts/instant-game-window-20261019/vulkan-v1 -ShadersRoot artifacts/instant-game-window-sdk-20261019/EngineSdk-v2/shaders -OutputDirectory artifacts/instant-game-picking-20261019/recheck-01
```

今回のVulkan DLLは前工程の同じ公開ABI製品を再利用した。Shader pathのSDK-v2自体は新しいpicking APIを持たないので、そのSDKの古いengine DLLへ置き換えない。新SDKへの生成例の接続は次の工程。

[公開契約](../../spec/pointer-picking-v1.md)／[検証記録](../../plans/instant-game-picking-progress.md)。CPU Meshを選ぶ方式のため、GPU変形・Shaderの可視性・UI合成を最終pixelとして判定する機能とは分ける。
