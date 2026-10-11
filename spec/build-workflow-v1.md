# エンジンとゲームのビルド操作

人が通常覚える入口を「SDK準備／SDK Build」「ゲーム生成」「ゲームBuild」にまとめる。低水準のcache、MSBuild、manifest検査は既存の仕組みで維持する。

制作PlanのTarget対応を先に調べる入口は `pwsh -File eng/engine.ps1 render check --plan <common-plan.json> --target <target>`。Shader Cook／GPU／publishを起動せず診断を返す。入力は未Cookの共通Planで、対応範囲とC#例は[共通制作APIとTarget事前チェック](render-authoring-target-check-v1.md)へ。Windows CoreCLR／Vulkanの通常Buildは引き続き以下の入口を使う。

Compute／生成Geometry／Historyの共通Planは `pwsh -File eng/engine.ps1 render example-resources --output <new.json>` で最小例を作り、同じ `render check` へ渡せる。[未Cook Resource制作契約](render-authoring-resources-v1.md)にC# APIと保存範囲をまとめる。Targetチェックの成功はそのゲームのpublish完了や実機認証ではない。

共通PlanとC# SceneをWebGPUへ出す入口は `render example-webgpu --output <new-input-directory>` と `render publish --plan <plan.json> --scene <scene.json> --target webgpu --output <new-site-directory>`。事前チェックは `render check --plan <plan.json> --scene <scene.json> --target webgpu --profile render-authoring-webgpu-v1`。[共通Scene／Material／Texture](render-authoring-scene-v1.md)と[対応範囲](webgpu-render-authoring-v1.md)を確認する。こちらは描画PlanとSceneの静的サイトで、下記GravityGateのGameplay NativeAOT公開とは別入口。

## Source checkoutでエンジンDLLを作る

PowerShell 7を使い、対象のcheckoutを作業ディレクトリにする。

```powershell
# 初回だけ。固定工具・packageを準備する
pwsh -File eng/engine.ps1 sdk setup

# エンジンDLLと配布SDKを作る
pwsh -File eng/engine.ps1 sdk build
```

エンジン変更がなければ受理済み製品を再利用する。出力は `artifacts/binary-sdk/EngineSdk-*` に自動採番し、最後に絶対pathを表示する。このdirを配布先で `EngineSdk` として置ける。既存SDKの更新・上書きは行わない。固定の新規出力が必要なら `sdk build --output <path>` を指定する。相対pathはcaller cwd基準で、Source workspace内に限る。

ここで作るのはGravity／Physicsの対応profile用エンジンIL、生成tool、依存packageと固定Shader。全Engine project／全Targetを一括Build・認証する入口ではない。通常CLIとConsoleのtoolsは、それぞれの起動入口で必要時に自動Buildする。

## SDKだけでゲームを作る

配布先では.NET SDK 10.0.401とPowerShell 7を用意する。SDKとゲームを置く親dirで実行する。

生成／Buildのwrapperは、SDKから上の `.tools/dotnet/`、`DOTNET_ROOT`、PATHの順に固定.NETを探す。Source内で使う場合は `sdk setup` が用意したhostを自動で使うので、普段のPATHに別versionしかなくても指定不要。配布先でも固定versionが必要で、wrapper自体はインストールしない。明示選択は `-Dotnet <dotnet.exe>`。

```powershell
pwsh -File ./EngineSdk/new-game.ps1 -Name MyGame
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyGame
```

生成は `gravity-gate-development`、BuildはCoreCLRが既定。Physicsの制作なら `new-game.ps1 -Template physics-walk-development -Name MyGame` のように選ぶ。既存の同名ゲームは拒否し、上書きしない。

ゲーム内からはproject指定も不要。

```powershell
Set-Location -LiteralPath ./MyGame
pwsh -File ../EngineSdk/build-game.ps1
pwsh -File ../EngineSdk/build-game.ps1 -Runtime NativeAOT
```

NativeAOTにはVisual Studio C++工具が必要。ゲームは配布engine ILを参照するが、最終の全体ILC／linkは行う。Runtimeの大小文字は正規化する。

ゲームのmanifestが示すcsprojを選び、製品を兄弟の `.build/MyGame/<Runtime>-*` へ自動採番する。Buildが成功すると製品の絶対pathを最後に表示する。同じコマンドを繰り返しても旧製品を残す。`-Project <csproj>`、`-OutputDirectory <new-path>`、`-Dotnet <host>`、`-BinaryLog <path>` の詳細指定も使える。

旧配布SDKは省略形に対応しない場合がある。固定manifestを壊してscriptだけ更新せず、旧wrapperへ明示project／新規outputを渡すか、新SDKへの更新を明示的に行う。

## Consoleを使うSource SDK

```powershell
pwsh -File eng/engine.ps1 project create --name MyGame --path games/MyGame
pwsh -File eng/engine.ps1 project open --path games/MyGame
```

Source checkoutを記録する別経路で、必要な工具／ゲームの準備とConsole内のBuild／Reloadを使う。binary SDKのConsole接続は未実施。独立ゲームをこの入口へ混ぜない。

## WebGPUへの公開

初期対応はGravityGate。Windowsの通常入口を使い続け、Web公開時だけTargetを指定する。

```powershell
pwsh -File eng/engine.ps1 webgpu setup
pwsh -File eng/engine.ps1 project publish --path src/Samples.GravityGate --target webgpu
pwsh -File eng/engine.ps1 webgpu sdk build
```

初回setupは固定NativeAOT-LLVM用Emscriptenをcheckoutに用意する。publishは新しいHTML／JS／WASM／WGSL／Contentの配信directoryを表示する。SDKは3つのエンジンIL DLLを参照する独立ゲームの生成／公開wrapperとAI参照Sourceを持つ。初期profile、実験版Runtime、preview、Slang APIと未対応機能は[Browser契約](webgpu-browser-profile-v1.md)を確認する。Windows NativeAOTをBrowserへ変換する経路ではない。

初回準備のdownload、固定version、配布境界、SDK更新・AI参照sourceは[バイナリSDK契約](binary-game-sdk-v1.md)を参照する。通常Buildに全回帰suiteを要求しない。スキルは[llmgameengine-build](../.agents/skills/llmgameengine-build/SKILL.md)、実際の確認範囲は[進捗](../plans/build-interface-progress.md)に記録する。
