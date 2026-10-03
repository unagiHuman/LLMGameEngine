# C# LLM-first Game Engine

独立したC#ゲームエンジンの開発リポジトリ。Windowsを基点に、固定小数点、Vulkan描画/Compute、正規Scene入力、ECS、CLI、Win32 GameView、Component生成とRuntime限定編集を実装している。他Platformを意識し、未実行Targetは未検証とする。
W11では橋・扉・障害物の小型3Dコース、固定入力の失敗→Scene変更→成功→復元、perspective/depth付きGameViewを追加した。[W11の進捗と起動](plans/w11-progress.md)を参照する。旧1軸proxyも維持。一般接触物理とMobile Hostは未実装。
W12〜W20ではRepository検索/Roslyn/Context/MCP、Telemetry、限定glTF cook、別Runnerの診断Console、Checkpoint/Replay差分を追加した。[実行証拠と残課題](plans/w12-w20-progress.md)を参照する。検索性能とlog負荷、G2の未測定指標は機能受入と分ける。
W21〜W28では限定HostのData/Undo/FieldId移行、CoreCLR method/collectible ALC、実CoreCLR/NativeAOT再起動、GPU Mesh/Texture/Shaderの交換・Fence回収を追加した。Source `4f2dfd4`のfresh clone両Runtime/実GPU・同SourceのGitHub CPU CIで100cycle受入、独立監査と証拠ZIP保存を確認した。[進捗と残課題](plans/w21-w28-progress.md)と[使用範囲](spec/reload-alpha.md)を参照する。単一実行Threadの限定Reload Alphaで、一般World Snapshot・可視操作・他Targetの認証は後続。
P6 W65〜W76では、Graph・opaque PBR・shadow・CPU skin・実instancing、Asset cache、Input/UI/audio、Scene/Prefab/保存移行、固定Stateの公開APIテンプレート、画像比較候補、Inspectorを追加した。独立した小型ゲームGravity Gateは、新しい1球対floor/static AABBのQ32.32物理を使う。Source `7cb0996` のfresh clone両Runtime/実GPU/ゲーム/配布版と[同Source CPU CI](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36881989751)が成功した。[進捗・起動・検証範囲](plans/p6-progress.md)を参照する。W29〜W64の汎用Physics/G5、Metal/Mobile/XR/G6、全Target G7は未認証。

追加の開発Console・Reload統合はSource `03c3186` でGravity Gateと公開SDK v2生成ゲームへ接続し、Windows両Runtimeのfresh clone・実GPUと[同Source CPU CI](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36928867563)で主要経路を確認した。Play/Pause/Step/Reset、Data/Undo、Asset更新、CoreCLR method更新、NativeAOT再ビルド/全State復元を利用できる。[起動手順・結果・制約](plans/p6-development-progress.md)を参照する。追加の保存監査・再梱包はユーザー指示で後回しとし、通常開発は変更範囲の検証後に次へ進む。

通常再生は[軽量プレビュー](spec/development-preview.md)でGameStateとColorを転送し、GPU readbackもColorだけを取得する。返信のblock読み取り、画像のバイナリ転送、描画準備のstatic cacheを使い、完全Snapshot/診断情報は操作時に取得する。履歴増加後の完全返信は重複canonicalだけを省いて4MiBのwire上限を維持する。Windowsの短い記録入力では約59〜63 WM_PAINT/秒、5秒warmup＋55秒の継続観測では約64 TPS・約58〜59 WM_PAINT/秒。長時間60回/秒の目標は未達、物理モニターPresent性能とさらに長いセッションは未検証。[主要経路・GC/メモリ・条件](plans/p6-development-progress.md)を参照。日常確認は`eng/verify-preview-performance.ps1 -Gpu -SdkV2`。

録画入力のprivate Tape hashを再利用し、通常previewは軽量候補とTick履歴だけを蓄積して、完全Snapshotをstrict操作時に組み立てる。両Runtime/SDK v2 CoreCLRの主要経路を確認し、55秒のゲーム側累積allocationは前回比約75〜76%減。表示は約59.4〜59.7 WM_PAINT/秒で60目標は未達。[結果・GC負荷・残課題](plans/p6-development-progress.md)を参照。今回の確認は`eng/verify-preview-state.ps1 -Gpu -SdkV2`。
Consoleのメタデータ出力とprivate画像バッファの再利用も追加した。両Runtime/SDK v2 CoreCLRの主要経路を確認し、55秒のConsole累積allocationは前回比約85%減、Runner約59〜60%減。平均61.9〜62.7 WM_PAINT/秒、全5秒窓60以上はSample CoreCLRだけで、NativeAOT/SDKの安定60回/秒・物理Presentは未認証。[結果・条件](plans/p6-development-progress.md)を参照。日常確認は`eng/verify-preview-buffers.ps1 -Gpu -SdkV2`。

ログ出力も改善した。Preview原本を3本の追記ログへまとめ、Telemetryの数値を内部で保持し、旧Runnerの履歴は返信前に差分commitを保存する。両Runtime/SDK生成ゲームの主要経路、実Kill復元を確認済み。約1分のPreviewログファイルは前回約1.1万から3本へ削減し、全行を保持する。CoreCLRのlog負荷5%目標と安定60表示は未達を保持。[結果・条件・確認コマンド](plans/log-output-progress.md)を参照。

追加で、旧Diagnostics返信をTelemetryのprivate ringから直接UTF-8出力し、Consoleの要求JSON+LFも非同期送信の完了まで保持する領域へ再利用した。両Runtime CPUとSample両Runtime/SDK v2 CoreCLRの短い実GPU主要経路を確認済み。限定したencoding部品の一時確保削減であり、全engineのzero allocationやW20の5%/安定60達成とは区別する。[結果・日常確認](plans/log-output-progress.md)を参照。

## 参照入口

可変解像度・HDR・Bloom・色調整・FXAA・実学習済みFSRCNN x2のopt-in描画API/CLIも追加した。Windows両Runtimeで各132検査と実GPU主要経路に成功。Neuralは今回の画像で通常拡大より画質/時間が不利なため選択式。既存Consoleの既定描画へはまだ接続していない。[起動・結果・制限](plans/render-pipeline-progress.md)を参照。

- [計画書](plans/README.md)
- [現在の週・次の作業](plans/current-week.md)
- [描画パイプライン・Neuralの起動と進捗](plans/render-pipeline-progress.md)
- [Day 1の結果と残課題](plans/day1-report.md)
- [W1の追加作業](plans/w1-progress.md)
- [W2の数値試作と検証](plans/w2-progress.md)
- [W3の描画・Reload成立性と検証](plans/w3-progress.md)
- [W3の試作仕様](spec/rendering-reload-prototype.md)
- [W3の技術判断](adr/0003-w3-vulkan-and-reload-feasibility.md)
- [W4以降のWindows核の進捗](plans/windows-foundation-progress.md)
- [Windows核の受入条件](spec/windows-foundation-acceptance.md)
- [W11の3Dコース・Scenario・起動](plans/w11-progress.md)
- [W11の試験前受入](spec/w11-course-acceptance.md)
- [W12〜W20の検索・診断Alphaの進捗](plans/w12-w20-progress.md)
- [W12〜W20の試験前受入](spec/w12-w20-windows-acceptance.md)
- [Repositoryと診断Alphaの使用範囲](spec/repository-diagnostics.md)
- [W21〜W28 Reload Alphaの進捗](plans/w21-w28-progress.md)
- [Reload Alphaの事前受入](spec/w21-w28-windows-acceptance.md)
- [Reload Alphaの公開経路・使用範囲](spec/reload-alpha.md)
- [P6の制作基盤・Gravity Gate・実行証拠](plans/p6-progress.md)
- [新ゲームの開発Console・Reload統合](plans/p6-development-progress.md)
- [P6の事前受入](spec/p6-windows-acceptance.md)
- [Windows初期使用範囲とG0の未検証](adr/0004-windows-foundation-selection.md)
- [数値候補の契約・試験基準](spec/numeric-prototype.md)
- [数値候補の採否記録](adr/0002-w2-fixed-point-candidate.md)
- [v1要件](spec/requirements.md)
- [Platformの目標と実測状態](spec/platform-matrix.md)
- [依存候補と未検証項目](spec/dependency-candidates.md)
- [証拠の保存運用](spec/evidence-policy.md)
- [SDK・Windows SDKの採用理由](adr/0001-day1-dotnet-and-windows-toolchain.md)

## Windowsでの再現手順

新規ゲームの作成と既存ゲームのオープンはエンジンCLIから行える。

```powershell
pwsh -File .\eng\engine.ps1 project create --name MyGame --path .\games\MyGame
pwsh -File .\eng\engine.ps1 project open --path .\games\MyGame
```

Windows x64の開発SDK v2テンプレートを生成し、オープンすると開発Consoleを起動する。フォルダ・`engine-project.json`・`.csproj`で選択でき、CLI終了後もConsoleは動作する。Runtimeの選択、初回lock、制約は[プロジェクトCLI](spec/project-cli.md)を参照する。

PowerShell 7以上、Visual StudioのC++ x64 tools、公式NuGetへの接続が必要。
プロジェクトルートで実行する。

```powershell
pwsh -File .\eng\bootstrap.ps1
pwsh -File .\eng\bootstrap-shaders.ps1
pwsh -File .\eng\verify.ps1 -Gpu
```

`bootstrap.ps1`は固定した.NET SDKを`.tools/dotnet`へダウンロードし、Microsoftのリリース情報にあるSHA512を確認して展開する。
既存のシステムSDKやPATHは変更しない。
`verify.ps1`はlocked restore、CoreCLR/NativeAOT起動、各3155数値検査とraw一致、Shader/Component再生成、CoreCLRメソッド更新、Scene/ECS/保存Transaction/Runtime編集、W11の固定入力3Dコース・合法変更・復元を確認する。`-Gpu`で実GPU三角形/Shader交換、Compute、実Win32操作とGameView画像・State、3D perspective/depth対照を検証する。GPU不在のCIではGPU/UI操作を省略し、未検証と記録する。
W20までのRepository/Roslyn/Context/MCP、Telemetry、glTF cook、Checkpoint/Replay差分も全体検証へ含める。`-Gpu`では別Runnerの画像・Stateと実Kill後のConsole保持を確認する。検索p95とlog負荷を別欄で測定し、G2の未取得指標はnull理由を残す。
W28までの限定Host Data/Undo/schema/method/ALC/実再起動も含む。`-Gpu`で各RuntimeのMesh/Texture/Shader各100交換、invalid候補と実compiler失敗の旧画像保持、Fence/資源ledger/Dispose0を測る。CoreCLR/AOT二つの実処理Buildを保存し、100再起動では事前Buildを交互に使う。
P6の両Runtime CPU/新プロセス保存復元・v1移行・別game生成/Build・NativeAOT配布版起動も含む。`-Gpu`はP6の実Vulkan Color/Depth/ObjectId/PNG・影・skin・instancing・32性能sample、Win32ゲームUI/PCM/Inspector、live保存の別PID復元、配布版の既定Shader起動を追加する。比較はcandidateのまま行い、承認baselineの更新は行わない。
NativeAOT用のWindows SDKは復元専用projectに分離し、EngineのRuntime依存に加えない。

Shader compilerは公式Slang 2026.19をworkspaceへ取得しarchive SHA256を固定する。実binとarchiveのbyte一致もbuild時に確認する。システムのcompiler/PATHを変更しない。
結果は毎回、新しい`artifacts/windows-foundation/run-<UTC時刻>/`に保存する。同じ証拠フォルダは再利用しない。W1〜W3の証拠は旧パスで保持する。
`report.json`に実行コマンド、終了結果、起動metadata、ソースと生成物のSHA256を記録する。
Commitが無い場合、sourceRevisionはnullと理由を記録する。

NuGet依存を意図的に変更する際だけ`-UpdateLocks`を指定し、lock差分と変更理由をレビューする。
通常の確認とCIはlock更新を行わない。

ソースをCommit済みで、作業ツリーがcleanな場合は、同じPC上の新規cloneでも確認できる。

```powershell
pwsh -File .\eng\verify-clean.ps1 -Gpu
```

この確認では保存済みCommitをGit bundleへまとめてからcloneし、NuGetのpackages/HTTP/scratch/plugins cacheとbuild生成物を引き継がない。既存の公式SDK ZIPがある場合はコピーし、SHA512を再検証して新しいSDKとして展開する。
Slang archiveも固定hashを再確認して新しく展開する。証拠は`artifacts/windows-foundation/clean-<UTC時刻>/`。同じPCのOS/native toolchainを利用するため、別PCやhosted CIの検証とは分ける。W4〜W10の保存Source `3e2f836`で実GPUを含む拡張版の新規clone再現を確認済み。詳細は[Windows核の進捗](plans/windows-foundation-progress.md)。
W11の保存Source `e1b2230`も新規clone・実GPU・GitHub CPU CIで確認済み。固定入力は初期FALL Tick17、橋と扉の変更後SUCCESS Tick55、復元後は初期の全State一致。[起動手順と証拠](plans/w11-progress.md)を参照する。
W20の保存Source `bae20ca`も新規clone・両Runtime・実GPU・[CPU CI](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36840309154)で先行受入。検索87/診断82統合検査成功、検索p95は目標達成、log負荷≤5%とG2の未測定指標は残る。[診断Consoleの起動と証拠](plans/w12-w20-progress.md)を参照する。

数値試験はBuild済みRunnerに`--numeric-probe tests/numerics/vectors-q32.32-v1.json`を渡して実行する。rawはJSON文字列で保存する。ARM64比較と正式な数値形式の採否は後続作業。

## 現在の構成

|パス|役割|
|---|---|
|`src/Engine.Core`|C#起動入口、Q32.32と1軸運動のW2 prototype|
|`src/Engine.Runner`|CoreCLR/NativeAOTのHostと数値検証CLI|
|`src/Engine.Rendering.Vulkan`|W3のVulkan offscreen三角形、Windows system loader、GPU readback|
|`src/Engine.Rendering.Probe`|Shader交換/拒否・実画像の検証CLI、CoreCLR/NativeAOT|
|`src/Engine.Reload.Probe`|固定SDK Roslynのdelta生成・CoreCLR method更新。AOT更新は対象外|
|`src/Engine.Contracts` / `src/Engine.Authoring`|stable UUID、bounded JSONC検証、readonly IR/compile map、正規化|
|`src/Engine.Foundation.Probe`|凍結したScene入力とECSの受入を両Runtimeで確認|
|`src/Engine.Simulation`|1軸固定Tick、World内generation handle、型別Storage/Deferred、Headless replay|
|`src/Engine.Commands` / `src/Engine.Cli`|保存Scene共通Handler、JSON CLI、single-file patch transaction|
|`src/Engine.DebugConsole`|Win32 Hierarchy/Inspector/GameView、Runtime編集、Stateと実GPU画像のCapture|
|`src/Engine.Generators`|固定SDK RoslynによるComponent定義の限定解析・serializer/schema/registry/source map生成|
|`src/Engine.Course`|W11別形式の3D box course、固定入力、限定kinematic判定、共通patch/restore/session|
|`eng/verify-course.ps1` / `eng/open-course.ps1`|W11のheadless/実GPU/Win32受入と、検証済みBuildの可視起動|
|`src/Engine.Repository` / `src/Engine.Repository.Indexer`|共通query APIと固定SDK CoreCLR Roslyn cooker、再構築可能なIndex|
|`src/Engine.Diagnostics` / `src/Engine.Diagnostics.Runner`|Telemetry/glTF cook/FrameBundle/Replay/差分と別processのSimulation/GPU Host|
|`src/Engine.Reload` / `src/Engine.Reload.CoreClr` / `src/Engine.Reload.Runner`|単一Thread所有のraw Host/Data/schema/Snapshot、固定Roslyn method/ALC、actual CoreCLR/AOT復元Runner|
|`src/Engine.Reload.AssetProbe` / `src/Engine.Rendering.Vulkan/HotAssetRenderer.cs`|Mesh/Texture/Shaderの実交換・Fence回収・fullRGBAと種類別資源計測|
|`eng/verify-reload.ps1` / `eng/verify-reload-restart.ps1`|凍結100cycle、同一PIDのmethod更新、actual別process/Build/Snapshot/branchの受入|
|`src/Engine.Rendering` / `src/Engine.Rendering.Vulkan/Forward*`|公開Graph/PBR/CPU skin/extraction/VisualBaselineと別Vulkan forward backend|
|`src/Engine.Gameplay` / `src/Engine.Gameplay.Windows`|1sphere固定物理・Scene/Prefab・Input/Save/cacheとWin32/XInput/touch/waveOut adapter|
|`src/Samples.GravityGate` / `assets/templates/gravity-gate`|公開APIだけを使う小型パズルと静的登録・固定State schemaのSDKテンプレート|
|`eng/verify-p6.ps1` / `eng/pack-p6-game.ps1`|P6単独受入とNativeAOT Windows配布候補の作成|
|`eng/verify-repository.ps1` / `eng/verify-diagnostics.ps1` / `eng/open-diagnostics.ps1`|検索・診断の凍結受入と、検証済みBuildからの可視起動|
|`assets/shaders/w3`|ソースから再現ビルドするW3 canary Shader|
|`assets/shaders/w4`|StorageBuffer linear Compute canary|
|`assets/shaders/w8`|Scene proxy描画のShader|
|`assets/shaders/w11`|perspective/depth付き3D cube描画のShader|
|`assets/shaders/w22`|固定XY/UV meshとsampled textureのHot Reload用Shader|
|`eng/verify-w3.ps1`|主verifyから呼ぶW3検証、GPUは明示switch|
|`eng/verify-foundation.ps1`|主verifyから呼ぶScene/ECS/CLI検証|
|`eng/build-components.ps1` / `eng/verify-gameview.ps1`|Component再生成・境界入力、Win32/GPU/Runtime分離の検証|
|`eng/shader-toolchain.json`|Slang配布物/target/profile/hashのlock|
|`third_party`|固定取得元/配布物から保持したlicense/notices|
|`tests/numerics`|凍結したgolden・固定seed・motionのfixture|
|`eng/compare-numeric.ps1`|数値reportのpayload/hashを照合|
|`eng/WindowsSdk`|リンク用Windows SDKを取得する復元専用project。build/配布しない|
|`eng/dependencies.json`|SDK取得元、SHA512、Toolchain観測、ライセンス情報|
|`global.json`|SDK `10.0.401`を固定|
|`packages.lock.json`（各project）|NuGet解決版とcontent hash|
|`.github/workflows/windows-core.yml`|同じ検証スクリプトを実行し、証拠を保存するCI設定|

W1保存点`2df6116`の同一PC再現と、W1 hosted CIの起動証拠は[W1報告](plans/w1-progress.md)に保持。W2は[GitHubリポジトリ](https://github.com/unagiHuman/LLMGameEngine)へpush済み。[CI run 36799122436](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36799122436)でCommit `0826bab`の各Runtime3155検査、source23件・生成物16件のhash一致、ローカルとのraw全文一致を確認した。詳細は[W2進捗](plans/w2-progress.md)。
`.tools`、`.cache`、`artifacts`、`bin`、`obj`はGit管理対象外。CI証拠はGitHubで14日保存し、取得したlog/report/BuildのZIPとSHA256もローカル保存。リモート証拠の長期保管は未整備。
指定リポジトリにあった[MIT License](LICENSE)を既存履歴ごと保持する。SDKや外部依存のライセンスとは分けて扱う。

W3はCommit `4131fa4`でWindows最小受入を完了。[CI run 36802347851](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36802347851)も成功した。実GPU描画はローカルのCoreCLR/AOT各17検査と実PNG/rawで確認し、hosted CIはGPU未検証。既存Shader資産は未提供で移行未検証。証拠は[W3進捗](plans/w3-progress.md)へまとめる。
