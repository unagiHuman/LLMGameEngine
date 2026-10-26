---
name: llmgameengine-build
description: "LLMGameEngineのエンジンDLL・配布SDK・ゲーム単体をビルドし、初回準備やConsole開発の入口を案内する。エンジンとゲームのビルド方法、SDK生成、CoreCLR／NativeAOTの選択、WebGPU公開、ビルド失敗の調査で使う。Unity Editorのビルドや物理・GPUの全回帰検証には使わない。"
---

# LLMGameEngineのビルド

## 実行先と目的を選ぶ

ユーザー指定のcheckout／ゲームを優先する。指定がなければ現在のcheckoutと `git worktree list --porcelain` から対象実装を確認する。別作業中のbranchを切り替えない。初期実装の探索候補は `codex/binary-game-sdk`／`artifacts/worktrees/build-speed`（2026-10-07）であり、固定の実行先ではない。

Source checkoutでは `plans/README.md` と `spec/build-workflow-v1.md`、SDKのexport／更新ではさらに `spec/binary-game-sdk-v1.md` を読む。対応する `eng/sdk.ps1` がないcheckoutへ新しいコマンドを渡さない。説明・スキル編集だけの依頼ではBuildやアプリ起動を始めない。

|目的|入口|
|---|---|
|配布用エンジンDLLとSDKを作る／エンジン変更を反映する|Source checkoutで `eng/engine.ps1 sdk build`|
|エンジンソースに依存せずゲームだけBuildする|ゲームに固定されたSDKの `build-game.ps1`|
|既存のSource SDK／SampleをConsoleで開発する|Source checkoutの `eng/engine.ps1 project open`|

普段のゲーム変更はゲームだけをBuildする。CoreCLRを既定とし、NativeAOTはユーザーの指定や配布目的に応じて選ぶ。明示NativeAOTをCoreCLRへ置き換えない。ソリューション全体や `verify.ps1`／`build-components.ps1` を通常Buildの代わりに使わない。

## エンジンDLL・SDKのBuild

確認したSource checkoutを作業ディレクトリにして実行する。

```powershell
# 初回、または固定工具・依存packageが足りない場合だけ
pwsh -File eng/engine.ps1 sdk setup

# 配布用エンジンDLLのCompile／再利用とSDK出力
pwsh -File eng/engine.ps1 sdk build
```

`setup` は固定.NET／Shader compiler／packageを準備し、必要ならdownloadする。Visual Studio C++工具やGPU driverのインストールは行わない。`build` はGravity／Physicsの対応profileを用意し、新しい `artifacts/binary-sdk/EngineSdk-*` の絶対pathを最後に表示する。エンジンの全project・全Targetの受入を意味しない。作ったSDK pathを後続の生成に使い、既存ゲームのSDKを無断更新しない。

## 独立ゲームの生成・Build

既存ゲームでは `game-sdk-manifest.json.binarySdk.sdkRoot` をゲームからの相対pathとして解決し、そのSDKを使う。ユーザー指定のSDKがあれば一致を確認する。新規生成を頼まれたときだけ `new-game.ps1` を使う。

```powershell
# EngineSdkとゲームを置く親ディレクトリで実行。実際のSDK名に置き換える
pwsh -File ./EngineSdk/new-game.ps1 -Name MyGame
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyGame

# ゲーム内ではProjectの指定も省略できる
Set-Location -LiteralPath ./MyGame
pwsh -File ../EngineSdk/build-game.ps1
pwsh -File ../EngineSdk/build-game.ps1 -Runtime NativeAOT
```

必要なコマンドだけを実行する。生成の既定は `game-skeleton`（`GameRules.cs` だけを編集、任意 `-Physics`）、Buildの既定はCoreCLR。Physicsなどを指定されたらSDKの `templates/`／manifestで対応を確認し、`-Template` で選ぶ。ゲームを新規作成するために既存の同名フォルダを消さない。

wrapperはSDKの祖先 `.tools/dotnet/`、`DOTNET_ROOT`、PATHから固定.NET 10.0.401を選ぶ。Source内なら `sdk setup` のhostを利用する。見つからなければ固定versionを用意するか `-Dotnet <dotnet.exe>` で指定する。配布wrapperはdownloadしない。

BuildはmanifestのgameNameからcsprojを選び、新しい兄弟の `.build/<gameName>/<Runtime>-*` へ出力する。最後の絶対pathとexit codeから成功を確認する。繰り返しても旧製品を上書きしない。旧SDKのwrapperは引数省略に対応しない場合がある。既存SDKのscriptのparamを確認し、必要なら[詳細・旧入口](references/details.md)の明示指定を使う。新wrapperだけを既存SDKへコピーして固定manifestを壊さない。

## Console開発と結果の扱い

Source SDK／Sampleを開く依頼には、対応checkoutで `pwsh -File eng/engine.ps1 project open --path <既存ゲーム>` を使う。この経路は工具とゲームを必要時に準備し、Console内のBuild／Reloadへ接続する。binary SDKのConsole接続は未実施なので、独立ゲームをこの入口へ流さない。

配布DLLが実装で、SDKの `sources/` はAI／人間向けの対応snapshot。参照sourceの編集はDLLに反映されない。NativeAOTもエンジンのC# Compileを省くが、ゲームとengine ILの全体ILC／linkは残る。

完了時は実行先、Runtime、実際のBuild結果、製品／SDKの絶対pathを短く伝える。Build成功をCPU／GPU／Consoleの動作認証と呼ばない。障害、前提不足、旧SDK、更新、ログ整理が関係する場合だけ[詳細](references/details.md)を読む。
## WebGPU公開とBrowser SDK

Web公開を指定された場合、既存Live source／共通描画gameには `spec/webgpu-render-game-v1.md`、GravityGateには `spec/webgpu-browser-profile-v1.md` を読む。Windows CoreCLR／Vulkanの普段の入口は維持する。

```powershell
pwsh -File eng/engine.ps1 webgpu setup
pwsh -File eng/engine.ps1 project publish --path src/Samples.GravityGate --target webgpu
pwsh -File eng/engine.ps1 webgpu sdk build
```

`setup` は初回工具の準備、`publish` は新しい静的site、`sdk build` は独立Browser SDKを生成する。成功時に表示した絶対pathを使う。Slang CLIはfallbackで、既存C++工具からAPI bridgeを作る任意入口は `webgpu shader-setup`。無変更ShaderはTarget別cacheを再利用する。

既存Live sourceを使う場合は、作者のmanifest／presetを固定して `render export-source --manifest <live.json> --configuration <owned-values.json> --output <new-declarations>` → `render publish --plan <declarations>/plan.json --scene <declarations>/scene.json --target webgpu --output <new-site>` → `webgpu sdk build --render-publication <site> --output <new-sdk>` の順に進める。Source exporterは元のComposeをcompilerなしで実行して共通Planを生成し、同じ作者C#の静的factoryと更新経路をSDKへ渡す。未対応宣言を削って通さない。

Browser SDKでは `new-game.ps1 -Path <new-game>` → `build-game.ps1 -Project <game> -EmsdkRoot <fixed-emsdk>` を使う。engine ILの固定依存closureを参照し、`sources/` はAI参照だけに使う。作者の `RuntimeSources/` はgameとしてコンパイルする。配布wrapperは工具をdownloadしない。固定.NET10.0.401とEmscripten3.1.56が必要。

Runtimeは実験版NativeAOT-LLVMで、Mono WASM AOTに読み替えない。共通profileはCompute／Geometry／Material Field／Shadow／Layer／History／Motionを明示宣言して検査する。固定topologyのCPU Mesh更新は32byte頂点streamと不変index SHA256を使い、描画成功後だけ旧形状を進める。任意Console game／全Targetの自動変換を意味しない。`BoundedComposition` のWebGPU owner上限2GiBは既存256MiB profileとは別であり、実必要容量のpreflight報告とdevice上限を確認する。Nodeの実WASM、WGSL生成、実Browser描画を区別し、Browser検証を頼まれたときは専用Browser操作を使う。公開Hostへはsite全体をHTTPS配信する。buildの指示だけで外部へdeployしない。
