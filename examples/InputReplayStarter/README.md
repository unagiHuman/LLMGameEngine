# InputReplayStarter

ゲーム側C#だけをengine DLLに対してCompileする入力記録／Logic例。任意名`move.x`／`look.x`／`決定`を、Q32.32移動量・score・held tick・取消へ接続する。6frameのscripted controlを記録し、別processではcontrol生成を通さず記録だけを再生する。画面や実keyboardを操作する例ではない。

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD '.cache/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $PWD '.cache/nuget/packages'
# EngineProductRootはこの追加APIをBuildした製品を使用する。旧配布SDKには未同梱。
./.tools/dotnet/dotnet.exe build examples/InputReplayStarter/InputReplayStarter.csproj `
  -c Release -r win-x64 --self-contained false -p:EnableGameDevelopment=true -p:PublishAot=false `
  -p:EngineProductRoot=<engine-product-directory> -o <new-product-directory>
./.tools/dotnet/dotnet.exe <new-product-directory>/InputReplayStarter.dll record <new-record-directory>
./.tools/dotnet/dotnet.exe <new-product-directory>/InputReplayStarter.dll replay <new-record-directory>/input.json <new-replay-directory>
```

`input.json`／`logic.bin`／`result.txt`を保存する。recordとreplayの両binは同byteであることを確認する。入力保存はゲーム全体のcheckpointではなく、matching schema・初期状態・seedをこの例のconstructorが作る。`LogicInputActions`はRestore後のactor Resolve／再bindingを要求する。

Pointer記録・CPU Meshのclick／drag再生・異常系は`tests/InputReplay`で確認する。実行入口は`eng/verify-input-replay.ps1`。契約は[Input／Logic v1](../../spec/input-recording-logic-v1.md)、保存製品と実結果は[進捗](../../plans/instant-game-input-replay-progress.md)。
