# 独立DLLで動く操作ウィンドウ

Engine ProjectReferenceは0、ゲーム側CompileはProgram／共有Primitiveゲーム作者コード／無加工PNG包装の3 file。公開APIだけでGameWindowとInputActionMap、FreeCameraController、ForwardWindowPresenterを接続する。

このcheckoutで検証したDLLを使って起動する（固定.NET 10.0.403）。

```powershell
./.tools/dotnet/dotnet.exe artifacts/instant-game-window-20261019/window-coreclr-v3/product/WindowSceneStarter.dll artifacts/instant-game-sdk-20261019/EngineSdk-v4/shaders artifacts/instant-game-window-20261019/try-camera-01
```

右Mouse dragで視点、WASDで前後左右、Q／Eで上下、Shiftで加速、Escで終了。出力先は存在しない新しいdirectoryを指定する。終了時のゲーム状態をsession.binへ保存し、tick／hashをwindow.jsonへ記録する。通常の試遊はdiagnostic imageを取得しない。

DLLから再Buildして、実windowへWin32 messageを送る自動検証：

```powershell
pwsh -File eng/verify-window-scene.ps1 -EngineProductRoot artifacts/instant-game-window-20261019/cpu-v1/product -VulkanProductRoot artifacts/instant-game-window-20261019/vulkan-v1 -ShadersRoot artifacts/instant-game-sdk-20261019/EngineSdk-v4/shaders -OutputDirectory artifacts/instant-game-window-20261019/recheck-01
```

`-Runtime NativeAOT`も対応する。C++工具と固定Windows SDK packageが必要。既存outputの置換は拒否する。Sourceを使わない配布は後続の[Window SDK](../../plans/instant-game-window-sdk-progress.md)へ接続済み。ここでShaderだけに使う以前のEngineSdk-v4自体には新しいWindow moduleは入っていない。

操作・所有権・非対応範囲は[公開契約](../../spec/input-actions-window-v1.md)、証拠は[進捗](../../plans/instant-game-window-progress.md)。Gamepad／Touchはadapterと共通Actionを備えるが、実hardware検証は今回行っていない。
