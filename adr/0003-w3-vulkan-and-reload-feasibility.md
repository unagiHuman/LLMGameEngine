# ADR 0003: W3のVulkan・Shader・CoreCLR更新の成立性

日付: 2026-10-01。状態: Windows候補を検証、正式な初期Backend採用はW4。

## 判断

Windows x64でSilk.NET.Vulkan/Core 2.23.0とSlang 2026.19を評価する。C#からVulkanを呼び、GPUのRGBA8 color attachmentをreadbackする。Shader compilerは固定した外部CLIで、CPU所有コードやSimulationへ埋め込まない。最小描画はwindow依存を追加せずoffscreenとし、実画像で成立性を示す。

CoreCLR更新は固定SDK 10.0.401のRoslynでmetadata/IL/PDB deltaを生成し、MetadataUpdater.ApplyUpdateを実行する開発用probe。実行中の同じdelegateとHostの整数状態を維持する。署名変更はprobeの保守的なmethod-shape policy、compile失敗はRoslynの診断で拒否する。これは.NETが対応する全編集の分類ではない。

## 観測

[W3進捗](../plans/w3-progress.md)のrunでRTX 4070 Laptop GPUによる実描画を確認した。CoreCLR/NativeAOT各17画像・交換検査を通り、Shader交換後は色とRenderEpochが変わる。壊れたSPIR-Vはdriverへ渡す前に拒否し、直前の画像を旧pipelineで再描画する。CoreCLRメソッド更新は同じprocessで+1から+3へ変化し、非対応編集の拒否後も+3を継続する。

標準Silk loaderのAssembly.Location/CodeBase探索はNativeAOT publishでIL3000/IL3002になった。警告を抑制せず、Windows SystemDirectoryのvulkan-1.dllをNativeLibraryで直接読み込むINativeContextへ変更した。実loaderのpath/hashを記録する。この小さいWindows adapterと他Platformのloader adapterは分けて実装する。

## 依存と制限

- NuGetはexact版とcontent hashをlock。Silkのmanaged transitive dependenciesはMicrosoft.DotNet.PlatformAbstractions 3.1.6とMicrosoft.Extensions.DependencyModel 9.0.9。両Runtimeの今回の使用経路を検証したが、全機能のAOT互換を保証しない。
- Slang公式archiveのSHA256と実binの全exe/DLLを照合し、独立2回のSPIR-V全byteを比較する。配布物内のlicense/noticesとSilkの固定commitのMIT noticeを保持する。
- SPIR-V guardは固定compiler由来のcanary向けの構造検査。任意SPIR-Vの意味的検証、validation layer、GPU timing、Resourceリークの認証ではない。
- CoreCLR probeのbaseline debug情報はactive frame/named localの保持を試していない。限定fixtureでのmethod更新だけを示す。NativeAOTコード更新は拒否し、再build/再起動の製品経路はW27へ残す。
- 既存Shader資産は未提供。今回の新規canary成功をその移行成功とは扱わない。window/swapchain、他GPU、ARM64、Android/Quest、Metal、OpenXRは未検証。

## 根拠

[Silk 2.23 release](https://github.com/dotnet/Silk.NET/releases/tag/v2.23.0)、[Slang 2026.19 release](https://github.com/shader-slang/slang/releases/tag/v2026.19)、[Slang SPIR-V target](https://docs.shader-slang.org/en/latest/external/slang/docs/user-guide/a2-01-spirv-target-specific.html)、[MetadataUpdater.ApplyUpdate](https://learn.microsoft.com/en-us/dotnet/api/system.reflection.metadata.metadataupdater.applyupdate?view=net-10.0)、[Roslyn EmitDifference](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.compilation.emitdifference)。APIの説明と、このrepoでの実行証拠を区別する。
