# G5 Animation SDK v1

2026-10-20。Windows x64のSkeleton／Clip／Mixer／State Machineを通常binary SDKへ接続する。エンジンSourceは配布の参照snapshotとし、生成ゲームのCompileへ含めない。CoreCLR／NativeAOTは同じgame sourceと配布ILを使用する。

|template|schema|serializer|game C#|素材|self-test Present|
|---|---:|---|---:|---|---:|
|scene-skeletal|23|GltfAnimationPlayer|3|CesiumMan|120|
|scene-animation-mixer|24|GltfAnimationMixer|3|Fox|150|
|scene-animation-state|25|GltfAnimationStateMachine|4|Fox|180|

各descriptorはid／SourceFiles／ContentFiles／公開assembly／Shader列・factory／serializer／saveMigrationを固定する。factoryは`SceneGame.Create`、migrationは`engine-g5-<kind>-strict`。scene-window familyの11公開assemblyとoverlay Shaderを参照し、各runtimeの実閉包も配布する。schema1〜22と旧21templateの生成内容は変更しない。

各templateのContentに未改変GLBとREADME／UPSTREAM／ライセンス原文の5fileを同梱し、生成先Contentからゲーム製品のContentへCopy／Publishする。起動時は`AppContext.BaseDirectory`から解決し、checkoutの素材pathを使わない。素材提供元はCesium／Khronos Sample Assets。CesiumManはCC BY4.0とロゴLegal Mark、FoxはモデルCC0／Rigging・Animation・glTF変換CC BY4.0。各Contentの原文を参照する。

```powershell
pwsh -File EngineSdk/new-game.ps1 -Template scene-animation-state -Name MyAnimation
pwsh -File EngineSdk/build-game.ps1 -Project MyAnimation
pwsh -File EngineSdk/build-game.ps1 -Project MyAnimation -Runtime NativeAOT
# CoreCLR: dotnet <product>/MyAnimation.dll <SDK>/shaders <new-run> [--self-test]
# NativeAOT: <product>/MyAnimation.exe <SDK>/shaders <new-run> [--self-test]
```

共通操作は右dragの自由視点・WASD／QEのCamera移動・Shift加速、F5保存／F9再開／F10終了。SkeletalはSpace停止・R再始動・C取消・J Seek、1／2／3が速度0.5／1／2。Mixerは1／2／3がSurvey／Walk／RunのCrossfade、Space停止。Stateは1／2／3でspeed parameter→Idle／Walk／Run、Spaceで単発Dash、P停止、R割込みReset cut。DashはRun Clipの単発再生で、物理的な移動・攻撃判定ではない。

公開契約は[Skin／Clip](gltf-skeletal-animation-v1.md)、[Mixer](gltf-animation-mixer-v1.md)、[State Machine](animation-state-machine-v1.md)。保存はそれぞれの時計・姿勢再生成・state parameter等に限定し、UI／音声／Simulationを含む全game checkpointではない。GPU Skinning、Root Motion／接地solver、階層state／blend tree、非zero割込み、新しい一般材質／Webは別工程。

消費側の確認はcheckout外へmanifest対象のbinary payloadだけをコピーし、src／sourcesなし・新規空NuGet cacheから通常new-game／build-gameを使う。Compileの全pathがgame内、ProjectReference=0、11engine assemblyの解決先がコピーしたSDK内であることを検査する。両runtimeで実Windowの操作／保存再開・近遠／Camera移動・候補失敗時保持・資源回収を確認し、保存binaryと遷移／event列の一致、presentation float／PNGの差は分けて記録する。実行結果はcheckoutの専用進捗へ残す。

自動self-testでは各frameの入力前に保留Window messageを処理し、実foreground／focusを検査して必要なら取得し直す。取得できなければ失敗する。フォーカス喪失時のエンジン側の入力取消は変更せず、手動playでは自動取得しない。
foreground制約がある場合はself-testの対象Windowへの取得中だけWin32入力threadを接続し、finallyで解除する。確認対象以外のWindowの内容を読んだり入力を送ることはない。
