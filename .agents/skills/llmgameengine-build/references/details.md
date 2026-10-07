# 詳細・旧入口

## 前提と初回準備

Windows x64、PowerShell 7、固定.NET SDK 10.0.401／net10.0／C#14。現行版は `global.json`／SDK manifestで確認する。Source checkoutの `sdk setup` はlocked .NETとSlang、Sourceのlockとframework download manifestから依存archiveを準備する。通常Buildでlock更新や工具version変更をしない。準備済みcacheを使った確認と、完全clean machineへの導入を区別する。

配布SDK側は.NET SDKを別途用意する。NativeAOTにはVisual Studio C++ Build Toolsがさらに必要。SDK内feedは固定packageのみなので、新package追加のためにNuGet.Configのclearやmanifest検査を外さない。Sourceの依存不足なら `sdk setup`、配布SDKの欠落／破損なら元の正常な同一SDKを再展開する。別版への変更は明示SDK更新として扱う。

## 詳細指定と旧SDK

以下はSDKの親ディレクトリで実行する。`-OutputDirectory` の相対pathはcaller cwd基準。出力先は毎回未使用の場所にする。

```powershell
pwsh -File ./EngineSdk/new-game.ps1 -Template physics-walk-development -Name MyGame -OutputDirectory ./MyGame
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyGame/MyGame.csproj -Runtime CoreCLR -OutputDirectory ./Products/MyGame-core-01
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyGame/MyGame.csproj -Runtime NativeAOT -OutputDirectory ./Products/MyGame-native-01
```

新入口にも明示指定は残る。固定hostを選ぶ場合は `-Dotnet <dotnet.exe>`、調査時だけ `-BinaryLog <path>` を使う。古いwrapperではRuntimeを正確な `CoreCLR`／`NativeAOT` で指定する。最新wrapperでは大小文字を正規化する。

最新wrapperのhost自動選択はSDKの祖先 `.tools/dotnet/` → `DOTNET_ROOT` → PATHの順。SDKの `global.json` がある場所で `--version` を調べ、10.0.401を使えるhostを選ぶ。旧SDKにこの機能がなければ、Sourceの `.tools/dotnet/dotnet.exe` などを `-Dotnet` で渡す。

通常の独立ゲームはSDKに束縛された生成projectであり、ゲームフォルダ内の無関係なcsprojを選ばない。`game-sdk-manifest.json.binarySdk` がなくengineRoot／ProjectReferenceを持つものはSource SDK。binaryの入口を利用したいという理由だけで原本csprojを書き換えない。

## 調査・更新

- Sourceの配布Buildは `pwsh -File eng/engine.ps1 sdk build --output artifacts/binary-sdk/EngineSdk-v2` と明示できる。指定出力もSource workspace内の新規dirが必要。低水準入口は `eng/export-binary-sdk.ps1`。
- source CLIの `eng/engine.ps1 --help`／`project --help` はCLIを必要時Buildする。配布エンジンDLL全体のBuildではない。Consoleも起動依頼時にのみ開く。
- SDK／ゲーム／NuGetのpathを短く保つ。Windows/MSBuildでは260文字のruntime DLL pathで実失敗を観測している。旧製品を消してretryする代わりに、新しい短い出力先を使う。
- SDK固定hashの拒否はDLL／props／package／toolsのidentity不一致を示す。hashだけ書き換えたり検査を無効化したりしない。SDKとゲームの相対配置を維持して移動すれば、同じSDK版でBuildできる。
- エンジン変更は実Source checkoutで行い、新SDKをexportしてゲームを明示再生成／rebindする。既存のゲーム編集やStateを上書きしない。SDK更新とState移行の範囲を対象ゲームの契約で確認する。
- GPU起動には対応driver／Vulkan loaderとSDKの `shaders/` が必要。ビルドの相談だけでGPU／詳細Physics全回帰を開始しない。

## 保存・清掃

通常Buildで毎回bin／obj／共有NuGet／engine cacheを消すと再利用を失う。日常操作では自動出力を使い、失敗したBuildで旧製品を置き換えない。

清掃を依頼されている場合は、終了した今回の検証cache・不要な古い製品・空ログを対象にする。必要な最新製品、短い結果、未解決の失敗証拠、ユーザーのSource／Stateを残す。再帰削除前に絶対path・workspace境界・reparseを検査する。稼働中や他作業のSDK／cacheは触らない。全logの多重コピーや広い回帰検証はスキル利用の必須工程にしない。
