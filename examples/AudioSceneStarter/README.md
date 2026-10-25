# BGM・効果音を使う独立ゲーム

4Compile／11 engine DLL参照、Engine ProjectReferenceなし。[音声API](../../spec/audio-assets-v1.md)／[実結果](../../plans/instant-game-audio-progress.md)。

起動時に独自の短い旋律WAVと左右の音程が違う効果音WAVを生成し、共通AssetCacheからCookする。BGMはloop。「加点する」または3D形状clickでScoreを増やし効果音を同時再生する。「BGMを一時停止」でBGMだけを止め、もう一度押すと続きから再開する。Tab／Shift-TabでFocus、Enter／Spaceで実行、右dragでCamera、WASD／QEで移動、Shiftで加速、Qで終了する。

```powershell
pwsh -NoProfile -File eng/verify-audio-scene.ps1 `
  -EngineProductRoot artifacts/instant-game-audio-20261019/runtime-v1 `
  -ShadersRoot artifacts/instant-game-text-sdk-20261019/EngineSdk-v1/shaders `
  -OverlayShadersRoot artifacts/instant-game-text-sdk-20261019/EngineSdk-v1/shaders `
  -Runtime CoreCLR -OutputDirectory artifacts/audio/my-new-run
```

NativeAOTは`-Runtime NativeAOT`。self-testは40Present、Score3／効果音3／Button5／world Click1、BGM pause・resume、押下取消、resize、近遠とCamera移動、7PNG、終了後のGPU／文字／audio資源回収を確認する。通常操作は生成productの`AudioSceneStarter.dll`を固定dotnetで、または`AudioSceneStarter.exe`を直接実行し、`<base-shaders> <overlay-shaders> <new-output>`を渡す。`--self-test`を省略する。

`audio.json`は実device出力の観測、`preview.wav`は同じ公開mixerで作った2秒のoffline BGM＋効果音で、実deviceの録音ではない。`music.audio/effect.audio`はcanonical保存、assetsに元WAV、cacheに共通Cook結果を残す。deviceが開けない場合は`device-unavailable.txt`と`deviceStatus=unavailable`へ記録し、そのrunの実出力を合格扱いしない。音声はpresentationで、Session／Logic保存にdevice時刻を混ぜない。

旧scene-ui SDKは新音声APIを含まない。この例では上記の新runtime製品を使う。配布利用には後続の[scene-audio SDK](../../plans/instant-game-audio-sdk-progress.md)も使用できる。Web／圧縮音声／長尺streaming／fade／3D位置音は継続する。
