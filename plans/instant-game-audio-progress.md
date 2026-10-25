# 音声Asset・BGM・同時再生の実装進捗

2026-10-19。[不足49カテゴリ](instant-game-capability-roadmap.md)のG2／P0-04・12、P1-36のbus基礎を実装した。[公開契約](../spec/audio-assets-v1.md)。Windows限定対応として記録し、全カテゴリ完了にはしない。

後続の[音声SDK接続](instant-game-audio-sdk-progress.md)が完了し、Source不要の独立consumerでも両runtimeを確認した。以下は先行のDLL実装時点の記録。

## 実装

owned Q1.31 `AudioClip`と`AUDIQ001`保存、PCM8／16／24／32・float32／64・Extensible WAV取込、typed共通AssetCacheを追加した。汎用`AudioMixer`から複数voice、intro＋loop、pause／seek／stop、voice／bus／master gain・mute、rate変換とbounded完了eventを利用できる。Windows adapterは専用workerで複数native bufferを継続供給し、停止時の返却・unprepare・freeを追跡する。既存の一発PCM helperと配布SDKは保持した。

基準製品は`artifacts/instant-game-text-sdk-20261019/EngineSdk-v1/lib/scene-window/coreclr`。その15DLLからGameplay／Assets／Platform.Windowsだけを限定再Buildし、他12DLLは同byte。出力は`artifacts/instant-game-audio-20261019/runtime-v1`。Build23.53／24.72／22.76秒、各警告0・error0。Rendering／Vulkan／Sceneとshaderは再Buildしない。

## 実検証

|対象|CoreCLR|NativeAOT|
|---|---|---|
|WAV・Cook・mixer|56条件passed|56条件passed|
|実default audio device|追加6条件passed|追加6条件passed|
|device buffer submit／complete／reset cancel|61／57／4|61／58／3|
|native allocation／free、prepare／unprepare、open／close|8／8、4／4、1／1|8／8、4／4、1／1|
|独立DLLゲーム|4Compile／0ProjectRef・40Present|4Compile／0ProjectRef・40Present|
|game audio submit／complete／cancel、device frame|66／62／4、64,234|55／51／4、53,336|
|game音声資源|8／8、4／4、1／1|8／8、4／4、1／1|

CPUでは不正RIFF／fmt／encoding／rate／channel／padding／非有限値、保存hash、foreign／退役voice、voice容量拒否後の保持、gain合成・clipping、pause／seek、intro loop、並列Play、event lossを確認。44.1kHz→48kHzを1秒進めて正確にloop原点へ戻り、512／777frame分割でも同PCM。実deviceでは独立workerでdriver返却とclock進行、device pause／restart、reset返却、one-shot drain、回収を確認した。スピーカーの物理可聴性、underrunやlatencyは認証していない。

ゲームはBGM1voice＋効果音3回、Button5／world Click1／Score3、pause／resume2回、押下取消1、UIで遮ったDown4、Anchor／resize／keyboard Focusを両runtimeで確認。Renderer230／230、Presenter24／24、window handle9／9、Font85／85、通常image readback／CPU transfer0。既存の自由Cameraを使用し、近景・短い移動・遠景のnative1920×1080を両runで実閲覧した。機能確認sceneであり、海の写実・60FPSを受理する証拠ではない。

同じSource／runtime製品・Scene／照明・露出・色処理・self-test dt／時刻・解像度で比較。Historyなし。実audioはOS clockで進むためruntime間で送信量・送信SHAが異なる。Session／Logic／event、元WAV2個／cooked clip2個、offline previewは直接全byte一致。preview SHAは`a868e5fe277d3efb87003d8adc23fe9ec3ed2fe22c39b377b35b95fb75cee329`。CPU PCM SHAは`0f10db33c84b23881e645d2590df383cd55e0b88ed4b9b190058d452c45aaacd`。

7PNGのruntime差は前6枚が各2pixel／最大1階調、farが1pixel／最大26階調、background境界差0。byte／画素完全一致としない。旧compiledのPicking53・Action36・Replay71・UI60・Text33・TextCache39も新DLLでpassed。既存APIの変更はなく、旧shader／描画挙動は保持する。

## 再現・保存点

`eng/verify-audio-assets.ps1 -EngineProductRoot <runtime> -Runtime CoreCLR|NativeAOT -Device -OutputDirectory <new-dir>`でCPU＋deviceを検査する。NativeAOTの新lockは作成済み。ゲームの起動・操作は[AudioSceneStarter](../examples/AudioSceneStarter/README.md)。

|記録|`artifacts/instant-game-audio-20261019/`以下|
|---|---|
|CoreCLR CPU製品／実device|`cpu-v1`／`device-coreclr-v1`|
|NativeAOT CPU＋実device|`native-v1/report.json`／`state/device.json`|
|ゲーム両run|`scene-coreclr-v1`／`scene-native-v1`のreport／gpu／product|
|回帰|`legacy-cpu-v1/*.log`|
|画素比較|`image-comparison-v1.json`|
|Source／製品／結果の照合|`completion.json`|

## 残る実装

次は音声APIと操作例を配布SDKへ接続し、Source不要の独立consumerで確認する。その後G3の共通Event／Trigger・Gameplay Kit・Scene Flowへ進む。Web audio、圧縮codec／長尺streaming、band-limited resampling、fade／crossfade／3D位置音、device hot change、audio voice／UI一時状態の完全保存は継続する。P0-04／12とP1-36は限定対応で、全49カテゴリのgoalを保持する。
