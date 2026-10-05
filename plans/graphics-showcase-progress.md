# AUREOLE — 公開C# APIによる1080p描画ショーケース

2026-10-05追加: `render showcase --watch`でゲーム側C#の保存を監視し、同じ画面へHot Reloadする。[起動・実測・対応範囲](render-live-authoring-progress.md)と[Module契約](../spec/render-live-authoring-v1.md)を参照。通常起動とShippingは従来hostを使う。

2026-10-05の「今実現できる一番豪華な映像のシーンを作成して見せて」の依頼で作成。現行の公開APIと容量上限を使い、夕景の遺跡、金属の祭壇、浮遊する発光リング、反射する石床を一つのシーンへ組み合わせる。

## 再起動と操作

リポジトリのルートからPowerShell 7で実行する。出力先は毎回新しいディレクトリを指定する。

```powershell
eng/engine.ps1 render showcase --output artifacts/graphics-showcase/my-run
```

- Space: リングのアニメーション停止／再開。停止中は通常のGPU描画を休止する。
- C: 現在の実GPU出力を1920×1080のPNGとして保存する。
- Escまたはウィンドウの閉じる操作: producer／consumerを通常終了する。
- `--frames 12`を付けると12回の実Present後に終了する。許容範囲は1〜4096。

初回のShader Cookとdriver Pipeline生成後に表示する。変更なし再起動はCook済み製品を`.cache/shader-authoring-v1`から再検査して利用し、GPU／driverに対応するPipeline Cacheを`.cache/vulkan-pipeline-v1`から読み込む。CLIの入力／製品bytesも一致すればRestore／Buildを省く。`--cook-cache off`／`--pipeline-cache off`でそれぞれ無効、各optionに`<directory>`を渡すと別Cacheを指定できる。最初の8 Frame目にもPNGを保存し、`scene.json`へ構成・Present・初期化時間・Cache・資源観測を記録する。これは描画専用デモで、ゲームのSimulationや完全Checkpointの追加ではない。

## 実際の構成

|項目|内容|
|---|---|
|Scene|259 Instance、9共有Mesh、10 Material、投入56,370 Triangle。公開Scene Builderで生成する|
|材質|不透明PBR、石床の生成Texture／Mip／Linear Sampling、金属、Materialごとの発光Uniform|
|照明|Directional／Point／Spotの計7 Light、3枚の1024² Cascade Shadow・PCF|
|環境|生成HDR Sky CubeをCook時にGGX IBLへBakeする。Scene由来のProbe GIではない|
|画面効果|Hi-Z 3段、AO16、SSR16＋refine4、空間Filter|
|大気・仕上げ|Depthで停止する16 Stepの高さVolume Fog、HDR Sky、Bloom、Tone、FXAA|
|実行計画|作者Pass 16、数値Buffer 8、History 0。現在の上限を変更していない|
|表示|Vulkanの1920×1080出力を外部共有画像で別consumerへ渡し、1440×810のGPU Viewへ表示する|

通常表示は画像readback／CPU画像転送を使わない。PNG取得時だけconsumerが診断readbackする。Fogはshadowless single scattering、AO／SSRは空間方式を選ぶ。Temporal、Neural、透明材質、Scene Probe GIはこの構成へ追加していない。

数値Bufferの論理容量は約199.73MiBで、公開Deferredの256MiB予算内。Color BufferやShadow Map、共有表示資源、stagingなどを含むRendererの実allocationは別の値として`scene.json`に残す。

制作コードは[Scene](../src/Engine.Rendering.PipelineProbe/GraphicsShowcaseScene.cs)、[Shader／Pass構成](../src/Engine.Rendering.PipelineProbe/GraphicsShowcasePipeline.cs)、[起動・共有表示](../src/Engine.Rendering.PipelineProbe/GraphicsShowcase.cs)。エンジン内部の固定Pass列やSample専用描画分岐を変更せず、公開Scene／Material／Shader／Pass／Target契約から構築した。

## 起動短縮

2026-10-05の「実装よろしく」で、永続Shader Cache、Job内の工具検証共有、変更なしCLI製品の再利用、軽い`Engine.GraphicsShowcase`hostへの分離を実装した。[実測と確認範囲](build-startup-performance-investigation.md)と[Cache契約](../spec/shader-cook-cache-v1.md)を参照する。従来の制作Sourceを共有し、画質やPass構成を変えていない。

続く初期化短縮では、Compute Pipeline生成16件がRendererの待ち時間の大部分を占めると実測し、任意の[Vulkan Pipeline Cache](../spec/vulkan-pipeline-cache-v1.md)を追加した。同Source比較の`artifacts/renderer-startup/verification-v1/report.json`は5 caseすべてpassed。Cache無効からwarmでRenderer8.390→0.305秒、first Present10.960→2.877秒。破損blobは拒否して再生成し、修復後の別プロセスはRenderer0.278秒／first Present2.832秒だった。通常CLIの既定Cacheも`default-v1`でRenderer0.275秒／first Present2.790秒を確認した。

各runは1920×1080描画／1440×810子窓実Present8回、1920×1080 PNG全bytes一致、通常画像転送0、正常GPU／NT／process handle回収を維持した。driver payloadは約2.60MBで、VRAM使用量や各Pipelineのhit数ではない。Cacheありproducer469／469、consumer23／23・discovery76／76、live／allocation0。Shaderは19 disk hit／Cook0／Slang0／工具検証1回。first PresentはCLI準備を含まない。今回の測定はWindows x64／CoreCLR／RTX 4070 Laptop GPUに限定する。

その後、native Cache作成失敗時の未定義handleを破棄しない防御修正を加え、最終`default-v2`でRenderer0.275秒／first Present2.794秒、同一PNGと正常回収を確認した。5 case比較はこのエラー分岐修正前、修正後は通常既定Cache再起動だけを追加確認した。修正後のCLI準備11.511秒はSource更新のBuildを含むため、変更なしCLI再利用の約0.43秒と区別する。

Shader Cache追加時の`artifacts/build-startup/verification-v2`のCoreCLR／実GPU比較では、アプリ開始からfirst Presentまで従来40.242秒、初回Cache生成29.935秒、Cache再起動12.584秒。各runは1920×1080描画／1440×810子窓実Present8回。再起動は19 disk hit・Cook0・Slang起動0・工具検証1回、CLI製品再利用は約0.43秒だった。固定時刻の3 runのPNGは全bytes一致し、headerでも1920×1080を確認した。正常GPU／NT／process handle回収と通常画像転送0を確認した。この時点のRenderer構築約10秒は内部未分解で、上記の追加計測・短縮へ続く。NativeAOTは今回追加確認していない。

同じShader Cache段階のレビュー修正後`verification-v3`もpassed。既定Cacheを使う通常CLIでfirst Present13.115秒、19 hit／Cook0／Slang0／工具検証1回、各8実Present・従来PNGとの全bytes一致・正常回収を維持した。v2と合わせた再起動は約12.6〜13.1秒で、従来から約67〜69%短縮。この時点のRenderer構築約8.6秒は内部未分解だった。壊れたCache manifestの別PID修復も確認した。これらはdriver Cache追加前の履歴である。

## 確認範囲

Windows x64／CoreCLR／RTX 4070 Laptop GPUで実描画とPNGを確認した。初回の12 Frame限定runは`artifacts/graphics-showcase/preview-v2/scene.json`に記録する。Producer 468生成／468回収、consumer 23生成／23回収、live／allocationとも0。外部NT export・importは各9／9、process handleは1／1回収した。通常Presentの画像readbackとCPU画像転送は0。

その後、空の色と発光強度を調整した。`live-v2`／`live-v3`は実GPU PNGを取得できたがdesktop列挙で表示を確認できず、原因調査のためproducerを停止した。通常Dispose成功とは扱わず、各`window-recovery.txt`へ中断理由を残す。親の明示表示を2回にしても列挙できず、最終Sourceの`live-v4/scene.json`でアプリ自身のVisible／Rect／WindowStation／Desktopを記録した。親子ともVisibleだが、起動先は`WinSta0`内の`CodexSandboxDesktop-*`で、ユーザーのDesktopと異なることを確認した。表示指定だけではこの分離は解消しない。

`live-v4`は1270 Present後に`close.request`による通常終了を確認。最終Sourceでもproducer 468／468、consumer 23／23、live／allocation 0、外部NT各9／9、process handle 1／1を回収した。起動先は`scene.json`の`window`に記録する。通常のユーザーPowerShellでは通常Desktopへ起動する。Agentがサンドボックスから可視デモを開く場合は、同Desktopから起動したとみなさず、通常Desktopへの起動と画面確認を行う。

`desktop-v1`は通常Desktopへ起動し、`WinSta0/Default`を記録した。Computer Useで実ウィンドウと映像を確認し、Spaceで停止、Cで停止中の1080p画像保存を操作した。画像は[実GPU PNG](../artifacts/graphics-showcase/desktop-v1/consumer/aureole-2533.png)。実演時にはユーザー操作用に開いた状態で引き渡し、その後、上記の起動短縮作業の前に通常終了した。この段落は当時の可視実演の記録で、現在の稼働状態を示すものではない。

初回依頼の確認はシーン制作と可視起動に限定した。起動短縮の追加確認は上記に分けて記録する。60FPS計測、NativeAOT／SDK、他Device／Target、Consoleの保存／Reload統合、全旧回帰や正式保存点の受入は追加していない。
