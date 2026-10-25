# BGM・効果音・日本語UIのゲーム

Windows x64用`scene-audio-v1`／schema13。4個のゲームC#と11個のengine DLLを使う。SDKの参照sourceはゲームのCompileに含めない。

```powershell
pwsh -File ./EngineSdk/new-game.ps1 -Template scene-audio -Name MyAudio
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyAudio -Runtime CoreCLR
```

表示された製品ディレクトリの`MyAudio.dll`を.NET 10.0.401で実行し、`<EngineSdk/shaders> <new-output-directory>`を渡す。NativeAOTは`-Runtime NativeAOT`でBuildし`MyAudio.exe`へ同じ引数を渡す。`--self-test`を追加すると実windowの40Present、音声操作、近遠／Camera移動を記録して終了する。

「加点する」や3D形状のclickでScoreと効果音、「BGMを一時停止」でBGMだけを停止／再開する。Tab／Shift-Tab、Enter／Spaceでも操作できる。右dragでCamera、WASD／QEで移動、Shiftで加速、Qで終了。

AudioAssets.csはゲーム側で作る短い旋律と効果音。任意WAVには`WaveAudioImport.Load`または`ImportCached`を使用する。PCM／floatのmono・stereoをQ1.31 clipへCookし、`AudioMixer.Play`へ渡す。BGM／効果音を分けたbus gainはゲームのPCMへ適用する。

`assets/*.wav`は元素材、`*.audio`はcanonical保存、`cache`は共通Cook、`audio.json`はdevice送信と回収の観測。`preview.wav`は同じmixerによる2秒のoffline BGM＋効果音で、実device録音ではない。device openに失敗した場合は`device-unavailable.txt`と`deviceStatus=unavailable`へ記録する。

音声はpresentationの時刻で進み、Session／Logicの権威状態へdevice cursorを混ぜない。実driver成功と物理speakerの可聴性を区別する。Web、圧縮codec／長尺streaming、fade／3D音、UI／audio一時状態を含む完全checkpointは継続する。SDK同梱の`sources/spec/scene-audio-sdk-v1.md`と`audio-assets-v1.md`を参照する。
