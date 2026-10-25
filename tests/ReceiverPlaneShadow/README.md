# Receiver-plane Shadow API／Web Cook

配布SDKのDLLだけを参照する、CoreCLRのBuild host向け試験。幾何法線の型／所有者・filter拒否と、単一／cascade×Color／Compute×従来／補正／混在の12Shaderを実SlangでWGSLへ変換する。GPU画素の試験はscene-shadow-followのDesktop／browser側で行う。

```powershell
$taskSdk=(Resolve-Path artifacts/instant-game-shadow-bias-20261022/EngineSdk-v2).Path
./.tools/dotnet/dotnet.exe build tests/ReceiverPlaneShadow/ReceiverPlaneShadow.csproj -c Release "-p:SdkRoot=$taskSdk" -o artifacts/receiver-plane-api-bin
./.tools/dotnet/dotnet.exe artifacts/receiver-plane-api-bin/ReceiverPlaneShadow.dll $taskSdk artifacts/receiver-plane-api-result
```

出力先は新しいフォルダーを指定する。実行済みの17条件はartifacts/instant-game-shadow-bias-20261022/api-cook-v3/report.json。
