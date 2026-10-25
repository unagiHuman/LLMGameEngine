# 音声付きScene SDKの実装進捗

2026-10-19。[Audio実装](instant-game-audio-progress.md)を配布SDKへ接続する。[公開契約](../spec/scene-audio-sdk-v1.md)。scene-audio／schema13、4 game source／11 engine assembly、既存scene-window familyを使用する。旧SDKと旧11templateを保持する。

## 配布物

通常の`eng/engine.ps1 sdk build --output artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1`でexportした。12profile／497payload／547,675,416byte、参照snapshot2,136file、SourceFingerprintは`5384b76b0e91f8897526f111fa9e25c9c8de21a6bfbe652a230660b2c1575845`。exportの最終入力照合とpayload検査はpassed。記録は`artifacts/binary-sdk-export/b24df1520fdb44f29b76f9daa2aff74f/report.json`。新snapshotの進捗文書はconsumer実行前の準備版であり、その後の受入結果はこのcheckoutの本書と下記completionに残す。SDK自体は後書きで変更しない。

既存4familyのCoreCLR／NativeAOT DLL、generator、固定shader／material packageを通常入口で準備した。ビルドの警告・errorは0。新しいfamilyやnative audio配布DLLは追加しない。旧`instant-game-text-sdk-20261019/EngineSdk-v1`は保持する。

## Source不要の独立利用

`eng/verify-audio-sdk.ps1`でbinary payloadだけをcheckout外の`C:/Users/tiger/AppData/Local/Temp/lga-60d29378/S`へcopyした。`sources`／engine `src`なし、NuGet展開cache `P`が空であることを確認し、`G`にAudioSdkCheckを生成した。manifest／propsが新SDKへ固定され、CoreCLR／NativeAOT各Compile4／ProjectReference0。engine C#はCompileせず、NativeAOTは配布ILとゲームをILC／linkする。

|確認|CoreCLR|NativeAOT|
|---|---|---|
|ゲームBuild|3.88秒・警告0／error0|実ILC／exe成功|
|実Present|40|40|
|Score／効果音／UI実行／world click|3／3／5／1|3／3／5／1|
|BGM pause・resume／取消／UI Down所有|2／1／4|2／1／4|
|音声submit／complete／reset cancel|67／63／4|57／53／4|
|device clock frame|65,199|54,738|
|音声native memory／header／handle回収|8/8・4/4・1/1|8/8・4/4・1/1|
|Renderer／Presenter／window handle回収|230/230・24/24・9/9|230/230・24/24・9/9|
|Font native／通常image転送|85/85・0byte|85/85・0byte|

両runでAnchor・keyboard Focus・実resize、右dragと移動、7診断PNGを確認した。日本語UI・3D形状の近景／短いCamera移動／遠景のnative1920×1080を両runtimeで実閲覧した。同じSource／runtime製品・Scene・照明／露出／色処理・self-test時刻／dt・解像度、Historyなし。近遠とも機能確認用の単純形状を維持し、海の画質／写実・60FPSの受理とはしない。

7PNGのruntime差は最初の6枚が各2pixel／最大1階調、farが1pixel／最大26階調、background境界差0。全画素同一とはしない。音声clock／送信量／送信PCM SHAはOS schedulingで異なり得るため一致条件から分ける。実driverのsubmit／返却と回収を確認したが、物理speakerの可聴性やunderrunなし／低latencyは認証していない。

Session／Logic／event、元WAV2file、canonical clip2file、offline previewの計8fileは両runtime間で直接全byte一致し、先行の独立DLL例とも一致した。Session SHAは`7ee0ae3a474b8176c5d14efd9d88dabc3356c16cc50636a77626706bd112231d`、Logicは`bb664bf4a43838f57bf96fe60c211383a496c0ec4e1930d3da24281f127934b2`、offline BGM＋効果音previewは`a868e5fe277d3efb87003d8adc23fe9ec3ed2fe22c39b377b35b95fb75cee329`。

## 公開API・互換

配布SDKのDLLでAudio CPU各56条件passed。WAV各形式／拒否、canonical保存、同時mix・loop・pause・seek・bus／master gain、44.1→48kHzの整数cursorとblock分割、voice寿命・容量・event loss、共通cacheを検査した。PCMは両runtime同byteでSHA`0f10db33c84b23881e645d2590df383cd55e0b88ed4b9b190058d452c45aaacd`。実device検証は上記consumerゲーム、細かなdevice pause／reset／drainの6条件は先行Audio実装の記録を参照し、今回追加実行したCPU56と混同しない。

既存11templateを旧／新generatorで同じSource設定から生成し、118fileが全byte一致した。新schema13でhelper欠落・id不一致・overlay欠落の3descriptorは`SDK_SCENE_WINDOW_TEMPLATE_SCHEMA`で拒否され、ゲームfileを一つも書かなかった。既存compiled Picking53／Action36／Replay71／UI60／Text33／TextCache39も新SDK DLLでpassed。別の旧manifestコピーを渡したTextCache39でcache hitを確認し、旧key`8baa752327227fa9a4f5c02364bed8acdf96d362a270385e8fa0909e788dff7c`を保持した。

## 保存点・操作

SDKは`artifacts/instant-game-audio-sdk-20261019/EngineSdk-v1`。このSDKの`new-game.ps1 -Template scene-audio -Name MyAudio`、`build-game.ps1 -Project <game> -Runtime CoreCLR|NativeAOT`で使う。実行引数は`<SDK/shaders> <new-output> [--self-test]`。[テンプレート操作](../assets/templates/scene-audio/README.md)／[公開契約](../spec/scene-audio-sdk-v1.md)。

`artifacts/instant-game-audio-sdk-20261019/`以下に保存する。

|記録|path|
|---|---|
|Source不要consumer・両runtime・実device／GPU|`consumer-v1/report.json`、`coreclr-window`／`nativeaot-window`|
|配布DLLのCPU56|`cpu-coreclr-v1`／`cpu-native-v1`|
|旧generator比較|`generator-baseline-v1`／`generator-current-v1/report.json`|
|新descriptor拒否|`template-rejection-v1/report.json`|
|旧compiled回帰・cache再利用|`legacy-cpu-v1`／`legacy-cache-copy-v1`|
|先行ゲームとの8file比較|`previous-game-byte-comparison-v1.json`|
|runtime画素比較|`image-comparison-v1.json`|
|最終payload／code／結果の照合|`completion.json`|

G2のWindows独立利用を進めた。次はG3の共通Event／TriggerからGameplay Kit・Scene Flowへ進む。P0-04／12・P1-36はWeb、圧縮codec／streaming、fade／3D音などが残るため限定対応を保持し、全49カテゴリのgoalを継続する。
