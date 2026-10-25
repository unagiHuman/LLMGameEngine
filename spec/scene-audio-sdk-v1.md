# 音声付きScene SDK v1

2026-10-19。[Audio Asset API](audio-assets-v1.md)と[Scene UI SDK](scene-ui-sdk-v1.md)を同じ独立ゲームから利用する。Windows x64 CoreCLR／NativeAOT。Web音声はこの契約に含まない。

## 生成・配布

通常の`eng/engine.ps1 sdk build --output <new-sdk>`で新しいSDKをexportする。既存SDK／既存ゲームのbindingは変更しない。新しいSDKの`new-game.ps1 -Template scene-audio -Name MyAudio`が`scene-audio-v1`／schema13を生成する。従来の11テンプレートを保持し、同じscene-window DLL familyに追加する。

ゲームはProgram／SceneGame／Png／AudioAssetsの4C#。公開11 engine assemblyはscene-uiと同一で、Gameplayのclip／mixer、AssetsのWAV／cache、Platform.Windowsの連続出力を使用する。engine ProjectReferenceやsource Compileを生成しない。描画用の既存7shader fileにUI overlay2fileを加え、SDK側で固定する。追加audio native DLL／download／外部音楽素材は不要。

`build-game.ps1 -Project <game> -Runtime CoreCLR|NativeAOT`でゲームだけをBuildする。NativeAOTはengine ILもILC／linkする。通常の固定SDK／PowerShell／NativeAOT C++工具の前提は[配布契約](binary-game-sdk-v1.md)に従う。実行引数は`<SDK/shaders> <new-output> [--self-test]`。

## 動作

ゲーム側の短い旋律WAVと効果音WAVを共通AssetCacheからCookする。loop BGMとUI／world clickによる効果音、BGM voiceのpause／resume、music／sfx busを例示する。任意の対応WAVも公開Import APIから同じmixerへ渡せる。音声workerは描画tickへ依存しない。

`--self-test`では実Win32操作からScore3／効果音3回／BGM pause・resume2回、UI実行5／world click1／取消1、resize／Focus／Anchor、Camera近遠／短い移動、40Presentと7PNGを確認する。通常画像転送は行わず、PNGは明示diagnostic。終了時はaudio reset・返却・unprepare・free・closeと、描画／Fontの資源回収を観測する。

`audio.json`はdevice APIと送信PCM、`preview.wav`はoffline mix。両者の証拠を混同しない。device unavailableを記録できるが、実出力の受入には実deviceの正のclock進行と返却・回収が必要。OS volumeは変更しない。voiceの完了eventはPCM生成完了で、speakerの可聴性・低latency認証ではない。

## 検証と境界

`eng/verify-audio-sdk.ps1 -SdkRoot <sdk> -OutputDirectory <artifacts/new>`はbinary payloadだけをcheckout外の新consumerへcopyし、sourceを含めず空NuGet cacheから生成・両runtimeをBuild／実行する。Compile4／ProjectReference0、出力・回収、Session／Logic／event／WAV／canonical clip／offline previewのbyte比較を確認する。音声deviceの実送信量／SHA／clockはOS schedulingで異なり得るため一致を求めない。近遠と移動のnative画像を実閲覧し、画素差を保持する。

これは音声APIの独立利用を整備する契約で、完全ゲームの保存／replay、Web、圧縮codec／長尺streaming、band-limited filter、fade／crossfade／3D位置音、device hot changeは継続する。公開APIの制約は[audio-assets-v1](audio-assets-v1.md)。全49カテゴリの進捗は[ロードマップ](../plans/instant-game-capability-roadmap.md)で管理する。
