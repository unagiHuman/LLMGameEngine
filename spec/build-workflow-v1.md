2026-10-21：browser-surfaceへ[Scene Light／距離LOD](scene-light-lod-v1.md)を統合。SceneGraphの3種照明・uniform値更新・共通C#のMesh選択を同じ9game source／7DLLから3RuntimeへBuildする。確認と起動は[進捗](../plans/instant-game-light-lod-progress.md)を参照。

2026-10-21：browser-surfaceの通常Buildはゲーム所有C#から自動Cookする。配布先でのCook／明示Reload・C#再Build／保存復元は[公開契約](game-cook-reload-v1.md)を参照。

# エンジンとゲームのビルド操作

G7の `browser-scene`／schema33は、既存Scene Graph／Primitive／Texture・ForwardSceneをCoreCLR／NativeAOTのWindows表示とLLVM WASM／WebGPUへ接続する。`sdk build --browser` で作った SDK から `-Template browser-scene` で生成し、同じ `build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm` を使う。詳しくは[Scene Web SDK契約](browser-scene-sdk-v1.md)。

G7の `browser-host` templateは、同じ生成gameに `-Runtime CoreCLR`／`NativeAOT`／`Wasm` を指定できる。Wasmには外部の固定Emscripten3.1.56を `-EmsdkRoot <path>` で渡す。LLVM packageとengineの3DLL、入力／音声JSはSDK内にあり、gameはengine sourceをCompileしない。`eng/engine.ps1 sdk build --browser` で追加する。詳しくは[Web SDK契約](browser-host-sdk-v1.md)。既存30templateのWASM対応を意味しない。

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

通常の SDK build は、作業中のソース・HEAD・構成・工具・依存と直前の出力全件（部品を含む）の SHA-256 が一致すれば同じパスを返す。同じ checkout の同時実行は拒否する。出力は `artifacts/binary-sdk/EngineSdk-*` に自動採番し、最後に絶対pathを表示する。このdirを配布先で `EngineSdk` として置ける。既存SDKの更新・上書きは行わない。固定の新規出力が必要なら `sdk build --output <path>` を指定する。相対pathはcaller cwd基準で、Source workspace内に限る。

既定は Windows 用。ブラウザの 3 雛形・Wasm、browser-surface を使う SSGI と自然環境の作例も必要なら `pwsh -File eng/engine.ps1 sdk build --browser` を使う。Windows でこれらの作例を動かす場合も同じ。収録状況は `binary-sdk.json` の `browser` で確認できる。

ここで作るのはGravity／Physics／Scene／Scene Windowの対応profile用エンジンIL、生成tool、依存packageと固定Shader。Scene profileは[scene-game template](scene-game-sdk-v1.md)とversion2 default Materialを含み、[scene-window](scene-window-sdk-v1.md)は汎用操作Window／Input／Free Cameraを同梱する。全Engine project／全Targetを一括Build・認証する入口ではない。通常CLIとConsoleのtoolsは、それぞれの起動入口で必要時に自動Buildする。

## SDKだけでゲームを作る

配布先では.NET SDK 10.0.403とPowerShell 7を用意する。SDKとゲームを置く親dirで実行する。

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

G5のClip／Mixer／State Machineは`new-game.ps1 -Template scene-skeletal`／`scene-animation-mixer`／`scene-animation-state`を使用する。モデルとライセンスは生成ゲームのContentへ同梱し、両runtimeの製品から相対的に読む。[使用範囲](scene-g5-sdk-v1.md)／[実行済みSDK](../plans/instant-game-g5-sdk-progress.md)を参照する。

音声付きの独立ゲームには新SDKの`new-game.ps1 -Template scene-audio -Name MyAudio`を使用する。BGM／効果音と日本語UIを含む4game source／11engine assembly、CoreCLR／NativeAOTに対応する。[操作と確認範囲](scene-audio-sdk-v1.md)／[実行済みSDK](../plans/instant-game-audio-sdk-progress.md)を参照する。旧SDKには新templateがないため、既存ゲームのbindingを無検査で書き換えず、新しいSDKから生成する。

G6は `new-game.ps1 -Template scene-navigation-npc`／`scene-combat`／`scene-spawn-wave`／`scene-inventory`／`scene-dialogue`を使い、生成ゲームを固定SDKの`build-game.ps1`でBuildする。NativeAOTは`-Runtime NativeAOT`。入力と保存範囲は[G6 SDK契約](scene-g6-sdk-v1.md)、実行済みSDKと消費側記録は[G6 SDK進捗](../plans/instant-game-g6-sdk-progress.md)を参照する。元の独立DLL例も `pwsh -File eng/play-navigation-npc.ps1` で起動できる。

G6 SDKの確認済み生成製品は `pwsh -File eng/play-g6-sdk.ps1 -Game dialogue` から試遊する。Gameはnavigation-npc／combat／spawn-wave／inventory／dialogue、NativeAOTは`-Runtime NativeAOT`。最終SDK v3のSourceなし・個別10空cache、両runtime各286CPU条件／900Presentと保存／trace116組・PNG49組一致を確認した。Window adapterへ送る自動messageの検査と人の物理device操作は区別する。全GPU frame／60FPSの認証ではない。

G6 Combatの元の独立DLL製品は `pwsh -File eng/play-combat.ps1`（NativeAOTは `-Runtime NativeAOT`）で起動する。入力／製品・CPU／GPU確認・対応範囲は[Combat進捗](../plans/instant-game-combat-progress.md)を参照する。

G6 Spawn／Waveの元の独立DLL製品は `pwsh -File eng/play-spawn-wave.ps1`（NativeAOTは `-Runtime NativeAOT`）で起動する。3Waveの実生成／削除、条件・配置待ち、保存再開、自由Cameraを操作できる。再Buildの入力／製品・両runtimeの確認と制限は[Spawn／Wave進捗](../plans/instant-game-spawn-wave-progress.md)を参照する。

G6 Inventory／Item使用・装備の元の独立DLL製品は `pwsh -File eng/play-inventory.ps1`（NativeAOTは `-Runtime NativeAOT`）で起動する。Potion取得／使用、Chest受け渡し、武器／armorと実HP・Combat、5domain保存再開を操作できる。[Inventory進捗](../plans/instant-game-inventory-progress.md)に入力／製品・両runtimeの確認と制限を記録する。

G6 Dialogue／Choice／分岐・表示の元の独立DLL製品は `pwsh -File eng/play-dialogue.ps1`（NativeAOTは `-Runtime NativeAOT`）で起動する。日本語文字送り、条件付きchoiceのclick／Tab→Enter、報酬と扉の分岐、途中保存再開を操作できる。[Dialogue進捗](../plans/instant-game-dialogue-progress.md)に入力／製品・両runtimeの確認と制限を記録する。

G7の共通Hostは新SDKの `new-game.ps1 -Template scene-host -Name MyHost` を使う。通常の `build-game.ps1` と `-Runtime NativeAOT` の両方に対応し、3game sourceから固定更新・入力batch・保存復帰を試せる。[契約](scene-host-sdk-v1.md)／[進捗](../plans/instant-game-host-sdk-progress.md)。
