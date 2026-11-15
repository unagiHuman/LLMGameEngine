# ADR 0001: Day 1のSDKとWindowsリンク用Toolchain

日付: 2026-09-30。状態: Day 1のWindows起動確認に採用。

## 背景

W1は、所有コードC#の境界と依存を確認し、Windows CoreCLR/NativeAOTで空Coreを実際に起動する。
既存のシステム環境は.NET SDK `8.0.205` / runtime `8.0.5`、VS 2022 Community `17.9.7` / MSVC `14.39.33519`。
Windows 10/11 SDKのlibは無く、最初のNativeAOT publishは`advapi32.lib`不足でLNK1181となった。

## 判断

1. [公式ダウンロード](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)と[公式サポート方針](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)を確認し、.NET 10 LTSのSDK `10.0.401` / runtime `10.0.12`を選ぶ。
2. [公式リリースmetadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json)のURLとSHA512を`eng/dependencies.json`へ記録し、portable SDKをworkspace内へ導入する。`global.json`はexact version、roll-forward無効、preview不可。
3. Windows SDKのリンク用ライブラリは[Microsoft.Windows.SDK.CPP.x64 10.0.26100.9169](https://www.nuget.org/packages/Microsoft.Windows.SDK.CPP.x64/10.0.26100.9169)と、その同版の依存CPP packageから取得する。サポートされる26100系の安定版を選定し、[SDKの公式情報](https://learn.microsoft.com/en-us/windows/apps/windows-sdk/)と[配布一覧](https://learn.microsoft.com/en-us/windows/apps/windows-sdk/downloads)を参照した。
4. 取得は`eng/WindowsSdk`の復元専用projectに分離する。native asset fallbackはToolchain取得のためだけで、Runtimeへ参照しない。バージョンは`Directory.Build.props`、内容はlock fileで固定する。
5. Runnerはwin-x64 AOT時だけ、固定packageのUM/UCRT library pathを明示する。MSVC linkerは既存インストールを使う。独自C++ Hostは追加しない。

## 結果と限界

CoreCLR/NativeAOTともに空Coreの実起動と不正引数拒否を確認した。詳細は[Day 1報告](../plans/day1-report.md)。
Windows SDKのフルインストール、Visual Studio IDEによる.NET 10開発、他CPU/OS、描画やOpenXRの成立はこの結果に含まれない。
MSVCの版はローカル観測であり、CIのWindows imageのtoolchain版まで同一にした保証はない。clean環境の再現は別途必要。
SDKを2年間更新しないという判断ではない。セキュリティ更新と定期互換確認時に、SDK/lock/証拠を更新する。

## ライセンスの記録

- ダウンロードした.NET SDK: `.tools/dotnet/LICENSE.txt`のMicrosoft .NET Library binary termsと`.tools/dotnet/ThirdPartyNotices.txt`を確認。全同梱バイナリをMITとして扱わない。
- Windows SDK NuGet: package metadataの[Windows SDK license](https://aka.ms/WinSDKLicenseURL)を参照。MicrosoftのToolchainとして分類する。
- 既存MSVC/Visual Studio: Microsoftの製品条件。インストール済みToolchainをEngine配布物へコピーしない。
- 現時点でEngine用の第三者ゲームライブラリは採用していない。Vulkan/UI/OpenXR/Asset/Shaderの依存と配布物notice確認は後続作業。

2026-11-15：NU1903 の解消のため、.NET runtime 10.0.14／SDK 10.0.403 へ更新。
