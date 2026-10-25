# SkeletalSceneStarter

公開DLLだけを参照する3C#／0ProjectReferenceのWindows例。公式CesiumManの19Joint／57TRS Channelを取込み、2体を独立に再生する。左は速度・Seek・Pauseを操作でき、右は0.5倍速のPingPongを続ける。

右dragで視点、WASD／QEでCamera移動、Shiftで加速。Space再生／停止、R再開、C取消、J Seek、1／2／3は速度0.5／1／2。F5で両PlayerとPoseを保存し、F9でPlayerを復元して同じPoseを再生成する。F10で終了する。Root Motionや足の接地は物理へ接続していない。

```powershell
pwsh -File eng/verify-skeletal-window.ps1 -EngineProductRoot artifacts/instant-game-skeletal-20261020/runtime-v4 -ShadersRoot artifacts/instant-game-g4-sdk-20261020/EngineSdk-v2/shaders -OutputDirectory artifacts/my-skeletal-check
# 試遊は製品へ同じShader・model・新しい出力先を渡し、--self-testを省略する。
.tools/dotnet/dotnet.exe artifacts/my-skeletal-check/product/SkeletalSceneStarter.dll artifacts/instant-game-g4-sdk-20261020/EngineSdk-v2/shaders assets/models/cesium-man/CesiumMan.glb artifacts/my-skeletal-play
```

`-Runtime NativeAOT`も使用できる。既存出力は上書きしない。代表条件の自動操作は120Present、Pause／速度／Seek・保存復元・破損保存と不正Poseの失敗保持・右drag／キー・近遠／移動を確認する。通常最終画像のCPU転送は0で、診断Captureを明示的に行う。CPU変形したvertexのGPUへの転送は別に発生する。

[公開契約](../../spec/gltf-skeletal-animation-v1.md)／[検証・残務](../../plans/instant-game-skeletal-progress.md)／[モデルとライセンス](../../assets/models/cesium-man/README.md)。G4 SDKの旧DLLには新APIは含まれない。Shaderだけを再利用し、新しいruntime DLLを参照する。GPU Skinning・Crossfade／Animation Event・State Machine・SDK templateは後続。
