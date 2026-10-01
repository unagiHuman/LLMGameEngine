# W1の外部依存候補

確認日: 2026-09-30（日本時間）。対象は長期計画書§1・12・13・15・16と週次計画W1・W3・W4・W8・W18。
これは次の成立性試験へ進むための候補一覧であり、採用決定、dependency lock、配布物のSBOMではない。
各役割を1候補に絞った。追加の候補比較は、この候補の試験で具体的な不足が出たときに行う。
W1当日に行ったのは公式資料の確認のみで、当時は全候補のEngine実行が未検証だった。以下の公開情報はその時点の調査記録。

2026-10-01更新: W3でSilk.NET.Vulkan/Core 2.23.0とSlang2026.19を固定し、Windows最小三角形・Shader再現/交換をCoreCLR/AOTで確認した。[実行証拠](../plans/w3-progress.md)、[判断記録](../adr/0003-w3-vulkan-and-reload-feasibility.md)、[依存lock記録](../eng/dependencies.json)を参照。実取得したlicense/noticesは`third_party/`へ保持する。window/他CPU・OS、OpenXR/UI/Importerは引き続き未検証。正式なBackend採用はW4。

## 評価する候補と出所

版は確認時の評価候補。Engineへ追加する時点で再確認し、採用版とcontent hashをlockする。
公開日は配布元の表示日を記録し、プロジェクト側の確認日と分ける。

|役割 / 最初の試験|候補と確認版|ライセンスの確認|公開・保守状況の事実|Engine側の位置づけ|
|---|---|---|---|---|
|C# Vulkan Binding / W3|`Silk.NET.Vulkan` **2.23.0**|MIT。[固定tagのLICENSE](https://raw.githubusercontent.com/dotnet/Silk.NET/v2.23.0/LICENSE.md)|[NuGet公開metadata](https://www.nuget.org/packages/Silk.NET.Vulkan/2.23.0)の最終更新は2026-01-23。[2.23 release](https://github.com/dotnet/Silk.NET/releases/tag/v2.23.0)はVulkan 1.4.336への更新とNativeAOT marshalling修正を記載。2.xの保守継続と3.0開発中を記載。|`managed`のC# ABI Binding。Vulkan loader/driverは`system-native`。window/input用nativeライブラリの追加は選定後に別記。|
|C# Debug Console UI / W8|**Avalonia 12.1.3**|MIT。[12.1.3 LICENSE](https://github.com/AvaloniaUI/Avalonia/blob/12.1.3/licence.md)、[NuGet公開metadata](https://www.nuget.org/packages/Avalonia/12.1.3)|公開metadataの最終更新は2026-09-22。[公式release一覧](https://github.com/AvaloniaUI/Avalonia/releases)で12.1.3と11.3系の更新を確認。|`managed` UI＋platform backend等の`optional-native`。Consoleに閉じ、Simulation/Coreの依存にしない評価案。UI frameworkの選択でEngine描画Backendを決めない。|
|C# OpenXR Binding / W4|`Silk.NET.OpenXR` **2.23.0**|Silk.NETと同じMIT。[固定tagのLICENSE](https://raw.githubusercontent.com/dotnet/Silk.NET/v2.23.0/LICENSE.md)|[2.23 release](https://github.com/dotnet/Silk.NET/releases/tag/v2.23.0)はOpenXR 1.1.54への更新を記載。|`managed` Binding。OpenXR runtime/loaderは別のnative依存。[Khronos SDK source](https://github.com/KhronosGroup/OpenXR-SDK-Source)はloaderの出所確認入口。実際に使用・同梱するAndroid/Quest loaderの版・取得元・licenseを別途確定する。|
|Shader compiler / W3|**Slang v2026.19**、まず`slangc` CLI|現行masterのLICENSEは`Apache-2.0 WITH LLVM-exception`。[公式LICENSE](https://raw.githubusercontent.com/shader-slang/slang/master/LICENSE)。候補版archive内と同梱第三者依存のlicenseは未監査。|[公式v2026.19 release](https://github.com/shader-slang/slang/releases/tag/v2026.19)は2026-09-29公開表示。更新が頻繁。[公式build文書](https://github.com/shader-slang/slang/blob/master/docs/building.md)は共有libraryのABIが未安定で、使用版を揃える必要を明記。|`optional-native`のbuild時tool。CPU側所有コードC#の境界と両立する。最初はcompilerをRunnerへ埋め込まず、ソース→SPIR-Vを外部CLIで生成・追跡する評価案。|
|glTF読込 / W18|`SharpGLTF.Core` **1.0.7**|MIT。[公式LICENSE](https://raw.githubusercontent.com/vpenades/SharpGLTF/master/LICENSE)、[NuGet公開metadata](https://www.nuget.org/packages/SharpGLTF.Core/1.0.7)|公開metadataの最終更新は2026-09-12。[公式README](https://github.com/vpenades/SharpGLTF)は100% .NET Standard、Coreの役割はglTF 2.0の読込/書込と低層model accessと記載。|`managed` Importer候補。Mesh/Materialの限定読込から始める。codec/圧縮texture等の追加依存は今回の候補確認に含めない。|

公開された通常releaseであることや更新が続くことは、Engineでの安定動作の証拠ではない。
MIT等の表記だけで第三者依存の監査を完了としない。採用時は実際に復元・取得した全依存の版、license、NOTICE、native同梱物、再生成元を確認する。

## NativeAOT / ARM64の確認事実と未検証

|候補|公式資料で確認した事実|このプロジェクトで残る確認|
|---|---|---|
|Silk.NET Vulkan / OpenXR|2.23のreleaseにNativeAOTに関係するmarshalling修正を記載。ARM64向けnative packageの追加は[2.21 release](https://github.com/dotnet/Silk.NET/releases/tag/v2.21.0)に記載。ただしplatformとライブラリごとに範囲・例外が異なる。|SDK 10.0.401との組合せ、trim/AOT診断、関数pointer/呼出規約、loader探索、window surface、callback寿命を実行確認する。一般的ARM64 packageの存在からQuest OpenXRやAndroid NativeAOTの成功を推定しない。|
|Avalonia|[公式Native AOT文書](https://docs.avaloniaui.net/docs/deployment/native-aot)はNativeAOTの設定、compiled bindings、reflection制約、`osx-arm64` publish例を記載。[公式platform表](https://docs.avaloniaui.net/docs/supported-platforms)はWindows/macOS/LinuxのARM64構成と、OSごとに異なるsupport tierを記載。macOSには独自native backendがある。|まずWindows x64のCoreCLR固定UIと実画像更新を確認する。NativeAOT、macOS ARM64、native配布物、DPI/入力、Console単独生存は別試験。第三者controlのAOT適合性を推定しない。|
|Slang|[公式README](https://github.com/shader-slang/slang)にWindows/Linux/macOSのx86_64・aarch64向けcompiler packageと`slangc`を記載。Vulkan/SPIR-V出力を提供する。|これはcompilerのHost CPU対応であり、Engine ARM64/NativeAOT実行の証拠ではない。Windowsのcompiler実起動、同一入力の再生成、診断、出力hash、対象GPUでの描画を確認する。Metalへの完全移植は未検証。外部CLI案では.NET NativeAOTのlibrary互換を採用根拠にしない。|
|SharpGLTF.Core|公式READMEのmanaged/.NET Standard構成を確認。今回確認したREADME/release/package資料では、NativeAOT・ARM64の対象別動作保証は確認していない。|.NET StandardやmanagedであることだけでAOT/ARM64対応としない。選定版でtrim/AOT警告、限定asset読込、外部URI解決、壊れたassetの診断、再Importのhashを確認する。|

## 次の試験で採否を判断する入口

以下は将来の実装タスクの受入案であり、この文書の作成により実行済み・着手済みとはしない。

1. **W3 / Silk.NET＋Slang**: Windows x64に閉じた最小三角形で、C#からVulkanを呼ぶ。GPU/driver/loader、compiler版・取得hash、Shader source/hash、生成SPIR-V/hash、実キャプチャ、source revisionを同じrunへ保存する。CoreCLRとNativeAOTを別結果で記録し、binding・resource寿命・GPU診断を確認する。
2. **W4 / Silk.NET OpenXR**: Android/QuestのC# Hostでloader初期化を試す。loaderの版・license・取得元、extension、runtime、機種/OS、成否を残す。instance初期化をStereoや入力の完成としない。
3. **W8 / Avalonia**: 固定レイアウト、Play/Pause/Step、値、実ゲーム画像の更新をWindows CoreCLRで確認する。初期は計画書§15の縮小Readbackを前提にし、Vulkan textureの直接埋込や共有GPU textureを必須化しない。受入はUIモックではなくCLI変更と実フレーム/Stateの対応。
4. **W18 / SharpGLTF.Core**: glTF/GLBのMesh/Material限定読込と不正assetの診断を確認する。Importer版・Settings・Dependenciesを含めて生成物を識別し、非対応extensionを明示する。

最初のpackage追加時は最小構成で依存lockを更新し、nativeの出所とlicenseを取得物に対して保存する。
採用/保留/棄却の理由と対象別試験結果をADRへ記録してから、[Platform対応表](platform-matrix.md)へ反映する。
UI・Importer・Shaderのfloat値を決定論的Simulationの正規Stateへ直接戻さない。
