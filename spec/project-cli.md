# プロジェクトの作成とオープン

2026-10-05追加: Gravity Gate／SDK v2の`--pipeline`は公開Deferredのowned DPV5／Plan10を同じVisual Assetとして扱い、`--gpu-game-view`で固定1920×1080の共有表示へ接続する。[統合契約・公開C#制作／起動例](development-deferred-pipeline-v1.md)と[Console／Reload確認範囲](../plans/development-deferred-pipeline-progress.md)を参照。完全診断は保存extent16〜256の別Renderer、GPU Historyはcold復元、consumer子窓Resizeは固定producer extentと区別する。今回の確認は専用Console probeによるAsset Reload／同一codeのRunner再起動で、変更C# codeのReloadやCLI全経路の追加受入ではない。

2026-10-04追加: `project create --template PhysicsWalkDevelopment`は一般ECS・Console/ReloadのSDK v4を生成する。`project open --path <SDK-v4>`は可視Consoleへ接続し、`--runtime CoreCLR|NativeAOT`でゲームRuntime、`--save <DEVHOST1>`で完全保存から開始する。Sampleは`project open --path src/Samples.PhysicsWalk/Samples.PhysicsWalk.csproj --console`。旧PhysicsWalk SDK v3は専用Windowを維持する。[接続契約](physics-ecs-development-v1.md)と[起動・検証](../plans/physics-ecs-development-progress.md)を参照。

2026-10-04追加: `--pipeline`はHistory付きDPV2も受け付ける。Plan宣言をVisualへ所有保存し、別Runnerは初期値からcold再蓄積する。`--gpu-game-view`と併用できる。[History契約](development-history-v1.md)と[進捗・起動](../plans/development-history-progress.md)を参照。以下のHistory後続の記述は先行DPV1工程の履歴である。

2026-10-02のユーザー依頼。既存SDK v2生成と開発Consoleを、エンジンの `project create` / `project open` から利用する。

今回の主要確認は、新規SDK v2ゲームの作成、作成先上書き拒否、不正引数・記述子の拒否、初回lock作成とlocked build、実際のConsoleと別ゲームPIDのReady、CLI終了後のConsole存続、既存 `project impact` の入口維持。描画・Reloadの内部は変更しないので旧機能の全回帰や保存物の追加監査は今回行わない。CLIのNativeAOT互換性はビルドと作成経路で確認する。

```powershell
pwsh -File .\eng\engine.ps1 project create --name MyGame --path .\games\MyGame
pwsh -File .\eng\engine.ps1 project open --path .\games\MyGame
```

`--path` は呼び出し元の現在のディレクトリを基準にする。スペースを含むパスは引用符で囲む。作成先は未存在ディレクトリとし、完成した一時生成物を移動して公開する。テンプレートはWindows x64向けGravity Gate開発SDK v2。空ゲームや任意の既存C#アプリを自動変換する機能は今回の対象外。

作成した `engine-project.json` は名前、相対 `.csproj`、使用したエンジンcheckout、テンプレートID、既定Runtimeを保存する。 `--runtime CoreCLR|NativeAOT` で作成時の既定値とオープン時の選択を指定できる。エンジンへの参照は現行SDKの絶対パスなので、checkoutを移動した際は参照の更新が必要。

オープンはフォルダ、`engine-project.json`、`.csproj` を指定できる。従来の生成済みSDK v2（新記述子なし）も `game-sdk-manifest.json` で識別する。サンプルは `--path src/Samples.GravityGate/Samples.GravityGate.csproj` で開く。初回は必要な開発用lockが存在しない場合だけ生成し、以降はlocked restoreする。既存lockを自動更新しない。

標準出力はJSON、準備情報は標準エラー。オープンは準備中に待ち、ゲームのReadyと可視Consoleの起動を確認してPIDとセッションパスを返す。CLI終了後もConsoleは動作する。閉じるとセッションへログを保存する。失敗時は診断と `artifacts/development-console/project-open-*/` および隣接 `.launcher.log` を確認する。

Windows x64が対象。他OS/CPUは未確認。実装済み・主要経路確認済みを、正式な全Target受入とは区別する。

## 今回の結果

2026-10-02、Windows x64の編集ツリーで主要経路を確認した。CoreCLR/NativeAOT CLIのlocked build/publishと作成、スペース入り作成先、上書き拒否、不正引数・記述子、既存impactの分岐は[変更範囲の実行記録](../artifacts/project-cli/run-20261002-shell-detached/report.json)に保存した。CLIへSDK生成器を参照するため、`src/Engine.Cli/packages.lock.json`へ2件のProject依存を意図的に追加した。外部パッケージの版は変更していない。

[ラッパーからの最終確認](../artifacts/project-cli/run-20261002-wrapper/report.json)は成功。呼び出し元を基準にした相対パス作成、`.csproj`選択、可視Consoleと別ゲームPIDのReady、CLI終了後の継続、通常close、起動所有者が記録した実終了コード0を確認した。[Console結果](../artifacts/development-console/project-open-20261002-014509-923-2425a621/console-session/report.json)は`closed`、failureはnull。

確認で見つけた出力ハンドル継承による終了待ちを修正した。WindowsのShell起動で隠れたlauncherを独立させ、ログはlauncherが所有する。通常開発用の再確認は次のコマンド。`-Gpu`は新しく作成したSDK v2ゲームの可視Console起動・終了を加える。

```powershell
pwsh -File .\eng\verify-projects.ps1 -Gpu
```

以前の失敗runは保持した。`run-20261002-main`は既存impactサブコマンドのhelp仕様への誤った期待、`corrected`/`detached`は起動ハンドル問題の診断、`shell-detached`の唯一の失敗判定は`Get-Process`から取得した終了コードの扱いによる検証側の問題。同runのConsole本体は`closed`、実終了コード0であり、修正した判定を最終ラッパー確認で通過した。失敗結果を上書きしていない。

今回の実オープンはCoreCLRゲーム。NativeAOT CLIでの作成は実行したが、NativeAOTゲームの可視オープンは今回再実行していない。engine workspace外のゲームを扱うパス制限は解除したが、今回の実起動先はこのworkspace内。他OS/CPU、人間操作・可聴性、正式保存点の全回帰/新規clone/保存監査は未実施。

## 任意の描画Pipelineでオープン

2026-10-03の追加。`project open` に `--pipeline <pipeline.dpv1>` を渡すと、通常の可視Consoleを表示する前にowned Material/Post/settingsをVisualへ適用する。

```powershell
pwsh -File eng/engine.ps1 project open --path src/Samples.GravityGate/Samples.GravityGate.csproj --pipeline artifacts/my-pipeline/pipeline.dpv1
```

DPV1は `render pipeline build` で作る。起動前に存在・12bytes以上512KiB以下の長さ・magicを検査し、Consoleで製品closure/hash/entry/設定と実GPU候補を検証する。同一extent16〜256で、完全Snapshot／別Runner復元を利用できる。Neural／独立extent／HistoryのConsole保存は後続。[仕様](development-pipeline-v1.md)・[使い方と確認範囲](../plans/development-pipeline-progress.md)を参照。

実frontendのCoreCLR Sampleでsettings build/verify、不正header拒否、CLI終了後のConsole存続、通常終了とRenderer回収を確認した。今回のNativeAOTゲームの通常CLI openは再実行していない。終了確認のIME窓誤選択とConsole本体への終了要求の追跡は専用進捗に残す。上記2026-10-02の結果は当時の範囲として保持する。


2026-10-03追加: `project open --path <project> --gpu-game-view`はWindows同GPUの共有画像とConsole子窓Swapchainを使う。`--pipeline <pipeline.dpv1>`と併用できる。`eng/open-development.ps1 -GpuGameView`にも対応。[仕様](development-gpu-game-view-v1.md)と[主要経路・性能・起動](../plans/development-gpu-game-view-progress.md)を参照。表示1920×1080と最大256の診断・4MiB wire予算を分離する。未対応GPUは理由を返し、フラグ省略で従来表示を利用できる。

## Physics Walkの独立64Hzゲーム

2026-10-04追加。`project create --template PhysicsWalk`は公開Physics Sessionで構成した固定6rootのゲームと、完全PHYWALK1保存を持つSDK schema3を作る。省略時は従来のGravityGate/schema2を生成する。

```powershell
eng/engine.ps1 project create --template PhysicsWalk --name MyWalk --path games/MyWalk
eng/engine.ps1 project open --path games/MyWalk
eng/engine.ps1 project open --path games/MyWalk --runtime NativeAOT --save <previous-session>/final.phywalk
```

PhysicsWalkのopenは専用Win32/Vulkan readback Windowへ接続し、最初はpause。矢印移動・Spaceジャンプと、入力保留を含むSave/Load/Replayを使う。`--save`は別Windowへ完全保存を読み込み、UUID/tape・pending・段差途中を保持する。CLI終了後もゲームとログ所有launcherは存続する。`--pipeline` / `--gpu-game-view`はこのprofileでは拒否する。旧GravityGateのConsole/Reloadへ暗黙に接続せず、旧profileの`--save`も具体的に拒否する。

Sampleは`eng/engine.ps1 physics game --output <new>`、生成SDKを直接起動する場合は同コマンドへ`--project <MyWalk.csproj>`を渡す。`--load <phywalk>`で完全保存から再開し、`--runtime CoreCLR|NativeAOT`を選べる。[ゲームSourceと起動](../src/Samples.PhysicsWalk/README.md)、[限定契約](physics-walk-game-v1.md)・[検証結果](../plans/physics-walk-game-progress.md)を参照。
