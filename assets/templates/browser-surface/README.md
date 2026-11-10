# LOD Crossfade / Hysteresis / Light

公開SceneGraph／PrimitiveFactory／RenderSceneBuilderとShader Graphを使う独立ゲームです。
法線マップ・金属度／粗さ・発光、SceneGraphに追従する方向光／Point／Spot、1024²の方向光mapと補間3×3 PCFを、Windows Vulkan／WebGPUの既存GBuffer経路で描画します。

固定SDKの build-game.ps1 -Project <game> -Runtime CoreCLR|NativeAOT|Wasm でBuildします。WASMのみ -EmsdkRoot <fixed-toolchain> が必要です。engine sourceはBuildに含めません。
Windowsは製品へ --window <SDK/shaders> <new-output> [--self-test] を渡します。右ドラッグで視点、WASD／QEで移動、Lで局所照明、KでLOD／高精細固定を切り替え、F10で終了します。
WASMのsiteをSDKのpreview.cjsで公開すると、近景／遠景、影と材質の切替、マウス視点・移動、Host保存／復元、自己検証と解放を試せます。

build-gameはSurfaceRecipe.cs／SceneDemo.csを配布ILへCompileし、ゲーム所有のShader／照明／影／SceneをCookします。配布済みSlangとShader雛形を使い、src／sourcesは読みません。製品のrender/に全世代を保存します。

描画だけ更新する場合は `cook-game.ps1 -Project <game> -OutputDirectory <new-generation>` を使います。公開Plan／Scene JSONの入力は `-AuthoringDirectory <directory>`。Windowsは `--reload <generation>` を指定して起動しRで更新します。Webはsite内のreloads/candidate/へ世代を配置し、「描画を更新」を押します。全hash検査と候補GPU準備に成功した世代を採用し、失敗時は旧版を継続します。カメラとtickはゲームが保持します。

C#コード変更は3Runtimeとも再Buildします。Windowsの描画試遊は終了時のrestart.jsonを `--resume <file>` で読み戻せます。Webは「状態を保存して再起動」でHostの40byte checkpointとカメラを復元します。ゲーム全体・GPU Historyの完全checkpoint、watcher／任意C# methodのlive差し替え、一般透明材質・全Scene対応・安定60FPSは対象外です。

RenderSceneLightでnodeのworldからライトを解決し、RenderSceneLodGroup／RenderSceneLodCrossfadeState.Applyでsphereの3段階（15／25 world距離・hysteresis幅1）を選択します。遠ざかると16／26以上、近づくと14／24未満で切り替えます。全6meshを所有し、同じObject ID／材質でsphereのindexのみ変更します。旧stateless APIも利用できます。

Webの「境界へ・近景から／遠景から」は同じ位置・距離15で形状の保持を比較します。「LOD状態を保存／復元」は選択履歴を個別に保存します。Hostの40byte保存とLOD保存は独立です。公開RenderSceneLodCrossfadeState.Save／Restoreはinstance ID・Object ID・LOD定義を検査し、不正な復元は受理済み履歴を保持します。再利用されたinstance、定義変更、group削除で履歴を更新・破棄します。詳しくは配布sourcesのspec/scene-lod-crossfade-v1.mdを参照してください。

opaque照明は幾何法線を使うreceiver-plane PCF補正を使用します。RenderSceneLodCrossfadeStateは250,000μsの整数時計で、旧Meshと新Meshを補完する8×8画素マスクで入れ替えます。Depth／Object IDは各画素で通常のopaque値を保持します。途中で戻ると同じマスクから反転し、途中の履歴を保存・復元できます。影は重みが大きいMeshを1つだけ使い、50%の同値時は粗い段階を選びます。影の連続crossfadeは別項目です。全Meshは初期所有のままで、遷移時にGPU資源や画像転送を増やしません。旧stateless／hysteresis APIも残ります。自動簡略化・geomorph・streaming、透明／Motion／変形との組合せは別項目です。

日常は CoreCLR の `build-game.ps1 -Project <game> -PreviousCookedDirectory <accepted-generation>` と新製品の撮影。現在の作者宣言・SDK・工具・deviceと旧世代の全hashが一致した場合だけ新世代へ再利用し、違えば新規Cookします。入力不明・破損も黙って採用しません。実行wrapperはゲームの `.cache/pipeline` を明示driver cacheに使います。単独製品実行では製品内 `.cache/pipeline` が既定です。旧出力は上書きせず、各出力には新しいpathを使ってください。

配布時は NativeAOT 発行に加え、そのゲーム固有の完全監査・入力検証・ZIPの再読込／展開／実行確認を行います。日常のBuild／撮影／check結果は配布receiptではありません。既存の配布検証があるゲームでは対象や判定を省略しないでください。
