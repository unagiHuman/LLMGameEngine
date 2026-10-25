# Animation Mixer Starter

エンジンSourceをCompileせず、公開DLLを直接参照する3sourceのWindowsゲーム。公式[Fox](../../assets/models/fox/README.md)24Joint・Survey／Walk／Runを左の個体でCrossfadeし、右は独立したSurvey再生。イベントをHUDの件数とfootstep数へ接続する。足音の音声再生／Simulationへの自動反映は行わない。

```powershell
pwsh -File eng/play-animation-mixer.ps1
pwsh -File eng/play-animation-mixer.ps1 -Runtime NativeAOT
```

1／2／3でSurvey／Walk／Runへ0.6秒切替、Spaceで両voiceとfadeを停止・再開。切替中の再切替は待機メッセージ。F5で切替途中を保存、F9で再開、F10で終了。右dragで自由視点、WASD／QEでCamera移動、Shiftで加速。

```csharp
var mixer = new GltfAnimationMixer(asset, events:
    [new GltfAnimationMarker(1, .12, "foot.L", 1)]);
mixer.Crossfade(1, .6);
mixer.Advance(dt);
foreach (var e in mixer.Frame.Events) { /* 明示的にHUD／音等へ接続 */ }
mixer.Apply(instance);
byte[] checkpoint = mixer.Save(); // fade中529byte、単一voice329byte
```

再Buildは `eng/verify-animation-mixer-window.ps1 -EngineProductRoot artifacts/instant-game-animation-mixer-20261020/runtime-v2 -ShadersRoot artifacts/instant-game-g4-sdk-20261020/EngineSdk-v2/shaders -OutputDirectory <新dir> [-Runtime NativeAOT]`。ゲーム側3Compile／0ProjectReferenceを検査し、150Presentで3切替・Pause・保存復元・失敗保持・近遠／マウス移動を確認する。通常ゲームは明示Exitまで動く。

[公開契約](../../spec/gltf-animation-mixer-v1.md)。G4のSDKにはまだ新APIを追加していない。2voice限定、非zero fadeの割込み・additive／mask・State Machine・Web・Root Motion／足の接地補正等は残務。
